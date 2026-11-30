using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The one colour palette for the whole world: resurrect-64 (sRGB), the same indexed palette the Blender
    /// models in Resources/EvoModels are coloured with (object-gen, materials named "Role_NN" = palette index NN).
    ///
    /// Fixed colours in code use these entries by name. Colours computed from genes (leaf and fruit hue, creature
    /// colours) are snapped to the nearest entry with <see cref="Snap"/>, so evolving lineages still drift apart, but
    /// only ever onto palette colours. Within each group the entries run dark to light, so they double as shading ramps.</summary>
    public static class EvoPalette
    {
        public static readonly Color[] All =
        {
            // 0-9 greys / neutrals
            Hex(0x2e222f), Hex(0x3e3546), Hex(0x625565), Hex(0x966c6c), Hex(0xab947a), Hex(0x694f62), Hex(0x7f708a), Hex(0x9babb2), Hex(0xc7dcd0), Hex(0xffffff),
            // 10-18 reds / oranges
            Hex(0x6e2727), Hex(0xb33831), Hex(0xea4f36), Hex(0xf57d4a), Hex(0xae2334), Hex(0xe83b3b), Hex(0xfb6b1d), Hex(0xf79617), Hex(0xf9c22b),
            // 19-23 browns / tan
            Hex(0x7a3045), Hex(0x9e4539), Hex(0xcd683d), Hex(0xe6904e), Hex(0xfbb954),
            // 24-28 olive / yellow
            Hex(0x4c3e24), Hex(0x676633), Hex(0xa2a947), Hex(0xd5e04b), Hex(0xfbff86),
            // 29-33 greens
            Hex(0x165a4c), Hex(0x239063), Hex(0x1ebc73), Hex(0x91db69), Hex(0xcddf6c),
            // 34-38 muted greens
            Hex(0x313638), Hex(0x374e4a), Hex(0x547e64), Hex(0x92a984), Hex(0xb2ba90),
            // 39-43 teals
            Hex(0x0b5e65), Hex(0x0b8a8f), Hex(0x0eaf9b), Hex(0x30e1b9), Hex(0x8ff8e2),
            // 44-48 blues
            Hex(0x323353), Hex(0x484a77), Hex(0x4d65b4), Hex(0x4d9be6), Hex(0x8fd3ff),
            // 49-53 purples
            Hex(0x45293f), Hex(0x6b3e75), Hex(0x905ea9), Hex(0xa884f3), Hex(0xeaaded),
            // 54-63 pinks / magenta
            Hex(0x753c54), Hex(0xa24b6f), Hex(0xcf657f), Hex(0xed8099), Hex(0x831c5d), Hex(0xc32454), Hex(0xf04f78), Hex(0xf68181), Hex(0xfca790), Hex(0xfdcbb0),
        };

        public static Color Get(int i) => All[Mathf.Clamp(i, 0, All.Length - 1)];

        // ---- named roles (indices into All) used across the world
        public static Color Ink => All[0];               // near-black (holes, deep shadow)
        public static Color Shadow => All[1];
        public static Color White => All[9];
        public static Color Mist => All[8];              // pale grey-green (bone, fluff, puff seeds)
        public static Color Bark => All[5];              // purple-brown bark
        public static Color BarkPale => All[3];
        public static Color BarkDead => All[4];          // bleached dead wood
        public static Color Wood => All[22];             // cut wood
        public static Color Earth => All[20];
        public static Color EarthDark => All[24];
        public static Color Sand => All[4];
        public static Color Stone => All[6];
        public static Color StoneLight => All[7];
        public static Color Grass => All[30];
        public static Color GrassLight => All[31];
        public static Color GrassDry => All[26];
        public static Color Moss => All[36];
        public static Color MossLight => All[37];
        public static Color Stalk => All[36];
        public static Color Thorn => All[4];
        public static Color Wilted => All[25];          // trampled leaves
        public static Color Dead => All[3];             // dead plant matter
        public static Color Glow => All[42];            // bioluminescent teal
        public static Color GlowPale => All[43];
        public static Color Blood => All[14];
        public static Color Bone => All[63];
        public static Color SkyTeal => All[41];
        public static Color SkyDeep => All[39];
        public static Color Night => All[44];
        public static Color Dusk => All[62];            // peach
        public static Color Sun => All[63];
        public static Color Water => All[40];
        public static Color WaterDeep => All[39];
        public static Color Snow => All[8];
        public static Color Ice => All[48];

        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

        // OKLab of every entry, for perceptual matching
        static Vector3[] lab;
        static Vector3 OkLab(Color c)
        {
            float L(float x) => x <= 0.04045f ? x / 12.92f : Mathf.Pow((x + 0.055f) / 1.055f, 2.4f);
            float r = L(c.r), g = L(c.g), b = L(c.b);
            float l = Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
            float m = Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
            float s = Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
            return new Vector3(0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                               1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                               0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
        }
        static float Cbrt(float x) => Mathf.Pow(Mathf.Max(0f, x), 1f / 3f);

        /// <summary>Index of the nearest palette entry (OKLab distance).</summary>
        public static int Nearest(Color c)
        {
            if (lab == null) { var l = new Vector3[All.Length]; for (int i = 0; i < l.Length; i++) l[i] = OkLab(All[i]); lab = l; }
            var q = OkLab(c);
            int best = 0; float bd = float.MaxValue;
            for (int i = 0; i < lab.Length; i++) { float d = (lab[i] - q).sqrMagnitude; if (d < bd) { bd = d; best = i; } }
            return best;
        }

        // the ramps: each group runs dark to light
        static readonly int[] GroupStart = { 0, 10, 19, 24, 29, 34, 39, 44, 49, 54 };
        static int Group(int i) { int g = 0; for (int k = 0; k < GroupStart.Length; k++) if (i >= GroupStart[k]) g = k; return g; }

        /// <summary>Step along an entry's ramp: negative darker, positive lighter, staying within its colour group.</summary>
        public static int Step(int i, int steps)
        {
            int g = Group(i), lo = GroupStart[g], hi = g + 1 < GroupStart.Length ? GroupStart[g + 1] - 1 : All.Length - 1;
            return Mathf.Clamp(i + steps, lo, hi);
        }

        /// <summary>A palette entry with the given alpha.</summary>
        public static Color Get(int i, float alpha) { var c = Get(i); c.a = alpha; return c; }

        /// <summary>A light colour: the palette entry's hue at brightness k (k = 1: the entry itself). Lights, sky and
        /// stars keep their intensity this way while their hue comes from the palette.</summary>
        public static Color Light(int i, float k, float alpha = 1f) { var c = Get(i) * k; c.a = alpha; return c; }

        /// <summary>A gene colour on the palette: matched by hue at a mid brightness, then stepped down the ramp for
        /// darker values, so lineages stay distinct and dark foliage stays green instead of collapsing to olive.</summary>
        public static Color SnapHue(float h, float s, float v, float mid = 0.62f, float stepSize = 0.15f)
        {
            int i = Nearest(Color.HSVToRGB(Mathf.Repeat(h, 1f), Mathf.Clamp01(s), mid));
            return Get(Step(i, Mathf.RoundToInt((v - mid) / stepSize)));
        }

        /// <summary>The nearest palette colour (alpha kept).</summary>
        public static Color Snap(Color c) { var p = All[Nearest(c)]; p.a = c.a; return p; }

        /// <summary>Perceived brightness (sRGB values), used to keep a palette ramp's light and shade when re-tinting.</summary>
        public static float Luma(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    }
}
