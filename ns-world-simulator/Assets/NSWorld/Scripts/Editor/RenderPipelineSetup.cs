using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace NSWorld.EditorTools
{
    /// <summary>
    /// Creates and configures the project's URP pipeline and makes it active for every quality level.
    ///
    /// SETUP.md assumes the "Universal 3D" template, which ships these assets. A project opened any
    /// other way has URP installed but not active, so every URP/Lit material renders magenta. Doing it
    /// in code means a fresh clone is one menu click from rendering correctly — and the settings the
    /// district's look depends on (Forward+ for hundreds of street lights, soft shadows, SSAO) are
    /// version-controlled as C# rather than as opaque asset diffs.
    ///
    /// Idempotent: safe to run on every scene build.
    /// </summary>
    public static class RenderPipelineSetup
    {
        const string PipelineAssetName = "URP_Pipeline.asset";
        const string RendererAssetName = "URP_Renderer.asset";

        // UniversalRendererData.m_RenderingMode: 0 Forward, 1 Deferred, 2 Forward+.
        const int ForwardPlus = 2;

        // Shaders the district creates materials for at runtime via Shader.Find. A player build only
        // contains shaders something references, so these must be listed explicitly.
        static readonly string[] RuntimeShaders =
        {
            "Universal Render Pipeline/Lit",
            "Universal Render Pipeline/Unlit",
            "Skybox/Procedural"
        };

        [MenuItem("NS World/Setup Render Pipeline", priority = 40)]
        static void SetupFromMenu() => EnsureUniversalPipeline("Assets/NSWorld/Settings");

        public static UniversalRenderPipelineAsset EnsureUniversalPipeline(string folder)
        {
            string pipelinePath = $"{folder}/{PipelineAssetName}";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>($"{folder}/{RendererAssetName}");

            if (pipeline == null)
            {
                if (renderer == null)
                {
                    renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                    AssetDatabase.CreateAsset(renderer, $"{folder}/{RendererAssetName}");
                }
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, pipelinePath);
            }

            ConfigurePipeline(pipeline);
            if (renderer != null) ConfigureRenderer(renderer);

            if (GraphicsSettings.defaultRenderPipeline != pipeline)
                GraphicsSettings.defaultRenderPipeline = pipeline;

            // A quality level with its own pipeline override wins over the default, so clear or match
            // every level rather than only the active one.
            int current = QualitySettings.GetQualityLevel();
            for (int level = 0; level < QualitySettings.names.Length; level++)
            {
                QualitySettings.SetQualityLevel(level, false);
                if (QualitySettings.renderPipeline != pipeline)
                    QualitySettings.renderPipeline = pipeline;
            }
            QualitySettings.SetQualityLevel(current, false);

            EnsureAlwaysIncludedShaders();
            AssetDatabase.SaveAssets();
            return pipeline;
        }

        static void ConfigurePipeline(UniversalRenderPipelineAsset pipeline)
        {
            pipeline.supportsHDR = true;
            pipeline.msaaSampleCount = 4;
            pipeline.shadowDistance = 220f;
            pipeline.shadowCascadeCount = 4;

            var so = new SerializedObject(pipeline);
            SetInt(so, "m_MainLightShadowmapResolution", 4096);
            SetBool(so, "m_SoftShadowsSupported", true);
            SetBool(so, "m_SupportsSoftShadows", true);
            // Per-pixel additional lights: street lights are the whole night look.
            SetInt(so, "m_AdditionalLightsRenderingMode", 1);
            SetInt(so, "m_AdditionalLightsPerObjectLimit", 8);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(pipeline);
        }

        static void ConfigureRenderer(UniversalRendererData renderer)
        {
            var so = new SerializedObject(renderer);
            SetInt(so, "m_RenderingMode", ForwardPlus);
            so.ApplyModifiedPropertiesWithoutUndo();

            AddFeatureIfMissing(renderer, "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
            EditorUtility.SetDirty(renderer);
        }

        /// <summary>
        /// Adds a renderer feature by type name. SSAO's class is not public in every URP version, so
        /// it is created by reflection rather than referenced directly.
        /// </summary>
        static void AddFeatureIfMissing(ScriptableRendererData renderer, string typeName)
        {
            if (renderer.rendererFeatures.Any(f => f != null && f.GetType().FullName == typeName)) return;

            Type type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(typeName, false))
                .FirstOrDefault(t => t != null);
            if (type == null)
            {
                Debug.LogWarning($"[NSWorld] Renderer feature {typeName} not found in this URP version.");
                return;
            }

            var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
            feature.name = type.Name;
            AssetDatabase.AddObjectToAsset(feature, renderer);

            var so = new SerializedObject(renderer);
            SerializedProperty features = so.FindProperty("m_RendererFeatures");
            SerializedProperty map = so.FindProperty("m_RendererFeatureMap");
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            if (map != null)
            {
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void EnsureAlwaysIncludedShaders()
        {
            var graphicsSettings = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset");
            if (graphicsSettings == null) return;

            var so = new SerializedObject(graphicsSettings);
            SerializedProperty list = so.FindProperty("m_AlwaysIncludedShaders");
            if (list == null) return;

            foreach (string shaderName in RuntimeShaders)
            {
                Shader shader = Shader.Find(shaderName);
                if (shader == null) continue;

                bool present = false;
                for (int i = 0; i < list.arraySize; i++)
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) present = true;
                if (present) continue;

                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetInt(SerializedObject so, string property, int value)
        {
            SerializedProperty p = so.FindProperty(property);
            if (p != null) p.intValue = value;
        }

        static void SetBool(SerializedObject so, string property, bool value)
        {
            SerializedProperty p = so.FindProperty(property);
            if (p != null) p.boolValue = value;
        }
    }
}
