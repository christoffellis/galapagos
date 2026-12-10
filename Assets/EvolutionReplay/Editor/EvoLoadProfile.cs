using System;
using UnityEditor;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Times a live start step by step (the director logs "load steps" when it's ready), so the steps that
    /// would freeze the loader show. Batch, with graphics:
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoLoadProfile.Run [-evoSeed 5]</summary>
    public static class EvoLoadProfile
    {
        public static void Run()
        {
            int code = 0;
            try
            {
                var d = EvoReplaySetup.BuildScene();
                d.live = true; d.skipHomepage = true;
                d.liveSeed = int.Parse(EvoReplaySetup.Arg("-evoSeed") ?? "5");
                d.liveRunsFolder = EvoReplaySetup.Arg("-evoRuns") ?? System.IO.Path.GetFullPath("../_claude_scratch/loadprof_runs");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (!d.Init()) throw new Exception("live start failed");
                Debug.Log($"[EvoLoadProfile] done in {sw.Elapsed.TotalSeconds:0.0}s");
                UnityEngine.Object.DestroyImmediate(d.gameObject);
            }
            catch (Exception e) { Debug.LogError($"[EvoLoadProfile] {e}"); code = 1; }
            EditorApplication.Exit(code);
        }
    }
}
