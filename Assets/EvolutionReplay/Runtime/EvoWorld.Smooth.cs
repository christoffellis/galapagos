using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Planet: the ground drawn as smooth splines between its grid corners (Shaders/EvoGroundSmooth.hlsl).
    /// The mesh's triangles carry each corner's normal, colour and ground kind straight across, so every 3-metre facet
    /// showed in the light and in the colour; the shader takes them per pixel from a bicubic B-spline through the
    /// corners instead. One texel per corner, a slice per cube face, with a border filled from the faces beside it.
    /// Colour and kind come with each terrain build (worker thread); the normals are baked from the live grid, so they
    /// follow the pads (EvoWorld.Pads) as the ground is levelled. The geometry (and so HeightP) is unchanged.</summary>
    public sealed partial class EvoWorld
    {
        /// <summary>Off: the ground is shaded straight across its triangles, as before (for comparing).</summary>
        public static bool SmoothGround = true;

        const int SmB = 2;                         // border texels round each face (the spline reaches 2 past a corner)
        int SmT => PS + 2 * SmB;                   // texels across a slice

        public sealed class SmoothPixels { public ushort[] col, kind; public float[] wd; }

        Texture2DArray smNrmTex, smColTex, smKindTex;
        float[] smWd;                              // the build's water distance per texel (goes in the normal texture's w)
        Vector3[] smPos; ushort[] smNrmPx;
        bool smDirty;
        // what changed since the last bake: everything (smAll: a new build, or a pad near a face's edge, whose texels the
        // neighbouring face reads too), or per face the box of grid corners levelling moved (imin, imax, jmin, jmax)
        bool smAll = true;
        readonly int[] smBox = { int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1,
                                 int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1, int.MaxValue, -1 };
        /// <summary>Check: after each partial bake, bake the whole planet again and count texels that differ (should stay 0).</summary>
        public static bool checkPartialBake;
        public static int bakePartial, bakeFull, bakeMismatch;

        /// <summary>Grid corner (f, i, j) changed height: its texels need baking again.</summary>
        void SmMark(int f, int i, int j)
        {
            const int M = SmB + 4;                 // far enough in that no other face's texels read it
            if (i < M || j < M || i > PG - M || j > PG - M) { smAll = true; return; }
            int o = f * 4;
            if (i < smBox[o]) smBox[o] = i; if (i > smBox[o + 1]) smBox[o + 1] = i;
            if (j < smBox[o + 2]) smBox[o + 2] = j; if (j > smBox[o + 3]) smBox[o + 3] = j;
        }
        static readonly int SmId = Shader.PropertyToID("_EvoGroundSm"), SmNId = Shader.PropertyToID("_EvoGroundSmN"),
                            SmCId = Shader.PropertyToID("_EvoGroundSmC"), SmKId = Shader.PropertyToID("_EvoGroundSmK");

        /// <summary>Grid corner (f, i, j) as a face and corner coordinates on it: itself when on its face, else (past
        /// the face's edge) where it lands on the face beside it, so a border texel holds the ground it really lies over.</summary>
        void SmCorner(int f, int i, int j, out int f2, out float fi, out float fj)
        {
            if (i >= 0 && i <= PG && j >= 0 && j <= PG) { f2 = f; fi = i; fj = j; return; }
            f2 = EvoPlanet.FaceCoords(EvoPlanet.FaceDir(f, i, j, PG), PG, out fi, out fj);
        }

        /// <summary>The four corners round (fi, fj) on face f and the blend between them.</summary>
        void SmBil(int f, float fi, float fj, out int k00, out float u, out float v)
        {
            int i = Mathf.Clamp(Mathf.FloorToInt(fi), 0, PG - 1), j = Mathf.Clamp(Mathf.FloorToInt(fj), 0, PG - 1);
            u = Mathf.Clamp01(fi - i); v = Mathf.Clamp01(fj - j);
            k00 = (f * PS + i) * PS + j;
        }

        /// <summary>Colour, kind and water distance per texel, from a terrain build's corners (any thread).</summary>
        SmoothPixels SmoothPixelsP(MeshArrays ma)
        {
            if (ma.cornerCol == null) return null;
            int T = SmT, B = SmB;
            var sp = new SmoothPixels { col = new ushort[6 * T * T * 4], kind = new ushort[6 * T * T * 4], wd = new float[6 * T * T] };
            var CC = ma.cornerCol; var CG = ma.cornerKind; var CW = ma.cornerWd;
            System.Threading.Tasks.Parallel.For(0, 6, f =>
            {
                for (int a = 0; a < T; a++)
                    for (int b = 0; b < T; b++)
                    {
                        SmCorner(f, a - B, b - B, out int f2, out float fi, out float fj);
                        SmBil(f2, fi, fj, out int k, out float u, out float v);
                        int k10 = k + PS, k01 = k + 1, k11 = k + PS + 1;
                        float w00 = (1 - u) * (1 - v), w10 = u * (1 - v), w01 = (1 - u) * v, w11 = u * v;
                        Color c = CC[k] * w00 + CC[k10] * w10 + CC[k01] * w01 + CC[k11] * w11;
                        Vector4 g = CG[k] * w00 + CG[k10] * w10 + CG[k01] * w01 + CG[k11] * w11;
                        int q = (f * T + a) * T + b, o = q * 4;
                        sp.wd[q] = CW[k] * w00 + CW[k10] * w10 + CW[k01] * w01 + CW[k11] * w11;
                        sp.col[o] = Mathf.FloatToHalf(c.r); sp.col[o + 1] = Mathf.FloatToHalf(c.g);
                        sp.col[o + 2] = Mathf.FloatToHalf(c.b); sp.col[o + 3] = 0;
                        sp.kind[o] = Mathf.FloatToHalf(g.x); sp.kind[o + 1] = Mathf.FloatToHalf(g.y);
                        sp.kind[o + 2] = Mathf.FloatToHalf(g.z); sp.kind[o + 3] = Mathf.FloatToHalf(g.w);
                    }
            });
            return sp;
        }

        Texture2DArray SmTex(ref Texture2DArray t, string name)
        {
            int T = SmT;
            if (t == null || t.width != T)
                t = new Texture2DArray(T, T, 6, TextureFormat.RGBAHalf, false, true)
                    { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = name };
            return t;
        }

        void SmUpload(Texture2DArray t, ushort[] px)
        {
            int T = SmT;
            for (int f = 0; f < 6; f++) t.SetPixelData(px, 0, f, f * T * T * 4);
            t.Apply(false, false);
        }

        /// <summary>Put a build's colour and kind up (main thread); the normals follow in BakeGroundNormals.</summary>
        void UploadGroundSmooth(SmoothPixels sp)
        {
            if (sp == null || !SmoothGround) { smWd = null; Shader.SetGlobalVector(SmId, Vector4.zero); return; }
            SmUpload(SmTex(ref smColTex, "Evo Ground Colour (spline)"), sp.col);
            SmUpload(SmTex(ref smKindTex, "Evo Ground Kind (spline)"), sp.kind);
            Shader.SetGlobalTexture(SmCId, smColTex);
            Shader.SetGlobalTexture(SmKId, smKindTex);
            smWd = sp.wd;
            smDirty = true; smAll = true;
        }

        /// <summary>The smooth normals from the live grid (pads levelled in), as the mesh's own (TerrainArraysP: the
        /// corners either side), but across the faces' edges too. Main thread; a few ms.</summary>
        void BakeGroundNormals()
        {
            smDirty = false;
            if (smWd == null || grid == null || !Planet) return;
            int T = SmT, B = SmB, P = T + 2;       // positions one texel further out, for the differences
            bool full = smAll;
            if (smPos == null || smPos.Length != 6 * P * P) { smPos = new Vector3[6 * P * P]; full = true; }
            if (smNrmPx == null || smNrmPx.Length != 6 * T * T * 4) { smNrmPx = new ushort[6 * T * T * 4]; full = true; }
            var g = grid; var pos = smPos; var px = smNrmPx; var wd = smWd; float R0 = BaseR; var box = smBox;
            System.Threading.Tasks.Parallel.For(0, 6, f =>
            {
                // only the texels round what moved (a texel reads the positions either side; a position, the corners
                // round it), with a texel to spare; the rest still hold the last bake
                int ta0 = 0, ta1 = T - 1, tb0 = 0, tb1 = T - 1;
                if (!full)
                {
                    if (box[f * 4 + 1] < 0) return;
                    ta0 = Mathf.Max(0, box[f * 4] + B - 3); ta1 = Mathf.Min(T - 1, box[f * 4 + 1] + B + 3);
                    tb0 = Mathf.Max(0, box[f * 4 + 2] + B - 3); tb1 = Mathf.Min(T - 1, box[f * 4 + 3] + B + 3);
                }
                for (int a = ta0; a <= Mathf.Min(P - 1, ta1 + 2); a++)
                    for (int b = tb0; b <= Mathf.Min(P - 1, tb1 + 2); b++)
                    {
                        int i = a - B - 1, j = b - B - 1;
                        SmCorner(f, i, j, out int f2, out float fi, out float fj);
                        SmBil(f2, fi, fj, out int k, out float u, out float v);
                        float h = Mathf.Lerp(Mathf.Lerp(g[k], g[k + PS], u), Mathf.Lerp(g[k + 1], g[k + PS + 1], u), v);
                        pos[(f * P + a) * P + b] = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, i, j, PG)) * (R0 + h);
                    }
                for (int a = ta0; a <= ta1; a++)
                    for (int b = tb0; b <= tb1; b++)
                    {
                        int c = (f * P + a + 1) * P + b + 1;
                        var nn = Vector3.Cross(pos[c + P] - pos[c - P], pos[c + 1] - pos[c - 1]).normalized;
                        if (Vector3.Dot(nn, pos[c]) < 0) nn = -nn;
                        int q = (f * T + a) * T + b, o = q * 4;
                        px[o] = Mathf.FloatToHalf(nn.x); px[o + 1] = Mathf.FloatToHalf(nn.y); px[o + 2] = Mathf.FloatToHalf(nn.z);
                        px[o + 3] = Mathf.FloatToHalf(wd[q]);
                    }
            });
            smAll = false;
            for (int q = 0; q < 6; q++) { box[q * 4] = int.MaxValue; box[q * 4 + 1] = -1; box[q * 4 + 2] = int.MaxValue; box[q * 4 + 3] = -1; }
            if (full) bakeFull++; else bakePartial++;
            if (checkPartialBake && !full)
            {
                var partial = (ushort[])px.Clone();
                smAll = true; BakeGroundNormals(); bakeFull--;
                for (int q = 0; q < partial.Length; q++) if (partial[q] != smNrmPx[q]) bakeMismatch++;
                return;
            }
            SmUpload(SmTex(ref smNrmTex, "Evo Ground Normal (spline)"), px);
            Shader.SetGlobalTexture(SmNId, smNrmTex);
            Shader.SetGlobalVector(SmId, new Vector4(1f, PG, T, B));
        }
    }
}
