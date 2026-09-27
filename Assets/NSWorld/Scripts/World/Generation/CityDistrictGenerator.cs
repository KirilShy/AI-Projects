using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.Navigation;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.World.Generation
{
    /// <summary>
    /// Builds a futuristic city district from a <see cref="CityDistrictDefinition"/>: ground, roads,
    /// lane markings, crossings, pavements, towers, parks, plazas, street lighting and traffic
    /// signals — then bakes the pedestrian NavMesh over the result.
    ///
    /// Procedural rather than authored on purpose. It gives a believable district on day one with no
    /// art dependency, it is deterministic from a seed (so two AI runs can be compared), and it
    /// emits the structural <see cref="DistrictLayout"/> that later phases build vehicle lanes from.
    /// Imported Blender assets slot in through the prefab fields on the definition, lot by lot.
    /// </summary>
    [AddComponentMenu("NS World/World/City District Generator")]
    public sealed class CityDistrictGenerator : MonoBehaviour, ISimulationSystem
    {
        const float RoadTopY = 0.02f;
        const float CrosswalkTopY = 0.05f;
        const float PavementTopY = 0.18f;
        const float CourtyardTopY = 0.19f;
        const float SlabThickness = 0.5f;

        [SerializeField] CityDistrictDefinition definition;
        [SerializeField] bool generateOnInitialize = true;

        readonly List<PointOfInterest> _pointsOfInterest = new List<PointOfInterest>();
        readonly List<BlockKind> _blockKinds = new List<BlockKind>();

        SimulationContext _context;
        MaterialLibrary _materials;
        System.Random _random;
        Transform _root;
        Transform _poiRoot;
        NavMeshSurface _surface;
        DistrictLayout _layout;
        int _buildingCount;

        public int InitializationOrder => 0; // after navigation service and POI registry

        public CityDistrictDefinition Definition
        {
            get => definition;
            set => definition = value;
        }

        public DistrictLayout Layout => _layout;
        public MaterialLibrary Materials => _materials;
        public IReadOnlyList<PointOfInterest> PointsOfInterest => _pointsOfInterest;

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);
            if (generateOnInitialize) Generate();
        }

        public void Shutdown() => _context = null;

        // ---------------------------------------------------------------- generation entry point

        public void Generate()
        {
            if (definition == null)
            {
                Debug.LogError("[NSWorld] CityDistrictGenerator has no CityDistrictDefinition assigned.");
                return;
            }

            Clear();

            _random = new System.Random(definition.seed);
            _materials = new MaterialLibrary(definition);
            _layout = new DistrictLayout
            {
                RoadWidth = definition.roadWidth,
                SidewalkWidth = definition.sidewalkWidth
            };

            _root = PrimitiveFactory.Empty(transform, "District").transform;

            Vector2 total = definition.TotalSize;
            var bounds = new Bounds(transform.position,
                new Vector3(total.x, definition.maxBuildingHeight * 2f, total.y));
            _layout.Bounds = bounds;

            BuildGround(total);
            BuildRoads(total);
            BuildIntersections();
            BuildBlocks();
            BuildStreetLighting();
            BuildStreetFurniture();

            BakeNavigation();

            if (_context != null)
            {
                _context.World.DistrictBounds = bounds;
                _context.World.SetFact(DistrictLayout.WorldStateKey, _layout);
                _context.Events.Publish(
                    new DistrictGeneratedEvent(bounds, _buildingCount, _pointsOfInterest.Count));
            }

            Debug.Log($"[NSWorld] District generated: {_buildingCount} buildings, " +
                      $"{_pointsOfInterest.Count} points of interest, seed {definition.seed}.");
        }

        public void Clear()
        {
            _pointsOfInterest.Clear();
            _blockKinds.Clear();
            _buildingCount = 0;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
            _root = null;
            _surface = null;
        }

        // ------------------------------------------------------------------------------- geometry

        void BuildGround(Vector2 total)
        {
            // Wide enough that the fog, not a cliff edge, is what you see at the horizon.
            GameObject ground = PrimitiveFactory.Slab(_root, "Ground", Vector2.zero, total * 6f, 0f, 2f,
                _materials.Ground, walkable: false);
            // Nothing walks on it, and including it would make the NavMesh bake cover 36× the district.
            ground.GetComponent<NavMeshModifier>().ignoreFromBuild = true;
        }

        void BuildRoads(Vector2 total)
        {
            Transform roads = PrimitiveFactory.Empty(_root, "Roads").transform;
            float w = definition.roadWidth;

            for (int i = 0; i <= definition.blocksX; i++)
            {
                float x = RoadX(i);
                // A 5 mm lift on one axis prevents coplanar z-fighting where the two grids overlap.
                GameObject roadNS = PrimitiveFactory.Slab(roads, $"Road_NS_{i}", new Vector2(x, 0f),
                    new Vector2(w, total.y), RoadTopY + 0.005f, SlabThickness, _materials.Road, walkable: false);
                ExcludeFromNavMesh(roadNS);

                _layout.Roads.Add(new RoadSegment(RoadAxis.NorthSouth,
                    new Vector3(x, 0f, -total.y * 0.5f), new Vector3(x, 0f, total.y * 0.5f), w));

                BuildLaneMarkings(roads, RoadAxis.NorthSouth, x, total.y);
            }

            for (int j = 0; j <= definition.blocksZ; j++)
            {
                float z = RoadZ(j);
                GameObject roadEW = PrimitiveFactory.Slab(roads, $"Road_EW_{j}", new Vector2(0f, z),
                    new Vector2(total.x, w), RoadTopY, SlabThickness, _materials.Road, walkable: false);
                ExcludeFromNavMesh(roadEW);

                _layout.Roads.Add(new RoadSegment(RoadAxis.EastWest,
                    new Vector3(-total.x * 0.5f, 0f, z), new Vector3(total.x * 0.5f, 0f, z), w));

                BuildLaneMarkings(roads, RoadAxis.EastWest, z, total.x);
            }
        }

        /// <summary>
        /// Leaves a road out of the pedestrian NavMesh altogether rather than marking it Not Walkable.
        /// A crossing lies a few centimetres above the tarmac — inside one voxel — and when walkable
        /// and non-walkable sources share a voxel, non-walkable wins: every zebra was baked out and
        /// every block was an island. With roads absent, crossings are the only bridges between
        /// pavements, which is exactly the rule pedestrians should follow.
        /// </summary>
        static void ExcludeFromNavMesh(GameObject go)
        {
            var modifier = go.GetComponent<NavMeshModifier>();
            if (modifier == null) modifier = go.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
        }

        /// <summary>Dashed centre line, skipped inside intersection squares.</summary>
        void BuildLaneMarkings(Transform parent, RoadAxis axis, float lateral, float length)
        {
            const float dashLength = 2.6f;
            const float dashGap = 3.4f;
            float half = length * 0.5f;
            float step = dashLength + dashGap;
            var markings = PrimitiveFactory.Empty(parent, $"Markings_{axis}_{lateral:0.#}").transform;

            for (float t = -half + step; t < half; t += step)
            {
                if (IsInsideIntersection(axis, t)) continue;

                Vector2 center = axis == RoadAxis.NorthSouth
                    ? new Vector2(lateral, t)
                    : new Vector2(t, lateral);
                Vector2 size = axis == RoadAxis.NorthSouth
                    ? new Vector2(0.3f, dashLength)
                    : new Vector2(dashLength, 0.3f);

                ExcludeFromNavMesh(PrimitiveFactory.Slab(markings, "Dash", center, size, RoadTopY + 0.02f, 0.05f,
                    _materials.RoadMarking, walkable: false, collider: false));
            }
        }

        bool IsInsideIntersection(RoadAxis axis, float along)
        {
            // The junction box plus its crossings and stop lines: no centre-line paint over a zebra.
            float half = definition.roadWidth * 0.5f + definition.crosswalkWidth + 1.2f;
            if (axis == RoadAxis.NorthSouth)
            {
                for (int j = 0; j <= definition.blocksZ; j++)
                    if (Mathf.Abs(along - RoadZ(j)) < half) return true;
            }
            else
            {
                for (int i = 0; i <= definition.blocksX; i++)
                    if (Mathf.Abs(along - RoadX(i)) < half) return true;
            }
            return false;
        }

        void BuildIntersections()
        {
            Transform parent = PrimitiveFactory.Empty(_root, "Intersections").transform;
            float w = definition.roadWidth;
            float cw = definition.crosswalkWidth;
            // Crossings overlap the pavement by a metre at each end so the baked NavMesh is
            // continuous from kerb to kerb.
            float span = w + 2f;

            for (int i = 0; i <= definition.blocksX; i++)
            for (int j = 0; j <= definition.blocksZ; j++)
            {
                float x = RoadX(i);
                float z = RoadZ(j);
                // Kept at the origin so its children can be positioned in district-space directly.
                Transform node = PrimitiveFactory.Empty(parent, $"Intersection_{i}_{j}").transform;

                float offset = w * 0.5f + cw * 0.5f;

                if (j < definition.blocksZ)
                    Crosswalk(node, "Cross_N", new Vector2(x, z + offset), new Vector2(span, cw));
                if (j > 0)
                    Crosswalk(node, "Cross_S", new Vector2(x, z - offset), new Vector2(span, cw));
                if (i < definition.blocksX)
                    Crosswalk(node, "Cross_E", new Vector2(x + offset, z), new Vector2(cw, span));
                if (i > 0)
                    Crosswalk(node, "Cross_W", new Vector2(x - offset, z), new Vector2(cw, span));

                // Directions traffic can arrive from, travelling along d (only where a road leads in).
                var approaches = new List<Vector3>(4);
                if (j < definition.blocksZ) approaches.Add(Vector3.back);
                if (j > 0) approaches.Add(Vector3.forward);
                if (i < definition.blocksX) approaches.Add(Vector3.left);
                if (i > 0) approaches.Add(Vector3.right);

                var center = new Vector3(x, 0f, z);
                foreach (Vector3 d in approaches) StopLine(node, center, d);

                // Offsetting each junction by the travel time from its neighbour gives a green wave:
                // a car that gets a green tends to keep getting them.
                TrafficSignalController controller = definition.generateTrafficSignals
                    ? BuildTrafficSignals(node, center, i + j, approaches)
                    : null;

                _layout.Intersections.Add(new IntersectionNode(new Vector3(x, 0f, z), w, controller));
            }
        }

        void Crosswalk(Transform parent, string name, Vector2 center, Vector2 size)
        {
            // The walkable strip itself, then decorative stripes on top of it.
            PrimitiveFactory.Slab(parent, name, center, size, CrosswalkTopY, 0.12f,
                _materials.Road, walkable: true, collider: false);

            bool alongX = size.x > size.y;
            float stripeSpacing = 0.9f;
            float length = alongX ? size.x : size.y;
            int stripes = Mathf.Max(2, Mathf.FloorToInt(length / stripeSpacing));

            for (int s = 0; s < stripes; s++)
            {
                float t = -length * 0.5f + stripeSpacing * (s + 0.5f);
                if (Mathf.Abs(t) > length * 0.5f) continue;

                Vector2 stripeCenter = alongX
                    ? new Vector2(center.x + t, center.y)
                    : new Vector2(center.x, center.y + t);
                Vector2 stripeSize = alongX
                    ? new Vector2(0.45f, size.y * 0.86f)
                    : new Vector2(size.x * 0.86f, 0.45f);

                PrimitiveFactory.Slab(parent, "Stripe", stripeCenter, stripeSize,
                    CrosswalkTopY + 0.015f, 0.05f, _materials.Crosswalk, walkable: true, collider: false);
            }
        }

        /// <summary>A white stop line across the lane that arrives travelling along <paramref name="d"/>.</summary>
        void StopLine(Transform parent, Vector3 center, Vector3 d)
        {
            float w = definition.roadWidth;
            Vector3 right = new Vector3(d.z, 0f, -d.x);
            Vector3 position = center - d * (w * 0.5f + definition.crosswalkWidth + 0.35f) + right * (w * 0.25f);
            Vector2 size = Mathf.Abs(d.z) > 0.5f ? new Vector2(w * 0.46f, 0.4f) : new Vector2(0.4f, w * 0.46f);
            ExcludeFromNavMesh(PrimitiveFactory.Slab(parent, "StopLine", new Vector2(position.x, position.z), size,
                RoadTopY + 0.02f, 0.05f, _materials.RoadMarking, walkable: false, collider: false));
        }

        TrafficSignalController BuildTrafficSignals(Transform parent, Vector3 center, int waveIndex,
            List<Vector3> approaches)
        {
            var controllerGo = PrimitiveFactory.Empty(parent, "SignalController");
            var controller = controllerGo.AddComponent<TrafficSignalController>();
            controller.SetPhaseOffset(waveIndex * 6.5f);

            float w = definition.roadWidth;
            float setback = w * 0.5f + definition.crosswalkWidth + 0.6f;
            float kerb = w * 0.5f + 1.1f;

            // One signal per approach, on the driver's near-right corner, head over the lane.
            foreach (Vector3 d in approaches)
            {
                Vector3 right = new Vector3(d.z, 0f, -d.x);
                Vector3 basePosition = center - d * setback + right * kerb;
                SignalApproach approach = Mathf.Abs(d.z) > 0.5f ? SignalApproach.NorthSouth : SignalApproach.EastWest;
                controller.RegisterSignal(BuildSignalPost(controllerGo.transform, basePosition, -d, approach,
                    kerb - w * 0.25f));
            }

            return controller;
        }

        TrafficSignal BuildSignalPost(Transform parent, Vector3 basePosition, Vector3 facing,
            SignalApproach approach, float armLength)
        {
            var post = PrimitiveFactory.Empty(parent, $"Signal_{approach}", basePosition + Vector3.up * PavementTopY);
            // Local +z faces the drivers; local +x points from the kerb out over their lane.
            post.transform.localRotation = Quaternion.LookRotation(facing, Vector3.up);
            const float postHeight = 5.4f;

            PrimitiveFactory.Cylinder(post.transform, "Pole",
                new Vector3(0f, postHeight * 0.5f, 0f), 0.11f, postHeight, _materials.Metal, false, collider: true);
            PrimitiveFactory.Box(post.transform, "Arm", new Vector3(armLength * 0.5f, postHeight - 0.2f, 0f),
                new Vector3(armLength, 0.14f, 0.14f), _materials.Metal, false, collider: false);

            var housingCenter = new Vector3(armLength, postHeight - 1.05f, 0f);
            PrimitiveFactory.Box(post.transform, "Housing", housingCenter,
                new Vector3(0.48f, 1.3f, 0.34f), _materials.SignalLamp, false, collider: false);
            PrimitiveFactory.Box(post.transform, "Backplate", housingCenter + new Vector3(0f, 0f, -0.2f),
                new Vector3(0.8f, 1.6f, 0.04f), _materials.SignalLamp, false, collider: false);

            Renderer red = Lamp(post.transform, "Red", housingCenter + new Vector3(0f, 0.4f, 0.18f));
            Renderer amber = Lamp(post.transform, "Amber", housingCenter + new Vector3(0f, 0f, 0.18f));
            Renderer green = Lamp(post.transform, "Green", housingCenter + new Vector3(0f, -0.4f, 0.18f));

            var signal = post.AddComponent<TrafficSignal>();
            signal.Configure(approach, red, amber, green);
            return signal;
        }

        Renderer Lamp(Transform parent, string name, Vector3 localCenter)
        {
            GameObject lamp = PrimitiveFactory.Box(parent, name, localCenter,
                new Vector3(0.28f, 0.28f, 0.06f),
                _materials.Create($"Lamp_{name}", Color.black, 0.2f, 0.7f, Color.black),
                false, collider: false);
            return lamp.GetComponent<Renderer>();
        }

        // --------------------------------------------------------------------------------- blocks

        void BuildBlocks()
        {
            Transform parent = PrimitiveFactory.Empty(_root, "Blocks").transform;
            _poiRoot = PrimitiveFactory.Empty(_root, "PointsOfInterest").transform;

            int blockCount = definition.blocksX * definition.blocksZ;
            int forcedParkIndex = definition.guaranteePark && blockCount >= 4
                ? _random.Next(blockCount)
                : -1;

            for (int bx = 0; bx < definition.blocksX; bx++)
            for (int bz = 0; bz < definition.blocksZ; bz++)
            {
                int index = bx * definition.blocksZ + bz;
                var center = new Vector3(BlockCenterX(bx), 0f, BlockCenterZ(bz));
                _layout.BlockCenters.Add(center);

                BlockKind kind = index == forcedParkIndex ? BlockKind.Park : RollBlockKind();
                _blockKinds.Add(kind);
                Transform block = PrimitiveFactory.Empty(parent, $"Block_{bx}_{bz}_{kind}", center).transform;

                BuildBlockBase(block, kind);

                switch (kind)
                {
                    case BlockKind.Park: BuildPark(block, center); break;
                    case BlockKind.Plaza: BuildPlaza(block, center); break;
                    default: BuildBuildings(block, center, kind); break;
                }
            }
        }

        BlockKind RollBlockKind()
        {
            double roll = _random.NextDouble();
            if (roll < definition.parkChance) return BlockKind.Park;
            if (roll < definition.parkChance + definition.plazaChance) return BlockKind.Plaza;
            return roll < 0.62 ? BlockKind.Residential
                : roll < 0.86 ? BlockKind.Commercial
                : BlockKind.Mixed;
        }

        void BuildBlockBase(Transform block, BlockKind kind)
        {
            float size = definition.blockSize;
            PrimitiveFactory.Slab(block, "Pavement", Vector2.zero, new Vector2(size, size),
                PavementTopY, SlabThickness, _materials.Sidewalk, walkable: true);

            float inner = size - definition.sidewalkWidth * 2f;
            Material innerMaterial = kind == BlockKind.Park ? _materials.Grass : _materials.Courtyard;
            PrimitiveFactory.Slab(block, "Interior", Vector2.zero, new Vector2(inner, inner),
                CourtyardTopY, 0.3f, innerMaterial, walkable: true, collider: false);
        }

        enum LotUse { Office, Shop, Residence }

        static readonly Vector2 OfficeModule = new Vector2(3f, 3.6f);
        static readonly Vector2 ResidentialModule = new Vector2(3.2f, 3.1f);
        static readonly Vector2 StorefrontModule = new Vector2(4.5f, 4.6f);

        static readonly Color[] OfficePalette =
        {
            new Color(0.62f, 0.66f, 0.72f), new Color(0.42f, 0.48f, 0.56f), new Color(0.30f, 0.36f, 0.44f),
            new Color(0.36f, 0.52f, 0.56f), new Color(0.72f, 0.66f, 0.56f), new Color(0.50f, 0.55f, 0.62f)
        };

        static readonly Color[] ResidentialPalette =
        {
            new Color(0.72f, 0.45f, 0.36f), new Color(0.86f, 0.78f, 0.62f), new Color(0.92f, 0.89f, 0.82f),
            new Color(0.60f, 0.68f, 0.58f), new Color(0.55f, 0.30f, 0.26f), new Color(0.52f, 0.60f, 0.70f),
            new Color(0.88f, 0.70f, 0.52f)
        };

        static readonly Color[] SignPalette =
        {
            new Color(0.2f, 0.9f, 1f), new Color(1f, 0.25f, 0.7f), new Color(1f, 0.55f, 0.15f),
            new Color(0.55f, 1f, 0.3f), new Color(1f, 0.85f, 0.2f), new Color(0.6f, 0.4f, 1f)
        };

        void BuildBuildings(Transform block, Vector3 blockCenter, BlockKind kind)
        {
            float inner = definition.blockSize - definition.sidewalkWidth * 2f;
            int lots = definition.lotsPerBlockSide;
            float lotSize = inner / lots;

            for (int lx = 0; lx < lots; lx++)
            for (int lz = 0; lz < lots; lz++)
            {
                float localX = -inner * 0.5f + lotSize * (lx + 0.5f);
                float localZ = -inner * 0.5f + lotSize * (lz + 0.5f);
                float footprint = lotSize * (1f - definition.lotMargin);
                var localCenter = new Vector3(localX, 0f, localZ);
                Vector3 facing = FacingOf(localCenter);

                LotUse use = RollLotUse(kind, lx, lz);
                switch (use)
                {
                    case LotUse.Office:
                        float height = Mathf.Lerp(definition.minBuildingHeight, definition.maxBuildingHeight,
                            (float)_random.NextDouble());
                        if (_random.NextDouble() < definition.landmarkChance)
                            height *= definition.landmarkHeightMultiplier;
                        BuildOfficeTower(block, localCenter, footprint, height, facing);
                        break;
                    case LotUse.Shop:
                        BuildShop(block, localCenter, footprint, facing);
                        break;
                    default:
                        BuildApartments(block, localCenter, footprint, 4 + _random.Next(6), facing);
                        break;
                }
                _buildingCount++;

                Vector3 entrance = EntrancePosition(blockCenter, localCenter);
                CreatePoiForUse(use, blockCenter + localCenter, entrance);
            }
        }

        LotUse RollLotUse(BlockKind kind, int lx, int lz)
        {
            bool commercial = kind == BlockKind.Commercial ||
                              (kind == BlockKind.Mixed && (lx + lz) % 2 == 0);
            if (!commercial) return LotUse.Residence;
            return _random.NextDouble() < 0.45 ? LotUse.Shop : LotUse.Office;
        }

        /// <summary>Unit axis from the block centre towards the street a lot faces.</summary>
        static Vector3 FacingOf(Vector3 localCenter) =>
            Mathf.Abs(localCenter.x) >= Mathf.Abs(localCenter.z)
                ? new Vector3(Mathf.Sign(localCenter.x), 0f, 0f)
                : new Vector3(0f, 0f, Mathf.Sign(localCenter.z));

        /// <summary>
        /// Pushes the entrance out to the pavement ring on whichever side of the block the lot
        /// faces, so agents walk to a door that is actually reachable rather than into a wall.
        /// </summary>
        Vector3 EntrancePosition(Vector3 blockCenter, Vector3 localCenter)
        {
            float ringOffset = definition.blockSize * 0.5f - definition.sidewalkWidth * 0.5f;
            Vector3 local = Mathf.Abs(localCenter.x) >= Mathf.Abs(localCenter.z)
                ? new Vector3(Mathf.Sign(localCenter.x) * ringOffset, 0f, localCenter.z)
                : new Vector3(localCenter.x, 0f, Mathf.Sign(localCenter.z) * ringOffset);

            return blockCenter + local + Vector3.up * PavementTopY;
        }

        Vector2Int RandomUvOffset() =>
            new Vector2Int(_random.Next(FacadeTextures.Modules), _random.Next(FacadeTextures.Modules));

        T Pick<T>(T[] options) => options[_random.Next(options.Length)];

        static float WholeFloors(float height, float floorHeight) =>
            Mathf.Max(floorHeight, Mathf.Round(height / floorHeight) * floorHeight);

        /// <summary>
        /// A box attached to one face of a building: <paramref name="along"/> is its width along the
        /// face, <paramref name="depth"/> how far it protrudes, <paramref name="outset"/> how far its
        /// back sits from the face.
        /// </summary>
        static GameObject FaceBox(Transform parent, string name, Vector3 facing, float halfWidth,
            float y, float along, float height, float depth, float outset, Material material)
        {
            Vector3 center = facing * (halfWidth + outset + depth * 0.5f) + Vector3.up * y;
            Vector3 size = Mathf.Abs(facing.x) > 0.5f
                ? new Vector3(depth, height, along)
                : new Vector3(along, height, depth);
            return PrimitiveFactory.Box(parent, name, center, size, material, walkable: false, collider: false);
        }

        void BuildOfficeTower(Transform block, Vector3 localCenter, float footprint, float height,
            Vector3 facing)
        {
            var tower = PrimitiveFactory.Empty(block, $"Office_{_buildingCount}", localCenter).transform;
            Material lobby = _materials.Facade(FacadeStyle.Storefront, new Color(0.32f, 0.35f, 0.4f), 0.6f);
            Material facade = _materials.Facade(FacadeStyle.Office, Pick(OfficePalette), 0.6f);
            Vector2Int uv = RandomUvOffset();

            const float podiumHeight = 5f;
            float baseY = CourtyardTopY;

            PrimitiveFactory.FacadeBox(tower, "Podium", new Vector3(0f, baseY + podiumHeight * 0.5f, 0f),
                new Vector3(footprint, podiumHeight, footprint), lobby, StorefrontModule, uv, 0f);
            FaceBox(tower, "LobbyCanopy", facing, footprint * 0.5f, baseY + podiumHeight - 0.6f,
                footprint * 0.45f, 0.25f, 2.2f, 0f, _materials.Metal);
            FaceBox(tower, "LobbyLight", facing, footprint * 0.5f, baseY + podiumHeight - 0.78f,
                footprint * 0.4f, 0.06f, 1.9f, 0.1f,
                _materials.Glow("Lobby", new Color(0.85f, 0.93f, 1f), 3f, 0.25f));

            float remaining = Mathf.Max(8f, height - podiumHeight);
            float shaftWidth = footprint * 0.9f;
            float shaftY = baseY + podiumHeight;

            bool setback = _random.NextDouble() < definition.setbackChance && remaining > 18f;
            float lowerHeight = WholeFloors(setback ? remaining * 0.62f : remaining, OfficeModule.y);

            PrimitiveFactory.FacadeBox(tower, "Shaft", new Vector3(0f, shaftY + lowerHeight * 0.5f, 0f),
                new Vector3(shaftWidth, lowerHeight, shaftWidth), facade, OfficeModule, uv, 0f);
            BuildCornerFins(tower, shaftY, lowerHeight, shaftWidth, _materials.Metal);

            float topY = shaftY + lowerHeight;
            float topWidth = shaftWidth;
            if (setback)
            {
                float upperHeight = WholeFloors(remaining - lowerHeight, OfficeModule.y);
                topWidth = shaftWidth * 0.7f;
                PrimitiveFactory.FacadeBox(tower, "Setback", new Vector3(0f, topY + upperHeight * 0.5f, 0f),
                    new Vector3(topWidth, upperHeight, topWidth), facade, OfficeModule, uv,
                    lowerHeight / OfficeModule.y);
                topY += upperHeight;
            }

            PrimitiveFactory.Box(tower, "Roof", new Vector3(0f, topY + 0.3f, 0f),
                new Vector3(topWidth * 1.02f, 0.6f, topWidth * 1.02f), _materials.Metal,
                walkable: false, collider: false);
            BuildRooftopUnits(tower, topY + 0.6f, topWidth);

            if (height > definition.maxBuildingHeight * 0.9f)
            {
                PrimitiveFactory.Cylinder(tower, "Mast", new Vector3(0f, topY + 4f, 0f), 0.12f, 8f,
                    _materials.Metal, false);
                PrimitiveFactory.Sphere(tower, "Beacon", new Vector3(0f, topY + 8f, 0f), 0.35f,
                    _materials.Glow("Beacon", new Color(1f, 0.12f, 0.15f), 4f, 0.5f));
            }
        }

        void BuildApartments(Transform block, Vector3 localCenter, float footprint, int floors,
            Vector3 facing)
        {
            var building = PrimitiveFactory.Empty(block, $"Apartments_{_buildingCount}", localCenter).transform;
            Color wall = Pick(ResidentialPalette);
            Material facade = _materials.Facade(FacadeStyle.Residential, wall, 0.2f);
            Vector2Int uv = RandomUvOffset();

            float baseY = CourtyardTopY;
            float floorHeight = ResidentialModule.y;
            float height = floors * floorHeight;
            float width = footprint * 0.94f;

            PrimitiveFactory.FacadeBox(building, "Body", new Vector3(0f, baseY + height * 0.5f, 0f),
                new Vector3(width, height, width), facade, ResidentialModule, uv, 0f);

            // Balconies on the street face and the face opposite it: a slab and a glass railing per
            // floor. They are what makes a box read as "flats" at a glance.
            Material slab = _materials.Create("BalconySlab", new Color(0.82f, 0.82f, 0.8f), 0f, 0.3f);
            Material rail = _materials.Create("BalconyRail", new Color(0.35f, 0.45f, 0.5f), 0.6f, 0.9f);
            float balconyWidth = width * 0.72f;
            foreach (Vector3 side in new[] { facing, -facing })
            {
                for (int f = 1; f < floors; f++)
                {
                    float y = baseY + f * floorHeight;
                    FaceBox(building, "Balcony", side, width * 0.5f, y, balconyWidth, 0.18f, 1.4f, 0f, slab);
                    FaceBox(building, "Railing", side, width * 0.5f, y + 0.55f, balconyWidth, 0.95f, 0.06f,
                        1.34f, rail);
                }
            }

            float topY = baseY + height;
            BuildParapet(building, topY, width, _materials.Create($"Parapet{ColorUtility.ToHtmlStringRGB(wall)}",
                wall * 0.8f, 0f, 0.2f));

            if (_random.NextDouble() < 0.5) BuildSolarPanels(building, topY, width);
            else
                PrimitiveFactory.Cylinder(building, "WaterTank",
                    new Vector3(width * 0.2f, topY + 1.3f, -width * 0.15f), 1.2f, 2.6f, _materials.Metal, false);

            FaceBox(building, "Porch", facing, width * 0.5f, baseY + 2.8f, 3.6f, 0.2f, 1.6f, 0f,
                _materials.Metal);
            FaceBox(building, "PorchLight", facing, width * 0.5f, baseY + 2.66f, 1.2f, 0.06f, 0.4f, 0.6f,
                _materials.Glow("PorchLight", new Color(1f, 0.8f, 0.55f), 3f, 0.1f));
        }

        void BuildShop(Transform block, Vector3 localCenter, float footprint, Vector3 facing)
        {
            var building = PrimitiveFactory.Empty(block, $"Shop_{_buildingCount}", localCenter).transform;
            Vector2Int uv = RandomUvOffset();
            float baseY = CourtyardTopY;
            float width = footprint * 0.94f;

            float shopHeight = StorefrontModule.y;
            Material storefront = _materials.Facade(FacadeStyle.Storefront, new Color(0.22f, 0.24f, 0.27f), 0.7f);
            PrimitiveFactory.FacadeBox(building, "Storefront", new Vector3(0f, baseY + shopHeight * 0.5f, 0f),
                new Vector3(width, shopHeight, width), storefront, StorefrontModule, uv, 0f);

            int upperFloors = 1 + _random.Next(3);
            float upperHeight = upperFloors * ResidentialModule.y;
            Material upper = _materials.Facade(FacadeStyle.Residential, Pick(ResidentialPalette), 0.2f);
            PrimitiveFactory.FacadeBox(building, "Upper",
                new Vector3(0f, baseY + shopHeight + upperHeight * 0.5f, 0f),
                new Vector3(width, upperHeight, width), upper, ResidentialModule, uv, 0f);

            Color signColor = Pick(SignPalette);
            string signKey = ColorUtility.ToHtmlStringRGB(signColor);
            FaceBox(building, "Sign", facing, width * 0.5f, baseY + shopHeight - 0.2f, width * 0.62f, 1.1f,
                0.3f, 0f, _materials.Glow($"Sign{signKey}", signColor, 4.5f, 0.45f));
            FaceBox(building, "Awning", facing, width * 0.5f, baseY + 3.2f, width * 0.86f, 0.14f, 1.6f, 0f,
                _materials.Create($"Awning{signKey}", signColor * 0.55f, 0f, 0.3f));

            float topY = baseY + shopHeight + upperHeight;
            BuildParapet(building, topY, width, _materials.Metal);
            BuildRooftopUnits(building, topY, width);
        }

        void BuildParapet(Transform parent, float topY, float width, Material material)
        {
            const float height = 0.9f;
            const float thickness = 0.3f;
            float half = width * 0.5f - thickness * 0.5f;
            float y = topY + height * 0.5f;
            PrimitiveFactory.Box(parent, "Parapet", new Vector3(0f, y, half),
                new Vector3(width, height, thickness), material, false, collider: false);
            PrimitiveFactory.Box(parent, "Parapet", new Vector3(0f, y, -half),
                new Vector3(width, height, thickness), material, false, collider: false);
            PrimitiveFactory.Box(parent, "Parapet", new Vector3(half, y, 0f),
                new Vector3(thickness, height, width), material, false, collider: false);
            PrimitiveFactory.Box(parent, "Parapet", new Vector3(-half, y, 0f),
                new Vector3(thickness, height, width), material, false, collider: false);
        }

        void BuildRooftopUnits(Transform parent, float topY, float width)
        {
            int count = 1 + _random.Next(3);
            for (int i = 0; i < count; i++)
            {
                var size = new Vector3(1.6f + (float)_random.NextDouble() * 2f, 1.2f + (float)_random.NextDouble(),
                    1.6f + (float)_random.NextDouble() * 2f);
                float range = width * 0.3f;
                var center = new Vector3(Jitter(range), topY + size.y * 0.5f, Jitter(range));
                PrimitiveFactory.Box(parent, "RooftopUnit", center, size, _materials.Metal, false, collider: false);
            }
        }

        void BuildSolarPanels(Transform parent, float topY, float width)
        {
            Material panel = _materials.Create("SolarPanel", new Color(0.08f, 0.12f, 0.24f), 0.7f, 0.9f);
            int rows = Mathf.Max(1, Mathf.FloorToInt(width * 0.5f / 2.4f));
            for (int r = 0; r < rows; r++)
            {
                float z = -width * 0.25f + r * 2.4f;
                GameObject row = PrimitiveFactory.Box(parent, "SolarPanel",
                    new Vector3(0f, topY + 0.7f, z), new Vector3(width * 0.6f, 0.08f, 1.8f), panel, false,
                    collider: false);
                row.transform.localRotation = Quaternion.Euler(-22f, 0f, 0f);
            }
        }

        void BuildCornerFins(Transform tower, float fromY, float height, float width, Material material)
        {
            var fins = PrimitiveFactory.Empty(tower, "Fins").transform;
            float half = width * 0.5f;
            float[] signs = { -1f, 1f };

            foreach (float sx in signs)
            foreach (float sz in signs)
            {
                PrimitiveFactory.Box(fins, "Fin",
                    new Vector3(sx * half, fromY + height * 0.5f, sz * half),
                    new Vector3(0.42f, height, 0.42f), material, walkable: false, collider: false);
            }
        }

        void BuildPark(Transform block, Vector3 blockCenter)
        {
            float inner = definition.blockSize - definition.sidewalkWidth * 2f;

            // A cross of paths so the park reads as designed space and gives clean NavMesh routes.
            PrimitiveFactory.Slab(block, "PathNS", Vector2.zero, new Vector2(3.2f, inner),
                CourtyardTopY + 0.02f, 0.2f, _materials.Sidewalk, walkable: true, collider: false);
            PrimitiveFactory.Slab(block, "PathEW", Vector2.zero, new Vector2(inner, 3.2f),
                CourtyardTopY + 0.02f, 0.2f, _materials.Sidewalk, walkable: true, collider: false);

            if (definition.generateTrees)
            {
                var trees = PrimitiveFactory.Empty(block, "Trees").transform;
                int perSide = Mathf.Max(2, Mathf.FloorToInt(inner / 11f));
                float step = inner / perSide;

                for (int tx = 0; tx < perSide; tx++)
                for (int tz = 0; tz < perSide; tz++)
                {
                    float x = -inner * 0.5f + step * (tx + 0.5f) + Jitter(1.6f);
                    float z = -inner * 0.5f + step * (tz + 0.5f) + Jitter(1.6f);
                    if (Mathf.Abs(x) < 3f || Mathf.Abs(z) < 3f) continue; // keep the paths clear
                    BuildTree(trees, new Vector3(x, CourtyardTopY, z));
                }
            }

            BuildBenches(block, inner);

            CreatePoi("Park", PoiType.Park, blockCenter, blockCenter + Vector3.up * PavementTopY, 20,
                0f, 0f, new[]
                {
                    new NeedAffordance { need = NeedType.Recreation, restorePerHour = 0.55f },
                    new NeedAffordance { need = NeedType.Social, restorePerHour = 0.3f }
                });
        }

        void BuildTree(Transform parent, Vector3 localBase, float scale = 1f)
        {
            float height = (4.5f + (float)_random.NextDouble() * 3.5f) * scale;
            float canopyRadius = (1.6f + (float)_random.NextDouble() * 1.1f) * scale;

            PrimitiveFactory.Cylinder(parent, "Trunk",
                localBase + new Vector3(0f, height * 0.5f, 0f), 0.22f, height,
                _materials.TreeTrunk, walkable: false, collider: true);
            PrimitiveFactory.Sphere(parent, "Canopy",
                localBase + new Vector3(0f, height + canopyRadius * 0.55f, 0f), canopyRadius,
                _materials.Foliage);
            PrimitiveFactory.Sphere(parent, "CanopyUpper",
                localBase + new Vector3(Jitter(0.5f), height + canopyRadius * 1.35f, Jitter(0.5f)),
                canopyRadius * 0.72f, _materials.Foliage);
        }

        void BuildPlaza(Transform block, Vector3 blockCenter)
        {
            float inner = definition.blockSize - definition.sidewalkWidth * 2f;
            float deckY = CourtyardTopY + 0.03f;

            PrimitiveFactory.Slab(block, "PlazaDeck", Vector2.zero, new Vector2(inner * 0.9f, inner * 0.9f),
                deckY, 0.25f, _materials.Sidewalk, walkable: true, collider: false);
            PrimitiveFactory.Slab(block, "PlazaInlay", Vector2.zero, new Vector2(inner * 0.55f, inner * 0.55f),
                deckY + 0.01f, 0.05f, _materials.Create("PlazaInlay", new Color(0.42f, 0.43f, 0.46f), 0f, 0.35f),
                walkable: true, collider: false);

            BuildFountain(block, deckY);

            // Raised planters with a tree in each quadrant soften the hard deck.
            Material planter = _materials.Create("Planter", new Color(0.55f, 0.53f, 0.5f), 0f, 0.3f);
            float q = inner * 0.3f;
            foreach (Vector2 corner in new[] { new Vector2(q, q), new Vector2(-q, q), new Vector2(q, -q), new Vector2(-q, -q) })
            {
                PrimitiveFactory.Box(block, "Planter", new Vector3(corner.x, deckY + 0.35f, corner.y),
                    new Vector3(3.2f, 0.7f, 3.2f), planter, walkable: false);
                PrimitiveFactory.Slab(block, "PlanterSoil", corner, new Vector2(2.9f, 2.9f), deckY + 0.72f, 0.05f,
                    _materials.Grass, walkable: false, collider: false);
                BuildTree(block, new Vector3(corner.x, deckY + 0.72f, corner.y));
            }

            // The NS Robotics info pillar keeps the plaza's landmark, moved off-centre.
            var pillar = new Vector3(-inner * 0.36f, 0f, inner * 0.05f);
            PrimitiveFactory.Box(block, "InfoPillar", pillar + new Vector3(0f, deckY + 3f, 0f),
                new Vector3(1.4f, 6f, 1.4f), _materials.Metal, walkable: false);
            PrimitiveFactory.Box(block, "InfoPillarGlow", pillar + new Vector3(0f, deckY + 3.4f, 0f),
                new Vector3(1.46f, 3.6f, 0.5f), _materials.Glow("PlazaGlow", new Color(0.25f, 0.75f, 1f), 3.5f, 0.5f),
                walkable: false, collider: false);

            BuildKiosk(block, new Vector3(inner * 0.36f, deckY, -inner * 0.05f));

            // Low bollard lights along the cross paths.
            Material bollard = _materials.Glow("Bollard", new Color(1f, 0.85f, 0.6f), 2.5f, 0.05f);
            for (int i = -2; i <= 2; i++)
            {
                if (i == 0) continue;
                float t = i * inner * 0.1f;
                foreach (Vector2 p in new[] { new Vector2(t, 2.6f), new Vector2(t, -2.6f), new Vector2(2.6f, t), new Vector2(-2.6f, t) })
                    PrimitiveFactory.Cylinder(block, "Bollard", new Vector3(p.x, deckY + 0.45f, p.y), 0.12f, 0.9f,
                        bollard, walkable: false);
            }

            BuildBenches(block, inner * 0.62f);

            CreatePoi("Plaza", PoiType.Plaza, blockCenter, blockCenter + Vector3.up * PavementTopY, 30,
                0f, 0f, new[]
                {
                    new NeedAffordance { need = NeedType.Social, restorePerHour = 0.5f },
                    new NeedAffordance { need = NeedType.Recreation, restorePerHour = 0.35f }
                });
        }

        void BuildFountain(Transform block, float deckY)
        {
            Material stone = _materials.Create("FountainStone", new Color(0.72f, 0.71f, 0.68f), 0f, 0.4f);
            Material water = _materials.Glow("FountainWater", new Color(0.25f, 0.6f, 0.85f), 1.4f, 0.15f);
            water.SetFloat("_Smoothness", 0.95f);

            PrimitiveFactory.Cylinder(block, "Basin", new Vector3(0f, deckY + 0.3f, 0f), 4.2f, 0.6f, stone,
                walkable: false, collider: true);
            PrimitiveFactory.Cylinder(block, "Water", new Vector3(0f, deckY + 0.56f, 0f), 3.9f, 0.1f, water,
                walkable: false);
            PrimitiveFactory.Cylinder(block, "Column", new Vector3(0f, deckY + 1.3f, 0f), 0.35f, 1.6f, stone,
                walkable: false);
            PrimitiveFactory.Cylinder(block, "Bowl", new Vector3(0f, deckY + 2.15f, 0f), 1.3f, 0.25f, stone,
                walkable: false);
            PrimitiveFactory.Cylinder(block, "BowlWater", new Vector3(0f, deckY + 2.28f, 0f), 1.15f, 0.06f, water,
                walkable: false);
            PrimitiveFactory.Sphere(block, "Spout", new Vector3(0f, deckY + 2.55f, 0f), 0.28f, water);
        }

        void BuildKiosk(Transform block, Vector3 basePosition)
        {
            Material body = _materials.Create("KioskBody", new Color(0.18f, 0.2f, 0.24f), 0.3f, 0.5f);
            PrimitiveFactory.Box(block, "Kiosk", basePosition + new Vector3(0f, 1.3f, 0f),
                new Vector3(2.4f, 2.6f, 2.4f), body, walkable: false);
            PrimitiveFactory.Box(block, "KioskRoof", basePosition + new Vector3(0f, 2.75f, 0f),
                new Vector3(3.4f, 0.2f, 3.4f), _materials.Create("KioskRoof", new Color(0.85f, 0.4f, 0.15f), 0f, 0.4f),
                walkable: false, collider: false);
            PrimitiveFactory.Box(block, "KioskSign", basePosition + new Vector3(0f, 3.1f, 0f),
                new Vector3(1.8f, 0.45f, 0.12f), _materials.Glow("KioskSign", new Color(1f, 0.75f, 0.35f), 4f, 0.4f),
                walkable: false, collider: false);
            PrimitiveFactory.Box(block, "KioskWindow", basePosition + new Vector3(0f, 1.6f, -1.21f),
                new Vector3(1.8f, 0.9f, 0.04f), _materials.Glow("KioskWindow", new Color(1f, 0.9f, 0.7f), 2f, 0.3f),
                walkable: false, collider: false);
        }

        // ----------------------------------------------------------------------- street furniture

        /// <summary>
        /// Street trees between the lamps and bus shelters on some blocks. Built before the NavMesh bake
        /// so pedestrians route around them.
        /// </summary>
        void BuildStreetFurniture()
        {
            Transform trees = PrimitiveFactory.Empty(_root, "StreetTrees").transform;
            Transform stops = PrimitiveFactory.Empty(_root, "BusStops").transform;
            float ring = definition.blockSize * 0.5f - definition.sidewalkWidth * 0.4f;
            int perEdge = Mathf.Max(2, Mathf.FloorToInt(definition.blockSize / definition.streetLightSpacing));
            float step = definition.blockSize / perEdge;
            Material grate = _materials.Create("TreeGrate", new Color(0.12f, 0.12f, 0.13f), 0.6f, 0.4f);

            int blockIndex = 0;
            for (int bx = 0; bx < definition.blocksX; bx++)
            for (int bz = 0; bz < definition.blocksZ; bz++, blockIndex++)
            {
                var center = new Vector3(BlockCenterX(bx), 0f, BlockCenterZ(bz));
                bool hasStop = blockIndex % 3 == 1;

                // Edges: (outward normal, tangent). Positions midway between lamps, skipping corners.
                (Vector3 n, Vector3 t)[] edges =
                {
                    (Vector3.forward, Vector3.right), (Vector3.back, Vector3.left),
                    (Vector3.right, Vector3.back), (Vector3.left, Vector3.forward)
                };
                for (int e = 0; e < edges.Length; e++)
                {
                    for (int i = 1; i < perEdge; i++)
                    {
                        float along = -definition.blockSize * 0.5f + step * i;
                        Vector3 position = center + edges[e].n * ring + edges[e].t * along + Vector3.up * PavementTopY;

                        if (hasStop && e == 0 && i == 1)
                        {
                            BuildBusStop(stops, position, edges[e].n);
                            continue;
                        }
                        if (!definition.generateTrees) continue;

                        PrimitiveFactory.Slab(trees, "TreeGrate", new Vector2(position.x, position.z),
                            new Vector2(1.3f, 1.3f), PavementTopY + 0.01f, 0.02f, grate, walkable: false, collider: false);
                        BuildTree(trees, position, 0.75f);
                    }
                }
            }
        }

        void BuildBusStop(Transform parent, Vector3 position, Vector3 roadSide)
        {
            var stop = PrimitiveFactory.Empty(parent, "BusStop", position).transform;
            // Local +z faces the road; the shelter's back is towards the buildings.
            stop.localRotation = Quaternion.LookRotation(roadSide, Vector3.up);

            Material frame = _materials.Metal;
            Material glass = _materials.Create("ShelterGlass", new Color(0.55f, 0.7f, 0.78f), 0.1f, 0.95f);
            const float length = 4.2f, height = 2.5f, depth = 1.5f;

            PrimitiveFactory.Box(stop, "Roof", new Vector3(0f, height, 0f), new Vector3(length + 0.3f, 0.12f, depth + 0.3f),
                frame, walkable: false, collider: false);
            PrimitiveFactory.Box(stop, "BackPanel", new Vector3(0f, height * 0.5f, -depth * 0.5f),
                new Vector3(length, height - 0.1f, 0.05f), glass, walkable: false);
            foreach (float side in new[] { -1f, 1f })
                PrimitiveFactory.Box(stop, "Post", new Vector3(side * length * 0.5f, height * 0.5f, depth * 0.5f),
                    new Vector3(0.1f, height, 0.1f), frame, walkable: false, collider: false);
            PrimitiveFactory.Box(stop, "Bench", new Vector3(0f, 0.45f, -depth * 0.25f), new Vector3(length * 0.7f, 0.08f, 0.45f),
                frame, walkable: false, collider: false);

            Color adColor = SignPalette[_random.Next(SignPalette.Length)];
            PrimitiveFactory.Box(stop, "AdPanel", new Vector3(length * 0.5f, height * 0.5f, 0f),
                new Vector3(0.08f, height - 0.4f, depth * 0.9f),
                _materials.Glow($"Ad{ColorUtility.ToHtmlStringRGB(adColor)}", Color.Lerp(adColor, Color.white, 0.35f), 2.5f, 0.5f),
                walkable: false);
            PrimitiveFactory.Box(stop, "RouteSign", new Vector3(-length * 0.5f, height + 0.45f, depth * 0.5f),
                new Vector3(0.5f, 0.5f, 0.06f), _materials.Glow("BusSign", new Color(0.2f, 0.6f, 1f), 2.5f, 0.6f),
                walkable: false, collider: false);
        }

        void BuildBenches(Transform block, float inner)
        {
            var benches = PrimitiveFactory.Empty(block, "Benches").transform;
            float offset = inner * 0.3f;
            Vector3[] positions =
            {
                new Vector3(offset, 0f, 0f), new Vector3(-offset, 0f, 0f),
                new Vector3(0f, 0f, offset), new Vector3(0f, 0f, -offset)
            };

            for (int i = 0; i < positions.Length; i++)
            {
                bool alongX = i < 2;
                Vector3 size = alongX ? new Vector3(0.6f, 0.12f, 2.2f) : new Vector3(2.2f, 0.12f, 0.6f);
                PrimitiveFactory.Box(benches, "Bench",
                    positions[i] + new Vector3(0f, CourtyardTopY + 0.45f, 0f), size,
                    _materials.Metal, walkable: false, collider: false);
            }
        }

        // ----------------------------------------------------------------------- street furniture

        void BuildStreetLighting()
        {
            Transform parent = PrimitiveFactory.Empty(_root, "StreetLights").transform;
            float ring = definition.blockSize * 0.5f - definition.sidewalkWidth * 0.4f;

            for (int bx = 0; bx < definition.blocksX; bx++)
            for (int bz = 0; bz < definition.blocksZ; bz++)
            {
                var center = new Vector3(BlockCenterX(bx), 0f, BlockCenterZ(bz));
                int perEdge = Mathf.Max(2,
                    Mathf.FloorToInt(definition.blockSize / definition.streetLightSpacing));
                float step = definition.blockSize / perEdge;

                for (int i = 0; i < perEdge; i++)
                {
                    float t = -definition.blockSize * 0.5f + step * (i + 0.5f);
                    BuildStreetLight(parent, center + new Vector3(t, 0f, ring), 0f);
                    BuildStreetLight(parent, center + new Vector3(t, 0f, -ring), 180f);
                    BuildStreetLight(parent, center + new Vector3(ring, 0f, t), 90f);
                    BuildStreetLight(parent, center + new Vector3(-ring, 0f, t), 270f);
                }
            }
        }

        void BuildStreetLight(Transform parent, Vector3 position, float yaw)
        {
            if (definition.streetLightPrefab != null)
            {
                GameObject instance = Instantiate(definition.streetLightPrefab, position,
                    Quaternion.Euler(0f, yaw, 0f), parent);
                _layout.SidewalkWaypoints.Add(position);
                if (instance.GetComponent<StreetLight>() == null) instance.AddComponent<StreetLight>();
                return;
            }

            var root = PrimitiveFactory.Empty(parent, "StreetLight",
                position + Vector3.up * PavementTopY);
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

            float height = definition.streetLightHeight;
            PrimitiveFactory.Cylinder(root.transform, "Pole", new Vector3(0f, height * 0.5f, 0f),
                0.1f, height, _materials.Metal, walkable: false, collider: true);
            PrimitiveFactory.Box(root.transform, "Arm", new Vector3(0f, height, 0.75f),
                new Vector3(0.14f, 0.14f, 1.6f), _materials.Metal, walkable: false, collider: false);

            GameObject head = PrimitiveFactory.Box(root.transform, "Head",
                new Vector3(0f, height - 0.14f, 1.5f), new Vector3(0.5f, 0.16f, 1.1f),
                _materials.LampHousing, walkable: false, collider: false);

            var lightGo = PrimitiveFactory.Empty(root.transform, "Lamp",
                new Vector3(0f, height - 0.35f, 1.5f));
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = definition.streetLightRange;
            light.intensity = definition.streetLightIntensity;
            light.color = definition.streetLightColor;
            // Shadow-casting street lights are the fastest way to destroy the frame budget in a
            // district this dense; the ambient occlusion pass carries the grounding instead.
            light.shadows = LightShadows.None;

            var streetLight = root.AddComponent<StreetLight>();
            streetLight.Configure(light, head.GetComponent<Renderer>());

            _layout.SidewalkWaypoints.Add(position + Vector3.up * PavementTopY);
        }

        // -------------------------------------------------------------------- points of interest

        void CreatePoiForUse(LotUse use, Vector3 buildingCenter, Vector3 entrance)
        {
            switch (use)
            {
                case LotUse.Shop:
                    CreatePoi($"Shop {_pointsOfInterest.Count}", PoiType.Shop, buildingCenter, entrance,
                        12, 7f, 22f, new[]
                        {
                            new NeedAffordance { need = NeedType.Hunger, restorePerHour = 1.6f },
                            new NeedAffordance { need = NeedType.Social, restorePerHour = 0.2f }
                        });
                    break;
                case LotUse.Office:
                    CreatePoi($"Office {_pointsOfInterest.Count}", PoiType.Workplace, buildingCenter,
                        entrance, 24, 6f, 21f, new[]
                        {
                            new NeedAffordance { need = NeedType.Income, restorePerHour = 0.5f },
                            new NeedAffordance { need = NeedType.Social, restorePerHour = 0.1f }
                        });
                    break;
                default:
                    CreatePoi($"Residence {_pointsOfInterest.Count}", PoiType.Residence, buildingCenter,
                        entrance, 6, 0f, 0f, new[]
                        {
                            new NeedAffordance { need = NeedType.Energy, restorePerHour = 0.34f },
                            new NeedAffordance { need = NeedType.Hunger, restorePerHour = 0.6f }
                        });
                    break;
            }
        }

        PointOfInterest CreatePoi(string name, PoiType type, Vector3 position, Vector3 entrance,
            int capacity, float opensAt, float closesAt, NeedAffordance[] affordances)
        {
            var go = new GameObject($"POI_{name}");
            go.transform.SetParent(_poiRoot, false);
            go.transform.position = position;

            var poi = go.AddComponent<PointOfInterest>();
            poi.Configure(name, type, entrance, capacity, opensAt, closesAt, affordances);
            poi.Register(_context);

            _pointsOfInterest.Add(poi);
            return poi;
        }

        // ----------------------------------------------------------------------------- navigation

        void BakeNavigation()
        {
            _surface = _root.gameObject.GetComponent<NavMeshSurface>();
            if (_surface == null) _surface = _root.gameObject.AddComponent<NavMeshSurface>();

            _surface.collectObjects = CollectObjects.Children;
            _surface.useGeometry = NavMeshCollectGeometry.RenderMeshes;
            _surface.defaultArea = 0;      // Walkable
            _surface.overrideVoxelSize = true;
            _surface.voxelSize = definition.navMeshVoxelSize;
            _surface.overrideTileSize = true;
            _surface.tileSize = 128;

            if (_context != null && _context.TryGetService(out NavMeshNavigationService navigation))
            {
                navigation.RegisterSurface(_surface);
                navigation.Rebuild();
            }
            else
            {
                _surface.BuildNavMesh();
            }
        }

        // ---------------------------------------------------------------------------------- utils

        float Jitter(float amount) => ((float)_random.NextDouble() * 2f - 1f) * amount;

        float RoadX(int i) =>
            -definition.TotalSize.x * 0.5f + definition.roadWidth * 0.5f +
            i * (definition.blockSize + definition.roadWidth);

        float RoadZ(int j) =>
            -definition.TotalSize.y * 0.5f + definition.roadWidth * 0.5f +
            j * (definition.blockSize + definition.roadWidth);

        float BlockCenterX(int x) =>
            -definition.TotalSize.x * 0.5f + definition.roadWidth + definition.blockSize * 0.5f +
            x * (definition.blockSize + definition.roadWidth);

        float BlockCenterZ(int z) =>
            -definition.TotalSize.y * 0.5f + definition.roadWidth + definition.blockSize * 0.5f +
            z * (definition.blockSize + definition.roadWidth);
    }
}
