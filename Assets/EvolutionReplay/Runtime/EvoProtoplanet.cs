using UnityEngine;
using UnityEngine.Rendering;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The loader's planet: the world being made, watched as it forms. It starts as a ball of churning lava;
    /// once the build has decided the tectonic plates (PlanetWater.sketch) a crust cools over each plate, the plates
    /// drift into place with their seams still glowing, then settle and freeze; mountains rise where they pushed
    /// together, and the seas fill. Each stage plays only once the build has reached it, and for at least its own
    /// time, so it reads the same whether the build is quick or slow.
    /// Drawn into a texture (Texture) that the loader puts on screen; Tick it once a frame.</summary>
    public sealed class EvoProtoplanet : System.IDisposable
    {
        // how long each stage takes on screen (seconds)
        public float settleSecs = 7f, riseSecs = 3f, seaSecs = 3.5f, riverSecs = 3f;
        const float DriftMax = 0.45f;               // how far back along their drift the plates start (unit sphere)
        static readonly float Exag = 0.6f / (float)SimPlanet.R;   // ground height (world units) to sphere radius
        const float TanHalf = 0.36f, CamDist = 4f;
        /// <summary>The planet's radius as a share of half the texture's width.</summary>
        public static readonly float PlanetShare = 1f / Mathf.Sqrt(CamDist * CamDist - 1f) / TanHalf;

        readonly Material mat;
        readonly Mesh mesh, halo;
        Mesh rivers;                                // ribbons along the rivers' lines (uv.x: how far down its river, 0..1 of the longest)
        readonly CommandBuffer cb = new CommandBuffer { name = "Evo Protoplanet" };
        RenderTexture rt;
        public Texture Texture => rt;

        readonly Vector3[] dir, pos;
        readonly int[] cell;
        readonly Color32[] col;
        readonly Vector2[] uv;
        readonly int[] owner, second; readonly float[] margin;
        bool ownersFixed;
        PlanetWater.Sketch sk;
        float tPlates = -1f, tRelief = -1f, tSeas = -1f, tRivers = -1f, born = -1f;
        Color[] plateCol;
        bool still;                                 // formed and drawn as formed: the mesh no longer changes

        public bool Formed { get; private set; }
        public string Caption { get; private set; } = "A world of molten rock";

        public EvoProtoplanet(Shader shader)
        {
            mat = new Material(shader) { name = "Evo Protoplanet", hideFlags = HideFlags.HideAndDontSave };
            var ico = Prim.Icosphere(6);
            int n = ico.v.Length;
            dir = ico.v; pos = (Vector3[])ico.v.Clone();
            cell = new int[n]; col = new Color32[n]; uv = new Vector2[n];
            owner = new int[n]; second = new int[n]; margin = new float[n];
            double R = SimPlanet.R;
            for (int i = 0; i < n; i++) cell[i] = SimPlanet.CellOf(dir[i].x * R, dir[i].y * R, dir[i].z * R, PlanetWater.NW);
            var lava = new Color32(255, 255, 255, 255);
            for (int i = 0; i < n; i++) col[i] = lava;
            mesh = new Mesh { name = "Evo Protoplanet", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            mesh.vertices = pos; mesh.normals = ico.n; mesh.colors32 = col; mesh.uv = uv; mesh.triangles = ico.t;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 3f);
            halo = new Mesh { name = "Evo Protoplanet halo", hideFlags = HideFlags.HideAndDontSave };
            const float hs = 1.45f;
            halo.vertices = new[] { new Vector3(-hs, -hs, 0), new Vector3(hs, -hs, 0), new Vector3(hs, hs, 0), new Vector3(-hs, hs, 0) };
            halo.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            halo.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            halo.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
        }

        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        static float EaseOut(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x) * (1f - x); }
        static Color P(int i) => EvoPalette.Get(i).linear;

        /// <summary>Move the forming on to now and draw it (sketch: the build's latest; null before the plates are
        /// decided). radiusPx: how big the planet is on screen, for the texture's size.</summary>
        public void Tick(PlanetWater.Sketch latest, float radiusPx) => Tick(latest, radiusPx, Time.realtimeSinceStartup);

        /// <summary>Tick at a given time (seconds; the shot tool steps through the forming with it).</summary>
        public void Tick(PlanetWater.Sketch latest, float radiusPx, float now)
        {
            if (born < 0f) born = now;
            if (latest != null)
            {
                if (sk == null || latest.stage != sk.stage) Take(latest, now);
            }
            float t = now - born;

            // ---- where each stage is (0..1)
            float tp = tPlates < 0f ? -1f : now - tPlates;
            float settle = tp < 0f ? 0f : EaseOut(tp / settleSecs);
            float back = DriftMax * (1f - settle);
            float cool = tp < 0f ? 0f : Mathf.Clamp01((tp - 0.4f) / 2.5f);
            float seam = Mathf.Lerp(0.03f, 0.008f, settle);              // the glowing seams narrow as the plates settle
            float seamFreeze = tp < 0f ? 0f : Smooth((tp - settleSecs * 0.75f) / 3f);
            float riseAt = tRelief < 0f ? float.MaxValue : Mathf.Max(tRelief, tPlates + settleSecs * 0.6f);
            float rise = Smooth((now - riseAt) / riseSecs);
            float seaAt = tSeas < 0f ? float.MaxValue : Mathf.Max(tSeas, riseAt + riseSecs * 0.7f);
            float sea = EaseOut((now - seaAt) / seaSecs);
            float green = Smooth((now - seaAt - 1f) / seaSecs);
            float riverAt = tRivers < 0f ? float.MaxValue : Mathf.Max(tRivers, seaAt + seaSecs * 0.6f);
            float flow = Mathf.Clamp01((now - riverAt) / riverSecs);       // the water's front, spring to sea
            bool formed = sk != null && sk.stage >= PlanetWater.Sketch.Done && now > riverAt + riverSecs + 1f;

            Caption = tp < 0f ? "A world of molten rock"
                    : cool < 0.9f ? "The crust cools and cracks into plates"
                    : settle < 0.97f ? "The plates drift and jostle"
                    : rise <= 0f ? "The plates settle"
                    : rise < 1f ? "Mountains rise where the plates collide"
                    : sea < 1f || flow <= 0f ? "Rain fills the ocean basins"
                    : flow < 1f ? "Rivers find their way to the sea"
                    : "A new world";

            if (!still) Shape(back, cool, seam, seamFreeze, rise, sea, green, flow);
            if (formed && !Formed) { Formed = true; }
            if (Formed && sea >= 1f && green >= 1f && flow >= 1f) still = true;

            // ---- the air: an orange glow off the lava, steam as it cools, blue once the seas are in
            var air = Color.Lerp(P(16), P(8), cool * 0.8f);
            air = Color.Lerp(air, P(47), sea);
            air.a = Mathf.Lerp(0.85f, 0.6f, cool);
            mat.SetColor("_Atmos", air);
            mat.SetFloat("_T", t);
            mat.SetFloat("_Lava", 1f - rise);
            mat.SetFloat("_RiverT", flow * 1.04f);               // (a little past the end: the mouths fill in too)
            Draw(radiusPx, t);
        }

        void Take(PlanetWater.Sketch s, float now)
        {
            if (s.stage >= PlanetWater.Sketch.Plates && tPlates < 0f)
            {
                tPlates = now;
                plateCol = new Color[s.nPlates];
                var rng = new System.Random(s.nPlates * 7919 + (int)(s.centres[0] * 1e4f));
                for (int k = 0; k < s.nPlates; k++)
                {
                    float v = (float)rng.NextDouble();
                    plateCol[k] = s.oceanic[k] ? Color.Lerp(P(1), P(34), v * 0.6f)                          // dark basalt sea floor
                                               : Color.Lerp(Color.Lerp(P(2), P(6), v), P(3), 0.25f * (float)rng.NextDouble());   // paler continental rock
                }
            }
            if (s.stage >= PlanetWater.Sketch.Relief && tRelief < 0f) tRelief = now;
            if (s.stage >= PlanetWater.Sketch.Seas && tSeas < 0f) tSeas = now;
            if (s.stage >= PlanetWater.Sketch.Done && tRivers < 0f && s.riverPts != null) { tRivers = now; rivers = RiverMesh(s); }
            sk = s;
        }

        /// <summary>The rivers as flat ribbons on the ground (widened to read from space), each point's uv.x how far it is
        /// down its river as a share of the longest river, so one front runs down them all at the same speed.</summary>
        static Mesh RiverMesh(PlanetWater.Sketch s)
        {
            var v = new System.Collections.Generic.List<Vector3>(); var nn = new System.Collections.Generic.List<Vector3>();
            var uvs = new System.Collections.Generic.List<Vector2>(); var t = new System.Collections.Generic.List<int>();
            var cl = new System.Collections.Generic.List<Color32>();
            float R = (float)SimPlanet.R, longest = 1e-4f;
            var lens = new float[s.riverPts.Length][];
            for (int q = 0; q < s.riverPts.Length; q++)
            {
                var pts = s.riverPts[q]; int m = pts.Length / 3; var L = lens[q] = new float[m];
                for (int i = 1; i < m; i++)
                {
                    float dx = pts[i * 3] - pts[i * 3 - 3], dy = pts[i * 3 + 1] - pts[i * 3 - 2], dz = pts[i * 3 + 2] - pts[i * 3 - 1];
                    L[i] = L[i - 1] + Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                }
                if (m > 0) longest = Mathf.Max(longest, L[m - 1]);
            }
            Color32 wc = P(40);
            for (int q = 0; q < s.riverPts.Length; q++)
            {
                var P3 = s.riverPts[q]; var W = s.riverWidth[q]; int m = P3.Length / 3;
                if (m < 2) continue;
                int b0 = v.Count;
                for (int i = 0; i < m; i++)
                {
                    var p = new Vector3(P3[i * 3], P3[i * 3 + 1], P3[i * 3 + 2]);
                    int a = Mathf.Max(0, i - 1), b = Mathf.Min(m - 1, i + 1);
                    var tan = new Vector3(P3[b * 3] - P3[a * 3], P3[b * 3 + 1] - P3[a * 3 + 1], P3[b * 3 + 2] - P3[a * 3 + 2]);
                    var side = Vector3.Cross(p, tan).normalized * (W[i] / R * 1.4f + 0.0022f);
                    float e = s.height[SimPlanet.CellOf(p.x * R, p.y * R, p.z * R, s.nw)];
                    var up = p * (1f + Mathf.Max(e, 0f) * Exag + 0.002f);
                    v.Add(up - side); v.Add(up + side); nn.Add(p); nn.Add(p);
                    float along = lens[q][i] / longest;
                    uvs.Add(new Vector2(along, 0f)); uvs.Add(new Vector2(along, 1f)); cl.Add(wc); cl.Add(wc);
                    if (i > 0) { int k = b0 + i * 2; t.AddRange(new[] { k - 2, k - 1, k, k, k - 1, k + 1 }); }
                }
            }
            var mesh = new Mesh { name = "Evo Protoplanet rivers", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(v); mesh.SetNormals(nn); mesh.SetUVs(0, uvs); mesh.SetColors(cl); mesh.SetTriangles(t, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 3f);
            return mesh;
        }

        void Shape(float back, float cool, float seam, float seamFreeze, float rise, float sea, float green, float flow)
        {
            var s = sk;
            int n = dir.Length;
            bool plates = s != null;
            bool recompute = plates && (!ownersFixed || back > 1e-4f);
            float[] h = s?.height; bool[] wet = s?.sea; float[] lake = s?.lakeLevel;
            float level = Mathf.Lerp(-16f, 0f, sea);
            Color rockLo = P(34), rockMid = P(20), rockHi = P(6), rockTop = P(7);
            Color lifeLo = P(36), lifeMid = P(37), lifeHi = P(6), snow = P(8);
            Color deep = Color.Lerp(P(39), P(44), 0.45f), shallow = P(39), coast = P(40);
            System.Threading.Tasks.Parallel.For(0, n, i =>
            {
                var d = dir[i];
                float heat = 1f, disp = 0f, water = 0f, edge = 0f;
                Color c = Color.white;
                if (plates)
                {
                    if (recompute) { owner[i] = s.Owner(d.x, d.y, d.z, cell[i], back, out second[i], out margin[i]); }
                    int o = owner[i];
                    float inner = Smooth((margin[i] - seam) / (seam * 1.5f));
                    float pr = s.pair[o * s.nPlates + second[i]];
                    float freeze = seamFreeze * (pr < 0f ? 0.75f : 1f);        // spreading seams stay open a little longer
                    float crust = cool * Mathf.Lerp(inner, 1f, freeze);
                    heat = (1f - crust) * (1f - rise);
                    edge = (1f - Smooth((margin[i] - seam) / (seam * 6f))) * (1f - rise);    // crust charred along the seams
                    c = plateCol[o];
                    if (h != null && rise > 0f)
                    {
                        float e = h[cell[i]];
                        Color rock = e < 0f ? rockLo : e < 8f ? Color.Lerp(rockMid, rockHi, e / 8f) : Color.Lerp(rockHi, rockTop, Mathf.Clamp01((e - 8f) / 20f));
                        c = Color.Lerp(c, rock, rise);
                        if (green > 0f && e >= 0f)
                        {
                            Color life = e < 6f ? Color.Lerp(lifeLo, lifeMid, e / 6f) : e < 18f ? Color.Lerp(lifeMid, lifeHi, (e - 6f) / 12f) : Color.Lerp(lifeHi, snow, Mathf.Clamp01((e - 26f) / 6f));
                            c = Color.Lerp(c, life, green);
                        }
                        disp = e * Exag * rise;
                        if (wet != null && sea > 0f && wet[cell[i]] && e < level)
                        {
                            float depth = level - e;
                            c = depth > 6f ? Color.Lerp(shallow, deep, Mathf.Clamp01((depth - 6f) / 8f)) : Color.Lerp(coast, shallow, depth / 6f);
                            disp = level * Exag * rise; water = 1f;
                        }
                        else if (lake != null && flow > 0f && !float.IsNaN(lake[cell[i]]))
                        {   // the lakes fill as the rivers reach them, the deepest hollows first
                            float lv = lake[cell[i]], fill = lv - 10f * (1f - Smooth(flow * 1.3f));
                            if (e < fill)
                            {
                                float depth = fill - e;
                                c = Color.Lerp(coast, shallow, Mathf.Clamp01(depth / 5f));
                                disp = fill * Exag; water = 1f;
                            }
                        }
                    }
                }
                pos[i] = d * (1f + disp);
                col[i] = new Color(c.r, c.g, c.b, heat);
                uv[i] = new Vector2(water, edge);
            });
            if (plates && back <= 1e-4f) ownersFixed = true;
            mesh.vertices = pos; mesh.colors32 = col; mesh.uv = uv;
            if (rise > 0f) mesh.RecalculateNormals();
        }

        void Draw(float radiusPx, float t)
        {
            int size = Mathf.Clamp(Mathf.RoundToInt(2f * radiusPx / PlanetShare), 128, 2048);
            if (rt == null || Mathf.Abs(rt.width - size) > size * 0.15f)
            {
                if (rt != null) { rt.Release(); Kill(rt); }
                rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Evo Protoplanet", antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
                rt.Create();
            }
            var view = Matrix4x4.Translate(new Vector3(0f, 0f, -CamDist));         // looking down -z at the origin
            var proj = Matrix4x4.Perspective(2f * Mathf.Atan(TanHalf) * Mathf.Rad2Deg, 1f, 0.5f, 10f);
            var model = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 23f) * Quaternion.Euler(12f, -t * 7f, 0f));
            mat.SetVector("_Sun", new Vector3(-0.62f, 0.45f, 0.64f).normalized);
            mat.SetVector("_CamPos", new Vector3(0f, 0f, CamDist));
            cb.Clear();
            cb.SetRenderTarget(rt);
            cb.ClearRenderTarget(true, true, Color.clear);
            cb.SetViewProjectionMatrices(view, proj);
            cb.DrawMesh(halo, Matrix4x4.identity, mat, 0, 1);
            cb.DrawMesh(mesh, model, mat, 0, 0);
            if (rivers != null) cb.DrawMesh(rivers, model, mat, 0, 2);
            Graphics.ExecuteCommandBuffer(cb);
        }

        /// <summary>Put it on screen centred at (cx, cy) with the planet radius r pixels (IMGUI, Repaint).</summary>
        public void DrawGUI(float cx, float cy, float r, float alpha = 1f)
        {
            if (rt == null || Event.current.type != EventType.Repaint) return;
            float half = r / PlanetShare;
            var prev = GUI.color; GUI.color = new Color(1, 1, 1, alpha);
            GUI.DrawTexture(new Rect(cx - half, cy - half, 2 * half, 2 * half), rt, ScaleMode.StretchToFill, true);
            GUI.color = prev;
        }

        public void Dispose()
        {
            cb.Release();
            if (rt != null) { rt.Release(); Kill(rt); rt = null; }
            Kill(mesh); Kill(halo); Kill(mat);
            if (rivers != null) Kill(rivers);
        }

        static void Kill(Object o) { if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); }
    }
}
