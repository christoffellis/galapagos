using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Fishing as it's seen (TRIBAL.md section 17): where there's room to fish off the decks and jetties (EvoNests.Ways puts
    /// the places on the ways), the canoes that go out and come back under whoever's in them, a rod where someone's at it, and
    /// the catch drying on the decks.</summary>
    public sealed partial class EvoNests
    {
        /// <summary>The places to fish: where to stand, which way to look, whether it's a canoe's.</summary>
        public readonly List<(Vector3 p, Vector3 look, bool boat)> fishing = new List<(Vector3, Vector3, bool)>();
        /// <summary>Points of the ways a canoe goes by, not the boards.</summary>
        public readonly HashSet<int> waysAfloat = new HashSet<int>();
        /// <summary>Those at their work, by id (EvoCreatures.jobs), and those fishing or on their way with it, there yet or not.</summary>
        public Dictionary<long, int> jobs; public readonly HashSet<int> paddlers = new HashSet<int>();
        public int driedFish;                              // how many hang on each line
        public int canoesOut, fishCarried;                 // (out now; fish in jaws drawn so far)

        sealed class Canoe { public Vector3 at, fw, pos, dir; public readonly List<Vector3> line = new List<Vector3>(); public Vector3 rider; public bool manned; public float h; }
        readonly List<Canoe> canoes = new List<Canoe>();
        readonly List<Vector3> rods = new List<Vector3>();
        Mesh canoeMesh, rodMesh, fishMesh; int fishKey; float canoeAt; readonly Mesh[] lineMesh = new Mesh[3]; readonly int[] lineN = new int[3];

        float DeepAt(Vector3 v) => world.WaterOver(v, out float s) ? s - world.HeightP(v) : 0f;

        /// <summary>The canoes as moored, before the ways are made: one by some decks, one by each jetty.</summary>
        void Moor(Vector3 at, Vector3 fw)
        {
            at = at.normalized * world.BaseR; var c = new Canoe { at = at, fw = Vector3.ProjectOnPlane(fw, at.normalized).normalized }; c.pos = at; c.dir = c.fw;
            foreach (var o in canoesWas) if ((o.at - at).sqrMagnitude < 0.3f) { c.pos = o.pos; c.dir = o.dir; } canoes.Add(c);
        }
        readonly List<Canoe> canoesWas = new List<Canoe>();
        void Moorings()
        {
            canoesWas.Clear(); canoesWas.AddRange(canoes); canoes.Clear();
            for (int q = 0; q < decks.Count; q++)
            {
                var d = decks[q]; if (!d.on || q % 2 != 0) continue; var m = HutPlace(q); var p = m.MultiplyPoint3x4(V3(-0.4f, (q % 4 == 0 ? -1f : 1f) * (d.side + 0.78f), 0f));
                if (world.HeightP(p) < d.surf - 0.22f && !DeckAt(p, out _, 0.3f)) Moor(p, m.MultiplyVector(V3(1f, 0f, 0f)));
            }
            foreach (var w in walks) if (w.boat != default) Moor(w.boat, w.boatFw);
        }
        /// <summary>A canoe's line out over open water, clear of the decks, the walkways and the other canoes' grounds: it goes where
        /// there's most room and depth.</summary>
        void LineOut(Canoe c)
        {
            EvoPlanet.Frame(c.at, out var e, out var n, out _); float best = 0f; Vector3 way = default; int most = 0;
            for (int i = 0; i < 24; i++)
            {
                var d = e * Mathf.Cos(i * 0.2618f) + n * Mathf.Sin(i * 0.2618f); int k = 0; float deep = 0f;
                for (; k < 6; k++) { var p = (c.at + d * ((k + 1) * 1.6f)).normalized * world.BaseR; float dp = DeepAt(p); if (dp < 0.25f || DeepAt(p + Vector3.Cross(p.normalized, d) * 0.6f) < 0.15f || DeepAt(p - Vector3.Cross(p.normalized, d) * 0.6f) < 0.15f || DeckAt(p, out _, 0.55f)) break; deep += Mathf.Min(1f, dp); }
                if (k < 3) continue; var end = c.at + d * (k * 1.6f); float s = k + deep * 0.3f; foreach (var o in canoes) if (o != c && o.line.Count > 0) s -= Mathf.Max(0f, 4f - (o.line[o.line.Count - 1] - end).magnitude); s += 0.4f * Mathf.Abs(Vector3.Dot(d, c.fw));
                if (s > best) { best = s; way = d; most = k; }
            }
            c.line.Clear(); if (most == 0) return; c.line.Add(c.at); for (int k = 0; k < most; k++) c.line.Add((c.at + way * ((k + 1) * 1.6f)).normalized * world.BaseR);
        }

        /// <summary>Is this one in a canoe? It takes the canoe along.</summary>
        bool Aboard(int id, Vector3 p, out float h)
        {
            h = 0f; if (canoes.Count == 0 || (!paddlers.Contains(id) && !onWays.Contains(id))) return false; Canoe b = null; float bd = 0.75f; p = p.normalized * world.BaseR;
            foreach (var c in canoes) for (int i = 1; i < c.line.Count; i++) { float d = FromSeg(p, c.line[i - 1], c.line[i]); if (d < bd) { bd = d; b = c; } }
            if (b == null || !world.WaterOver(p, out float s)) return false; b.rider = p; b.manned = true; h = s + 0.0f; return true;
        }

        void DrawFishing(bool near)
        {
            float now = Time.realtimeSinceStartup, dt = Mathf.Clamp(now - canoeAt, 0f, 0.1f); canoeAt = now; canoesOut = 0; if (culture == null || !near) return;
            if ((canoes.Count > 0 || rods.Count > 0 || decksOn > 0) && (fishKey != culture.Key || canoeMesh == null)) MakeFishing();
            foreach (var c in canoes)
            {
                var up = c.pos.normalized; var to = c.manned ? c.rider : c.at; var d = Vector3.ProjectOnPlane(to - c.pos, up); float l = d.magnitude; var want = c.manned || l > 0.4f ? l > 0.02f ? d / l : c.dir : c.fw;
                if (c.manned && c.line.Count > 1) want = Vector3.ProjectOnPlane(c.line[c.line.Count - 1] - c.line[0], up).normalized;     // (along its line, out and back: it's as good a bow as a stern)
                if (Vector3.Dot(want, c.dir) < 0f) want = -want;
                c.dir = Vector3.ProjectOnPlane(Vector3.Slerp(c.dir, want, builtAtOnce ? 1f : 1f - Mathf.Exp(-2.6f * dt)), up).normalized; if (c.dir.sqrMagnitude < 0.5f) c.dir = c.fw;
                c.pos = (builtAtOnce || c.manned && l > 3f ? to : Vector3.MoveTowards(c.pos, to, dt * (c.manned ? 6f : 1.3f))).normalized * world.BaseR; if ((c.pos - c.at).magnitude > 1.2f) canoesOut++;
                up = c.pos.normalized; if (!world.WaterOver(c.pos, out float s)) s = world.HeightP(c.pos) + 0.12f; float ph = c.at.x * 3f, bob = 0.016f * Mathf.Sin(now * 1.7f + ph);
                var rot = Quaternion.LookRotation(Vector3.Cross(c.dir, up), up) * Quaternion.Euler(2.2f * Mathf.Sin(now * 1.3f + ph), 0f, 1.2f * Mathf.Sin(now * 1.1f + ph)); Add(canoeMesh, Matrix4x4.TRS(up * (world.BaseR + s + bob), rot, Vector3.one) * Matrix4x4.Translate(Vector3.down * Lift)); c.manned = false;
            }
            // a rod where someone stands fishing
            foreach (var p in rods) foreach (var (at, look, boat) in fishing)
                if (!boat && (at - p.normalized * world.BaseR).sqrMagnitude < 1f) { var up = at.normalized; var f = Vector3.ProjectOnPlane(look - at, up).normalized; if (!DeckAt(at, out float h)) continue; float s = world.WaterOver(at + f * 2f, out float ws) ? ws : h - 0.5f; Add(rodMesh, Matrix4x4.TRS(up * (world.BaseR + h), Quaternion.LookRotation(Vector3.Cross(f * campSx, up), up), Vector3.one) * Matrix4x4.Translate(Vector3.down * Lift)); break; }
            rods.Clear();
        }
        void MakeFishing()
        {
            fishKey = culture.Key; Drop(ref canoeMesh); Drop(ref rodMesh); Drop(ref fishMesh); var c = culture; var up = CampKit.Up;
            var k = new CampKit(c.seed * 71, campSx) { xf = Matrix4x4.Translate(up * Lift) }; Boat(k, Vector3.zero, 0f, c); canoeMesh = k.Done("Canoe");
            k = new CampKit(c.seed * 73, campSx) { xf = Matrix4x4.Translate(up * Lift) };
            {   // on a forked stick at the edge, its line down to a float
                var tip = V3(1.75f, 0.12f, 1.05f); k.Tube(new[] { V3(-0.2f, 0.34f, 0.12f), V3(0.32f, 0.3f, 0.42f), V3(1.05f, 0.21f, 0.83f), tip }, t => 0.024f - 0.015f * t, 7, c.pole, CampKit.Pole); k.Stick(V3(0.32f, 0.3f, -0.1f), V3(0.32f, 0.3f, 0.4f), 0.03f, c.pole, false, 0.01f, 0f);
                k.Tube(new[] { tip, V3(1.79f, 0.12f, 0.4f), V3(1.86f, 0.12f, -0.38f) }, _ => 0.006f, 3, c.cord, CampKit.Straw); k.Blob(V3(1.86f, 0.12f, -0.4f), V3(0.045f, 0.045f, 0.06f), 0f, c.paint, CampKit.Plain, 0.05f, true);
            }
            rodMesh = k.Done("Rod");
            k = new CampKit(c.seed * 79, campSx); Fishes(k, V3(-0.1f, 0f, 0.17f), V3(0.1f, 0f, 0.17f), 0f, 1); fishMesh = k.Done("Fish");
        }
        /// <summary>A fish in the jaws of one bringing it home, across them.</summary>
        public void DrawFishCarried(in Matrix4x4 w) { if (fishMesh == null) return; fishCarried++; Graphics.RenderMesh(rp, fishMesh, 0, w * Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0f, 0f, 90f), Vector3.one * 1.3f)); }

        /// <summary>The catch drying on a deck's line (every third deck has one), as many as they've caught of late.</summary>
        void DrawDried(int q, Deck d, in Matrix4x4 at)
        {
            if (q % 3 != 1 || driedFish <= 0) return; int v = q / 3 % 3; int sig = driedFish * 1000 + Mathf.RoundToInt(d.side * 100f) + Mathf.RoundToInt(d.back * 7f) + d.meshKey;
            if (lineMesh[v] == null || lineN[v] != sig) { Drop(ref lineMesh[v]); var c = culture; var k = new CampKit(c.seed * 37 + q, campSx) { xf = Matrix4x4.Translate(CampKit.Up * Lift) }; Fishes(k, d.lineA, d.lineB, 0.11f, Mathf.Min(6, driedFish)); lineMesh[v] = k.Done("Drying"); lineN[v] = sig; }
            Add(lineMesh[v], at);
        }
    }
}
