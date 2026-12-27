using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The look's materials, set up in one place so every scene that draws creatures, plants, ground and water
    /// (the planet replay, the tide pool) gets exactly the same style (Inspo/STYLE.md).</summary>
    public static class EvoMaterials
    {
        /// <summary>Creatures: the CG skin (STYLE.md 11): rich saturated colour, mottled in two or three tones, scale/fur/
        /// feather relief with fine pores, dark warm creases, a warm subsurface glow, wet glossy eyes, hard shiny horn.
        /// Each animal recoloured per instance; the trunk bends and the jaw drops (flex).</summary>
        public static Material Creature(Shader vertexLit)
        {
            var m = new Material(vertexLit) { enableInstancing = true, name = "Evo Creatures" };
            m.SetFloat("_Smoothness", 0.3f); m.SetFloat("_Wrap", 0.4f); m.SetFloat("_Rim", 0.35f);
            m.SetFloat("_ChromaCap", 0.7f); m.SetFloat("_SkinDetail", 1f); m.SetFloat("_SkinScale", 0.9f);
            m.EnableKeyword("_EVO_SKIN");                       // scales, fur, feathers drawn per pixel
            m.EnableKeyword("_EVO_RECOLOR");                    // each animal in its own colour (EvoCreatures.Recolour)
            m.EnableKeyword("_EVO_FLEX");                       // the trunk bends, the jaw drops (EvoCreatures.Flex)
            return m;
        }

        public static Material Ground(Shader vertexLit)
        {
            var m = new Material(vertexLit) { name = "Evo Ground" };
            EvoGroundTex.Load();                                // its close-up materials (EvoGroundMat.hlsl)
            m.SetFloat("_Smoothness", 0.05f); m.SetFloat("_Rim", 0.06f); m.SetFloat("_Wrap", 0.22f);
            return m;
        }

        public static Material Plants(Shader vertexLit)
        {
            var m = new Material(vertexLit) { name = "Evo Plants", enableInstancing = true };
            m.SetFloat("_Smoothness", 0.2f); m.SetFloat("_Rim", 0.06f); m.EnableKeyword("_EVO_BREATHE"); m.EnableKeyword("_EVO_NIGHTGLOW"); m.SetFloat("_Wrap", 0.4f);       // foliage as soft as the bodies
            m.EnableKeyword("_EVO_FOLIAGE");                    // painterly crowns (MeshBuilder.AddLeafCards); bark, rock, moss detail (SurfaceData)
            m.SetColor("_MossCol", Color.Lerp(EvoPalette.Get(26), EvoPalette.Get(32), 0.4f) * 0.85f);   // moss on bark: the moss caps' yellow-green
            return m;
        }

        public static Material Water(Shader water)
        {
            var m = new Material(water) { name = "Evo Water" };
            m.SetColor("_Foam", EvoPalette.Mist); m.SetColor("_GlowCol", EvoPalette.Glow);
            return m;
        }
    }
}
