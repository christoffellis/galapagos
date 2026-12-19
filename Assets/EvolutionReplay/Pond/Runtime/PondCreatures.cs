using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Pond
{
    /// <summary>Draws the pool's creatures. One body per species, built from the species' mean genome by PondBody and
    /// meshed by the land animals' CreatureForge (the same CG skin), near and far detail; every creature is an
    /// instance of it, scaled to its own length and recoloured to its own hue. Swimming: the spine bends in a wave
    /// (the shader's flex, EvoFlex.hlsl mode 1), stronger and faster the faster it swims, the tail sweeps about its
    /// root, the pectoral fins row; at rest it hangs with slow fin strokes. Carcasses are the same bodies belly up,
    /// greyed and shrinking as they rot. Drawing only: nothing here touches the sim.</summary>
    public sealed class PondCreatures
    {
        const float S = PondBody.Scale;
        public int hiCells = 140, loCells = 40;   // as the land animals: fewer made thin fins tear
        public float nearDist = 22f;                 // render units: closer bodies get the detailed mesh

        readonly PondSim sim;
        readonly Material mat, veilMat;   // the body (membranes cut out) and its see-through fins (betta veils)
        readonly CreatureForge forge = new CreatureForge();
        readonly List<CreatureForge.Result> done = new List<CreatureForge.Result>();
        static readonly int RecolId = Shader.PropertyToID("_EvoRecol"), FlexAId = Shader.PropertyToID("_EvoFlexA"), FlexBId = Shader.PropertyToID("_EvoFlexB");

        sealed class Part
        {
            public PartInfo info; public Mesh mesh;
            public readonly List<Matrix4x4> m = new List<Matrix4x4>();
            public readonly List<Vector4> rc = new List<Vector4>(), fa = new List<Vector4>(), fb = new List<Vector4>();
        }
        sealed class Body
        {
            public int species, key;           // key: species and sex (Key), the forge's id
            public bool male;
            public PondGenome g;               // the genome it was built from
            public float L, palHue;
            public readonly List<Part>[] lod = { null, null };
            public readonly bool[] pending = new bool[2];
            public readonly CreatureShape[] shapes = new CreatureShape[2];   // as requested: their fin sheets (PondFins) go on the meshes
            public float halfL = 0.5f, cx;
            public float lastBuild = -100f;
        }
        readonly Dictionary<int, Body> bodies = new Dictionary<int, Body>();

        sealed class Anim { public float phase, finPhase, bend, lastYaw; public bool init; }
        readonly Dictionary<int, Anim> anims = new Dictionary<int, Anim>();
        // where each creature was before the last tick (drawn between that and now)
        readonly Dictionary<int, (V3 pos, float yaw, float pitch)> prev = new Dictionary<int, (V3, float, float)>();

        public PondCreatures(PondSim sim, Shader vertexLit)
        {
            this.sim = sim;
            mat = EvoMaterials.Creature(vertexLit);
            mat.SetFloat("_EvoVeil", 1f);
            mat.SetFloat("_SkinDetail", 0.35f); mat.SetFloat("_Smoothness", 0.5f); mat.SetFloat("_PoreK", 0.35f);   // soft wet skin: the land's pattern read as worms at this size
            veilMat = new Material(mat) { name = "Evo Pond Veils", renderQueue = (int)RenderQueue.Transparent };
            veilMat.SetFloat("_EvoVeil", 2f);
            veilMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); veilMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            veilMat.SetFloat("_ZWrite", 0f); veilMat.SetFloat("_A2C", 0f);
            veilMat.SetOverrideTag("RenderType", "Transparent");
        }

        public int BodiesBuilt { get { int n = 0; foreach (var b in bodies.Values) if (b.lod[0] != null) n++; return n; } }

        /// <summary>Call before each sim tick: remember where everyone was.</summary>
        public void BeforeStep()
        {
            prev.Clear();
            foreach (var c in sim.creatures) prev[c.id] = (c.pos, c.yaw, c.pitch);
        }

        /// <summary>A bite latches the eater onto its leaf or prey: the sim moves it there in one tick (PondSim.EatLeaf,
        /// Attack). Drawn like that it snaps, every bite. So the pull is taken out of the tick's path (the drawing moves
        /// as if it had swum) and kept as an offset (glide) that eases away over a moment: it slides onto its food.</summary>
        public void AfterStep()
        {
            foreach (var c in sim.creatures)
            {
                if (c.pulled.x == 0 && c.pulled.y == 0 && c.pulled.z == 0) continue;
                var p = new Vector3(c.pulled.x, c.pulled.y, c.pulled.z);
                c.pulled = default;
                if (!prev.TryGetValue(c.id, out var q)) continue;
                prev[c.id] = (new V3(q.pos.x + p.x, q.pos.y + p.y, q.pos.z + p.z), q.yaw, q.pitch);   // the tick's path without the pull
                glide.TryGetValue(c.id, out var g0);
                glide[c.id] = g0 - p;
            }
        }
        readonly Dictionary<int, Vector3> glide = new Dictionary<int, Vector3>();
        readonly List<int> glideDone = new List<int>(), glideKeys = new List<int>();
        const float GlideRate = 4f;                     // 1/s: most of a latch eased out in ~0.3 s

        void EaseGlides(float dt)
        {
            glideDone.Clear();
            float k = Mathf.Exp(-dt * GlideRate);
            glideKeys.Clear(); glideKeys.AddRange(glide.Keys);
            foreach (var id in glideKeys)
            {
                var v = glide[id] * k;
                if (v.sqrMagnitude < 1e-10f) glideDone.Add(id); else glide[id] = v;
            }
            foreach (var id in glideDone) glide.Remove(id);
        }

        // ------------------------------------------------------------------ bodies per species

        static float PalHue(float hueGene) => hueGene;          // PondBody.PaletteOf: the hue gene is the skin hue

        /// <summary>A body per species and sex: males wear the full colour gradient and the veil fins, females a quarter
        /// of the gradient and plain fins (PondBody.Build male). The player is its own key.</summary>
        static int Key(int species, bool male) => species < 0 ? species : species * 2 + (male ? 1 : 0);

        PondGenome MeanGenome(int species, bool male)
        {
            bool any = true;
            foreach (var c in sim.creatures) if (c.species == species && c.male == male) { any = false; break; }   // none of that sex: both
            var mean = new PondGenome(); int n = 0; float hx = 0, hy = 0;
            foreach (var c in sim.creatures)
            {
                if (c.species != species || (!any && c.male != male)) continue;
                n++;
                for (int i = 0; i < PondGenome.NG; i++) mean.g[i] += c.gen.g[i];
                float a = c.gen[PondGenome.Hue] * Mathf.PI * 2f; hx += Mathf.Cos(a); hy += Mathf.Sin(a);
            }
            if (n == 0) return null;
            for (int i = 0; i < PondGenome.NG; i++) mean.g[i] /= n;
            mean.g[PondGenome.Hue] = Mathf.Repeat(Mathf.Atan2(hy, hx) / (Mathf.PI * 2f), 1f);
            return mean;
        }

        static float Drift(PondGenome a, PondGenome b)
        {
            float d = 0;
            foreach (int i in new[] { PondGenome.Size, PondGenome.Diet, PondGenome.Tail, PondGenome.Fins, PondGenome.Eyes, PondGenome.Spikes, PondGenome.Grad, PondGenome.Showy })
                d = Mathf.Max(d, Mathf.Abs(a.g[i] - b.g[i]));
            return d;
        }

        void Request(Body b, int lod)
        {
            bool me = b.species == PondGame.PlayerSpecies && sim.game != null;
            var gm = sim.game;
            var shape = PondBody.Build(sim.cfg, b.g, b.species * 7919 + 13, me ? gm.shape : null, null,
                                       me ? gm.Legs : 0f, me ? gm.Skin : 0f, me ? gm.Lungs : 0f, me || b.male, lod == 1 ? 1f : 0.5f);
            b.pending[lod] = true; b.shapes[lod] = shape;
            forge.RequestShape(b.key, lod, (float[])b.g.g.Clone(), shape, lod == 1 ? hiCells : loCells, "Pond " + PondSpecies.Name(b.species));
        }

        void UpdateBodies()
        {
            // finished meshes
            done.Clear();
            forge.Poll(done);
            foreach (var r in done)
            {
                if (!bodies.TryGetValue(r.species, out var b)) continue;
                b.pending[r.lod] = false;
                if (b.lod[r.lod] != null) foreach (var p in b.lod[r.lod]) Object.Destroy(p.mesh);
                var list = new List<Part>();
                var shp = b.shapes[r.lod];
                var sheets = shp?.attach as PondFins;
                foreach (var kv in r.parts)
                {
                    if (r.lod == 0 && kv.Key.kind == "body") { var bb = kv.Value.bounds; b.halfL = Mathf.Max(1e-3f, bb.extents.x); b.cx = bb.center.x; }   // (the swim wave spans the body, not its veil)
                    if (sheets != null)
                    {
                        int gi = shp.groups.IndexOf(kv.Key);
                        if (gi >= 0 && sheets.byGroup.TryGetValue(gi, out var sh))
                            PondFins.Merge(kv.Value, sh, new Vector4(shp.skinStyle.x, shp.skinStyle.y, shp.skinStyle.z, shp.skinStyle.w));
                    }
                    list.Add(new Part { info = kv.Key, mesh = kv.Value });
                }
                b.lod[r.lod] = list;
                if (r.species == PondGame.PlayerSpecies && r.lod == 0 && playerBuilt++ > 0)
                {   // remade: pop (held while you're still editing: it plays once, as you leave the studio)
                    if (holdPop) popPending = true; else playerPop = Time.unscaledTime;
                }
            }
            // the player (PondGame): a body of its own, rebuilt whenever its genes change
            var game = sim.game;
            if (game != null && game.Alive)
            {
                if (!bodies.TryGetValue(PondGame.PlayerSpecies, out var pb)) { pb = new Body { species = PondGame.PlayerSpecies, key = PondGame.PlayerSpecies, male = true }; bodies[pb.key] = pb; playerVersion = -1; }
                int v = game.bodyVersion * 7919 + game.shape.version;
                if (playerVersion != v && !pb.pending[0] && !pb.pending[1]) { playerVersion = v; Rebuild(pb, game.player.gen.Clone()); }
            }
            // new species, and species whose look has drifted (a rebuild at most every few seconds)
            foreach (var sp in sim.species.living)
                for (int sx = 0; sx < 2; sx++)
                {
                    bool male = sx == 1; int key = Key(sp.id, male);
                    if (!bodies.TryGetValue(key, out var b))
                    {
                        var g = MeanGenome(sp.id, male);
                        if (g == null) continue;
                        b = new Body { species = sp.id, key = key, male = male };
                        bodies[key] = b;
                        Rebuild(b, g);
                        continue;
                    }
                    if (b.pending[0] || b.pending[1] || Time.unscaledTime - b.lastBuild < 5f) continue;
                    var gm = MeanGenome(sp.id, male);
                    if (gm != null && Drift(gm, b.g) > 0.06f) Rebuild(b, gm);
                }
        }

        void Rebuild(Body b, PondGenome g)
        {
            b.g = g;
            b.L = PondBody.Length(sim.cfg, g);
            b.palHue = PalHue(g[PondGenome.Hue]);
            b.lastBuild = Time.unscaledTime;
            Request(b, 0); Request(b, 1);
        }

        /// <summary>Others within hideR of hideAt aren't drawn (the body studio clears the space round you); 0 = off.</summary>
        public Vector3 hideAt; public float hideR;
        /// <summary>The studio: the player held still (no swim wave), so its handles sit on the body as drawn.</summary>
        public bool restPlayer;
        /// <summary>The player's body-to-world matrix as last drawn (body space = PondBody.Build's, render units).</summary>
        public Matrix4x4 PlayerMatrix = Matrix4x4.identity;
        int playerVersion = -1, playerBuilt;
        float playerPop = -10f;
        bool holdPop, popPending;
        /// <summary>The studio: no pop for each remesh while editing...</summary>
        public void HoldPop() { holdPop = true; popPending = false; }
        /// <summary>... and one as you leave, if the body changed.</summary>
        public void ReleasePop()
        {
            holdPop = false;
            if (popPending) playerPop = Time.unscaledTime;
            popPending = false;
        }
        /// <summary>The player's remade body springs in: a quick swell and a wobble that settles.</summary>
        float PopScale()
        {
            float t = Time.unscaledTime - playerPop;
            return t > 0.9f ? 1f : 1f + 0.28f * Mathf.Sin(t * 17f) * Mathf.Exp(-t * 5.5f);
        }

        Body BodyFor(int species, bool male)
        {
            if (bodies.TryGetValue(Key(species, male), out var b) && b.lod[0] != null) return b;
            if (bodies.TryGetValue(Key(species, !male), out b) && b.lod[0] != null) return b;      // (the other sex's, while this builds)
            foreach (var o in bodies.Values) if (o.lod[0] != null) return o;     // (a new species' body still building)
            return null;
        }

        // ------------------------------------------------------------------ drawing

        public static Quaternion Facing(float yaw, float pitch)
        {
            var f = new Vector3(Mathf.Cos(pitch) * Mathf.Sin(yaw), Mathf.Sin(pitch), Mathf.Cos(pitch) * Mathf.Cos(yaw));
            return Quaternion.LookRotation(f, Vector3.up) * Quaternion.Euler(0, -90f, 0);    // body +x -> forward
        }

        /// <summary>Where a creature is drawn now (render units).</summary>
        public Vector3 DrawnPos(Creature c, float frac)
        {
            var p = c.pos;
            if (prev.TryGetValue(c.id, out var q)) p = V3.Lerp(q.pos, c.pos, frac);
            var v = new Vector3(p.x, p.y, p.z);
            if (glide.TryGetValue(c.id, out var gl)) v += gl;
            return v * S;
        }

        // this creature's swim wave (EvoFlex mode 3): amplitude, wave number, phase, where the head is, the turn bend, 1/length
        float wAmp, wK, wPh, wHead, wBend, wInvL;

        /// <summary>Where the swim wave carries a part fixed at body point P, and how it turns with it: the same curve
        /// the shader bends the body with (EvoFlex.hlsl mode 3). Keep the two in step.</summary>
        Matrix4x4 WaveAt(Vector3 P)
        {
            float u = Mathf.Max(0f, (wHead - P.x) * wInvL);
            float env = 0.12f + 0.88f * u * u, envD = 1.76f * u;
            float s = Mathf.Sin(wK * u - wPh), c = Mathf.Cos(wK * u - wPh);
            float zo = wAmp * env * s + wBend * u * u;
            float dzdu = wAmp * (envD * s + env * wK * c) + 2f * wBend * u;
            float th = Mathf.Atan(-dzdu * wInvL);
            var R = Quaternion.AngleAxis(-th * Mathf.Rad2Deg, Vector3.up);
            return Matrix4x4.Translate(new Vector3(P.x, P.y, zo)) * Matrix4x4.Rotate(R) * Matrix4x4.Translate(new Vector3(-P.x, -P.y, 0f));
        }

        public void Draw(Camera cam, float frac, float dt, int highlight)
        {
            UpdateBodies();
            EaseGlides(dt);
            foreach (var b in bodies.Values)
                for (int l = 0; l < 2; l++)
                    if (b.lod[l] != null) foreach (var p in b.lod[l]) { p.m.Clear(); p.rc.Clear(); p.fa.Clear(); p.fb.Clear(); }
            var camPos = cam.transform.position;
            // the veils draw unsorted against the water's surface (both blended, neither writes depth): from below they
            // must come after it (it lies behind them), from above before it (they lie under it)
            veilMat.renderQueue = camPos.y < sim.world.water * PondBody.Scale ? 3010 : 2990;
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            var seen = new HashSet<int>();
            foreach (var c in sim.creatures)
            {
                var b = BodyFor(c.species, c.male || c.player);
                if (b == null) continue;
                seen.Add(c.id);
                var pos = DrawnPos(c, frac);
                float scale = c.len * S / b.L;
                if (c.player) scale *= PopScale();
                else if (hideR > 0 && (pos - hideAt).sqrMagnitude < hideR * hideR) continue;   // the studio: none crowding you
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(pos, Vector3.one * (c.len * S * 1.6f)))) continue;
                float yaw = c.yaw, pitch = c.pitch;
                if (prev.TryGetValue(c.id, out var q)) { yaw = Mathf.LerpAngle(q.yaw * Mathf.Rad2Deg, c.yaw * Mathf.Rad2Deg, frac) * Mathf.Deg2Rad; pitch = Mathf.Lerp(q.pitch, c.pitch, frac); }
                // the swim wave: a ripple runs from the head down the tail, quicker and bigger the faster it swims (in body
                // lengths a second); never quite still (a slow idle undulation, the fins sculling)
                if (!anims.TryGetValue(c.id, out var an)) anims[c.id] = an = new Anim { phase = c.id * 1.7f, finPhase = c.id * 0.9f };
                float bl = c.speed / Mathf.Max(0.005f, c.len);
                float stroke = Mathf.Clamp01(bl / 3f);
                an.phase += dt * (3.0f + 14f * stroke);
                an.finPhase += dt * (5f + 4f * (1 - stroke));
                float turn = an.init ? Mathf.DeltaAngle(an.lastYaw * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg) * Mathf.Deg2Rad / Mathf.Max(dt, 1e-4f) : 0f;
                an.lastYaw = yaw; an.init = true;
                an.bend = Mathf.Lerp(an.bend, Mathf.Clamp(-turn * 0.06f, -0.25f, 0.25f), Mathf.Clamp01(dt * 6f));
                float bodyL = 2f * b.halfL;
                wAmp = (0.07f + 0.11f * stroke) * bodyL;
                if (c.player && restPlayer) { wAmp = 0f; an.bend = 0f; }
                wK = 5.2f;                                     // ~0.8 of a wave along the body
                wPh = an.phase;
                wHead = b.cx + b.halfL;
                wBend = an.bend * bodyL;
                wInvL = 1f / bodyL;
                var flexA = new Vector4(wAmp, wK, wPh, wHead);
                var flexB = new Vector4(wBend, wInvL, 0f, 3f);
                var M = Matrix4x4.TRS(pos, Facing(yaw, pitch), Vector3.one * scale);
                if (c.player) PlayerMatrix = M;
                // its own colour: the hue shift from the species' body and the saturation from hue2
                float dh = Mathf.DeltaAngle(b.palHue * 360f, PalHue(c.gen[PondGenome.Hue]) * 360f) / 360f;
                float sat = (0.55f + 0.35f * c.gen[PondGenome.Hue2]) / Mathf.Max(0.1f, 0.55f + 0.35f * b.g[PondGenome.Hue2]);
                float val = c.id == highlight ? 1.35f : 1f;
                var rc = new Vector4(dh, sat, val, 1f);
                int lod = (pos - camPos).sqrMagnitude < nearDist * nearDist && b.lod[1] != null ? 1 : 0;
                foreach (var p in b.lod[lod])
                {
                    Matrix4x4 m;
                    var k = p.info.kind;
                    if (k == "body") { p.fa.Add(flexA); p.fb.Add(flexB); m = M; }
                    else
                    {
                        var pv = p.info.pivot;
                        Quaternion local = Quaternion.identity;
                        if (k == "pfin")
                        {
                            // rowing at the root, tucked back when it swims fast; ripples run out across the membrane
                            local = Quaternion.AngleAxis(p.info.side * (14f + 10f * (1 - stroke)) * Mathf.Sin(an.finPhase * 0.5f), Vector3.right)
                                  * Quaternion.AngleAxis(p.info.side * (10f * Mathf.Sin(an.finPhase * 0.5f + 1.2f) - 25f * stroke), Vector3.up);
                            p.fa.Add(new Vector4(pv.x, pv.y, pv.z, 0.22f + 0.12f * (1 - stroke)));
                            p.fb.Add(new Vector4(2f * Mathf.PI / Mathf.Max(0.05f * bodyL, p.info.length * 0.9f), an.finPhase * 1.6f, 0f, 4f));
                        }
                        else { p.fa.Add(Vector4.zero); p.fb.Add(Vector4.zero); }
                        m = M * WaveAt(pv) * Matrix4x4.Translate(pv) * Matrix4x4.Rotate(local) * Matrix4x4.Translate(-pv);
                    }
                    p.m.Add(m); p.rc.Add(rc);
                }
            }
            // carcasses: belly up, greying and shrinking as they rot
            foreach (var mt in sim.meat)
            {
                if (mt.egg || mt.plankton) continue;
                var b = BodyFor(mt.species, false);
                if (b == null) continue;
                var pos = new Vector3(mt.pos.x, mt.pos.y, mt.pos.z) * S;
                if (hideR > 0 && (pos - hideAt).sqrMagnitude < hideR * hideR) continue;
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(pos, Vector3.one * (mt.size * S * 1.6f)))) continue;
                float rot = Mathf.Clamp01(mt.energy / Mathf.Max(1e-4f, mt.energy0));
                float scale = mt.size * S / b.L * (0.55f + 0.45f * rot);
                var M = Matrix4x4.TRS(pos + Vector3.up * 0.05f, Quaternion.Euler(0, mt.id * 37f % 360f, 0) * Quaternion.Euler(155f, 0, 0), Vector3.one * scale);
                var rc = new Vector4(0f, 0.25f + 0.3f * rot, 0.55f + 0.3f * rot, 1f);
                foreach (var p in b.lod[0])
                {
                    p.m.Add(M); p.rc.Add(rc); p.fa.Add(Vector4.zero); p.fb.Add(Vector4.zero);
                }
            }
            // forget the swim state of the dead
            if (anims.Count > seen.Count * 2 + 64)
            {
                var gone = new List<int>();
                foreach (var id in anims.Keys) if (!seen.Contains(id)) gone.Add(id);
                foreach (var id in gone) anims.Remove(id);
            }
            Submit();
        }

        readonly List<MaterialPropertyBlock> blocks = new List<MaterialPropertyBlock>();
        readonly Matrix4x4[] mBuf = new Matrix4x4[1023];
        readonly Vector4[] rBuf = new Vector4[1023], aBuf = new Vector4[1023], bBuf = new Vector4[1023];

        void Submit()
        {
            int used = 0;
            var rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            // the veils: the same meshes again, only their membranes, blended (their shadow comes from the body's draw)
            var rv = new RenderParams(veilMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true, worldBounds = rp.worldBounds };
            if (PondStats.Hidden(PondStats.Layer.Creatures)) return;
            foreach (var b in bodies.Values)
                for (int l = 0; l < 2; l++)
                {
                    if (b.lod[l] == null) continue;
                    foreach (var p in b.lod[l])
                        for (int start = 0; start < p.m.Count; start += 1023)
                        {
                            int n = Mathf.Min(1023, p.m.Count - start);
                            for (int i = 0; i < n; i++) { mBuf[i] = p.m[start + i]; rBuf[i] = p.rc[start + i]; aBuf[i] = p.fa[start + i]; bBuf[i] = p.fb[start + i]; }
                            if (used == blocks.Count) blocks.Add(new MaterialPropertyBlock());
                            var mpb = blocks[used++];
                            mpb.SetVectorArray(RecolId, rBuf); mpb.SetVectorArray(FlexAId, aBuf); mpb.SetVectorArray(FlexBId, bBuf);
                            rp.matProps = mpb; rv.matProps = mpb;
                            Graphics.RenderMeshInstanced(rp, p.mesh, 0, mBuf, n);
                            Graphics.RenderMeshInstanced(rv, p.mesh, 0, mBuf, n); PondStats.Add(PondStats.Layer.Creatures, p.mesh, n);
                        }
                }
        }

        /// <summary>The creature under the mouse (screen pixels, y up), or null.</summary>
        public Creature Pick(Camera cam, Vector2 mouse, float frac, float maxPx = 40f)
        {
            Creature best = null; float bestD = maxPx * maxPx;
            foreach (var c in sim.creatures)
            {
                var sp = cam.WorldToScreenPoint(DrawnPos(c, frac));
                if (sp.z <= 0) continue;
                float d = ((Vector2)sp - mouse).sqrMagnitude;
                if (d < bestD) { bestD = d; best = c; }
            }
            return best;
        }

        public void Dispose()
        {
            forge.Poll(done, true);
            forge.Dispose();
            Object.Destroy(veilMat);
            foreach (var b in bodies.Values)
                for (int l = 0; l < 2; l++) if (b.lod[l] != null) foreach (var p in b.lod[l]) Object.Destroy(p.mesh);
        }
    }
}
