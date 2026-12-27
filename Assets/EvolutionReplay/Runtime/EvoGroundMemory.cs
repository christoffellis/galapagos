using System;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Planet: what the ground remembers of the animals: where they walk (worn trails along their routes),
    /// where they dig in (burrow mounds), and where they nest (a nesting ground: trampled, bedded, strewn with shell; it
    /// fades over most of a year, so a place used again and again stays marked). A fading tally per water-map cell (about 2 units), fed from the replay's
    /// snapshots as playback moves on; jumping around the timeline rebuilds it from the recent past.</summary>
    public sealed class EvoGroundMemory
    {
        readonly ReplayData data;
        readonly int N;
        readonly float[] walk, dig, walkT, digT;       // value and the tick it was last updated (decay is applied lazily)
        readonly float[] nest, nestT;
        public float nestWindow = 9000f;                // how long a nesting ground lasts once it's no longer used
        float nestUpTo = float.NegativeInfinity;        // nests laid up to this tick are counted
        public float window = 3000f;                    // how long a trail lasts without traffic (ticks, e-folding)
        const float SampleEvery = 50f;                  // ticks between the snapshots read
        float lastTick = float.NegativeInfinity;
        // the player's home (live play, set by EvoReplayDirector): the ground round it reads as a well-used nesting ground
        // from the day it's made (trampled, bedded), out to homeR, before any nest is laid there
        public bool homeOn; public Vector3 homeP; public float homeR = 5f;
        // the village's walkways (live play, set by EvoReplayDirector.CampPaths): curving paths as short segments (a, b,
        // w the half width, m) and open clearings (p, r) round the busy spots; the ground cover reads both as trodden earth
        /// <summary>How many of `paths`, the first ones, you laid yourself.</summary>
        public int ownPaths;
        public readonly System.Collections.Generic.List<(Vector3 a, Vector3 b, float w)> paths = new System.Collections.Generic.List<(Vector3, Vector3, float)>();
        public readonly System.Collections.Generic.List<(Vector3 p, float r)> clearings = new System.Collections.Generic.List<(Vector3, float)>();
        /// <summary>A walkway's traffic inside it; it frays out over PathFray (m) past its edge.</summary>
        public const float PathTraffic = 24f, PathFray = 0.8f;

        public EvoGroundMemory(ReplayData data)
        {
            this.data = data; N = data.waterNW;
            int n = 6 * N * N;
            walk = new float[n]; dig = new float[n]; walkT = new float[n]; digT = new float[n];
            nest = new float[n]; nestT = new float[n];
        }

        static float Decayed(float v, float since, float window) => v * Mathf.Exp(-Mathf.Max(0f, since) / window);

        public void Update(float tick)
        {
            if (!data.IsPlanet) return;
            float from = lastTick;
            if (tick < lastTick - 1f || tick - lastTick > 2f * window)
            {
                Array.Clear(walk, 0, walk.Length); Array.Clear(dig, 0, dig.Length);
                from = Mathf.Max(data.FirstTick, tick - 1.5f * window);
            }
            UpdateNests(tick);
            for (float t = (Mathf.Floor(from / SampleEvery) + 1) * SampleEvery; t <= tick; t += SampleEvery)
            {
                var s = data.Snap(Mathf.RoundToInt((t - data.FirstTick) / data.every));
                if (s == null || s.px == null) continue;
                for (int k = 0; k < s.n; k++)
                {
                    if ((s.flags[k] & 1) != 0) continue;                           // fliers leave no trail
                    int c = EvoPlanet.CellOf(new Vector3(s.px[k], s.py[k], s.pz[k]) / 32767f, N);
                    walk[c] = Decayed(walk[c], t - walkT[c], window) + 1f; walkT[c] = t;
                    if ((s.flags[k] & 8) != 0) { dig[c] = Decayed(dig[c], t - digT[c], window * 3f) + 1f; digT[c] = t; }
                }
            }
            lastTick = tick;
        }

        /// <summary>Animal visits remembered at a point (samples every 50 ticks, fading): about 3 = an animal passed
        /// recently, 15+ = a well-used route.</summary>
        public float Traffic(Vector3 pU, float tick)
        {
            int c = EvoPlanet.CellOf(EvoPlanet.ToSim(pU), N);
            float v = Decayed(walk[c], tick - walkT[c], window);
            float edge = 1e5f;   // signed distance to the walkways' edge (< 0 inside)
            for (int q = 0; q < paths.Count; q++) edge = Mathf.Min(edge, SegDist(pU, paths[q].a, paths[q].b) - paths[q].w);
            for (int q = 0; q < clearings.Count; q++) edge = Mathf.Min(edge, (pU - clearings[q].p).magnitude - clearings[q].r);
            if (edge < PathFray) v = Mathf.Max(v, PathTraffic * Mathf.Clamp01(1f - edge / PathFray));
            return v;
        }

        static float SegDist(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a; float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return (p - (a + ab * t)).magnitude;
        }

        /// <summary>Nests laid by the tick (they're kept in laying order): each marks its spot and a ring round it.</summary>
        void UpdateNests(float tick)
        {
            var ns = data.nests;
            if (tick < nestUpTo - 1f || tick - nestUpTo > 2f * nestWindow)
            {
                Array.Clear(nest, 0, nest.Length);
                nestUpTo = tick - 1.5f * nestWindow;
            }
            // newest first, back to the last one counted (and nothing laid after the playhead)
            int hi = ns.Count - 1;
            while (hi >= 0 && ns[hi].laid > tick) hi--;
            for (int q = hi; q >= 0 && ns[q].laid > nestUpTo; q--)
            {
                var nl = ns[q];
                if (nl.type == 3) continue;                                     // tree nests: up in the crown, not on the ground
                Mark(nl.p, 1f, nl.laid);
                // a ring round it: the trampled, bedded ground a nest makes
                EvoPlanet.Frame(nl.p, out var east, out var north, out _);
                for (int k = 0; k < 6; k++)
                {
                    float a = k / 6f * Mathf.PI * 2f;
                    Mark(nl.p + (east * Mathf.Cos(a) + north * Mathf.Sin(a)) * 2.6f, 0.5f, nl.laid);
                }
            }
            if (hi >= 0) nestUpTo = Mathf.Max(nestUpTo, ns[hi].laid);
        }

        void Mark(Vector3 pU, float w, float t)
        {
            int c = EvoPlanet.CellOf(EvoPlanet.ToSim(pU), N);
            nest[c] = Decayed(nest[c], t - nestT[c], nestWindow) + w; nestT[c] = Mathf.Max(nestT[c], t);
        }

        /// <summary>How nest-rich the ground is here: about 1 = a nest was here lately, 4+ = a nesting ground.</summary>
        public float Nesting(Vector3 pU, float tick)
        {
            int c = EvoPlanet.CellOf(EvoPlanet.ToSim(pU), N);
            float v = Decayed(nest[c], tick - nestT[c], nestWindow);
            if (homeOn)
            {
                float d = (pU - homeP).magnitude;
                if (d < homeR) v = Mathf.Max(v, 0.5f + 5f * (1f - d / homeR));
            }
            return v;
        }

        /// <summary>How much digging went on here (burrowed animals), fading slowly.</summary>
        public float Digging(Vector3 pU, float tick)
        {
            int c = EvoPlanet.CellOf(EvoPlanet.ToSim(pU), N);
            return Decayed(dig[c], tick - digT[c], window * 3f);
        }
    }
}
