using System.Collections.Generic;
using NSWorld.Core;
using UnityEngine;

namespace NSWorld.World
{
    /// <summary>
    /// Drives all environment lighting from simulated time: sun/moon rotation, colour, intensity,
    /// ambient level and fog. Nothing else in the project touches <c>RenderSettings</c>.
    ///
    /// The <see cref="WorldState.AmbientLightLevel"/> it publishes is not just cosmetic — Phase 4
    /// robot perception and citizen behaviour (fewer people out at night) read the same value, so
    /// what the world looks like and what agents believe about it cannot drift apart.
    /// </summary>
    [AddComponentMenu("NS World/World/Day Night Cycle")]
    public sealed class DayNightCycle : MonoBehaviour, ISimulationSystem
    {
        [Header("Lights")]
        [SerializeField] Light sun;
        [SerializeField] Light moon;

        [Header("Sun")]
        [Tooltip("Compass direction the sun rises from, in degrees.")]
        [SerializeField] float sunriseDirection = 100f;
        [SerializeField] AnimationCurve sunIntensity = new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(0.25f, 0f), new Keyframe(0.30f, 0.6f),
            new Keyframe(0.5f, 1.15f), new Keyframe(0.78f, 0.5f), new Keyframe(0.85f, 0f),
            new Keyframe(1f, 0f));
        [SerializeField] Gradient sunColor;

        [Header("Ambient")]
        [SerializeField] Gradient ambientColor;
        [SerializeField] AnimationCurve ambientIntensity = new AnimationCurve(
            new Keyframe(0f, 0.15f), new Keyframe(0.27f, 0.35f), new Keyframe(0.5f, 1f),
            new Keyframe(0.8f, 0.35f), new Keyframe(1f, 0.15f));

        [Header("Fog")]
        [SerializeField] bool driveFog = true;
        [SerializeField] Gradient fogColor;
        [SerializeField] float dayFogDensity = 0.004f;
        [SerializeField] float nightFogDensity = 0.011f;

        [Header("Night lighting")]
        [Tooltip("Ambient level below which street lights switch on.")]
        [Range(0f, 1f)] [SerializeField] float streetLightThreshold = 0.42f;

        readonly List<StreetLight> _streetLights = new List<StreetLight>();

        SimulationContext _context;
        bool _streetLightsOn;

        public int InitializationOrder => 50; // after the district exists, so lights can be collected

        public void Initialize(SimulationContext context)
        {
            _context = context;
            EnsureDefaults();

            if (sun == null) sun = FindMainDirectionalLight();
            if (sun == null)
                Debug.LogWarning("[NSWorld] DayNightCycle has no sun light assigned.");

            CollectStreetLights();
            context.RegisterService(this);
            Apply(context.Clock.Now);
        }

        public void Shutdown()
        {
            _streetLights.Clear();
            _context = null;
        }

        void LateUpdate()
        {
            if (_context == null) return;
            Apply(_context.Clock.Now);
        }

        /// <summary>Re-scans for street lights. Called after the district regenerates.</summary>
        public void CollectStreetLights()
        {
            _streetLights.Clear();
            _streetLights.AddRange(FindObjectsByType<StreetLight>(FindObjectsInactive.Include,
                FindObjectsSortMode.None));
        }

        void Apply(SimulationTime time)
        {
            float t = time.NormalizedDay;

            if (sun != null)
            {
                // t=0 midnight → sun below the horizon; t=0.5 noon → overhead.
                float elevation = (t * 360f) - 90f;
                sun.transform.rotation = Quaternion.Euler(elevation, sunriseDirection, 0f);
                sun.intensity = Mathf.Max(0f, sunIntensity.Evaluate(t));
                sun.color = sunColor.Evaluate(t);
                sun.enabled = sun.intensity > 0.001f;
            }

            float ambient = Mathf.Clamp01(ambientIntensity.Evaluate(t));

            if (moon != null)
            {
                moon.enabled = ambient < 0.3f;
                moon.intensity = Mathf.Lerp(0.35f, 0f, Mathf.InverseLerp(0.05f, 0.3f, ambient));
                moon.transform.rotation = Quaternion.Euler((t * 360f) + 90f, sunriseDirection + 30f, 0f);
            }

            RenderSettings.ambientLight = ambientColor.Evaluate(t) * ambient;
            RenderSettings.ambientIntensity = ambient;
            RenderSettings.reflectionIntensity = Mathf.Lerp(0.35f, 1f, ambient);

            if (driveFog)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = fogColor.Evaluate(t);
                RenderSettings.fogDensity = Mathf.Lerp(nightFogDensity, dayFogDensity, ambient);
            }

            _context.World.AmbientLightLevel = ambient;

            bool shouldBeOn = ambient < streetLightThreshold;
            if (shouldBeOn != _streetLightsOn)
            {
                _streetLightsOn = shouldBeOn;
                for (int i = 0; i < _streetLights.Count; i++)
                    if (_streetLights[i] != null) _streetLights[i].SetOn(shouldBeOn);
            }
        }

        static Light FindMainDirectionalLight()
        {
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
                if (lights[i].type == LightType.Directional) return lights[i];
            return null;
        }

        void EnsureDefaults()
        {
            if (IsUnauthored(sunColor))
                sunColor = BuildGradient(
                    (0.00f, new Color(0.20f, 0.26f, 0.45f)),
                    (0.26f, new Color(1.00f, 0.55f, 0.32f)),
                    (0.35f, new Color(1.00f, 0.87f, 0.74f)),
                    (0.50f, new Color(1.00f, 0.96f, 0.90f)),
                    (0.74f, new Color(1.00f, 0.72f, 0.45f)),
                    (0.82f, new Color(0.85f, 0.36f, 0.28f)),
                    (1.00f, new Color(0.20f, 0.26f, 0.45f)));

            if (IsUnauthored(ambientColor))
                ambientColor = BuildGradient(
                    (0.00f, new Color(0.08f, 0.11f, 0.22f)),
                    (0.28f, new Color(0.35f, 0.34f, 0.42f)),
                    (0.50f, new Color(0.62f, 0.68f, 0.80f)),
                    (0.80f, new Color(0.32f, 0.30f, 0.40f)),
                    (1.00f, new Color(0.08f, 0.11f, 0.22f)));

            if (IsUnauthored(fogColor))
                fogColor = BuildGradient(
                    (0.00f, new Color(0.05f, 0.07f, 0.14f)),
                    (0.27f, new Color(0.48f, 0.38f, 0.40f)),
                    (0.50f, new Color(0.66f, 0.73f, 0.82f)),
                    (0.80f, new Color(0.38f, 0.29f, 0.34f)),
                    (1.00f, new Color(0.05f, 0.07f, 0.14f)));
        }

        /// <summary>
        /// Unity initialises every serialized Gradient to plain white rather than null, so "empty"
        /// is not a usable test: an all-white gradient means nobody authored it.
        /// </summary>
        static bool IsUnauthored(Gradient gradient)
        {
            if (gradient == null) return true;
            GradientColorKey[] keys = gradient.colorKeys;
            for (int i = 0; i < keys.Length; i++)
                if (keys[i].color != Color.white) return false;
            return true;
        }

        static Gradient BuildGradient(params (float time, Color color)[] stops)
        {
            var gradient = new Gradient();
            var colorKeys = new GradientColorKey[stops.Length];
            for (int i = 0; i < stops.Length; i++)
                colorKeys[i] = new GradientColorKey(stops[i].color, stops[i].time);
            gradient.SetKeys(colorKeys,
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return gradient;
        }
    }
}
