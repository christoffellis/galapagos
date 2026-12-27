using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>The craft table (TRIBAL.md section 12): a close top-down view of the nest's floor, built far from the world on
    /// its own layer and seen by its own camera. Each material the tribe knows sits on a point round the edge (the points
    /// make a regular polygon); the middle is empty, for working. A torch and a water bowl sit at the front.
    ///
    /// Drag from a point to take a piece of that material (there are no amounts). Drag a piece across another to work it
    /// (<see cref="EvoCraft.Work"/>: a stone or a flake is the tool). Drop a part on a handle's point to snap it there
    /// (<see cref="EvoCraft.CanSnap"/>): a head on a twig, twine or rope over a loose head to bind it, a cord on a twig's end
    /// as a line or a string, a pebble in a rope's loop. Space (or a double click) on a put-together thing tries it out
    /// (<see cref="EvoCraft.Try"/>): it works and the tribe has the tool, or it fails with a reason and comes apart. Hold a
    /// twig in the bowl to wet it, in the flame to dry it. A right click, or dropping a piece on the rim or off the floor,
    /// puts it away. Esc leaves. Models: EvoCraft.glb (object-gen models/evo/craft.py); the flame is Evolution/Flame, the
    /// water Evolution/CraftWater (Resources).</summary>
    public sealed class EvoCraftTable
    {
        /// <summary>The layer only the table's camera sees.</summary>
        public const int Layer = 30;
        static readonly Vector3 Origin = new Vector3(0f, 6000f, 0f);
        /// <summary>The room: a round hut whose middle is at (0, PenFront); the pen is the half of its floor in front of the
        /// middle (radius PenR, corners rounded by PenC), the camera over the middle looking out at it (craft.py HUT_R, HUT_CY,
        /// PEN_C). Materials wait round the arc; the torch, the bin and the bowl along the straight front edge.</summary>
        const float PenR = 2.0f, PenFront = -0.85f, PenC = 0.34f, RimIn = 0.27f;
        static readonly Vector3 HutC = new Vector3(0f, 0f, PenFront);
        const float SlotR = 0.15f, TorchTip = 0.62f;
        static readonly Vector3 TorchAt = new Vector3(-1.2f, 0f, -0.58f), BowlAt = new Vector3(1.2f, 0f, -0.58f), BinAt = new Vector3(0f, 0f, -0.6f);
        const float BinR = 0.15f;
        const float WetSecs = 0.8f, DrySecs = 1.2f, BowlR = 0.17f, FlameR = 0.14f, WaterR = 0.163f, WaterY = 0.067f;
        const float SnapR = 0.09f, TryDur = 0.75f;
        /// <summary>Show a ring where a part would snap (off: finding where things go is part of finding them out).</summary>
        const bool ShowSnaps = false;

        readonly EvoParts parts;
        readonly Material mat, flameMat, waterMat;
        GameObject root;
        Camera cam;
        Light flameLight;
        Transform bin; float binBump;
        EvoCraftFx fx;
        Light dayLight, foundLight; float foundLightT = -1f; Vector3 foundAt;
        Transform marker;
        readonly Dictionary<long, Mesh> meshes = new Dictionary<long, Mesh>();
        EvoCraft craft;
        int rimVersion = -1;

        sealed class Piece
        {
            public EvoCraft.Mat m;
            public int stage;                       // a log: 0 bark on, 1 bare, 2 a plank taken
            public EvoCraft.Wet wet;
            public GameObject go;
            public Vector3 p;                       // on the table (local, y up)
            public float yaw;                       // degrees
            public int work;                        // passes so far toward the next change
            public float soak, dry;                 // seconds in the bowl / the flame
            public float bump, shake;               // a jolt when worked, a refusal (1 .. 0)
            public bool over;                       // the dragged tool is over it now
            public float overPath;                  // how far the tool has moved over it this pass
            public float born;                      // when it appeared (pops in)
            // put together: a part on a handle
            public Piece parent;                    // the handle this sits on (null: free)
            public EvoCraft.Point at;               // where on it
            public Piece head;                      // a handle's head (null none)
            public EvoCraft.Mat bind = EvoCraft.Mat.Count, line = EvoCraft.Mat.Count;   // what binds the head; a line or string
            public GameObject bindGo, lineGo;
            public EvoCraft.Tool tool = EvoCraft.Tool.Count;   // it was tried and works as this
            public float tryT = -1f;                // being tried (seconds in)
            // flying off (a failed try): from, to, seconds in, how long
            public Vector3 flyFrom, flyTo; public float flyT = -1f, flyDur, flySpin;
            public bool Rigged => head != null || line != EvoCraft.Mat.Count || ties.Count > 0;
            // ties: a cord's two ends can each be tied anywhere along a twig or plank, and it stays a loose chain between
            public Piece tieA, tieB;                // a cord: what its first / last point is tied to (null: loose)
            public float tieAx, tieBx;              // where along that handle (its own x)
            public readonly List<Piece> ties = new List<Piece>();   // a handle: the cords tied to it
            // a handle bends while a tied cord pulls on it: a circle's arc of curvature k (1/m), its tips toward local +z when k > 0
            public float k, kV;
            public bool pulled;                     // a cord is pulling it this frame
            public int bendSaid;                    // what it last said about bending (0 nothing, 1 bends, 2 won't)
            public Mesh bentMesh, bentFrom; public Vector3[] bentV0, bentN0; public float bentK;
            // a cord (twine, rope): a chain of points lying on the table that drags along behind where it's held
            public Vector3[] chain, chainPrev;      // table space, flat
            public Vector3 chainAt, pull;           // p when last moved with the chain; where the held point is pulled to
            public int grab = -1;                   // the held point
            public float held;                      // how far lifted (0 .. 1, eases)
            public float raise;                     // a twig lifted up into the torch's flame (0 .. 1, eases)
            public Mesh cordMesh;
            // momentum (a solid piece): where it's held, on it (from there to its middle, its own frame); its speed and
            // turning when let go (it slides on and slows on the earth)
            public Vector3 grabLocal, prevP, v; public float prevYaw, spin;
        }
        readonly List<Piece> pieces = new List<Piece>();
        readonly List<(EvoCraft.Mat m, Vector3 at, GameObject go)> slots = new List<(EvoCraft.Mat, Vector3, GameObject)>();
        Piece drag; Vector3 dragOff, lastDragAt;
        Piece hover; int hoverSlot = -1;
        bool hoverTorch, hoverBowl, hoverBin;
        // the snap the dragged piece would make if let go now
        Piece snapTo; EvoCraft.Point snapAt; EvoCraft.Snap snapKind; bool snapFirst; float snapX;
        float lastClickAt = -10f; Piece lastClicked;

        public bool Open { get; private set; }
        /// <summary>A line to show (what just happened) and when it was said.</summary>
        public string say; public float sayAt = -100f;
        /// <summary>Things found in this visit (shown on leaving).</summary>
        public int foundNow;
        /// <summary>The table wants to close (Esc, or the button).</summary>
        public bool wantsClose;
        /// <summary>What Esc and the corner button do, as they're labelled ("Leave" in the game; "Quit" standalone).</summary>
        public string leaveLabel = "Leave";
        Vector2 mouseScreen;

        /// <summary>Standalone (no world around it): the craft models only, the shaders found by name, its own light.</summary>
        public EvoCraftTable() : this(EvoParts.Load("EvoCraft"), Shader.Find("Evolution/VertexLit"), Shader.Find("Evolution/Flame")) { }

        public EvoCraftTable(EvoParts parts, Shader vertexLit, Shader flame)
        {
            this.parts = parts;
            mat = EvoMaterials.Plants(vertexLit);        // a fresh one: no snow, no climate keywords
            mat.name = "Evo Craft Table";
            mat.SetColor("_MossCol", new Color(0.31f, 0.32f, 0.21f, 1f));   // (dull, old moss in the hut, not the world's fresh green)
            if (flame != null) flameMat = new Material(flame) { name = "Evo Craft Flame" };
            var ws = Resources.Load<Shader>("EvoCraftWater");
            if (ws != null) waterMat = new Material(ws) { name = "Evo Craft Water" };
        }

        /// <summary>Destroy now in batch tests (no frame ends there), at the frame's end in play.</summary>
        static void Kill(Object o) { if (o == null) return; if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); }

        // ------------------------------------------------------------ meshes
        Mesh MeshOf(string name, Color tint)
        {
            long key = ((long)name.GetHashCode() << 24) ^ ((long)Mathf.RoundToInt(tint.r * 255f) << 16) ^ ((long)Mathf.RoundToInt(tint.g * 255f) << 8)
                     ^ Mathf.RoundToInt(tint.b * 255f) ^ ((long)Mathf.RoundToInt(tint.a * 255f) << 40);
            if (meshes.TryGetValue(key, out var m)) return m;
            var p = parts?.Get(name);
            if (p == null) { meshes[key] = null; return null; }
            var mb = new EvoWorld.MeshBuilder { contact = 0.45f, topLift = 0.12f };
            mb.AddPart(p, Matrix4x4.identity, tint, new System.Random(name.Length * 31), 0f);
            m = mb.ToMesh(name + " (craft)");
            meshes[key] = m;
            return m;
        }

        static readonly Color WetTint = new Color(0.32f, 0.27f, 0.19f, 1f), DryTint = new Color(0.55f, 0.42f, 0.3f, 1f);
        static readonly Color TwineCol = new Color(0.72f, 0.58f, 0.4f, 0f), RopeCol = new Color(0.56f, 0.47f, 0.3f, 0f),
                              TwineCol2 = new Color(0.65f, 0.51f, 0.34f, 0f), RopeCol2 = new Color(0.62f, 0.52f, 0.35f, 0f),
                              StringCol = new Color(0.85f, 0.79f, 0.63f, 0f), HookCol = new Color(0.86f, 0.81f, 0.68f, 0f),
                              FloatCol = new Color(0.72f, 0.55f, 0.36f, 0f), PouchCol = new Color(0.58f, 0.42f, 0.28f, 0f);

        Mesh PieceMesh(Piece q)
        {
            switch (q.m)
            {
                case EvoCraft.Mat.Stone: return MeshOf("Craft_Stone", EvoParts.Own);
                case EvoCraft.Mat.Pebble: return MeshOf("Craft_Pebble", EvoParts.Own);
                case EvoCraft.Mat.Twig:
                    // (straight even when wet: it bends only under a pull, see StepTies)
                    return MeshOf("Craft_Twig", q.wet == EvoCraft.Wet.Wet ? WetTint : q.wet == EvoCraft.Wet.Dry ? DryTint : EvoParts.Own);
                case EvoCraft.Mat.Trunk: return MeshOf(q.stage == 0 ? "Craft_Trunk" : q.stage == 1 ? "Craft_TrunkBare" : "Craft_TrunkFlat", EvoParts.Own);
                case EvoCraft.Mat.Flake: return MeshOf("Craft_Flake", EvoParts.Own);
                case EvoCraft.Mat.Bark: return MeshOf("Craft_Bark", EvoParts.Own);
                case EvoCraft.Mat.Twine: return MeshOf("Craft_Twine", EvoParts.Own);
                case EvoCraft.Mat.Plank: return MeshOf("Craft_Plank", EvoParts.Own);
                case EvoCraft.Mat.Rope: return MeshOf("Craft_Rope", EvoParts.Own);
                case EvoCraft.Mat.Dugout: return MeshOf("Craft_Dugout", EvoParts.Own);
            }
            return null;
        }

        /// <summary>A cord along a polyline (vertex coloured; alpha 0: no glow): lashings, lines and strings.</summary>
        static Mesh Cord(IList<Vector3> pts, float r, Color col, string name, bool closed = false, Mesh into = null)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            const int sides = 6;
            int rings = pts.Count;
            for (int i = 0; i < rings; i++)
            {
                Vector3 a = pts[closed ? (i - 1 + rings) % rings : Mathf.Max(0, i - 1)], b = pts[closed ? (i + 1) % rings : Mathf.Min(rings - 1, i + 1)];
                var tan = (b - a).normalized;
                var u = Vector3.Cross(tan, Mathf.Abs(tan.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                var w = Vector3.Cross(tan, u);
                for (int s = 0; s < sides; s++)
                {
                    float ang = s / (float)sides * Mathf.PI * 2f;
                    var d = u * Mathf.Cos(ang) + w * Mathf.Sin(ang);
                    v.Add(pts[i] + d * r); n.Add(d); c.Add(col * (0.85f + 0.15f * Mathf.Cos(ang + i)));
                }
            }
            int segs = closed ? rings : rings - 1;
            for (int i = 0; i < segs; i++)
                for (int s = 0; s < sides; s++)
                {
                    int i1 = (i + 1) % rings;
                    int a0 = i * sides + s, a1 = i * sides + (s + 1) % sides, b0 = i1 * sides + s, b1 = i1 * sides + (s + 1) % sides;
                    t.Add(a0); t.Add(b0); t.Add(a1); t.Add(a1); t.Add(b0); t.Add(b1);
                }
            if (!closed && rings > 1)
            {   // rounded-off ends (wound the same way as the sides)
                for (int e = 0; e < 2; e++)
                {
                    int ring = e == 0 ? 0 : rings - 1;
                    var tan = (e == 0 ? pts[0] - pts[1] : pts[rings - 1] - pts[rings - 2]).normalized;
                    int ci = v.Count;
                    v.Add(pts[ring] + tan * r * 0.7f); n.Add(tan); c.Add(col);
                    for (int s = 0; s < sides; s++)
                    {
                        int a = ring * sides + s, b = ring * sides + (s + 1) % sides;
                        if (e == 0) { t.Add(ci); t.Add(a); t.Add(b); } else { t.Add(ci); t.Add(b); t.Add(a); }
                    }
                }
            }
            var m = into ?? new Mesh { name = name };
            m.Clear();
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A tube along pts into the lists (radius per point, or r), its ends rounded off; frames carried along
        /// the curve without flipping.</summary>
        static void TubeInto(List<Vector3> v, List<Vector3> n, List<Color> c, List<int> t, IList<Vector3> pts, float r, IList<float> radii,
                             Color col, int sides = 6, bool caps = true)
        {
            int rings = pts.Count; if (rings < 2) return;
            int b0 = v.Count;
            Vector3 prevU = Vector3.zero;
            for (int i = 0; i < rings; i++)
            {
                var tan = (pts[Mathf.Min(rings - 1, i + 1)] - pts[Mathf.Max(0, i - 1)]).normalized;
                Vector3 u;
                if (i == 0) u = Vector3.Cross(tan, Mathf.Abs(tan.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                else { u = prevU - tan * Vector3.Dot(prevU, tan); if (u.sqrMagnitude < 1e-8f) u = Vector3.Cross(tan, Vector3.up); u.Normalize(); }
                prevU = u;
                var w = Vector3.Cross(tan, u);
                float rr = radii != null ? radii[i] : r;
                for (int s2 = 0; s2 < sides; s2++)
                {
                    float ang = s2 / (float)sides * Mathf.PI * 2f;
                    var d = u * Mathf.Cos(ang) + w * Mathf.Sin(ang);
                    v.Add(pts[i] + d * rr); n.Add(d); c.Add(col * (0.88f + 0.12f * Mathf.Cos(ang + i * 0.7f)));
                }
            }
            for (int i = 0; i + 1 < rings; i++)
                for (int s2 = 0; s2 < sides; s2++)
                {
                    int a0 = b0 + i * sides + s2, a1 = b0 + i * sides + (s2 + 1) % sides, c0 = a0 + sides, c1 = a1 + sides;
                    t.Add(a0); t.Add(c0); t.Add(a1); t.Add(a1); t.Add(c0); t.Add(c1);
                }
            if (!caps) return;
            for (int e = 0; e < 2; e++)
            {
                int ring = e == 0 ? 0 : rings - 1;
                var tan = (e == 0 ? pts[0] - pts[1] : pts[rings - 1] - pts[rings - 2]).normalized;
                float rr = radii != null ? radii[ring] : r;
                int ci = v.Count;
                v.Add(pts[ring] + tan * rr * 0.7f); n.Add(tan); c.Add(col);
                for (int s2 = 0; s2 < sides; s2++)
                {
                    int a = b0 + ring * sides + s2, b = b0 + ring * sides + (s2 + 1) % sides;
                    if (e == 0) { t.Add(ci); t.Add(a); t.Add(b); } else { t.Add(ci); t.Add(b); t.Add(a); }
                }
            }
        }

        static Mesh MeshOfLists(List<Vector3> v, List<Vector3> n, List<Color> c, List<int> t, string name, Mesh into = null)
        {
            var m = into ?? new Mesh { name = name };
            m.Clear();
            if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A smooth curve through pts (Catmull-Rom), `per` points per span.</summary>
        static List<Vector3> Smooth(IList<Vector3> pts, int per)
        {
            var o = new List<Vector3>();
            int n = pts.Count;
            for (int i = 0; i + 1 < n; i++)
            {
                Vector3 p0 = pts[Mathf.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(n - 1, i + 2)];
                for (int k = 0; k < per; k++)
                {
                    float t = k / (float)per, t2 = t * t, t3 = t2 * t;
                    o.Add(0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }
            o.Add(pts[n - 1]);
            return o;
        }

        /// <summary>A cord of twisted strands along a curve (rope: three, twine: two), into the lists.</summary>
        static void StrandsInto(List<Vector3> v, List<Vector3> n, List<Color> c, List<int> t, IList<Vector3> path, float r, int strands, float twist,
                                Color colA, Color colB)
        {
            int m = path.Count; if (m < 2) return;
            float sr = r * (strands == 2 ? 0.62f : 0.55f), off = (r - sr) * 0.95f;
            var arc = new float[m]; for (int i = 1; i < m; i++) arc[i] = arc[i - 1] + (path[i] - path[i - 1]).magnitude;
            var us = new Vector3[m]; var ws = new Vector3[m];
            Vector3 prevU = Vector3.zero;
            for (int i = 0; i < m; i++)
            {
                var tan = (path[Mathf.Min(m - 1, i + 1)] - path[Mathf.Max(0, i - 1)]).normalized;
                Vector3 u = i == 0 ? Vector3.Cross(tan, Mathf.Abs(tan.y) < 0.9f ? Vector3.up : Vector3.right).normalized : (prevU - tan * Vector3.Dot(prevU, tan)).normalized;
                prevU = u; us[i] = u; ws[i] = Vector3.Cross(tan, u);
            }
            var sp = new List<Vector3>(m);
            for (int k = 0; k < strands; k++)
            {
                sp.Clear();
                for (int i = 0; i < m; i++)
                {
                    float ph = arc[i] * twist * Mathf.PI * 2f + k * Mathf.PI * 2f / strands;
                    sp.Add(path[i] + (us[i] * Mathf.Cos(ph) + ws[i] * Mathf.Sin(ph)) * off);
                }
                TubeInto(v, n, c, t, sp, sr, null, k % 2 == 0 ? colA : colB, 5);
            }
        }

        static Mesh Ring(float R, float r, Color col, string name, int seg = 14)
        {
            var pts = new List<Vector3>();
            for (int i = 0; i < seg; i++) { float a = i / (float)seg * Mathf.PI * 2f; pts.Add(new Vector3(0f, Mathf.Cos(a) * R, Mathf.Sin(a) * R)); }
            return Cord(pts, r, col, name, true);
        }

        /// <summary>How a piece is hit: a segment along its length (half length along local X) and how thick round it.</summary>
        static void Shape(EvoCraft.Mat m, out float half, out float thick)
        {
            switch (m)
            {
                case EvoCraft.Mat.Twig: half = 0.19f; thick = 0.05f; return;
                case EvoCraft.Mat.Trunk: case EvoCraft.Mat.Dugout: half = 0.22f; thick = 0.11f; return;
                case EvoCraft.Mat.Plank: half = 0.22f; thick = 0.07f; return;
                case EvoCraft.Mat.Bark: half = 0.13f; thick = 0.05f; return;
                case EvoCraft.Mat.Pebble: half = 0f; thick = 0.075f; return;
                case EvoCraft.Mat.Flake: half = 0f; thick = 0.07f; return;
                case EvoCraft.Mat.Twine: case EvoCraft.Mat.Rope: half = 0f; thick = 0.1f; return;
                default: half = 0f; thick = 0.1f; return;
            }
        }

        static float DistTo(Piece q, Vector3 p)
        {
            if (q.chain != null)
            {   // a cord: how far from its line
                float best = 1e9f;
                for (int i = 0; i + 1 < q.chain.Length; i++)
                {
                    Vector3 a = q.chain[i], b = q.chain[i + 1], ab = b - a; ab.y = 0f;
                    var ap = p - a; ap.y = 0f;
                    float u = Mathf.Clamp01(Vector3.Dot(ap, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
                    best = Mathf.Min(best, (ap - ab * u).magnitude);
                }
                return best - CordR(q.m) - 0.03f;
            }
            Shape(q.m, out float half, out float thick);
            var ax = Quaternion.Euler(0f, q.yaw, 0f) * Vector3.right;
            var d = p - q.p; d.y = 0f;
            float t = Mathf.Clamp(Vector3.Dot(d, ax), -half, half);
            return (d - ax * t).magnitude - thick;
        }

        // ------------------------------------------------------------ where parts sit on a handle (its own frame, along +X)
        static readonly EvoCraft.Point[] TwigPoints = { EvoCraft.Point.Tip, EvoCraft.Point.Side, EvoCraft.Point.Butt };
        static readonly EvoCraft.Point[] PlankPoints = { EvoCraft.Point.Tip, EvoCraft.Point.Butt };
        static readonly EvoCraft.Point[] RopePoints = { EvoCraft.Point.Cradle };
        static EvoCraft.Point[] PointsOf(EvoCraft.Mat m) => m == EvoCraft.Mat.Twig ? TwigPoints : m == EvoCraft.Mat.Plank ? PlankPoints : m == EvoCraft.Mat.Rope ? RopePoints : null;

        static Vector3 PointLocal(EvoCraft.Mat handle, EvoCraft.Point at)
        {
            if (handle == EvoCraft.Mat.Rope) return new Vector3(0f, 0.02f, 0f);
            float e = handle == EvoCraft.Mat.Plank ? 0.22f : 0.2f;
            return at == EvoCraft.Point.Tip ? new Vector3(e, 0.02f, 0f) : at == EvoCraft.Point.Butt ? new Vector3(-e, 0.02f, 0f) : new Vector3(0.11f, 0.02f, 0.05f);
        }

        /// <summary>Where a head sits on its handle (handle frame) and which way it faces.</summary>
        static void HeadPose(Piece head, out Vector3 pos, out float yaw)
        {
            var h = head.parent;
            if (h.m == EvoCraft.Mat.Rope) { pos = new Vector3(0f, 0.022f, 0f); yaw = 30f; return; }
            bool stone = head.m == EvoCraft.Mat.Stone;
            switch (head.at)
            {
                case EvoCraft.Point.Side: pos = new Vector3(0.11f, 0.024f, 0.055f); yaw = -90f; return;
                // (a flake's point is the model's -X once imported: turned so it points out along the handle)
                case EvoCraft.Point.Butt: pos = new Vector3(stone ? -0.225f : -0.235f, stone ? 0f : 0.02f, 0f); yaw = stone ? 180f : 0f; return;
                default: pos = new Vector3(stone ? 0.225f : 0.235f, stone ? 0f : 0.02f, 0f); yaw = stone ? 0f : 180f; return;
            }
        }

        // ------------------------------------------------------------ building the scene
        static MaterialPropertyBlock grown;
        GameObject Obj(string name, Mesh mesh, Transform parent, Material m = null)
        {
            var go = new GameObject(name);
            go.layer = Layer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m ?? mat;
            if (m == null)
            {
                if (grown == null) { grown = new MaterialPropertyBlock(); grown.SetFloat("_EvoGrow", 1f); }
                r.SetPropertyBlock(grown);               // (the plants material reads how grown each instance is: fully)
            }
            r.shadowCastingMode = m == null ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = true;
            return go;
        }

        static Mesh BoxMesh()
        {   // the box the flame is marched through (Evolution/Flame): x,z -0.5..0.5, y 0..1, faces outward (as EvoFire)
            var vs = new List<Vector3>(); var tri = new List<int>();
            for (int c = 0; c < 8; c++) vs.Add(new Vector3((c & 1) == 0 ? -0.5f : 0.5f, (c & 2) == 0 ? 0f : 1f, (c & 4) == 0 ? -0.5f : 0.5f));
            int[] quads = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 4, 6, 2, 1, 3, 7, 5, 0, 1, 5, 4, 2, 6, 7, 3 };
            for (int f = 0; f < 24; f += 4) tri.AddRange(new[] { quads[f], quads[f + 1], quads[f + 2], quads[f], quads[f + 2], quads[f + 3] });
            var m = new Mesh { name = "Craft flame box" };
            m.SetVertices(vs); m.SetTriangles(tri, 0);
            m.bounds = new Bounds(new Vector3(0, 0.5f, 0), Vector3.one * 2f);
            return m;
        }

        static Mesh DiscMesh()
        {
            var v = new List<Vector3> { Vector3.zero }; var t = new List<int>();
            const int seg = 48, rings = 4;
            for (int r = 1; r <= rings; r++)
                for (int s = 0; s < seg; s++) { float a = s / (float)seg * Mathf.PI * 2f; v.Add(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r / (float)rings)); }
            for (int s = 0; s < seg; s++) { t.Add(0); t.Add(1 + (s + 1) % seg); t.Add(1 + s); }
            for (int r = 1; r < rings; r++)
                for (int s = 0; s < seg; s++)
                {
                    int a0 = 1 + (r - 1) * seg + s, a1 = 1 + (r - 1) * seg + (s + 1) % seg, b0 = a0 + seg, b1 = a1 + seg;
                    t.Add(a0); t.Add(a1); t.Add(b0); t.Add(a1); t.Add(b1); t.Add(b0);
                }
            var m = new Mesh { name = "Craft water" };
            m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        void Build()
        {
            root = new GameObject("Evo Craft Table");
            root.transform.position = Origin;
            root.layer = Layer;
            Obj("floor", MeshOf("Craft_Floor", EvoParts.Own), root.transform);
            Obj("wall", MeshOf("Craft_Wall", EvoParts.Own), root.transform);      // the hut round the back and sides; the front is the doorway
            var torch = Obj("torch", MeshOf("Craft_Torch", EvoParts.Own), root.transform);
            torch.transform.localPosition = TorchAt;
            var bowl = Obj("bowl", MeshOf("Craft_Bowl", EvoParts.Own), root.transform);
            bowl.transform.localPosition = BowlAt;
            bin = Obj("bin", MeshOf("Craft_Bin", EvoParts.Own), root.transform).transform;   // drop things here to put them away
            bin.localPosition = BinAt + Vector3.up * 0.026f;   // (over the floor's straw)
            if (waterMat != null)
            {   // the water's own surface over the model's flat disc
                var w = Obj("water", DiscMesh(), root.transform, waterMat);
                w.transform.localPosition = BowlAt + Vector3.up * WaterY;
                w.transform.localScale = new Vector3(WaterR, 1f, WaterR);
            }
            // the torch's flame: the game's own volume flame (Evolution/Flame), a box on the torch's head
            if (flameMat != null)
            {
                var f = Obj("flame", BoxMesh(), root.transform, flameMat);
                const float hs = 0.36f;
                f.transform.localPosition = TorchAt + Vector3.up * (TorchTip - 0.05f * hs - 0.03f);
                f.transform.localScale = new Vector3(hs * 1.1f, hs * 1.55f, hs * 1.1f);
                var mp = new MaterialPropertyBlock(); mp.SetFloat("_Seed", 3.7f); mp.SetVector("_Tint", new Vector4(1, 1, 1, 0));
                f.GetComponent<MeshRenderer>().SetPropertyBlock(mp);
            }
            if (sun == null)
            {   // standalone: no world sun to borrow, so its own, lighting only the table's layer
                var sgo = new GameObject("sun") { layer = Layer };
                sgo.transform.SetParent(root.transform, false);
                sun = sgo.AddComponent<Light>();
                sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; sun.cullingMask = 1 << Layer;
            }
            var lgo = new GameObject("flame light") { layer = Layer };
            lgo.transform.SetParent(root.transform, false);
            lgo.transform.localPosition = TorchAt + Vector3.up * (TorchTip + 0.12f);
            flameLight = lgo.AddComponent<Light>();
            flameLight.type = LightType.Point; flameLight.range = 5f; flameLight.intensity = 3.8f;
            flameLight.color = new Color(1f, 0.6f, 0.28f); flameLight.shadows = LightShadows.None;
            flameLight.cullingMask = 1 << Layer;
            // daylight from the smoke hole: a soft pool over the middle of the pen
            var dgo = new GameObject("smoke hole light") { layer = Layer };
            dgo.transform.SetParent(root.transform, false);
            dgo.transform.localPosition = new Vector3(0.1f, 2.4f, 0.15f);
            dgo.transform.localRotation = Quaternion.Euler(88f, 0f, 0f);
            dayLight = dgo.AddComponent<Light>();
            dayLight.type = LightType.Spot; dayLight.spotAngle = 64f; dayLight.innerSpotAngle = 10f; dayLight.range = 5f;
            dayLight.intensity = 3.6f; dayLight.color = new Color(1f, 0.93f, 0.8f); dayLight.shadows = LightShadows.None;
            dayLight.cullingMask = 1 << Layer;
            // the warm flash on a tool just found
            var fgo = new GameObject("found light") { layer = Layer };
            fgo.transform.SetParent(root.transform, false);
            foundLight = fgo.AddComponent<Light>();
            foundLight.type = LightType.Point; foundLight.range = 1.7f; foundLight.intensity = 0f; foundLight.color = new Color(1f, 0.66f, 0.22f);
            foundLight.shadows = LightShadows.None; foundLight.cullingMask = 1 << Layer;
            fx = new EvoCraftFx(root.transform, Layer, p => FloorH(p));
            // the snap marker: a glowing ring where the dragged part would go
            var mk = Obj("snap", Ring(0.035f, 0.005f, new Color(1f, 0.9f, 0.55f, 1f), "Craft snap"), root.transform);
            mk.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            marker = mk.transform; mk.SetActive(false);

            var cgo = new GameObject("Evo Craft Camera");
            cgo.transform.SetParent(root.transform, false);
            cam = cgo.AddComponent<Camera>();
            cam.cullingMask = 1 << Layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.035f, 0.027f, 0.02f);
            cam.fieldOfView = 44f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 30f;
            cam.depth = 50f; cam.allowHDR = true;
            cam.enabled = false;
            var urp = cgo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;
            urp.renderShadows = true;
            // its own post: the world's bloom and grade, without the world's depth of field (focused far off)
            urp.volumeLayerMask = 1 << Layer;
            var vgo = new GameObject("Evo Craft Post") { layer = Layer };
            vgo.transform.SetParent(root.transform, false);
            var vol = vgo.AddComponent<Volume>();
            vol.isGlobal = true; vol.priority = 60;
            var prof = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = prof.Add<UnityEngine.Rendering.Universal.Bloom>(true);
            bloom.intensity.Override(0.7f); bloom.threshold.Override(0.85f); bloom.scatter.Override(0.72f);
            prof.Add<UnityEngine.Rendering.Universal.Tonemapping>(true).mode.Override(UnityEngine.Rendering.Universal.TonemappingMode.Neutral);
            var ca = prof.Add<UnityEngine.Rendering.Universal.ColorAdjustments>(true);
            ca.contrast.Override(12f); ca.saturation.Override(6f);
            var vg = prof.Add<UnityEngine.Rendering.Universal.Vignette>(true);
            vg.intensity.Override(0.42f); vg.smoothness.Override(0.6f);
            vol.sharedProfile = prof;
            Aim(1f);
            RenderPipelineManager.beginCameraRendering += BeginCam;
            RenderPipelineManager.endCameraRendering += EndCam;
        }

        /// <summary>The camera in the middle of the room, over where you sit, looking out over the half disc of floor; fits it
        /// to the screen (wider screens: by height), tipped down as far as it takes to stand over the room's middle.</summary>
        float aimedAspect = -1f;
        void Aim(float aspect)
        {
            if (Mathf.Abs(aspect - aimedAspect) < 1e-4f) return;
            aimedAspect = aspect;
            float bestErr = 1e9f; Vector3 bestPos = Vector3.zero; Quaternion bestRot = Quaternion.identity;
            for (float pitch = 56f; pitch <= 86f; pitch += 1f)
            {
                Fit(pitch, aspect, out var pos, out var rot);
                float err = Mathf.Abs(pos.z - PenFront);
                if (err < bestErr) { bestErr = err; bestPos = pos; bestRot = rot; }
            }
            cam.transform.localPosition = bestPos;
            cam.transform.localRotation = bestRot;
        }

        void Fit(float pitch, float aspect, out Vector3 camPos, out Quaternion camRot)
        {
            const float fitX = 0.94f, fitY = 0.86f;   // (a margin, so the hut's wall shows round the pen)
            var dir = Quaternion.Euler(pitch, 0f, 0f) * Vector3.forward;
            var rot = Quaternion.LookRotation(dir, Vector3.forward);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up;
            float ty = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), tx = ty * aspect;
            // the pen's wall top all round
            var edge = new List<Vector3>();
            for (int i = 0; i < 32; i++)
            {
                float a = i / 32f * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float lo = 0f, hi = 4f;
                for (int k = 0; k < 24; k++) { float m = (lo + hi) * 0.5f; if (PenOut(d * m, 0.14f) < 0f) lo = m; else hi = m; }
                edge.Add(d * lo + Vector3.up * 0.28f);
            }
            // the nearest the camera can be with the pen inside the screen's margins, and where to look so it sits in the middle
            float zc = 0f, dist = 4f;
            for (int pass = 0; pass < 6; pass++)
            {
                float lo = 0.5f, hi = 20f, ymin = 0f, ymax = 0f;
                for (int k = 0; k < 30; k++)
                {
                    float m = (lo + hi) * 0.5f;
                    var pos = new Vector3(0f, 0f, zc) - dir * m;
                    bool fits = true; ymin = 9f; ymax = -9f;
                    foreach (var e in edge)
                    {
                        var v = e - pos; float z = Vector3.Dot(v, dir);
                        float x = Vector3.Dot(v, right) / (z * tx), y = Vector3.Dot(v, up) / (z * ty);
                        ymin = Mathf.Min(ymin, y); ymax = Mathf.Max(ymax, y);
                        if (z <= 0f || Mathf.Abs(x) > fitX || Mathf.Abs(y) > fitY) fits = false;
                    }
                    if (fits) hi = m; else lo = m;
                }
                dist = hi;
                zc += (ymax + ymin) * 0.5f * dist * ty * 0.8f;   // (centre it up and down)
            }
            camPos = new Vector3(0f, 0f, zc) - dir * dist;
            camRot = rot;
        }

        /// <summary>How far outside the pen's outline (grown by ex) p is; negative inside.</summary>
        static float PenOut(Vector3 p, float ex = 0f)
        {   // the half disc (a circle cut by the front edge), its two corners rounded
            float a = new Vector2(p.x, p.z - PenFront).magnitude - (PenR + ex) + PenC, b = (PenFront - ex) - p.z + PenC;
            return new Vector2(Mathf.Max(a, 0f), Mathf.Max(b, 0f)).magnitude + Mathf.Min(Mathf.Max(a, b), 0f) - PenC;
        }

        /// <summary>The way out of the pen's outline at p (grown by ex).</summary>
        static Vector3 PenNormal(Vector3 p, float ex)
        {
            const float e = 1e-3f;
            var g = new Vector3(PenOut(p + Vector3.right * e, ex) - PenOut(p - Vector3.right * e, ex), 0f, PenOut(p + Vector3.forward * e, ex) - PenOut(p - Vector3.forward * e, ex));
            return g.sqrMagnitude < 1e-12f ? Vector3.forward : g.normalized;
        }

        /// <summary>p, pulled back inside the pen's outline grown by ex if it's past it.</summary>
        static Vector3 IntoPen(Vector3 p, float ex)
        {
            for (int k = 0; k < 6; k++)
            {
                float o = PenOut(p, ex);
                if (o <= 0f) return p;
                p -= PenNormal(p, ex) * (o + 1e-4f);
            }
            return p;
        }

        // the table's own light: a warm sun from the back, a soft sky; the world's globals put back after
        Quaternion savedRot; float savedInt, savedMoon, savedCurve, savedBurn; Color savedCol, savedSky, savedGround; bool savedFog;
        static readonly int SkyId = Shader.PropertyToID("_EvoSkyAmbient"), GroundId = Shader.PropertyToID("_EvoGroundAmbient"),
                            CurveId = Shader.PropertyToID("_EvoCurve"), BurnId = Shader.PropertyToID("_EvoBurnOn"),
                            RipId = Shader.PropertyToID("_Rip"), RipNowId = Shader.PropertyToID("_RipNow"), GlintId = Shader.PropertyToID("_Glint");
        public Light sun, moon;                       // set by the director (EvoLighting's)

        void BeginCam(ScriptableRenderContext ctx, Camera c)
        {
            if (c != cam || sun == null) return;
            savedRot = sun.transform.rotation; savedInt = sun.intensity; savedCol = sun.color;
            savedMoon = moon != null ? moon.intensity : 0f;
            savedSky = Shader.GetGlobalColor(SkyId); savedGround = Shader.GetGlobalColor(GroundId);
            savedCurve = Shader.GetGlobalFloat(CurveId); savedBurn = Shader.GetGlobalFloat(BurnId); savedFog = RenderSettings.fog;
            sun.transform.rotation = Quaternion.Euler(58f, 35f, 0f);
            sun.intensity = 1.3f; sun.color = new Color(1f, 0.95f, 0.87f);   // (in the hut: daylight through the smoke hole, dimmed)
            if (moon != null) moon.intensity = 0f;
            Shader.SetGlobalColor(SkyId, new Color(0.29f, 0.29f, 0.29f));   // the hut's dim bounce light: warm grey, no sky tint
            Shader.SetGlobalColor(GroundId, EvoPalette.Light(4, 0.64f) * 0.5f);
            Shader.SetGlobalFloat(CurveId, 0f); Shader.SetGlobalFloat(BurnId, 0f);
            Shader.SetGlobalVectorArray(RipId, rip); Shader.SetGlobalFloat(RipNowId, Time.realtimeSinceStartup - ripEpoch);
            RenderSettings.fog = false;
        }

        void EndCam(ScriptableRenderContext ctx, Camera c)
        {
            if (c != cam || sun == null) return;
            sun.transform.rotation = savedRot; sun.intensity = savedInt; sun.color = savedCol;
            if (moon != null) moon.intensity = savedMoon;
            Shader.SetGlobalColor(SkyId, savedSky); Shader.SetGlobalColor(GroundId, savedGround);
            Shader.SetGlobalFloat(CurveId, savedCurve); Shader.SetGlobalFloat(BurnId, savedBurn);
            RenderSettings.fog = savedFog;
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCam;
            RenderPipelineManager.endCameraRendering -= EndCam;
            if (nearFade != null) Object.DestroyImmediate(nearFade);
            if (root != null) Kill(root);
            foreach (var m in meshes.Values) if (m != null) Kill(m);
            meshes.Clear();
            Kill(mat);
            if (flameMat != null) Kill(flameMat);
            if (waterMat != null) Kill(waterMat);
            fx?.Dispose();
        }

        // ------------------------------------------------------------ ripples on the water
        readonly Vector4[] rip = new Vector4[4];
        int ripNext; float ripEpoch = -1f, ripLastAt = -10f;
        /// <summary>A ring spreading from p (table space) with this strength.</summary>
        void Ripple(Vector3 p, float strength)
        {
            if (ripEpoch < 0f) ripEpoch = Time.realtimeSinceStartup;
            var d = (p - BowlAt) / WaterR;
            float now = Time.realtimeSinceStartup - ripEpoch;
            rip[ripNext] = new Vector4(Mathf.Clamp(d.x, -0.9f, 0.9f), Mathf.Clamp(d.z, -0.9f, 0.9f), now, strength);
            ripNext = (ripNext + 1) % rip.Length;
            ripLastAt = Time.realtimeSinceStartup;
        }

        // ------------------------------------------------------------ open / close
        public void Enter(EvoCraft craft)
        {
            this.craft = craft;
            if (root == null) Build();
            root.SetActive(true);
            cam.enabled = true;
            Open = true; wantsClose = false; foundNow = 0;
            aimedAspect = -1f;
            rimVersion = -1;
            say = craft.KnownCount == 0 ? "Nothing here yet: throw stones, pebbles, twigs and logs over the nest" : "Drag from the rim to take a piece; drag one across another to work it, or drop it on another to fit it";
            sayAt = Time.realtimeSinceStartup;
        }

        public void Exit()
        {
            Open = false; drag = null; hover = null; snapTo = null;
            foreach (var q in pieces) { Kill(q.go); if (q.cordMesh != null) Kill(q.cordMesh); }
            pieces.Clear();
            TestClearParts();
            if (cam != null) cam.enabled = false;
            if (root != null) root.SetActive(false);
        }

        void LayRim()
        {
            foreach (var s in slots) { Kill(s.go); }
            slots.Clear();
            var rim = craft.Rim();
            int n = rim.Count;
            // round the arc, left to right, evenly (one alone sits at the back's middle); the front corners stay clear
            float rr = PenR - RimIn, a0 = Mathf.Asin(0.45f / rr);
            for (int i = 0; i < n; i++)
            {
                float th = Mathf.PI - a0 - (i + 0.5f) / n * (Mathf.PI - 2f * a0);
                var at = HutC + new Vector3(Mathf.Cos(th), 0f, Mathf.Sin(th)) * rr;
                var tan = new Vector3(Mathf.Sin(th), 0f, -Mathf.Cos(th));
                float yawAlong = -Mathf.Atan2(tan.z, tan.x) * Mathf.Rad2Deg;
                var holder = new GameObject("slot " + EvoCraft.Names[(int)rim[i]]) { layer = Layer };
                holder.transform.SetParent(root.transform, false);
                holder.transform.localPosition = at;
                Obj("mat", MeshOf("Craft_Slot", EvoParts.Own), holder.transform);
                var show = Obj("piece", PieceMesh(new Piece { m = rim[i] }), holder.transform);
                show.transform.localPosition = Vector3.up * 0.006f;
                show.transform.localRotation = Quaternion.Euler(0f, yawAlong, 0f);   // long things lie along the rim
                show.transform.localScale = Vector3.one * (rim[i] == EvoCraft.Mat.Trunk ? 0.62f : 0.85f);
                slots.Add((rim[i], at, holder));
            }
            rimVersion = craft.version;
        }

        // ------------------------------------------------------------ the frame
        /// <summary>Input and animation, every frame while open.</summary>
        public void Frame(float dt)
        {
            if (!Open) return;
            if (rimVersion != craft.version) LayRim();
            Aim(Screen.height > 0 ? Screen.width / (float)Screen.height : 1f);
            float now = Time.realtimeSinceStartup;
            // the flame's light flickers; brighter while something dries in it
            bool drying = drag != null && drag.m == EvoCraft.Mat.Twig && drag.dry > 0f;
            float fl = 1f + 0.12f * Mathf.Sin(now * 17f) + 0.08f * Mathf.Sin(now * 29f + 1.3f) + 0.05f * Mathf.Sin(now * 7.3f);
            flameLight.intensity = (drying ? 4.6f : 3.7f) + 0.6f * fl;
            if (waterMat != null) waterMat.SetVector(GlintId, new Vector4(0f, 0f, 0f, 1f) + (Vector4)(root.transform.position + TorchAt + Vector3.up * (TorchTip + 0.1f)));

            var kb = Keyboard.current; var mouse = Mouse.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) { wantsClose = true; return; }
            if (mouse == null) return;
            mouseScreen = mouse.position.ReadValue();
            bool onTable = TableAt(mouseScreen, out var at);
            Hover(onTable, at);

            if (mouse.leftButton.wasPressedThisFrame && onTable && !OverButton())
            {
                if (hover != null)
                {
                    bool dbl = hover == lastClicked && now - lastClickAt < 0.35f;
                    lastClicked = hover; lastClickAt = now;
                    if (dbl && hover.Rigged) { StartTry(hover); }
                    else if (hover.tryT < 0f)
                    {
                        drag = hover; dragOff = drag.p - at; dragOff.y = 0f;
                        Grab(drag, at);
                        if (drag.chain != null)
                        {
                            drag.grab = NearestNode(drag, at);
                            int last = drag.chain.Length - 1;
                            if (drag.tieA != null && drag.grab <= 1) { Untie(drag, true); drag.grab = 0; }
                            else if (drag.tieB != null && drag.grab >= last - 1) { Untie(drag, false); drag.grab = last; }
                            dragOff = drag.chain[drag.grab] - at; dragOff.y = 0f; drag.pull = at + dragOff;
                        }
                    }
                }
                else if (hoverSlot >= 0)
                {
                    drag = Spawn(slots[hoverSlot].m, at, Random.Range(0f, 360f)); dragOff = Vector3.zero;
                    Grab(drag, at);
                    if (drag.chain != null)
                    {   // a cord comes off its mat by one end, the rest trailing along the wall
                        var outward = (at - HutC).normalized;
                        LayChain(drag, at, Vector3.Cross(Vector3.up, outward) * (at.x < 0f ? 1f : -1f), true);
                        drag.grab = 0; drag.pull = at;
                    }
                }
                if (drag != null) { lastDragAt = drag.p; foreach (var q in pieces) { q.over = false; q.overPath = 0f; } }
            }
            if (kb != null && kb.spaceKey.wasPressedThisFrame && drag == null && hover != null && hover.Rigged) StartTry(hover);
            snapTo = null;
            if (drag != null)
            {
                if (mouse.leftButton.isPressed)
                {
                    if (onTable)
                    {
                        var to = at + dragOff;
                        to.y = 0f;
                        to = IntoPen(to, 0.15f);
                        if (drag.chain != null) { drag.pull = to; if (!drag.Rigged) drag.p = to; }   // (a cord follows the point held)
                        else DragTo(drag, at, dt);
                    }
                    float scroll = mouse.scroll.ReadValue().y;
                    if (Mathf.Abs(scroll) > 0.01f && drag.chain == null) { drag.yaw += Mathf.Sign(scroll) * 15f; drag.prevYaw = drag.yaw; }
                    if (!drag.Rigged) Strokes(dt);
                    if (drag != null) { WetDry(drag, dt); WaterStir(drag); }
                    if (drag != null) { FindSnap(drag); if (InBin(drag.p)) snapTo = null; lastDragAt = drag.p; }
                }
                else
                {   // let go: on a handle's point it snaps on; back on the rim or off the floor puts it away
                    FindSnap(drag);
                    if (InBin(drag.p)) { Say($"{Cap(Describe(drag))}: put away"); fx?.Dust(BinAt + Vector3.up * 0.08f, 0.6f); Remove(drag); binBump = 1f; }
                    else if (snapTo != null) Attach(drag, snapTo, snapAt, snapKind);
                    else if (SlotUnder(drag.p) >= 0 || PenOut(drag.p) > -0.05f) Remove(drag);
                    else { fx?.Dust(drag.p, drag.m == EvoCraft.Mat.Trunk || drag.m == EvoCraft.Mat.Dugout ? 1f : 0.45f); LetGo(drag); }
                    if (drag != null) drag.grab = -1;
                    drag = null; snapTo = null;
                }
            }
            if (mouse.rightButton.wasPressedThisFrame && hover != null && drag == null) { fx?.Dust(hover.p, 0.4f); Remove(hover); }

            if (snapTo != null && ShowSnaps)
            {
                marker.gameObject.SetActive(true);
                var pl = snapKind == EvoCraft.Snap.Bind && snapTo.head != null ? PointLocal(snapTo.m, snapTo.head.at) : PointLocal(snapTo.m, snapAt);
                marker.localPosition = snapTo.p + Quaternion.Euler(0f, snapTo.yaw, 0f) * pl + Vector3.up * (FloorH(snapTo.p) + 0.03f);
                marker.localRotation = Quaternion.Euler(0f, now * 120f, 90f);
                marker.localScale = Vector3.one * (1f + 0.15f * Mathf.Sin(now * 9f));
            }
            else marker.gameObject.SetActive(false);

            // the bin: swells while something is held over it, jolts when something goes in
            binBump = Mathf.Max(0f, binBump - dt * 4f);
            bool overBin = drag != null && InBin(drag.p);
            bin.localScale = Vector3.one * (1f + (overBin ? 0.1f + 0.03f * Mathf.Sin(now * 10f) : 0f) + 0.15f * binBump);
            foreach (var q in pieces.ToArray()) { TryStep(q, dt); Slide(q, dt); }
            StepTies(dt);
            foreach (var q in pieces.ToArray()) { StepCord(q, dt); Pose(q, dt, now); }
            Ambient(dt);
        }

        /// <summary>The effects' clock: embers off the torch, dust hanging in the daylight, the flash on a find.</summary>
        void Ambient(float dt)
        {
            if (fx == null) return;
            if (Random.value < dt * 4f) fx.Ember(TorchAt + Vector3.up * (TorchTip + 0.06f) + new Vector3(Random.Range(-0.03f, 0.03f), 0f, Random.Range(-0.03f, 0.03f)));
            if (Random.value < dt * 2.5f) fx.Mote(new Vector3(Random.Range(-0.7f, 0.9f), Random.Range(0.15f, 0.9f), Random.Range(-0.4f, 0.8f)));
            if (foundLightT >= 0f)
            {
                foundLightT += dt;
                float k = foundLightT < 0.12f ? foundLightT / 0.12f : Mathf.Exp(-(foundLightT - 0.12f) * 2.2f);
                foundLight.intensity = 11f * k;
                foundLight.transform.localPosition = foundAt + Vector3.up * 0.18f;
                if (foundLightT > 2.5f) { foundLightT = -1f; foundLight.intensity = 0f; }
            }
            fx.Step(dt);
            fx.Draw(Quaternion.Inverse(root.transform.rotation) * cam.transform.right, Quaternion.Inverse(root.transform.rotation) * cam.transform.up);
        }

        bool TableAt(Vector2 screen, out Vector3 at)
        {
            at = Vector3.zero;
            if (cam == null) return false;
            var ray = cam.ScreenPointToRay(screen);
            var plane = new Plane(Vector3.up, Origin + Vector3.up * 0.04f);
            if (!plane.Raycast(ray, out float d)) return false;
            at = ray.GetPoint(d) - Origin;
            at.y = 0f;
            return true;
        }

        void Hover(bool onTable, Vector3 at)
        {
            hover = null; hoverSlot = -1; hoverTorch = hoverBowl = false;
            if (!onTable) return;
            float best = 0.04f;
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                var q = pieces[i];
                if (q == drag || q.flyT >= 0f) continue;
                float d = q.parent != null ? (WorldOf(q) - at).magnitude - 0.06f : DistTo(q, at);
                if (d < best) { best = d; hover = q.parent ?? q; }    // a part on a handle: the whole thing
            }
            if (hover == null) hoverSlot = SlotUnder(at);
            var flat = new Vector3(at.x, 0f, at.z);
            hoverTorch = (flat - TorchAt).magnitude < 0.12f;
            hoverBowl = (flat - BowlAt).magnitude < BowlR;
            hoverBin = InBin(flat);
        }

        static bool InBin(Vector3 p) => (new Vector3(p.x, 0f, p.z) - BinAt).magnitude < BinR;
        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1);

        /// <summary>A part's place on the table (for a part on a handle: where its pose puts it).</summary>
        Vector3 WorldOf(Piece q)
        {
            if (q.parent == null) return q.p;
            HeadPose(q, out var pos, out _);
            var w = q.parent.p + Quaternion.Euler(0f, q.parent.yaw, 0f) * pos; w.y = 0f;
            return w;
        }

        int SlotUnder(Vector3 at)
        {
            for (int i = 0; i < slots.Count; i++)
                if ((new Vector3(at.x, 0f, at.z) - slots[i].at).magnitude < SlotR + 0.03f) return i;
            return -1;
        }

        Piece Spawn(EvoCraft.Mat m, Vector3 at, float yaw, int stage = 0)
        {
            var q = new Piece { m = m, p = new Vector3(at.x, 0f, at.z), yaw = yaw, stage = stage, born = Time.realtimeSinceStartup };
            q.go = Obj(EvoCraft.Names[(int)m], null, root.transform);
            pieces.Add(q);
            Refresh(q);
            Pose(q, 0f, q.born);
            return q;
        }

        void Remove(Piece q)
        {
            if (q == null) return;
            if (q.head != null) Remove(q.head);
            if (q.parent != null && q.parent.head == q) q.parent.head = null;
            if (q.tieA != null) Untie(q, true);
            if (q.tieB != null) Untie(q, false);
            foreach (var c in q.ties.ToArray()) { if (c.tieA == q) Untie(c, true); if (c.tieB == q) Untie(c, false); }
            if (q.bentMesh != null) Kill(q.bentMesh);
            if (q == hover) hover = null;
            if (q == drag) drag = null;
            pieces.Remove(q);
            Kill(q.go);
            if (q.cordMesh != null) Kill(q.cordMesh);
        }

        void Refresh(Piece q)
        {
            if (IsCord(q.m))
            {
                if (q.cordMesh == null) q.cordMesh = new Mesh { name = "Craft cord" };
                if (q.chain == null) LayChain(q, q.p, Quaternion.Euler(0f, q.yaw, 0f) * Vector3.right, false);
                CordMesh(q);
                q.go.GetComponent<MeshFilter>().sharedMesh = q.cordMesh;
            }
            else { q.chain = q.chainPrev = null; q.go.GetComponent<MeshFilter>().sharedMesh = PieceMesh(q); q.bentFrom = null; q.bentK = 0f; }
            RigMeshes(q);
        }

        // ------------------------------------------------------------ cords: a chain of points that drags
        const int CordN = 18;
        static bool IsCord(EvoCraft.Mat m) => m == EvoCraft.Mat.Twine || m == EvoCraft.Mat.Rope;
        static float CordLen(EvoCraft.Mat m) => m == EvoCraft.Mat.Rope ? 0.56f : 0.48f;
        static float CordR(EvoCraft.Mat m) => m == EvoCraft.Mat.Rope ? 0.015f : 0.009f;

        /// <summary>Lay a cord out along dir: from `at` (fromEnd) or centred on it, with a slight wave.</summary>
        void LayChain(Piece q, Vector3 at, Vector3 dir, bool fromEnd)
        {
            dir.y = 0f; dir = dir.sqrMagnitude < 1e-6f ? Vector3.right : dir.normalized;
            var side = Vector3.Cross(Vector3.up, dir);
            float L = CordLen(q.m), ph = Random.value * 6f;
            q.chain = new Vector3[CordN]; q.chainPrev = new Vector3[CordN];
            for (int i = 0; i < CordN; i++)
            {
                float t = i / (float)(CordN - 1);
                var p = new Vector3(at.x, 0f, at.z) + dir * (fromEnd ? t * L * 0.92f : (t - 0.5f) * L * 0.92f) + side * (0.035f * Mathf.Sin(t * 5f + ph));
                p = IntoPen(p, -0.06f);
                q.chain[i] = q.chainPrev[i] = p;
            }
            q.p = fromEnd ? q.chain[0] : q.chain[CordN / 2];
            q.chainAt = q.p;
        }

        static int NearestNode(Piece q, Vector3 at)
        {
            int best = 0; float bd = 1e9f;
            for (int i = 0; i < q.chain.Length; i++) { var d = q.chain[i] - at; d.y = 0f; if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = i; } }
            return best;
        }

        /// <summary>Verlet: the held point goes where it's pulled, the rest follow on links that don't stretch, stiff
        /// enough not to fold sharply, and slow quickly on the straw (so it drags rather than slides).</summary>
        void StepCord(Piece q, float dt)
        {
            if (q.chain == null || q.parent != null) return;
            var c = q.chain; var pv = q.chainPrev; int n = c.Length;
            bool held = q == drag && q.grab >= 0 && q.grab < n;
            // moved from outside (flying off, tests): carry the whole cord along
            var shift = q.p - q.chainAt; shift.y = 0f;
            if (!(held && !q.Rigged) && shift.sqrMagnitude > 1e-12f) for (int i = 0; i < n; i++) { c[i] += shift; pv[i] += shift; }
            float L = CordLen(q.m), seg = L / (n - 1), bendMin = seg * (q.m == EvoCraft.Mat.Rope ? 1.82f : 1.55f);
            int sub = Mathf.Clamp(Mathf.CeilToInt(dt * 120f), 1, 4); float h = dt / sub;
            float keep = Mathf.Pow(0.004f, h);
            float moved = 0f;
            // pinned: the held point, each tied end (on its handle, bent as it is), the middle while a strung bow is drawn
            var w = pinW.Length == n ? pinW : (pinW = new float[n]);
            for (int i = 0; i < n; i++) w[i] = 1f;
            if (held) w[q.grab] = 0f;
            if (q.tieA != null) w[0] = 0f;
            if (q.tieB != null) w[n - 1] = 0f;
            bool drawn = q.tieA != null && q.tieA == q.tieB && q.tieA.tryT >= 0f && q.tieA.tryT < TryDur * 0.6f;
            if (drawn) w[n / 2] = 0f;
            for (int st = 0; st < sub; st++)
            {
                for (int i = 0; i < n; i++)
                {
                    var v = (c[i] - pv[i]) * keep; pv[i] = c[i]; c[i] += v;
                }
                if (held) c[q.grab] = new Vector3(q.pull.x, 0f, q.pull.z);
                if (q.tieA != null) c[0] = TiePos(q.tieA, q.tieAx);
                if (q.tieB != null) c[n - 1] = TiePos(q.tieB, q.tieBx);
                if (drawn) c[n / 2] = DrawPoint(q.tieA, q);
                for (int it = 0; it < 12; it++)
                {
                    for (int i = 0; i + 1 < n; i++) Link(c, i, i + 1, seg, seg, w[i], w[i + 1]);
                    for (int i = 0; i + 2 < n; i++) Link(c, i, i + 2, bendMin, 2f * seg, w[i], w[i + 2]);
                    for (int i = 0; i < n; i++) if (w[i] > 0f) c[i] = IntoPen(c[i], -0.04f);
                }
            }
            for (int i = 0; i < n; i++) moved = Mathf.Max(moved, (c[i] - pv[i]).sqrMagnitude);
            q.p = held && !q.Rigged ? c[q.grab] : c[n / 2];
            q.chainAt = q.p;
            var ends = c[n - 1] - c[0];
            if (ends.sqrMagnitude > 1e-6f) q.yaw = -Mathf.Atan2(ends.z, ends.x) * Mathf.Rad2Deg;
            float was = q.held;
            q.held = Mathf.MoveTowards(q.held, held ? 1f : 0f, dt * 6f);
            if (moved > 1e-12f || was != q.held || shift.sqrMagnitude > 1e-12f) CordMesh(q);
        }

        float[] pinW = new float[0];
        /// <summary>Keep points a and b between lo and hi apart; wa, wb how freely each moves (0 pinned).</summary>
        static void Link(Vector3[] c, int a, int b, float lo, float hi, float wa, float wb)
        {
            if (wa + wb <= 0f) return;
            var d = c[b] - c[a]; float len = d.magnitude;
            if (len < 1e-7f) { d = Vector3.right * 1e-4f; len = 1e-4f; }
            float want = Mathf.Clamp(len, lo, hi);
            if (Mathf.Abs(want - len) < 1e-7f) return;
            var fix = d * ((len - want) / len / (wa + wb));
            c[a] += fix * wa; c[b] -= fix * wb;
        }

        // ------------------------------------------------------------ ties: cords tied along a twig or plank, and the bending
        static bool Tieable(EvoCraft.Mat m) => m == EvoCraft.Mat.Twig || m == EvoCraft.Mat.Plank;

        /// <summary>How far a handle can bend (curvature 1/m): a soaked twig a long way, a plank some, a twig as found
        /// hardly, a dried one not at all.</summary>
        static float KMax(Piece h)
        {
            if (h.m == EvoCraft.Mat.Plank) return 2.6f;
            if (h.m != EvoCraft.Mat.Twig) return 0f;
            return h.wet == EvoCraft.Wet.Wet ? 4.4f : h.wet == EvoCraft.Wet.Dry ? 0.15f : 0.8f;
        }

        /// <summary>A point of the handle's own frame (x along it) where the bend puts it: along a circle's arc, the
        /// middle staying put. Its tangent turns by x * k.</summary>
        static Vector3 BendLocal(Vector3 l, float k)
        {
            if (Mathf.Abs(k) < 1e-4f) return l;
            float th = l.x * k;
            var axis = new Vector3(Mathf.Sin(th) / k, 0f, (1f - Mathf.Cos(th)) / k);
            var r = Quaternion.AngleAxis(-th * Mathf.Rad2Deg, Vector3.up);
            return axis + r * new Vector3(0f, l.y, l.z);
        }

        /// <summary>Where a tie at x along h sits on the table (bent as h is).</summary>
        static Vector3 TiePos(Piece h, float x)
        {
            var w = h.p + Quaternion.Euler(0f, h.yaw, 0f) * BendLocal(new Vector3(x, 0f, 0f), h.k); w.y = 0f;
            return w;
        }

        /// <summary>While a strung bow is tried: where its string's middle is drawn back to.</summary>
        static Vector3 DrawPoint(Piece h, Piece cord)
        {
            float u = Mathf.Clamp01(h.tryT / (TryDur * 0.6f));
            var mid = (TiePos(h, cord.tieAx) + TiePos(h, cord.tieBx)) * 0.5f;
            var side = Quaternion.Euler(0f, h.yaw, 0f) * Vector3.forward * Mathf.Sign(h.k == 0f ? 1f : h.k);   // (drawn the way the tips bend)
            return mid + side * (0.04f + 0.1f * Mathf.SmoothStep(0f, 1f, u));
        }

        void Tie(Piece cord, Piece h, bool first, float x)
        {
            Shape(h.m, out float half, out _);
            x = Mathf.Clamp(x, -half, half);
            if (first) { cord.tieA = h; cord.tieAx = x; } else { cord.tieB = h; cord.tieBx = x; }
            if (!h.ties.Contains(cord)) h.ties.Add(cord);
            h.tool = EvoCraft.Tool.Count;
            h.bump = 0.6f;
        }

        void Untie(Piece cord, bool first)
        {
            var h = first ? cord.tieA : cord.tieB;
            if (first) cord.tieA = null; else cord.tieB = null;
            if (h != null && cord.tieA != h && cord.tieB != h) h.ties.Remove(cord);
            if (h != null) { h.tool = EvoCraft.Tool.Count; if (h.ties.Count == 0) h.bendSaid = 0; }
        }

        /// <summary>The cords tied to a handle pull on it: a cord held and drawn past its slack bends the handle toward the
        /// pull (as far as the wood allows), and past that drags the handle along. Let go, it springs back straight.</summary>
        void StepTies(float dt)
        {
            if (dt <= 0f) return;
            foreach (var h in pieces)
            {
                if (h.ties.Count == 0 && Mathf.Abs(h.k) < 1e-5f && Mathf.Abs(h.kV) < 1e-5f) continue;
                float k0 = h.k;
                h.pulled = false;
                var rot = Quaternion.Euler(0f, h.yaw, 0f);
                var zAx = rot * Vector3.forward;
                Piece c = null;
                foreach (var t in h.ties) if (t == drag && t.grab >= 0) { c = t; break; }
                if (c != null && h.parent == null && h.flyT < 0f)
                {
                    int n = c.chain.Length, g = c.grab; float seg = CordLen(c.m) / (n - 1);
                    var P = new Vector3(c.pull.x, 0f, c.pull.z);
                    bool aOn = c.tieA == h, bOn = c.tieB == h;
                    float reachA = g * seg * 0.985f, reachB = (n - 1 - g) * seg * 0.985f;
                    float Over(float kk)
                    {   // how far past its slack the cord is pulled, with the handle bent to kk
                        float save = h.k; h.k = kk; float e = 0f;
                        if (aOn) e = Mathf.Max(e, (P - TiePos(h, c.tieAx)).magnitude - reachA);
                        if (bOn) e = Mathf.Max(e, (P - TiePos(h, c.tieBx)).magnitude - reachB);
                        h.k = save; return e;
                    }
                    float side = Vector3.Dot(P - h.p, zAx) >= 0f ? 1f : -1f, kMax = KMax(h), target = 0f;
                    if (aOn && bOn && Over(0f) > 0f)
                    {   // tied at both ends and drawn: it bends until the cord is just taut, or as far as it goes
                        h.pulled = true;
                        if (Over(side * kMax) > 0f) target = side * kMax;
                        else { float lo = 0f, hi = kMax; for (int it = 0; it < 18; it++) { float m = (lo + hi) * 0.5f; if (Over(side * m) > 0f) lo = m; else hi = m; } target = side * hi; }
                        if (h.bendSaid == 0 && kMax > 1f && Mathf.Abs(target) > kMax * 0.5f) { h.bendSaid = 1; Say(h.m == EvoCraft.Mat.Plank ? "The plank bows as the cord pulls on it, and springs back" : "The soaked twig bends as the cord pulls, and springs back when you let go"); }
                        if (h.bendSaid == 0 && kMax <= 1f && Mathf.Abs(target) >= kMax * 0.99f) { h.bendSaid = 2; Say(h.wet == EvoCraft.Wet.Dry ? "The dry twig won't give at all" : "The twig creaks but hardly bends: too stiff as it is"); }
                    }
                    h.kV = (target - h.k) / dt; h.k = target;
                    // past what the cord and the bend allow: the cord drags the whole thing along
                    float left = Over(h.k);
                    if (left > 0.002f)
                    {
                        var from = aOn && (!bOn || (P - TiePos(h, c.tieAx)).magnitude - reachA >= (P - TiePos(h, c.tieBx)).magnitude - reachB) ? TiePos(h, c.tieAx) : TiePos(h, c.tieBx);
                        var dir = P - from; dir.y = 0f;
                        if (dir.sqrMagnitude > 1e-8f) h.p = IntoPen(h.p + dir.normalized * Mathf.Min(left, 0.05f), 0.15f);
                    }
                }
                else if (h.tryT >= 0f && h.tryT < TryDur * 0.6f && Strung(h, out var sc))
                {   // a strung bow tried: drawn back to most of its bend
                    float u = Mathf.SmoothStep(0f, 1f, h.tryT / (TryDur * 0.6f));
                    float side = h.k != 0f ? Mathf.Sign(h.k) : 1f;
                    h.k = side * KMax(h) * 0.8f * u; h.kV = 0f; h.pulled = true;
                }
                else
                {   // let go: it springs back, overshooting a little
                    float kk = 900f, damp = 16f;
                    int sub = Mathf.Clamp(Mathf.CeilToInt(dt * 240f), 1, 8); float hdt = dt / sub;
                    for (int st = 0; st < sub; st++) { h.kV += (-kk * h.k - damp * h.kV) * hdt; h.k += h.kV * hdt; }
                    if (Mathf.Abs(h.k) < 1e-4f && Mathf.Abs(h.kV) < 1e-3f) { h.k = 0f; h.kV = 0f; }
                }
                if (Mathf.Abs(h.k - k0) > 1e-5f || (h.k == 0f && h.bentK != 0f)) BendMesh(h);
            }
        }

        /// <summary>The handle's mesh bent to its curvature (a copy of its straight mesh, the points moved along the arc).</summary>
        void BendMesh(Piece h)
        {
            var mf = h.go != null ? h.go.GetComponent<MeshFilter>() : null;
            if (mf == null) return;
            var straight = PieceMesh(h);
            if (straight == null) return;
            if (Mathf.Abs(h.k) < 1e-4f) { mf.sharedMesh = straight; h.bentK = 0f; return; }
            if (h.bentFrom != straight || h.bentMesh == null)
            {
                if (h.bentMesh != null) Kill(h.bentMesh);
                h.bentMesh = Object.Instantiate(straight); h.bentMesh.name = straight.name + " (bent)"; h.bentMesh.MarkDynamic();
                h.bentV0 = straight.vertices; h.bentN0 = straight.normals; h.bentFrom = straight;
            }
            var v = new Vector3[h.bentV0.Length]; var nn = new Vector3[h.bentV0.Length];
            bool hasN = h.bentN0 != null && h.bentN0.Length == v.Length;
            for (int i = 0; i < v.Length; i++)
            {
                var l = h.bentV0[i];
                v[i] = BendLocal(l, h.k);
                if (hasN) nn[i] = Quaternion.AngleAxis(-l.x * h.k * Mathf.Rad2Deg, Vector3.up) * h.bentN0[i];
            }
            h.bentMesh.vertices = v;
            if (hasN) h.bentMesh.normals = nn;
            h.bentMesh.RecalculateBounds();
            mf.sharedMesh = h.bentMesh;
            h.bentK = h.k;
        }

        /// <summary>A cord tied by both its ends near the two ends of this handle (a string, ready to draw).</summary>
        bool Strung(Piece h, out Piece cord)
        {
            cord = null;
            Shape(h.m, out float half, out _);
            foreach (var c in h.ties)
                if (c.tieA == h && c.tieB == h && Mathf.Abs(c.tieAx) > half - 0.08f && Mathf.Abs(c.tieBx) > half - 0.08f && Mathf.Sign(c.tieAx) != Mathf.Sign(c.tieBx))
                { cord = c; return true; }
            return false;
        }

        /// <summary>The cord's tube in its piece's frame: lying on the floor, lifted near the held point.</summary>
        void CordMesh(Piece q)
        {
            if (q.cordMesh == null || q.chain == null) return;
            var inv = Quaternion.Inverse(Quaternion.Euler(0f, q.yaw, 0f));
            float r = CordR(q.m), seg = CordLen(q.m) / (q.chain.Length - 1);
            var pts = new List<Vector3>(q.chain.Length);
            for (int i = 0; i < q.chain.Length; i++)
            {
                var w = q.chain[i];
                float lift = 0f;
                if (q.held > 0f && q.grab >= 0) { float f = Mathf.Clamp01(1f - Mathf.Abs(i - q.grab) * seg / 0.24f); lift = 0.07f * q.held * f * f; }
                float y = FloorH(w) + r + lift;
                if ((w - BowlAt).magnitude < WaterR) y = Mathf.Max(y, WaterY - 0.004f + lift);
                var l = inv * new Vector3(w.x - q.p.x, 0f, w.z - q.p.z); l.y = y;
                pts.Add(l);
            }
            var path = Smooth(pts, 3);
            var v = new List<Vector3>(); var nn = new List<Vector3>(); var cc = new List<Color>(); var tt = new List<int>();
            bool rope = q.m == EvoCraft.Mat.Rope;
            StrandsInto(v, nn, cc, tt, path, r, rope ? 3 : 2, rope ? 22f : 34f, rope ? RopeCol : TwineCol, rope ? RopeCol2 : TwineCol2);
            MeshOfLists(v, nn, cc, tt, "Craft cord", q.cordMesh);
        }

        // ------------------------------------------------------------ snapping
        /// <summary>The snap the dragged piece would make here: the nearest free handle point it fits (or the loose head
        /// it would bind).</summary>
        void FindSnap(Piece d)
        {
            snapTo = null;
            if (d.Rigged || d.parent != null) return;
            float best = SnapR;
            bool cord = IsCord(d.m);
            foreach (var h in pieces)
            {
                if (h == d || h.parent != null || h.flyT >= 0f || h.tryT >= 0f) continue;
                if (cord && Tieable(h.m) && h.head == null && h.parent == null && d.chain != null)
                {   // a cord's end, held near it and dropped on a twig or plank, is tied there (anywhere along it)
                    int last = d.chain.Length - 1;
                    var held = new Vector3(d.pull.x, 0f, d.pull.z);
                    for (int e = 0; e < 2; e++)
                    {
                        bool first = e == 0;
                        if ((first ? d.tieA : d.tieB) != null) continue;
                        var endP = d.chain[first ? 0 : last];
                        if ((endP - held).magnitude > 0.1f) continue;     // (the end being held, not one lying elsewhere)
                        float dd = DistTo(h, endP) + 0.03f;
                        if (dd >= Mathf.Min(best, 0.06f)) continue;
                        var lx = Quaternion.Inverse(Quaternion.Euler(0f, h.yaw, 0f)) * (endP - h.p);
                        best = dd; snapTo = h; snapKind = EvoCraft.Snap.Line; snapAt = EvoCraft.Point.Tip; snapFirst = first; snapX = lx.x;
                    }
                    continue;
                }
                if (cord || h.m == EvoCraft.Mat.Rope)
                {   // a cord dropped anywhere on a handle binds its loose head; a pebble anywhere on a rope
                    float dd = DistTo(h, d.p) + 0.03f;
                    if (dd >= Mathf.Min(best, 0.05f) || PointsOf(h.m) == null) continue;
                    var any = EvoCraft.Snap.None; var anyAt = EvoCraft.Point.Tip;
                    foreach (var pt in PointsOf(h.m))
                    {
                        var k = EvoCraft.CanSnap(d.m, h.m, pt, h.head != null ? (int)h.head.at : -1, h.bind != EvoCraft.Mat.Count, h.line != EvoCraft.Mat.Count);
                        if (k != EvoCraft.Snap.None && (any == EvoCraft.Snap.None || k == EvoCraft.Snap.Bind)) { any = k; anyAt = pt; }
                    }
                    if (any == EvoCraft.Snap.None) continue;
                    best = dd; snapTo = h; snapAt = anyAt; snapKind = any;
                    continue;
                }
                var pts = PointsOf(h.m);
                if (pts == null) continue;
                var rot = Quaternion.Euler(0f, h.yaw, 0f);
                foreach (var pt in pts)
                {
                    var w = h.p + rot * PointLocal(h.m, pt); w.y = 0f;
                    float dist = (w - d.p).magnitude;
                    if (dist >= best) continue;
                    var s = EvoCraft.CanSnap(d.m, h.m, pt, h.head != null ? (int)h.head.at : -1, h.bind != EvoCraft.Mat.Count, h.line != EvoCraft.Mat.Count);
                    if (s == EvoCraft.Snap.None) continue;
                    best = dist; snapTo = h; snapAt = pt; snapKind = s;
                }
            }
        }

        void Attach(Piece part, Piece h, EvoCraft.Point at, EvoCraft.Snap kind)
        {
            h.tool = EvoCraft.Tool.Count;                  // changed: try it again
            string what = EvoCraft.Names[(int)part.m], onto = h.m == EvoCraft.Mat.Twig ? "twig" : EvoCraft.Names[(int)h.m];
            switch (kind)
            {
                case EvoCraft.Snap.Head:
                    part.parent = h; part.at = at; h.head = part; part.bump = 1f; h.bump = 0.6f;
                    Say(h.m == EvoCraft.Mat.Rope ? $"The {what} sits in the rope's loop" : $"The {what} fits against the {onto}'s {(at == EvoCraft.Point.Side ? "side" : "end")}");
                    break;
                case EvoCraft.Snap.Bind:
                    h.bind = part.m; Remove(part); h.bump = 1f;
                    Say($"You wind the {what} round and round: the {EvoCraft.Names[(int)h.head.m]} is bound on");
                    break;
                case EvoCraft.Snap.Line:
                {   // tied: the cord stays loose and can still be pulled; its other end can be tied on too
                    Tie(part, h, snapFirst, snapX);
                    bool both = part.tieA == h && part.tieB == h;
                    Say(both ? $"You tie the other end of the {what} on too" : $"You knot the {what}'s end round the {onto}");
                    fx?.Dust(TiePos(h, snapFirst ? part.tieAx : part.tieBx), 0.3f);
                    return;
                }
            }
            fx?.Dust(h.p + Quaternion.Euler(0f, h.yaw, 0f) * PointLocal(h.m, at), 0.35f);
            RigMeshes(h);
        }

        /// <summary>The binding round a head's joint, the line or string (and a fishing line's float and hook), a sling's
        /// pouch: as children of the handle.</summary>
        void RigMeshes(Piece h)
        {
            if (h.bindGo != null) { Kill(h.bindGo.GetComponent<MeshFilter>().sharedMesh); Kill(h.bindGo); h.bindGo = null; }
            if (h.lineGo != null) { Kill(h.lineGo.GetComponent<MeshFilter>().sharedMesh); Kill(h.lineGo); h.lineGo = null; }
            if (h.go == null) return;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            if (h.m == EvoCraft.Mat.Rope && h.head != null)
            {   // the sling's pouch: a small cupped pad of woven fibre under the stone
                const int seg = 18;
                int b0 = v.Count;
                v.Add(new Vector3(0f, 0.004f, 0f)); n.Add(Vector3.up); c.Add(PouchCol * 0.85f);
                for (int ring = 1; ring <= 3; ring++)
                    for (int k = 0; k < seg; k++)
                    {
                        float a2 = k / (float)seg * Mathf.PI * 2f, rr = ring / 3f;
                        v.Add(new Vector3(Mathf.Cos(a2) * 0.068f * rr, 0.004f + 0.024f * rr * rr * (0.6f + 0.4f * Mathf.Abs(Mathf.Sin(a2))), Mathf.Sin(a2) * 0.048f * rr));
                        n.Add(Vector3.up); c.Add(PouchCol * (0.9f + 0.1f * ((k + ring) % 2)));
                    }
                for (int k = 0; k < seg; k++) { t.Add(b0); t.Add(b0 + 1 + (k + 1) % seg); t.Add(b0 + 1 + k); }
                for (int ring = 1; ring < 3; ring++)
                    for (int k = 0; k < seg; k++)
                    {
                        int a0 = b0 + 1 + (ring - 1) * seg + k, a1 = b0 + 1 + (ring - 1) * seg + (k + 1) % seg, c0 = a0 + seg, c1 = a1 + seg;
                        t.Add(a0); t.Add(a1); t.Add(c0); t.Add(a1); t.Add(c1); t.Add(c0);
                    }
                // and back faces, so the cup shows from any side
                int nt = t.Count;
                for (int i = 0; i < nt; i += 3) { t.Add(t[i]); t.Add(t[i + 2]); t.Add(t[i + 1]); }
                h.bindGo = Obj("pouch", MeshOfLists(v, n, c, t, "Craft pouch"), h.go.transform);
                v.Clear(); n.Clear(); c.Clear(); t.Clear();
            }
            if (h.head != null && h.m != EvoCraft.Mat.Rope)
            {   // bound with the cord that made it; a head wedged in without one is still lashed, with a strip of bark
                bool rope = h.bind == EvoCraft.Mat.Rope, strip = h.bind == EvoCraft.Mat.Count;
                float cr = rope ? 0.0068f : strip ? 0.0062f : 0.0056f;
                var colA = strip ? StripCol : rope ? RopeCol : TwineCol; var colB = strip ? StripCol2 : rope ? RopeCol2 : TwineCol2;
                bool side = h.head.at == EvoCraft.Point.Side;
                float hr = 0.011f;                                        // the handle's radius at the joint
                float sgn = h.head.at == EvoCraft.Point.Butt ? -1f : 1f;
                bool stoneHead = h.head.m == EvoCraft.Mat.Stone;              // a stone sits further over the end: wrap behind it
                float x0 = side ? 0.08f : sgn * (stoneHead ? 0.12f : 0.165f), x1 = side ? 0.14f : sgn * (stoneHead ? 0.18f : 0.215f);   // the wrap's run along the handle
                const float y0 = 0.017f;                                  // the handle's axis height
                // turns round the handle, tight, tapering in at both ends, a tail tucked off the last turn
                var pts = new List<Vector3>(); var rad = new List<float>();
                const int turns = 6, per = 12;
                for (int i = 0; i <= turns * per; i++)
                {
                    float u = i / (float)(turns * per), a2 = u * turns * Mathf.PI * 2f;
                    float x = Mathf.Lerp(x0, x1, u);
                    float R2 = hr + cr * 0.9f;
                    pts.Add(new Vector3(x, y0 + Mathf.Cos(a2) * R2, Mathf.Sin(a2) * R2));
                    rad.Add(cr * Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f - u) * 8f)));
                }
                var last = pts[pts.Count - 1];
                pts.Add(last + new Vector3((x1 - x0) * 0.25f, -0.004f, 0.012f)); rad.Add(cr * 0.5f);
                TubeInto(v, n, c, t, pts, cr, rad, colA, 6);
                // a cross over the head's foot: two loops leaning each way, round the handle and the head together
                float headTop = h.head.m == EvoCraft.Mat.Stone ? 0.05f : 0.03f;
                for (int e = -1; e <= 1; e += 2)
                {
                    var lp = new List<Vector3>(); var lr = new List<float>();
                    const int seg2 = 28;
                    for (int k = 0; k <= seg2; k++)
                    {
                        float a2 = k / (float)seg2 * Mathf.PI * 2f;
                        float yy = Mathf.Cos(a2), zz = Mathf.Sin(a2);
                        Vector3 pnt;
                        if (side) pnt = new Vector3(0.11f + e * 0.022f * yy, y0 + yy * (hr + cr), 0.025f + zz * (0.03f + cr));
                        else pnt = new Vector3(sgn * (0.212f + 0.012f) + e * 0.02f * zz, y0 + (yy > 0f ? yy * (headTop - y0 + cr) : yy * (hr + cr)), zz * (hr + cr * 2f));
                        lp.Add(pnt); lr.Add(cr * 0.85f);
                    }
                    TubeInto(v, n, c, t, lp, cr, lr, colB, 5, false);
                }
                h.bindGo = Obj("binding", MeshOfLists(v, n, c, t, "Craft binding"), h.go.transform);
                v.Clear(); n.Clear(); c.Clear(); t.Clear();
            }
        }

        // ------------------------------------------------------------ trying a thing out
        void StartTry(Piece h)
        {
            if (h.tryT >= 0f) return;
            h.tryT = 0f;
        }

        void TryStep(Piece h, float dt)
        {
            if (h.flyT >= 0f)
            {
                h.flyT += dt;
                float t = Mathf.Clamp01(h.flyT / h.flyDur);
                h.p = Vector3.Lerp(h.flyFrom, h.flyTo, t);
                h.yaw += h.flySpin * dt * (1f - t);
                if (t >= 1f) { h.flyT = -1f; h.bump = 1f; fx?.Dust(h.p, 0.5f); }
            }
            if (h.tryT < 0f) return;
            float t0 = h.tryT;
            h.tryT += dt;
            if (t0 < TryDur * 0.6f && h.tryT >= TryDur * 0.6f) Resolve(h);
            if (h.tryT >= TryDur) h.tryT = -1f;
        }

        EvoCraft.Rig RigOf(Piece h) => new EvoCraft.Rig
        {
            handle = h.m, wet = h.wet, head = h.head != null ? h.head.m : EvoCraft.Mat.Count, at = h.head != null ? h.head.at : EvoCraft.Point.Tip,
            bind = h.bind, line = TiedLine(h, out bool strung), strung = strung,
        };

        /// <summary>What's tied on, as the rules see it: a string (a cord tied by both ends at the handle's two ends), a line
        /// (one end tied at an end of it, the rest trailing), or nothing that counts (tied somewhere along the middle).</summary>
        EvoCraft.Mat TiedLine(Piece h, out bool strung)
        {
            strung = false;
            if (h.ties.Count == 0) return h.line;
            if (Strung(h, out var sc)) { strung = true; return sc.m; }
            Shape(h.m, out float half, out _);
            foreach (var c in h.ties)
            {
                if (c.tieA == h && c.tieB == h) continue;
                float x = c.tieA == h ? c.tieAx : c.tieBx;
                if (Mathf.Abs(x) > half - 0.08f) return c.m;
            }
            return EvoCraft.Mat.Count;
        }

        /// <summary>The moment it's used: it works, or it comes apart (a loose head flies off).</summary>
        void Resolve(Piece h)
        {
            var t = EvoCraft.Try(RigOf(h), out string s, out bool flies);
            if (t != EvoCraft.Tool.Count)
            {
                h.tool = t; h.bump = 1f;
                if (craft.LearnTool(t))
                {
                    foundNow++; Say(s, true, "The " + EvoCraft.ToolNames[(int)t]);
                    fx?.Discover(h.p); foundAt = h.p; foundLightT = 0f;
                }
                else { Say($"It works: your tribe knows the {EvoCraft.ToolNames[(int)t]} already"); fx?.Dust(h.p, 0.6f); }
                return;
            }
            Say(s);
            h.shake = 1f;
            fx?.Dust(h.p, 0.9f);
            var rot = Quaternion.Euler(0f, h.yaw, 0f);
            // its pieces drop to the floor: the head (flying, if nothing held it), the binding and the line as cord
            if (h.head != null)
            {
                var head = h.head;
                var from = WorldOf(head);
                HeadPose(head, out _, out float hy); head.yaw = h.yaw + hy;
                head.parent = null; h.head = null;
                var outDir = (from - h.p); outDir.y = 0f; if (outDir.sqrMagnitude < 1e-4f) outDir = rot * Vector3.right; outDir.Normalize();
                Fly(head, from, from + outDir * (flies ? 0.38f : 0.1f) + Vector3.Cross(outDir, Vector3.up) * Random.Range(-0.1f, 0.1f), flies ? 0.45f : 0.2f, flies ? 720f : 90f);
            }
            if (h.bind != EvoCraft.Mat.Count) { var c = Spawn(h.bind, h.p, Random.Range(0f, 360f)); Fly(c, h.p, h.p + rot * new Vector3(0.05f, 0f, -0.16f), 0.25f, 120f); h.bind = EvoCraft.Mat.Count; }
            foreach (var c in h.ties.ToArray()) { if (c.tieA == h) Untie(c, true); if (c.tieB == h) Untie(c, false); }   // the knots slip: cords fall loose
            RigMeshes(h);
        }

        void Fly(Piece q, Vector3 from, Vector3 to, float dur, float spin)
        {
            to = IntoPen(to, -0.12f);
            q.flyFrom = from; q.flyTo = to; q.flyT = 0f; q.flyDur = dur; q.flySpin = spin; q.p = from;
        }

        // ------------------------------------------------------------ posing
        void Pose(Piece q, float dt, float now)
        {
            q.bump = Mathf.Max(0f, q.bump - dt * 4f);
            q.shake = Mathf.Max(0f, q.shake - dt * 3f);
            if (q.parent != null)
            {   // a part on a handle: placed on it (its transform under the handle's)
                if (q.go.transform.parent != q.parent.go.transform) q.go.transform.SetParent(q.parent.go.transform, false);
                HeadPose(q, out var pos, out float yaw);
                q.go.transform.localPosition = pos;
                q.go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                q.go.transform.localScale = Vector3.one * ((q.m == EvoCraft.Mat.Stone ? 0.62f : q.parent.m == EvoCraft.Mat.Rope ? 0.7f : 1f) + 0.12f * q.bump);
                return;
            }
            if (q.go.transform.parent != root.transform) q.go.transform.SetParent(root.transform, false);
            bool cordP = q.chain != null;
            float lift = q == drag && !cordP ? 0.07f : 0f;
            bool toFlame = q == drag && q.m == EvoCraft.Mat.Twig && (new Vector3(q.p.x, 0f, q.p.z) - TorchAt).magnitude < FlameR * 1.6f;
            q.raise = Mathf.MoveTowards(q.raise, toFlame ? 1f : 0f, dt * 5f);
            lift += Mathf.SmoothStep(0f, 1f, q.raise) * (TorchTip - 0.12f);
            float roll = q == drag && !cordP ? 4f : 0f, pitchT = 0f;
            Vector3 lunge = Vector3.zero;
            if (q.tryT >= 0f && q.ties.Count == 0)
            {   // used: lifted, drawn back, then a thrust (or a swing) at 60% (a strung or tied thing is drawn instead: StepTies)
                float u = q.tryT / TryDur;
                lift += 0.12f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u * 1.2f));
                float k = u < 0.6f ? -Mathf.SmoothStep(0f, 1f, u / 0.6f) * 0.06f : Mathf.Lerp(0.1f, 0f, (u - 0.6f) / 0.4f);
                lunge = Quaternion.Euler(0f, q.yaw, 0f) * Vector3.right * k;
                pitchT = u < 0.6f ? -18f * (u / 0.6f) : Mathf.Lerp(25f, 0f, (u - 0.6f) / 0.4f);
            }
            if (q.flyT >= 0f) lift += Mathf.Sin(Mathf.PI * Mathf.Clamp01(q.flyT / q.flyDur)) * 0.15f;
            float pop = Mathf.Clamp01((now - q.born) / 0.18f);
            float s = Mathf.Lerp(0.6f, 1f, pop) * (1f + 0.12f * q.bump);
            float wob = q.shake > 0f ? Mathf.Sin(now * 55f) * 0.02f * q.shake : 0f;
            float waterLift = (q.p - BowlAt).magnitude < WaterR ? WaterY - 0.01f : 0f;   // (in the bowl: at the water)
            q.go.transform.localPosition = q.p + lunge + new Vector3(wob, cordP ? lift : Mathf.Max(lift + FloorH(q.p) - 0.004f * q.bump, waterLift + lift), 0f);
            q.go.transform.localRotation = Quaternion.Euler(0f, q.yaw, roll + pitchT);
            q.go.transform.localScale = Vector3.one * s;
        }

        // ------------------------------------------------------------ momentum
        static bool Heavy(Piece q) => q.m == EvoCraft.Mat.Trunk || q.m == EvoCraft.Mat.Dugout;

        /// <summary>Taking hold of a solid piece at a point: remembered on it, so it swings round that point as it's dragged.</summary>
        void Grab(Piece q, Vector3 at)
        {
            if (q.chain != null) return;
            var off = q.p - at; off.y = 0f;
            q.grabLocal = Quaternion.Euler(0f, -q.yaw, 0f) * off;
            q.prevP = q.p; q.prevYaw = q.yaw; q.v = Vector3.zero; q.spin = 0f;
        }

        /// <summary>A held solid piece dragged toward where it's held: it keeps going the way it was (slowed by the earth's
        /// drag), held at its point, so held off its middle it swings round to trail behind, as a cord does. Its speed and
        /// turning are kept for when it's let go.</summary>
        void DragTo(Piece q, Vector3 hold, float dt)
        {
            dt = Mathf.Max(dt, 1e-4f);
            hold.y = 0f;
            float L = q.grabLocal.magnitude;
            var c = q.p + (q.p - q.prevP) * Mathf.Exp(-dt * (Heavy(q) ? 14f : 9f));   // (what it carried on with)
            var oldP = q.p; float oldYaw = q.yaw;
            if (L > 0.035f)
            {
                var d = c - hold; d.y = 0f;
                if (d.sqrMagnitude < 1e-8f) d = Quaternion.Euler(0f, q.yaw, 0f) * q.grabLocal;
                d = d.normalized;
                float want = (Mathf.Atan2(d.x, d.z) - Mathf.Atan2(q.grabLocal.x, q.grabLocal.z)) * Mathf.Rad2Deg;
                q.yaw += Mathf.DeltaAngle(q.yaw, want) * (Heavy(q) ? 0.35f : 1f);   // (a log turns slowly)
            }
            c = hold + Quaternion.Euler(0f, q.yaw, 0f) * q.grabLocal;
            q.p = IntoPen(c, 0.15f);
            var vNow = (q.p - oldP) / dt; float sNow = Mathf.DeltaAngle(oldYaw, q.yaw) / dt;
            float k = 1f - Mathf.Exp(-dt * 18f);
            q.v = Vector3.Lerp(q.v, vNow, k); q.spin = Mathf.Lerp(q.spin, sNow, k);
            q.prevP = oldP; q.prevYaw = oldYaw;
        }

        /// <summary>Let go: it slides on with what it had.</summary>
        void LetGo(Piece q)
        {
            if (q.chain != null || q.parent != null) return;
            float cap = Heavy(q) ? 1.2f : 2.6f;
            if (q.v.magnitude > cap) q.v = q.v.normalized * cap;
            q.spin = Mathf.Clamp(q.spin, -540f, 540f);
            if (q.v.magnitude < 0.05f) q.v = Vector3.zero;
        }

        /// <summary>A loose piece sliding on the earth: slowing (dry friction, more for a log), turning less and less, and
        /// knocking back off the pen's edge.</summary>
        void Slide(Piece q, float dt)
        {
            if (q == drag || q.parent != null || q.chain != null || q.flyT >= 0f || q.tryT >= 0f) { if (q != drag) { q.v = Vector3.zero; q.spin = 0f; } return; }
            if (q.v.sqrMagnitude < 1e-8f && Mathf.Abs(q.spin) < 0.5f) return;
            if (!pieces.Contains(q)) return;
            q.p += q.v * dt; q.yaw += q.spin * dt;
            float sp = q.v.magnitude, mu = Heavy(q) ? 4.5f : 2.2f;
            sp = Mathf.Max(0f, sp - mu * dt) * Mathf.Exp(-dt * 1.2f);
            q.v = sp > 0.01f ? q.v.normalized * sp : Vector3.zero;
            q.spin = Mathf.MoveTowards(q.spin * Mathf.Exp(-dt * 2.5f), 0f, 260f * dt);
            if (PenOut(q.p, -0.06f) > 0f)
            {
                var n = PenNormal(q.p, -0.06f);
                q.p = IntoPen(q.p, -0.06f);
                float into = Vector3.Dot(q.v, n);
                if (into > 0f) { q.v -= n * into * 1.45f; q.spin *= 0.5f; q.bump = Mathf.Max(q.bump, Mathf.Clamp01(into * 0.6f)); }
            }
            q.prevP = q.p; q.prevYaw = q.yaw;
        }

        /// <summary>The floor's height (Craft_Floor's dish, craft.py's h()).</summary>
        static float FloorH(Vector3 p) { float x = p.x / PenR, z = (p.z - PenFront - PenR * 0.5f) / (PenR * 0.5f); return 0.0075f * Mathf.Min(x * x + z * z, 1.6f) + 0.004f; }   // (just over the earth's bumps and the litter pressed into it)

        // ------------------------------------------------------------ working
        /// <summary>The dragged piece passing over others: a pass counts once it has moved across a piece (in and out, or
        /// far enough over it); each counted pass works that piece by the rules.</summary>
        void Strokes(float dt)
        {
            float moved = (drag.p - lastDragAt).magnitude;
            foreach (var q in pieces.ToArray())
            {
                if (q == drag || !pieces.Contains(q) || q.parent != null || q.Rigged || q.flyT >= 0f) continue;
                bool over = DistTo(q, drag.p) < 0.0f;
                Shape(q.m, out float half, out float thick);
                if (over) q.overPath += moved;
                bool pass = (q.over && !over && q.overPath > thick * 0.8f) || q.overPath > thick * 2f + half;
                q.over = over;
                if (!pass) continue;
                q.overPath = 0f;
                Stroke(drag, q);
                if (drag == null) return;
            }
        }

        void Stroke(Piece tool, Piece target)
        {
            var o = EvoCraft.Work(tool.m, target.m, target.stage, target.wet);
            var hit = Vector3.Lerp(target.p, tool.p, 0.35f);
            if (o.dud) { target.shake = 1f; Say(o.say); fx?.Dust(hit, 0.3f); return; }
            if (o.passes <= 0) return;
            target.bump = 1f; tool.bump = 0.6f;
            StrikeFx(tool, target, hit, o.breaks);
            if (++target.work < o.passes) return;
            target.work = 0;
            var away = target.p - tool.p; away.y = 0f;
            if (away.sqrMagnitude < 1e-4f) away = Vector3.right;
            away.Normalize();
            if (o.spawn != EvoCraft.Mat.Count)
            {
                var at = target.p + away * 0.16f + Vector3.Cross(away, Vector3.up) * Random.Range(-0.06f, 0.06f);
                Spawn(o.spawn, at, Random.Range(0f, 360f));
                fx?.Poof(at, o.spawn == EvoCraft.Mat.Flake ? StoneChip : o.spawn == EvoCraft.Mat.Bark ? BarkChip : WoodChip);
                Learned(o.spawn, o.say);
            }
            if (o.stage >= 0) { target.stage = o.stage; Refresh(target); }
            if (o.becomes != EvoCraft.Mat.Count)
            {
                target.m = o.becomes; target.stage = 0; target.wet = EvoCraft.Wet.Plain; target.born = Time.realtimeSinceStartup;
                Refresh(target);
                fx?.Poof(target.p, FibreChip);
                Learned(o.becomes, o.say);
            }
            if (o.breaks) { Say(o.say); Remove(target); }
        }

        static readonly Color StripCol = new Color(0.4f, 0.29f, 0.2f), StripCol2 = new Color(0.33f, 0.23f, 0.16f);
        static readonly Color StoneChip = new Color(0.3f, 0.29f, 0.28f), BarkChip = new Color(0.33f, 0.24f, 0.18f),
                              WoodChip = new Color(0.82f, 0.66f, 0.45f), FibreChip = new Color(0.55f, 0.45f, 0.3f), GreenChip = new Color(0.36f, 0.38f, 0.22f);
        /// <summary>What a stroke knocks off: sparks and stone chips (stone on stone), bark bits, pale shavings, fibres.</summary>
        void StrikeFx(Piece tool, Piece target, Vector3 at, bool breaks)
        {
            if (fx == null) return;
            bool stoneTool = tool.m == EvoCraft.Mat.Stone;
            // the contact sits up where the two meet, not at their feet (or the bits are born inside the stones)
            at += Vector3.up * (target.m == EvoCraft.Mat.Stone || stoneTool ? 0.055f : 0.03f);
            switch (target.m)
            {
                case EvoCraft.Mat.Stone: fx.Sparks(at, 16); fx.Chips(at, StoneChip, 8, 0.008f, 0.6f); fx.Dust(at, 0.7f); break;
                case EvoCraft.Mat.Flake: fx.Chips(at, new Color(0.32f, 0.3f, 0.28f), breaks ? 12 : 4, 0.006f, 0.6f); fx.Dust(at, 0.4f); break;
                case EvoCraft.Mat.Trunk:
                    if (target.stage == 0) fx.Chips(at, BarkChip, 6, 0.009f, 0.45f); else fx.Chips(at, WoodChip, 7, 0.008f, 0.5f);
                    fx.Dust(at, 0.5f); break;
                case EvoCraft.Mat.Bark: fx.Chips(at, FibreChip, 6, 0.005f, 0.35f); fx.Dust(at, 0.4f); break;
                case EvoCraft.Mat.Twig:
                    fx.Chips(at, target.wet == EvoCraft.Wet.Wet ? GreenChip : BarkChip, breaks ? 10 : 5, 0.006f, breaks ? 0.6f : 0.35f);
                    if (target.wet == EvoCraft.Wet.Wet) fx.Splash(at, 4, 0.3f);
                    fx.Dust(at, 0.3f); break;
                default: fx.Dust(at, 0.5f); break;
            }
            if (stoneTool && target.m != EvoCraft.Mat.Stone) fx.Dust(at, 0.25f);
        }

        void Learned(EvoCraft.Mat m, string fallback)
        {
            if (craft.Learn(m)) { foundNow++; Say(EvoCraft.Found[(int)m], true, Cap(EvoCraft.Names[(int)m])); }
            else if (fallback != null) Say(fallback);
        }

        /// <summary>A twig held in the bowl soaks (bendy), in the flame dries (stiff).</summary>
        void WetDry(Piece q, float dt)
        {
            if (q.m != EvoCraft.Mat.Twig) return;
            bool inBowl = (q.p - BowlAt).magnitude < BowlR, inFlame = (q.p - TorchAt).magnitude < FlameR;
            q.soak = inBowl ? q.soak + dt : 0f;
            q.dry = inFlame ? q.dry + dt : 0f;
            if (fx != null)
            {
                if (inFlame && Random.value < dt * (q.wet == EvoCraft.Wet.Wet ? 26f : 9f))
                {   // off the twig either side of the flame, where it shows against the dark
                    var along = q.go != null ? q.go.transform.localRotation * Vector3.right : Vector3.right;
                    float sd = (Random.value < 0.5f ? -1f : 1f) * Random.Range(0.07f, 0.17f);
                    fx.Steam(q.p + along * sd + Vector3.up * (0.03f + q.raise * (TorchTip - 0.12f)));
                }
                if (inBowl && Random.value < dt * 6f) fx.Splash(q.p + Vector3.up * WaterY, 1, 0.15f);
                if (!inBowl && q.wet == EvoCraft.Wet.Wet && q == drag && Random.value < dt * 3f) fx.Drip(q.p + Vector3.up * 0.06f);
            }
            if (q.soak > WetSecs && q.wet != EvoCraft.Wet.Wet) { q.wet = EvoCraft.Wet.Wet; q.soak = 0f; q.bump = 1f; q.tool = EvoCraft.Tool.Count; Refresh(q); Ripple(q.p, 1f); fx?.Splash(q.p + Vector3.up * WaterY, 12); Say("The twig soaks up the water and goes bendy"); }
            if (q.dry > DrySecs && q.wet != EvoCraft.Wet.Dry) { q.wet = EvoCraft.Wet.Dry; q.dry = 0f; q.bump = 1f; q.tool = EvoCraft.Tool.Count; Refresh(q); fx?.Smoke(q.p + Vector3.up * (0.08f + q.raise * (TorchTip - 0.12f))); Say("The twig dries out over the flame: stiff and hard"); }
        }

        /// <summary>Anything dragged into or through the water rings it.</summary>
        bool wasInWater;
        void WaterStir(Piece q)
        {
            bool inW = (q.p - BowlAt).magnitude < WaterR * 0.95f;
            if (inW && !wasInWater) Ripple(q.p, 1f);
            else if (inW && (q.p - lastDragAt).magnitude > 0.004f && Time.realtimeSinceStartup - ripLastAt > 0.22f) Ripple(q.p, 0.55f);
            else if (inW && Time.realtimeSinceStartup - ripLastAt > 0.7f) Ripple(q.p, 0.3f);
            wasInWater = inW;
        }

        bool big; string sayTitle;
        void Say(string s, bool found = false, string title = null) { if (string.IsNullOrEmpty(s)) return; say = s; sayAt = Time.realtimeSinceStartup; big = found; sayTitle = found ? title : null; }

        // ------------------------------------------------------------ the overlay (OnGUI)
        Rect closeBtn;
        bool OverButton() { var gp = new Vector2(mouseScreen.x, Screen.height - mouseScreen.y); return closeBtn.Contains(gp); }

        // the overlay's look: dark earth-brown panels with a warm edge, parchment type a size up, gold for finds
        static readonly Color PanelFill = new Color(0.12f, 0.085f, 0.055f, 0.84f), PanelEdge = new Color(0.62f, 0.47f, 0.27f, 0.55f),
                              Parchment = new Color(0.94f, 0.88f, 0.75f, 1f), ParchmentDim = new Color(0.86f, 0.79f, 0.65f, 0.85f),
                              Gold = new Color(1f, 0.8f, 0.42f, 1f);
        Texture2D nearFade;
        GUIStyle gSub, gTip, gHint, gSay, gFoundTitle, gFoundBody;
        void Styles()
        {
            if (gSub != null) return;
            GUIStyle S(GUIStyle b, float k, Color col, TextAnchor a, FontStyle f = FontStyle.Normal)
                => new GUIStyle(b) { fontSize = Mathf.RoundToInt(b.fontSize * k), alignment = a, fontStyle = f, normal = { textColor = col }, wordWrap = false };
            gSub = S(EvoUI.centreSmall, 1.25f, ParchmentDim, TextAnchor.MiddleCenter);
            gTip = S(EvoUI.centreSmallLight, 1.3f, Parchment, TextAnchor.MiddleCenter);
            gHint = S(EvoUI.centreSmall, 1.25f, ParchmentDim, TextAnchor.MiddleCenter);
            gSay = S(EvoUI.centreSmallLight, 1.35f, Parchment, TextAnchor.MiddleCenter);
            gFoundTitle = S(EvoUI.centreSmallLight, 2.1f, Gold, TextAnchor.MiddleCenter, FontStyle.Bold);
            gFoundBody = S(EvoUI.centreSmallLight, 1.35f, Parchment, TextAnchor.MiddleCenter);
        }

        static void Panel(Rect r, float radius = 10f, float alpha = 1f, Color? edge = null)
        {
            var e = edge ?? PanelEdge;
            EvoUI.Round(new Rect(r.x - 1.5f, r.y - 1.5f, r.width + 3f, r.height + 3f), new Color(e.r, e.g, e.b, e.a * alpha), radius + 1.5f);
            EvoUI.Round(r, new Color(PanelFill.r, PanelFill.g, PanelFill.b, PanelFill.a * alpha), radius);
        }

        /// <summary>A small mark for each tool in the list (a head on a handle, in the tool's own colours).</summary>
        /// <summary>The way out: a door frame, and an arrow going out through it.</summary>
        static void ExitIcon(Rect r, Color col)
        {
            float cx = r.center.x, cy = r.center.y;
            var dim = new Color(col.r, col.g, col.b, col.a * 0.9f);
            // the frame: three sides of a doorway, open on the right
            EvoUI.Round(new Rect(cx - 11f, cy - 11f, 3f, 22f), dim, 1.5f);
            EvoUI.Round(new Rect(cx - 11f, cy - 11f, 12f, 3f), dim, 1.5f);
            EvoUI.Round(new Rect(cx - 11f, cy + 8f, 12f, 3f), dim, 1.5f);
            // the arrow: a shaft out to the right and its head
            EvoUI.Round(new Rect(cx - 4f, cy - 1.5f, 15f, 3f), col, 1.5f);
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(45f, new Vector2(cx + 11f, cy));
            EvoUI.Round(new Rect(cx + 3f, cy - 1.5f, 9.5f, 3f), col, 1.5f);
            GUI.matrix = m;
            GUIUtility.RotateAroundPivot(-45f, new Vector2(cx + 11f, cy));
            EvoUI.Round(new Rect(cx + 3f, cy - 1.5f, 9.5f, 3f), col, 1.5f);
            GUI.matrix = m;
        }

        public void DrawGUI()
        {
            EvoUI.Init();                                // (the game's styles: set up here too when nothing else has)
            if (!Open) return;
            Styles();
            float W = EvoReplayDirector.shotScreen?.x ?? Screen.width, H = EvoReplayDirector.shotScreen?.y ?? Screen.height;
            float now = Time.realtimeSinceStartup;
            // the near half of the room (behind the pen's front edge, under you) sinks into shadow toward the screen's
            // bottom, so the floor seems to go on round under you
            if (Event.current.type == EventType.Repaint)
            {
                if (nearFade == null)
                {
                    nearFade = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                    for (int j = 0; j < 64; j++) { float t = j / 63f; nearFade.SetPixel(0, j, new Color(0.035f, 0.027f, 0.02f, Mathf.SmoothStep(0f, 1f, 1f - t) * 0.94f)); }   // (row 0 is the bottom: dark there)
                    nearFade.Apply();
                }
                float fh = H * 0.2f;
                GUI.DrawTexture(new Rect(0f, H - fh, W, fh), nearFade, ScaleMode.StretchToFill, true);
            }
            // out: a small round button in the corner, a door with an arrow leaving it (named on hover)
            closeBtn = new Rect(W - 64f, 16f, 48f, 48f);
            var mpb = testMouse ?? Event.current.mousePosition;
            bool overClose = closeBtn.Contains(mpb);
            Panel(closeBtn, 24f, overClose ? 1f : 0.85f, overClose ? new Color(Gold.r, Gold.g, Gold.b, 0.8f) : (Color?)null);
            ExitIcon(closeBtn, overClose ? Gold : Parchment);
            if (Event.current.type == EventType.MouseUp && closeBtn.Contains(Event.current.mousePosition)) wantsClose = true;
            // what's under the pointer
            string tip = null;
            var mp = testMouse ?? Event.current.mousePosition;
            if (drag != null)
            {
                tip = Describe(drag);
                if (drag.m == EvoCraft.Mat.Twig && drag.soak > 0f) tip += " · soaking";
                if (drag.m == EvoCraft.Mat.Twig && drag.dry > 0f) tip += " · drying";
                if (InBin(drag.p)) tip += " · let go to put it away";
                else if (snapTo != null) tip += snapKind == EvoCraft.Snap.Bind ? " · let go to bind it on" : " · let go to fit it here";
            }
            else if (overClose) tip = leaveLabel + " (Esc)";
            else if (hover != null) tip = Describe(hover) + (hover.Rigged ? " · Space or double click: try it" : "") + " · right click: put away";
            else if (hoverSlot >= 0) tip = EvoCraft.Names[(int)slots[hoverSlot].m] + " · drag to take one";
            else if (hoverTorch) tip = "the torch · hold a twig in its flame";
            else if (hoverBowl) tip = "water · hold a twig in it";
            else if (hoverBin) tip = "the bin · drop things in it to put them away";
            if (tip != null)
            {
                tip = Cap(tip);
                var sz = gTip.CalcSize(new GUIContent(tip));
                var r = new Rect(mp.x + 18f, mp.y + 14f, sz.x + 24f, 32f);
                if (r.xMax > W - 8f) r.x = W - 8f - r.width;
                Panel(r, 9f, 0.95f);
                GUI.Label(r, tip, gTip);
            }
            // the last thing that happened: a plain line, or a find on its own panel (gold edge, the name large)
            float age = now - sayAt;
            float life = big ? 7f : 4.5f;
            if (!string.IsNullOrEmpty(say) && age < life)
            {
                float a = Mathf.Clamp01((life - age) / 0.6f) * Mathf.Clamp01(age / 0.15f);
                var old = GUI.color; GUI.color = new Color(1f, 1f, 1f, a);
                if (big && !string.IsNullOrEmpty(sayTitle))
                {
                    float pop = 1f + 0.08f * Mathf.Exp(-age * 7f) * Mathf.Sin(age * 30f);
                    float w = 640f * pop, hh = 90f * pop;
                    var r = new Rect(W * 0.5f - w * 0.5f, 24f + 45f - hh * 0.5f, w, hh);   // at the top, clear of the bin and the work
                    Panel(r, 14f, a, new Color(Gold.r, Gold.g, Gold.b, 0.85f));
                    GUI.Label(new Rect(r.x, r.y + 8f, r.width, 20f), "DISCOVERED", gSub);
                    GUI.Label(new Rect(r.x, r.y + 24f, r.width, 40f), sayTitle, gFoundTitle);
                    GUI.Label(new Rect(r.x, r.y + 60f, r.width, 26f), say, gFoundBody);
                }
                else
                {
                    var sz = gSay.CalcSize(new GUIContent(say));
                    var r = new Rect(W * 0.5f - (sz.x + 48f) * 0.5f, H - 108f, sz.x + 48f, 42f);
                    Panel(r, 12f, a);
                    GUI.Label(r, say, gSay);
                }
                GUI.color = old;
            }
            var hr = new Rect(0f, H - 46f, W, 28f);
            GUI.Label(hr, "drag across to work  ·  drop on another to fit  ·  Space to try  ·  scroll to turn  ·  right click or the bin to put away  ·  Esc to " + leaveLabel.ToLowerInvariant(), gHint);
        }

        /// <summary>Testing: where the pointer is for the overlay (null: the real one).</summary>
        public Vector2? testMouse;

        /// <summary>"an axe", "a spear", "pebbles".</summary>
        static string A(string n) => n.EndsWith("s") && n != "twine" ? n : ("aeiou".IndexOf(n[0]) >= 0 ? "an " : "a ") + n;

        string Describe(Piece q)
        {
            if (q.tool != EvoCraft.Tool.Count) return A(EvoCraft.ToolNames[(int)q.tool]);
            string s;
            if (q.m == EvoCraft.Mat.Twig) s = q.wet == EvoCraft.Wet.Wet ? "a wet twig (bendy)" : q.wet == EvoCraft.Wet.Dry ? "a dry twig (stiff)" : "a twig";
            else if (q.m == EvoCraft.Mat.Trunk) s = q.stage == 0 ? "a log" : q.stage == 1 ? "a stripped log" : "a log, a plank split off";
            else s = EvoCraft.Names[(int)q.m];
            if (q.head != null) s += $" with {A(EvoCraft.Names[(int)q.head.m])}" + (q.bind != EvoCraft.Mat.Count ? $" bound with {EvoCraft.Names[(int)q.bind]}" : " (loose)");
            foreach (var c in q.ties)
                s += c.tieA == q && c.tieB == q ? $", {EvoCraft.Names[(int)c.m]} tied at both ends" : $", {EvoCraft.Names[(int)c.m]} tied on";
            if (q.chain != null && (q.tieA != null || q.tieB != null)) s += q.tieA != null && q.tieB != null ? ", both ends tied" : ", one end tied";
            return s;
        }

        // ------------------------------------------------------------ tests (EvoCraftShots)
        /// <summary>Testing: lay pieces out by hand and work them as a drag would (tool across target, n passes).</summary>
        public int TestSpawn(EvoCraft.Mat m, Vector3 at, float yaw = 0f, int stage = 0, EvoCraft.Wet wet = EvoCraft.Wet.Plain)
        {
            var q = Spawn(m, at, yaw, stage); q.wet = wet; Refresh(q); q.born = -10f; Pose(q, 0f, 0f);
            return pieces.Count - 1;
        }
        public void TestStroke(int tool, int target, int passes = 1) { for (int i = 0; i < passes && target < pieces.Count; i++) Stroke(pieces[tool], pieces[target]); }
        public void TestWet(int piece, bool wet)
        {
            var q = pieces[piece]; var was = q.p; q.p = wet ? BowlAt : TorchAt; WetDry(q, (wet ? WetSecs : DrySecs) + 0.1f); q.p = was;
        }
        /// <summary>Testing: drop a free piece on a handle's point (as letting go there would); false if it doesn't fit.</summary>
        public bool TestSnap(int part, int handle, EvoCraft.Point at)
        {
            var d = pieces[part]; var h = pieces[handle];
            if (d.chain != null && Tieable(h.m) && h.head == null)
            {   // a cord: its free end tied at that point
                bool first = d.tieA == null;
                if (!first && d.tieB != null) return false;
                float x = PointLocal(h.m, at).x;
                Tie(d, h, first, x);
                for (int k = 0; k < 30; k++) StepCord(d, 1f / 60f);
                return true;
            }
            d.p = h.p + Quaternion.Euler(0f, h.yaw, 0f) * PointLocal(h.m, at); d.p.y = 0f;
            FindSnap(d);
            if (snapTo != h) return false;
            Attach(d, h, snapAt, snapKind); snapTo = null;
            return true;
        }
        /// <summary>Testing: try a put-together thing at once; the tool it is (Count: it failed).</summary>
        /// <summary>Testing: pull cord c's middle to `to` (table space) and hold it there for a moment (bends what it's tied to).</summary>
        public void TestPull(int c, Vector3 to, int frames = 30)
        {
            var q = pieces[c]; drag = q; q.grab = q.chain.Length / 2; q.pull = to;
            for (int k = 0; k < frames; k++) { StepTies(1f / 60f); foreach (var p in pieces) StepCord(p, 1f / 60f); }
            foreach (var p in pieces) Pose(p, 1f / 60f, 100f);
        }
        /// <summary>Testing: frames of the table's own motion (ties, cords, poses) with nothing held.</summary>
        public void TestStep(int frames) { for (int k = 0; k < frames; k++) { StepTies(1f / 60f); foreach (var p in pieces) StepCord(p, 1f / 60f); } foreach (var p in pieces) Pose(p, 1f / 60f, 100f); }
        public void TestLetGo() { if (drag != null) drag.grab = -1; drag = null; }
        public float TestBend(int h) => pieces[h].k;
        public EvoCraft.Tool TestTry(int handle) { var h = pieces[handle]; Resolve(h); foreach (var q in pieces) if (q.flyT >= 0f) { q.p = q.flyTo; q.flyT = -1f; } return h.tool; }
        public int Count => pieces.Count;
        /// <summary>Testing: a ring from offset (from the bowl's middle) that started age seconds ago.</summary>
        public void TestRipple(Vector3 offset, float age) { Ripple(BowlAt + offset, 1f); int i = (ripNext + rip.Length - 1) % rip.Length; rip[i].z -= age; }
        /// <summary>Testing: the camera on a close-up of the torch (0) or the bowl (1), after TestFrame.</summary>
        public void TestLook(int what, float dist, float pitch, float yaw)
        {
            var target = what == 0 ? TorchAt + Vector3.up * (TorchTip - 0.05f) : what == 1 ? BowlAt + Vector3.up * WaterY : what == 2 ? BinAt : Vector3.zero;
            var dir = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
            cam.transform.localPosition = target - dir * dist;
            cam.transform.localRotation = Quaternion.LookRotation(dir, Vector3.up);
        }
        public void TestDrag(int piece, Vector3 at)
        {
            drag = pieces[piece];
            if (drag.chain != null) { if (drag.grab < 0) drag.grab = 0; drag.pull = at; if (!drag.Rigged) drag.p = at; }
            else drag.p = at;
        }
        public void TestDrop() { if (drag != null) drag.grab = -1; drag = null; }
        /// <summary>Testing: take hold of piece i at a point and drag that point along to `to` over `frames` frames (60 a
        /// second), then let go and let it slide for `slide` frames; returns how far it went on after being let go.</summary>
        public float TestThrow(int i, Vector3 holdAt, Vector3 to, int frames, int slide)
        {
            var q = pieces[i]; drag = q; Grab(q, holdAt);
            for (int f = 1; f <= frames; f++) { DragTo(q, Vector3.Lerp(holdAt, to, f / (float)frames), 1f / 60f); Pose(q, 1f / 60f, 100f); }
            var at = q.p; LetGo(q); drag = null;
            for (int f = 0; f < slide; f++) { Slide(q, 1f / 60f); StepTies(1f / 60f); foreach (var c in pieces) StepCord(c, 1f / 60f); }
            Pose(q, 1f / 60f, 100f);
            return (q.p - at).magnitude;
        }
        public float TestYaw(int i) => pieces[i].yaw;
        public Vector3 TestPos(int i) => pieces[i].p;
        /// <summary>Testing: run the cords' physics for a while (dt steps).</summary>
        public void TestSettle(int steps, float dt) { for (int k = 0; k < steps; k++) foreach (var q in pieces) StepCord(q, dt); }
        /// <summary>Testing: a cord's points (table space).</summary>
        public Vector3[] TestChain(int i) => pieces[i].chain;
        /// <summary>Testing: drop piece i in the bin (as letting go over it); true if it went.</summary>
        public bool TestBin(int i) { var q = pieces[i]; q.p = BinAt; if (!InBin(q.p)) return false; Remove(q); binBump = 1f; return true; }
        public string TestPieces() { var s = new System.Text.StringBuilder(); foreach (var q in pieces) if (q.parent == null) s.Append(Describe(q)).Append("; "); return s.ToString(); }
        public Camera Cam => cam;
        readonly List<GameObject> extras = new List<GameObject>();
        /// <summary>Testing: any part (the world's too) shown on the table, for comparing (cleared by TestClearParts / Exit).</summary>
        public void TestShowPart(string name, Vector3 at, float yaw, float scale = 1f)
        {
            var go = Obj(name, MeshOf(name, EvoParts.Own), root.transform);
            go.transform.localPosition = at + Vector3.up * FloorH(at);
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.one * scale;
            extras.Add(go);
        }
        /// <summary>Testing: run the effects for a while (steps of dt) and draw them.</summary>
        public void TestFx(int steps, float dt) { for (int k = 0; k < steps; k++) Ambient(dt); }
        public void TestStrikeFx(int tool, int target) { var a = pieces[tool]; var b = pieces[target]; StrikeFx(a, b, Vector3.Lerp(b.p, a.p, 0.35f), false); }
        public void TestDiscoverFx(int i) { fx?.Discover(pieces[i].p); foundAt = pieces[i].p; foundLightT = 0f; }
        public void TestSteam(Vector3 at, int n) { for (int k = 0; k < n; k++) fx?.Steam(at); }
        public void TestSplash(Vector3 at) { fx?.Splash(at, 12); }
        public void TestClearParts() { foreach (var g in extras) Kill(g); extras.Clear(); }
        /// <summary>Testing: remove every piece on the table.</summary>
        public void TestClear() { foreach (var q in pieces.ToArray()) Remove(q); fx?.Clear(); }
        /// <summary>Testing: hold piece i over a spot as a drag would, settled (risen into the flame if it's there).</summary>
        public void TestHold(int i, Vector3 at) { drag = pieces[i]; drag.p = at; for (int k = 0; k < 40; k++) Pose(drag, 1f / 30f, 100f); }
        /// <summary>Testing: a piece's place on the screen (GUI coordinates, y down) for pointing at it.</summary>
        public Vector2 TestScreenOf(int i, float W, float H)
        {
            var v = cam.WorldToViewportPoint(root.transform.TransformPoint(WorldOf(pieces[i]) + Vector3.up * 0.03f));
            return new Vector2(v.x * W, (1f - v.y) * H);
        }
        /// <summary>Testing: what's under the pointer for the overlay's tip (as Frame's hover would set it).</summary>
        public void TestHover(int i) { hover = i < 0 ? null : pieces[i]; }
        public void TestFrame() { aimedAspect = -1f; if (rimVersion != craft.version) LayRim(); Aim(cam.aspect); foreach (var q in pieces) { StepCord(q, 1f / 60f); Pose(q, 1f, 100f); } }
    }
}
