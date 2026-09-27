using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;
using UnityEngine.Networking;

namespace NSWorld.Robotics
{
    /// <summary>
    /// A fleet dispatcher backed by a local language model (Ollama). Every few seconds it shows the
    /// model the open jobs and the robots free to take them, and asks for assignments with a one-line
    /// reason each; valid assignments are handed to the robots, whose reasons appear in the HUD.
    ///
    /// Design rules, in order of importance:
    /// - Never block the frame: requests are asynchronous and robots keep bidding locally meanwhile.
    ///   If the model is offline, slow or wrong, the city runs exactly as it does without it.
    /// - Never trust the output: every assignment is validated (robot exists, can do that kind of
    ///   job, job still open, battery sufficient) before anything acts on it.
    /// - Do the arithmetic for the model: small models are poor at geometry, so each job arrives with
    ///   its nearest eligible robots and their distances precomputed. The model makes the judgement
    ///   calls — urgency, fairness, battery — which is what it is good at.
    /// </summary>
    [AddComponentMenu("NS World/Robotics/LLM Dispatcher")]
    public sealed class LlmDispatcher : MonoBehaviour, ISimulationSystem
    {
        public const string StatusFact = "ai.dispatcher.status";
        public const string SummaryFact = "ai.dispatcher.summary";
        public const string ReasonKey = "dispatch.reason";

        [SerializeField] bool dispatcherEnabled = true;
        [SerializeField] string endpoint = "http://localhost:11434";
        [SerializeField] string model = "qwen2.5:7b";
        [Tooltip("Real seconds between dispatch rounds.")]
        [SerializeField] float intervalSeconds = 10f;
        [Tooltip("Real seconds to wait before trying again after the model was unreachable.")]
        [SerializeField] float offlineRetrySeconds = 60f;
        [SerializeField] int maxTasksPerRound = 14;
        [Tooltip("While the dispatcher is online, robots leave a fresh job to it for this many real " +
                 "seconds before bidding on it themselves.")]
        [SerializeField] float firstPickSeconds = 40f;
        [SerializeField] int requestTimeoutSeconds = 90;
        [Tooltip("Log every assignment and why any was rejected.")]
        [SerializeField] bool logDecisions;

        // Tuned against qwen2.5:7b: a directive, job-by-job instruction plus a two-item example
        // assigns far more reliably than a list of preferences. Numbers are left to the game — the
        // model misquotes distances, so it gives the "why" and the game appends the measured metres.
        const string SystemPrompt =
            "You dispatch the NS Robotics service fleet. Go through the open jobs one by one and assign each " +
            "job a robot from its 'nearest' list. Every job that has a free, suitable robot within 250 m must " +
            "be assigned; for urgent jobs any distance is fine. Type rules: Cleaner -> CleanLitter, EmptyBin. " +
            "Delivery -> Deliver. Repair -> RepairStreetLight. A robot takes at most one job. Choose the " +
            "nearest free robot; skip a robot under 30% battery unless it is the only option. Assign urgent " +
            "jobs first: street lights at night, high priority, long waits. Reason: at most 12 words saying " +
            "why this robot (closest, urgent, better battery...). Do not write any numbers in reasons. " +
            "Example answer: {\"assignments\":[{\"robot\":\"RPR-00\",\"task\":0,\"reason\":\"Dark street at " +
            "night, nearest repair robot\"},{\"robot\":\"CLN-00\",\"task\":0,\"reason\":\"Closest free " +
            "cleaner\"}],\"summary\":\"Lamp repair first, nearest robots sent to the rest.\"}";

        const string ResponseSchema =
            "{\"type\":\"object\",\"properties\":{\"assignments\":{\"type\":\"array\",\"items\":{\"type\":\"object\"," +
            "\"properties\":{\"robot\":{\"type\":\"string\"},\"task\":{\"type\":\"integer\"},\"reason\":{\"type\":\"string\"}}," +
            "\"required\":[\"robot\",\"task\",\"reason\"]}},\"summary\":{\"type\":\"string\"}},\"required\":[\"assignments\",\"summary\"]}";

