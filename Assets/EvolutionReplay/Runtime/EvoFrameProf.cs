// Section timers for one drawn frame of the director (off by default: one bool test per section). The batch profiler
// EvoFrameProfile turns them on and prints where a graphics frame's main-thread time goes; SimProf does the same for the
// sim's tick.
using System.Diagnostics;

namespace EvolutionReplay
{
    public static class EvoFrameProf
    {
        public static bool on;
        public const int SAMPLE = 0, MORPHS = 1, CAMERA = 2, WATER = 3, PLANTS = 4, HOME = 5, COVER = 6, NESTS_FIRE = 7,
                         AMBIENT = 8, LIGHT_SKY = 9, COLOURS = 10, CREATURES = 11, EVENTS = 12,
                         C_SETUP = 13, C_LOOP = 14, C_EFFECTS = 15, C_SUBMIT = 16,
                         H_CANOPY = 17, H_COLONIES = 18, H_PADS = 19, L_TICKS = 20, L_PULL = 21, L_ANALYSE = 22, P_LTREE = 23,
                         W_SHORE = 24, W_TMESH = 25, W_LEVEL = 26, W_BAKE = 27, W_WMESH = 28, W_RMESH = 29, PAD_LEVEL = 30, PAD_BAKE = 31,
                         G_TILES = 32, G_BUILD = 33, G_PICKUPS = 34, G_DRAW = 35,
                         K_RIG = 36, K_GLOBALS = 37, K_CULL = 38, K_FOLLOW = 39, P_SUBMIT = 40, N = 41;
        public static readonly string[] names = { "sample", "morphs", "camera", "world.water", "plants", "home", "groundCover", "nests+fire",
                                                  "ambient+sound", "light+sky", "colours", "creatures", "events",
                                                  "  c.setup", "  c.animalLoop", "  c.dying+fx+glow", "  c.submit",
                                                  "  h.canopy", "  h.colonies", "  h.pads(ground relevel)", "  l.ticks", "  l.pullLive", "  l.analyseStart", "  p.lTrees",
                                                  "  w.shoreTex", "  w.terrainMesh", "  w.relevel", "  w.bakeNormals", "  w.waterMesh", "  w.riverMesh", "  pad.level", "  pad.bake",
                                                  "  g.tiles", "  g.build", "  g.pickups", "  g.draw",
                                                  "  k.rig", "  k.globals", "  k.cull+brg", "  k.follow", "  p.submit" };
        public static readonly long[] t = new long[N];
        /// <summary>Managed heap growth in each section (bytes; a collection inside a section counts as nothing).</summary>
        public static readonly long[] alloc = new long[N];
        static long heapAt;
        public static readonly int[] calls = new int[N];
        /// <summary>The slowest single call of each section (ms), to catch spikes such as a water mesh swap.</summary>
        public static readonly double[] worst = new double[N];
        public static long Now { get { if (!on) return 0; heapAt = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong(); return Stopwatch.GetTimestamp(); } }

        public static void Lap(int s, ref long t0)
        {
            if (!on) return;
            long n = Stopwatch.GetTimestamp(), d = n - t0;
            t[s] += d; t0 = n; calls[s]++;
            long h = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            if (h > heapAt) alloc[s] += h - heapAt;
            heapAt = h;
            double ms = d * 1000.0 / Stopwatch.Frequency;
            if (ms > worst[s]) worst[s] = ms;
        }

        /// <summary>Instanced draw calls and instances per source this run (D_*): what the batch renderer has to flush.</summary>
        public const int D_CREATURES = 0, D_PLANTS = 1, D_LTREES = 2, D_COVER = 3, D_FIRE = 4, D_NESTS = 5, D_OTHER = 6, D_POOLED = 7, DN = 8;
        public static readonly string[] drawNames = { "creatures", "plants", "L-trees", "groundCover", "fire", "nests", "other", "pooled renderers (count = frames)" };
        public static readonly long[] drawCalls = new long[DN], drawInst = new long[DN];
        public static void Draw(int src, int n) { if (!on) return; drawCalls[src]++; drawInst[src] += n; }

        public static void Reset() { for (int i = 0; i < N; i++) { t[i] = 0; worst[i] = 0; alloc[i] = 0; calls[i] = 0; }
            for (int i = 0; i < DN; i++) { drawCalls[i] = 0; drawInst[i] = 0; } }

        public static double Ms(int s) => t[s] * 1000.0 / Stopwatch.Frequency;
    }
}
