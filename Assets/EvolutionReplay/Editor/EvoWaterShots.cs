// Stills of the planet's standing water, for before/after comparisons of the water system. Batch, WITH graphics:
// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoWaterShots.Run -evoTag name [-evoSeed 5] [-evoOut dir]
// Views: the biggest lake's shore, the sea's coast, a river running into still water, a dam's pond; then the land
// reshaped beside the lake (a hole dug next to the shore, a channel cut into it, an island raised in it), each shown
// at once (before the water has caught up), once the water has settled, and while a hole fills. Logs how long the
// water took to follow each edit ([WS] lines).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    public static class EvoWaterShots
    {
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        static EvoReplayDirector d;
        static SimRun run;
        static RenderTexture rt;
        static Camera cam;
        static string outDir, tag;
        static int W, H;
        static readonly Type T = typeof(EvoReplayDirector);
        static object Call(string m, params object[] a) => T.GetMethod(m, NP).Invoke(d, a);

        public static void Run()
        {
            // one still per editor frame (a batch -executeMethod never advances the frame otherwise, and instanced draws
            // pile up from one render to the next: ghosts of earlier stills)
            var stack = new Stack<IEnumerator>();
            stack.Push(Shots());
            void Tick()
            {
                int code;
                try
                {
                    while (stack.Count > 0)
                    {
                        var top = stack.Peek();
                        if (!top.MoveNext()) { stack.Pop(); continue; }
                        if (top.Current is IEnumerator sub) { stack.Push(sub); continue; }
                        return;                                  // a frame
                    }
                    code = 0;
                }
                catch (Exception e) { Debug.LogException(e); code = 1; }
                UnityEditor.EditorApplication.update -= Tick;
                EvoReplayDirector.shotScreen = null;
                if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code);
            }
            UnityEditor.EditorApplication.update += Tick;
        }

        static void Setup()
        {
            int seed = int.Parse(EvoReplaySetup.Arg("-evoSeed") ?? "5");
            tag = EvoReplaySetup.Arg("-evoTag") ?? "now";
            W = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1600"); H = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "900");
            outDir = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("../_claude_scratch/watershots");
            Directory.CreateDirectory(outDir);
            d = EvoReplaySetup.BuildScene();
            d.live = true; d.skipHomepage = true; d.liveSeed = seed;
            d.liveRunsFolder = Path.GetFullPath("../_claude_scratch/watershots_runs");
            d.overlapTicks = false;
            if (!d.Init()) throw new Exception("live start failed");
            run = (SimRun)T.GetField("liveRun", NP).GetValue(d);
            while (run.tick < 3000) run.Tick();
            Pull();
            d.world.UpdateWater(d.tick, true);
            cam = Camera.main;
            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.aspect = W / (float)H;
            d.showUI = false; d.playing = false;
            d.lighting.fullSun = true;
            d.SetTiltShift(false); d.lighting.depthOfField = false;
            EvoReplayDirector.shotScreen = new Vector2(W, H);
            if (d.world.cover != null) d.world.cover.buildBudgetMs = 1000f;   // stills: every stale tile in view built again before it
        }

        static Vector3 CellPos(int c)
        {
            var C = run.water.C;
            return EvoPlanet.ToUnity(new Vector3((float)C[c * 3], (float)C[c * 3 + 1], (float)C[c * 3 + 2]));
        }

        /// <summary>A cell of standing water by its shore (0 < wsd <= 2.5) passing a test, as far from `avoid` as asked.</summary>
        static int ShoreCell(Func<int, bool> ok)
        {
            var w = run.water; var wsd = run.k.wsd;
            for (int c = 7000; c < w.nc; c += 37)
                if (wsd[c] > 0f && wsd[c] <= 2.5f && ok(c)) return c;
            return -1;
        }

        static IEnumerator Shots()
        {
            Setup();
            var w = run.water;
            var lakeCells = new HashSet<int>();
            if (w.lakes.Count > 0) foreach (int c in w.lakes[0].cells) lakeCells.Add(c);
            float R = d.data.planet.R;

            // ---- still water as it is
            int lakeShore = ShoreCell(c => lakeCells.Contains(c));
            int coast = ShoreCell(c => w.ocean[c] && run.water.E[c] > -3);
            Debug.Log($"[WS] lake shore cell {lakeShore}, coast cell {coast}, lakes {w.lakes.Count}, rivers {w.rivers.Count}");
            if (lakeShore >= 0) { yield return Close("a_lake", CellPos(lakeShore), 55f, 32f); yield return Close("a_lake_wide", CellPos(lakeShore), 140f, 38f); }
            if (coast >= 0) yield return Close("b_coast", CellPos(coast), 55f, 30f);
            // right at the water's edge, low: where a surface hanging over the bank, a gap or a seam would show
            if (lakeShore >= 0) { yield return Edge("f_edge_lake", CellPos(lakeShore), 0f); yield return Edge("f_edge_lake2", CellPos(lakeShore), 140f); }
            if (coast >= 0) yield return Edge("f_edge_coast", CellPos(coast), 60f);
            // a river's mouth into still water
                foreach (var L in d.world.RiverLines ?? new List<ReplayData.RiverLine>())
                {
                    if (L.mouth < 0 || L.intoRiver) continue;
                    yield return Close("c_mouth", L.p[L.mouth], 60f, 35f);
                    yield return Edge("f_edge_mouth", L.p[L.mouth], 30f);
                    break;
                }
            var dams = d.data.DamsAtP(d.tick);
            if (dams != null && dams.Count > 0) yield return Close("d_pond", dams[0].p, 70f, 40f);

            // ---- the land reshaped beside the lake
            if (lakeShore < 0) { Debug.Log("[WS] no lake: no edits"); yield break; }
            var shore = CellPos(lakeShore);
            // which way is dry land: walk out from the shore cell to the driest neighbour direction
            EvoPlanet.Frame(shore, out var east, out var north, out var up);
            Vector3 outward = east; float best = float.MaxValue;
            var wsdA = run.k.wsd.ToArray();
            for (int k = 0; k < 16; k++)
            {
                float a = k * Mathf.PI / 8f;
                var dir = east * Mathf.Cos(a) + north * Mathf.Sin(a);
                var q = (shore + dir * 14f).normalized * R;
                float sd = d.data.WaterSdP(wsdA, q);
                if (sd < best) { best = sd; outward = dir; }
            }
            // 1: a hole dug 14 m back from the shore, joined to the lake by a channel
            var hole = (shore + outward * 16f).normalized * R;
            Dig(hole, 9f, 8f, 0.5f);
            for (int i = 0; i <= 8; i++) Dig((shore + outward * (2f * i)).normalized * R, 3.5f, 2.5f, 0.4f);
            yield return TimeWater("dig", hole, 55f, 50f);
            yield return Edge("f_edge_hole", hole, 200f);
            {   // what the cover sees across the hole (wet, drawn ground, surface, sim height)
                EvoPlanet.Frame(hole, out var he, out var hn, out _);
                int wetN = 0, n = 0; float tSum = 0f, sSum = 0f, eSum = 0f, gSum = 0f;
                for (int a = -3; a <= 3; a++)
                    for (int b = -3; b <= 3; b++)
                    {
                        var q = (hole + he * (a * 2.5f) + hn * (b * 2.5f)).normalized * R;
                        var sp = d.world.SpotAt(q); n++;
                        if (sp.wet) { wetN++; sSum += sp.surf; }
                        tSum += sp.terrain; eSum += d.data.ElevationAt(q); gSum += d.world.HeightP(q);
                    }
                Debug.Log($"[WS] hole spots: wet {wetN}/{n}, terrain {tSum / n:0.00}, elev {eSum / n:0.00}, grid {gSum / n:0.00}, surf {(wetN > 0 ? sSum / wetN : float.NaN):0.00}");
            }
            {   // on until the hole has joined the lake and the fields have caught up with it
                int t = 0;
                while (run.water.fills.Count > 0 && t < 3000) { run.Tick(); run.TerraFrame(); t++; }
                var st = typeof(SimRun).GetField("terraTask", NP); var ww = typeof(SimRun).GetField("terraWaterWanted", NP);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                d.world.TakeLiveWater(run.water); Call("TakeTerraChanges");
                while ((st.GetValue(run) != null || (bool)ww.GetValue(run) || d.world.WaterPending) && sw.Elapsed.TotalSeconds < 60)
                {
                    run.TerraFrame(); d.world.TakeLiveWater(run.water); Pull(); d.world.UpdateWater(d.tick, false); Call("TakeTerraChanges");
                    System.Threading.Thread.Sleep(2);
                }
                Pull(); d.world.UpdateWater(d.tick, false);
                Debug.Log($"[WS] hole joined after {t} more ticks (fills left {run.water.fills.Count}), fields after {sw.ElapsedMilliseconds} ms");
                yield return Edge("f_edge_hole_joined", hole, 200f);
                CoverAt(hole, 9f);
            }
            yield return Edge("f_edge_channel", (shore + outward * 6f).normalized * R, 110f);

            // 2: an island raised in the lake
            var inLake = (shore - outward * 22f).normalized * R;
            var si = EvoPlanet.ToSim(inLake);
            for (int k = 0; k < 20; k++) run.Sculpt(si.x, si.y, si.z, 10, 0.6, SimRun.TerraBrush.Raise);
            yield return TimeWater("island", inLake, 55f, 50f);
            yield return Edge("f_edge_island", inLake, 250f);
            {   // the strip between the island and the shore, cell by cell
                var lvExt = (float[])typeof(EvoWorld).GetField("lvExt", NP).GetValue(d.world);
                var sdA = (float[])typeof(EvoWorld).GetField("builtSd", NP).GetValue(d.world);
                var sb = new System.Text.StringBuilder();
                for (int k = 0; k <= 24; k += 2)
                {
                    var q = (inLake + outward * k).normalized * R;
                    int c = EvoPlanet.CellOf(EvoPlanet.ToSim(q), PlanetWater.NW);
                    sb.Append($"\n  {k,2} m: E {run.water.E[c]:0.00} stand {run.water.stand[c]:0.00} ext {lvExt[c]:0.00} sd {d.data.WaterSdP(sdA, q):0.0} wsd {run.k.wsd[c]:0.0} grid {d.world.HeightP(q):0.00}");
                }
                Debug.Log("[WS] island strip:" + sb);
                // every dry cell near water whose level dips under the ground (dry, floor under the water beside it)
                var lvNear = (bool[])typeof(EvoWorld).GetField("lvNear", NP).GetValue(d.world);
                var sb2 = new System.Text.StringBuilder(); int nDip = 0;
                var w2 = run.water;
                for (int c = 0; c < w2.nc; c++)
                {
                    if (!lvNear[c] || !float.IsNaN(w2.stand[c])) continue;
                    var cp = CellPos(c);
                    if ((cp - inLake).magnitude > 30f) continue;
                    if (lvExt[c] >= (float)w2.E[c] - 0.01f) continue;      // flat (at or under its ground? no: dipped = ext < E - small)
                    if (lvExt[c] > (float)w2.E[c] - 0.59f) continue;
                    nDip++;
                    if (nDip <= 25) sb2.Append($"\n  cell {c}: {Vector3.Dot(cp - inLake, outward):0.0} out, {Vector3.Dot(cp - inLake, Vector3.Cross(outward, inLake.normalized)):0.0} side, E {w2.E[c]:0.00} ext {lvExt[c]:0.00} island {w2.island[c]} fill {w2.InFill(c)}");
                }
                Debug.Log($"[WS] island dipped cells within 30 m: {nDip}" + sb2);
            }
            Debug.Log("[WS] DONE");
        }

        /// <summary>Log the ground cover's instances within r of p: kind, how many, how high over the ground and the water.</summary>
        static void CoverAt(Vector3 p, float r)
        {
            var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
            float R = d.data.planet.R;
            var cov = d.world.cover; if (cov == null) { Debug.Log("[WS] cover: none"); return; }
            var tiles = (System.Collections.IDictionary)typeof(EvoGroundCover).GetField("tiles", BF).GetValue(cov);
            var pType = typeof(EvoGroundCover).GetNestedType("P", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            var count = new Dictionary<string, int>(); var over = new Dictionary<string, int>();
            foreach (System.Collections.DictionaryEntry e in tiles)
            {
                var mats = (List<Matrix4x4>[])e.Value.GetType().GetField("mats", BF).GetValue(e.Value);
                for (int slot = 0; slot < mats.Length; slot++)
                {
                    if (mats[slot] == null) continue;
                    string kn = System.Enum.GetName(pType, slot / 2) ?? (slot / 2).ToString();
                    foreach (var m in mats[slot])
                    {
                        Vector3 pos = m.GetColumn(3);
                        if ((pos.normalized * R - p).magnitude > r) continue;
                        var sp = d.world.SpotAt(pos.normalized * R);
                        count[kn] = (count.TryGetValue(kn, out int c) ? c : 0) + 1;
                        float h = pos.magnitude - R;
                        if (!float.IsNaN(d.world.StandAt(pos)) && h > d.world.StandAt(pos) - 0.3f) over[kn] = (over.TryGetValue(kn, out int o) ? o : 0) + 1;
                    }
                }
            }
            var sb = new System.Text.StringBuilder();
            foreach (var kv in count) sb.Append($" {kv.Key}:{kv.Value}(near surface in water {(over.TryGetValue(kv.Key, out int o) ? o : 0)})");
            Debug.Log($"[WS] cover within {r} m:{sb}");
        }

        static void Dig(Vector3 pU, float r, float depth, float step)
        {
            var s = EvoPlanet.ToSim(pU);
            for (float a = 0; a < depth; a += step) run.Sculpt(s.x, s.y, s.z, r, step, SimRun.TerraBrush.Lower);
        }

        /// <summary>After an edit: the view at once (the ground follows the edit, the water hasn't yet), then frames
        /// until the water has caught up (logged in ms), then a while on (anything still filling).</summary>
        static IEnumerator TimeWater(string name, Vector3 p, float dist, float pitch)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // one frame of the live loop: the sim's standing water, then the viewer's surface and ground
            run.TerraFrame(); d.world.TakeLiveWater(run.water); Call("TakeTerraChanges");
            Debug.Log($"[WS] {name}: surface followed in {sw.ElapsedMilliseconds} ms (patch {d.world.lvLastCells} cells, {d.world.lvLastMs:0.0} ms); filling {run.water.fills.Count}");
            yield return Close($"e_{name}_0now", p, dist, pitch, 2);
            // the rest: the sim's fields for the creatures (worker) and the ground's rebuild (colours, rivers)
            var st = typeof(SimRun).GetField("terraTask", NP); var ww = typeof(SimRun).GetField("terraWaterWanted", NP);
            int frames = 0;
            while ((st.GetValue(run) != null || (bool)ww.GetValue(run) || d.world.WaterPending) && sw.Elapsed.TotalSeconds < 60)
            {
                run.TerraFrame(); d.world.TakeLiveWater(run.water); Pull(); d.world.UpdateWater(d.tick, false); Call("TakeTerraChanges");
                System.Threading.Thread.Sleep(2); frames++;
            }
            Pull(); d.world.UpdateWater(d.tick, false);
            Debug.Log($"[WS] {name}: fields and ground caught up after {sw.ElapsedMilliseconds} ms ({frames} polls)");
            yield return Close($"e_{name}_1settled", p, dist, pitch, 10);
            for (int k = 0; k < 4; k++)
            {
                for (int i = 0; i < 150; i++) { run.Tick(); run.TerraFrame(); }
                d.world.TakeLiveWater(run.water);
                Pull(); d.world.UpdateWater(d.tick, true); Call("TakeTerraChanges");
                string fl = "";
                var lvSize = (float[])typeof(EvoWorld).GetField("lvSize", NP).GetValue(d.world);
                var lvStill = (float[])typeof(EvoWorld).GetField("lvStill", NP).GetValue(d.world);
                foreach (var f in run.water.fills)
                {
                    float smax = 0f, dmax = -99f; int wetN = 0;
                    foreach (int c in f.cells) if (!float.IsNaN(run.water.stand[c])) { wetN++; smax = Mathf.Max(smax, lvSize[c]); dmax = Mathf.Max(dmax, lvStill[c]); }
                    fl += $" [{f.level:0.00}->{f.target:0.00} x{f.contact} wet {wetN}/{f.cells.Length} size {smax:0.0} shore {dmax:0.0}]";
                }
                Debug.Log($"[WS] {name} +{(k + 1) * 150} ticks: fills{fl}");
                yield return Close($"e_{name}_2later{k}", p, dist, pitch, 6);
            }
        }

        /// <summary>Close to the ground at the water's edge, looking along it (yaw: which way round).</summary>
        static IEnumerator Edge(string name, Vector3 p, float yaw)
        {
            d.world.TakeLiveWater(run.water); d.world.FlushCoverNow();
            d.SetCloudFade(0.15f);
            d.rig.followId = -1; d.rig.cinematic = false;
            d.rig.LookAt(p, 16f); d.rig.pitch = 22f; d.rig.yaw = yaw;
            for (int i = 0; i < 40; i++) d.Step(1f / 60f, 0f, true, true);
            Render(name);
            yield return null;                       // a frame of its own: instanced draws pile up within one
        }

        static void Pull()
        {
            d.data.PullLive(run);
            d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);
        }

        static IEnumerator Close(string name, Vector3 p, float dist, float pitch, int steps = 40)
        {
            d.world.TakeLiveWater(run.water); d.world.FlushCoverNow();
            d.SetCloudFade(0.15f);
            d.rig.followId = -1; d.rig.cinematic = false;
            d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = 20f;
            for (int i = 0; i < steps; i++) d.Step(1f / 60f, 0f, true, true);
            Render(name);
            yield return null;                       // a frame of its own: instanced draws pile up within one
        }

        static void Render(string name)
        {
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(outDir, $"{tag}_{name}.png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"[WS] shot {name}");
        }
    }
}
