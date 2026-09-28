using System.IO;
using NSWorld.Agents;
using NSWorld.Agents.Citizens;
using NSWorld.Bridge;
using NSWorld.Core;
using NSWorld.Navigation;
using NSWorld.Presentation;
using NSWorld.Robotics;
using NSWorld.Vehicles;
using NSWorld.World;
using NSWorld.World.Generation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace NSWorld.EditorTools
{
    /// <summary>
    /// One-click construction of a fully wired simulation scene and its configuration assets.
    ///
    /// Scenes are Unity's least reviewable, most merge-hostile artefact. Generating this one from
    /// code means the wiring is version-controlled as C#, a broken scene is one menu click from
    /// being rebuilt, and nobody has to follow a twenty-step setup document to open the project.
    /// </summary>
    public static class BootstrapSceneBuilder
    {
        const string SettingsFolder = "Assets/NSWorld/Settings";
        const string ScenesFolder = "Assets/NSWorld/Scenes";
        const string ScenePath = ScenesFolder + "/District_01.unity";

        [MenuItem("NS World/Create Bootstrap Scene", priority = 0)]
        public static void CreateBootstrapScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            EnsureFolders();
            RenderPipelineSetup.EnsureUniversalPipeline(SettingsFolder);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Load the config assets only after NewScene: opening a scene unloads unused assets, and
            // a SerializedProperty handed an unloaded asset silently stores a null reference.
            SimulationSettings settings = CreateOrLoad<SimulationSettings>("SimulationSettings");
            CityDistrictDefinition district = CreateOrLoad<CityDistrictDefinition>("CityDistrict_01");
            AgentDefinition citizen = CreateOrLoad<AgentDefinition>("Agent_Citizen");
            DailySchedule schedule = CreateOrLoad<DailySchedule>("Schedule_OfficeWorker");

            BuildEnvironment(out Light sun, out Light moon);
            Material sky = CreateOrLoadSky();
            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            BuildPostProcessing();
            GameObject simulation = BuildSimulation(settings, district, citizen, schedule, sun, moon, sky);
            BuildCamera();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            Selection.activeGameObject = simulation;

            Debug.Log($"[NSWorld] Bootstrap scene created at {ScenePath}. Press Play to run the district.");
        }

        [MenuItem("NS World/Regenerate District In Scene", priority = 20)]
        public static void RegenerateDistrict()
        {
            var generator = Object.FindAnyObjectByType<CityDistrictGenerator>();
            if (generator == null)
            {
                Debug.LogWarning("[NSWorld] No CityDistrictGenerator in the open scene.");
                return;
            }

            generator.Generate();
            EditorSceneManager.MarkSceneDirty(generator.gameObject.scene);
        }

        static void BuildEnvironment(out Light sun, out Light moon)
        {
            var sunGo = new GameObject("Sun");
            sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.85f;
            sunGo.transform.rotation = Quaternion.Euler(48f, 130f, 0f);

            var moonGo = new GameObject("Moon");
            moon = moonGo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.intensity = 0.25f;
            moon.color = new Color(0.55f, 0.66f, 0.95f);
            moon.shadows = LightShadows.None;

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.004f;
        }

        static GameObject BuildSimulation(SimulationSettings settings, CityDistrictDefinition district,
            AgentDefinition citizen, DailySchedule schedule, Light sun, Light moon, Material sky)
        {
            var root = new GameObject("Simulation");
            root.AddComponent<SimulationClock>();
            var bootstrap = root.AddComponent<SimulationBootstrap>();
            SetPrivateField(bootstrap, "settings", settings);

            AddSystem<NavMeshNavigationService>(root, "Navigation");
            AddSystem<PoiRegistry>(root, "Places");
            AddSystem<TaskBoard>(root, "Task Board");

            GameObject districtGo = AddSystem<CityDistrictGenerator>(root, "District",
                out CityDistrictGenerator generator);
            generator.Definition = district;
            AddSystem<DistrictSurroundings>(root, "Surroundings");

            AddSystem<DayNightCycle>(root, "DayNight", out DayNightCycle dayNight);
            SetPrivateField(dayNight, "sun", sun);
            SetPrivateField(dayNight, "moon", moon);
            SetPrivateField(dayNight, "skybox", sky);

            AddSystem<CitizenSpawner>(root, "Citizens", out CitizenSpawner spawner);
            SetPrivateField(spawner, "citizenDefinition", citizen);
            SetPrivateField(spawner, "defaultSchedule", schedule);

            AddSystem<CityServices>(root, "City Services");
            AddSystem<TrafficSystem>(root, "Traffic");
            AddSystem<RobotFleet>(root, "Robot Fleet");
            AddSystem<LlmDispatcher>(root, "AI Dispatcher");
            AddSystem<RemoteDecisionService>(root, "AI Bridge");

            _ = districtGo;
            return root;
        }

        static void BuildCamera()
        {
            var cameraGo = new GameObject("Simulation Camera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 55f;
            camera.nearClipPlane = 0.2f;
            camera.farClipPlane = 2400f;
            camera.allowHDR = true;
            camera.allowMSAA = true;

            var cameraData = cameraGo.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.None; // MSAA handles geometry edges
            cameraGo.transform.SetPositionAndRotation(
                new Vector3(-70f, 62f, -85f), Quaternion.Euler(30f, 40f, 0f));

            cameraGo.AddComponent<AudioListener>();
            cameraGo.AddComponent<SimulationCameraRig>();
            cameraGo.AddComponent<SimulationHud>();
        }

        static Material CreateOrLoadSky()
        {
            string path = $"{SettingsFolder}/Sky_Procedural.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (sky != null) return sky;

            sky = new Material(Shader.Find("Skybox/Procedural")) { name = "Sky_Procedural" };
            AssetDatabase.CreateAsset(sky, path);
            return sky;
        }

        /// <summary>
        /// The global grade. ACES tonemapping lets the sun, lit windows and signs all be HDR-bright
        /// without clipping; bloom is what turns emissive windows and street lamps into "a city at
        /// night"; the rest is a light contrast/saturation lift and a soft vignette.
        /// </summary>
        static void BuildPostProcessing()
        {
            string path = $"{SettingsFolder}/PostFX.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }

            Override<Tonemapping>(profile).mode.Override(TonemappingMode.ACES);

            Bloom bloom = Override<Bloom>(profile);
            bloom.threshold.Override(1.0f);
            bloom.intensity.Override(0.85f);
            bloom.scatter.Override(0.7f);
            bloom.highQualityFiltering.Override(true);

            ColorAdjustments color = Override<ColorAdjustments>(profile);
            color.postExposure.Override(0.35f);
            color.contrast.Override(12f);
            color.saturation.Override(12f);

            Vignette vignette = Override<Vignette>(profile);
            vignette.intensity.Override(0.2f);
            vignette.smoothness.Override(0.45f);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            var go = new GameObject("Post Processing");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        static T Override<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (profile.TryGet(out T component)) return component;
            component = profile.Add<T>(true);
            component.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(component, profile);
            return component;
        }

        // ------------------------------------------------------------------------------- helpers

        static GameObject AddSystem<T>(GameObject parent, string name) where T : Component =>
            AddSystem<T>(parent, name, out _);

        static GameObject AddSystem<T>(GameObject parent, string name, out T component)
            where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            component = go.AddComponent<T>();
            return go;
        }

        static void EnsureFolders()
        {
            EnsureFolder("Assets/NSWorld");
            EnsureFolder(SettingsFolder);
            EnsureFolder(ScenesFolder);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        static T CreateOrLoad<T>(string assetName) where T : ScriptableObject
        {
            string path = $"{SettingsFolder}/{assetName}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) return existing;

            var created = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.SaveAssets();
            return created;
        }

        /// <summary>
        /// Assigns a [SerializeField] private field. Used only by this generator: the alternative is
        /// making inspector-only fields public purely so a build script can reach them, which would
        /// widen the runtime API to serve editor tooling.
        /// </summary>
        static void SetPrivateField(Object target, string fieldName, object value)
        {
            var serialized = new SerializedObject(target);
            SerializedProperty property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                Debug.LogWarning($"[NSWorld] Field '{fieldName}' not found on {target.GetType().Name}.");
                return;
            }
            property.objectReferenceValue = value as Object;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            if (value != null && property.objectReferenceValue == null)
                Debug.LogError($"[NSWorld] Assigning '{fieldName}' on {target.GetType().Name} stored null.");
        }
    }
}
