using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents
{
    /// <summary>
    /// Perception. Sensors write into <see cref="AgentMemory"/>; goals and actions read memory, not
    /// the world. Keeping that boundary is what will make Phase 6's partial-observability and sensor
    /// noise a change to sensors alone.
    /// </summary>
    public interface ISensor
    {
        void Sense(AgentContext context, float deltaSeconds);
    }

    /// <summary>
    /// Notices nearby points of interest and remembers where they were.
    ///
    /// Agents already have perfect knowledge of their home and workplace — as people do — but
    /// everything else has to be seen to be used, which is why a citizen wandering a new block
    /// starts finding shops there.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Sensors/Point Of Interest Sensor")]
    public sealed class PointOfInterestSensor : MonoBehaviour, ISensor
    {
        [SerializeField] PoiType[] interests =
        {
            PoiType.Shop, PoiType.Park, PoiType.Plaza, PoiType.Residence, PoiType.Workplace
        };

        readonly List<ISimulationEntity> _buffer = new List<ISimulationEntity>(32);

        public void Sense(AgentContext context, float deltaSeconds)
        {
            if (context.Simulation == null) return;

            _buffer.Clear();
            float radius = context.Definition != null ? context.Definition.perceptionRadius : 25f;
            context.Simulation.World.Entities.QueryRadius(EntityKind.PointOfInterest,
                context.Position, radius, _buffer);

            for (int i = 0; i < _buffer.Count; i++)
            {
                if (_buffer[i] is not PointOfInterest poi) continue;
                if (!IsInterested(poi.Type)) continue;

                // Keyed by type so memory holds "the nearest shop I know of", not every shop ever
                // seen — bounded, and the freshest observation naturally wins.
                context.Memory.Remember($"poi:{poi.Type}", poi.Id, poi.EntrancePosition, context.Now);
            }
        }

        bool IsInterested(PoiType type)
        {
            for (int i = 0; i < interests.Length; i++)
                if (interests[i] == type) return true;
            return false;
        }
    }

    /// <summary>
    /// Counts nearby agents. Feeds social behaviour now; in Phase 3/4 the same data backs
    /// pedestrian avoidance and robot safety stops.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Sensors/Proximity Sensor")]
    public sealed class ProximitySensor : MonoBehaviour, ISensor
    {
        public const string NearbyAgentCountKey = "sense.nearbyAgents";

        [SerializeField] float radius = 8f;

        readonly List<ISimulationEntity> _buffer = new List<ISimulationEntity>(32);

        public void Sense(AgentContext context, float deltaSeconds)
        {
            if (context.Simulation == null) return;

            _buffer.Clear();
            EntityRegistry entities = context.Simulation.World.Entities;
            entities.QueryRadius(EntityKind.Citizen, context.Position, radius, _buffer);
            entities.QueryRadius(EntityKind.Robot, context.Position, radius, _buffer);

            // Exclude self.
            int count = Mathf.Max(0, _buffer.Count - 1);
            context.Set(NearbyAgentCountKey, count);
        }
    }
}
