using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay
{
    /// <summary>The species timeline: time runs left to right, each species is a band in its own lane whose thickness is
    /// its population, and a new species leaves its parent's band on a smooth ease-out curve (quick off the parent, then
    /// settling gently into its own lane). Lanes follow the family tree (each child right below its parent's subtree),
    /// so related species sit together. Shown in the journal (Species tab) while playing, and with Y while watching.</summary>
    public sealed partial class EvoReplayDirector
    {
        bool showSpeciesTimeline;
        int tlHover = -1;

        Rect SpeciesTimelineRect
        {
            get
            {
                float w = Mathf.Min(1100f, Screen.width - 2 * Margin - 40), h = Mathf.Min(460f, Screen.height - TimelineH - 4 * Margin - 60);
                return new Rect((Screen.width - w) / 2, Screen.height - TimelineH - 2 * Margin - h - 12, w, h);
            }
        }

        /// <summary>Watch mode (Y): the timeline as a card above the playback bar.</summary>
        void SpeciesTimelineCard()
        {
            if (!showSpeciesTimeline) return;
            var r = SpeciesTimelineRect;
            EvoUI.Card(r);
            GUI.Label(new Rect(r.x + 18, r.y + 10, r.width - 36, 24), "Species timeline", EvoUI.heading);
            GUI.Label(new Rect(r.x + 18, r.y + 34, r.width - 36, 18), "band thickness = population  ·  branches = new species  ·  Y to close", EvoUI.small);
            SpeciesTimeline(new Rect(r.x + 18, r.y + 58, r.width - 36, r.height - 70), EvoUI.Ink, false);
        }

        /// <summary>Ease-out: fast at first, slowing to a stop (cubic).</summary>
        static float EaseOut(float u) { u = Mathf.Clamp01(u); float v = 1f - u; return 1f - v * v * v; }

        /// <summary>A species' population at time t (ticks), from its curve (101 samples over 0..popEnd), smoothly between
        /// samples (Catmull-Rom).</summary>
        float PopAt(SpeciesInfo sp, float t, float popEnd)
        {
            var p = sp.pop; int n = p?.Length ?? 0;
            if (n < 2 || popEnd <= 0) return 0f;
            float f = Mathf.Clamp(t / popEnd * (n - 1), 0, n - 1);
            int i = Mathf.Min(n - 2, Mathf.FloorToInt(f)); float u = f - i;
            float p0 = p[Mathf.Max(0, i - 1)], p1 = p[i], p2 = p[i + 1], p3 = p[Mathf.Min(n - 1, i + 2)];
            float v = 0.5f * (2 * p1 + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u * u * u);
            return Mathf.Max(0f, v);
        }

        /// <summary>Draw the timeline into r. ink: label colour; dark: on a dark card (the journal).</summary>
        void SpeciesTimeline(Rect r, Color ink, bool dark)
        {
            var sps = data.species;
            int ns = sps.Count;
            float popEnd = data.popEnd > 0 ? data.popEnd : data.endTick;
            if (ns == 0 || popEnd <= 0) { GUI.Label(r, "no species yet", EvoUI.small); return; }
            // lanes: depth-first down the family tree, children by when they were founded
            var kids = new List<int>[ns];
            for (int s = 0; s < ns; s++) kids[s] = new List<int>();
            var roots = new List<int>();
            for (int s = 0; s < ns; s++)
            {
                if (sps[s].pop == null || sps[s].pop.Length == 0) continue;
                int p = sps[s].parent;
                if (p >= 0 && p < ns && p != s) kids[p].Add(s); else roots.Add(s);
            }
            var order = new List<int>();
            void Walk(int s) { order.Add(s); kids[s].Sort((a, b) => sps[a].founded.CompareTo(sps[b].founded)); foreach (int k in kids[s]) Walk(k); }
            roots.Sort((a, b) => sps[a].founded.CompareTo(sps[b].founded));
            foreach (int s in roots) Walk(s);
            if (order.Count == 0) return;
            const float labelW = 150f;
            var plot = new Rect(r.x, r.y, r.width - labelW, r.height - 18);
            float laneH = plot.height / order.Count;
            var laneY = new float[ns];
            for (int q = 0; q < order.Count; q++) laneY[order[q]] = plot.y + (q + 0.5f) * laneH;
            float peakAll = 1f;
            foreach (int s in order) peakAll = Mathf.Max(peakAll, sps[s].peak);
            float maxHalf = laneH * 0.46f;
            float X(float t) => plot.x + t / popEnd * plot.width;
            // half-thickness: square root of the population, so small species still show
            float Half(SpeciesInfo sp, float t) => maxHalf * Mathf.Sqrt(PopAt(sp, t, popEnd) / peakAll);
            float branch = popEnd * 0.06f;                                   // how long a new species takes to reach its lane
            int me = liveView && possess.Active ? possess.species : -1;
            var ev = Event.current;
            // the bands (GL, on repaint)
            if (ev.type == EventType.Repaint)
            {
                LoaderMat();
                GL.PushMatrix();
                loaderMat.SetPass(0);
                GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
                // lane guides
                GL.Begin(GL.LINES);
                foreach (int s in order)
                {
                    GL.Color(new Color(ink.r, ink.g, ink.b, 0.08f));
                    GL.Vertex3(plot.x, laneY[s], 0); GL.Vertex3(plot.xMax, laneY[s], 0);
                }
                GL.End();
                GL.Begin(GL.QUADS);
                const int steps = 220;
                foreach (int s in order)
                {
                    var sp = sps[s];
                    float t0 = Mathf.Max(0, sp.founded), y1 = laneY[s];
                    int p = sp.parent;
                    float y0 = p >= 0 && p < ns ? laneY[p] : y1;
                    var col = sp.colour; col.a = tlHover < 0 || tlHover == s ? 1f : 0.35f;
                    float CenterY(float t) => t < t0 + branch ? Mathf.Lerp(y0, y1, EaseOut((t - t0) / branch)) : y1;
                    float prevT = t0, prevY = CenterY(t0), prevH = Half(sp, t0);
                    for (int q = 1; q <= steps; q++)
                    {
                        float t = Mathf.Lerp(t0, popEnd, q / (float)steps);
                        float y = CenterY(t), h = Half(sp, t);
                        if (prevH > 0.15f || h > 0.15f)
                        {
                            GL.Color(col);
                            float xa = X(prevT), xb = X(t);
                            GL.Vertex3(xa, prevY - prevH, 0); GL.Vertex3(xb, y - h, 0);
                            GL.Vertex3(xb, y + h, 0); GL.Vertex3(xa, prevY + prevH, 0);
                        }
                        prevT = t; prevY = y; prevH = h;
                    }
                }
                // the branch lines (thin, from the parent's lane), so a branching shows even while the band is thin
                GL.End();
                GL.Begin(GL.LINES);
                foreach (int s in order)
                {
                    var sp = sps[s]; int p = sp.parent;
                    if (p < 0 || p >= ns) continue;
                    float t0 = Mathf.Max(0, sp.founded), y0 = laneY[p], y1 = laneY[s];
                    var c = sp.colour; c.a = 0.8f;
                    GL.Color(c);
                    for (int q = 0; q < 40; q++)
                    {
                        float ua = q / 40f, ub = (q + 1) / 40f;
                        GL.Vertex3(X(t0 + branch * ua), Mathf.Lerp(y0, y1, EaseOut(ua)), 0);
                        GL.Vertex3(X(t0 + branch * ub), Mathf.Lerp(y0, y1, EaseOut(ub)), 0);
                    }
                }
                // now
                float nx = X(Mathf.Min(tick, popEnd));
                GL.Color(new Color(ink.r, ink.g, ink.b, 0.6f));
                GL.Vertex3(nx, plot.y - 4, 0); GL.Vertex3(nx, plot.yMax + 4, 0);
                GL.End();
                GL.PopMatrix();
            }
            // labels: each species' name at the end of its lane (yours marked), its founding as a dot
            var lab = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleLeft, normal = { textColor = ink } };
            foreach (int s in order)
            {
                var sp = sps[s];
                bool alive = PopAt(sp, popEnd, popEnd) > 0.5f;
                string nm = string.IsNullOrEmpty(sp.name) ? sp.common : sp.name;
                if (string.IsNullOrEmpty(nm)) nm = "(ancestor)";
                var st = new GUIStyle(lab) { fontStyle = s == me ? FontStyle.Bold : FontStyle.Normal };
                if (!alive) st.normal.textColor = new Color(ink.r, ink.g, ink.b, 0.45f);
                EvoUI.Round(new Rect(plot.xMax + 8, laneY[s] - 5, 10, 10), sp.colour, 5f);
                GUI.Label(new Rect(plot.xMax + 22, laneY[s] - 9, labelW - 24, 18), (s == me ? "you: " : "") + nm + (alive ? "" : " (gone)"), st);
                if (sp.parent >= 0 && sp.parent < ns)
                    EvoUI.Round(new Rect(X(Mathf.Max(0, sp.founded)) - 3, laneY[sp.parent] - 3, 6, 6), sp.colour, 3f);
            }
            // time axis
            var axis = new GUIStyle(EvoUI.small) { normal = { textColor = new Color(ink.r, ink.g, ink.b, 0.5f) } };
            for (int q = 0; q <= 4; q++)
            {
                float t = popEnd * q / 4f;
                GUI.Label(new Rect(X(t) - (q == 4 ? 70 : q == 0 ? 0 : 35), plot.yMax + 2, 70, 16), $"{t:N0}", new GUIStyle(axis) { alignment = q == 4 ? TextAnchor.UpperRight : q == 0 ? TextAnchor.UpperLeft : TextAnchor.UpperCenter });
            }
            // hover: which species is under the mouse, and its numbers there
            tlHover = -1;
            var m = ev.mousePosition;
            if (plot.Contains(m))
            {
                float t = (m.x - plot.x) / plot.width * popEnd;
                foreach (int s in order)
                    if (Mathf.Abs(m.y - laneY[s]) < Mathf.Max(5f, laneH * 0.5f)) { tlHover = s; break; }
                if (tlHover >= 0)
                {
                    var sp = sps[tlHover];
                    string nm = string.IsNullOrEmpty(sp.name) ? sp.common : sp.name;
                    string txt = $"{nm}  ·  {PopAt(sp, t, popEnd):N0} alive at {t:N0}  ·  founded {sp.founded:N0}"
                               + (sp.parent >= 0 && sp.parent < ns ? $" from the {sps[sp.parent].name}" : "");
                    var tip = new GUIStyle(EvoUI.small) { normal = { textColor = dark ? Color.white : EvoUI.Ink } };
                    var size = tip.CalcSize(new GUIContent(txt));
                    var tr = new Rect(Mathf.Min(m.x + 12, r.xMax - size.x - 12), m.y - 26, size.x + 12, 20);
                    EvoUI.Round(tr, dark ? new Color(0, 0, 0, 0.75f) : new Color(1, 1, 1, 0.92f), 6f);
                    GUI.Label(new Rect(tr.x + 6, tr.y + 2, size.x, 16), txt, tip);
                }
            }
        }

        /// <summary>Watch mode key: Y shows or hides the species timeline.</summary>
        void SpeciesTimelineKeys(Keyboard kb)
        {
            if (kb != null && kb.yKey.wasPressedThisFrame) showSpeciesTimeline = !showSpeciesTimeline;
        }
    }
}
