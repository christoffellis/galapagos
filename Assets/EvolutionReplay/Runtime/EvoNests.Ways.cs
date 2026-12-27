using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The ways over the water, for the people who live out there (TRIBAL.md section 17): the decks and walkways as drawn
    /// (EvoNests.Water), as a tree of points from each hut's inside out by its door and along the boards to the bank. The sim
    /// walks villagers along it (SimKernel.WayAim). A point comes after the one it leads to; one at the bank leads to none (-1).</summary>
    public sealed partial class EvoNests
    {
        public readonly List<(Vector3 p, int to)> ways = new List<(Vector3, int)>();
        public int waysV, waysHuts;                        // changed (a new number each time); huts out there that have a way

        void NoWays() { waysHuts = 0; fishing.Clear(); waysAfloat.Clear(); if (ways.Count == 0) return; ways.Clear(); waysV++; }

        void MakeWays()
        {
            Moorings(); if (decksOn == 0 && jettiesOn == 0) { NoWays(); return; }
            var pt = new List<Vector3>(); var h = new List<float>(); var next = new List<List<int>>(); var on = new List<int>[decks.Count]; var inside = new int[decks.Count];
            int Point(Vector3 p, float height) { pt.Add(p.normalized * world.BaseR); h.Add(height); next.Add(new List<int>()); return pt.Count - 1; }
            void Tie(int a, int b) { if (a == b || next[a].Contains(b)) return; next[a].Add(b); next[b].Add(a); }
            Vector3 In(Deck d, Vector3 p) { var o = d.inv.MultiplyPoint3x4(p.normalized * (world.BaseR + d.h)); o.z = 0f; return o; }
            bool Over(Deck d, Vector3 o) => o.x > -d.back - 0.05f && o.x < d.front + 0.05f && Mathf.Abs(o.y) < d.side + 0.05f;
            bool Clear(Vector3 a, Vector3 b)
            {   // (not through a hut)
                foreach (var d in decks)
                {
                    if (!d.on || (d.p - a).sqrMagnitude > 64f) continue; Vector3 p = In(d, a), q = In(d, b), v = q - p; float t = Mathf.Clamp01(-Vector3.Dot(p, v) / Mathf.Max(1e-6f, v.sqrMagnitude));
                    if ((p + v * t).magnitude < (d.side - 0.45f) * 0.85f) return false;
                }
                return true;
            }
            // the decks: inside the hut, before its door, the corners round it
            for (int q = 0; q < decks.Count; q++)
            {
                inside[q] = -1; var d = decks[q]; if (!d.on || q >= stands.Count || stands[q].d == null) continue; var m = HutPlace(q); var door = V3(1.9f, 0f, 0f);
                foreach (var w in stands[q].doors) if (w.z < 0.05f) { door = w.at + w.dir * 0.8f; break; } door.z = 0f;
                inside[q] = Point(d.p, d.h); on[q] = new List<int> { Point(m.MultiplyPoint3x4(door), d.h) }; float x0 = 0.3f - d.back, x1 = d.front - 0.8f, y = d.side - 0.22f; Tie(inside[q], on[q][0]);
                foreach (var c in new[] { V3(x1, y, 0f), V3(x1, -y, 0f), V3(x0 + 0.4f, y, 0f), V3(x0 + 0.4f, -y, 0f), V3(x0, 0f, 0f) }) on[q].Add(Point(m.MultiplyPoint3x4(c), d.h));
            }
            // the walkways, a point a metre
            var firstWalk = pt.Count; var ofWalk = new List<int>();
            for (int w = 0; w < walks.Count; w++)
            {
                var at = walks[w].at; int last = -1; for (int i = 0; i < at.Count; i++)
                {
                    if (i > 0 && i < at.Count - 1 && (at[i].p - at[last < 0 ? 0 : lastI].p).magnitude < 0.95f) continue;
                    int k = Point(at[i].p, at[i].h); ofWalk.Add(w); if (last >= 0 && Clear(pt[last], pt[k])) Tie(last, k); last = k; lastI = i;
                }
            }
            // where they meet: a walkway's points on a deck, a deck that touches another, walkways that cross
            for (int q = 0; q < decks.Count; q++)
            {
                if (inside[q] < 0) continue; int own = on[q].Count;
                for (int k = 0; k < pt.Count; k++) if (!on[q].Contains(k) && System.Array.IndexOf(inside, k) < 0 && (pt[k] - pt[inside[q]]).sqrMagnitude < 25f && Over(decks[q], In(decks[q], pt[k]))) on[q].Add(k);
                for (int a = 0; a < on[q].Count; a++) for (int b = Mathf.Max(a + 1, 0); b < on[q].Count; b++) if ((a < own || b < own || (pt[on[q][a]] - pt[on[q][b]]).magnitude < 1.5f) && Clear(pt[on[q][a]], pt[on[q][b]])) Tie(on[q][a], on[q][b]);
            }
            for (int a = firstWalk; a < pt.Count; a++) for (int b = a + 1; b < pt.Count; b++) if (ofWalk[a - firstWalk] != ofWalk[b - firstWalk] && (pt[a] - pt[b]).magnitude < 0.9f && Mathf.Abs(h[a] - h[b]) < 0.4f && Clear(pt[a], pt[b])) Tie(a, b);
            // where to fish: off the back of each deck, off a jetty's end, and out from each canoe
            var spots = new List<(int k, Vector3 look, int boat)>();
            for (int q = 0; q < decks.Count; q++)
            {
                if (inside[q] < 0) continue; var m = HutPlace(q); int here = 0; foreach (int c in new[] { 5, 3, 4 }) { if (here == 2 || (c == 5 && q % 3 == 0) || (c == 3 && (q % 3 == 1 || q % 4 == 2)) || (c == 4 && q % 4 == 0)) continue; var p = pt[on[q][c]]; var o = Vector3.ProjectOnPlane(c == 5 ? p - pt[inside[q]] : m.MultiplyVector(V3(0f, c == 3 ? 1f : -1f, 0f)), p.normalized).normalized; if (DeepAt(p + o * 1.4f) > 0.2f && !DeckAt(p + o * 1.6f, out _)) { spots.Add((on[q][c], p + o * 5f, -1)); here++; } }      // (not behind the net, the drying line or the canoe)
            }
            for (int w = 0; w < walks.Count; w++)
            {
                if (!walks[w].jetty || walks[w].at.Count < 3) continue; int last = -1; for (int k = firstWalk; k < firstWalk + ofWalk.Count; k++) if (ofWalk[k - firstWalk] == w) last = k; if (last < 0) continue;
                var at = walks[w].at; var a = at[at.Count - 1].p; var o = Vector3.ProjectOnPlane(a - at[at.Count - 3].p, a.normalized).normalized; var sd = Vector3.Cross(a.normalized, o);
                foreach (float s in new[] { -0.55f, 0.55f }) { int k = Point(a - o * 0.35f + sd * s, at[at.Count - 1].h); Tie(k, last); if (DeepAt(a + o * 1.2f) > 0.2f) spots.Add((k, pt[k] + o * 5f, -1)); }
            }
            int boards = pt.Count; var afloat = new HashSet<int>();
            for (int z = 0; z < canoes.Count; z++)
            {   // aboard from the nearest boards
                var c = canoes[z]; LineOut(c); if (c.line.Count == 0) continue; int near = -1; float bd = 3f; for (int k = firstWalk; k < boards; k++) { float d = (pt[k] - c.at).magnitude; if (d < bd) { bd = d; near = k; } }
                for (int q = 0; q < decks.Count; q++) if (inside[q] >= 0) for (int i = 1; i < 6; i++) { float d = (pt[on[q][i]] - c.at).magnitude; if (d < bd && Clear(pt[on[q][i]], c.at)) { bd = d; near = on[q][i]; } } if (near < 0) { c.line.Clear(); continue; }
                int was2 = near; foreach (var p in c.line) { int k = Point(p, h[near]); afloat.Add(k); Tie(was2, k); was2 = k; } spots.Add((was2, pt[was2] * 2f - c.line[c.line.Count - 2], z));
            }
            // the shortest way home from each: on the boards, then over land from where it leaves them (wading there counts dear)
            float Walk(Vector3 a)
            {
                float l = (homeP - a).magnitude, c = 0f; int m = Mathf.Clamp(Mathf.CeilToInt(l / 0.5f), 1, 100);
                for (int i = 0; i < m; i++) { var p = Vector3.Lerp(a, homeP, (i + 0.5f) / m).normalized * world.BaseR; c += l / m * (world.SpotAt(p).wet || world.WaterOver(p, out _) ? 8f : 1f); }
                return c;
            }
            int n = pt.Count; var far = new float[n]; var to = new int[n]; var done = new bool[n];
            for (int k = 0; k < n; k++) { to[k] = -1; far[k] = !afloat.Contains(k) && System.Array.IndexOf(inside, k) < 0 && !world.WaterOver(pt[k], out _) && !world.SpotAt(pt[k]).wet && h[k] - world.HeightP(pt[k]) < 0.42f ? Walk(pt[k]) : 1e9f; }
            for (int t = 0; t < n; t++)
            {
                int b = -1; for (int k = 0; k < n; k++) if (!done[k] && far[k] < 1e8f && (b < 0 || far[k] < far[b])) b = k; if (b < 0) break; done[b] = true;
                foreach (int k in next[b]) { float l = far[b] + (pt[b] - pt[k]).magnitude; if (!done[k] && l < far[k]) { far[k] = l; to[k] = b; } }
            }
            // kept: what the huts need
            var was = new List<(Vector3 p, int to)>(ways); ways.Clear(); waysHuts = 0; var kept = new int[n]; for (int k = 0; k < n; k++) kept[k] = -1; var line = new List<int>();
            for (int q = 0; q < decks.Count; q++)
            {
                if (inside[q] < 0 || far[inside[q]] > 1e8f) continue; line.Clear(); for (int k = inside[q]; k >= 0 && kept[k] < 0; k = to[k]) line.Add(k); if (ways.Count + line.Count > SimKernel.NWAY) continue;
                for (int i = line.Count - 1; i >= 0; i--) { int k = line[i]; kept[k] = ways.Count; ways.Add((pt[k], to[k] < 0 ? -1 : kept[to[k]])); } waysHuts++;
            }
            spots.Sort((a, b) => (a.boat < 0) != (b.boat < 0) ? (a.boat < 0 ? 1 : -1) : a.k.CompareTo(b.k)); fishing.Clear(); foreach (var (at, look, z) in spots)      // (the canoes first)
            {
                if (fishing.Count == SimKernel.NFISH || far[at] > 1e8f) continue; line.Clear(); for (int k = at; k >= 0 && kept[k] < 0; k = to[k]) line.Add(k); if (ways.Count + line.Count > SimKernel.NWAY) continue;
                for (int i = line.Count - 1; i >= 0; i--) { int k = line[i]; kept[k] = ways.Count; ways.Add((pt[k], to[k] < 0 ? -1 : kept[to[k]])); } fishing.Add((pt[at], look, z >= 0));
            }
            waysAfloat.Clear(); foreach (int k in afloat) if (kept[k] >= 0) waysAfloat.Add(kept[k]);
            bool same = was.Count == ways.Count; for (int i = 0; same && i < was.Count; i++) same = was[i].to == ways[i].to && (was[i].p - ways[i].p).sqrMagnitude < 1e-6f; if (!same) waysV++;
        }
        int lastI;
    }
}
