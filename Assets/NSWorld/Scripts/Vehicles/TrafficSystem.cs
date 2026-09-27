using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.World.Generation;
using UnityEngine;

namespace NSWorld.Vehicles
{
    /// <summary>
    /// Owns road traffic: builds the lane graph from the generated district, spawns the fleet, chooses
    /// routes, and answers the questions every vehicle asks each frame — who is ahead of me, is someone
    /// on the crossing, is there room past this junction, is oncoming traffic clear for my left turn.
    ///
    /// Answering those centrally keeps <see cref="Vehicle"/> free of any knowledge of other vehicles,
    /// and gives one place to swap the linear scans for a spatial index if the fleet grows.
    /// </summary>
    [AddComponentMenu("NS World/Vehicles/Traffic System")]
    public sealed class TrafficSystem : MonoBehaviour, ISimulationSystem
    {
        const float RoadSurfaceY = 0.03f;

        [Tooltip("Overrides SimulationSettings.vehicleCount when set above zero.")]
        [SerializeField] int overrideCount;
        [Tooltip("Share of junction choices that go straight on rather than turning.")]
        [Range(0f, 1f)] [SerializeField] float straightBias = 0.5f;
        [Tooltip("Pedestrians and robots within this corridor ahead make a vehicle yield.")]
        [SerializeField] float yieldCorridorHalfWidth = 2.3f;

        readonly List<Vehicle> _vehicles = new List<Vehicle>();
        readonly List<ISimulationEntity> _nearby = new List<ISimulationEntity>();
        readonly Collider[] _overlaps = new Collider[24];
        readonly List<Lane> _candidates = new List<Lane>(4);

        SimulationContext _context;
        LaneGraph _graph;
        System.Random _random;

        // After the district (0), NavMesh bake and citizens (100).
        public int InitializationOrder => 110;

        public LaneGraph Graph => _graph;
        public IReadOnlyList<Vehicle> Vehicles => _vehicles;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);

            var district = context.GetService<CityDistrictGenerator>();
            if (district == null || district.Layout == null)
            {
                Debug.LogWarning("[NSWorld] TrafficSystem found no generated district — no traffic.");
                return;
            }

            _graph = LaneGraph.Build(district.Layout, district.Definition.crosswalkWidth, RoadSurfaceY);

            var settings = context.GetService<SimulationSettings>();
            int count = overrideCount > 0 ? overrideCount : settings != null ? settings.vehicleCount : 60;
            int seed = settings != null ? settings.seed : 0;
            _random = new System.Random(seed ^ 0x7A11);

