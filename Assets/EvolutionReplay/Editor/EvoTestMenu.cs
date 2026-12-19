using UnityEditor;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Quick play-mode test helpers for live play (take over an animal first).</summary>
    public static class EvoTestMenu
    {
        /// <summary>A home where you stand (if none), fire known, a burning twig in hand: walk 3-10 m off, hold Q for a
        /// hearth. Also F9 in the game view.</summary>
        [MenuItem("Tools/Evolution Replay/Test: fire + hearth kit (F9)")]
        static void FireKit()
        {
            var d = Object.FindFirstObjectByType<EvoReplayDirector>();
            if (d == null) { Debug.Log("Test kit: no EvoReplayDirector playing"); return; }
            d.TestFireKit();
        }

        [MenuItem("Tools/Evolution Replay/Test: fire + hearth kit (F9)", true)]
        static bool FireKitValid() => Application.isPlaying;
    }
}
