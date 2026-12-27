using System;
using System.IO;
using EvolutionReplay.Net;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Headless check of playing together's mirror (SimRun.Mirror), without a network: a host's run streamed to a
    /// guest's run in one process. Checks that streaming changes nothing in the host's sim (against the same run on its own),
    /// that the guest's world matches the host's, and how many bytes a tick takes; then a guest's controls on an animal.
    /// Unity.exe -batchmode -nographics -projectPath ... -executeMethod EvolutionReplay.Editor.NetCheck.Mirror [-simTicks 600] -quit</summary>
    public static class NetCheck
    {
        static SimRun Make(string name, int seed)
        {
            var cfg = new SimConfig { seed = seed, ticks = 1000000, parallel = true, predators = 0.07, live = true, rampTicks = 60000, toxins = true,
                                      plantCover = 1.0, rainMap = true, outDir = Path.Combine(SimMenu.DefaultRunsDir, "netcheck_" + name) };
            if (Directory.Exists(cfg.outDir)) Directory.Delete(cfg.outDir, true);
            return new SimRun(cfg) { writeReplay = false };
        }

        static ulong Hash(SimRun r)
        {
            ulong h = 1469598103934665603UL; ref var k = ref r.k;
            void H(double v) { h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(v)) * 1099511628211UL; }
            for (int i = 0; i < SimKernel.MAXN; i++) { if (!k.alive[i]) continue; H(k.ids[i]); H(k.energy[i]); for (int q = 0; q < 3; q++) { H(k.pos[i * 3 + q]); H(k.hdir[i * 3 + q]); } }
            for (int b = 0; b < r.NB; b++) { H(k.berries[b]); H(k.bfallow[b]); }
            return h;
        }

        static int fails;
        static void Check(bool ok, string what) { if (!ok) fails++; Debug.Log($"[NetCheck] {(ok ? "ok  " : "FAIL")} {what}"); }

        public static void Mirror()
        {
            var a = Environment.GetCommandLineArgs(); int at = Array.IndexOf(a, "-simTicks");
            int ticks = at >= 0 ? int.Parse(a[at + 1]) : 600, warm = 300;
            fails = 0;
            SimRun alone = null, host = null, guest = null;
            try
            {
                alone = Make("alone", 5); host = Make("host", 5); guest = Make("guest", 5);
                for (int t = 0; t < warm; t++) { alone.Tick(); alone.feed.Clear(); host.Tick(); host.feed.Clear(); }
                guest.mirror = true;
                var w = new NetWriter();
                // join
                host.MirrorShared(w, true); host.MirrorFeedCleared(); w.Clear();
                host.MirrorLandChanged(w); host.MirrorStand(w, false); w.Clear();
                host.MirrorFull(w);
                Debug.Log($"[NetCheck] join {w.len / 1024} KB, packed {NetZip.Pack(w.buf, w.len).Length / 1024} KB");
                var rd = new NetReader(w.ToArray()); guest.MirrorFullRead(rd);
                Check(rd.Left == 0, $"join read whole ({rd.Left} left)");
                // the tap: as the session does it
                long bytes = 0, big = 0, own = 0; double ms = 0; var o = new NetWriter(); byte[] msg = null;
                int slot = -1; for (int i = 0; i < SimKernel.MAXN && slot < 0; i++) if (host.k.alive[i] && host.k.age[i] > 100) slot = i;
                var view = new SimRun.MirrorView { slot = slot, id = host.k.ids[slot] };
                host.feed.clearing = () => host.MirrorFeedCleared();
                host.mirrorTicked = () =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    view.x = host.k.pos[slot * 3]; view.y = host.k.pos[slot * 3 + 1]; view.z = host.k.pos[slot * 3 + 2];
                    o.Clear(); o.I32((int)host.tick); host.MirrorShared(o, false); int s0 = o.len; host.MirrorFor(o, view); own += o.len - s0;
                    ms += sw.Elapsed.TotalMilliseconds;
                    msg = o.ToArray(); bytes += msg.Length; big = Math.Max(big, msg.Length);
                };
                for (int t = 0; t < ticks; t++)
                {
                    alone.Tick(); alone.feed.Clear();
                    host.Tick(); host.feed.Clear();
                    var r = new NetReader(msg); guest.MirrorApply(r); guest.feed.Clear();
                    if (r.Left != 0) { Check(false, $"tick {host.tick}: {r.Left} bytes left"); break; }
                }
                Check(Hash(alone) == Hash(host), "streaming leaves the host's sim bit-identical");
                Debug.Log($"[NetCheck] {ticks} ticks: {bytes / ticks} B a tick (animals {own / ticks}), biggest {big / 1024} KB, {ms / ticks:0.00} ms to write");
                // compare
                host.mirrorTicked = null;
                w.Clear(); w.I32((int)host.tick); host.MirrorShared(w, true); host.MirrorFor(w, view); guest.MirrorApply(new NetReader(w.ToArray()));
                ref var h = ref host.k; ref var g = ref guest.k;
                int n = 0, wrong = 0, near = 0; double farErr = 0, nearErr = 0, geneErr = 0, statErr = 0; int fly = 0;
                for (int i = 0; i < SimKernel.MAXN; i++)
                {
                    if (h.alive[i] != g.alive[i] || (h.alive[i] && h.ids[i] != g.ids[i])) { wrong++; continue; }
                    if (!h.alive[i]) continue;
                    n++;
                    double e = SimPlanet.Dist3(h.pos[i * 3], h.pos[i * 3 + 1], h.pos[i * 3 + 2], g.pos[i * 3], g.pos[i * 3 + 1], g.pos[i * 3 + 2]);
                    farErr = Math.Max(farErr, e);
                    if (SimPlanet.Dist3(h.pos[i * 3], h.pos[i * 3 + 1], h.pos[i * 3 + 2], view.x, view.y, view.z) < 40) { near++; nearErr = Math.Max(nearErr, e); if (h.flying[i] != g.flying[i]) fly++; }
                    for (int q = 0; q < SimKernel.NG; q++) { double sp = h.hi[q] - h.lo[q]; if (sp > 0) geneErr = Math.Max(geneErr, Math.Abs(h.genes[i * SimKernel.NG + q] - g.genes[i * SimKernel.NG + q]) / sp); }
                    for (int q = 0; q < SimKernel.NS; q++) statErr = Math.Max(statErr, Math.Abs(h.stats[i * SimKernel.NS + q] - g.stats[i * SimKernel.NS + q]) / Math.Max(1.0, Math.Abs(h.stats[i * SimKernel.NS + q])));
                }
                Check(wrong == 0, $"the same {n} animals ({wrong} differ)");
                Check(nearErr < 0.1 && fly == 0, $"{near} near ones within {nearErr:0.000}");
                Check(farErr < 40, $"the farthest off by {farErr:0.0}");
                Check(geneErr < 1e-4, $"genes within {geneErr:0.0e0} of their range"); Check(statErr < 0.02, $"stats within {statErr:0.0e0}");
                int bad = 0; for (int b = 0; b < host.NB; b++) if (h.bfallow[b] != g.bfallow[b] || h.buid[b] != g.buid[b] || Math.Abs(h.berries[b] - g.berries[b]) > 0.06 || Math.Abs(h.bpos[b * 3] - g.bpos[b * 3]) > 0.001) bad++;
                Check(bad == 0, $"{host.NB} plants ({bad} differ)");
                bad = 0; for (int q = 0; q < SimKernel.NNEST; q++) if (h.neggs[q] != g.neggs[q] || h.nuid[q] != g.nuid[q]) bad++;
                Check(bad == 0, $"nests ({bad} differ)");
                Check(Math.Abs(h.energy[slot] - g.energy[slot]) < 1e-3 || !h.alive[slot], "the guest's own animal, exactly");
                // a guest's hands on an animal: it goes where it's told, and only it does
                h.ctrlUse[SimKernel.G_COUNT] = 1; int G = SimKernel.G_AT;
                int p = -1; for (int i = 0; i < SimKernel.MAXN && p < 0; i++) if (h.alive[i] && h.age[i] > 100 && h.energy[i] > 0.6 * h.stats[i * SimKernel.NS + 3] && h.wsd[SimPlanet.CellOf(h.pos[i * 3], h.pos[i * 3 + 1], h.pos[i * 3 + 2], SimKernel.NWW)] < -5) p = i;
                long pid = h.ids[p];
                h.ctrlUse[G + SimKernel.GF_SLOT] = p; h.ctrlUse[G + SimKernel.GF_ID] = pid; h.ctrlUse[G + SimKernel.GF_BITE] = -1; h.ctrlUse[G + SimKernel.GF_FLY] = -1; h.ctrlUse[G + SimKernel.GF_CALL] = -1; h.ctrlUse[G + SimKernel.GF_MANUAL] = 1;
                double Run(double speed) { host.k.ctrlUse[G + SimKernel.GF_SPEED] = speed; double sum = 0; int c = 0; for (int t = 0; t < 40; t++) { host.Tick(); host.feed.Clear(); if (host.k.alive[p] && host.k.ids[p] == pid && t >= 10) { sum += host.k.last_spd[p]; c++; } } return c > 0 ? sum / c : -1; }
                double still = Run(0.0), go = Run(1.0);
                Check(host.k.GuestOf(p) == 0 && still >= 0 && still < 0.01 && go > 0.02, $"a guest's animal obeys: speed {still:0.000} told to stand, {go:0.000} told to run");
            }
            catch (Exception e) { fails++; Debug.LogException(e); }
            finally { alone?.Dispose(); host?.Dispose(); guest?.Dispose(); }
            Debug.Log($"[NetCheck] {(fails == 0 ? "PASSED" : fails + " FAILED")}");
        }
    }
}
