using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.World.Generation;
using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.World
{
    /// <summary>
    /// The city's physical services and the wear and tear that makes them necessary: waste bins that
    /// fill, litter that people drop, street lamps that fail, shops that need deliveries made, and the
    /// charging docks the robot fleet lives off.
    ///
    /// Everything here posts to the <see cref="TaskBoard"/> and nothing here knows robots exist — the
    /// same demand would be served by human crews, a Python dispatcher, or nobody (watch the litter
    /// pile up). Rates are per simulated hour and follow the day: busy streets are dirtier streets.
    /// </summary>
    [AddComponentMenu("NS World/World/City Services")]
    public sealed class CityServices : MonoBehaviour, ISimulationSystem, ISimulationTickable
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("Infrastructure")]
        [Tooltip("A waste bin next to every Nth street light.")]
        [Range(1, 8)] [SerializeField] int binEveryNthLight = 5;
        [Range(1, 24)] [SerializeField] int chargingDocks = 10;
        [Range(1, 4)] [SerializeField] int padsPerDock = 3;

        // Calibrated to what the default fleet can serve at the default clock speed (1 sim-minute per
        // real second): robots move at real speed, so a 400 m delivery takes ~4 simulated hours.
        [Header("Demand (per simulated hour)")]
        [SerializeField] float litterPerHourDay = 4.5f;
        [SerializeField] float litterPerHourNight = 1f;
        [SerializeField] int maxLitter = 60;
        [Tooltip("Bin fill per hour; bins near shops and plazas fill faster.")]
        [SerializeField] Vector2 binFillPerHour = new Vector2(0.035f, 0.11f);
        [SerializeField] float lampFailuresPerHour = 0.3f;
        [SerializeField] float deliveriesPerHour = 1.5f;
        [Range(0f, 24f)] [SerializeField] float deliveriesFromHour = 7f;
        [Range(0f, 24f)] [SerializeField] float deliveriesUntilHour = 22f;

        sealed class Bin
        {
            public Vector3 Position;
            public float Fill;
            public float FillRate;
            public Renderer Indicator;
            public SimulationTask Task;
            public string Name;
        }

        sealed class LitterItem
        {
            public GameObject Visual;
            public SimulationTask Task;
        }

        readonly List<Bin> _bins = new List<Bin>();
        readonly List<LitterItem> _litter = new List<LitterItem>();
        readonly List<StreetLight> _lights = new List<StreetLight>();
        readonly List<PointOfInterest> _docks = new List<PointOfInterest>();

        SimulationContext _context;
        TaskBoard _tasks;
        PoiRegistry _places;
        System.Random _random;
        Transform _root;
        MaterialPropertyBlock _block;
        readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();
        Shader _shader;

        public int InitializationOrder => 60; // after the district (0) and day/night (50)
        public TickGroup TickGroup => TickGroup.Slow;

        public int LitterCount => _litter.Count;
        public int BinCount => _bins.Count;
        public int BrokenLights { get; private set; }
        public IReadOnlyList<PointOfInterest> Docks => _docks;

        public int BinsNeedingService
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _bins.Count; i++)
                    if (_bins[i].Task != null) count++;
                return count;
            }
        }

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);
            _tasks = context.GetService<TaskBoard>();
            _places = context.GetService<PoiRegistry>();
            _block = new MaterialPropertyBlock();
            _shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            var settings = context.GetService<SimulationSettings>();
            _random = new System.Random((settings != null ? settings.seed : 0) ^ 0x51CE);

            _root = new GameObject("City Services").transform;
            _root.SetParent(transform, false);

            var district = context.GetService<CityDistrictGenerator>();
            if (district == null || district.Layout == null || _tasks == null)
            {
                Debug.LogWarning("[NSWorld] CityServices needs a generated district and a TaskBoard.");
                return;
            }

            _lights.AddRange(FindObjectsByType<StreetLight>(FindObjectsInactive.Exclude));
            PlaceBins(district.Layout);
            PlaceDocks(district.Layout, district.Definition);

            context.RegisterTickable(this);
            Debug.Log($"[NSWorld] City services: {_bins.Count} bins, {_docks.Count} charging docks, " +
                      $"{_lights.Count} street lights.");
        }

        public void Shutdown()
        {
            _context?.UnregisterTickable(this);
            _context = null;
        }

        // --------------------------------------------------------------------------------- demand

        public void OnSimulationTick(SimulationTickContext tick)
        {
            float hours = tick.DeltaHours;
            if (hours <= 0f) return;
            float hour = tick.Time.HourOfDay;
            bool day = hour >= 7f && hour < 23f;

            if (Roll((day ? litterPerHourDay : litterPerHourNight) * hours)) DropLitter();
            FillBins(hours, day);
            if (Roll(lampFailuresPerHour * hours)) BreakLamp(!day);
            if (hour >= deliveriesFromHour && hour < deliveriesUntilHour && Roll(deliveriesPerHour * hours))
                RequestDelivery();
        }

        bool Roll(float expected) => _random.NextDouble() < expected;

        /// <summary>Litter lands where people are: next to a random citizen who is out on the street.</summary>
        void DropLitter()
        {
            if (_litter.Count >= maxLitter) return;

            IReadOnlyList<ISimulationEntity> citizens = _context.World.Entities.All(EntityKind.Citizen);
            if (citizens.Count == 0) return;
            ISimulationEntity citizen = citizens[_random.Next(citizens.Count)];
            if (!NavMesh.SamplePosition(citizen.Position + RandomPlanar(1.5f), out NavMeshHit hit, 2f, NavMesh.AllAreas))
                return;

            var item = new LitterItem { Visual = BuildLitter(hit.position) };
            item.Task = _tasks.Post(TaskKind.CleanLitter, hit.position, 0.35f + (float)_random.NextDouble() * 0.2f,
                90f, "Pick up litter", task =>
                {
                    Destroy(item.Visual);
                    _litter.Remove(item);
                });
            _litter.Add(item);
        }

        void FillBins(float hours, bool day)
        {
            for (int i = 0; i < _bins.Count; i++)
            {
                Bin bin = _bins[i];
                bin.Fill = Mathf.Min(1f, bin.Fill + bin.FillRate * hours * (day ? 1f : 0.2f));
                SetIndicator(bin);

                if (bin.Task != null || bin.Fill < 0.8f) continue;
                Bin captured = bin;
                bin.Task = _tasks.Post(TaskKind.EmptyBin, bin.Position, 0.45f + bin.Fill * 0.35f, 150f,
                    $"Empty {bin.Name}", task =>
                    {
                        captured.Fill = 0.03f;
                        captured.Task = null;
                        SetIndicator(captured);
                    });
            }
        }

        void BreakLamp(bool night)
        {
            if (_lights.Count == 0) return;
            StreetLight light = _lights[_random.Next(_lights.Count)];
            if (light == null || light.IsBroken) return;

            light.Break();
            BrokenLights++;
            Vector3 foot = light.transform.position;
            // A dark street at night is a safety problem; by day it can wait for a gap in the schedule.
            _tasks.Post(TaskKind.RepairStreetLight, foot, night ? 0.9f : 0.55f, 240f, "Repair street light",
                task =>
                {
                    light.Repair();
                    BrokenLights--;
                });
        }

        void RequestDelivery()
        {
            if (_places == null) return;
            List<PointOfInterest> shops = _places.FindAll(PoiType.Shop);
            List<PointOfInterest> homes = _places.FindAll(PoiType.Residence);
            if (shops.Count == 0 || homes.Count == 0) return;

            PointOfInterest shop = shops[_random.Next(shops.Count)];
            // Most deliveries are local: pick among the homes nearest the shop.
            homes.Sort((a, b) => (a.EntrancePosition - shop.EntrancePosition).sqrMagnitude
                .CompareTo((b.EntrancePosition - shop.EntrancePosition).sqrMagnitude));
            PointOfInterest home = homes[_random.Next(Mathf.Min(6, homes.Count))];
            SimulationTask task = _tasks.Post(TaskKind.Deliver, shop.EntrancePosition, 0.6f, 60f,
                $"Deliver {shop.DisplayName} → {home.DisplayName}", null, shop.DisplayName);
            task.Destination = home.EntrancePosition;
            task.DestinationName = home.DisplayName;
        }

        // ------------------------------------------------------------------------- infrastructure

        void PlaceBins(DistrictLayout layout)
        {
            var parent = new GameObject("Bins").transform;
            parent.SetParent(_root, false);

            for (int i = 0; i < layout.SidewalkWaypoints.Count; i += binEveryNthLight)
            {
                Vector3 pole = layout.SidewalkWaypoints[i];
                Vector3 tangent = KerbTangent(layout, pole);
                Vector3 position = pole + tangent * 1.4f;
                if (!NavMesh.SamplePosition(position, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) continue;

                float nearShops = NearestPoiDistance(PoiType.Shop, hit.position) < 25f ? 1f : 0f;
                float fill = Mathf.Lerp(binFillPerHour.x, binFillPerHour.y,
                    Mathf.Clamp01(nearShops * 0.7f + (float)_random.NextDouble() * 0.5f));

                var bin = new Bin
                {
                    Position = hit.position,
                    Fill = (float)_random.NextDouble() * 0.5f,
                    FillRate = fill,
                    Name = $"Bin {_bins.Count + 1}"
                };
                bin.Indicator = BuildBin(parent, hit.position, bin.Name);
                SetIndicator(bin);
                _bins.Add(bin);
            }
        }

        void PlaceDocks(DistrictLayout layout, CityDistrictDefinition definition)
        {
            var parent = new GameObject("Charging Docks").transform;
            parent.SetParent(_root, false);
            if (layout.BlockCenters.Count == 0) return;

            // Spread docks over the district: every k-th block, alternating corners.
            int step = Mathf.Max(1, layout.BlockCenters.Count / chargingDocks);
            float corner = definition.blockSize * 0.5f - definition.sidewalkWidth * 0.55f;
            Vector3[] corners =
            {
                new Vector3(corner, 0f, corner), new Vector3(-corner, 0f, -corner),
                new Vector3(corner, 0f, -corner), new Vector3(-corner, 0f, corner)
            };

            for (int b = 0, n = 0; b < layout.BlockCenters.Count && n < chargingDocks; b += step, n++)
            {
                Vector3 desired = layout.BlockCenters[b] + corners[n % corners.Length];
                if (!NavMesh.SamplePosition(desired, out NavMeshHit hit, 4f, NavMesh.AllAreas)) continue;

                string name = $"Dock {(char)('A' + _docks.Count)}";
                Vector3 inward = (layout.BlockCenters[b] - hit.position);
                inward.y = 0f;
                BuildDock(parent, hit.position, inward.normalized, name);

                var go = new GameObject($"POI_{name}");
                go.transform.SetParent(parent, false);
                go.transform.position = hit.position;
                var poi = go.AddComponent<PointOfInterest>();
                poi.Configure(name, PoiType.ChargingDock, hit.position, padsPerDock, 0f, 0f, new[]
                {
                    new NeedAffordance { need = NeedType.Battery, restorePerHour = 0.6f }
                });
                poi.Register(_context);
                _docks.Add(poi);
            }
        }

        /// <summary>Direction along the kerb at a point on a block's pavement ring.</summary>
        static Vector3 KerbTangent(DistrictLayout layout, Vector3 point)
        {
            Vector3 nearest = Vector3.zero;
            float best = float.MaxValue;
            foreach (Vector3 center in layout.BlockCenters)
            {
                float d = (center - point).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                nearest = center;
            }
            Vector3 offset = point - nearest;
            return Mathf.Abs(offset.x) > Mathf.Abs(offset.z) ? Vector3.forward : Vector3.right;
        }

        float NearestPoiDistance(PoiType type, Vector3 from)
        {
            PointOfInterest poi = _places != null ? _places.FindNearest(type, from) : null;
            return poi != null ? Vector3.Distance(poi.EntrancePosition, from) : float.MaxValue;
        }

        Vector3 RandomPlanar(float radius) =>
            new Vector3(((float)_random.NextDouble() * 2f - 1f) * radius, 0f,
                ((float)_random.NextDouble() * 2f - 1f) * radius);

        // ------------------------------------------------------------------------------- visuals

        Renderer BuildBin(Transform parent, Vector3 position, string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.position = position;

            Part(root, PrimitiveType.Cylinder, "Body", new Vector3(0f, 0.5f, 0f), new Vector3(0.62f, 0.5f, 0.62f),
                Mat("BinBody", new Color(0.16f, 0.3f, 0.24f), 0.3f, 0.5f));
            Part(root, PrimitiveType.Cylinder, "Lid", new Vector3(0f, 1.03f, 0f), new Vector3(0.68f, 0.04f, 0.68f),
                Mat("BinLid", new Color(0.12f, 0.13f, 0.14f), 0.6f, 0.5f));
            GameObject indicator = Part(root, PrimitiveType.Cube, "FillIndicator", new Vector3(0f, 0.78f, 0.31f),
                new Vector3(0.22f, 0.08f, 0.02f), Glow("BinIndicator", Color.green, 2f));

            var obstacle = root.gameObject.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Capsule;
            obstacle.radius = 0.35f;
            obstacle.height = 1.1f;
            obstacle.center = new Vector3(0f, 0.55f, 0f);

            var collider = root.gameObject.AddComponent<CapsuleCollider>();
            collider.radius = 0.32f;
            collider.height = 1.1f;
            collider.center = new Vector3(0f, 0.55f, 0f);
            return indicator.GetComponent<Renderer>();
        }

        void SetIndicator(Bin bin)
        {
            if (bin.Indicator == null) return;
            Color color = bin.Fill < 0.55f ? new Color(0.2f, 1f, 0.35f)
                : bin.Fill < 0.8f ? new Color(1f, 0.7f, 0.1f)
                : new Color(1f, 0.12f, 0.1f);
            bin.Indicator.GetPropertyBlock(_block);
            _block.SetColor(EmissionColorId, color * 2.5f);
            _block.SetColor(BaseColorId, color);
            bin.Indicator.SetPropertyBlock(_block);
        }

        GameObject BuildLitter(Vector3 position)
        {
            var root = new GameObject("Litter").transform;
            root.SetParent(_root, false);
            root.position = position;
            root.rotation = Quaternion.Euler(0f, (float)_random.NextDouble() * 360f, 0f);

            int pieces = 1 + _random.Next(3);
            for (int i = 0; i < pieces; i++)
            {
                Vector3 offset = RandomPlanar(0.35f);
                switch (_random.Next(3))
                {
                    case 0: // crumpled paper
                        Part(root, PrimitiveType.Cube, "Paper", offset + new Vector3(0f, 0.06f, 0f),
                            Vector3.one * 0.14f, Mat("Paper", new Color(0.92f, 0.9f, 0.84f), 0f, 0.1f))
                            .transform.localRotation = Random3();
                        break;
                    case 1: // can on its side
                        GameObject can = Part(root, PrimitiveType.Cylinder, "Can", offset + new Vector3(0f, 0.04f, 0f),
                            new Vector3(0.08f, 0.07f, 0.08f),
                            Mat(_random.NextDouble() < 0.5 ? "CanRed" : "CanBlue",
                                _random.NextDouble() < 0.5 ? new Color(0.8f, 0.1f, 0.1f) : new Color(0.1f, 0.3f, 0.8f), 0.8f, 0.7f));
                        can.transform.localRotation = Quaternion.Euler(0f, (float)_random.NextDouble() * 360f, 90f);
                        break;
                    default: // flattened cup/wrapper
                        Part(root, PrimitiveType.Cube, "Wrapper", offset + new Vector3(0f, 0.015f, 0f),
                            new Vector3(0.22f, 0.02f, 0.16f), Mat("Wrapper", new Color(0.95f, 0.65f, 0.1f), 0f, 0.4f));
                        break;
                }
            }
            return root.gameObject;
        }

        void BuildDock(Transform parent, Vector3 position, Vector3 inward, string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.position = position;
            if (inward.sqrMagnitude > 0.01f) root.rotation = Quaternion.LookRotation(inward, Vector3.up);

            Part(root, PrimitiveType.Cylinder, "Pad", new Vector3(0f, 0.03f, 0f), new Vector3(3.4f, 0.03f, 3.4f),
                Mat("DockPad", new Color(0.12f, 0.13f, 0.15f), 0.4f, 0.6f));
            Part(root, PrimitiveType.Cylinder, "Ring", new Vector3(0f, 0.035f, 0f), new Vector3(3.6f, 0.02f, 3.6f),
                Glow("DockRing", new Color(0.15f, 0.85f, 1f), 3f));
            Part(root, PrimitiveType.Cylinder, "PadInner", new Vector3(0f, 0.045f, 0f), new Vector3(3.2f, 0.02f, 3.2f),
                Mat("DockPad", new Color(0.12f, 0.13f, 0.15f), 0.4f, 0.6f));

            // Pylon at the back of the pad with a status screen and the brand mark.
            Vector3 back = new Vector3(0f, 0f, 1.9f);
            GameObject pylon = Part(root, PrimitiveType.Cube, "Pylon", back + new Vector3(0f, 1.1f, 0f),
                new Vector3(0.7f, 2.2f, 0.35f), Mat("DockPylon", new Color(0.9f, 0.91f, 0.93f), 0.2f, 0.6f));
            pylon.AddComponent<BoxCollider>();
            Part(root, PrimitiveType.Cube, "Screen", back + new Vector3(0f, 1.45f, -0.18f),
                new Vector3(0.5f, 0.7f, 0.02f), Glow("DockScreen", new Color(0.15f, 0.85f, 1f), 2.2f));
            Part(root, PrimitiveType.Cube, "Stripe", back + new Vector3(0f, 2.15f, -0.18f),
                new Vector3(0.7f, 0.08f, 0.02f), Glow("DockStripe", new Color(1f, 0.55f, 0.1f), 3f));
        }

        static Quaternion Random3() =>
            Quaternion.Euler(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));

        static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 localPosition,
            Vector3 scale, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            Destroy(go.GetComponent<Collider>());
            return go;
        }

        Material Mat(string key, Color color, float metallic, float smoothness)
        {
            if (_materials.TryGetValue(key, out Material cached)) return cached;
            var material = new Material(_shader) { name = $"Services_{key}" };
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
            Material material = Mat(cacheKey, color, 0f, 0.5f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetColor(EmissionColorId, color * intensity);
            NightLighting.Register(material, color * intensity, 0.5f);
            return material;
        }
    }
}
