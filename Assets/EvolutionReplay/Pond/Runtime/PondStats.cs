using UnityEngine;

namespace EvolutionReplay.Pond
{
    /// <summary>What the pond drew this frame, by layer: draw calls, instances, triangles. Counting costs a few adds a
    /// call; the perf tool (PondPerf) reads it. Reset at the start of each PondDirector.Frame.</summary>
    public static class PondStats
    {
        public enum Layer { Floor, Water, Stems, Leaves, Rocks, Crusts, Eggs, Creatures, Count }
        public static readonly int[] calls = new int[(int)Layer.Count], instances = new int[(int)Layer.Count];
        public static readonly long[] tris = new long[(int)Layer.Count];

        /// <summary>Layers not to draw (a bit per Layer): a debugging aid for the stills (-pondHide leaves,water).</summary>
        public static int hidden;
        public static bool Hidden(Layer l) => (hidden & (1 << (int)l)) != 0;

        public static void Reset()
        {
            for (int i = 0; i < calls.Length; i++) { calls[i] = 0; instances[i] = 0; tris[i] = 0; }
        }

        public static void Add(Layer l, Mesh m, int n)
        {
            if (m == null || n <= 0) return;
            int i = (int)l;
            calls[i]++; instances[i] += n;
            tris[i] += (long)(m.GetIndexCount(0) / 3) * n;
        }
    }
}
