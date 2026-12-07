using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Planet: small life in the air round the camera when it is near the ground. Pollen and spores drift in
    /// the daylight; at dusk and through the night fireflies come out over the vegetation (not in the cold); and where
    /// the sim washed a seed down a river, its pod bobs on the water for a while. Particles hold still in the world as
    /// the camera moves (they wrap round a box about the camera's target), so the air feels full rather than following.</summary>
    public sealed class EvoAmbient
    {
        readonly ReplayData data;
        readonly EvoWorld world;
        readonly Mesh mote, firefly, pod;
        readonly EvoFlocks flocks;                // gliders in the air, drifters in the sea
        RenderParams rp;
        readonly List<Matrix4x4> motes = new List<Matrix4x4>(), flies = new List<Matrix4x4>(), pods = new List<Matrix4x4>();
        static readonly Matrix4x4[] buf = new Matrix4x4[1023];
        public int moteCount = 220, fireflyCount = 90;
        public float box = 16f, showBelow = 70f;

        public EvoAmbient(ReplayData data, EvoWorld world, Material mat)
        {
            this.data = data; this.world = world;
            var rng = new System.Random(31);
            var ball = Prim.Icosphere(1).Smooth();
            var mb = new EvoWorld.MeshBuilder { glow = 0.35f };
            mb.Add(ball, Matrix4x4.Scale(Vector3.one * 0.018f), EvoPalette.Get(9), rng, 0f);
            mote = mb.ToMesh("Evo Mote");
            mb = new EvoWorld.MeshBuilder { glow = 1f };
            mb.Add(ball, Matrix4x4.Scale(Vector3.one * 0.03f), EvoPalette.Get(27), rng, 0f);
            firefly = mb.ToMesh("Evo Firefly");
            mb = new EvoWorld.MeshBuilder();
            mb.Add(ball, Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(0.09f, 0.06f, 0.07f)), EvoPalette.Get(3), rng, 0.05f);
            mb.Add(ball, Matrix4x4.TRS(new Vector3(0, 0.07f, 0), Quaternion.identity, new Vector3(0.08f, 0.06f, 0.08f)), EvoPalette.Get(9), rng, 0.05f, 0.01f);
            pod = mb.ToMesh("Evo Seed Pod");
            flocks = new EvoFlocks(data, world, mat);
            rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
        }

        static float H(int i, int k) { unchecked { uint x = (uint)(i * 747796405 + k * 2891336453u); x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; return (x & 0xffffff) / 16777216f; } }

        public void Draw(Vector3 target, float camDistance, float tick, bool draw = true)
        {
            motes.Clear(); flies.Clear(); pods.Clear();
            flocks.Draw(target, camDistance, tick, draw);
            if (!data.IsPlanet || camDistance > showBelow || !draw) return;
            var up = target.normalized;
            var frame = EvoPlanet.FrameRotation(target);
            float daylight = data.planet.Daylight(target, tick);
            float T = data.planet.Temperature(target, tick, data.ElevationAt(target));
            float time = Time.realtimeSinceStartup;
            // keep particles fixed in the world: wrap their offsets round the target in the local frame
            var inv = Quaternion.Inverse(frame);
            Vector3 Local(Vector3 p) => inv * p;
            var tl = Local(target);
            Vector3 Place(int i, float drift, float hLo, float hHi, out float ground)
            {
                float bx = H(i, 1) * 2 * box, bz = H(i, 2) * 2 * box;
                float x = Mathf.Repeat(bx - tl.x + drift * Mathf.Sin(time * 0.13f + i), 2 * box) - box;
                float z = Mathf.Repeat(bz - tl.z + drift * Mathf.Cos(time * 0.11f + i * 1.7f), 2 * box) - box;
                var p = target + frame * new Vector3(x, 0, z);
                var spot = world.SpotAt(p);
                ground = spot.ground;
                float h = Mathf.Lerp(hLo, hHi, H(i, 3)) + 0.25f * Mathf.Sin(time * (0.6f + H(i, 4)) + i);
                return p.normalized * (world.BaseR + ground + h);
            }
            if (daylight > 0.08f && T > 0.2f)
                for (int i = 0; i < moteCount; i++)
                {
                    var p = Place(i, 3f, 0.3f, 3.5f, out _);
                    motes.Add(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (0.7f + 0.6f * H(i, 5))));
                }
            float dusk = Mathf.Clamp01((0.2f - daylight) * 6f);
            if (dusk > 0.05f && T > 0.3f)
                for (int i = 0; i < fireflyCount * dusk; i++)
                {
                    float blink = Mathf.Clamp01(Mathf.Sin(time * (1.3f + H(i, 6) * 1.5f) + i * 2.1f) * 3f - 1.6f);   // each blinks on its own rhythm
                    if (blink <= 0.02f) continue;
                    var p = Place(i + 5000, 2f, 0.2f, 1.6f, out _);
                    flies.Add(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * blink));
                }
            // seeds the rivers carried, bobbing where they washed up
            if (data.story.Length > 0)
                for (int k = data.StoryIndex(tick - 1500f); k < data.story.Length && data.story[k].tick <= tick; k++)
                {
                    var e = data.story[k];
                    if (e.type != StoryEvent.RiverSeed || (e.p - target).sqrMagnitude > 60f * 60f) continue;
                    var spot = world.SpotAt(e.p);
                    float bob = 0.04f * Mathf.Sin(time * 2f + k);
                    pods.Add(Matrix4x4.TRS(e.p.normalized * (world.BaseR + Mathf.Max(spot.surf, spot.terrain) + bob), EvoPlanet.FrameRotation(e.p), Vector3.one * 2.2f));
                }
            Submit(mote, motes); Submit(firefly, flies); Submit(pod, pods);
        }

        void Submit(Mesh m, List<Matrix4x4> l)
        {
            for (int o = 0; o < l.Count; o += buf.Length)
            {
                int n = Mathf.Min(buf.Length, l.Count - o);
                l.CopyTo(o, buf, 0, n);
                Graphics.RenderMeshInstanced(rp, m, 0, buf, n);
            }
        }
    }
}
