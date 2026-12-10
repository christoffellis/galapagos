using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay
{
    /// <summary>The build's window: fullscreen (borderless, at the desktop's resolution) or a window. F11 switches, as
    /// does the main menu's button and the player's own Alt+Enter; the choice is kept between launches (PlayerPrefs).
    /// In the editor nothing changes (the Game view isn't a window of its own).</summary>
    public static class EvoDisplay
    {
        const string Key = "EvoFullscreen";
        static bool lastSeen;
        static float setAt = -10f;               // a switch takes a frame or two to show in Screen

        public static bool Fullscreen => Screen.fullScreenMode != FullScreenMode.Windowed;

        /// <summary>At start: the window as it was left (first launch: fullscreen).</summary>
        public static void ApplySaved()
        {
            if (Application.isEditor || Application.isBatchMode) return;
            Set(PlayerPrefs.GetInt(Key, 1) == 1);
        }

        public static void Set(bool full)
        {
            lastSeen = full; setAt = Time.realtimeSinceStartup;
            PlayerPrefs.SetInt(Key, full ? 1 : 0); PlayerPrefs.Save();
            if (Application.isEditor) return;
            if (full)
            {
                var r = Screen.currentResolution;
                Screen.SetResolution(r.width, r.height, FullScreenMode.FullScreenWindow);
            }
            else
            {
                // a window most of the desktop's size (16:9), centred by the OS
                var r = Screen.currentResolution;
                int w = Mathf.Min(1600, Mathf.RoundToInt(r.width * 0.8f)), h = Mathf.RoundToInt(w * 9f / 16f);
                if (h > r.height * 0.85f) { h = Mathf.RoundToInt(r.height * 0.8f); w = Mathf.RoundToInt(h * 16f / 9f); }
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
            }
        }

        public static void Toggle() => Set(!Fullscreen);

        /// <summary>Every frame: F11 switches; a switch made some other way (Alt+Enter) is remembered too.</summary>
        public static void Tick()
        {
            if (Application.isEditor || Application.isBatchMode) return;
            var kb = Keyboard.current;
            if (kb != null && kb.f11Key.wasPressedThisFrame) { Toggle(); return; }
            if (Time.realtimeSinceStartup - setAt < 1f) return;
            bool now = Fullscreen;
            if (now != lastSeen) { lastSeen = now; PlayerPrefs.SetInt(Key, now ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Alt is held: Enter belongs to Alt+Enter (fullscreen), not to the game.</summary>
        public static bool AltHeld
        {
            get { var kb = Keyboard.current; return kb != null && (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed); }
        }
    }
}
