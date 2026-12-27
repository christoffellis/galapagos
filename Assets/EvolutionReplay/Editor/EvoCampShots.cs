// Stills of the camp (EvoPossession.Build, EvoNests.Camp: TRIBAL.md section 10). Batch, WITH graphics:
// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoCampShots.Run [-evoSeed 5] [-evoOut dir] [-evoW 1600 -evoH 900]
// Takes over an animal, lays out the tribe kit's camp round its home (EvoPossession.TestTribeKit, F10 in play), a weir in
// the nearest water, carcasses by the rack and food in the larder, then checks the sim's side (the rack's meat store,
// the weir's trap, the pen's catch, tended fruit) and shoots the camp from a few sides.
// -evoReview 1: only the looks (Review, for judging the models): a home in the temperate belt in mid-morning light with the
// trees over the camp felled and the stores full, a portrait of every building from its home side; no sim checks.
using System;
using System.IO;
using System.Reflection;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    public static class EvoCampShots
    {
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        static EvoReplayDirector d;
        static SimRun run;
        static RenderTexture rt;
        static Camera cam;
        static string outDir;
        static int W, H;
        static readonly Type T = typeof(EvoReplayDirector);
        static object Get(string f) => T.GetField(f, NP).GetValue(d);
        static void Set(string f, object v) => T.GetField(f, NP).SetValue(d, v);

        public static void Run()
        {
            int code = 0;
            try { Shots(); }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            if (code == 0 && queue.Count > 0) { UnityEditor.EditorApplication.update += NextStill; return; }
            EvoReplayDirector.shotScreen = null;
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code);
        }

        // the review's stills, one an editor update: within one update the frame never advances, and what one still draws
        // would show in the next as a ghost
        static readonly System.Collections.Generic.Queue<Action> queue = new System.Collections.Generic.Queue<Action>();
        static void NextStill()
        {
            int code = 0;
            try { if (queue.Count > 0) { queue.Dequeue()(); if (queue.Count > 0) return; } Debug.Log("[CS] DONE"); }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            UnityEditor.EditorApplication.update -= NextStill;
            EvoReplayDirector.shotScreen = null;
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code);
        }

        static void Shots()
        {
            int seed = int.Parse(EvoReplaySetup.Arg("-evoSeed") ?? "5");
            W = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1600"); H = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "900");
            outDir = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("../_claude_scratch/campshots");
            Directory.CreateDirectory(outDir);
            d = EvoReplaySetup.BuildScene();
            d.live = true; d.skipHomepage = true; d.liveSeed = seed;
            d.liveRunsFolder = Path.GetFullPath("../_claude_scratch/campshots_runs");
            d.overlapTicks = false;
            if (!d.Init()) throw new Exception("live start failed");
            run = (SimRun)Get("liveRun");
            bool review = EvoReplaySetup.Arg("-evoReview") == "1";
            while (run.tick < (review ? 330 : 1500)) run.Tick();
            var possess = (EvoPossession)Get("possess");
            ref var k = ref run.k;

            // take over a grown animal on dry land
            int best = -1; double be = -1;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || k.age[i] < 300) continue;
                int wc = SimPlanet.CellOf(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], PlanetWater.NW);
                if (k.wsd[wc] > -3f) continue;
                double e = review ? ReviewSpot(i) : k.energy[i] / k.stats[i * SimKernel.NS + 3];
                if (e > be) { be = e; best = i; }
            }
            if (best < 0) throw new Exception("no animal to take over");
            d.rig.followId = (int)k.ids[best];
            T.GetMethod("TakeOver", NP, null, Type.EmptyTypes, null).Invoke(d, null);
            if (!possess.Active) throw new Exception("take over failed");
            possess.TestTribeKit(run, d.data);
            Debug.Log($"[CS] took over #{k.ids[best]}, camp mask {k.campMask}");

            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            // a weir in the nearest water within 45 m of home
            int wbest = -1; double wd = 45.0;
            var C = run.water.C;
            for (int c = 0; c < k.wsd.Length; c++)
            {
                if (k.wsd[c] <= 0f || k.wsd[c] > 1.2f) continue;
                double dd = SimPlanet.Dist3(C[c * 3], C[c * 3 + 1], C[c * 3 + 2], k.homeX, k.homeY, k.homeZ);
                if (dd < wd) { wd = dd; wbest = c; }
            }
            if (wbest >= 0)
            {
                int c = SimKernel.CAMP_WEIR;
                possess.campOn[c] = true; possess.campAt[c] = EvoPlanet.ToUnity(new Vector3((float)C[wbest * 3], (float)C[wbest * 3 + 1], (float)C[wbest * 3 + 2]));
                k.campAt[c * 3] = C[wbest * 3]; k.campAt[c * 3 + 1] = C[wbest * 3 + 1]; k.campAt[c * 3 + 2] = C[wbest * 3 + 2];
                k.campMask |= 1 << c;
                Debug.Log($"[CS] weir {wd:F1} m from home");
            }
            else Debug.Log("[CS] no water within 45 m: no weir");

            // carcasses by the rack (two kills brought home) and food in the larder
            var rk = new Vector3((float)k.campAt[SimKernel.CAMP_RACK * 3], (float)k.campAt[SimKernel.CAMP_RACK * 3 + 1], (float)k.campAt[SimKernel.CAMP_RACK * 3 + 2]);
            int put = 0;
            for (int q = 0; q < SimKernel.NCAR && put < 2; q++)
            {
                if (k.cmeat[q] > 0.0) continue;
                k.cpos[q * 3] = rk.x + 1.5 * (put + 1); k.cpos[q * 3 + 1] = rk.y; k.cpos[q * 3 + 2] = rk.z;
                k.cmeat[q] = 12.0; k.cborn[q] = run.tick; put++;
            }
            // the grove's fruit before tending, against the same plants untended
            double groveBefore = GroveFruit(ref k);
            for (int q = 0; q < SimKernel.NSTORE; q++)
                if (k.storeFood[q] <= 0.0)
                {
                    k.storePos[q * 3] = k.larderX; k.storePos[q * 3 + 1] = k.larderY; k.storePos[q * 3 + 2] = k.larderZ;
                    k.storeFood[q] = 40.0; k.storeMeat[q] = 0; k.storeEaten[q] = 0;
                    int gi = possess.Slot * SimKernel.NG;
                    for (int cc = 0; cc < 3; cc++) k.storeCol[q * 3 + cc] = k.genes[gi + 12 + cc];
                    if (q >= k.glob[5]) k.glob[5] = q + 1;
                    break;
                }
            // lay the pen as a wall (an uneven closed ring, the gate toward home) and the windbreak as a bent line
            {
                EvoPlanet.Frame(possess.campAt[SimKernel.CAMP_PEN], out var pe, out var pn, out _);
                var pc = possess.campAt[SimKernel.CAMP_PEN];
                possess.StartWall(SimKernel.CAMP_PEN);
                float[] rr = { 5.5f, 6.5f, 5f, 6f, 7f, 5.2f, 6.2f };
                for (int q = 0; q < rr.Length; q++)
                {
                    float a = (200f + q * 360f / rr.Length) * Mathf.Deg2Rad;
                    var wp = pc + (pe * Mathf.Cos(a) + pn * Mathf.Sin(a)) * rr[q];
                    possess.WallClick(run, wp.normalized * pc.magnitude, false);
                }
                possess.WallClick(run, possess.wallDraft[0], false);      // close it
                possess.penTorchPick = 4;                                  // the pen's small torches, blue
                possess.WallComplete(run);
                var wc = possess.campAt[SimKernel.CAMP_WINDBREAK];
                EvoPlanet.Frame(wc, out var we, out var wn, out _);
                possess.StartWall(SimKernel.CAMP_WINDBREAK);
                foreach (var (u, v) in new[] { (-4f, 0f), (-1.5f, 1.2f), (1.5f, 1.4f), (4f, 0.2f) })
                    possess.WallClick(run, (wc + we * u + wn * v).normalized * wc.magnitude, false);
                possess.WallComplete(run);
                Debug.Log($"[CS] walls: pen {possess.walls[SimKernel.CAMP_PEN]?.Count} posts closed {possess.wallClosed[SimKernel.CAMP_PEN]} (sim {k.wallN}, gate {k.wallGate1}); windbreak {possess.walls[SimKernel.CAMP_WINDBREAK]?.Count}");
            }
            // the nest's actions: a laid path (a curve out past the rack), two torches placed from above, the wood cleared
            {
                EvoPlanet.Frame(home, out var he, out var hn, out _);
                possess.StartWall(EvoPossession.PlanPath);
                foreach (var (u, v) in new[] { (-2f, -2f), (-7f, -4f), (-11f, -1f), (-15f, -5f) })
                    possess.WallClick(run, (home + he * u + hn * v).normalized * home.magnitude, false);
                possess.WallComplete(run);
                int t0n = possess.torches.Count;
                possess.StartWall(EvoPossession.PlanTorch);
                for (int q = 0; q < possess.wallDraft.Count; q++) { possess.torchColorPick = 1 + q % 5; possess.PaintTorch(q); }   // the kit's torches in colours
                possess.torchColorPick = 4;
                possess.WallClick(run, (home + he * -9f + hn * -3.5f).normalized * home.magnitude, false);
                var t2 = (home + he * 6f + hn * -8f).normalized * home.magnitude;
                Debug.Log($"[CS] second torch: {possess.WallWhyNot(run, t2, false) ?? "ok"}");
                possess.WallClick(run, t2, false);
                possess.WallComplete(run);
                possess.ClearWood(run);
                // fell the nearest tree within 20 m of home (the felling view's click), and an outpost 40 m out
                int tb = -1; double td = 20.0;
                for (int b = 0; b < k.nb; b++)
                {
                    if (k.bfallow[b] != 0 || k.bkind[b] == SimTables.K_KELP) continue;
                    double dd = SimPlanet.Dist3(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], k.homeX, k.homeY, k.homeZ);
                    if (dd < td && dd > 3.0) { td = dd; tb = b; }
                }
                if (tb >= 0)
                {
                    var tp = EvoPlanet.ToUnity(new Vector3((float)k.bpos[tb * 3], (float)k.bpos[tb * 3 + 1], (float)k.bpos[tb * 3 + 2]));
                    possess.StartWall(EvoPossession.PlanTrees);
                    possess.WallClick(run, tp + he * 0.5f, false);
                    int picked = possess.wallDraft.Count;
                    possess.WallComplete(run);
                    Debug.Log($"[CS] fell: picked {picked}, plant {tb} fallow {k.bfallow[tb]}, felled {possess.felled.Count}");
                }
                var op = (home + he * 40f).normalized * home.magnitude;
                var ops = EvoPlanet.ToSim(op);
                int me0 = possess.Slot;
                k.pos[me0 * 3] = ops.x; k.pos[me0 * 3 + 1] = ops.y; k.pos[me0 * 3 + 2] = ops.z;
                typeof(EvoPossession).GetField("campGatherAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(possess, op);
                var why = typeof(EvoPossession).GetMethod("OutpostWhyNot", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(possess, new object[] { run, op, 40.0, false });
                if (why == null) typeof(EvoPossession).GetMethod("BuildOutpost", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(possess, new object[] { run });
                Debug.Log($"[CS] outpost: {(why ?? "built")}; outposts {possess.outposts.Count}, sim outN {k.outN}, tribe cap {possess.TribeCap}");
                Debug.Log($"[CS] nest: paths {possess.customPaths.Count} ({possess.customPaths[0].Count} points), torches {t0n} -> {possess.torches.Count}, wood cleared {possess.woodCleared.Count}");
            }
            if (!possess.campOn[SimKernel.CAMP_WEIR])
            {   // a weir on the river nearest home (whatever the reach), to see it face upstream
                var hs = new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ);
                float bd = 1e9f; Vector3 bp = Vector3.zero, bdir = Vector3.zero;
                foreach (var r in run.water.rivers)
                    for (int q = 2; q + 3 < r.Count; q++)
                    {
                        var a = new Vector3((float)r.pts[q * 3], (float)r.pts[q * 3 + 1], (float)r.pts[q * 3 + 2]);
                        var b = new Vector3((float)r.pts[q * 3 + 3], (float)r.pts[q * 3 + 4], (float)r.pts[q * 3 + 5]);
                        float dd = (a - hs).magnitude;
                        if (dd < bd) { bd = dd; bp = a; bdir = b - a; }
                    }
                if (bd < 1e8f)
                {
                    int c = SimKernel.CAMP_WEIR;
                    possess.campOn[c] = true; possess.campAt[c] = EvoPlanet.ToUnity(bp);
                    k.campAt[c * 3] = bp.x; k.campAt[c * 3 + 1] = bp.y; k.campAt[c * 3 + 2] = bp.z; k.campMask |= 1 << c;
                    T.GetMethod("HomeVisuals", NP).Invoke(d, null);
                    var down = world.nests.weirDown; var rd = EvoPlanet.ToUnity(bdir).normalized;
                    Debug.Log($"[CS] weir on a river {bd:F0} m from home: facing downstream {Vector3.Dot(down, rd):F2} (1 = along the river)");
                }
            }
            if (review) { Review(possess, home); return; }
            T.GetMethod("HomeVisuals", NP).Invoke(d, null);        // the camp's clearings into the sim (SetClearings)
            long t0 = run.tick;
            for (int i = 0; i < 800; i++) run.Tick();
            double rack = 0, weir = 0;
            for (int q = 0; q < SimKernel.NSTORE; q++)
            {
                if (k.storeFood[q] <= 0.0 || k.storeMeat[q] == 0) continue;
                double x = k.storePos[q * 3], y = k.storePos[q * 3 + 1], z = k.storePos[q * 3 + 2];
                if (k.CampDist(SimKernel.CAMP_RACK, x, y, z) < 1.6) rack += k.storeFood[q];
                if (k.CampOn(SimKernel.CAMP_WEIR) && k.CampDist(SimKernel.CAMP_WEIR, x, y, z) < 1.6) weir += k.storeFood[q];
            }
            int penned = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
                if (k.alive[j] && k.CampDist(SimKernel.CAMP_PEN, k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2]) < SimKernel.PEN_R) penned++;
            if (possess.outposts.Count > 0)
            {
                var os = EvoPlanet.ToSim(possess.outposts[0]); int atOut = 0, atHome = 0, bound = 0;
                for (int j = 0; j < SimKernel.MAXN; j++)
                {
                    if (!k.alive[j] || !k.homeBound[j]) continue;
                    bound++;
                    if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], os.x, os.y, os.z) < 15.0) atOut++;
                    if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], k.homeX, k.homeY, k.homeZ) < 15.0) atHome++;
                }
                Debug.Log($"[CS] outpost after ticks: bound {bound}, near outpost {atOut}, near home {atHome}, full {k.homeFull}");
            }
            Debug.Log($"[CS] after {run.tick - t0} ticks: rack meat store {rack:F1}, weir trap {weir:F1}, in the pen {penned}, grove fruit {groveBefore:F1} -> {GroveFruit(ref k):F1}");
            // eating in the nest: put you in it, hungry, and see your stores go down and you fill up
            {
                int me = possess.Slot;
                k.pos[me * 3] = k.homeX; k.pos[me * 3 + 1] = k.homeY; k.pos[me * 3 + 2] = k.homeZ;
                double mx = k.stats[me * SimKernel.NS + 3];
                k.energy[me] = 0.4 * mx;
                double kin = 0; int gi = me * SimKernel.NG;
                for (int q = 0; q < SimKernel.NSTORE; q++)
                    if (k.storeFood[q] <= 0.0)
                    {   // a fresh store in the larder (the tribe ate the first)
                        k.storePos[q * 3] = k.larderX; k.storePos[q * 3 + 1] = k.larderY; k.storePos[q * 3 + 2] = k.larderZ;
                        k.storeFood[q] = 30.0; k.storeMeat[q] = 0; k.storeEaten[q] = 0;
                        for (int cc = 0; cc < 3; cc++) k.storeCol[q * 3 + cc] = k.genes[gi + 12 + cc];
                        if (q >= k.glob[5]) k.glob[5] = q + 1;
                        break;
                    }
                kin = KinFood(ref k, gi);
                bool at = possess.AtNest(run);
                for (int i = 0; i < 60; i++) { k.pos[me * 3] = k.homeX; k.pos[me * 3 + 1] = k.homeY; k.pos[me * 3 + 2] = k.homeZ; run.Tick(); }
                Debug.Log($"[CS] nest eating: at nest {at}, energy 0.40 -> {k.energy[me] / mx:F2} of max, stores {kin:F1} -> {KinFood(ref k, gi):F1}");
            }
            // village life: huts as the families form, then a night and a dusk: who sleeps in the huts, who sits at the hearth
            {
                var PT = typeof(EvoPossession);
                {   // a tribe to live in it: the 12 nearest of your kind bound to the home, a few of them young
                    int me = possess.Slot, gm = me * SimKernel.NG, nb = 0;
                    for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.homeBound[j]) nb++;
                    var near = new System.Collections.Generic.List<(double d, int j)>();
                    for (int j = 0; j < SimKernel.MAXN; j++)
                    {
                        if (!k.alive[j] || k.homeBound[j] || j == me) continue;
                        double cd = System.Math.Abs(k.genes[j * SimKernel.NG + 12] - k.genes[gm + 12]) + System.Math.Abs(k.genes[j * SimKernel.NG + 13] - k.genes[gm + 13]) + System.Math.Abs(k.genes[j * SimKernel.NG + 14] - k.genes[gm + 14]);
                        if (cd > SimKernel.KIN_CD * 2) continue;
                        near.Add((SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], k.homeX, k.homeY, k.homeZ), j));
                    }
                    near.Sort((a, b) => a.d.CompareTo(b.d));
                    for (int q = 0; q < near.Count && nb < 14; q++, nb++)
                    {   // (as if they'd answered the rally: brought in round the home)
                        int j = near[q].j; k.homeBound[j] = true;
                        double a = q * 2.4, rr = 4.0 + q * 0.6;
                        var hu = home + (Vector3.Cross(home.normalized, Vector3.up).normalized * Mathf.Cos((float)a) + Vector3.Cross(home.normalized, Vector3.right).normalized * Mathf.Sin((float)a)) * (float)rr;
                        var hs2 = EvoPlanet.ToSim(hu.normalized * home.magnitude);
                        k.pos[j * 3] = hs2.x; k.pos[j * 3 + 1] = hs2.y; k.pos[j * 3 + 2] = hs2.z;
                        k.energy[j] = System.Math.Max(k.energy[j], 0.8 * k.stats[j * SimKernel.NS + 3]);
                    }
                    Debug.Log($"[CS] tribe bound: {nb}");
                }
                var vt = PT.GetMethod("VillageTick", NP);
                for (int i = 0; i < 12; i++) { PT.GetField("hutNextAt", NP).SetValue(possess, 0f); vt.Invoke(possess, new object[] { run }); }
                Debug.Log($"[CS] village: families {possess.Families}, huts wanted {possess.HutsWanted}, huts {possess.huts.Count}, sim hutN {k.hutN}, hearth {k.hearthOn}");
                int carrying = 0;
                for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.carry[j] > 0.0) carrying++;
                Debug.Log($"[CS] carrying food: {carrying}");
                var hs = EvoPlanet.ToSim(possess.hearthAt);
                void Census(string when, SimRun run)
                {
                    ref var k = ref run.k;
                    int bound = 0, inHut = 0, atHearth = 0, still = 0;
                    for (int j = 0; j < SimKernel.MAXN; j++)
                    {
                        if (!k.alive[j] || !k.homeBound[j] || j == possess.Slot) continue;
                        if (k.outN > 0 && k.ids[j] % (k.outN + 1) != 0) continue;
                        bound++;
                        double x = k.pos[j * 3], y = k.pos[j * 3 + 1], z = k.pos[j * 3 + 2];
                        for (int h = 0; h < k.hutN; h++)
                            if (SimPlanet.Dist3(x, y, z, k.campPts[SimKernel.HUT_AT + h * 3], k.campPts[SimKernel.HUT_AT + h * 3 + 1], k.campPts[SimKernel.HUT_AT + h * 3 + 2]) < 2.0) { inHut++; break; }
                        if (SimPlanet.Dist3(x, y, z, hs.x, hs.y, hs.z) < 4.5) atHearth++;
                        int hh = k.HutFor(k.VillageKey(j));
                        double dh = hh >= 0 ? SimPlanet.Dist3(x, y, z, k.campPts[SimKernel.HUT_AT + hh * 3], k.campPts[SimKernel.HUT_AT + hh * 3 + 1], k.campPts[SimKernel.HUT_AT + hh * 3 + 2]) : -1;
                        Debug.Log($"[CS]   #{k.ids[j]} hearth {SimPlanet.Dist3(x, y, z, hs.x, hs.y, hs.z):F1} m, hut {dh:F1} m, energy {k.energy[j] / k.stats[j * SimKernel.NS + 3]:F2}, carry {k.carry[j]:F2}, rally {k.rally[j]}, order {k.homeOrder}");
                    }
                    SimPlanet.SunDir(run.tick, out double sx_, out double sy_, out _);
                    Debug.Log($"[CS] {when} (hour {SimKernel.LocalHour(k.homeX, k.homeY, sx_, sy_):F1}): home's bound {bound}, in/at a hut {inHut}, at the hearth {atHearth}");
                }
                var hsim = new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ);
                double Hour(long t) { SimPlanet.SunDir(t, out double sx, out double sy, out _); return SimKernel.LocalHour(hsim.x, hsim.y, sx, sy); }
                void Until(double from, double to) { long t1 = run.tick; while (run.tick - t1 < 2000) { double h = Hour(run.tick); if (h >= from && h < to) break; run.Tick(); } }
                Until(12.0, 12.5); Census("noon", run);
                Until(19.5, 20.0); Census("evening", run);
                Until(1.0, 1.5); Census("night", run);
                Until(6.2, 6.6); Census("early morning", run);
                for (int i = 0; i < 12; i++) { PT.GetField("hutNextAt", NP).SetValue(possess, 0f); vt.Invoke(possess, new object[] { run }); }
            }
            // the midden as after a while of eating at home
            T.GetField("middenFood", NP).SetValue(d, 90f);

            d.data.PullLive(run);
            d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);
            cam = Camera.main;
            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.aspect = W / (float)H;
            d.showUI = false; d.playing = false;
            d.lighting.fullSun = true;
            d.SetTiltShift(false); d.lighting.depthOfField = false;
            EvoReplayDirector.shotScreen = new Vector2(W, H);

            Close("camp_overview", home, 34f, 52f, 20f);
            Close("camp_low", home, 26f, 26f, 140f);
            for (int c = 0; c < SimKernel.NCAMP; c++)
                if (possess.campOn[c]) Close("b_" + EvoPossession.BuildNames[c + EvoPossession.CampFirst].Replace(' ', '_').ToLower(), possess.campAt[c], c == SimKernel.CAMP_PEN ? 18f : 12f, 38f, 25f);
            Close("b_larder", possess.larderAt, 10f, 40f, 25f);
            // your land from above (the line round the camp; neighbours only as a faint smell), the grove's leaves, torches
            Close("territory", home, 70f, 75f, 20f);
            Close("paths", home, 30f, 62f, 20f);
            if (possess.outposts.Count > 0) Close("outpost", possess.outposts[0], 22f, 80f, 30f);
            Close("wall_windbreak", possess.campAt[SimKernel.CAMP_WINDBREAK], 13f, 65f, 250f);
            Close("b_grove_leaves", possess.campAt[SimKernel.CAMP_GROVE], 9f, 22f, 200f);
            if (possess.torches.Count > 0)
            {
                Close("b_torch", possess.torches[0], 6f, 18f, 40f);
                d.lighting.forceNight = true;
                Close("torch_night", home, 16f, 30f, 140f);
                d.lighting.forceNight = false;
            }
            Close("village", home, 30f, 50f, 60f);
            if (possess.huts.Count > 0) { Close("b_hut", possess.huts[0], 8f, 22f, 30f); Close("b_hut2", possess.huts[1 % possess.huts.Count], 6.5f, 16f, 200f); Close("b_hut3", possess.huts[2 % possess.huts.Count], 5.5f, 28f, 110f); Close("b_hut4", possess.huts[1 % possess.huts.Count], 4.5f, 30f, 150f); }
            if (world.nests.woodN > 0) Close("b_woodpile", world.nests.woodP, 6f, 25f, 60f);
            Debug.Log($"[CS] drawn carrying {d.creatures?.carrying.Count ?? -1}");
            d.lighting.forceNight = true;
            Close("village_dawn", possess.hearthAt, 14f, 34f, 120f);
            if (possess.campOn[SimKernel.CAMP_PEN]) Close("b_pen_night", possess.campAt[SimKernel.CAMP_PEN], 13f, 30f, 70f);
            d.lighting.forceNight = false;
            var mid = world.nests;
            if (mid.middenOn) Close("b_midden", mid.middenP, 10f, 40f, 25f);
            // a neighbour's camp
            foreach (var t in possess.tribes.tribes)
            {
                if (t.pop == 0) continue;
                Close("tribe_camp", EvoPlanet.ToUnity(new Vector3((float)t.hx, (float)t.hy, (float)t.hz)), 36f, 42f, 30f);
                break;
            }
            Debug.Log("[CS] DONE");
        }

        static EvoWorld world => d.world;

        /// <summary>How good a home animal i's place would make for the review: temperate, mid-morning, water not far.</summary>
        static double ReviewSpot(int i)
        {
            ref var k = ref run.k;
            double x = k.pos[i * 3], y = k.pos[i * 3 + 1], z = k.pos[i * 3 + 2];
            var p = EvoPlanet.ToUnity(new Vector3((float)x, (float)y, (float)z));
            SimPlanet.SunDir(run.tick, out double sx, out double sy, out _);
            double hour = SimKernel.LocalHour(x, y, sx, sy);
            float T0 = d.data.planet.Temperature(p, run.tick, d.data.ElevationAt(p));
            int trees = 0;
            for (int b = 0; b < k.nb; b++)
                if (k.bfallow[b] == 0 && SimPlanet.Dist3(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], x, y, z) < 30.0) trees++;
            EvoPlanet.Frame(p, out var east, out var north, out _);
            int wet = 0; float g0 = world.HeightP(p), rough = 0f;
            foreach (var (deg, r) in new[] { (120f, 5.5f), (60f, 9f), (230f, 14f), (300f, 17f), (300f, 23f), (150f, 9.5f), (20f, 24f), (205f, 9f), (0f, 12f), (90f, 13f), (180f, 13f), (270f, 13f) })
            {
                var q = EvoPlanet.ToSim(p + (east * Mathf.Cos(deg * Mathf.Deg2Rad) + north * Mathf.Sin(deg * Mathf.Deg2Rad)) * r);
                if (k.wsd[SimPlanet.CellOf(q.x, q.y, q.z, PlanetWater.NW)] > -1.5f) wet++;
                rough = Mathf.Max(rough, Mathf.Abs(world.HeightP(EvoPlanet.ToUnity(q)) - g0));
            }
            return 10.0 - 1.5 * wet - 2.0 * rough - 8.0 * Math.Abs(T0 - 0.55) - 0.9 * Math.Abs(hour - 9.6) - 0.02 * Math.Abs(trees - 25);
        }

        /// <summary>The looks alone (-evoReview).</summary>
        static void Review(EvoPossession possess, Vector3 home)
        {
            ref var k = ref run.k;
            // the camp's own ground felled (as a tribe would): the big plants stand round it, not over it
            for (int b = 0; b < k.nb; b++)
            {
                double x = k.bpos[b * 3], y = k.bpos[b * 3 + 1], z = k.bpos[b * 3 + 2];
                bool over = SimPlanet.Dist3(x, y, z, k.homeX, k.homeY, k.homeZ) < 19.0;
                for (int c = 0; c < SimKernel.NCAMP && !over; c++) over = possess.campOn[c] && k.CampDist(c, x, y, z) < 12.0;
                if (over) { k.bfallow[b] = 1; if (k.bkind[b] != SimTables.K_KELP) possess.felled.Add(EvoPlanet.ToUnity(new Vector3((float)x, (float)y, (float)z))); }
            }
            // full stores: meat on the rack, the larder heaped, a catch in the weir
            void Store(double x, double y, double z, double f, int meat)
            {
                ref var kk = ref run.k; int gi = possess.Slot * SimKernel.NG;
                for (int q = 0; q < SimKernel.NSTORE; q++)
                    if (kk.storeFood[q] <= 0.0)
                    {
                        kk.storePos[q * 3] = x; kk.storePos[q * 3 + 1] = y; kk.storePos[q * 3 + 2] = z;
                        kk.storeFood[q] = f; kk.storeMeat[q] = (byte)meat; kk.storeEaten[q] = 0;
                        for (int cc = 0; cc < 3; cc++) kk.storeCol[q * 3 + cc] = kk.genes[gi + 12 + cc];
                        if (q >= kk.glob[5]) kk.glob[5] = q + 1;
                        break;
                    }
            }
            Store(k.campAt[SimKernel.CAMP_RACK * 3], k.campAt[SimKernel.CAMP_RACK * 3 + 1], k.campAt[SimKernel.CAMP_RACK * 3 + 2], 60.0, 1);
            Store(k.larderX, k.larderY, k.larderZ, 200.0, 0);
            Set("weather", null);                       // (no rain across the lens)
            T.GetMethod("HomeVisuals", NP).Invoke(d, null);
            for (int j = 0, nb = 0; j < SimKernel.MAXN && nb < 14; j++)      // a tribe for the huts
                if (k.alive[j] && !k.homeBound[j]) { k.homeBound[j] = true; nb++; }
            var PT = typeof(EvoPossession);
            var vt = PT.GetMethod("VillageTick", NP);
            for (int i = 0; i < 12; i++) { PT.GetField("hutNextAt", NP).SetValue(possess, 0f); vt.Invoke(possess, new object[] { run }); }
            T.GetField("middenFood", NP).SetValue(d, 90f);
            for (int i = 0; i < 4; i++) run.Tick();
            d.data.PullLive(run);
            d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);
            cam = Camera.main;
            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.aspect = W / (float)H;
            d.showUI = false; d.playing = false;
            d.SetTiltShift(false); d.lighting.depthOfField = false;
            EvoReplayDirector.shotScreen = new Vector2(W, H);
            world.plants.previewClear = (home, 25f * 25f);       // (their stumps not drawn)
            Debug.Log($"[CS] review: temperature {d.data.planet.Temperature(home, d.tick, d.data.ElevationAt(home)):F2}, huts {possess.huts.Count}, weir {possess.campOn[SimKernel.CAMP_WEIR]}");

            // from the home's side of a thing, turned `swing` degrees round it, further round where a hut would stand in the way
            void From(string name, Vector3 p, float dist, float pitch, float swing, bool night = false) => queue.Enqueue(() =>
            {
                d.lighting.fullSun = night; d.lighting.forceNight = night;
                var up = p.normalized;
                var look = Vector3.ProjectOnPlane(p - home, up);
                if (look.sqrMagnitude < 0.01f) look = Vector3.ProjectOnPlane(Vector3.forward, up);
                look.Normalize();
                float best = swing, bestGap = -1f;
                foreach (var turn in new[] { 0f, 25f, -25f, 50f, -50f, 80f, -80f, 110f, -110f, 150f })
                {
                    var dir = Quaternion.AngleAxis(swing + turn, up) * look;
                    float gap = 9f;
                    foreach (var h in possess.huts)
                    {
                        if ((h - p).magnitude < 1.5f || dist > 12f) continue;
                        float t = Mathf.Clamp(Vector3.Dot(h - p, -dir), 0.5f, dist * 1.1f);
                        gap = Mathf.Min(gap, (h - (p - dir * t)).magnitude);
                    }
                    if (gap > 2.3f) { best = swing + turn; break; }
                    if (gap > bestGap) { bestGap = gap; best = swing + turn; }
                }
                d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = 0f;
                for (int i = 0; i < 3; i++) d.Step(1f / 60f, 0f, true, false);
                Close(name, p, dist, pitch, Vector3.SignedAngle(Vector3.ProjectOnPlane(cam.transform.forward, up), look, up) + best);
            });
            Vector3 At(int c) => possess.campAt[c];
            EvoNests.nearPerFrame = 1000; UnityEditor.ShaderUtil.allowAsyncCompilation = false;    // (a still must not go out before its shaders are ready)
            string only = EvoReplaySetup.Arg("-evoOnly");          // peoples: the same camp as other peoples would build it; all: yours, then those
            void Peoples()
            {
                var ps = EvoHutShots.Peoples();
                for (int q = 0; q < ps.Count; q++)
                {
                    var c = ps[q].c; string nm = "people" + q + "_" + ps[q].name.Replace(' ', '_'); queue.Enqueue(() => { EvoReplayDirector.shotCulture = c; Debug.Log("[CS] " + nm + ": " + c.why); });
                    From(nm, home, 23f, 24f, 20f + 140f * (q % 2)); From(nm + "_hut", possess.huts[q % possess.huts.Count], 6.5f, 14f, 25f);
                    if (q == 4) { From(nm + "_nest", home, 7f, 32f, 0f); From(nm + "_rack", At(SimKernel.CAMP_RACK), 4.4f, 16f, 30f); }
                }
            }
            if (only == "town") { EvoTownShots.Queue(d, run, possess, cam, rt, outDir, queue); return; }     // editing the village from above
            if (only == "peoples") { Peoples(); return; }
            From("_warm", home, 27f, 34f, 20f); From("village", home, 27f, 34f, 20f); From("village_b", home, 24f, 20f, 150f); From("village_c", home, 17f, 15f, 265f);
            From("windbreak", At(SimKernel.CAMP_WINDBREAK), 6.5f, 20f, 25f); From("windbreak_out", At(SimKernel.CAMP_WINDBREAK), 6.5f, 24f, 200f);
            From("rack", At(SimKernel.CAMP_RACK), 4.4f, 16f, 30f);
            From("grove", At(SimKernel.CAMP_GROVE), 5.2f, 28f, 25f);
            From("pen", At(SimKernel.CAMP_PEN), 14f, 24f, 15f);
            { var w = possess.walls[SimKernel.CAMP_PEN]; From("pen_close", (w[w.Count - 1] + w[0]) * 0.5f, 5f, 16f, 20f); }
            if (possess.campOn[SimKernel.CAMP_WEIR]) From("weir", At(SimKernel.CAMP_WEIR), 5.5f, 30f, 40f);
            From("workshop", At(SimKernel.CAMP_WORKSHOP), 4.2f, 22f, 15f);
            From("marker", At(SimKernel.CAMP_MARKER), 5f, 10f, 200f);
            From("granary", At(SimKernel.CAMP_GRANARY), 5f, 14f, 25f);
            From("larder", possess.larderAt, 4.2f, 34f, 20f);
            From("hearth", possess.hearthAt, 4.6f, 26f, 15f);
            From("nest", home, 7f, 32f, 0f);
            for (int q = 0; q < Mathf.Min(2, possess.huts.Count); q++) { From("hut" + q, possess.huts[q], 5.6f, 14f, 25f); From("hut" + q + "_back", possess.huts[q], 5.6f, 24f, 160f); }
            possess.torchColor.Clear(); foreach (var _ in possess.torches) possess.torchColor.Add(0);
            if (possess.torches.Count > 0) From("torch", possess.torches[0], 3.4f, 10f, 20f);
            if (world.nests.woodN > 0) From("woodpile", world.nests.woodP, 3.4f, 20f, 40f);
            if (world.nests.middenOn) From("midden", world.nests.middenP, 4f, 30f, 20f);
            From("night", possess.hearthAt, 13f, 20f, 200f, true); From("night_low", home, 14f, 14f, 60f, true);
            if (only == "all") Peoples();
        }

        /// <summary>Your kind's food in the stores within reach of the nest.</summary>
        static double KinFood(ref SimKernel k, int gi)
        {
            double f = 0;
            for (int q = 0; q < (int)k.glob[5]; q++)
            {
                if (k.storeFood[q] <= 0.0) continue;
                double cd = System.Math.Abs(k.storeCol[q * 3] - k.genes[gi + 12]) + System.Math.Abs(k.storeCol[q * 3 + 1] - k.genes[gi + 13]) + System.Math.Abs(k.storeCol[q * 3 + 2] - k.genes[gi + 14]);
                if (cd < SimKernel.KIN_CD && SimPlanet.Dist3(k.storePos[q * 3], k.storePos[q * 3 + 1], k.storePos[q * 3 + 2], k.homeX, k.homeY, k.homeZ) < SimKernel.NEST_EAT_R) f += k.storeFood[q];
            }
            return f;
        }

        /// <summary>Fruit on the plants within the grove's reach.</summary>
        static double GroveFruit(ref SimKernel k)
        {
            double sum = 0;
            for (int b = 0; b < k.nb; b++)
                if (k.CampDist(SimKernel.CAMP_GROVE, k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2]) < SimKernel.GROVE_R) sum += k.berries[b];
            return sum;
        }

        static void Close(string name, Vector3 p, float dist, float pitch, float yaw)
        {
            d.rig.followId = -1; d.rig.cinematic = false;
            d.SetCloudFade(0.2f);
            d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = yaw;
            for (int i = 0; i < 40; i++) d.Step(1f / 60f, 0f, true, i == 39);     // (every drawn step would land in this one still)
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG()); Debug.Log($"[CS] {name}: footprints {Shader.GetGlobalFloat("_EvoSoftN")}");
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"[CS] shot {name} terrN {Shader.GetGlobalFloat("_EvoTerrN")} live {T.GetField("liveView", NP).GetValue(d)} active {((EvoPossession)T.GetField("possess", NP).GetValue(d)).Active}");
        }
    }
}
