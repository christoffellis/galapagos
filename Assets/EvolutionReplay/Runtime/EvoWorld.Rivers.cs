using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    // Rivers on planet runs. A stream is only a water cell or two wide (2 units) and the ground is drawn in 3.2-unit facets,
    // so a river drawn from the cells came out as a dotted line of puddles (or vanished under its banks). Runs that record
    // the rivers as lines (PlanetWater.RiverLines) draw each one as its own ribbon instead: it flows downstream, runs
    // white down steep drops and waterfalls with foam in the pool below, and the ground is carved into a channel under it
    // with soft banks either side. The lake / sea surface then covers standing water only.
    public sealed partial class EvoWorld
    {
        /// <summary>Planet terrain facet size (world units).</summary>
        float Facet => BaseR * Mathf.PI * 0.5f / PG;

        /// <summary>How far past the stamped radius the channel bed reaches: wide enough that grid corners either side of
        /// a narrow stream are both below its surface, so the facets between can't bury it. (1.5 was tried: a wider bare
        /// channel, while the water still faded out wide over the shallows.)</summary>
        float BedPad => Facet * 1.6f;
        /// <summary>The ribbon's (and the bare ground's) margin past the stamped radius. The bed reaches further (BedPad):
        /// at 0.9 a facet with one corner on the bank tilted up through the water's edge in a sawtooth; the water itself
        /// now fades out within a unit of the open channel (EvoRiver), so the wider bed lies under sand, not open water.</summary>
        float RibbonPad => Facet * 0.9f;
        const float BankBand = 8f;
        /// <summary>How far the rivers' water sits under their carved level (EvoWorld.CarveOne's shelf is 0.22 under it).</summary>
        const float RiverSink = 0.5f;              // the banks ease back to the natural ground over this distance

        /// <summary>Finds the river nearest a point (rivers as segments in a coarse 3D hash).</summary>
        public sealed class RiverIndex
        {
            public readonly List<ReplayData.RiverLine> lines;
            readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
            readonly List<int> segLine = new List<int>(), segI = new List<int>();
            const float Cell = 16f;
            public readonly float reach;

            public RiverIndex(List<ReplayData.RiverLine> lines, float reach)
            {
                this.lines = lines; this.reach = reach;
                for (int l = 0; l < lines.Count; l++)
                {
                    var L = lines[l];
                    for (int i = 0; i + 1 < L.p.Length; i++)
                    {
                        int s = segLine.Count; segLine.Add(l); segI.Add(i);
                        float pad = Mathf.Max(L.r[i], L.r[i + 1]) + reach;
                        var lo = Vector3.Min(L.p[i], L.p[i + 1]) - Vector3.one * pad;
                        var hi = Vector3.Max(L.p[i], L.p[i + 1]) + Vector3.one * pad;
                        int x0 = Mathf.FloorToInt(lo.x / Cell), x1 = Mathf.FloorToInt(hi.x / Cell);
                        int y0 = Mathf.FloorToInt(lo.y / Cell), y1 = Mathf.FloorToInt(hi.y / Cell);
                        int z0 = Mathf.FloorToInt(lo.z / Cell), z1 = Mathf.FloorToInt(hi.z / Cell);
                        for (int x = x0; x <= x1; x++)
                            for (int y = y0; y <= y1; y++)
                                for (int z = z0; z <= z1; z++)
                                {
                                    long k = Key(x, y, z);
                                    if (!cells.TryGetValue(k, out var lst)) cells[k] = lst = new List<int>(8);
                                    lst.Add(s);
                                }
                    }
                }
            }

            static long Key(int x, int y, int z) => ((long)(x + 1024) << 42) | ((long)(y + 1024) << 21) | (long)(z + 1024);

            /// <summary>Distance from p to the nearest river's water's edge (negative in it), at most cap. Behind a
            /// spring's head it counts six times over, so a spring isn't ringed by its banks.</summary>
            public float EdgeDistance(Vector3 p, float cap)
            {
                if (!cells.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell)), out var lst))
                    return cap;
                float best = cap;
                foreach (int s in lst)
                {
                    var L = lines[segLine[s]]; int i = segI[s];
                    Vector3 a = L.p[i], ab = L.p[i + 1] - a;
                    float tr = Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude), t = Mathf.Clamp01(tr);
                    float e = (a + ab * t - p).magnitude - Mathf.Lerp(L.r[i], L.r[i + 1], t);
                    // behind the head (measured along the river's first stretch, for every piece of it: the second
                    // piece's start is just as near a point behind the head)
                    if (L.spring && L.p.Length > 1)
                    {
                        var d0 = (L.p[1] - L.p[0]).normalized;
                        float behind = Vector3.Dot(L.p[0] - p, d0);
                        if (behind > 0f) e += 5f * behind;
                    }
                    best = Mathf.Min(best, e);
                }
                return best;
            }

            /// <summary>Every river within reach of p: for each, the closest point of its centre line (distance,
            /// radius and level there). Into list (cleared first).</summary>
            public void AllNear(Vector3 p, float pad, List<(float dist, float r, float lev)> list)
            {
                list.Clear();
                if (!cells.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell)), out var lst))
                    return;
                cand.Clear();
                foreach (int s in lst)
                {
                    var L = lines[segLine[s]]; int i = segI[s];
                    Vector3 a = L.p[i], ab = L.p[i + 1] - a;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    float d = (a + ab * t - p).magnitude, r = Mathf.Lerp(L.r[i], L.r[i + 1], t);
                    if (d - r > pad) continue;
                    cand.Add((segLine[s], i, d, r, Mathf.Lerp(L.lev[i], L.lev[i + 1], t)));
                }
                // each line's closest stretch, and (a river doubling back on itself, a hairpin) its closest stretch well
                // along the line from that one, as a second channel
                for (int c = 0; c < cand.Count; c++)
                {
                    int ln = cand[c].line, best = -1;
                    bool seen = false;
                    for (int e = 0; e < c; e++) if (cand[e].line == ln) { seen = true; break; }
                    if (seen) continue;
                    for (int e = c; e < cand.Count; e++)
                        if (cand[e].line == ln && (best < 0 || cand[e].d - cand[e].r < cand[best].d - cand[best].r)) best = e;
                    list.Add((cand[best].d, cand[best].r, cand[best].lev));
                    int second = -1;
                    for (int e = c; e < cand.Count; e++)
                        if (cand[e].line == ln && Mathf.Abs(cand[e].seg - cand[best].seg) > 12
                            && (second < 0 || cand[e].d - cand[e].r < cand[second].d - cand[second].r)) second = e;
                    if (second >= 0) list.Add((cand[second].d, cand[second].r, cand[second].lev));
                }
            }
            /// <summary>Every river near p (within pad of its water): each line's closest stretch, and for a line doubling
            /// back on itself (a hairpin) its closest stretch well along from that one too. line, segment, t along it,
            /// distance to the centre line, radius there.</summary>
            public void AllNearFull(Vector3 p, float pad, List<(int line, int seg, float t, float d, float r)> list)
            {
                list.Clear();
                if (!cells.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell)), out var lst))
                    return;
                var c = candF; c.Clear();
                foreach (int s in lst)
                {
                    var L = lines[segLine[s]]; int i = segI[s];
                    Vector3 a = L.p[i], ab = L.p[i + 1] - a;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    float d = (a + ab * t - p).magnitude, r = Mathf.Lerp(L.r[i], L.r[i + 1], t);
                    if (d - r > pad) continue;
                    c.Add((segLine[s], i, t, d, r));
                }
                for (int k = 0; k < c.Count; k++)
                {
                    int ln = c[k].line; bool seen = false;
                    for (int e = 0; e < k; e++) if (c[e].line == ln) { seen = true; break; }
                    if (seen) continue;
                    int best = -1;
                    for (int e = k; e < c.Count; e++)
                        if (c[e].line == ln && (best < 0 || c[e].d - c[e].r < c[best].d - c[best].r)) best = e;
                    list.Add(c[best]);
                    int second = -1;
                    for (int e = k; e < c.Count; e++)
                        if (c[e].line == ln && Mathf.Abs(c[e].seg - c[best].seg) > 12 && (second < 0 || c[e].d - c[e].r < c[second].d - c[second].r)) second = e;
                    if (second >= 0) list.Add(c[second]);
                }
            }
            [System.ThreadStatic] static List<(int line, int seg, float t, float d, float r)> candFT;
            static List<(int line, int seg, float t, float d, float r)> candF => candFT ??= new List<(int line, int seg, float t, float d, float r)>();

            [System.ThreadStatic] static List<(int line, int seg, float d, float r, float lev)> candT;
            List<(int line, int seg, float d, float r, float lev)> cand => candT ??= new List<(int line, int seg, float d, float r, float lev)>();

            /// <summary>The closest river to p other than line skip (by distance to its water's edge): its distance to the
            /// centre line, radius and level there. False if none is in reach.</summary>
            public bool NearestOther(Vector3 p, int skip, out float dist, out float radius, out float level)
                => NearestOther(p, skip, out dist, out radius, out level, out _);

            public bool NearestOther(Vector3 p, int skip, out float dist, out float radius, out float level, out Vector3 at)
                => NearestOther(p, skip, out dist, out radius, out level, out at, out _, out _);

            /// <summary>As above, and which line it is and which of its segments.</summary>
            public bool NearestOther(Vector3 p, int skip, out float dist, out float radius, out float level, out Vector3 at,
                                     out int line, out int seg)
            {
                dist = radius = level = 0f; at = p; line = -1; seg = -1;
                if (!cells.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell)), out var lst))
                    return false;
                float best = float.MaxValue;
                foreach (int s in lst)
                {
                    if (segLine[s] == skip) continue;
                    var L = lines[segLine[s]]; int i = segI[s];
                    Vector3 a = L.p[i], ab = L.p[i + 1] - a;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    float d = (a + ab * t - p).magnitude;
                    float r = Mathf.Lerp(L.r[i], L.r[i + 1], t);
                    if (d - r >= best) continue;
                    best = d - r; dist = d; radius = r; level = Mathf.Lerp(L.lev[i], L.lev[i + 1], t); at = a + ab * t;
                    line = segLine[s]; seg = i;
                }
                return best < float.MaxValue;
            }

            /// <summary>The river p belongs to: of the channels it lies in (within radius + pad of the centre line) the lowest,
            /// so the pool at the foot of a fall and the lower of two meeting streams keep their beds; otherwise the one
            /// whose water comes closest. dist: to that centre line; radius and surface level there. False if none is in reach.</summary>
            public bool Nearest(Vector3 p, float pad, out float dist, out float radius, out float level)
            {
                dist = radius = level = 0f;
                if (!cells.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell)), out var lst))
                    return false;
                float best = float.MaxValue, lowest = float.MaxValue;
                foreach (int s in lst)
                {
                    var L = lines[segLine[s]]; int i = segI[s];
                    Vector3 a = L.p[i], ab = L.p[i + 1] - a;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    float d = (a + ab * t - p).magnitude;
                    float r = Mathf.Lerp(L.r[i], L.r[i + 1], t), lv = Mathf.Lerp(L.lev[i], L.lev[i + 1], t);
                    if (d < r + pad)
                    {
                        if (lv >= lowest) continue;
                        lowest = lv; best = -1e9f;
                    }
                    else if (lowest < float.MaxValue || d - r >= best) continue;
                    else best = d - r;
                    dist = d; radius = r; level = lv;
                }
                return lowest < float.MaxValue || best < reach;
            }
        }

        float[] builtStill;                      // signed distance to standing water (runs with river lines)
        Texture2DArray shoreTex;
        static readonly int ShoreTexId = Shader.PropertyToID("_EvoShoreSd"), ShoreOnId = Shader.PropertyToID("_EvoShoreOn");

        /// <summary>The standing water's signed distance field for the water shader (one slice per cube face, filtered),
        /// so the surf lines and the waterline follow a smooth shore per pixel instead of the water grid's 3.2-unit facets.
        /// Its pixels: RGBA halves, 6 faces of N x N in a row (null: no shore to draw). Any thread; UploadShore puts them up.</summary>
        ushort[] ShorePixels(float[] sd, RiverIndex rivers)
        {
            int N = data.waterNW;
            if (sd == null || N <= 0 || sd.Length < 6 * N * N) return null;
            // r: the shore's signed distance; g: distance from the nearest river's edge, in and by the water only (the
            // waves rolling out from a river's mouth, EvoWater)
            // only the river's last stretch at its mouth into still water counts (all of it, a river running along a
            // lake's shore drew mouth waves along the whole shore)
            RiverIndex tails = null;
            if (rivers != null)
            {
                var tl = new List<ReplayData.RiverLine>();
                foreach (var L in rivers.lines)
                {
                    if (L.mouth < 0 || L.intoRiver) continue;
                    int a = Mathf.Max(0, L.mouth - 3), k = L.p.Length - a;
                    if (k < 2) continue;
                    var c = new ReplayData.RiverLine { p = new Vector3[k], r = new float[k], lev = new float[k] };
                    System.Array.Copy(L.p, a, c.p, 0, k); System.Array.Copy(L.r, a, c.r, 0, k); System.Array.Copy(L.lev, a, c.lev, 0, k);
                    tl.Add(c);
                }
                if (tl.Count > 0) tails = new RiverIndex(tl, 20f);
            }
            // b: the last stretch of every river that joins another (the river it joins opens its edge to it: EvoRiver)
            RiverIndex joins = null;
            if (rivers != null)
            {
                var jl = new List<ReplayData.RiverLine>();
                foreach (var L in rivers.lines)
                {
                    if (L.mouth < 0 || !L.intoRiver) continue;
                    int a = Mathf.Max(0, L.mouth - 4), k = L.p.Length - a;
                    if (k < 2) continue;
                    var c = new ReplayData.RiverLine { p = new Vector3[k], r = new float[k], lev = new float[k] };
                    System.Array.Copy(L.p, a, c.p, 0, k); System.Array.Copy(L.r, a, c.r, 0, k); System.Array.Copy(L.lev, a, c.lev, 0, k);
                    jl.Add(c);
                }
                if (jl.Count > 0) joins = new RiverIndex(jl, 20f);
            }
            var all = new ushort[6 * N * N * 4];
            ushort far = Mathf.FloatToHalf(20f);
            System.Threading.Tasks.Parallel.For(0, 6, f =>
            {
                int o = f * N * N * 4;
                for (int k = 0; k < N * N; k++)
                {
                    float v = sd[f * N * N + k];
                    var px = all; int q = o + 4 * k;
                    px[q] = Mathf.FloatToHalf(Mathf.Clamp(v, -30f, 30f));
                    px[q + 1] = far; px[q + 2] = far; px[q + 3] = far;
                    if (rivers != null)          // a: distance from the open water of any river (every strip shades by it)
                    {
                        var dirA = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, k / N + 0.5f, k % N + 0.5f, N));
                        px[q + 3] = Mathf.FloatToHalf(Mathf.Clamp(rivers.EdgeDistance(dirA * BaseR, 20f), -8f, 20f));
                    }
                    if (joins != null)
                    {
                        var dirJ = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, k / N + 0.5f, k % N + 0.5f, N));
                        px[q + 2] = Mathf.FloatToHalf(Mathf.Clamp(joins.EdgeDistance(dirJ * BaseR, 20f), -5f, 20f));
                    }
                    if (tails != null && v > -4f)
                    {
                        var dirU = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, k / N + 0.5f, k % N + 0.5f, N));
                        px[q + 1] = Mathf.FloatToHalf(Mathf.Clamp(tails.EdgeDistance(dirU * BaseR, 20f), -5f, 20f));
                    }
                }
            });
            return all;
        }

        /// <summary>Upload ShorePixels to the water shader (main thread).</summary>
        void UploadShore(ushort[] all)
        {
            int N = data.waterNW;
            if (all == null) { Shader.SetGlobalFloat(ShoreOnId, 0f); return; }
            if (shoreTex == null || shoreTex.width != N)
                shoreTex = new Texture2DArray(N, N, 6, TextureFormat.RGBAHalf, false, true)
                { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "Evo Shore SD" };
            for (int f = 0; f < 6; f++) shoreTex.SetPixelData(all, 0, f, f * N * N * 4);
            shoreTex.Apply(false, false);
            shorePx = all;                  // (level water, live: patched in place where water comes or goes)
            Shader.SetGlobalTexture(ShoreTexId, shoreTex);
            Shader.SetGlobalFloat(ShoreOnId, 1f);
            Shader.SetGlobalFloat("_EvoShoreN", N);
        }

        /// <summary>Signed distance to standing water (> 0 in it) at a point, from the water the terrain was built with.</summary>
        public float StillDistance(Vector3 pU) => data.WaterSdP(builtStill ?? builtSd, pU.normalized * BaseR);
        /// <summary>The rivers as drawn (with their mouths and springs marked), or null.</summary>
        public List<ReplayData.RiverLine> RiverLines => builtRivers?.lines;
        RiverIndex builtRivers;
        Mesh riverMesh;

        RiverIndex MakeRiverIndex(int frame)
        {
            var lines = data.RiverFrame(frame);
            return lines == null ? null : new RiverIndex(SettleMouths(lines, data.StillFrame(frame), data.WaterSurfFrame(frame)),
                                                         BedPad + BankBand + 1f);
        }

        /// <summary>The level of the standing water at or just ahead of p (stepping on along dir until in it).</summary>
        float StillLevel(float[] still, float[] surf, Vector3 p, Vector3 dir)
        {
            // read a couple of units into it: right at the shore the sim's surface map still carries the river's own
            // higher level (read there the river stayed above the sea); the lowest of many readings further on was
            // too low (the map has the odd low corner), and the sea round the mouth was pulled down below its bed
            dir = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.zero;
            for (int k = 0; k <= 14; k++)
            {
                var q = p + dir * (k * 1.0f);
                if (k == 14 || data.WaterSdP(still, q) > 2f) return EvoPlanet.Sample(surf, EvoPlanet.ToSim(q.normalized), data.waterNW);
            }
            return 0f;
        }

        /// <summary>Copies of the rivers that meet the water they run into: over the last stretch (MouthRun) before a
        /// lake, the sea or another river a river eases down to that water's level, so it doesn't end as a slab above
        /// it, and it is carried on into that water (it used to stop on the beach or at the other's bank, a strip of dry
        /// ground short). The channel is carved along all of it, so the beach is cut through. Marks each line's mouth,
        /// and which rise from springs on dry land (no lake or river at the start).</summary>
        /// <summary>Rivers that cross each other, or run side by side closer than their widths + MergeGap, merge: the
        /// smaller (shorter) ends where it meets the bigger and joins it there (SettleMouths then treats it
        /// as a tributary). The sim traces its rivers independently, and they used to cross as two streams on top of each
        /// other, or run as a double stream. The biggest are settled first, so a river only ever joins one that carries on
        /// past the meeting.</summary>
        List<ReplayData.RiverLine> MergeRivers(List<ReplayData.RiverLine> src)
        {
            const float MergeGap = 6f;              // (at 2.5 two streams a few units apart still ran side by side)
            int n = src.Count;
            var probe = new RiverIndex(src, 8f);
            var rank = new float[n];
            for (int l = 0; l < n; l++)
            {
                float rmax = 0f; foreach (var r in src[l].r) rmax = Mathf.Max(rmax, r);
                // by length (how far it gathers water): by width first, short wide channels on the flats by the sea
                // outranked long rivers, and a main river was cut into a little delta channel
                rank[l] = src[l].p.Length * 10f + rmax;
            }
            var order = new List<int>(); for (int l = 0; l < n; l++) order.Add(l);
            order.Sort((a, b) => rank[b].CompareTo(rank[a]));
            var keep = new int[n]; for (int l = 0; l < n; l++) keep[l] = src[l].p.Length;
            var done = new bool[n];
            foreach (int l in order)
            {
                var L = src[l];
                // from its third point on (a river rising beside another, or out of it, keeps its head)
                for (int i = 2; i < L.p.Length; i++)
                {
                    if (!probe.NearestOther(L.p[i], l, out float od, out float orr, out _, out _, out int ol, out int os)) continue;
                    if (ol < 0 || !done[ol] || os >= keep[ol] - 1) continue;      // only into a bigger one, where it still runs
                    if (src[ol].lev[os] > L.lev[i] + 0.3f) continue;                 // and never uphill into it
                    if (od < L.r[i] + orr + MergeGap)
                    {
                        keep[l] = i + 1;
                        MergeLog.Add($"river {l} ({L.p.Length} pts, lev {L.lev[0]:0.0}->{L.lev[L.p.Length - 1]:0.0}) cut at {i} (lev {L.lev[i]:0.0}) into river {ol} seg {os} (lev {src[ol].lev[os]:0.0}, its {src[ol].p.Length} pts {src[ol].lev[0]:0.0}->{src[ol].lev[src[ol].p.Length - 1]:0.0}) at {L.p[i]}");
                        break;
                    }
                }
                done[l] = true;
            }
            var outL = new List<ReplayData.RiverLine>(n);
            for (int l = 0; l < n; l++)
            {
                var L = src[l]; int k = keep[l];
                if (k < 2) continue;
                if (k == L.p.Length) { outL.Add(L); continue; }
                var c = new ReplayData.RiverLine { p = new Vector3[k], r = new float[k], lev = new float[k] };
                System.Array.Copy(L.p, c.p, k); System.Array.Copy(L.r, c.r, k); System.Array.Copy(L.lev, c.lev, k);
                outL.Add(c);
            }
            MergedAway = n - outL.Count; Merged = 0;
            for (int l = 0; l < n; l++) if (keep[l] >= 2 && keep[l] < src[l].p.Length) Merged++;
            return outL;
        }

        /// <summary>From the last build: rivers cut short to join a bigger one they crossed or ran beside, and rivers dropped
        /// because they met one straight away (RiverShots reports these).</summary>
        public int Merged, MergedAway;
        public readonly List<string> MergeLog = new List<string>();

        List<ReplayData.RiverLine> SettleMouths(List<ReplayData.RiverLine> src, float[] still, float[] surf)
        {
            const float MouthRun = 20f;
            src = MergeRivers(src);
            var probe = new RiverIndex(src, 6f);
            var outL = new List<ReplayData.RiverLine>(src.Count);
            for (int l = 0; l < src.Count; l++)
            {
                var L = src[l];
                // the sim traces a river through its grid cells, so its line stair-steps; smoothed, the water's sides
                // and the carved banks don't wobble every few units
                // (its width too: it steps from point to point, and the open water's edge zigzagged every few units)
                var c = new ReplayData.RiverLine { p = SmoothLine(L.p, 4), r = SmoothValues(L.r, 6), lev = (float[])L.lev.Clone(), lev0 = L.lev };
                outL.Add(c);
                int n = L.p.Length;
                if (n < 2) continue;
                var along = new float[n];
                for (int i = 1; i < n; i++) along[i] = along[i - 1] + (L.p[i] - L.p[i - 1]).magnitude;
                float total = along[n - 1];
                float level = 0f;
                // (a river usually stops at the shore or another's bank rather than running into it: the first try
                // looked for it inside the water and missed most mouths)
                for (int i = 1; i < n && c.mouth < 0; i++)
                {
                    float sdI = still != null ? data.WaterSdP(still, L.p[i]) : -100f;
                    if (sdI > 0f || (sdI > -3.5f && total - along[i] < 4f))
                    {
                        c.mouth = i;
                        level = surf != null ? StillLevel(still, surf, L.p[i], L.p[i] - L.p[i - 1]) : L.lev[i];
                    }
                    else if (total - along[i] < 30f && probe.NearestOther(L.p[i], l, out float od, out float orr, out float olev)
                             && od < orr + L.r[i] + 7f && total - along[i] < 2f * orr + 12f)   // (7: as far apart as MergeRivers joins them)
                    { c.mouth = i; level = olev; c.intoRiver = true; }
                }
                // a river that stops a little short of a lake or the sea (at the head of a gully, say) runs on into it
                // too: left alone it faded out there, and the shore's raised beach stood between it and the water
                if (c.mouth < 0 && still != null && surf != null && data.WaterSdP(still, L.p[n - 1]) > -8f)
                {
                    c.mouth = n - 1;
                    level = StillLevel(still, surf, L.p[n - 1], ToWater(still, L.p[n - 1], L.p[n - 1] - L.p[n - 2]));
                }
                if (c.mouth >= 0)
                    for (int i = 0; i < n; i++)
                    {
                        float w = i >= c.mouth ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (along[c.mouth] - along[i]) / MouthRun);
                        c.lev[i] = Mathf.Lerp(L.lev[i], Mathf.Min(L.lev[i], level), w);
                    }
                if (c.mouth >= 0) Extend(c, l, probe, still, level);
                bool inLake = still != null && data.WaterSdP(still, L.p[0]) > -1.5f;
                bool inRiver = probe.NearestOther(L.p[0], l, out float sd0, out float sr0, out _) && sd0 < sr0 + 1.5f;
                c.spring = !inLake && !inRiver;
            }
            return outL;
        }

        /// <summary>Distance from p to the nearest river's water's edge (negative in it), at most 20.</summary>
        float RiverEdge(RiverIndex ri, Vector3 p)
        {
            if (ri == null) return 20f;
            return Mathf.Clamp(ri.EdgeDistance(p.normalized * BaseR, 20f), -5f, 20f);
        }

        /// <summary>A copy of values along a line smoothed (passes of 1-2-1 averaging; the ends stay put).</summary>
        static float[] SmoothValues(float[] src, int passes)
        {
            var a = (float[])src.Clone();
            int n = a.Length;
            if (n < 3) return a;
            var b = new float[n];
            for (int k = 0; k < passes; k++)
            {
                b[0] = a[0]; b[n - 1] = a[n - 1];
                for (int i = 1; i < n - 1; i++) b[i] = (a[i - 1] + 2f * a[i] + a[i + 1]) * 0.25f;
                (a, b) = (b, a);
            }
            return a;
        }

        /// <summary>A copy of a polyline smoothed (passes of 1-2-1 averaging, back onto the sphere; the ends stay put).</summary>
        static Vector3[] SmoothLine(Vector3[] src, int passes)
        {
            var a = (Vector3[])src.Clone();
            int n = a.Length;
            if (n < 3) return a;
            var b = new Vector3[n];
            for (int k = 0; k < passes; k++)
            {
                b[0] = a[0]; b[n - 1] = a[n - 1];
                for (int i = 1; i < n - 1; i++)
                    b[i] = ((a[i - 1] + 2f * a[i] + a[i + 1]) * 0.25f).normalized * a[i].magnitude;
                (a, b) = (b, a);
            }
            return a;
        }

        /// <summary>Which way the standing water lies from q, along the ground: the way its distance falls fastest, blended
        /// with the way the river was already going (so it bends toward the water rather than turning sharply).</summary>
        Vector3 ToWater(float[] still, Vector3 q, Vector3 going)
        {
            var up = q.normalized;
            var e1 = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var e2 = Vector3.Cross(up, e1);
            float gx = data.WaterSdP(still, q + e1) - data.WaterSdP(still, q - e1);
            float gy = data.WaterSdP(still, q + e2) - data.WaterSdP(still, q - e2);
            var grad = e1 * gx + e2 * gy;
            going -= up * Vector3.Dot(going, up);
            var g = grad.sqrMagnitude > 1e-6f ? grad.normalized : Vector3.zero;
            var w = going.sqrMagnitude > 1e-6f ? going.normalized : Vector3.zero;
            var d = w * 0.6f + g;
            return d.sqrMagnitude > 1e-6f ? d.normalized : w;
        }

        /// <summary>Carries a river on from its last point into the water at its mouth: into a lake or the sea until
        /// well inside it, into another river until well inside its channel. The new points are at that water's level.</summary>
        void Extend(ReplayData.RiverLine c, int self, RiverIndex probe, float[] still, float level)
        {
            int n = c.p.Length;
            var end = c.p[n - 1];
            float rad = end.magnitude, r = c.r[n - 1];
            if (!c.intoRiver && (still == null || data.WaterSdP(still, end) > 3f)) return;
            var dir = end - c.p[Mathf.Max(0, n - 3)];
            var ps = new List<Vector3>();
            var q = end;
            for (int k = 0; k < 12; k++)
            {
                // bending into the other river: blended with the way it was going (steering straight at the other's centre
                // line folded the ribbon into sharp triangles; going straight on, a river merged beside another ran on past
                // it and ended square)
                if (c.intoRiver)
                {
                    if (!probe.NearestOther(q, self, out float od, out float orr, out _, out var at) || od < orr * 0.4f) break;
                    var up0 = q.normalized; var to = at - q; to -= up0 * Vector3.Dot(to, up0);
                    var go = dir - up0 * Vector3.Dot(dir, up0);
                    if (to.sqrMagnitude > 1e-6f && go.sqrMagnitude > 1e-6f) dir = go.normalized * 0.8f + to.normalized;
                }
                if (!c.intoRiver) dir = ToWater(still, q, dir);      // bending toward the water if it lies to one side
                dir -= q.normalized * Vector3.Dot(dir, q.normalized);
                if (dir.sqrMagnitude < 1e-6f) break;
                q = (q + dir.normalized * 1.5f).normalized * rad;
                ps.Add(q);
                if (!c.intoRiver && data.WaterSdP(still, q) > 3f) break;
            }
            if (ps.Count == 0) return;
            var p2 = new Vector3[n + ps.Count]; var r2 = new float[n + ps.Count]; var l2 = new float[n + ps.Count];
            var o2 = new float[n + ps.Count];
            System.Array.Copy(c.p, p2, n); System.Array.Copy(c.r, r2, n); System.Array.Copy(c.lev, l2, n); System.Array.Copy(c.lev0, o2, n);
            for (int k = 0; k < ps.Count; k++)
            { p2[n + k] = ps[k]; r2[n + k] = r; l2[n + k] = Mathf.Min(level, c.lev[n - 1]); o2[n + k] = c.lev0[n - 1]; }
            c.p = p2; c.r = r2; c.lev = l2; c.lev0 = o2;
        }

        /// <summary>The ground under and beside a river: a bed just under its surface (a little deeper mid-stream), then
        /// banks that rise from the water's edge and ease back into the land. Low land beside a river is lifted into a
        /// bank so the river never floats above it, except at lakes and the sea (it runs into them).</summary>
        /// <summary>The ground shaped by every river within reach: the lowest of each one's shaping, so where rivers meet
        /// one can't build a bank up where the other is cutting down (shaped by the nearest alone, a sandy wedge rose in
        /// the fork of every junction).</summary>
        float CarveRiver(RiverIndex ri, Vector3 p, float h, float stillD, out bool carved)
        {
            carved = false;
            if (ri == null) return h;
            var nearRivers = nearRiversT ??= new List<(float dist, float r, float lev)>();
            ri.AllNear(p, BedPad + BankBand, nearRivers);
            if (nearRivers.Count < 2) return CarveRiver(ri, p, h, stillD, out carved, null);
            // the nearest shapes it; each other one pulls it down toward its own shaping by how near it is (fully in its
            // channel, not at all at the edge of its reach, so nothing jumps where a second river comes into reach)
            int ni = 0;
            for (int k = 1; k < nearRivers.Count; k++)
                if (nearRivers[k].dist - nearRivers[k].r < nearRivers[ni].dist - nearRivers[ni].r) ni = k;
            float res = CarveOne(nearRivers[ni].dist, nearRivers[ni].r, nearRivers[ni].lev, h, stillD, out carved);
            for (int k = 0; k < nearRivers.Count; k++)
            {
                if (k == ni) continue;
                var nr = nearRivers[k];
                float v = CarveOne(nr.dist, nr.r, nr.lev, h, stillD, out bool c);
                float w = 1f - Mathf.SmoothStep(0f, 1f, (nr.dist - nr.r - BedPad) / BankBand);
                res += w * Mathf.Min(0f, v - res);
                carved |= c && w > 0.5f;
            }
            // between two channels close enough that the shallows of both reach it (a fork, the inside of a hairpin): down
            // to the shelf under the water, so the water covers it (left as it was, a sandbar stood up through the water)
            float g1 = float.MaxValue, g2 = float.MaxValue, lvMin = float.MaxValue;
            foreach (var nr in nearRivers)
            {
                float g = nr.dist - nr.r;
                if (g < g1) { g2 = g1; g1 = g; } else if (g < g2) g2 = g;
                lvMin = Mathf.Min(lvMin, nr.lev);
            }
            float both = (1f - Mathf.SmoothStep(0f, 1f, (g1 - BedPad + 1f) / 2f)) * (1f - Mathf.SmoothStep(0f, 1f, (g2 - BedPad + 1f) / 2f));
            if (both > 0f && stillD < 0.5f)
            {
                res = Mathf.Lerp(res, Mathf.Min(res, lvMin - 0.3f), both);
                carved |= both > 0.5f;
            }
            return res;
        }
        [System.ThreadStatic] static List<(float dist, float r, float lev)> nearRiversT;   // (epochs are rebuilt on a worker)

        float CarveRiver(RiverIndex ri, Vector3 p, float h, float stillD, out bool carved, object single)
        {
            carved = false;
            if (!ri.Nearest(p, BedPad, out float dist, out float r, out float L)) return h;
            return CarveOne(dist, r, L, h, stillD, out carved);
        }

        /// <summary>The ground shaped by one river: dist from its centre line, its radius r and level L there.</summary>
        float CarveOne(float dist, float r, float L, float h, float stillD, out bool carved)
        {
            carved = false;
            float wb = r + BedPad;
            if (dist < wb)
            {
                // a deep channel down the middle (out to 2 units past the open water), easing up to a flat shelf just
                // under the surface that runs on to the banks (every corner a facet under the water can touch stays
                // under it, so none tilts up through its edge)
                float u = Mathf.Clamp01(dist / (r + 2f));
                float bed = L - 0.22f - (0.7f + 0.4f * Mathf.Min(r, 3f)) * (1f - u * u);
                carved = true;
                // on into a lake or the sea it shallows out over 6 units into the bed there (stopped at the shore, the
                // bed rose straight up out of the channel: a sandbar showing through the water in front of the mouth)
                if (stillD > 0f) bed = Mathf.Lerp(bed, h, Mathf.SmoothStep(0f, 1f, stillD / 6f));
                return Mathf.Min(h, bed);
            }
            if (stillD > 0.5f) return h;      // in the water, beside the channel: the lake's or sea's own bed
            float t = Mathf.SmoothStep(0f, 1f, (dist - wb) / BankBand);
            float bank = L - 0.22f + 0.55f * (dist - wb);
            if (t < 0.35f) carved = true;
            // by a lake or the sea: only cut, never build up, and never below the water's level + 0.15 (the shore's own
            // margin): cut lower, the lake's edge hung over the cut ground beside a river's mouth, seen from below
            if (stillD > -3f) return Mathf.Min(h, Mathf.Max(Mathf.Lerp(bank, h, t), L + 0.15f));
            return Mathf.Lerp(bank, h, t);
        }

        /// <summary>Planet: is there water to get over at pU, however shallow, and the height of its surface (above BaseR)?</summary>
        public bool WaterOver(Vector3 pU, out float surf)
        {
            var p = pU.normalized * BaseR; float g = HeightP(p); var ri = builtRivers;
            if (ri != null && ri.Nearest(p, 1.5f, out float d, out float r, out surf) && d < r + 0.7f) return true;
            surf = WaterOrGroundP(p); return surf - g > 0.04f;
        }

        /// <summary>Planet: true where a river ribbon covers the ground (no grass or pebbles there).</summary>
        public bool UnderRiver(Vector3 pU) => UnderRiver(pU, 0f);

        /// <summary>As above, for something reaching `pad` out from pU (a lawn sheet's tufts).</summary>
        public bool UnderRiver(Vector3 pU, float pad)
        {
            var ri = builtRivers;
            if (ri == null) return false;
            var p = pU.normalized * BaseR;
            // out to the furthest the waterline wanders (EvoRiver: _Shore 1.1 + 0.3 r + 0.45 of noise) plus a blade's
            // lean: grass short of that stood in the shallows, drawn through the water's surface
            const float Shore = 1.1f + 0.45f + 0.35f;
            if (!ri.Nearest(p, Shore + 1.5f + pad, out float dist, out float r, out _)) return false;
            return dist - pad < Mathf.Max(r + RibbonPad * 0.6f, r * 1.3f + Shore);
        }

        /// <summary>All the rivers' water as one mesh: a grid (RiverSub x the ground's, ~1 unit) over the cube map, only
        /// where a river reaches, so where rivers meet, double back or run side by side there is still one surface, never
        /// two overlapping (as separate ribbons they tinted twice, folded at bends and cut each other off at junctions).
        /// Each corner carries what the shader needs, blended over the rivers near it: normal: x how far downstream (the
        /// streaks scroll along it), y across from the centre lines of the rivers near (blended like the rest);
        /// uv0: distance from the nearest open water of any river (&lt; 0 in it), that river's open radius, where the water
        /// ends (past its open water), opacity; uv1: slope, foam below a fall, slope over the stretch around, distance
        /// from a spring's head.</summary>
        MeshArrays RiverArraysP(RiverIndex ri, float[] still, float[] grid)
        {
            var ma = new MeshArrays();
            if (ri == null) return ma;
            const int RiverSub = 3;
            int M = PG * RiverSub;
            float R0 = BaseR + WaterLevel;
            float reach = BedPad + 1.0f;                 // the water reaches over the flat bed (the shader ends it just short)
            float shelfW = reach - 1.4f;
            var lines = ri.lines;
            int nl = lines.Count;
            // per line: distance along, slope, slope over the stretch, foam below falls, opacity (fade in at a source that
            // isn't a spring, out where it ends without a mouth)
            var along = new float[nl][]; var slope = new float[nl][]; var slopeW = new float[nl][]; var foam = new float[nl][];
            var lfade = new float[nl][];
            // per line point: how deep the channel is down its middle (the ground there as carved), which caps how far the
            // water may sit under its level (RiverSink): a shallow run would be left a film of foam over bare bed
            var cdep = new float[nl][];
            for (int l = 0; l < nl; l++)
            {
                var L = lines[l]; var cd = cdep[l] = new float[L.p.Length];
                for (int i = 0; i < cd.Length; i++) cd[i] = grid != null ? L.lev[i] - HeightP(grid, L.p[i]) : RiverSink + 0.5f;
            }
            var springs = new List<Vector3>();
            for (int l = 0; l < nl; l++)
            {
                var L = lines[l]; int n = L.p.Length;
                var al = along[l] = new float[n];
                for (int i = 1; i < n; i++) al[i] = al[i - 1] + (L.p[i] - L.p[i - 1]).magnitude;
                float total = n > 0 ? al[n - 1] : 0f;
                var lv0 = L.lev0 ?? L.lev;
                var sl = slope[l] = new float[n]; var sw = slopeW[l] = new float[n]; var fo = foam[l] = new float[n];
                var fd = lfade[l] = new float[n];
                for (int i = 0; i < n; i++)
                {
                    int a1 = Mathf.Max(0, i - 1), b1 = Mathf.Min(n - 1, i + 1);
                    sl[i] = Mathf.Max(0f, lv0[a1] - lv0[b1]) / Mathf.Max(0.5f, al[b1] - al[a1]);
                    int a4 = Mathf.Max(0, i - 4), b4 = Mathf.Min(n - 1, i + 4);
                    sw[i] = Mathf.Max(0f, lv0[a4] - lv0[b4]) / Mathf.Max(0.5f, al[b4] - al[a4]);
                    fd[i] = (L.spring ? 1f : Mathf.SmoothStep(0f, 1f, al[i] / 3f))
                          * (L.mouth >= 0 || L.intoRiver ? 1f : Mathf.SmoothStep(0f, 1f, (total - al[i]) / 5f));
                }
                float carry = 0f;
                for (int i = 0; i < n; i++)
                {
                    float ds = i > 0 ? al[i] - al[i - 1] : 0f;
                    carry = Mathf.Max(carry * Mathf.Exp(-ds / 5f), Mathf.Clamp01((sl[i] - 0.4f) * 1.5f));   // only real falls leave a foamy pool
                    fo[i] = carry;
                }
                if (L.spring && n > 0) springs.Add(L.p[0]);
            }
            // distance still to go downstream, through the network: to the river's end, plus (a tributary) the river it
            // joins' distance to go from where it joins. Continuous across a junction, so the streaks the shader scrolls by
            // it run on from one river into the next, always the way the water level falls.
            var tail = new float[nl]; var done = new bool[nl]; var parent = new int[nl]; var pseg = new int[nl];
            for (int l = 0; l < nl; l++)
            {
                var L = lines[l]; parent[l] = -1;
                if (L.intoRiver && L.p.Length > 0 && ri.NearestOther(L.p[L.p.Length - 1], l, out _, out _, out _, out _, out int pl, out int ps))
                { parent[l] = pl; pseg[l] = ps; }
                else done[l] = true;
            }
            var dEnd = new float[nl][];
            for (int pass = 0; pass < 32; pass++)
            {
                bool any = false;
                for (int l = 0; l < nl; l++)
                {
                    if (dEnd[l] != null || !(done[l] || (parent[l] >= 0 && dEnd[parent[l]] != null))) continue;
                    if (!done[l]) tail[l] = dEnd[parent[l]][Mathf.Clamp(pseg[l], 0, dEnd[parent[l]].Length - 1)];
                    int n = lines[l].p.Length; var de = dEnd[l] = new float[n];
                    float total = n > 0 ? along[l][n - 1] : 0f;
                    for (int i = 0; i < n; i++) de[i] = total - along[l][i] + tail[l];
                    any = true;
                }
                if (!any) break;
            }
            for (int l = 0; l < nl; l++)
                if (dEnd[l] == null)
                {
                    int n = lines[l].p.Length; var de = dEnd[l] = new float[n];
                    for (int i = 0; i < n; i++) de[i] = (n > 0 ? along[l][n - 1] : 0f) - along[l][i];
                }
            // the cells any river reaches
            var cells = new HashSet<long>();
            float cellW = BaseR * Mathf.PI * 0.5f / M;
            foreach (var L in lines)
                for (int i = 0; i < L.p.Length; i++)
                {
                    var up = L.p[i].normalized;
                    var e1 = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    var e2 = Vector3.Cross(up, e1);
                    float H = L.r[i] + reach + cellW;
                    for (float ox = -H; ox <= H; ox += cellW * 0.7f)
                        for (float oy = -H; oy <= H; oy += cellW * 0.7f)
                        {
                            var q = L.p[i] + e1 * ox + e2 * oy;
                            int f = EvoPlanet.FaceCoords(EvoPlanet.ToSim(q.normalized), M, out float fi, out float fj);
                            int ci = Mathf.Clamp(Mathf.FloorToInt(fi), 0, M - 1), cj = Mathf.Clamp(Mathf.FloorToInt(fj), 0, M - 1);
                            cells.Add(((long)f * M + ci) * M + cj);
                        }
                }
            // the corners
            var id = new Dictionary<long, int>();
            var near = new List<(int line, int seg, float t, float d, float r)>();
            int V(int f, int i, int j)
            {
                long key = ((long)f * (M + 1) + i) * (M + 1) + j;
                if (id.TryGetValue(key, out int k)) return k;
                var dir = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, i, j, M));
                var p = dir * BaseR;
                ri.AllNearFull(p, reach + 1.5f, near);
                float dU = 20f, ws = 0f, lev = 0f, cdepth = 0f, rr = 0f, sl = 0f, sw = 0f, fo = 0f, fade = 0f, down = 0f, across = 0f;
                var flow = Vector3.zero;
                foreach (var nr in near)
                {
                    var L = lines[nr.line]; int a = nr.seg, b = a + 1; float t = nr.t;
                    float e = nr.d - nr.r;
                    dU = Mathf.Min(dU, e);
                    float w = Mathf.Exp(-Mathf.Max(0f, e) / 1.0f) + 1e-4f;
                    ws += w;
                    // across: signed, from each river's centre line, blended like the rest (taken from the nearest river
                    // alone it jumped where the nearest changed, at every junction: the streaks the shader lays out
                    // across the flow broke along a seam there)
                    var sd = L.p[b] - L.p[a]; var cp = Vector3.Lerp(L.p[a], L.p[b], t);
                    across += w * (Vector3.Dot(Vector3.Cross(dir, sd.normalized), p - cp) >= 0 ? nr.d : -nr.d);
                    lev += w * Mathf.Lerp(L.lev[a], L.lev[b], t);
                    cdepth += w * Mathf.Lerp(cdep[nr.line][a], cdep[nr.line][b], t);
                    rr += w * nr.r;
                    sl += w * Mathf.Lerp(slope[nr.line][a], slope[nr.line][b], t);
                    sw += w * Mathf.Lerp(slopeW[nr.line][a], slopeW[nr.line][b], t);
                    fo += w * Mathf.Lerp(foam[nr.line][a], foam[nr.line][b], t);
                    flow += w * (L.p[b] - L.p[a]).normalized;
                    down += w * Mathf.Lerp(dEnd[nr.line][a], dEnd[nr.line][b], t);
                    if (e < reach) fade = Mathf.Max(fade, Mathf.Lerp(lfade[nr.line][a], lfade[nr.line][b], t));
                }
                if (ws > 0f) { cdepth /= ws; lev /= ws; rr /= ws; sl /= ws; sw /= ws; fo /= ws; down /= ws; across /= ws; }
                else lev = -1f;
                flow -= dir * Vector3.Dot(flow, dir);
                flow = flow.sqrMagnitude > 1e-8f ? flow.normalized : Vector3.Cross(dir, Vector3.right).normalized;
                // into a lake or the sea: gone two units in, and just under its surface so it covers the end
                float sdS = still != null ? data.WaterSdP(still, p) : -100f;
                fade *= 1f - Mathf.SmoothStep(0f, 1f, (sdS + 1f) / 3f);
                float sink = 0.2f * Mathf.SmoothStep(0f, 1f, (sdS + 0.5f) / 2f);
                // the river runs RiverSink under the level it was carved to (its edge met by the banks, not hanging over
                // the shelf), easing back up over the last 12 units to a lake or the sea, where the bed shallows into theirs
                sink += Mathf.Clamp(cdepth - 0.45f, 0f, RiverSink) * (1f - Mathf.SmoothStep(0f, 1f, (sdS + 12f) / 10f));   // 0.45 always left down the middle
                float spD = 99f;
                foreach (var sp in springs) { float dd = (sp - p).sqrMagnitude; if (dd < spD * spD) spD = Mathf.Sqrt(dd); }
                ma.v.Add(dir * (R0 + lev + 0.02f - sink));
                ma.n.Add(new Vector3(-down, across, 0f));   // (not a normal: x how far downstream, y across)
                ma.uv0.Add(new Vector4(dU, rr, shelfW, fade));
                ma.uv1.Add(new Vector4(sl, fo, sw, spD));
                id[key] = ma.v.Count - 1;
                return ma.v.Count - 1;
            }
            foreach (long key in cells)
            {
                int f = (int)(key / ((long)M * M)), ci = (int)(key / M % M), cj = (int)(key % M);
                int a = V(f, ci, cj), b = V(f, ci + 1, cj), c = V(f, ci, cj + 1), d = V(f, ci + 1, cj + 1);
                // wind each quad to face up (away from the planet's centre)
                if (Vector3.Dot(Vector3.Cross(ma.v[b] - ma.v[a], ma.v[c] - ma.v[a]), ma.v[a]) >= 0)
                { ma.t.Add(a); ma.t.Add(b); ma.t.Add(c); ma.t.Add(b); ma.t.Add(d); ma.t.Add(c); }
                else
                { ma.t.Add(a); ma.t.Add(c); ma.t.Add(b); ma.t.Add(b); ma.t.Add(c); ma.t.Add(d); }
            }
            return ma;
        }
    }
}
