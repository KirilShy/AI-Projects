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

        [Header("Sky")]
        [Tooltip("A Skybox/Procedural material. Created at runtime when unset (editor only — builds " +
                 "need an asset so the shader is included).")]
        [SerializeField] Material skybox;
        [SerializeField] float daySkyExposure = 1.25f;
        [Tooltip("At night the moon drives the sky shader, so this is a moonlit sky's exposure.")]
        [SerializeField] float nightSkyExposure = 0.16f;

        [Header("Sun")]
        [Tooltip("Compass direction the sun rises from, in degrees.")]
        [SerializeField] float sunriseDirection = 100f;
        [Tooltip("Hour the sun crosses the horizon in the morning.")]
        [Range(3f, 9f)] [SerializeField] float sunriseHour = 6f;
        [Tooltip("Hour the sun crosses the horizon in the evening.")]
        [Range(15f, 22f)] [SerializeField] float sunsetHour = 19.5f;
        [Tooltip("Sun intensity by normalised day; keep it at zero while the sun is below the horizon.")]
        [SerializeField] AnimationCurve sunIntensity = new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(0.25f, 0f), new Keyframe(0.29f, 0.55f),
            new Keyframe(0.5f, 1.15f), new Keyframe(0.77f, 0.6f), new Keyframe(0.812f, 0f),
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
        [SerializeField] float dayFogDensity = 0.0012f;
        [SerializeField] float nightFogDensity = 0.0026f;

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

            SetUpSky();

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
                sun.transform.rotation = Quaternion.Euler(SunElevation(t), sunriseDirection, 0f);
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

            // Trilight ambient: sky from above, a dimmer horizon band, and a dark ground bounce.
            Color skyAmbient = ambientColor.Evaluate(t) * ambient;
            RenderSettings.ambientSkyColor = skyAmbient;
            RenderSettings.ambientEquatorColor = skyAmbient * 0.72f;
            RenderSettings.ambientGroundColor = skyAmbient * 0.38f;
            RenderSettings.ambientIntensity = ambient;
            RenderSettings.reflectionIntensity = Mathf.Lerp(0.35f, 1f, ambient);

            if (driveFog)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = fogColor.Evaluate(t);
                // Clear quickly after dawn: the district should read crisply for most of the day.
                RenderSettings.fogDensity = Mathf.Lerp(nightFogDensity, dayFogDensity,
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.55f, ambient)));
            }

            if (skybox != null)
            {
                // The procedural sky shader is lit by RenderSettings.sun; hand it to the moon once the
                // sun is down, so night is a dark moonlit blue rather than a black void.
                bool sunUp = sun != null && sun.enabled;
                Light skyLight = sunUp || moon == null ? sun : moon;
                if (skyLight != null && RenderSettings.sun != skyLight) RenderSettings.sun = skyLight;

                skybox.SetFloat(ExposureId, Mathf.Lerp(nightSkyExposure, daySkyExposure, ambient));
                skybox.SetFloat(AtmosphereId, Mathf.Lerp(0.6f, 1.05f, ambient));
                skybox.SetColor(GroundColorId, fogColor.Evaluate(t) * 0.8f);
            }

            // Windows and signs switch on through dusk rather than at one instant.
            NightLighting.Apply(1f - Mathf.InverseLerp(0.18f, 0.5f, ambient));

            _context.World.AmbientLightLevel = ambient;

            bool shouldBeOn = ambient < streetLightThreshold;
            if (shouldBeOn != _streetLightsOn)
            {
                _streetLightsOn = shouldBeOn;
                for (int i = 0; i < _streetLights.Count; i++)
                    if (_streetLights[i] != null) _streetLights[i].SetOn(shouldBeOn);
            }
        }

        /// <summary>
        /// Sun pitch in degrees: 0 at sunrise, 90 overhead at solar noon, 180 at sunset, then below
        /// the horizon through the night. Day and night arcs are scaled independently so sunrise and
        /// sunset hours are free parameters rather than fixed at 06:00/18:00.
        /// </summary>
        float SunElevation(float t)
        {
            float rise = sunriseHour / 24f;
            float set = sunsetHour / 24f;
            if (t >= rise && t <= set) return 180f * (t - rise) / (set - rise);

            float nightLength = 1f - set + rise;
            float intoNight = t > set ? t - set : t + 1f - set;
            return 180f + 180f * intoNight / nightLength;
        }

        static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        static readonly int AtmosphereId = Shader.PropertyToID("_AtmosphereThickness");
        static readonly int GroundColorId = Shader.PropertyToID("_GroundColor");
        static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        static readonly int SunSizeId = Shader.PropertyToID("_SunSize");

        void SetUpSky()
        {
            if (skybox == null)
            {
                Shader shader = Shader.Find("Skybox/Procedural");
                if (shader != null) skybox = new Material(shader) { name = "NSWorld_Sky (runtime)" };
            }
            if (skybox == null) return;

            // Instance it so driving exposure at runtime never dirties the project asset.
            skybox = new Material(skybox) { name = skybox.name + " (instance)" };
            skybox.SetColor(SkyTintId, new Color(0.46f, 0.52f, 0.62f));
            skybox.SetFloat(SunSizeId, 0.035f);

            RenderSettings.skybox = skybox;
            if (sun != null) RenderSettings.sun = sun;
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
                    (0.00f, new Color(0.04f, 0.06f, 0.12f)),
                    (0.25f, new Color(0.62f, 0.50f, 0.50f)),
                    (0.36f, new Color(0.64f, 0.72f, 0.84f)),
                    (0.50f, new Color(0.62f, 0.73f, 0.88f)),
                    (0.74f, new Color(0.72f, 0.60f, 0.52f)),
                    (0.81f, new Color(0.46f, 0.34f, 0.36f)),
                    (0.88f, new Color(0.07f, 0.09f, 0.16f)),
                    (1.00f, new Color(0.04f, 0.06f, 0.12f)));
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
