using System;
using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.Navigation;
using UnityEngine;

namespace NSWorld.World
{
    /// <summary>
    /// Typed lookup over points of interest, layered on the entity registry.
    ///
    /// Selection is by *travel cost*, not straight-line distance, whenever navigation is available —
    /// the nearest shop across an unbridged road is not actually the nearest shop.
    /// </summary>
    [AddComponentMenu("NS World/World/POI Registry")]
    public sealed class PoiRegistry : MonoBehaviour, ISimulationSystem
    {
        [Tooltip("Beyond this radius a POI is not considered, to bound query cost.")]
        [SerializeField] float maxSearchRadius = 400f;

        readonly List<ISimulationEntity> _scratch = new List<ISimulationEntity>(64);

        SimulationContext _context;
        INavigationService _navigation;

        public int InitializationOrder => -50;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);
            context.TryGetService(out _navigation);
        }

        public void Shutdown() => _context = null;

        public int Count => _context?.World.Entities.CountOf(EntityKind.PointOfInterest) ?? 0;

        /// <summary>All POIs of a type. Allocates — use for setup, not per-tick queries.</summary>
        public List<PointOfInterest> FindAll(PoiType type)
        {
            var results = new List<PointOfInterest>();
            if (_context == null) return results;

            IReadOnlyList<ISimulationEntity> all = _context.World.Entities.All(EntityKind.PointOfInterest);
            for (int i = 0; i < all.Count; i++)
                if (all[i] is PointOfInterest poi && poi.Type == type) results.Add(poi);
            return results;
        }

        public PointOfInterest FindNearest(PoiType type, Vector3 from, Func<PointOfInterest, bool> filter = null)
        {
            ISimulationEntity match = _context?.World.Entities.FindNearest(
                EntityKind.PointOfInterest, from, maxSearchRadius,
                e => e is PointOfInterest poi && poi.Type == type && (filter == null || filter(poi)));
            return match as PointOfInterest;
        }

        /// <summary>
        /// Nearest open POI of a type with free capacity, ranked by actual path length when the
        /// navigation service is available.
        /// </summary>
        public PointOfInterest FindBest(PoiType type, Vector3 from, SimulationTime time, bool requireOpen = true)
        {
            if (_context == null) return null;

            _scratch.Clear();
            _context.World.Entities.QueryRadius(EntityKind.PointOfInterest, from, maxSearchRadius, _scratch,
                e => e is PointOfInterest poi &&
                     poi.Type == type &&
                     poi.HasSpace &&
                     (!requireOpen || poi.IsOpenAt(time)));

            PointOfInterest best = null;
            float bestCost = float.MaxValue;

            for (int i = 0; i < _scratch.Count; i++)
            {
                var poi = (PointOfInterest)_scratch[i];
                float cost = Vector3.Distance(from, poi.EntrancePosition);

                if (_navigation is { IsReady: true })
                {
                    float pathLength = _navigation.EstimatePathLength(from, poi.EntrancePosition);
                    if (pathLength < 0f) continue; // unreachable
                    cost = pathLength;
                }

                if (cost >= bestCost) continue;
                bestCost = cost;
                best = poi;
            }
            return best;
        }

        /// <summary>Deterministic pick used at spawn time to assign a home or a workplace.</summary>
        public PointOfInterest PickRandom(PoiType type, System.Random random)
        {
            List<PointOfInterest> candidates = FindAll(type);
            if (candidates.Count == 0) return null;
            return candidates[random.Next(candidates.Count)];
        }
    }
}
