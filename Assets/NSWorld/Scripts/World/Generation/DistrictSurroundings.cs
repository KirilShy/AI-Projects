using System.Collections.Generic;
using NSWorld.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace NSWorld.World.Generation
{
    /// <summary>
    /// A non-interactive backdrop around the playable district: the street grid carried on for a few
    /// more blocks, a city that thins out from mid-rise to low housing, countryside with patchwork
    /// fields, woods, farmsteads and a river, and a ring of hazy hills on the horizon.
    ///
    /// Everything here is scenery. It is built after the district has baked its NavMesh and under a
    /// separate root, so neither the first bake nor a later re-bake ever collects it; it carries no
    /// colliders, POIs or agents. Geometry is merged into one mesh per material and compass sector —
    /// thousands of primitive GameObjects would cost more than the simulation itself, while sectoring
    /// keeps frustum culling useful. Only the rings nearest the district cast shadows: further out
    /// they are beyond the shadow distance or lost in the fog anyway.
    ///
    /// Materials come from the district's own <see cref="MaterialLibrary"/> rather than a second one
    /// (whose constructor would clear <see cref="NightLighting"/>), so outer windows, lamp heads and
    /// beacons dim and brighten with the day exactly like the district's.
    /// </summary>
    [AddComponentMenu("NS World/World/District Surroundings")]
    public sealed class DistrictSurroundings : MonoBehaviour, ISimulationSystem
    {
        // Surface heights. Backdrop roads sit a centimetre above the district's so they stay clear of
        // the ground slab at distances where depth precision is coarser. Nothing here overlaps the
        // district, so the offsets never meet its geometry.
        const float RoadTopY = 0.03f;
        const float PavementTopY = 0.18f;
        const float CountryTopY = 0.08f;
        const float BankTopY = 0.1f;
        const float RiverTopY = 0.12f;
        const float ArterialTopY = 0.15f;
        const float ParcelSize = 360f;
        const int SectorCount = 8;
        const int NoSector = -1;

        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");

        // Same window modules as the district, so a window is the same size on both sides of the edge.
        static readonly Vector2 OfficeModule = new Vector2(3f, 3.6f);
        static readonly Vector2 ResidentialModule = new Vector2(3.2f, 3.1f);
        static readonly Vector2 StorefrontModule = new Vector2(4.5f, 4.6f);

        // Colours shared with CityDistrictGenerator: MaterialLibrary caches facades by colour, so these
        // reuse the district's facade materials instead of adding new ones.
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

        static readonly Color[] FarmhousePalette =
        {
            new Color(0.92f, 0.89f, 0.82f), new Color(0.86f, 0.78f, 0.62f), new Color(0.88f, 0.70f, 0.52f)
        };

        static readonly Color[] FieldPalette =
        {
            new Color(0.30f, 0.40f, 0.19f), // young cereal
            new Color(0.40f, 0.45f, 0.21f), // olive
            new Color(0.58f, 0.54f, 0.30f), // ripe grain
            new Color(0.47f, 0.41f, 0.27f), // stubble / tilled
            new Color(0.23f, 0.34f, 0.17f), // pasture
            new Color(0.50f, 0.50f, 0.27f)  // hay
        };

        static readonly Color MeadowColor = new Color(0.25f, 0.38f, 0.18f);
        static readonly Color HedgeColor = new Color(0.12f, 0.20f, 0.10f);

        [Header("Extended city")]
        [Tooltip("Rings of blocks added around the district on the same street grid.")]
        [Range(1, 6)] [SerializeField] int cityRings = 4;
        [Tooltip("Rings, counted outwards from the district, that keep mid-rise buildings; beyond them is " +
                 "low housing.")]
        [Range(0, 6)] [SerializeField] int midRiseRings = 2;
        [Tooltip("Height range (m) of buildings in the ring touching the district.")]
        [SerializeField] Vector2 innerRingHeight = new Vector2(15f, 42f);
        [Tooltip("Height range (m) of the other mid-rise rings.")]
        [SerializeField] Vector2 midRiseHeight = new Vector2(10f, 26f);
        [Tooltip("Chance a lot in the first ring becomes a tower.")]
        [Range(0f, 1f)] [SerializeField] float towerChance = 0.18f;
        [SerializeField] Vector2 towerHeight = new Vector2(46f, 64f);
        [Tooltip("Floor range of houses in the low-rise rings; the outermost ring stays at the low end.")]
        [SerializeField] Vector2Int housingFloors = new Vector2Int(2, 5);
        [Range(0f, 1f)] [SerializeField] float parkChance = 0.14f;
        [Tooltip("Street-light spacing on the extended grid, as a multiple of the district's.")]
        [Range(1f, 4f)] [SerializeField] float lightSpacingMultiplier = 1.8f;
        [Tooltip("Rings of blocks that still cast shadows; everything beyond is shadowless.")]
        [Range(0, 6)] [SerializeField] int shadowRings = 1;

        [Header("Countryside")]
        [Tooltip("Half-extent (m) of the countryside ground around the district centre.")]
        [SerializeField] float countryHalfExtent = 1650f;
        [Tooltip("Width (m) of the meadow band between the last city block and the fields.")]
        [SerializeField] float meadowWidth = 110f;
        [SerializeField] bool trees = true;
        [Range(0, 300)] [SerializeField] int treeClusters = 110;
        [Range(0, 80)] [SerializeField] int hedgerows = 24;
        [Range(0, 200)] [SerializeField] int meadowTrees = 70;
        [Range(0, 100)] [SerializeField] int farmsteads = 30;
        [Tooltip("Continue four grid roads out through the countryside to the hills.")]
        [SerializeField] bool arterialRoads = true;
        [SerializeField] bool river = true;
        [SerializeField] float riverWidth = 38f;

        [Header("Horizon hills")]
        [Tooltip("Where the hills start to rise. Pushed out automatically if the city grid reaches it.")]
        [SerializeField] float hillInnerRadius = 820f;
        [SerializeField] float hillCrestRadius = 1060f;
        [Tooltip("Keep this within ~1500 m: beyond that the fog hides everything anyway.")]
        [SerializeField] float hillOuterRadius = 1420f;
        [Tooltip("Crest height range (m) around the ring.")]
        [SerializeField] Vector2 hillHeight = new Vector2(45f, 250f);
        [Range(48, 512)] [SerializeField] int hillSegments = 240;
        [Range(4, 24)] [SerializeField] int hillRings = 12;

        readonly Dictionary<(Material material, int sector, bool shadows), MeshBuilder> _batches =
            new Dictionary<(Material material, int sector, bool shadows), MeshBuilder>();
        readonly List<Mesh> _meshes = new List<Mesh>();
        readonly List<Vector2> _riverPath = new List<Vector2>();
        readonly List<(Vector2 start, Vector2 end, float halfWidth)> _corridors =
            new List<(Vector2 start, Vector2 end, float halfWidth)>();
        readonly List<(float angle, float width, float depth)> _hillCuts =
            new List<(float angle, float width, float depth)>();
        readonly List<Vector2> _farmPoints = new List<Vector2>();
        readonly Vector3[] _ringA = new Vector3[8];
        readonly Vector3[] _ringB = new Vector3[8];

        SimulationContext _context;
        CityDistrictGenerator _generator;
        CityDistrictDefinition _definition;
        MaterialLibrary _materials;
        System.Random _random;
        Transform _root;
        Texture2D _fieldTexture;

        Material _lampGlow, _beacon, _lobby, _garden, _conifer, _foliageLight, _water, _bank, _barn, _barnRoof;
        Material[] _roofs;
        Material[] _hillMaterials;

        float _pitch, _halfX, _halfZ, _gridHalfX, _gridHalfZ, _countryHalf;
        float _hillInner, _hillCrest, _hillOuter;
        Vector2 _hillNoise;
        bool _riverAlongX;
        float _riverSide, _riverBase, _riverPhase1, _riverPhase2;
        int _blockCount, _buildingCount, _treeCount, _lampCount;

        public int InitializationOrder => 5; // straight after the district (0), which has already baked its NavMesh

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);
            _generator = context.GetService<CityDistrictGenerator>();
            Rebuild();

            // A regenerated district brings a new MaterialLibrary (and clears NightLighting), so the
            // backdrop has to be rebuilt against it or its windows stop following the day.
            context.Events.Subscribe<DistrictGeneratedEvent>(OnDistrictGenerated);
        }

        public void Shutdown()
        {
            _context?.Events.Unsubscribe<DistrictGeneratedEvent>(OnDistrictGenerated);
            _context = null;
        }

        // The GameObjects go with this one; only the runtime meshes and texture need freeing.
        void OnDestroy() => ReleaseAssets();

        void OnDistrictGenerated(DistrictGeneratedEvent evt) => Rebuild();

        // ---------------------------------------------------------------- generation entry point

        [ContextMenu("Rebuild")]
        public void Rebuild()
        {
            if (_generator == null && _context != null) _context.TryGetService(out _generator);
            if (_generator == null || _generator.Definition == null || _generator.Materials == null)
            {
                Debug.LogWarning("[NSWorld] DistrictSurroundings needs a generated CityDistrictGenerator; " +
                                 "nothing built.");
                return;
            }

            Clear();

            _definition = _generator.Definition;
            _materials = _generator.Materials;
            // Its own stream, so adding or tuning scenery never reshuffles the district itself.
            _random = new System.Random(unchecked(_definition.seed * 486187739 + 7919));

            _root = PrimitiveFactory.Empty(transform, "Surroundings").transform;
            _root.SetPositionAndRotation(_generator.transform.position, _generator.transform.rotation);

            ComputeExtents();
            PrepareMaterials();

            PlanRiver();
            PlanArterials();

            BuildStreetGrid();
            BuildOuterBlocks();
            BuildCountryGround();
            BuildRiver();
            BuildArterials();
            BuildFarmsteads();
            BuildWoods();
            BuildHills();

            int triangles = EmitBatches(out int objects);
            Debug.Log($"[NSWorld] Surroundings generated: {_blockCount} blocks, {_buildingCount} buildings, " +
                      $"{_treeCount} trees, {_lampCount} lamps in {objects} objects, {triangles} triangles.");
        }

        public void Clear()
        {
            if (_root != null)
            {
                if (Application.isPlaying) Destroy(_root.gameObject);
                else DestroyImmediate(_root.gameObject);
            }
            _root = null;
            ReleaseAssets();

            _batches.Clear();
            _riverPath.Clear();
            _corridors.Clear();
            _hillCuts.Clear();
            _farmPoints.Clear();
            _blockCount = _buildingCount = _treeCount = _lampCount = 0;
        }

        /// <summary>Runtime meshes and textures outlive their GameObjects unless destroyed explicitly.</summary>
        void ReleaseAssets()
        {
            for (int i = 0; i < _meshes.Count; i++) DestroyAsset(_meshes[i]);
            _meshes.Clear();
            DestroyAsset(_fieldTexture);
            _fieldTexture = null;
        }

        static void DestroyAsset(Object asset)
        {
            if (asset == null) return;
            if (Application.isPlaying) Destroy(asset);
            else DestroyImmediate(asset);
        }

        void ComputeExtents()
        {
            Vector2 total = _definition.TotalSize;
            _halfX = total.x * 0.5f;
            _halfZ = total.y * 0.5f;
            DistrictLayout layout = _generator.Layout;
            if (layout != null && layout.Bounds.size.x > 0f)
            {
                _halfX = layout.Bounds.extents.x;
                _halfZ = layout.Bounds.extents.z;
            }

            _pitch = _definition.blockSize + _definition.roadWidth;
            _gridHalfX = _halfX + cityRings * _pitch;
            _gridHalfZ = _halfZ + cityRings * _pitch;

            // The hills must stay clear of the grid's corners, whatever the inspector says.
            float corner = new Vector2(_gridHalfX, _gridHalfZ).magnitude;
            _hillInner = Mathf.Max(hillInnerRadius, corner + 60f);
            _hillCrest = _hillInner + Mathf.Max(60f, hillCrestRadius - hillInnerRadius);
            _hillOuter = _hillCrest + Mathf.Max(60f, hillOuterRadius - hillCrestRadius);
            _countryHalf = Mathf.Max(countryHalfExtent, _hillOuter + 60f);
        }

        void PrepareMaterials()
        {
            _lampGlow = _materials.Glow("BackdropStreetLamp", _definition.streetLightColor, 3.2f, 0.02f);
            _beacon = _materials.Glow("Beacon", new Color(1f, 0.12f, 0.15f), 4f, 0.5f);
            _lobby = _materials.Facade(FacadeStyle.Storefront, new Color(0.32f, 0.35f, 0.4f), 0.6f);
            _garden = _materials.Create("BackdropGarden", new Color(0.17f, 0.33f, 0.16f), 0f, 0.12f);
            _conifer = _materials.Create("BackdropConifer", new Color(0.07f, 0.20f, 0.12f), 0f, 0.15f);
            _foliageLight = _materials.Create("BackdropFoliageLight", new Color(0.20f, 0.34f, 0.13f), 0f, 0.18f);
            _water = _materials.Create("BackdropWater", new Color(0.10f, 0.20f, 0.27f), 0.2f, 0.93f);
            _bank = _materials.Create("BackdropRiverBank", new Color(0.28f, 0.30f, 0.18f), 0f, 0.1f);
            _barn = _materials.Create("BackdropBarn", new Color(0.46f, 0.18f, 0.14f), 0f, 0.2f);
            _barnRoof = _materials.Create("BackdropBarnRoof", new Color(0.20f, 0.21f, 0.23f), 0.3f, 0.3f);
            _roofs = new[]
            {
                _materials.Create("BackdropRoofTerracotta", new Color(0.55f, 0.25f, 0.18f), 0f, 0.25f),
                _materials.Create("BackdropRoofSlate", new Color(0.22f, 0.24f, 0.28f), 0.1f, 0.35f),
                _materials.Create("BackdropRoofBrown", new Color(0.38f, 0.27f, 0.20f), 0f, 0.25f)
            };
            _hillMaterials = new[]
            {
                _materials.Create("BackdropHillLow", new Color(0.22f, 0.30f, 0.21f), 0f, 0.05f),
                _materials.Create("BackdropHillMid", new Color(0.27f, 0.33f, 0.33f), 0f, 0.05f),
                _materials.Create("BackdropHillHigh", new Color(0.36f, 0.40f, 0.46f), 0f, 0.08f),
                _materials.Create("BackdropHillSnow", new Color(0.82f, 0.85f, 0.90f), 0f, 0.3f)
            };
        }

        // ------------------------------------------------------------------------- street grid

        /// <summary>
        /// Roads on the district's own pitch, split into junction squares and block-length links so
        /// nothing overlaps (no z-fighting at crossings) and nothing is laid over the district itself.
        /// </summary>
        void BuildStreetGrid()
        {
            int blocksX = _definition.blocksX;
            int blocksZ = _definition.blocksZ;
            float w = _definition.roadWidth;
            float s = _definition.blockSize;
            float junctionMargin = _definition.crosswalkWidth + 1.2f;

            for (int i = -cityRings; i <= blocksX + cityRings; i++)
            for (int j = -cityRings; j <= blocksZ + cityRings; j++)
            {
                if (RoadRing(i, blocksX) == 0 && RoadRing(j, blocksZ) == 0) continue; // the district's own
                var c = new Vector3(RoadX(i), 0f, RoadZ(j));
                Batch(_materials.Road, c, false).Flat(c.x - w * 0.5f, c.z - w * 0.5f, c.x + w * 0.5f,
                    c.z + w * 0.5f, RoadTopY);
            }

            for (int j = -cityRings; j <= blocksZ + cityRings; j++)
            for (int bx = -cityRings; bx < blocksX + cityRings; bx++)
            {
                if (RoadRing(j, blocksZ) == 0 && BlockRing(bx, blocksX) == 0) continue;
                RoadLink(new Vector3(BlockX(bx), 0f, RoadZ(j)), true, s, w, RoadTopY, junctionMargin);
            }

            for (int i = -cityRings; i <= blocksX + cityRings; i++)
            for (int bz = -cityRings; bz < blocksZ + cityRings; bz++)
            {
                if (RoadRing(i, blocksX) == 0 && BlockRing(bz, blocksZ) == 0) continue;
                RoadLink(new Vector3(RoadX(i), 0f, BlockZ(bz)), false, s, w, RoadTopY, junctionMargin);
            }
        }

        /// <summary>A straight piece of road with a dashed centre line, clear of the junction at each end.</summary>
        void RoadLink(Vector3 c, bool alongX, float length, float width, float topY, float margin)
        {
            Vector2 half = alongX
                ? new Vector2(length * 0.5f, width * 0.5f)
                : new Vector2(width * 0.5f, length * 0.5f);
            Batch(_materials.Road, c, false).Flat(c.x - half.x, c.z - half.y, c.x + half.x, c.z + half.y, topY);

            const float dash = 2.6f;
            const float gap = 3.4f;
            MeshBuilder marks = Batch(_materials.RoadMarking, c, false);
            float y = topY + 0.02f;
            for (float t = -length * 0.5f + margin; t + dash <= length * 0.5f - margin; t += dash + gap)
            {
                if (alongX) marks.Flat(c.x + t, c.z - 0.15f, c.x + t + dash, c.z + 0.15f, y);
                else marks.Flat(c.x - 0.15f, c.z + t, c.x + 0.15f, c.z + t + dash, y);
            }
        }

        /// <summary>
        /// A lamp post with an emissive head and no <see cref="Light"/>: a thousand real lights would
        /// sink the frame, and at this distance the glowing head (plus bloom) is all the eye reads.
        /// </summary>
        void Lamp(Vector3 position, Vector3 towardRoad, bool shadows)
        {
            float height = _definition.streetLightHeight;
            Batch(_materials.Metal, position, shadows).Column(position, 0.09f, height);

            Vector3 head = position + Vector3.up * (height - 0.08f) + towardRoad * 0.85f;
            Vector3 size = Mathf.Abs(towardRoad.x) > 0.5f
                ? new Vector3(1.9f, 0.16f, 0.42f)
                : new Vector3(0.42f, 0.16f, 1.9f);
            Batch(_lampGlow, position, false).Box(head, size, true);
            _lampCount++;
        }

        // ----------------------------------------------------------------------------- blocks

        void BuildOuterBlocks()
        {
            int blocksX = _definition.blocksX;
            int blocksZ = _definition.blocksZ;

            for (int bx = -cityRings; bx < blocksX + cityRings; bx++)
            for (int bz = -cityRings; bz < blocksZ + cityRings; bz++)
            {
                int ring = Mathf.Max(BlockRing(bx, blocksX), BlockRing(bz, blocksZ));
                if (ring == 0) continue;

                var center = new Vector3(BlockX(bx), 0f, BlockZ(bz));
                bool shadows = ring <= shadowRings;
                bool midRise = ring <= midRiseRings;
                // Parks are a little rarer downtown, where land is dear.
                bool park = _random.NextDouble() < (midRise ? parkChance * 0.7f : parkChance);

                Material interior = park ? _materials.Grass : midRise ? _materials.Courtyard : _garden;
                BlockBase(center, interior);
                BlockLights(center, shadows);

                if (park) Park(center, shadows);
                else if (midRise) MidRiseBlock(center, ring, shadows);
                else HousingBlock(center, ring, shadows);
                _blockCount++;
            }
        }

        /// <summary>Pavement ring with kerbs, and the block interior inside it (flush, never overlapping).</summary>
        void BlockBase(Vector3 c, Material interior)
        {
            float half = _definition.blockSize * 0.5f;
            float inner = half - _definition.sidewalkWidth;
            float y = PavementTopY;

            MeshBuilder pave = Batch(_materials.Sidewalk, c, false);
            pave.Flat(c.x - half, c.z + inner, c.x + half, c.z + half, y);
            pave.Flat(c.x - half, c.z - half, c.x + half, c.z - inner, y);
            pave.Flat(c.x + inner, c.z - inner, c.x + half, c.z + inner, y);
            pave.Flat(c.x - half, c.z - inner, c.x - inner, c.z + inner, y);

            pave.VerticalQuad(new Vector3(c.x - half, 0f, c.z - half), new Vector3(c.x + half, 0f, c.z - half),
                0f, y, Vector3.back);
            pave.VerticalQuad(new Vector3(c.x + half, 0f, c.z - half), new Vector3(c.x + half, 0f, c.z + half),
                0f, y, Vector3.right);
            pave.VerticalQuad(new Vector3(c.x + half, 0f, c.z + half), new Vector3(c.x - half, 0f, c.z + half),
                0f, y, Vector3.forward);
            pave.VerticalQuad(new Vector3(c.x - half, 0f, c.z + half), new Vector3(c.x - half, 0f, c.z - half),
                0f, y, Vector3.left);

            Batch(interior, c, false).Flat(c.x - inner, c.z - inner, c.x + inner, c.z + inner, y);
        }

        void BlockLights(Vector3 c, bool shadows)
        {
            float size = _definition.blockSize;
            float ring = size * 0.5f - _definition.sidewalkWidth * 0.4f;
            float spacing = _definition.streetLightSpacing * lightSpacingMultiplier;
            int perEdge = Mathf.Max(1, Mathf.RoundToInt(size / spacing));
            float step = size / perEdge;

            for (int i = 0; i < perEdge; i++)
            {
                float t = -size * 0.5f + step * (i + 0.5f);
                Lamp(c + new Vector3(t, PavementTopY, ring), Vector3.forward, shadows);
                Lamp(c + new Vector3(t, PavementTopY, -ring), Vector3.back, shadows);
                Lamp(c + new Vector3(ring, PavementTopY, t), Vector3.right, shadows);
                Lamp(c + new Vector3(-ring, PavementTopY, t), Vector3.left, shadows);
            }
        }

        void MidRiseBlock(Vector3 c, int ring, bool shadows)
        {
            int lots = Mathf.Max(1, _definition.lotsPerBlockSide);
            float inner = _definition.blockSize - _definition.sidewalkWidth * 2f;
            float lotSize = inner / lots;

            for (int lx = 0; lx < lots; lx++)
            for (int lz = 0; lz < lots; lz++)
            {
                var position = c + new Vector3(-inner * 0.5f + lotSize * (lx + 0.5f), 0f,
                    -inner * 0.5f + lotSize * (lz + 0.5f));
                float footprint = Mathf.Min(lotSize * 0.94f,
                    lotSize * (1f - _definition.lotMargin) * Rand(0.88f, 1.08f));

                bool firstRing = ring <= 1;
                bool tower = firstRing && _random.NextDouble() < towerChance;
                float height = tower ? Rand(towerHeight) : Rand(firstRing ? innerRingHeight : midRiseHeight);
                bool office = tower || _random.NextDouble() < (firstRing ? 0.55 : 0.3);

                if (office) OfficeBuilding(position, footprint, height, firstRing, tower, shadows);
                else Apartments(position, footprint, height, shadows);
                _buildingCount++;
            }
        }

        void OfficeBuilding(Vector3 p, float footprint, float height, bool podium, bool tower, bool shadows)
        {
            Material facade = _materials.Facade(FacadeStyle.Office, Pick(OfficePalette), 0.6f);
            Vector2Int uv = RandomUv();
            float y = PavementTopY;

            if (podium)
            {
                const float podiumHeight = 5f;
                Batch(_lobby, p, shadows).FacadeBox(new Vector3(p.x, y + podiumHeight * 0.5f, p.z),
                    new Vector3(footprint, podiumHeight, footprint), StorefrontModule, uv, 0f);
                y += podiumHeight;
            }

            float shaft = footprint * (podium ? 0.9f : 0.96f);
            float remaining = Mathf.Max(OfficeModule.y * 3f, height - (y - PavementTopY));
            bool setback = remaining > 24f && _random.NextDouble() < 0.5;
            float lower = WholeFloors(setback ? remaining * 0.62f : remaining, OfficeModule.y);

            MeshBuilder walls = Batch(facade, p, shadows);
            walls.FacadeBox(new Vector3(p.x, y + lower * 0.5f, p.z), new Vector3(shaft, lower, shaft),
                OfficeModule, uv, 0f);
            float top = y + lower;
            float topWidth = shaft;

            if (setback)
            {
                float upper = WholeFloors(remaining - lower, OfficeModule.y);
                topWidth = shaft * 0.7f;
                walls.FacadeBox(new Vector3(p.x, top + upper * 0.5f, p.z), new Vector3(topWidth, upper, topWidth),
                    OfficeModule, uv, lower / OfficeModule.y);
                top += upper;
            }

            MeshBuilder metal = Batch(_materials.Metal, p, shadows);
            metal.Box(new Vector3(p.x, top + 0.3f, p.z), new Vector3(topWidth * 1.02f, 0.6f, topWidth * 1.02f));
            RooftopUnit(metal, p, top + 0.6f, topWidth);

            if (tower)
            {
                // Mast and a red aviation beacon: the towers read on the night skyline from anywhere.
                metal.Column(new Vector3(p.x, top + 0.6f, p.z), 0.12f, 7f);
                Batch(_beacon, p, false).Box(new Vector3(p.x, top + 7.9f, p.z), new Vector3(0.6f, 0.6f, 0.6f), true);
            }
        }

        void Apartments(Vector3 p, float footprint, float height, bool shadows)
        {
            Material facade = _materials.Facade(FacadeStyle.Residential, Pick(ResidentialPalette), 0.2f);
            float h = WholeFloors(height, ResidentialModule.y);
            float width = footprint * 0.94f;
            float depth = footprint * Rand(0.72f, 0.94f);
            if (_random.NextDouble() < 0.5) (width, depth) = (depth, width);

            Batch(facade, p, shadows).FacadeBox(new Vector3(p.x, PavementTopY + h * 0.5f, p.z),
                new Vector3(width, h, depth), ResidentialModule, RandomUv(), 0f);
            RooftopUnit(Batch(_materials.Metal, p, shadows), p, PavementTopY + h, Mathf.Min(width, depth));
        }

        void RooftopUnit(MeshBuilder metal, Vector3 p, float roofY, float width)
        {
            var size = new Vector3(Rand(1.6f, 3.6f), Rand(1.2f, 2.2f), Rand(1.6f, 3.6f));
            float range = width * 0.3f;
            metal.Box(new Vector3(p.x + Jitter(range), roofY + size.y * 0.5f, p.z + Jitter(range)), size);
        }

        /// <summary>Detached houses with gardens and pitched roofs: the suburbs the city fades into.</summary>
        void HousingBlock(Vector3 c, int ring, bool shadows)
        {
            float inner = _definition.blockSize - _definition.sidewalkWidth * 2f;
            int lots = inner >= 40f ? 3 : 2;
            float lotSize = inner / lots;

            int minFloors = Mathf.Max(1, housingFloors.x);
            int maxFloors = Mathf.Max(minFloors, housingFloors.y);
            if (ring >= cityRings) maxFloors = Mathf.Min(maxFloors, minFloors + 1);

            for (int lx = 0; lx < lots; lx++)
            for (int lz = 0; lz < lots; lz++)
            {
                var lot = c + new Vector3(-inner * 0.5f + lotSize * (lx + 0.5f), 0f,
                    -inner * 0.5f + lotSize * (lz + 0.5f));

                if (_random.NextDouble() < 0.16)
                {
                    if (trees)
                        Tree(new Vector3(lot.x + Jitter(lotSize * 0.2f), PavementTopY, lot.z + Jitter(lotSize * 0.2f)),
                            Rand(6f, 10f), _random.NextDouble() < 0.3, shadows);
                    continue;
                }

                House(lot, lotSize, _random.Next(minFloors, maxFloors + 1), shadows);

                if (trees && _random.NextDouble() < 0.35)
                {
                    float corner = lotSize * 0.42f;
                    var at = new Vector3(lot.x + (_random.NextDouble() < 0.5 ? -corner : corner), PavementTopY,
                        lot.z + (_random.NextDouble() < 0.5 ? -corner : corner));
                    Tree(at, Rand(5f, 8f), false, shadows);
                }
            }
        }

        void House(Vector3 lot, float lotSize, int floors, bool shadows)
        {
            float w = lotSize * Rand(0.55f, 0.8f);
            float d = lotSize * Rand(0.55f, 0.8f);
            float slackX = Mathf.Max(0f, (lotSize * 0.86f - w) * 0.5f);
            float slackZ = Mathf.Max(0f, (lotSize * 0.86f - d) * 0.5f);
            var p = new Vector3(lot.x + Jitter(slackX), 0f, lot.z + Jitter(slackZ));

            Material facade = _materials.Facade(FacadeStyle.Residential, Pick(ResidentialPalette), 0.2f);
            float h = floors * ResidentialModule.y;
            bool pitched = _random.NextDouble() < 0.72;

            MeshBuilder walls = Batch(facade, p, shadows);
            walls.FacadeBox(new Vector3(p.x, PavementTopY + h * 0.5f, p.z), new Vector3(w, h, d),
                ResidentialModule, RandomUv(), 0f, !pitched);

            if (pitched)
                GableRoof(walls, Batch(Pick(_roofs), p, shadows), new Vector3(p.x, PavementTopY + h, p.z),
                    w, d, Rand(28f, 38f), 0.45f);
            _buildingCount++;
        }

        void Park(Vector3 c, bool shadows)
        {
            float inner = _definition.blockSize - _definition.sidewalkWidth * 2f;
            float reach = inner * 0.5f - 2.5f;

            bool pond = _random.NextDouble() < 0.35;
            float pondHalf = inner * 0.16f;
            var pondCenter = new Vector2(c.x + Jitter(inner * 0.14f), c.z + Jitter(inner * 0.14f));
            if (pond)
                Batch(_water, c, false).Flat(pondCenter.x - pondHalf, pondCenter.y - pondHalf,
                    pondCenter.x + pondHalf, pondCenter.y + pondHalf, PavementTopY + 0.05f);

            if (!trees) return;
            int count = 9 + _random.Next(9);
            for (int i = 0; i < count; i++)
            {
                var at = new Vector3(c.x + Jitter(reach), PavementTopY, c.z + Jitter(reach));
                if (pond && Mathf.Abs(at.x - pondCenter.x) < pondHalf + 3f &&
                    Mathf.Abs(at.z - pondCenter.y) < pondHalf + 3f) continue;
                Tree(at, Rand(6f, 11f), _random.NextDouble() < 0.25, shadows);
            }
        }

        // ------------------------------------------------------------------------- countryside

        /// <summary>
        /// Four big quads framing the city grid, textured with a generated patchwork of fields. One
        /// texture instead of hundreds of coloured slabs: a single draw call for the whole landscape.
        /// </summary>
        void BuildCountryGround()
        {
            float l = _countryHalf;
            _fieldTexture = BuildFieldTexture(l);

            Material ground = _materials.Create("BackdropFields", Color.white, 0f, 0.08f);
            if (ground.HasProperty(BaseMapId)) ground.SetTexture(BaseMapId, _fieldTexture);
            if (ground.HasProperty(MainTexId)) ground.SetTexture(MainTexId, _fieldTexture);

            MeshBuilder b = Batch(ground, NoSector, false);
            CountryRect(b, -l, _gridHalfZ, l, l, l);
            CountryRect(b, -l, -l, l, -_gridHalfZ, l);
            CountryRect(b, _gridHalfX, -_gridHalfZ, l, _gridHalfZ, l);
            CountryRect(b, -l, -_gridHalfZ, -_gridHalfX, _gridHalfZ, l);
        }

        static void CountryRect(MeshBuilder b, float x0, float z0, float x1, float z1, float l)
        {
            b.Quad(new Vector3(x0, CountryTopY, z0), new Vector3(x1, CountryTopY, z0),
                new Vector3(x1, CountryTopY, z1), new Vector3(x0, CountryTopY, z1), Vector3.up,
                Uv(x0, z0), Uv(x1, z0), Uv(x1, z1), Uv(x0, z1));

            Vector2 Uv(float x, float z) => new Vector2((x + l) / (2f * l), (z + l) / (2f * l));
        }

        /// <summary>
        /// Parcels of <see cref="ParcelSize"/> metres, each ploughed into strips along one axis, with
        /// dark hedge lines between parcels and a meadow band where the town meets the farmland.
        /// </summary>
        Texture2D BuildFieldTexture(float l)
        {
            const int size = 512;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = "NSWorld_FieldPatchwork",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };

            var pixels = new Color32[size * size];
            float metresPerPixel = 2f * l / size;
            int seed = _definition.seed;
            var grainOffset = new Vector2(Rand(0f, 500f), Rand(0f, 500f));

            for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                float x = -l + (px + 0.5f) * metresPerPixel;
                float z = -l + (py + 0.5f) * metresPerPixel;
                float outside = Outside(new Vector2(x, z));
                float grain = Mathf.PerlinNoise(grainOffset.x + x * 0.021f, grainOffset.y + z * 0.021f);

                Color color;
                if (outside < meadowWidth)
                {
                    color = MeadowColor * (0.9f + 0.16f * grain);
                }
                else
                {
                    int cx = Mathf.FloorToInt((x + l) / ParcelSize);
                    int cz = Mathf.FloorToInt((z + l) / ParcelSize);
                    uint parcel = Hash(seed, cx, cz);
                    bool stripsAlongX = (parcel & 1u) == 0u;
                    float stripWidth = 36f + ((parcel >> 4) & 63u);
                    float localX = x + l - cx * ParcelSize;
                    float localZ = z + l - cz * ParcelSize;
                    float across = stripsAlongX ? localZ : localX;
                    int strip = Mathf.FloorToInt(across / stripWidth);

                    uint field = Hash(seed ^ 0x2F6B1, cx * 64 + strip, cz);
                    color = FieldPalette[(int)(field % (uint)FieldPalette.Length)] *
                            (0.9f + ((field >> 8) & 255u) / 255f * 0.18f);
                    color *= 0.92f + 0.14f * grain;

                    float parcelEdge = Mathf.Min(Mathf.Min(localX, ParcelSize - localX),
                        Mathf.Min(localZ, ParcelSize - localZ));
                    float stripEdge = Mathf.Min(across - strip * stripWidth, (strip + 1) * stripWidth - across);
                    if (parcelEdge < metresPerPixel) color = HedgeColor;
                    else if (stripEdge < metresPerPixel * 0.5f) color = Color.Lerp(color, HedgeColor, 0.45f);

                    color = Color.Lerp(MeadowColor, color, Mathf.InverseLerp(meadowWidth, meadowWidth + 45f, outside));
                }

                color.a = 1f;
                pixels[py * size + px] = color;
            }

            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        void PlanRiver()
        {
            if (!river) return;

            _riverAlongX = _random.NextDouble() < 0.5;
            _riverSide = _random.NextDouble() < 0.5 ? -1f : 1f;
            _riverPhase1 = Rand(0f, Mathf.PI * 2f);
            _riverPhase2 = Rand(0f, Mathf.PI * 2f);
            float gridAcross = _riverAlongX ? _gridHalfZ : _gridHalfX;
            _riverBase = gridAcross + meadowWidth * 0.6f + riverWidth * 0.5f + 75f;

            // No room between the town and the hills: skip the river rather than bury it.
            if (_riverBase + 60f > _hillInner - 80f) return;

            float limit = _hillInner + 140f;
            for (float u = -limit; u <= limit; u += 24f)
            {
                float v = RiverOffset(u);
                Vector2 p = _riverAlongX ? new Vector2(u, v) : new Vector2(v, u);
                if (p.magnitude <= limit) _riverPath.Add(p);
            }

            // Where the river meets the hills, carve a valley so it visibly flows out of them.
            for (int i = 0; i < _riverPath.Count - 1; i++)
            {
                float r0 = _riverPath[i].magnitude - _hillInner;
                float r1 = _riverPath[i + 1].magnitude - _hillInner;
                if (r0 * r1 <= 0f)
                    _hillCuts.Add((Mathf.Atan2(_riverPath[i].y, _riverPath[i].x) * Mathf.Rad2Deg, 7f, 0.8f));
            }
        }

        float RiverOffset(float u) =>
            _riverSide * (_riverBase + 42f * Mathf.Sin(u * 0.0087f + _riverPhase1) +
                          16f * Mathf.Sin(u * 0.027f + _riverPhase2));

        void BuildRiver()
        {
            if (_riverPath.Count < 2) return;

            float half = riverWidth * 0.5f;
            const float bank = 6f;
            for (int i = 0; i < _riverPath.Count - 1; i++)
            {
                Vector2 p0 = _riverPath[i];
                Vector2 p1 = _riverPath[i + 1];
                Vector2 n0 = RiverNormal(i);
                Vector2 n1 = RiverNormal(i + 1);
                var at = new Vector3(p0.x, 0f, p0.y);

                Batch(_water, at, false).Quad(Flat3(p0 - n0 * half, RiverTopY), Flat3(p1 - n1 * half, RiverTopY),
                    Flat3(p1 + n1 * half, RiverTopY), Flat3(p0 + n0 * half, RiverTopY), Vector3.up);

                MeshBuilder banks = Batch(_bank, at, false);
                banks.Quad(Flat3(p0 + n0 * half, BankTopY), Flat3(p1 + n1 * half, BankTopY),
                    Flat3(p1 + n1 * (half + bank), BankTopY), Flat3(p0 + n0 * (half + bank), BankTopY), Vector3.up);
                banks.Quad(Flat3(p0 - n0 * (half + bank), BankTopY), Flat3(p1 - n1 * (half + bank), BankTopY),
                    Flat3(p1 - n1 * half, BankTopY), Flat3(p0 - n0 * half, BankTopY), Vector3.up);

                // Willows along the banks make the water read as a river from a distance.
                if (trees && i % 3 == 0 && _random.NextDouble() < 0.6)
                {
                    float side = _random.NextDouble() < 0.5 ? -1f : 1f;
                    Vector2 q = p0 + n0 * (side * (half + Rand(9f, 18f)));
                    if (ClearOfRoads(q, 3f) && Outside(q) > 8f && q.magnitude < _hillInner)
                        Tree(Flat3(q, CountryTopY), Rand(7f, 11f), false, false);
                }
            }
        }

        Vector2 RiverNormal(int i)
        {
            Vector2 a = _riverPath[Mathf.Max(0, i - 1)];
            Vector2 b = _riverPath[Mathf.Min(_riverPath.Count - 1, i + 1)];
            Vector2 t = (b - a).normalized;
            return new Vector2(-t.y, t.x);
        }

        void PlanArterials()
        {
            if (!arterialRoads) return;

            float end = _hillInner + 110f;
            for (int dir = 0; dir < 4; dir++)
            {
                // 0 north, 1 east, 2 south, 3 west — each continues an inner grid road.
                bool alongZ = dir % 2 == 0;
                float sign = dir < 2 ? 1f : -1f;
                float lateral = alongZ
                    ? RoadX(PickInnerRoad(_definition.blocksX))
                    : RoadZ(PickInnerRoad(_definition.blocksZ));
                float start = alongZ ? _gridHalfZ : _gridHalfX;

                Vector2 origin = alongZ ? new Vector2(lateral, sign * start) : new Vector2(sign * start, lateral);
                Vector2 target = alongZ ? new Vector2(lateral, sign * end) : new Vector2(sign * end, lateral);
                _corridors.Add((origin, target, _definition.roadWidth * 0.5f));
                // A shallow pass where the road meets the hills.
                _hillCuts.Add((Mathf.Atan2(target.y, target.x) * Mathf.Rad2Deg, 4.5f, 0.45f));
            }
        }

        int PickInnerRoad(int blocks) => blocks >= 2 ? 1 + _random.Next(blocks - 1) : 0;

        void BuildArterials()
        {
            foreach (var (start, end, halfWidth) in _corridors)
            {
                bool alongX = Mathf.Abs(end.x - start.x) > Mathf.Abs(end.y - start.y);
                float a0 = alongX ? start.x : start.y;
                float a1 = alongX ? end.x : end.y;
                float lateral = alongX ? start.y : start.x;
                float direction = Mathf.Sign(a1 - a0);
                float length = Mathf.Abs(a1 - a0);

                // Pieces of ~60 m so each lands in its own sector and culls on its own.
                int pieces = Mathf.Max(1, Mathf.CeilToInt(length / 60f));
                float pieceLength = length / pieces;
                for (int k = 0; k < pieces; k++)
                {
                    float along = a0 + direction * pieceLength * (k + 0.5f);
                    RoadLink(Axis3(alongX, along, lateral, 0f), alongX, pieceLength, halfWidth * 2f,
                        ArterialTopY, 1.5f);
                }

                // A bridge where the road crosses the river.
                bool bridge = false;
                float crossing = 0f;
                float bridgeHalf = riverWidth * 0.5f + 8f;
                if (_riverPath.Count > 1 && alongX != _riverAlongX)
                {
                    crossing = RiverOffset(lateral);
                    bridge = crossing > Mathf.Min(a0, a1) && crossing < Mathf.Max(a0, a1);
                }
                if (bridge)
                {
                    Vector3 at = Axis3(alongX, crossing, lateral, 0f);
                    MeshBuilder metal = Batch(_materials.Metal, at, false);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        Vector3 center = Axis3(alongX, crossing, lateral + side * (halfWidth + 0.2f),
                            ArterialTopY + 0.55f);
                        Vector3 size = alongX
                            ? new Vector3(bridgeHalf * 2f, 1.1f, 0.35f)
                            : new Vector3(0.35f, 1.1f, bridgeHalf * 2f);
                        metal.Box(center, size);
                    }
                }

                // Staggered lamps: at night a string of lights running out to the hills.
                const float lampSpacing = 44f;
                int lampIndex = 0;
                for (float t = 20f; t < length - 10f; t += lampSpacing, lampIndex++)
                {
                    float along = a0 + direction * t;
                    if (bridge && Mathf.Abs(along - crossing) < bridgeHalf + 2f) continue;
                    float side = lampIndex % 2 == 0 ? 1f : -1f;
                    Vector3 position = Axis3(alongX, along, lateral + side * (halfWidth + 1.2f), CountryTopY);
                    Vector3 towardRoad = alongX ? new Vector3(0f, 0f, -side) : new Vector3(-side, 0f, 0f);
                    Lamp(position, towardRoad, false);
                }
            }
        }

        /// <summary>A point given its coordinate along a road's axis and across it.</summary>
        static Vector3 Axis3(bool alongX, float along, float lateral, float y) =>
            alongX ? new Vector3(along, y, lateral) : new Vector3(lateral, y, along);

        void BuildFarmsteads()
        {
            for (int f = 0; f < farmsteads; f++)
            {
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    if (!TryPickOpenPoint(out Vector2 p, 30f, meadowWidth + 30f)) break;
                    bool crowded = false;
                    for (int i = 0; i < _farmPoints.Count && !crowded; i++)
                        crowded = (_farmPoints[i] - p).sqrMagnitude < 110f * 110f;
                    if (crowded) continue;

                    _farmPoints.Add(p);
                    Farmstead(p);
                    break;
                }
            }
        }

        /// <summary>A farmhouse (lit windows at night — the countryside is not pitch black) and a barn.</summary>
        void Farmstead(Vector2 p)
        {
            var c = new Vector3(p.x, CountryTopY, p.y);
            bool alongZ = _random.NextDouble() < 0.5;

            float hw = Rand(9f, 12f), hd = Rand(7.5f, 9.5f);
            if (alongZ) (hw, hd) = (hd, hw);
            float h = 2f * ResidentialModule.y;
            Material wall = _materials.Facade(FacadeStyle.Residential, Pick(FarmhousePalette), 0.2f);
            MeshBuilder walls = Batch(wall, c, false);
            walls.FacadeBox(c + Vector3.up * (h * 0.5f), new Vector3(hw, h, hd), ResidentialModule, RandomUv(), 0f,
                false);
            GableRoof(walls, Batch(Pick(_roofs), c, false), c + Vector3.up * h, hw, hd, 38f, 0.5f);

            float barnSide = _random.NextDouble() < 0.5 ? -1f : 1f;
            float offset = Rand(19f, 25f) * barnSide;
            Vector3 barnCenter = alongZ ? c + new Vector3(0f, 0f, offset) : c + new Vector3(offset, 0f, 0f);
            float bw = Rand(18f, 26f), bd = Rand(10f, 13f), bh = Rand(5f, 7f);
            if (alongZ) (bw, bd) = (bd, bw);
            MeshBuilder barn = Batch(_barn, barnCenter, false);
            barn.Box(barnCenter + Vector3.up * (bh * 0.5f), new Vector3(bw, bh, bd));
            GableRoof(barn, Batch(_barnRoof, barnCenter, false), barnCenter + Vector3.up * bh, bw, bd, 26f, 0.4f);
            _buildingCount += 2;

            if (!trees) return;
            // Shelter trees on the far side from the barn.
            Vector3 away = (c - barnCenter).normalized;
            float baseAngle = Mathf.Atan2(away.z, away.x);
            int count = 3 + _random.Next(4);
            for (int i = 0; i < count; i++)
            {
                float angle = baseAngle + Jitter(1.2f);
                float distance = Rand(13f, 24f);
                var at = new Vector3(c.x + Mathf.Cos(angle) * distance, CountryTopY, c.z + Mathf.Sin(angle) * distance);
                Tree(at, Rand(7f, 12f), _random.NextDouble() < 0.3, false);
            }
        }

        void BuildWoods()
        {
            if (!trees) return;

            for (int w = 0; w < treeClusters; w++)
            {
                if (!TryPickOpenPoint(out Vector2 center, 6f, 12f)) continue;
                float radius = Rand(14f, 55f);
                int count = 5 + _random.Next(Mathf.Max(1, (int)(radius * 0.4f)));
                float coniferShare = _random.NextDouble() < 0.4 ? 0.8f : 0.15f;

                for (int i = 0; i < count; i++)
                {
                    Vector2 q = center + RandomInCircle(radius);
                    if (!IsOpenLand(q, 2f)) continue;
                    Tree(Flat3(q, CountryTopY), Rand(6.5f, 13f), _random.NextDouble() < coniferShare, false);
                }
            }

            // Tree lines along parcel boundaries, where the texture draws its hedges.
            int boundaries = Mathf.FloorToInt(2f * _countryHalf / ParcelSize);
            for (int h = 0; h < hedgerows && boundaries > 1; h++)
            {
                bool alongX = _random.NextDouble() < 0.5;
                float lateral = -_countryHalf + ParcelSize * (1 + _random.Next(boundaries - 1));
                float first = Rand(-_hillInner, _hillInner);
                float length = Rand(100f, 320f);
                float step = Rand(11f, 16f);

                for (float t = 0f; t < length; t += step)
                {
                    float along = first + t;
                    Vector2 q = alongX ? new Vector2(along, lateral) : new Vector2(lateral, along);
                    q += new Vector2(Jitter(1.5f), Jitter(1.5f));
                    if (Outside(q) < meadowWidth || !IsOpenLand(q, 2f)) continue;
                    Tree(Flat3(q, CountryTopY), Rand(6f, 10f), _random.NextDouble() < 0.2, false);
                }
            }

            // Lone trees scattered over the meadow band at the edge of town.
            float band = Mathf.Max(_gridHalfX, _gridHalfZ) + meadowWidth;
            for (int i = 0; i < meadowTrees; i++)
            {
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    var q = new Vector2(Rand(-band, band), Rand(-band, band));
                    float outside = Outside(q);
                    if (outside < 8f || outside > meadowWidth || !IsOpenLand(q, 2f)) continue;
                    Tree(Flat3(q, CountryTopY), Rand(6f, 12f), _random.NextDouble() < 0.25, false);
                    break;
                }
            }
        }

        bool TryPickOpenPoint(out Vector2 point, float clearance, float minOutside)
        {
            float reach = _hillInner - 10f;
            for (int attempt = 0; attempt < 24; attempt++)
            {
                var p = new Vector2(Rand(-reach, reach), Rand(-reach, reach));
                if (p.magnitude > reach || Outside(p) < minOutside) continue;
                if (!IsOpenLand(p, clearance)) continue;
                point = p;
                return true;
            }
            point = default;
            return false;
        }

        /// <summary>True where scenery can stand: outside the town, short of the hills, off roads and water.</summary>
        bool IsOpenLand(Vector2 p, float clearance)
        {
            if (Outside(p) < 6f) return false;
            if (p.magnitude > _hillInner + 15f) return false;
            if (_riverPath.Count > 1 && DistanceToRiver(p) < riverWidth * 0.5f + 6f + clearance) return false;
            for (int i = 0; i < _farmPoints.Count; i++)
                if ((_farmPoints[i] - p).sqrMagnitude < (40f + clearance) * (40f + clearance)) return false;
            return ClearOfRoads(p, clearance);
        }

        bool ClearOfRoads(Vector2 p, float clearance)
        {
            foreach (var (start, end, halfWidth) in _corridors)
                if (DistanceToSegment(p, start, end) < halfWidth + 3f + clearance) return false;
            return true;
        }

        float DistanceToRiver(Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < _riverPath.Count - 1; i++)
                best = Mathf.Min(best, DistanceToSegment(p, _riverPath[i], _riverPath[i + 1]));
            return best;
        }

        static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lengthSq = ab.sqrMagnitude;
            float t = lengthSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq) : 0f;
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>How far outside the extended city grid a point is (negative inside).</summary>
        float Outside(Vector2 p) => Mathf.Max(Mathf.Abs(p.x) - _gridHalfX, Mathf.Abs(p.y) - _gridHalfZ);

        // ------------------------------------------------------------------------------ hills

        /// <summary>
        /// A ring of flat-shaded hills: crest height varies around the ring from looped Perlin noise
        /// (sampled on a circle so it wraps seamlessly), the radial profile rises to a crest and falls
        /// away behind it, and a skirt drops below the ground so no open edge shows. At 900–1400 m the
        /// fog turns it into a hazy silhouette by day and hides it entirely at night.
        /// </summary>
        void BuildHills()
        {
            int segments = hillSegments;
            int rings = hillRings;
            var grid = new Vector3[segments, rings + 2];
            float crestT = Mathf.Clamp((_hillCrest - _hillInner) / (_hillOuter - _hillInner), 0.05f, 0.95f);
            _hillNoise = new Vector2(Rand(0f, 900f), Rand(0f, 900f));
            float radialJitter = (_hillOuter - _hillInner) / (rings * 4f);

            for (int a = 0; a < segments; a++)
            {
                float theta = a * Mathf.PI * 2f / segments;
                float cos = Mathf.Cos(theta);
                float sin = Mathf.Sin(theta);
                float crest = RidgeHeight(cos, sin) * (1f - CutAt(theta * Mathf.Rad2Deg));

                for (int k = 0; k <= rings; k++)
                {
                    float t = (float)k / rings;
                    float r = Mathf.Lerp(_hillInner, _hillOuter, t) + (k > 0 ? Jitter(radialJitter) : 0f);
                    float profile = t <= crestT
                        ? Mathf.SmoothStep(0f, 1f, t / crestT)
                        : Mathf.Lerp(1f, 0.6f, (t - crestT) / (1f - crestT));
                    float x = cos * r;
                    float z = sin * r;
                    float detail = 0.62f + 0.76f * Mathf.PerlinNoise(_hillNoise.x + x * 0.0042f,
                        _hillNoise.y + z * 0.0042f);
                    // The first ring sits just under the fields so the hills grow out of them seamlessly.
                    float y = k == 0 ? -0.6f : crest * profile * detail * Rand(0.93f, 1.07f);
                    grid[a, k] = new Vector3(x, y, z);
                }
                grid[a, rings + 1] = new Vector3(cos * (_hillOuter + 2f), -40f, sin * (_hillOuter + 2f));
            }

            for (int a = 0; a < segments; a++)
            {
                int a1 = (a + 1) % segments;
                for (int k = 0; k <= rings; k++)
                {
                    Vector3 v00 = grid[a, k], v10 = grid[a1, k], v11 = grid[a1, k + 1], v01 = grid[a, k + 1];
                    if (((a + k) & 1) == 0)
                    {
                        HillTriangle(v00, v10, v11);
                        HillTriangle(v00, v11, v01);
                    }
                    else
                    {
                        HillTriangle(v00, v10, v01);
                        HillTriangle(v10, v11, v01);
                    }
                }
            }
        }

        void HillTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            float top = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            float f = top / Mathf.Max(1f, hillHeight.y);
            int band = f < 0.2f ? 0 : f < 0.5f ? 1 : f < 0.8f || hillHeight.y < 180f ? 2 : 3;
            Batch(_hillMaterials[band], NoSector, false).Triangle(a, b, c, Vector3.up, Vector2.zero);
        }

        float RidgeHeight(float cos, float sin)
        {
            float n = 0f, amplitude = 1f, norm = 0f, frequency = 1.6f;
            for (int o = 0; o < 4; o++)
            {
                n += amplitude * Mathf.PerlinNoise(_hillNoise.x + cos * frequency, _hillNoise.y + sin * frequency);
                norm += amplitude;
                amplitude *= 0.5f;
                frequency *= 2.2f;
            }
            n = Mathf.Clamp01((n / norm - 0.28f) / 0.44f);

            // Sparse sharper peaks on top of the rolling ridge.
            float peaks = Mathf.Pow(Mathf.Clamp01(Mathf.PerlinNoise(_hillNoise.x + 40f + cos * 5.5f,
                _hillNoise.y + 40f + sin * 5.5f)), 3f);
            return Mathf.Lerp(hillHeight.x, hillHeight.y, Mathf.Clamp01(n * 0.8f + peaks * 0.6f));
        }

        float CutAt(float degrees)
        {
            float cut = 0f;
            foreach (var (angle, width, depth) in _hillCuts)
            {
                float delta = Mathf.DeltaAngle(degrees, angle) / width;
                cut = Mathf.Max(cut, depth * Mathf.Exp(-delta * delta));
            }
            return cut;
        }

        // ------------------------------------------------------------------------ shapes

        void Tree(Vector3 basePosition, float height, bool conifer, bool shadows)
        {
            float trunkHeight = height * (conifer ? 0.3f : 0.42f);
            Batch(_materials.TreeTrunk, basePosition, shadows)
                .Column(basePosition, 0.12f + height * 0.012f, trunkHeight + 0.5f);

            if (conifer)
            {
                MeshBuilder crown = Batch(_conifer, basePosition, shadows);
                float radius = height * Rand(0.22f, 0.3f);
                Vector3 lowest = basePosition + Vector3.up * (trunkHeight * 0.7f);
                float crownHeight = height - trunkHeight * 0.7f;
                Cone(crown, lowest, radius, crownHeight * 0.62f);
                Cone(crown, lowest + Vector3.up * (crownHeight * 0.38f), radius * 0.72f, crownHeight * 0.62f);
            }
            else
            {
                MeshBuilder crown = Batch(_random.NextDouble() < 0.5 ? _materials.Foliage : _foliageLight,
                    basePosition, shadows);
                float radius = height * Rand(0.26f, 0.34f);
                Blob(crown, basePosition + Vector3.up * (height - radius * 1.05f), radius);
            }
            _treeCount++;
        }

        /// <summary>A six-sided cone, radii jittered so no two conifers are identical.</summary>
        void Cone(MeshBuilder b, Vector3 baseCenter, float radius, float height)
        {
            const int sides = 6;
            float phase = Rand(0f, Mathf.PI * 2f);
            for (int k = 0; k < sides; k++)
            {
                float angle = phase + k * Mathf.PI * 2f / sides;
                float r = radius * Rand(0.85f, 1.1f);
                _ringA[k] = baseCenter + new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
            }

            Vector3 apex = baseCenter + Vector3.up * height;
            for (int k = 0; k < sides; k++)
            {
                Vector3 p0 = _ringA[k];
                Vector3 p1 = _ringA[(k + 1) % sides];
                b.Triangle(p0, p1, apex, (p0 + p1 + apex) / 3f - baseCenter, Vector2.zero);
            }
        }

        /// <summary>A faceted, roughly round crown: two staggered rings of six plus top and bottom points.</summary>
        void Blob(MeshBuilder b, Vector3 center, float radius)
        {
            const int sides = 6;
            float step = Mathf.PI * 2f / sides;
            float vertical = radius * 1.1f;
            float phase = Rand(0f, step);

            for (int k = 0; k < sides; k++)
            {
                float lower = phase + k * step;
                float upper = lower + step * 0.5f;
                float rl = radius * Rand(0.85f, 1.12f);
                float ru = radius * Rand(0.62f, 0.8f);
                _ringA[k] = center + new Vector3(Mathf.Cos(lower) * rl, -0.2f * vertical + Jitter(0.08f * radius),
                    Mathf.Sin(lower) * rl);
                _ringB[k] = center + new Vector3(Mathf.Cos(upper) * ru, 0.45f * vertical + Jitter(0.08f * radius),
                    Mathf.Sin(upper) * ru);
            }

            Vector3 top = center + Vector3.up * vertical;
            Vector3 bottom = center - Vector3.up * (vertical * 0.72f);
            for (int k = 0; k < sides; k++)
            {
                int k1 = (k + 1) % sides;
                BlobFace(b, center, _ringA[k1], _ringA[k], bottom);
                BlobFace(b, center, _ringA[k], _ringA[k1], _ringB[k]);
                BlobFace(b, center, _ringB[k], _ringA[k1], _ringB[k1]);
                BlobFace(b, center, _ringB[k], _ringB[k1], top);
            }
        }

        static void BlobFace(MeshBuilder b, Vector3 center, Vector3 p0, Vector3 p1, Vector3 p2) =>
            b.Triangle(p0, p1, p2, (p0 + p1 + p2) / 3f - center, Vector2.zero);

        /// <summary>
        /// A pitched roof over a <paramref name="w"/> × <paramref name="d"/> footprint whose wall tops are
        /// at <paramref name="eaveCenter"/>. The ridge runs along the longer side; the slopes pass exactly
        /// through the wall tops and overhang beyond them, and the gable triangles go into the walls'
        /// batch so they share the facade material.
        /// </summary>
        static void GableRoof(MeshBuilder gables, MeshBuilder roof, Vector3 eaveCenter, float w, float d,
            float pitchDegrees, float overhang)
        {
            bool ridgeAlongX = w >= d;
            Vector3 along = ridgeAlongX ? Vector3.right : Vector3.forward;
            Vector3 across = ridgeAlongX ? Vector3.forward : Vector3.right;
            float halfLength = (ridgeAlongX ? w : d) * 0.5f;
            float halfSpan = (ridgeAlongX ? d : w) * 0.5f;
            float slope = Mathf.Tan(pitchDegrees * Mathf.Deg2Rad);
            float rise = halfSpan * slope;
            float eaveDrop = overhang * slope;
            float length = halfLength + overhang;
            float span = halfSpan + overhang;

            Vector3 ridgeA = eaveCenter - along * length + Vector3.up * rise;
            Vector3 ridgeB = eaveCenter + along * length + Vector3.up * rise;
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 eaveA = eaveCenter - along * length + across * (side * span) - Vector3.up * eaveDrop;
                Vector3 eaveB = eaveCenter + along * length + across * (side * span) - Vector3.up * eaveDrop;
                Vector3 normal = (Vector3.up * span + across * (side * (rise + eaveDrop))).normalized;
                roof.Quad(eaveA, eaveB, ridgeB, ridgeA, normal);
            }

            Vector2 wallUv = FacadeTextures.SolidWallUv;
            foreach (float end in new[] { -1f, 1f })
            {
                Vector3 wallCenter = eaveCenter + along * (end * halfLength);
                gables.Triangle(wallCenter - across * halfSpan, wallCenter + across * halfSpan,
                    wallCenter + Vector3.up * rise, along * end, wallUv);
            }
        }

        // ------------------------------------------------------------------------------ batching

        MeshBuilder Batch(Material material, Vector3 position, bool shadows) =>
            Batch(material, SectorOf(position), shadows);

        MeshBuilder Batch(Material material, int sector, bool shadows)
        {
            var key = (material, sector, shadows);
            if (!_batches.TryGetValue(key, out MeshBuilder builder))
            {
                builder = new MeshBuilder();
                _batches[key] = builder;
            }
            return builder;
        }

        /// <summary>One of eight compass wedges around the district centre.</summary>
        static int SectorOf(Vector3 position)
        {
            float angle = Mathf.Atan2(position.z, position.x);
            int sector = Mathf.FloorToInt((angle + Mathf.PI) / (Mathf.PI * 2f) * SectorCount);
            return Mathf.Clamp(sector, 0, SectorCount - 1);
        }

        int EmitBatches(out int objects)
        {
            int triangles = 0;
            objects = 0;

            foreach (var pair in _batches)
            {
                MeshBuilder builder = pair.Value;
                if (builder.IsEmpty) continue;

                var (material, sector, shadows) = pair.Key;
                string name = sector == NoSector
                    ? material.name
                    : $"{material.name}_{sector}{(shadows ? "_Shadowed" : "")}";

                Mesh mesh = builder.ToMesh(name);
                _meshes.Add(mesh);

                GameObject go = PrimitiveFactory.Empty(_root, name);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var meshRenderer = go.AddComponent<MeshRenderer>();
                meshRenderer.sharedMaterial = material;
                meshRenderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                meshRenderer.receiveShadows = true;
                meshRenderer.lightProbeUsage = LightProbeUsage.Off;
                meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

                triangles += builder.TriangleCount;
                objects++;
            }

            _batches.Clear();
            return triangles;
        }

        // ---------------------------------------------------------------------------- grid maths

        float RoadX(int i) => -_halfX + _definition.roadWidth * 0.5f + i * _pitch;
        float RoadZ(int j) => -_halfZ + _definition.roadWidth * 0.5f + j * _pitch;
        float BlockX(int bx) => -_halfX + _definition.roadWidth + _definition.blockSize * 0.5f + bx * _pitch;
        float BlockZ(int bz) => -_halfZ + _definition.roadWidth + _definition.blockSize * 0.5f + bz * _pitch;

        /// <summary>How many blocks outside the district a block column/row is (0 = inside).</summary>
        static int BlockRing(int index, int blocks) =>
            index < 0 ? -index : index >= blocks ? index - blocks + 1 : 0;

        /// <summary>How many blocks outside the district a road line is (0 = one of the district's).</summary>
        static int RoadRing(int index, int blocks) =>
            index < 0 ? -index : index > blocks ? index - blocks : 0;

        // --------------------------------------------------------------------------------- utils

        float Rand(float min, float max) => min + (float)_random.NextDouble() * (max - min);
        float Rand(Vector2 range) => Rand(range.x, range.y);
        float Jitter(float amount) => ((float)_random.NextDouble() * 2f - 1f) * amount;
        T Pick<T>(T[] options) => options[_random.Next(options.Length)];

        Vector2Int RandomUv() =>
            new Vector2Int(_random.Next(FacadeTextures.Modules), _random.Next(FacadeTextures.Modules));

        Vector2 RandomInCircle(float radius)
        {
            float angle = Rand(0f, Mathf.PI * 2f);
            float r = radius * Mathf.Sqrt((float)_random.NextDouble());
            return new Vector2(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r);
        }

        static Vector3 Flat3(Vector2 p, float y) => new Vector3(p.x, y, p.y);

        static float WholeFloors(float height, float floorHeight) =>
            Mathf.Max(floorHeight, Mathf.Round(height / floorHeight) * floorHeight);

        /// <summary>Small deterministic integer hash (for the field texture), independent of call order.</summary>
        static uint Hash(int seed, int x, int y)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u;
                h ^= (uint)x * 0x85EBCA77u;
                h = (h << 13) | (h >> 19);
                h ^= (uint)y * 0xC2B2AE3Du;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h;
            }
        }

        // ------------------------------------------------------------------------- mesh builder

        /// <summary>
        /// Accumulates geometry for one merged mesh. Quads and triangles take an outward normal and
        /// fix their own winding, so callers can list corners in whichever order is natural.
        /// </summary>
        sealed class MeshBuilder
        {
            readonly List<Vector3> _vertices = new List<Vector3>();
            readonly List<Vector3> _normals = new List<Vector3>();
            readonly List<Vector2> _uvs = new List<Vector2>();
            readonly List<int> _triangles = new List<int>();

            public bool IsEmpty => _triangles.Count == 0;
            public int TriangleCount => _triangles.Count / 3;

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal) =>
                Quad(a, b, c, d, normal, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);

            /// <param name="a">Corners a–d go round the quad in order, either direction.</param>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal,
                Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
            {
                int start = _vertices.Count;
                _vertices.Add(a);
                _vertices.Add(b);
                _vertices.Add(c);
                _vertices.Add(d);
                for (int i = 0; i < 4; i++) _normals.Add(normal);
                _uvs.Add(uvA);
                _uvs.Add(uvB);
                _uvs.Add(uvC);
                _uvs.Add(uvD);

                // Unity treats a triangle as front-facing on the side of cross(b - a, c - a).
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) >= 0f)
                {
                    AddTriangle(start, start + 1, start + 2);
                    AddTriangle(start, start + 2, start + 3);
                }
                else
                {
                    AddTriangle(start, start + 2, start + 1);
                    AddTriangle(start, start + 3, start + 2);
                }
            }

            /// <summary>A flat-shaded triangle facing whichever side <paramref name="outward"/> points to.</summary>
            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Vector2 uv)
            {
                Vector3 normal = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(normal, outward) < 0f)
                {
                    (b, c) = (c, b);
                    normal = -normal;
                }
                normal = normal.sqrMagnitude > 1e-12f ? normal.normalized : outward.normalized;

                int start = _vertices.Count;
                _vertices.Add(a);
                _vertices.Add(b);
                _vertices.Add(c);
                for (int i = 0; i < 3; i++)
                {
                    _normals.Add(normal);
                    _uvs.Add(uv);
                }
                AddTriangle(start, start + 1, start + 2);
            }

            /// <summary>An upward-facing rectangle at height <paramref name="y"/>.</summary>
            public void Flat(float x0, float z0, float x1, float z1, float y) =>
                Quad(new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1),
                    new Vector3(x0, y, z1), Vector3.up);

            /// <summary>A vertical rectangle between two ground points, from y0 up to y1.</summary>
            public void VerticalQuad(Vector3 from, Vector3 to, float y0, float y1, Vector3 normal) =>
                Quad(new Vector3(from.x, y0, from.z), new Vector3(to.x, y0, to.z), new Vector3(to.x, y1, to.z),
                    new Vector3(from.x, y1, from.z), normal);

            /// <summary>Four sides of a square post standing on <paramref name="basePosition"/> (no caps).</summary>
            public void Column(Vector3 basePosition, float halfWidth, float height)
            {
                float x0 = basePosition.x - halfWidth, x1 = basePosition.x + halfWidth;
                float z0 = basePosition.z - halfWidth, z1 = basePosition.z + halfWidth;
                float y0 = basePosition.y, y1 = basePosition.y + height;
                VerticalQuad(new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), y0, y1, Vector3.back);
                VerticalQuad(new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), y0, y1, Vector3.right);
                VerticalQuad(new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1), y0, y1, Vector3.forward);
                VerticalQuad(new Vector3(x0, 0f, z1), new Vector3(x0, 0f, z0), y0, y1, Vector3.left);
            }

            /// <summary>An axis-aligned box; the underside is left out unless it can be seen.</summary>
            public void Box(Vector3 center, Vector3 size, bool bottom = false)
            {
                Vector3 h = size * 0.5f;
                float x0 = center.x - h.x, x1 = center.x + h.x;
                float z0 = center.z - h.z, z1 = center.z + h.z;
                float y0 = center.y - h.y, y1 = center.y + h.y;
                VerticalQuad(new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), y0, y1, Vector3.back);
                VerticalQuad(new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), y0, y1, Vector3.right);
                VerticalQuad(new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1), y0, y1, Vector3.forward);
                VerticalQuad(new Vector3(x0, 0f, z1), new Vector3(x0, 0f, z0), y0, y1, Vector3.left);
                Flat(x0, z0, x1, z1, y1);
                if (bottom)
                    Quad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1),
                        new Vector3(x0, y0, z1), Vector3.down);
            }

            /// <summary>
            /// A windowed box with the same UV layout as <see cref="FacadeMesh"/> — one UV unit on the
            /// facade atlas per window module, wrapping continuously round the corners — so merged
            /// backdrop buildings get real-scale windows that light up at night like the district's.
            /// The underside is omitted; <paramref name="top"/> is off under a pitched roof.
            /// </summary>
            public void FacadeBox(Vector3 center, Vector3 size, Vector2 module, Vector2Int uvOffset,
                float floorsBelow, bool top = true)
            {
                Vector3 h = size * 0.5f;
                float atlas = FacadeTextures.Modules;
                float v0 = (uvOffset.y + floorsBelow) / atlas;
                float v1 = v0 + size.y / module.y / atlas;
                float run = uvOffset.x / atlas;

                Side(new Vector3(-h.x, 0f, -h.z), new Vector3(h.x, 0f, -h.z), Vector3.back);
                Side(new Vector3(h.x, 0f, -h.z), new Vector3(h.x, 0f, h.z), Vector3.right);
                Side(new Vector3(h.x, 0f, h.z), new Vector3(-h.x, 0f, h.z), Vector3.forward);
                Side(new Vector3(-h.x, 0f, h.z), new Vector3(-h.x, 0f, -h.z), Vector3.left);

                if (top)
                {
                    Vector2 wall = FacadeTextures.SolidWallUv;
                    Quad(center + new Vector3(-h.x, h.y, -h.z), center + new Vector3(h.x, h.y, -h.z),
                        center + new Vector3(h.x, h.y, h.z), center + new Vector3(-h.x, h.y, h.z), Vector3.up,
                        wall, wall, wall, wall);
                }

                void Side(Vector3 from, Vector3 to, Vector3 normal)
                {
                    float u0 = run;
                    float u1 = run + Vector3.Distance(from, to) / module.x / atlas;
                    run = u1;
                    Quad(center + from - Vector3.up * h.y, center + to - Vector3.up * h.y,
                        center + to + Vector3.up * h.y, center + from + Vector3.up * h.y, normal,
                        new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
                }
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                if (_vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(_vertices);
                mesh.SetNormals(_normals);
                mesh.SetUVs(0, _uvs);
                mesh.SetTriangles(_triangles, 0);
                mesh.RecalculateBounds();
                // Static scenery: drop the CPU-side copy once it is on the GPU.
                mesh.UploadMeshData(true);
                return mesh;
            }

            void AddTriangle(int a, int b, int c)
            {
                _triangles.Add(a);
                _triangles.Add(b);
                _triangles.Add(c);
            }
        }
    }
}
