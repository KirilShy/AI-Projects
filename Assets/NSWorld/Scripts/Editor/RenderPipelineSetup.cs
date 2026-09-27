using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NSWorld.EditorTools
{
    /// <summary>
    /// Creates the project's URP pipeline asset and makes it active for every quality level.
    ///
    /// SETUP.md assumes the "Universal 3D" template, which ships these assets. A project opened any
    /// other way has URP installed but not active, so every URP/Lit material renders magenta. Doing it
    /// in code means a fresh clone is one menu click from rendering correctly.
    /// </summary>
    public static class RenderPipelineSetup
    {
        const string PipelineAssetName = "URP_Pipeline.asset";
        const string RendererAssetName = "URP_Renderer.asset";

        [MenuItem("NS World/Setup Render Pipeline", priority = 40)]
        static void SetupFromMenu() => EnsureUniversalPipeline("Assets/NSWorld/Settings");

        public static UniversalRenderPipelineAsset EnsureUniversalPipeline(string folder)
        {
            string pipelinePath = $"{folder}/{PipelineAssetName}";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);

            if (pipeline == null)
            {
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, $"{folder}/{RendererAssetName}");

                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                pipeline.supportsHDR = true;
                pipeline.msaaSampleCount = 4;
                pipeline.shadowDistance = 150f;
                AssetDatabase.CreateAsset(pipeline, pipelinePath);
                AssetDatabase.SaveAssets();
            }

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

            AssetDatabase.SaveAssets();
            return pipeline;
        }
    }
}
