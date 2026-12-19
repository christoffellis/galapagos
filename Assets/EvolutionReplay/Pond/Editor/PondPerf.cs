using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using EvolutionReplay.Pond.Sim;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace EvolutionReplay.Pond.Editor
{
    /// <summary>A quick performance read of the tide pool, so a change to its look can be checked without a profiler:
    ///   Unity.exe -batchmode -projectPath (harness) -executeMethod EvolutionReplay.Pond.Editor.PondPerf.Run
    ///     -pondPerfOut file.txt [-pondPerfBase baseline.txt] [-pondAfter 6000] [-pondPerfFrames 60] [-pond&lt;Config&gt; v]
    /// (or _claude_scratch/pondperf.sh, which syncs the harness and runs it).
    /// It grows the same pool the stills use (same seed and tick), then for three views (the whole pool, a crowd under
    /// the water, a plant up close) times, as medians over the frames:
    ///   view_ms   PondDirector.Frame with the sim paused: building the draw lists and submitting them (CPU)
    ///   submit_ms rendering the camera to a 1600x900 target (URP's CPU side: culling, shadows, batches)
    ///   gpu_wait_ms reading one pixel back after it: how long the GPU still needed
    ///   gc_kb     managed memory Frame allocated (GC.GetTotalMemory, so a rough figure)
    /// plus what was drawn (PondStats: calls, instances, triangles by layer), the sim's ms a tick, and the stem
    /// meshes' size. With a baseline it prints each number's change and flags the ones that got worse.</summary>
    public static class PondPerf
    {
        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++) if (a[i] == name) return a[i + 1];
            return null;
        }

        public static void Run()
        {
            int code = 0;
            try
            {
                string outPath = Arg("-pondPerfOut") ?? "D:/Unity Projects/_claude_scratch/pondperf/last.txt";
                string basePath = Arg("-pondPerfBase");
                int after = int.Parse(Arg("-pondAfter") ?? "6000");
                int frames = int.Parse(Arg("-pondPerfFrames") ?? "60");
                const int W = 1600, H = 900;
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));

                ShaderUtil.allowAsyncCompilation = false;          // (else a just-edited shader draws its placeholder at first)
                var d = PondSetup.BuildScene();
                d.Init();
                d.interactive = false;
                d.speedIndex = 0;                          // paused: Frame times the view alone
                d.StartPool();
                if (Arg("-pondLookOff") == "1")
                {   // the A/B for the underwater look: no light shafts, caustics or corals
                    if (d.Rays != null) d.Rays.strength = 0f;
                    d.Scenery.caustics = 0f; d.Scenery.drawCorals = false;
                }
                var sim = d.sim;
                int day = sim.cfg.dayTicks;
                long noon = ((after / day) + 1) * (long)day - day + day / 4;
                if (noon < after) noon += day;
                d.Advance((int)(noon - sim.tick) - 200);
                sim.profile = true; Array.Clear(sim.prof, 0, sim.prof.Length);
                var sw = Stopwatch.StartNew();
                d.Advance(200);                            // the sim's own cost, at this population
                double simMs = sw.Elapsed.TotalMilliseconds / 200.0;
                sim.profile = false;
                // by section (PondSim.Prof): the rest (grids, leaf sway, census) is what's left over
                double secSum = 0;
                string[] secName = { "sense_think", null, "move_act", "live", "plants_meat", "species" };
                var secs = new List<(string, double)>();
                for (int i = 0; i < secName.Length; i++) { if (secName[i] == null) continue; double ms = sim.prof[i] * 1000.0 / 200.0; secSum += ms; secs.Add(("sim." + secName[i] + "_ms", ms)); }
                secs.Add(("sim.other_ms", simMs - secSum));

                var cam = Camera.main;
                var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.aspect = W / (float)H;
                if (d.Tilt != null) d.Tilt.enabled = true;
                var px = new Texture2D(1, 1, TextureFormat.RGB24, false);
                void Render(out double submitMs, out double gpuMs)
                {
                    var t0 = Stopwatch.GetTimestamp();
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var t1 = Stopwatch.GetTimestamp();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);       // waits for the GPU to finish the frame
                    RenderTexture.active = prev;
                    var t2 = Stopwatch.GetTimestamp();
                    submitMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency; gpuMs = (t2 - t1) * 1000.0 / Stopwatch.Frequency;
                }

                var res = new List<(string key, double val)>();
                void Put(string k, double v) => res.Add((k, v));
                Put("creatures", sim.creatures.Count); Put("plants", sim.plants.Count);
                Put("leaves", sim.plants.Sum(p => p.leaves.Count));
                Put("sim_ms_tick", simMs);
                foreach (var (k, v) in secs) Put(k, v);

                float Wd = sim.cfg.width * PondBody.Scale;
                var rig = d.Rig;
                Creature busiest = null; int bn = -1;
                for (int i = 0; i < sim.creatures.Count; i += Mathf.Max(1, sim.creatures.Count / 200))
                {
                    var a = sim.creatures[i]; int n = 0;
                    foreach (var b in sim.creatures) if ((b.pos - a.pos).Len2 < 0.25f) n++;
                    if (n > bn) { bn = n; busiest = a; }
                }
                Plant fullest = null; foreach (var p in sim.plants) if (fullest == null || p.leaves.Count > fullest.leaves.Count) fullest = p;

                var views = new List<(string name, Vector3 target, float yaw, float pitch, float dist)>
                {
                    ("pool", new Vector3(Wd * 0.5f, 0, Wd * 0.5f), 30f, 58f, Wd * 1.05f),
                };
                if (busiest != null) views.Add(("crowd", new Vector3(busiest.pos.x, busiest.pos.y, busiest.pos.z) * PondBody.Scale, 40f, 14f, 6f));
                if (fullest != null) views.Add(("plant", new Vector3(fullest.root.x, sim.cfg.depth * 0.35f, fullest.root.z) * PondBody.Scale, 90f, 12f, 9f));

                IEnumerator<bool> All()
                {
                    foreach (var v in views)
                    {
                        rig.follow = null; rig.target = v.target; rig.yaw = v.yaw; rig.pitch = v.pitch; rig.dist = v.dist; rig.Apply();
                        for (int i = 0; i < 10; i++) { d.Frame(0.016f); Render(out _, out _); yield return true; }   // warm: stem chunks, pipelines
                        var view = new List<double>(); var sub = new List<double>(); var gpu = new List<double>(); var gc = new List<double>();
                        for (int i = 0; i < frames; i++)
                        {
                            long g0 = GC.GetTotalMemory(false);
                            sw.Restart(); d.Frame(0.016f); view.Add(sw.Elapsed.TotalMilliseconds);
                            gc.Add(Math.Max(0, GC.GetTotalMemory(false) - g0) / 1024.0);
                            Render(out double a, out double b); sub.Add(a); gpu.Add(b);
                            if (i < frames - 1) yield return true;           // (the stats below are this last frame's)
                        }
                        Put($"{v.name}.view_ms", Median(view));
                        Put($"{v.name}.submit_ms", Median(sub));
                        Put($"{v.name}.gpu_wait_ms", Median(gpu));
                        Put($"{v.name}.gc_kb", Median(gc));
                        long tot = 0; int calls = 0;
                        for (int l = 0; l < (int)PondStats.Layer.Count; l++)
                        {
                            tot += PondStats.tris[l]; calls += PondStats.calls[l];
                            if (v.name == "pool")                       // the per-layer split once (all views draw everything)
                            {
                                string ln = ((PondStats.Layer)l).ToString().ToLowerInvariant();
                                Put($"draw.{ln}.ktris", PondStats.tris[l] / 1000.0);
                                Put($"draw.{ln}.calls", PondStats.calls[l]);
                            }
                        }
                        Put($"{v.name}.ktris", tot / 1000.0); Put($"{v.name}.calls", calls);
                        yield return true;
                    }

                    // the stem meshes (rebuilt when a plant comes or goes: their size is memory and rebuild time)
                    long sv = 0, st = 0;
                    foreach (var m in d.Scenery.StemMeshes) if (m != null) { sv += m.vertexCount; st += m.GetIndexCount(0) / 3; }
                    Put("stems.kverts", sv / 1000.0); Put("stems.ktris", st / 1000.0);
                    sw.Restart(); d.Scenery.RebuildAllStems(); Put("stems.rebuild_ms", sw.Elapsed.TotalMilliseconds);

                    var sb = new StringBuilder();
                    foreach (var (k, val) in res) sb.Append(k).Append(' ').Append(val.ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
                    File.WriteAllText(outPath, sb.ToString());
                    Debug.Log("[PondPerf] wrote " + outPath + "\n" + Report(res, basePath));
                }
                // one frame per editor update: RenderMesh draws are only flushed at the end of an engine frame, so
                // frames run back to back in one call pile up into each render
                var all = All();
                void Tick()
                {
                    bool more = false;
                    try { more = all.MoveNext(); }
                    catch (Exception e) { Debug.LogError($"[PondPerf] failed: {e}"); code = 1; }
                    if (more) return;
                    EditorApplication.update -= Tick;
                    d.StopPool();
                    EditorApplication.Exit(code);
                }
                EditorApplication.update += Tick;
                return;
            }
            catch (Exception e) { Debug.LogError($"[PondPerf] failed: {e}"); code = 1; }
            EditorApplication.Exit(code);
        }

        static double Median(List<double> xs) { xs.Sort(); return xs.Count == 0 ? 0 : xs[xs.Count / 2]; }

        /// <summary>A table: each number, and with a baseline its change. Times worse by more than 10% (and 0.1 ms),
        /// triangles or calls up more than 5%, or allocations up more than 1 KB are marked WORSE.</summary>
        static string Report(List<(string key, double val)> res, string basePath)
        {
            var b = new Dictionary<string, double>();
            if (basePath != null && File.Exists(basePath))
                foreach (var line in File.ReadAllLines(basePath))
                {
                    var p = line.Split(' ');
                    if (p.Length == 2 && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) b[p[0]] = x;
                }
            var sb = new StringBuilder();
            sb.Append("PONDPERF ").Append(b.Count > 0 ? "vs " + basePath : "(no baseline)").Append('\n');
            int worse = 0;
            foreach (var (k, v) in res)
            {
                sb.Append("PONDPERF   ").Append(k.PadRight(22)).Append(v.ToString("0.###", CultureInfo.InvariantCulture).PadLeft(10));
                if (b.TryGetValue(k, out double o))
                {
                    double dv = v - o, pct = o != 0 ? dv / Math.Abs(o) * 100 : 0;
                    sb.Append("   was ").Append(o.ToString("0.###", CultureInfo.InvariantCulture).PadLeft(9))
                      .Append(pct.ToString("+0;-0;0", CultureInfo.InvariantCulture).PadLeft(6)).Append('%');
                    bool bad = k.EndsWith("_ms") || k.EndsWith("_ms_tick") ? dv > 0.25 && pct > 10
                             : k.EndsWith("ktris") || k.EndsWith("calls") || k.EndsWith("kverts") ? pct > 5
                             : k.EndsWith("gc_kb") ? dv > 1 : false;
                    if (bad) { sb.Append("  WORSE"); worse++; }
                }
                sb.Append('\n');
            }
            if (b.Count > 0) sb.Append("PONDPERF ").Append(worse == 0 ? "no regressions" : worse + " worse").Append('\n');
            return sb.ToString();
        }
    }
}
