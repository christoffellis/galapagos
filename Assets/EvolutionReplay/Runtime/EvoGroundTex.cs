using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The planet floor's detail textures (Resources/EvoGroundTex, made by object-gen models/evo/ground_textures.py)
    /// as one texture array for EvoGroundMat.hlsl (_EvoGroundTex): r tone round mid grey, g the height, b/a its slope. They
    /// hold no colour: that stays the palette's and the biome's. Loaded once; without them the ground is drawn as before.</summary>
    public static class EvoGroundTex
    {
        static readonly string[] Names = { "soil", "sand", "thatch", "litter", "rock", "gravel" };   // EvoGroundMat.hlsl's layers
        static Texture2DArray tex;
        static readonly int Id = Shader.PropertyToID("_EvoGroundTex"), OnId = Shader.PropertyToID("_EvoGroundTexOn");

        public static void Load(bool again = false)
        {
            if (again && tex != null) { Object.DestroyImmediate(tex); tex = null; }
            if (tex == null)
            {
                int got = 0;
                for (int i = 0; i < Names.Length; i++)
                {
                    var src = Resources.Load<TextAsset>("EvoGroundTex/EvoGroundTex" + i + "_" + Names[i]);
                    if (src == null) { Debug.LogWarning("EvoGroundTex: missing " + Names[i]); continue; }
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
                    t.LoadImage(src.bytes, false);
                    if (tex == null)                                     // (its own format: LoadImage turns a PNG into ARGB32)
                        tex = new Texture2DArray(t.width, t.height, Names.Length, t.format, t.mipmapCount, true)
                              { name = "EvoGroundTex", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8, hideFlags = HideFlags.HideAndDontSave };
                    for (int m = 0; m < t.mipmapCount; m++) tex.SetPixelData(t.GetPixelData<byte>(m), m, i);
                    if (Application.isPlaying) Object.Destroy(t); else Object.DestroyImmediate(t);
                    got++;
                }
                if (tex != null) tex.Apply(false, true);
                if (got < Names.Length) { if (tex != null) Object.DestroyImmediate(tex); tex = null; }
            }
            if (tex != null) Shader.SetGlobalTexture(Id, tex);
            Shader.SetGlobalFloat(OnId, tex != null ? 1f : 0f);
        }
    }
}
