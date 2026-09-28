using System.Collections;
using System.Collections.Generic;
using NSWorld.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace NSWorld.Bridge
{
    /// <summary>
    /// Transport between the simulation and the Python AI service.
    ///
    /// Three properties are non-negotiable and shape the whole design:
    ///
    /// 1. <b>It never blocks.</b> Observations are queued, flushed on a coroutine, and decisions are
    ///    applied whenever they arrive. A slow model costs decision latency, never frame rate.
    /// 2. <b>It batches.</b> One HTTP round trip per flush for every waiting agent, rather than one
    ///    per agent — the difference between 5 requests/second and 500.
    /// 3. <b>It degrades.</b> Consecutive failures trip a breaker that stops hammering a dead
    ///    service, and every agent keeps its local utility AI as the fallback, so pulling the plug
    ///    on Python degrades the quality of decisions and nothing else.
    /// </summary>
    [AddComponentMenu("NS World/Bridge/Remote Decision Service")]
    public sealed class RemoteDecisionService : MonoBehaviour, ISimulationSystem
    {
        [Header("Connection")]
        [SerializeField] bool enabledService;
        [SerializeField] string endpoint = "http://127.0.0.1:8080/v1/decide";
        [SerializeField] float requestTimeoutSeconds = 2.5f;

        [Header("Batching")]
        [Tooltip("Real seconds between flushes of the observation queue.")]
        [SerializeField] float flushIntervalSeconds = 0.25f;
        [SerializeField] int maxBatchSize = 64;

        [Header("Resilience")]
        [Tooltip("Consecutive failures before the breaker opens.")]
        [SerializeField] int failureThreshold = 3;
        [SerializeField] float breakerCooldownSeconds = 10f;

        readonly Dictionary<string, AgentObservation> _pending = new Dictionary<string, AgentObservation>();
        readonly Dictionary<string, AgentDecision> _decisions = new Dictionary<string, AgentDecision>();

        SimulationContext _context;
        Coroutine _loop;
        int _consecutiveFailures;
        float _breakerOpenUntil;

        public int InitializationOrder => -10;

        public bool IsAvailable =>
            enabledService && Time.unscaledTime >= _breakerOpenUntil;

        public bool IsConnected { get; private set; }
        public int PendingCount => _pending.Count;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);
            if (enabledService) _loop = StartCoroutine(FlushLoop());
        }

        public void Shutdown()
        {
            if (_loop != null) StopCoroutine(_loop);
            _loop = null;
            _pending.Clear();
            _decisions.Clear();
            _context = null;
        }

        /// <summary>
        /// Queues an observation. Replacing any earlier queued observation for the same agent is
        /// intentional: a stale view of an agent is worthless, so only the freshest one is sent.
        /// </summary>
        public void Submit(AgentObservation observation)
        {
            if (!IsAvailable || observation == null) return;
            _pending[observation.agentId] = observation;
        }

        /// <summary>Most recent decision for an agent, consumed once.</summary>
        public bool TryConsumeDecision(string agentId, out AgentDecision decision)
        {
            if (!_decisions.TryGetValue(agentId, out decision)) return false;
            _decisions.Remove(agentId);
            return true;
        }

        IEnumerator FlushLoop()
        {
            var wait = new WaitForSecondsRealtime(flushIntervalSeconds);

            while (true)
            {
                yield return wait;

                if (!IsAvailable || _pending.Count == 0) continue;

                var batch = new DecisionRequestBatch { realTimestamp = Time.unscaledTime };
                int size = Mathf.Min(_pending.Count, maxBatchSize);
                batch.observations = new AgentObservation[size];

                int index = 0;
                foreach (KeyValuePair<string, AgentObservation> pair in _pending)
                {
                    if (index >= size) break;
                    batch.observations[index++] = pair.Value;
                }
                for (int i = 0; i < size; i++) _pending.Remove(batch.observations[i].agentId);

                yield return SendBatch(batch);
            }
        }

        IEnumerator SendBatch(DecisionRequestBatch batch)
        {
            string payload = JsonUtility.ToJson(batch);

            using var request = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(payload));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.timeout = Mathf.CeilToInt(requestTimeoutSeconds);

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                RecordFailure(request.error);
                yield break;
            }

            DecisionResponseBatch response;
            try
            {
                response = JsonUtility.FromJson<DecisionResponseBatch>(request.downloadHandler.text);
            }
            catch (System.Exception e)
            {
                RecordFailure($"malformed response: {e.Message}");
                yield break;
            }

            if (response?.decisions == null)
            {
                RecordFailure("empty response");
                yield break;
            }

            for (int i = 0; i < response.decisions.Length; i++)
            {
                AgentDecision decision = response.decisions[i];
                if (decision != null && !string.IsNullOrEmpty(decision.agentId))
                    _decisions[decision.agentId] = decision;
            }

            _consecutiveFailures = 0;
            IsConnected = true;
        }

        void RecordFailure(string reason)
        {
            IsConnected = false;
            _consecutiveFailures++;

            if (_consecutiveFailures < failureThreshold)
            {
                Debug.LogWarning($"[NSWorld] Decision service request failed: {reason}");
                return;
            }

            _breakerOpenUntil = Time.unscaledTime + breakerCooldownSeconds;
            _consecutiveFailures = 0;
            _pending.Clear();
            Debug.LogWarning($"[NSWorld] Decision service unavailable ({reason}). " +
                             $"Falling back to local AI for {breakerCooldownSeconds:0}s.");
        }
    }
}
