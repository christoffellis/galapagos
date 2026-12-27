using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>What a village grows between its buildings (TRIBAL.md section 16), from where they stand and where the paths run:
    /// lines hung from hut to hut, a seat and pots where neighbours' doors are near, steps where a path climbs, a bridge
    /// where it crosses water, a gate where it meets a fence. Looks only: the sim knows none of it. All but the gates are two
    /// meshes (the huts', the paths'), made again when something they came from has moved; the paths' waits till it's put down.</summary>
    public sealed partial class EvoNests
    {
        public struct Linked { public int lines, seats, steps, bridges, gates; public override string ToString() => $"{lines} lines, {seats} seats, {steps} steps, {bridges} bridges, {gates} gates"; }
        public Linked linked; public float linksMs, pathsMs; public bool linksHeld;
        Mesh linkMesh, pathMesh; Matrix4x4 linkAt; int linkSig, pathSig; float linkTime = -9f; readonly List<CombineInstance> linkBits = new List<CombineInstance>();
        readonly List<Vector3> yardSpots = new List<Vector3>(); readonly List<(Vector3 p, float r)> linkSpots = new List<(Vector3, float)>();
        struct Stand { public HutDesign d; public Matrix4x4 at, inv; public List<CampHut.Doorway> doors; }
        readonly List<Stand> stands = new List<Stand>();
        List<(Vector3 a, Vector3 b, float w)> Paths => world.cover?.memory?.paths;

        int LinkSig()
        {
            unchecked
            {
                int s = 17; void H(Vector3 p) { s = s * 31 + Mathf.RoundToInt(p.x * 20f); s = s * 31 + Mathf.RoundToInt(p.y * 20f); s = s * 31 + Mathf.RoundToInt(p.z * 20f); }
                s = s * 31 + (culture?.Key ?? 0); s = s * 31 + world.groundVersion;
                for (int q = 0; q < hutP.Count; q++) { H(hutP[q]); H(FaceAt(hutFace, q)); s = s * 31 + (Cleared(q) ? 1 : DesignAt(q)?.Key ?? 0); s = s * 31 + (CultAt(hutCult, q)?.Key ?? 0); s = s * 31 + (q >= hutT.Count || hutT[q] > 3f ? 1 : 0); }
                var pt = Paths; if (pt != null) foreach (var (a, b, w) in pt) { H(a); H(b); }
                for (int c = 0; c < SimKernel.NCAMP; c++) if (campOn[c]) { H(campP[c]); if (walls != null && walls[c] != null) foreach (var p in walls[c]) H(p); }
                foreach (var d in decks) if (d.on) s = s * 31 + Mathf.RoundToInt(d.h * 50f); foreach (var t in torchP) H(t); if (homeOn) H(homeP); if (hearthOn) H(hearthP); if (larderOn) H(larderP); if (middenOn) H(middenP); if (woodN > 0) H(woodP);
                return s;
            }
        }

        void DrawLinks(Vector3 camPos)
        {
            if (!homeOn || hutP.Count == 0 || culture == null) { if (linkMesh != null) Drop(ref linkMesh); if (pathMesh != null) Drop(ref pathMesh); linkSig = pathSig = 0; walks.Clear(); canoes.Clear(); NoWays(); int g = linked.gates; linked = default; linked.gates = g; return; }
            int sig = LinkSig(); float now = Time.realtimeSinceStartup;
            if (sig != linkSig && (builtAtOnce || now - linkTime > 0.12f)) { linkSig = sig; MakeLinks(); linkTime = Time.realtimeSinceStartup; linksMs = (linkTime - now) * 1000f; }
            else if (sig != pathSig && sig == linkSig && !linksHeld) { pathSig = sig; MakePathLinks(); pathsMs = (Time.realtimeSinceStartup - now) * 1000f; }
            if (!CampClose(homeP, camPos, out _)) return; if (linkMesh != null) Add(linkMesh, linkAt); if (pathMesh != null) Add(pathMesh, pathLinkAt);
        }

        void MakeLinks()
        {
            linked.lines = linked.seats = 0; Drop(ref linkMesh); linkBits.Clear(); linkSpots.Clear(); stands.Clear();
            for (int q = 0; q < hutP.Count; q++)
            {
                if (Cleared(q) || q < hutT.Count && hutT[q] <= 3f) { stands.Add(default); continue; }
                var d = DesignAt(q) ?? HutAsBuilt(q); var at = HutPlace(q); stands.Add(new Stand { d = d, at = at, inv = at.inverse, doors = CampHut.DoorsOf(d) });
            }
            linkAt = LinkFrame(homeP, homeP + Vector3.Cross(homeP, Vector3.right), 0f);
            HutLines(); Seats(); Piles(); linkMesh = Joined("Village_Links");
        }
        Matrix4x4 pathLinkAt;
        void MakePathLinks()
        {
            linked.steps = linked.bridges = 0; Drop(ref pathMesh); linkBits.Clear(); bridgeSpots.Clear(); pathLinkAt = linkAt; walks.Clear(); walksOn = jettiesOn = 0; PathWorks(); pathMesh = Joined("Village_PathLinks"); MakeWays();
        }
        readonly List<Vector3> bridgeSpots = new List<Vector3>();
        Mesh Joined(string name)
        {
            if (linkBits.Count == 0) return null; var all = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; all.CombineMeshes(linkBits.ToArray(), true, true); all.RecalculateBounds();
            foreach (var b in linkBits) if (Application.isPlaying) Object.Destroy(b.mesh); else Object.DestroyImmediate(b.mesh); linkBits.Clear(); return all;
        }

        /// <summary>A level frame standing `down` metres under the ground at p, its z toward `to`.</summary>
        Matrix4x4 LinkFrame(Vector3 p, Vector3 to, float down)
        {
            var up = p.normalized; var f = Vector3.ProjectOnPlane(to - p, up); if (f.sqrMagnitude < 1e-6f) f = Vector3.ProjectOnPlane(Vector3.right, up);
            return Matrix4x4.TRS(up * (world.BaseR + world.HeightP(p) - down), Quaternion.LookRotation(f.normalized, up), Vector3.one);
        }
        /// <summary>From the world to a kit's own frame (z up), for a thing that stands at m.</summary>
        Vector3 ToKit(in Matrix4x4 inv, Vector3 w) { var l = inv.MultiplyPoint3x4(w); return new Vector3(campSx * l.x, campSx * l.z, l.y); }
        void Bit(CampKit k, in Matrix4x4 m) { var mesh = k.Done("bit"); linkBits.Add(new CombineInstance { mesh = mesh, transform = linkAt.inverse * m }); }
        Vector3 OnGround(Vector3 p, float h = 0f) => p.normalized * (world.BaseR + world.HeightP(p) + h);
        static float FromSeg(Vector3 p, Vector3 a, Vector3 b) { var d = b - a; return (a + d * Mathf.Clamp01(Vector3.Dot(p - a, d) / Mathf.Max(1e-5f, d.sqrMagnitude)) - p).magnitude; }

        // ------------------------------------------------------------ from hut to hut
        /// <summary>Where on hut q a line toward `to` would be tied.</summary>
        bool Tie(int q, Vector3 to, out Vector3 at)
        {
            var s = stands[q]; at = default; var o = s.inv.MultiplyPoint3x4(to); var dir = new Vector3(o.x, o.y, 0f).normalized;
            foreach (float h in new[] { 1.3f, 1.1f, 0.9f, 0.72f }) if (s.d.Hit(dir * 4f + Vector3.forward * h, -dir, out var p) >= 0) { at = s.at.MultiplyPoint3x4(p - dir * 0.06f); return true; }
            return false;
        }
        /// <summary>In front of a door on the ground (m: how much to either side counts).</summary>
        bool InDoorway(Vector3 w, float m, float reach)
        {
            foreach (var s in stands)
            {
                if (s.d == null) continue; var p = s.inv.MultiplyPoint3x4(w); if (new Vector2(p.x, p.y).sqrMagnitude > 25f) continue;
                foreach (var dw in s.doors) { if (dw.z > 0.05f) continue; var o = p - dw.at; float f = o.x * dw.dir.x + o.y * dw.dir.y; if (f > -0.2f && f < reach && Mathf.Abs(o.x * dw.dir.y - o.y * dw.dir.x) < 0.38f + m) return true; }
            }
            return false;
        }

        void HutLines()
        {
            var pairs = new List<(float L, int i, int j, Vector3 a, Vector3 b)>(); int n = stands.Count;
            for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++)
            {
                if (stands[i].d == null || stands[j].d == null || (hutP[i] - hutP[j]).sqrMagnitude > 100f || !Tie(i, hutP[j], out var a) || !Tie(j, hutP[i], out var b)) continue;
                float L = (b - a).magnitude; if (L < 0.6f || L > 6f || Vector3.Dot(b - a, hutP[j] - hutP[i]) <= 0f) continue; pairs.Add((L, i, j, a, b));
            }
            pairs.Sort((x, y) => x.L.CompareTo(y.L)); var held = new int[n];
            foreach (var (L, i, j, a, b) in pairs)
            {
                if (linked.lines >= 14) break; if (held[i] >= 2 || held[j] >= 2) continue; bool clear = true; float sag = 0.05f + 0.055f * L; var up = a.normalized;
                for (float t = 0.06f; t < 0.95f && clear; t += 0.08f)
                {
                    var p = Vector3.Lerp(a, b, t) - up * (sag * 4f * t * (1f - t)); if (p.magnitude - world.BaseR - world.HeightP(p) < 0.4f || InDoorway(p, 0f, 1.1f)) clear = false;
                    for (int h = 0; h < n && clear; h++) if (h != i && h != j && stands[h].d != null && stands[h].d.Covers(stands[h].inv.MultiplyPoint3x4(p), 0.1f)) clear = false;
                    foreach (var tp in torchP) if ((tp.normalized * p.magnitude - p).sqrMagnitude < 0.2f) clear = false;
                }
                if (!clear) continue; held[i]++; held[j]++; linked.lines++; HangLine(a, b, sag, i * 31 + j);
            }
        }

        /// <summary>A cord with things on it: strips of colour, skins, or gourds with a light in them.</summary>
        void HangLine(Vector3 wa, Vector3 wb, float sag, int id)
        {
            var c = culture; var m = LinkFrame(wa, wb, 0f); var inv = m.inverse; Vector3 a = ToKit(inv, wa), b = ToKit(inv, wb), ab = b - a; float L = ab.magnitude; var k = new CampKit(c.seed * 71 + id, campSx); var up = CampKit.Up;
            Vector3 On(float t) => a + ab * t - up * (sag * 4f * t * (1f - t)); int ns = Mathf.Max(8, Mathf.RoundToInt(L * 4f)); var run = new Vector3[ns]; for (int s = 0; s < ns; s++) run[s] = On(s / (ns - 1f)); k.Tube(run, _ => 0.014f, 5, c.cord, CampKit.Straw);
            var al = new Vector3(ab.x, ab.y, 0f).normalized; var side = new Vector3(-al.y, al.x, 0f); int kind = (id * 7 + c.motif) % 3; int nf = Mathf.Max(2, Mathf.RoundToInt(L / (kind == 0 ? 0.24f : kind == 1 ? 0.36f : 0.55f)));
            for (int f = 0; f < nf; f++)
            {
                float t = (f + 0.5f) / nf; var at = On(t); float r = k.R();
                if (kind == 2)
                {
                    float g = k.R(0.075f, 0.1f), dn = k.R(0.1f, 0.2f); k.Stem(at, at - up * (dn * 0.5f), at - up * dn, 0.008f, c.cord); var cc = Color.Lerp(new Color(0.95f, 0.62f, 0.22f), new Color(0.85f, 0.42f, 0.18f), r); cc.a = 0.35f;
                    k.Blob(at - up * (dn + g), new Vector3(g, g, g * 1.1f), r * 6f, cc, CampKit.Plain, 0.05f); k.Blob(at - up * (dn + 0.01f), new Vector3(g * 0.45f, g * 0.45f, 0.022f), 0f, c.pole, CampKit.Pole, 0f, true); continue;
                }
                bool skin = kind == 1; float w = skin ? k.R(0.11f, 0.15f) : 0.075f, h = skin ? k.R(0.28f, 0.38f) : k.R(0.17f, 0.23f), sw = (r - 0.5f) * 0.12f; var tone = skin ? k.Vary(r < 0.3f ? c.paint : c.hide, 0.12f) : f % 3 == 0 ? c.paint : f % 3 == 1 ? c.paint2 : c.straw;
                k.Surface((u, v) => at + al * ((u - 0.5f) * 2f * w * (skin ? 1f - 0.22f * Mathf.Sin(v * 3.1f) : 1f - 0.85f * v)) - up * (h * v - 0.005f) + side * (sw * v * v + 0.014f * Mathf.Sin(u * 5f + f)), 4, 5, (u, v) => CampKit.Mul(tone, 1.06f - 0.2f * v), CampKit.Hide, 0.4f, 0.4f, _ => side, true);
            }
            Bit(k, m);
        }

        // ------------------------------------------------------------ between neighbours' doors
        /// <summary>Room on the ground for something r wide: off the paths, clear of every building and doorway.</summary>
        bool LinkRoom(Vector3 p, float r)
        {
            bool Near(Vector3 o, float m) => (o.normalized * p.magnitude - p).sqrMagnitude < m * m;
            foreach (var s in stands) if (s.d != null && s.d.Covers(s.inv.MultiplyPoint3x4(p), r + 0.12f)) return false;
            if (InDoorway(p, r, 1.3f + r)) return false;
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (!campOn[c]) continue; if (walls != null && walls[c] != null && walls[c].Count >= 2) { for (int i = 0; i + (wallClosed[c] ? 0 : 1) < walls[c].Count; i++) if (FromSeg(p, walls[c][i], walls[c][(i + 1) % walls[c].Count]) < r + 0.4f) return false; }
                else if (Near(campP[c], EvoPossession.CampSize[c] + r + 0.3f)) return false;
            }
            foreach (var t in torchP) if (Near(t, r + 0.4f)) return false; foreach (var y in yardSpots) if (Near(y, r + 0.8f)) return false; foreach (var (o, or) in linkSpots) if (Near(o, r + or + 0.3f)) return false;
            if (Near(homeP, 3f + r) || hearthOn && Near(hearthP, 2.6f + r) || larderOn && Near(larderP, 1.7f + r) || middenOn && Near(middenP, 1.4f + r) || woodN > 0 && Near(woodP, 1.3f + r)) return false;
            var pt = Paths; if (pt != null) foreach (var (a, b, w) in pt) if (FromSeg(p, a, b) < w * 0.8f + r) return false; return !world.SpotAt(p).wet;
        }
        bool DoorOf(int q, out Vector3 at) { at = default; var s = stands[q]; if (s.d == null || s.doors.Count == 0 || s.doors[0].z > 0.05f) return false; at = s.at.MultiplyPoint3x4(s.doors[0].at + s.doors[0].dir * 1.1f); return true; }

        void Seats()
        {
            var used = new bool[stands.Count];
            for (int i = 0; i < stands.Count && linked.seats < 6; i++)
            {
                if (used[i] || !DoorOf(i, out var a)) continue; int with = -1; float bd = 6.5f; Vector3 b = default;
                for (int j = 0; j < stands.Count; j++) if (j != i && !used[j] && DoorOf(j, out var o) && (o - a).magnitude < bd) { bd = (o - a).magnitude; with = j; b = o; }
                if (with < 0) continue; var mid = (a + b) * 0.5f; EvoPlanet.Frame(mid, out var e, out var n, out _);
                for (int t = 0; t < 40; t++)
                {   // as near the middle as there's room
                    float an = t * 2.4f, rr = 0.32f * Mathf.Sqrt(t); var p = mid + (e * Mathf.Cos(an) + n * Mathf.Sin(an)) * rr; if (!LinkRoom(p, 0.55f)) continue;
                    used[i] = used[with] = true; linked.seats++; linkSpots.Add((p, 0.55f)); Seat(p, (a + b) * 0.5f, i); break;
                }
            }
        }
        void Seat(Vector3 p, Vector3 to, int id)
        {
            var c = culture; var m = LinkFrame(p, (to - p).sqrMagnitude > 0.05f ? to : homeP, 0f); var k = new CampKit(c.seed * 97 + id, campSx); float s = campSx;
            k.Log(new Vector3(-0.42f, -0.12f * s, 0.12f), new Vector3(0.42f, -0.12f * s, 0.13f), 0.12f, c.pole);
            k.Pot(new Vector3(0.36f, 0.26f * s, 0f), 0.12f, false, c, false); k.Pot(new Vector3(0.12f, 0.34f * s, 0f), 0.085f, true, c, false); k.Litter(12, 0.1f, 0.55f, c.straw); Bit(k, m);
        }

        // ------------------------------------------------------------ along the paths
        /// <summary>Along every path: steps where it climbs, a bridge from bank to bank.</summary>
        void PathWorks()
        {
            var pt = Paths; if (pt == null) return; int i = 0;
            while (i < pt.Count)
            {
                var run = new List<(Vector3 p, float w)>(); int j = i; bool own = i < world.cover.memory.ownPaths;
                do { var (a, b, w) = pt[j]; int n = Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / 0.25f)); for (int q = 0; q < n; q++) run.Add((OnGround(Vector3.Lerp(a, b, q / (float)n)), w)); j++; } while (j < pt.Count && (pt[j].a - pt[j - 1].b).sqrMagnitude < 1e-4f);
                run.Add((OnGround(pt[j - 1].b), pt[j - 1].w)); i = j; Along(run, own);
            }
        }
        void Along(List<(Vector3 p, float w)> r, bool own)
        {
            var wet = new bool[r.Count]; var surf = new float[r.Count]; for (int q = 0; q < r.Count; q++) wet[q] = world.WaterOver(r[q].p, out surf[q]);
            for (int q = 1, dry = 0; q < r.Count; q++) { if (!wet[q]) { dry++; continue; } if (dry > 0 && dry < 8 && q > dry) for (int z = q - dry; z < q; z++) wet[z] = true; dry = 0; }      // (an islet a stride or two long: over it too)
            // over water, but for what's a deck already: from bank to bank a bridge, else a walkway
            var deck = new bool[r.Count]; for (int q = 0; q < r.Count; q++) deck[q] = DeckAt(r[q].p, out _, -0.12f); bool[] over = null;
            for (int q = 0; q < r.Count; q++)
            {
                if (!wet[q] || deck[q]) continue; int e = q; while (e < r.Count && wet[e] && !deck[e]) e++; bool fromDeck = q > 0 && deck[q - 1], toDeck = e < r.Count && deck[e], ends = e >= r.Count, starts = q == 0;
                if (!fromDeck && !toDeck && !ends && !starts && (r[e - 1].p - r[q].p).magnitude < 12.5f) { q = e; continue; }
                if ((ends || starts) && !own && !fromDeck && !toDeck) { q = e; continue; }                       // (the village's own way down to the water)
                int a = fromDeck ? q - 1 : Mathf.Max(0, q - 5), b = toDeck ? e : Mathf.Min(r.Count - 1, e + 4); if (starts && !ends) { r.Reverse(); System.Array.Reverse(wet); System.Array.Reverse(surf); System.Array.Reverse(deck); q = -1; continue; }
                Walkway(r, wet, surf, a, b, ends && own); for (int z = q; z < e; z++) deck[z] = true; q = e;
            }
            over = new bool[r.Count]; for (int q = 0; q < r.Count; q++) foreach (var d in decks) if (d.on && (d.p - r[q].p).sqrMagnitude < 25f) { var o = d.inv.MultiplyPoint3x4(r[q].p.normalized * (world.BaseR + d.h)); if (o.x > -d.back + 0.1f && o.x < d.front - 0.1f && Mathf.Abs(o.y) < d.side - 0.1f) over[q] = true; }
            for (int q = 1; q < r.Count; q++)
            {   // a deck that reaches over the bank: boards down to the ground
                if (over[q] == over[q - 1] || wet[q] && wet[q - 1]) continue; int up = over[q] ? q : q - 1, to = over[q] ? -1 : 1; if (up + to < 0 || up + to >= r.Count || wet[up + to]) continue;
                if (!DeckAt(r[up].p, out float dh) || dh - world.HeightP(r[up + to].p) < 0.22f) continue; int reach = Mathf.Clamp(Mathf.CeilToInt((dh - world.HeightP(r[up + to].p)) / 0.12f), 4, 9), a = Mathf.Max(0, to < 0 ? up - reach : up), b = Mathf.Min(r.Count - 1, to < 0 ? up : up + reach);
                var none = new bool[r.Count]; Walkway(r, none, surf, a, b, false); for (int z = a; z <= b; z++) deck[z] = true;
            }
            for (int q = 1; q < r.Count; q++)
            {
                if (!wet[q] || wet[q - 1] || deck[q]) continue; int e = q; while (e < r.Count && wet[e]) e++; if (e >= r.Count) break;      // (it ends in the water: a way down to it)
                int a = Mathf.Max(0, q - 3), b = Mathf.Min(r.Count - 1, e + 2); if ((r[b].p - r[a].p).magnitude < 14f && linked.bridges < 4 && !Bridged(r[(a + b) / 2].p)) { linked.bridges++; bridgeSpots.Add(r[(a + b) / 2].p); Bridge(r, surf, a, b); } q = e;
            }
            float since = 9f;
            for (int q = 2; q + 2 < r.Count && linked.steps < 60; q++)
            {
                since += (r[q].p - r[q - 1].p).magnitude; if (wet[q] || since < 0.4f || wet[q - 2] || wet[q + 2]) continue; float run = Vector3.ProjectOnPlane(r[q + 2].p - r[q - 2].p, r[q].p.normalized).magnitude, rise = Mathf.Abs(r[q + 2].p.magnitude - r[q - 2].p.magnitude);
                if (run < 0.2f || rise / run < 0.24f) continue; bool clash = false; foreach (var s in stands) if (s.d != null && s.d.Covers(s.inv.MultiplyPoint3x4(r[q].p), 0.2f)) clash = true; if (clash) continue; since = 0f; linked.steps++; Step(r[q].p, r[q + 1].p - r[q - 1].p, r[q].w, q);
            }
        }
        bool Bridged(Vector3 p) { foreach (var o in bridgeSpots) if ((o - p).sqrMagnitude < 6f) return true; return false; }

        void Step(Vector3 p, Vector3 dir, float w, int id)
        {
            var c = culture; const float down = 1f; var m = LinkFrame(p, p + dir, down); var inv = m.inverse; var side = Vector3.Cross(p.normalized, dir).normalized; float half = Mathf.Clamp(w * 0.85f, 0.35f, 0.75f); var k = new CampKit(c.seed * 13 + id * 7, campSx);
            Vector3 a = ToKit(inv, OnGround(p - side * half, 0.02f)), b = ToKit(inv, OnGround(p + side * half, 0.02f));
            if (c.wall == HutWall.Stone)
            {   // flat stones of all sizes, bedded in, with a pebble or two at their ends
                float yaw = Mathf.Atan2(b.y - a.y, b.x - a.x), x = 0f; var cross = Vector3.Cross(CampKit.Up, b - a).normalized;
                while (x < 0.93f) { float sw = Mathf.Min(k.R(0.24f, 0.55f), 1f - x); if (1f - x - sw < 0.18f) sw = 1f - x; k.Blob(Vector3.Lerp(a, b, x + sw * 0.5f) + cross * k.R(-0.05f, 0.05f) - CampKit.Up * k.R(0f, 0.02f), new Vector3(sw * half * 1.02f, k.R(0.13f, 0.2f), k.R(0.055f, 0.08f)), yaw + k.R(-0.14f, 0.14f), k.Vary(c.stone, 0.12f), CampKit.Stone, 0.3f); x += sw; }
                for (int q = 0; q < 3; q++) { bool left = k.R() < 0.5f; k.Blob((left ? a : b) + (b - a).normalized * ((left ? -1f : 1f) * k.R(0.05f, 0.14f)) + cross * k.R(-0.15f, 0.15f), new Vector3(0.06f, 0.05f, 0.045f) * k.R(0.7f, 1.3f), k.R() * 6f, c.stone, CampKit.Stone, 0.3f, true); }
            }
            else { k.Stick(a, b, 0.06f, c.pole, false, 0.02f, 0f); foreach (float t in new[] { 0.12f, 0.88f }) { var at = Vector3.Lerp(a, b, t); var f = Vector3.Cross(b - a, CampKit.Up).normalized * 0.07f; k.Stick(at + f - CampKit.Up * 0.15f, at + f + CampKit.Up * 0.09f, 0.02f, c.pole, true, 0.02f, 0f); } }
            Bit(k, m);
        }

        /// <summary>Poles laid across two stringers from bank to bank, arched a little, on posts in the bed, a rope to hold.</summary>
        void Bridge(List<(Vector3 p, float w)> r, float[] surf, int ia, int ib)
        {
            var c = culture; Vector3 A = r[ia].p, B = r[ib].p; float hA = A.magnitude - world.BaseR, hB = B.magnitude - world.BaseR, low = Mathf.Min(hA, hB), top = -9f; for (int q = ia; q <= ib; q++) { low = Mathf.Min(low, r[q].p.magnitude - world.BaseR); if (surf[q] > -50f) top = Mathf.Max(top, surf[q]); }
            float L = (B - A).magnitude, half = Mathf.Clamp(r[ia].w * 0.85f, 0.45f, 0.7f), arch = Mathf.Max(0.1f + 0.05f * L, top + 0.32f - (hA + hB) * 0.5f); var mid = (A + B) * 0.5f; var side = Vector3.Cross(mid.normalized, B - A).normalized;
            var m = LinkFrame(A, B, hA - low + 1f); var inv = m.inverse; var k = new CampKit(c.seed * 53 + ia, campSx);
            Vector3 W(float t, float s, float up) { var p = Vector3.Lerp(A, B, t) + side * s; return p.normalized * (world.BaseR + Mathf.Lerp(hA, hB, t) + arch * 4f * t * (1f - t) + up); } Vector3 K(float t, float s, float up) => ToKit(inv, W(t, s, up));
            int ns = Mathf.Max(6, Mathf.RoundToInt(L / 0.5f)); foreach (float s in new[] { -0.7f, 0.7f }) { var run = new Vector3[ns + 1]; for (int q = 0; q <= ns; q++) run[q] = K(q / (float)ns, s * half, -0.03f); k.Tube(run, _ => 0.065f, 7, c.pole, CampKit.Pole, null, 0.9f, 0.1f); }
            int np = Mathf.RoundToInt(L / 0.125f); for (int q = 0; q <= np; q++) { float t = q / (float)np; k.Stick(K(t, -half - k.R(0.02f, 0.1f), 0.06f), K(t, half + k.R(0.02f, 0.1f), 0.06f), k.R(0.05f, 0.062f), k.Vary(c.pole, 0.14f), false, 0.012f, 0.05f); }
            int nq = Mathf.Max(2, Mathf.RoundToInt(L / 1.3f));
            foreach (float s in new[] { -1f, 1f })
            {
                Vector3 last = default; for (int q = 0; q <= nq; q++)
                {
                    float t = Mathf.Lerp(0.04f, 0.96f, q / (float)nq); var g = Vector3.Lerp(A, B, t) + side * (s * (half + 0.08f)); var foot = ToKit(inv, OnGround(g, -0.2f)); var head = K(t, s * (half + 0.08f), 0.62f); k.Stick(foot, head, 0.042f, c.pole, false, 0.015f, 0.2f); k.Lash(K(t, s * (half + 0.08f), 0.02f), CampKit.Up, 0.05f, c.cord, 0.09f); var tie = K(t, s * (half + 0.08f), 0.55f);
                    if (q > 0) { var rope = new Vector3[7]; for (int z = 0; z < 7; z++) { float u = z / 6f; rope[z] = Vector3.Lerp(last, tie, u) - CampKit.Up * (0.1f * 4f * u * (1f - u)); } k.Tube(rope, _ => 0.016f, 5, c.cord, CampKit.Straw); } last = tie;
                }
            }
            Bit(k, m);
        }

        // ------------------------------------------------------------ where a path meets a fence
        /// <summary>Does a path you laid run through this stretch of wall?</summary>
        bool PathThrough(Vector3 p0, Vector3 p1)
        {
            var pt = Paths; if (pt == null || pt.Count == 0) return false; var up = p0.normalized; var d = Vector3.ProjectOnPlane(p1 - p0, up); float L = d.magnitude; if (L < 0.3f) return false; d /= L; var s = Vector3.Cross(up, d);
            for (int i = 0; i < world.cover.memory.ownPaths && i < pt.Count; i++)
            {
                var (a, b, _) = pt[i]; Vector3 oa = a - p0, ob = b - p0; float ya = Vector3.Dot(oa, s), yb = Vector3.Dot(ob, s); if (ya > 0f == yb > 0f) continue; float t = ya / (ya - yb), x = Mathf.Lerp(Vector3.Dot(oa, d), Vector3.Dot(ob, d), t); if (x >= 0f && x < L) return true;
            }
            return false;
        }
    }
}
