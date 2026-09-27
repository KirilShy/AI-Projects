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

        static readonly Color[] SkinTones =
        {
            new Color(0.96f, 0.80f, 0.69f), new Color(0.90f, 0.72f, 0.58f), new Color(0.78f, 0.57f, 0.42f),
            new Color(0.63f, 0.44f, 0.31f), new Color(0.45f, 0.30f, 0.21f), new Color(0.33f, 0.22f, 0.16f)
        };

        static readonly Color[] HairColours =
        {
            new Color(0.08f, 0.06f, 0.05f), new Color(0.22f, 0.14f, 0.08f), new Color(0.45f, 0.30f, 0.16f),
            new Color(0.78f, 0.62f, 0.36f), new Color(0.62f, 0.62f, 0.64f), new Color(0.55f, 0.18f, 0.08f)
        };

        static readonly Color[] TrouserColours =
        {
            new Color(0.16f, 0.22f, 0.38f), new Color(0.10f, 0.10f, 0.12f), new Color(0.62f, 0.56f, 0.44f),
            new Color(0.34f, 0.35f, 0.38f), new Color(0.22f, 0.28f, 0.22f)
        };

        /// <summary>
        /// A stylised person: legs and arms on hip and shoulder pivots so the animator can swing them,
        /// a torso, a head with hair, and shoes. Varied skin tone, hair, clothing and height so a crowd
        /// reads as many people rather than one person copied.
        /// </summary>
        void BuildBody(Transform root, AgentDefinition definition, int variantIndex)
        {
            var body = new GameObject("Body");
            body.transform.SetParent(root, false);
            body.transform.localPosition = Vector3.zero;
            var animator = body.AddComponent<PlaceholderBodyAnimator>();

            if (definition.bodyPrefab != null)
            {
                GameObject instance = Object.Instantiate(definition.bodyPrefab, body.transform);
                instance.transform.localPosition = Vector3.zero;
                return;
            }

            var random = new System.Random(variantIndex * 7919 + 17);
            Color shirt = definition.bodyPalette != null && definition.bodyPalette.Length > 0
                ? definition.bodyPalette[random.Next(definition.bodyPalette.Length)]
                : new Color(0.3f, 0.4f, 0.6f);
            // Brighten and vary the palette a little so clothing is not all the same five swatches.
            shirt = Color.Lerp(shirt, new Color((float)random.NextDouble(), (float)random.NextDouble(),
                (float)random.NextDouble()), 0.35f);
            Color skin = SkinTones[random.Next(SkinTones.Length)];
            Color hair = HairColours[random.Next(HairColours.Length)];
            Color trousers = TrouserColours[random.Next(TrouserColours.Length)];
            Material shoeMaterial = Material(new Color(0.08f, 0.08f, 0.09f));

            float h = definition.height * (0.9f + (float)random.NextDouble() * 0.16f);
            float hip = h * 0.52f;
            float shoulder = h * 0.81f;
            float legLength = hip - 0.06f;
            float armLength = h * 0.37f;

            Transform Limb(string name, Vector3 pivot, float length, float thickness, Material material)
            {
                var joint = new GameObject(name).transform;
                joint.SetParent(body.transform, false);
                joint.localPosition = pivot;
                Capsule(joint, "Mesh", new Vector3(0f, -length * 0.5f, 0f),
                    new Vector3(thickness, length, thickness), material);
                return joint;
            }

            Material trouserMaterial = Material(trousers);
            animator.LeftLeg = Limb("LeftLeg", new Vector3(-0.1f, hip, 0f), legLength, 0.15f, trouserMaterial);
            animator.RightLeg = Limb("RightLeg", new Vector3(0.1f, hip, 0f), legLength, 0.15f, trouserMaterial);
            foreach (Transform leg in new[] { animator.LeftLeg, animator.RightLeg })
            {
                GameObject shoe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                shoe.name = "Shoe";
                shoe.transform.SetParent(leg, false);
                shoe.transform.localPosition = new Vector3(0f, -legLength + 0.02f, 0.05f);
                shoe.transform.localScale = new Vector3(0.12f, 0.08f, 0.26f);
                shoe.GetComponent<Renderer>().sharedMaterial = shoeMaterial;
                Object.DestroyImmediate(shoe.GetComponent<Collider>());
            }

            Material shirtMaterial = Material(shirt);
            Capsule(body.transform, "Torso", new Vector3(0f, (hip + shoulder) * 0.5f + 0.02f, 0f),
                new Vector3(0.38f, shoulder - hip + 0.22f, 0.24f), shirtMaterial);

            animator.LeftArm = Limb("LeftArm", new Vector3(-0.23f, shoulder, 0f), armLength, 0.1f, shirtMaterial);
            animator.RightArm = Limb("RightArm", new Vector3(0.23f, shoulder, 0f), armLength, 0.1f, shirtMaterial);
            Material skinMaterial = Material(skin);
            foreach (Transform arm in new[] { animator.LeftArm, animator.RightArm })
                Sphere(arm, "Hand", new Vector3(0f, -armLength - 0.02f, 0f), 0.09f, skinMaterial);

            Sphere(body.transform, "Neck", new Vector3(0f, shoulder + 0.05f, 0f), 0.11f, skinMaterial);
            float headY = shoulder + 0.17f;
            Sphere(body.transform, "Head", new Vector3(0f, headY, 0f), 0.23f, skinMaterial);

            // Hair: a cap of the head sphere, sometimes longer at the back.
            Material hairMaterial = Material(hair);
            Sphere(body.transform, "Hair", new Vector3(0f, headY + 0.035f, -0.02f), 0.245f, hairMaterial)
                .transform.localScale = new Vector3(0.245f, 0.2f, 0.25f);
            if (random.NextDouble() < 0.4)
                Capsule(body.transform, "LongHair", new Vector3(0f, headY - 0.08f, -0.08f),
                    new Vector3(0.2f, 0.28f, 0.1f), hairMaterial);

            // A small emissive visor on some: unmistakably near-future, and readable at night.
            if (random.NextDouble() < 0.3)
            {
                Color glow = new Color(0.25f, 0.85f, 1f);
                GameObject visor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                visor.name = "Visor";
                visor.transform.SetParent(body.transform, false);
                visor.transform.localPosition = new Vector3(0f, headY + 0.02f, 0.105f);
                visor.transform.localScale = new Vector3(0.18f, 0.045f, 0.03f);
                visor.GetComponent<Renderer>().sharedMaterial = Material(glow, glow * 2.4f);
                Object.DestroyImmediate(visor.GetComponent<Collider>());
            }
        }

        static void Capsule(Transform parent, string name, Vector3 localCenter, Vector3 size, Material material)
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

        static GameObject Sphere(Transform parent, string name, Vector3 localCenter, float diameter, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            go.transform.localScale = Vector3.one * diameter;
            go.GetComponent<Renderer>().sharedMaterial = material;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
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