        [Serializable] sealed class ChatResponse { public ChatMessage message; public long total_duration; }
        [Serializable] sealed class ChatMessage { public string content; }
        [Serializable] sealed class DispatchPlan { public Assignment[] assignments; public string summary; }
        [Serializable] sealed class Assignment { public string robot; public int task; public string reason; }

        readonly List<Agent> _available = new List<Agent>();
        readonly Dictionary<string, Agent> _byName = new Dictionary<string, Agent>();
        readonly HashSet<int> _promptedTasks = new HashSet<int>();

        SimulationContext _context;
        TaskBoard _board;
        RobotFleet _fleet;
        Coroutine _loop;
        int _loopGeneration;

        public int InitializationOrder => 130; // after the fleet (120)

        /// <summary>
        /// Seconds a fresh job is reserved for the dispatcher; zero while it is offline or disabled,
        /// so local bidding takes over immediately and nothing waits on a model that is not there.
        /// </summary>
        public static float FirstPickSeconds { get; private set; }

        /// <summary>
        /// Switches the dispatcher on or off at runtime (the in-game settings). Off behaves exactly like
        /// an offline model: nothing is reserved for it and robots bid locally at once.
        ///
        /// The running loop is retired rather than stopped: stopping a coroutine mid-request would skip
        /// disposing its web request, so a request already in flight finishes and its answer is dropped.
        /// </summary>
        public bool DispatcherEnabled
        {
            get => dispatcherEnabled;
            set
            {
                if (dispatcherEnabled == value) return;
                dispatcherEnabled = value;
                _loopGeneration++;
                _loop = null;

                if (value)
                {
                    StartLoop();
                    return;
                }
                FirstPickSeconds = 0f;
                SetStatus("AI dispatcher: off — robots bid locally");
                _context?.World.ClearFact(SummaryFact);
            }
        }

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);
            _board = context.GetService<TaskBoard>();
            _fleet = context.GetService<RobotFleet>();

