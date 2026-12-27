using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using EvolutionReplay.Net;

namespace EvolutionReplay
{
    /// <summary>The basic shapes a building is put together from. The first three are flat on top, so another can stand on
    /// them; the rest are roofs (or whole tents, on the ground).</summary>
    public enum PieceKind { Box, Round, Posts, Dome, Cone, Pyramid, Gable, Arch, Wedge }

    /// <summary>One shape of a building. Frame as CampHut's: metres, z up, the building's door side on +x.</summary>
    [Serializable]
    public struct HutPiece
    {
        public PieceKind kind;
        public float x, y, w, d, h;            // its middle; its length along its own x, along its own y, its height
        public float turn;                     // degrees, x toward y
        public float taper;                    // how much narrower its top is (flat ones)
        public float curve;                    // flat ones: -1 pinched in .. 1 bellied out; roofs: -1 swooping .. 0 straight .. 1 domed
        public float corner;                   // 0 square .. 1 as round as it goes (box, posts, pyramid)
        public float eave;                     // how far a roof hangs out, metres
        public int cover;                      // what it's covered with: 0 as such a shape would be, 1 wall, 2 roof
        public bool door; public float side;   // a doorway, and which way it looks (degrees from its own x)
        public int windows;                    // spread round the rest of it
        public int on;                         // the piece it stands on (-1: the ground)

        public bool Flat => kind <= PieceKind.Posts;
        public bool Ridge => kind == PieceKind.Gable || kind == PieceKind.Arch;
        public bool Oval => kind == PieceKind.Round || kind == PieceKind.Cone || kind == PieceKind.Dome;
        public bool Doors => kind != PieceKind.Posts && kind != PieceKind.Wedge;
        public bool AsWall => cover == 1 || (cover == 0 && Flat);

        /// <summary>How far in its corners are rounded off, in metres.</summary>
        public float Rc => Mathf.Lerp(0.09f, Mathf.Min(w, d) * 0.5f, corner);

