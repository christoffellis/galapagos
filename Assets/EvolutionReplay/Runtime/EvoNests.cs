using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Draws the nests (ReplayData.nests, from the sim's nests.bin) with their eggs, built from the authored parts
    /// in Resources/EvoModels/EvoNests.glb (object-gen models/evo/nests.py):
    ///   den: a mound of dug earth with a tunnel mouth (its eggs are underground, out of sight);
    ///   mound: a heap of leaf litter with the eggs in the hollow on top;
    ///   spawning bed: a ring of pebbles on the bed of the river or lake, with clumps of jelly spawn;
    ///   tree nest: a twig cup up in the crown of the tree it was built in.
    /// Eggs take a pale version of the parent's colour (snapped to the palette). A hatched nest lies empty a while
    /// before it goes; a raided or lost one sooner.
    /// Also the player's home (live play), from Resources/EvoModels/EvoHome.glb (object-gen models/evo/home.py), growing
    /// with its stage: a camp is a trampled bed ringed by a few stones; a nesting ground widens the ring; a colony adds a
    /// cairn; a settlement adds standing stones round the ring and a bigger cairn.</summary>
    public sealed class EvoNests
    {
        readonly ReplayData data;
        readonly EvoWorld world;
        readonly EvoParts parts;
        readonly RenderParams rp;
        /// <summary>A part's detailed mesh (close up) and its cheap one (EvoParts: "Name" and "Name_Far").</summary>
        sealed class Lod
        {
            public Mesh near, far;
            public Mesh Pick(bool close) => close ? near : far;
        }
        readonly Lod den, mound, spawn, cup;
        /// <summary>Within this of the camera, nests, eggs, homes and colonies use their detailed meshes.</summary>
        public float closeDist = 30f;
        readonly Dictionary<int, Mesh> eggMeshes = new Dictionary<int, Mesh>();
        readonly Dictionary<Mesh, List<Matrix4x4>> batch = new Dictionary<Mesh, List<Matrix4x4>>();
        readonly Matrix4x4[] chunk = new Matrix4x4[1023];
        public float maxDist = 150f;
        public int drawn;
        // the player's home (set each frame by EvoReplayDirector): where it is (Unity space) and its stage (EvoJournal 0..3)
        public bool homeOn; public Vector3 homeP; public int homeStage;
        public float homeMaxDist = 600f;
        // colonies of other kinds (EvoColonies, set by EvoReplayDirector): drawn with the same parts, by their stage
        public List<EvoColonies.Colony> colonies;
        readonly Lod homeBed, homeStone, homeStanding, homeCairn;

        public EvoNests(ReplayData data, EvoWorld world, Material mat, EvoParts parts)
        {
            this.data = data; this.world = world; this.parts = parts;
            mat.enableInstancing = true;
            rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true,
                                         worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            den = Pair("Nest_Den", EvoParts.Own); mound = Pair("Nest_Mound", EvoParts.Own);
            spawn = Pair("Nest_Spawn", EvoParts.Own); cup = Pair("Nest_Cup", EvoParts.Own);
            homeBed = Pair("Home_Bed", EvoParts.Own); homeStanding = Pair("Home_Standing", EvoParts.Own);
            homeCairn = Pair("Home_Cairn", EvoParts.Own); homeStone = Pair("Home_Stone", EvoParts.Own);
            if (homeStone.near == null) homeStone = Pair("Stone_Medium", EvoParts.Own);    // older model files
        }

        /// <summary>A part's two meshes; either falls back to the other if the file has only one.</summary>
        Lod Pair(string name, Color col)
        {
            var n = PartMesh(name, col); var f = PartMesh(name + "_Far", col);
            return new Lod { near = n ?? f, far = f ?? n };
        }

        /// <summary>A part of a site at (x, z) metres from its centre, on the ground, turned by yaw and scaled.</summary>
        void AddSitePart(Lod part, bool close, Vector3 centre, Vector3 east, Vector3 north, float x, float z, float yaw, float scale)
        {
            var p = centre + east * x + north * z;
            var up = p.normalized;
            var at = up * (world.BaseR + world.HeightP(p));
            float lean = part == homeStanding ? 0.5f : 1f;           // a standing stone leans only half as much as the slope
            Add(part.Pick(close), Matrix4x4.TRS(at, world.Tilt(at, 35f, lean) * EvoPlanet.FrameRotation(at) * Quaternion.Euler(0, yaw, 0), Vector3.one * scale));
        }

        void DrawHome(Vector3 camPos)
        {
            if (homeOn) DrawSite(homeP, homeStage, camPos);
            if (colonies != null)
                foreach (var c in colonies)
                    if (!homeOn || (c.p - homeP).sqrMagnitude > 15f * 15f)     // your own kind nesting at your home: draw it once
                        DrawSite(c.p, c.stage, camPos);
        }

        /// <summary>A home or a colony: a trampled bed ringed by stones, wider and fuller each stage, a cairn from a colony
        /// on, standing stones round a settlement.</summary>
        void DrawSite(Vector3 centre, int stage, Vector3 camPos)
        {
            float d2 = (centre - camPos).sqrMagnitude;
            if (homeBed.near == null || d2 > homeMaxDist * homeMaxDist) return;
            bool close = d2 < (closeDist + 8f) * (closeDist + 8f);     // the whole site at once (it's up to ~6 m across)
            EvoPlanet.Frame(centre, out var east, out var north, out _);
            int st = Mathf.Clamp(stage, 0, 3);
            AddSitePart(homeBed, close, centre, east, north, 0f, 0f, 20f, 1.1f + 0.3f * st);
            // the ring of stones: wider and fuller each stage
            float ringR = 2.6f + 0.7f * st;
            int stones = 5 + 3 * st;
            for (int q = 0; q < stones; q++)
            {
                float a = (q + 0.2f * Mathf.Sin(q * 2.3f)) / stones * Mathf.PI * 2f;
                float r = ringR * (0.95f + 0.1f * Mathf.Sin(q * 1.7f));
                AddSitePart(homeStone, close, centre, east, north, Mathf.Cos(a) * r, Mathf.Sin(a) * r, q * 67f, 0.9f + 0.25f * Mathf.Sin(q * 3.1f));
            }
            if (st >= 2) AddSitePart(homeCairn, close, centre, east, north, 0.6f, -0.4f, 30f, st >= 3 ? 1.6f : 1.1f);
            if (st >= 3)
                for (int q = 0; q < 4; q++)
                {
                    float a = (q + 0.5f) / 4f * Mathf.PI * 2f;
                    AddSitePart(homeStanding, close, centre, east, north, Mathf.Cos(a) * (ringR + 0.9f), Mathf.Sin(a) * (ringR + 0.9f), q * 90f + 15f, 1.2f);
                }
        }

        Mesh PartMesh(string name, Color col)
        {
            var p = parts.Get(name);
            if (p == null) return null;
            var mb = new EvoWorld.MeshBuilder();
            mb.AddPart(p, Matrix4x4.identity, col, new System.Random(name.Length), 0f);
            return mb.ToMesh(name);
        }

        /// <summary>An egg (or a spawn clump) in a pale version of the parent's colour (to 1/32 steps, one mesh each),
        /// detailed close up.</summary>
        Mesh EggMesh(Color parent, bool spawnClump, bool close)
        {
            var c = Color.Lerp(parent, Color.white, spawnClump ? 0.6f : 0.45f);
            int r = Mathf.RoundToInt(c.r * 31), g = Mathf.RoundToInt(c.g * 31), b = Mathf.RoundToInt(c.b * 31);
            c = new Color(r / 31f, g / 31f, b / 31f);
            int key = (close ? 1 << 16 : 0) | (spawnClump ? 1 << 15 : 0) | r << 10 | g << 5 | b;
            if (!eggMeshes.TryGetValue(key, out var m))
            {
                string name = spawnClump ? "Spawn_Eggs" : "Egg";
                eggMeshes[key] = m = (close ? PartMesh(name, c) : null) ?? PartMesh(name + "_Far", c) ?? PartMesh(name, c);
            }
            return m;
        }

        void Add(Mesh m, in Matrix4x4 x)
        {
            if (m == null) return;
            if (!batch.TryGetValue(m, out var l)) batch[m] = l = new List<Matrix4x4>();
            l.Add(x);
            drawn++;
        }

        /// <summary>The drawn tree crown a tree nest sits in (EvoPlants.crowns): up in it, a little off the trunk.</summary>
        bool InCrown(Vector3 p, int id, out Vector3 at)
        {
            at = default;
            float best = 2.25f; bool found = false;
            foreach (var c in world.plants.crowns)
            {
                float d = (c.p.normalized * p.magnitude - p).sqrMagnitude;
                if (d >= best) continue;
                best = d; found = true;
                var side = Vector3.Cross(c.up, (id & 1) == 0 ? Vector3.right : Vector3.forward).normalized;
                at = c.p + c.up * (c.h * 0.7f) + side * (c.r * 0.35f);
            }
            return found;
        }

        public void Draw(float tick, Vector3 camPos)
        {
            foreach (var l in batch.Values) l.Clear();
            drawn = 0;
            if (!data.IsPlanet) return;
            DrawHome(camPos);
            var ns = data.nests;
            float horizon = data.planet.R * 0.97f;
            for (int i = data.NestIndex(tick); i < ns.Count; i++)
            {
                var n = ns[i];
                if (n.laid > tick) break;
                int linger = n.endWhat == NestRecord.Hatched ? 400 : 200;
                if (tick > (long)n.end + linger) continue;        // (long: a standing nest's end is int.MaxValue; int overflowed and hid them all)
                float d2 = (n.p - camPos).sqrMagnitude;
                if (d2 > maxDist * maxDist) continue;
                if (d2 > 1600f && Vector3.Dot(n.p.normalized, camPos) < horizon) continue;     // round the back of the globe
                var up = n.p.normalized;
                var rot = EvoPlanet.FrameRotation(n.p) * Quaternion.Euler(0, (n.id * 137.508f) % 360f, 0);
                var at = up * (world.BaseR + world.HeightP(n.p));
                if (n.type != NestRecord.Tree) rot = world.Tilt(at) * rot;            // lies on the slope (a tree nest sits in its crown)
                bool close = d2 < closeDist * closeDist;
                int eggs = tick < n.end ? n.EggsAt(tick) : 0;
                switch (n.type)
                {
                    case NestRecord.Den:
                        Add(den.Pick(close), Matrix4x4.TRS(at, rot, Vector3.one));
                        break;
                    case NestRecord.Mound:
                    {
                        var m = Matrix4x4.TRS(at, rot, Vector3.one);
                        Add(mound.Pick(close), m);
                        var egg = eggs > 0 ? EggMesh(n.colour, false, close) : null;
                        for (int e = 0; e < eggs; e++)
                        {
                            float a = e * 2.4f, r = 0.075f * Mathf.Sqrt(e + 0.3f);
                            Add(egg, m * Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * r, 0.19f, Mathf.Sin(a) * r), Quaternion.Euler(12f * Mathf.Sin(a * 3f), 0, 12f * Mathf.Cos(a)), Vector3.one * 0.13f));
                        }
                        break;
                    }
                    case NestRecord.Spawn:
                    {
                        var m = Matrix4x4.TRS(at, rot, Vector3.one * 0.9f);
                        Add(spawn.Pick(close), m);
                        var clump = eggs > 0 ? EggMesh(n.colour, true, close) : null;
                        int clumps = (eggs + 3) / 4;
                        for (int e = 0; e < clumps; e++)
                        {
                            float a = e * 2.1f, r = clumps == 1 ? 0f : 0.15f;
                            Add(clump, m * Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * r, 0.01f, Mathf.Sin(a) * r), Quaternion.Euler(0, e * 70f, 0), Vector3.one));
                        }
                        break;
                    }
                    default:
                    {
                        if (!InCrown(n.p, n.id, out var top)) break;               // its tree isn't drawn here (too far)
                        var m = Matrix4x4.TRS(top, rot, Vector3.one * 0.8f);
                        Add(cup.Pick(close), m);
                        var egg = eggs > 0 ? EggMesh(n.colour, false, close) : null;
                        for (int e = 0; e < eggs; e++)
                            Add(egg, m * Matrix4x4.TRS(new Vector3(e == 0 ? -0.04f : 0.05f, 0.05f, e == 0 ? 0.01f : -0.02f), Quaternion.Euler(70f, e * 40f, 0), Vector3.one * 0.1f));
                        break;
                    }
                }
            }
            foreach (var kv in batch)
            {
                var l = kv.Value;
                for (int s0 = 0; s0 < l.Count; s0 += chunk.Length)
                {
                    int c = Mathf.Min(chunk.Length, l.Count - s0);
                    l.CopyTo(s0, chunk, 0, c);
                    Graphics.RenderMeshInstanced(rp, kv.Key, 0, chunk, c);
                }
            }
        }
    }
}
