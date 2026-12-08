using System.Collections.Generic;
using System.IO;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay.EditorTools
{
    /// <summary>Stills of the loader's forming planet (EvoProtoplanet): builds a seed's planet, then steps the forming
    /// through time as if the build had reached each stage at the given moments, saving a frame every so often.
    /// Batch (with graphics): -executeMethod EvolutionReplay.EditorTools.EvoProtoShots.Run [-protoSeed N] [-protoOut dir]</summary>
    public static class EvoProtoShots
    {
        public static void Run()
        {
            var args = System.Environment.GetCommandLineArgs();
            int seed = 1; string outDir = Path.GetFullPath("../_claude_scratch/proto");
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-protoSeed") seed = int.Parse(args[i + 1]);
                if (args[i] == "-protoOut") outDir = args[i + 1];
            }
            Directory.CreateDirectory(outDir);
            var w = PlanetWater.Unbuilt();
            var stages = new Dictionary<int, PlanetWater.Sketch>();
            foreach (var step in w.Build(new SimRng(seed)))
            {
                var s = w.sketch;
                if (s != null && !stages.ContainsKey(s.stage)) stages[s.stage] = s;
            }
            if (w.sketch != null) stages[w.sketch.stage] = w.sketch;
            Debug.Log($"[EvoProtoShots] built seed {seed}: stages {string.Join(",", stages.Keys)}");

            var shader = Shader.Find("Hidden/Evolution/Protoplanet");
            var proto = new EvoProtoplanet(shader);
            // when the build "reaches" each stage (seconds): a quick build, so the forming sets its own pace
            float[] arrive = { 0f, 1.2f, 2.0f, 2.6f, 3.0f };
            const float R = 360f;
            int frame = 0;
            for (float t = 0.2f; t < 22f; t += 0.6f)
            {
                PlanetWater.Sketch cur = null;
                for (int st = 1; st <= 4; st++) if (t >= arrive[st] && stages.TryGetValue(st, out var s)) cur = s;
                proto.Tick(cur, R, t);
                var rt = (RenderTexture)proto.Texture;
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
                RenderTexture.active = prev;
                // over the loader's backdrop, as it's shown
                var px = tex.GetPixels();
                var back = new Color(0.04f, 0.05f, 0.08f, 1f);
                for (int i = 0; i < px.Length; i++) { var c = px[i]; px[i] = new Color(c.r * c.a + back.r * (1 - c.a), c.g * c.a + back.g * (1 - c.a), c.b * c.a + back.b * (1 - c.a), 1); }
                tex.SetPixels(px); tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, $"proto_{frame:00}_{t:0.0}s.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[EvoProtoShots] t={t:0.0} {proto.Caption} formed={proto.Formed}");
                frame++;
            }
            proto.Dispose();
            w.Dispose();
        }
    }
}
