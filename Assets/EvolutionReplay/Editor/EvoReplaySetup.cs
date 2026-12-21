using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EvolutionReplay.Editor
{
    public static class EvoReplaySetup
    {
        const string ScenePath = "Assets/EvolutionReplay/EvolutionReplay.unity";

        [MenuItem("Tools/Evolution Replay/Create Replay Scene")]
        public static void CreateScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildScene();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
            Debug.Log($"[EvolutionReplay] Scene saved to {ScenePath}. Set the run folder on 'Evolution Replay' and press Play.");
        }

        /// <summary>Batch mode version of the menu item (no prompts).</summary>
        public static void CreateSceneBatch()
        {
            BuildScene();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
            EditorApplication.Exit(0);
        }

        internal static EvoReplayDirector BuildScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
            var go = new GameObject("Evolution Replay");
            var d = go.AddComponent<EvoReplayDirector>();
            d.vertexLitShader = Shader.Find("Evolution/VertexLit");
            d.waterShader = Shader.Find("Evolution/Water");
            d.riverShader = Shader.Find("Evolution/River");
            d.grassShader = Shader.Find("Evolution/Grass");
            d.tiltShiftShader = Shader.Find("Hidden/Evolution/TiltShift");
            return d;
        }

        /// <summary>Batch mode: render stills of a run without opening the editor UI.
        /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoReplaySetup.RenderPreview
        ///   -evoRun "D:\...\runs\r3_seed3" -evoOut "D:\...\preview" -evoShots "150120:188:218:14:30:20,..." (tick:x:z:distance:pitch:yaw;
        ///   planet runs: p:tick:x:y:z:distance:pitch:yaw, a Unity-space direction to the point looked at)</summary>
        public static void RenderPreview()
        {
            int code = 0;
            try
            {
                string run = Arg("-evoRun"), outDir = Arg("-evoOut"), shots = Arg("-evoShots") ?? "150120:188:218:14:24:30";
                int w = int.Parse(Arg("-evoW") ?? "1600"), h = int.Parse(Arg("-evoH") ?? "900");
                Directory.CreateDirectory(outDir);
                var d = BuildScene();
                d.runFolder = run;
                d.showUI = false;
                d.syncWorld = true;
                d.tiltShift = (Arg("-evoTilt") ?? "1") != "0";
                EvoPlants.LBuildsPerFrame = 100000;    // stills: every tree in view built before the shot (live play spreads it, 8 a frame)
                if (Arg("-evoTreeShare") != null) EvoPlants.LTreeShare = float.Parse(Arg("-evoTreeShare"), System.Globalization.CultureInfo.InvariantCulture);   // A/B of tree mesh sharing (0: off)
                if (!d.Init()) throw new Exception("could not load run " + run);
                d.creatures.synchronous = true;     // stills: wait for bodies to be built from genes
                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt;
                cam.aspect = w / (float)h;
                int n = 0;
                foreach (var shot in shots.Split(','))
                {
                    var p = shot.Split(':');
                    if (p[0] == "p")
                    {   // planet: p:tick:x:y:z:distance:pitch:yaw (a Unity-space direction to the point on the globe)
                        var inv = System.Globalization.CultureInfo.InvariantCulture;
                        d.tick = float.Parse(p[1], inv);
                        var dir = new Vector3(float.Parse(p[2], inv), float.Parse(p[3], inv), float.Parse(p[4], inv)).normalized;
                        d.rig.LookAt(dir * d.data.planet.R, float.Parse(p[5], inv));
                        d.rig.pitch = p.Length > 6 ? float.Parse(p[6], inv) : 24f;
                        d.rig.yaw = p.Length > 7 ? float.Parse(p[7], inv) : 30f;
                    }
                    else
                    {
                        d.tick = float.Parse(p[0]);
                        d.rig.LookAt(float.Parse(p[1]), float.Parse(p[2]), float.Parse(p[3]));
                        d.rig.pitch = p.Length > 4 ? float.Parse(p[4]) : 24f;
                        d.rig.yaw = p.Length > 5 ? float.Parse(p[5]) : 30f;
                    }
                    // a few steps so poses settle (facing, walk cycle) before the still
                    // draws are queued per frame and batch mode never ends the frame, so only draw on the last step
                    for (int i = 0; i < 12; i++) { d.tick += 2; d.Step(1f / 30f, 2f, false, i == 11); }
                    Debug.Log($"[EvolutionReplay] shot {n}: {d.creatures.BuildStats}");
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                    RenderTexture.active = prev;
                    string file = Path.Combine(outDir, $"unity_{n++:D2}_t{(int)d.tick}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Debug.Log($"[EvolutionReplay] wrote {file}");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[EvolutionReplay] preview failed: {e}");
                code = 1;
            }
            EditorApplication.Exit(code);
        }

        internal static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }
    }
}
