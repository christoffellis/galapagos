using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>The world tools' marks (EvoReplayDirector.Terra), drawn with Evolution/ToolOverlay: rings, filled zones,
    /// lines and paths laid on the planet's ground (or the water's surface), lifted a little more the further the camera
    /// is so they stay on top of the facets; and free-floating glows and streaks (the incoming asteroid). One mesh, made
    /// afresh each frame: Begin, add marks, Draw. Colours are sRGB (converted here).</summary>
    public sealed class EvoToolOverlay
    {
        readonly EvoWorld world;
        readonly Mesh mesh;
        readonly Material mat;
        RenderParams rp;
        readonly List<Vector3> v = new List<Vector3>(4096);
        readonly List<Color> c = new List<Color>(4096);
        readonly List<Vector4> uv = new List<Vector4>(4096);
        readonly List<int> t = new List<int>(8192);
        Vector3 camPos;
        float pxScale = 0.002f;                  // world units per screen pixel per unit of distance
        float R;

        public const float Band = 0f, Dashed = 1f, Glow = 2f, Fill = 3f;

        public EvoToolOverlay(Shader shader, EvoWorld world)
        {
            this.world = world;
            mat = new Material(shader) { name = "Evo Tool Overlay" };
            mesh = new Mesh { name = "Evo Tool Overlay", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                         worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
        }

        public void Begin(Camera cam)
        {
            v.Clear(); c.Clear(); uv.Clear(); t.Clear();
            camPos = cam.transform.position;
            pxScale = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
            R = world.BaseR;
        }

        /// <summary>World units that look px pixels wide at a point.</summary>
        public float Px(Vector3 p, float px) => px * pxScale * Vector3.Distance(camPos, p);

        /// <summary>The ground (or water surface) under a direction, lifted to stay clear of the facets.</summary>
        public Vector3 OnGround(Vector3 p, float extra = 0f)
        {
            var u = p.normalized;
            float h = world.WaterOrGroundP(u * R);
            var q = u * (R + h);
            return u * (R + h + 0.3f + Px(q, 1.6f) + extra);
        }

        /// <summary>The point at a great-circle distance d (metres) from centre, toward bearing a (radians, in the frame
        /// east, north), on the sphere of radius R (no height).</summary>
        Vector3 Around(Vector3 centreDir, Vector3 east, Vector3 north, float d, float a)
        {
            float g = d / R;
            return (centreDir * Mathf.Cos(g) + (east * Mathf.Cos(a) + north * Mathf.Sin(a)) * Mathf.Sin(g)) * R;
        }

        static Color Lin(Color s) { var l = s.linear; l.a = s.a; return l; }

        void Quad(int a, int b, int cc, int d) { t.Add(a); t.Add(b); t.Add(cc); t.Add(a); t.Add(cc); t.Add(d); }

        /// <summary>A ring of radius r (metres along the ground) round centre, w wide.</summary>
        public void Ring(Vector3 centre, float r, float w, Color col, float kind = Band, float dash = 6f)
        {
            if (r <= 0.05f || col.a <= 0.003f) return;
            if (kind == Band) RingStrip(centre, r, w * 2.6f, new Color(0.05f, 0.04f, 0.08f, 0.32f * col.a), Band, dash);   // a dark halo: reads on cloud and snow
            RingStrip(centre, r, w, col, kind, dash);
        }

        void RingStrip(Vector3 centre, float r, float w, Color col, float kind, float dash)
        {
            EvoPlanet.Frame(centre, out var east, out var north, out var up);
            var cd = centre.normalized;
            int seg = Mathf.Clamp(Mathf.CeilToInt(r * 0.9f), 40, 180);
            var lc = Lin(col);
            int b0 = v.Count;
            float circ = 2f * Mathf.PI * r;
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                float along = i / (float)seg * circ / Mathf.Max(0.5f, dash);
                v.Add(OnGround(Around(cd, east, north, Mathf.Max(0f, r - w * 0.5f), a))); c.Add(lc); uv.Add(new Vector4(along, -1f, kind, 0));
                v.Add(OnGround(Around(cd, east, north, r + w * 0.5f, a))); c.Add(lc); uv.Add(new Vector4(along, 1f, kind, 0));
            }
            for (int i = 0; i < seg; i++) { int a = b0 + i * 2; Quad(a, a + 1, a + 3, a + 2); }
        }

        /// <summary>A filled disc of radius r round centre: opacity from inner (at the middle) to outer (at the edge).</summary>
        public void Disc(Vector3 centre, float r, Color inner, Color outer)
        {
            if (r <= 0.05f) return;
            EvoPlanet.Frame(centre, out var east, out var north, out var up);
            var cd = centre.normalized;
            int seg = Mathf.Clamp(Mathf.CeilToInt(r * 0.6f), 24, 72), rings = Mathf.Clamp(Mathf.CeilToInt(r / 4f), 3, 16);
            var li = Lin(inner); var lo = Lin(outer);
            int b0 = v.Count;
            v.Add(OnGround(centre)); c.Add(li); uv.Add(new Vector4(0, 0, Fill, 0));
            for (int k = 1; k <= rings; k++)
            {
                float f = k / (float)rings;
                var lk = Color.Lerp(li, lo, f);
                for (int i = 0; i < seg; i++)
                {
                    float a = i / (float)seg * Mathf.PI * 2f;
                    v.Add(OnGround(Around(cd, east, north, r * f, a))); c.Add(lk); uv.Add(new Vector4(0, 0, Fill, 0));
                }
            }
            for (int i = 0; i < seg; i++) { t.Add(b0); t.Add(b0 + 1 + (i + 1) % seg); t.Add(b0 + 1 + i); }
            for (int k = 1; k < rings; k++)
            {
                int r0 = b0 + 1 + (k - 1) * seg, r1 = r0 + seg;
                for (int i = 0; i < seg; i++)
                {
                    int i1 = (i + 1) % seg;
                    Quad(r0 + i, r1 + i, r1 + i1, r0 + i1);
                }
            }
        }

        /// <summary>A band along points on the ground (a river being drawn, a fissure), w wide.</summary>
        public void Path(IList<Vector3> pts, float w, Color col, float kind = Band, float dash = 6f, int from = 0, int to = -1)
        {
            if (to < 0) to = pts.Count;
            if (to - from < 2 || col.a <= 0.003f) return;
            var lc = Lin(col);
            int b0 = v.Count; float along = 0f;
            for (int i = from; i < to; i++)
            {
                var p = pts[i];
                var up = p.normalized;
                var tg = pts[Mathf.Min(to - 1, i + 4)] - pts[Mathf.Max(from, i - 4)];     // (over a few points: no fans at sharp turns)
                if (tg.sqrMagnitude < 1e-6f) tg = pts[Mathf.Min(to - 1, i + 1)] - pts[Mathf.Max(from, i - 1)];
                var side = Vector3.Cross(up, tg).normalized * (w * 0.5f);
                if (i > from) along += Vector3.Distance(pts[i], pts[i - 1]) / Mathf.Max(0.5f, dash);
                v.Add(OnGround(p - side)); c.Add(lc); uv.Add(new Vector4(along, -1f, kind, 0));
                v.Add(OnGround(p + side)); c.Add(lc); uv.Add(new Vector4(along, 1f, kind, 0));
            }
            for (int i = 0; i < to - from - 1; i++) { int a = b0 + i * 2; Quad(a, a + 1, a + 3, a + 2); }
        }

        readonly List<Vector3> line = new List<Vector3>(256);

        /// <summary>A band along the great circle from a to b on the ground.</summary>
        public void Line(Vector3 a, Vector3 b, float w, Color col, float kind = Band, float dash = 6f)
        {
            var ua = a.normalized; var ub = b.normalized;
            float ang = Mathf.Acos(Mathf.Clamp(Vector3.Dot(ua, ub), -1f, 1f));
            int n = Mathf.Clamp(Mathf.CeilToInt(ang * R / 1.5f), 2, 240);
            line.Clear();
            for (int i = 0; i <= n; i++) line.Add(Vector3.Slerp(ua, ub, i / (float)n) * R);
            Path(line, w, col, kind, dash);
        }

        readonly List<Vector3> edge = new List<Vector3>(256);

        /// <summary>The two edges of a band hw either side of the great circle from a to b (thin lines, w wide): a zone's
        /// outline, dashed or not.</summary>
        public void LineEdges(Vector3 a, Vector3 b, float hw, float w, Color col, float kind = Dashed, float dash = 6f)
        {
            var ua = a.normalized; var ub = b.normalized;
            float ang = Mathf.Acos(Mathf.Clamp(Vector3.Dot(ua, ub), -1f, 1f));
            int n = Mathf.Clamp(Mathf.CeilToInt(ang * R / 1.5f), 2, 240);
            for (int s = -1; s <= 1; s += 2)
            {
                edge.Clear();
                for (int i = 0; i <= n; i++)
                {
                    var p = Vector3.Slerp(ua, ub, i / (float)n);
                    var side = Vector3.Cross(p, ub - ua).normalized;
                    edge.Add((p * R + side * (s * hw)).normalized * R);
                }
                Path(edge, w, col, kind, dash);
            }
        }

        /// <summary>A soft round glow of radius r facing the camera (free in space).</summary>
        public void GlowAt(Vector3 p, float r, Color col)
        {
            var f = (camPos - p).normalized;
            var right = Vector3.Cross(Vector3.up, f);
            if (right.sqrMagnitude < 1e-6f) right = Vector3.Cross(Vector3.forward, f);
            right = right.normalized * r;
            var up = Vector3.Cross(f, right).normalized * r;
            var lc = Lin(col);
            int b0 = v.Count;
            v.Add(p - right - up); uv.Add(new Vector4(-1, -1, Glow, 0)); c.Add(lc);
            v.Add(p + right - up); uv.Add(new Vector4(1, -1, Glow, 0)); c.Add(lc);
            v.Add(p + right + up); uv.Add(new Vector4(1, 1, Glow, 0)); c.Add(lc);
            v.Add(p - right + up); uv.Add(new Vector4(-1, 1, Glow, 0)); c.Add(lc);
            Quad(b0, b0 + 1, b0 + 2, b0 + 3);
        }

        /// <summary>A streak from a (wide, colour ca) to b (narrow, cb) facing the camera: the asteroid's trail.</summary>
        public void Streak(Vector3 a, Vector3 b, float wa, float wb, Color ca, Color cb)
        {
            var dir = b - a;
            var f = (camPos - (a + b) * 0.5f).normalized;
            var side = Vector3.Cross(dir, f).normalized;
            var la = Lin(ca); var lb = Lin(cb);
            int b0 = v.Count;
            v.Add(a - side * wa); c.Add(la); uv.Add(new Vector4(0, -1, Band, 0));
            v.Add(a + side * wa); c.Add(la); uv.Add(new Vector4(0, 1, Band, 0));
            v.Add(b + side * wb); c.Add(lb); uv.Add(new Vector4(0, 1, Band, 0));
            v.Add(b - side * wb); c.Add(lb); uv.Add(new Vector4(0, -1, Band, 0));
            Quad(b0, b0 + 1, b0 + 2, b0 + 3);
        }

        /// <summary>Build the marks and draw them; `now` false leaves the drawing to someone else (DrawTo: over the paper).</summary>
        public void Draw(bool now = true)
        {
            mesh.Clear();
            if (v.Count == 0) return;
            mesh.SetVertices(v);
            mesh.SetColors(c);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(t, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            if (now) Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.identity);
        }

        public void DrawTo(RasterCommandBuffer cmd) { if (mesh != null && mat != null && mesh.vertexCount > 0) cmd.DrawMesh(mesh, Matrix4x4.identity, mat, 0, 0); }

        public void Dispose()
        {
            if (mesh != null) Object.Destroy(mesh);
            if (mat != null) Object.Destroy(mat);
        }
    }
}
