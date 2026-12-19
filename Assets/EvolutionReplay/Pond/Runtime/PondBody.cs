using System;
using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using Unity.Mathematics;
using UnityEngine;

namespace EvolutionReplay.Pond
{
    /// <summary>A tide-pool creature's body as a <see cref="CreatureShape"/> (blended ellipsoids, cones and membranes),
    /// meshed by the same CreatureForge / CreatureMesher as the land animals, so it wears the same CG skin
    /// (Inspo/STYLE.md 11): wet skin, mottling, a pale belly, glossy eyes, thin fins that glow when backlit.
    /// An alien tadpole: a big round head-body, a long tapering tail wrapped in a fin fold that runs up onto the back,
    /// eyes on short stalks (a third on the brow with good eyes), soft feelers at the snout, glowing spots along the
    /// flanks, and frilled side fins. Body space: +x forward (the snout), y up, z to the side; L long (render units).
    /// Groups: 0 "body" (everything but the side fins: one mesh, so the swim wave (EvoFlex mode 3) ripples it whole,
    /// tail and fin fold together), "pfin" x2 (pivot at the shoulder; they row, and ripples run across them, mode 4).
    /// What each gene shows: size the length; tail the tail's length and the fin fold's depth; fins the side fins and
    /// the crest; eyes the eyes and their stalks (and the third eye); spikes hard spines along the crest (and the
    /// flanks when high); diet the mouth (a round grazing disc .. a wide toothed jaw); hue / hue2 the colours, the
    /// markings and the glowing spots.</summary>
    public static class PondBody
    {
        /// <summary>Render units per sim metre: a 5 cm creature is 0.5 units, the size of the land animals, so the
        /// shaders' detail scales (skin, water absorption, caustics) fit.</summary>
        public const float Scale = 10f;


        sealed class W
        {
            public readonly CreatureShape s = new CreatureShape();
            public int cur;
            static float[] Row() { var r = new float[CreatureShape.Np]; r[12] = r[16] = r[20] = 1f; return r; }

            public int Begin(string kind, float3 pivot, float side = 1, float length = 1)
            {
                s.groups.Add(new PartInfo { kind = kind, hasPivot = true, pivot = pivot, side = side, length = length });
                return cur = s.groups.Count - 1;
            }

            public void Ell(float3 c, float3 radii, float3 col, float k = 0, float spec = 0.3f, int pat = CreatureShape.PatSkin,
                            float3x3? axes = null, float3? eyeDir = null, float eyeStyle = 0, float emit = 0)
            {
                var r = Row();
                r[1] = c.x; r[2] = c.y; r[3] = c.z; r[9] = radii.x; r[10] = radii.y; r[11] = radii.z;
                if (axes.HasValue)
                {
                    var a = axes.Value;
                    r[12] = a.c0.x; r[13] = a.c0.y; r[14] = a.c0.z;
                    r[15] = a.c1.x; r[16] = a.c1.y; r[17] = a.c1.z;
                    r[18] = a.c2.x; r[19] = a.c2.y; r[20] = a.c2.z;
                }
                r[21] = k; r[22] = col.x; r[23] = col.y; r[24] = col.z; r[25] = spec; r[26] = emit; r[27] = pat;
                if (eyeDir.HasValue) { var e = math.normalize(eyeDir.Value); r[28] = e.x; r[29] = e.y; r[30] = e.z; r[31] = eyeStyle; }
                r[32] = c.x; r[33] = c.y; r[34] = c.z; r[35] = math.cmax(radii) + 1e-3f;
                s.rows.Add(r); s.rowGroup.Add(cur);
            }

            public void Cone(float3 a, float3 b, float r1, float r2, float3 col, float k = 0, float spec = 0.3f, int pat = CreatureShape.PatSkin)
            {
                var r = Row();
                r[0] = 1f;
                r[1] = a.x; r[2] = a.y; r[3] = a.z; r[4] = b.x; r[5] = b.y; r[6] = b.z; r[7] = r1; r[8] = r2;
                r[21] = k; r[22] = col.x; r[23] = col.y; r[24] = col.z; r[25] = spec; r[27] = pat;
                var m = (a + b) * 0.5f;
                r[32] = m.x; r[33] = m.y; r[34] = m.z; r[35] = math.length(b - a) / 2 + math.max(r1, r2) + 1e-3f;
                s.rows.Add(r); s.rowGroup.Add(cur);
            }

