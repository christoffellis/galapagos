using System;
using System.Globalization;
using EvolutionReplay.Trees;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EvolutionReplay.Editor
{
    /// <summary>Evolved trees (Runtime/Trees): a viewer scene, and headless runs that write specimens.json
    /// (opens in the reference viewer, evolved_trees.html), gens.csv and run_info.json.</summary>
    public static class TreeMenu
    {
        const string ScenePath = "Assets/EvolutionReplay/EvolvedTrees.unity";

        [MenuItem("Tools/Evolution Replay/Evolved Trees Viewer")]
        public static void CreateScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.80f, 0.86f, 0.88f);
            cam.farClipPlane = 300;
            camGo.AddComponent<AudioListener>();
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; sun.intensity = 1.3f;
            sun.transform.rotation = Quaternion.Euler(50, -30, 0);
            var view = new GameObject("Evolved Trees").AddComponent<EvolvedTreesView>();
            view.shader = Shader.Find("Evolution/VertexLit");   // a serialized reference keeps the shader in builds
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
            Selection.activeGameObject = view.gameObject;
            Debug.Log($"[EvolvedTrees] Scene saved to {ScenePath}. Press Play to watch the trees evolve.");
        }

        [MenuItem("Tools/Evolution Replay/Evolve Trees (headless)")]
        public static void RunInteractive()
        {
            var cfg = new TreeEvoConfig();
            try
            {
                string dir = Run(cfg, 250, SimMenu.DefaultRunsDir, null, (g, n, st) =>
                    EditorUtility.DisplayCancelableProgressBar("Evolving trees",
                        $"generation {g} / {n} · {st.alive} alive · {st.strangledShare:P0} strangled · height {st.meanHeight:0.0} m", g / (float)n));
                Debug.Log($"[EvolvedTrees] run written to {dir}");
                EditorUtility.RevealInFinder(dir);
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        /// <summary>Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.TreeMenu.RunBatch
        ///   [-treeSeed 1] [-treeGens 250] [-treeKillCost 400] [-treeNovelty 1] [-treePop 120] [-treeOut dir] [-treeName name] -quit</summary>
        public static void RunBatch()
        {
            var cfg = new TreeEvoConfig();
            int gens = 250;
            string outRoot = SimMenu.DefaultRunsDir, name = null;
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                string v = a[i + 1];
                switch (a[i])
                {
                    case "-treeSeed": cfg.seed = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-treeGens": gens = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-treeKillCost": cfg.killCost = double.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-treeNovelty": cfg.noveltyWeight = double.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-treePop": cfg.population = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "-treeOut": outRoot = v; break;
                    case "-treeName": name = v; break;
                }
            }
            try
            {
                string dir = Run(cfg, gens, outRoot, name, (g, n, st) =>
                {
                    if (g % 25 == 0) Debug.Log($"[EvolvedTrees] {st.Csv()}");
                    return false;
                });
                Debug.Log($"[EvolvedTrees] TREES DONE {dir}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[EvolvedTrees] TREES FAILED {e}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.TreeMenu.Shots
        ///   [-treeSeed 1] [-treeGens 150] [-treeKillCost 400] -treeShotOut dir -quit   (not -nographics)
        /// Renders the best tree and the first stand of the last generation, from two sides each, to PNGs.</summary>
        public static void Shots()
        {
            var cfg = new TreeEvoConfig();
            int gens = 150;
            string outDir = SimMenu.DefaultRunsDir;
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                string v = a[i + 1];
                if (a[i] == "-treeSeed") cfg.seed = int.Parse(v, CultureInfo.InvariantCulture);
                else if (a[i] == "-treeGens") gens = int.Parse(v, CultureInfo.InvariantCulture);
                else if (a[i] == "-treeKillCost") cfg.killCost = double.Parse(v, CultureInfo.InvariantCulture);
                else if (a[i] == "-treeShotOut") outDir = v;
            }
            try
            {
                System.IO.Directory.CreateDirectory(outDir);
                var evo = new TreeEvolution(cfg);
                for (int g = 0; g < gens; g++) evo.Step();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var mat = new Material(Shader.Find("Evolution/VertexLit"));
                EvolvedTreesView.Daylight();
                var sun = new GameObject("Sun").AddComponent<Light>();
                sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; sun.intensity = 1.3f;
                sun.transform.rotation = Quaternion.Euler(50, -30, 0);
                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.80f, 0.86f, 0.88f);
                var go = new GameObject("Trees", typeof(MeshFilter), typeof(MeshRenderer));
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                var mf = go.GetComponent<MeshFilter>();
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                ground.transform.localScale = new Vector3(16, 0.01f, 16);
                ground.GetComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.36f, 0.42f, 0.30f) };

                var m = new TreeMesher();
                void Shoot(string name, float yaw)
                {
                    mf.sharedMesh = m.ToMesh(mf.sharedMesh);
                    var bnd = mf.sharedMesh.bounds;
                    float r = Mathf.Max(bnd.extents.x, bnd.extents.z, bnd.extents.y) * 2.4f;
                    var target = new Vector3(0, bnd.center.y * 0.9f, 0);
                    cam.transform.position = target + Quaternion.Euler(12, yaw, 0) * new Vector3(0, 0, -r);
                    cam.transform.LookAt(target);
                    const int w = 1280, h = 960;
                    var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                    cam.targetTexture = rt;
                    var req = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = rt };
                    if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(cam, req)) UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                    RenderTexture.active = prev; cam.targetTexture = null;
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex); rt.Release();
                }
                m.Clear(); m.AddTree(evo.Best, 0, 0, false);
                Shoot("best_a", 30);    // the first render in batch mode comes out unlit: shoot it again
                Shoot("best_a", 30); Shoot("best_b", 150);
                if (evo.lastStands.Count > 0)
                {
                    var (plants, r) = evo.lastStands[0];
                    m.Clear(); m.AddStand(plants, r);
                    Shoot("stand_a", 30); Shoot("stand_b", 200);
                }
                Debug.Log($"[EvolvedTrees] SHOTS DONE {outDir}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[EvolvedTrees] SHOTS FAILED {e}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>Evolves <paramref name="gens"/> generations, snapshotting the best tree at 0, 1, 25, 100 and the last
        /// (and a stand at 1 and 100), and writes the run. <paramref name="progress"/> returns true to stop early.</summary>
        public static string Run(TreeEvoConfig cfg, int gens, string outRoot, string name, Func<int, int, TreeGenStats, bool> progress)
        {
            var evo = new TreeEvolution(cfg);
            var files = new TreeRunFiles(evo);
            for (int g = 0; g < gens; g++)
            {
                var st = evo.Step();
                if (g == 0 || g == 1 || g == 25 || g == 100) files.Snapshot(withStand: g == 1 || g == 100);
                if (progress != null && progress(g, gens, st)) break;
            }
            files.SnapshotFinal();
            return files.Write(outRoot, name);
        }
    }
}
