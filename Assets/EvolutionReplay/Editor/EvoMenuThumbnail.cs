using System;
using System.IO;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch: the main menu's backdrop (stars and the ringed planet, no UI) as PNGs for a thumbnail.
    /// -thumbSeed N (default 5, the scene's), -thumbScale 0.8 (planet size vs the menu), -thumbOut folder.
    /// Writes 16:9 at 1920 and 3840 wide, each with the planet where the menu has it and centred.</summary>
    public static class EvoMenuThumbnail
    {
        public static void Run()
        {
            int seed = 5; float scale = 0.8f; string outDir = "D:/Unity Projects/_claude_scratch/menuthumb";
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] == "-thumbSeed") seed = int.Parse(a[i + 1]);
                else if (a[i] == "-thumbScale") scale = float.Parse(a[i + 1], System.Globalization.CultureInfo.InvariantCulture);
                else if (a[i] == "-thumbOut") outDir = a[i + 1];
            }
            Directory.CreateDirectory(outDir);
            foreach (var (w, h) in new[] { (1920, 1080), (3840, 2160) })
                foreach (bool centred in new[] { false, true })
                {
                    var tex = EvoReplayDirector.RenderMenuBackdrop(w, h, seed, scale, centred);
                    string path = Path.Combine(outDir, $"menu_thumb_seed{seed}_{w}x{h}{(centred ? "_centred" : "")}.png");
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"[Thumb] wrote {path}");
                }
        }
    }
}