        /// <summary>A roof's height (0..1) at r of the way out from its middle (or ridge).</summary>
        public float Prof(float r)
        {
            float q = 1f - r, cv = curve * 0.95f;
            return cv >= 0f ? Mathf.Lerp(q, Mathf.Sqrt(Mathf.Max(0f, 1f - r * r)), cv) : Mathf.Lerp(q, 1f - Mathf.Sqrt(Mathf.Max(0f, 1f - q * q)), -cv);
        }
        /// <summary>..and how far out it is at t of its height.</summary>
        public float Out(float t)
        {
            float a = 0f, b = 1f;
            for (int i = 0; i < 14; i++) { float m = (a + b) * 0.5f; if (Prof(m) > t) a = m; else b = m; }
            return (a + b) * 0.5f;
        }
        /// <summary>How wide a flat one is at t of its height, against its foot.</summary>
        public float Girth(float t) => (1f - taper * t) * (1f + 0.16f * curve * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t)));

        bool InPlan(float px, float py, float k, float m)
        {
            float A = w * 0.5f * k - m, B = d * 0.5f * k - m; if (A <= 0f || B <= 0f) return false;
            px = Mathf.Abs(px); py = Mathf.Abs(py);
            if (Oval) return px * px / (A * A) + py * py / (B * B) <= 1f;
            if (px > A || py > B) return false;
            float r = Mathf.Min(Rc * k, Mathf.Min(A, B)), cx = px - (A - r), cy = py - (B - r);
            return cx <= 0f || cy <= 0f || cx * cx + cy * cy <= r * r;
        }

        /// <summary>Is a point (its own frame, z up from its foot) inside it, by m at least?</summary>
        public bool Has(Vector3 p, float m = 0f)
        {
            float t = p.z / h; if (t < 0f || t > 1f) return false;
            if (kind == PieceKind.Wedge) return Mathf.Abs(p.y) < d * 0.5f - m && p.x > -w * 0.5f + m && p.x < w * 0.5f - w * t - m;
            if (Flat) return InPlan(p.x, p.y, Girth(t), m);
            float k = Out(t);
            return Ridge ? Mathf.Abs(p.x) < w * 0.5f - m && Mathf.Abs(p.y) < d * 0.5f * k - m : InPlan(p.x, p.y, k, m);
        }

        /// <summary>From the building's frame to its own, along the ground.</summary>
        public Vector2 Own(float px, float py) { float a = turn * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a); px -= x; py -= y; return new Vector2(px * c + py * s, -px * s + py * c); }
        public Vector2 Off(float ox, float oy) { float a = turn * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a); return new Vector2(x + ox * c - oy * s, y + ox * s + oy * c); }
        /// <summary>Does its top reach over a point (the building's frame)?</summary>
        public bool TopOver(float px, float py) { var o = Own(px, py); return Flat && InPlan(o.x, o.y, 1f - taper, 0f); }
    }

    /// <summary>A building of your own making (TRIBAL.md section 15): a few shapes, side by side and one on another, two
    /// levels at most and a roof. It's only a form: what it's made of comes from the style it stands in (CampBlocks).
    /// One is never changed once it's in use: an edit works on a Copy.</summary>
    [Serializable]
    public sealed class HutDesign
    {
        public string name = "";
        public List<HutPiece> pieces = new List<HutPiece>();

        public const int Most = 12, Levels = 2;
        public const float Reach = 2.05f, Tallest = 4.4f;       // from the middle: what a hut's cleared ground holds; in all
        public const float SizeMin = 0.3f, SizeMax = 3.2f;

        public HutDesign Copy() => new HutDesign { name = name, pieces = new List<HutPiece>(pieces) };
        public int Count => pieces.Count;

        /// <summary>A new shape of a kind, at the sizes it's usually wanted in.</summary>
        public static HutPiece New(PieceKind k)
        {
            var p = new HutPiece { kind = k, w = 1.8f, d = 1.8f, h = 1f, on = -1 };
            switch (k)
            {
                case PieceKind.Posts: p.h = 1.1f; break;
                case PieceKind.Dome: p.curve = 1f; break;
                case PieceKind.Cone: p.h = 1.3f; p.eave = 0.15f; break;
                case PieceKind.Pyramid: p.h = 1.1f; p.eave = 0.15f; break;
                case PieceKind.Gable: p.w = 2.2f; p.eave = 0.15f; break;
                case PieceKind.Arch: p.w = 2.2f; p.curve = 1f; break;
                case PieceKind.Wedge: p.h = 0.7f; p.eave = 0.12f; break;
            }
            return p;
        }
        public static float LowMin(PieceKind k) => k == PieceKind.Wedge ? 0.15f : 0.2f;
        public static float HighMax(PieceKind k) => k <= PieceKind.Posts ? 1.7f : 2.4f;

        static float Cm(float v, float a, float b) => Mathf.Round(Mathf.Clamp(float.IsNaN(v) ? a : v, a, b) * 100f) / 100f;
        static float Deg(float v) => Mathf.Repeat(Mathf.Round(float.IsNaN(v) ? 0f : v), 360f);

        /// <summary>Every number within its limits (whole centimetres and degrees, so a design sent or saved comes back the
        /// same), every shape within the plot, each on something that can hold it.</summary>
        public HutDesign Fix()
        {
            if (pieces.Count > Most) pieces.RemoveRange(Most, pieces.Count - Most);
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i]; p.kind = (PieceKind)Mathf.Clamp((int)p.kind, 0, 8);
                p.w = Cm(p.w, SizeMin, SizeMax); p.d = Cm(p.d, SizeMin, SizeMax); p.h = Cm(p.h, LowMin(p.kind), HighMax(p.kind)); p.turn = Deg(p.turn); p.side = Deg(p.side);
                p.taper = Cm(p.taper, 0f, 0.6f); p.curve = Cm(p.curve, -1f, 1f); p.corner = Cm(p.corner, 0f, 1f); p.eave = p.Flat ? 0f : Cm(p.eave, 0f, 0.4f);
                p.cover = Mathf.Clamp(p.cover, 0, 2); p.windows = p.Doors ? Mathf.Clamp(p.windows, 0, 4) : 0; p.door &= p.Doors;
                float far = Span(p);
                if (far > Reach) { float k = Reach / far; p.w = Mathf.Max(SizeMin, Mathf.Floor(p.w * k * 100f) / 100f); p.d = Mathf.Max(SizeMin, Mathf.Floor(p.d * k * 100f) / 100f); far = Span(p); }
                float off = Mathf.Sqrt(p.x * p.x + p.y * p.y), room = Mathf.Max(0f, Reach - far); if (off > room) { p.x *= room / off; p.y *= room / off; }
                p.x = Cm(p.x, -Reach, Reach); p.y = Cm(p.y, -Reach, Reach);
                if (p.on >= pieces.Count || p.on == i) p.on = -1;
                pieces[i] = p;
            }
            for (int i = 0; i < pieces.Count; i++) if (Loops(i)) { var p = pieces[i]; p.on = -1; pieces[i] = p; }
            for (int i = 0; i < pieces.Count; i++)
            {   // what lost its footing comes down on what's under it now
                var p = pieces[i]; if (p.on >= 0 && !pieces[p.on].TopOver(p.x, p.y)) { p.on = Under(i, p.x, p.y); pieces[i] = p; }
            }
            for (int i = pieces.Count - 1; i >= 0; i--) if (Storey(i) > Levels) { var p = pieces[i]; p.on = -1; pieces[i] = p; }
            for (int i = 0; i < pieces.Count; i++)
            {
                float over = Z(i) + pieces[i].h - Tallest; if (over <= 0f) continue;
                var p = pieces[i]; p.h = Mathf.Max(LowMin(p.kind), Mathf.Floor((p.h - over) * 100f) / 100f); pieces[i] = p;
            }
            return this;
        }
        static float Span(in HutPiece p) => p.Oval ? Mathf.Max(p.w, p.d) * 0.5f : Mathf.Sqrt(p.w * p.w + p.d * p.d) * 0.5f - p.Rc * 0.414f;
        bool Loops(int i) { int n = 0; for (int q = pieces[i].on; q >= 0; q = pieces[q].on) if (q == i || ++n > pieces.Count) return true; return false; }

        /// <summary>How high its foot is.</summary>
        public float Z(int i) { float z = 0f; int n = 0; for (int q = pieces[i].on; q >= 0 && n++ < Most; q = pieces[q].on) z += pieces[q].h; return z; }
        /// <summary>Which level it is, counting the flat shapes it stands on and itself (a roof isn't a level).</summary>
        public int Storey(int i) { int s = pieces[i].Flat ? 1 : 0, n = 0; for (int q = pieces[i].on; q >= 0 && n++ < Most; q = pieces[q].on) s++; return s; }
        /// <summary>Does i stand on j, straight or through others?</summary>
        public bool Above(int i, int j) { int n = 0; for (int q = pieces[i].on; q >= 0 && n++ < Most; q = pieces[q].on) if (q == j) return true; return false; }
        public bool Holds(int i) { foreach (var p in pieces) if (p.on == i) return true; return false; }
        public float Top { get { float t = 0f; for (int i = 0; i < pieces.Count; i++) t = Mathf.Max(t, Z(i) + pieces[i].h); return t; } }

        /// <summary>What i would stand on with its middle at (px, py): the highest flat top there (-1: the ground).</summary>
        public int Under(int i, float px, float py)
        {
            int best = -1; float top = 0f;
            for (int j = 0; j < pieces.Count; j++)
            {
                if (j == i || (i >= 0 && Above(j, i)) || !pieces[j].TopOver(px, py)) continue;
                float t = Z(j) + pieces[j].h; if (t > top) { top = t; best = j; }
            }
            return best;
        }

        const string TooHigh = "2 levels at most";
        string LevelsWhyNot() { for (int i = 0; i < pieces.Count; i++) if (Storey(i) > Levels) return TooHigh; return null; }

        /// <summary>Move i's middle, with all that stands on it. Null, or why it can't be there (nothing has moved then).</summary>
        public string Move(int i, float px, float py)
        {
            var was = new List<HutPiece>(pieces); var p = pieces[i];
            float room = Mathf.Max(0f, Reach - Span(p)), off = Mathf.Sqrt(px * px + py * py); if (off > room) { px *= room / off; py *= room / off; }
            float dx = px - p.x, dy = py - p.y; int on = Under(i, px, py);
            for (int j = 0; j < pieces.Count; j++) if (j == i || Above(j, i)) { var q = was[j]; q.x += dx; q.y += dy; pieces[j] = q; }
            p = pieces[i]; p.on = on; pieces[i] = p;
            string no = LevelsWhyNot(); if (no != null) { pieces = was; return no; }
            Fix(); return null;
        }

        /// <summary>Turn i, and what stands on it round its middle.</summary>
        public void Turn(int i, float deg)
        {
            var o = pieces[i]; float a = deg * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a); var up = new List<int>();
            for (int j = 0; j < pieces.Count; j++) if (j == i || Above(j, i)) up.Add(j);
            foreach (int j in up) { var q = pieces[j]; float x = q.x - o.x, y = q.y - o.y; q.x = o.x + x * c - y * s; q.y = o.y + x * s + y * c; q.turn += deg; pieces[j] = q; }
            Fix();
        }

        /// <summary>Can j hold another shape of kind k? (On a second level, only a roof.)</summary>
        public bool CanHold(int j, PieceKind k) => j >= 0 && j < pieces.Count && pieces[j].Flat && (k > PieceKind.Posts || Storey(j) < Levels);

        /// <summary>Put in another shape with its middle at (x, y), on shape `on` (-1: the ground), as big as suits what it
        /// stands on. Returns which it is, or -1 and why not.</summary>
        public int Put(PieceKind k, int on, float x, float y, out string no)
        {
            no = null; if (pieces.Count >= Most) { no = $"{Most} shapes at most"; return -1; }
            if (on >= 0 && !CanHold(on, k)) { no = pieces[on].Flat ? TooHigh : "Needs a flat top"; return -1; }
            var p = New(k); p.on = on; p.x = x; p.y = y;
            if (on >= 0)
            {
                var b = pieces[on]; float s = 1f - b.taper; if (new Vector2(x - b.x, y - b.y).magnitude < 0.3f) { p.x = b.x; p.y = b.y; }
                p.turn = b.turn; p.w = b.w * s; p.d = b.d * s; if (!p.Oval) p.corner = b.kind == PieceKind.Round ? 1f : b.corner;
                if (p.Flat) { p.w *= 0.85f; p.d *= 0.85f; }
                else if (!p.Ridge && k != PieceKind.Wedge) p.h = Mathf.Min(p.h, Mathf.Max(0.5f, Mathf.Min(p.w, p.d) * 0.75f));
                if (p.Ridge && p.d > p.w * 1.05f) { (p.w, p.d) = (p.d, p.w); p.turn += 90f; }
            }
            else if (pieces.Count > 0) { p.w = p.d = 1.2f; p.h = Mathf.Min(p.h, 0.9f); }      // (beside the rest: smaller)
            else p.door = p.Doors;
            pieces.Add(p); int i = pieces.Count - 1;
            if (LevelsWhyNot() is string w) { pieces.RemoveAt(i); no = w; return -1; }
            Fix(); return i;
        }

        /// <summary>A free spot on the ground beside what's there (its middle, when there's nothing), as near as can be to
        /// the way `toward` (degrees).</summary>
        public bool Beside(float toward, out float x, out float y, Func<float, float, bool> also = null)
        {
            x = y = 0f; if (pieces.Count == 0) return true; var doors = CampHut.DoorsOf(this);
            bool Way(float px, float py) { foreach (var w in doors) if (w.z < 0.05f && new Vector2(px - w.at.x - w.dir.x * 0.4f, py - w.at.y - w.dir.y * 0.4f).magnitude < 0.75f) return true; return false; }
            for (int q = 0; q < 16; q++)
            {
                float a = (toward + (q + 1) / 2 * 22.5f * (q % 2 == 0 ? 1f : -1f)) * Mathf.Deg2Rad; x = Mathf.Cos(a) * 1.35f; y = Mathf.Sin(a) * 1.35f; if (!Covers(x, y, 0.05f) && !Way(x, y) && (also == null || also(x, y))) return true;
            }
            return false;
        }

        /// <summary>Another like i, beside it.</summary>
        public int Twin(int i, out string no)
        {
            no = null; if (pieces.Count >= Most) { no = $"{Most} shapes at most"; return -1; }
            var p = pieces[i]; var was = new List<HutPiece>(pieces); pieces.Add(p); int n = pieces.Count - 1;
            for (int q = 0; q < 12; q++)
            {
                float a = q * 30f * Mathf.Deg2Rad, r = 0.5f * (p.w + p.d) * 0.6f; float nx = p.x + Mathf.Cos(a) * r, ny = p.y + Mathf.Sin(a) * r;
                if (Move(n, nx, ny) == null && new Vector2(pieces[n].x - p.x, pieces[n].y - p.y).magnitude > 0.2f) return n;
            }
            pieces = was; no = "No room"; return -1;
        }

        /// <summary>Take one away: what stood on it comes down.</summary>
        public void Remove(int i)
        {
            var g = pieces[i]; pieces.RemoveAt(i);
            for (int j = 0; j < pieces.Count; j++) { var p = pieces[j]; if (p.on == i) p.on = g.on; else if (p.on > i) p.on--; if (p.on > i) p.on--; pieces[j] = p; }
            Fix();
        }

        /// <summary>The first shape a line meets (the building's frame), and where; -1: none.</summary>
        public int Hit(Vector3 o, Vector3 dir, out Vector3 at, float step = 0.03f)
        {
            at = default; dir = dir.normalized; var mid = new Vector3(0f, 0f, Tallest * 0.5f); float near = Vector3.Dot(mid - o, dir), r = Tallest * 0.5f + Reach;
            var z = new float[pieces.Count]; for (int i = 0; i < z.Length; i++) z[i] = Z(i);
            for (float s = Mathf.Max(0f, near - r); s < near + r; s += step)
            {
                var p = o + dir * s; if (p.z < 0f || p.z > Tallest + 0.1f) continue;
                for (int i = 0; i < z.Length; i++) { var own = pieces[i].Own(p.x, p.y); if (pieces[i].Has(new Vector3(own.x, own.y, p.z - z[i]))) { at = p; return i; } }
            }
            return -1;
        }

        /// <summary>Does anything of it stand over a point, give or take m?</summary>
        public bool Covers(Vector3 at, float m) => Covers(at.x, at.y, m);
        public bool Covers(float px, float py, float m)
        {
            foreach (var p in pieces) { var o = p.Own(px, py); if (Mathf.Abs(o.x) < p.w * 0.5f + m && Mathf.Abs(o.y) < p.d * 0.5f + m) return true; }
            return false;
        }

        /// <summary>One number for its form.</summary>
        public int Key
        {
            get
            {
                unchecked
                {
                    int k = 17; void M(float f) => k = k * 31 + Mathf.RoundToInt(f * 100f);
                    foreach (var p in pieces) { M((int)p.kind); M(p.x); M(p.y); M(p.w); M(p.d); M(p.h); M(p.turn); M(p.taper); M(p.curve); M(p.corner); M(p.eave); M(p.cover); M(p.door ? 1 : 0); M(p.side); M(p.windows); M(p.on); }
                    return k;
                }
            }
        }

        // ------------------------------------------------------------ what to begin from
        /// <summary>One of the tribe's own huts (its sliders) as shapes, to be changed from there.</summary>
        public static HutDesign Like(in HutShape s, HutRoof roof)
        {
            const float Rad = 1.3f; var o = new HutDesign(); float R = Rad * s.size, w = 2f * R * Mathf.Sqrt(s.oval), d = 2f * R / Mathf.Sqrt(s.oval);
            if (s.kind == 2) { var l = New(PieceKind.Wedge); l.w = 1.8f; l.d = 2.2f; l.h = 1.3f; l.eave = 0f; l.turn = 180f; o.pieces.Add(l); return o.Fix(); }
            bool longOne = s.oval > 1.5f, boxy = s.square > 0.45f || longOne; float wall = s.wall * s.size;
            int on = -1;
            if (wall > 0.19f)
            {
                var b = New(boxy ? PieceKind.Box : PieceKind.Round); b.w = w; b.d = d; b.h = wall; b.curve = s.bulge; b.corner = longOne ? 0.75f : 1f - s.square * 0.8f; b.door = true; b.windows = 0; o.pieces.Add(b); on = 0;
            }
            var r = New(longOne ? PieceKind.Gable : boxy ? PieceKind.Pyramid : PieceKind.Cone); r.w = w; r.d = d; r.h = s.pitch * R; r.curve = s.roofCurve * 0.9f; r.corner = 1f - s.square * 0.8f;
            r.eave = on < 0 ? 0f : roof == HutRoof.Clay ? 0f : s.eave; r.on = on; r.door = on < 0; o.pieces.Add(r);
            return o.Fix();
        }

        static HutPiece P(PieceKind k, float x, float y, float w, float d, float h, int on = -1, float turn = 0f, float curve = 9f, float corner = 0.25f, float eave = -1f, bool door = false, float side = 0f, int windows = 0, float taper = 0f, int cover = 0)
        {
            var p = New(k); p.x = x; p.y = y; p.w = w; p.d = d; p.h = h; p.on = on; p.turn = turn; if (curve < 5f) p.curve = curve; p.corner = corner; if (eave >= 0f) p.eave = eave; p.door = door; p.side = side; p.windows = windows; p.taper = taper; p.cover = cover;
            return p;
        }

        /// <summary>The bases on offer: the kinds of building the tribe puts up, and a few of two levels.</summary>
        public static readonly string[] BaseNames = { "Family hut", "Long house", "Store", "Tall hut", "Lean-to", "Granary", "Tower", "Stilt house", "Courtyard" };
        public static HutDesign Base(int i, CampCulture c)
        {
            var o = new HutDesign(); var l = o.pieces; c ??= CampCulture.Of(new CampPlace { wood = 0.4f, warmth = 0.55f, diet = new Vector3(1, 0, 0), bodySize = 1f, seed = 1 });
            switch (i)
            {
                case 0: o = Like(c.shape, c.roof); break;
                case 1: o = Like(c.shape.Kin(c.seed * 17 + 1, 1), c.roof); break;
                case 2: o = Like(c.shape.Kin(c.seed * 17 + 3, 2), c.roof); break;
                case 3: o = Like(c.shape.Kin(c.seed * 17 + 2, 3), c.roof); break;
                case 4: { var s = c.shape; s.kind = 2; o = Like(s, c.roof); break; }
                case 5: l.Add(P(PieceKind.Posts, 0, 0, 1.4f, 1.4f, 0.6f)); l.Add(P(PieceKind.Box, 0, 0, 1.3f, 1.3f, 0.85f, 0, door: true)); l.Add(P(PieceKind.Pyramid, 0, 0, 1.35f, 1.35f, 0.9f, 1, eave: 0.22f)); break;
                case 6: l.Add(P(PieceKind.Box, 0, 0, 2.1f, 2.1f, 1.15f, door: true, windows: 1, taper: 0.1f)); l.Add(P(PieceKind.Box, 0, 0, 1.55f, 1.55f, 1f, 0, windows: 4)); l.Add(P(PieceKind.Pyramid, 0, 0, 1.6f, 1.6f, 1f, 1, eave: 0.22f)); break;
                case 7: l.Add(P(PieceKind.Posts, 0, 0, 2.7f, 2.1f, 0.8f)); l.Add(P(PieceKind.Box, -0.2f, 0, 2f, 1.8f, 0.85f, 0, door: true, windows: 2)); l.Add(P(PieceKind.Gable, -0.2f, 0, 2.1f, 1.9f, 0.95f, 1, eave: 0.25f)); break;
                case 8:
                    l.Add(P(PieceKind.Round, -0.85f, 0, 1.7f, 1.7f, 0.85f, door: true, windows: 0)); l.Add(P(PieceKind.Cone, -0.85f, 0, 1.7f, 1.7f, 1.1f, 0, eave: 0.2f));
                    l.Add(P(PieceKind.Round, 0.5f, 1.25f, 1.2f, 1.2f, 0.7f, turn: 18f, door: true)); l.Add(P(PieceKind.Cone, 0.5f, 1.25f, 1.2f, 1.2f, 0.85f, 2, eave: 0.15f));
                    l.Add(P(PieceKind.Round, 0.5f, -1.25f, 1.2f, 1.2f, 0.7f, turn: -18f, door: true)); l.Add(P(PieceKind.Cone, 0.5f, -1.25f, 1.2f, 1.2f, 0.85f, 4, eave: 0.15f)); break;
            }
            o.name = BaseNames[i]; return o.Fix();
        }

        // ------------------------------------------------------------ to others, and to disk
        public static void Write(NetWriter o, HutDesign d)
        {
            if (d == null || d.Count == 0) { o.V(0); return; } o.V(d.Count + 1);
            void C(float v) => o.S16(Mathf.RoundToInt(v * 100f));
            foreach (var p in d.pieces)
            {
                o.U8((int)p.kind); C(p.x); C(p.y); C(p.w); C(p.d); C(p.h); C(p.taper); C(p.curve); C(p.corner); C(p.eave);
                o.U16(Mathf.RoundToInt(p.turn)); o.U16(Mathf.RoundToInt(p.side)); o.U8(p.cover | (p.door ? 4 : 0) | p.windows << 3); o.U8(p.on + 1);
            }
        }
        public static HutDesign Read(NetReader r)
        {
            int n = r.Count(Most + 1); if (n < 2) return null;
            var d = new HutDesign(); float C() => r.S16() / 100f;
            for (; n > 1; n--)
            {
                var p = new HutPiece { kind = (PieceKind)r.U8(), x = C(), y = C(), w = C(), d = C(), h = C(), taper = C(), curve = C(), corner = C(), eave = C(), turn = r.U16(), side = r.U16() };
                int f = r.U8(); p.cover = f & 3; p.door = (f & 4) != 0; p.windows = f >> 3; p.on = r.U8() - 1; d.pieces.Add(p);
            }
            return d.Fix();
        }
    }

    /// <summary>The designs you've kept, for any village in any world: one file (persistentDataPath/Galapagos/buildings.json).</summary>
    public static class HutDesignStore
    {
        [Serializable] sealed class Shelf { public List<HutDesign> designs = new List<HutDesign>(); }
        public const int Most = 12;
        /// <summary>For the checks: keep it somewhere else.</summary>
        public static string pathOverride;
        static string Path0 => pathOverride ?? Path.Combine(Application.persistentDataPath, "Galapagos", "buildings.json");
        static Shelf shelf; static string shelfFrom;
        public static List<HutDesign> All
        {
            get
            {
                if (shelf != null && shelfFrom == Path0) return shelf.designs;
                shelf = new Shelf(); shelfFrom = Path0;
                try
                {
                    if (File.Exists(Path0)) shelf = JsonUtility.FromJson<Shelf>(File.ReadAllText(Path0)) ?? new Shelf();
                    shelf.designs ??= new List<HutDesign>(); shelf.designs.RemoveAll(d => d == null || d.pieces == null || d.pieces.Count == 0); foreach (var d in shelf.designs) d.Fix();
                }
                catch (Exception e)
                {   // (kept aside, not written over by the next save)
                    shelf = new Shelf(); Debug.LogWarning("Couldn't read your saved buildings: " + e.Message);
                    try { File.Copy(Path0, Path0 + ".bad", true); } catch { }
                }
                return shelf.designs;
            }
        }
        /// <summary>Keep one. Null, or why not.</summary>
        public static string Keep(HutDesign d)
        {
            var l = All; if (d == null || d.Count == 0) return "Nothing to save"; if (l.Count >= Most) return $"{Most} saved at most";
            foreach (var o in l) if (o.Key == d.Key) return "Already saved";
            int n = 1; while (l.Exists(o => o.name == "Building " + n)) n++;
            var c = d.Copy(); c.name = "Building " + n; l.Add(c);
            if (Write()) return null;
            l.Remove(c); return "Couldn't save";
        }
        public static void Drop(int i) { if (i < 0 || i >= All.Count) return; All.RemoveAt(i); Write(); }
        static bool Write()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(Path0)); File.WriteAllText(Path0, JsonUtility.ToJson(shelf)); return true; }
            catch (Exception e) { Debug.LogWarning("Couldn't save your buildings: " + e.Message); return false; }
        }
    }
}
