using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlanetForge.EditorTools
{
    public static class PlanetForgeEditor
    {
        public const string Root = "Assets/PlanetForge";
        public const string ScenePath = Root + "/PlanetForge.unity";

        [MenuItem("Tools/Planet Forge/Create or Reset Scene")]
        public static void CreateSceneMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            CreateScene();
        }

        [MenuItem("Tools/Planet Forge/Open Scene")]
        public static void OpenScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!File.Exists(ScenePath)) CreateScene(); else EditorSceneManager.OpenScene(ScenePath);
        }

        public static PlanetForgeApp CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.farClipPlane = 6000f; cam.fieldOfView = 50f;
            camGo.AddComponent<AudioListener>();
            camGo.transform.SetPositionAndRotation(new Vector3(0, 40, -140), Quaternion.Euler(16, 0, 0));

            var go = new GameObject("Planet Forge");
            var app = go.AddComponent<PlanetForgeApp>();
            app.simShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(Root + "/Shaders/ForgeSim.compute");
            app.particleShader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Shaders/ForgeParticle.shader");
            app.glowShader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Shaders/ForgeGlow.shader");
            app.skyShader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Shaders/ForgeSky.shader");
            app.surfaceShader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Shaders/ForgeSurface.shader");
            if (app.simShader == null || app.particleShader == null) Debug.LogError("[PlanetForge] shaders not found under " + Root + "/Shaders");

            RenderSettings.skybox = null;   // PlanetForgeApp installs its procedural sky at runtime
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.03f, 0.036f, 0.055f);
            EditorSceneManager.SaveScene(scene, ScenePath);
            return app;
        }
    }

    /// <summary>Batch mode stills of a scenario over time (needs graphics: no -nographics).
    /// Unity.exe -batchmode -projectPath ... -executeMethod PlanetForge.EditorTools.ForgeShots.Run
    ///   -pfOut D:\...\shots [-pfScenario 0] [-pfFrames 1,60,240] [-pfW 1280] [-pfH 720] [-pfView 0] [-pfBudget 60000]
    ///   [-pfDist 150] [-pfYaw 0] [-pfPitch 20] [-pfFire 120]</summary>
    public static class ForgeShots
    {
        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }
        static float F(string name, float def) => float.TryParse(Arg(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;

        public static void Run()
        {
            int code = 0;
            try
            {
                string outDir = Arg("-pfOut") ?? "D:/Unity Projects/_claude_scratch/pfshots";
                int scenario = (int)F("-pfScenario", 0);
                int w = (int)F("-pfW", 1280), h = (int)F("-pfH", 720);
                var frames = new List<int>();
                foreach (var t in (Arg("-pfFrames") ?? "1,60,180,360").Split(',')) frames.Add(int.Parse(t));
                int fireAt = (int)F("-pfFire", -1);
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);

                var app = PlanetForgeEditor.CreateScene();
                app.startScenario = scenario;
                app.settings.viewMode = (int)F("-pfView", 0);
                app.settings.mergedSurface = F("-pfMerged", 1) > 0;
                app.settings.particleBudget = (int)F("-pfBudget", app.settings.particleBudget);
                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { antiAliasing = 1 };
                cam.targetTexture = rt; cam.aspect = w / (float)h;
                app.Init(cam);
                app.rig.autoOrbit = 0f;
                if (Arg("-pfDist") != null) { app.rig.distance = app.rig.distanceGoal = F("-pfDist", 150); }
                if (Arg("-pfYaw") != null) app.rig.yaw = F("-pfYaw", 0);
                if (Arg("-pfPitch") != null) app.rig.pitch = F("-pfPitch", 20);
                Debug.Log($"[PFShot] scenario {Presets.All[scenario].name}: {app.lastBuild.count} particles r={app.lastBuild.particleRadius:0.###} build {app.lastBuild.buildMs:0} ms errors {app.lastBuild.errors.Count}");
                foreach (var e in app.lastBuild.errors) Debug.Log("[PFShot] build error " + e);

                var ldr = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                int frame = 0, last = frames[frames.Count - 1];
                var sw = System.Diagnostics.Stopwatch.StartNew();
                void Tick()
                {
                    try
                    {
                        frame++;
                        if (frame % 30 == 0 && app.settings.followCenter) { app.stats.ReadNow(app.sim); if (app.stats.hasFocus) app.rig.Follow(app.stats.focus); }
                        if (frame == fireAt) app.Fire(new Ray(cam.transform.position, cam.transform.forward));
                        app.Frame(1f / 60f, readInput: false, draw: frames.Contains(frame));
                        if (frames.Contains(frame))
                        {
                            app.stats.ReadNow(app.sim);
                            var req = new RenderPipeline.StandardRequest { destination = rt };
                            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
                            Graphics.Blit(rt, ldr);
                            var prev = RenderTexture.active; RenderTexture.active = ldr;
                            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                            RenderTexture.active = prev;
                            File.WriteAllBytes(Path.Combine(outDir, $"s{scenario}_f{frame:D4}.png"), tex.EncodeToPNG());
                            UnityEngine.Object.DestroyImmediate(tex);
                            var st = app.stats;
                            Debug.Log($"[PFShot] frame {frame} t={app.sim.simTime:0.00}s sub={app.sim.lastSubsteps} alive={st.alive} bodies={st.bodies} largest={st.largest} frags={st.fragments} bonds={st.bondCount} molten={st.molten} vapor={st.vapor} meanT={st.meanTemp:0} maxT={st.maxTemp:0} KE={st.kinetic:0.##e0} focus={st.focus} wall={sw.Elapsed.TotalSeconds:0.0}s");
                        }
                        if (frame >= last) Finish(0);
                    }
                    catch (Exception ex) { Debug.LogException(ex); Finish(1); }
                }
                void Finish(int c)
                {
                    EditorApplication.update -= Tick;
                    EditorApplication.Exit(c);
                }
                EditorApplication.update += Tick;
                return;
            }
            catch (Exception ex) { Debug.LogException(ex); code = 1; }
            EditorApplication.Exit(code);
        }
    }

    /// <summary>Batch timing: -executeMethod PlanetForge.EditorTools.ForgeBench.Run [-pfScenario 0] [-pfW 1920 -pfH 1080]</summary>
    public static class ForgeBench
    {
        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }

        public static void Run()
        {
            int code = 0;
            try
            {
                int scenario = int.Parse(Arg("-pfScenario") ?? "0");
                int w = int.Parse(Arg("-pfW") ?? "1920"), h = int.Parse(Arg("-pfH") ?? "1080");
                var app = PlanetForgeEditor.CreateScene();
                app.startScenario = scenario;
                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR);
                cam.targetTexture = rt; cam.aspect = w / (float)h;
                app.Init(cam);
                var sim = app.sim; var s = app.settings;
                var one = new GpuParticle[1];
                void Sync() => sim.particles.GetData(one, 0, 0, 1);
                double Time(int n, Action a)
                {
                    a(); Sync();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < n; i++) a();
                    Sync();
                    return sw.Elapsed.TotalMilliseconds / n;
                }
                // advance into the action first
                for (int i = 0; i < 200; i++) sim.Advance(s, 1f / 60f);
                Sync();
                double full = Time(60, () => sim.Advance(s, 1f / 60f));
                int keep = s.maxSubsteps; s.maxSubsteps = 1;
                double single = Time(60, () => sim.Advance(s, 1f / 60f));
                s.maxSubsteps = keep;
                double vol = Time(60, () => sim.UpdateVolume(s));
                void Draw()
                {
                    app.view.Render(sim, s, cam, app.rig.distance);
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    RenderPipeline.SubmitRenderRequest(cam, req);
                }
                double render = Time(30, Draw);
                s.mergedSurface = false;
                double renderP = Time(30, Draw);
                s.mergedSurface = true;
                var stw = System.Diagnostics.Stopwatch.StartNew();
                app.stats.ReadNow(sim);
                double stats = stw.Elapsed.TotalMilliseconds;
                Debug.Log($"[PFBench] n={sim.count} substeps={sim.lastSubsteps} frame-sim={full:0.00}ms one-substep-frame={single:0.00}ms " +
                          $"=> per-substep~{(full - single) / Mathf.Max(1, sim.lastSubsteps - 1):0.00}ms volume={vol:0.00}ms render-merged={render:0.00}ms render-particles={renderP:0.00}ms stats-readback={stats:0.0}ms ({w}x{h})");
            }
            catch (Exception ex) { Debug.LogException(ex); code = 1; }
            EditorApplication.Exit(code);
        }
    }
}
