using Unity.Mathematics;

namespace EvolutionReplay
{
    /// <summary>The coat's colouring, painted onto the trunk (paint rows: colour only, no shape): a pale belly under a
    /// darker back (countershading: every kind has it, some lineages more than others), and the lineage's markings over
    /// the back (CoatDesign): bands across it, a dark saddle, or a stripe down the spine. The throat and chin are paled
    /// with the head (CreatureBuilder.Build). After the alien creature concepts (Inspo/creatures, STYLE.md 12).</summary>
    public static partial class CreatureBuilder
    {
        // ------------------------------------------------------------ texture by region (CreatureForge)
        static bool LowerLimb(string kind) => kind == "shin" || kind == "prong";
        static bool Limb(string kind) => kind == "leg" || kind == "shin" || kind == "segarm" || kind == "prong";

        /// <summary>A part's skin texture mix (fish scales, fur, feathers, lizard scales): the body's, except the lower
        /// legs, which are scaly (a furry or feathered body stands on bare scaly shanks, like a bird's).</summary>
        public static float4 RegionSkin(float4 body, string kind)
        {
            if (!LowerLimb(kind)) return body;
            float soft = body.y + body.z;                       // fur + feathers
            return math.lerp(body, new float4(0, 0, 0, 1), math.saturate(0.3f + 0.6f * soft));
        }

        /// <summary>The skin's wear and pattern at a vertex (body space: y up): the spots and stripes sit on the back and
        /// fade down the flanks to a plain belly and down the legs to plain lower legs; the belly's skin is finer, the
        /// shanks' coarser (scutes).</summary>
        public static void RegionSurface(string kind, UnityEngine.Vector3 p, UnityEngine.Vector3 n, float hipY, ref UnityEngine.Vector4 style, ref UnityEngine.Vector4 spot)
        {
            float H = math.max(1e-3f, hipY);
            if (Limb(kind))
            {
                spot.w *= 0.85f * math.smoothstep(0.25f * H, 0.95f * H, p.y);
                if (LowerLimb(kind)) style.y = math.max(style.y, 0.65f);
                return;
            }
            float dorsal = math.smoothstep(-0.6f, 0.45f, n.y);   // 0 the belly .. 1 the back
            spot.w *= math.lerp(0.1f, 1f, dorsal);
            style.y *= math.lerp(0.35f, 1f, dorsal);
        }

        // ------------------------------------------------------------ colour by region
        /// <summary>The lineage's colouring of its extremities: dark stockings (most), pale ones, or barely any; a tail
        /// that darkens to its tip; sometimes a darker face.</summary>
        static void RegionTones(Ctx c)
        {
            float t = CreatureLayout.Taste(c.seed, 20);
            var dark = c.pal.dark;
            if (t > -0.3f) { c.legTone = Mix(c.main, dark, 0.75f); c.legToneK = 0.75f + 0.4f * t; }   // dark extremities on most (the concepts' rule)
            else if (t < -0.42f) { c.legTone = Pale(c, c.main); c.legToneK = 0.75f; }
            else { c.legTone = Mix(c.main, dark, 0.35f); c.legToneK = 0.5f; }
            float tt = CreatureLayout.Taste(c.seed, 21);
            c.tailTone = Mix(c.main, dark, 0.7f); c.tailToneK = tt > -0.3f ? 0.65f + 0.6f * tt : 0f;
            c.faceTone = CreatureLayout.Taste(c.seed, 22) > 0.15f ? Mix(c.main, dark, 0.35f) : c.main;
        }

        /// <summary>The lower leg's colour: a soft gradient from the body's colour at the knee to the lineage's leg tone
        /// at the foot, painted into the shin (one paint row: a colour per primitive made a hard "boot" line).
        /// Paint only colours skin, so hooves, claws and toenails keep theirs. Call with the shin's group current.</summary>
        static void Stockings(Ctx c, int row0, int thigh)
        {
            if (c.legToneK <= 0f) return;
            var g = c.B.s.groups[thigh];
            float kneeY = math.max(1e-3f, g.knee.y);
            var foot = new float3(g.foot.x, g.foot.y, g.foot.z);
            var col = math.lerp(c.main, c.legTone, math.saturate(0.9f * c.legToneK));
            c.B.Paint(V(foot.x, foot.y - 0.6f * kneeY, foot.z), V(1.1f * kneeY, 1.95f * kneeY, 1.1f * kneeY), col, 1f);   // (fading out over the knee: no ring where the shin meets the thigh)
        }

        static void Countershade(Ctx c, int n)
        {
            var B = c.B; var sp = c.spine; var ring = c.spineSec;
            var pale = Pale(c, c.main);
            // the belly: soft ellipsoids under every other node, overlapping, covering the lower half or so of the trunk
            for (int i = 0; i < n; i += 2)
            {
                var p = sp[i]; float rh = p.w * ring[i].x, rw = p.w * ring[i].y;
                float dx = i + 2 < n ? sp[i + 2].x - p.x : i > 0 ? p.x - sp[i - 2].x : 0.3f * c.bl;
                B.Paint(V(p.x, p.y - rh * 1.3f, 0), V(math.abs(dx) * 0.9f + 0.2f * rw, rh * 1.75f, rw * 3f), pale);   // a slab under the trunk, wide enough to take the whole flank: pale up to the flank's middle, fading to the back's colour above it: a light/dark split that still reads from the side once the sun shades the underside
            }
            if (c.legless) return;
            float bl = c.bl;
            var dark = Mix(c.main, c.pal.dark, 0.6f);
            switch (c.d.coat)
            {
                case CoatDesign.Bands:
                {   // dark bands across the back and down the flanks, closer together toward the rump
                    int nb = 6 + (int)(4.99f * (CreatureLayout.Taste(c.seed, 19) + 0.5f));
                    for (int i = 0; i < nb; i++)
                    {
                        float u = (i + 0.5f) / nb, x = bl * (-0.8f + 1.5f * math.pow(u, 0.85f));
                        var yr = SpineAt(c, x); var sc = SecAt(c, x);
                        float rh = yr.y * sc.x, rw = yr.y * sc.y;
                        B.Paint(V(x, yr.x + rh * 0.35f, 0), V(bl * 0.045f, rh * 1.05f, rw * 1.3f), Mix(c.main, c.pal.dark, 0.75f), 0.12f);   // crisp-edged
                    }
                    break;
                }
                case CoatDesign.Saddle:
                {   // a dark blanket over the back, from the withers to the hips
                    var yr = SpineAt(c, -0.05f * bl); var sc = SecAt(c, -0.05f * bl);
                    float rh = yr.y * sc.x, rw = yr.y * sc.y;
                    B.Paint(V(-0.05f * bl, yr.x + rh * 1.1f, 0), V(bl * 0.62f, rh * 1.15f, rw * 3f), Mix(c.main, c.pal.dark, 0.6f));
                    break;
                }
                case CoatDesign.Dorsal:
                {   // a dark stripe down the spine
                    for (float x = -bl * 0.95f; x <= bl * 0.95f; x += bl * 0.16f)
                    {
                        var yr = SpineAt(c, x); var sc = SecAt(c, x);
                        float rh = yr.y * sc.x, rw = yr.y * sc.y;
                        B.Paint(V(x, yr.x + rh * 0.95f, 0), V(bl * 0.13f, rh * 0.4f, rw * 0.32f), dark);
                    }
                    break;
                }
            }
        }
    }
}
