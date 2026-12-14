using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The den studio's living body (EvoStudioLife, fed by EvoReplayDirector.Creator): the watched animal stands
    /// as built, but breathes, turns its head toward your hand, and its limbs swing on springs about their roots (a twitch
    /// when you touch one, a wobble when you let go, a shiver when it's pulled past what it can pay for). Every part's
    /// drawn matrix goes to watchMats, so the studio's handles ride along. Visual only.</summary>
    public sealed partial class EvoCreatures
    {
        int watchSlot = -1; float watchS = 1f;

        /// <summary>A blow (or a poke): the animal flinches away along dir (world), by k (0..1), when it is next drawn.</summary>
        public void Poke(int id, Vector3 dir, float k) => hits[id] = new Hit { dir = dir, k = k };

        static Matrix4x4 About(Vector3 p, Quaternion q) => Matrix4x4.Translate(p) * Matrix4x4.Rotate(q) * Matrix4x4.Translate(-p);

        /// <summary>The head's turn (body space, about its neck) toward where the studio says it looks, eased.</summary>
        Matrix4x4 StudioLook(EvoStudioLife life, Pose pose, PartInfo head, Matrix4x4 body)
        {
            if (life.headHeld) return life.headLocal;
            float yaw = 0f, pitch = 0f;
            if (life.lookW > 0.001f)
            {
                var d = body.inverse.MultiplyPoint3x4(life.lookAt) - head.pivot;
                yaw = Mathf.Clamp(Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg, -EvoStudioLife.LookYaw, EvoStudioLife.LookYaw) * life.lookW;
                pitch = Mathf.Clamp(Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -EvoStudioLife.LookPitch, EvoStudioLife.LookPitch) * life.lookW;
            }
            float k = 1f - Mathf.Exp(-EvoStudioLife.LookEase * Mathf.Min(0.1f, Time.unscaledDeltaTime));
            life.headYaw = Mathf.Lerp(life.headYaw, yaw, k);
            life.headPitch = Mathf.Lerp(life.headPitch, pitch, k);
            // a poke whips the head round too (EvoCreatures.Fight's flinch)
            var q = Quaternion.AngleAxis(life.headYaw + pose.flinchHead * 0.6f, Vector3.up) * Quaternion.AngleAxis(life.headPitch, Vector3.forward);
            return life.headLocal = About(head.pivot, q);
        }

        /// <summary>One part of the studio's body: as built, but limbs turned by their springs at the root (later segments
        /// follow a little, so a wobble whips), the head as StudioLook set it, and what hangs on either riding along.</summary>
        Matrix4x4 StudioPart(EvoStudioLife life, PartInfo info, Matrix4x4 m, Matrix4x4 body)
        {
            string k = info.kind;
            if (k == "body") return m;
            if (k == "head") return info.shinSet ? body * info.shinLocal : body;
            if (k == "leg")
            {
                info.shinLocal = About(info.pivot, life.Turn(info.chain, info.side, 1f));
                info.shinSet = true;
                return body * info.shinLocal;
            }
            if (k == "shin") return info.parent != null && info.parent.shinSet ? body * info.parent.shinLocal : body;
            if (CreatureBuilder.IsChainSegment(k))
            {
                var par = info.parent;
                bool first = par == null || par.chain != info.chain || !CreatureBuilder.IsChainSegment(par.kind);
                var on = par != null && par.shinSet ? par.shinLocal : Matrix4x4.identity;
                info.shinLocal = on * About(info.pivot, life.Turn(info.chain, info.side, first ? 1f : EvoStudioLife.Follow));
                info.shinSet = true;
                return body * info.shinLocal;
            }
            if (info.parent != null && info.parent.shinSet) return body * info.parent.shinLocal;   // on the head or a limb
            return m;
        }
    }
}
