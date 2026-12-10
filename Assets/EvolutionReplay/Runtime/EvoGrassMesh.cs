using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Grass in the soft stylized-CG lawn look (Inspo/STYLE.md), for the Evolution/Grass shader.
    ///
    /// The lawn is laid in sheets: one mesh holds a dozen or more tufts spread over a disk about a ground cell across,
    /// each tuft a spray of thin one-triangle blades. A sheet is drawn as one instance, so the carpet costs few draws for
    /// its blades. The shader thins it to the patches by itself: every vertex knows its tuft's centre (uv1), works out
    /// the patch mask there (EvoGrass.hlsl) and shrinks the tufts that fall outside a patch to nothing. That way the patch
    /// edges are soft at the tuft scale, not cell by cell.
    ///
    /// Normals point straight up (the ground's): the lawn is lit as the ground is, evenly, and the shader's root-to-tip
    /// ramp does the depth.
    ///
    /// Streams: colour rgb = the blade's colour (sRGB, varied blade to blade), alpha 0; uv0 = (side -1..1 across the
    /// blade, height 0..1 along it, the blade's random, its length); uv1 = its tuft's centre in object space (y 0), w = the
    /// tuft's random; tangent xyz = half the blade's width across it (object space; 0 at the tip): the shader widens
    /// blades that would go thinner than a pixel far off.</summary>
    public static class EvoGrassMesh
    {
        public struct Style
        {
            public int bladesMin, bladesMax, segments;
            public float heightMin, heightMax;        // metres (before the instance's size)
            public float widthMin, widthMax;          // at the base
            public float spread;                      // radius the blade roots scatter over
            public float leanMin, leanMax;            // degrees from upright at the root
            public float curl;                        // extra degrees bent over by the tip
            public float normalRound;                 // 0 the blade's own normal .. 1 the clump's
            public float upNormal;                    // then toward straight up (the ground's normal): 1 = lit as the ground is
            public float fanOut;                      // 1 blades lean out from the middle .. 0 each its own way (a carpet)
        }

        /// <summary>A sheet: this many tufts of a style over a disk of this radius.</summary>
        public struct SheetStyle
        {
            public Style tuft;
            public int tufts;
            public float radius;
            public int farTufts, farBlades;           // the far mesh: the first of the same tufts, in fewer, broader blades
        }

        /// <summary>Lush lawn: the tallest, thickest tufts.</summary>
        public static Style Lush => new Style { bladesMin = 28, bladesMax = 32, segments = 1, heightMin = 0.15f, heightMax = 0.36f,
                                                widthMin = 0.018f, widthMax = 0.028f, spread = 0.2f, leanMin = 0f, leanMax = 26f, curl = 8f,
                                                normalRound = 0.5f, upNormal = 1f, fanOut = 0.35f };
        /// <summary>Meadow lawn: a little shorter.</summary>
        public static Style Meadow => new Style { bladesMin = 26, bladesMax = 30, segments = 1, heightMin = 0.12f, heightMax = 0.29f,
                                                  widthMin = 0.017f, widthMax = 0.026f, spread = 0.19f, leanMin = 0f, leanMax = 28f, curl = 8f,
                                                  normalRound = 0.5f, upNormal = 1f, fanOut = 0.35f };
        /// <summary>Dry: short, sparse, fine.</summary>
        public static Style Dry => new Style { bladesMin = 14, bladesMax = 18, segments = 1, heightMin = 0.09f, heightMax = 0.19f,
                                               widthMin = 0.016f, widthMax = 0.024f, spread = 0.24f, leanMin = 4f, leanMax = 28f, curl = 6f,
                                               normalRound = 0.5f, upNormal = 1f, fanOut = 0.5f };
        /// <summary>Far away: the same tuft in fewer, broader blades.</summary>
        public static Style Far(Style s) { s.bladesMin = s.bladesMax = Mathf.Max(6, s.bladesMin / 3); s.segments = 1; s.widthMin *= 1.8f; s.widthMax *= 1.8f; return s; }

        // Sheets: tufts a little smaller and tighter than a lone clump, set close (a ground cell is about 0.89 m; a sheet's
        // tufts reach a little past it, so neighbours knit together with no seam)
        public static SheetStyle LushSheet { get { var t = Lush; t.bladesMin = 20; t.bladesMax = 24; t.spread = 0.13f; return new SheetStyle { tuft = t, tufts = 16, radius = 0.55f, farTufts = 9, farBlades = 5 }; } }
        public static SheetStyle MeadowSheet { get { var t = Meadow; t.bladesMin = 18; t.bladesMax = 22; t.spread = 0.13f; return new SheetStyle { tuft = t, tufts = 14, radius = 0.55f, farTufts = 8, farBlades = 5 }; } }
        public static SheetStyle DrySheet { get { var t = Dry; t.bladesMin = 11; t.bladesMax = 13; t.spread = 0.15f; return new SheetStyle { tuft = t, tufts = 9, radius = 0.55f, farTufts = 6, farBlades = 4 }; } }

        sealed class Lists
        {
            public readonly List<Vector3> pos = new List<Vector3>(), nrm = new List<Vector3>();
            public readonly List<Color> col = new List<Color>();
            public readonly List<Vector4> uv = new List<Vector4>(), uv1 = new List<Vector4>(), tan = new List<Vector4>();
            public readonly List<int> tri = new List<int>();
            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                if (pos.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(pos); m.SetNormals(nrm); m.SetColors(col); m.SetUVs(0, uv); m.SetUVs(1, uv1); m.SetTangents(tan); m.SetTriangles(tri, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>One lone clump (tall grass, tussocks): its uv1 is its own middle, so the shader doesn't thin it.</summary>
        public static Mesh Clump(Style st, Color colour, int seed, string name)
        {
            var rng = new System.Random(seed);
            var l = new Lists();
            Tuft(l, st, colour, rng, Vector3.zero, 1f, (float)rng.NextDouble(), seed * 0.37f);
            return l.ToMesh(name);
        }

        /// <summary>A sheet of tufts. far: the far mesh (the first farTufts of the same tufts, farBlades each, broader).
        /// The tufts are laid by best-candidate sampling, so any first few of them are already spread over the disk.</summary>
        public static Mesh Sheet(SheetStyle sh, Color colour, int seed, string name, bool far = false)
        {
            // where the tufts stand and how big each is: from their own generator, so the near and far meshes agree
            var lay = new System.Random(seed);
            float LR() => (float)lay.NextDouble();
            var at = new List<Vector3>(); var scale = new List<float>(); var rnd = new List<float>();
            for (int t = 0; t < sh.tufts; t++)
            {
                Vector3 best = Vector3.zero; float bestD = -1f;
                for (int c = 0; c < 12; c++)
                {
                    float a = LR() * Mathf.PI * 2f, r = sh.radius * Mathf.Sqrt(LR());
                    var p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                    float d = float.MaxValue;
                    foreach (var q in at) d = Mathf.Min(d, (q - p).sqrMagnitude);
                    if (at.Count == 0) d = sh.radius * sh.radius - p.sqrMagnitude;   // the first: toward the middle
                    if (d > bestD) { bestD = d; best = p; }
                }
                at.Add(best); scale.Add(0.75f + 0.45f * LR()); rnd.Add(LR());
            }
            var st = sh.tuft;
            int n = sh.tufts;
            if (far) { st = Far(st); st.bladesMin = st.bladesMax = Mathf.Max(3, sh.farBlades); n = Mathf.Min(n, sh.farTufts); st.spread *= 1.2f; }
            var rng = new System.Random(seed * 7 + 13);
            var l = new Lists();
            for (int t = 0; t < n; t++) Tuft(l, st, colour, rng, at[t], scale[t] * (far ? 1.05f : 1f), rnd[t], t * 2.399f);
            return l.ToMesh(name);
        }

        /// <summary>One tuft: blades rising from round centre, leaning out (fanOut) or each its own way.</summary>
        static void Tuft(Lists l, Style st, Color colour, System.Random rng, Vector3 centre, float size, float tuftRand, float azOffset)
        {
            float R() => (float)rng.NextDouble();
            int blades = st.bladesMin + (int)(R() * (st.bladesMax - st.bladesMin + 1));
            int segs = Mathf.Max(1, st.segments);
            float clumpH = st.heightMax * size;
            var tuftUv = new Vector4(centre.x, 0f, centre.z, tuftRand);
            for (int b = 0; b < blades; b++)
            {
                // where it rises and which way it leans (out from the tuft's middle, evenly round with a little scatter)
                float az = (b + 0.35f * R()) / blades * Mathf.PI * 2f + azOffset;
                var outward = new Vector3(Mathf.Cos(az), 0f, Mathf.Sin(az));
                float rr = st.spread * size * Mathf.Pow(R(), 0.75f);
                var root = outward * rr;
                // the middle blades stand taller and straighter, the outer ones are shorter and lean further
                float outer = rr / Mathf.Max(1e-4f, st.spread * size);
                float H = size * Mathf.Lerp(st.heightMin, st.heightMax, Mathf.Clamp01(R() * 0.7f + (1f - outer) * 0.45f));
                float lean0 = Mathf.Lerp(st.leanMin, st.leanMax, Mathf.Clamp01(outer * 0.7f + R() * 0.4f)) * Mathf.Deg2Rad;
                float curl = st.curl * (0.6f + 0.8f * R()) * Mathf.Deg2Rad;
                float width = Mathf.Lerp(st.widthMin, st.widthMax, R());
                float twist = (R() - 0.5f) * 1.2f;                                       // radians over the blade's length
                float bladeRand = R();
                var c = colour * (0.9f + 0.16f * R()); c.a = 0f;
                float az2 = R() * Mathf.PI * 2f;
                var leanDir = Vector3.Slerp(new Vector3(Mathf.Cos(az2), 0f, Mathf.Sin(az2)), outward, st.fanOut);
                leanDir.y = 0f; leanDir = leanDir.sqrMagnitude > 1e-6f ? leanDir.normalized : outward;
                // walk up the blade: each step leans further over (it curls)
                float L = H / Mathf.Cos(lean0 * 0.6f + curl * 0.3f);
                var p = root;
                int baseV = l.pos.Count;
                for (int k = 0; k <= segs; k++)
                {
                    float t = k / (float)segs;
                    float theta = lean0 + curl * t * t;
                    var tangent = (leanDir * Mathf.Sin(theta) + Vector3.up * Mathf.Cos(theta)).normalized;
                    var side0 = Vector3.Cross(Vector3.up, leanDir).normalized;
                    var side = Quaternion.AngleAxis(twist * t * Mathf.Rad2Deg, tangent) * side0;
                    var faceN = Vector3.Cross(side, tangent).normalized;
                    if (Vector3.Dot(faceN, outward) < 0f) faceN = -faceN;
                    // the tuft's rounded volume: out from a point below its middle
                    var volN = (p - new Vector3(0f, -clumpH * 0.35f, 0f)).normalized;
                    var nn = Vector3.Lerp(Vector3.Lerp(faceN, volN, st.normalRound).normalized, Vector3.up, st.upNormal).normalized;
                    float w = width * (1f - Mathf.Pow(t, 1.6f) * 0.92f) * (k == 0 ? 0.85f : 1f);
                    if (k < segs)
                    {
                        l.pos.Add(centre + p - side * w * 0.5f); l.pos.Add(centre + p + side * w * 0.5f);
                        l.nrm.Add(nn); l.nrm.Add(nn); l.col.Add(c); l.col.Add(c);
                        l.uv.Add(new Vector4(-1f, t, bladeRand, L)); l.uv.Add(new Vector4(1f, t, bladeRand, L));
                        l.uv1.Add(tuftUv); l.uv1.Add(tuftUv);
                        var half = side * w * 0.5f;
                        l.tan.Add(new Vector4(half.x, half.y, half.z, 0f)); l.tan.Add(new Vector4(half.x, half.y, half.z, 0f));
                    }
                    else
                    {
                        l.pos.Add(centre + p); l.nrm.Add(nn); l.col.Add(c); l.uv.Add(new Vector4(0f, 1f, bladeRand, L)); l.uv1.Add(tuftUv); l.tan.Add(Vector4.zero);
                    }
                    p += tangent * (L / segs);
                }
                for (int k = 0; k < segs - 1; k++)
                {
                    int a = baseV + k * 2;
                    l.tri.Add(a); l.tri.Add(a + 2); l.tri.Add(a + 1);
                    l.tri.Add(a + 1); l.tri.Add(a + 2); l.tri.Add(a + 3);
                }
                int last = baseV + (segs - 1) * 2;
                l.tri.Add(last); l.tri.Add(last + 2); l.tri.Add(last + 1);
            }
        }
    }
}
