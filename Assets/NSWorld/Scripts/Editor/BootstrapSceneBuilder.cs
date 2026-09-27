using System.IO;
using NSWorld.Agents;
using NSWorld.Agents.Citizens;
using NSWorld.Bridge;
using NSWorld.Core;
using NSWorld.Navigation;
using NSWorld.Presentation;
using NSWorld.World;
using NSWorld.World.Generation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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

            BuildEnvironment(out Light sun);
            GameObject simulation = BuildSimulation(settings, district, citizen, schedule, sun);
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

        static void BuildEnvironment(out Light sun)
        {
            var sunGo = new GameObject("Sun");
            sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.85f;
            sunGo.transform.rotation = Quaternion.Euler(48f, 130f, 0f);

            var moonGo = new GameObject("Moon");
            Light moon = moonGo.AddComponent<Light>();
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
            AgentDefinition citizen, DailySchedule schedule, Light sun)
        {
            var root = new GameObject("Simulation");
            root.AddComponent<SimulationClock>();
            var bootstrap = root.AddComponent<SimulationBootstrap>();
            SetPrivateField(bootstrap, "settings", settings);

            AddSystem<NavMeshNavigationService>(root, "Navigation");
            AddSystem<PoiRegistry>(root, "Places");

            GameObject districtGo = AddSystem<CityDistrictGenerator>(root, "District",
                out CityDistrictGenerator generator);
            generator.Definition = district;

            AddSystem<DayNightCycle>(root, "DayNight", out DayNightCycle dayNight);
            SetPrivateField(dayNight, "sun", sun);

            AddSystem<CitizenSpawner>(root, "Citizens", out CitizenSpawner spawner);
            SetPrivateField(spawner, "citizenDefinition", citizen);
            SetPrivateField(spawner, "defaultSchedule", schedule);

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
            camera.farClipPlane = 1200f;
            camera.allowHDR = true;
            cameraGo.transform.SetPositionAndRotation(
                new Vector3(-70f, 62f, -85f), Quaternion.Euler(30f, 40f, 0f));

            cameraGo.AddComponent<AudioListener>();
            cameraGo.AddComponent<SimulationCameraRig>();
            cameraGo.AddComponent<SimulationHud>();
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
