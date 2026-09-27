using System.Collections.Generic;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Vehicles
{
    public enum VehicleType
    {
        Sedan = 0,
        Hatchback = 1,
        Suv = 2,
        Taxi = 3,
        Van = 4,
        Bus = 5,
        Truck = 6
    }

    /// <summary>What the factory hands back: the parts the <see cref="Vehicle"/> animates.</summary>
    public readonly struct VehicleBody
    {
        public readonly VehicleType Type;
        public readonly float Length;
        public readonly Transform[] Wheels;
        public readonly float WheelRadius;
        public readonly Renderer[] BrakeLights;

        public VehicleBody(VehicleType type, float length, Transform[] wheels, float wheelRadius,
            Renderer[] brakeLights)
        {
            Type = type;
            Length = length;
            Wheels = wheels;
            WheelRadius = wheelRadius;
            BrakeLights = brakeLights;
        }
    }

    /// <summary>
    /// Builds stylised, low-poly vehicles from parts — body shell, tapered glass cabin, bumpers, lamps
    /// and wheels — in proportions taken from real cars, so silhouettes read correctly at a glance.
    /// </summary>
    public sealed class VehicleFactory
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        static readonly Color[] PaintPalette =
        {
            new Color(0.92f, 0.92f, 0.92f), new Color(0.92f, 0.92f, 0.92f), new Color(0.06f, 0.06f, 0.07f),
            new Color(0.06f, 0.06f, 0.07f), new Color(0.62f, 0.63f, 0.66f), new Color(0.62f, 0.63f, 0.66f),
            new Color(0.34f, 0.35f, 0.38f), new Color(0.62f, 0.06f, 0.07f), new Color(0.10f, 0.22f, 0.55f),
            new Color(0.10f, 0.30f, 0.20f), new Color(0.90f, 0.40f, 0.10f), new Color(0.10f, 0.45f, 0.50f),
            new Color(0.75f, 0.68f, 0.55f)
        };

        static readonly Color[] BusPalette =
        {
            new Color(0.08f, 0.42f, 0.62f), new Color(0.78f, 0.12f, 0.14f), new Color(0.12f, 0.55f, 0.35f)
        };

        readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();
        readonly Dictionary<string, Mesh> _meshes = new Dictionary<string, Mesh>();
        readonly Shader _shader;
        readonly System.Random _random;

        public VehicleFactory(int seed)
        {
            _shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _random = new System.Random(seed);
        }

        public VehicleType RollType()
        {
            double roll = _random.NextDouble();
            return roll < 0.34 ? VehicleType.Sedan
                : roll < 0.54 ? VehicleType.Hatchback
                : roll < 0.72 ? VehicleType.Suv
                : roll < 0.82 ? VehicleType.Taxi
                : roll < 0.92 ? VehicleType.Van
                : roll < 0.96 ? VehicleType.Bus
                : VehicleType.Truck;
        }

        public float CruiseSpeedFor(VehicleType type)
        {
            float jitter = (float)_random.NextDouble() * 2.2f;
            return type switch
            {
                VehicleType.Bus => 8.5f + jitter * 0.5f,
                VehicleType.Truck => 9.5f + jitter * 0.5f,
                _ => 11f + jitter
            };
        }

        public VehicleBody Build(Transform root, VehicleType type)
        {
            var body = new GameObject("Body").transform;
            body.SetParent(root, false);

            VehicleBody? model = TryBuildModel(root, body, type);
            if (model.HasValue) return model.Value;

            Color paint = PaintPalette[_random.Next(PaintPalette.Length)];
            return type switch
            {
                VehicleType.Hatchback => BuildCar(root, body, type, paint, 3.95f, 1.78f, 0.64f, 0.28f, 2.3f, 1.6f, 0.56f, -0.35f, 0.32f),
                VehicleType.Suv => BuildCar(root, body, type, paint, 4.8f, 1.98f, 0.86f, 0.36f, 2.9f, 2.3f, 0.7f, -0.3f, 0.38f),
                VehicleType.Taxi => BuildTaxi(root, body),
                VehicleType.Van => BuildVan(root, body, paint),
                VehicleType.Bus => BuildBus(root, body),
                VehicleType.Truck => BuildTruck(root, body, paint),
                _ => BuildCar(root, body, type, paint, 4.6f, 1.85f, 0.62f, 0.28f, 2.5f, 1.5f, 0.52f, -0.2f, 0.33f)
            };
        }

        // -------------------------------------------------------------------------- model vehicles

        // Kenney Car Kit models (CC0) in Resources/Cars. Each type draws from a few models so traffic
        // mixes in police cars, ambulances, delivery vans and bin lorries. Buses have no model and
        // keep the built one.
        static readonly Dictionary<VehicleType, string[]> ModelNames = new Dictionary<VehicleType, string[]>
        {
            { VehicleType.Sedan, new[] { "sedan", "sedan", "sedan-sports", "police" } },
            { VehicleType.Hatchback, new[] { "hatchback-sports" } },
            { VehicleType.Suv, new[] { "suv", "suv-luxury" } },
            { VehicleType.Taxi, new[] { "taxi" } },
            { VehicleType.Van, new[] { "van", "van", "delivery", "ambulance" } },
            { VehicleType.Truck, new[] { "truck", "truck-flat", "garbage-truck", "firetruck" } }
        };

        // Footprint the traffic model plans with (length, width), matching the built vehicles.
        static readonly Dictionary<VehicleType, Vector2> Footprints = new Dictionary<VehicleType, Vector2>
        {
            { VehicleType.Sedan, new Vector2(4.6f, 1.85f) },
            { VehicleType.Hatchback, new Vector2(3.95f, 1.78f) },
            { VehicleType.Suv, new Vector2(4.8f, 1.98f) },
            { VehicleType.Taxi, new Vector2(4.6f, 1.85f) },
            { VehicleType.Van, new Vector2(5.1f, 2f) },
            { VehicleType.Truck, new Vector2(7.2f, 2.3f) }
        };

        static readonly Dictionary<string, GameObject> Models = new Dictionary<string, GameObject>();

        static GameObject LoadModel(string name)
        {
            if (!Models.TryGetValue(name, out GameObject prefab))
                Models[name] = prefab = Resources.Load<GameObject>("Cars/" + name);
            return prefab;
        }

        VehicleBody? TryBuildModel(Transform root, Transform body, VehicleType type)
        {
            if (!ModelNames.TryGetValue(type, out string[] names)) return null;
            GameObject prefab = LoadModel(names[_random.Next(names.Length)]);
            if (prefab == null) return null;

            GameObject model = Object.Instantiate(prefab, body, false);
            model.name = "Model";
            Bounds bounds = LocalBounds(model.transform);

            // Stretch to the planned footprint; height follows width so the chunky kit proportions
            // stay close to a real car's.
            Vector2 footprint = Footprints[type];
            float sx = footprint.y / bounds.size.x, sz = footprint.x / bounds.size.z, sy = sx * 1.05f;
            model.transform.localScale = new Vector3(sx, sy, sz);
            model.transform.localPosition = new Vector3(-bounds.center.x * sx, -bounds.min.y * sy, -bounds.center.z * sz);

            // Wheels are lifted out of the stretched model into pivots the Vehicle spins, scaled
            // uniformly so they stay round.
            var wheelParts = new List<Transform>(4);
            foreach (Transform child in model.transform)
                if (child.name.StartsWith("wheel")) wheelParts.Add(child);

            var wheels = new List<Transform>(wheelParts.Count);
            float radius = 0.3f;
            Quaternion pivotRotation = Quaternion.Euler(0f, 0f, 90f);
            foreach (Transform wheel in wheelParts)
            {
                radius = (wheel.localPosition.y - bounds.min.y) * sy;
                var pivot = new GameObject("Wheel").transform;
                pivot.SetParent(body, false);
                pivot.localPosition = model.transform.localPosition + Vector3.Scale(wheel.localPosition, model.transform.localScale);
                pivot.localRotation = pivotRotation;

                Quaternion original = wheel.localRotation;
                Vector3 scale = wheel.localScale * sy;
                wheel.SetParent(pivot, false);
                wheel.localPosition = Vector3.zero;
                wheel.localRotation = Quaternion.Inverse(pivotRotation) * original;
                wheel.localScale = scale;
                wheels.Add(pivot);
            }

            float height = bounds.size.y * sy;
            AddHeadlights(body, footprint.y * 0.9f, footprint.x, height * 0.36f);
            Renderer[] brakes = AddTaillights(body, footprint.y * 0.9f, footprint.x, height * 0.4f);
            AddCollider(root, new Vector3(footprint.y, height, footprint.x));
            return new VehicleBody(type, footprint.x, wheels.ToArray(), radius, brakes);
        }

        static Bounds LocalBounds(Transform model)
        {
            Matrix4x4 toModel = model.worldToLocalMatrix;
            bool any = false;
            var bounds = new Bounds();
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                Matrix4x4 m = toModel * filter.transform.localToWorldMatrix;
                Bounds mb = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                    else bounds.Encapsulate(p);
                }
            }
            return bounds;
        }

        // ------------------------------------------------------------------------------ vehicles

        VehicleBody BuildCar(Transform root, Transform body, VehicleType type, Color paint, float length,
            float width, float bodyHeight, float clearance, float cabinBottom, float cabinTop,
            float cabinHeight, float cabinOffset, float wheelRadius)
        {
            Material paintMaterial = Paint(paint);
            float bodyY = clearance + bodyHeight * 0.5f;

            Box(body, "Shell", new Vector3(0f, bodyY, 0f), new Vector3(width, bodyHeight, length), paintMaterial);

            float cabinY = clearance + bodyHeight;
            Part(body, "Cabin", TaperedBox(width * 0.9f, cabinBottom, width * 0.76f, cabinTop, cabinHeight, -0.1f),
                new Vector3(0f, cabinY, cabinOffset), Glass());
            Box(body, "Roof", new Vector3(0f, cabinY + cabinHeight + 0.03f, cabinOffset - 0.1f),
                new Vector3(width * 0.78f, 0.07f, cabinTop * 0.98f), paintMaterial);

            AddBumpers(body, width, length, clearance);
            AddHeadlights(body, width, length, clearance + bodyHeight * 0.7f);
            Renderer[] brakes = AddTaillights(body, width, length, clearance + bodyHeight * 0.72f);
            Transform[] wheels = AddWheels(body, width, wheelRadius, length * 0.5f - wheelRadius * 2.4f,
                -(length * 0.5f - wheelRadius * 2.4f));

            AddCollider(root, new Vector3(width, clearance + bodyHeight + cabinHeight, length));
            return new VehicleBody(type, length, wheels, wheelRadius, brakes);
        }

        VehicleBody BuildTaxi(Transform root, Transform body)
        {
            VehicleBody car = BuildCar(root, body, VehicleType.Taxi, new Color(0.98f, 0.76f, 0.1f),
                4.6f, 1.85f, 0.62f, 0.28f, 2.5f, 1.5f, 0.52f, -0.2f, 0.33f);
            Box(body, "TaxiSign", new Vector3(0f, 0.28f + 0.62f + 0.52f + 0.17f, -0.3f),
                new Vector3(0.62f, 0.2f, 0.26f), Glow("TaxiSign", new Color(1f, 0.85f, 0.4f), 3.5f, 0.5f));
            return car;
        }

        VehicleBody BuildVan(Transform root, Transform body, Color paint)
        {
            const float length = 5.1f, width = 2f, clearance = 0.32f, height = 1.9f, wheelRadius = 0.37f;
            Material paintMaterial = Paint(paint);

            Box(body, "Shell", new Vector3(0f, clearance + height * 0.5f, -0.25f),
                new Vector3(width, height, length - 0.5f), paintMaterial);
            Part(body, "Nose", TaperedBox(width, 0.9f, width * 0.96f, 0.35f, 1.1f, -0.25f),
                new Vector3(0f, clearance, length * 0.5f - 0.45f), paintMaterial);
            Box(body, "Windscreen", new Vector3(0f, clearance + 1.45f, length * 0.5f - 0.52f),
                new Vector3(width * 0.9f, 0.62f, 0.05f), Glass());
            Box(body, "SideWindows", new Vector3(0f, clearance + 1.45f, length * 0.5f - 1.3f),
                new Vector3(width * 1.005f, 0.55f, 1.2f), Glass());

            AddBumpers(body, width, length, clearance);
            AddHeadlights(body, width, length, clearance + 0.75f);
            Renderer[] brakes = AddTaillights(body, width, length, clearance + 0.9f);
            Transform[] wheels = AddWheels(body, width, wheelRadius, length * 0.5f - 1f, -(length * 0.5f - 0.95f));

            AddCollider(root, new Vector3(width, clearance + height, length));
            return new VehicleBody(VehicleType.Van, length, wheels, wheelRadius, brakes);
        }

        VehicleBody BuildBus(Transform root, Transform body)
        {
            const float length = 11.5f, width = 2.5f, clearance = 0.35f, height = 2.75f, wheelRadius = 0.5f;
            Material paintMaterial = Paint(BusPalette[_random.Next(BusPalette.Length)]);

            Box(body, "Shell", new Vector3(0f, clearance + height * 0.5f, 0f),
                new Vector3(width, height, length), paintMaterial);
            Box(body, "WindowBand", new Vector3(0f, clearance + 1.75f, 0.1f),
                new Vector3(width * 1.006f, 1.05f, length * 0.9f), Glass());
            Box(body, "Windscreen", new Vector3(0f, clearance + 1.5f, length * 0.5f + 0.01f),
                new Vector3(width * 0.9f, 1.5f, 0.04f), Glass());
            Box(body, "RouteSign", new Vector3(0f, clearance + height - 0.25f, length * 0.5f + 0.03f),
                new Vector3(width * 0.7f, 0.3f, 0.05f), Glow("RouteSign", new Color(1f, 0.6f, 0.1f), 3f, 0.6f));
            Box(body, "RoofUnit", new Vector3(0f, clearance + height + 0.15f, -1.5f),
                new Vector3(width * 0.7f, 0.3f, 3f), Paint(new Color(0.85f, 0.86f, 0.88f)));

            AddBumpers(body, width, length, clearance);
            AddHeadlights(body, width, length, clearance + 0.6f);
            Renderer[] brakes = AddTaillights(body, width, length, clearance + 0.7f);
            Transform[] wheels = AddWheels(body, width, wheelRadius, length * 0.5f - 2.3f, -(length * 0.5f - 2.6f));

            AddCollider(root, new Vector3(width, clearance + height, length));
            return new VehicleBody(VehicleType.Bus, length, wheels, wheelRadius, brakes);
        }

        VehicleBody BuildTruck(Transform root, Transform body, Color paint)
        {
            const float length = 7.2f, width = 2.3f, clearance = 0.4f, wheelRadius = 0.46f;
            Material paintMaterial = Paint(paint);
            Material cargo = Paint(new Color(0.88f, 0.88f, 0.86f));

            Box(body, "Cab", new Vector3(0f, clearance + 1f, length * 0.5f - 1f),
                new Vector3(width, 2f, 2f), paintMaterial);
            Box(body, "Windscreen", new Vector3(0f, clearance + 1.45f, length * 0.5f + 0.01f),
                new Vector3(width * 0.88f, 0.75f, 0.04f), Glass());
            Box(body, "Cargo", new Vector3(0f, clearance + 1.4f, -1.05f),
                new Vector3(width * 1.02f, 2.8f, length - 2.2f), cargo);

            AddBumpers(body, width, length, clearance);
            AddHeadlights(body, width, length, clearance + 0.55f);
            Renderer[] brakes = AddTaillights(body, width, length, clearance + 0.5f);
            Transform[] wheels = AddWheels(body, width, wheelRadius, length * 0.5f - 1.1f, -(length * 0.5f - 1.3f));

            AddCollider(root, new Vector3(width, clearance + 2.8f, length));
            return new VehicleBody(VehicleType.Truck, length, wheels, wheelRadius, brakes);
        }

        // ------------------------------------------------------------------------------ parts

        void AddBumpers(Transform body, float width, float length, float clearance)
        {
            Material trim = Trim();
            Box(body, "BumperFront", new Vector3(0f, clearance + 0.12f, length * 0.5f + 0.06f),
                new Vector3(width * 1.01f, 0.24f, 0.16f), trim);
            Box(body, "BumperRear", new Vector3(0f, clearance + 0.12f, -length * 0.5f - 0.06f),
                new Vector3(width * 1.01f, 0.24f, 0.16f), trim);
        }

        void AddHeadlights(Transform body, float width, float length, float y)
        {
            Material lamp = Glow("Headlight", new Color(1f, 0.95f, 0.85f), 4f, 0.25f);
            foreach (float side in new[] { -1f, 1f })
                Box(body, "Headlight", new Vector3(side * width * 0.33f, y, length * 0.5f + 0.01f),
                    new Vector3(width * 0.2f, 0.13f, 0.06f), lamp);
        }

        Renderer[] AddTaillights(Transform body, float width, float length, float y)
        {
            Material lamp = Glow("Taillight", new Color(1f, 0.08f, 0.06f), 0.9f, 1f);
            var renderers = new Renderer[2];
            int i = 0;
            foreach (float side in new[] { -1f, 1f })
            {
                GameObject light = Box(body, "Taillight",
                    new Vector3(side * width * 0.36f, y, -length * 0.5f - 0.01f),
                    new Vector3(width * 0.18f, 0.12f, 0.05f), lamp);
                renderers[i++] = light.GetComponent<Renderer>();
            }
            return renderers;
        }

        Transform[] AddWheels(Transform body, float width, float radius, float frontZ, float rearZ)
        {
            Material tyre = Tyre();
            Material rim = Rim();
            var wheels = new List<Transform>(4);
            foreach (float z in new[] { frontZ, rearZ })
            foreach (float side in new[] { -1f, 1f })
            {
                var pivot = new GameObject("Wheel").transform;
                pivot.SetParent(body, false);
                pivot.localPosition = new Vector3(side * (width * 0.5f - 0.1f), radius, z);
                pivot.localRotation = Quaternion.Euler(0f, 0f, 90f);

                GameObject tyreGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tyreGo.name = "Tyre";
                tyreGo.transform.SetParent(pivot, false);
                tyreGo.transform.localScale = new Vector3(radius * 2f, 0.13f, radius * 2f);
                tyreGo.GetComponent<Renderer>().sharedMaterial = tyre;
                Object.Destroy(tyreGo.GetComponent<Collider>());

                // An off-centre hub marker makes the spin visible; a plain disc would look static.
                GameObject hub = GameObject.CreatePrimitive(PrimitiveType.Cube);
                hub.name = "Hub";
                hub.transform.SetParent(pivot, false);
                hub.transform.localPosition = new Vector3(0f, -side * 0.135f, 0f); // pivot is rolled 90°: local -y faces outward on the +x side
                hub.transform.localScale = new Vector3(radius * 1.1f, 0.02f, radius * 0.35f);
                hub.GetComponent<Renderer>().sharedMaterial = rim;
                Object.Destroy(hub.GetComponent<Collider>());

                wheels.Add(pivot);
            }
            return wheels.ToArray();
        }

        static void AddCollider(Transform root, Vector3 size)
        {
            var collider = root.gameObject.AddComponent<BoxCollider>();
            collider.size = size;
            collider.center = new Vector3(0f, size.y * 0.5f, 0f);
        }

        static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = material;
            Object.Destroy(go.GetComponent<Collider>());
            return go;
        }

        static void Part(Transform parent, string name, Mesh mesh, Vector3 position, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary>
        /// A box whose top face is smaller than its base and shifted along Z — a car cabin with raked
        /// windscreen and rear window. Base sits at y = 0.
        /// </summary>
        Mesh TaperedBox(float bottomWidth, float bottomLength, float topWidth, float topLength, float height,
            float topOffsetZ)
        {
            string key = $"{bottomWidth:0.##}|{bottomLength:0.##}|{topWidth:0.##}|{topLength:0.##}|{height:0.##}|{topOffsetZ:0.##}";
            if (_meshes.TryGetValue(key, out Mesh cached)) return cached;

            float bw = bottomWidth * 0.5f, bl = bottomLength * 0.5f;
            float tw = topWidth * 0.5f, tl = topLength * 0.5f;
            Vector3[] corners =
            {
                new Vector3(-bw, 0f, -bl), new Vector3(bw, 0f, -bl), new Vector3(bw, 0f, bl), new Vector3(-bw, 0f, bl),
                new Vector3(-tw, height, -tl + topOffsetZ), new Vector3(tw, height, -tl + topOffsetZ),
                new Vector3(tw, height, tl + topOffsetZ), new Vector3(-tw, height, tl + topOffsetZ)
            };
            int[][] faces =
            {
                new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 },
                new[] { 4, 5, 6, 7 }, new[] { 3, 2, 1, 0 }
            };

            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            foreach (int[] face in faces)
            {
                int start = vertices.Count;
                foreach (int index in face) vertices.Add(corners[index]);
                triangles.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
            }

            var mesh = new Mesh { name = "TaperedBox" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _meshes[key] = mesh;
            return mesh;
        }

        // ------------------------------------------------------------------------------ materials

        Material Paint(Color color) =>
            Material($"Paint_{ColorUtility.ToHtmlStringRGB(color)}", color, 0.35f, 0.82f);

        Material Glass() => Material("Glass", new Color(0.05f, 0.07f, 0.1f), 0.2f, 0.95f);
        Material Trim() => Material("Trim", new Color(0.08f, 0.08f, 0.09f), 0f, 0.35f);
        Material Tyre() => Material("Tyre", new Color(0.05f, 0.05f, 0.05f), 0f, 0.15f);
        Material Rim() => Material("Rim", new Color(0.7f, 0.72f, 0.75f), 0.8f, 0.6f);

        Material Glow(string key, Color color, float intensity, float dayFraction)
        {
            string cacheKey = $"Glow_{key}";
            if (_materials.TryGetValue(cacheKey, out Material cached)) return cached;

            Material material = Material(cacheKey, color * 0.5f, 0f, 0.7f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetColor(EmissionColorId, color * intensity);
            if (dayFraction < 1f) NightLighting.Register(material, color * intensity, dayFraction);
            return material;
        }

        Material Material(string key, Color color, float metallic, float smoothness)
        {
            if (_materials.TryGetValue(key, out Material cached)) return cached;
            var material = new Material(_shader) { name = $"Vehicle_{key}" };
            material.SetColor(BaseColorId, color);
            material.SetFloat(MetallicId, metallic);
            material.SetFloat(SmoothnessId, smoothness);
            _materials[key] = material;
            return material;
        }
    }
}
