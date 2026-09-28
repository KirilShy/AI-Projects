using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.World
{
    /// <summary>
    /// Emissive materials that should glow at night and fade by day: lit windows, shop signs, plaza
    /// features. The district registers them as it builds; <see cref="DayNightCycle"/> drives them.
    ///
    /// Scaling a handful of shared materials is far cheaper than touching thousands of renderers, and
    /// it keeps "is it night?" decided in exactly one place.
    /// </summary>
    public static class NightLighting
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        struct Entry
        {
            public Material Material;
            public Color NightColor;
            public float DayFraction;
        }

        static readonly List<Entry> Entries = new List<Entry>();
        static float _lastApplied = -1f;

        /// <param name="nightColor">Full emission colour (HDR) at night.</param>
        /// <param name="dayFraction">Fraction of the night emission kept in full daylight.</param>
        public static void Register(Material material, Color nightColor, float dayFraction = 0.08f)
        {
            if (material == null) return;
            for (int i = 0; i < Entries.Count; i++)
                if (Entries[i].Material == material) return;

            Entries.Add(new Entry { Material = material, NightColor = nightColor, DayFraction = dayFraction });
            _lastApplied = -1f;
        }

        public static void Clear()
        {
            Entries.Clear();
            _lastApplied = -1f;
        }

        /// <param name="night">0 in full daylight, 1 at full night.</param>
        public static void Apply(float night)
        {
            night = Mathf.Clamp01(night);
            if (Mathf.Abs(night - _lastApplied) < 0.004f) return;
            _lastApplied = night;

            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                Entry entry = Entries[i];
                if (entry.Material == null)
                {
                    Entries.RemoveAt(i);
                    continue;
                }
                float scale = Mathf.Lerp(entry.DayFraction, 1f, night);
                entry.Material.SetColor(EmissionColorId, entry.NightColor * scale);
            }
        }
    }
}
