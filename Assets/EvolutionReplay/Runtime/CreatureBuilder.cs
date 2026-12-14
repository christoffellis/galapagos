using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>A creature as a list of smoothly blended primitives (ellipsoids and round cones),
    /// split into animation groups (body, legs, wings, tail, ...). Originally ported from build_groups() in the
    /// retired creature3d.py; every part now comes in several designs, picked per part from the genes by
    /// CreatureDesigns and drawn in CreatureParts.cs.
    /// Each primitive is one row of Np floats, same layout as the Python table:
    /// 0 type (0 ellipsoid, 1 round cone, 2 ellipsoid cut below a height) | 1..3 a/centre | 4..6 b |
    /// 7 r1 | 8 r2 | 9..11 radii | 12..20 rotation world->local (rows) | 21 blend k | 22..24 colour (linear) |
    /// 25 spec | 26 emit | 27 pattern | 28..30 eye dir | 31 cut height | 32..35 bound sphere</summary>
    public sealed class CreatureShape
    {
        public const int Np = 36;
        public const int PatNone = 0, PatSkin = 1, PatShell = 2, PatEye = 3, PatLeaf = 4, PatMembrane = 5;
        public const int PatWarn = 6;      // skin with warning stripes: stripe colour in 28..30, strength in 31

        public readonly List<float[]> rows = new List<float[]>();
        public readonly List<int> rowGroup = new List<int>();
        public readonly List<PartInfo> groups = new List<PartInfo> { new PartInfo { kind = "body" } };
        // where a limb chain's socket (u along the spine, th belly..back) sits on the body's surface (the right side, +z),
        // sampled on a SockU x SockT grid: sockets[iu * SockT + it]. For the den studio (pointing at the body to move a limb).
        public const int SockU = 81, SockT = 41;
        public UnityEngine.Vector3[] sockets;
        // the player's line (CreatureBlueprint): the body's scale (blueprint offsets are in units of it) and where the
        // spine's control points are (x, y, z, girth radius), as drawn
        public float S = 1f;
        public UnityEngine.Vector4[] spineCtl;
        public float3 spotColour;
        public float spotAmount;
        public float sceneScale;           // overall size, scales the skin pattern noise
        public float noiseSeed;
        /// <summary>Skin texture mix for the shader: x fish scales (built for water), y fur, z feathers, w lizard scales.</summary>
        public float4 skin;
        /// <summary>How that skin is worn (for the shader, whole body): x pattern scale (smaller bodies get bigger scales and
        /// tufts, so every size reads), y coarseness (armour: knobbier, keeled scales; a heavy coat: shaggier fur),
        /// z wetness (built for water: glossy, smooth, amphibian), w the lineage's variant (which flavour of each skin).</summary>
        public float4 skinStyle;
        /// <summary>Which design each part was drawn with, and a readable summary of the parts it has.</summary>
        public CreatureDesign designs;
        public string design;
        /// <summary>The trunk's pitch from the posture solve (radians, + nose up; CreaturePose).</summary>
        public float pitch;

        /// <summary>Rows of one group, flattened (for the mesher).</summary>
        public float[] GroupRows(int g)
        {
            int n = 0;
            for (int i = 0; i < rows.Count; i++) if (rowGroup[i] == g) n++;
            var o = new float[n * Np];
            int k = 0;
            for (int i = 0; i < rows.Count; i++)
                if (rowGroup[i] == g) { Array.Copy(rows[i], 0, o, k * Np, Np); k++; }
            return o;
        }
    }

    public static partial class CreatureBuilder
    {
        sealed class B
        {
            public readonly CreatureShape s = new CreatureShape();
            int cur;
            public bool warn;                  // poison skin: skin rows get warning stripes
            public float3 warnCol;
            public float warnAmt;

            void Warn(float[] r)
            {
                r[27] = CreatureShape.PatWarn; r[28] = warnCol.x; r[29] = warnCol.y; r[30] = warnCol.z; r[31] = warnAmt;
            }

            public int Begin(string kind, float3 pivot, float side = 1, float phase = 0, float length = 1)
            {
                s.groups.Add(new PartInfo { kind = kind, hasPivot = true, pivot = pivot, side = side, phase = phase, length = length });
                cur = s.groups.Count - 1;
                return cur;
            }
            public void Use(int g) => cur = g;
            public void End() => cur = 0;

            static float[] Row()
            {
                var r = new float[CreatureShape.Np];
                r[12] = r[16] = r[20] = 1f;
                return r;
            }

            public void Ell(float3 c, float3 radii, float3 col, float k = 0, float spec = 0.3f, float emit = 0, int pat = CreatureShape.PatSkin,
                            float3x3? axes = null, float? cut = null, float3? eyeDir = null)
            {
                var r = Row();
                r[0] = cut.HasValue ? 2f : 0f;
                r[1] = c.x; r[2] = c.y; r[3] = c.z;
                r[9] = radii.x; r[10] = radii.y; r[11] = radii.z;
                if (axes.HasValue)
                {
                    // rows of the world->local rotation are the local axes (columns of the float3x3 given)
                    var a = axes.Value;
                    r[12] = a.c0.x; r[13] = a.c0.y; r[14] = a.c0.z;
                    r[15] = a.c1.x; r[16] = a.c1.y; r[17] = a.c1.z;
                    r[18] = a.c2.x; r[19] = a.c2.y; r[20] = a.c2.z;
                }
                r[21] = k; r[22] = col.x; r[23] = col.y; r[24] = col.z; r[25] = spec; r[26] = emit; r[27] = pat;
                if (pat == CreatureShape.PatSkin && warn && !cut.HasValue) Warn(r);
                if (eyeDir.HasValue) { var e = math.normalize(eyeDir.Value); r[28] = e.x; r[29] = e.y; r[30] = e.z; }
                if (cut.HasValue) r[31] = cut.Value;
                r[32] = c.x; r[33] = c.y; r[34] = c.z; r[35] = math.cmax(radii) + 1e-3f;
                s.rows.Add(r); s.rowGroup.Add(cur);
            }

            /// <summary>Colour the skin inside an ellipsoid (soft edge) without adding any shape (row type 3).</summary>
            public void Paint(float3 c, float3 radii, float3 col)
            {
                var r = Row();
                r[0] = 3f;
                r[1] = c.x; r[2] = c.y; r[3] = c.z; r[9] = radii.x; r[10] = radii.y; r[11] = radii.z;
                r[22] = col.x; r[23] = col.y; r[24] = col.z; r[27] = CreatureShape.PatNone;
                r[32] = c.x; r[33] = c.y; r[34] = c.z; r[35] = math.cmax(radii) + 1e-3f;
                s.rows.Add(r); s.rowGroup.Add(cur);
            }

            public void Cone(float3 a, float3 b, float r1, float r2, float3 col, float k = 0, float spec = 0.3f, float emit = 0, int pat = CreatureShape.PatSkin)
            {
                var r = Row();
                r[0] = 1f;
                r[1] = a.x; r[2] = a.y; r[3] = a.z; r[4] = b.x; r[5] = b.y; r[6] = b.z; r[7] = r1; r[8] = r2;
                r[21] = k; r[22] = col.x; r[23] = col.y; r[24] = col.z; r[25] = spec; r[26] = emit; r[27] = pat;
                if (pat == CreatureShape.PatSkin && warn) Warn(r);
                var m = (a + b) * 0.5f;
                r[32] = m.x; r[33] = m.y; r[34] = m.z; r[35] = math.length(b - a) / 2 + math.max(r1, r2) + 1e-3f;
                s.rows.Add(r); s.rowGroup.Add(cur);
            }

            /// <summary>A segment of the trunk tube (CreatureMesher lofts the segments as one): radius r1 -> r2 with an
            /// elliptical ring whose height is h1 -> h2 times the radius and width 1 / h. dr / dh: the slopes at each end
            /// (per segment), so radius and ring ease smoothly through the nodes instead of bending at them.
            /// ta / tb: the spine's smooth direction at each end (x, y), which the rings face, so they turn smoothly too.
            /// Row: r[9] = 1 marks it; r[10], r[11] = h1, h2; r[12..15] = dr1, dr2, dh1, dh2; r[16..19] = ta, tb
            /// (a cone's unused axes).</summary>
            public void Tube(float3 a, float3 b, float r1, float r2, float h1, float h2, float2 dr, float2 dh, float2 ta, float2 tb,
                             float3 col, float spec = 0.35f)
            {
                // a soft join to the segment before (none on the first): fills the slight valley where neighbours cross
                bool first = s.rows.Count == 0 || s.rows[s.rows.Count - 1][9] != 1f || s.rows[s.rows.Count - 1][0] != 1f;
                Cone(a, b, r1, r2, col, first ? 0f : 0.25f * math.length(b - a) + 0.12f * math.abs(r2 - r1) + 0.04f * math.max(r1, r2), spec);
                var r = s.rows[s.rows.Count - 1];
                r[9] = 1f; r[10] = h1; r[11] = h2;
                r[12] = dr.x; r[13] = dr.y; r[14] = dh.x; r[15] = dh.y;
                r[16] = ta.x; r[17] = ta.y; r[18] = tb.x; r[19] = tb.y;
                r[35] = math.length(b - a) / 2 + math.max(r1, r2) * TubeStretch(h1, h2) + 1e-3f;
            }

            public void Chain(IList<float3> pts, float r0, float r1, float3 col, float k = 0, float? kFirst = null, float spec = 0.3f, int pat = CreatureShape.PatSkin)
            {
                int n = pts.Count - 1;
                for (int i = 0; i < n; i++)
                {
                    float ra = r0 + (r1 - r0) * i / n, rb = r0 + (r1 - r0) * (i + 1) / n;
                    Cone(pts[i], pts[i + 1], ra, rb, col, (i == 0 && kFirst.HasValue) ? kFirst.Value : k, spec, 0, pat);
                }
            }
        }

        /// <summary>How far a tube ring reaches past its radius (its longer half-axis).</summary>
        public static float TubeStretch(float h1, float h2) => math.max(math.max(h1, 1f / h1), math.max(h2, 1f / h2));

        static readonly HashSet<string> HeadParts = new HashSet<string> { "seghead", "antenna", "stalk", "ear", "trunk", "filter", "tentacle", "frill", "jaw" };

        /// <summary>Move the head (neck, skull, snout, mouth, eyes, horns, fangs, heat pits) out of the body into its own
        /// group turning at the base of the neck, so it can reach for food, water and prey. Parts growing from the head
        /// (antennae, eye stalks, ears, trunk, filter jaw, tentacles, frill) ride on it. head.knee = skull centre,
        /// head.foot = mouth (body space).</summary>
        static void SplitHead(B B, List<(int, int)> ranges, float3 neck, float3 head, float hr, float3 mouth)
        {
            var s = B.s;
            int g = s.groups.Count;
            bool any = false;
            foreach (var (a, b) in ranges)
                for (int i = a; i < b; i++)
                    if (s.rowGroup[i] == 0) { s.rowGroup[i] = g; any = true; }
            if (!any) return;
            var info = new PartInfo { kind = "head", hasPivot = true, pivot = neck, knee = head, foot = mouth, length = math.length(mouth - neck) };
            s.groups.Add(info);
            for (int k = 1; k < g; k++)
            {
                var p = s.groups[k];
                if (p.parent != null || !HeadParts.Contains(p.kind)) continue;
                float3 pv = p.pivot;
                if (pv.x > neck.x - 0.1f * hr && math.length(pv - head) < 2.4f * hr) p.parent = info;
            }
        }

        // ------------------------------------------------------------ posture
        /// <summary>Parts that reach the ground by design: they may touch it, and their low end stays planted when the
        /// body pitches (the warp fades out toward the ground).</summary>
        static bool Grounded(string kind) => kind == "jumpleg" || kind == "roots";

        /// <summary>Volume of a row (its weight in the balance).</summary>
        static float Volume(float[] r)
        {
            int t = (int)r[0];
            if (t == 3) return 0f;
            if (t == 1)
            {
                float L = math.distance(V(r[1], r[2], r[3]), V(r[4], r[5], r[6]));
                return Pi * L * (r[7] * r[7] + r[7] * r[8] + r[8] * r[8]) / 3f;
            }
            return 4f / 3f * Pi * r[9] * r[10] * r[11] * (t == 2 ? 0.6f : 1f);
        }

        /// <summary>Solve the posture from the body built so far (everything but the legs) and the leg pairs to come.</summary>
        /// <summary>Off: bodies stay level as before the posture solve (for comparing).</summary>
        public static bool PostureOn = true;

        static CreaturePose Posture(Ctx c)
        {
            if (!PostureOn || c.legless || c.legAmt.Count == 0) return CreaturePose.Level(c.by);   // (no legs: no arch either; it lies as built)
            var s = c.B.s;
            var body = new List<CreaturePose.Mass>(s.rows.Count);
            for (int i = 0; i < s.rows.Count; i++)
            {
                var r = s.rows[i];
                float m = Volume(r);
                if (m <= 0f) continue;
                float rad = (int)r[0] == 1 ? math.max(r[7], r[8]) : r[10];
                var gp = s.groups[s.rowGroup[i]];
                // an arm hangs near its shoulder (CreatureChains.ArmBend), so its weight counts there: counted where its
                // rest pose held it, out ahead, it made the body rear up much further than it would
                bool armRow = gp.kind == "segarm";
                var at = armRow ? (float3)gp.knee : V(r[32], r[33], r[34]);
                body.Add(new CreaturePose.Mass { p = at, m = m, r = rad, solid = !Grounded(gp.kind) && !armRow });
            }
            var xs = LegXs(c);
            var legs = new List<CreaturePose.Leg>();
            for (int k = 0; k < xs.Length; k++)
            {
                float amt = c.legAmt[k];
                float L = c.lh * (0.35f + 0.65f * amt);
                float th = (0.085f + 0.02f * c.size) * math.pow(c.S, 0.5f) * (0.5f + 0.5f * amt);
                legs.Add(new CreaturePose.Leg
                {
                    hip = V(xs[k], c.by - c.br * 0.35f, 0), m = 2f * Pi * 1.2f * th * th * L,
                    footY = (c.lh - L) * 0.8f, stands = amt >= 0.5f,
                });
            }
            return CreaturePose.Solve(body, legs, c.bl, c.by, c.hr, c.S, c.head.x, c.spine[0].x, c.lay.arch * 0.75f * c.br);
        }

        /// <summary>Carry every row (and every group's pivot) onto the posed spine. The trunk, head and tail bend with it
        /// row by row; a limb (wing, claw, fin, ...) moves rigidly with the spot it grows from, so it keeps its shape.
        /// Rows of grounded parts are carried less the lower they are, so their feet stay on the ground.</summary>
        static void Warp(CreatureShape s, CreaturePose pose)
        {
            int cur = -1; bool rigid = false; float3 pv = 0, pv1 = 0; float pa = 0;
            float3 Pt(float3 p, float anchorY) => rigid ? pv1 + CreaturePose.Rz(p - pv, pa)
                : anchorY > 0f ? math.lerp(p, pose.Point(p), math.saturate(p.y / anchorY)) : pose.Point(p);
            for (int i = 0; i < s.rows.Count; i++)
            {
                var r = s.rows[i];
                var gp = s.groups[s.rowGroup[i]];
                if (s.rowGroup[i] != cur)
                {
                    cur = s.rowGroup[i];
                    rigid = cur != 0 && gp.hasPivot && !Grounded(gp.kind) && gp.kind != "tail";
                    // a chain's segments all move with its root, so the joints stay together
                    if (rigid) { pv = IsSeg(gp.kind) ? (float3)gp.knee : (float3)gp.pivot; pv1 = pose.Point(pv); pa = gp.kind == "segarm" ? 0f : pose.Angle(pv.x); }
                }
                float ay = Grounded(gp.kind) ? math.max(gp.pivot.y, 1e-3f) : 0f;
                int t = (int)r[0];
                if (t == 1)
                {
                    if (r[9] == 1f && !rigid)
                    {
                        var ta = pose.Rotate(V(r[16], r[17], 0), r[1], 1f); var tb = pose.Rotate(V(r[18], r[19], 0), r[4], 1f);
                        r[16] = ta.x; r[17] = ta.y; r[18] = tb.x; r[19] = tb.y;
                    }
                    var a = Pt(V(r[1], r[2], r[3]), ay); var b = Pt(V(r[4], r[5], r[6]), ay);
                    r[1] = a.x; r[2] = a.y; r[3] = a.z; r[4] = b.x; r[5] = b.y; r[6] = b.z;
                    var m = (a + b) * 0.5f;
                    r[32] = m.x; r[33] = m.y; r[34] = m.z;
                    r[35] = math.length(b - a) / 2 + math.max(r[7], r[8]) * (r[9] == 1f ? TubeStretch(r[10], r[11]) : 1f) + 1e-3f;
                    continue;
                }
                var c0 = V(r[1], r[2], r[3]);
                var c1 = Pt(c0, ay);
                float w = ay > 0f ? math.saturate(c0.y / ay) : 1f;
                for (int k = 12; k <= 18; k += 3)
                {
                    var ax = rigid ? CreaturePose.Rz(V(r[k], r[k + 1], r[k + 2]), pa) : pose.Rotate(V(r[k], r[k + 1], r[k + 2]), c0.x, w);
                    r[k] = ax.x; r[k + 1] = ax.y; r[k + 2] = ax.z;
                }
                if (t == 2) r[31] += c1.y - c0.y;                     // the cut is a world height: it moves with the row
                if ((int)r[27] == CreatureShape.PatEye)
                {
                    var e = rigid ? CreaturePose.Rz(V(r[28], r[29], r[30]), pa) : pose.Rotate(V(r[28], r[29], r[30]), c0.x, w);
                    r[28] = e.x; r[29] = e.y; r[30] = e.z;
                }
                r[1] = c1.x; r[2] = c1.y; r[3] = c1.z;
                r[32] = c1.x; r[33] = c1.y; r[34] = c1.z;
            }
            for (int g = 1; g < s.groups.Count; g++)
            {
                var gp = s.groups[g];
                if (gp.hasPivot && IsSeg(gp.kind))
                {
                    float3 rv = gp.knee, rv1 = pose.Point(rv); float ra = gp.kind == "segarm" ? 0f : pose.Angle(rv.x);   // an arm hangs: carried, not tipped
                    gp.pivot = (Vector3)(rv1 + CreaturePose.Rz((float3)gp.pivot - rv, ra)); gp.knee = (Vector3)rv1;
                    gp.tip = (Vector3)(rv1 + CreaturePose.Rz((float3)gp.tip - rv, ra));      // the segment's end rides along
                }
                else if (gp.hasPivot) gp.pivot = (Vector3)pose.Point(gp.pivot);
            }
            // the socket grid lies on the body's skin: it bends with the body
            if (s.sockets != null)
                for (int i = 0; i < s.sockets.Length; i++) s.sockets[i] = (Vector3)pose.Point(s.sockets[i]);
        }

        // ------------------------------------------------------------ sockets
        /// <summary>The trunk's spine height and radius at rest-space x (between the spine nodes).</summary>
        static float2 SpineAt(Ctx c, float x)
        {
            var sp = c.spine;
            if (x <= sp[0].x) return new float2(sp[0].y, sp[0].w);
            for (int i = 1; i < sp.Length; i++)
                if (x <= sp[i].x)
                {
                    float f = (x - sp[i - 1].x) / math.max(1e-6f, sp[i].x - sp[i - 1].x);
                    return math.lerp(new float2(sp[i - 1].y, sp[i - 1].w), new float2(sp[i].y, sp[i].w), f);
                }
            var e = sp[sp.Length - 1];
            return new float2(e.y, e.w);
        }

        /// <summary>A node's ring section (height, width factors) at rest-space x.</summary>
        static float2 SecAt(Ctx c, float x)
        {
            var sp = c.spine; var sc = c.spineSec;
            if (sc == null) return new float2(c.sy, c.sz);
            if (x <= sp[0].x) return sc[0];
            for (int i = 1; i < sp.Length; i++)
                if (x <= sp[i].x) return math.lerp(sc[i - 1], sc[i], (x - sp[i - 1].x) / math.max(1e-6f, sp[i].x - sp[i - 1].x));
            return sc[sc.Length - 1];
        }

        /// <summary>Smooth curve through knots (xs rising): a cubic spline with each knot's slope from its neighbours,
        /// so it neither corners nor flattens out at the knots.</summary>
        static float Knots(float x, float[] xs, float[] ys)
        {
            int n = xs.Length;
            if (x <= xs[0]) return ys[0];
            if (x >= xs[n - 1]) return ys[n - 1];
            float Slope(int k) => k == 0 ? (ys[1] - ys[0]) / math.max(1e-6f, xs[1] - xs[0])
                                : k == n - 1 ? (ys[n - 1] - ys[n - 2]) / math.max(1e-6f, xs[n - 1] - xs[n - 2])
                                : (ys[k + 1] - ys[k - 1]) / math.max(1e-6f, xs[k + 1] - xs[k - 1]);
            for (int i = 1; i < n; i++)
                if (x <= xs[i])
                {
                    float h = math.max(1e-6f, xs[i] - xs[i - 1]);
                    float f = (x - xs[i - 1]) / h;
                    return CreatureMesher.Hermite(ys[i - 1], ys[i], Slope(i - 1) * h, Slope(i) * h, f);
                }
            return ys[n - 1];
        }

        /// <summary>Where a rest-space x of the generated trunk went once a custom spine moved its nodes (the same share of
        /// the way between the same two nodes).</summary>
        static float MapX(Ctx c, float x)
        {
            var x0 = c.spineX0; var sp = c.spine;
            if (c.bp == null || x0 == null || sp == null) return x;
            int n = x0.Length;
            if (x <= x0[0]) return sp[0].x + (x - x0[0]);
            for (int i = 1; i < n; i++)
                if (x <= x0[i]) { float f = (x - x0[i - 1]) / math.max(1e-6f, x0[i] - x0[i - 1]); return math.lerp(sp[i - 1].x, sp[i].x, f); }
            return sp[n - 1].x + (x - x0[n - 1]);
        }

        /// <summary>How far a custom spine raised the trunk at a rest-space x of the generated one.</summary>
        static float DyAt(Ctx c, float x)
        {
            var x0 = c.spineX0; var y0 = c.spineY0; var sp = c.spine;
            if (c.bp == null || x0 == null || sp == null) return 0f;
            int n = x0.Length;
            if (x <= x0[0]) return sp[0].y - y0[0];
            for (int i = 1; i < n; i++)
                if (x <= x0[i]) { float f = (x - x0[i - 1]) / math.max(1e-6f, x0[i] - x0[i - 1]); return math.lerp(sp[i - 1].y - y0[i - 1], sp[i].y - y0[i], f); }
            return sp[n - 1].y - y0[n - 1];
        }

        /// <summary>The spine at t (0 rump .. 1 neck, by node): its centre and girth (xyz, w), and how high its top is above
        /// the centre.</summary>
        static (float4, float) SpineCtl(Ctx c, float t)
        {
            var sp = c.spine; int n = sp.Length;
            float f = math.saturate(t) * (n - 1); int i = math.min(n - 2, (int)f); float u = f - i;
            var p = math.lerp(sp[i], sp[i + 1], u);
            float h = c.spineSec != null ? math.lerp(c.spineSec[i].x, c.spineSec[i + 1].x, u) : c.sy;
            return (p, p.w * h);
        }

        static quaternion Q(Quaternion q) => new quaternion(q.x, q.y, q.z, q.w);

        /// <summary>Turn a group's rows rigidly: each point p goes to to + q (p - pv) (centres, ends, axes, eye directions).</summary>
        static void TurnRows(CreatureShape s, int g, float3 pv, quaternion q, float3 to)
        {
            for (int i = 0; i < s.rows.Count; i++)
            {
                if (s.rowGroup[i] != g) continue;
                var r = s.rows[i];
                int t = (int)r[0];
                if (t == 1)
                {
                    var a = to + math.mul(q, V(r[1], r[2], r[3]) - pv); var b = to + math.mul(q, V(r[4], r[5], r[6]) - pv);
                    r[1] = a.x; r[2] = a.y; r[3] = a.z; r[4] = b.x; r[5] = b.y; r[6] = b.z;
                    var m = (a + b) * 0.5f; r[32] = m.x; r[33] = m.y; r[34] = m.z;
                    continue;
                }
                var c0 = V(r[1], r[2], r[3]); var c1 = to + math.mul(q, c0 - pv);
                if (t != 3)
                    for (int k = 12; k <= 18; k += 3)
                    {
                        var ax = math.mul(q, V(r[k], r[k + 1], r[k + 2]));
                        r[k] = ax.x; r[k + 1] = ax.y; r[k + 2] = ax.z;
                    }
                if (t == 2) r[31] += c1.y - c0.y;
                if ((int)r[27] == CreatureShape.PatEye)
                {
                    var e = math.mul(q, V(r[28], r[29], r[30]));
                    r[28] = e.x; r[29] = e.y; r[30] = e.z;
                }
                r[1] = c1.x; r[2] = c1.y; r[3] = c1.z; r[32] = c1.x; r[33] = c1.y; r[34] = c1.z;
            }
        }

        /// <summary>The player's line, once its legs are bent: the whole body goes up or down so its lowest foot is on
        /// the ground again (where the generated legs stood).</summary>
        static void StandOnFeet(CreatureShape s, Ctx c)
        {
            float ground = 0.07f * c.S, low = 1e9f;
            foreach (var g in s.groups) if (g.kind == "leg" && g.ik) low = math.min(low, g.foot.y);
            if (low > 1e8f) return;
            float dy = ground - low;
            if (math.abs(dy) < 1e-4f) return;
            var d = new Vector3(0, dy, 0);
            foreach (var r in s.rows)
            {
                r[2] += dy; r[33] += dy;
                if ((int)r[0] == 1) r[5] += dy;
                if ((int)r[0] == 2) r[31] += dy;
            }
            foreach (var g in s.groups) { g.pivot += d; g.knee += d; g.foot += d; g.tip += d; }
            if (s.sockets != null) for (int i = 0; i < s.sockets.Length; i++) s.sockets[i] += d;
            if (s.spineCtl != null) for (int i = 0; i < s.spineCtl.Length; i++) s.spineCtl[i].y += dy;
        }

        /// <summary>A point on the trunk's skin at a socket (side +1 / -1 mirrors it).</summary>
        static float3 Surface(Ctx c, Socket k, float side)
        {
            float x = MapX(c, c.bl * (2f * k.u - 1f));
            var yr = SpineAt(c, x);
            var sc = SecAt(c, x);
            return V(x, yr.x + yr.y * sc.x * math.cos(k.theta), side * yr.y * sc.y * math.sin(k.theta));
        }

        static float3 Rx(float3 v, float a)
        {
            float cs = math.cos(a), sn = math.sin(a);
            return V(v.x, v.y * cs - v.z * sn, v.y * sn + v.z * cs);
        }

        /// <summary>Move what a part built from row r0 / group g0 on: from where its design code puts it (home) to its
        /// socket. It slides along the skin and turns around the trunk with it (mirrored on the left). Grounded parts
        /// (jumping legs) only slide forward or back, so their feet stay on the ground.</summary>
        static void Reanchor(Ctx c, int r0, int g0, Socket home, Socket to, bool grounded = false)
        {
            if (math.abs(home.u - to.u) < 1e-4f && math.abs(home.theta - to.theta) < 1e-4f) return;
            var s = c.B.s;
            float dx = c.bl * 2f * (to.u - home.u);
            void Xf(float side, out float3 a0, out float3 a1, out float ang)
            {
                if (grounded) { a0 = 0f; a1 = V(dx, 0, 0); ang = 0f; return; }
                a0 = Surface(c, home, side); a1 = Surface(c, to, side); ang = side * (to.theta - home.theta);
            }
            for (int i = r0; i < s.rows.Count; i++)
            {
                var r = s.rows[i];
                int g = s.rowGroup[i];
                float side = g >= g0 && g > 0 ? (s.groups[g].side >= 0 ? 1f : -1f) : (r[34] >= 0 ? 1f : -1f);
                Xf(side, out var a0, out var a1, out float ang);
                float3 P(float3 p) => a1 + Rx(p - a0, ang);
                if ((int)r[0] == 1)
                {
                    var a = P(V(r[1], r[2], r[3])); var b = P(V(r[4], r[5], r[6]));
                    r[1] = a.x; r[2] = a.y; r[3] = a.z; r[4] = b.x; r[5] = b.y; r[6] = b.z;
                    var m = (a + b) * 0.5f; r[32] = m.x; r[33] = m.y; r[34] = m.z;
                    continue;
                }
                var c0 = V(r[1], r[2], r[3]); var c1 = P(c0);
                for (int k = 12; k <= 18; k += 3)
                {
                    var ax = Rx(V(r[k], r[k + 1], r[k + 2]), ang);
                    r[k] = ax.x; r[k + 1] = ax.y; r[k + 2] = ax.z;
                }
                if ((int)r[0] == 2) r[31] += c1.y - c0.y;
                if ((int)r[27] == CreatureShape.PatEye)
                {
                    var e = Rx(V(r[28], r[29], r[30]), ang);
                    r[28] = e.x; r[29] = e.y; r[30] = e.z;
                }
                r[1] = c1.x; r[2] = c1.y; r[3] = c1.z; r[32] = c1.x; r[33] = c1.y; r[34] = c1.z;
            }
            for (int g = math.max(g0, 1); g < s.groups.Count; g++)
            {
                var gp = s.groups[g];
                if (!gp.hasPivot) continue;
                Xf(gp.side >= 0 ? 1f : -1f, out var a0, out var a1, out float ang);
                gp.pivot = (Vector3)(a1 + Rx((float3)gp.pivot - a0, ang));
            }
        }

        /// <summary>Build a part with its design code, then move it to its socket.</summary>
        static void Placed(Ctx c, Socket home, Socket to, Action build, bool grounded = false)
        {
            int r0 = c.B.s.rows.Count, g0 = c.B.s.groups.Count;
            build();
            Reanchor(c, r0, g0, home, to, grounded);
        }

        // ------------------------------------------------------------ helpers
        static float3 V(float x, float y, float z) => new float3(x, y, z);
        static float Ramp(float x) => 0.12f + 0.88f * math.pow(math.saturate(x / 1f), 0.85f);
        static float3 Lin(float3 c) => math.pow(math.max(c, 0), 2.2f);
        static float3 Hsv(float h, float s, float v)
        {
            h = ((h % 1f) + 1f) % 1f;
            var c = Color.HSVToRGB(h, math.saturate(s), math.saturate(v));
            return V(c.r, c.g, c.b);
        }
        static float Pi => math.PI;
        /// <summary>An sRGB colour snapped to the world palette (EvoPalette), in linear for the mesher.</summary>
        static float3 Pal(float3 c)
        {
            var p = EvoPalette.Snap(new Color(math.saturate(c.x), math.saturate(c.y), math.saturate(c.z)));
            return Lin(V(p.r, p.g, p.b));
        }

        /// <summary>_orient(): forward, up, side vectors from a forward direction.</summary>
        static void Orient(float3 forward, float3 upHint, out float3 f, out float3 u, out float3 s)
        {
            f = math.normalize(forward);
            s = math.cross(f, upHint);
            if (math.length(s) < 1e-6f) s = math.cross(f, V(0, 0, 1));
            s = math.normalize(s);
            u = math.cross(s, f);
        }

        static float[] Linspace(float a, float b, int n)
        {
            var o = new float[n];
            for (int i = 0; i < n; i++) o[i] = n == 1 ? a : a + (b - a) * i / (n - 1);
            return o;
        }

        public struct Palette { public float3 main, spot, accent, shell, horn, dark, fin, membrane, leaf, leaf2, glow, teeth, lip, warn; }

        /// <summary>A creature's colours from its colour genes: every entry is snapped to the world palette, so the
        /// creatures share the planet's colours (their genes pick which entries).</summary>
        public static Palette MakePalette(float r, float g, float b)
        {
            Color.RGBToHSV(new Color(math.saturate(r), math.saturate(g), math.saturate(b)), out float h, out float s, out float v);
            s = 0.35f + 0.5f * s; v = 0.55f + 0.4f * v;
            return new Palette
            {
                main = Pal(Hsv(h, s, v)), spot = Pal(Hsv(h - 0.07f, math.min(1, s * 1.3f), v * 0.55f)),
                accent = Pal(Hsv(h + 0.5f, 0.8f, 0.9f)), shell = Pal(Hsv(h + 0.07f, s * 0.55f, v * 0.62f)),
                horn = Pal(V(0.93f, 0.89f, 0.78f)), dark = Pal(Hsv(h, s, v * 0.35f)),
                fin = Pal(Hsv(h + 0.42f, 0.55f, 0.9f)), membrane = Pal(Hsv(h + 0.1f, s * 0.6f, math.min(1, v * 1.1f))),
                leaf = Pal(V(0.33f, 0.62f, 0.22f)), leaf2 = Pal(V(0.45f, 0.72f, 0.25f)),
                glow = Pal(V(1f, 0.92f, 0.5f)), teeth = Pal(V(0.96f, 0.95f, 0.9f)),
                lip = Pal(Hsv(h, s * 0.8f, v * 0.3f)),
                warn = Pal(Hsv(h > 0.08f && h < 0.2f ? h + 0.5f : 0.13f, 1f, 1f)),   // vivid yellow (a clashing hue if already yellow)
            };
        }

        /// <summary>A part only shows once it is at least this big (the replay draws species from their AVERAGE
        /// genome, where a part only a few members carry averages to a sliver that meshes into scraps).</summary>
        public const float PartShow = 0.1f;
        static readonly HashSet<string> ShownParts = new HashSet<string> { "leaf", "wings", "horns", "shell", "spikes", "fins", "antennae", "trunk", "claws", "glow", "camo", "tail", "gas_sac", "dig_claws", "venom", "tentacles", "eye_stalks", "heat_pits", "ears", "jump_legs", "filter", "poison_skin", "ink", "frill", "brood", "roots" };

        /// <summary>Everything the part designs need to know about the body they grow on.</summary>
        sealed class Ctx
        {
            public B B;
            public Palette pal;
            public CreatureDesign d;
            public System.Random rng;
            public Func<string, float> gene;
            public float S, size, bl, br, by, lh, sprawl, flat, fat, legLen;
            public float sy = 1f, sz = 1f;      // the trunk's cross-section: height and width on its girth (CreatureLayout.Section)
            public float2[] spineSec;           // each spine node's ring: height and width factors on its radius (spine.w)
            public float hr, sl, snh, snw, topY;
            public float3 main, head, headR, snout;
            public float4[] spine;
            public List<float> legAmt;
            public bool legless, insect;
            public int tailGid;
            public float3 tailTip;
            public CreaturePose pose;          // set before the legs are built: they stand under the posed hips
            public CreatureLayout lay;         // where the legs and trunk parts go, the spine's shape
            public float[] chainLegX, chainLegTh;   // limb chains (CreatureChains): each leg pair's place and thickness
            public List<ChainView> legChains;
            public CreatureBlueprint bp;        // the player's line: a custom shape on top of the generated one
            public float[] spineX0, spineY0;    // the spine nodes' x and y before that shape moved them
            public float Uniform(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        }

        /// <summary>Build a creature. gene(name) returns a gene value (0 if the run doesn't have it); seed is the
        /// lineage's founder id (it fixes the random details and the lineage's taste in part designs and layout).
        /// layout: where the parts go (a player's creature); null = from the layout genes and the lineage's taste.</summary>
        // The cartoon proportions, for drawing only (the sim's sizes and strengths are untouched): a big head and eyes, a
        // shorter trunk, chunky limbs that taper little, thick-rooted tails. The world is drawn in soft, fat,
        // rounded shapes (the trees, bushes, rocks); thin limbs and a small head on a long trunk read as a realistic
        // animal pasted into it.
        // (Leg length and trunk girth stay true: the den studio drags a leg's foot to where the pointer is, within the leg
        // gene's bounds, with the feet planted. Legs drawn shorter than their genes ran out of reach sooner, and the body
        // rising and falling with them made the foot chase the moving knee: EvoStudioCheck.)
        const float ToonHead = 1.4f, ToonEye = 1.4f, ToonBodyLen = 0.9f;   // big glossy eyes (the CG look, Inspo/STYLE.md 11)
        const float ToonLimb = 1.5f;         // limb thickness (legs and chains)
        const float ToonTail = 1.7f;         // a tail's thickness at its root (easing to ToonLimb at its tip)

        public static CreatureShape Build(Func<string, float> rawGene, int seed, CreatureLayout layout = null, CreatureBlueprint bp = null)
        {
            Func<string, float> gene = n => { float v = rawGene(n); return v < PartShow && ShownParts.Contains(n) ? 0f : v; };
            var rng = new System.Random(seed);
            var pal = MakePalette(gene("r"), gene("g"), gene("b"));
            var B = new B();
            var lay = layout ?? CreatureLayout.FromGenes(rawGene, seed);
            var c = new Ctx { B = B, pal = pal, rng = rng, gene = gene, d = CreatureDesigns.Choose(rawGene, seed), lay = lay, bp = bp };
            float size = gene("size"); float legLen = gene("leg_len");
            float legsG = gene("legs");                   // (the sim's mirror of the chains: tells an insect)
            // the limbs are limb chains (CreatureChains): the leg chains are the leg pairs, the rest are drawn segment by
            // segment. (Runs from before the chains are read with chains built from their old limb genes: CreatureForge.)
            var chains = ReadChains(rawGene, size);
            var legChains = chains.FindAll(v => v.Leg);
            var legAmt = new List<float>();
            foreach (var _ in legChains) legAmt.Add(1f);
            int legs = 2 * legAmt.Count;
            int eyes = (int)math.floor(gene("eyes") + 0.5f); float eyeSize = gene("eye_size"), eyeSide = gene("eye_side");
            float mouth = gene("mouth"), diet = gene("diet"), fat = gene("fat");
            float camo = gene("camo"), venom = gene("venom"), stalk = gene("eye_stalks"), pits = gene("heat_pits");
            float filt = gene("filter"), pskin = gene("poison_skin"), ink = gene("ink"), brood = gene("brood"), roots = gene("roots");
            float spikes = gene("spikes"), shell = gene("shell"), wings = gene("wings"), fins = gene("fins"), tent = gene("tentacles");
            float ears = gene("ears");
            if (pskin > 0.05f) { B.warn = true; B.warnCol = pal.warn; B.warnAmt = math.min(1f, 0.25f + 0.6f * Ramp(pskin)); }

            float S = math.pow(math.max(size, 0.01f), 0.6f);
            bool legless = legs <= 0, insect = legsG >= 5.5f;
            // a longer trunk is slimmer: same volume
            float bl = 0.95f * ToonBodyLen * S * (legless ? 1.3f : 1f) * lay.bodyLen;
            float br = 0.36f * S * (1f + 0.3f * fat) * (legless ? 0.85f : 1f) / math.sqrt(lay.bodyLen);
            float lh = legless ? 0f : 0.85f * legLen * math.pow(S, 0.6f);
            // Short-legged four-footers sprawl like the first land animals: elbows out, belly slung low, a flat broad
            // head with eyes on top. As legs evolve longer the stance comes upright and the head rounds out.
            float sprawl = legless || insect ? 0f : math.saturate(1.45f - 0.6f * legLen);
            float flat = 0.6f * sprawl;
            float by = !legless ? (lh * (insect ? 0.6f : 0.85f - 0.45f * sprawl) + br * (0.75f - 0.15f * sprawl)) : br * 0.8f;
            float3 main = pal.main;
            if (camo > 0.25f)
            {
                float f = math.min(0.75f, 0.3f * camo);
                main = main * (1 - f) + Pal(V(0.3f, 0.36f, 0.22f)) * f;
            }
            c.S = S; c.size = size; c.bl = bl; c.br = br; c.by = by; c.lh = lh; c.sprawl = sprawl; c.flat = flat; c.fat = fat;
            c.legLen = legLen; c.main = main; c.legAmt = legAmt; c.legless = legless; c.insect = insect;
            var sec = lay.Section(); c.sy = sec.x; c.sz = sec.y;
            ChainLegs(c, legChains);

            // spine: tail -> body -> neck, as a row of small nodes, each an elliptical ring (its own height and width) the
            // trunk is lofted through (CreatureMesher builds it as one tube). The shape follows real animals:
            // - the back line is near level (a gentle arch; upright animals rise a little at the withers), and the belly
            //   line does the curving: the trunk hangs from the back;
            // - the ribcage, just behind the front legs, is the deepest and widest part; behind it the body narrows to a
            //   waist and widens a little again at the hips, then runs on into a thick tail root;
            // - sprawling short-legged bodies (salamanders, lizards) are wider than deep with an even girth and little
            //   waist; upright long-legged ones (dogs, deer) are deep-chested and tucked up at the belly.
            // girth_bias moves the ribcage back or forward, body_len evens the girth out toward a noodle, body_depth makes
            // it slimmer and deeper or broader and lower, tail_len runs the rump on into a longer tapering tail end.
            float xRear = -bl * (1f + (lay.tailLen >= 0f ? 0.5f : 0.25f) * lay.tailLen);
            int n = math.clamp((int)math.round(12f * (bl - xRear) / (2f * bl) + 5f * (lay.bodyLen - 1f)), 10, 18);
            float upright = legless ? 0f : 1f - sprawl;
            float chest = math.clamp(0.7f + 0.15f * lay.girthBias, 0.45f, 0.88f);     // where the ribcage is deepest (0 rump, 1 shoulders)
            float noodle = math.saturate((lay.bodyLen - 1f) / 0.41f);
            float waist = 0.5f * (0.2f + chest);
            //                     rump   hips   waist                      ribcage  shoulders  front
            var kx = new[] { 0f, 0.2f, waist, chest, 0.9f, 1f };
            var kw = new[] { 0.62f, 0.8f - 0.08f * lay.girthBias, 0.8f - 0.06f * upright, 1f, 0.9f, 0.68f };           // half-width
            var kh = new[] { 0.58f, 0.76f, 0.74f - 0.16f * upright, 1f + 0.12f * upright, 0.92f, 0.7f };                // half-depth
            float flatW = 1f + 0.14f * sprawl, flatH = 1f - 0.16f * sprawl;           // sprawlers: wide and low
            var spine = new float4[n];
            var ring = new float2[n];
            float topMax = -1e9f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                float x = math.lerp(xRear, bl, t);
                float tt = math.saturate((x + bl) / (2f * bl));          // where on the trunk proper
                float tail = math.saturate((-bl - x) / math.max(1e-3f, -bl - xRear));   // 0..1 down the extra tail end
                float w = Knots(tt, kx, kw), h = Knots(tt, kx, kh);
                w = math.lerp(w, 0.82f + 0.12f * w, noodle); h = math.lerp(h, 0.82f + 0.12f * h, noodle);
                float fatK = 1f + 0.15f * fat * math.sin(Pi * tt);
                float taper = 1f - 0.62f * tail;
                float rw = br * 1.05f * w * flatW * c.sz * fatK * taper;
                float rh0 = br * 1.05f * h * flatH * taper;
                float rh = rh0 * c.sy * fatK * (1f + 0.08f * fat);
                // the back line: a gentle arch, the withers a little higher on an upright body; the tail end slopes down.
                // Extra depth (fat, body_depth) grows half up, half down; the belly keeps clear of the ground
                float top = by + br * (0.92f + 0.14f * math.sin(Pi * tt) + 0.1f * upright * math.smoothstep(0.6f, 1f, tt)
                                       - 0.25f * tail) + (legless ? 0f : -0.05f * br) + (rh - rh0);
                float clear = legless ? 0.02f * br : 0.22f * by;
                {   // a soft max, so the lift doesn't switch on with a kink between nodes
                    float lift = clear + 2f * rh - top, kk = 0.25f * br;
                    top += lift > kk ? lift : lift > -kk ? (lift + kk) * (lift + kk) / (4f * kk) : 0f;
                }
                float y = top - rh;
                float r = math.sqrt(rw * rh);                          // the node's round radius; its ring is squashed to rh x rw
                spine[i] = new float4(x, y, 0, r);
                ring[i] = new float2(rh / r, rw / r);
                topMax = math.max(topMax, top);
            }
            var spineX0 = new float[n]; var spineY0 = new float[n];
            for (int i = 0; i < n; i++) { spineX0[i] = spine[i].x; spineY0[i] = spine[i].y; }
            if (bp != null)
            {   // the player's line: the spine where its custom shape puts it (offsets on the generated one), not the
                // generated one; everything placed on the trunk follows (Surface, MapX)
                for (int i = 0; i < n; i++)
                {
                    var o = bp.SpineAt(i / (float)(n - 1));
                    var sp = spine[i];
                    sp.x += o.x * S; sp.y += o.y * S; sp.w *= math.max(0.3f, 1f + o.z);
                    if (i > 0) sp.x = math.max(sp.x, spine[i - 1].x + 0.02f * S);
                    spine[i] = sp;
                    topMax = math.max(topMax, sp.y + sp.w * ring[i].x);
                }
            }
            c.spineX0 = spineX0; c.spineY0 = spineY0;
            // one tube (tube: true): exact joins between its own nodes, so they don't swell where they meet
            for (int i = 0; i < n - 1; i++)
            {
            {
                // slopes at the nodes (central differences, one-sided at the ends): Hermite easing between them
                float Dr(int k) => 0.5f * (spine[math.min(k + 1, n - 1)].w - spine[math.max(k - 1, 0)].w) * (k == 0 || k == n - 1 ? 2f : 1f);
                float Dh(int k) => 0.5f * (ring[math.min(k + 1, n - 1)].x - ring[math.max(k - 1, 0)].x) * (k == 0 || k == n - 1 ? 2f : 1f);
                float2 Tn(int k) => math.normalizesafe(spine[math.min(k + 1, n - 1)].xy - spine[math.max(k - 1, 0)].xy, new float2(1, 0));
                B.Tube(spine[i].xyz, spine[i + 1].xyz, spine[i].w, spine[i + 1].w, ring[i].x, ring[i + 1].x,
                       new float2(Dr(i), Dr(i + 1)), new float2(Dh(i), Dh(i + 1)), Tn(i), Tn(i + 1), main);
            }
            }
            c.spine = spine; c.spineSec = ring;
            c.topY = topMax;
            if (bp != null)
                for (int k = 1; k < CreatureBlueprint.SpineK - 1; k++)
                {   // a vertebra's bump on the back at each of the spine's control points (where the studio's handles are)
                    var (pt, rh) = SpineCtl(c, k / (float)(CreatureBlueprint.SpineK - 1));
                    B.Ell(V(pt.x, pt.y + rh * 0.9f, 0), V(pt.w * 0.22f, pt.w * 0.16f, pt.w * 0.2f), main, 0.05f * pt.w, 0.35f);
                }

            // neck + head
            var nk = spine[n - 1];
            float hr = (0.27f * S * (1f + 0.1f * fat) + 0.03f * mouth * S) * ToonHead;
            // neck_len: a long neck reaches forward and up, a short one pulls the head in to the shoulders
            float nl = lay.neckLen, reach = nl >= 0f ? 1f + 0.9f * nl : 1f + 0.45f * nl;
            float3 head = V(nk.x + hr * (legless ? 0.6f : 0.9f) * reach,
                            nk.y + (legless ? 0.05f : 0.35f * (1f - 0.7f * flat)) * hr * 1.4f + (legless ? 0f : math.max(0f, nl) * hr * 2.2f), 0);
            var headRows = new List<(int, int)>();         // rows that make up the head (it turns at the neck: EvoCreatures)
            int hStart = B.s.rows.Count;
            B.Cone(nk.xyz, head, nk.w * 0.85f, hr * 0.8f, main, 0.1f * S, 0.35f);
            float3 headR = V(hr * 1.05f * (1f + 0.15f * flat), hr * 0.92f * (1f - 0.3f * flat), hr * 0.95f * (1f + 0.22f * flat));
            B.Ell(head, headR, main, 0.08f * S, 0.4f);
            // point on the head's surface in a direction (eyes sit on it, whatever its shape)
            float3 OnHead(float3 d, float f) => head + d * (f / math.length(d / headR));
            // snout and jaw (broad and flat on a sprawler, like a salamander's). The upper snout is cut flat along the mouth
            // line; the lower jaw is a part of its own ("jaw", hinged at the back of the mouth, riding on the head), so the
            // mouth really opens: EvoCreatures swings it to bite, chew, lap, call, yawn and snarl. Inside, both cut faces are
            // painted as the mouth (dark), with a tongue on the jaw; teeth hang from the upper jaw (a hunter has lower fangs too)
            float sl = hr * (0.55f + 0.35f * mouth) * (1f + 0.15f * flat);
            float3 snout = head + V(hr * 0.85f, -hr * 0.25f * (1f - 0.4f * flat), 0);
            float snh = hr * 0.42f * (0.8f + 0.3f * mouth) * (1f - 0.3f * flat), snw = hr * 0.55f * (1f + 0.3f * flat);
            float mouthLine = snout.y - 0.35f * snh;
            B.Ell(snout, V(sl, snh, snw), main, 0.07f * S, 0.45f, cut: mouthLine);
            c.hr = hr; c.head = head; c.headR = headR; c.sl = sl; c.snout = snout; c.snh = snh; c.snw = snw;
            float mouthY = snout.y - hr * 0.08f;
            float3 mouthCol = Pal(V(0.42f, 0.1f, 0.13f)), tongueCol = Pal(V(0.86f, 0.45f, 0.5f));
            B.Paint(V(snout.x, mouthLine, 0), V(sl * 1.05f, hr * 0.1f, snw * 0.8f), mouthCol);                // the roof of the mouth
            if (diet > 0.55f)
            {
                B.Ell(snout + V(sl * 0.3f, -hr * 0.08f, 0), V(sl * 0.75f, hr * 0.08f, snw * 0.9f), pal.lip, 0.02f * S, 0.1f, 0, CreatureShape.PatNone);
                int nt = 3 + (int)(mouth * 1.5f);
                foreach (int side in new[] { -1, 1 })
                    for (int q = 0; q < nt; q++)
                    {
                        float f = q / (float)math.max(1, nt - 1);
                        float tx = snout.x + sl * (0.85f - 0.8f * f);
                        float tz = side * hr * 0.42f * (0.35f + 0.65f * f);
                        float tl_ = hr * (0.18f + 0.06f * mouth) * (q == 0 ? 1.2f : 0.8f);
                        B.Cone(V(tx, mouthY + hr * 0.05f, tz), V(tx + 0.02f * S, mouthY - tl_, tz), 0.028f * S, 0.004f * S, pal.teeth, 0, 0.7f, 0, CreatureShape.PatNone);
                    }
            }
            else
            {
                if (diet > 0.3f)
                    foreach (int side in new[] { -1, 1 })
                    {
                        float tx = snout.x + sl * 0.55f;
                        B.Cone(V(tx, mouthY, side * hr * 0.3f), V(tx, mouthY - hr * 0.2f, side * hr * 0.3f), 0.025f * S, 0.004f * S, pal.teeth, 0, 0.7f, 0, CreatureShape.PatNone);
                    }
                foreach (int side in new[] { -1, 1 })
                    B.Paint(snout + V(sl * 0.88f, snh * 0.45f, side * snw * 0.32f), V(0.05f * S, 0.035f * S, 0.035f * S), pal.lip);   // nostrils, painted
            }
            {
                // the lower jaw: from the hinge in the cheek to just short of the snout's tip, its top a little above the
                // mouth line (inside the upper snout while shut), its bottom where the snout's underside was
                bool hunterJaw = diet > 0.55f;
                var hinge = V(head.x + 0.25f * hr, mouthLine + 0.04f * hr, 0);
                float tipX = snout.x + 0.9f * sl, backX = hinge.x - 0.12f * hr;
                float jrx = 0.5f * (tipX - backX), jry = 0.4f * snh * (hunterJaw ? 1.2f : 1f), jrz = snw * 0.88f;
                var jc = V(backX + jrx, mouthLine - 0.6f * jry, 0);
                B.Begin("jaw", hinge, length: tipX - hinge.x);
                B.Ell(jc, V(jrx, jry, jrz), main, 0.05f * S, 0.45f);
                B.Ell(V(jc.x + 0.1f * jrx, mouthLine - 0.1f * jry, 0), V(jrx * 0.92f, hr * (hunterJaw ? 0.06f : 0.05f), jrz * 1.02f), pal.lip,
                      0.03f * S, 0.15f, 0, CreatureShape.PatNone);                                              // the lower lip
                B.Paint(V(jc.x + 0.1f * jrx, mouthLine + 0.4f * jry, 0), V(jrx * 0.95f, jry * 0.6f, jrz * 0.75f), mouthCol);   // the floor of the mouth
                B.Ell(V(jc.x + 0.2f * jrx, mouthLine + 0.2f * jry, 0), V(jrx * 0.62f, jry * 0.38f, jrz * 0.48f), tongueCol,
                      0.03f * S, 0.55f, 0, CreatureShape.PatNone);                                              // the tongue
                if (hunterJaw)
                    foreach (int side in new[] { -1, 1 })
                    {
                        float tx = tipX - 0.3f * sl, tz = side * jrz * 0.55f;
                        B.Cone(V(tx, mouthLine - 0.12f * hr, tz), V(tx + 0.02f * S, mouthLine + hr * (0.12f + 0.04f * mouth), tz * 0.95f),
                               0.026f * S, 0.004f * S, pal.teeth, 0, 0.7f, 0, CreatureShape.PatNone);           // lower fangs
                    }
                B.End();
            }

            // eyes: set into the skull so a dome shows (not stuck on like buttons), mostly iris with a sliver of white,
            // a natural iris colour, a pupil shaped for the way of life (a hunter's slit, a grazer's bar, else round) and a
            // hooded upper lid (lower on a hunter: a focused look)
            if (eyes > 0)
            {
                float er = hr * (0.17f + 0.15f * eyeSize) * ToonEye;
                int nEye = 0;
                bool hunter = diet > 0.55f;
                float pupilStyle = hunter ? 1f : (!legless && eyeSide > 0.5f ? 2f : 0f);   // 0 round, 1 slit, 2 bar
                // iris colours (snapped to the palette): amber or gold on hunters; brown, hazel or green otherwise
                int pick = (int)math.floor(math.frac(main.x * 7.3f + main.y * 3.1f + main.z * 5.7f) * 3f);
                float3 irisCol = hunter ? Pal(pick == 0 ? V(0.97f, 0.62f, 0.12f) : V(0.95f, 0.78f, 0.2f))
                               : Pal(pick == 0 ? V(0.42f, 0.26f, 0.16f) : pick == 1 ? V(0.5f, 0.45f, 0.22f) : V(0.3f, 0.46f, 0.26f));
                float lidCut = hunter ? 0.3f : 0.5f;                   // a light lid: the eye's dome shows
                void EyeAt(float az, float el, float rr)
                {
                    el += 0.4f * flat;
                    var dirv = V(math.cos(el) * math.cos(az), math.sin(el), math.cos(el) * math.sin(az));
                    var ce = OnHead(dirv, 0.97f);
                    var look = V(math.cos(az) * (1f - 0.3f * eyeSide) + 0.25f, 0, math.sin(az) * (0.4f + 0.8f * eyeSide));
                    if (stalk > 0.05f)
                    {
                        // eye stalks: the eye rides up on a stalk (its own group, so it can sway)
                        float sl_ = (0.15f + 0.35f * stalk) * math.pow(S, 0.8f) * Ramp(stalk);
                        var up_ = math.normalize(dirv + V(0, 1.2f, 0));
                        var bse = head + dirv * hr * 0.7f;
                        ce = bse + up_ * (sl_ + rr * 0.6f);
                        B.Begin("stalk", bse, az >= 0 ? 1f : -1f, nEye * 1.9f, sl_);
                        B.Cone(bse, ce - up_ * rr * 0.5f, 0.045f * S * (0.6f + 0.4f * Ramp(stalk)), 0.028f * S, main, 0.04f * S, 0.4f);
                        B.Ell(ce, rr, irisCol, 0, 0.9f, 0, CreatureShape.PatEye, eyeDir: look);
                        B.s.rows[B.s.rows.Count - 1][31] = pupilStyle;
                        B.Ell(ce, rr * 1.12f, main, 0.02f * S, 0.3f, cut: ce.y + rr * 0.4f);    // eyelid
                        B.End();
                    }
                    else
                    {
                        // sunk into the head: the ball's centre sits below the surface, looking out mostly through its socket
                        ce -= dirv * rr * 0.22f;                                // the ball bulges out of its socket
                        look = math.normalize(math.lerp(math.normalize(look), dirv, 0.45f));
                        B.Ell(ce, rr, irisCol, 0, 0.9f, 0, CreatureShape.PatEye, eyeDir: look);
                        B.s.rows[B.s.rows.Count - 1][31] = pupilStyle;
                        B.Ell(ce, rr * 1.07f, main, 0.02f * S, 0.3f, cut: ce.y + rr * lidCut);    // hooded upper lid
                    }
                    nEye++;
                }
                float az0 = 0.45f + 0.85f * eyeSide;
                if (eyes == 1) EyeAt(0, 0.45f, er * 1.35f);
                else
                {
                    EyeAt(az0, 0.35f, er); EyeAt(-az0, 0.35f, er);
                    if (eyes == 3) EyeAt(0, 0.85f, er * 0.85f);
                    if (eyes >= 4) { EyeAt(az0 * 0.8f, 0.85f, er * 0.7f); EyeAt(-az0 * 0.8f, 0.85f, er * 0.7f); }
                }
            }

            headRows.Add((hStart, B.s.rows.Count));
            // the parts, each in its chosen design (CreatureParts.cs)
            hStart = B.s.rows.Count;
            SignalSpots(c, rawGene);                        // on the head: they turn with it
            headRows.Add((hStart, B.s.rows.Count));
            ChainLimbs(c, chains); SocketGrid(c);
            Shell(c, shell);                       // sets the top of the back for what grows on it
            Spikes(c, spikes);
            Leaves(c, gene("leaf"));
            Placed(c, CreatureLayout.WingsHome, lay.wings, () => Wings(c, wings));
            Fins(c, fins, shell, spikes);

            // camouflage knobs
            if (camo > 1.0f)
            {
                int nkn = (int)(3 + 2 * camo);
                for (int i = 0; i < nkn; i++)
                {
                    float u = (i + 0.5f) / nkn;
                    float x = -bl * 0.8f + bl * 1.5f * u;
                    foreach (int side in new[] { -1, 0, 1 })
                    {
                        if (side != 0 && rng.NextDouble() < 0.4) continue;
                        var pos = V(x + c.Uniform(-0.05f, 0.05f) * S, c.topY - br * (side == 0 ? 0.1f : 0.35f), side * br * 0.55f);
                        float rr = (0.05f + 0.02f * camo) * S * c.Uniform(0.7f, 1.2f);
                        B.Ell(pos, V(rr, rr * 0.7f, rr), main * 0.7f, 0.04f * S, 0.15f);
                    }
                }
            }

            Glow(c, gene("glow"));
            Placed(c, CreatureLayout.SacHome, lay.sac, () => Sac(c, gene("gas_sac")));

            // venom: swollen glands behind the jaw and a pair of long fangs
            hStart = B.s.rows.Count;
            if (venom > 0.05f)
            {
                float vr = 0.09f * S * math.pow(venom, 0.6f) * Ramp(venom);
                var vc = Pal(V(0.45f, 0.05f, 0.75f));
                foreach (int side in new[] { -1, 1 })
                {
                    B.Ell(head + V(hr * 0.15f, -hr * 0.35f, side * hr * 0.75f), V(vr * 1.2f, vr, vr), vc, 0.03f * S, 0.9f, 0.5f, CreatureShape.PatNone);
                    var ft = snout + V(sl * 0.55f, -hr * 0.2f, side * hr * 0.22f);
                    B.Cone(ft, ft + V(0.02f * S, -hr * (0.2f + 0.25f * math.min(venom, 2)) * Ramp(venom), 0), 0.03f * S, 0.004f * S, pal.teeth, 0, 0.8f, 0, CreatureShape.PatNone);
                }
            }

            headRows.Add((hStart, B.s.rows.Count));

            // heat pits: rows of dark dimples along the snout with a faint warm glow
            hStart = B.s.rows.Count;
            if (pits > 0.05f)
            {
                int npit = 2 + (int)(1.5f * math.min(pits, 2f));
                float pr = 0.035f * S * (0.6f + 0.4f * Ramp(pits));
                var pc = Pal(pal.lip * 0.5f + V(0.5f, 0.08f, 0.02f) * 0.5f);
                foreach (int side in new[] { -1, 1 })
                    for (int q = 0; q < npit; q++)
                    {
                        float u = q / (float)math.max(1, npit - 1);
                        var pp = snout + V(sl * (0.65f - 0.55f * u), hr * 0.02f, side * hr * (0.42f + 0.06f * u));
                        B.Ell(pp, V(pr * 1.3f, pr, pr * 0.6f), pc, 0, 0.2f, 0.35f, CreatureShape.PatNone);
                    }
            }

            headRows.Add((hStart, B.s.rows.Count));
            Ears(c, ears);

            // filter mouth: a wide scoop jaw lined with baleen
            if (filt > 0.05f)
            {
                float fw = hr * (0.45f + 0.35f * filt) * Ramp(filt) + hr * 0.2f;
                var hinge = head + V(hr * 0.3f, -hr * 0.35f, 0);
                B.Begin("filter", hinge, length: fw);
                var jaw = snout + V(sl * 0.15f, -hr * 0.42f, 0);
                B.Ell(jaw, V(sl * 1.05f, hr * 0.16f, fw), main, 0.05f * S, 0.4f);
                int nb = 5 + (int)(3 * math.min(filt, 2f));
                foreach (int side in new[] { -1, 1 })
                    for (int q = 0; q < nb; q++)
                    {
                        float u = q / (float)math.max(1, nb - 1);
                        float tx = jaw.x + sl * (0.8f - 1.2f * u), tz = side * fw * (0.85f - 0.2f * math.abs(0.5f - u));
                        B.Cone(V(tx, jaw.y + hr * 0.1f, tz * 0.95f), V(tx, jaw.y + hr * 0.38f, tz * 0.85f), 0.012f * S, 0.006f * S, pal.horn * 0.9f, 0, 0.3f, 0, CreatureShape.PatNone);
                    }
                B.End();
            }

            // ink sac under the tail base
            int r0 = B.s.rows.Count, g0 = B.s.groups.Count;
            if (ink > 0.05f)
            {
                float ir = 0.16f * S * math.pow(ink, 0.6f) * Ramp(ink);
                B.Ell(V(-bl * 0.75f, by - br * 0.45f, 0), V(ir * 1.3f, ir, ir * 1.1f), Pal(V(0.2f, 0.13f, 0.18f)), 0.05f * S, 0.95f, 0, CreatureShape.PatNone);
            }
            Reanchor(c, r0, g0, CreatureLayout.InkHome, lay.ink);

            Frill(c, gene("frill"));

            // brood: a clutch of eggs carried on the back
            r0 = B.s.rows.Count; g0 = B.s.groups.Count;
            if (brood > 0.05f)
            {
                int ne = 2 + (int)(2.5f * math.min(brood, 2f));
                float er_ = 0.09f * S * (0.6f + 0.4f * Ramp(brood));
                var centre = V(-bl * 0.25f, c.topY - er_ * 0.3f, 0);
                var egg = Pal(V(0.85f, 0.8f, 0.62f) * 0.75f + pal.accent * 0.25f);
                B.Begin("eggs", centre, length: er_);
                for (int q = 0; q < ne; q++)
                {
                    float a = q * 2.399f, rr = er_ * 1.5f * math.sqrt(q / (float)math.max(1, ne - 1));
                    var ce = centre + V(math.cos(a) * rr * 1.3f, er_ * 0.35f + 0.15f * er_ * (q % 2), math.sin(a) * rr);
                    B.Ell(ce, V(er_ * 1.15f, er_, er_), egg, 0.02f * S, 0.95f, 0.06f, CreatureShape.PatNone);
                }
                B.End();
            }

            Reanchor(c, r0, g0, CreatureLayout.BroodHome, lay.brood);

            // root tendrils from the belly
            if (roots > 0.05f)
            {
                int nr = 3 + (int)(2 * math.min(roots, 2f));
                float rl = by - br * 0.4f;
                var rc = Pal(pal.leaf * 0.35f + pal.dark * 0.65f);
                var belly = V(-bl * 0.1f, by - br * 0.55f, 0);
                B.Begin("roots", belly, length: math.max(rl, 0.1f));
                for (int q = 0; q < nr; q++)
                {
                    float a = q * 2.399f + 0.5f;
                    float spread = br * 0.6f * (0.4f + 0.6f * Ramp(roots));
                    var bse = belly + V(math.cos(a) * br * 0.35f, 0, math.sin(a) * br * 0.3f);
                    var pts = new List<float3>();
                    foreach (float u in Linspace(0, 1, 6))
                        pts.Add(bse + V(math.cos(a) * spread * u + 0.04f * S * math.sin(u * 7 + q), -rl * u * math.sqrt(Ramp(roots)), math.sin(a) * spread * u));
                    B.Chain(pts, 0.035f * S, 0.008f * S, rc, 0, 0.03f * S, 0.2f, CreatureShape.PatNone);
                }
                B.End();
            }

            // posture: balance the body over its feet (CreaturePose), carry everything onto the curved spine, then
            // stand the legs under the posed hips
            // (the player's line: no posture solve; its spine is where its custom shape puts it, so moving a leg doesn't tip
            // the whole body)
            var pose = bp != null ? CreaturePose.Level(c.by) : Posture(c);
            c.pose = pose;
            if (!pose.IsLevel) Warp(B.s, pose);
            Legs(c);
            B.s.S = S;
            B.s.spineCtl = new Vector4[CreatureBlueprint.SpineK];
            for (int k = 0; k < CreatureBlueprint.SpineK; k++)
            {
                var (pt, _) = SpineCtl(c, k / (float)(CreatureBlueprint.SpineK - 1));
                var pp = pose.Point(pt.xyz);
                B.s.spineCtl[k] = new Vector4(pp.x, pp.y, pp.z, pt.w);
            }
            if (bp != null && legs > 0) StandOnFeet(B.s, c);
            SplitHead(B, headRows, pose.Point(nk.xyz), pose.Point(head), hr, pose.Point(snout + V(sl * 0.9f, -snh * 0.35f, 0)));
            B.s.pitch = pose.pitch;

            // shading parameters (as in mesh.py)
            var sh_ = B.s;
            float3 cmin = new float3(1e9f), cmax = new float3(-1e9f);
            foreach (var r in sh_.rows) { var ce = V(r[32], r[33], r[34]); cmin = math.min(cmin, ce); cmax = math.max(cmax, ce); }
            sh_.sceneScale = math.max(0.3f, math.length(cmax - cmin) / 3.5f);
            float spot = 0.35f + 0.6f * (float)new System.Random(seed * 7 + 1).NextDouble();
            sh_.spotAmount = math.max(spot, math.min(1f, 0.3f + 0.35f * camo));
            sh_.spotColour = pal.spot;
            sh_.noiseSeed = (seed % 97) * 1.37f;
            // skin texture: what is this body built for? Water -> fish scales; wings -> feathers;
            // upright, well-padded, big-eared -> fur; sprawling, spiky, armoured or poisonous -> lizard scales
            float aq = math.saturate(0.8f * fins + 0.6f * filt + (legless ? 0.45f : 0f) + 0.2f * tent);
            float coat = rawGene("coat");
            float fe, fu, li;
            if (coat >= 0f)
            {
                // the coat gene (planet runs, where it keeps out the cold): thick coat = fur (feathers on a flier),
                // thin coat = bare scales (lizard scales on land, fish scales in the water)
                fe = math.saturate((wings - 0.15f) * 1.4f) * math.saturate(0.3f + coat);
                fu = insect ? 0f : math.saturate((coat - 0.35f) * 1.3f) * (legless ? 0.5f : 1f);
                li = math.saturate(1.1f - 0.9f * coat) * (0.6f + 0.4f * sprawl) + 0.3f * spikes + 0.3f * shell + 0.3f * pskin + (insect ? 0.3f : 0f);
                aq *= math.saturate(1.2f - 0.6f * coat);
            }
            else
            {
                fe = math.saturate((wings - 0.15f) * 1.4f);
                fu = legless || insect ? 0f : math.saturate(0.45f * fat + 0.6f * ears + 0.7f * (1f - sprawl) - 0.4f * shell - 0.3f * pskin);
                li = math.saturate(0.35f + 0.5f * sprawl + 0.4f * spikes + 0.3f * shell + 0.4f * pskin + (insect ? 0.3f : 0f));
            }
            var wv = new float4(aq, fu, fe, li); wv *= wv;              // the strongest calling wins most of the skin
            sh_.skin = wv / math.max(1e-4f, wv.x + wv.y + wv.z + wv.w);
            float coarse = math.saturate(0.6f * spikes + 0.5f * shell + 0.25f * pskin + (coat >= 0f ? math.saturate((coat - 0.9f) * 0.9f) : 0.25f * fat));
            float variant = (seed * 0.6180339f + 0.137f) % 1f; if (variant < 0f) variant += 1f;
            sh_.skinStyle = new float4(math.clamp(1f / math.sqrt(sh_.sceneScale), 0.8f, 1.2f), coarse, math.saturate(aq * 1.2f), variant);
            sh_.designs = c.d;
            sh_.design = CreatureDesigns.Describe(c.d, gene, PartShow);
            return sh_;
        }
    }
}
