using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Gaits: which feet step together and how long each stays down, from a slow walk to flat out.
    /// Four legs walk (a lateral sequence: each foot in turn), trot (the diagonals together) and, flat out for their
    /// kind, gallop: a transverse gallop for plant-eaters, a rotary one for hunters, a bound for short legs under a long
    /// body or a jumper. Two legs walk and run, a jumper hops with both feet together. Many legs ripple a wave back to
    /// alternating tripods. The phase (pose.gait) says when each foot lifts; each foot then keeps its own swing
    /// (EvoCreatures.Foot), so a step that has begun lands, and a planted foot stretched to the end of its reach snaps
    /// a quick step instead of locking the leg straight (LegIK). Visual only.</summary>
    public sealed partial class EvoCreatures
    {
        float[] speciesTop = new float[0];     // each species' recent top speed (what "flat out" means for its kind)

        const int GallopTransverse = 0, GallopRotary = 1, GallopBound = 2;

        /// <summary>How far toward a gallop it is: going near its kind's top speed, and fast in itself.</summary>
        void UpdateGallop(AnimalState a, Pose pose, float dt)
        {
            int sp = a.species;
            if (sp >= speciesTop.Length) return;
            ref float top = ref speciesTop[sp];
            top = Mathf.Max(top * (1f - 0.03f * Mathf.Min(dt, 0.5f)), a.speed);   // forgets slowly
            int pairs = speciesPairs[sp];
            bool can = !a.flying && (pairs == 2 || (pairs == 1 && traits[sp].jump > 0.35f));
            float pace = top > 1e-4f ? a.speed / top : 0f;
            float want = can ? Smooth(0.72f, 0.9f, pace) * Smooth(0.45f, 0.8f, Mathf.Clamp01(a.speed * 1.4f)) : 0f;
            pose.gallop = Mathf.MoveTowards(pose.gallop, want, dt * 1.5f);
        }

        /// <summary>Its kind's gallop: a bound for short legs under a long body (or a jumper), a rotary gallop for
        /// hunters, a transverse one for the rest.</summary>
        int GallopStyle(int sp)
        {
            if (traits[sp].jump > 0.5f || speciesLegLen[sp] < 0.3f * speciesRad[sp]) return GallopBound;
            return traits[sp].diet > 0.5f ? GallopRotary : GallopTransverse;
        }

        /// <summary>The shorter way round from phase a to b (cycles).</summary>
        static float LerpPh(float a, float b, float t)
        {
            float d = b - a; d -= Mathf.Round(d);
            return a + d * t;
        }

        /// <summary>Where in its stride cycle (0..1) a leg is: touch-down at 0, planted until the duty factor, then
        /// swinging forward. pr 0 is the front pair, sb 0 the right side.</summary>
        float GaitOffset(PartInfo info, in Ctx c)
        {
            int sb = info.side > 0 ? 0 : 1, pairs = speciesPairs[c.sp], pr = info.pair;
            float run = c.pose.run, gal = c.pose.gallop;
            if (pairs <= 1)
                return LerpPh(0.5f * sb, 0.03f * sb, gal);                   // alternate; a jumper hops both feet together
            if (pairs == 2)
            {
                // walk: front-R 0, hind-L .25, front-L .5, hind-R .75 (each foot in turn); trot: the diagonals together
                float walk = pr == 0 ? 0.5f * sb : (sb == 1 ? 0.25f : 0.75f);
                float trot = ((pr + sb) % 2) * 0.5f;
                float o = LerpPh(walk, trot, run);
                if (gal <= 0f) return o;
                float g;
                bool hind = pr != 0;
                switch (GallopStyle(c.sp))
                {
                    case GallopBound:  g = hind ? 0.04f * sb : 0.5f + 0.04f * sb; break;          // hinds together, then the fronts
                    case GallopRotary: g = hind ? 0.1f * sb : 0.55f - 0.1f * sb; break;           // hinds, then the fronts round the other way
                    default:           g = hind ? 0.1f * sb : 0.45f + 0.1f * sb; break;           // hinds, then the fronts the same way round
                }
                return LerpPh(o, g, gal);
            }
            return ((pr + sb) % 2) * 0.5f + pr * 0.07f * (1f - run);          // a wave running back -> alternating tripods
        }

        /// <summary>The share of the cycle each foot is planted: most of it at a walk, under a third at a gallop.</summary>
        float GaitDuty(in Ctx c)
        {
            int pairs = speciesPairs[c.sp];
            float run = c.pose.run;
            float d = pairs <= 1 ? Mathf.Lerp(0.62f, 0.38f, run) : pairs == 2 ? Mathf.Lerp(0.66f, 0.42f, run) : Mathf.Lerp(0.66f, 0.5f, run);
            return Mathf.Lerp(d, pairs <= 1 ? 0.35f : 0.3f, c.pose.gallop);
        }

        /// <summary>Where a leg is in its stride: phase (cycles, not wrapped: whole cycles count its lift-offs), the
        /// duty factor, how far the planted foot travels under the body (body space) and how high it lifts.</summary>
        void Stride(PartInfo info, in Ctx c, out float phAbs, out float duty, out float D, out float lift)
        {
            var pose = c.pose;
            duty = GaitDuty(c);
            phAbs = pose.gait + GaitOffset(info, c);
            D = duty * c.cycle * pose.stepAmt;
            float legLen = speciesLegLen[c.sp] > 0f ? speciesLegLen[c.sp] : info.length;
            lift = (0.16f + 0.14f * pose.run + 0.12f * pose.gallop) * legLen * pose.stepAmt;   // a gallop tucks its feet up high
        }

        /// <summary>A light (far) leg's place in its stride: -1 back .. +1 forward along the swing, and how far it's
        /// lifted (0 planted .. 1 mid-swing). Planted, it sweeps back steadily; lifted, it swings forward quickly.</summary>
        float GaitSwing(PartInfo info, in Ctx c, out float up)
        {
            float duty = GaitDuty(c), ph = c.pose.gait + GaitOffset(info, c);
            ph -= Mathf.Floor(ph);
            if (ph < duty) { up = 0f; return 1f - 2f * ph / duty; }
            float u = (ph - duty) / (1f - duty);
            up = Mathf.Sin(u * Mathf.PI);
            return -1f + 2f * u * u * (3f - 2f * u);
        }

        /// <summary>How high the trunk rides over its feet this frame (world): a walk vaults over each planted leg
        /// (highest mid-step), a trot sinks onto it (lowest mid-step), a gallop rises once a stride into its flight.
        /// Running, the near ones (their legs bend by IK) crouch a little, so a knee is never locked straight.</summary>
        float GaitLift(Pose pose, int sp, float scale, float S, bool crouch)
        {
            if (pose.stepAmt <= 0f) return 0f;
            float legW = (speciesLegLen[sp] > 0f ? speciesLegLen[sp] : 0.35f * S) * scale;
            float g = pose.gait * Mathf.PI * 2f, sn = Mathf.Abs(Mathf.Sin(g));
            float walk = sn * 0.05f * S;
            float trot = (1f - sn) * 0.035f * legW;
            float gal = (0.5f + 0.5f * Mathf.Cos(g - 0.95f * Mathf.PI * 2f)) * 0.08f * legW;
            float bob = Mathf.Lerp(Mathf.Lerp(walk, trot, pose.run), gal, pose.gallop);
            float dip = crouch ? (0.04f * pose.run + 0.06f * pose.gallop) * legW : 0f;
            return (bob - dip) * pose.stepAmt;
        }

        /// <summary>A gallop rocks the trunk (degrees, + nose up): nose down as the front feet reach for the ground,
        /// up as they push off into the gathered flight.</summary>
        float GaitRock(Pose pose, int sp)
        {
            if (pose.gallop <= 0f || speciesPairs[sp] != 2) return 0f;
            return -6f * Mathf.Cos((pose.gait - 0.45f) * Mathf.PI * 2f) * pose.gallop * pose.stepAmt;
        }

        /// <summary>How many of its feet are off the ground right now.</summary>
        static int Swinging(Pose pose, int legs)
        {
            int n = 0, m = Mathf.Min(legs, pose.feet.Length);
            for (int i = 0; i < m; i++) if (pose.feet[i].swing) n++;
            return n;
        }
    }
}
