using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Fire on the planet (SimRun.Fire.cs). The burning itself is in the shaders (EvoBurn.hlsl): this keeps the burn
    /// map they read (flames now, char fading, lava, the craters' lava floors), and draws what stands above the ground from
    /// Resources/EvoModels/EvoFire.glb (object-gen models/evo/fire.py): smoke over the fire, and over each volcano a wisp
    /// of smoke or, erupting, a tall plume and glowing bombs. The volcano's cone and crater are part of the ground
    /// (SimRun.ShapeVolcanoes). Flames and lava light their surroundings (EvoCreatures.AddGlow).
    ///
    /// The fire comes from the replay (ReplayData.fire, the frames of fire.bin) or, in live play, straight from the run
    /// (SimRun.FireCells). Only what is near the camera is drawn; cell positions are worked out once and kept.</summary>
    public sealed class EvoFire
    {
        readonly ReplayData data;
        readonly EvoWorld world;
        readonly EvoParts parts;
        readonly RenderParams rpFx, rpSolid;
        sealed class Lod
        {
            public Mesh near, far;
            public Mesh Pick(bool close) => close ? near : far;
        }
        readonly Lod smoke, ember, flame;
        readonly int NW;

        /// <summary>Flames, lava and scars beyond this aren't drawn; within closeDist the detailed meshes are used.</summary>
        public float maxDist = 260f, closeDist = 45f, scarDist = 180f, volcanoDist = 2000f;
        /// <summary>How long (ticks) burnt ground and cooled lava stay visible after the fire has passed.</summary>
        public float ashLife = 2500f, crustLife = 9000f;
        public int drawn;
        /// <summary>The player's hearth (EvoNests draws its stones): where, and how strongly it burns (0: cold / none).</summary>
        public Vector3 hearthP; public float hearthLit;

        // what burns now (rebuilt each frame from the replay or the run)
        readonly List<int> now = new List<int>(1024);
        int eruptMask;
        int[] vents = new int[0], crater = new int[0];
        // burnt ground: the last tick each cell was seen burning, and whether lava (rebuilt on a jump in a replay)
        struct Scar { public float t; public bool lava; public int seen; }
        readonly Dictionary<int, Scar> scars = new Dictionary<int, Scar>();
        readonly List<int> scarDrop = new List<int>();
        int lastFrame = -2; float lastTick = float.NegativeInfinity; int stamp;
        // cell centres on the ground (Unity space), worked out when first needed
        readonly Dictionary<int, Vector3> cellPos = new Dictionary<int, Vector3>();
        /// <summary>The ground moved (the player reshaped it, or it was rebuilt): the cell positions are worked out again.</summary>
        public void GroundMoved() => cellPos.Clear();

        readonly Dictionary<Mesh, List<Matrix4x4>> fx = new Dictionary<Mesh, List<Matrix4x4>>(), solid = new Dictionary<Mesh, List<Matrix4x4>>();
        readonly Matrix4x4[] chunk = new Matrix4x4[1023];
        static readonly Color FlameLight = EvoPalette.Get(16), LavaLight = EvoPalette.Get(12);

        public EvoFire(ReplayData data, EvoWorld world, Material mat, EvoParts parts)
        {
            this.data = data; this.world = world; this.parts = parts;
            NW = data.fire != null && data.fire.NW > 0 ? data.fire.NW : PlanetWater.NW;
            mat = new Material(mat) { name = "Evo Fire", enableInstancing = true };
            mat.SetFloat("_NoBurn", 1f);                    // smoke and bombs hang over burning cells: keep their own look
            mat.DisableKeyword("_EVO_SNOW");                // (no snow settles on a lava bomb)
            var bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            rpFx = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, worldBounds = bounds };
            rpSolid = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true, worldBounds = bounds };
            smoke = Pair("Fire_Smoke"); ember = Pair("Fire_Ember"); flame = Pair("Fire_Flame");
            burnTex = new Texture2D(3 * NW, 2 * NW, TextureFormat.RGBA32, false, true)
                { name = "Evo Burn Map", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            burnPx = new byte[3 * NW * 2 * NW * 4];
            burnTex.SetPixelData(burnPx, 0); burnTex.Apply(false);
            Shader.SetGlobalTexture(BurnMapId, burnTex);
            Shader.SetGlobalFloat(BurnNId, NW);
            Shader.SetGlobalFloat(BurnOnId, 0f);
            int[] cols = { 0, 2, 1, 12, 16, 18 };          // char, ash, lava rock, flame red, orange, yellow
            var v = new Vector4[cols.Length];
            for (int i = 0; i < cols.Length; i++) { var c = EvoPalette.Get(cols[i]).linear; v[i] = new Vector4(c.r, c.g, c.b, 1); }
            Shader.SetGlobalVectorArray(BurnColsId, v);
        }

        /// <summary>The model file holds the fire parts (an older build may not).</summary>
        public bool Ready => smoke.near != null;

        // ------------------------------------------------------------ the burn map (EvoBurn.hlsl)
        static readonly int BurnMapId = Shader.PropertyToID("_EvoBurnMap"), BurnNId = Shader.PropertyToID("_EvoBurnN"),
                            BurnOnId = Shader.PropertyToID("_EvoBurnOn"), BurnColsId = Shader.PropertyToID("_EvoBurnCols");
        readonly Texture2D burnTex;
        readonly byte[] burnPx;
        readonly List<int> burnSet = new List<int>(4096);   // texels written last time (cleared before the next)
        float burnTick = float.NegativeInfinity; int burnNowHash;

        int Texel(int c)
        {
            int nn = NW * NW, f = c / nn, r = c - f * nn, i = r / NW, j = r - i * NW;
            return ((f / 3) * NW + i) * 3 * NW + (f % 3) * NW + j;
        }

        void Put(int c, byte r, byte g, byte b, byte a)
        {
            int o = Texel(c) * 4;
            if (burnPx[o] == 0 && burnPx[o + 1] == 0 && burnPx[o + 2] == 0 && burnPx[o + 3] == 0) burnSet.Add(o);
            burnPx[o] = (byte)Mathf.Max(burnPx[o], r); burnPx[o + 1] = (byte)Mathf.Max(burnPx[o + 1], g);
            burnPx[o + 2] = (byte)Mathf.Max(burnPx[o + 2], b); burnPx[o + 3] = (byte)Mathf.Max(burnPx[o + 3], a);
        }

        /// <summary>Rewrites the burn map when the fire has moved on (or the char has faded a step): burning cells
        /// flame (and are half charred), burnt ones charred, fading over ashLife (cooled lava: grey rock, crustLife),
        /// lava molten; volcano craters always hold lava.</summary>
        void UploadBurn(float tick)
        {
            int h = now.Count;
            foreach (int code in now) h = h * 31 + code;
            if (h == burnNowHash && Mathf.Abs(tick - burnTick) < 15f) return;
            burnNowHash = h; burnTick = tick;
            foreach (int o in burnSet) { burnPx[o] = 0; burnPx[o + 1] = 0; burnPx[o + 2] = 0; burnPx[o + 3] = 0; }
            burnSet.Clear();
            foreach (var kv in scars)
            {
                var s = kv.Value;
                float u = Mathf.Clamp01((tick - s.t) / (s.lava ? crustLife : ashLife));
                float k = 1f - u * u;                                   // stays black a while, then grows back
                Put(kv.Key, 0, (byte)(255 * k), 0, s.lava ? (byte)(255 * k) : (byte)0);
            }
            foreach (int code in now)
            {
                int c = code >> 2, lv = code & 3;
                if (lv == SimKernel.FIRE_LAVA) Put(c, 0, 255, 255, 255);
                else Put(c, lv == SimKernel.FIRE_WOOD ? (byte)255 : (byte)215, 100, 0, 0);   // (grass still stands while it burns)
            }
            foreach (int c in vents) Put(c, 0, 255, 255, 255);
            foreach (int c in crater) Put(c, 0, 255, 255, 255);    // the crater floors (the bowl itself is in the ground)
            burnTex.SetPixelData(burnPx, 0);
            burnTex.Apply(false);
            Shader.SetGlobalFloat(BurnOnId, burnSet.Count > 0 ? 1f : 0f);
        }

        Lod Pair(string name)
        {
            var n = PartMesh(name); var f = PartMesh(name + "_Far");
            return new Lod { near = n ?? f, far = f ?? n };
        }

        Mesh PartMesh(string name)
        {
            var p = parts.Get(name);
            if (p == null) return null;
            var mb = new EvoWorld.MeshBuilder { contact = 0.45f, topLift = 0.12f };
            mb.AddPart(p, Matrix4x4.identity, EvoParts.Own, new System.Random(name.Length), 0f);
            return mb.ToMesh(name);
        }

        static float H(int i, int k) { unchecked { uint x = (uint)(i * 747796405 + k * 2891336453u); x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; return (x & 0xffffff) / 16777216f; } }

        /// <summary>The centre of water-grid cell c on the ground.</summary>
        Vector3 CellPos(int c)
        {
            if (cellPos.TryGetValue(c, out var p)) return p;
            if (cellPos.Count > 250000) cellPos.Clear();
            int nn = NW * NW, f = c / nn, r = c - f * nn, i = r / NW, j = r - i * NW;
            SimPlanet.CellDir(f, i + 0.5, j + 0.5, NW, out double x, out double y, out double z);
            var u = EvoPlanet.ToUnity(new Vector3((float)x, (float)y, (float)z));
            p = u * (world.BaseR + world.HeightP(u * world.BaseR));
            cellPos[c] = p;
            return p;
        }

        // ------------------------------------------------------------ fire you can take (a lit stick)
        /// <summary>Is anything burning (grass, wood or lava, a volcano's crater too) within r of a point? As drawn this
        /// frame.</summary>
        // the small fires (a lit stick, the hearth) are drawn by the Evolution/Flame shader on an upright quad
        Material flameMat; Mesh flameQuad; RenderParams rpFlame;
        Vector3 camAt;
        MaterialPropertyBlock flameProps;
        static readonly int SeedId = Shader.PropertyToID("_Seed");                                  // the camera, as of this frame's Draw (the quads face it)

        /// <summary>Set by the director: the shader the small fires are drawn with.</summary>
        public void SetFlameShader(Shader sh)
        {
            if (sh == null) return;
            flameMat = new Material(sh) { name = "Evo Flame", enableInstancing = true };
            rpFlame = new RenderParams(flameMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                                   worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            flameQuad = new Mesh { name = "Evo Flame Quad" };
            // the box the flame is marched through (Evolution/Flame): x,z -0.5..0.5, y 0..1, faces outward
            var vs = new List<Vector3>(); var tri = new List<int>();
            for (int c = 0; c < 8; c++) vs.Add(new Vector3((c & 1) == 0 ? -0.5f : 0.5f, (c & 2) == 0 ? 0f : 1f, (c & 4) == 0 ? -0.5f : 0.5f));
            int[] quads = { 0, 2, 3, 1,  4, 5, 7, 6,  0, 4, 6, 2,  1, 3, 7, 5,  0, 1, 5, 4,  2, 6, 7, 3 };   // -z +z -x +x -y +y
            for (int f = 0; f < 24; f += 4) tri.AddRange(new[] { quads[f], quads[f + 1], quads[f + 2], quads[f], quads[f + 2], quads[f + 3] });
            flameQuad.SetVertices(vs);
            flameQuad.SetTriangles(tri, 0);
            flameQuad.bounds = new Bounds(new Vector3(0, 0.5f, 0), Vector3.one * 2f);
        }

        // the volcanoes' plumes (Evolution/Plume): a volume marched through a box over each vent
        Material plumeMat; RenderParams rpPlume; MaterialPropertyBlock plumeProps;
        float[] eruptK = new float[0]; float plumeTick = float.NegativeInfinity;                   // each volcano's eruption, eased in and out (0 steam .. 1 a full column)
        static readonly int EruptId = Shader.PropertyToID("_Erupt"), WindId = Shader.PropertyToID("_Wind"),
                            VentsId = Shader.PropertyToID("_EvoVents"), VentNId = Shader.PropertyToID("_EvoVentN");
        public const int MaxVents = 8;
        readonly Vector4[] ventsGpu = new Vector4[MaxVents];

        /// <summary>Set by the director: the shader the volcanoes' plumes are drawn with.</summary>
        public void SetPlumeShader(Shader sh)
        {
            if (sh == null) return;
            plumeMat = new Material(sh) { name = "Evo Plume" };
            rpPlume = new RenderParams(plumeMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                                   worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            plumeProps = new MaterialPropertyBlock();
        }

        /// <summary>Half a fire cell's width (metres): a burning cell's middle to its edge.</summary>
        public float CellHalf => world.BaseR * Mathf.PI / 2f / NW * 0.5f;

        public bool NearFire(Vector3 at, float r, out bool lava)
        {
            lava = false;
            float r2 = r * r;
            foreach (int code in now)
            {
                var p = CellPos(code >> 2);
                if ((p - at).sqrMagnitude > r2) continue;
                lava = (code & 3) == SimKernel.FIRE_LAVA;
                return true;
            }
            return false;
        }

        /// <summary>A flame on the end of a held stick: tip is where it burns (world), up the way it rises, size its height;
        /// strength 0..1 (it dies down as the stick burns out). Its soot and embers are the shader's; its light falls on what's around.</summary>
        public void Torch(Vector3 tip, Vector3 up, float size, float strength, EvoCreatures creatures, float seed = 0f)
        {
            if (strength <= 0f) return;
            float t = Time.time;
            float flick = 0.95f + 0.03f * Mathf.Sin(t * 1.9f) + 0.02f * Mathf.Sin(t * 3.7f + 1.3f);
            float h = size * (0.4f + 0.6f * strength) * flick;
            var spin = Quaternion.AngleAxis(t * 70f, up) * Quaternion.FromToRotation(Vector3.up, up);
            if (flameQuad != null)
            {   // upright on a fixed heading (never turned to the camera: the flame inside is a volume, and turning it
                // would change its shape as you move), at a steady size (the shader does all the movement)
                var face = Quaternion.FromToRotation(Vector3.up, up);
                float hs = size * (0.4f + 0.6f * strength);
                flameProps ??= new MaterialPropertyBlock();
                flameProps.SetFloat(SeedId, seed);
                var rpf = rpFlame; rpf.matProps = flameProps;
                // the flame fills the lower ~65% of its box; above it the shader's soot and embers
                Graphics.RenderMesh(rpf, flameQuad, 0, Matrix4x4.TRS(tip - up * (0.05f * hs), face, new Vector3(hs * 1.1f, hs * 1.55f, hs * 1.1f)));
            }
            else if ((flame.near ?? ember.near) is Mesh mesh)                    // no shader: the old mesh flame
                Graphics.RenderMesh(rpFx, mesh, 0, Matrix4x4.TRS(tip - up * (0.1f * h), spin, new Vector3(h * 0.8f, h, h * 0.8f)));
            creatures?.AddGlow(tip + up * (0.4f * h), 3f + 3f * strength, FlameLight * (1.3f * strength * flick), 0.8f);
        }

        // ------------------------------------------------------------ what burns now
        /// <summary>Live play: the fire as the run last published it.</summary>
        void FromRun(SimRun run, float tick)
        {
            now.Clear();
            var cells = run.FireCells;
            for (int q = 0; q < run.FireN && q < cells.Length; q++) now.Add(cells[q]);
            eruptMask = run.FireErupting;
            vents = run.VolcanoVents ?? vents;
            crater = run.CraterCells ?? crater;
            if (tick < lastTick - 1f) scars.Clear();
            Remember(tick);
            lastTick = tick;
        }

        /// <summary>A replay: the frame at tick; scars from the frames since the last one drawn (rebuilt on a jump).</summary>
        void FromTrack(ReplayData.FireTrack tr, float tick)
        {
            now.Clear(); eruptMask = 0;
            vents = tr.vents; crater = tr.crater;
            int f = tr.FrameAt(tick);
            // the last frame at or before tick even if the fire went out since (for the scars)
            int lo = 0, hi = tr.Frames;
            while (lo < hi) { int m = (lo + hi) >> 1; if (tr.ticks[m] <= tick) lo = m + 1; else hi = m; }
            int upTo = lo - 1;
            bool jump = tick < lastTick - 1f || tick - lastTick > 600f || upTo < lastFrame;
            if (jump)
            {
                scars.Clear();
                float from = tick - Mathf.Max(ashLife, crustLife);
                int s = upTo;
                while (s > 0 && tr.ticks[s - 1] >= from) s--;
                lastFrame = s - 1;
            }
            for (int g = Mathf.Max(0, lastFrame + 1); g <= upTo; g++)
                for (int q = 0; q < tr.count[g]; q++) Mark(tr.cells[tr.start[g] + q], tr.ticks[g]);
            lastFrame = upTo; lastTick = tick;
            if (f < 0) return;
            eruptMask = tr.erupt[f];
            for (int q = 0; q < tr.count[f]; q++) now.Add(tr.cells[tr.start[f] + q]);
        }

        void Mark(int code, float t)
        {
            int c = code >> 2;
            bool lv = (code & 3) == SimKernel.FIRE_LAVA;
            scars.TryGetValue(c, out var s);
            s.t = Mathf.Max(s.t, t); s.lava |= lv;
            scars[c] = s;
        }

        void Remember(float tick) { foreach (int code in now) Mark(code, tick); }

        // ------------------------------------------------------------ drawing
        void Add(Dictionary<Mesh, List<Matrix4x4>> to, Mesh m, in Matrix4x4 mx)
        {
            if (m == null) return;
            if (!to.TryGetValue(m, out var l)) to[m] = l = new List<Matrix4x4>(256);
            l.Add(mx);
        }

        static Quaternion Upright(Vector3 at, float yaw) => EvoPlanet.FrameRotation(at) * Quaternion.Euler(0, yaw, 0);

        /// <summary>Draw the fire round the camera. run: live play's run (null: the replay's frames). creatures: for the
        /// glow lights (call before it draws).</summary>
        public void Draw(float tick, Vector3 camPos, SimRun run, EvoCreatures creatures)
        {
            drawn = 0;
            camAt = camPos;
            if (!Ready || !data.IsPlanet) return;
            if (run != null) FromRun(run, tick);
            else if (data.fire != null) FromTrack(data.fire, tick);
            else return;
            foreach (var l in fx.Values) l.Clear();
            foreach (var l in solid.Values) l.Clear();
            stamp++;
            float time = Time.time, md2 = maxDist * maxDist, cd2 = closeDist * closeDist;

            // burning cells: smoke over them, and their light (the flames themselves are in the shaders: EvoBurn.hlsl)
            foreach (int code in now)
            {
                int c = code >> 2, lv = code & 3;
                if (scars.TryGetValue(c, out var sc)) { sc.seen = stamp; scars[c] = sc; }
                var p = CellPos(c);
                float d2 = (p - camPos).sqrMagnitude;
                if (d2 > md2 || !EvoCull.Visible(p, 8f, false)) continue;
                bool close = d2 < cd2;
                var up = p.normalized;
                float h1 = H(c, 1), h3 = H(c, 3);
                if (lv == SimKernel.FIRE_LAVA)
                {
                    if (h3 < 0.2f) Smoke(p, up, c, time, 3, 6f, 1.2f, close);
                    if (creatures != null && d2 < 90f * 90f)
                        creatures.AddGlow(p + up * 0.6f, 5f, LavaLight * (1.1f + 0.15f * Mathf.Sin(time * 1.3f + h1 * 6f)), 0.8f);
                    drawn++;
                    continue;
                }
                bool wood = lv == SimKernel.FIRE_WOOD;
                if (wood || h3 < 0.35f) Smoke(p + up * 0.5f, up, c, time, wood ? 4 : 3, wood ? 16f : 8f, wood ? 2f : 1.3f, close);
                if (creatures != null && d2 < 90f * 90f)
                {
                    float f = (wood ? 1.8f : 1.2f) * (0.85f + 0.15f * Mathf.Sin(time * 11f + c));
                    creatures.AddGlow(p + up * 1.2f, wood ? 8f : 5.5f, FlameLight * f, 0.7f);
                }
                drawn++;
            }
            // the burn map the shaders read: flames now, char and cooled lava fading
            scarDrop.Clear();
            foreach (var kv in scars) if (tick - kv.Value.t > (kv.Value.lava ? crustLife : ashLife)) scarDrop.Add(kv.Key);
            foreach (int c in scarDrop) scars.Remove(c);

            // volcanoes (the cone and its crater are part of the ground, SimRun.ShapeVolcanoes): the plume and the bombs;
            // the ground shader darkens their cones and lights their craters' lips (_EvoVents: where, how hard erupting)
            bool snap = eruptK.Length != vents.Length || Mathf.Abs(tick - plumeTick) > 60f;   // new, or a jump in the replay
            if (eruptK.Length != vents.Length) eruptK = new float[vents.Length];
            plumeTick = tick;
            int nv = 0;
            for (int v = 0; v < vents.Length; v++)
            {
                var p = CellPos(vents[v]);
                bool erupting = (eruptMask >> v & 1) != 0;
                eruptK[v] = snap ? (erupting ? 1f : 0f) : Mathf.MoveTowards(eruptK[v], erupting ? 1f : 0f, Time.deltaTime / (erupting ? 6f : 25f));
                if (nv < MaxVents) ventsGpu[nv++] = new Vector4(p.x, p.y, p.z, eruptK[v]);
                float d2 = (p - camPos).sqrMagnitude;
                if (d2 > volcanoDist * volcanoDist) continue;
                var up = p.normalized;
                bool close = d2 < cd2 * 4f;
                if (plumeMat != null) Plume(p, up, v, eruptK[v]);
                if (erupting)
                {
                    if (plumeMat == null) Smoke(p + up * 2f, up, 1000 + v, time * 1.6f, 14, 80f, 9f, close);
                    for (int b = 0; b < 8; b++)
                    {
                        float ph = Mathf.Repeat(time * 0.45f + H(v, 40 + b), 1f);
                        float az = H(v * 17 + b, 41 + (int)(time * 0.45f + H(v, 40 + b))) * Mathf.PI * 2f;
                        EvoPlanet.Frame(p, out var east, out var north, out _);
                        var side = east * Mathf.Cos(az) + north * Mathf.Sin(az);
                        float range = 10f + 22f * H(v, 50 + b);
                        var at = p + up * (3f + 34f * ph * (1f - ph) * 2f) + side * range * ph;
                        Add(fx, ember.Pick(close), Matrix4x4.TRS(at, Quaternion.Euler(time * 90f + b * 40f, b * 70f, 0), Vector3.one * (2.2f + H(v, 60 + b))));
                    }
                    if (creatures != null) creatures.AddGlow(p + up * 6f, 30f, LavaLight * (2.2f + 0.4f * Mathf.Sin(time * 3f)), 0.3f);
                }
                else
                {
                    if (plumeMat == null) Smoke(p + up * 1.5f, up, 1000 + v, time * 0.7f, 3, 14f, 2f, close);
                    if (creatures != null && d2 < 120f * 120f) creatures.AddGlow(p + up * 2f, 12f, LavaLight * 0.9f, 0.5f);
                }
                drawn++;
            }

            Shader.SetGlobalVectorArray(VentsId, ventsGpu);
            Shader.SetGlobalFloat(VentNId, nv);

            if (hearthLit > 0f && (hearthP - camPos).sqrMagnitude < maxDist * maxDist)
                Torch(hearthP + hearthP.normalized * 0.05f, hearthP.normalized, 1.0f, hearthLit, creatures, 17.3f);
            UploadBurn(tick);
            Flush(fx, rpFx);
            Flush(solid, rpSolid);
        }

        /// <summary>A volcano's plume over its vent p: a wisp of steam when quiet, growing to a tall ash column with a
        /// flat spreading top as it erupts (k 0..1). Its own steady wind and phase (by v).</summary>
        void Plume(Vector3 p, Vector3 up, int v, float k)
        {
            if (flameQuad == null) return;
            float w = Mathf.Lerp(14f, 64f, k), h = Mathf.Lerp(22f, 62f, k);    // under the cloud deck (64 m: EvoReplayDirector.BuildClouds)
            float a = H(v, 8) * Mathf.PI * 2f;
            plumeProps.SetFloat(EruptId, k);
            plumeProps.SetFloat(SeedId, H(v, 3) * 37f);
            plumeProps.SetVector(WindId, new Vector4(Mathf.Cos(a), 0f, Mathf.Sin(a), 0f));
            var rp = rpPlume; rp.matProps = plumeProps;
            // on a fixed heading (never turned to the camera: it's a volume)
            Graphics.RenderMesh(rp, flameQuad, 0, Matrix4x4.TRS(p - up * 2f, Quaternion.FromToRotation(Vector3.up, up), new Vector3(w, h, w)));
        }

        /// <summary>A column of n smoke puffs over p, each rising to height and growing (to `size` across) on its own phase,
        /// drifting a little to one side.</summary>
        void Smoke(Vector3 p, Vector3 up, int seed, float time, int n, float height, float size, bool close)
        {
            EvoPlanet.Frame(p, out var east, out var north, out _);
            float a = H(seed, 8) * Mathf.PI * 2f;
            var drift = east * Mathf.Cos(a) + north * Mathf.Sin(a);
            for (int k = 0; k < n; k++)
            {
                float u = Mathf.Repeat(time * (0.18f + 0.06f * H(seed, 9)) + (float)k / n + H(seed, 11), 1f);
                var at = p + up * (0.8f + height * u) + drift * (height * 0.25f * u * u);
                float s = size * (0.35f + 0.9f * u) * Mathf.Min(1f, (1f - u) * 5f) * Mathf.Min(1f, u * 8f + 0.2f);
                if (s < 0.02f) continue;
                Add(fx, smoke.Pick(close), Matrix4x4.TRS(at, Quaternion.Euler(0, (u + k) * 120f, 0) * Quaternion.FromToRotation(Vector3.up, up), Vector3.one * s));
            }
        }

        void Flush(Dictionary<Mesh, List<Matrix4x4>> batch, RenderParams rp)
        {
            foreach (var kv in batch)
            {
                var l = kv.Value;
                for (int s0 = 0; s0 < l.Count; s0 += chunk.Length)
                {
                    int c = Mathf.Min(chunk.Length, l.Count - s0);
                    l.CopyTo(s0, chunk, 0, c);
                    var r = rp; r.worldBounds = EvoCull.InstanceBounds(chunk, 0, c, kv.Key.bounds, 1f);
                    Graphics.RenderMeshInstanced(r, kv.Key, 0, chunk, c); EvoFrameProf.Draw(EvoFrameProf.D_FIRE, c);
                }
            }
        }
    }
}
