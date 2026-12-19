using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The main menu's backdrop alone (stars, the ringed planet and its clouds; no title, panel or buttons),
    /// drawn into a picture for a thumbnail. EvoMenuThumbnail (Editor) runs it in batch mode.</summary>
    public sealed partial class EvoReplayDirector
    {
        /// <summary>The menu's starfield and planet for this seed at W x H. planetScale 1 = as big as on the menu;
        /// centred puts it mid-frame instead of right of centre where the menu has it. Returns an sRGB RGB24 picture.</summary>
        public static Texture2D RenderMenuBackdrop(int W, int H, int seed, float planetScale = 0.8f, bool centred = false)
        {
            float u = Mathf.Clamp(H / 1080f, 0.6f, 2.5f);
            float pr = Mathf.Min(H * 0.25f, W * 0.15f) * planetScale;

            BakeMenuRing(pr, out var ringBack, out var ringFront);
            int n = PlanetBakeSize(pr);
            var planet = MenuTex(n, BakePlanet(seed, n, MenuPlanetColours(), out _), "Menu planet");

            var rt = RenderTexture.GetTemporary(new RenderTextureDescriptor(W, H, RenderTextureFormat.ARGB32, 0) { sRGB = true, msaaSamples = 1 });
            var prevRT = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, new Color(0.04f, 0.05f, 0.08f, 1f).linear);                  // the menu's backdrop (as GUI.color, which IMGUI linearises)

            DrawStarfield(W, H, u, 1f, 1f);                                                     // now = 1 s: before any shooting star

            GL.PushMatrix();
            GL.LoadPixelMatrix(0, W, H, 0);
            float pcx = centred ? W * 0.5f : W * 0.67f, pcy = H * 0.5f;
            float re = RingExtent * pr, pe = PlanetExtent * pr;
            var ringR = new Rect(pcx - re, pcy - re, 2 * re, 2 * re);
            var planetR = new Rect(pcx - pe, pcy - pe, 2 * pe, 2 * pe);
            Graphics.DrawTexture(ringR, ringBack);
            Graphics.DrawTexture(planetR, planet);
            DrawThumbClouds(planetR, seed);
            Graphics.DrawTexture(ringR, ringFront);
            GL.PopMatrix();

            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prevRT;
            RenderTexture.ReleaseTemporary(rt);
            DestroyNow(ringBack); DestroyNow(ringFront); DestroyNow(planet);
            return tex;
        }

        static void DestroyNow(Object o) { if (o != null) DestroyImmediate(o); }

        /// <summary>The planet's resting clouds, as DrawStorm draws them with no storm on.</summary>
        static void DrawThumbClouds(Rect r, int seed)
        {
            var sh = Shader.Find("Hidden/Evolution/MenuStorm");
            if (sh == null) { Debug.LogWarning("[EvolutionReplay] menu cloud shader missing: thumbnail has no clouds"); return; }
            var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            var noise = BakeStormNoise(512);
            CloudLook(seed, out float cover, out Vector4 shift);
            m.SetTexture("_Noise", noise);
            m.SetFloat("_Cover", cover);
            m.SetFloat("_Swirl", 0f);
            m.SetVector("_Shift", shift);
            var n = RingNormal; var e1 = Vector3.Cross(n, Vector3.forward).normalized; var e2 = Vector3.Cross(e1, n);
            m.SetVector("_E1", e1); m.SetVector("_N", n); m.SetVector("_E2", e2);
            m.SetFloat("_T", 1f);
            m.SetVector("_Sun", MenuSun);
            m.SetVector("_Night", Raw(EvoPalette.Get(44) * 0.6f)); m.SetVector("_Air", Raw(EvoPalette.Get(48)));
            m.SetFloat("_Alpha", 1f); m.SetFloat("_Extent", PlanetExtent);
            m.SetFloat("_Linear", QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f);
            Graphics.DrawTexture(r, Texture2D.whiteTexture, m);
            DestroyNow(m); DestroyNow(noise);
        }
    }
}
