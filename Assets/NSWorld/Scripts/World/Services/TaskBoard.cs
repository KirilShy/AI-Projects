using System;
using System.Collections.Generic;
using NSWorld.Core;
using UnityEngine;
// Newer Unity 6 releases also define UnityEngine.EntityId; ours is the simulation identity.
using EntityId = NSWorld.Core.EntityId;

namespace NSWorld.World
{
    public enum TaskKind
    {
        CleanLitter = 0,
        EmptyBin = 1,
        RepairStreetLight = 2,
        Deliver = 3
    }

    public enum TaskState
    {
        Open = 0,
        Claimed = 1,
        Completed = 2,
        Cancelled = 3
    }

    /// <summary>
    /// A unit of city work: posted by infrastructure (a bin filled up, a lamp failed, a shop has a
    /// delivery), claimed by whichever robot bids for it, completed on site.
    /// </summary>
    public sealed class SimulationTask
    {
        public int Id;
        public TaskKind Kind;
        public TaskState State;
        /// <summary>Where the work happens — for a delivery, the pickup.</summary>
        public Vector3 Location;
        /// <summary>Deliveries only: the drop-off.</summary>
        public Vector3 Destination;
        public string LocationName;
        public string DestinationName;
        /// <summary>0–1; urgent work (a dark street at night) outranks routine work.</summary>
        public float Priority;
        /// <summary>Simulated seconds of work once on site.</summary>
        public float WorkSeconds;
        public string Description;
        public SimulationTime PostedAt;
        /// <summary>Real time of posting — for grace windows measured against real-speed robots.</summary>
        public float PostedRealTime;
        public SimulationTime CompletedAt;
        public EntityId Claimant;
        public string ClaimantName;

        internal Action<SimulationTask> Completed;

        public double AgeHours(SimulationTime now) => (now - PostedAt) / SimulationTime.SecondsPerHour;
    }

    public readonly struct TaskPostedEvent : ISimulationEvent
    {
        public readonly int TaskId;
        public readonly TaskKind Kind;
        public TaskPostedEvent(int taskId, TaskKind kind) { TaskId = taskId; Kind = kind; }
    }

    public readonly struct TaskCompletedEvent : ISimulationEvent
    {
        public readonly int TaskId;
        public readonly TaskKind Kind;
        public readonly EntityId By;
        public readonly double ResponseHours;
        public TaskCompletedEvent(int taskId, TaskKind kind, EntityId by, double responseHours)
        {
            TaskId = taskId;
            Kind = kind;
            By = by;
            ResponseHours = responseHours;
        }
    }

    /// <summary>
    /// The city's shared job market. Infrastructure posts work; robots bid on it.
    ///
    /// Robots are never handed a script: each one scores the open tasks it is able to do against its
    /// own position and battery and claims the best. That is how a real fleet-management backend
    /// behaves, and it means an external dispatcher (the Python/LLM bridge) can later replace the
    /// local bidding wholesale without any robot noticing.
    /// </summary>
    [AddComponentMenu("NS World/World/Task Board")]
    public sealed class TaskBoard : MonoBehaviour, ISimulationSystem
    {
        const int RecentLimit = 8;

        readonly List<SimulationTask> _open = new List<SimulationTask>();
        readonly List<SimulationTask> _recent = new List<SimulationTask>(RecentLimit);
        readonly int[] _posted = new int[4];
        readonly int[] _completed = new int[4];
        readonly double[] _responseHours = new double[4];

        SimulationContext _context;
        int _nextId = 1;

        public int InitializationOrder => -40; // before anything that posts work

        public IReadOnlyList<SimulationTask> Open => _open;
        public IReadOnlyList<SimulationTask> RecentlyCompleted => _recent;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);
        }

        public void Shutdown()
        {
            _open.Clear();
            _recent.Clear();
            _context = null;
        }

        public SimulationTask Post(TaskKind kind, Vector3 location, float priority, float workSeconds,
            string description, Action<SimulationTask> onCompleted, string locationName = null)
        {
            var task = new SimulationTask
            {
                Id = _nextId++,
                Kind = kind,
                State = TaskState.Open,
                Location = location,
                Destination = location,
                LocationName = locationName,
                Priority = Mathf.Clamp01(priority),
                WorkSeconds = workSeconds,
                Description = description,
                PostedAt = _context.Now,
                PostedRealTime = Time.realtimeSinceStartup,
                Completed = onCompleted
            };

            _open.Add(task);
            _posted[(int)kind]++;
            _context.Events.Publish(new TaskPostedEvent(task.Id, kind));
            return task;
        }

        public bool TryClaim(SimulationTask task, EntityId claimant, string claimantName)
        {
            if (task == null || task.State != TaskState.Open) return false;
            task.State = TaskState.Claimed;
            task.Claimant = claimant;
            task.ClaimantName = claimantName;
            return true;
        }

        /// <summary>Hands a claimed task back to the market, e.g. when its robot must recharge.</summary>
        public void Release(SimulationTask task, EntityId claimant)
        {
            if (task == null || task.State != TaskState.Claimed || task.Claimant != claimant) return;
            task.State = TaskState.Open;
            task.Claimant = EntityId.None;
            task.ClaimantName = null;
        }

        public void Complete(SimulationTask task, EntityId by)
        {
            if (task == null || task.State == TaskState.Completed || task.State == TaskState.Cancelled) return;

            task.State = TaskState.Completed;
            task.CompletedAt = _context.Now;
            _open.Remove(task);

            int kind = (int)task.Kind;
            double response = task.AgeHours(_context.Now);
            _completed[kind]++;
            _responseHours[kind] += response;

            if (_recent.Count == RecentLimit) _recent.RemoveAt(0);
            _recent.Add(task);

            task.Completed?.Invoke(task);
            _context.Events.Publish(new TaskCompletedEvent(task.Id, task.Kind, by, response));
        }

        /// <summary>Withdraws a task whose subject no longer needs attention.</summary>
        public void Cancel(SimulationTask task)
        {
            if (task == null || task.State == TaskState.Completed) return;
            task.State = TaskState.Cancelled;
            _open.Remove(task);
        }

        public int OpenCount(TaskKind kind)
        {
            int count = 0;
            for (int i = 0; i < _open.Count; i++)
                if (_open[i].Kind == kind) count++;
            return count;
        }

        public int PostedCount(TaskKind kind) => _posted[(int)kind];
        public int CompletedCount(TaskKind kind) => _completed[(int)kind];

        /// <summary>Mean simulated minutes from posting to completion.</summary>
        public float AverageResponseMinutes(TaskKind kind) =>
            _completed[(int)kind] == 0 ? 0f : (float)(_responseHours[(int)kind] / _completed[(int)kind] * 60.0);
    }
}