            Spawn(count, seed);
        }

        public void Shutdown()
        {
            _vehicles.Clear();
            _context = null;
        }

        void Spawn(int count, int seed)
        {
            var factory = new VehicleFactory(seed ^ 0x3C9);
            var root = new GameObject("Vehicles").transform;
            root.SetParent(transform, false);

            // Each lane fills from its start; a cursor per lane keeps spawned cars from overlapping.
            var nextFree = new float[_graph.Lanes.Count];
            for (int i = 0; i < nextFree.Length; i++) nextFree[i] = 2f;

            for (int i = 0; i < count; i++)
            {
                VehicleType type = factory.RollType();
                var go = new GameObject($"{type}_{i:00}");
                go.transform.SetParent(root, false);
                VehicleBody body = factory.Build(go.transform, type);

                Lane lane = null;
                for (int attempt = 0; attempt < 24 && lane == null; attempt++)
                {
                    Lane candidate = _graph.Lanes[_random.Next(_graph.Lanes.Count)];
                    if (nextFree[candidate.Index] + body.Length < candidate.Length - 3f) lane = candidate;
                }
                if (lane == null)
                {
                    Destroy(go);
                    continue;
                }

                float distance = nextFree[lane.Index] + body.Length * 0.5f;
                nextFree[lane.Index] += body.Length + 6f + (float)_random.NextDouble() * 12f;

                var vehicle = go.AddComponent<Vehicle>();
                vehicle.Initialize(this, _context, body, factory.CruiseSpeedFor(type));
                vehicle.Place(lane, distance);
                _vehicles.Add(vehicle);
            }

            Debug.Log($"[NSWorld] Traffic: {_vehicles.Count} vehicles on {_graph.Lanes.Count} lanes, " +
                      $"{_graph.Nodes.Count} junctions.");
        }

        // ---------------------------------------------------------------------------------- routing

        public Lane ChooseNextLane(Lane lane)
        {
            _candidates.Clear();
            Lane straight = null;
            foreach (Lane next in lane.To.Outgoing)
            {
                if (next.To == lane.From) continue; // no U-turns
                _candidates.Add(next);
                if (LaneGraph.TurnOf(lane, next) == 0) straight = next;
            }

            if (_candidates.Count == 0) return lane.To.Outgoing.Count > 0 ? lane.To.Outgoing[0] : lane;
            if (straight != null && _random.NextDouble() < straightBias) return straight;
            return _candidates[_random.Next(_candidates.Count)];
        }

        public void JunctionPath(Lane from, Lane to, List<Vector3> points) =>
            LaneGraph.BuildJunctionPath(from, to, points);

        // ------------------------------------------------------------------------------ perception

        /// <summary>The nearest vehicle in this one's path: same-way traffic ahead, or crossing traffic
        /// occupying the junction.</summary>
        public bool FindLeader(Vehicle me, out float gap, out float leaderSpeed)
        {
            gap = float.PositiveInfinity;
            leaderSpeed = 0f;
            Vector3 forward = me.Forward;
            Vector3 right = LaneGraph.RightOf(forward);

            for (int i = 0; i < _vehicles.Count; i++)
            {
                Vehicle other = _vehicles[i];
                if (other == me) continue;

                Vector3 offset = other.Position - me.Position;
                float along = Vector3.Dot(offset, forward);
                if (along <= 0.5f || along > 55f) continue;

                float lateral = Mathf.Abs(Vector3.Dot(offset, right));
                float heading = Vector3.Dot(other.Forward, forward);

                bool sameWay = heading > 0.5f && lateral < 1.9f;
                // Crossing traffic only matters inside the junction. When both are in it, the lower id
                // has right of way — a tie-break, so two cars can never wait on each other forever.
                bool crossing = !sameWay && other.InJunction && lateral < 2.6f && along < 14f &&
                                (!me.InJunction || other.Id.Value < me.Id.Value);
                if (!sameWay && !crossing) continue;

                float g = along - me.HalfLength - other.HalfLength;
                if (g >= gap) continue;
                gap = g;
                leaderSpeed = sameWay ? other.Speed * heading : 0f;
            }
            return !float.IsPositiveInfinity(gap);
        }

        /// <summary>
        /// Distance to the nearest person, robot or operator standing in the vehicle's path; infinity
        /// if the way is clear. Pedestrians only reach the road on crossings, so this is how cars give
        /// way at zebras without any per-crossing logic.
        /// </summary>
        public float PedestrianAhead(Vehicle me)
        {
            Vector3 forward = me.Forward;
            Vector3 right = LaneGraph.RightOf(forward);
            Vector3 probe = me.Position + forward * (me.HalfLength + 7f);
            float best = float.PositiveInfinity;

            _nearby.Clear();
            _context.World.Entities.QueryRadius(EntityKind.Citizen, probe, 9f, _nearby);
            _context.World.Entities.QueryRadius(EntityKind.Robot, probe, 9f, _nearby);
            for (int i = 0; i < _nearby.Count; i++)
                Consider(_nearby[i].Position);

            // The operator in walk mode is a CharacterController, not a simulation entity.
            int hits = Physics.OverlapSphereNonAlloc(probe + Vector3.up, 8f, _overlaps);
            for (int i = 0; i < hits; i++)
                if (_overlaps[i] is CharacterController) Consider(_overlaps[i].transform.position);

            return best;

            void Consider(Vector3 position)
            {
                Vector3 offset = position - me.Position;
                float along = Vector3.Dot(offset, forward) - me.HalfLength;
                if (along < -0.5f || along > 14f) return;
                if (Mathf.Abs(Vector3.Dot(offset, right)) > yieldCorridorHalfWidth) return;
                best = Mathf.Min(best, Mathf.Max(0.05f, along - 1.5f));
            }
        }

        /// <summary>True when <paramref name="lane"/> has at least <paramref name="needed"/> metres free
        /// at its start, counting vehicles already committed to it through the junction.</summary>
        public bool HasRoomToEnter(Lane lane, float needed)
        {
            float firstRear = float.PositiveInfinity;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                Vehicle other = _vehicles[i];
                if (other.InJunction && other.NextLane == lane)
                    needed += other.Length + 2f;
                else if (!other.InJunction && other.CurrentLane == lane)
                    firstRear = Mathf.Min(firstRear, other.DistanceAlongLane - other.HalfLength);
            }
            return firstRear >= needed;
        }

        /// <summary>Moving traffic approaching or crossing the junction from the opposite direction.</summary>
        public bool OncomingTraffic(Lane myLane, float within)
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                Vehicle other = _vehicles[i];
                Lane lane = other.CurrentLane;
                if (lane == null || lane.To != myLane.To) continue;
                if (Vector3.Dot(lane.Direction, myLane.Direction) > -0.9f) continue;

                if (other.InJunction)
                {
                    if (other.NextLane != null && LaneGraph.TurnOf(lane, other.NextLane) >= 0) return true;
                    continue;
                }
                if (other.Speed > 1f && lane.Length - other.DistanceAlongLane < within) return true;
            }
            return false;
        }
    }
}