            if (!dispatcherEnabled)
            {
                SetStatus("AI dispatcher: off — robots bid locally");
                return;
            }
            StartLoop();
        }

        public void Shutdown()
        {
            FirstPickSeconds = 0f;
            _loopGeneration++;
            if (_loop != null) StopCoroutine(_loop);
            _loop = null;
            _context = null;
        }

        void StartLoop()
        {
            if (_context == null) return;
            if (_board == null || _fleet == null || !gameObject.activeInHierarchy)
            {
                SetStatus("AI dispatcher: off — robots bid locally");
                return;
            }
            SetStatus($"AI dispatcher: connecting to {model}…");
            _loop = StartCoroutine(DispatchLoop(_loopGeneration));
        }

        /// <param name="generation">The loop exits as soon as this no longer matches, i.e. once the
        /// dispatcher has been switched off (or off and on again, which starts a fresh loop).</param>
        IEnumerator DispatchLoop(int generation)
        {
            yield return new WaitForSecondsRealtime(3f); // let the fleet settle into its first bids
            while (_context != null && generation == _loopGeneration)
            {
                if (_context.Clock.Paused)
                {
                    yield return null;
                    continue;
                }

                string prompt = BuildPrompt(out int taskCount);
                if (prompt == null)
                {
                    yield return new WaitForSecondsRealtime(intervalSeconds * 0.5f);
                    continue;
                }

                float started = Time.realtimeSinceStartup;
                using var request = new UnityWebRequest($"{endpoint}/api/chat", "POST")
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(BuildRequest(prompt))),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = requestTimeoutSeconds
                };
                request.SetRequestHeader("Content-Type", "application/json");
                yield return request.SendWebRequest();
                if (_context == null || generation != _loopGeneration) yield break; // switched off meanwhile

                if (request.result != UnityWebRequest.Result.Success)
                {
                    FirstPickSeconds = 0f;
                    SetStatus($"AI dispatcher: offline ({request.error}) — robots bid locally");
                    yield return new WaitForSecondsRealtime(offlineRetrySeconds);
                    continue;
                }

                float seconds = Time.realtimeSinceStartup - started;
                FirstPickSeconds = firstPickSeconds;
                int applied = Apply(request.downloadHandler.text, out string summary, out string rejected);
                SetStatus($"AI dispatcher: {model} · {_context.Now.ToClockString()} · {taskCount} jobs → " +
                          $"{applied} assigned{rejected} · {seconds:0.0} s");
                if (!string.IsNullOrEmpty(summary)) _context.World.SetFact(SummaryFact, summary);

                yield return new WaitForSecondsRealtime(intervalSeconds);
            }
        }

        // ------------------------------------------------------------------------------ prompt

        /// <summary>Open jobs with their nearest eligible robots, and the robots free to take them.</summary>
        string BuildPrompt(out int taskCount)
        {
            taskCount = 0;
            _available.Clear();
            _byName.Clear();
            _promptedTasks.Clear();

            foreach (Agent robot in _fleet.Robots)
            {
                if (robot == null || robot.Context == null) continue;
                _byName[robot.name] = robot;
                string goal = robot.CurrentGoal?.Id;
                float battery = robot.Context.Needs.Get(NeedType.Battery);
                // Free: standing by, or topping up with charge to spare. Robots on a job keep it.
                bool free = goal == "robot:patrol" || goal == null ||
                            (goal == "robot:recharge" && battery > 0.6f);
                if (free && battery > 0.25f) _available.Add(robot);
            }
            if (_available.Count == 0) return null;

            var culture = CultureInfo.InvariantCulture;
            var tasks = new StringBuilder();
            var usedRobots = new HashSet<Agent>();
            var nearest = new List<(Agent robot, float distance)>();

            foreach (SimulationTask task in _board.Open)
            {
                if (taskCount >= maxTasksPerRound) break;
                if (task.State != TaskState.Open) continue;

                nearest.Clear();
                foreach (Agent robot in _available)
                {
                    RobotBrain brain = robot.GetComponent<RobotBrain>();
                    if (brain == null || !brain.CanDo(task.Kind)) continue;
                    nearest.Add((robot, Planar(robot.Position, task.Location)));
                }
                if (nearest.Count == 0) continue;
                nearest.Sort((a, b) => a.distance.CompareTo(b.distance));

                taskCount++;
                _promptedTasks.Add(task.Id);
                double waited = task.AgeHours(_context.Now) * 60.0;
                tasks.Append(string.Format(culture, "#{0} {1} priority {2:0.00} waiting {3:0} min",
                    task.Id, task.Kind, task.Priority, waited));
                if (task.Kind == TaskKind.Deliver)
                    tasks.Append(string.Format(culture, " (pickup {0} → drop-off {1}, {2:0} m)",
                        task.LocationName, task.DestinationName, Planar(task.Location, task.Destination)));
                tasks.Append(" — nearest: ");
                for (int i = 0; i < Mathf.Min(3, nearest.Count); i++)
                {
                    if (i > 0) tasks.Append(", ");
                    tasks.Append(string.Format(culture, "{0} {1:0} m", nearest[i].robot.name, nearest[i].distance));
                    usedRobots.Add(nearest[i].robot);
                }
                tasks.Append('\n');
            }
            if (taskCount == 0) return null;

            var robots = new StringBuilder();
            foreach (Agent robot in usedRobots)
            {
                robots.Append(string.Format(culture, "{0} {1} battery {2:0}% {3}\n", robot.name,
                    robot.GetComponent<RobotBrain>().Role,
                    robot.Context.Needs.Get(NeedType.Battery) * 100f,
                    robot.CurrentGoal?.Id == "robot:recharge" ? "charging" : "standing by"));
            }

            bool night = _context.World.AmbientLightLevel < 0.35f;
            return $"Time {_context.Now.ToClockString()} ({(night ? "night" : "day")}).\n\nOPEN JOBS:\n{tasks}" +
                   $"\nAVAILABLE ROBOTS:\n{robots}";
        }

        string BuildRequest(string prompt) =>
            "{\"model\":" + Quote(model) +
            ",\"stream\":false,\"keep_alive\":\"30m\"" +
            ",\"format\":" + ResponseSchema +
            ",\"options\":{\"temperature\":0.2,\"num_ctx\":4096}" +
            ",\"messages\":[{\"role\":\"system\",\"content\":" + Quote(SystemPrompt) + "}," +
            "{\"role\":\"user\",\"content\":" + Quote(prompt) + "}]}";

        // ------------------------------------------------------------------------------- apply

        int Apply(string json, out string summary, out string rejected)
        {
            summary = null;
            rejected = "";
            int stale = 0, invalid = 0;
            DispatchPlan plan;
            try
            {
                ChatResponse response = JsonUtility.FromJson<ChatResponse>(json);
                plan = JsonUtility.FromJson<DispatchPlan>(response?.message?.content ?? "{}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[NSWorld] AI dispatcher returned unreadable output: {e.Message}");
                return 0;
            }
            if (plan?.assignments == null) return 0;
            summary = plan.summary;

            int applied = 0;
            var takenTasks = new HashSet<int>();
            var log = logDecisions ? new StringBuilder("[NSWorld] AI dispatch: ") : null;
            void Note(Assignment a, string outcome) => log?.Append($"{a.robot}→#{a.task} {outcome}; ");
            foreach (Assignment assignment in plan.assignments)
            {
                if (assignment == null || string.IsNullOrEmpty(assignment.robot)) continue;
                // Unknown robot, a busy one, a job that was never offered (e.g. copied from the example),
                // or a job given twice: all invalid.
                string problem =
                    !_byName.TryGetValue(assignment.robot.Trim(), out Agent robot) ? "unknown robot" :
                    !_available.Contains(robot) ? "robot not free" :
                    !_promptedTasks.Contains(assignment.task) ? "job not offered" :
                    !takenTasks.Add(assignment.task) ? "job given twice" : null;
                if (problem != null)
                {
                    invalid++;
                    Note(assignment, problem);
                    continue;
                }

                SimulationTask task = FindOpenTask(assignment.task);
                RobotBrain brain = robot.GetComponent<RobotBrain>();
                if (task == null) { stale++; Note(assignment, "already taken"); continue; }
                if (brain == null || !brain.CanDo(task.Kind)) { invalid++; Note(assignment, "wrong robot type"); continue; }

                string reason = string.IsNullOrWhiteSpace(assignment.reason) ? "assigned by dispatcher" : assignment.reason.Trim();
                reason = $"{reason.TrimEnd('.')} ({Planar(robot.Position, task.Location):0} m)";
                if (!brain.Assign(task, reason)) { invalid++; Note(assignment, "refused (busy or battery)"); continue; }
                applied++;
                Note(assignment, "OK");
            }
            if (log != null) Debug.Log(log.ToString());
            if (stale > 0) rejected += $" ({stale} already taken)";
            if (invalid > 0) rejected += $" ({invalid} invalid)";
            return applied;
        }

        SimulationTask FindOpenTask(int id)
        {
            IReadOnlyList<SimulationTask> open = _board.Open;
            for (int i = 0; i < open.Count; i++)
                if (open[i].Id == id && open[i].State == TaskState.Open) return open[i];
            return null;
        }

        void SetStatus(string status) => _context?.World.SetFact(StatusFact, status);

        static float Planar(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        static string Quote(string text)
        {
            var builder = new StringBuilder(text.Length + 16).Append('"');
            foreach (char c in text)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < 0x20) builder.Append($"\\u{(int)c:x4}");
                        else builder.Append(c);
                        break;
                }
            }
            return builder.Append('"').ToString();
        }
    }
}
