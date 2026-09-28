using UnityEngine;

namespace NSWorld.World.Generation
{
    public enum BlockKind
    {
        Residential = 0,
        Commercial = 1,
        Mixed = 2,
        Park = 3,
        Plaza = 4
    }

    /// <summary>
    /// The recipe for a district. Data, not code — a scenario swaps this asset to get a different
    /// city without recompiling, and the seed makes every run reproducible, which matters as soon
    /// as anyone tries to compare two AI policies.
    /// </summary>
    [CreateAssetMenu(menuName = "NS World/City District Definition", fileName = "CityDistrict")]
    public sealed class CityDistrictDefinition : ScriptableObject
    {
        [Header("Layout")]
        public int seed = 20260801;
        [Range(1, 8)] public int blocksX = 5;
        [Range(1, 8)] public int blocksZ = 5;
        [Tooltip("Edge length of a city block, in metres.")]
        [Range(20f, 160f)] public float blockSize = 62f;
        [Range(6f, 30f)] public float roadWidth = 14f;
        [Range(2f, 10f)] public float sidewalkWidth = 4.5f;
        [Range(1f, 8f)] public float crosswalkWidth = 4f;

        [Header("Buildings")]
        [Range(1, 4)] public int lotsPerBlockSide = 2;
        [Tooltip("Fraction of a lot left empty around each building.")]
        [Range(0.05f, 0.6f)] public float lotMargin = 0.22f;
        [Range(6f, 40f)] public float minBuildingHeight = 14f;
        [Range(10f, 160f)] public float maxBuildingHeight = 52f;
        [Tooltip("Chance a lot produces a landmark tower well above the normal height range.")]
        [Range(0f, 1f)] public float landmarkChance = 0.12f;
        [Range(1f, 3f)] public float landmarkHeightMultiplier = 2.1f;
        [Tooltip("Chance a tower gets a stepped setback rather than a plain box.")]
        [Range(0f, 1f)] public float setbackChance = 0.55f;
        [Range(2f, 6f)] public float floorHeight = 3.4f;

        [Header("Block mix")]
        [Range(0f, 1f)] public float parkChance = 0.2f;
        [Range(0f, 1f)] public float plazaChance = 0.12f;
        [Tooltip("Guarantee at least one park in districts of four blocks or more.")]
        public bool guaranteePark = true;

        [Header("Street furniture")]
        [Range(6f, 40f)] public float streetLightSpacing = 17f;
        [Range(4f, 12f)] public float streetLightHeight = 7.5f;
        [Range(2f, 40f)] public float streetLightRange = 22f;
        [Tooltip("URP point lights fall off with the square of distance, so this is far above 1.")]
        [Range(0.5f, 150f)] public float streetLightIntensity = 55f;
        public bool generateTrafficSignals = true;
        public bool generateTrees = true;

        [Header("Night look")]
        public Color windowGlowColor = new Color(1f, 0.86f, 0.62f);
        [Range(0f, 12f)] public float windowGlowIntensity = 3.2f;
        public Color streetLightColor = new Color(0.72f, 0.85f, 1f);

        [Header("Navigation")]
        [Tooltip("Voxel size for the runtime NavMesh bake. Smaller is more accurate and slower.")]
        [Range(0.05f, 0.5f)] public float navMeshVoxelSize = 0.2f;

        [Header("Art overrides (Phase 2 — leave empty for procedural)")]
        public Material roadMaterial;
        public Material sidewalkMaterial;
        public Material buildingMaterial;
        public Material glassMaterial;
        public Material parkMaterial;
        [Tooltip("When set, these replace procedural boxes lot by lot.")]
        public GameObject[] buildingPrefabs;
        public GameObject streetLightPrefab;
        public GameObject treePrefab;

        /// <summary>Total district footprint including the outer ring road.</summary>
        public Vector2 TotalSize => new Vector2(
            blocksX * blockSize + (blocksX + 1) * roadWidth,
            blocksZ * blockSize + (blocksZ + 1) * roadWidth);

        void OnValidate()
        {
            if (maxBuildingHeight < minBuildingHeight) maxBuildingHeight = minBuildingHeight;
            if (sidewalkWidth > blockSize * 0.35f) sidewalkWidth = blockSize * 0.35f;
            if (crosswalkWidth > roadWidth * 0.6f) crosswalkWidth = roadWidth * 0.6f;
        }
    }
}
