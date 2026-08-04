using System;
using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>Broad classification used for registry bucketing and queries.</summary>
    public enum EntityKind
    {
        Unknown = 0,
        Citizen = 1,
        Vehicle = 2,
        Robot = 3,
        PointOfInterest = 4,
        Infrastructure = 5
    }

    /// <summary>Stable, cheap, serialisable identity — safe to send to Python and back.</summary>
    [Serializable]
    public readonly struct EntityId : IEquatable<EntityId>
    {
        public static readonly EntityId None = default;

        static ulong _next;

        public readonly ulong Value;

        EntityId(ulong value) => Value = value;

        public static EntityId Next() => new EntityId(++_next);
        public static EntityId FromRaw(ulong value) => new EntityId(value);

        /// <summary>Test/determinism hook: resets the id sequence between runs.</summary>
        public static void ResetSequence() => _next = 0;

        public bool IsValid => Value != 0;

        public bool Equals(EntityId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is EntityId other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public static bool operator ==(EntityId a, EntityId b) => a.Value == b.Value;
        public static bool operator !=(EntityId a, EntityId b) => a.Value != b.Value;
        public override string ToString() => $"#{Value}";
    }

    /// <summary>
    /// Anything the simulation can reason about spatially: agents, robots, vehicles, POIs.
    /// Implemented by MonoBehaviours today; nothing here requires that.
    /// </summary>
    public interface ISimulationEntity
    {
        EntityId Id { get; }
        EntityKind Kind { get; }
        string DisplayName { get; }
        Vector3 Position { get; }
        bool IsActive { get; }
    }

    /// <summary>
    /// The authoritative index of everything in the world, bucketed by kind.
    ///
    /// v0.1 answers spatial queries with a linear scan of the relevant bucket, which is entirely
    /// adequate at prototype scale. The API is intentionally query-shaped (nearest / in-radius)
    /// rather than "give me the list", so a uniform spatial hash can replace the implementation
    /// without a single caller changing.
    /// </summary>
    public sealed class EntityRegistry
    {
        readonly Dictionary<EntityId, ISimulationEntity> _byId = new Dictionary<EntityId, ISimulationEntity>();
        readonly Dictionary<EntityKind, List<ISimulationEntity>> _byKind =
            new Dictionary<EntityKind, List<ISimulationEntity>>();
        readonly List<ISimulationEntity> _empty = new List<ISimulationEntity>(0);

        public int Count => _byId.Count;

        public event Action<ISimulationEntity> EntityRegistered;
        public event Action<ISimulationEntity> EntityUnregistered;

        public void Register(ISimulationEntity entity)
        {
            if (entity == null || !entity.Id.IsValid) return;
            if (!_byId.TryAdd(entity.Id, entity)) return;

            if (!_byKind.TryGetValue(entity.Kind, out List<ISimulationEntity> bucket))
            {
                bucket = new List<ISimulationEntity>();
                _byKind[entity.Kind] = bucket;
            }
            bucket.Add(entity);
            EntityRegistered?.Invoke(entity);
        }

        public void Unregister(ISimulationEntity entity)
        {
            if (entity == null || !_byId.Remove(entity.Id)) return;
            if (_byKind.TryGetValue(entity.Kind, out List<ISimulationEntity> bucket))
                bucket.Remove(entity);
            EntityUnregistered?.Invoke(entity);
        }

        public bool TryGet(EntityId id, out ISimulationEntity entity) => _byId.TryGetValue(id, out entity);

        public int CountOf(EntityKind kind) =>
            _byKind.TryGetValue(kind, out List<ISimulationEntity> bucket) ? bucket.Count : 0;

        public IReadOnlyList<ISimulationEntity> All(EntityKind kind) =>
            _byKind.TryGetValue(kind, out List<ISimulationEntity> bucket) ? bucket : _empty;

        /// <summary>Nearest active entity of a kind, optionally filtered. Returns null if none match.</summary>
        public ISimulationEntity FindNearest(EntityKind kind, Vector3 from, float maxDistance = float.MaxValue,
            Func<ISimulationEntity, bool> filter = null)
        {
            if (!_byKind.TryGetValue(kind, out List<ISimulationEntity> bucket)) return null;

            ISimulationEntity best = null;
            float bestSqr = maxDistance >= float.MaxValue ? float.MaxValue : maxDistance * maxDistance;

            for (int i = 0; i < bucket.Count; i++)
            {
                ISimulationEntity candidate = bucket[i];
                if (candidate == null || !candidate.IsActive) continue;
                if (filter != null && !filter(candidate)) continue;

                float sqr = (candidate.Position - from).sqrMagnitude;
                if (sqr >= bestSqr) continue;
                bestSqr = sqr;
                best = candidate;
            }
            return best;
        }

        /// <summary>Appends matching entities into <paramref name="results"/>; does not clear it.</summary>
        public void QueryRadius(EntityKind kind, Vector3 center, float radius, List<ISimulationEntity> results,
            Func<ISimulationEntity, bool> filter = null)
        {
            if (results == null) return;
            if (!_byKind.TryGetValue(kind, out List<ISimulationEntity> bucket)) return;

            float sqrRadius = radius * radius;
            for (int i = 0; i < bucket.Count; i++)
            {
                ISimulationEntity candidate = bucket[i];
                if (candidate == null || !candidate.IsActive) continue;
                if ((candidate.Position - center).sqrMagnitude > sqrRadius) continue;
                if (filter != null && !filter(candidate)) continue;
                results.Add(candidate);
            }
        }

        public void Clear()
        {
            _byId.Clear();
            _byKind.Clear();
        }
    }
}
