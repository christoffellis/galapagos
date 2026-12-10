using System;
using System.Collections.Generic;
using System.IO;

namespace EvolutionReplay
{
    public sealed partial class ReplayData
    {
        /// <summary>A planet run's fires (fire.bin, SimRun.Fire.cs), or null if it had none.</summary>
        public FireTrack fire;

        /// <summary>The fire as the sim recorded it: the volcanoes' craters, and a frame every few ticks while anything
        /// burned (each burning water-grid cell as cell &lt;&lt; 2 | level, Sim.SimKernel.FIRE_*). Nothing burns between a
        /// frame with no cells and the next frame.</summary>
        public sealed class FireTrack
        {
            public int NW, step;
            public int[] vents = new int[0];
            public int[] crater = new int[0];          // the craters' floors: lava for good (version 2 on)
            public int[] ticks = new int[0], erupt = new int[0], start = new int[0], count = new int[0];
            public int[] cells = new int[0];
            public int Frames => ticks.Length;

            public static FireTrack Load(string runDir)
            {
                string f = Path.Combine(runDir, "fire.bin");
                if (!File.Exists(f)) return null;
                byte[] b;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                { b = new byte[fs.Length]; int n = 0; while (n < b.Length) { int r = fs.Read(b, n, b.Length - n); if (r <= 0) break; n += r; } }
                if (b.Length < 20 || BitConverter.ToInt32(b, 0) != Sim.SimRun.FIRE_MAGIC) return null;
                var t = new FireTrack { NW = BitConverter.ToInt32(b, 8), step = BitConverter.ToInt32(b, 12) };
                int nv = BitConverter.ToInt32(b, 16), o = 20;
                t.vents = new int[nv];
                for (int v = 0; v < nv; v++, o += 4) t.vents[v] = BitConverter.ToInt32(b, o);
                if (BitConverter.ToInt32(b, 4) >= 2 && o + 4 <= b.Length)
                {
                    int ncr = BitConverter.ToInt32(b, o); o += 4;
                    if (ncr < 0 || o + 4L * ncr > b.Length) return null;
                    t.crater = new int[ncr];
                    for (int q = 0; q < ncr; q++, o += 4) t.crater[q] = BitConverter.ToInt32(b, o);
                }
                var tk = new List<int>(); var er = new List<int>(); var st = new List<int>(); var ct = new List<int>(); var cs = new List<int>();
                while (o + 12 <= b.Length)
                {
                    int tick = BitConverter.ToInt32(b, o), mask = BitConverter.ToInt32(b, o + 4), n = BitConverter.ToInt32(b, o + 8);
                    if (n < 0 || o + 12 + 4L * n > b.Length) break;          // a frame still being written (live)
                    o += 12;
                    tk.Add(tick); er.Add(mask); st.Add(cs.Count); ct.Add(n);
                    for (int q = 0; q < n; q++, o += 4) cs.Add(BitConverter.ToInt32(b, o));
                }
                t.ticks = tk.ToArray(); t.erupt = er.ToArray(); t.start = st.ToArray(); t.count = ct.ToArray(); t.cells = cs.ToArray();
                return t;
            }

            /// <summary>The last frame at or before tick (-1: none, or the fire had gone out by more than a few frames).</summary>
            public int FrameAt(float tick)
            {
                int l = 0, h = ticks.Length;
                while (l < h) { int m = (l + h) >> 1; if (ticks[m] <= tick) l = m + 1; else h = m; }
                int f = l - 1;
                if (f < 0 || tick - ticks[f] > 3 * step) return -1;    // past the last frame of a fire: out
                return f;
            }
        }
    }
}
