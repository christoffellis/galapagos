using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The den studio's animal, alive under your hand (EvoReplayDirector.Creator feeds it; EvoCreatures draws it):
    ///   it breathes (the idle breath, deeper: BreathBoost)
    ///   its head turns toward your hand, or the limb you hold; left alone a while, it looks back at you (the camera)
    ///   each limb hangs on a damped spring about its root: touch one and it twitches, let go after a pull and it wobbles
    ///   and settles, pull it past what it can pay for and it shivers
    ///   remade, it pops up to size and shakes itself
    /// Visual only, real time (the world is paused). Tuning at the top.</summary>
    public sealed class EvoStudioLife
    {
        // ---- tuning
        public const float SpringK = 150f;        // limb springs: stiffness (1/s²): ~2 Hz
        public const float SpringDamp = 7.5f;     // ... damping (1/s): settles in ~0.6 s
        public const float MaxSwing = 0.45f;      // radians a limb can swing on its spring
        public const float Follow = 0.35f;        // how much of the root's swing each later segment adds (a whip)
        public const float BreathBoost = 1.8f;    // the idle breath, deeper (it's close up and still)
        public const float LookYaw = 35f, LookPitch = 20f, LookEase = 6f;   // head turn limits (deg), easing (1/s)
        public const float IdleGlance = 3f;       // seconds the pointer rests before it looks back at you
        public const float TwitchKick = 1.2f;     // a limb first touched: its kick (rad/s)
        public const float WobbleKick = 5f;       // let go: kick (rad/s) per unit of how far it was pulled (body scales)
        public const float ShiverKick = 10f;      // past its budget: random kicks (rad/s per second at full strain)

        readonly Vector3[] ang = new Vector3[LimbChains.MAXC], vel = new Vector3[LimbChains.MAXC];
        readonly System.Random rnd = new System.Random(7);

        // the look (world point, weight); the head's eased turn (EvoCreatures.StudioLook writes)
        public Vector3 lookAt; public float lookW;
        public float headYaw, headPitch;
        // a limb is in your hand: the head holds exactly as it is (a limb on the head must not move under the hand)
        public bool headHeld; public Matrix4x4 headLocal = Matrix4x4.identity;
        // the whole body: scale (the remade pop) and roll (its shake), applied by EvoCreatures
        public float pop = 1f, roll;
        float popV = 0f, shakeT = -1f;
        // strain now, per chain (0..1), set each frame by the studio
        readonly float[] strain = new float[LimbChains.MAXC];
        // calls: when each may next be heard (real seconds)
        float nextGreet, nextGrowl, nextPurr;
        public float Rnd01 => (float)rnd.NextDouble();

        /// <summary>A limb's swing now, as a turn about its root (body space; the left side mirrored), times w.</summary>
        public Quaternion Turn(int c, float side, float w)
        {
            if (c < 0 || c >= ang.Length) return Quaternion.identity;
            var a = ang[c] * w;
            float m = a.magnitude;
            if (m < 1e-5f) return Quaternion.identity;
            var q = Quaternion.AngleAxis(m * Mathf.Rad2Deg, a / m);
            return side < 0 ? CreatureBlueprint.Mirror(q) : q;
        }

        /// <summary>A kick to limb c's spring (rad/s, about an axis in body space).</summary>
        public void Kick(int c, Vector3 radPerSec)
        {
            if (c >= 0 && c < vel.Length) vel[c] += radPerSec;
        }

        /// <summary>A small twitch about a random axis across the limb (a muscle tensing under your hand).</summary>
        public void Twitch(int c, float k = 1f) => Kick(c, RandomAxis() * TwitchKick * k);

        /// <summary>Let go of limb c after pulling it `pulled` (body scales): it swings on about `axis` (the turn the pull
        /// made, body space, the right side's; any axis if unknown) and wobbles back.</summary>
        public void Wobble(int c, float pulled, Vector3 axis)
        {
            var ax = axis.sqrMagnitude > 1e-10f ? axis.normalized : RandomAxis();
            Kick(c, ax * WobbleKick * Mathf.Clamp(pulled, 0.15f, 1.2f));
        }

        /// <summary>A hand holds limb c: its spring stays within `allow` radians (it can only shiver against the hand).</summary>
        public void Hold(int c, float allow)
        {
            if (c < 0 || c >= ang.Length) return;
            if (ang[c].magnitude > allow) ang[c] = ang[c].normalized * allow;
            vel[c] *= 0.7f;
        }

        public void SetStrain(int c, float s) { if (c >= 0 && c < strain.Length) strain[c] = s; }
        public void ClearStrain() => System.Array.Clear(strain, 0, strain.Length);

        /// <summary>Remade: it starts a little small, springs up to size and shakes itself.</summary>
        public void Pop() { pop = 0.9f; popV = 0f; shakeT = 0f; }

        Vector3 RandomAxis()
        {
            var v = new Vector3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f);
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.up;
        }

        /// <summary>A frame (real seconds): the springs, the shiver, the pop and shake.</summary>
        public void Step(float dt)
        {
            dt = Mathf.Min(dt, 0.05f);
            for (int c = 0; c < ang.Length; c++)
            {
                if (strain[c] > 0.01f) vel[c] += RandomAxis() * ShiverKick * strain[c] * dt * 6f;
                // semi-implicit Euler, two half steps (stiff enough to need them at low frame rates)
                for (int h = 0; h < 2; h++)
                {
                    float d = dt * 0.5f;
                    vel[c] += (-SpringK * ang[c] - SpringDamp * vel[c]) * d;
                    ang[c] += vel[c] * d;
                }
                if (ang[c].magnitude > MaxSwing) { ang[c] = ang[c].normalized * MaxSwing; vel[c] *= 0.5f; }
            }
            // the pop: an underdamped spring up to full size
            popV += (-(pop - 1f) * 220f - popV * 11f) * dt;
            pop += popV * dt;
            if (shakeT >= 0f)
            {   // a dog's shake: quick rolls, dying away
                shakeT += dt;
                roll = Mathf.Sin(shakeT * 34f) * 9f * Mathf.Exp(-shakeT * 5f) * Mathf.Clamp01(shakeT * 8f);
                if (shakeT > 0.9f) { shakeT = -1f; roll = 0f; }
            }
        }

        /// <summary>May it make this kind of sound now? (Each kind has its own gap, so it isn't a chatterbox.)</summary>
        public bool Ready(CallKind kind, float now)
        {
            switch (kind)
            {
                case CallKind.Greet: if (now < nextGreet) return false; nextGreet = now + 2.5f + 3f * Rnd01; return true;
                case CallKind.Threat: if (now < nextGrowl) return false; nextGrowl = now + 1.6f; return true;
                case CallKind.Rest: if (now < nextPurr) return false; nextPurr = now + 6f + 4f * Rnd01; return true;
                default: return true;
            }
        }

        public void Reset()
        {
            System.Array.Clear(ang, 0, ang.Length); System.Array.Clear(vel, 0, vel.Length); ClearStrain();
            pop = 1f; popV = 0f; roll = 0f; shakeT = -1f; lookW = 0f; headYaw = headPitch = 0f;
            nextGreet = nextGrowl = nextPurr = 0f;
        }
    }
}
