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

        HumanBodyBuilder _humans;

        /// <summary>
        /// A person with a proper skeleton and a distance-driven walk cycle; see <see cref="HumanBodyBuilder"/>
        /// and <see cref="HumanGait"/>. A definition's body prefab, when set, replaces it.
        /// </summary>
        void BuildBody(Transform root, AgentDefinition definition, int variantIndex)
        {
            var body = new GameObject("Body");
            body.transform.SetParent(root, false);
            body.transform.localPosition = Vector3.zero;

            if (definition.bodyPrefab != null)
            {
                body.AddComponent<PlaceholderBodyAnimator>();
                GameObject instance = Object.Instantiate(definition.bodyPrefab, body.transform);
                instance.transform.localPosition = Vector3.zero;
                return;
            }

            if (TryBuildModel(body.transform, definition, variantIndex)) return;

            _humans ??= new HumanBodyBuilder(color => Material(color));
            HumanRig rig = _humans.Build(body.transform, new System.Random(variantIndex * 7919 + 17), definition.height);
            body.AddComponent<HumanGait>().Bind(rig);
        }

        // Quaternius "Ultimate Modular Men" characters (CC0) in Resources/People, authored in
        // metres at about 1.86 m tall (see CharacterModelImporter).
        static readonly string[] ModelNames = { "Casual", "Formal", "Suit", "Worker", "Punk" };
        const float ModelHeight = 1.86f;
        static GameObject[] _models;

        static bool TryBuildModel(Transform body, AgentDefinition definition, int variantIndex)
        {
            if (_models == null)
            {
                var loaded = new List<GameObject>(ModelNames.Length);
                foreach (string name in ModelNames)
                {
                    var model = Resources.Load<GameObject>("People/" + name);
                    if (model != null) loaded.Add(model);
                }
                _models = loaded.ToArray();
            }
            if (_models.Length == 0) return false;

            var random = new System.Random(variantIndex * 7919 + 17);
            GameObject prefab = _models[random.Next(_models.Length)];
            GameObject instance = Object.Instantiate(prefab, body, false);
            instance.name = "Model";
            float height = definition.height * (0.92f + (float)random.NextDouble() * 0.14f);
            instance.transform.localScale = prefab.transform.localScale * (height / ModelHeight);
            instance.transform.localPosition = Vector3.zero;
            // The models face -Z; agents walk along +Z.
            instance.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * prefab.transform.localRotation;

            var animation = instance.GetComponentInChildren<Animation>();
            if (animation == null) return true;
            animation.cullingType = AnimationCullingType.BasedOnRenderers;
            body.gameObject.AddComponent<CharacterAnimator>().Bind(animation);
            return true;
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
