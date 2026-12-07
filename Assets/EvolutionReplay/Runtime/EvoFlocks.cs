using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Planet: flocks that keep the sky and the waters from feeling empty. Gliders wheel over the ground; in
    /// the water each habitat has its own fish (EvoWorld.WaterAt): the open ocean, the lagoons (lakes, the caldera lake
    /// and the warm sea shallows) and the rivers, three or more kinds each, glowing jellyfish among them.
    ///
    /// They are plain boids (separation, alignment, cohesion, a little wander and a loose tether to the camera's target),
    /// simulated only round the camera: a school is brought in somewhere nearby in water of its kind, and dropped once it
    /// is left behind or the camera pulls back, so only the close ones ever cost anything. They never touch the sim.
    /// Each kind is a lineage that changes by mutation alone: every generation (a few days) its colour, size, speed and
    /// flocking take a small seeded random step (within the kind's own look), so a run looks the same on every viewing.</summary>
    public sealed class EvoFlocks
    {
        const float GenTicks = EvoLighting.DayTicks * 3f;
        const int GenCount = 9;      // shade, size, aspect, fins, speed, tight, extra, school size, height/depth band (all 0..1)
        const float Fade = 1.5f;                                  // seconds for a boid to fade in or out
        static readonly int[] Ramps = { 39, 44, 49, 54, 59 };     // gliders: teal, blue, purple, pink, magenta (5-entry ramps)

        enum Hab { Air, Ocean, Lagoon, River }
        enum Body { Glider, Drifter, Dart, Ray, Jelly, Disc, Lure, Minnow, Eel, Loach }

        /// <summary>A kind of flock: where it lives, how it is built and how it moves.</summary>
        sealed class Kind
        {
            public string name; public Body body; public Hab hab; public int seed;
            public int nMin, nMax; public float box, absent;          // school size, how far round the camera, odds none is about
            public float spLo, spHi, reach, dLo, dHi;                 // speed (m/s), neighbour radius, depth band below the surface
            public bool bottom;                                       // hugs the bed
            public int ramp, ramp2;                                   // palette ramps (first of five) for body and accent
            public float size = 1f, glow;                             // glow: lit parts (jellies, lures) shine brighter at night too
        }

        static readonly Kind[] Kinds =
        {
            new Kind { name = "glider",          body = Body.Glider,  hab = Hab.Air,    seed = 101,  nMin = 4,  nMax = 11, box = 30, absent = 0.5f },
            new Kind { name = "glider",          body = Body.Glider,  hab = Hab.Air,    seed = 202,  nMin = 4,  nMax = 11, box = 30, absent = 0.5f },
            // the open ocean
            new Kind { name = "sail drifters",   body = Body.Drifter, hab = Hab.Ocean,  seed = 303,  nMin = 8,  nMax = 26, box = 18, absent = 0.3f,  spLo = 0.8f, spHi = 2f,   reach = 1.5f, dLo = 0.1f,  dHi = 2.2f, ramp = 39, ramp2 = 49 },
            new Kind { name = "needle darts",    body = Body.Dart,    hab = Hab.Ocean,  seed = 404,  nMin = 16, nMax = 40, box = 18, absent = 0.35f, spLo = 1.8f, spHi = 3.2f, reach = 1.0f, dLo = 0.2f,  dHi = 1.6f, ramp = 44, ramp2 = 5 },
            new Kind { name = "veil rays",       body = Body.Ray,     hab = Hab.Ocean,  seed = 505,  nMin = 1,  nMax = 4,  box = 20, absent = 0.5f,  spLo = 0.6f, spHi = 1.2f, reach = 4f,   dLo = 0.5f,  dHi = 2.0f, ramp = 49, ramp2 = 39 },
            new Kind { name = "moon bells",      body = Body.Jelly,   hab = Hab.Ocean,  seed = 606,  nMin = 5,  nMax = 14, box = 16, absent = 0.4f,  spLo = 0.1f, spHi = 0.35f, reach = 2.5f, dLo = 0.15f, dHi = 1.0f, ramp = 44, ramp2 = 39, glow = 0.8f },
            // lagoons: lakes, the caldera lake and the warm sea shallows
            new Kind { name = "sun discs",       body = Body.Disc,    hab = Hab.Lagoon, seed = 707,  nMin = 3,  nMax = 9,  box = 12, absent = 0.2f,  spLo = 0.5f, spHi = 1.2f, reach = 2f,   dLo = 0.15f, dHi = 1.0f, ramp = 14, ramp2 = 59 },
            new Kind { name = "lantern pips",    body = Body.Lure,    hab = Hab.Lagoon, seed = 808,  nMin = 6,  nMax = 16, box = 12, absent = 0.25f, spLo = 0.6f, spHi = 1.4f, reach = 1.2f, dLo = 0.2f,  dHi = 1.2f, ramp = 49, ramp2 = 39, glow = 1f },
            new Kind { name = "rose jellies",    body = Body.Jelly,   hab = Hab.Lagoon, seed = 909,  nMin = 6,  nMax = 18, box = 12, absent = 0.35f, spLo = 0.08f, spHi = 0.25f, reach = 2f, dLo = 0.15f, dHi = 0.8f, ramp = 54, ramp2 = 59, glow = 0.9f, size = 0.7f },
            // rivers
            new Kind { name = "glint minnows",   body = Body.Minnow,  hab = Hab.River,  seed = 1001, nMin = 12, nMax = 30, box = 10, absent = 0.2f,  spLo = 1.2f, spHi = 2.4f, reach = 0.8f, dLo = 0.08f, dHi = 0.5f, ramp = 34, ramp2 = 5 },
            new Kind { name = "stripe eels",     body = Body.Eel,     hab = Hab.River,  seed = 1102, nMin = 1,  nMax = 4,  box = 10, absent = 0.4f,  spLo = 0.5f, spHi = 1.1f, reach = 2f,   dLo = 0.15f, dHi = 0.6f, ramp = 24, ramp2 = 14 },
            new Kind { name = "whisker loaches", body = Body.Loach,   hab = Hab.River,  seed = 1203, nMin = 2,  nMax = 6,  box = 10, absent = 0.3f,  spLo = 0.25f, spHi = 0.6f, reach = 1.5f, bottom = true, ramp = 19, ramp2 = 24 },
        };

        sealed class Flock
        {
            public Kind kind; public int n;
            public Vector3[] p, v; public float[] ph, vis;
            public bool live; public float wait;
            public int gen = -1; public readonly float[] g = new float[GenCount];
            public Mesh body, wingL, wingR, seg;
            public RenderParams rp;
            public readonly List<Matrix4x4> mb = new List<Matrix4x4>(), ml = new List<Matrix4x4>(), mr = new List<Matrix4x4>(), ms = new List<Matrix4x4>();
            public bool Sea => kind.hab != Hab.Air;
        }

        readonly ReplayData data;
        readonly EvoWorld world;
        readonly Flock[] flocks;
        readonly System.Random rng = new System.Random(77);
        public float showBelow = 110f;          // gliders
        public float waterShowBelow = 70f;      // fish: small, so only when the camera is close
        int frame;
        /// <summary>Stills (editor shot tools): every school is about, and shown at once (no fading, no time passing).</summary>
        public static bool Stills;

        public EvoFlocks(ReplayData data, EvoWorld world, Material mat)
        {
            this.data = data; this.world = world;
            flocks = new Flock[Kinds.Length];
            for (int i = 0; i < Kinds.Length; i++) flocks[i] = Make(Kinds[i], mat);
        }

        static Flock Make(Kind kd, Material mat)
        {
            bool sea = kd.hab != Hab.Air;
            return new Flock
            {
                kind = kd,
                p = new Vector3[kd.nMax], v = new Vector3[kd.nMax], ph = new float[kd.nMax], vis = new float[kd.nMax],
                rp = new RenderParams(mat) { shadowCastingMode = sea ? ShadowCastingMode.Off : ShadowCastingMode.On, receiveShadows = false,
                                             worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) },
            };
        }

        public void Draw(Vector3 target, float camDistance, float tick, bool draw)
        {
            if (!data.IsPlanet || !draw) return;
            frame++;
            float dt = Stills ? 1f / 30f : Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float day = data.planet.Daylight(target, tick);
            foreach (var f in flocks)
            {
                float show = f.Sea ? waterShowBelow : showBelow;
                if (camDistance > show) { f.live = false; f.wait = 0.5f; continue; }   // pulled back: drop them (a new school comes when close again)
                float zoom = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(show * 0.7f, show, camDistance));   // shrink away when zooming out
                Evolve(f, tick);
                Step(f, target, tick, dt, f.Sea || day > 0.06f, zoom, day);   // gliders roost at night (fireflies have the dark)
                if (f.mb.Count == 0) continue;
                Graphics.RenderMeshInstanced(f.rp, f.body, 0, f.mb);
                if (f.ml.Count > 0) { Graphics.RenderMeshInstanced(f.rp, f.wingL, 0, f.ml); Graphics.RenderMeshInstanced(f.rp, f.wingR, 0, f.mr); }
                if (f.ms.Count > 0) Graphics.RenderMeshInstanced(f.rp, f.seg, 0, f.ms);
            }
        }

        // ------------------------------------------------------------ lineage: a seeded random walk, one step a generation
        void Evolve(Flock f, float tick)
        {
            int gen = Mathf.Max(0, Mathf.FloorToInt(tick / GenTicks));
            if (gen == f.gen) return;
            var r = new System.Random(f.kind.seed);
            for (int k = 0; k < GenCount; k++) f.g[k] = (float)r.NextDouble();       // founder
            for (int s = 0; s < gen; s++)
                for (int k = 0; k < GenCount; k++)
                {
                    float d = ((float)(r.NextDouble() + r.NextDouble() + r.NextDouble()) - 1.5f) * 0.07f;   // small, roughly normal
                    f.g[k] = k == 0 ? Mathf.Repeat(f.g[k] + d * 0.5f, 1f) : Mathf.PingPong(f.g[k] + d + 2f, 1f);
                }
            f.gen = gen;
            Kill(f.body); Kill(f.wingL); Kill(f.wingR); Kill(f.seg);
            f.wingL = f.wingR = f.seg = null;
            BuildMeshes(f);
        }

        static void Kill(Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Object.Destroy(m); else Object.DestroyImmediate(m);
        }

        void BuildMeshes(Flock f)
        {
            var g = f.g; var kd = f.kind; var r = new System.Random(kd.seed + f.gen);
            var ball = Prim.Icosphere(1).Smooth();
            var cone = Prim.Cone(4);
            var eye = EvoPalette.Ink;
            var b = new EvoWorld.MeshBuilder();
            if (kd.body == Body.Glider)
            {
                int ramp = Mathf.Min(4, (int)(g[0] * 5f));
                Color col = EvoPalette.Get(Ramps[ramp] + 2), accent = EvoPalette.Get(Ramps[(ramp + 2) % 5] + 3);
                float s = Mathf.Lerp(0.7f, 1.4f, g[1]) * 1.1f, len = Mathf.Lerp(1f, 2.2f, g[2]);
                Matrix4x4 M(Vector3 at, Vector3 euler, Vector3 scale) => Matrix4x4.TRS(at * s, Quaternion.Euler(euler), scale * s);
                b.Add(ball, M(Vector3.zero, Vector3.zero, new Vector3(0.06f, 0.05f, 0.07f * len)), col, r, 0.04f);
                b.Add(ball, M(new Vector3(0, 0.01f, 0.07f * len), Vector3.zero, Vector3.one * 0.04f), accent, r, 0.04f);
                for (int e = -1; e <= 1; e++)                                       // three eyes across the brow
                    b.Add(ball, M(new Vector3(e * 0.022f, 0.03f - Mathf.Abs(e) * 0.008f, 0.095f * len), Vector3.zero, Vector3.one * 0.011f), eye, r, 0f);
                int tails = 1 + (int)(g[6] * 2.99f);                               // trailing streamers
                for (int t = 0; t < tails; t++)
                    b.Add(cone, M(new Vector3((t - (tails - 1) * 0.5f) * 0.02f, 0, -0.06f * len), new Vector3(-90f, (t - (tails - 1) * 0.5f) * 12f, 0),
                                  new Vector3(0.012f, 0.22f * len, 0.012f)), accent, r, 0.04f);
                f.body = b.ToMesh("Evo Glider");
                float span = Mathf.Lerp(0.3f, 0.75f, g[3]), chord = Mathf.Lerp(0.16f, 0.09f, g[3]);
                Wings(f, ball, accent, r, span * s, chord * s, 0.012f * s, 18f);
                return;
            }

            // fish: the kind's own ramps; the lineage's shade gene picks within them
            int sh = (int)(g[0] * 2.99f);
            Color body = EvoPalette.Get(kd.ramp + 1 + sh), belly = EvoPalette.Get(kd.ramp + 3 + (sh > 1 ? 1 : 0)), acc = EvoPalette.Get(kd.ramp2 + 2 + sh / 2);
            float S = Mathf.Lerp(0.8f, 1.25f, g[1]) * kd.size, L = Mathf.Lerp(0.85f, 1.2f, g[2]), fin = Mathf.Lerp(0.7f, 1.3f, g[3]);
            Matrix4x4 F(Vector3 at, Vector3 euler, Vector3 scale) => Matrix4x4.TRS(at * S, Quaternion.Euler(euler), scale * S);
            void Eyes(float x, float y, float z, float rr) { for (int e = -1; e <= 1; e += 2) b.Add(ball, F(new Vector3(e * x, y, z), Vector3.zero, Vector3.one * rr), eye, r, 0f); }
            switch (kd.body)
            {
                case Body.Drifter:
                {   // the sail breaks the surface
                    S *= 1.6f;
                    float sail = Mathf.Lerp(0.04f, 0.11f, g[3]), len = Mathf.Lerp(1f, 2.2f, g[2]);
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.04f, 0.035f, 0.06f * len)), body, r, 0.04f);
                    b.Add(ball, F(new Vector3(0, 0.03f + sail * 0.5f, -0.005f), Vector3.zero, new Vector3(0.006f, sail, 0.04f * len)), acc, r, 0.04f);
                    b.Add(ball, F(new Vector3(0, 0, -0.065f * len), Vector3.zero, new Vector3(0.006f, 0.04f, 0.03f)), acc, r, 0.04f);
                    Eyes(0.026f, 0.012f, 0.045f * len, 0.01f);
                    int tendrils = (int)(g[6] * 3.99f);
                    for (int t = 0; t < tendrils; t++)
                        b.Add(cone, F(new Vector3((t - (tendrils - 1) * 0.5f) * 0.02f, -0.02f, 0.01f), new Vector3(-120f, 0, 0), new Vector3(0.008f, 0.14f, 0.008f)), body, r, 0.04f);
                    break;
                }
                case Body.Dart:
                {   // a silver needle: long and thin, a forked tail, a stripe down the side
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.018f, 0.022f, 0.09f * L)), body, r, 0.03f);
                    b.Add(ball, F(new Vector3(0, -0.006f, 0.01f), Vector3.zero, new Vector3(0.016f, 0.012f, 0.07f * L)), belly, r, 0.03f);
                    for (int e = -1; e <= 1; e += 2)
                        b.Add(ball, F(new Vector3(e * 0.013f, 0.004f, 0), Vector3.zero, new Vector3(0.006f, 0.004f, 0.075f * L)), acc, r, 0.03f);   // the stripe
                    for (int e = -1; e <= 1; e += 2)
                        b.Add(cone, F(new Vector3(0, 0, -0.08f * L), new Vector3(-90f - e * 28f, 0, 0), new Vector3(0.004f, 0.05f * fin, 0.012f)), acc, r, 0.03f);
                    b.Add(cone, F(new Vector3(0, 0.018f, -0.01f), new Vector3(-60f, 0, 0), new Vector3(0.003f, 0.03f * fin, 0.012f)), body, r, 0.03f);
                    Eyes(0.012f, 0.008f, 0.065f * L, 0.007f);
                    break;
                }
                case Body.Ray:
                {   // a broad flat body, wing-fins that beat slowly, a whip tail; the wings are their own meshes
                    S *= 2.2f;
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.07f, 0.025f, 0.11f * L)), body, r, 0.04f);
                    b.Add(ball, F(new Vector3(0, -0.008f, 0.01f), Vector3.zero, new Vector3(0.06f, 0.02f, 0.09f * L)), belly, r, 0.04f);
                    b.Add(cone, F(new Vector3(0, 0, -0.1f * L), new Vector3(-90f, 0, 0), new Vector3(0.006f, 0.3f * L, 0.006f)), acc, r, 0.04f);
                    for (int e = -1; e <= 1; e += 2)                                   // head lobes
                        b.Add(ball, F(new Vector3(e * 0.03f, 0, 0.11f * L), new Vector3(0, e * 20f, 0), new Vector3(0.012f, 0.01f, 0.035f)), acc, r, 0.04f);
                    Eyes(0.035f, 0.016f, 0.07f * L, 0.009f);
                    f.body = b.ToMesh("Evo Ray");
                    Wings(f, ball, body, r, 0.24f * fin * S, 0.16f * S, 0.012f * S, 8f);
                    return;
                }
                case Body.Jelly:
                {   // a glowing bell, a frilled rim and trailing tentacles (upright; it pulses as it drifts)
                    S *= 1.3f;
                    var bell = EvoPalette.Get(kd.ramp + 3 + (sh > 1 ? 1 : 0));                 // light bells: they shine
                    b.glow = kd.glow * 0.75f;
                    b.Add(ball, F(new Vector3(0, 0.03f, 0), Vector3.zero, new Vector3(0.07f, 0.05f, 0.07f)), bell, r, 0.04f);
                    b.glow = kd.glow;
                    b.Add(ball, F(new Vector3(0, 0.045f, 0), Vector3.zero, new Vector3(0.03f, 0.03f, 0.03f)), acc, r, 0.04f);       // the lit heart
                    int rim = 8;
                    for (int q = 0; q < rim; q++)
                    {
                        float a = q / (float)rim * Mathf.PI * 2f;
                        var at = new Vector3(Mathf.Cos(a) * 0.062f, 0.002f, Mathf.Sin(a) * 0.062f);
                        b.glow = kd.glow;
                        b.Add(ball, F(at, Vector3.zero, Vector3.one * 0.009f), acc, r, 0f);
                        b.glow = kd.glow * 0.55f;
                        float tl = Mathf.Lerp(0.12f, 0.24f, g[6]) * (0.7f + 0.6f * (float)r.NextDouble());
                        b.Add(cone, F(at * 0.8f, new Vector3(180f + Mathf.Sin(a * 3f) * 8f, 0, 0), new Vector3(0.006f, tl, 0.006f)), belly, r, 0.04f);
                    }
                    b.glow = kd.glow * 0.6f;
                    for (int q = 0; q < 4; q++)                                         // the frilly mouth arms
                        b.Add(ball, F(new Vector3(0, -0.04f, 0), new Vector3(0, q * 45f, 0), new Vector3(0.008f, 0.05f, 0.02f)), belly, r, 0.04f);
                    b.glow = 0f;
                    break;
                }
                case Body.Disc:
                {   // tall and flat as a coin, bright, with long sweeping fins above and below
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.014f, 0.06f, 0.055f * L)), body, r, 0.03f);
                    for (int e = -1; e <= 1; e += 2)                                   // bands
                        b.Add(ball, F(new Vector3(0, 0, e * 0.018f), Vector3.zero, new Vector3(0.016f, 0.055f, 0.009f)), acc, r, 0.03f);
                    b.Add(cone, F(new Vector3(0, 0.05f, -0.01f), new Vector3(-40f, 0, 0), new Vector3(0.004f, 0.09f * fin, 0.03f)), acc, r, 0.03f);
                    b.Add(cone, F(new Vector3(0, -0.05f, -0.01f), new Vector3(-140f, 0, 0), new Vector3(0.004f, 0.09f * fin, 0.03f)), acc, r, 0.03f);
                    b.Add(ball, F(new Vector3(0, 0, -0.065f * L), Vector3.zero, new Vector3(0.004f, 0.03f, 0.018f)), belly, r, 0.03f);
                    b.Add(ball, F(new Vector3(0, -0.01f, 0.05f * L), Vector3.zero, new Vector3(0.008f, 0.01f, 0.012f)), belly, r, 0.03f);   // pouting mouth
                    Eyes(0.01f, 0.018f, 0.035f * L, 0.009f);
                    break;
                }
                case Body.Lure:
                {   // a round dark pip with a stalk over its head and a glowing bead at the end
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.028f, 0.026f, 0.036f * L)), body, r, 0.03f);
                    b.Add(ball, F(new Vector3(0, 0, -0.042f * L), Vector3.zero, new Vector3(0.004f, 0.018f, 0.014f)), body, r, 0.03f);
                    b.Add(cone, F(new Vector3(0, 0.022f, 0.012f), new Vector3(35f, 0, 0), new Vector3(0.003f, 0.05f * fin, 0.003f)), body, r, 0.03f);
                    b.glow = kd.glow;
                    var tip = Quaternion.Euler(35f, 0, 0) * new Vector3(0, 0.05f * fin, 0) + new Vector3(0, 0.022f, 0.012f);
                    b.Add(ball, F(tip, Vector3.zero, Vector3.one * 0.011f), acc, r, 0f);
                    b.glow = kd.glow * 0.4f;
                    for (int e = -1; e <= 1; e += 2)                                   // a row of glowing freckles
                        for (int q = 0; q < 3; q++)
                            b.Add(ball, F(new Vector3(e * 0.024f, -0.008f, 0.015f - q * 0.015f), Vector3.zero, Vector3.one * 0.004f), acc, r, 0f);
                    b.glow = 0f;
                    Eyes(0.016f, 0.008f, 0.026f * L, 0.008f);
                    break;
                }
                case Body.Minnow:
                {   // tiny, quick, a glint down the side
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.008f, 0.01f, 0.03f * L)), body, r, 0.03f);
                    b.Add(ball, F(new Vector3(0, -0.001f, 0.002f), Vector3.zero, new Vector3(0.0085f, 0.004f, 0.022f * L)), acc, r, 0.03f);
                    b.Add(cone, F(new Vector3(0, 0, -0.026f * L), new Vector3(-90f, 0, 0), new Vector3(0.002f, 0.014f, 0.008f)), body, r, 0.03f);
                    Eyes(0.006f, 0.003f, 0.02f * L, 0.0035f);
                    break;
                }
                case Body.Eel:
                {   // a head here; the body is a chain of segments, placed each frame so it can ripple
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.022f, 0.02f, 0.04f)), body, r, 0.03f);
                    b.Add(ball, F(new Vector3(0, -0.006f, 0.012f), Vector3.zero, new Vector3(0.018f, 0.01f, 0.03f)), belly, r, 0.03f);
                    Eyes(0.014f, 0.01f, 0.022f, 0.006f);
                    f.body = b.ToMesh("Evo Eel Head");
                    b = new EvoWorld.MeshBuilder();
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.02f, 0.018f, 0.04f)), body, r, 0.03f);
                    b.Add(ball, F(new Vector3(0, 0.012f, 0), Vector3.zero, new Vector3(0.008f, 0.012f, 0.02f)), acc, r, 0.03f);   // stripe saddle
                    f.seg = b.ToMesh("Evo Eel Segment");
                    return;
                }
                case Body.Loach:
                {   // flat-bellied bottom fish with whiskers, mottled
                    b.Add(ball, F(Vector3.zero, Vector3.zero, new Vector3(0.022f, 0.016f, 0.06f * L)), body, r, 0.05f);
                    b.Add(ball, F(new Vector3(0, -0.006f, 0), Vector3.zero, new Vector3(0.024f, 0.008f, 0.055f * L)), belly, r, 0.03f);
                    for (int q = 0; q < 4; q++)
                        b.Add(ball, F(new Vector3(((q & 1) * 2 - 1) * 0.008f, 0.012f, 0.03f - q * 0.02f), Vector3.zero, Vector3.one * 0.007f), acc, r, 0.05f);   // mottles
                    for (int e = -1; e <= 1; e += 2)
                    {
                        b.Add(cone, F(new Vector3(e * 0.01f, -0.004f, 0.055f * L), new Vector3(80f, e * 35f, 0), new Vector3(0.0025f, 0.035f, 0.0025f)), acc, r, 0.03f);   // whiskers
                        b.Add(ball, F(new Vector3(e * 0.025f, -0.006f, 0.02f), new Vector3(0, e * 30f, 0), new Vector3(0.018f, 0.003f, 0.012f)), body, r, 0.03f);         // pectoral fins
                    }
                    b.Add(ball, F(new Vector3(0, 0, -0.07f * L), Vector3.zero, new Vector3(0.004f, 0.016f, 0.02f)), body, r, 0.03f);
                    Eyes(0.012f, 0.012f, 0.04f * L, 0.006f);
                    break;
                }
            }
            f.body = b.ToMesh("Evo Fish " + kd.name);
        }

        static void Wings(Flock f, Prim ball, Color col, System.Random r, float span, float chord, float thick, float sweep)
        {
            var b = new EvoWorld.MeshBuilder();
            b.Add(ball, Matrix4x4.Rotate(Quaternion.Euler(0, sweep, 0)) * Matrix4x4.TRS(new Vector3(span * 0.5f, 0, 0), Quaternion.identity, new Vector3(span * 0.5f, thick, chord * 0.5f)), col, r, 0.04f);
            f.wingR = b.ToMesh("Evo Wing R");
            b = new EvoWorld.MeshBuilder();
            b.Add(ball, Matrix4x4.Rotate(Quaternion.Euler(0, -sweep, 0)) * Matrix4x4.TRS(new Vector3(-span * 0.5f, 0, 0), Quaternion.identity, new Vector3(span * 0.5f, thick, chord * 0.5f)), col, r, 0.04f);
            f.wingL = b.ToMesh("Evo Wing L");
        }

        // ------------------------------------------------------------ where they may be
        static EvoWorld.WaterKind WaterOf(Hab h) => h == Hab.Ocean ? EvoWorld.WaterKind.Ocean : h == Hab.Lagoon ? EvoWorld.WaterKind.Lagoon : EvoWorld.WaterKind.River;
        static float MinDepth(Kind kd) => kd.hab == Hab.River ? 0.15f : kd.body == Body.Ray ? 0.5f : 0.3f;

        /// <summary>Is q fit for this flock: the right water deep enough (fish), or warm enough air (gliders)? surf / bed:
        /// the water's surface and its bed there (gliders: the ground and the water, whichever is higher, in both).</summary>
        bool Ok(Flock f, Vector3 q, out float surf, out float bed)
        {
            if (!f.Sea)
            {
                var spot = world.SpotAt(q);
                surf = bed = Mathf.Max(spot.terrain, spot.surf);
                return true;
            }
            var w = world.WaterAt(q, out surf, out bed);
            return w == WaterOf(f.kind.hab) && surf - bed >= MinDepth(f.kind);
        }

        /// <summary>Bring a flock in near the camera's target (fish anywhere round it, gliders at the edge heading inwards),
        /// faded out: it fades in as it comes. Often there is simply none about for a while.</summary>
        void Spawn(Flock f, Vector3 target, float tick, float day)
        {
            var kd = f.kind;
            f.wait = f.Sea ? 3f : 2f;                               // (no water of its kind here: look again soon)
            float absent = kd.absent * (kd.glow > 0f && day < 0.1f ? 0.4f : 1f);   // the glowing ones are about more at night
            if (!Stills && rng.NextDouble() < absent) { f.wait = 20f + 40f * (float)rng.NextDouble(); return; }
            // too cold: gliders by the weather now; water by its climate (a cold night doesn't freeze the sea)
            if (f.Sea ? EvoPlanet.MeanTemperature(target, 0f) < 0.12f : data.planet.Temperature(target, tick, data.ElevationAt(target)) < 0.1f) { f.wait = 10f; return; }
            var frame = EvoPlanet.FrameRotation(target);
            f.n = Mathf.RoundToInt(Mathf.Lerp(kd.nMin, kd.nMax, f.g[7] * (0.6f + 0.4f * (float)rng.NextDouble())));
            float spread = f.Sea ? Mathf.Clamp(kd.reach * 2f, 1f, 3f) : 6f;
            for (int k = 0; k < (f.Sea ? 24 : 16); k++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2;
                float d = Stills ? kd.box * 0.2f * (float)rng.NextDouble()
                        : f.Sea ? kd.box * (0.15f + 0.75f * Mathf.Sqrt((float)rng.NextDouble())) : kd.box * (0.7f + 0.3f * (float)rng.NextDouble());
                var c = target + frame * new Vector3(Mathf.Cos(a) * d, 0, Mathf.Sin(a) * d);
                if (!Ok(f, c, out float surf, out float bed)) continue;
                var head = frame * new Vector3(-Mathf.Cos(a + 0.5f), 0, -Mathf.Sin(a + 0.5f));
                for (int i = 0; i < f.n; i++)
                {
                    var pi = c + frame * new Vector3((float)rng.NextDouble() - 0.5f, 0, (float)rng.NextDouble() - 0.5f) * spread;
                    if (f.Sea && !Ok(f, pi, out _, out _)) pi = c;
                    f.p[i] = pi.normalized * (world.BaseR + Height(f, i, surf, bed));
                    f.v[i] = Quaternion.AngleAxis(((float)rng.NextDouble() - 0.5f) * 30f, c.normalized) * head * Mathf.Lerp(kd.spLo, kd.spHi, f.g[4]);
                    f.ph[i] = (float)rng.NextDouble() * 6.3f; f.vis[i] = 0f;
                }
                f.live = true; f.wait = 0f;
                return;
            }
        }

        static float Jit(Flock f, int i) => Mathf.Repeat(i * 0.6180339f + f.kind.seed * 0.137f, 1f) - 0.5f;   // a fixed per-boid offset

        /// <summary>How high it wants to be above BaseR. Gliders: above the ground, each lineage in its own band (from 6-20
        /// up to 20-34), drifting slowly up and down in it. Fish: below the surface, in the kind's depth band (the lineage
        /// picks how deep it goes), never deeper than the water allows; bottom fish keep to the bed.</summary>
        static float Height(Flock f, int i, float surf, float bed)
        {
            var kd = f.kind; float t = Time.realtimeSinceStartup;
            if (!f.Sea)
            {
                float lo = Mathf.Lerp(6f, 20f, f.g[8]);
                return bed + Mathf.Lerp(lo, lo + 14f, Mathf.PerlinNoise(t * 0.02f, kd.seed * 0.01f)) + Jit(f, i) * 3f;
            }
            float water = surf - bed;
            if (kd.bottom) return bed + 0.03f * kd.size;
            float deep = Mathf.Lerp(kd.dLo + (kd.dHi - kd.dLo) * 0.3f, kd.dHi, f.g[8]);
            float d = Mathf.Lerp(kd.dLo, deep, Mathf.PerlinNoise(t * 0.03f, kd.seed * 0.01f)) + Jit(f, i) * 0.15f;
            if (kd.body == Body.Jelly) d += 0.04f * Mathf.Sin(t * 0.5f + i);
            return surf - Mathf.Clamp(d, 0.06f, Mathf.Max(0.06f, water - 0.08f));
        }

        void Step(Flock f, Vector3 target, float tick, float dt, bool awake, float zoom, float day)
        {
            f.mb.Clear(); f.ml.Clear(); f.mr.Clear(); f.ms.Clear();
            var g = f.g; var kd = f.kind;
            if (!f.live)
            {
                f.wait -= dt;
                if ((f.wait > 0f && !Stills) || !awake) return;
                Spawn(f, target, tick, day);
                if (!f.live) return;
            }
            Vector3 mid = Vector3.zero;
            for (int i = 0; i < f.n; i++) mid += f.p[i];
            mid /= f.n;
            bool stay = awake && (mid - target).sqrMagnitude < 4f * kd.box * kd.box;   // left behind, or night: fade out, then go
            float shown = 0f;
            bool jelly = kd.body == Body.Jelly;
            float speed = f.Sea ? Mathf.Lerp(kd.spLo, kd.spHi, g[4]) : Mathf.Lerp(3f, 7f, g[4]);
            float tight = Mathf.Lerp(0.3f, 1.4f, g[5]) * (jelly ? 0.15f : 1f);
            float reach = (f.Sea ? kd.reach : 4f) * Mathf.Lerp(0.8f, 1.4f, g[5]), sepR = reach * 0.35f;
            float time = Time.realtimeSinceStartup;
            float boxR = kd.box;
            for (int i = 0; i < f.n; i++)
            {
                Vector3 pi = f.p[i], up = pi.normalized, sep = Vector3.zero, ali = Vector3.zero, coh = Vector3.zero;
                int nb = 0;
                for (int j = 0; j < f.n; j++)
                {
                    if (j == i) continue;
                    var d = pi - f.p[j]; float dd = d.sqrMagnitude;
                    if (dd > reach * reach) continue;
                    nb++; ali += f.v[j]; coh += f.p[j];
                    if (dd < sepR * sepR) sep += d / Mathf.Max(dd, 0.01f);
                }
                var steer = sep * (f.Sea ? 0.4f * speed : 1.5f);
                if (nb > 0) steer += (ali / nb - f.v[i]) * (jelly ? 0.1f : 1.2f) + (coh / nb - pi) * tight;
                var side = Vector3.Cross(up, f.v[i]).normalized;
                float wander = kd.body == Body.Disc || kd.body == Body.Loach ? 6f : 4f;
                steer += side * ((Mathf.PerlinNoise(time * 0.25f, i * 0.37f + kd.seed) - 0.5f) * wander * speed);   // wander
                var home = target - pi; float hd = home.magnitude;
                if (hd > boxR) steer += home / hd * (hd - boxR) * (f.Sea ? 0.15f : 0.4f);
                var nv = f.v[i] + steer * dt;
                nv -= up * Vector3.Dot(nv, up);
                float pace = 1f;
                if (kd.body == Body.Loach) pace = Mathf.Clamp01(Mathf.PerlinNoise(time * 0.3f, i * 0.71f) * 2.2f - 0.5f);     // shuffle, rest, shuffle
                else if (kd.body == Body.Minnow || kd.body == Body.Dart) pace = 0.75f + 0.5f * Mathf.PerlinNoise(time * 0.8f, i * 0.53f + kd.seed);   // darting
                float sp = Mathf.Clamp(nv.magnitude, 0.6f * speed * pace, 1.2f * speed * Mathf.Max(pace, 0.2f));
                if (pace < 0.05f) sp = 0f;
                var dir = nv.sqrMagnitude > 1e-8f ? nv.normalized : f.v[i].sqrMagnitude > 1e-8f ? f.v[i].normalized : Vector3.Cross(up, Vector3.right).normalized;
                nv = dir * sp;
                // shore ahead (or the wrong water): turn away. Looked for every other frame; it's slow to change
                if (f.Sea && ((i + frame) & 1) == 0 && !Ok(f, pi + dir * Mathf.Max(0.6f, reach), out _, out _))
                    nv = Quaternion.AngleAxis((i % 2 == 0 ? 220f : -220f) * dt, up) * nv * 0.9f;
                float turn = Vector3.SignedAngle(f.v[i].sqrMagnitude > 1e-8f ? f.v[i] : dir, nv.sqrMagnitude > 1e-8f ? nv : dir, up) / Mathf.Max(dt, 1e-4f);
                if (nv.sqrMagnitude > 1e-8f) f.v[i] = nv;
                pi += nv * dt;
                bool ok = Ok(f, pi, out float surf, out float bed);
                float r = pi.magnitude, want = world.BaseR + Height(f, i, surf, bed);
                if (f.Sea) r = Mathf.Lerp(r, want, 1f - Mathf.Exp(-2f * dt));
                else r = Mathf.Max(Mathf.Lerp(r, want, 1f - Mathf.Exp(-0.6f * dt)), world.BaseR + bed + 3f);   // smooth over bumps, never skim
                f.p[i] = pi = pi.normalized * r;
                f.vis[i] = Stills ? (ok && stay ? 1f : 0f) : Mathf.MoveTowards(f.vis[i], stay && ok ? 1f : 0f, dt / Fade);
                shown = Mathf.Max(shown, f.vis[i]);
                float k = Mathf.SmoothStep(0f, 1f, f.vis[i]) * zoom;
                if (k <= 0.01f) continue;
                up = pi.normalized;
                var fv = f.v[i];
                var fwd = (fv - up * Vector3.Dot(fv, up));
                fwd = fwd.sqrMagnitude > 1e-8f ? fwd.normalized : Vector3.Cross(up, Vector3.right).normalized;
                Draw(f, i, pi, up, fwd, sp / Mathf.Max(speed, 1e-3f), turn, dt, k, time);
            }
            if (!stay && shown <= 0f) { f.live = false; f.wait = awake ? 1f : 5f; }   // out of sight: come back somewhere else later
        }

        void Draw(Flock f, int i, Vector3 pi, Vector3 up, Vector3 fwd, float pace, float turn, float dt, float k, float time)
        {
            var g = f.g;
            switch (f.kind.body)
            {
                case Body.Glider:
                {
                    float roll = Mathf.Clamp(turn * 0.5f, -50f, 50f);   // bank into the turn
                    var rot = Quaternion.LookRotation(fwd, up) * Quaternion.Euler(0, 0, roll);
                    f.ph[i] += dt * Mathf.Lerp(7f, 11f, g[4]);
                    float flap = Mathf.SmoothStep(0f, 1f, Mathf.PerlinNoise(time * 0.4f, i * 1.3f + f.kind.seed) * 2f - 0.6f);   // bursts of flapping, then glide
                    float a = 6f + flap * 38f * Mathf.Sin(f.ph[i]);
                    var m = Matrix4x4.TRS(pi, rot, Vector3.one * k);
                    f.mb.Add(m);
                    f.mr.Add(m * Matrix4x4.Rotate(Quaternion.Euler(0, 0, a)));
                    f.ml.Add(m * Matrix4x4.Rotate(Quaternion.Euler(0, 0, -a)));
                    return;
                }
                case Body.Ray:
                {   // slow deep wingbeats, banking gently into turns
                    f.ph[i] += dt * (2.2f + 1.2f * pace);
                    float roll = Mathf.Clamp(turn * 0.3f, -30f, 30f);
                    var rot = Quaternion.LookRotation(fwd, up) * Quaternion.Euler(-4f * Mathf.Cos(f.ph[i]), 0, roll);
                    float a = 4f + 26f * Mathf.Sin(f.ph[i]);
                    var m = Matrix4x4.TRS(pi + up * 0.01f * Mathf.Cos(f.ph[i]), rot, Vector3.one * k);
                    f.mb.Add(m);
                    f.mr.Add(m * Matrix4x4.Rotate(Quaternion.Euler(0, 0, a)));
                    f.ml.Add(m * Matrix4x4.Rotate(Quaternion.Euler(0, 0, -a)));
                    return;
                }
                case Body.Jelly:
                {   // upright, pulsing: the bell squeezes and it rises a little each beat
                    f.ph[i] += dt * Mathf.Lerp(1.4f, 2.2f, g[4]);
                    float s = Mathf.Sin(f.ph[i]);
                    var tilt = Quaternion.AngleAxis(10f * pace, Vector3.Cross(up, fwd));
                    var rot = tilt * Quaternion.LookRotation(fwd, up) * Quaternion.Euler(0, time * 8f + i * 40f, 0);
                    var sc = new Vector3(1f + 0.12f * s, 1f - 0.16f * s, 1f + 0.12f * s) * k;
                    f.mb.Add(Matrix4x4.TRS(pi + up * 0.015f * Mathf.Sin(f.ph[i] - 0.8f), rot, sc));
                    return;
                }
                case Body.Eel:
                {   // the body ripples back from the head
                    f.ph[i] += dt * (5f + 4f * pace);
                    float segL = 0.065f * Mathf.Lerp(0.8f, 1.25f, g[1]), amp = 0.03f;
                    var right = Vector3.Cross(up, fwd);
                    var headRot = Quaternion.LookRotation(fwd, up) * Quaternion.Euler(0, Mathf.Sin(f.ph[i]) * 10f, 0);
                    f.mb.Add(Matrix4x4.TRS(pi, headRot, Vector3.one * k));
                    Vector3 prev = pi;
                    int segs = 6 + (int)(g[6] * 3.99f);
                    for (int s = 1; s <= segs; s++)
                    {
                        float u = s / (float)segs;
                        var at = pi - fwd * s * segL * 0.9f + right * Mathf.Sin(f.ph[i] - s * 0.9f) * amp * (0.3f + u);
                        var d = prev - at;
                        float taper = 1f - 0.6f * u;
                        f.ms.Add(Matrix4x4.TRS(at, Quaternion.LookRotation(d.sqrMagnitude > 1e-8f ? d : fwd, up), new Vector3(taper, taper, 1f) * k));
                        prev = at;
                    }
                    return;
                }
                default:
                {   // fish: a swimming wiggle, quicker when they hurry
                    float amp = f.kind.body == Body.Minnow ? 20f : f.kind.body == Body.Disc ? 8f : f.kind.body == Body.Loach ? 10f * pace : 14f;
                    f.ph[i] += dt * (4f + 6f * pace) * (f.kind.body == Body.Minnow ? 1.8f : 1f);
                    float roll = f.kind.body == Body.Disc ? Mathf.Clamp(turn * 0.2f, -25f, 25f) : 0f;   // discs flash their sides as they turn
                    var rot = Quaternion.LookRotation(fwd, up) * Quaternion.Euler(0, Mathf.Sin(f.ph[i]) * amp, roll);
                    f.mb.Add(Matrix4x4.TRS(pi, rot, Vector3.one * k));
                    return;
                }
            }
        }
    }
}
