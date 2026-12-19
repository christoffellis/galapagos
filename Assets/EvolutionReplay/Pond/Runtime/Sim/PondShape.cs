using System;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>The player's own body design, drawn by the K studio: the free, creative part of the body (no DNA, no
    /// effect on the sim), as the land studio's CreatureBlueprint is. The spine: K control nodes from the snout (0) to
    /// the tail's tip (K - 1), each bent up / down (dy) and to the side (dz) off the straight body, and thicker or
    /// thinner there (girth). And where the parts sit: the eyes on the head, the side fins on the flank, the spike row
    /// along the back. Lengths in units of the body's length, so the design rides along as the body grows or is
    /// resized. PondBody.Build warps the body along it. Kept across deaths: you keep your look.</summary>
    public sealed class PondShape
    {
        public const int K = 7;
        public readonly float[] dy = new float[K], dz = new float[K], girth = new float[K];
        public float eyeX = 0.3f, eyeUp = 0.1f;          // the eye stalks' base: along the body and up (x L)
        public float finX = 0.08f, finY = -0.06f;        // the side fins' shoulder
        public float spikeX0 = 0.26f, spikeX1 = -0.12f;  // the spike row's span along the back
        public int version;

        public static readonly PondShape Default = new PondShape();

        public PondShape() { for (int i = 0; i < K; i++) girth[i] = 1f; }

        public PondShape Clone()
        {
            var c = new PondShape();
            CopyTo(c);
            return c;
        }

        public void CopyTo(PondShape c)
        {
            Array.Copy(dy, c.dy, K); Array.Copy(dz, c.dz, K); Array.Copy(girth, c.girth, K);
            c.eyeX = eyeX; c.eyeUp = eyeUp; c.finX = finX; c.finY = finY; c.spikeX0 = spikeX0; c.spikeX1 = spikeX1;
            c.version = version + 1;
        }

        public void Touch() => version++;

        /// <summary>Straight and unchanged (Build skips the warp).</summary>
        public bool Straight
        {
            get
            {
                for (int i = 0; i < K; i++) if (dy[i] != 0 || dz[i] != 0 || girth[i] != 1f) return false;
                return true;
            }
        }

        /// <summary>A spine edit at node k spreads to its neighbours (Gaussian, ~1.2 nodes), so a drag bends the body in
        /// a smooth curve instead of a kink: from the shape as it was when the drag began (from).</summary>
        public void SpreadSpine(PondShape from, int k, float ddy, float ddz, float dgirth)
        {
            for (int j = 0; j < K; j++)
            {
                float d = j - k;
                float w = d == 0 ? 1f : MathF.Abs(d) > 2 ? 0f : MathF.Exp(-0.5f * d * d / (1.2f * 1.2f));
                dy[j] = Math.Clamp(from.dy[j] + ddy * w, -0.45f, 0.45f);
                dz[j] = Math.Clamp(from.dz[j] + ddz * w, -0.45f, 0.45f);
                girth[j] = Math.Clamp(from.girth[j] + dgirth * w, 0.55f, 1.7f);
            }
            Touch();
        }

        /// <summary>Node k's place along the body (0 the snout .. 1 the tail's tip).</summary>
        public static float NodeU(int k) => k / (float)(K - 1);

        /// <summary>The spine at u (0 snout .. 1 tail tip), smooth through the nodes (Catmull-Rom): the offset (x L) and
        /// the girth.</summary>
        public (float y, float z, float g) At(float u)
        {
            float f = Math.Clamp(u, 0f, 1f) * (K - 1);
            int i = Math.Min(K - 2, (int)f);
            float t = f - i;
            return (CR(dy, i, t), CR(dz, i, t), CR(girth, i, t));
        }

        static float CR(float[] p, int i, float t)
        {
            float p0 = p[Math.Max(0, i - 1)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(K - 1, i + 2)];
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }
    }
}
