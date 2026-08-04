using NSWorld.World.Generation;
using UnityEditor;
using UnityEngine;

namespace NSWorld.EditorTools
{
    /// <summary>
    /// Inspector buttons for generating and clearing a district without entering play mode, so the
    /// layout can be iterated on at edit time.
    /// </summary>
    [CustomEditor(typeof(CityDistrictGenerator))]
    public sealed class CityDistrictGeneratorEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var generator = (CityDistrictGenerator)target;
            EditorGUILayout.Space(8f);

            using (new EditorGUI.DisabledScope(generator.Definition == null))
            {
                if (GUILayout.Button("Generate District", GUILayout.Height(28f)))
                {
                    generator.Generate();
                    MarkDirty(generator);
                }

                if (GUILayout.Button("Randomise Seed + Generate"))
                {
                    Undo.RecordObject(generator.Definition, "Randomise district seed");
                    generator.Definition.seed = Random.Range(1, int.MaxValue);
                    EditorUtility.SetDirty(generator.Definition);
                    generator.Generate();
                    MarkDirty(generator);
                }
            }

            if (GUILayout.Button("Clear"))
            {
                generator.Clear();
                MarkDirty(generator);
            }

            if (generator.Definition == null)
                EditorGUILayout.HelpBox("Assign a CityDistrictDefinition to generate.", MessageType.Info);
            else if (generator.Layout != null)
                EditorGUILayout.HelpBox(
                    $"{generator.PointsOfInterest.Count} points of interest · " +
                    $"{generator.Layout.Roads.Count} road segments · " +
                    $"{generator.Layout.Intersections.Count} intersections",
                    MessageType.None);
        }

        static void MarkDirty(Object target)
        {
            if (Application.isPlaying) return;
            EditorUtility.SetDirty(target);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
                UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
        }
    }
}
