using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Live play: sticks and stones on the ground the player can pick up (with a grasping limb, EvoPossession).
    /// A stick is a fallen branch or log, a rock a stone. The one taken is gone from the floor (remembered by where it
    /// lay, so a rebuilt tile leaves it out); one put down lies where it was dropped, and can be taken again.</summary>
    public sealed partial class EvoGroundCover
    {
        /// <summary>One thing that can be picked up: its cover kind, variant and where it lies (its drawn matrix).</summary>
        public struct Item
        {
            public int kind; public bool alt; public Matrix4x4 m;
            public bool Valid => kind > 0;
            public bool IsRock => kind == (int)P.Stone || kind == (int)P.Pebbles || kind == (int)P.Scree;
            public Vector3 Pos => m.GetColumn(3);
            public string Name => (P)kind switch
            {
                P.Branch => "branch", P.Log => "log", P.Twigs => "twig", P.Driftwood => "piece of driftwood",
                P.Pebbles => "pebble", P.Scree => "stone", _ => IsRock ? "rock" : "stick",
            };
        }

        /// <summary>Testing: the kind of a twig (EvoPossession.TestFireKit).</summary>
        public static int TestTwig => (int)P.Twigs;

        /// <summary>Testing: an item of a kind made out of nothing, lying at a point (not taken from the floor).</summary>
        public Item MakeItem(int kind, Vector3 at)
        {
            var dir = at.normalized;
            return new Item { kind = kind, alt = false, m = Matrix4x4.TRS(at + dir * 0.01f, EvoPlanet.FrameRotation(at), Vector3.one) };
        }

        static bool Pickable(P k) => System.Array.IndexOf(PickKinds, k) >= 0;
        readonly HashSet<long> taken = new HashSet<long>();
        readonly List<Item> dropped = new List<Item>();

        /// <summary>Where a cover item stood, to 5 cm (what a rebuilt tile is checked against).</summary>
        static long SpotKey(Vector3 p)
        {
            long x = Mathf.RoundToInt(p.x * 20f), y = Mathf.RoundToInt(p.y * 20f), z = Mathf.RoundToInt(p.z * 20f);
            return (x * 73856093L) ^ (y * 19349663L) ^ (z * 83492791L);
        }

        /// <summary>The nearest stick or rock within radius of a point (on the floor as built, or dropped).</summary>
        public bool NearestItem(Vector3 at, float radius, out Item item)
        {
            item = default;
            float best = radius * radius;
            foreach (var d in dropped)
            {
                float d2 = (d.Pos - at).sqrMagnitude;
                if (d2 < best) { best = d2; item = d; }
            }
            foreach (var t in tiles.Values)
            {
                if (!t.built || (t.centre - at).sqrMagnitude > (t.radius + radius) * (t.radius + radius)) continue;
                for (int alt = 0; alt < 2; alt++)
                    foreach (var k in PickKinds)
                    {
                        var ml = t.mats[(int)k * 2 + alt];
                        if (ml == null) continue;
                        foreach (var m in ml)
                        {
                            float d2 = ((Vector3)m.GetColumn(3) - at).sqrMagnitude;
                            if (d2 < best) { best = d2; item = new Item { kind = (int)k, alt = alt == 1, m = m }; }
                        }
                    }
            }
            return item.Valid;
        }

        /// <summary>Every stick and rock within radius of a point (on the floor as built, or dropped), into list.</summary>
        public void ItemsNear(Vector3 at, float radius, List<Item> list)
        {
            list.Clear();
            float r2 = radius * radius;
            foreach (var d in dropped)
                if ((d.Pos - at).sqrMagnitude < r2) list.Add(d);
            foreach (var t in tiles.Values)
            {
                if (!t.built || (t.centre - at).sqrMagnitude > (t.radius + radius) * (t.radius + radius)) continue;
                for (int alt = 0; alt < 2; alt++)
                    for (int ki = 0; ki < PickKinds.Length; ki++)
                    {
                        var kind = PickKinds[ki];
                        var ml = t.mats[(int)kind * 2 + alt];
                        if (ml == null) continue;
                        foreach (var m in ml)
                            if (((Vector3)m.GetColumn(3) - at).sqrMagnitude < r2)
                                list.Add(new Item { kind = (int)kind, alt = alt == 1, m = m });
                    }
            }
        }
        // sticks: fallen branches, logs, twigs, driftwood; rocks: stones, pebbles, scree (the common floor litter counts too)
        static readonly P[] PickKinds = { P.Branch, P.Log, P.Twigs, P.Driftwood, P.Stone, P.Pebbles, P.Scree };

        /// <summary>Take it off the floor (or out of the dropped ones).</summary>
        public void Take(in Item item)
        {
            var at = item.Pos;
            for (int i = 0; i < dropped.Count; i++)
                if ((dropped[i].Pos - at).sqrMagnitude < 1e-6f) { dropped.RemoveAt(i); return; }
            taken.Add(SpotKey(at));
            int slot = item.kind * 2 + (item.alt ? 1 : 0);
            foreach (var t in tiles.Values)
            {
                var ml = t.mats[slot];
                if (ml == null) continue;
                for (int i = 0; i < ml.Count; i++)
                    if (((Vector3)ml[i].GetColumn(3) - at).sqrMagnitude < 1e-6f)
                    {
                        ml.RemoveAt(i); t.ranks[slot]?.RemoveAt(i); t.count--;
                        return;
                    }
            }
        }

        /// <summary>Put it down here (lying on the ground at pos, turned by yaw); the item as it now lies.</summary>
        public Item Drop(Item item, Vector3 pos, float yaw)
        {
            var dir = pos.normalized;
            var spot = world.SpotAt(dir * world.BaseR);
            var at = dir * (world.BaseR + spot.terrain - 0.02f);
            var scale = item.m.lossyScale;
            item.m = Matrix4x4.TRS(at, Orient((P)item.kind, dir * world.BaseR, EvoPlanet.FrameRotation(dir * world.BaseR) * Quaternion.Euler(0, yaw, 0)), scale);
            dropped.Add(item);
            return item;
        }

        /// <summary>The item's mesh and how long it is along its longest side (local units), for holding it.</summary>
        public Mesh ItemMesh(in Item item, out Vector3 longAxis, out float length)
        {
            var mesh = item.alt && protos2[item.kind] != null ? protos2[item.kind] : protos[item.kind];
            longAxis = Vector3.right; length = 1f;
            if (mesh == null) return null;
            var s = mesh.bounds.size;
            if (s.y >= s.x && s.y >= s.z) { longAxis = Vector3.up; length = s.y; }
            else if (s.z >= s.x) { longAxis = Vector3.forward; length = s.z; }
            else length = s.x;
            return mesh;
        }

        /// <summary>Draw one item (held in a hand) with the cover's material.</summary>
        public void DrawItem(in Item item, in Matrix4x4 m)
        {
            var mesh = ItemMesh(item, out _, out _);
            if (mesh != null) Graphics.RenderMesh(rps[item.kind], mesh, 0, m);
        }

        // ------------------------------------------------------------ icons (the inventory slot)
        const int IconLayer = 31, IconSize = 128;
        readonly Dictionary<int, RenderTexture> icons = new Dictionary<int, RenderTexture>();
        Item iconWant;                           // the next to render (RenderIcons, outside the GUI pass)
        Camera iconCam;

        static int IconKey(in Item it) => it.kind * 2 + (it.alt ? 1 : 0);

        /// <summary>A picture of the item (its own mesh and material, turned three-quarters), for the inventory slot.
        /// Null until it has been rendered: asked for here, made at the next RenderIcons.</summary>
        public Texture ItemIcon(in Item it)
        {
            if (!it.Valid) return null;
            if (icons.TryGetValue(IconKey(it), out var rt) && rt != null && rt.IsCreated()) return rt;
            iconWant = it;
            return null;
        }

        /// <summary>Render the icon asked for (once a frame, before the GUI).</summary>
        public void RenderIcons()
        {
            if (!iconWant.Valid) return;
            var it = iconWant; iconWant = default;
            var mesh = ItemMesh(it, out var axis, out float len);
            if (mesh == null || len < 1e-5f) return;
            if (iconCam == null)
            {
                var go = new GameObject("Evo Item Icon Camera") { hideFlags = HideFlags.HideAndDontSave };
                iconCam = go.AddComponent<Camera>();
                iconCam.enabled = false;
                iconCam.clearFlags = CameraClearFlags.SolidColor;
                iconCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                iconCam.cullingMask = 1 << IconLayer;
                iconCam.fieldOfView = 26f;
                iconCam.nearClipPlane = 0.05f; iconCam.farClipPlane = 20f;
            }
            var rt = new RenderTexture(IconSize, IconSize, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "Evo Item Icon" };
            rt.Create();
            // in the world over where it lay (so the material sees a real spot), a unit long, lying across the view
            var up = it.Pos.normalized;
            var P0 = it.Pos + up * 3f;
            var side = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var back = Vector3.Cross(side, up);
            var lie = Quaternion.AngleAxis(-25f, up) * side;              // three-quarters on
            var rot = Quaternion.AngleAxis(20f, back) * Quaternion.FromToRotation(axis, lie);
            float sc = 1f / len;
            var m = Matrix4x4.TRS(P0, rot, Vector3.one * sc) * Matrix4x4.Translate(-mesh.bounds.center);
            float dist = 0.62f / Mathf.Tan(iconCam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            var camAt = P0 + (back * 0.8f + up * 0.6f).normalized * dist;
            iconCam.transform.SetPositionAndRotation(camAt, Quaternion.LookRotation(P0 - camAt, up));
            iconCam.targetTexture = rt;
            var p = rps[it.kind];
            var rp = new RenderParams(p.material) { layer = IconLayer, camera = iconCam,
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off, receiveShadows = false };
            Graphics.RenderMesh(rp, mesh, 0, m);
            float curve = Shader.GetGlobalFloat("_EvoCurve");
            Shader.SetGlobalFloat("_EvoCurve", 0f);                        // no display bend: it's far from the view's centre
            iconCam.Render();
            Shader.SetGlobalFloat("_EvoCurve", curve);
            iconCam.targetTexture = null;
            if (icons.TryGetValue(IconKey(it), out var old) && old != null) old.Release();
            icons[IconKey(it)] = rt;
        }

        /// <summary>The ones put down (every frame, with the floor), and the ones in the air.</summary>
        void DrawDropped()
        {
            foreach (var d in dropped) DrawItem(d, d.m);
        }

        // ------------------------------------------------------------ thrown (EvoPossession.ThrowHeld)
        /// <summary>Roughly how heavy it is (kg): by kind, a twig next to nothing, a log a real load.</summary>
        public static float Mass(in Item it) => (P)it.kind switch
        {
            P.Twigs => 0.15f, P.Branch => 1.2f, P.Driftwood => 1.8f, P.Log => 6f,
            P.Pebbles => 0.3f, P.Scree => 0.9f, P.Stone => 2.5f, _ => 1f,
        };
        /// <summary>Air drag (quadratic, before dividing by mass): a stick catches the air more than a rock.</summary>
        static float Drag(in Item it) => it.IsRock ? 0.004f : 0.012f;
        const float Gravity = 9.81f;

        struct Flying
        {
            public Item item;
            public Vector3 p, v, spinAxis, from; // p: the mesh's middle (world); from: where it was let go
            public Quaternion rot;
            public float spin, sc, scTo, t;      // spin deg/s; sc: drawn scale, easing from the hand's size to its own
            public int bounces;
            public float lit;                    // a burning stick: its flame's strength (0: not lit)
            public bool sparked;                 // a rock: it has struck sparks off another already
        }
        readonly List<Flying> flying = new List<Flying>();
        /// <summary>Things in the air just now (thrown, not yet come to rest).</summary>
        public int FlyingCount => flying.Count;

        /// <summary>Something thrown came down: where, what, how far from where it was let go; lit: a burning stick;
        /// spark: a rock that struck sparks off another rock (EvoPossession sets the ground alight for both).</summary>
        public struct Landing { public Vector3 at; public Item item; public float dist; public bool rest, lit, spark; }
        /// <summary>What came down since the last look (drained by EvoPossession, on the main thread between ticks).</summary>
        public readonly List<Landing> landings = new List<Landing>();
        /// <summary>The chance a thrown rock striking another rock throws sparks that can light the ground.</summary>
        public const float SparkChance = 0.25f;

        // sparks: a brief flash where rock struck rock
        struct Spark { public Vector3 at; public float t; }
        readonly List<Spark> sparks = new List<Spark>();

        /// <summary>Let it fly: from where its middle is (drawn in the hand: rotation and scale as drawn), with this
        /// velocity (world units/s) and tumble (deg/s). It lands where it comes down, bounces a little, and lies there.
        /// lit: a burning stick's flame strength (it burns in the air).</summary>
        public void Throw(Item item, Vector3 from, Quaternion rot, float heldScale, Vector3 vel, float spin, float lit = 0f)
        {
            var mesh = ItemMesh(item, out var axis, out _);
            if (mesh == null) { landings.Add(new Landing { at = from, item = Drop(item, from, 0f), rest = true, lit = lit > 0f && !item.IsRock }); return; }
            var up = from.normalized;
            // sticks tumble end over end (about the side axis); rocks spin about a skewed one
            var side = Vector3.Cross(up, vel); if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(up, Vector3.right);
            side.Normalize();
            var spinAxis = item.IsRock ? (side + 0.6f * up + 0.4f * vel.normalized).normalized : side;
            flying.Add(new Flying { item = item, p = from, v = vel, rot = rot, spinAxis = spinAxis, spin = spin,
                                    sc = heldScale, scTo = item.m.lossyScale.x, t = 0f, bounces = 0, from = from,
                                    lit = item.IsRock ? 0f : lit });
        }

        /// <summary>Is a rock (on the floor, or put down) lying within r of a point?</summary>
        bool RockNear(Vector3 at, float r)
        {
            float r2 = r * r;
            foreach (var d in dropped) if (d.IsRock && (d.Pos - at).sqrMagnitude < r2) return true;
            foreach (var t in tiles.Values)
            {
                if (!t.built || (t.centre - at).sqrMagnitude > (t.radius + r) * (t.radius + r)) continue;
                for (int slot = 0; slot < (int)P.Count * 2; slot++)
                {
                    var k = (P)(slot >> 1);
                    if (k != P.Stone && k != P.Pebbles && k != P.Scree) continue;
                    var ml = t.mats[slot];
                    if (ml == null) continue;
                    foreach (var m in ml) if (((Vector3)m.GetColumn(3) - at).sqrMagnitude < r2) return true;
                }
            }
            return false;
        }

        float FlownFrom(Vector3 from, Vector3 to)
            => world.BaseR * Mathf.Acos(Mathf.Clamp(Vector3.Dot(from.normalized, to.normalized), -1f, 1f));

        /// <summary>Move what's in the air (every frame, drawn or not), and draw it.</summary>
        void StepFlying(float dt, bool draw)
        {
            for (int i = flying.Count - 1; i >= 0; i--)
            {
                var f = flying[i];
                var mesh = ItemMesh(f.item, out var axis, out float len);
                f.t += dt;
                float mass = Mass(f.item), drag = Drag(f.item) / mass;
                // a few substeps: a fast pebble shouldn't skip through a hillside
                int n = Mathf.Clamp(Mathf.CeilToInt(f.v.magnitude * dt / 0.25f), 1, 8);
                float h = dt / n;
                bool rest = false;
                for (int s = 0; s < n && !rest; s++)
                {
                    var up = f.p.normalized;
                    f.v += (-up * Gravity - drag * f.v.magnitude * f.v) * h;
                    f.p += f.v * h;
                    f.rot = Quaternion.AngleAxis(f.spin * h, f.spinAxis) * f.rot;
                    // the ground under it (the middle sits about half its thickness up)
                    up = f.p.normalized;
                    var spot = world.SpotAt(up * world.BaseR);
                    float ground = world.BaseR + spot.terrain + 0.5f * f.sc * (mesh != null ? mesh.bounds.extents.y * 0.6f : 0.05f);
                    float r = f.p.magnitude;
                    if (r > ground || f.t < 0.05f) continue;
                    f.p = up * ground;
                    float vn = Vector3.Dot(f.v, up);
                    var vt = f.v - vn * up;
                    // rock on rock: a hard enough knock may strike sparks (once a throw)
                    if (f.item.IsRock && !f.sparked && -vn > 2f && RockNear(f.p, 0.6f + 0.5f * f.sc * len))
                    {
                        f.sparked = true;                                   // (one roll a throw)
                        if (Random.value < SparkChance)
                        {
                            sparks.Add(new Spark { at = f.p, t = 0f });
                            landings.Add(new Landing { at = f.p, item = f.item, dist = FlownFrom(f.from, f.p), spark = true });
                        }
                    }
                    // a bounce: rocks skip on, sticks thud and slide a little; each loses most of its speed
                    float bounce = f.item.IsRock ? 0.35f : 0.2f, keep = f.item.IsRock ? 0.6f : 0.45f;
                    if (vn < 0f && -vn * bounce > 1.2f && f.bounces < 3)
                    {
                        f.v = vt * keep - vn * bounce * up;
                        f.spin *= 0.5f; f.bounces++;
                    }
                    else rest = true;
                }
                f.sc = Mathf.MoveTowards(f.sc, f.scTo, Mathf.Abs(f.sc - f.scTo) * dt * 4f + 0.01f * dt);
                if (rest || f.t > 12f)
                {
                    flying.RemoveAt(i);
                    var lying = Drop(f.item, f.p, Mathf.Repeat(f.p.x * 131f + f.p.z * 71f, 360f));
                    landings.Add(new Landing { at = f.p, item = lying, dist = FlownFrom(f.from, f.p), rest = true, lit = f.lit > 0f });
                    if (landings.Count > 64) landings.RemoveAt(0);
                    continue;
                }
                flying[i] = f;
                if (!draw || mesh == null) continue;
                DrawItem(f.item, Matrix4x4.TRS(f.p, f.rot, Vector3.one * f.sc) * Matrix4x4.Translate(-mesh.bounds.center));
                if (f.lit > 0f && world.fire != null)
                {   // still burning on the way: the flame on its far end, rising straight up
                    var end = f.p + f.rot * axis * (len * f.sc * 0.48f);
                    world.fire.Torch(end, end.normalized, Mathf.Clamp(len * f.sc * 0.45f, 0.25f, 1.2f), f.lit, null, 3.1f);
                }
            }
            // sparks: a quick bright flicker where rock struck rock
            for (int i = sparks.Count - 1; i >= 0; i--)
            {
                var sp = sparks[i]; sp.t += dt;
                if (sp.t > 0.45f) { sparks.RemoveAt(i); continue; }
                sparks[i] = sp;
                if (draw && world.fire != null)
                    world.fire.Torch(sp.at, sp.at.normalized, 0.35f, 1f - sp.t / 0.45f, null, 7.3f + i);
            }
        }
    }
}