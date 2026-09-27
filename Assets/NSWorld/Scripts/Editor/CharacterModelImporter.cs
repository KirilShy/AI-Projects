using UnityEditor;
using UnityEngine;

namespace NSWorld.EditorTools
{
    /// <summary>
    /// Imports the character models in Resources/People with legacy animation so citizens can play
    /// their walk and idle clips from code without an Animator Controller asset; looping clips
    /// (idle, walk, run, sitting) are marked to loop.
    /// </summary>
    public sealed class CharacterModelImporter : AssetPostprocessor
    {
        const string Folder = "Assets/NSWorld/Resources/People/";

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Legacy;
            // Blender exports put a 100× scale and a -90° turn on the armature that legacy clips
            // don't account for, collapsing the skeleton; baking the conversion removes both.
            importer.bakeAxisConversion = true;
            importer.importCameras = false;
            importer.importLights = false;
        }

        void OnPreprocessAnimation()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var importer = (ModelImporter)assetImporter;
            ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
            foreach (ModelImporterClipAnimation clip in clips)
            {
                string name = clip.name.ToLowerInvariant();
                bool loop = name.Contains("idle") || name.Contains("walk") || name.Contains("run") ||
                            name.Contains("sit") || name.Contains("dance") || name.Contains("talk");
                clip.loopTime = loop;
                clip.wrapMode = loop ? WrapMode.Loop : WrapMode.Once;
            }
            importer.clipAnimations = clips;
        }
    }
}
