using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.World.Generation
{
    /// <summary>
    /// Runtime material set for the procedural district.
    ///
    /// Generated in code so Phase 1 runs with no imported art at all. Every field is overridable
    /// from <see cref="CityDistrictDefinition"/>, so as Blender assets land in Phase 2 they replace
    /// these one at a time rather than in a big-bang swap.
    /// </summary>
    public sealed class MaterialLibrary
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        readonly Dictionary<string, Material> _cache = new Dictionary<string, Material>();
        readonly Shader _shader;

        public Material Ground { get; }
        public Material Road { get; }
        public Material RoadMarking { get; }
        public Material Crosswalk { get; }
        public Material Sidewalk { get; }
        public Material Courtyard { get; }
        public Material Grass { get; }
        public Material Foliage { get; }
        public Material TreeTrunk { get; }
        public Material Concrete { get; }
        public Material Glass { get; }
        public Material Metal { get; }
        public Material WindowGlow { get; }
        public Material LampHousing { get; }
        public Material SignalLamp { get; }

        public MaterialLibrary(CityDistrictDefinition definition)
        {
            _shader = Shader.Find("Universal Render Pipeline/Lit");
            if (_shader == null)
            {
                _shader = Shader.Find("Standard");
                Debug.LogWarning("[NSWorld] URP Lit shader not found — falling back to Standard. " +
                                 "Assign the URP asset in Project Settings ▸ Graphics.");
            }

            Ground = Create("Ground", new Color(0.13f, 0.13f, 0.15f), 0f, 0.15f);
            Road = definition.roadMaterial != null
                ? definition.roadMaterial
                : Create("Road", new Color(0.075f, 0.077f, 0.085f), 0.05f, 0.45f);
            RoadMarking = Create("RoadMarking", new Color(0.85f, 0.85f, 0.82f), 0f, 0.3f);
            Crosswalk = Create("Crosswalk", new Color(0.88f, 0.90f, 0.93f), 0f, 0.35f);
            Sidewalk = definition.sidewalkMaterial != null
                ? definition.sidewalkMaterial
                : Create("Sidewalk", new Color(0.34f, 0.35f, 0.37f), 0f, 0.25f);
            Courtyard = Create("Courtyard", new Color(0.27f, 0.28f, 0.31f), 0f, 0.3f);
            Grass = definition.parkMaterial != null
                ? definition.parkMaterial
                : Create("Grass", new Color(0.13f, 0.31f, 0.16f), 0f, 0.12f);
            Foliage = Create("Foliage", new Color(0.10f, 0.27f, 0.14f), 0f, 0.18f);
            TreeTrunk = Create("TreeTrunk", new Color(0.19f, 0.15f, 0.12f), 0f, 0.1f);
            Concrete = definition.buildingMaterial != null
                ? definition.buildingMaterial
                : Create("Concrete", new Color(0.55f, 0.56f, 0.59f), 0.05f, 0.28f);
            Glass = definition.glassMaterial != null
                ? definition.glassMaterial
                : Create("Glass", new Color(0.16f, 0.22f, 0.28f), 0.85f, 0.92f);
            Metal = Create("Metal", new Color(0.31f, 0.33f, 0.36f), 0.9f, 0.6f);
            WindowGlow = Create("WindowGlow", new Color(0.10f, 0.13f, 0.17f), 0.4f, 0.8f,
                definition.windowGlowColor * definition.windowGlowIntensity);
            // Emission is enabled up front (but black) so StreetLight can drive _EmissionColor
            // through a MaterialPropertyBlock without the keyword being compiled out.
            LampHousing = Create("LampHousing", new Color(0.18f, 0.19f, 0.21f), 0.7f, 0.5f, Color.black);
            SignalLamp = Create("SignalLamp", new Color(0.05f, 0.05f, 0.06f), 0.3f, 0.6f, Color.black);
        }

        public Material Create(string key, Color color, float metallic, float smoothness,
            Color? emission = null)
        {
            if (_cache.TryGetValue(key, out Material cached)) return cached;

            var material = new Material(_shader) { name = $"NSWorld_{key}" };
            if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, color);
            else material.color = color;
            if (material.HasProperty(MetallicId)) material.SetFloat(MetallicId, metallic);
            if (material.HasProperty(SmoothnessId)) material.SetFloat(SmoothnessId, smoothness);

            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                material.SetColor(EmissionColorId, emission.Value);
            }

            _cache[key] = material;
            return material;
        }

        /// <summary>Facade variants give a skyline colour variation without per-object materials.</summary>
        public Material FacadeVariant(int index)
        {
            Color[] palette =
            {
                new Color(0.52f, 0.55f, 0.60f),
                new Color(0.38f, 0.41f, 0.47f),
                new Color(0.61f, 0.60f, 0.58f),
                new Color(0.29f, 0.33f, 0.39f),
                new Color(0.46f, 0.49f, 0.52f)
            };
            int i = Mathf.Abs(index) % palette.Length;
            return Create($"Facade{i}", palette[i], 0.1f, 0.35f);
        }
    }
}
