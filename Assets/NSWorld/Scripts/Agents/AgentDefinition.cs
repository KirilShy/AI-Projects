using NSWorld.Core;
using UnityEngine;

namespace NSWorld.Agents
{
    /// <summary>
    /// An agent archetype: how fast it moves, how often it thinks, how far it perceives, what
    /// drives it, and whether it defers to an external AI service.
    ///
    /// Archetype data lives in an asset so that "office worker", "night-shift cleaner" and
    /// "delivery robot" are content decisions, not classes.
    /// </summary>
    [CreateAssetMenu(menuName = "NS World/Agent Definition", fileName = "AgentDefinition")]
    public sealed class AgentDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string archetypeName = "Citizen";
        public EntityKind kind = EntityKind.Citizen;
        public Color debugColor = new Color(0.3f, 0.7f, 1f);

        [Header("Movement")]
        [Range(0.5f, 12f)] public float walkSpeed = 1.4f;
        [Range(0.5f, 14f)] public float hurrySpeed = 2.6f;
        [Range(30f, 720f)] public float angularSpeed = 220f;
        [Range(0.5f, 20f)] public float acceleration = 6f;
        [Range(0.15f, 1.5f)] public float radius = 0.32f;
        [Range(0.5f, 3f)] public float height = 1.8f;

        [Header("Cognition")]
        public TickGroup tickGroup = TickGroup.Normal;
        [Tooltip("Simulated seconds between goal re-evaluations while an action is still running.")]
        [Range(0.5f, 600f)] public float reconsiderIntervalSeconds = 20f;
        [Tooltip("Score bonus for the goal already being pursued. Prevents oscillation.")]
        [Range(0f, 1f)] public float goalStickiness = 0.18f;
        [Range(2f, 120f)] public float perceptionRadius = 26f;
        [Range(8, 128)] public int memoryCapacity = 48;

        [Header("Needs")]
        public NeedConfig[] needs =
        {
            new NeedConfig { need = World.NeedType.Energy, startValue = 0.85f, decayPerHour = 0.055f, urgentBelow = 0.3f, weight = 1.4f },
            new NeedConfig { need = World.NeedType.Hunger, startValue = 0.8f, decayPerHour = 0.09f, urgentBelow = 0.35f, weight = 1.2f },
            new NeedConfig { need = World.NeedType.Social, startValue = 0.7f, decayPerHour = 0.05f, urgentBelow = 0.25f, weight = 0.6f },
            new NeedConfig { need = World.NeedType.Recreation, startValue = 0.7f, decayPerHour = 0.06f, urgentBelow = 0.25f, weight = 0.7f }
        };

        [Header("AI integration")]
        [Tooltip("Consult the Python decision service when it is available, falling back to local AI.")]
        public bool useRemoteDecisions;
        [Tooltip("Simulated seconds between observations sent to the remote service.")]
        [Range(1f, 300f)] public float remoteObservationIntervalSeconds = 15f;

        [Header("Visuals (Phase 1 placeholder)")]
        [Tooltip("Leave empty to build a procedural stand-in body.")]
        public GameObject bodyPrefab;
        public Color[] bodyPalette =
        {
            new Color(0.24f, 0.36f, 0.55f),
            new Color(0.55f, 0.28f, 0.30f),
            new Color(0.30f, 0.45f, 0.36f),
            new Color(0.42f, 0.38f, 0.52f),
            new Color(0.20f, 0.22f, 0.26f)
        };
    }
}
