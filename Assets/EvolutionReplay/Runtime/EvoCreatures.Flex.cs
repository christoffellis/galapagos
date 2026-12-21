using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Flex: the trunk bends and the jaw drops, so a body isn't one rigid block.
    ///
    /// The spine curves sideways with each stride (a sprawler or a many-legged body more, a legless one slithers in an S),
    /// into a turn, up and down at a run, in a wave when it swims, and as idle life asks (curled round to groom, curled up
    /// asleep, a shake, the back up in a growl). The shader bends the trunk mesh (EvoFlex.hlsl, mode 1) and every part
    /// fixed to it (head, legs, limb chains, tail, fins) is carried along by BendAt, the same curve.
    ///
    /// The jaw opens as it reaches for a bite and snaps shut on it, chews, tears, laps, gapes in a bite or an alarm call,
    /// yawns, snarls and pants. The lower jaw is its own part, hinged at the back of the mouth (CreatureBuilder, kind
    /// "jaw"; LimbLocal swings it); bodies built before it had one drop the head mesh below the mouth line in the shader
    /// instead (EvoFlex.hlsl, mode 2).
    /// Visual only, like the rest of the drawing.</summary>
    public sealed partial class EvoCreatures
    {
        [Tooltip("How much bodies bend as they walk, turn and run (0 = rigid)")]
        public float spineFlex = 1f;
        [Tooltip("How far jaws open to eat, bite, call and yawn (0 = shut)")]
        public float jawMotion = 1f;
        /// <summary>Checks: hold every jaw open this far (degrees; -1 = off), add this to every spine's sideways curve.</summary>
        [System.NonSerialized] public float jawForce = -1f, bendForce = 0f;

        static readonly int FlexAId = Shader.PropertyToID("_EvoFlexA"), FlexBId = Shader.PropertyToID("_EvoFlexB");

        // this animal's curve (body space), for BendAt; and what its trunk and head are drawn with
        // (per thread: the parts of several animals are posed at once, each worker with the curve of the animal it's on)
        [System.ThreadStatic] static bool flexOn;
        [System.ThreadStatic] static float fa, fc, fv, fcx, finvL, fcy;
        [System.ThreadStatic] static Vector4 bodyFlexA, bodyFlexB, jawFlexA, jawFlexB;

        /// <summary>Where a part fixed at body-space point P goes when the spine bends, and how it turns with it:
        /// the same curve the shader bends the trunk with.</summary>
        /// <summary>Checks: where an animal's body was last drawn (body space -> world).</summary>
        public bool DrawnBody(int id, out Matrix4x4 m, out Vector3 mouth)
        {
            m = Matrix4x4.identity; mouth = Vector3.zero;
            if (!poses.TryGetValue(id, out var p)) return false;
            m = p.drawn; mouth = p.mouthOk ? p.mouthW : (Vector3)m.GetColumn(3);
            return true;
        }

        Matrix4x4 BendAt(Vector3 P)
        {
            if (!flexOn) return Matrix4x4.identity;
            float u = Mathf.Clamp((P.x - fcx) * finvL, -1.3f, 1.3f);
            float zo = fa * u * u + fc * u * u * u, yo = fv * u * u;
            float th = Mathf.Atan((2f * fa * u + 3f * fc * u * u) * finvL), ph = Mathf.Atan(2f * fv * u * finvL);
            var R = Quaternion.AngleAxis(-th * Mathf.Rad2Deg, Vector3.up) * Quaternion.AngleAxis(ph * Mathf.Rad2Deg, Vector3.forward);
            // Translate(P.x, fcy + yo, zo) * Rotate(R) * Translate(-P.x, -fcy, 0)
            var m = Matrix4x4.Rotate(R);
            m.m03 = P.x - (m.m00 * P.x + m.m01 * fcy); m.m13 = fcy + yo - (m.m10 * P.x + m.m11 * fcy); m.m23 = zo - (m.m20 * P.x + m.m21 * fcy);
            return m;
        }

        /// <summary>Work out this frame's spine curve and jaw for an animal (before its parts are placed).</summary>
        void SetFlex(in AnimalState a, Pose pose, List<Part> list, PartInfo head, bool swimming, bool off, float dt, float turned)
        {
            // turning: the body curves into it (eased, so a quick turn doesn't flick it)
            float turnRate = dt > 1e-5f ? turned / dt : 0f;
            pose.turnBend = Mathf.Lerp(pose.turnBend, Mathf.Clamp(turnRate * 0.06f, -0.16f, 0.16f), Mathf.Clamp01(dt * 5f));

            flexOn = false;
            bodyFlexA = bodyFlexB = jawFlexA = jawFlexB = Vector4.zero;

            // ---- the spine
            if (!off && spineFlex > 0f && list.Count > 0 && list[0].info.kind == "body")
            {
                var bb = list[0].mesh.bounds;
                float halfL = Mathf.Max(1e-3f, bb.extents.x);
                int pairs = a.species < speciesPairs.Length ? speciesPairs[a.species] : 0;
                float ph = pose.gait * Mathf.PI * 2f, w = pose.stepAmt * (swimming ? 0f : 1f);
                float kA = pairs == 0 ? 0.12f : pairs >= 3 ? 0.09f : pairs == 2 ? 0.065f : 0.04f;   // a slither / a sprawl / a trot / a biped
                float kC = pairs == 0 ? 0.11f : pairs >= 3 ? 0.03f : 0.015f;
                // (galloping: the back flexes up and down, not side to side)
                float A = kA * Mathf.Sin(ph) * w * (1f - 0.6f * pose.gallop) + pose.turnBend + pose.idleBendA + pose.fightBendA + bendForce;
                float C = kC * Mathf.Cos(ph) * w;
                float Vv = 0.05f * Mathf.Sin(ph) * (pose.run + 2.2f * pose.gallop) * w + pose.idleBendV + pose.fightBendV;   // flexing at a run (a gallop's bound), coiling to pounce
                if (swimming) { A += 0.09f * Mathf.Sin(pose.swim); C += 0.07f * Mathf.Cos(pose.swim); }
                float k = spineFlex * halfL;
                fa = Mathf.Clamp(A * k, -0.25f * halfL, 0.25f * halfL);
                fc = Mathf.Clamp(C * k, -0.2f * halfL, 0.2f * halfL);
                fv = Mathf.Clamp(Vv * k, -0.15f * halfL, 0.15f * halfL);
                fcx = bb.center.x; finvL = 1f / halfL; fcy = bb.center.y;
                flexOn = Mathf.Abs(fa) + Mathf.Abs(fc) + Mathf.Abs(fv) > 1e-4f * halfL;
                if (flexOn) { bodyFlexA = new Vector4(fa, fc, fv, fcy); bodyFlexB = new Vector4(fcx, finvL, 0f, 1f); }
            }

            // ---- the jaw (degrees, open)
            float jaw = 0f;
            float tt = pose.actTime;
            switch (pose.act)
            {
                case 1:   // eating: opens as it reaches, shuts on the bite, then chews
                    jaw = (24f * Smooth(0.2f, 0.8f, pose.eatAmt) * (1f - pose.eatChomp) + 9f * Mathf.Max(0f, pose.eatChew)) * pose.actW;
                    break;
                case 2:   // tearing at a carcass: a wide grip, worked open and shut
                    jaw = (14f + 12f * Mathf.Abs(Mathf.Sin(tt * 2.5f))) * pose.actW;
                    break;
                case 3:   // lapping
                    jaw = (5f + 5f * (0.5f + 0.5f * Mathf.Sin(tt * 9f))) * pose.actW;
                    break;
                case 4:   // fighting: gapes as it springs, snaps shut on the bite, roars, snarls (EvoCreatures.Fight)
                    jaw = pose.fightJaw * pose.actW;
                    break;
            }
            if (a.calling) jaw = Mathf.Max(jaw, 30f + 4f * Mathf.Sin(pose.clock * 25f));                   // an alarm call
            jaw = Mathf.Max(jaw, pose.idleJaw);                                                            // yawn, snarl
            jaw = Mathf.Max(jaw, pose.flinchJaw);                                                          // a yelp when hit
            jaw = Mathf.Max(jaw, pose.exert * 14f * (0.6f + 0.4f * Mathf.Sin(pose.breathPh)) * (1f - pose.actW));   // panting
            pose.jaw = jawForce >= 0f ? jawForce : Mathf.Lerp(pose.jaw, jaw * jawMotion, Mathf.Clamp01(dt * 22f));
            // bodies built with a lower jaw of their own swing it (LimbLocal "jaw"); older ones (prepared meshes, no jaw
            // part) drop the head mesh below the mouth line in the shader instead
            bool ownJaw = false;
            for (int i = 0; i < list.Count && !ownJaw; i++) ownJaw = list[i].info.kind == "jaw";
            if (head != null && pose.jaw > 0.3f && !ownJaw)
            {
                Vector3 K = head.knee, M = head.foot;
                float span = (M - K).magnitude;
                var hinge = new Vector3(K.x + 0.2f * (M.x - K.x), M.y, 0f);
                jawFlexA = new Vector4(hinge.x, hinge.y, M.x, M.y);
                jawFlexB = new Vector4(pose.jaw * Mathf.Deg2Rad, 0.07f * span, 0f, 2f);
            }
        }
    }
}
