using System.Collections.Generic;
using NSWorld.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.Agents.Citizens
{
    /// <summary>
    /// Assembles a citizen from components at runtime.
    ///
    /// Built in code rather than from a prefab so Phase 1 has no art or asset dependency at all —
    /// and, more usefully, so the *composition* of an agent is written down explicitly and in one
    /// place. Assign <see cref="AgentDefinition.bodyPrefab"/> and the procedural body is replaced by
    /// a rigged character with no other change.
    /// </summary>
    public sealed class CitizenFactory
    {
        readonly Dictionary<Color, Material> _bodyMaterials = new Dictionary<Color, Material>();
        readonly Shader _shader;

        public CitizenFactory()
        {
            _shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        }

        public Agent Create(AgentDefinition definition, DailySchedule schedule, Vector3 position,
            Transform parent, string displayName, int variantIndex)
        {
            var root = new GameObject(displayName);
            root.transform.SetParent(parent, false);
            root.transform.position = position;

            NavMeshAgent navAgent = root.AddComponent<NavMeshAgent>();
            navAgent.radius = definition.radius;
            navAgent.height = definition.height;
            navAgent.speed = definition.walkSpeed;
            navAgent.angularSpeed = definition.angularSpeed;
            navAgent.acceleration = definition.acceleration;
            navAgent.stoppingDistance = 0.35f;
            navAgent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
            // Varied avoidance priorities break the symmetry that otherwise deadlocks two agents
            // trying to pass each other in a doorway.
            navAgent.avoidancePriority = 30 + variantIndex % 40;
            navAgent.autoBraking = true;

            var collider = root.AddComponent<CapsuleCollider>();
            collider.height = definition.height;
            collider.radius = definition.radius;
            collider.center = new Vector3(0f, definition.height * 0.5f, 0f);

            // The body must exist before locomotion is added: NavMeshLocomotion binds to the
            // ILocomotionAnimator on it during Awake, which AddComponent runs immediately.
            BuildBody(root.transform, definition, variantIndex);
            root.AddComponent<NavMeshLocomotion>();

            root.AddComponent<PointOfInterestSensor>();
            root.AddComponent<ProximitySensor>();
            root.AddComponent<UtilityDecisionProvider>();

            var brain = root.AddComponent<CitizenBrain>();
            brain.Schedule = schedule;

            Agent agent = root.AddComponent<Agent>();
            return agent;
        }

        void BuildBody(Transform root, AgentDefinition definition, int variantIndex)
        {
            var body = new GameObject("Body");
            body.transform.SetParent(root, false);
            body.transform.localPosition = Vector3.zero;
            body.AddComponent<PlaceholderBodyAnimator>();

            Color color = definition.bodyPalette != null && definition.bodyPalette.Length > 0
                ? definition.bodyPalette[Mathf.Abs(variantIndex) % definition.bodyPalette.Length]
                : new Color(0.3f, 0.4f, 0.6f);

            float height = definition.height;
            float radius = definition.radius;

            if (definition.bodyPrefab != null)
            {
                GameObject instance = Object.Instantiate(definition.bodyPrefab, body.transform);
                instance.transform.localPosition = Vector3.zero;
                return;
            }

            Torso(body.transform, "Torso", new Vector3(0f, height * 0.5f, 0f),
                new Vector3(radius * 1.9f, height * 0.42f, radius * 1.5f), Material(color));

            Torso(body.transform, "Legs", new Vector3(0f, height * 0.22f, 0f),
                new Vector3(radius * 1.6f, height * 0.24f, radius * 1.35f),
                Material(color * 0.55f));

            Torso(body.transform, "Head", new Vector3(0f, height * 0.9f, 0f),
                new Vector3(radius * 1.3f, radius * 1.35f, radius * 1.3f),
                Material(new Color(0.72f, 0.61f, 0.53f)));

            // A small emissive visor: unmistakably "near-future", and it makes agents readable at
            // night, when a plain body silhouette disappears entirely.
            Torso(body.transform, "Visor", new Vector3(0f, height * 0.93f, radius * 0.62f),
                new Vector3(radius * 1.1f, radius * 0.34f, radius * 0.25f),
                Material(new Color(0.25f, 0.85f, 1f), new Color(0.25f, 0.85f, 1f) * 2.4f));
        }

        static void Torso(Transform parent, string name, Vector3 localCenter, Vector3 size,
            Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            // Unity's capsule is 2 units tall at scale 1.
            go.transform.localScale = new Vector3(size.x, size.y * 0.5f, size.z);
            go.GetComponent<Renderer>().sharedMaterial = material;
            Object.DestroyImmediate(go.GetComponent<Collider>());
        }

        Material Material(Color color, Color? emission = null)
        {
            if (_bodyMaterials.TryGetValue(color, out Material cached)) return cached;

            var material = new Material(_shader) { name = $"Citizen_{ColorUtility.ToHtmlStringRGB(color)}" };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            else material.color = color;
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.24f);

            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                material.SetColor("_EmissionColor", emission.Value);
            }

            _bodyMaterials[color] = material;
            return material;
        }
    }
}
