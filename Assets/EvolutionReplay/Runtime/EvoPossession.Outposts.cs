using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    public sealed partial class EvoPossession
    {
        // ------------------------------------------------------------ outposts: secondary nests, and the tribe's capacity
        // An outpost (Tribe group of the build menu) is a second nest out from home: your tribe spreads over its nests (each
        // member belongs to one, SimKernel.HomeOf), drifting back to and laying at its own. Each raises how many your tribe
        // can hold (TribeCap); past that its young are born free (SimKernel.homeFull) and a rally binds no more.
        // So you can't outgrow the neighbours: a tribe of 8 per outpost (up to NOUT), each well out from home and the others,
        // and none near a neighbouring tribe's land. At most BaseCap + 3 x OutpostCap = 40 strong, as big as a neighbour gets
        // (EvoTribes.MaxPop).

        public readonly List<Vector3> outposts = new List<Vector3>();
        public readonly List<float> outpostMadeAt = new List<float>();
        public const int BaseCap = 22, OutpostCap = 6, PopPerOutpost = 8;
        public const float OutpostMin = 25f, OutpostMax = 90f, OutpostFromTribe = 50f, WeirReach = 60f, OutpostSize = 2.6f;
        /// <summary>How many your tribe can hold now.</summary>
        public int TribeCap => BaseCap + OutpostCap * outposts.Count;
        /// <summary>How many are bound to your home now (counted twice a second).</summary>
        public int TribePop { get; private set; }
        float popCountAt;

        /// <summary>Twice a second: count the tribe, and tell the sim whether it's full.</summary>
        void CapacityTick(SimRun run)
        {
            if (Time.realtimeSinceStartup < popCountAt) return;
            popCountAt = Time.realtimeSinceStartup + 0.5f;
            ref var k = ref run.k;
            int n = 0, old = 0;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.homeBound[j]) { n++; if (tribes.PlayerTribe && k.age[j] >= SimKernel.ELDER) old++; }
            TribePop = n;
            k.homeFull = n - old >= TribeCap;       // (a tribe's elders make room for its children, or a village all of an age would go all at once)
            VillageTick(run);
        }

        /// <summary>The distance from p to the nearest of your nests (home or outpost).</summary>
        float NearestNest(SimRun run, Vector3 p)
        {
            ref var k = ref run.k;
            float d = k.homeOn ? (p - EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ))).magnitude : 1e9f;
            foreach (var o in outposts) d = Mathf.Min(d, (p - o).magnitude);
            return d;
        }

        /// <summary>Why an outpost can't go at `here` (null: it can).</summary>
        string OutpostWhyNot(SimRun run, Vector3 here, double dHome, bool wet)
        {
            ref var k = ref run.k;
            if (!k.homeOn) return "Make a home first";
            int allowed = unlockAll ? SimKernel.NOUT : Mathf.Min(SimKernel.NOUT, TribePop / PopPerOutpost);   // (F9/F10 testing: no tribe size needed)
            if (outposts.Count >= SimKernel.NOUT) return $"{SimKernel.NOUT} outposts at most";
            if (outposts.Count >= allowed) return $"Grow your tribe to {(outposts.Count + 1) * PopPerOutpost} for {(outposts.Count == 0 ? "an" : "another")} outpost (it's {TribePop})";
            if (dHome < OutpostMin) return $"Too close to your home: at least {OutpostMin:0} m out";
            if (dHome > OutpostMax) return $"Only within {OutpostMax:0} m of your home";
            foreach (var o in outposts) if ((o - here).magnitude < OutpostMin) return "Too close to your other outpost";
            if (wet) return "Too wet here";
            foreach (var t in tribes.tribes)
            {
                if (t.pop == 0) continue;
                var th = EvoPlanet.ToUnity(new Vector3((float)t.hx, (float)t.hy, (float)t.hz));
                float land = Mathf.Min(28f, 12f + 0.6f * t.pop);
                if ((th - here).magnitude < Mathf.Max(OutpostFromTribe, land + 15f)) return "Too near a neighbouring tribe's land";
            }
            string near = Crowded(here, OutpostSize, -1);
            return near != null ? "Too close to " + near : null;
        }

        void BuildOutpost(SimRun run)
        {
            ref var k = ref run.k;
            if (outposts.Count >= SimKernel.NOUT) return;
            int q = outposts.Count;
            outposts.Add(campGatherAt); outpostMadeAt.Add(Time.realtimeSinceStartup);
            k.campPts[SimKernel.OUT_AT + q * 3] = k.pos[slot * 3]; k.campPts[SimKernel.OUT_AT + q * 3 + 1] = k.pos[slot * 3 + 1]; k.campPts[SimKernel.OUT_AT + q * 3 + 2] = k.pos[slot * 3 + 2];
            k.outN = outposts.Count;
            k.homeFull = TribePop >= TribeCap;
            wallVersion++;
            notice = $"An outpost: some of your tribe will live here. Your tribe can be {TribeCap} strong";
        }

        // ------------------------------------------------------------ the nest's page of the radial menu
        /// <summary>Standing in the nest (the menu opened here starts on the nest's page).</summary>
        bool NestHere(SimRun run)
        {
            if (run == null || slot < 0) return false;
            ref var k = ref run.k;
            return k.homeOn && SimPlanet.Dist3(k.pos[slot * 3], k.pos[slot * 3 + 1], k.pos[slot * 3 + 2], k.homeX, k.homeY, k.homeZ) < NestAt;
        }

        static readonly EvoIcons.Icon[] NestIcons = { EvoIcons.Icon.TownEdit, EvoIcons.Icon.BuildWorkshop };
        static readonly string[] NestAbout = { "move buildings, lay paths, fell trees",
                                               "work what your tribe has thrown into the nest, and find out what it can become" };
    }
}