            public void Paint(float3 c, float3 radii, float3 col, float edge = 0f)
            {
                var r = Row();
                r[0] = 3f; r[21] = edge;
                r[1] = c.x; r[2] = c.y; r[3] = c.z; r[9] = radii.x; r[10] = radii.y; r[11] = radii.z;
                r[22] = col.x; r[23] = col.y; r[24] = col.z; r[27] = CreatureShape.PatNone;
                r[32] = c.x; r[33] = c.y; r[34] = c.z; r[35] = math.cmax(radii) + 1e-3f;
                s.rows.Add(r); s.rowGroup.Add(cur);
            }
        }

        static float3x3 Axes(float3 x, float3 y)
        {
            x = math.normalize(x); var z = math.normalize(math.cross(x, y)); y = math.cross(z, x);
            return new float3x3(x, y, z);
        }

        /// <summary>Body length in render units for a genome at a growth stage.</summary>
        public static float Length(PondConfig cfg, PondGenome g, float grown = 1f)
            => (cfg.minLen + (cfg.maxLen - cfg.minLen) * g[PondGenome.Size]) * (0.25f + 0.75f * grown) * Scale;

        /// <summary>Hue gene -> the land animals' palette (hues kept off the greens and teals of the plants).</summary>
        public static CreatureBuilder.Palette PaletteOf(PondGenome g) => PaletteAt(g, g[PondGenome.Hue]);

        /// <summary>The palette at some hue, with the genome's saturation (hue2).</summary>
        public static CreatureBuilder.Palette PaletteAt(PondGenome g, float hue)
        {
            var rgb = Color.HSVToRGB(Mathf.Repeat(hue, 1f), 0.55f + 0.35f * g[PondGenome.Hue2], 0.85f);
            return CreatureBuilder.MakePalette(rgb.r, rgb.g, rgb.b);
        }

        /// <summary>The tail's hue: the head's turned by the gradient gene (0.5 = none, 0 or 1 = the complement), shown in
        /// full by males and at a quarter by females (sexual dimorphism: she chooses, he shows).</summary>
        public static float TailHue(PondGenome g, bool male) => g[PondGenome.Hue] + (g[PondGenome.Grad] - 0.5f) * (male ? 1f : 0.25f);

        /// <summary>Where the head ends and the tail starts, as fractions of L from the snout end (x = +0.46 L): the
        /// swim wave grows from the head back.</summary>
        public const float SnoutX = 0.46f, TailTipX = -0.54f;   // the fin fold runs on past the tail tip

        /// <summary>What a studio handle is on (PondDirector.Studio).</summary>
        public enum AnchorKind { Spine, Eye, Fin, Spikes, Armor, Mouth, Legs, Skin, Lungs }

        /// <summary>A handle's place on the built body (body space, render units, as the mesh): index = the spine node, or
        /// the side (0 left, 1 right) for eyes and fins. ghost: the part isn't there yet (a level would add it).</summary>
        public struct Anchor
        {
            public AnchorKind kind;
            public int index;
            public Vector3 pos;
            public bool ghost;
        }

