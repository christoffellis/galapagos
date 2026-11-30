using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch mode: stills of a run's L-system trees (SimRun.Trees) at one tick: the tallest, the densest
    /// groves, and a few at random, close up and wider. Needs a run recorded with replay (-simReplay > 0) and graphics.
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.TreeShots.Run
    ///   -evoRun "D:\...\run" -evoOut "D:\...\shots" [-evoTick 20000] [-evoW 1600] [-evoH 900]</summary>
    public static class TreeShots
    {
        public static void Run()
        {
            int code = 0;
            try
            {
                string run = EvoReplaySetup.Arg("-evoRun"), outDir = EvoReplaySetup.Arg("-evoOut");
                int w = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1600"), h = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "900");
                float want = float.Parse(EvoReplaySetup.Arg("-evoTick") ?? "20000");
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);

                var d = EvoReplaySetup.BuildScene();
                d.runFolder = run;
                d.showUI = false;
                d.syncWorld = true;
                d.tiltShift = false;
                if (!d.Init()) throw new Exception("could not load run " + run);
                d.creatures.synchronous = true;
                d.lighting.fullSun = true;
                var data = d.data;
                float tick = Mathf.Min(want, data.LastTick);

                // living L-system trees at that tick
                var trees = new List<(int b, Vector3 p, float h)>();
                for (int b = 0; b < data.bushes.Count; b++)
                {
                    var life = data.PlantAt(b, tick);
                    if (life.tree == null) continue;
                    data.BushAt(b, tick, out _, out _, out _, out bool dead, out _);
                    if (dead) continue;
                    trees.Add((b, life.p, data.PlantGene(life, 0)));
                }
                Debug.Log($"[TreeShots] {trees.Count} living L-system trees at tick {tick}");
                if (trees.Count == 0) throw new Exception("no L-system trees in this run");

                int Neighbours(Vector3 p) => trees.Count(t => (t.p - p).sqrMagnitude < 36f);
                var shots = new List<(string name, Vector3 p, float dist, float pitch)>();
                foreach (var t in trees.OrderByDescending(t => t.h).Take(2)) shots.Add(($"tallest_b{t.b}", t.p, 6f, 10f));
                foreach (var t in trees.OrderByDescending(t => Neighbours(t.p)).Take(2)) shots.Add(($"grove_b{t.b}", t.p, 12f, 18f));
                var rnd = new System.Random(7);
                for (int i = 0; i < 3; i++) { var t = trees[rnd.Next(trees.Count)]; shots.Add(($"random_b{t.b}", t.p, 7f, 12f)); }
                // close-ups for small trees (the founders are under a unit tall): framed by the tree's own height
                for (int i = 0; i < 3; i++) { var t = trees[rnd.Next(trees.Count)]; shots.Add(($"close_b{t.b}", t.p, Mathf.Clamp(t.h * 3.5f, 1.6f, 6f), 9f)); }
                { var t = trees.OrderByDescending(t => Neighbours(t.p)).First(); shots.Add(($"wide_b{t.b}", t.p, 22f, 50f)); }

                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt;
                cam.aspect = w / (float)h;
                int n = 0;
                foreach (var s in shots)
                {
                    d.tick = tick;
                    // let the trees in view grow their meshes (a few are built each frame)
                    for (int i = 0; i < 200; i++)
                    {
                        d.rig.LookAt(s.p, s.dist);
                        d.rig.pitch = s.pitch; d.rig.yaw = 30f + 70f * n;
                        d.Step(1f / 30f, 0f, false, i == 199);
                    }
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                    RenderTexture.active = prev;
                    string file = Path.Combine(outDir, $"{n++:D2}_{s.name}_t{(int)tick}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"[TreeShots] wrote {file}");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[TreeShots] failed: {e}");
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
