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
            public bool IsRock => kind == (int)P.Stone;
            public Vector3 Pos => m.GetColumn(3);
            public string Name => IsRock ? "rock" : "stick";
        }

        static bool Pickable(P k) => k == P.Branch || k == P.Log || k == P.Stone;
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
                    foreach (var k in new[] { P.Branch, P.Log, P.Stone })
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

        /// <summary>Put it down here (lying on the ground at pos, turned by yaw).</summary>
        public void Drop(Item item, Vector3 pos, float yaw)
        {
            var dir = pos.normalized;
            var spot = world.SpotAt(dir * world.BaseR);
            var at = dir * (world.BaseR + spot.terrain - 0.02f);
            var scale = item.m.lossyScale;
            item.m = Matrix4x4.TRS(at, Orient((P)item.kind, dir * world.BaseR, EvoPlanet.FrameRotation(dir * world.BaseR) * Quaternion.Euler(0, yaw, 0)), scale);
            dropped.Add(item);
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

        /// <summary>The ones put down (every frame, with the floor).</summary>
        void DrawDropped()
        {
            foreach (var d in dropped) DrawItem(d, d.m);
        }
    }
}
