using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>A village out on the water (TRIBAL.md section 17). A hut set down in the water gets a deck under it: on stilts in the
    /// shallows, a raft of logs where it's deep. The paths to it are plank walkways on posts, one of your own that ends in the
    /// water a jetty with a boat tied up, a torch out there stands on a pile. Animals walk on all of it. Looks only: to the
    /// sim it's water still.</summary>
    public sealed partial class EvoNests
    {
        const float DeckUp = 0.5f, RaftUp = 0.3f, WalkUp = 0.45f, Lift = 6f;       // (Lift: made this far up in its own frame, or it'd be shaded as if underground)
        public static float raftFrom = 1.5f;
        sealed class Deck { public bool on, raft; public Vector3 p, face; public float h, surf, seen = -9f, made = -9f, back, front, side; public int key, meshKey; public Mesh mesh; public Matrix4x4 inv; public Vector3 lineA, lineB; }
        readonly List<Deck> decks = new List<Deck>();
        sealed class Walk { public Vector3 mid, boat, boatFw; public float reach; public bool jetty; public readonly List<(Vector3 p, float h, float w)> at = new List<(Vector3, float, float)>(); }
        readonly List<Walk> walks = new List<Walk>();
        readonly Dictionary<Vector3, bool> afloat = new Dictionary<Vector3, bool>();
        public int decksOn, raftsOn, walksOn, jettiesOn; public float deckMs;

        /// <summary>Would a hut here stand in water? Settled before the ground's levelled for it (that would fill the water in).</summary>
        public bool Afloat(Vector3 p)
        {
            if (!world.Planet) return false; if (afloat.TryGetValue(p, out bool on)) return on; if (afloat.Count > 400) afloat.Clear();
            EvoPlanet.Frame(p, out var e, out var n, out _); const float r = EvoPossession.HutSize * 0.8f;
            return afloat[p] = world.SpotAt(p).wet || world.SpotAt(p + e * r).wet || world.SpotAt(p - e * r).wet || world.SpotAt(p + n * r).wet || world.SpotAt(p - n * r).wet;
        }
        Deck DeckOf(int q) => q < decks.Count && decks[q].on ? decks[q] : null;

        void DecksTick()
        {
            while (decks.Count > hutP.Count) { Drop(ref decks[decks.Count - 1].mesh); decks.RemoveAt(decks.Count - 1); } while (decks.Count < hutP.Count) decks.Add(new Deck());
            float now = Time.realtimeSinceStartup; decksOn = raftsOn = 0;
            for (int q = 0; q < decks.Count; q++)
            {
                var d = decks[q]; var p = hutP[q]; d.on = Afloat(p); if (!d.on) { if (d.mesh != null) Drop(ref d.mesh); d.meshKey = 0; continue; }
                decksOn++; var own = DesignAt(q); float r = 1.65f; if (own != null) foreach (var a in own.pieces) r = Mathf.Max(r, new Vector2(a.x, a.y).magnitude + Mathf.Max(a.w, a.d) * 0.5f); r = Mathf.Min(r, HutDesign.Reach);
                d.back = d.side = r + 0.45f; d.front = r + 1.1f; bool moved = d.p != p; d.p = p;
                if (moved || now - d.seen > 0.5f || builtAtOnce)
                {
                    d.seen = now; EvoPlanet.Frame(p, out var e, out var n, out _); float surf = -99f, top = -99f, bed = 99f;
                    for (int i = 0; i < 13; i++) { float a = i * 1.0472f, rr = i == 0 ? 0f : i < 7 ? 1.1f : 2.2f; var o = p + (e * Mathf.Cos(a) + n * Mathf.Sin(a)) * rr; float g = world.HeightP(o); top = Mathf.Max(top, g); bed = Mathf.Min(bed, g); if (world.WaterOver(o, out float s)) surf = Mathf.Max(surf, s); }
                    if (surf < -50f) surf = top; if (moved || Mathf.Abs(surf - d.surf) > 0.05f) d.surf = surf;       // (it follows the water as that rises and falls)
                    d.raft = top < d.surf - raftFrom; d.h = (d.raft ? d.surf + RaftUp : Mathf.Max(d.surf + DeckUp, top + 0.08f)) + 0.012f * (q % 3);
                }
                if (d.raft) raftsOn++; d.inv = HutPlace(q).inverse;
                unchecked { int s = 17; void H(float v) => s = s * 31 + Mathf.RoundToInt(v * 50f); H(p.x); H(p.y); H(p.z); var f = FaceAt(hutFace, q); H(f.x); H(f.y); H(f.z); H(d.h); H(d.side); s = s * 31 + (HutCulture(q)?.Key ?? 0); s = s * 31 + world.groundVersion; d.key = s; }
            }
        }

        void DrawDeck(int q, bool close, float bt)
        {
            var d = DeckOf(q); if (d == null) return; float now = Time.realtimeSinceStartup;
            if (d.key != d.meshKey && (builtAtOnce || d.mesh == null || now - d.made > 0.12f)) { Drop(ref d.mesh); d.mesh = MakeDeck(q, d); d.meshKey = d.key; d.made = Time.realtimeSinceStartup; deckMs = (d.made - now) * 1000f; }
            float k = Drop(bt, 0.02f, out float rise); if (d.mesh != null && k > 0.001f) { var at = Matrix4x4.Translate(hutP[q].normalized * rise) * HutStand(q) * Matrix4x4.Translate(Vector3.down * Lift); Add(d.mesh, at); DrawDried(q, d, at); }
        }

        /// <summary>Is a point over a deck or a walkway, and how high is that there (above BaseR)?</summary>
        public bool DeckAt(Vector3 p, out float h, float more = 0f)
        {
            h = -99f; bool on = false;
            foreach (var d in decks)
            {
                if (!d.on || (d.p - p).sqrMagnitude > 25f) continue; var o = d.inv.MultiplyPoint3x4(p.normalized * (world.BaseR + d.h));
                if (o.x > -d.back - more && o.x < d.front + more && Mathf.Abs(o.y) < d.side + more && d.h > h) { h = d.h; on = true; }
            }
            foreach (var w in walks)
            {
                if ((w.mid - p.normalized * w.mid.magnitude).sqrMagnitude > (w.reach + 1f) * (w.reach + 1f)) continue; float best = 99f, bh = 0f;
                foreach (var (at, ah, aw) in w.at) { float m = (at - p.normalized * at.magnitude).magnitude - aw - more; if (m < best) { best = m; bh = ah; } }
                if (best < 0f && bh > h) { h = bh; on = true; }
            }
            return on;
        }
        public bool RaftAt(int q) => DeckOf(q)?.raft ?? false;
        /// <summary>Walkway ends that hang over the water with no deck there (a jetty's own end is one).</summary>
        public List<string> LooseEnds()
        {
            var l = new List<string>(); foreach (var w in walks) foreach (int i in new[] { 0, w.at.Count - 1 })
            {
                var p = w.at[i].p; if (!world.WaterOver(p, out _)) continue; float near = 99f; foreach (var d in decks) if (d.on) { var o = d.inv.MultiplyPoint3x4(p.normalized * (world.BaseR + d.h)); near = Mathf.Min(near, Mathf.Max(Mathf.Max(o.x - d.front, -d.back - o.x), Mathf.Abs(o.y) - d.side)); }
                if (near > 0.1f) l.Add($"{(i == 0 ? "start" : "end")} of one {w.at.Count} long, {near:F2} m from a deck");
            }
            return l;
        }
        public string DeckDrawn(int q) => DeckOf(q) == null ? "no deck" : $"mesh {decks[q].mesh != null}, made for this {decks[q].key == decks[q].meshKey}, {(q < hutT.Count ? hutT[q] : 1e3f):F1} s old";
        public bool OnWalk(Vector3 p) { foreach (var w in walks) foreach (var (at, _, aw) in w.at) if ((at - p.normalized * at.magnitude).magnitude < aw) return true; return false; }
        /// <summary>The height something set down here stands at: the deck, the water's top (a pile), the ground.</summary>
        float StandH(Vector3 p, out bool over)
        {
            over = true; if ((decksOn > 0 || walks.Count > 0) && DeckAt(p, out float h)) return h; if (world.SpotAt(p).wet && world.WaterOver(p, out float s)) return s + 0.16f; over = false; return world.HeightP(p);
        }

        // ------------------------------------------------------------ who's on them
        Dictionary<int, float> stoodAt = new Dictionary<int, float>(), stoodNow = new Dictionary<int, float>();
        /// <summary>Is the villager with this id walking the ways over the water, as the sim has it (SimKernel.Ways)?</summary>
        public HashSet<int> onWays = new HashSet<int>();
        readonly Dictionary<int, float> onDeck = new Dictionary<int, float>();
        /// <summary>Animals on the decks stand on them. One gets on from land or another deck, not up through the planks: one
        /// that swims in under a walkway swims on.</summary>
        public void OnDecks(List<AnimalState> animals, EvoWorld.Spot[] spots)
        {
            onDeck.Clear(); rods.Clear(); if (decksOn == 0 && walks.Count == 0) { stoodAt.Clear(); return; }
            for (int i = 0; i < animals.Count; i++)
            {
                var a = animals[i]; if (a.flying || (a.p - homeP).sqrMagnitude > 60f * 60f) continue;
                if (DeckAt(a.p, out float h) && (onWays.Contains(a.id) || !stoodAt.TryGetValue(a.id, out float was) || was > h - 0.5f)) { onDeck[a.id] = h; stoodNow[a.id] = h; if (spots != null) spots[i] = Raised(spots[i], h); if (jobs != null && jobs.TryGetValue(a.id, out int job) && job == Sim.SimKernel.VK_FISH) rods.Add(a.p); }
                else if (Aboard(a.id, a.p, out h)) { onDeck[a.id] = h; stoodNow[a.id] = h; if (spots != null) spots[i] = Raised(spots[i], h); a.speed = 0f; animals[i] = a; }       // (it sits still: the canoe does the going)
                else stoodNow[a.id] = spots != null ? spots[i].ground : world.SpotAt(a.p).ground;
            }
            (stoodAt, stoodNow) = (stoodNow, stoodAt); stoodNow.Clear();       // (only who was here a moment ago)
        }
        static EvoWorld.Spot Raised(EvoWorld.Spot s, float h) { s.ground = s.terrain = s.surf = h; s.wet = false; return s; }
        public EvoWorld.Spot OnDeck(int id, EvoWorld.Spot s) => onDeck.TryGetValue(id, out float h) ? Raised(s, h) : s;

        // ------------------------------------------------------------ a hut's deck
        static Vector3 V3(float x, float y, float z) => new Vector3(x, y, z);

        Mesh MakeDeck(int q, Deck d)
        {
            var c = HutCulture(q) ?? culture; if (c == null) return null; var k = new CampKit(c.seed * 37 + q, campSx); var place = HutPlace(q); var up = CampKit.Up; k.xf = Matrix4x4.Translate(up * Lift); float dim = d.side - 0.45f;
            k.shade = p => { float z = p.z - Lift; return z < -0.16f ? 0.72f : z < 0.02f ? 0.74f + 0.26f * Mathf.SmoothStep(0f, 1f, (new Vector2(p.x, p.y).magnitude - dim + 0.25f) / 0.5f) : 1f; };      // (dim under it, and round the hut's foot)
            float Bed(float x, float y) { var w = place.MultiplyPoint3x4(V3(x, y, 0f)); return world.HeightP(w) - d.h; }
            float Half(float x) { float cut = Mathf.Max(x - (d.front - 0.75f), -d.back + 0.75f - x); return d.side - Mathf.Max(0f, cut) * 0.8f; }       // (its corners cut)
            // the boards: split poles laid side to side
            for (float x = -d.back; x < d.front - 0.05f;)
            {
                float w = Mathf.Min(k.R(0.095f, 0.165f), (d.front - x) * 0.5f), m = x + w, y0 = Half(m), sl = (Half(m + w) - Half(m - w)) * 0.5f, r0 = k.R(-0.025f, 0.035f), r1 = k.R(-0.025f, 0.035f);
                Plank(k, V3(m, -y0 - r0, k.R(-0.008f, 0.006f)), V3(m, y0 + r1, k.R(-0.008f, 0.006f)), up, w - 0.008f, 0.062f, c.pole, sl, -sl, m > 0.9f ? 0.8f : 0f); x += w * 2f;
            }
            {   // a beam round under their ends
                float xf = d.front - 0.1f, xb = -d.back + 0.1f, ys = d.side - 0.1f; var rim = new[] { V3(xf, -ys + 0.6f, -0.135f), V3(xf - 0.75f, -ys, -0.135f), V3(xb + 0.75f, -ys, -0.135f), V3(xb, -ys + 0.6f, -0.135f), V3(xb, ys - 0.6f, -0.135f), V3(xb + 0.75f, ys, -0.135f), V3(xf - 0.75f, ys, -0.135f), V3(xf, ys - 0.6f, -0.135f) };
                for (int i = 0; i < 8; i++) { var a = rim[i]; var b = rim[(i + 1) % 8]; var e = (b - a).normalized * 0.09f; k.Stick(a - e, b + e, 0.062f, CampKit.Mul(c.pole, 0.9f), false, 0.006f, 0f); }
            }
            foreach (float y in new[] { -0.72f, 0f, 0.72f }) k.Log(V3(-d.back + 0.03f, y * d.side, -0.26f), V3(d.front - 0.06f, y * d.side, -0.26f), 0.085f, CampKit.Mul(c.pole, 0.88f));
            // round its edge: posts, some tall with a rope between them; the way in (its front) open
            var ring = new List<(Vector3 p, bool tall)>(); float s0 = d.side - 0.02f, b0 = d.back - 0.02f, f0 = d.front - 0.1f;
            ring.Add((V3(f0 - 0.75f, -s0, 0f), true)); ring.Add((V3(0.1f, -s0, 0f), true)); ring.Add((V3(-b0 + 0.75f, -s0, 0f), true)); ring.Add((V3(-b0, -s0 + 0.62f, 0f), true)); ring.Add((V3(-b0, s0 - 0.62f, 0f), true)); ring.Add((V3(-b0 + 0.75f, s0, 0f), true)); ring.Add((V3(0.1f, s0, 0f), true)); ring.Add((V3(f0 - 0.75f, s0, 0f), true));
            float water = d.surf - d.h; Vector3 last = default; bool had = false; int net = q % 3;
            for (int i = 0; i < ring.Count; i++)
            {
                var p = ring[i].p; float bed = Bed(p.x, p.y), foot = d.raft ? (i == 3 || i == 7 ? Mathf.Max(bed - 0.2f, water - 4f) : -0.3f) : Mathf.Max(bed - 0.35f, water - 4f), lean = k.R(-0.03f, 0.03f), head = 0.74f + k.R(-0.06f, 0.1f); if (i == 3 || i == 4) head += net == 0 ? 0.75f : 0.1f;
                k.Tube(new[] { V3(p.x + lean, p.y + lean, foot), V3(p.x, p.y, -0.1f), V3(p.x - lean, p.y, head) }, t => 0.075f - 0.022f * t, 9, c.pole, CampKit.Pole, Cut2, 0.9f, 0.14f); k.Lash(V3(p.x, p.y, 0.02f), up, 0.07f, c.cord, 0.11f, 5f, 0.011f);
                var tie = V3(p.x - lean * 0.8f, p.y, 0.62f); if (had && !(net == 0 && i == 4)) { Rope(k, last, tie, 0.11f, c.cord); if (i % 2 == q % 2) Rope(k, last - up * 0.27f, tie - up * 0.27f, 0.06f, c.cord); } last = tie; had = true;
            }
            if (!d.raft)
            {   // more legs under it, and braces crossing between them down to the water
                foreach (float x in new[] { -d.back * 0.45f, d.front * 0.35f, d.front - 0.2f }) foreach (float y in new[] { -0.72f, 0.72f }) { float bed = Bed(x, y * d.side); if (bed < -0.35f) k.Stick(V3(x, y * d.side, Mathf.Max(bed - 0.35f, water - 4f)), V3(x, y * d.side, -0.16f), 0.075f, c.pole, false, 0.02f, 0.1f); }
                foreach (int i in new[] { 0, 1, 5, 6 }) { var a = ring[i].p; var b = ring[i + 1].p; if (Mathf.Min(Bed(a.x, a.y), Bed(b.x, b.y)) > -0.8f) continue; k.Stick(V3(a.x, a.y * 1.02f, -0.2f), V3(b.x, b.y * 1.02f, water - 0.25f), 0.032f, c.pole, true, 0.02f, 0f); k.Stick(V3(b.x, b.y * 1.04f, -0.2f), V3(a.x, a.y * 1.04f, water - 0.25f), 0.032f, c.pole, true, 0.02f, 0f); }
            }
            else
            {   // it floats on great logs, with bladders tied along its sides
                int n = Mathf.RoundToInt(d.side * 2f / 0.46f); for (int i = 0; i <= n; i++) { float y = Mathf.Lerp(-d.side + 0.12f, d.side - 0.12f, i / (float)n), cut = Mathf.Abs(y) > d.side - 0.7f ? 0.5f : 0f; k.Log(V3(-d.back - k.R(0.1f, 0.4f) + cut, y, -0.42f), V3(d.front + k.R(0.02f, 0.3f) - cut, y, -0.42f), k.R(0.17f, 0.2f), CampKit.Mul(c.pole, 0.86f)); }
                foreach (float s in new[] { -1f, 1f }) for (int i = 0; i < 4; i++) { float x = Mathf.Lerp(-d.back + 0.8f, d.front - 1f, i / 3f); k.Blob(V3(x, s * (d.side + 0.13f), water + 0.05f), V3(0.23f, 0.16f, 0.17f) * k.R(0.85f, 1.1f), k.R(-0.2f, 0.2f), i % 2 == 0 ? c.hide : CampKit.Mul(c.hide, 0.85f), CampKit.Hide, 0.12f); k.Lash(V3(x, s * (d.side + 0.13f), water + 0.05f), V3(1f, 0f, 0f), 0.165f, c.cord, 0.05f, 2f, 0.01f); }
            }
            // what a fishing people leaves about: a net hung up to dry, fish on a line, a ladder down, traps, a boat
            Vector3 n0 = ring[3].p, n1 = ring[4].p;
            if (net == 0) Net(k, V3(n0.x, n0.y, 1.36f), V3(n1.x, n1.y, 1.36f), 1.02f, c); ; d.lineA = ring[6].p + up * 0.62f; d.lineB = ring[7].p + up * 0.62f;      // (the fish on its line: DrawDried)
            {
                float y = (q % 2 == 0 ? 1f : -1f) * d.side, x = 0.62f; foreach (float s in new[] { -0.17f, 0.17f }) k.Stick(V3(x + s, y * 1.13f, Mathf.Max(water - 0.75f, Bed(x, y))), V3(x + s, y * 1.01f, 0.36f), 0.03f, c.pole, false, 0.01f, 0f);
                for (float z = water - 0.35f; z < 0.2f; z += 0.23f) { float yy = y * Mathf.Lerp(1.13f, 1.01f, Mathf.InverseLerp(water - 0.75f, 0.36f, z)); k.Stick(V3(x - 0.22f, yy, z), V3(x + 0.22f, yy, z), 0.022f, c.pole, true, 0.01f, 0f); }
            }
            k.Pot(V3(d.front - 0.62f, -d.side + 0.75f, 0f), 0.16f, true, c, false); k.Pot(V3(d.front - 0.95f, -d.side + 0.42f, 0f), 0.11f, q % 2 == 0, c, false); Coil(k, V3(d.front - 0.6f, d.side - 0.8f, 0f), c.cord);
            return k.Done("Deck");
        }
        /// <summary>A board split from a log, from a to b (its top face there): flat on top, its edges rounded, hewn ends that may run aslant
        /// (sa, sb: how much further its +side edge reaches at each); wide: its half width at b, where that's another. Weathered, no two alike; worn pale where they walk (worn 0..1).</summary>
        static void Plank(CampKit k, Vector3 a, Vector3 b, Vector3 up, float w, float th, Color c, float sa = 0f, float sb = 0f, float worn = 0f, float wide = 0f)
        {
            var d = b - a; float L = d.magnitude; d /= L; var s = Vector3.Cross(up, d).normalized; up = Vector3.Cross(d, s); float grey = k.R(0.15f, 0.72f), dark = k.R() < 0.16f ? 0.68f : k.R(0.84f, 1.1f), cup = k.R(-0.008f, 0.012f), bow = k.R(-0.012f, 0.012f), ph = k.R() * 9f, warp = k.R(-0.02f, 0.02f);
            var tone = CampKit.Mul(Color.Lerp(c, new Color(0.60f, 0.565f, 0.505f), grey), dark); int nv = Mathf.Clamp(Mathf.RoundToInt(L * 2.2f), 3, 9);
            Vector2 Sec(float u) { float an = u * 6.28319f, x = Mathf.Cos(an), z = Mathf.Sin(an); return new Vector2(Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.3f), Mathf.Sign(z) * Mathf.Pow(Mathf.Abs(z), z > 0f ? 0.3f : 0.7f)); }
            Vector3 P(float u, float v)
            {
                var q = Sec(u); float f = Mathf.Lerp(q.x * sa, L + q.x * sb, v), hw = (wide > 0f ? Mathf.Lerp(w, wide, v) : w) * (1f + 0.07f * Mathf.Sin(v * 7f + ph + q.x)) * (1f - 0.07f * Mathf.Pow(Mathf.Abs(2f * v - 1f), 8f));
                return a + d * f + s * (q.x * hw + bow * Mathf.Sin(v * 3.14f)) + up * ((q.y - 1f) * th * 0.5f + (q.y > 0f ? cup * (1f - q.x * q.x) : 0f) + warp * q.x * (v - 0.5f));
            }
            k.Surface(P, 14, nv, (u, v) => { float z = Mathf.Sin(u * 6.28319f), m = Mathf.Exp(-Mathf.Pow((v - 0.5f) / 0.2f, 2f)); var t = z > 0.1f ? Color.Lerp(tone, CampKit.Mul(tone, 1.22f), worn * m) : CampKit.Mul(tone, 0.66f); return CampKit.Mul(t, 0.93f + 0.14f * Mathf.PerlinNoise(v * L * 1.7f + ph, u * 3f)); }, CampKit.Pole, w * 5f, L / 0.9f, p => { var o = p - (a - up * (th * 0.5f)); o -= d * Vector3.Dot(o, d); return o + up * (Vector3.Dot(o, up) * 6f); });
            var cut = CampKit.Mul(Color.Lerp(Cut2, tone, 0.5f), 0.92f); foreach (float e in new[] { 0f, 1f }) { var mid = a + d * (e * L) - up * (th * 0.5f); k.Surface((u, v) => Vector3.Lerp(mid, P(u, e), v), 14, 1, (u, v) => CampKit.Mul(cut, 0.8f + 0.2f * v), CampKit.Plain, 1f, 1f, _ => e < 0.5f ? -d : d); }
        }

        static readonly Color Cut2 = new Color(0.765f, 0.651f, 0.486f);

        static void Rope(CampKit k, Vector3 a, Vector3 b, float sag, Color c) { var r = new Vector3[8]; for (int z = 0; z < 8; z++) { float u = z / 7f; r[z] = Vector3.Lerp(a, b, u) - CampKit.Up * (sag * 4f * u * (1f - u)); } k.Tube(r, _ => 0.016f, 5, c, CampKit.Straw); }
        static void Coil(CampKit k, Vector3 at, Color c) { var r = new Vector3[44]; for (int i = 0; i < r.Length; i++) { float t = i / 43f, a = t * 22f; r[i] = at + CampKit.Dir(a) * (0.2f - 0.07f * Mathf.Repeat(t * 1.75f, 1f)) + CampKit.Up * (0.02f + 0.085f * t); } k.Tube(r, _ => 0.02f, 5, c, CampKit.Straw); }

        /// <summary>A net hung between two posts, sagging, floats along its top edge.</summary>
        static void Net(CampKit k, Vector3 a, Vector3 b, float deep, CampCulture c)
        {
            var side = Vector3.Cross(b - a, CampKit.Up).normalized; Vector3 P(float u, float v) => Vector3.Lerp(a, b, u + 0.02f * Mathf.Sin(v * 5f)) - CampKit.Up * ((0.16f * 4f * u * (1f - u)) * (1f - 0.4f * v) + v * deep * (0.82f + 0.18f * Mathf.Sin(u * 9f + 1f))) + side * (0.07f * Mathf.Sin(u * 11f) * v);
            var cc = CampKit.Mul(c.cord, 1.15f); int nu = Mathf.Max(8, Mathf.RoundToInt((b - a).magnitude / 0.15f)), nv = 7;
            var top = new Vector3[12]; for (int i = 0; i < 12; i++) top[i] = P(i / 11f, 0f); k.Tube(top, _ => 0.018f, 5, c.cord, CampKit.Straw);
            for (int s = -nv; s < nu; s++) foreach (int dir in new[] { 1, -1 })
            {   // the mesh of it: threads running slantwise both ways
                var l = new List<Vector3>(); for (int v = 0; v <= nv; v++) { float u = (dir > 0 ? s + v : nu - s - v) / (float)nu; if (u >= -0.001f && u <= 1.001f) l.Add(P(u, v / (float)nv)); } if (l.Count >= 2) k.Tube(l, _ => 0.0065f, 3, cc, CampKit.Straw);
            }
            for (int i = 1; i < nu; i += 2) k.Blob(P(i / (float)nu, 0f), V3(0.045f, 0.045f, 0.045f), 0f, i % 4 == 1 ? c.paint : c.straw, CampKit.Plain, 0.05f, true);
        }

        /// <summary>Split fish hung by the tail along a line.</summary>
        static void Fishes(CampKit k, Vector3 a, Vector3 b, float sag, int n)
        {
            var al = (b - a).normalized; var side = Vector3.Cross(al, CampKit.Up).normalized;
            for (int i = 0; i < n; i++)
            {
                float u = (i + 0.7f) / (n + 0.4f), L = k.R(0.26f, 0.36f), w = L * 0.17f, sw = k.R(-0.03f, 0.03f); var at = Vector3.Lerp(a, b, u) - CampKit.Up * (sag * 4f * u * (1f - u)); var tone = Color.Lerp(new Color(0.56f, 0.64f, 0.66f), new Color(0.78f, 0.56f, 0.42f), k.R());
                float W(float v) => v < 0.2f ? w * (0.95f - 3.6f * v) : w * Mathf.Sin(Mathf.Pow((v - 0.2f) / 0.8f, 0.8f) * 3.0f + 0.12f) + 0.006f;      // tail up, head down
                k.Surface((x, v) => { float an = x * 6.28319f, r = W(v); return at + al * (Mathf.Cos(an) * r) + side * (Mathf.Sin(an) * r * 0.42f + sw * v) - CampKit.Up * (L * v - 0.02f); }, 8, 9, (x, v) => CampKit.Mul(tone, 0.8f + 0.35f * Mathf.Abs(Mathf.Cos(x * 6.28319f))), CampKit.Hide, 0.3f, 0.3f, p => p - (at - CampKit.Up * (L * 0.5f)));
            }
        }

        /// <summary>A dugout on the water, its paddle in it.</summary>
        static void Boat(CampKit k, Vector3 at, float yaw, CampCulture c)
        {
            const float L = 1.35f; float cy = Mathf.Cos(yaw), sy = Mathf.Sin(yaw); Vector3 W(float x, float y, float z) => at + V3(x * cy - y * sy, x * sy + y * cy, z);
            Vector3 Hull(float u, float v, float inn)
            {   // u bow to stern, v over the side, under and up the other
                float x = 2f * u - 1f, b = 0.34f * Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Pow(Mathf.Abs(x), 2.6f)), 0.6f) * inn, a = (v - 0.5f) * Mathf.PI, rim = 0.17f + 0.17f * x * x * x * x; float low = (-0.15f + 0.1f * x * x * x * x) + (1f - inn) * 0.35f;
                return W(x * L * (inn < 1f ? 0.95f : 1f), Mathf.Sin(a) * b, Mathf.Lerp(rim, low, Mathf.Pow(Mathf.Max(0f, Mathf.Cos(a)), 0.7f)));
            }
            var wood = CampKit.Mul(c.pole, 0.92f); k.Surface((u, v) => Hull(u, v, 1f), 22, 11, (u, v) => { float x = Mathf.Abs(2f * u - 1f); return x > 0.68f && x < 0.8f ? c.paint : CampKit.Mul(wood, 0.8f + 0.5f * Mathf.Abs(v - 0.5f)); }, CampKit.Pole, 2f, 0.6f, p => p - W(0f, 0f, 0.25f));
            k.Surface((u, v) => Hull(u, v, 0.82f), 22, 11, (u, v) => CampKit.Mul(Cut2, 0.62f + 0.55f * Mathf.Abs(v - 0.5f)), CampKit.Pole, 2f, 0.6f, p => W(0f, 0f, 0.6f) - p);
            foreach (float s in new[] { 0f, 1f }) { var rim = new Vector3[18]; for (int i = 0; i < 18; i++) rim[i] = Hull(0.015f + 0.97f * i / 17f, s, 0.92f) + CampKit.Up * 0.004f; k.Tube(rim, _ => 0.03f, 6, k.Vary(c.pole, 0.05f), CampKit.Pole); }
            foreach (float x in new[] { -0.45f, 0.4f }) k.Stick(W(x, -0.3f, 0.13f), W(x, 0.3f, 0.13f), 0.04f, c.pole, false, 0.01f, 0f);
            k.Stick(W(-0.75f, 0.05f, 0.17f), W(0.55f, -0.16f, 0.24f), 0.02f, c.pole, true, 0.01f, 0f); k.Blob(W(0.7f, -0.185f, 0.25f), V3(0.2f, 0.075f, 0.018f), yaw - 0.16f, Cut2, CampKit.Pole, 0.05f);
        }

        // ------------------------------------------------------------ walkways
        /// <summary>Is a stretch of path over water that no plain bridge would do for: planks on posts along it, from the bank to
        /// the deck it goes to, or out to its end (a jetty).</summary>
        void Walkway(List<(Vector3 p, float w)> r, bool[] wet, float[] surf, int a, int b, bool jetty)
        {
            int n = b - a + 1; if (n < 3) return; var c = culture; var pt = new Vector3[n]; var h = new float[n]; var wd = new float[n];
            for (int i = 0; i < n; i++) pt[i] = r[a + i].p; for (int t = 0; t < 3; t++) { var o = (Vector3[])pt.Clone(); for (int i = 1; i < n - 1; i++) pt[i] = (o[i - 1] + o[i] * 2f + o[i + 1]) * 0.25f; }
            float level = -99f; bool any = false; for (int i = 0; i < n; i++) any |= wet[a + i]; for (int i = 0; i < n; i++) if (wet[a + i]) level = Mathf.Max(level, surf[a + i]); level = any ? level + WalkUp : 99f;
            for (int i = 0; i < n; i++) { float g = world.HeightP(pt[i]); h[i] = wet[a + i] ? Mathf.Max(level, g + 0.06f) : Mathf.Max(g + 0.05f, Mathf.Min(level, g + (any ? 0.2f : 0.05f))); if (!wet[a + i] && i != 0 && i != n - 1) h[i] = Mathf.Max(h[i], g + 0.08f); wd[i] = Mathf.Clamp(r[a + i].w, 0.5f, 0.66f); }
            float h0 = h[0], h1 = h[n - 1]; if (DeckAt(pt[0], out float d0, 0.15f)) h0 = d0 - 0.015f; if (DeckAt(pt[n - 1], out float d1, 0.15f)) h1 = d1 - 0.015f;
            h[0] = h0; h[n - 1] = h1; for (int t = 0; t < 10; t++) { var o = (float[])h.Clone(); for (int i = 1; i < n - 1; i++) { h[i] = (o[i - 1] + o[i] + o[i + 1]) / 3f; h[i] = Mathf.Max(h[i], world.HeightP(pt[i]) + 0.05f); } }
            if (jetty) { for (int i = Mathf.Max(0, n - 7); i < n; i++) wd[i] = 0.98f; for (int t = 0; t < 4; t++) { var o = (float[])wd.Clone(); for (int i = 1; i < n - 1; i++) wd[i] = (o[i - 1] + o[i] + o[i + 1]) / 3f; } }      // (it widens to its end)
            for (int i = 0; i < n; i++) pt[i] = pt[i].normalized * (world.BaseR + h[i]);
            var m = LinkFrame(pt[0], pt[n - 1], Lift); var inv = m.inverse; var k = new CampKit(c.seed * 59 + a + n, campSx); var up = CampKit.Up;
            var mid = Vector3.zero; foreach (var p in pt) mid += p; mid /= n; var walk = new Walk { mid = mid, jetty = jetty }; for (int i = 0; i < n; i++) { walk.at.Add((pt[i], h[i], wd[i])); walk.reach = Mathf.Max(walk.reach, (pt[i] - mid).magnitude); }
            Vector3 Side(int i) { var d = pt[Mathf.Min(n - 1, i + 1)] - pt[Mathf.Max(0, i - 1)]; return Vector3.Cross(pt[i].normalized, d).normalized; }
            float len = 0f; var at = new float[n]; for (int i = 1; i < n; i++) { len += (pt[i] - pt[i - 1]).magnitude; at[i] = len; }
            void On(float s, out Vector3 p, out Vector3 side, out float w) { int i = 0; while (i < n - 2 && at[i + 1] < s) i++; float f = Mathf.Clamp01((s - at[i]) / Mathf.Max(1e-4f, at[i + 1] - at[i])); p = Vector3.Lerp(pt[i], pt[i + 1], f); side = Vector3.Lerp(Side(i), Side(i + 1), f).normalized; w = Mathf.Lerp(wd[i], wd[i + 1], f); }
            foreach (float s in new[] { -0.68f, 0.68f }) { var run = new Vector3[n]; for (int i = 0; i < n; i++) run[i] = ToKit(inv, pt[i] + Side(i) * (s * wd[i]) - pt[i].normalized * 0.13f); k.Tube(run, _ => 0.055f, 7, c.pole, CampKit.Pole, null, 0.9f, 0.1f); }
            // (round a bend a board is wider at its outer end: half of what it has to cover there)
            float Edge(float sd, float s, float hw) { On(s, out var p0, out var s0, out float w0); On(s + hw * 2f, out var p1, out var s1, out float w1); return Mathf.Clamp(Vector3.Dot(p1 + s1 * (sd * w1) - p0 - s0 * (sd * w0), (p1 - p0).normalized) * 0.5f, 0.045f, 0.24f) - 0.004f; }
            for (float s = 0f; s < len - 0.04f;)
            {
                float hw = Mathf.Min(k.R(0.085f, 0.145f), (len - s) * 0.5f); On(s + hw, out var p, out var side, out float w); var u = p.normalized; float odd = k.R() < 0.12f ? k.R(0.05f, 0.11f) : 0f, tw = k.R(-0.008f, 0.008f); var al = Vector3.Cross(side, u);
                Plank(k, ToKit(inv, p - side * (w + k.R(-0.02f, 0.03f) + odd) + al * tw), ToKit(inv, p + side * (w + k.R(-0.02f, 0.03f) + odd * 0.4f) - al * tw), up, Edge(-1f, s, hw), 0.055f, c.pole, 0f, 0f, 1f, Edge(1f, s, hw)); s += hw * 2f;
            }
            foreach (float s in new[] { -1f, 1f }) { int m2 = Mathf.Max(3, n / 2); var bat = new Vector3[m2]; for (int i = 0; i < m2; i++) { On(Mathf.Lerp(0.12f, len - 0.12f, i / (m2 - 1f)), out var p, out var side, out float w); bat[i] = ToKit(inv, p + side * (s * (w - 0.1f)) + p.normalized * 0.026f); } k.Tube(bat, _ => 0.03f, 6, CampKit.Mul(c.pole, 0.95f), CampKit.Pole, Cut2, 0.9f, 0.12f); int ties = Mathf.Max(2, Mathf.RoundToInt(len / 0.75f)); for (int i = 0; i < ties; i++) { On(Mathf.Lerp(0.22f, len - 0.22f, i / (ties - 1f)), out var p, out var side, out float w); k.Lash(ToKit(inv, p + side * (s * (w - 0.1f)) + p.normalized * 0.018f), ToKit(inv, p + Vector3.Cross(side, p.normalized)) - ToKit(inv, p), 0.036f, c.cord, 0.055f, 3f, 0.009f); } }      // (poles lashed down along their edges)
            foreach (int e in new[] { 0, n - 1 }) if (!DeckAt(pt[e], out _, 0.2f) && !wet[a + e]) { var o = (pt[e] - pt[e == 0 ? 2 : n - 3]).normalized; var g = pt[e] + o * 0.3f; g = g.normalized * (world.BaseR + world.HeightP(g) + 0.02f); k.Blob(ToKit(inv, g), V3(0.34f, 0.27f, 0.075f), k.R(0f, 3f), Color.Lerp(c.stone, Color.white, 0.06f), CampKit.Stone, 0.16f); }      // (a flat stone at the bank)
            bool small = len < 2.6f; int posts = small ? 1 : Mathf.RoundToInt(len / 1.45f), rail = (a + n) % 2 == 0 ? 1 : -1; Vector3 last = default; bool had = false;
            for (int i = 0; i <= posts; i++)
            {   // legs in pairs; on one side they stand up past the boards with a rope between them
                float s = Mathf.Lerp(0.25f, len - 0.2f, i / (float)posts); On(s, out var p, out var side, out float w);
                foreach (int sd in new[] { -1, 1 })
                {
                    var g = p + side * (sd * (w + 0.05f)); if (DeckAt(g, out _, 0.05f)) { if (sd == rail) had = false; continue; }
                    bool tall = sd == rail && !small || jetty && i == posts; float bed = world.HeightP(g), low = Mathf.Max(bed - 0.3f, p.magnitude - world.BaseR - 4f); var foot = g.normalized * (world.BaseR + low); var head = g + g.normalized * (tall ? 0.68f + k.R(-0.05f, 0.06f) : 0.07f);
                    k.Stick(ToKit(inv, foot), ToKit(inv, head), 0.058f, c.pole, false, 0.012f, 0.1f); k.Lash(ToKit(inv, g - g.normalized * 0.05f), up, 0.06f, c.cord, 0.09f, 4f, 0.01f);
                    if (sd == rail && !small) { var tie = ToKit(inv, g + g.normalized * 0.56f); if (had) Rope(k, last, tie, 0.1f, c.cord); last = tie; had = true; }
                }
            }
            if (jetty)
            {
                On(len - 0.7f, out var p, out var side, out float w); var end = p - side * (rail * (w + 0.6f)); if (world.WaterOver(end, out float es) && es - world.HeightP(end) > 0.22f) { walk.boat = end; walk.boatFw = pt[n - 1] - pt[Mathf.Max(0, n - 5)]; }
                On(len - 0.3f, out p, out side, out w); k.Pot(ToKit(inv, p + side * (rail * w * 0.62f)), 0.15f, true, c, false); jettiesOn++;
            }
            walks.Add(walk); walksOn++; Bit(k, m);
        }

        /// <summary>A torch out in the water stands on three stakes bound together.</summary>
        void Piles()
        {
            foreach (var t in torchP)
            {
                if (!world.SpotAt(t).wet || DeckAt(t, out _) || !world.WaterOver(t, out float s)) continue; var m = LinkFrame(t, homeP, 0f); var k = new CampKit(culture.seed * 11 + Mathf.RoundToInt(t.x * 7f), campSx); float top = s + 0.2f - world.HeightP(t);
                for (int i = 0; i < 4; i++) { var o = CampKit.Dir(i * 1.571f + 0.4f); k.Stick(o * 0.24f - CampKit.Up * 0.3f, o * 0.085f + CampKit.Up * (top + k.R(-0.05f, 0.1f)), 0.062f, culture.pole, false, 0.02f, 0.1f); } k.Lash(CampKit.Up * (top - 0.1f), CampKit.Up, 0.16f, culture.cord, 0.12f, 5f, 0.013f); k.Blob(CampKit.Up * (top - 0.03f), V3(0.13f, 0.13f, 0.05f), 0f, culture.pole, CampKit.Pole, 0.1f, true); Bit(k, m);
            }
        }
    }
}
