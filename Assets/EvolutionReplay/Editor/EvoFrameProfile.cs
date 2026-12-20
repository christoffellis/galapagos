// Where a drawn live frame's time goes, at several population sizes. Batch, WITH graphics (no -nographics):
// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoFrameProfile.Run
//   [-evoSeed 5] [-profWarm 6000] [-profPops 0,2500,4000] [-profSpeeds 2,6] [-profFrames 200] [-evoW 1920] [-evoH 1080]
// Each engine frame does what the director's Update does while watching live (overlapTicks off, so the sim's whole cost is
// on the frame): LiveStep (sim ticks within liveBudgetMs, the live merge), the playhead moved at the chosen speed, Step
// (timed by section, EvoFrameProf), then the camera rendered and the GPU waited for. Populations above the natural one
// are made by cloning living animals beside themselves (EvoProfScale.TopUp), topped up as they die. Measurement only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using EvolutionReplay.Sim;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using Debug = UnityEngine.Debug;

namespace EvolutionReplay.Editor
{
    public static class EvoFrameProfile
    {
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        public static void Run()
        {
            int code = 0;
            try
            {
                int seed = int.Parse(EvoReplaySetup.Arg("-evoSeed") ?? "5");
                int warm = int.Parse(EvoReplaySetup.Arg("-profWarm") ?? "6000");
                int frames = int.Parse(EvoReplaySetup.Arg("-profFrames") ?? "200");
                int w = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1920"), h = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "1080");
                var pops = (EvoReplaySetup.Arg("-profPops") ?? "0,2500,4000").Split(',').Select(int.Parse).ToArray();
                var speeds = (EvoReplaySetup.Arg("-profSpeeds") ?? "2,6").Split(',').Select(int.Parse).ToArray();
                bool markers = EvoReplaySetup.Arg("-profMarkers") == "1";      // Unity's own profiler markers (render), main thread
                bool noSimProf = EvoReplaySetup.Arg("-profSimPhases") == "0";
                // A/B of the tight instanced-draw bounds (EvoCull.InstanceBounds), e.g. -profTight 1,0,1 (ABA shows drift)
                var tights = (EvoReplaySetup.Arg("-profTight") ?? "1").Split(',').Select(x => x == "1").ToArray();
                var sizeds = (EvoReplaySetup.Arg("-profSized") ?? "1").Split(',').Select(x => x == "1").ToArray();
                // interleaved A/B: the named switch flips every other frame, so both halves share the world and the machine's
                // load (back-to-back runs here differ by more than the effects measured). e.g. -profAlt noltree,huge,arrays
                var alts = (EvoReplaySetup.Arg("-profAlt") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (alts.Length == 0) alts = new[] { "" };
                // switches that reallocate targets (MSAA, shadow layout) flip in blocks: -profAltEvery 8 -profAltSkip 2
                int altEvery = Math.Max(1, int.Parse(EvoReplaySetup.Arg("-profAltEvery") ?? "1"));
                int altSkip = int.Parse(EvoReplaySetup.Arg("-profAltSkip") ?? "0");
                int Arm(int fr) => (fr / altEvery) & 1;
                bool Skipped(int fr) => fr % altEvery < altSkip;
                EvoReplayDirector dir = null;
                var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                int msaa0 = 4, casc0 = 4, res0 = 2048; float dist0 = 200f, split20 = 0.25f;
                var aa0 = AntialiasingMode.None; var soft0 = SoftShadowQuality.UsePipelineSettings;
                UniversalAdditionalCameraData CamData() => Camera.main != null ? Camera.main.GetUniversalAdditionalCameraData() : null;
                UniversalAdditionalLightData SunData() => dir?.lighting?.sun != null ? dir.lighting.sun.GetUniversalAdditionalLightData() : null;
                void CaptureRender(EvoReplayDirector dd)
                {
                    dir = dd;
                    if (urp != null) { res0 = urp.mainLightShadowmapResolution; msaa0 = urp.msaaSampleCount; casc0 = urp.shadowCascadeCount; dist0 = urp.shadowDistance; split20 = urp.cascade2Split; }
                    aa0 = CamData()?.antialiasing ?? AntialiasingMode.None;
                    soft0 = SunData()?.softShadowQuality ?? SoftShadowQuality.UsePipelineSettings;
                    Debug.Log($"[EvoFrame] render settings: msaa {msaa0} cascades {casc0} res {res0} dist {dist0} split2 {split20} cameraAA {aa0} sunSoft {soft0}");
                }
                void SetAlt(string a, bool v)
                {
                    if (a == "fulltilt") EvoTiltShift.halfRes = !v;
                    if (a == "smaa" && CamData() != null) CamData().antialiasing = v ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : aa0;
                    if (a == "nosmaa" && CamData() != null) CamData().antialiasing = v ? AntialiasingMode.None : aa0;
                    if (a == "msaa2" && urp != null) urp.msaaSampleCount = v ? 2 : msaa0;
                    if (a == "casc2" && urp != null) { urp.shadowCascadeCount = v ? 2 : casc0; urp.cascade2Split = v ? 0.3f : split20; }
                    if (a == "dist150" && urp != null) urp.shadowDistance = v ? 150f : dist0;
                    if (a == "oldfx")
                    {   // the look before 2026-12-14: full-size tilt-shift, SMAA, 4 cascades on 2048 to 200 m, high soft shadows
                        EvoTiltShift.halfRes = !v;
                        if (CamData() != null) CamData().antialiasing = v ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : aa0;
                        if (urp != null)
                        {
                            urp.shadowCascadeCount = v ? 4 : casc0; urp.shadowDistance = v ? 200f : dist0;
                            urp.mainLightShadowmapResolution = v ? 2048 : res0;
                            urp.cascade4Split = new Vector3(0.123f, 0.2926f, 0.536f);
                        }
                        if (SunData() != null) SunData().softShadowQuality = v ? SoftShadowQuality.High : soft0;
                    }
                    EvoWeatherFx.skipDraw = a == "noweather" && v;
                    if (a == "softmed" && SunData() != null) SunData().softShadowQuality = v ? SoftShadowQuality.Medium : soft0;
                    EvoPlants.skipLTrees = a == "noltree" && v; EvoPlants.skipPlants = a == "noplants" && v;
                    EvoGroundCover.skipDraw = a == "nocover" && v; EvoCreatures.skipSubmit = a == "nocreatures" && v;
                    if (a == "huge") EvoCull.tightBounds = !v;
                    if (a == "arrays") EvoCreatures.sizedArrays = !v;
                    if (a == "nopool") EvoMeshPool.enabled = !v;
                    if (a == "old") { EvoMeshPool.enabled = !v; EvoCull.tightBounds = !v; EvoCreatures.sizedArrays = !v; }   // every render change at once
                }

                EvoWeatherFx.force = EvoReplaySetup.Arg("-profRain") == "1";     // rain everywhere (to price the weather)
                var d = EvoReplaySetup.BuildScene();
                d.live = true; d.skipHomepage = true; d.liveSeed = seed;
                d.liveRunsFolder = EvoReplaySetup.Arg("-evoRuns") ?? System.IO.Path.GetFullPath("../_claude_scratch/frameprof_runs");
                d.overlapTicks = false;
                EvoWorld.checkPartialBake = EvoReplaySetup.Arg("-profCheckBake") == "1";
                var swInit = Stopwatch.StartNew();
                if (!d.Init()) throw new Exception("live start failed");
                Debug.Log($"[EvoFrame] init {swInit.Elapsed.TotalSeconds:0.0}s");

                var T = typeof(EvoReplayDirector);
                var run = (SimRun)T.GetField("liveRun", NP).GetValue(d);
                var liveStep = T.GetMethod("LiveStep", NP);
                var speedTab = (float[])T.GetField("Speeds", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                var world = d.world;
                var builtFrameF = typeof(EvoWorld).GetField("builtFrame");
                var pendingF = typeof(EvoWorld).GetField("pending", NP);

                // warm up: past the founding, as the no-graphics mode would
                var sw = Stopwatch.StartNew();
                while (!run.Done && run.tick < warm) run.Tick();
                d.data.PullLive(run);
                Debug.Log($"[EvoFrame] warm to {run.tick} in {sw.Elapsed.TotalSeconds:0.0}s, alive {CountAlive(run)}, water moves {d.data.WaterMoves} every {d.data.waterEvery}");

                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt; cam.aspect = w / (float)h;
                var px = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                d.showUI = false; d.playing = true;
                d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);
                var copiers = EvoProfScale.Copiers(run.k);
                var rng = new System.Random(1);
                var report = new StringBuilder("\n[EvoFrame] ===== summary =====\n");

                IEnumerator<bool> All()
                {
                    foreach (int pop in pops)
                    foreach (int sIdx in speeds)
                    foreach (bool simProf in noSimProf ? new[] { false } : new[] { false, true })
                    foreach (bool tight in tights)
                    foreach (bool sized in sizeds)
                    foreach (string alt in alts)
                    {
                        EvoCull.tightBounds = tight; EvoCreatures.sizedArrays = sized;
                        d.speedIndex = sIdx;
                        if (pop > 0) EvoProfScale.TopUp(run, copiers, pop, rng);
                        for (int i = 0; i < 3; i++) run.Tick();
                        d.data.PullLive(run);
                        d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);
                        // look at the thickest crowd (the creature loop walks every animal anyway; this makes the draw honest)
                        d.Step(1f / 60f, 0f, false, false);
                        d.rig.followId = Crowded(d); d.rig.cinematic = false; d.rig.distance = 30f; d.rig.pitch = 30f;
                        for (int f = 0; f < 30; f++) { Frame(1f / 60f, out _); yield return true; }        // settle (bodies built, camera there)

                        // the switch must not change the picture: the same moment drawn off, on, off (time-driven sway moves a
                        // little between any two renders: off vs off is that floor)
                        string shotDir = EvoReplaySetup.Arg("-profShot");
                        if (alt != "" && shotDir != null)
                        {
                            System.IO.Directory.CreateDirectory(shotDir);
                            Color32[] Shot(bool v, string nm)
                            {
                                SetAlt(alt, v);
                                for (int k = 0; k < 2; k++) d.Step(0f, 0f, true, true);
                                var req = new RenderPipeline.StandardRequest { destination = rt };
                                if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
                                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                                var prev = RenderTexture.active; RenderTexture.active = rt;
                                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false); tex.Apply();
                                RenderTexture.active = prev;
                                System.IO.File.WriteAllBytes(System.IO.Path.Combine(shotDir, $"{alt}_{nm}.png"), tex.EncodeToPNG());
                                var c = tex.GetPixels32(); UnityEngine.Object.DestroyImmediate(tex);
                                return c;
                            }
                            string Diff(Color32[] a, Color32[] b)
                            {
                                long sum = 0; int big = 0;
                                for (int q = 0; q < a.Length; q++)
                                {
                                    int dd = Math.Abs(a[q].r - b[q].r) + Math.Abs(a[q].g - b[q].g) + Math.Abs(a[q].b - b[q].b);
                                    sum += dd; if (dd > 24) big++;
                                }
                                return $"mean |d| {sum / (3.0 * a.Length):0.000}, pixels off by >8/ch {big} ({100.0 * big / a.Length:0.000}%)";
                            }
                            SetAlt(alt, false);
                            for (int k = 0; k < 60; k++) d.Step(0f, 0f, true, true);   // the view built out (8 trees a frame), so shots differ only by the switch
                            var o1 = Shot(false, "off1"); var on = Shot(true, "on"); var o2 = Shot(false, "off2");
                            Debug.Log($"[EvoFrame] picture check {alt}: off vs off {Diff(o1, o2)} | off vs on {Diff(o1, on)} | on vs off2 {Diff(on, o2)}");
                            SetAlt(alt, false);
                        }

                        EvoFrameProf.Reset(); SimProf.Reset();
                        EvoPlants.statGrow = EvoPlants.statBody = EvoPlants.statFruit = EvoPlants.statWithout = EvoPlants.statEvict = 0;
                        EvoFrameProf.on = true; SimProf.on = simProf;
                        long simT = 0, settleT = 0, renderT = 0, gpuT = 0, frameT = 0; double worstFrame = 0, worstSim = 0;
                        long tick0 = run.tick; float play0 = d.tick; long drawnSum = 0, aliveSum = 0;
                        int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
                        float dt = 1f / 60f;
                        var recs = new List<(string name, ProfilerRecorder r, bool counter)>(); var recSum = new List<double>();
                        if (markers && !simProf)
                        {
                            var hs = new List<ProfilerRecorderHandle>(); ProfilerRecorderHandle.GetAvailable(hs);
                            foreach (var hd in hs)
                            {
                                var desc = ProfilerRecorderHandle.GetDescription(hd);
                                bool counter = desc.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds;
                                if (desc.Category != ProfilerCategory.Render && !(counter && (desc.Name.EndsWith("Count") || desc.Name.Contains("Batch")))) continue;
                                if (counter && desc.Category != ProfilerCategory.Render) continue;
                                var r = counter ? ProfilerRecorder.StartNew(desc.Category, desc.Name)
                                                : ProfilerRecorder.StartNew(desc.Category, desc.Name, 1, ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.SumAllSamplesInFrame);
                                recs.Add((desc.Name, r, counter)); recSum.Add(0);
                            }
                        }
                        // per frame: [0] total [1] sim [2] step [3] render [4] gpu, then each EvoFrameProf section (ms)
                        var per = new double[frames, 5 + EvoFrameProf.N]; var prevT = new long[EvoFrameProf.N];
                        var gpuMs = new List<double>(); var ftm = new FrameTiming[1];
                        var gpuAlt = new[] { new List<double>(), new List<double>() };
                        var recAlt = new[] { new double[recs.Count], new double[recs.Count] };
                        for (int f = 0; f < frames; f++)
                        {
                            if (pop > 0 && f % 25 == 0) EvoProfScale.TopUp(run, copiers, pop, rng);
                            if (f > 0) for (int q = 0; q < recs.Count; q++) { recSum[q] += recs[q].r.LastValue; recAlt[Arm(f - 1)][q] += recs[q].r.LastValue; }   // the last (whole) frame
                            SetAlt(alt, Arm(f) == 1);
                            var r = Frame(dt, out var parts);
                            FrameTimingManager.CaptureFrameTimings();         // the GPU's own time for a frame (0 if unsupported)
                            if (FrameTimingManager.GetLatestTimings(1, ftm) > 0 && ftm[0].gpuFrameTime > 0) { gpuMs.Add(ftm[0].gpuFrameTime); if (!Skipped(f)) gpuAlt[Arm(f)].Add(ftm[0].gpuFrameTime); }
                            per[f, 0] = Ms(parts.total); per[f, 1] = Ms(parts.sim); per[f, 2] = Ms(parts.step); per[f, 3] = Ms(parts.render); per[f, 4] = Ms(parts.gpu);
                            for (int s = 0; s < EvoFrameProf.N; s++) { per[f, 5 + s] = Ms(EvoFrameProf.t[s] - prevT[s]); prevT[s] = EvoFrameProf.t[s]; }
                            simT += parts.sim; renderT += parts.render; gpuT += parts.gpu; frameT += parts.total; settleT += parts.step;
                            worstFrame = Math.Max(worstFrame, Ms(parts.total)); worstSim = Math.Max(worstSim, Ms(parts.sim));
                            drawnSum += d.animals.Count; aliveSum += CountAlive(run);
                            dt = Mathf.Min(0.3333f, (float)(Ms(parts.total) / 1000.0));        // like Time.deltaTime (max 1/3 s)
                            yield return true;
                        }
                        EvoFrameProf.on = false; SimProf.on = false;
                        SetAlt(alt, false);
                        double fm = Ms(frameT) / frames, wall = Ms(frameT) / 1000.0;
                        var sb = new StringBuilder();
                        sb.Append($"[EvoFrame] pop {aliveSum / frames} (drawn {drawnSum / frames}) speed {speedTab[sIdx]} t/s{(tight ? "" : " [huge bounds]")}{(sized ? "" : " [1023 arrays]")}{(alt != "" ? $" [ALT {alt} on odd frames]" : "")}{(simProf ? " [SimProf on: sim slower]" : "")}: ");
                        sb.Append($"frame {fm:0.0} ms ({1000.0 / fm:0} fps, worst {worstFrame:0}), sim got {(run.tick - tick0) / wall:0} t/s, playhead {(d.tick - play0) / wall:0} t/s, ");
                        sb.Append($"GC gen0 {GC.CollectionCount(0) - gc0} gen2 {GC.CollectionCount(2) - gc2}\n");
                        sb.Append($"    sim(LiveStep) {Ms(simT) / frames:0.00} (worst {worstSim:0})  step {Ms(settleT) / frames:0.00}  render-submit {Ms(renderT) / frames:0.00}  gpu-wait {Ms(gpuT) / frames:0.00}   ms/frame\n    step: ");
                        for (int s = 0; s < EvoFrameProf.N; s++)
                        {
                            if (s == EvoFrameProf.C_SETUP) sb.Append("\n    creatures: ");
                            if (s == EvoFrameProf.H_CANOPY) sb.Append("\n    home/plants/liveStep parts: ");
                            double ms = EvoFrameProf.Ms(s) / frames;
                            if (ms >= 0.02 || EvoFrameProf.worst[s] >= 2) sb.Append($"{EvoFrameProf.names[s].Trim()} {ms:0.00}{(EvoFrameProf.worst[s] >= 4 * ms + 1 ? $" (worst {EvoFrameProf.worst[s]:0})" : "")}  ");
                        }
                        double Med(int c) { var v = new double[frames]; for (int q = 0; q < frames; q++) v[q] = per[q, c]; Array.Sort(v); return v[frames / 2]; }
                        double P95(int c) { var v = new double[frames]; for (int q = 0; q < frames; q++) v[q] = per[q, c]; Array.Sort(v); return v[frames * 95 / 100]; }
                        int spikes = 0; double spikeMs = 0; double medF = Med(0);
                        for (int q = 0; q < frames; q++) if (per[q, 0] > 3 * medF + 20) { spikes++; spikeMs += per[q, 0] - medF; }
                        sb.Append($"\n    MEDIAN frame {medF:0.0} ms ({1000.0 / medF:0} fps), p95 {P95(0):0.0}; {spikes} spikes (>3x median) cost {spikeMs:0} ms in all");
                        if (gpuMs.Count > 0) { gpuMs.Sort(); sb.Append($"\n    GPU frame time (FrameTimingManager): median {gpuMs[gpuMs.Count / 2]:0.0} ms, p95 {gpuMs[gpuMs.Count * 95 / 100]:0.0} (n {gpuMs.Count})"); }
                        else sb.Append("\n    GPU frame time: not reported");
                        if (alt != "")
                        {
                            double MedP(int c, int par) { var v = new List<double>(); for (int q = 0; q < frames; q++) if (Arm(q) == par && !Skipped(q)) v.Add(per[q, c]); v.Sort(); return v[v.Count / 2]; }
                            double MedL(List<double> l) { if (l.Count == 0) return double.NaN; l.Sort(); return l[l.Count / 2]; }
                            for (int par = 0; par < 2; par++)
                            {
                                sb.Append($"\n    ALT {alt}={(par == 1 ? "ON " : "off")}: frame {MedP(0, par):0.00} sim {MedP(1, par):0.00} step {MedP(2, par):0.00} render-submit {MedP(3, par):0.00} gpu-wait {MedP(4, par):0.00} gpuFrame {MedL(gpuAlt[par]):0.00} |");
                                foreach (var nm in new[] { "Inl_UniversalRenderTotal", "BatchRenderer.Flush", "Shadows.ExecuteDrawShadows", "DrawOpaqueObjects", "DrawDepthNormalPrepass" })
                                {
                                    int q = recs.FindIndex(x => x.name == nm);
                                    if (q >= 0) sb.Append($" {nm} {recAlt[par][q] / 1e6 / (frames / 2):0.00}");
                                }
                            }
                        }
                        sb.Append($"\n    median: sim {Med(1):0.00}  step {Med(2):0.00}  render-submit {Med(3):0.00}  gpu-wait {Med(4):0.00} |");
                        for (int s = 0; s < EvoFrameProf.N; s++) { double m = Med(5 + s); if (m >= 0.05) sb.Append($" {EvoFrameProf.names[s].Trim()} {m:0.00}"); }
                        sb.Append("\n    alloc KB/frame:");
                        for (int s = 0; s < EvoFrameProf.N; s++) { double kb = EvoFrameProf.alloc[s] / 1024.0 / frames; if (kb >= 1) sb.Append($" {EvoFrameProf.names[s].Trim()} {kb:0}"); }
                        sb.Append($"\n    pad relevels {EvoFrameProf.calls[EvoFrameProf.PAD_LEVEL]} in {frames} frames: level {EvoFrameProf.Ms(EvoFrameProf.PAD_LEVEL):0} ms, bake {EvoFrameProf.Ms(EvoFrameProf.PAD_BAKE):0} ms in all");
                        sb.Append($"\n    L-trees over {frames} frames: grown {EvoPlants.statGrow} bodies {EvoPlants.statBody} fruit {EvoPlants.statFruit} eatenCopies {EvoPlants.statWithout} evicted {EvoPlants.statEvict}, live {d.world.plants.LTreeCount}");
                        sb.Append($"\n    ground normal bakes: partial {EvoWorld.bakePartial} full {EvoWorld.bakeFull}, partial-vs-full texel mismatches {EvoWorld.bakeMismatch}");
                        sb.Append($"\n    render stats (last frame): drawCalls {UnityStats.drawCalls} setPass {UnityStats.setPassCalls} tris {UnityStats.triangles / 1000}k shadowCasters {UnityStats.shadowCasters}");
                        sb.Append("\n    instanced draws per frame (calls/instances):");
                        for (int q = 0; q < EvoFrameProf.DN; q++) if (EvoFrameProf.drawCalls[q] > 0) sb.Append($" {EvoFrameProf.drawNames[q]} {EvoFrameProf.drawCalls[q] / (double)frames:0}/{EvoFrameProf.drawInst[q] / (double)frames:0}");
                        if (recs.Count > 0)
                        {
                            sb.Append($"\n    Unity markers (main thread, ms/frame, inclusive; of {recs.Count} recorded):");
                            foreach (var q in Enumerable.Range(0, recs.Count).Where(q => !recs[q].counter).OrderByDescending(q => recSum[q]).Take(45))
                                sb.Append($"\n      {recSum[q] / 1e6 / (frames - 1),7:0.00}  {recs[q].name}");
                            sb.Append("\n    render counters (per frame):");
                            foreach (var q in Enumerable.Range(0, recs.Count).Where(q => recs[q].counter && recSum[q] > 0).OrderBy(q => recs[q].name))
                                sb.Append($" {recs[q].name} {recSum[q] / (frames - 1):0};");
                            foreach (var rc in recs) rc.r.Dispose();
                        }
                        if (simProf) sb.Append("\n    sim phases: ").Append(SimProf.Report(Ms(simT)));
                        Debug.Log(sb.ToString());
                        report.AppendLine(sb.ToString());

                        if (!simProf && d.data.WaterMoves)
                        {   // a water/ground swap (every waterEvery ticks): built on a worker, then put on the meshes on the main thread
                            double build = 0, apply = 0, worstApply = 0; const int swaps = 3;
                            EvoFrameProf.Reset(); EvoFrameProf.on = true;
                            for (int q = 0; q < swaps; q++)
                            {
                                builtFrameF.SetValue(world, -1);
                                world.UpdateWater(d.tick);                       // starts the build task
                                var task = (System.Threading.Tasks.Task)pendingF.GetValue(world);
                                var t0 = Stopwatch.GetTimestamp(); task?.Wait(); build += Ms(Stopwatch.GetTimestamp() - t0);
                                t0 = Stopwatch.GetTimestamp(); world.UpdateWater(d.tick);   // the swap
                                double a = Ms(Stopwatch.GetTimestamp() - t0); apply += a; worstApply = Math.Max(worstApply, a);
                                yield return true;
                            }
                            EvoFrameProf.on = false;
                            string ws = $"[EvoFrame]     water swap: worker build {build / swaps:0} ms, main-thread apply {apply / swaps:0} ms (worst {worstApply:0}) =";
                            for (int s = EvoFrameProf.W_SHORE; s <= EvoFrameProf.W_RMESH; s++) ws += $" {EvoFrameProf.names[s].Trim()} {EvoFrameProf.Ms(s) / swaps:0}";
                            Debug.Log(ws); report.AppendLine(ws);
                        }
                    }
                }

                (long sim, long step, long render, long gpu, long total) last = default;
                bool Frame(float dt, out (long sim, long step, long render, long gpu, long total) parts)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    liveStep.Invoke(d, null);
                    long t1 = Stopwatch.GetTimestamp();
                    // the playhead, as Update moves it while watching
                    float before = d.tick;
                    d.tick += speedTab[d.speedIndex] * dt;
                    if (d.tick >= d.data.LastTick - d.data.every) d.tick = d.data.LastTick - d.data.every;
                    d.tick = Mathf.Max(d.tick, d.data.EarliestTick);
                    d.Step(dt, d.tick - before, true, true);
                    long t2 = Stopwatch.GetTimestamp();
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    long t3 = Stopwatch.GetTimestamp();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);                  // waits for the GPU to finish the frame
                    RenderTexture.active = prev;
                    long t4 = Stopwatch.GetTimestamp();
                    parts = (t1 - t0, t2 - t1, t3 - t2, t4 - t3, t4 - t0);
                    last = parts;
                    return true;
                }

