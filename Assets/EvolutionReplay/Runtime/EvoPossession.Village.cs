using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Village life (TRIBAL.md section 11): family huts going up round the home as your tribe's families form,
    /// and the hearth and huts handed to the sim, where the tribe keeps a day by them (SimKernel.VillageGoal: the hearth
    /// at dusk and dawn, the huts in the dark, a few at the work places by day).</summary>
    public sealed partial class EvoPossession
    {
        /// <summary>The family huts (Unity space, on the ground; their doors face home) and when each went up.</summary>
        public readonly List<Vector3> huts = new List<Vector3>();
        public readonly List<float> hutMadeAt = new List<float>();
        /// <summary>How many families there are now (by whose hut they sleep in: SimKernel.VillageKey) and how many huts
        /// they want: one for every FamiliesPerHut, up to HutMax.</summary>
        public int Families { get; private set; }
        public int HutsWanted { get; private set; }
        public const int HutMax = 8;                   // (SimKernel.NHUT is the sim's limit)
        public const float HutSize = 1.6f;              // its footprint for spacing (the model's radius is 1.35 m)
        const int FamiliesPerHut = 2;
        const float HutEvery = 3f;                      // seconds between huts going up (the tribe builds them itself)
        static readonly float[] HutRings = { 7.5f, 10f, 12.5f, 15f };
        readonly HashSet<long> familyKeys = new HashSet<long>();
        float hutNextAt;

        /// <summary>Twice a second (with CapacityTick): count the families, raise a hut when they want one, and give the
        /// sim the hearth and the huts.</summary>
        void VillageTick(SimRun run)
        {
            ref var k = ref run.k;
            if (hearthOn)
            {
                var hs = EvoPlanet.ToSim(hearthAt);
                k.hearthOn = true; k.campPts[SimKernel.HEARTH_AT] = hs.x; k.campPts[SimKernel.HEARTH_AT + 1] = hs.y; k.campPts[SimKernel.HEARTH_AT + 2] = hs.z;
            }
            else k.hearthOn = false;
            familyKeys.Clear();
            int bound = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j] || !k.homeBound[j]) continue;
                bound++;
                if (k.outN == 0 || k.ids[j] % (k.outN + 1) == 0) familyKeys.Add(k.VillageKey(j));
            }
            Families = familyKeys.Count;
            bool village = k.homeOn && (unlockAll || (tribes != null && tribes.PlayerTribe));
            HutsWanted = village && bound >= 3 ? Mathf.Clamp((Families + FamiliesPerHut - 1) / FamiliesPerHut, 1, HutMax) : 0;
            if (huts.Count < HutsWanted && Time.realtimeSinceStartup >= hutNextAt)
            {
                var homeU = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
                if (HutSpot(run, homeU, out var p))
                {
                    huts.Add(p); hutMadeAt.Add(Time.realtimeSinceStartup);
                    wallVersion++;                                     // (the walkways and clearings are redone)
                    if (huts.Count == 1) notice = "Your families are building huts round the home";
                }
                hutNextAt = Time.realtimeSinceStartup + HutEvery;
            }
            HutsToSim(run);
        }

        void HutsToSim(SimRun run)
        {
            ref var k = ref run.k;
            int n = Mathf.Min(huts.Count, SimKernel.NHUT);
            for (int q = 0; q < n; q++)
            {
                var sp = EvoPlanet.ToSim(huts[q]);
                k.campPts[SimKernel.HUT_AT + q * 3] = sp.x; k.campPts[SimKernel.HUT_AT + q * 3 + 1] = sp.y; k.campPts[SimKernel.HUT_AT + q * 3 + 2] = sp.z;
            }
            k.hutN = n;
        }

        /// <summary>Where the next hut goes: on a ring round the home (the nearest ring with room first), clear of the
        /// camp's buildings, the other huts, the outposts and water.</summary>
        bool HutSpot(SimRun run, Vector3 homeU, out Vector3 p)
        {
            ref var k = ref run.k;
            EvoPlanet.Frame(homeU, out var f, out var s, out _);
            float R = homeU.magnitude;
            foreach (float ring in HutRings)
                for (int q = 0; q < 24; q++)
                {
                    float a = (q * 137.508f + huts.Count * 53f) * Mathf.Deg2Rad;
                    p = (homeU + (f * Mathf.Cos(a) + s * Mathf.Sin(a)) * ring).normalized * R;
                    if (Crowded(p, HutSize, -1) != null || Crowded((p + (homeU - p).normalized * 2.6f).normalized * R, 0.7f, -1) != null) continue;      // (nor with something across its door)
                    bool bad = false;
                    foreach (var h in huts) if ((h - p).magnitude < 2f * HutSize + 0.9f) { bad = true; break; }
                    foreach (var o in outposts) if ((o - p).magnitude < OutpostSize + HutSize + 2f) { bad = true; break; }
                    if (bad) continue;
                    var sp = EvoPlanet.ToSim(p);
                    if (k.wsd[SimPlanet.CellOf(sp.x, sp.y, sp.z, SimKernel.NWW)] > 0f) continue;
                    return true;
                }
            p = default;
            return false;
        }

        /// <summary>The home moved (Rally): the huts are left behind; new ones go up round the new home.</summary>
        void HutsFollowHome(SimRun run, Vector3 homeU)
        {
            for (int q = huts.Count - 1; q >= 0; q--)
                if ((huts[q] - homeU).magnitude > HutRings[HutRings.Length - 1] + 3f) { huts.RemoveAt(q); hutMadeAt.RemoveAt(q); if (q < hutFace.Count) hutFace.RemoveAt(q); if (q < hutStyle.Count) hutStyle.RemoveAt(q); if (q < hutDesign.Count) hutDesign.RemoveAt(q); }
            HutsToSim(run);
        }

        public bool NearHutPublic(Vector3 here, float size) => NearHut(here, size);

        /// <summary>A hut stands within `size` + its own of `here` (for Crowded).</summary>
        bool NearHut(Vector3 here, float size)
        {
            foreach (var h in huts) if ((h - here).magnitude < size + HutSize) return true;
            return false;
        }
    }
}
