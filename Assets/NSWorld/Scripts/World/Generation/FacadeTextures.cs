using UnityEngine;

namespace NSWorld.World.Generation
{
    public enum FacadeStyle
    {
        Office = 0,       // near-full-height glazing, thin mullions
        Residential = 1,  // punched windows in a solid wall
        Storefront = 2    // one tall glass bay per module
    }

    /// <summary>
    /// Procedural window textures: an albedo map (wall vs glass) and an emission map (which windows
    /// are lit). One texture covers <see cref="Modules"/> × <see cref="Modules"/> window modules, and
    /// <see cref="FacadeMesh"/> lays UVs out in modules, so a window is the same size on every building
    /// regardless of how big the building is.
    ///
    /// The albedo wall area is white so the material's base colour tints the wall; glass stays dark
    /// under any tint. Generated at runtime: no imported art, and every seed gets its own lit pattern.
    /// </summary>
    public static class FacadeTextures
    {
        public const int Modules = 8;
        const int CellPixels = 32;
        const int Size = Modules * CellPixels;

        public static void Create(FacadeStyle style, int seed, out Texture2D albedo, out Texture2D emission)
        {
            var random = new System.Random(seed);
            albedo = NewTexture($"Facade_{style}_Albedo", true);
            emission = NewTexture($"Facade_{style}_Emission", true);

            var albedoPixels = new Color32[Size * Size];
            var emissionPixels = new Color32[Size * Size];

            GetWindowRect(style, out float x0, out float x1, out float y0, out float y1);
            var wall = new Color32(255, 255, 255, 255);

            for (int cy = 0; cy < Modules; cy++)
            for (int cx = 0; cx < Modules; cx++)
            {
                double roll = random.NextDouble();
                // Mostly warm interiors, some cool office light, the rest dark.
                Color lit = roll < 0.34 ? new Color(1f, 0.78f, 0.5f)
                    : roll < 0.46 ? new Color(0.72f, 0.86f, 1f)
                    : roll < 0.5 ? new Color(1f, 0.6f, 0.75f)
                    : Color.black;
                float brightness = 0.65f + (float)random.NextDouble() * 0.35f;
                // Blinds: some lit windows are only partly lit from the top.
                float blind = random.NextDouble() < 0.25 ? 0.35f + (float)random.NextDouble() * 0.4f : 0f;
                Color glass = style == FacadeStyle.Residential
                    ? new Color(0.16f, 0.2f, 0.26f)
                    : new Color(0.1f, 0.15f, 0.22f);

                for (int py = 0; py < CellPixels; py++)
                for (int px = 0; px < CellPixels; px++)
                {
                    float u = (px + 0.5f) / CellPixels;
                    float v = (py + 0.5f) / CellPixels;
                    int index = (cy * CellPixels + py) * Size + cx * CellPixels + px;

                    bool isGlass = u > x0 && u < x1 && v > y0 && v < y1;
                    if (!isGlass)
                    {
                        albedoPixels[index] = wall;
                        emissionPixels[index] = new Color32(0, 0, 0, 255);
                        continue;
                    }

                    // A soft vertical sheen reads as reflective glass from a distance.
                    float sheen = Mathf.Lerp(0.85f, 1.25f, (v - y0) / (y1 - y0));
                    albedoPixels[index] = (Color32)(glass * sheen);

                    float windowV = (v - y0) / (y1 - y0);
                    bool litHere = windowV > blind;
                    emissionPixels[index] = litHere ? (Color32)(lit * brightness) : new Color32(0, 0, 0, 255);
                }
            }

            albedo.SetPixels32(albedoPixels);
            albedo.Apply(true, true);
            emission.SetPixels32(emissionPixels);
            emission.Apply(true, true);
        }

        /// <summary>
        /// A UV in the solid spandrel band below a window (which every style has), used for roofs and
        /// soffits so they read as plain wall.
        /// </summary>
        public static Vector2 SolidWallUv => new Vector2(0.5f / Modules, 0.02f / Modules);

        static void GetWindowRect(FacadeStyle style, out float x0, out float x1, out float y0, out float y1)
        {
            switch (style)
            {
                case FacadeStyle.Office:
                    x0 = 0.06f; x1 = 0.94f; y0 = 0.16f; y1 = 0.92f;
                    break;
                case FacadeStyle.Storefront:
                    x0 = 0.05f; x1 = 0.95f; y0 = 0.04f; y1 = 0.86f;
                    break;
                default:
                    x0 = 0.22f; x1 = 0.78f; y0 = 0.28f; y1 = 0.82f;
                    break;
            }
        }

        static Texture2D NewTexture(string name, bool sRgb)
        {
            return new Texture2D(Size, Size, TextureFormat.RGBA32, true, !sRgb)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
        }
    }
}
