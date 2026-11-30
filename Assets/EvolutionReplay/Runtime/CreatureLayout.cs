using System;
using Unity.Mathematics;

namespace EvolutionReplay
{
    /// <summary>A place on the body's skin: u along the trunk (0 = the rump, 1 = the shoulders' front end, where the
    /// neck starts) and theta around it (0 = the top of the back, pi/2 = the side, pi = the belly). Paired parts mirror
    /// theta on the other side. Continuous, so it averages cleanly over a species and follows the spine when it bends.</summary>
    public struct Socket
    {
        public float u, theta;
        public Socket(float u, float theta) { this.u = u; this.theta = theta; }
    }

    /// <summary>Where a creature's parts go and how its spine is shaped: the "where" to the genes' "how much".
    ///
    /// For evolved animals it comes from seven layout genes (SimTables, -1..1, 0 = the old fixed layout) plus a small
    /// fixed taste per lineage hashed from the founder seed, like the part designs' taste (CreatureDesigns). So unrelated
    /// species stand and look different without evolution having to search over placements, and related ones stay alike.
    /// A player-made creature will carry its own layout (sockets set by hand) instead.
    ///
    /// Pure data and maths: the same on every thread and machine.</summary>
    public sealed class CreatureLayout
    {
        // ------------------------------------------------------------ the spine
        /// <summary>Trunk length factor; the girth shrinks with it so the volume (and mass) stays the same.</summary>
        public float bodyLen = 1f;
        /// <summary>-1..1: hind-heavy (thick hips) .. front-heavy (deep chest).</summary>
        public float girthBias;
        /// <summary>-1..1: swayback .. arched (roach) back, between the outermost standing legs.</summary>
        public float arch;
        /// <summary>-1..1: short .. long neck (long necks also rise).</summary>
        public float neckLen;
        /// <summary>-1..1: a short rump .. a long tapering tail end of the spine.</summary>
        public float tailLen;
        /// <summary>-1..1: a broad, low, round trunk .. a slim, tall one (its cross-section: height up, width down).</summary>
        public float depth;

        /// <summary>The trunk's cross-section: height and width factors on its round girth. Even at depth 0 it is a
        /// little taller than wide (a body, not a tube); the product stays about 1, so the bulk is about the same.</summary>
        public float2 Section()
        {
            float k = 0.3f + 0.5f * depth;
            float h = math.pow(2f, 0.5f * k);
            return new float2(h, 1f / h);
        }

        // ------------------------------------------------------------ legs (fractions of the half trunk length)
        /// <summary>Middle of the leg set along the trunk (-1 = rump, 1 = shoulders).</summary>
        public float legCentre = -0.025f;
        /// <summary>Half the distance from the hind to the front pair.</summary>
        public float legSpan = 0.575f;

        // ------------------------------------------------------------ parts that can sit anywhere on the trunk
        public Socket wings = WingsHome, claws = ClawsHome, sac = SacHome, brood = BroodHome, jump = JumpHome, dig = DigHome, ink = InkHome;

        /// <summary>Where each part was drawn before layouts existed (its design code still builds it there; the
        /// builder then moves it to its socket).</summary>
        public static readonly Socket WingsHome = new Socket(0.625f, 0.65f), ClawsHome = new Socket(0.8f, 1.7f),
            SacHome = new Socket(0.425f, 0f), BroodHome = new Socket(0.375f, 0f), JumpHome = new Socket(0.25f, 1.77f),
            DigHome = new Socket(0.775f, 2.5f), InkHome = new Socket(0.125f, math.PI);

        /// <summary>A lineage's fixed taste for one layout trait: -0.5..0.5 from the founder seed.</summary>
        public static float Taste(int seed, int key)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)(key + 101) * 0x85EBCA77u ^ 0x27D4EB2Fu;
                h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return (h & 0xffff) / 65535f - 0.5f;
            }
        }

        /// <summary>How much a lineage's taste moves things (0 turns it off: the genes alone).</summary>
        public static float TasteAmount = 1f;

        /// <summary>The layout of an evolved animal: its layout genes plus its lineage's taste.</summary>
        public static CreatureLayout FromGenes(Func<string, float> gene, int seed)
        {
            float G(string n) => math.clamp(gene(n), -1f, 1f);
            float T(int k) => TasteAmount * Taste(seed, k);
            float bias = G("leg_bias");
            var L = new CreatureLayout
            {
                bodyLen = math.pow(2f, 0.5f * G("body_len")),
                girthBias = math.clamp(G("girth_bias") + 0.4f * T(0), -1f, 1f),
                arch = math.clamp(G("back_arch") + 0.6f * T(1), -1f, 1f),
                neckLen = math.clamp(G("neck_len") + 0.5f * T(2), -1f, 1f),
                tailLen = math.clamp(G("tail_len") + 0.5f * T(3), -1f, 1f),
                depth = math.clamp(G("body_depth") + 0.4f * T(14), -1f, 1f),
                legCentre = -0.025f + 0.45f * bias + 0.12f * T(4),
                legSpan = 0.575f * (1f + 0.5f * G("leg_spread") + 0.25f * T(5)),
            };
            // the trunk parts drift with the lineage's taste; jumping legs and digging claws go with the legs
            L.wings = new Socket(WingsHome.u + 0.2f * T(6), WingsHome.theta + 0.6f * T(7));
            L.claws = new Socket(ClawsHome.u + 0.15f * T(8), ClawsHome.theta + 0.4f * T(9));
            L.sac = new Socket(SacHome.u + 0.3f * T(10), 0f);
            L.brood = new Socket(BroodHome.u + 0.35f * T(11), 0f);
            L.jump = new Socket(JumpHome.u + 0.5f * 0.45f * bias + 0.1f * T(12), JumpHome.theta);
            L.dig = new Socket(DigHome.u + 0.5f * 0.45f * bias, DigHome.theta);
            L.ink = new Socket(InkHome.u + 0.1f * T(13), InkHome.theta);
            return L;
        }
    }
}
