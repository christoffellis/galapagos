using System.Collections.Generic;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    // Keeps player builds from compiling Evolution/VertexLit's ForwardLit pass in every keyword combination.
    // Its ten multi_compile_local switches (_EVO_SKIN, _EVO_SNOW, ...) make 1024 combinations, times URP's shadow/SSAO/
    // fog variants, times each graphics API: ~24k variants for Windows, about 7 hours on a 4-core CI runner. The game
    // only ever turns on a few combinations (the materials are made in code), so every other one is stripped from the
    // build. The editor is not affected (it compiles variants on demand).
    //
    // WHEN YOU SWITCH ON A NEW COMBINATION in code (a new material, or EnableKeyword/DisableKeyword on a copy), add it to
    // Used below. A combination missing here still draws in a build, but with the nearest kept variant (e.g. without
    // its sway or recolour), so a material that looks right in the editor and wrong in a build points here.
    class EvoShaderStripping : IPreprocessShaders
    {
        const string ShaderName = "Evolution/VertexLit", PassName = "ForwardLit", Snow = "_EVO_SNOW";

        static readonly string[] Keywords =
        {
            "_EVO_SKIN", "_EVO_SNOW", "_EVO_GROUND", "_EVO_SWAY", "_EVO_BREATHE",
            "_EVO_NIGHTGLOW", "_EVO_TEXTURED", "_EVO_RECOLOR", "_EVO_FLEX", "_EVO_FOLIAGE",
        };

        // The combinations the game uses. Each is also kept with _EVO_SNOW on (snow settles on planet materials).
        static readonly string[][] Used =
        {
            new string[0],                                                              // air motes, evolved trees
            new[] { "_EVO_SKIN", "_EVO_RECOLOR", "_EVO_FLEX" },                         // EvoMaterials.Creature (land, pond, pond veils)
            new[] { "_EVO_GROUND" },                                                    // EvoMaterials.Ground + _EVO_GROUND (planet, pond)
            new[] { "_EVO_BREATHE", "_EVO_NIGHTGLOW", "_EVO_FOLIAGE" },                 // EvoMaterials.Plants: plants, nests, fire
            new[] { "_EVO_BREATHE", "_EVO_NIGHTGLOW", "_EVO_FOLIAGE", "_EVO_SWAY" },    // EvoGroundCover sway copy
            new[] { "_EVO_NIGHTGLOW", "_EVO_FOLIAGE" },                                 // PondScenery stems
            new[] { "_EVO_NIGHTGLOW", "_EVO_FOLIAGE", "_EVO_RECOLOR" },                 // PondScenery leaves and parts
        };

        public int callbackOrder => 0;

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            if (shader.name != ShaderName || snippet.passName != PassName) return;

            var kw = new LocalKeyword[Keywords.Length];
            for (int i = 0; i < Keywords.Length; i++) kw[i] = new LocalKeyword(shader, Keywords[i]);

            var allowed = new HashSet<int>();
            int snowBit = 1 << System.Array.IndexOf(Keywords, Snow);
            foreach (var combo in Used)
            {
                int mask = 0;
                foreach (var k in combo)
                {
                    int i = System.Array.IndexOf(Keywords, k);
                    if (i < 0) { Debug.LogError($"[EvoShaderStripping] unknown keyword {k} in Used"); continue; }
                    mask |= 1 << i;
                }
                allowed.Add(mask); allowed.Add(mask | snowBit);
            }

            int before = data.Count;
            for (int v = data.Count - 1; v >= 0; v--)
            {
                int mask = 0;
                for (int i = 0; i < kw.Length; i++)
                    if (data[v].shaderKeywordSet.IsEnabled(kw[i])) mask |= 1 << i;
                if (!allowed.Contains(mask)) data.RemoveAt(v);
            }
            Debug.Log($"[EvoShaderStripping] {ShaderName} {PassName} {snippet.shaderType}: kept {data.Count} of {before} variants");
        }
    }
}
