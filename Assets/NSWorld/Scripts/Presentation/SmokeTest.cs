using System;
using System.Collections;
using UnityEngine;

namespace NSWorld.Presentation
{
    /// <summary>
    /// Build verification: launched with <c>-smoketest &lt;png path&gt; [seconds]</c>, a player runs the
    /// simulation for a while, saves a screenshot from inside the game, and quits. It checks what a
    /// successful build cannot: that shaders were included, the NavMesh bakes, and the city renders.
    /// Inert unless the argument is present.
    /// </summary>
    public static class SmokeTest
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-smoketest");
            if (index < 0 || index + 1 >= args.Length) return;

            float seconds = 30f;
            if (index + 2 < args.Length) float.TryParse(args[index + 2], out seconds);

            var runner = new GameObject("Smoke Test").AddComponent<SmokeTestRunner>();
            runner.Configure(args[index + 1], seconds);
            UnityEngine.Object.DontDestroyOnLoad(runner.gameObject);
        }
    }

    sealed class SmokeTestRunner : MonoBehaviour
    {
        string _path;
        float _seconds;

        public void Configure(string path, float seconds)
        {
            _path = path;
            _seconds = Mathf.Max(5f, seconds);
        }

        IEnumerator Start()
        {
            Debug.Log($"[NSWorld] Smoke test: capturing {_path} after {_seconds:0} s.");
            yield return new WaitForSecondsRealtime(_seconds);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(_path);
            // The capture is written asynchronously at the end of a later frame.
            yield return new WaitForSecondsRealtime(2f);
            Debug.Log($"[NSWorld] Smoke test: done, {1f / Mathf.Max(Time.smoothDeltaTime, 0.0001f):0} fps.");
            Application.Quit();
        }
    }
}
