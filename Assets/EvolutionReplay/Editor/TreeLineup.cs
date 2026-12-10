using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch mode: the base plants (TreeGenome.Bush, SmallTree, JungleTree) stood in a row beside a founding
    /// animal, to scale, in a recorded run's world at its first snapshot (the plants round them cleared). Needs graphics.
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.TreeLineup.Run
    ///   -evoRun "D:\...\run" -evoOut "D:\...\shots" [-evoW 1600] [-evoH 900]
    ///   [-evoSpiky 0.8]: thorns and seed fluff on every base plant (wood and fruit spikiness) [-evoGrow 0.5]: how grown
    ///   their features are drawn (EvoPlants.previewGrow)</summary>
    public static class TreeLineup
    {
        public static void Run()
        {
            int code = 0;
            try
            {
                string run = EvoReplaySetup.Arg("-evoRun"), outDir = EvoReplaySetup.Arg("-evoOut");
                int w = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1600"), h = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "900");
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "lineup_*.png")) File.Delete(f);

                var d = EvoReplaySetup.BuildScene();
                d.runFolder = run;
                d.showUI = false;
                d.syncWorld = true;
                d.tiltShift = false;
                if (!d.Init()) throw new Exception("could not load run " + run);
                d.creatures.synchronous = true;
                d.lighting.fullSun = true;
                var data = d.data; var world = d.world; var plants = world.plants;
                float R = data.planet.R;
                var snap = data.Snap(0);
                float tick = snap.tick;

                // a founding animal on dry, fairly level land
                Vector3 A = Vector3.zero; int who = -1;
                for (int i = 0; i < snap.n && who < 0; i++)
                {
                    var p = EvoPlanet.ToUnity(new Vector3(snap.px[i], snap.py[i], snap.pz[i]) / 32767f).normalized * R;
                    if (world.HeightP(p) < 0.8f) continue;
                    var up = p.normalized; var t1 = Vector3.Cross(up, Vector3.up).normalized; var t2 = Vector3.Cross(up, t1);
                    float spread = 0f;
                    foreach (var o in new[] { t1, -t1, t2, -t2 }) spread = Mathf.Max(spread, Mathf.Abs(world.HeightP((p + o * 4f).normalized * R) - world.HeightP(p)));
                    if (spread > 0.6f) continue;
                    // dry land all round, out to where the row and the camera stand (no river or dam in the shot)
                    bool wet = false;
                    for (int k = 0; k < 12 && !wet; k++)
                    {
                        float a = k * 0.5236f;
                        foreach (float rr in new[] { 6f, 12f, 20f })
                            if (world.HeightP((p + (t1 * Mathf.Cos(a) + t2 * Mathf.Sin(a)) * rr).normalized * R) < 0.8f) { wet = true; break; }
                    }
                    if (wet) continue;
                    A = p; who = i;
                }
                if (who < 0) throw new Exception("no animal on level land");
                Debug.Log($"[TreeLineup] animal id {snap.ids[who]} at {A}");

                // any living plant life to copy the plant genes (colours) from
                ReplayData.PlantLife baseLife = default;
                for (int b = 0; b < data.bushes.Count; b++) { var l = data.PlantAt(b, tick); if (l.tree != null) { baseLife = l; break; } }

                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt;
                cam.aspect = w / (float)h;
                var genomes = new[] { ("bush", Trees.TreeGenome.Bush(), 1.6f), ("small", Trees.TreeGenome.SmallTree(), 4.5f), ("jungle", Trees.TreeGenome.JungleTree(), 10.5f) };
                string spiky = EvoReplaySetup.Arg("-evoSpiky"), grow = EvoReplaySetup.Arg("-evoGrow");
                if (spiky != null)
                {
                    double sp = double.Parse(spiky, System.Globalization.CultureInfo.InvariantCulture);
                    foreach (var (_, g, _) in genomes) { g.traits[0].spikiness = sp; g.traits[1].spikiness = sp; g.traits[3].spikiness = sp; }
                }
                if (grow != null) plants.previewGrow = float.Parse(grow, System.Globalization.CultureInfo.InvariantCulture);
                // -evoLeafDis 0.05: the leaf discolour gene (luminous leaves below ~0.22); -evoNight 1: midnight
                string ldis = EvoReplaySetup.Arg("-evoLeafDis");
                if (ldis != null) foreach (var (_, g, _) in genomes) g.traits[2].discolour = double.Parse(ldis, System.Globalization.CultureInfo.InvariantCulture);
                if (EvoReplaySetup.Arg("-evoNight") == "1") d.lighting.forceNight = true;
                string full = EvoReplaySetup.Arg("-evoFull");                    // fruit on the trees (0: in flower)
                if (full != null) plants.previewFull = float.Parse(full, System.Globalization.CultureInfo.InvariantCulture);

                void Place(Vector3 right)
                {
                    plants.previewTrees.Clear();
                    foreach (var (_, g, dist) in genomes)
                    {
                        var life = baseLife; life.tree = g; life.p = (A + right * dist).normalized * R;
                        plants.previewTrees.Add((life, 40f));
                    }
                    plants.previewClear = ((A + right * 6f).normalized * R, 11f * 11f);
                }

                int n = 0;
                foreach (var (name, dist, pitch, along) in new[] { ("row", 17f, 6f, 5.5f), ("row_high", 22f, 20f, 5.5f), ("bush_close", 3.6f, 6f, 0.8f), ("small_close", 7f, 5f, 2.8f), ("jungle_close", 13f, 4f, 8f) })
                {
                    Vector3 right = Vector3.zero;
                    for (int i = 0; i < 160; i++)
                    {
                        // the row runs along the camera's right, so all three stand side by side in view
                        var upA = A.normalized;
                        right = cam.transform.right; right = (right - upA * Vector3.Dot(right, upA)).normalized;
                        Place(right);
                        d.tick = tick;
                        d.rig.LookAt(A + right * along + upA * Mathf.Min(3f, dist * 0.12f), dist);
                        d.rig.pitch = pitch; d.rig.yaw = 20f;
                        d.Step(1f / 30f, 0f, false, i == 159);
                    }
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                    RenderTexture.active = prev;
                    string file = Path.Combine(outDir, $"lineup_{n++:D2}_{name}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"[TreeLineup] wrote {file}");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[TreeLineup] failed: {e}");
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
