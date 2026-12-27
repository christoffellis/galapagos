using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Your village's fishing (TRIBAL.md section 17): the fish in the water round it, which its people catch and which
    /// come back by themselves, faster the more room there is (none at all come back quicker than the water can feed), and who
    /// fishes: foragers, more of them the better fishing pays beside foraging, none while the fish are nearly gone.</summary>
    public sealed partial class EvoTribes
    {
        const double FishPerM2 = 0.16, FishBack = 0.6;          // food in a square metre of water, and how fast it comes back (a day)
        const double FishLow = 0.25, FishRested = 0.45, FishPlenty = 0.7;         // they leave the fish alone from this low until there are this many again
        const double FishWaterR = 26.0;
        /// <summary>Where they fish, as drawn (EvoNests.Ways): the place, which way they look, whether it's a canoe's. Goes with `ways`.</summary>
        public List<(Vector3 p, Vector3 look, bool boat)> fishing;
        public double fishStock = 1.0, fishRoom, fishCaught; public int fishers; public bool fishRest;
        double fishSeason = 1.0; long fishAt = -1, fishRoomAt; readonly List<(double die, int j)> fishFrom = new List<(double, int)>();

        void FishToSim(ref SimKernel k)
        {
            int n = fishing == null ? 0 : System.Math.Min(fishing.Count, SimKernel.NFISH); var who = new Dictionary<int, Vector3>();
            for (int q = 0; q < n; q++)
            {
                int a = SimKernel.FISH_AT + q * SimKernel.FS; var (at, look, boat) = fishing[q]; Vector3 p = EvoPlanet.ToSim(at), l = EvoPlanet.ToSim(look); double pl = SimPlanet.R / p.magnitude, ll = SimPlanet.R / l.magnitude;
                for (int z = 0; z < 3; z++) { k.tribeHome[a + z] = p[z] * pl; k.tribeHome[a + SimKernel.F_LOOK + z] = l[z] * ll; }
                k.tribeHome[a + SimKernel.F_BOAT] = boat ? 1.0 : 0.0; k.tribeHome[a + SimKernel.F_WHO] = 0.0;
            }
            for (int j = 0; j < SimKernel.MAXN; j++) k.tribeHome[SimKernel.FISHER_AT + j] = 0.0;
            k.tribeHome[SimKernel.FISHN_AT] = n; fishRoomAt = 0;
        }

        /// <summary>How much fish the water round the places can hold.</summary>
        static double Room(in SimKernel k)
        {
            int n = (int)k.tribeHome[SimKernel.FISHN_AT], wet = 0, all = 0; double x = 0, y = 0, z = 0;
            for (int q = 0; q < n; q++) { int a = SimKernel.FISH_AT + q * SimKernel.FS; x += k.tribeHome[a]; y += k.tribeHome[a + 1]; z += k.tribeHome[a + 2]; }
            double l = SimPlanet.R / System.Math.Max(1e-9, System.Math.Sqrt(x * x + y * y + z * z)); x *= l; y *= l; z *= l;
            for (double e = -FishWaterR; e <= FishWaterR; e += 2.0) for (double o = -FishWaterR; o <= FishWaterR; o += 2.0)
            {
                if (e * e + o * o > FishWaterR * FishWaterR) continue; SimPlanet.OffsetPoint(x, y, z, e, o, out double px, out double py, out double pz);
                all++; if (k.wsd[SimPlanet.CellOf(px, py, pz, SimKernel.NWW)] > 0f) wet++;
            }
            return wet * 4.0 * FishPerM2;
        }

        /// <summary>Is it at its place with its line in? It lands that catch before it does anything else.</summary>
        static bool Catching(in SimKernel k, int j) => k.tribeHome[SimKernel.FISHER_AT + j] != 0.0 && k.VillagerDoing(j, out bool there) == SimKernel.VK_FISH && there;

        /// <summary>Every VillageEvery ticks, for your village: the fish, and who's to catch them.</summary>
        void Fish(ref SimKernel k, long tick)
        {
            int n = (int)k.tribeHome[SimKernel.FISHN_AT]; const int you = SimKernel.VIL_PLAYER; double dt = fishAt < 0 ? 0.0 : System.Math.Min(100.0, tick - fishAt) / SimPlanet.DAY; fishAt = tick;
            fishStock = System.Math.Min(1.0, fishStock + FishBack * System.Math.Max(0.08, fishStock) * (1.0 - fishStock) * dt);
            if (n == 0) { fishers = 0; k.tribeHome[SimKernel.FISHY_AT] = 0.0; return; }
            if (tick >= fishRoomAt) { fishRoom = Room(k); fishRoomAt = tick + SimPlanet.DAY; }
            double pays = k.tribeHome[SimKernel.FISHY_AT], took = 0.0;
            for (int q = 0; q < n; q++)
            {
                int a = SimKernel.FISH_AT + q * SimKernel.FS, j = (int)k.tribeHome[a + SimKernel.F_WHO] - 1; bool boat = k.tribeHome[a + SimKernel.F_BOAT] != 0.0;
                if (j >= 0 && k.alive[j] && k.VillageOf(j) == you && k.VillagerDoing(j, out bool there) == SimKernel.VK_FISH && there) took += SimKernel.CatchOf(boat) * pays * VillageEvery / SimKernel.FishFor(boat);
            }
            fishCaught += took; fishStock = System.Math.Max(0.0, fishStock - took / System.Math.Max(10.0, fishRoom));
            pays = System.Math.Min(1.0, 1.25 * fishStock) * (0.75 + 0.25 * fishSeason); k.tribeHome[SimKernel.FISHY_AT] = pays;
            if (fishStock < FishLow) fishRest = true; else if (fishStock > FishRested) fishRest = false;
            // who: those at it keep their places; then foragers by their own die
            fishFrom.Clear(); int foragers = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j] || k.VillageOf(j) != you || (k.JobOf(j, you) != SimKernel.JOB_FORAGE && !Catching(k, j))) { k.tribeHome[SimKernel.FISHER_AT + j] = 0.0; continue; }
                foragers++; fishFrom.Add((SimKernel.VHash(k.ids[j], 21) - (k.tribeHome[SimKernel.FISHER_AT + j] != 0.0 ? 1.0 : 0.0), j));
            }
            fishFrom.Sort((p, q) => p.die != q.die ? p.die.CompareTo(q.die) : p.j.CompareTo(q.j));
            double share = System.Math.Max(0.15, System.Math.Min(0.75, 0.45 + 1.2 * (pays - k.tribeHome[At(you, SimKernel.V_YIELD)])));
            int most = (int)System.Math.Ceiling(n * System.Math.Max(0.0, System.Math.Min(1.0, (fishStock - FishLow) / (FishPlenty - FishLow))));      // (fewer go as the fish get fewer)
            int want = fishRest ? 0 : System.Math.Min(most, (int)System.Math.Round(foragers * share)); fishers = System.Math.Min(want, fishFrom.Count);
            for (int q = 0; q < fishFrom.Count; q++)
            {
                int j = fishFrom[q].j, o = SimKernel.FISHER_AT + j; if (q >= want) { if (!Catching(k, j)) k.tribeHome[o] = 0.0; continue; } if (k.tribeHome[o] != 0.0) continue;
                for (int f = 0; f < n; f++)
                {   // the first place that's free (whoever had it has left it)
                    int w = SimKernel.FISH_AT + f * SimKernel.FS + SimKernel.F_WHO, had = (int)k.tribeHome[w] - 1;
                    if (had >= 0 && k.alive[had] && k.VillageOf(had) == you && (k.tribeHome[SimKernel.FISHER_AT + had] == f + 1 || k.VillagerDoing(had, out _) == SimKernel.VK_FISH)) continue;
                    k.tribeHome[w] = j + 1; k.tribeHome[o] = f + 1; break;
                }
            }
        }
    }
}
