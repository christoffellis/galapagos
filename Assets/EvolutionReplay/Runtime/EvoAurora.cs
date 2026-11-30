using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Planet runs: the aurora (Shaders/EvoAurora.shader). Curtains of light above the cloud deck, only on the
    /// night side.
    /// - Polar: two wavy rings of curtain arcs round each pole (about 66° and 71° latitude), green at the foot fading to
    ///   violet, the inner ring teal to pink. Always there at night, waxing and waning over a few days.
    /// - Over colonies (EvoColonies): now and then a curtain hangs over a colony, in its species' colour and the shades
    ///   next to it on the palette ramp (EvoPalette.Step), longer the bigger the colony. The chance grows with the
    ///   colony's stage (StageChance). Which colonies get one is decided per night by a hash of the colony's place and
    ///   the night, so scrubbing the timeline shows the same aurora on the same night.
    /// Every colour is a palette entry.</summary>
    public sealed class EvoAurora
    {
        readonly ReplayData data;
        readonly Material mat;
        readonly List<Mesh> polar = new List<Mesh>();
        readonly Dictionary<int, Mesh> siteMeshes = new Dictionary<int, Mesh>();
        readonly HashSet<int> used = new HashSet<int>();
        readonly List<int> drop = new List<int>();
        readonly List<(float h, int key, EvoColonies.Colony c)> picks = new List<(float, int, EvoColonies.Colony)>();
        readonly MaterialPropertyBlock[] blocks = new MaterialPropertyBlock[16];
        static readonly int StrengthId = Shader.PropertyToID("_Strength");
        public float polarStrength = 1f, colonyStrength = 0.9f;
        // the chance a colony gets an aurora on a given night, by stage: camp, nesting ground, colony, settlement
        public static readonly float[] StageChance = { 0.15f, 0.25f, 0.4f, 0.6f };
        public float homeChance = 0.97f;        // the player's home: an aurora nearly every night
        public int maxColonies = 6;
        public float colonyRange = 600f;        // only over colonies this close to the camera
        const float Foot = 40f;                 // above the ground: the cloud deck is at 32

        public EvoAurora(ReplayData data, Shader shader)
        {
            this.data = data;
            mat = new Material(shader) { name = "Evo Aurora" };
            for (int i = 0; i < blocks.Length; i++) blocks[i] = new MaterialPropertyBlock();
            var rng = new System.Random(31);
            foreach (int pole in new[] { 1, -1 })
            {
                PolarRing(rng, pole, 66f, 5, 52f, EvoPalette.Get(31), EvoPalette.Get(51), 1f);
                PolarRing(rng, pole, 71.5f, 4, 38f, EvoPalette.Get(42), EvoPalette.Get(57), 0.6f);
            }
        }

        // ---------------------------------------------------------------- building

        sealed class Ribbons
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Color> foot = new List<Color>();
            public readonly List<Vector4> uv = new List<Vector4>(), top = new List<Vector4>();
            public readonly List<int> t = new List<int>();

            /// <summary>A curtain along dirs (unit vectors from the planet's centre), its foot at R + footR, heights[k] tall.</summary>
            public void Add(List<Vector3> dirs, List<float> heights, float R, float footR, Color footCol, Color topCol, float alpha, float seed)
            {
                int o = v.Count, n0 = dirs.Count;
                float len = 0f;
                for (int k = 0; k < n0; k++)
                {
                    var d = dirs[k];
                    if (k > 0) len += (d - dirs[k - 1]).magnitude * (R + footR);
                    var tan = (dirs[Mathf.Min(n0 - 1, k + 1)] - dirs[Mathf.Max(0, k - 1)]).normalized;
                    var nrm = Vector3.Cross(tan, d).normalized;            // across the sheet: the way it sways
                    float along = n0 > 1 ? k / (float)(n0 - 1) : 0f;
                    var fc = footCol; fc.a = alpha;
                    var tc = new Vector4(topCol.r, topCol.g, topCol.b, 1f);
                    v.Add(d * (R + footR)); n.Add(nrm); foot.Add(fc); top.Add(tc); uv.Add(new Vector4(len, 0f, along, seed));
                    v.Add(d * (R + footR + heights[k])); n.Add(nrm); foot.Add(fc); top.Add(tc); uv.Add(new Vector4(len, 1f, along, seed));
                    if (k > 0)
                    {
                        int a = o + 2 * (k - 1);
                        t.Add(a); t.Add(a + 2); t.Add(a + 1);
                        t.Add(a + 1); t.Add(a + 2); t.Add(a + 3);
                    }
                }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetColors(foot); m.SetUVs(0, uv); m.SetUVs(1, top); m.SetTriangles(t, 0);
                m.bounds = new Bounds(Vector3.zero, Vector3.one * 4000f);   // follows the shader's sway; never culled away
                return m;
            }
        }

        static Vector3 Polar(float latDeg, float lonRad, int pole)
        {
            float lat = latDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(lat) * Mathf.Cos(lonRad), pole * Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lonRad));
        }

        /// <summary>A ring of arcs round a pole: each arc wanders in latitude and height, with gaps between them.</summary>
        void PolarRing(System.Random rng, int pole, float lat0, int arcs, float height, Color footCol, Color topCol, float alpha)
        {
            var rb = new Ribbons();
            float a = (float)rng.NextDouble() * 6.28f, b = (float)rng.NextDouble() * 6.28f, c = (float)rng.NextDouble() * 6.28f;
            float lon = (float)rng.NextDouble() * Mathf.PI * 2f;
            var dirs = new List<Vector3>(); var hs = new List<float>();
            for (int q = 0; q < arcs; q++)
            {
                float span = Mathf.Deg2Rad * (40f + 30f * (float)rng.NextDouble());
                dirs.Clear(); hs.Clear();
                for (float f = 0f; f <= span; f += 1.5f * Mathf.Deg2Rad)
                {
                    float phi = lon + f;
                    float lat = lat0 + 3.5f * Mathf.Sin(3f * phi + a) + 1.5f * Mathf.Sin(8f * phi + b);
                    dirs.Add(Polar(lat, phi, pole));
                    hs.Add(height * (0.8f + 0.25f * Mathf.Sin(4f * phi + c)));
                }
                rb.Add(dirs, hs, data.planet.R, Foot + (lat0 > 70f ? 8f : 0f), footCol, topCol, alpha, q * 1.7f + pole);
                lon += span + Mathf.Deg2Rad * (6f + 14f * (float)rng.NextDouble());
            }
            polar.Add(rb.ToMesh("Aurora (polar)"));
        }

        static float Hash(int id, int night)
        {
            unchecked
            {
                uint h = (uint)id * 2654435761u ^ (uint)night * 40503u * 2246822519u;
                h ^= h >> 15; h *= 0x2c1b3c6d; h ^= h >> 12; h *= 0x297a2d39; h ^= h >> 15;
                return (h & 0xffffff) / 16777216f;
            }
        }

        /// <summary>A colony's key: its species and its place (to about 8 m), so the same colony keeps its curtain and its
        /// night-by-night luck while it stays put.</summary>
        static int SiteKey(EvoColonies.Colony c)
        {
            var q = (c.origin.sqrMagnitude > 0f ? c.origin : c.p) / 8f;
            unchecked { return c.species * 73856093 ^ Mathf.RoundToInt(q.x) * 19349663 ^ Mathf.RoundToInt(q.y) * 83492791 ^ Mathf.RoundToInt(q.z) * 2654435; }
        }

        /// <summary>A curtain over a colony, in the species' colour (a lighter foot, a darker top) and, just behind it, a
        /// fainter one a shade along the ramp. Longer for a bigger colony.</summary>
        Mesh SiteMesh(EvoColonies.Colony c, int key, Color colour)
        {
            var rb = new Ribbons();
            float h1 = Hash(key, 7), h2 = Hash(key, 11);
            EvoPlanet.Frame(c.p, out var east, out var north, out _);
            float th = h1 * Mathf.PI;
            var along = east * Mathf.Cos(th) + north * Mathf.Sin(th);
            var across = Vector3.Cross(c.p.normalized, along).normalized;
            float L = 40f + 14f * c.stage + 20f * h2;
            int idx = EvoPalette.Nearest(colour);
            var dirs = new List<Vector3>(); var hs = new List<float>();
            for (int layer = 0; layer < 2; layer++)
            {
                dirs.Clear(); hs.Clear();
                for (float x = -L / 2; x <= L / 2 + 0.01f; x += 1.5f)
                {
                    float f = x / L;
                    float bend = 6f * Mathf.Sin(f * Mathf.PI * 1.6f + h1 * 6f) + layer * 5f;
                    dirs.Add((c.p + along * x + across * bend).normalized);
                    hs.Add((40f + 10f * Mathf.Sin(f * 7f + h2 * 5f)) * (layer == 0 ? 1f : 0.8f));
                }
                if (layer == 0) rb.Add(dirs, hs, data.planet.R, Foot - 2f, EvoPalette.Get(EvoPalette.Step(idx, 1)), EvoPalette.Get(EvoPalette.Step(idx, -1)), 1f, h1 * 10f);
                else rb.Add(dirs, hs, data.planet.R, Foot + 2f, EvoPalette.Get(EvoPalette.Step(idx, 2)), EvoPalette.Get(idx), 0.55f, h2 * 10f);
            }
            return rb.ToMesh("Aurora (colony)");
        }

        // ---------------------------------------------------------------- drawing

        void Submit(Mesh m, int slot, float strength)
        {
            var b = blocks[slot % blocks.Length];
            b.SetFloat(StrengthId, strength);
            var rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                             worldBounds = new Bounds(Vector3.zero, Vector3.one * 4000f), matProps = b };
            Graphics.RenderMesh(rp, m, 0, Matrix4x4.identity);
        }

        readonly EvoColonies.Colony homeSite = new EvoColonies.Colony();

        /// <summary>home: the player's home (null if none), its place, stage and the founder's colour.</summary>
        public void Draw(float tick, Vector3 camPos, List<EvoColonies.Colony> colonies, bool homeOn = false, Vector3 homeP = default,
                         int homeStage = 0, Color homeColour = default)
        {
            if (!data.IsPlanet) return;
            float day = data.planet.day;
            int slot = 0;
            // the polar rings wax and wane over a few days
            float polarK = polarStrength * (0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * tick / (day * 3.7f)));
            foreach (var m in polar) Submit(m, slot++, polarK);
            // tonight's colonies: a hash of colony and night picks some, more often the bigger they are
            int night = Mathf.FloorToInt(tick / day);
            float inNight = Mathf.Sin(Mathf.PI * Mathf.Repeat(tick / day, 1f));       // eases in and out over the day's turn
            picks.Clear();
            used.Clear();
            // the player's home first: nearly every night, outside the colonies' limit
            if (homeOn && (homeP - camPos).sqrMagnitude < colonyRange * colonyRange)
            {
                homeSite.p = homeP.normalized * data.planet.R; homeSite.stage = homeStage; homeSite.species = -1 - homeStage;
                int key = SiteKey(homeSite);
                if (Hash(key, night) < homeChance)
                {
                    if (!siteMeshes.TryGetValue(key, out var hm)) siteMeshes[key] = hm = SiteMesh(homeSite, key, homeColour);
                    used.Add(key);
                    float pulse = 0.7f + 0.3f * Mathf.Sin(2f * Mathf.PI * tick / (day * 0.37f));
                    Submit(hm, slot++, colonyStrength * inNight * pulse);
                }
            }
            if (colonies != null)
                foreach (var c in colonies)
                {
                    if ((c.p - camPos).sqrMagnitude > colonyRange * colonyRange || c.species >= data.species.Count) continue;
                    if (homeOn && (c.p - homeP).sqrMagnitude < 15f * 15f) continue;      // your kind nesting at your home: one curtain
                    int key = SiteKey(c);
                    float h = Hash(key, night);
                    if (h < StageChance[Mathf.Clamp(c.stage, 0, 3)]) picks.Add((h, key, c));
                }
            picks.Sort((x, y) => x.h.CompareTo(y.h));
            for (int q = 0; q < picks.Count && q < maxColonies; q++)
            {
                var (_, key, c) = picks[q];
                if (!siteMeshes.TryGetValue(key, out var m)) siteMeshes[key] = m = SiteMesh(c, key, data.species[c.species].colour);
                used.Add(key);
                float pulse = 0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * tick / (day * 0.37f) + key * 0.001f);
                Submit(m, slot++, colonyStrength * inNight * pulse);
            }
            // let go of the curtains no longer shown
            drop.Clear();
            foreach (var id in siteMeshes.Keys) if (!used.Contains(id)) drop.Add(id);
            foreach (var id in drop) { Object.Destroy(siteMeshes[id]); siteMeshes.Remove(id); }
        }
    }
}
