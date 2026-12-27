using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay.Editor
{
    /// <summary>People living out on the water (SimKernel.Ways): run after the huts are set down there (EvoTownShots.Water). A night
    /// and a morning with the walkways, and the same without them to compare.</summary>
    public static partial class EvoTownShots
    {
        static void WaysCheck(List<int> set)
        {
            var nn = d.world.nests; var tr = p.tribes; ref var k0 = ref run.k; var keep = new List<int>();
            Ok(nn.waysHuts == set.Count, $"{nn.waysHuts} of {set.Count} huts out there have a way ashore ({nn.ways.Count} points)");
            int Tris(Mesh m) => m == null ? 0 : (int)m.GetIndexCount(0) / 3; var dl = (System.Collections.IList)typeof(EvoNests).GetField("decks", NP).GetValue(nn); int dt = 0; foreach (var o in dl) dt = Mathf.Max(dt, Tris((Mesh)o.GetType().GetField("mesh").GetValue(o))); Debug.Log($"[TW] a deck: {nn.deckMs:F0} ms, {dt} triangles at most; the walkways: {nn.pathsMs:F0} ms, {Tris((Mesh)typeof(EvoNests).GetField("pathMesh", NP).GetValue(nn))} triangles");
            var loose = nn.LooseEnds(); Ok(loose.Count <= nn.jettiesOn, $"{loose.Count} walkway ends over open water ({nn.jettiesOn} jetty): {string.Join("; ", loose)}");
            int badV = 0, tight = 0; void Whole(Mesh m) { if (m == null) return; var b = new Bounds(m.vertices[0], Vector3.zero); foreach (var v in m.vertices) if (float.IsNaN(v.x + v.y + v.z)) badV++; else b.Encapsulate(v); if ((b.size - m.bounds.size).magnitude > 0.01f) tight++; }
            foreach (var o in dl) Whole((Mesh)o.GetType().GetField("mesh").GetValue(o)); foreach (string f in new[] { "pathMesh", "linkMesh" }) Whole((Mesh)typeof(EvoNests).GetField(f, NP).GetValue(nn)); Ok(badV == 0 && tight == 0, $"decks and walkways are sound ({badV} bad corners, {tight} with wrong bounds)");
            bool tree = true; for (int i = 0; i < nn.ways.Count; i++) tree &= nn.ways[i].to < i; Ok(tree, "each point leads to an earlier one"); float gap = 0f; foreach (var (a, to) in nn.ways) if (to >= 0) gap = Mathf.Max(gap, (a - nn.ways[to].p).magnitude);
            int off = 0; for (int w = 0; w < nn.ways.Count; w++) { var (a, to) = nn.ways[w]; if (to >= 0 && !nn.waysAfloat.Contains(w)) for (int i = 0; i <= 4; i++) { var m = Vector3.Lerp(a, nn.ways[to].p, i / 4f); if (!nn.DeckAt(m, out _, 0.1f) && d.world.WaterOver(m, out _)) off++; } } Ok(off == 0, $"the ways keep to the boards ({off} spots off them; longest step {gap:F1} m)");
            Vector3 At(int j) => EvoPlanet.ToUnity(new Vector3((float)run.k.pos[j * 3], (float)run.k.pos[j * 3 + 1], (float)run.k.pos[j * 3 + 2])); var home = EvoPlanet.ToUnity(new Vector3((float)k0.homeX, (float)k0.homeY, (float)k0.homeZ));
            foreach (int j in Enumerable.Range(0, SimKernel.MAXN).Where(j => run.k.alive[j] && j != p.Slot && run.k.tribeOf[j] <= 0 && set.Contains(run.k.HutFor(run.k.ids[j]))).OrderBy(j => (At(j) - home).sqrMagnitude).Take(16)) { run.k.homeBound[j] = true; run.k.age[j] = 1400; keep.Add(j); }
            int outs0 = run.k.outN; var why = new Dictionary<string, int>();
            double Hour() { SimPlanet.SunDir(run.tick, out double sx, out double sy, out _); return SimKernel.LocalHour(run.k.homeX, run.k.homeY, sx, sy); }
            void Tick(int n) { for (int i = 0; i < n; i++) { ref var k = ref run.k; foreach (int j in keep) if (k.alive[j]) { k.energy[j] = 0.9 * k.stats[j * SimKernel.NS + 3]; k.age[j] = Math.Min(k.age[j], 1800); } int me = p.Slot; k.outN = 0; k.energy[me] = 0.9 * k.stats[me * SimKernel.NS + 3]; k.age[me] = Math.Min(k.age[me], 1500); p.BeforeTick(run); run.Tick(); p.OnTicked(run); } }
            void Until(double h) { for (int i = 0; i < 700; i++) { double a = Hour(); if (a >= h && a < h + 0.3) return; Tick(1); } }
            string Trace(int j) { string o = ", until " + (run.k.tribeHome[SimKernel.VA_AT + j * SimKernel.VS + SimKernel.A_UNTIL] - run.tick); for (int i = 0; i < 12; i++) { Tick(1); int w = (int)run.k.tribeHome[SimKernel.ONWAY_AT + j] - 1; var a = At(j); o += $" | {w}>{(w < 0 ? -9 : nn.ways[w].to)} {(w < 0 ? 0f : (nn.ways[w].p - a.normalized * d.world.BaseR).magnitude):F2} v{run.k.last_spd[j]:F3}"; } return o; }
            bool Mine(int j) => run.k.alive[j] && run.k.VillageOf(j) == SimKernel.VIL_PLAYER;
            int HutAt(int j) { foreach (int h in set) if ((At(j) - p.huts[h].normalized * At(j).magnitude).magnitude < 1.7f) return h; return -1; }
            // one night: who gets there, how long, how much of it in the water; then the morning
            (int asleep, int joins, int want, int stuck) Night(string name, bool shots)
            {
                why.Clear(); Until(17.0); int climbs = 0; int joins = 0; var state = new Dictionary<int, int>(); var onw = new Dictionary<int, bool>(); int wet = 0, boards = 0; var there = new HashSet<int>(); bool walked = false; double t0 = Time.realtimeSinceStartupAsDouble;
                void Count() { foreach (int j in keep) { if (!Mine(j)) continue; var a = At(j); bool deck = nn.DeckAt(a, out _), soaked = !deck && d.world.SpotAt(a).wet && d.world.WaterOver(a, out float ws) && ws - d.world.HeightP(a) > 0.12f; int now = deck ? 1 : soaked ? 2 : 0, doing = run.k.VillagerDoing(j, out _); bool ww = run.k.tribeHome[SimKernel.ONWAY_AT + j] != 0.0; if (onw.TryGetValue(j, out bool w0) && w0 != ww && soaked) joins++; onw[j] = ww; if (state.TryGetValue(j, out int was) && was + now == 3 && was != now && doing != SimKernel.VK_GUARD) { climbs++; int ow = (int)run.k.tribeHome[SimKernel.ONWAY_AT + j]; Debug.Log($"[TW]   {(now == 1 ? "on from" : "off into")} the water: #{run.k.ids[j]} doing {doing}, way {ow}, {set.Min(h => (p.huts[h] - a).magnitude):F1} m from a hut, over a walkway {nn.OnWalk(a)}, tick {run.tick}"); } state[j] = now; if (deck) boards++; else if (d.world.SpotAt(a).wet && d.world.WaterOver(a, out float s) && s - d.world.HeightP(a) > 0.12f && set.Any(h => (p.huts[h] - a).magnitude < 9f)) { wet++; int on = (int)run.k.tribeHome[SimKernel.ONWAY_AT + j]; string w = $"{run.k.VillagerDoing(j, out _)} way {on} hut {set.IndexOf(run.k.HutFor(run.k.VillageKey(j)))}"; why.TryGetValue(w, out int c); why[w] = c + 1; if (c == 0) Debug.Log($"[TW]   wet: {w}, {set.Min(h => (p.huts[h] - a).magnitude):F1} m from a hut, {(nn.ways.Count == 0 ? 0f : nn.ways.Min(q => (q.p - a).magnitude)):F1} from the ways"); } } }
                for (int i = 0; i < 260; i++)
                {
                    Tick(1); Count(); 
                    if (shots && !walked) { var g = keep.Where(j => Mine(j) && HutAt(j) < 0 && nn.DeckAt(At(j), out _)).Select(At).ToList(); if (g.Count >= 3) { walked = true; var c = g.OrderBy(x => g.Sum(y => (x - y).magnitude)).First(); var o = Vector3.ProjectOnPlane(c - home, c.normalized).normalized; var sd = Vector3.Cross(c.normalized, o); Photo("57_way_home", c, o * 6f + sd * 4f, 3f, 0.6f); Photo("57_way_home_b", c, sd * -7f + o * 2f, 2.6f, 0.6f); } }
                    foreach (int j in keep) if (Mine(j) && run.k.VillagerDoing(j, out bool at) == SimKernel.VK_SLEEP && at && HutAt(j) >= 0) there.Add(j);
                }
                int want = keep.Count(j => Mine(j) && run.k.VillagerDoing(j, out _) == SimKernel.VK_SLEEP && set.Any(h => { int a = SimKernel.VA_AT + j * SimKernel.VS; return (EvoPlanet.ToUnity(new Vector3((float)run.k.tribeHome[a], (float)run.k.tribeHome[a + 1], (float)run.k.tribeHome[a + 2])).normalized - p.huts[h].normalized).magnitude * d.world.BaseR < 1.2f; }));
                foreach (int j in keep) if (Mine(j) && !there.Contains(j)) Debug.Log($"[TW]   not in bed: doing {run.k.VillagerDoing(j, out bool at)} there {at}, way {run.k.tribeHome[SimKernel.ONWAY_AT + j]}, {(At(j) - p.huts[run.k.HutFor(run.k.VillageKey(j))]).magnitude:F1} m from its hut, job {run.k.JobOf(j, SimKernel.VIL_PLAYER)}, id {run.k.ids[j] & 1}{Trace(j)}");
                Until(9.0); for (int i = 0; i < 90; i++) { Tick(1); Count(); } int stuck = keep.Count(j => Mine(j) && HutAt(j) >= 0 && !(run.k.VillagerDoing(j, out _) is SimKernel.VK_FISH or SimKernel.VK_LAND));
                Debug.Log($"[TW] {name}: {there.Count} slept in the huts out there (of {want} who sleep there), {boards} ticks on the boards, {wet} in the water, {climbs} times across a deck's edge in the water, {joins} on or off the ways there, {stuck} still in by day, {keep.Count(Mine)} people; {Time.realtimeSinceStartupAsDouble - t0:F0} s; " + string.Join(", ", why.Select(q => q.Key + " x" + q.Value))); return (there.Count, joins, want, stuck);
            }
            var on = Night("with the ways", true); Ok(run.k.tribeHome[SimKernel.WAYN_AT] == nn.ways.Count, "the sim has the ways");
            tr.ways = null; run.k.tribeHome[SimKernel.WAYN_AT] = 0.0; for (int j = 0; j < SimKernel.MAXN; j++) run.k.tribeHome[SimKernel.ONWAY_AT + j] = 0.0; var offn = Night("without", false); tr.waysV = -1;
            Ok(on.asleep >= 8, $"{on.asleep} sleep out on the water"); Ok(on.joins == 0, $"nobody gets on or off the ways in the water ({on.joins})"); Ok(on.stuck == 0, "and come ashore in the morning");
            run.k.outN = outs0; foreach (int j in keep) run.k.homeBound[j] = false;
        }
    }
}
