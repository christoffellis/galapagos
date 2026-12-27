// Stills of the generated camp buildings on their own (CampHut, CampGear), no planet: every roof material in its own culture,
// and each slider swept end to end. Batch, WITH graphics:
// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoHutShots.Run -evoOut dir [-hutOnly cultures|sliders|gear|blocks]
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    public static class EvoHutShots
    {
        /// <summary>Six peoples in six kinds of country (as CampCulture.Of reads a place).</summary>
        public static List<(string name, CampCulture c)> Peoples()
        {
            Color leafG = new Color(0.33f, 0.47f, 0.22f), fir = new Color(0.12f, 0.36f, 0.26f), dry = new Color(0.55f, 0.52f, 0.28f);
            CampPlace P(int seed, float wood, float con, float bro, float water, float dryK, float warm, float hunt, float scav, Color leaf, Color body, float stone = 0.3f) =>
                new CampPlace { seed = seed, wood = wood, conifer = con, broadleaf = bro, water = water, dry = dryK, warmth = warm, stone = stone, diet = new Vector3(1f - hunt - scav, hunt, scav), leaf = leaf, body = body, bodySize = 1f };
            return new List<(string, CampCulture)>
            {
                ("grassland", CampCulture.Of(P(3, 0.3f, 0f, 0.3f, 0.1f, 0.35f, 0.55f, 0.05f, 0f, leafG, new Color(0.3f, 0.35f, 0.75f)))),
                ("hot dry", CampCulture.Of(P(8, 0.05f, 0f, 0f, 0f, 0.95f, 0.85f, 0.1f, 0f, dry, new Color(0.8f, 0.45f, 0.2f)))),
                ("rainforest", CampCulture.Of(P(5, 1f, 0f, 1f, 0.2f, 0f, 0.75f, 0.1f, 0f, leafG, new Color(0.2f, 0.6f, 0.55f)))),
                ("waterside", CampCulture.Of(P(4, 0.3f, 0f, 0.2f, 1f, 0.1f, 0.55f, 0.1f, 0.4f, leafG, new Color(0.75f, 0.3f, 0.45f)))),
                ("cold steppe hunters", CampCulture.Of(P(6, 0.05f, 0.05f, 0f, 0f, 0.3f, 0.25f, 0.9f, 0f, fir, new Color(0.75f, 0.25f, 0.2f)))),
                ("cold woods", CampCulture.Of(P(2, 0.45f, 0.5f, 0f, 0.1f, 0.1f, 0.2f, 0.1f, 0f, fir, new Color(0.6f, 0.6f, 0.65f), 0.6f))),
                ("fir forest", CampCulture.Of(P(9, 1f, 1f, 0f, 0.1f, 0.1f, 0.45f, 0.2f, 0f, fir, new Color(0.5f, 0.3f, 0.6f)))),
            };
        }

        static Material mat; static Camera cam; static string outDir; static readonly List<GameObject> stage = new List<GameObject>();
        static int tris;

        public static void Run()
        {
            int code = 0;
            try { Shots(); } catch (Exception e) { Debug.LogException(e); code = 1; }
            Debug.Log("[HS] DONE");
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code);
        }

        static GameObject Put(Mesh m, Vector3 at, float yaw)
        {
            var g = new GameObject(m.name); g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
            g.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f)); stage.Add(g); tris = m.triangles.Length / 3; return g;
        }

        static void Still(string name, Vector3 look, float dist, float pitch, float yaw, float fov = 32f)
        {
            cam.fieldOfView = fov; var q = Quaternion.Euler(pitch, yaw, 0f); cam.transform.SetPositionAndRotation(look - q * Vector3.forward * dist, q);
            var rt = RenderTexture.GetTemporary(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt; var t = new Texture2D(1600, 900, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); t.Apply();
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), t.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt); UnityEngine.Object.DestroyImmediate(t);
        }
        static void Clear() { foreach (var g in stage) UnityEngine.Object.DestroyImmediate(g); stage.Clear(); }

        /// <summary>Buildings of basic shapes (HutDesign): the bases, every shape bare on the ground, one building in every people's stuff.</summary>
        static void Blocks(List<(string name, CampCulture c)> ps)
        {
            Mesh Of(HutDesign d, CampCulture c, bool far = false)
            {
                var w = System.Diagnostics.Stopwatch.StartNew(); var m = CampHut.Build(d, c, 5, far); double ms = w.Elapsed.TotalMilliseconds; int bad = 0; foreach (var v in m.vertices) if (float.IsNaN(v.x + v.y + v.z) || v.magnitude > 7f) bad++;
                Debug.Log($"[HS] {(bad > 0 ? "FAIL" : "ok")} {d.name} {c.roof}{(far ? " far" : "")}: {m.triangles.Length / 3} tris {ms:F0} ms bad {bad}"); return m;
            }
            var g = ps[0].c; int nb = HutDesign.BaseNames.Length;
            for (int r = 0; r < 3; r++) { for (int i = 0; i < 3; i++) Put(Of(HutDesign.Base(r * 3 + i, g), g), new Vector3((i - 1) * 4.8f, 0f, 0f), -90f + 28f); Still("b0_bases" + r, new Vector3(0f, 1.3f, 0f), 14f, 14f, 0f, 36f); Clear(); }
            for (int r = 0; r < 3; r++)
            {
                for (int i = 0; i < 3; i++) { var d = new HutDesign { name = ((PieceKind)(r * 3 + i)).ToString() }; var p = HutDesign.New((PieceKind)(r * 3 + i)); p.door = true; p.windows = 2; d.pieces.Add(p); Put(Of(d.Fix(), g), new Vector3((i - 1) * 3.4f, 0f, 0f), -90f + 35f); }
                Still("b1_shapes" + r, new Vector3(0f, 0.7f, 0f), 10f, 16f, 0f, 36f); Clear();
            }
            foreach (int b in new[] { 6, 7, 8 })
                for (int q = 0; q < ps.Count; q += 3)
                {
                    for (int i = 0; i < 3 && q + i < ps.Count; i++) Put(Of(HutDesign.Base(b, ps[q + i].c), ps[q + i].c), new Vector3((i - 1) * 4.8f, 0f, 0f), -90f + 28f); Still($"b2_{b}_{q}", new Vector3(0f, 1.3f, 0f), 13f, 14f, 0f, 36f); Clear();
                }
            for (int i = 0; i < 3; i++) Put(Of(HutDesign.Base(6 + i, g), g, true), new Vector3((i - 1) * 4.8f, 0f, 0f), -90f + 28f); Still("b3_far", new Vector3(0f, 1.3f, 0f), 14f, 14f, 0f, 36f); Clear();
        }

        /// <summary>What a hut gathers of itself (CampHut.Life): designs that should bring out each thing, and that they do.</summary>
        static void LifeShots(List<(string name, CampCulture c)> ps)
        {
            HutPiece P(PieceKind k, float x, float y, float w, float d, float h, int on = -1, bool door = false, float side = 0f, float turn = 0f) { var p = HutDesign.New(k); p.x = x; p.y = y; p.w = w; p.d = d; p.h = h; p.on = on; p.door = door; p.side = side; p.turn = turn; p.windows = 0; return p; }
            HutDesign D(string n, params HutPiece[] l) { var d = new HutDesign { name = n }; d.pieces.AddRange(l); return d.Fix(); }
            HutDesign Yard(float x, float side = 0f) => D("Yard", P(PieceKind.Box, 0f, -1.15f, 1.5f, 1.2f, 1.2f, -1, true, side), P(PieceKind.Gable, 0f, -1.15f, 1.5f, 1.2f, 0.7f, 0), P(PieceKind.Round, x, 1.2f, 1.2f, 1.2f, 1.1f, -1, true, 0f), P(PieceKind.Cone, x, 1.2f, 1.2f, 1.2f, 0.8f, 2));
            var set = new (HutDesign d, Func<CampHut.Gathered, bool> want)[]
            {
                (D("Terrace", P(PieceKind.Box, 0f, 0f, 2.8f, 2.4f, 1.2f, -1, true), P(PieceKind.Box, -0.6f, 0f, 1.3f, 1.6f, 1.1f, 0, true), P(PieceKind.Gable, -0.6f, 0f, 1.3f, 1.6f, 0.7f, 1)), g => g.rails > 3),
                (Yard(0f), g => g.lines == 1 && g.stones > 0),
                (D("Corner", P(PieceKind.Box, -0.4f, 0f, 1.5f, 2.6f, 1.3f, -1, true), P(PieceKind.Box, 0.7f, -0.8f, 1.6f, 1f, 1.0f), P(PieceKind.Gable, -0.4f, 0f, 1.5f, 2.6f, 0.8f, 0)), g => g.pots > 0),
                (D("Jetty", P(PieceKind.Box, 0f, 0f, 1.6f, 1.6f, 1.2f, -1, true), P(PieceKind.Box, 0f, 0f, 2.2f, 2.2f, 0.9f, 0), P(PieceKind.Pyramid, 0f, 0f, 2.2f, 2.2f, 0.9f, 1)), g => g.struts > 0),
                (D("Tall", P(PieceKind.Round, 0f, 0f, 2f, 2f, 1.5f, -1, true), P(PieceKind.Cone, 0f, 0f, 2f, 2f, 1f, 0)), g => g.creepers > 0),
            };
            foreach (var (d, want) in set) { var g = CampHut.GatheredBy(d, ps[0].c, 5); Debug.Log($"[HS] {(want(g) ? "ok" : "FAIL")} {d.name} gathers {g}"); }
            { var g = CampHut.GatheredBy(Yard(0f, 90f), ps[0].c, 5); Debug.Log($"[HS] {(g.lines == 0 ? "ok" : "FAIL")} no line across a doorway: {g}"); }
            { var one = CampHut.GatheredBy(Yard(0f), ps[0].c, 5); var two = CampHut.GatheredBy(Yard(0f), ps[0].c, 5); Debug.Log($"[HS] {(one.Equals(two) ? "ok" : "FAIL")} the same shapes gather the same things"); }
            foreach (int ci in new[] { 0, 1, 5 })
                for (int s = 0; s < 2; s++)
                {
                    for (int i = 0; i < 3 && s * 3 + i < set.Length; i++) { var m = CampHut.Build(set[s * 3 + i].d, ps[ci].c, 5, false); int bad = 0; foreach (var v in m.vertices) if (float.IsNaN(v.x + v.y + v.z) || v.magnitude > 7f) bad++; Debug.Log($"[HS] {(bad > 0 ? "FAIL" : "ok")} {set[s * 3 + i].d.name} {ps[ci].name}: {m.triangles.Length / 3} tris bad {bad}"); Put(m, new Vector3((i - 1) * 4.8f, 0f, 0f), -90f + 28f); }
                    Still($"b4_life{ci}_{s}", new Vector3(0f, 1.2f, 0f), 13f, 20f, 0f, 36f); Clear();
                }
        }

        static void Shots()
        {
            outDir = EvoReplaySetup.Arg("-evoOut"); Directory.CreateDirectory(outDir); string only = EvoReplaySetup.Arg("-hutOnly");
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var sun = new GameObject("sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.5f; sun.color = new Color(1f, 0.94f, 0.84f); sun.shadows = LightShadows.Soft; sun.transform.rotation = Quaternion.Euler(42f, 35f, 0f);
            RenderSettings.sun = sun; RenderSettings.ambientMode = AmbientMode.Trilight; RenderSettings.ambientSkyColor = new Color(0.45f, 0.52f, 0.62f); RenderSettings.ambientEquatorColor = new Color(0.4f, 0.4f, 0.4f); RenderSettings.ambientGroundColor = new Color(0.25f, 0.2f, 0.16f);
            Shader.SetGlobalColor("_EvoSkyAmbient", new Color(0.36f, 0.44f, 0.55f)); Shader.SetGlobalColor("_EvoGroundAmbient", new Color(0.2f, 0.16f, 0.12f));
            cam = new GameObject("cam").AddComponent<Camera>(); cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.66f, 0.72f); cam.allowHDR = true;
            EvoCampTex.Load(); UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            mat = EvoMaterials.Plants(Shader.Find("Evolution/VertexLit") ?? UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/EvolutionReplay/Shaders/EvoVertexLit.shader"));
            var gk = new CampKit(1); gk.ground = 0f; var soil = new Color(0.5f, 0.42f, 0.32f);
            gk.Surface((u, v) => new Vector3((u - 0.5f) * 80f, (v - 0.5f) * 80f, 0f), 2, 2, (u, v) => soil, CampKit.Earth, 40f, 40f, p => CampKit.Up);
            var floor = Put(gk.Done("floor"), Vector3.zero, 0f); stage.Clear();
            var ps = Peoples();
            if (only == null || only == "cultures")
                for (int q = 0; q < ps.Count; q++)
                {
                    var c = ps[q].c; Debug.Log($"[HS] {ps[q].name}: {c.why}");
                    for (int i = 0; i < 3; i++) Put(CampHut.Build(c.shape.Kin(i + 1), c, i + 1, false), new Vector3((i - 1) * 4.1f, 0f, i == 1 ? -0.6f : 0.9f), -90f + (i - 1) * 24f);
                    Debug.Log($"[HS] {ps[q].name}: {tris} tris"); Still("c" + q + "_" + ps[q].name.Replace(' ', '_'), new Vector3(0f, 0.95f, 0f), 13f, 14f, 0f, 34f);
                    if (only != null) Still("c" + q + "_close", new Vector3(0f, 1f, -0.6f), 5.6f, 12f, 12f, 36f);
                    Clear();
                }
            if (only == null || only == "gear")
            {   // the rest of a camp, for three peoples, laid out in rows
                string[] rows = { "Home_Bed Hearth_Ash+Hearth_Ring+Hearth_Star+Hearth_Spit+Hearth_Roast Larder_Pit+Larder_Lid+Larder_Heap Rack_Frame+Rack_Strips Granary Marker Torch",
                                  "Windbreak Midden Work_Anvil Work_HideFrame Woodpile Grove_Bed Grove_Sapling",
                                  "Fence_Post+Fence_Rails Fence_Gate Weir_Arm Weir_Trap Home_Cairn Home_Standing Home_Stone Hearth_Seat Hearth_Smoker Hearth_Quern Hearth_Teepee" };
                foreach (int ci in new[] { 0, 4, 2 })
                    for (int r = 0; r < rows.Length; r++)
                    {
                        var its = rows[r].Split(' '); float x = 0f, step = r == 2 ? 1.75f : 2.5f; int tot = 0;
                        foreach (var it in its) { foreach (var pn in it.Split('+')) { var m = CampGear.Build(pn, ps[ci].c, false); Put(m, new Vector3((x - (its.Length - 1) * 0.5f) * step + (pn.StartsWith("Fence") || pn.StartsWith("Weir") ? -0.6f : 0f), 0f, 0f), pn == "Windbreak" ? -70f : pn.StartsWith("Weir_T") ? 50f : pn == "Larder_Pit" || pn.StartsWith("Larder") ? 0f : pn == "Marker" || pn == "Work_HideFrame" ? 200f : pn == "Granary" ? 200f : 15f); tot += tris; if (ci == 0) Debug.Log($"[HS] {pn} {tris} tris"); } x++; }
                        Still($"g{ci}_{r}", new Vector3(0f, 0.65f, 0f), r == 2 ? 24f : 23f, 17f, 0f, r == 2 ? 24f : 26f); Clear();
                    }
            }
            if (only == "gates")
            {   // the way through a fence, as each people makes it (and from afar)
                for (int q = 0; q < Mathf.Min(6, ps.Count); q++) { var at = new Vector3((q % 3 - 1) * 3.6f - 1f, 0f, q < 3 ? 1.6f : -1.6f); foreach (var pn in new[] { "Fence_Gate" }) Put(CampGear.Build(pn, ps[q].c, false), at, 0f); }
                Still("gates", new Vector3(0f, 1f, 0f), 13f, 12f, 14f, 36f); Clear();
                Put(CampGear.Build("Fence_Gate", ps[0].c, false), new Vector3(-2.6f, 0f, 0f), 0f); Put(CampGear.Build("Fence_Gate", ps[0].c, true), new Vector3(0.6f, 0f, 0f), 0f); Still("gates_far", new Vector3(0f, 1f, 0f), 8f, 10f, 16f, 34f); Clear();
            }
            if (only == "blocks") Blocks(ps);
            if (only == "blocks" || only == "life") LifeShots(ps);
            if (only == null || only == "sliders")
            {
                var c = ps[0].c; string[] nm = { "roofCurve", "square", "wall", "pitch", "bulge", "oval" };
                for (int r = 0; r < nm.Length; r++)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        var s = HutShape.Default; float t = i / 4f; s.lean = 0f;
                        if (r == 0) s.roofCurve = -1f + 2f * t; else if (r == 1) s.square = t; else if (r == 2) s.wall = 1.1f * t; else if (r == 3) s.pitch = 0.4f + 1.4f * t; else if (r == 4) s.bulge = -1f + 2f * t; else s.oval = 1f + 0.7f * t;
                        Put(CampHut.Build(s, c, 3, false), new Vector3((i - 2) * 4f, 0f, 0f), -90f + 28f);
                    }
                    Still("s_" + nm[r], new Vector3(0f, 1f, 0f), 24f, 10f, 0f, 27f); Clear();
                }
            }
        }
    }
}