        /// <summary>The body's shape: genes for what it has (and how much), the player's PondShape (if any) for how it is
        /// drawn: the spine's bends and girth, where the eyes, fins and spikes sit. anchors (if given) gets the studio's
        /// handles, on the body as built.</summary>
        public static CreatureShape Build(PondConfig cfg, PondGenome g, int seed, PondShape design = null, List<Anchor> anchors = null,
                                          float escLegs = 0f, float escSkin = 0f, float escLungs = 0f, bool male = true, float detail = 1f)
        {
            var sheets = new PondFins();
            var fans = new List<Action<Func<float3, float3>>>();       // built last, once the spine's bend is known
            var sh = design ?? PondShape.Default;
            var w = new W();
            var pal = PaletteOf(g);
            float L = Length(cfg, g);
            float tail = g[PondGenome.Tail], fins = g[PondGenome.Fins], eyes = g[PondGenome.Eyes], spikes = g[PondGenome.Spikes];
            float diet = g[PondGenome.Diet], mark = g[PondGenome.Hue2];
            float3 skin = math.lerp(pal.main, pal.dark, 0.3f * escSkin), belly = math.lerp(skin, new float3(0.85f, 0.83f, 0.75f), 0.6f);   // thick skin: darker, leathery
            // the colour gradient, head to tail (PondGenome.Grad), and a male's showy veil fins (PondGenome.Showy)
            var palT = PaletteAt(g, TailHue(g, male));
            float3 skinT = math.lerp(palT.main, palT.dark, 0.3f * escSkin);
            // head to tail through the hues between (a straight mix of two far hues goes through mud: orange to purple via brown)
            float hue0 = g[PondGenome.Hue], hue1 = TailHue(g, male);
            if (hue1 - hue0 > 0.25f) hue1 -= 1f;          // the warm way round (orange to purple through red and magenta, not navy)
            else if (hue1 - hue0 < -0.25f) hue1 += 1f;
            float3 SkinAt(float u)
            {
                var pu = PaletteAt(g, math.lerp(hue0, hue1, math.smoothstep(0f, 1f, u)));
                return math.lerp(pu.main, pu.dark, 0.3f * escSkin);
            }
            float show = male ? g[PondGenome.Showy] : 0f;
            float3 veil = math.lerp(palT.membrane, palT.main, 0.55f * math.saturate(show * 1.5f));   // a showy fin takes the tail's colour
            float bulk = 1.08f - 0.16f * tail;                       // strong swimmers carry a slimmer head-body

            // ---- head-body: one round bulb, a little flattened below, with the gut swelling behind it
            w.Ell(new float3(0.2f * L, 0.01f * L, 0), new float3(0.25f * L, 0.17f * L * bulk, 0.19f * L * bulk), SkinAt(0.05f), 0.07f * L);
            w.Ell(new float3(0.0f, -0.01f * L, 0), new float3(0.17f * L, 0.13f * L * bulk, 0.15f * L * bulk), SkinAt(0.6f), 0.07f * L);
            // ---- the tail: a long tapering muscle, longer and thicker at the root with the tail gene
            float tl = 0.85f + 0.15f * tail;
            //      in pieces, so a designed spine can curve it
            {
                var t0 = new float3(-0.08f * L, 0, 0); var t1 = new float3(TailTipX * 0.52f * L * tl, 0.01f * L, 0);   // ends where the fan begins: no spike through it
                float r0 = (0.06f + 0.025f * tail) * L, r1 = 0.026f * L;
                const int TN = 4;
                for (int i = 0; i < TN; i++)
                {
                    float a = i / (float)TN, b = (i + 1) / (float)TN;
                    w.Cone(math.lerp(t0, t1, a), math.lerp(t0, t1, b), math.lerp(r0, r1, 1f - (1f - a) * (1f - a)), math.lerp(r0, r1, 1f - (1f - b) * (1f - b)), SkinAt(0.75f + 0.25f * (a + b) * 0.5f), i == 0 ? 0.05f * L : 0.004f * L);
                }
            }
            // a round end to the tail, inside the fan's solid root
            w.Ell(new float3(TailTipX * 0.52f * L * tl, 0.01f * L, 0), new float3(0.03f * L, 0.026f * L, 0.026f * L), SkinAt(1f), 0.012f * L);
            // ---- the fins (PondFins sheets): one continuous veil round the tail, a fold along its back and belly that
            //      sweeps round into a fan at the tip (deeper with the tail gene; a showy male's flows long, a betta's),
            //      a low crest on the back, and the side fins below
            float fd = (0.08f + 0.06f * tail) * (1f + 0.8f * show);
            float caudal = (0.26f + 0.08f * tail + 0.3f * show) * L;
            int rd = math.max(2, (int)math.round(8 * detail * detail)), td = math.max(4, (int)math.round(14 * detail));
            // the veil's colours: rich in the tail's hue at the root, lighter and warmer toward the edge (the light
            // through a betta's fin); the shader adds the rays and a thin pale rim per pixel
            var palV = PaletteAt(g, hue1 + 0.03f);
            float3 rootC = math.lerp(palT.main, palV.main, 0.3f) * 1.08f;   // the core rich, not bruised
            float3 edgeC = math.lerp(palV.main * 1.3f, new float3(1f, 0.62f, 0.78f), 0.28f);
            float3 rimC = math.lerp(edgeC, new float3(1, 1, 1), 0.45f);
            {
                // one sheet round the tail: a low fold along its back (s 0..0.5) and belly (0.5..1) that becomes, over the
                // last part of the tail, a tall half-moon fan (+70 deg .. -70 deg), drooping a little in a showy male
                float xa = (-0.04f + 0.08f * show) * L, xp = TailTipX * 0.38f * L * tl, xtip = TailTipX * 0.62f * L * tl;
                float droop = math.radians(4f + 8f * show);
                int rays = 16 + (int)math.round(6 * show);
                fans.Add(warp => sheets.Fan(0, sAl =>
                {
                    bool up = sAl < 0.5f;
                    float u = up ? sAl / 0.5f : (1f - sAl) / 0.5f;              // 0 at the fold's front, 1 straight back
                    float x, phi, len;
                    if (u < 0.55f)
                    {   // the fold: rays leaning back, short, rising toward the fan
                        float a = u / 0.55f;
                        x = math.lerp(xa, xp, a);
                        phi = math.radians(math.lerp(65f, 72f, a));
                        len = fd * L * (0.45f + 0.55f * math.sin(0.5f * math.PI * a));
                    }
                    else
                    {   // the fan: from the peduncle, sweeping from +72 down to straight back
                        float a = (u - 0.55f) / 0.45f;
                        x = math.lerp(xp, xtip, math.smoothstep(0f, 1f, a));
                        phi = math.radians(72f * (1f - a));
                        len = math.lerp(fd * L, caudal, math.smoothstep(0f, 0.45f, a)) * (1f + 0.12f * math.sin(math.PI * a));
                    }
                    float y = 0.01f * L * math.saturate((xa - x) / (xa - xtip));
                    phi = (up ? phi : -phi) - droop;
                    var dir = new float3(-math.cos(phi), math.sin(phi), 0f);
                    return (new float3(x, y, 0f), dir, len);
                }, _ => new float3(0, 0, 1), rays, 0.05f, 0.035f + 0.06f * show, 2f + 2f * show,
                   rootC, edgeC, rimC, rd, td, warp, 0.03f + 0.02f * show, 0.45f));
            }
            float cr = 0.35f + 0.9f * fins;
            if (spikes < 0.3f)
            {   // a low see-through sail along the back, running on into the tail's fold
                fans.Add(warp => sheets.Fan(0, sAl =>
                {
                    float x = math.lerp(0.1f, -0.1f, sAl) * L;
                    var dir = math.normalize(new float3(-0.3f, 1f, 0f));
                    float y = math.lerp(0.11f, 0.06f, sAl) * L * bulk;
                    return (new float3(x, y, 0f), dir, (0.07f + 0.06f * cr) * L * (0.35f + 0.65f * math.sin(math.PI * (0.15f + 0.85f * sAl))));
                }, _ => new float3(0, 0, 1), 7, 0.05f, 0.03f, 1.5f, rootC, edgeC, rimC, rd, math.max(4, td / 2), warp, 0.035f, 0.4f));
            }
            // the gradient washes over the back half of the body too, so it reads past the head
            w.Paint(new float3(-0.12f * L, 0.02f * L, 0), new float3(0.22f * L, 0.2f * L, 0.22f * L), SkinAt(0.7f), 0.75f);
            // countershading: a pale belly, and a dark back marked by hue2
            w.Paint(new float3(0.1f * L, -0.13f * L, 0), new float3(0.5f * L, 0.12f * L, 0.3f * L), belly, 0.7f);
            if (mark > 0.35f) w.Paint(new float3(0.12f * L, 0.15f * L, 0), new float3(0.22f * L, 0.06f * L, 0.12f * L), pal.dark, 0.5f);
            // glowing spots down each flank (more with hue2): they light up at night
            int spots = 2 + (int)math.round(mark * 4f);
            for (int i = 0; i < spots; i++)
                for (int sd = -1; sd <= 1; sd += 2)
                {
                    float x = math.lerp(0.18f, -0.22f, i / (float)math.max(1, spots - 1)) * L;
                    float zr = x > -0.05f * L ? 0.17f * L * bulk : 0.07f * L;
                    w.Ell(new float3(x, 0.02f * L, sd * zr * 0.97f), new float3(0.014f * L, 0.014f * L, 0.01f * L), pal.glow, 0, 0.5f,
                          CreatureShape.PatNone, emit: 1.2f);
                }

            // ---- eyes on short stalks, wide set and looking out and forward; a third on the brow with good eyes
            float er = (0.03f + 0.035f * eyes) * L, stalk = (0.04f + 0.07f * eyes) * L;
            float style = diet > 0.5f ? 1f : 2f;
            for (int sd = -1; sd <= 1; sd += 2)
            {
                var b = new float3(sh.eyeX * L, sh.eyeUp * L * bulk, sd * 0.09f * L * bulk);
                var tip = b + math.normalize(new float3(0.25f, 0.9f, sd * 0.7f)) * stalk;
                w.Cone(b, tip, 0.025f * L, 0.016f * L, skin, 0.015f * L);
                w.Ell(tip, new float3(er, er, er), pal.accent, er * 0.3f, 0.6f, CreatureShape.PatEye, eyeDir: new float3(0.6f, 0.25f, sd * 0.8f), eyeStyle: style);
                At(anchors, AnchorKind.Eye, sd < 0 ? 0 : 1, tip);
            }
            if (eyes > 0.55f)
            {
                float e3 = er * 0.75f;
                w.Ell(new float3((sh.eyeX + 0.06f) * L, (sh.eyeUp + 0.03f) * L * bulk, 0), new float3(e3, e3, e3), pal.accent, e3 * 0.3f, 0.6f, CreatureShape.PatEye,
                      eyeDir: new float3(0.7f, 0.7f, 0), eyeStyle: style);
            }

            // ---- feelers: two soft tendrils curling down from the snout
            for (int sd = -1; sd <= 1; sd += 2)
            {
                var a = new float3(0.42f * L, -0.03f * L, sd * 0.06f * L);
                var m = a + new float3(0.07f * L, -0.04f * L, sd * 0.03f * L);
                var e = m + new float3(0.04f * L, -0.07f * L, sd * 0.02f * L);
                w.Cone(a, m, 0.014f * L, 0.009f * L, skin, 0.01f * L);
                w.Cone(m, e, 0.009f * L, 0.004f * L, pal.lip, 0.006f * L);
            }

            // ---- the mouth: a round rasping disc under the snout, or a wide toothed jaw for meat eaters
            At(anchors, AnchorKind.Mouth, 0, new float3(0.42f * L, -0.09f * L, 0));
            if (diet < 0.5f)
            {
                w.Ell(new float3(0.4f * L, -0.1f * L, 0), new float3(0.06f * L, 0.03f * L, 0.065f * L), pal.lip, 0.02f * L, 0.45f);
                w.Paint(new float3(0.41f * L, -0.125f * L, 0), new float3(0.035f * L, 0.02f * L, 0.04f * L), pal.dark, 0.3f);
            }
            else
            {
                float jw = 0.8f + 0.6f * (diet - 0.5f) * 2f;
                w.Cone(new float3(0.25f * L, -0.08f * L, 0), new float3(0.45f * L, -0.07f * L, 0), 0.07f * L * jw, 0.03f * L, pal.lip, 0.02f * L);
                for (int ti = 0; ti < 4; ti++)
                    for (int sd = -1; sd <= 1; sd += 2)
                    {
                        float x = (0.33f + 0.035f * ti) * L, z = sd * (0.05f - 0.008f * ti) * L * jw;
                        w.Cone(new float3(x, -0.04f * L, z), new float3(x + 0.006f * L, -0.075f * L, z), 0.01f * L, 0.002f * L, pal.teeth, 0, 0.7f, CreatureShape.PatNone);
                    }
            }

            // ---- spikes: hard spines raked back along the crest; on the flanks too when the gene is high
            float spX = math.lerp(sh.spikeX0, sh.spikeX1, 0.5f) * L;
            At(anchors, AnchorKind.Spikes, 0, new float3(spX, (spX > 0 ? 0.2f : 0.16f) * L * bulk + (spikes >= 0.08f ? (0.035f + 0.14f * spikes) * L : 0f), 0), spikes < 0.08f);
            if (spikes >= 0.08f)
            {
                int n = 2 + (int)math.round(spikes * 5f);
                float len = (0.07f + 0.28f * spikes) * L, br = (0.016f + 0.02f * spikes) * L;
                for (int i = 0; i < n; i++)
                {
                    float u = n == 1 ? 0.5f : i / (float)(n - 1);
                    float x = math.lerp(sh.spikeX0, sh.spikeX1, u) * L;
                    float top = (x > 0 ? 0.17f : 0.13f) * L * bulk;
                    var a = new float3(x, top - 0.02f * L, 0);
                    w.Cone(a, a + math.normalize(new float3(-0.5f, 1f, 0)) * len * (1f - 0.3f * u), br, br * 0.12f, pal.horn, 0.006f * L, 0.7f, CreatureShape.PatNone);
                }
                if (spikes > 0.45f)
                    for (int sd = -1; sd <= 1; sd += 2)
                    {
                        var a = new float3(0.12f * L, 0, sd * 0.18f * L * bulk);
                        w.Cone(a, a + math.normalize(new float3(-0.6f, 0.2f, sd)) * len * 0.75f, br * 0.9f, br * 0.1f, pal.horn, 0.006f * L, 0.7f, CreatureShape.PatNone);
                    }
            }

            // ---- armor: overlapping bony plates down the back (a shell, like a boxfish's), onto the flanks and the tail's
            //      root as the gene grows. Glossy and darker than the skin; each plate a separate low dome
            float armor = g[PondGenome.Armor];
            At(anchors, AnchorKind.Armor, 0, new float3(0.12f * L, 0.06f * L, 0.19f * L * bulk), armor < 0.08f);
            if (armor >= 0.08f)
            {
                float3 plate = math.lerp(skin * 0.7f, pal.horn, 0.45f);     // the skin's own colour, hardened and glossy
                int n = 2 + (int)math.round(armor * 3f);
                float pw = (0.07f + 0.05f * armor) * L;
                for (int i = 0; i < n; i++)
                {
                    float u = n == 1 ? 0.5f : i / (float)(n - 1);
                    float x = math.lerp(0.3f, -0.1f, u) * L;
                    float top = (x > 0.02f * L ? 0.165f : 0.125f) * L * bulk;
                    w.Ell(new float3(x, top, 0), new float3(pw * 0.85f, 0.03f * L, pw * 1.1f), plate, 0.006f * L, 0.65f, CreatureShape.PatNone,
                          Axes(new float3(1, -0.25f, 0), new float3(0, 1, 0)));
                }
                if (armor > 0.35f)       // flank scutes: a row of small overlapping plates each side, high on the flank
                {
                    int m = 2 + n;
                    for (int i = 0; i < m; i++)
                        for (int sd = -1; sd <= 1; sd += 2)
                        {
                            float x = math.lerp(0.3f, -0.06f, i / (float)(m - 1)) * L;
                            float zr = (x > 0.02f * L ? 0.175f : 0.135f) * L * bulk;
                            w.Ell(new float3(x, 0.06f * L, sd * zr), new float3(0.045f * L, 0.04f * L, 0.016f * L), plate, 0.004f * L, 0.65f,
                                  CreatureShape.PatNone, Axes(new float3(1, 0, 0), new float3(0, 1, 0.5f * sd)));
                        }
                }
                if (armor > 0.7f)        // rings round the tail's root
                    for (int i = 0; i < 3; i++)
                    {
                        float x = (-0.14f - 0.07f * i) * L * tl, rr = (0.075f - 0.012f * i + 0.025f * tail) * L;
                        w.Ell(new float3(x, 0.005f * L, 0), new float3(0.03f * L, rr, rr), plate, 0.005f * L, 0.65f, CreatureShape.PatNone);
                    }
            }

            // ---- the escape (the player's alone): stubby lobed legs under the front (a back pair too when strong), a
            //      throat sac for the lungs, and a leathery hide (below: darker, rougher, more mottled)
            for (int sd = -1; sd <= 1; sd += 2)
            {
                var foot = new float3(0.24f * L, (-0.19f - 0.07f * escLegs) * L, sd * 0.21f * L * bulk);
                At(anchors, AnchorKind.Legs, sd < 0 ? 0 : 1, escLegs >= 0.05f ? foot : new float3(0.2f * L, -0.15f * L, sd * 0.15f * L * bulk), escLegs < 0.05f);
                if (escLegs < 0.05f) continue;
                float lr = (0.022f + 0.022f * escLegs) * L;
                for (int pair = 0; pair < (escLegs > 0.5f ? 2 : 1); pair++)
                {
                    float x0 = pair == 0 ? 0.16f : -0.05f, len = pair == 0 ? 1f : 0.8f;
                    var hip = new float3(x0 * L, -0.08f * L, sd * 0.13f * L * bulk);
                    var knee = new float3((x0 + 0.04f) * L, (-0.15f - 0.04f * escLegs) * L * len, sd * 0.19f * L * bulk);
                    var ft = new float3((x0 + 0.08f) * L, (-0.19f - 0.07f * escLegs) * L * len, sd * 0.21f * L * bulk);
                    w.Cone(hip, knee, lr * 1.25f, lr, skin, 0.02f * L);
                    w.Cone(knee, ft, lr, lr * 0.8f, skin, 0.015f * L);
                    w.Ell(ft + new float3(0.02f * L, -0.01f * L, 0), new float3(lr * 1.6f, lr * 0.5f, lr * 1.3f), skin, 0.01f * L);   // a flat, lobed foot
                }
            }
            At(anchors, AnchorKind.Lungs, 0, new float3(0.3f * L, -0.14f * L * bulk - 0.03f * escLungs * L, 0), escLungs < 0.05f);
            if (escLungs >= 0.05f)
                w.Ell(new float3(0.3f * L, -0.11f * L * bulk, 0), new float3((0.06f + 0.05f * escLungs) * L, (0.04f + 0.05f * escLungs) * L, (0.06f + 0.05f * escLungs) * L),
                      math.lerp(belly, new float3(0.9f, 0.6f, 0.6f), 0.35f), 0.03f * L, 0.45f);
            At(anchors, AnchorKind.Skin, 0, new float3(-0.12f * L, 0.08f * L, 0.08f * L), escSkin < 0.05f);

            // ---- side fins: frilled flaps lying flat behind the head; they row and ripple
            float pf = 0.6f + 0.8f * fins;
            for (int sd = -1; sd <= 1; sd += 2)
            {
                var fs = new float3(sh.finX * L, sh.finY * L, sd * 0.16f * L * bulk);
                w.Begin("pfin", fs, sd, 0.15f * L * pf);
                var dir = math.normalize(new float3(-0.9f, 0.05f, sd * 0.75f));
                At(anchors, AnchorKind.Fin, sd < 0 ? 0 : 1, fs + dir * (0.08f * L * pf));
                int grp = w.cur;
                w.Ell(fs + dir * (0.015f * L), new float3(0.035f * L, 0.022f * L, 0.03f * L), SkinAt(0.1f), 0.01f * L, 0.35f, CreatureShape.PatSkin,
                      Axes(dir, new float3(-dir.z, 0, dir.x)));
                var side = math.normalize(new float3(-dir.z, 0, dir.x));
                var fnrm = math.normalize(math.cross(dir, side));
                float flen = 0.12f * L * pf;
                fans.Add(warp => sheets.Fan(grp, sAl =>
                {
                    float ang = math.radians(math.lerp(-55f, 50f, sAl));
                    var d = math.normalize(dir * math.cos(ang) + side * math.sin(ang));
                    return (fs + dir * (0.01f * L), d, flen * (0.55f + 0.45f * math.sin(math.PI * (0.15f + 0.7f * sAl))));
                }, _ => fnrm, 5, 0.02f, 0.03f, 1f, rootC, edgeC, rimC, rd * 2, math.max(4, td * 2 / 3), warp, 0.015f, 0.7f));
            }

            // ---- the spine's nodes, then the design's bends and girth over everything (anchors too)
            float xs = SnoutX * L, xt = (TailTipX - 0.05f) * L * tl;
            if (anchors != null)
                for (int k = 0; k < PondShape.K; k++)
                    anchors.Add(new Anchor { kind = AnchorKind.Spine, index = k, pos = new float3(math.lerp(xs, xt, PondShape.NodeU(k)), 0, 0) });
            if (design != null && !design.Straight)
            {
                var bend = new Bend(design, L, xs, xt);
                bend.Rows(w.s);
                if (anchors != null)
                    for (int i = 0; i < anchors.Count; i++) { var a = anchors[i]; a.pos = bend.Point(a.pos); anchors[i] = a; }
            }

            {
                Func<float3, float3> warp = null;
                if (design != null && !design.Straight) { var bend = new Bend(design, L, xs, xt); warp = bend.Point; }
                foreach (var f in fans) f(warp);
            }
            w.s.attach = sheets;

            // ---- shading parameters, as the land builder sets them (smooth wet skin, a little mottled)
            var s = w.s;
            s.sceneScale = math.max(0.3f, L * 1.1f / 3.5f);
            s.spotAmount = 0.2f + 0.35f * mark;
            s.spotColour = pal.spot;
            s.noiseSeed = (seed % 97) * 1.37f;
            s.skin = new float4(0.4f + 1.2f * escSkin, 0, 0, 0);     // faint scales: mostly bare, wet skin (a thick hide: rough)
            s.spotAmount += 0.3f * escSkin;
            float variant = (seed * 0.6180339f + 0.137f) % 1f; if (variant < 0f) variant += 1f;
            s.skinStyle = new float4(math.clamp(1f / math.sqrt(s.sceneScale), 0.8f, 1.2f), 0.3f * spikes, 1f, variant);
            s.hipY = 0f;
            s.design = Describe(g);
            return s;
        }

