// The planet's standing water (the sea, lakes, dams' ponds, holes filling) as a level per cell.
//
// Each body is found by flooding: a lake from its lowest cell (its seed) over the ground below its level, a pond from
// its dam up the valley, the sea over its own cells. So the water follows the land: dig beside a lake and the lake
// reaches into the hole, cut a channel through its rim and it spills at the channel's floor (cap, SpillOf).
//
// stand: the level per cell (NaN where there's none), kept on the sim's thread; the viewer copies the cells that
// changed (TakeStandChanges) into its water level texture, so the surface follows at once, without a rebuild.
//
// Filling: ground newly opened to a body (a hole dug beside it, a basin dug below the sea next to it) doesn't fill at
// once. It is a Fill with its own level, rising from its lowest point as water pours in over the breach (a weir:
// Q ~ width x head^1.5), until it meets the body's level and joins it.
using System;
using System.Collections.Generic;

namespace EvolutionReplay.Sim
{
    public sealed partial class PlanetWater
    {
        /// <summary>A snapshot of the standing water: wet, its level (surf), and which body (BODY_*, 1 + lake index).</summary>
        public sealed class Standing { public bool[] wet; public double[] surf; public int[] body; }

        /// <summary>Ground newly opened to a body of water, filling: its cells, its own level (rising), the body's level
        /// (target), the lowest point of the breach water pours in over (sill) and how many cells wide it is (contact).</summary>
        public sealed class Fill { public int body; public int[] cells; public double level, target, sill; public int contact; }

        public const int BODY_DRY = -1, BODY_SEA = 0, BODY_POND = 100000;
        /// <summary>Standing water level per cell (NaN: none). Changed only on the sim's thread (RefreshStand, TerraWater,
        /// AdvanceFills); the viewer reads it between ticks.</summary>
        public float[] stand;
        /// <summary>Which body each cell's standing water belongs to (BODY_DRY, BODY_SEA, 1 + lake, BODY_POND + dam).</summary>
        public int[] standBody;
        /// <summary>Bumped whenever stand changes.</summary>
        public int standVersion;
        readonly List<int> standDirty = new List<int>();
        bool[] standMark;
        int[] smark; int smarkGen;            // visited stamps for the standing water's floods (sim thread only)
        int[] fillOf;                         // the fill a cell belongs to (-1 none)
        int[][] lakeExtent;                   // each lake's cells as last flooded
        readonly List<int> floodQ = new List<int>();
        public readonly List<Fill> fills = new List<Fill>();
        /// <summary>Is this cell in a hole that's filling.</summary>
        public bool InFill(int c) => fillOf != null && fillOf[c] >= 0;
        /// <summary>A hole is filling (the viewer shows the water busy).</summary>
        public bool Filling => fills.Count > 0;

        // a fill rises by FILL_Q x breach width (m) x head^1.5 (m) cubic metres a tick, spread over its wet area; at least
        // FILL_MIN_RISE a tick (so the last of it doesn't crawl). Smaller or shallower openings than FILL_MIN_* join at once.
        const double FILL_Q = 0.1, FILL_MIN_RISE = 0.002, FILL_MIN_DEPTH = 0.6, FILL_DONE = 0.02;
        const int FILL_MIN_CELLS = 6;

        void EnsureStand()
        {
            if (smark != null && smark.Length == nc) return;
            smark = new int[nc]; smarkGen = 0;
            fillOf = new int[nc]; for (int i = 0; i < nc; i++) fillOf[i] = -1;
            standMark = new bool[nc];
        }

        int NewSmark()
        {
            if (++smarkGen == int.MaxValue) { Array.Clear(smark, 0, smark.Length); smarkGen = 1; }
            return smarkGen;
        }

        /// <summary>A lake's level now (NaN: dried up): its cycle between its bottom and the level it spills at.</summary>
        public double LakeLevel(int k)
        {
            double lev = levels[k];
            if (lev <= 0.03) return double.NaN;
            var l = lakes[k];
            double top = Math.Min(l.spill, l.cap);
            return l.bottom + lev * (top - l.bottom);
        }

        static int FloodLimit(Lake l) => Math.Max(20000, 4 * l.area);