                CaptureRender(d);
                Debug.Log($"[EvoFrame] pooled mesh builds: {d.world.plants.CheckPooledBuilds()} differ when built in another order");
                var all = All();
                void Tick()
                {
                    try { if (all.MoveNext()) return; Debug.Log(report.ToString()); Debug.Log("[EvoFrame] done; " + d.creatures.BuildStats); }
                    catch (Exception e) { Debug.LogError($"[EvoFrame] failed: {e}"); code = 1; }
                    EditorApplication.update -= Tick;
                    EditorApplication.Exit(code);
                }
                EditorApplication.update += Tick;
                return;
            }
            catch (Exception e) { Debug.LogError($"[EvoFrame] failed: {e}"); code = 1; }
            EditorApplication.Exit(code);
        }

        static int CountAlive(SimRun run)
        {
            int n = 0;
            for (int i = 0; i < SimKernel.MAXN; i++) if (run.k.alive[i]) n++;
            return n;
        }

        /// <summary>The id of the animal with the most others within 12 m (a sample of 400, for speed).</summary>
        static int Crowded(EvoReplayDirector d)
        {
            var a = d.animals; int best = -1, bestN = -1;
            if (a.Count == 0) return -1;
            var pos = new Vector3[a.Count];
            for (int i = 0; i < a.Count; i++) pos[i] = d.creatures.WorldPos(a[i], d.rig.target);
            int step = Mathf.Max(1, a.Count / 400);
            for (int i = 0; i < a.Count; i += step)
            {
                int n = 0;
                for (int j = 0; j < a.Count; j++) if ((pos[j] - pos[i]).sqrMagnitude < 144f) n++;
                if (n > bestN) { bestN = n; best = a[i].id; }
            }
            return best;
        }
    }
}