        static void At(List<Anchor> list, AnchorKind kind, int index, float3 pos, bool ghost = false)
            => list?.Add(new Anchor { kind = kind, index = index, pos = pos, ghost = ghost });

        /// <summary>The design's spine applied to the straight body: every point moves with the spine's offset where it
        /// is along the body (x), and away from the midline by the girth there; parts turn with the spine's slope. Long
        /// pieces (the tail) have both ends moved, so they follow the curve; small ones (spikes, teeth, stalks) ride on
        /// their base and keep their size.</summary>
        sealed class Bend
        {
            readonly PondShape d; readonly float L, xs, xt;
            public Bend(PondShape d, float L, float xs, float xt) { this.d = d; this.L = L; this.xs = xs; this.xt = xt; }

            float U(float x) => math.clamp((xs - x) / (xs - xt), 0f, 1f);
            (float y, float z, float g) S(float x) => d.At(U(x));

            public float3 Point(float3 p)
            {
                var (y, z, k) = S(p.x);
                return new float3(p.x, y * L + p.y * k, z * L + p.z * k);
            }
            float Girth(float x) => S(x).g;
            /// <summary>The turn from the body's axis to the spine's direction at x.</summary>
            quaternion Turn(float x)
            {
                float h = 0.02f * (xs - xt);
                var a = S(x + h); var b = S(x - h);
                var t = math.normalize(new float3(2f * h, (a.y - b.y) * L, (a.z - b.z) * L));
                return Quaternion.FromToRotation(Vector3.right, t);
            }