        /// <summary>The cells of lake k at a level: flooded from its seed over the ground below it (not the sea, the
        /// island, or ground still filling: throughFills passes through that ground without taking it).</summary>
        void FloodLake(int k, double level, List<int> into, bool throughFills)
        {
            into.Clear();
            var l = lakes[k]; int s = l.seed;
            int g = NewSmark();
            var q = floodQ; q.Clear();
            if (E[s] < level && !island[s] && !ocean[s]) { q.Add(s); smark[s] = g; }
            // and from the water it already holds: a pocket cut off from the rest (an island raised across it) keeps its
            // water, it has nowhere to go, while its floor is still under the level
            var had = lakeExtent != null && k < lakeExtent.Length ? lakeExtent[k] : null;
            if (had != null)
                foreach (int c in had)
                    if (smark[c] != g && E[c] < level && !island[c] && !ocean[c] && (fillOf[c] < 0 || throughFills)) { q.Add(c); smark[c] = g; }
            if (q.Count == 0) return;
            int limit = FloodLimit(l);
            for (int h = 0; h < q.Count && q.Count < limit; h++)
            {
                int c = q[h];
                if (fillOf[c] < 0) into.Add(c);
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[c * TW + (ox + K) * S + (oy + K)];
                        if (j < 0 || smark[j] == g) continue;
                        smark[j] = g;
                        if (E[j] >= level || island[j] || ocean[j]) continue;
                        if (fillOf[j] >= 0 && !throughFills) continue;
                        q.Add(j);
                    }
            }
        }

