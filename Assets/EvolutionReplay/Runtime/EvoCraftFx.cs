using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>The craft table's small effects (TRIBAL.md section 12): dust when something lands or is struck, chips and
    /// sparks off stone, bark and wood bits, splashes and drips from the bowl, steam and embers from the flame, golden motes
    /// when a tool is found. Camera-facing quads in one mesh, rebuilt each frame (Evolution/CraftFx, Resources). All in the
    /// table's own space (y up, the floor's height given by the table).</summary>
    public sealed class EvoCraftFx
    {
        struct P
        {
            public Vector3 p, v;
            public float age, life, s0, s1, grav, drag, soft, lit, floorY, bounce, stretch;
            public Color c0, c1;                     // premultiplied at use; alpha 0: adds light
        }
        readonly List<P> ps = new List<P>(512);
        readonly Mesh mesh;
        readonly GameObject go;
        readonly System.Func<Vector3, float> floorH;
        readonly List<Vector3> vs = new List<Vector3>(); readonly List<Color> cs = new List<Color>();
        readonly List<Vector4> uvs = new List<Vector4>(); readonly List<int> tris = new List<int>();
        public const int Max = 900;

        public EvoCraftFx(Transform parent, int layer, System.Func<Vector3, float> floorH)
        {
            this.floorH = floorH;
            mesh = new Mesh { name = "Craft fx" };
            mesh.MarkDynamic();
            go = new GameObject("fx") { layer = layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            var sh = Resources.Load<Shader>("EvoCraftFx");
            r.sharedMaterial = sh != null ? new Material(sh) { name = "Evo Craft Fx" } : null;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        }

        public void Dispose()
        {
            var r = go != null ? go.GetComponent<MeshRenderer>() : null;
            if (r != null && r.sharedMaterial != null) Kill(r.sharedMaterial);
            Kill(mesh); Kill(go);
        }
        static void Kill(Object o) { if (o == null) return; if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); }

        public void Clear() => ps.Clear();
        public int Count => ps.Count;

        void Add(Vector3 at, Vector3 v, float life, float s0, float s1, Color c0, Color c1, float grav = 0f, float drag = 0f,
                 float soft = 1f, float lit = 0f, float bounce = -1f, float stretch = 0f)
        {
            if (ps.Count >= Max) ps.RemoveAt(0);
            ps.Add(new P { p = at, v = v, life = life, s0 = s0, s1 = s1, c0 = c0, c1 = c1, grav = grav, drag = drag, soft = soft, lit = lit,
                           bounce = bounce, floorY = floorH(at), stretch = stretch });
        }

        static Vector3 Ring(float speed, float up)
        {
            float a = Random.value * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(a) * speed * Random.Range(0.5f, 1f), up * Random.Range(0.6f, 1.2f), Mathf.Sin(a) * speed * Random.Range(0.5f, 1f));
        }
        static Color Fade(Color c) => new Color(c.r, c.g, c.b, 0f) * 0f;

        // ------------------------------------------------------------ the effects
        static readonly Color DustCol = new Color(0.56f, 0.47f, 0.37f, 0.42f);

        /// <summary>A low puff of floor dust (something landing, set down, bumped).</summary>
        public void Dust(Vector3 at, float amount = 1f)
        {
            int n = Mathf.RoundToInt(3 * amount) + 2;
            for (int i = 0; i < n; i++)
            {
                var v = Ring(0.16f * amount + 0.04f, 0.04f);
                var c = DustCol * Random.Range(0.85f, 1.1f); c.a = DustCol.a * Random.Range(0.4f, 0.9f);
                float sz = Random.Range(0.6f, 1.2f);
                Add(at + new Vector3(v.x, 0f, v.z) * 0.05f + Vector3.up * 0.008f, v, Random.Range(0.45f, 0.8f), 0.014f * sz, 0.045f * sz * Mathf.Sqrt(amount), c, Fade(c), -0.02f, 5f, 1f, 1f);
            }
        }

        /// <summary>Bits knocked off by a stroke: chips (crisp, falling, bouncing) of this colour, with dust.</summary>
        public void Chips(Vector3 at, Color col, int n, float size = 0.008f, float speed = 0.5f)
        {
            for (int i = 0; i < n; i++)
            {
                var v = Ring(speed, speed * 1.2f);
                var c = col * Random.Range(0.8f, 1.15f); c.a = 1f;
                Add(at + Vector3.up * 0.02f, v, Random.Range(0.6f, 1.1f), size * Random.Range(0.5f, 1.2f), size * 0.8f, c, c, 2.6f, 0.6f, 0f, 1f, 0.3f, 0.012f);
            }
        }

        /// <summary>Sparks off stone striking stone: bright, fast, falling, gone in a blink.</summary>
        public void Sparks(Vector3 at, int n = 9)
        {
            for (int i = 0; i < n; i++)
            {
                var v = Ring(0.75f, 1.0f);                       // up and out of the gap, not a flat star
                var c0 = new Color(1f, 0.62f, 0.24f, 0f) * 1.7f; var c1 = new Color(1f, 0.32f, 0.05f, 0f) * 0.9f;
                Add(at + Vector3.up * 0.03f, v, Random.Range(0.18f, 0.4f), 0.0036f, 0.0015f, c0, c1, 2.2f, 1.4f, 0.25f, 0f, 0.2f, Random.Range(0.012f, 0.028f));
            }
        }

        /// <summary>Water flung off (a splash) or dripping.</summary>
        public void Splash(Vector3 at, int n = 10, float speed = 0.45f)
        {
            for (int i = 0; i < n; i++)
            {
                var v = Ring(speed * 0.6f, speed * 1.5f);
                var c = new Color(0.62f, 0.78f, 0.86f, 0.8f);
                Add(at + Vector3.up * 0.02f, v, Random.Range(0.35f, 0.6f), 0.007f, 0.005f, c, Fade(c), 2.4f, 0.2f, 0.1f, 0.4f);
            }
        }
        public void Drip(Vector3 at)
        {
            var c = new Color(0.62f, 0.78f, 0.86f, 0.85f);
            Add(at, new Vector3(0f, -0.05f, 0f), 0.5f, 0.006f, 0.006f, c, c * 0.6f, 2.4f, 0f, 0.05f, 0.4f);
        }

        /// <summary>Steam off something wet in the flame: soft pale wisps rising and spreading.</summary>
        public void Steam(Vector3 at, int n = 1)
        {
            for (int i = 0; i < n; i++)
            {   // big slow pale wisps, swelling as they climb and drift
                var c = new Color(0.68f, 0.67f, 0.65f, 0f) * Random.Range(0.9f, 1.05f); c.a = Random.Range(0.15f, 0.24f);
                Add(at + new Vector3(Random.Range(-0.015f, 0.015f), 0.01f, Random.Range(-0.015f, 0.015f)), new Vector3(Random.Range(-0.03f, 0.03f), Random.Range(0.26f, 0.38f), Random.Range(-0.03f, 0.03f)),
                    Random.Range(0.9f, 1.4f), 0.01f, 0.075f, c, Fade(c), -0.08f, 1.1f, 1f, 0.6f);
            }
        }

        /// <summary>Smoke: a darker puff rising (something dried hard in the flame).</summary>
        public void Smoke(Vector3 at, int n = 6)
        {
            for (int i = 0; i < n; i++)
            {
                var c = new Color(0.32f, 0.29f, 0.27f, 0.45f);
                Add(at + Ring(0.02f, 0f), new Vector3(Random.Range(-0.05f, 0.05f), 0.28f, Random.Range(-0.05f, 0.05f)), Random.Range(1f, 1.6f), 0.04f, 0.14f, c, Fade(c), -0.04f, 1f, 1f, 0.5f);
            }
        }

        /// <summary>An ember drifting up from the torch.</summary>
        public void Ember(Vector3 at)
        {
            var c0 = new Color(1f, 0.7f, 0.3f, 0f) * 1.4f; var c1 = new Color(1f, 0.25f, 0.05f, 0f) * 0.4f;
            Add(at, new Vector3(Random.Range(-0.06f, 0.06f), Random.Range(0.25f, 0.45f), Random.Range(-0.06f, 0.06f)), Random.Range(0.8f, 1.6f),
                0.006f, 0.003f, c0, c1, -0.1f, 0.8f, 0.4f, 0f);
        }

        /// <summary>A mote of dust hanging in the daylight from the smoke hole (very faint, very slow).</summary>
        public void Mote(Vector3 at)
        {
            var c = new Color(1f, 0.92f, 0.75f, 0f) * 0.18f;
            Add(at, new Vector3(Random.Range(-0.02f, 0.02f), Random.Range(-0.01f, 0.02f), Random.Range(-0.02f, 0.02f)), Random.Range(3f, 6f), 0.004f, 0.004f, c, Fade(c), 0f, 0f, 0.8f, 0f);
        }

        /// <summary>A tool found: golden motes spiralling up from it, and a ring of dust.</summary>
        public void Discover(Vector3 at)
        {
            for (int i = 0; i < 40; i++)
            {   // a loose spiral of warm gold motes, all sizes, rising and slowing
                float a = Random.value * Mathf.PI * 2f, r = Random.Range(0.02f, 0.16f);
                var tang = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
                var c0 = Color.Lerp(new Color(1f, 0.52f, 0.06f, 0f), new Color(1f, 0.7f, 0.22f, 0f), Random.value) * Random.Range(1.1f, 1.6f);
                var c1 = new Color(1f, 0.45f, 0.08f, 0f) * 0.3f;
                var v = tang * Random.Range(0.08f, 0.22f) + Vector3.up * Random.Range(0.15f, 0.5f) + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.05f;
                float sz = Random.Range(0.004f, 0.012f);
                Add(at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r + Vector3.up * Random.Range(0.02f, 0.08f), v, Random.Range(0.8f, 1.8f), sz, sz * 0.4f, c0, c1, -0.06f, 1.4f, 0.7f, 0f);
            }
            // a warm glow over the tool, and a softer, wider one on the floor under it, both fading over a second
            // (held up off the floor so the camera-facing quad never cuts into it; the found light warms the floor under it)
            Add(at + Vector3.up * 0.14f, Vector3.zero, 1.3f, 0.1f, 0.17f, new Color(1f, 0.6f, 0.16f, 0f) * 0.5f, Fade(Color.black), 0f, 0f, 1f, 0f);
            Dust(at, 0.8f);
        }

        /// <summary>A small poof where a new piece appears.</summary>
        public void Poof(Vector3 at, Color tint)
        {
            for (int i = 0; i < 7; i++)
            {
                var v = Ring(0.18f, 0.12f);
                var c = Color.Lerp(DustCol, tint, 0.4f); c.a = 0.45f;
                Add(at + Vector3.up * 0.02f, v, Random.Range(0.4f, 0.7f), 0.03f, 0.08f, c, Fade(c), -0.03f, 4f, 1f, 1f);
            }
        }

        // ------------------------------------------------------------ step and draw
        public void Step(float dt)
        {
            for (int i = ps.Count - 1; i >= 0; i--)
            {
                var q = ps[i];
                q.age += dt;
                if (q.age >= q.life) { ps.RemoveAt(i); continue; }
                q.v.y -= q.grav * dt;
                q.v *= Mathf.Exp(-q.drag * dt);
                q.p += q.v * dt;
                if (q.bounce >= 0f && q.p.y < q.floorY + 0.003f)
                {   // chips land, hop once or twice and lie still
                    q.p.y = q.floorY + 0.003f;
                    if (q.v.y < -0.15f) { q.v.y = -q.v.y * q.bounce; q.v.x *= 0.5f; q.v.z *= 0.5f; }
                    else { q.v = Vector3.zero; q.grav = 0f; }
                }
                ps[i] = q;
            }
        }

        /// <summary>Rebuild the quads facing the camera (its right and up in table space).</summary>
        public void Draw(Vector3 right, Vector3 up)
        {
            vs.Clear(); cs.Clear(); uvs.Clear(); tris.Clear();
            foreach (var q in ps)
            {
                float t = q.age / q.life;
                float s = Mathf.Lerp(q.s0, q.s1, t);
                var c = Color.Lerp(q.c0, q.c1, t);
                float fadeIn = Mathf.Clamp01(q.age / 0.06f), fadeOut = q.bounce >= 0f ? Mathf.Clamp01((1f - t) / 0.25f) : 1f;
                c *= fadeIn * fadeOut;
                var pm = new Color(c.r * Mathf.Max(c.a, 0f) + (c.a <= 0f ? c.r : 0f), c.g * Mathf.Max(c.a, 0f) + (c.a <= 0f ? c.g : 0f),
                                   c.b * Mathf.Max(c.a, 0f) + (c.a <= 0f ? c.b : 0f), Mathf.Max(c.a, 0f));
                int b = vs.Count;
                Vector3 r = right * s, u = up * s;
                if (q.stretch > 0f && q.v.sqrMagnitude > 1e-6f)
                {   // drawn along its flight: a streak (sparks), a tumbling sliver (chips)
                    var fwd = Vector3.Cross(right, up);
                    var vd = q.v - fwd * Vector3.Dot(q.v, fwd);
                    if (vd.sqrMagnitude > 1e-8f)
                    {
                        var dir = vd.normalized;
                        r = dir * (s + q.v.magnitude * q.stretch);
                        u = Vector3.Cross(fwd, dir).normalized * s;
                    }
                }
                vs.Add(q.p - r - u); vs.Add(q.p + r - u); vs.Add(q.p + r + u); vs.Add(q.p - r + u);
                for (int k = 0; k < 4; k++) cs.Add(pm);
                uvs.Add(new Vector4(-1, -1, q.soft, q.lit)); uvs.Add(new Vector4(1, -1, q.soft, q.lit));
                uvs.Add(new Vector4(1, 1, q.soft, q.lit)); uvs.Add(new Vector4(-1, 1, q.soft, q.lit));
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 1); tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
            }
            mesh.Clear();
            mesh.SetVertices(vs); mesh.SetColors(cs); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 8f);
        }
    }
}
