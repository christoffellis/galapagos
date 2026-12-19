using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace EvolutionReplay
{
    /// <summary>A creature's posture: how its body is pitched and curved so its centre of mass sits over its feet.
    ///
    /// The builder lays the body out level, along a straight spine (rest space). The posture then bends that spine in the
    /// side plane: the trunk pitches by <see cref="pitch"/>, the neck bends back by most of it so the head stays near
    /// level, and the back and tail bend back by some of it so the tail hangs as a counterweight. Every point of the body
    /// is carried along (skinned onto the curved spine) by <see cref="Point"/>, and every direction by <see cref="Rotate"/>.
    ///
    /// <see cref="Solve"/> finds the pitch: if the centre of mass is already over the feet the body stays level (pitch 0,
    /// and the warp is the identity). If it is ahead of the front feet (legs far back, a heavy head) the body rears up
    /// about the front pair; if it is behind the rear feet it tips forward about the rear pair. Other legs crouch or
    /// lift off the ground as the body turns. It stops early if the body would touch the ground (it rests on it then,
    /// like a kangaroo on its tail), trying a stronger tail curve first.
    ///
    /// Pure maths, no Unity objects: the same on every thread and machine.</summary>
    public sealed class CreaturePose
    {
        public float pitch;                 // trunk angle, radians, + nose up
        /// <summary>The furthest a front-heavy body rears up (radians): a two-legged animal leans like a kangaroo or a
        /// running bird, its tail as counterweight. (Allowed near upright, 1.35, a body built to walk on four stood like a
        /// meerkat with its arms out level; a slightly front-heavy lean reads far better.)</summary>
        public static float MaxRear = 0.55f;
        /// <summary>The furthest a body on two or more leg pairs pitches either way (radians, ~25 degrees).</summary>
        public static float MaxQuad = 0.44f;
        public float neckComp = 0.85f;      // how much of the pitch the neck takes back (1: the head stays level)
        public float tailComp = 0.6f;       // how much of it the back and tail take back
        public float xNeck, xHead, xTail, xTailEnd, refY;
        /// <summary>The back's own curve (back_arch): a hump of this height (negative: a sag) between the outermost
        /// standing hips, so the hips themselves stay where the legs hold them.</summary>
        public float archH, archA, archB;
        float3 pivot, shift;
        /// <summary>The slope the legs give the trunk (front legs longer than the hind ones raise the shoulders, like a
        /// giraffe's), and how far the pivot hip sits above or below its rest height on its own leg. The balance turns
        /// from there.</summary>
        float basePitch, pivLift;
        float lo, step;
        float2[] curve;
        const int N = 96;

        public bool IsLevel => math.abs(pitch) < 1e-5f && math.abs(archH) < 1e-5f;

        /// <summary>Spine angle at rest-space x.</summary>
        public float Angle(float x)
        {
            float a = pitch;
            if (x > xNeck) a *= 1f - neckComp * math.smoothstep(xNeck, xHead, x);
            else if (x < xTail) a *= 1f - tailComp * math.smoothstep(xTail, xTailEnd, x);
            if (archH != 0f && x > archA && x < archB)
            {
                float w = archB - archA;
                a += math.atan(archH * math.PI / w * math.cos(math.PI * (x - archA) / w));
            }
            return a;
        }

        float2 Curve(float x)
        {
            float f = (x - lo) / step;
            if (f <= 0f) { float a = Angle(lo); return curve[0] + (x - lo) * new float2(math.cos(a), math.sin(a)); }
            if (f >= N) { float hx = lo + N * step, a = Angle(hx); return curve[N] + (x - hx) * new float2(math.cos(a), math.sin(a)); }
            int i = (int)f;
            return math.lerp(curve[i], curve[math.min(i + 1, N)], f - i);
        }

        float3 Raw(float3 p)
        {
            float a = Angle(p.x), d = p.y - refY;
            var c = Curve(p.x);
            return new float3(c.x - math.sin(a) * d, c.y + math.cos(a) * d, p.z);
        }

        /// <summary>Where a rest-space point of the body goes.</summary>
        public float3 Point(float3 p) => IsLevel ? p : Raw(p) + shift;

        /// <summary>A direction at rest-space x, turned with the spine there (by a fraction w of the turn).</summary>
        public float3 Rotate(float3 v, float x, float w = 1f) => Rz(v, Angle(x) * w);

        public static float3 Rz(float3 v, float a)
        {
            float c = math.cos(a), s = math.sin(a);
            return new float3(v.x * c - v.y * s, v.x * s + v.y * c, v.z);
        }

        void Set(float p)
        {
            pitch = p + basePitch;
            curve ??= new float2[N + 1];
            curve[0] = new float2(lo, refY);
            for (int i = 0; i < N; i++)
            {
                float a = Angle(lo + (i + 0.5f) * step);
                curve[i + 1] = curve[i] + step * new float2(math.cos(a), math.sin(a));
            }
            shift = 0f;
            shift = pivot - Raw(pivot) + new float3(0f, pivLift, 0f);   // the pivot hip stays where its leg holds it
        }

        // ------------------------------------------------------------ the solve

        /// <summary>A lump of the body: rest-space centre, mass (volume), bottom radius, and whether it may not sink
        /// into the ground (feet-like parts such as jumping legs and root tendrils reach down by design).</summary>
        public struct Mass { public float3 p; public float m, r; public bool solid; }

        /// <summary>A leg pair: rest-space hip, the legs' mass (carried at the hip), the foot's rest height, and whether
        /// it stands on the ground (pairs still growing in are short and don't reach it yet).</summary>
        public struct Leg { public float3 hip; public float m, footY; public bool stands; }

        public static CreaturePose Level(float by) => new CreaturePose { refY = by };

        /// <param name="xHead">the head's x (the neck bends back by then)</param>
        /// <param name="xRear">the rump end of the spine (the back and tail bend back toward it)</param>
        /// <param name="arch">the back's hump height (back_arch; negative sags)</param>
        public static CreaturePose Solve(IList<Mass> body, IList<Leg> legs, float bl, float by, float hr, float S,
                                         float xHead, float xRear, float arch = 0f)
        {
            var P = new CreaturePose { refY = by, xNeck = 0.6f * bl, xHead = math.max(xHead, bl + 0.3f * hr), xTail = -0.55f * bl,
                                       xTailEnd = math.min(xRear, -bl) - 0.6f * bl };
            float lo = float.MaxValue, hi = float.MinValue, ground = 0f;
            foreach (var m in body) { lo = math.min(lo, m.p.x); hi = math.max(hi, m.p.x); if (m.solid) ground = math.min(ground, m.p.y - m.r); }
            if (body.Count == 0) return P;
            P.lo = lo - 0.5f * S; P.step = (hi - lo + S) / N;
            ground -= 0.01f * S;                // whatever touched the ground at rest may keep touching it

            int front = -1, rear = -1;
            for (int k = 0; k < legs.Count; k++)
            {
                if (!legs[k].stands) continue;
                if (front < 0 || legs[k].hip.x > legs[front].hip.x) front = k;
                if (rear < 0 || legs[k].hip.x < legs[rear].hip.x) rear = k;
            }
            if (front < 0) return P;            // nothing to stand on: a legless body lies as it is

            float fr = 0.12f * S;               // half a foot
            float sLo = legs[rear].hip.x - fr, sHi = legs[front].hip.x + fr;
            if (legs[front].hip.x - legs[rear].hip.x > 0.3f * bl)
            { P.archH = arch; P.archA = legs[rear].hip.x; P.archB = legs[front].hip.x; }
            // the slope: each end's hips where its own legs hold them (a leg longer than the trunk's height needs raises
            // its hip, a shorter one lowers it)
            float LiftOf(int k) => -legs[k].footY;
            if (front != rear && legs[front].hip.x - legs[rear].hip.x > 0.2f * bl)
            {
                float hf = legs[front].hip.y + LiftOf(front), hrr = legs[rear].hip.y + LiftOf(rear);
                P.basePitch = math.clamp(math.atan2(hf - hrr, legs[front].hip.x - legs[rear].hip.x), -0.35f, 0.35f);
            }
            P.pivot = legs[front].hip; P.pivLift = P.basePitch != 0f ? LiftOf(front) : 0f; P.Set(0f);
            float comX = Com(P, body, legs);
            if (comX >= sLo && comX <= sHi) return P;

            // Front-heavy (legs far back, a big head): it rears up about its front feet until the weight is back over
            // them, up to near upright (a biped). Back-heavy (legs far forward, a big tail): it leans forward a little
            // about its rear feet; if that isn't enough it sits back instead, onto whatever touches the ground first
            // (its tail, its belly, or a pair of short hind legs that then plant).
            bool rearUp = comX > sHi;
            int piv = rearUp ? front : rear;
            P.pivot = legs[piv].hip; P.pivLift = P.basePitch != 0f ? LiftOf(piv) : 0f;
            float target = rearUp ? sHi - 0.3f * fr : sLo + 0.3f * fr;

            float Bal(float t) { P.Set(t); return Com(P, body, legs) - target; }
            bool Clear(float t)
            {
                P.Set(t);
                foreach (var m in body) if (m.solid && P.Point(m.p).y - m.r < ground) return false;
                for (int k = 0; k < legs.Count; k++)
                {
                    if (k == piv) continue;
                    float rest = legs[k].hip.y - legs[k].footY, y = P.Point(legs[k].hip).y;
                    if (legs[k].stands ? y < 0.45f * rest : y < rest) return false;   // can't crouch lower / a short leg touches down
                }
                return true;
            }
            // the turn (toward lim) that balances it, or lim if none does
            float Balance(float lim)
            {
                float f0 = Bal(0f);
                if (math.sign(Bal(lim)) == math.sign(f0)) return lim;
                float a = 0f, b = lim;
                for (int it = 0; it < 24; it++) { float m = 0.5f * (a + b); if (math.sign(Bal(m)) == math.sign(f0)) a = m; else b = m; }
                return 0.5f * (a + b);
            }
            // turning toward lim, the last angle before something touches the ground
            float Contact(float lim)
            {
                if (Clear(lim)) return lim;
                float a = 0f, b = lim;
                for (int it = 0; it < 24; it++) { float m = 0.5f * (a + b); if (Clear(m)) a = m; else b = m; }
                return a;
            }

            float best;
            // (a body on two or more leg pairs stays within ~25 degrees of level: steeper, it sat like a kangaroo or stood
            // bolt upright; only a committed biped, one pair, rears further)
            float lim = front == rear ? MaxRear : MaxQuad;
            if (front == rear) P.neckComp = 1f;          // (a reared biped keeps its head level: the neck takes all of the pitch back)
            if (rearUp)
            {
                best = 0f;
                float[] tails = { 0.6f, 1.0f, 1.4f };     // the tail curves up harder rather than dragging, if it can
                for (int q = 0; q < tails.Length; q++)
                {
                    P.tailComp = tails[q];
                    float t = Balance(lim);
                    if (Clear(t)) { best = t; break; }
                    if (q == tails.Length - 1) best = Contact(t);   // can't balance without touching down: rest there
                }
            }
            else
            {
                float t = Balance(-0.45f);
                bool ok = math.abs(Bal(t)) < 0.5f * fr && Clear(t);
                best = ok ? t : Contact(front == rear ? 0.9f : MaxQuad);
            }
            // (the slope from the legs' lengths adds to it: the total stays within the cap too)
            if (front != rear) best = math.clamp(best, -MaxQuad - P.basePitch, MaxQuad - P.basePitch);
            P.Set(best);
            return P;
        }

        static float Com(CreaturePose P, IList<Mass> body, IList<Leg> legs)
        {
            double sx = 0, sm = 0;
            foreach (var m in body) { sx += m.m * P.Point(m.p).x; sm += m.m; }
            foreach (var l in legs) { sx += l.m * P.Point(l.hip).x; sm += l.m; }
            return sm > 0 ? (float)(sx / sm) : 0f;
        }
    }
}