        /// <summary>The level lake k spills at, the land as it is now: water rising from its seed (a priority flood by
        /// the level needed to reach each cell) until it reaches the sea; never above the basin's own top.</summary>
        double SpillOf(int k)
        {
            var l = lakes[k]; double max = l.spill;
            int s = l.seed;
            if (E[s] >= max) return max;
            var h = new Heap();
            int g = NewSmark();
            smark[s] = g; h.Push(E[s], s);
            int n = 0, limit = FloodLimit(l);
            while (h.Count > 0)
            {
                double key = h.TopKey; int c = h.Pop();
                if (key >= max - 1e-6) return max;
                if (ocean[c] || ++n > limit) return key;
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int j = T[c * TW + (ox + K) * S + (oy + K)];
                        if (j < 0 || smark[j] == g || island[j]) continue;
                        smark[j] = g;
                        h.Push(Math.Max(E[j], key), j);
                    }
            }
            return max;
        }

        /// <summary>The standing water as it is now (sim thread): the sea, each lake flooded from its seed, the dams'
        /// ponds, the holes filling so far. Also keeps each lake's cells (lakeExtent) for TerraWater.</summary>
        public Standing TakeStanding()
        {
            EnsureStand();
            var st = new Standing { wet = new bool[nc], surf = new double[nc], body = new int[nc] };
            var wet = st.wet; var surf = st.surf; var body = st.body;
            for (int i = 0; i < nc; i++)
            {
                bool o = ocean[i];
                wet[i] = o; surf[i] = o ? 0.0 : -1e9; body[i] = o ? BODY_SEA : BODY_DRY;
            }
            if (lakeExtent == null || lakeExtent.Length != lakes.Count) lakeExtent = new int[lakes.Count][];
            var buf = new List<int>();
            for (int k = 0; k < lakes.Count; k++)
            {
                double level = LakeLevel(k);
                if (double.IsNaN(level)) { lakeExtent[k] = Array.Empty<int>(); continue; }
                FloodLake(k, level, buf, false);
                lakeExtent[k] = buf.ToArray();
                foreach (int c in buf) { wet[c] = true; surf[c] = level; body[c] = 1 + k; }
            }
            for (int q = 0; q < dams.Count; q++)
            {
                var d = dams[q];
                if (d.fill <= 0.05) continue;
                var P = rivers[d.river].pts; int n = P.Length / 3, kk = Nearest(P, d.p);
                int a = Math.Max(0, kk - 1), b = Math.Min(n - 1, kk + 1);
                double tx = P[b * 3] - P[a * 3], ty = P[b * 3 + 1] - P[a * 3 + 1], tz = P[b * 3 + 2] - P[a * 3 + 2];
                double tl = Math.Sqrt(tx * tx + ty * ty + tz * tz) + 1e-9;
                Pond(st, SimPlanet.CellOf(d.p[0], d.p[1], d.p[2], NW), d.baseH + d.H * d.fill, d.reach, tx / tl, ty / tl, tz / tl, BODY_POND + q);
            }
            foreach (var f in fills)
                foreach (int c in f.cells)
                    if (E[c] < f.level && !wet[c]) { wet[c] = true; surf[c] = f.level; body[c] = f.body; }
            return st;
        }

        static bool SameLevel(float a, float b) => float.IsNaN(a) ? float.IsNaN(b) : !float.IsNaN(b) && Math.Abs(a - b) < 1e-4f;

        void SetStand(int c, float v, int body)
        {
            standBody[c] = body;
            if (SameLevel(stand[c], v)) return;
            stand[c] = v;
            if (!standMark[c]) { standMark[c] = true; standDirty.Add(c); }
        }

        /// <summary>Work the standing water out again and note the cells whose level changed (sim thread).</summary>
        public void RefreshStand()
        {
            var st = TakeStanding();
            bool init = stand == null || stand.Length != nc;
            if (init) { stand = new float[nc]; standBody = new int[nc]; }
            for (int i = 0; i < nc; i++)
            {
                float v = st.wet[i] ? (float)st.surf[i] : float.NaN;
                if (init) { stand[i] = v; standBody[i] = st.body[i]; }
                else SetStand(i, v, st.body[i]);
            }
            standVersion++;
        }

        /// <summary>A guest's mirror (SimRun.Mirror): the level the host's water has here.</summary>
        public void MirrorLevel(int c, float v) { EnsureStand(); SetStand(c, v, float.IsNaN(v) ? BODY_DRY : BODY_SEA); }

        /// <summary>The cells whose standing water changed since the last call (the viewer's water follows them).</summary>
        public void TakeStandChanges(List<int> into)
        {
            into.Clear();
            foreach (int c in standDirty) { into.Add(c); standMark[c] = false; }
            standDirty.Clear();
        }

        bool LakeTouched(int k, List<int> changed)
        {
            int id = 1 + k;
            var ext = lakeExtent != null && k < lakeExtent.Length ? lakeExtent[k] : null;
            if (ext == null || ext.Length == 0)
            {   // dry (or never flooded): changes near its seed
                int s = lakes[k].seed;
                foreach (int c in changed) if (Dist(c, C[s * 3], C[s * 3 + 1], C[s * 3 + 2]) < 40.0) return true;
                return false;
            }
            foreach (int c in changed)
                for (int q = 0; q < TW; q++)
                {
                    int j = T[c * TW + q];
                    if (j >= 0 && standBody[j] == id) return true;
                }
            return false;
        }

        /// <summary>The land at these cells was reshaped (sim thread): land raised out of the sea dries at once; ground
        /// opened to the sea or to a lake starts filling (or joins at once, if it's small or shallow); a lake whose rim
        /// was cut spills at its new level. stand follows.</summary>
        public void TerraWater(List<int> changed)
        {
            if (changed.Count == 0) return;
            EnsureStand();
            if (stand == null) RefreshStand();
            var news = new List<int>();
            // ---- the sea
            foreach (int c in changed) if (ocean[c] && E[c] > 0.05) ocean[c] = false;
            int g = NewSmark();
            foreach (int c0 in changed)
            {
                if (ocean[c0] || fillOf[c0] >= 0 || island[c0] || E[c0] >= 0.0 || smark[c0] == g) continue;
                bool touch = false;
                for (int q = 0; q < TW && !touch; q++)
                {
                    int j = T[c0 * TW + q];
                    if (j >= 0 && (ocean[j] || (fillOf[j] >= 0 && fills[fillOf[j]].body == BODY_SEA))) touch = true;
                }
                if (!touch) continue;
                int head = news.Count; news.Add(c0); smark[c0] = g;
                while (head < news.Count && news.Count < nc / 4)
                {
                    int c = news[head++];
                    for (int q = 0; q < TW; q++)
                    {
                        int j = T[c * TW + q];
                        if (j < 0 || smark[j] == g) continue;
                        smark[j] = g;
                        if (ocean[j] || island[j] || E[j] >= 0.0 || fillOf[j] >= 0) continue;
                        news.Add(j);
                    }
                }
            }
            MakeFills(BODY_SEA, news, 0.0);
            // ---- the lakes the change reached
            var buf = new List<int>();
            for (int k = 0; k < lakes.Count; k++)
            {
                if (!LakeTouched(k, changed)) continue;
                var l = lakes[k];
                var ext = lakeExtent[k];
                if (ext != null && ext.Length > 0)
                {   // its lowest point may have moved (dug deeper, or raised)
                    int lo = ext[0];
                    foreach (int c in ext) if (E[c] < E[lo]) lo = c;
                    l.seed = lo;
                }
                l.cap = SpillOf(k);
                double level = LakeLevel(k);
                if (double.IsNaN(level)) continue;
                FloodLake(k, level, buf, true);
                news.Clear();
                foreach (int c in buf) if (float.IsNaN(stand[c]) && standBody[c] != 1 + k) news.Add(c);
                MakeFills(1 + k, news, level);
            }
            RefreshStand();
        }

        /// <summary>New ground for a body: in connected pieces; each joins a fill it touches, joins the body at once
        /// (small or shallow), or starts filling.</summary>
        void MakeFills(int body, List<int> cells, double target)
        {
            if (cells.Count == 0) return;
            int g = NewSmark();
            foreach (int c in cells) smark[c] = g;
            var comp = new List<int>();
            foreach (int c0 in cells)
            {
                if (smark[c0] != g) continue;
                comp.Clear(); comp.Add(c0); smark[c0] = -g;
                for (int h = 0; h < comp.Count; h++)
                {
                    int c = comp[h];
                    for (int q = 0; q < TW; q++)
                    {
                        int j = T[c * TW + q];
                        if (j >= 0 && smark[j] == g) { smark[j] = -g; comp.Add(j); }
                    }
                }
                double minE = double.MaxValue, sill = double.MaxValue; int contact = 0, touchFill = -1;
                foreach (int c in comp)
                {
                    minE = Math.Min(minE, E[c]);
                    bool touches = false;
                    for (int q = 0; q < TW; q++)
                    {
                        int j = T[c * TW + q];
                        if (j < 0) continue;
                        if (body == BODY_SEA ? ocean[j] : (standBody[j] == body && !float.IsNaN(stand[j]))) touches = true;
                        if (fillOf[j] >= 0 && fills[fillOf[j]].body == body) touchFill = fillOf[j];
                    }
                    if (touches) { contact++; sill = Math.Min(sill, E[c]); }
                }
                if (touchFill >= 0)
                {   // more of a hole that's already filling
                    var f = fills[touchFill];
                    var all = new int[f.cells.Length + comp.Count];
                    f.cells.CopyTo(all, 0); comp.CopyTo(all, f.cells.Length);
                    f.cells = all; f.contact += contact;
                    if (contact > 0) f.sill = Math.Min(f.sill, sill);
                    foreach (int c in comp) fillOf[c] = touchFill;
                    continue;
                }
                if (comp.Count < FILL_MIN_CELLS || target - minE < FILL_MIN_DEPTH)
                {
                    if (body == BODY_SEA) foreach (int c in comp) ocean[c] = true;
                    continue;
                }
                if (contact == 0) { contact = 1; sill = minE; }
                fills.Add(new Fill { body = body, cells = comp.ToArray(), level = minE, target = target, sill = sill, contact = contact });
                foreach (int c in comp) fillOf[c] = fills.Count - 1;
            }
        }

        /// <summary>The holes fill (sim thread), dt ticks on: each one's level rises by the water pouring in over its
        /// breach; the ones that have met their body's level join it. True if any joined (the water is worked out again).</summary>
        public bool AdvanceFills(double dt)
        {
            if (fills.Count == 0 || dt <= 0) return false;
            bool joined = false;
            var done = new List<int>();
            for (int fi = 0; fi < fills.Count; fi++)
            {
                var f = fills[fi];
                f.target = f.body == BODY_SEA ? 0.0 : f.body > 0 && f.body < BODY_POND ? LakeLevel(f.body - 1) : f.target;
                if (double.IsNaN(f.target)) { done.Add(fi); continue; }    // its lake dried up: nothing to fill from
                int wetN = 0;
                foreach (int c in f.cells) if (E[c] < f.level) wetN++;
                double area = Math.Max(wetN, f.contact) * WRES * WRES;
                double head = Math.Max(0.0, f.target - Math.Max(f.level, f.sill));
                double q = FILL_Q * f.contact * WRES * Math.Pow(head, 1.5);
                double nl = Math.Min(f.target, f.level + Math.Max(q * dt / area, FILL_MIN_RISE * dt));
                f.level = nl;
                foreach (int c in f.cells)
                {
                    int b = standBody[c];
                    if (b != BODY_DRY && b != f.body) continue;          // under other water already
                    SetStand(c, E[c] < nl ? (float)nl : float.NaN, E[c] < nl ? f.body : BODY_DRY);
                }
                if (nl >= f.target - FILL_DONE) done.Add(fi);
            }
            if (done.Count == 0) { standVersion++; return false; }
            for (int q = done.Count - 1; q >= 0; q--)
            {
                var f = fills[done[q]];
                foreach (int c in f.cells)
                {
                    fillOf[c] = -1;
                    if (f.body == BODY_SEA && E[c] < 0.0 && !double.IsNaN(f.target)) ocean[c] = true;
                }
                fills.RemoveAt(done[q]);
                joined = true;
            }
            for (int fi = 0; fi < fills.Count; fi++) foreach (int c in fills[fi].cells) fillOf[c] = fi;
            RefreshStand();
            return joined;
        }
    }
}
