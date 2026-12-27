using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The camp's painted textures (Resources/EvoCampTex, made by object-gen models/evo/camp_textures.py) as one
    /// texture array for EvoVertexLit (_EvoCampTex): rgb the paint round mid grey, a the height. Loaded once.</summary>
    public static class EvoCampTex
    {
        static readonly string[] Names = { "straw", "leaf", "daub", "pole", "hide", "stone", "earth", "wicker", "turf" };   // CampKit's layers
        static Texture2DArray tex;
        static readonly int Id = Shader.PropertyToID("_EvoCampTex");

        public static void Load()
        {
            if (tex == null)
            {
                for (int i = 0; i < Names.Length; i++)
                {
                    var src = Resources.Load<TextAsset>("EvoCampTex/EvoCampTex" + i + "_" + Names[i]);
                    if (src == null) { Debug.LogWarning("EvoCampTex: missing " + Names[i]); continue; }
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
                    t.LoadImage(src.bytes, false);
                    if (tex == null)                                     // (its own format: LoadImage turns a PNG into ARGB32)
                        tex = new Texture2DArray(t.width, t.height, Names.Length, t.format, t.mipmapCount, true)
                              { name = "EvoCampTex", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 6, hideFlags = HideFlags.HideAndDontSave };
                    for (int m = 0; m < t.mipmapCount; m++) tex.SetPixelData(t.GetPixelData<byte>(m), m, i);
                    if (Application.isPlaying) Object.Destroy(t); else Object.DestroyImmediate(t);
                }
                if (tex != null) tex.Apply(false, true);
            }
            if (tex != null) Shader.SetGlobalTexture(Id, tex);
        }
    }
}
