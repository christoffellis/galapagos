using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay.Editor
{
    /// <summary>The village fishing (SimKernel.Fish, EvoTribes.Fish): a village of 16 left to itself for days, its food counted by
    /// where it came from and what each trip brings. Alone and for a year with -townOnly fish; -fishOff 1 is the same without.</summary>
    public static partial class EvoTownShots
    {
        static void FishCheck(List<int> set, int days, bool alone)
        {
            var nn = d.world.nests; var tr = p.tribes; bool off = Array.IndexOf(Environment.GetCommandLineArgs(), "-fishOff") >= 0, lean = Array.IndexOf(Environment.GetCommandLineArgs(), "-fishLean") >= 0; int you = SimKernel.VIL_PLAYER;
            for (int i = 0; i < 3; i++) Settle(1); Debug.Log($"[TW] places to fish: {nn.fishing.Count}, {nn.fishing.Count(f => f.boat)} of them canoes'; {nn.ways.Count} way points");
            Ok(nn.fishing.Count >= 3, $"{nn.fishing.Count} places to fish"); Ok(nn.fishing.Any(f => f.boat), "a canoe can get out");
            Vector3 At(int j) => EvoPlanet.ToUnity(new Vector3((float)run.k.pos[j * 3], (float)run.k.pos[j * 3 + 1], (float)run.k.pos[j * 3 + 2])); var home = EvoPlanet.ToUnity(new Vector3((float)run.k.homeX, (float)run.k.homeY, (float)run.k.homeZ));
            bool Mine(int j) => run.k.alive[j] && j != p.Slot && run.k.VillageOf(j) == you; int People() { int n = 0; for (int j = 0; j < SimKernel.MAXN; j++) if (Mine(j)) n++; return n; }
            int outs0 = run.k.outN; var had = new HashSet<int>(); for (int j = 0; j < SimKernel.MAXN; j++) if (run.k.homeBound[j]) had.Add(j); int more = 16 - had.Count;
            foreach (int j in Enumerable.Range(0, SimKernel.MAXN).Where(j => run.k.alive[j] && j != p.Slot && !run.k.homeBound[j] && run.k.tribeOf[j] <= 0 && run.k.genes[j * SimKernel.NG + 7] <= 0.5).OrderBy(j => (At(j) - home).sqrMagnitude).Take(Mathf.Max(0, more))) { run.k.homeBound[j] = true; run.k.age[j] = 900 + (j * 37) % 900; }
            // the books: food landed by foraging [0] and fishing [1], the trips, the ticks each worker spent on it
            var got = new double[2]; var trips = new int[2]; var ticks = new long[2]; var held = new Dictionary<int, double>(); var wade = new Dictionary<int, int>(); int soaked = 0, afloat = 0, doubled = 0; bool shotRod = alone, shotBoat = alone, shotHome = alone; double fedSum = 0, fedLow = 1; long samples = 0; int people0 = 0;
            void One()
            {
                ref var k = ref run.k; k.outN = 0; int me = p.Slot; k.energy[me] = 0.9 * k.stats[me * SimKernel.NS + 3]; k.age[me] = Math.Min(k.age[me], 1500); if (lean) { int y = SimKernel.VT_AT + you * SimKernel.VW + SimKernel.V_YIELD; k.tribeHome[y] = Math.Min(k.tribeHome[y], 0.22); } if (run.tick % 5 == 0) { int n = 0; for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.homeBound[j] && k.age[j] < SimKernel.ELDER) n++; k.homeFull = n >= p.TribeCap; } if (off) { tr.fishing = null; k.tribeHome[SimKernel.FISHN_AT] = 0.0; }
                p.BeforeTick(run); run.Tick(); p.OnTicked(run); double fed = EvoTribes.Fed(run.k, you); fedSum += fed; fedLow = Math.Min(fedLow, fed); samples++; var at = new HashSet<int>();
                for (int j = 0; j < SimKernel.MAXN; j++)
                {
                    if (!Mine(j)) { held.Remove(j); continue; } int doing = run.k.VillagerDoing(j, out bool there); double c = run.k.carry[j]; held.TryGetValue(j, out double was); bool fish = run.k.tribeHome[SimKernel.CATCH_AT + j] != 0.0 && c > 0.0 || doing == SimKernel.VK_LAND;
                    if (c > 0.0 && was <= 0.0) { trips[fish ? 1 : 0]++; got[fish ? 1 : 0] += c; } held[j] = c;
                    if (doing == SimKernel.VK_FORAGE || doing == SimKernel.VK_DROP) ticks[0]++; else if (doing == SimKernel.VK_FISH || doing == SimKernel.VK_LAND) ticks[1]++;
                    if (doing == SimKernel.VK_FISH) { int w = (int)run.k.tribeHome[SimKernel.ONWAY_AT + j] - 1; if (nn.waysAfloat.Contains(w)) afloat++; if (there && !at.Add((int)run.k.tribeHome[SimKernel.FISHER_AT + j]) && run.k.tribeHome[SimKernel.FISHER_AT + j] != 0.0) doubled++; if (w < 0 && d.world.WaterOver(At(j), out float ws) && ws - d.world.HeightP(At(j)) > 0.12f && !nn.DeckAt(At(j), out _)) { soaked++; wade.TryGetValue(j, out int wn); wade[j] = ++wn; if (wn == 60) { int f = SimKernel.FISH_AT + ((int)run.k.tribeHome[SimKernel.FISHER_AT + j] - 1) * SimKernel.FS; var to = EvoPlanet.ToUnity(new Vector3((float)run.k.tribeHome[SimKernel.VA_AT + j * SimKernel.VS], (float)run.k.tribeHome[SimKernel.VA_AT + j * SimKernel.VS + 1], (float)run.k.tribeHome[SimKernel.VA_AT + j * SimKernel.VS + 2])); int t = nn.ways.Select((q, z) => (z, (q.p - to.normalized * d.world.BaseR).magnitude)).OrderBy(q => q.Item2).First().z; int ft = t; while (nn.ways[ft].to >= 0) ft = nn.ways[ft].to; Debug.Log($"[TW]   wading long: #{run.k.ids[j]}, {(At(j) - home).magnitude:F1} m from home, {(At(j) - nn.ways[ft].p).magnitude:F1} m from the foot, foot {(nn.ways[ft].p - home).magnitude:F1} m from home, speed {run.k.last_spd[j]:F3}, own top {run.k.stats[j * SimKernel.NS + 1]:F2} swims {run.k.stats[j * SimKernel.NS + 10]:F2}, boat {(f >= 0 ? run.k.tribeHome[f + SimKernel.F_BOAT] : -1)}, there {there}"); } } else wade.Remove(j); }
                }
            }
            bool Drawn(int j)
            {   // (a kind that has split off while the sim ran ahead has no body made for it here)
                var an = d.GetType().GetField("animals", NP | System.Reflection.BindingFlags.Public).GetValue(d) as List<AnimalState>; var cr = d.GetType().GetField("creatures", NP | System.Reflection.BindingFlags.Public).GetValue(d); int id = (int)run.k.ids[j], ix = an.FindIndex(x => x.id == id);
                return ix >= 0 && an[ix].species < ((Array)typeof(EvoCreatures).GetField("parts", NP).GetValue(cr)).Length;
            }
            void Follow(int j, int n) { EvoNests.builtAtOnce = false; for (int i = 0; i < n; i++) { One(); for (int z = 0; z < 2; z++) { if (i % 5 == 0) Set("carryAt", 0f); d.rig.LookAt(At(j).normalized * d.world.BaseR, 8f); Call("HomeVisuals"); d.Step(0.05f, 0.5f, true, false); System.Threading.Thread.Sleep(20); } } EvoNests.builtAtOnce = true; }
            void Look(string name, Func<int, bool> who, Vector3 see, bool boat)
            {   // someone at it, close to
                for (int j = 0; j < SimKernel.MAXN; j++) if (Mine(j) && who(j))
                {
              for (int z = 0; z < 12; z++) { System.Threading.Thread.Sleep(180); Set("carryAt", 0f); d.rig.LookAt(At(j).normalized * d.world.BaseR, 8f); Call("HomeVisuals"); d.Step(1f / 60f, 0f, true, false); } photoAsIs = true; var a = At(j); a = a.normalized * (d.world.BaseR + d.world.HeightP(a)); var o = Vector3.ProjectOnPlane(a - home, a.normalized).normalized; var s = Vector3.Cross(a.normalized, o); if (name == "62_catch_home") { Ok(nn.fishCarried > 0, "the catch shows in its jaws"); var hd = EvoPlanet.ToUnity(new Vector3((float)run.k.hdir[j * 3], (float)run.k.hdir[j * 3 + 1], (float)run.k.hdir[j * 3 + 2])); Photo("62_catch_home_c", a, hd * 2.6f + Vector3.Cross(a.normalized, hd) * 1.2f, 1.3f, 0.9f); } Photo(name, a, boat ? s * 4.4f + o * 2.6f : s * 4.6f, boat ? 1.9f : 1.6f, 0.8f); Photo(name + "_b", a, s * -3.4f - o * 4.2f, 2.6f, 0.8f); photoAsIs = false; return; }
            }
            int shift = Array.IndexOf(Environment.GetCommandLineArgs(), "-fishShift"); if (shift >= 0) for (int i = int.Parse(Environment.GetCommandLineArgs()[shift + 1]); i > 0; i--) run.Tick(); people0 = People(); double t0 = Time.realtimeSinceStartupAsDouble; int peak = 0;
            for (int day = 0; day < days; day++)
            {
                double g0 = got[0], g1 = got[1];
                for (int i = 0; i < SimPlanet.DAY; i++)
                {
                    One(); if (off) continue;
                    if (!shotBoat && (i & 7) == 0)
                    {   // the canoe to someone who can be drawn, for the photo
                        ref var k = ref run.k; int w0 = SimKernel.FISH_AT + SimKernel.F_WHO, a = (int)k.tribeHome[w0] - 1; bool Idle(int j) => !(run.k.VillagerDoing(j, out _) is SimKernel.VK_FISH);
                        if (a >= 0 && Mine(a) && !Drawn(a) && Idle(a)) for (int j = 0; j < SimKernel.MAXN; j++)
                        {
                            int f = (int)k.tribeHome[SimKernel.FISHER_AT + j] - 1; if (f < 0 || j == a || !Mine(j) || !Idle(j) || !Drawn(j)) { if (f >= 0 || j == a || !Mine(j) || !Drawn(j) || run.k.JobOf(j, you) != SimKernel.JOB_FORAGE || run.k.carry[j] > 0.0) continue; }
                            k.tribeHome[w0] = j + 1; k.tribeHome[SimKernel.FISHER_AT + j] = 1.0; k.tribeHome[SimKernel.FISHER_AT + a] = f + 1; if (f > 0) k.tribeHome[SimKernel.FISH_AT + f * SimKernel.FS + SimKernel.F_WHO] = a + 1; break;
                        }
                    }
                    if (!shotRod && (i & 7) == 0) { int j = Enumerable.Range(0, SimKernel.MAXN).FirstOrDefault(q => Mine(q) && run.k.VillagerDoing(q, out bool th) == SimKernel.VK_FISH && th && !nn.waysAfloat.Contains((int)run.k.tribeHome[SimKernel.ONWAY_AT + q] - 1)); if (j > 0) { shotRod = true; Look("60_rod", q => q == j, default, false); } }
                    if (!shotBoat && (i & 7) == 0) { int j = Enumerable.Range(0, SimKernel.MAXN).FirstOrDefault(q => Mine(q) && Drawn(q) && run.k.VillagerDoing(q, out bool th) == SimKernel.VK_FISH && !th && nn.waysAfloat.Contains((int)run.k.tribeHome[SimKernel.ONWAY_AT + q] - 1)); if (j > 0) { shotBoat = true; Follow(j, 45); Look("61_canoe", q => q == j, default, true); } }
                    if (!shotHome && (i & 3) == 0) { int j = Enumerable.Range(0, SimKernel.MAXN).FirstOrDefault(q => Mine(q) && run.k.VillagerDoing(q, out _) == SimKernel.VK_LAND && Drawn(q) && nn.OnWalk(At(q)) && run.k.last_spd[q] > 0.12); if (j > 0) { shotHome = true; Follow(j, 6); Look("62_catch_home", q => q == j, default, false); } }
                }
                int pn = People(); peak = Mathf.Max(peak, pn); if (days > 4 || day == days - 1) Debug.Log($"[TW] FISH day {day + 1}: {pn} people, fed {EvoTribes.Fed(run.k, you):F2}, foraged {got[0] - g0:F1}, fished {got[1] - g1:F1}; a forager's trip {run.k.tribeHome[SimKernel.VT_AT + you * SimKernel.VW + SimKernel.V_YIELD]:F2}, a catch {run.k.tribeHome[SimKernel.FISHY_AT]:F2}, fish {tr.fishStock:F2} of {tr.fishRoom:F0}, {tr.fishers} fishing{(tr.fishRest ? " (resting it)" : "")}, food {Stores():F0}");
            }
            double Stores() { double s = 0; ref var k = ref run.k; for (int q = 0; q < (int)k.glob[5]; q++) if (k.storeFood[q] > 0 && SimPlanet.Dist3(k.storePos[q * 3], k.storePos[q * 3 + 1], k.storePos[q * 3 + 2], k.larderX, k.larderY, k.larderZ) < 12) s += k.storeFood[q]; return s; }
            double Per(int z) => ticks[z] == 0 ? 0 : got[z] / ticks[z] * SimPlanet.DAY;
            Debug.Log($"[TW] FISHSUM {(off ? "without" : "with")}{(lean ? " on lean land" : "")}: people {people0} -> {People()} (most {peak}), fed {fedSum / samples:F3} on average, {fedLow:F2} at worst; foraged {got[0]:F0} in {trips[0]} trips, fished {got[1]:F0} in {trips[1]}; a day's work brings {Per(0):F1} foraging, {Per(1):F1} fishing; taken from the water {tr.fishCaught:F0}; {afloat} ticks in canoes, {soaked} wading to it; {Time.realtimeSinceStartupAsDouble - t0:F0} s");
            if (!off) { Ok(trips[1] > 0 && got[1] > 0, $"they fish ({trips[1]} catches)"); Ok(doubled == 0, "one to a place"); Ok(afloat > 0, "the canoes go out"); Ok(tr.fishStock > 0.1, $"the fish aren't fished out ({tr.fishStock:F2})"); Call("CarryingTick"); if (!alone) { Settle(3); var mid = p.huts[set[1 % set.Count]]; var o = Vector3.ProjectOnPlane(mid - home, mid.normalized).normalized; Photo("63_village", mid, Vector3.Cross(mid.normalized, o) * 12f - o * 5f, 5f, 0.6f); } }
            run.k.outN = outs0; for (int j = 0; j < SimKernel.MAXN; j++) if (run.k.homeBound[j] && !had.Contains(j) && j != p.Slot) run.k.homeBound[j] = false; tr.waysV = -1; Call("TownFrameAll"); Settle(2);      // (the view as it was, for what comes after)
        }
    }
}