            public void Rows(CreatureShape s)
            {
                foreach (var gp in s.groups) if (gp.hasPivot) gp.pivot = Point(gp.pivot);   // the fins' shoulders ride the spine
                foreach (var r in s.rows)
                {
                    if (r[0] == 1f)
                    {   // a cone: a to b, radii r7, r8
                        var a = new float3(r[1], r[2], r[3]); var b = new float3(r[4], r[5], r[6]);
                        float3 a2, b2;
                        if (math.abs(b.x - a.x) > 0.1f * L) { a2 = Point(a); b2 = Point(b); r[7] *= Girth(a.x); r[8] *= Girth(b.x); }
                        else { a2 = Point(a); b2 = a2 + math.mul(Turn(a.x), b - a); }
                        r[1] = a2.x; r[2] = a2.y; r[3] = a2.z; r[4] = b2.x; r[5] = b2.y; r[6] = b2.z;
                        var m = (a2 + b2) * 0.5f;
                        r[32] = m.x; r[33] = m.y; r[34] = m.z; r[35] = math.length(b2 - a2) / 2 + math.max(r[7], r[8]) + 1e-3f;
                    }
                    else
                    {   // an ellipsoid or a paint blob: centre r1..3, radii r9..11, axes r12..20
                        var c = new float3(r[1], r[2], r[3]);
                        var c2 = Point(c);
                        float k = Girth(c.x);
                        if (r[10] > 0.08f * L) { r[10] *= k; r[11] *= k; }      // body-sized: the girth swells it; small parts ride on it
                        var q = Turn(c.x);
                        for (int ax = 0; ax < 3; ax++)
                        {
                            int o = 12 + ax * 3;
                            var v = math.mul(q, new float3(r[o], r[o + 1], r[o + 2]));
                            r[o] = v.x; r[o + 1] = v.y; r[o + 2] = v.z;
                        }
                        r[1] = c2.x; r[2] = c2.y; r[3] = c2.z;
                        r[32] = c2.x; r[33] = c2.y; r[34] = c2.z; r[35] = math.cmax(new float3(r[9], r[10], r[11])) + 1e-3f;
                    }
                }
            }
        }

        public static string Describe(PondGenome g)
        {
            string Amt(float v) => v < 0.15f ? "no" : v < 0.35f ? "small" : v < 0.6f ? "" : v < 0.8f ? "big" : "huge";
            var d = g[PondGenome.Diet];
            string diet = d < 0.3f ? "grazer" : d < 0.7f ? "omnivore" : "hunter";
            return $"{diet}; {Amt(g[PondGenome.Tail])} tail, {Amt(g[PondGenome.Fins])} fins, {Amt(g[PondGenome.Eyes])} eyes, {Amt(g[PondGenome.Spikes])} spikes, {Amt(g[PondGenome.Armor])} armor".Replace("  ", " ");
        }
    }
}
