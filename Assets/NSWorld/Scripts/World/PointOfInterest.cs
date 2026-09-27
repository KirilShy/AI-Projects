using System;
using NSWorld.Core;
using UnityEngine;
// Newer Unity 6 releases also define UnityEngine.EntityId; ours is the simulation identity.
using EntityId = NSWorld.Core.EntityId;

namespace NSWorld.World
{
    /// <summary>
    /// What a place affords an agent. Agents reason about affordances, not about specific buildings:
    /// "I need somewhere to eat" resolves to the nearest open <see cref="PoiType.Shop"/>.
    /// </summary>
    public enum PoiType
    {
        None = 0,
        Residence = 1,
        Workplace = 2,
        Shop = 3,
        Park = 4,
        Plaza = 5,
        TransitStop = 6,
        ChargingDock = 7,   // Phase 4 — robots
        WasteBin = 8,       // Phase 4 — cleaner tasks
        DeliveryPoint = 9   // Phase 4 — delivery targets
    }

    /// <summary>Need restoration offered by a place while an agent occupies it.</summary>
    [Serializable]
    public struct NeedAffordance
    {
        public NeedType need;
        [Tooltip("Need units restored per simulated hour spent here (needs are 0..1).")]
        public float restorePerHour;
    }

    /// <summary>
    /// A destination in the world. Registered as a first-class entity so any agent — citizen,
    /// robot or vehicle — can discover it through the same registry query.
    /// </summary>
    [AddComponentMenu("NS World/World/Point Of Interest")]
    public sealed class PointOfInterest : MonoBehaviour, ISimulationEntity
    {
        [SerializeField] string displayName = "POI";
        [SerializeField] PoiType type = PoiType.Shop;

        [Header("Access")]
        [Tooltip("Where agents actually stand. Falls back to this transform when unset.")]
        [SerializeField] Transform entrance;
        [Min(0)] [SerializeField] int capacity = 8;

        [Header("Opening hours (24h). Equal values mean always open.")]
        [Range(0f, 24f)] [SerializeField] float opensAt;
        [Range(0f, 24f)] [SerializeField] float closesAt;

        [Header("Affordances")]
        [SerializeField] NeedAffordance[] affordances = Array.Empty<NeedAffordance>();

        SimulationContext _context;

        public EntityId Id { get; private set; }
        public EntityKind Kind => EntityKind.PointOfInterest;
        public string DisplayName => displayName;
        public Vector3 Position => transform.position;
        public bool IsActive => isActiveAndEnabled;

        public PoiType Type => type;
        public int Capacity => capacity;
        public int Occupancy { get; private set; }
        public bool HasSpace => capacity <= 0 || Occupancy < capacity;
        public Vector3 EntrancePosition => entrance != null ? entrance.position : transform.position;
        public NeedAffordance[] Affordances => affordances;

        public void Configure(string name, PoiType poiType, Vector3 entrancePosition, int poiCapacity,
            float opens, float closes, NeedAffordance[] poiAffordances)
        {
            displayName = name;
            type = poiType;
            capacity = poiCapacity;
            opensAt = opens;
            closesAt = closes;
            affordances = poiAffordances ?? Array.Empty<NeedAffordance>();

            if (entrance == null)
            {
                var go = new GameObject("Entrance");
                go.transform.SetParent(transform, false);
                entrance = go.transform;
            }
            entrance.position = entrancePosition;
        }

        /// <summary>
        /// Explicit registration, called by the district generator the moment a POI is created so
        /// that systems initialising later in the same frame can already query it. Hand-placed POIs
        /// fall back to registering themselves in Start().
        /// </summary>
        public void Register(SimulationContext context)
        {
            if (_context != null || context == null) return;
            _context = context;
            Id = EntityId.Next();
            _context.World.Entities.Register(this);
        }

        void Start() => Register(SimulationContext.Current);

        void OnDestroy()
        {
            _context?.World.Entities.Unregister(this);
            _context = null;
        }

        public bool IsOpenAt(SimulationTime time) =>
            Mathf.Approximately(opensAt, closesAt) || time.IsWithin(opensAt, closesAt);

        /// <summary>Reserves a slot. Agents must pair this with <see cref="Release"/> in action cleanup.</summary>
        public bool TryOccupy()
        {
            if (!HasSpace) return false;
            Occupancy++;
            return true;
        }

        public void Release()
        {
            if (Occupancy > 0) Occupancy--;
        }

        /// <summary>Need units per simulated hour this place restores for the given need.</summary>
        public float GetRestoreRate(NeedType need)
        {
            for (int i = 0; i < affordances.Length; i++)
                if (affordances[i].need == need) return affordances[i].restorePerHour;
            return 0f;
        }

        public bool Satisfies(NeedType need) => GetRestoreRate(need) > 0f;

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.6f);
            Gizmos.DrawWireSphere(transform.position, 1.2f);
            if (entrance != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(transform.position, entrance.position);
                Gizmos.DrawWireCube(entrance.position, Vector3.one * 0.6f);
            }
        }
    }
}
