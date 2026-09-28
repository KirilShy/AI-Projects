using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.Navigation;
using NSWorld.World;
using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.Robotics
{
    /// <summary>
    /// Assembles a robot: a NavMesh body on the pavements, the shared agent stack (locomotion, utility
    /// decisions, a <see cref="RobotBrain"/>), and a stylised model per role. Brand livery is white
    /// with a role accent — teal for cleaning, orange for delivery, safety yellow for repair — so the
    /// fleet reads at a glance from the orbit camera.
    /// </summary>
    public sealed class RobotFactory
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();
        readonly Shader _shader;

        public RobotFactory()
        {
            _shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        }

        public static AgentDefinition CreateDefinition(RobotRole role)
        {
            var definition = ScriptableObject.CreateInstance<AgentDefinition>();
            definition.name = $"Robot_{role}";
            definition.archetypeName = role switch
            {
                RobotRole.Cleaner => "Cleaner Bot",
                RobotRole.Delivery => "Delivery Bot",
                _ => "Repair Bot"
            };
            definition.kind = EntityKind.Robot;
            definition.walkSpeed = SpeedFor(role);
            definition.hurrySpeed = SpeedFor(role) * 1.3f;
            definition.radius = role == RobotRole.Repair ? 0.5f : 0.42f;
            definition.height = role == RobotRole.Repair ? 1.5f : 0.9f;
            definition.angularSpeed = 260f;
            definition.acceleration = 3f;
            definition.tickGroup = TickGroup.Fast;
            definition.reconsiderIntervalSeconds = 90f;
            definition.goalStickiness = 0.3f;
            definition.debugColor = role switch
            {
                RobotRole.Cleaner => new Color(0.1f, 0.8f, 0.75f),
                RobotRole.Delivery => new Color(1f, 0.55f, 0.1f),
                _ => new Color(1f, 0.85f, 0.1f)
            };
            definition.needs = new[]
            {
                new NeedConfig { need = NeedType.Battery, startValue = 0.9f, decayPerHour = 0.02f, urgentBelow = 0.22f, weight = 1f }
            };
            return definition;
        }

        public static float SpeedFor(RobotRole role) => role switch
        {
            RobotRole.Cleaner => 1.35f,
            RobotRole.Delivery => 2.1f,
            _ => 1.45f
        };

        public Agent Create(RobotRole role, AgentDefinition definition, Vector3 position, Transform parent,
            string name, int index)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = position;

            NavMeshAgent nav = root.AddComponent<NavMeshAgent>();
            nav.radius = definition.radius;
            nav.height = definition.height;
            nav.speed = definition.walkSpeed;
            nav.angularSpeed = definition.angularSpeed;
            nav.acceleration = definition.acceleration;
            nav.stoppingDistance = 0.3f;
            nav.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            // Robots give way to people: a higher number is a lower avoidance priority.
            nav.avoidancePriority = 80 + index % 15;

            var collider = root.AddComponent<CapsuleCollider>();
            collider.radius = definition.radius;
            collider.height = definition.height;
            collider.center = new Vector3(0f, definition.height * 0.5f, 0f);

            var bodyRoot = new GameObject("Body");
            bodyRoot.transform.SetParent(root.transform, false);
            RobotBody body = bodyRoot.AddComponent<RobotBody>();
            switch (role)
            {
                case RobotRole.Cleaner: BuildCleaner(bodyRoot.transform, body); break;
                case RobotRole.Delivery: BuildDelivery(bodyRoot.transform, body); break;
                default: BuildRepair(bodyRoot.transform, body); break;
            }
            // RobotBody.Awake ran before its parts existed; settle them into their idle state now.
            body.SetCargo(false);
            body.SetWorking(false);
            body.SetStatus(RobotStatus.Idle);

            // Locomotion after the body so it binds to the body's ILocomotionAnimator during Awake.
            root.AddComponent<NavMeshLocomotion>();
            root.AddComponent<UtilityDecisionProvider>();
            RobotBrain brain = root.AddComponent<RobotBrain>();
            brain.Configure(role, definition.walkSpeed);
            return root.AddComponent<Agent>();
        }

        // --------------------------------------------------------------------------------- models

        void BuildCleaner(Transform root, RobotBody body)
        {
            Material shell = Mat("White", new Color(0.93f, 0.94f, 0.95f), 0.1f, 0.7f);
            Material accent = Mat("Teal", new Color(0.05f, 0.62f, 0.62f), 0.2f, 0.6f);
            Material dark = Mat("Graphite", new Color(0.12f, 0.13f, 0.15f), 0.3f, 0.4f);

            Part(root, PrimitiveType.Cylinder, "Skirt", new Vector3(0f, 0.12f, 0f), new Vector3(0.9f, 0.1f, 0.9f), dark);
            Part(root, PrimitiveType.Cylinder, "Shell", new Vector3(0f, 0.34f, 0f), new Vector3(0.84f, 0.16f, 0.84f), shell);
            Part(root, PrimitiveType.Cylinder, "AccentBand", new Vector3(0f, 0.43f, 0f), new Vector3(0.86f, 0.03f, 0.86f), accent);
            Part(root, PrimitiveType.Sphere, "Dome", new Vector3(0f, 0.5f, -0.05f), new Vector3(0.62f, 0.3f, 0.62f), shell);

            body.StatusLight = Part(root, PrimitiveType.Cube, "StatusStrip", new Vector3(0f, 0.36f, 0.42f),
                new Vector3(0.36f, 0.06f, 0.03f), Glow("Status", Color.white, 3f)).GetComponent<Renderer>();
            Part(root, PrimitiveType.Cube, "Face", new Vector3(0f, 0.52f, 0.25f), new Vector3(0.3f, 0.1f, 0.05f),
                Glow("FaceTeal", new Color(0.2f, 0.9f, 0.9f), 2.5f));

            body.Beacon = Part(root, PrimitiveType.Cylinder, "Beacon", new Vector3(0f, 0.69f, -0.05f),
                new Vector3(0.12f, 0.05f, 0.12f), Glow("Beacon", new Color(1f, 0.55f, 0.08f), 0.4f)).GetComponent<Renderer>();

            var brushes = new List<Transform>();
            foreach (float side in new[] { -1f, 1f })
            {
                var pivot = new GameObject("Brush").transform;
                pivot.SetParent(root, false);
                pivot.localPosition = new Vector3(side * 0.3f, 0.04f, 0.33f);
                Part(pivot, PrimitiveType.Cylinder, "Disc", Vector3.zero, new Vector3(0.34f, 0.015f, 0.34f),
                    Mat("Bristle", new Color(0.95f, 0.75f, 0.15f), 0f, 0.2f));
                Part(pivot, PrimitiveType.Cube, "Spoke", new Vector3(0f, 0.02f, 0f), new Vector3(0.32f, 0.01f, 0.05f), dark);
                brushes.Add(pivot);
            }
            body.Brushes = brushes.ToArray();
        }

        void BuildDelivery(Transform root, RobotBody body)
        {
            Material shell = Mat("White", new Color(0.93f, 0.94f, 0.95f), 0.1f, 0.7f);
            Material accent = Mat("Orange", new Color(1f, 0.45f, 0.08f), 0.1f, 0.55f);
            Material dark = Mat("Graphite", new Color(0.12f, 0.13f, 0.15f), 0.3f, 0.4f);

            Part(root, PrimitiveType.Cube, "Chassis", new Vector3(0f, 0.22f, 0f), new Vector3(0.64f, 0.14f, 0.82f), dark);
            Part(root, PrimitiveType.Cube, "Hull", new Vector3(0f, 0.47f, 0f), new Vector3(0.6f, 0.38f, 0.78f), shell);
            Part(root, PrimitiveType.Cube, "Stripe", new Vector3(0f, 0.34f, 0f), new Vector3(0.61f, 0.05f, 0.79f), accent);

            // Lid hinged at the back edge; the factory offsets the lid mesh so it rotates about it.
            var hinge = new GameObject("LidHinge").transform;
            hinge.SetParent(root, false);
            hinge.localPosition = new Vector3(0f, 0.67f, -0.38f);
            Part(hinge, PrimitiveType.Cube, "Lid", new Vector3(0f, 0.02f, 0.38f), new Vector3(0.6f, 0.04f, 0.78f), shell);
            body.Lid = hinge;

            body.Cargo = Part(root, PrimitiveType.Cube, "Parcel", new Vector3(0f, 0.62f, 0f),
                new Vector3(0.36f, 0.22f, 0.4f), Mat("Cardboard", new Color(0.72f, 0.55f, 0.35f), 0f, 0.2f));

            body.StatusLight = Part(root, PrimitiveType.Cube, "Eyes", new Vector3(0f, 0.52f, 0.395f),
                new Vector3(0.34f, 0.08f, 0.02f), Glow("Status", Color.white, 3f)).GetComponent<Renderer>();

            Part(root, PrimitiveType.Cylinder, "FlagPole", new Vector3(-0.22f, 1.25f, -0.3f),
                new Vector3(0.02f, 0.6f, 0.02f), dark);
            Part(root, PrimitiveType.Cube, "Flag", new Vector3(-0.14f, 1.72f, -0.3f),
                new Vector3(0.16f, 0.12f, 0.01f), Glow("Flag", new Color(1f, 0.45f, 0.08f), 1.8f));

            body.WheelRadius = 0.11f;
            var wheels = new List<Transform>();
            foreach (float z in new[] { 0.3f, 0f, -0.3f })
            foreach (float side in new[] { -1f, 1f })
                wheels.Add(Wheel(root, new Vector3(side * 0.34f, 0.11f, z), 0.11f, 0.07f, dark));
            body.Wheels = wheels.ToArray();
        }

        void BuildRepair(Transform root, RobotBody body)
        {
            Material yellow = Mat("SafetyYellow", new Color(1f, 0.78f, 0.08f), 0.2f, 0.55f);
            Material dark = Mat("Graphite", new Color(0.12f, 0.13f, 0.15f), 0.3f, 0.4f);
            Material metal = Mat("Steel", new Color(0.62f, 0.64f, 0.67f), 0.85f, 0.6f);

            foreach (float side in new[] { -1f, 1f })
                Part(root, PrimitiveType.Cube, "Track", new Vector3(side * 0.34f, 0.16f, 0f),
                    new Vector3(0.22f, 0.3f, 1f), dark);
            Part(root, PrimitiveType.Cube, "Chassis", new Vector3(0f, 0.4f, 0f), new Vector3(0.66f, 0.3f, 0.9f), yellow);
            Part(root, PrimitiveType.Cube, "HazardStripe", new Vector3(0f, 0.4f, 0.455f),
                new Vector3(0.6f, 0.1f, 0.01f), Mat("Hazard", new Color(0.08f, 0.08f, 0.08f), 0f, 0.3f));
            Part(root, PrimitiveType.Cube, "Column", new Vector3(0f, 0.85f, -0.15f), new Vector3(0.34f, 0.6f, 0.34f), dark);
            Part(root, PrimitiveType.Cube, "Head", new Vector3(0f, 1.25f, -0.05f), new Vector3(0.5f, 0.28f, 0.42f), yellow);
            body.StatusLight = Part(root, PrimitiveType.Cube, "Visor", new Vector3(0f, 1.27f, 0.165f),
                new Vector3(0.38f, 0.08f, 0.02f), Glow("Status", Color.white, 3f)).GetComponent<Renderer>();
            body.Beacon = Part(root, PrimitiveType.Cylinder, "Beacon", new Vector3(0.16f, 1.44f, -0.12f),
                new Vector3(0.1f, 0.05f, 0.1f), Glow("Beacon", new Color(1f, 0.55f, 0.08f), 0.4f)).GetComponent<Renderer>();

            // Arm folded along the side for looks; the mast does the reaching.
            Part(root, PrimitiveType.Cube, "Arm", new Vector3(-0.3f, 0.95f, 0.15f), new Vector3(0.08f, 0.08f, 0.55f), metal)
                .transform.localRotation = Quaternion.Euler(-25f, 0f, 0f);

            // Telescoping mast: scaled by RobotBody from 0.25 m stowed to ~6.4 m at a lamp head.
            const float mastBase = 1.4f;
            body.MastBaseY = mastBase;
            body.Mast = Part(root, PrimitiveType.Cylinder, "Mast", new Vector3(0f, mastBase + 0.125f, -0.15f),
                new Vector3(0.09f, 0.125f, 0.09f), metal).transform;
            GameObject tool = Part(root, PrimitiveType.Cube, "Tool", new Vector3(0f, mastBase + 0.35f, -0.15f),
                new Vector3(0.22f, 0.14f, 0.22f), yellow);
            body.MastTool = tool.transform;
            body.SparkGlow = Part(tool.transform, PrimitiveType.Sphere, "SparkGlow", new Vector3(0f, 0.9f, 0f),
                new Vector3(0.6f, 0.6f, 0.6f), Glow("Spark", new Color(1f, 0.7f, 0.3f), 8f)).GetComponent<Renderer>();

            var sparkGo = new GameObject("SparkLight");
            sparkGo.transform.SetParent(tool.transform, false);
            sparkGo.transform.localPosition = new Vector3(0f, 0.3f, 0f);
            Light spark = sparkGo.AddComponent<Light>();
            spark.type = LightType.Point;
            spark.color = new Color(1f, 0.7f, 0.35f);
            spark.range = 7f;
            spark.shadows = LightShadows.None;
            body.Spark = spark;
        }

        // -------------------------------------------------------------------------------- helpers

        Transform Wheel(Transform parent, Vector3 position, float radius, float width, Material material)
        {
            var pivot = new GameObject("Wheel").transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = position;
            pivot.localRotation = Quaternion.Euler(0f, 0f, 90f);
            Part(pivot, PrimitiveType.Cylinder, "Tyre", Vector3.zero, new Vector3(radius * 2f, width * 0.5f, radius * 2f), material);
            Part(pivot, PrimitiveType.Cube, "Hub", new Vector3(0f, 0f, 0f), new Vector3(radius * 1.2f, width * 1.05f, radius * 0.4f),
                Mat("Hub", new Color(0.8f, 0.8f, 0.82f), 0.8f, 0.6f));
            return pivot;
        }

        static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 localPosition,
            Vector3 scale, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            Object.Destroy(go.GetComponent<Collider>());
            return go;
        }

        Material Mat(string key, Color color, float metallic, float smoothness)
        {
            if (_materials.TryGetValue(key, out Material cached)) return cached;
            var material = new Material(_shader) { name = $"Robot_{key}" };
            material.SetColor(BaseColorId, color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            _materials[key] = material;
            return material;
        }

        Material Glow(string key, Color color, float intensity)
        {
            string cacheKey = $"Glow_{key}";
            if (_materials.TryGetValue(cacheKey, out Material cached)) return cached;
            Material material = Mat(cacheKey, color, 0f, 0.6f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetColor(EmissionColorId, color * intensity);
            return material;
        }
    }
}
