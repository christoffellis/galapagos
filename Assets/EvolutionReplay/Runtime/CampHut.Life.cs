using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>What a shaped hut gathers of itself, from how its shapes stand to each other (TRIBAL.md section 15): a rail
    /// round a terrace someone can walk out on, a line hung between two that stand near, creepers up a tall blank wall, pots
    /// in a corner, struts under an overhang, stepping stones from door to door. Worked out again with every change. Each
    /// has its own seed, so dragging one shape doesn't stir the rest.</summary>
    public sealed partial class CampHut
    {
        /// <summary>How many of each a design last gathered (for the checks).</summary>
        public struct Gathered { public int rails, lines, creepers, pots, struts, stones; public override string ToString() => $"{rails} rails, {lines} lines, {creepers} creepers, {pots} pots, {struts} struts, {stones} stones"; }
        public static Gathered GatheredBy(HutDesign d, CampCulture cult, int seed) => new Blocks(d, cult, seed, true, 1f).Make().got;

        sealed partial class Blocks
        {
            public Gathered got;

            void Life()
            {
                Rails(); Lines(); if (c.wall != HutWall.Hide) Creepers(); Struts(); Pots(); Stones();
            }

            /// <summary>0..1, the same every time for the same thing.</summary>
            float Of(int a, int b, int q = 0) { unchecked { uint h = (uint)(seed * 73856093) ^ (uint)(a * 19349663) ^ (uint)(b * 83492791) ^ (uint)(q * 26544357); h ^= h >> 13; h *= 1274126177u; h ^= h >> 16; return (h & 0xffffff) / 16777216f; } }
            void Own(int a, int b) => k.Seed(seed * 9973 + a * 389 + b * 37);
            const float Bound = HutDesign.Reach + 0.25f;
            /// <summary>Room to stand something m wide: outside every shape and doorway.</summary>
            bool Room(Vector3 p, float m)
            {
                if (new Vector2(p.x, p.y).magnitude > Bound || Within(d, p + Up * 0.12f, -1, -m)) return false;
                foreach (var w in doors) { var o = p - w.at; o.z = 0f; float f = Vector3.Dot(o, w.dir), s = Mathf.Abs(o.x * w.dir.y - o.y * w.dir.x); if (w.z < 0.05f && f > -0.2f && f < 0.95f && s < 0.42f + m) return false; if (w.z > 0.05f && f > -0.1f && f < 1.7f && s < 0.3f + m) return false; }
                return true;
            }

            /// <summary>Round the open edge of a flat top that a door opens onto.</summary>
            void Rails()
            {
                for (int i = 0; i < d.Count; i++)
                {
                    var p = d.pieces[i]; float top = z[i] + p.h; if (!p.Flat) continue; int by = doors.FindIndex(w => w.z > 0.3f && Mathf.Abs(w.z - top) < 0.06f && p.TopOver(w.at.x, w.at.y)); if (by < 0) continue;
                    var dw = doors[by]; Outline(p, out var pts, out var cum); var W = Placer(i); float per = cum[cum.Length - 1] * (1f - p.taper); int n = Mathf.Max(6, Mathf.RoundToInt(per / 0.36f)); Own(1, i);
                    var foot = new Vector3?[n];
                    for (int q = 0; q < n; q++)
                    {
                        var o = Round(pts, cum, q / (float)n) * ((1f - p.taper) * 0.95f); var at = W(o.x, o.y, p.h); if (Within(d, at + Up * 0.15f, i, -0.07f)) continue;
                        var e = at - dw.at; float f = Vector3.Dot(e, dw.dir), s = Mathf.Abs(e.x * dw.dir.y - e.y * dw.dir.x); if (f > 0f && s < 0.34f) continue;      // (the way to the ladder)
                        foot[q] = at;
                    }
                    for (int q = 0; q < n; q++)
                    {
                        if (!(foot[q] is Vector3 a)) continue; float h = 0.3f + 0.04f * Of(i, q, 1); k.Stick(a - Up * 0.04f, a + Up * h, 0.024f, c.pole, far, 0.03f, 0.3f);
                        if (!(foot[(q + 1) % n] is Vector3 b)) continue; got.rails++;
                        foreach (float t in new[] { 0.55f, 0.92f }) k.Stick(a + Up * (h * t), b + Up * (0.31f * t), 0.015f, c.pole, far, 0.04f, 0f);
                        if (!far) k.Lash(a + Up * (h * 0.92f), Up, 0.026f, c.cord, 0.05f);
                    }
                }
            }

            /// <summary>A cord between two shapes that stand near each other, with skins and strips of colour on it.</summary>
            void Lines()
            {
                for (int i = 0; i < d.Count && got.lines < 3; i++) for (int j = i + 1; j < d.Count && got.lines < 3; j++)
                {
                    var p = d.pieces[i]; var q = d.pieces[j]; if (z[i] > 0.05f || z[j] > 0.05f || p.kind == PieceKind.Wedge || q.kind == PieceKind.Wedge) continue;
                    float hang = Mathf.Min(1.15f, Mathf.Min(p.h, q.h) * 0.86f); if (hang < 0.6f) continue; float to = Mathf.Atan2(q.y - p.y, q.x - p.x) * Mathf.Rad2Deg;
                    if (!FaceAt(d, i, to - p.turn, hang / p.h, out var a, out var na) || !FaceAt(d, j, to + 180f - q.turn, hang / q.h, out var b, out var nb)) continue;
                    var ab = b - a; float L = ab.magnitude; if (L < 0.45f || L > 2.2f || Vector3.Dot(ab, na) <= 0f || Vector3.Dot(ab, nb) >= 0f) continue;
                    bool clear = true; for (float t = 0.12f; t < 0.9f && clear; t += 0.08f) clear = !Within(d, Vector3.Lerp(a, b, t) - Up * 0.1f, -1, -0.03f); if (!clear) continue;
                    foreach (var w in doors) if (w.z < 0.05f) for (float t = 0f; t <= 1f; t += 0.1f) { var m = Vector3.Lerp(a, b, t) - w.at; if (Vector3.Dot(m, w.dir) is > -0.1f and < 1.1f && Mathf.Abs(m.x * w.dir.y - m.y * w.dir.x) < 0.36f) clear = false; } if (!clear) continue;
                    got.lines++; Own(2, i * 16 + j); a += na * 0.05f; b += nb * 0.05f; ab = b - a; float sag = 0.05f + 0.07f * L; Vector3 On(float t) => a + ab * t - Up * (sag * 4f * t * (1f - t));
                    int ns = far ? 5 : 10; var run = new Vector3[ns]; for (int s = 0; s < ns; s++) run[s] = On(s / (ns - 1f)); k.Tube(run, _ => 0.013f, far ? 3 : 5, c.cord, CampKit.Straw);
                    var al = ab.normalized; var side = new Vector3(-al.y, al.x, 0f).normalized; int nf = Mathf.Max(2, Mathf.RoundToInt(L / 0.24f));
                    for (int f = 0; f < nf; f++)
                    {
                        float t = (f + 0.5f) / nf, r = Of(i * 16 + j, f, 2); bool skin = r > 0.62f; float w = skin ? 0.115f : 0.065f, h = skin ? 0.28f : 0.19f; var at = On(t); var cc = skin ? c.hide : r < 0.22f ? c.paint : r < 0.42f ? c.paint2 : c.straw; float sw = (r - 0.5f) * 0.09f;
                        k.Surface((u, v) => at + al * ((u - 0.5f) * 2f * w * (skin ? 1f - 0.25f * Mathf.Sin(v * 3.1f) : 1f - 0.85f * v)) - Up * (h * v - 0.004f) + side * (sw * v * v + 0.012f * Mathf.Sin(u * 5f + f)), far ? 1 : 4, far ? 1 : 4, (u, v) => CampKit.Mul(cc, 1.05f - 0.2f * v), CampKit.Hide, 0.4f, 0.4f, _ => side, true);
                    }
                }
            }

            /// <summary>Up the tall walls with nothing in them.</summary>
            void Creepers()
            {
                float off = c.wall == HutWall.Stone ? 0.15f : 0.085f;
                for (int i = 0; i < d.Count && got.creepers < 4; i++)
                {
                    var p = d.pieces[i]; if (!p.Flat || p.kind == PieceKind.Posts || !p.AsWall || z[i] > 0.05f || p.h < 0.85f) continue; int grown = 0;
                    for (int q = 0; q < 7 && grown < 2; q++)
                    {
                        float deg = (q + 0.6f * Of(i, q, 3)) * 360f / 7f; if (Of(i, q, 4) > 0.55f) continue; var run = new List<Vector3>(); var outs = new List<Vector3>(); float tall = p.h * (0.7f + 0.28f * Of(i, q, 5)), ph = 6f * Of(i, q, 6);
                        for (float h = 0.02f; h < tall; h += 0.09f)
                        {
                            if (!FaceAt(d, i, deg + 9f * Mathf.Sin(h * 5f + ph) * Mathf.Min(1f, h * 3f), Mathf.Min(0.97f, h / p.h), out var at, out var n) || Within(d, at + n * 0.12f, i, -0.05f) || !Clear(at, 0.12f)) break;
                            run.Add(at + n * off); outs.Add(n);
                        }
                        if (run.Count < 6 || !Clear(run[0] + Up * 0.2f, 0.3f)) continue; grown++; got.creepers++; Own(3, i * 8 + q); k.Tube(run.ToArray(), f => 0.02f * (1f - 0.7f * f), far ? 3 : 5, CampKit.Mul(c.bark, 0.9f), CampKit.Pole);
                        int per = far ? 3 : 11;
                        for (int s = 1; s < run.Count; s++) for (int l = 0; l < per; l++)
                        {
                            var n = outs[s]; var sd = new Vector3(-n.y, n.x, 0f); float spread = 0.21f * (1f - 0.5f * s / run.Count) + 0.03f; float x = k.R(-1f, 1f) * spread, y = k.R(-0.06f, 0.06f), g = k.R(0.036f, 0.062f) * (far ? 1.9f : 1f); var at = run[s] + sd * x + Up * y + n * k.R(0f, 0.035f);
                            if (!Clear(at, 0.03f)) continue; k.Blob(at, new Vector3(0.016f, g, g * 0.85f), Mathf.Atan2(n.y, n.x) + k.R(-0.5f, 0.5f), k.Vary(CampKit.Mul(c.leaf, k.R(0.85f, 1.2f)), 0.15f), CampKit.Leaf, 0.05f, true);
                            if (!far && k.R() < 0.035f) k.Blob(at + n * 0.03f, Vector3.one * 0.022f, 0f, c.paint, CampKit.Plain, 0f, true);
                        }
                    }
                }
            }

            /// <summary>Under what hangs out over the wall it stands on.</summary>
            void Struts()
            {
                for (int j = 0; j < d.Count; j++)
                {
                    var p = d.pieces[j]; int i = p.on; if (i < 0 || i >= d.Count || p.kind == PieceKind.Wedge) continue; var b = d.pieces[i]; if (b.kind == PieceKind.Posts || !b.Flat || z[j] < 0.5f) continue;
                    for (int q = 0; q < 12; q++)
                    {
                        float deg = q * 30f + (p.Oval ? 0f : 15f); if (!FaceAt(d, j, deg, 0.01f, out var e, out var n)) continue; if (b.TopOver(e.x, e.y)) continue; var from = b.Own(e.x, e.y);
                        if (!FaceAt(d, i, Mathf.Atan2(from.y, from.x) * Mathf.Rad2Deg, Mathf.Max(0.1f, 1f - 0.42f / b.h), out var a, out var na)) continue; float outby = Vector3.Dot(e - a, na); if (outby < 0.14f) continue;
                        var tip = e - n * 0.05f; tip.z = z[j] + 0.02f; if (Within(d, Vector3.Lerp(a, tip, 0.6f), i, 0f) || !Clear(a, 0.08f)) continue; got.struts++; Own(4, j * 16 + q); k.Stick(a - na * 0.03f, tip, 0.036f, c.pole, far, 0.02f, 0.2f);
                    }
                }
            }

            /// <summary>Pots and baskets, where two shapes make a corner.</summary>
            void Pots()
            {
                for (int i = 0; i < d.Count && got.pots < 4; i++) for (int j = 0; j < d.Count && got.pots < 4; j++)
                {
                    if (i == j || z[i] > 0.05f || z[j] > 0.05f || d.pieces[i].kind == PieceKind.Posts || d.pieces[j].kind == PieceKind.Posts || i > j) continue; bool was = false; int put = 0;
                    for (int q = 0; q <= 60 && put < 2; q++)
                    {
                        if (!FaceAt(d, i, q * 6f, 0.1f, out var at, out var n)) continue; bool now = Within(d, new Vector3(at.x, at.y, 0.1f), i, 0f) && d.pieces[j].Has(Under(j, at), 0f); bool turn = q > 0 && now != was; was = now; if (!turn) continue;
                        var away = new Vector3(at.x - d.pieces[j].x, at.y - d.pieces[j].y, 0f).normalized; var o = (n + away).normalized; float r = 0.2f; var spot = new Vector3(at.x, at.y, 0f); while (r < 0.6f && !Room(spot + o * r, 0.13f)) r += 0.05f; if (r >= 0.6f) continue;
                        put++; got.pots++; Own(5, i * 256 + j * 8 + put); spot += o * r; Pot(spot, k.R(0.1f, 0.13f), k.R() < 0.5f); var by = spot + new Vector3(-o.y, o.x, 0f) * 0.2f + o * 0.07f; if (Room(by, 0.08f)) Pot(by, k.R(0.06f, 0.085f), k.R() < 0.5f);
                    }
                }
            }
            Vector3 Under(int j, Vector3 at) { var o = d.pieces[j].Own(at.x, at.y); return new Vector3(o.x, o.y, 0.1f); }
            void Pot(Vector3 p, float r, bool wicker) => k.Pot(p, r, wicker, c, far);

            /// <summary>Flat stones trodden in from door to door.</summary>
            void Stones()
            {
                var on = doors.FindAll(w => w.z < 0.05f);
                for (int i = 1; i < on.Count; i++)
                {
                    int m = 0; for (int j = 1; j < i; j++) if ((on[j].at - on[i].at).sqrMagnitude < (on[m].at - on[i].at).sqrMagnitude) m = j;
                    Vector3 a = on[m].at + on[m].dir * 0.85f, b = on[i].at + on[i].dir * 0.85f, mid = (a + b) * 0.5f + (on[m].dir + on[i].dir) * 0.25f; a.z = b.z = mid.z = 0f; float L = (mid - a).magnitude + (b - mid).magnitude; if (L < 0.5f || L > 4.5f) continue; int n = Mathf.Max(2, Mathf.RoundToInt(L / 0.31f)); Own(6, i);
                    for (int q = 0; q <= n; q++)
                    {
                        float t = q / (float)n; var p = Vector3.Lerp(Vector3.Lerp(a, mid, t), Vector3.Lerp(mid, b, t), t) + new Vector3(k.R(-0.04f, 0.04f), k.R(-0.04f, 0.04f), 0f); float r = k.R(0.125f, 0.165f), yaw = k.R(0f, 6f); var cc = k.Vary(CampKit.Mul(c.stone, 1.3f), 0.12f); if (Within(d, p + Up * 0.1f, -1, -0.1f) || new Vector2(p.x, p.y).magnitude > Bound + 0.4f) continue;
                        got.stones++; k.Blob(p + Up * 0.014f, new Vector3(r, r * 0.8f, 0.036f), yaw, cc, CampKit.Stone, 0.2f, far);
                    }
                }
            }
        }
    }
}
