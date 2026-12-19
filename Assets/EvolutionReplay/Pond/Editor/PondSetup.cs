using System.Collections.Generic;
using System;
using System.IO;
using EvolutionReplay.Pond.Sim;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EvolutionReplay.Pond.Editor
{
    /// <summary>The tide pool scene (Tools > Evolution Replay > Create Pond Scene) and batch stills of it:
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Pond.Editor.PondSetup.Shots
    ///   -pondOut "D:\...\pondshots" [-pondAfter 6000] [-pondW 1600 -pondH 900] [-pond&lt;Config field&gt; value ...]
    /// Stills: the whole pool by day, a closer view, a creature close up, the plants, and the pool at night.</summary>
    public static class PondSetup
    {
        public const string ScenePath = "Assets/EvolutionReplay/Pond/Pond.unity";

        [MenuItem("Tools/Evolution Replay/Create Pond Scene")]
        public static void CreateScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildScene();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
            Debug.Log($"[Pond] Scene saved to {ScenePath}. Press Play.");
        }

        public static void CreateSceneBatch()
        {
            int code = 0;
            try { BuildScene(); EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath); }
            catch (Exception e) { Debug.LogError(e); code = 1; }
            EditorApplication.Exit(code);
        }

        internal static PondDirector BuildScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
            var go = new GameObject("Tide Pool");
            var d = go.AddComponent<PondDirector>();
            d.vertexLitShader = Shader.Find("Evolution/VertexLit");
            d.waterShader = Shader.Find("Evolution/Water");
            d.tiltShiftShader = Shader.Find("Hidden/Evolution/TiltShift");
            d.paperShader = Shader.Find("Hidden/Evolution/Paper");
            d.surfaceUnderShader = Shader.Find("Hidden/Evolution/PondSurfaceUnder");
            return d;
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++) if (a[i] == name) return a[i + 1];
            return null;
        }

        public static void Shots()
        {
            int code = 0;
            try
            {
                string outDir = Arg("-pondOut") ?? "D:/Unity Projects/_claude_scratch/pondshots";
                int after = int.Parse(Arg("-pondAfter") ?? "6000");
                int w = int.Parse(Arg("-pondW") ?? "1600"), h = int.Parse(Arg("-pondH") ?? "900");
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);

                PondStats.hidden = 0;
                foreach (var hn in (Arg("-pondHide") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    if (Enum.TryParse<PondStats.Layer>(hn, true, out var hl)) PondStats.hidden |= 1 << (int)hl;
                ShaderUtil.allowAsyncCompilation = false;          // (else a just-edited shader draws its placeholder at first)
                if (Arg("-pondDirtyGlobals") == "1")
                {   // what a land session leaves behind (the pond must not burn with it)
                    Shader.SetGlobalFloat("_EvoBurnOn", 1f); Shader.SetGlobalFloat("_EvoVentN", 4f);
                    Shader.SetGlobalVectorArray("_EvoVents", new Vector4[8] { new Vector4(0, 0, 0, 50), new Vector4(30, 0, 30, 50), new Vector4(60, 0, 60, 50), new Vector4(80, 0, 20, 50), default, default, default, default });
                    Shader.SetGlobalFloat("_EvoPlanetR", 316f); Shader.SetGlobalFloat("_EvoCurve", 1f); Shader.SetGlobalFloat("_EvoCanopyOn", 1f);
                }
                var d = BuildScene();
                d.Init();
                d.interactive = false;
                d.speedIndex = 0;
                d.StartPool(Arg("-pondSet") == "play" || Arg("-pondSet") == "studio" || Arg("-pondSet") == "escape" || Arg("-pondSet") == "showy" || Arg("-pondSet") == "fins" || Arg("-pondSet") == "diagramplay");
                var sim = d.sim;
                if (Arg("-pondRays") != null && d.Rays != null) d.Rays.strength = float.Parse(Arg("-pondRays"), System.Globalization.CultureInfo.InvariantCulture);
                // to noon of the day after `after` (the sun peaks a quarter into the day)
                int day = sim.cfg.dayTicks;
                long noon = ((after / day) + 1) * (long)day - day + day / 4;
                if (noon < after) noon += day;
                d.Advance((int)(noon - sim.tick));
                Debug.Log($"[PondShots] tick {sim.tick}: {sim.creatures.Count} creatures, {sim.species.living.Count} species, {sim.plants.Count} plants");

                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.aspect = w / (float)h;
                if (d.Tilt != null) d.Tilt.enabled = Arg("-pondNoTilt") != "1";

                int shot = 0;
                List<Vector3> marks = null;                       // world points to mark with a cross (handle checks)
                void Save(string name)
                {
                    string only = Arg("-pondOnly");
                    if (only != null && !name.Contains(only)) return;
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    if (marks != null)
                        foreach (var mw in marks)
                        {
                            var sp = cam.WorldToScreenPoint(mw);
                            if (sp.z <= 0) continue;
                            for (int q = -6; q <= 6; q++)
                            {
                                tex.SetPixel((int)sp.x + q, (int)sp.y, Color.magenta); tex.SetPixel((int)sp.x, (int)sp.y + q, Color.magenta);
                            }
                        }
                    tex.Apply();
                    RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(outDir, $"{shot++:D2}_{name}.png"), tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                }

                float W = sim.cfg.width * PondBody.Scale;
                // the most crowded spot (a creature with the most others within 0.5 m)
                Creature Busiest()
                {
                    Creature best = null; int bn = -1;
                    for (int i = 0; i < sim.creatures.Count; i += Mathf.Max(1, sim.creatures.Count / 200))
                    {
                        var a = sim.creatures[i]; int n = 0;
                        foreach (var b in sim.creatures) if ((b.pos - a.pos).Len2 < 0.25f) n++;
                        if (n > bn) { bn = n; best = a; }
                    }
                    return best;
                }
                Plant Fullest()
                {
                    Plant best = null; int bn = -1;
                    foreach (var p in sim.plants) if (p.leaves.Count > bn) { bn = p.leaves.Count; best = p; }
                    return best;
                }

                System.Collections.IEnumerator All()
                {
                    // let the species' bodies mesh (CreatureForge jobs finish over frames)
                    for (int i = 0; i < 600 && d.Creatures.BodiesBuilt < sim.species.living.Count; i++) { d.Frame(0.02f); yield return null; }
                    for (int i = 0; i < 30; i++) { d.Frame(0.02f); yield return null; }   // the near meshes too
                    Debug.Log($"[PondShots] bodies {d.Creatures.BodiesBuilt} of {sim.species.living.Count}");

                    var rig = d.Rig;
                    // a view with nothing (rock, floor) between the camera and the target: try turning round it
                    bool Clear(Vector3 target, float yaw, float pitch, float dist, bool under)
                    {
                        var cpos = target - Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward * dist;
                        if (under && cpos.y > sim.cfg.depth * PondBody.Scale - 0.3f) return false;
                        for (int q = 1; q <= 10; q++)
                        {
                            var pt = Vector3.Lerp(target, cpos, q / 10f) / PondBody.Scale;
                            if (pt.x < 0.05f || pt.z < 0.05f || pt.x > sim.cfg.width - 0.05f || pt.z > sim.cfg.width - 0.05f) return false;
                            if (pt.y < sim.world.FloorY(pt.x, pt.z) + 0.03f) return false;
                            foreach (var rk in sim.world.rocks)               // the drawn boulders are a little bigger than the sim's domes
                            {
                                float dx = pt.x - rk.x, dz = pt.z - rk.z;
                                if (dx * dx + dz * dz < 1.4f * 1.4f * rk.r * rk.r && pt.y < sim.world.SandY(rk.x, rk.z) + rk.h * 1.2f + 0.05f) return false;
                            }
                        }
                        return true;
                    }
                    float ClearYaw(Vector3 target, float yaw, float pitch, float dist, bool under)
                    {
                        for (int k = 0; k < 16; k++)
                        {
                            float y = yaw + ((k & 1) == 0 ? 1 : -1) * ((k + 1) / 2) * 22.5f;
                            if (Clear(target, y, pitch, dist, under)) return y;
                        }
                        return float.NaN;
                    }
                    // the sun behind the camera (EvoLighting's azimuth), so the surface doesn't glare
                    float SunYaw() => (sim.tick / (float)day) * 360f * 0.5f + 30f;
                    void Pose(Vector3 target, float yawOff, float pitch, float dist) { rig.follow = null; rig.target = target; rig.yaw = SunYaw() + yawOff; rig.pitch = pitch; rig.dist = dist; rig.Apply(); }

                    if (Arg("-pondSet") == "plants")
                    {
                        // the plants up close, for checking their build: per kind, the whole plant, a branch junction,
                        // a branch tip with its leaf; then creatures grazing (biting in the last few ticks)
                        for (int k = 0; k < PondLSystems.Kinds; k++)
                        {
                            Plant pk = null;
                            foreach (var p0 in sim.plants)
                                if (p0.kind == k && p0.leaves.Count > 3 && (pk == null || p0.leaves.Count > pk.leaves.Count)
                                    && !float.IsNaN(ClearYaw(new Vector3(p0.root.x, p0.root.y + p0.height * 0.5f, p0.root.z) * PondBody.Scale, 0f, 10f, Mathf.Max(2.5f, p0.height * PondBody.Scale * 1.6f), true)))
                                    pk = p0;
                            if (pk == null) continue;
                            string kn = PondLSystems.KindNames[k].Replace(' ', '_');
                            var mid = new Vector3(pk.root.x, pk.root.y + pk.height * 0.5f, pk.root.z) * PondBody.Scale;
                            float wd = Mathf.Max(2.5f, pk.height * PondBody.Scale * 1.6f);
                            float wy = ClearYaw(mid, 0f, 10f, wd, true);
                            Pose(mid, 0f, 10f, wd); rig.yaw = wy; rig.Apply(); d.Frame(0.02f); Save(kn + "_whole"); yield return null;
                            // a junction: the first stem of a branch (chain > 0) that starts mid-plant
                            V3? jn = null;
                            foreach (var st in pk.stems) if (st.chain > 0) { jn = st.a; break; }
                            if (jn.HasValue)
                            {
                                var jp = new Vector3(jn.Value.x, jn.Value.y, jn.Value.z) * PondBody.Scale;
                                float jy = ClearYaw(jp, wy, 15f, 0.9f, true);
                                if (!float.IsNaN(jy)) { Pose(jp, 0f, 15f, 0.9f); rig.yaw = jy; rig.Apply(); d.Frame(0.02f); Save(kn + "_junction"); yield return null; }
                            }
                            // a leaf where it meets its stem
                            var lf = pk.leaves[pk.leaves.Count / 2];
                            var lp = new Vector3(lf.pos.x, lf.pos.y, lf.pos.z) * PondBody.Scale;
                            float ly = ClearYaw(lp, wy, 25f, Mathf.Max(0.7f, lf.size * PondBody.Scale * 2.2f), true);
                            if (!float.IsNaN(ly)) { Pose(lp, 0f, 25f, Mathf.Max(0.7f, lf.size * PondBody.Scale * 2.2f)); rig.yaw = ly; rig.Apply(); d.Frame(0.02f); Save(kn + "_leaf"); yield return null; }
                        }
                        int g = 0;
                        foreach (var cr in sim.creatures)
                        {
                            if (g >= 3 || sim.tick - cr.lastBite > 4 || cr.gen.PlantGain < 0.3f) continue;
                            var cp2 = new Vector3(cr.Mouth.x, cr.Mouth.y, cr.Mouth.z) * PondBody.Scale;
                            float cd2 = Mathf.Max(1.2f, cr.len * PondBody.Scale * 3f);
                            float cy2 = ClearYaw(cp2, cr.yaw * Mathf.Rad2Deg + 90f, 20f, cd2, true);
                            if (float.IsNaN(cy2)) continue;
                            Pose(cp2, 0f, 20f, cd2); rig.yaw = cy2; rig.Apply(); d.Frame(0.02f); Save("grazing_" + g++); yield return null;
                        }
                        yield break;
                    }

                    if (Arg("-pondSet") == "studio")
                    {
                        // the K studio: the paper wipe, and the body remade as levels are bought
                        var game = sim.game;
                        for (int i = 0; i < 300; i++) d.Advance(1);
                        for (int i = 0; i < 60; i++) { d.Frame(0.05f); yield return null; }
                        game.player.hurt = 0f;
                        d.OpenStudio();
                        for (int i = 0; i < 4; i++) { d.Frame(0.05f); yield return null; }
                        d.Frame(0.02f); Save("studio_wipe"); yield return null;
                        for (int i = 0; i < 30; i++) { d.Frame(0.05f); yield return null; }
                        d.Frame(0.02f); Save("studio_tadpole"); yield return null;
                        game.dna = 5000;
                        int[][] buys = { new[] { 1, 1, 2, 2 }, new[] { 4, 4, 4, 3, 3 }, new[] { 5, 5, 5, 0, 0, 0, 4, 4, 3, 3, 3, 2, 2, 2, 1, 1, 1 } };
                        string[] names = { "fins_eyes", "armor_spikes", "maxed" };
                        for (int b = 0; b < buys.Length; b++)
                        {
                            foreach (int t in buys[b]) game.Raise(t);
                            Debug.Log($"[PondShots] studio {names[b]}: levels {string.Join("", game.level)} len {game.player.len:0.000} dna {game.dna:0}");
                            for (int i = 0; i < 40; i++) { d.Frame(0.05f); yield return null; }   // the remesh lands, the pop settles
                            d.Frame(0.02f); Save("studio_" + names[b]); yield return null;
                        }
                        // the free shaping: a bent spine, a fat head, a thin waist, eyes forward, fins back, spikes to the tail
                        var sh = game.shape; var from = sh.Clone();
                        sh.SpreadSpine(from, 4, 0.18f, 0f, 0f); from = sh.Clone();
                        sh.SpreadSpine(from, 1, -0.06f, 0f, 0.35f); from = sh.Clone();
                        sh.SpreadSpine(from, 3, 0f, 0f, -0.3f);
                        sh.eyeX = 0.38f; sh.finX = -0.05f; sh.spikeX0 = 0.1f; sh.spikeX1 = -0.3f; sh.Touch();
                        for (int i = 0; i < 50; i++) { d.Frame(0.05f); yield return null; }
                        d.Frame(0.02f); Save("studio_shaped"); yield return null;
                        marks = d.StudioHandlesWorld();
                        d.Frame(0.02f); Save("studio_handles"); yield return null;
                        marks = null;
                        // a sideways bend, seen from above
                        from = sh.Clone(); sh.SpreadSpine(from, 5, 0f, 0.2f, 0f);
                        d.SetStudioView(90f, 70f);
                        for (int i = 0; i < 50; i++) { d.Frame(0.05f); yield return null; }
                        marks = d.StudioHandlesWorld();
                        d.Frame(0.02f); Save("studio_above"); yield return null;
                        marks = null;
                        d.CloseStudio();
                        for (int i = 0; i < 6; i++) { d.Frame(0.05f); yield return null; }
                        d.Frame(0.02f); Save("studio_out"); yield return null;
                        yield break;
                    }

                    if (Arg("-pondSet") == "play")
                    {
                        // the game's chase view: steer the player at food for a while (the harness's scripted player),
                        // then look from behind at three aims
                        var game = sim.game;
                        void Steer()
                        {
                            var pc = game.player;
                            if (!game.Alive) return;
                            V3? tgt = pc.leafT != null ? pc.leafT.at : pc.meatT != null ? pc.meatT.pos : (V3?)null;
                            if (tgt.HasValue)
                            {
                                var dd = tgt.Value - pc.Mouth; float l = dd.Len;
                                game.input.yaw = Mathf.Atan2(dd.x, dd.z); game.input.pitch = Mathf.Asin(Mathf.Clamp(dd.y / Mathf.Max(l, 1e-4f), -1, 1));
                                game.input.thrust = l > 0.02f ? 1f : 0.2f; game.input.bite = l < 0.05f;
                            }
                            else { game.input.yaw = pc.yaw + 0.02f; game.input.pitch = 0; game.input.thrust = 0.7f; game.input.bite = false; }
                        }
                        for (int i = 0; i < 900; i++) { Steer(); d.Advance(1); }
                        for (int i = 0; i < 60; i++) { Steer(); d.Frame(0.05f); yield return null; }   // the player's body meshes, the camera settles
                        Debug.Log($"[PondShots] player alive {game.Alive} dna {game.dna:0.0} deaths {game.deaths} len {(game.Alive ? game.player.len : 0):0.000}");
                        // six moments a second or so apart, the aim following the heading the way a player's mouse would
                        float ay = game.Alive ? game.player.yaw * Mathf.Rad2Deg : 0f;
                        for (int k = 0; k < 6; k++)
                        {
                            for (int i = 0; i < 25; i++)
                            {
                                Steer();
                                if (game.Alive) ay = Mathf.LerpAngle(ay, game.player.yaw * Mathf.Rad2Deg, 0.15f);
                                d.SetAim(ay, k == 4 ? 45f : 15f);
                                d.Frame(0.05f); yield return null;
                            }
                            d.Frame(0.05f);
                            var cp0 = cam.transform.position / PondBody.Scale;
                            Debug.Log($"[PondShots] play_{k}: cam {cp0.x:0.000},{cp0.y:0.000},{cp0.z:0.000} floor {sim.world.FloorY(cp0.x, cp0.z):0.000} water {sim.world.water:0.000} player {(game.Alive ? $"{game.player.pos.x:0.000},{game.player.pos.y:0.000},{game.player.pos.z:0.000}" : "dead")}");
                            Save("play_" + k); yield return null;
                        }
                        // looking up from below: the surface overhead (Snell's window, the mirror round it)
                        foreach (float up in new[] { -25f, -45f })
                        {
                            for (int i = 0; i < 20; i++) { Steer(); d.SetAim(ay, up); d.Frame(0.05f); yield return null; }
                            d.Frame(0.05f); Save("play_up" + (int)-up); yield return null;
                        }
                        yield break;
                    }

                    if (Arg("-pondSet") == "fins")
                    {
                        // the fins up close in the water (PondFins): three looks on the player, each from the side, from
                        // behind and above, and from below against the light; then the plain one swimming
                        var game = sim.game;
                        for (int i = 0; i < 300; i++) d.Advance(1);
                        game.player.hurt = 0f;
                        var cr = d.Creatures;
                        float[][] looks = { new[] { 0.5f, 0f, 0.3f, 0.2f }, new[] { 0.2f, 0.55f, 0.7f, 0.6f }, new[] { 0.97f, 1f, 1f, 0.9f } };
                        string[] names = { "plain", "showy", "veil" };
                        void View(string name, Vector3 off, Vector3 at)
                        {
                            d.Frame(0.02f);
                            var M = cr.PlayerMatrix;
                            cam.transform.position = M.MultiplyPoint(off);
                            cam.transform.rotation = Quaternion.LookRotation(M.MultiplyPoint(at) - cam.transform.position, Vector3.up);
                            Save(name);
                        }
                        for (int k = 0; k < looks.Length; k++)
                        {
                            var gg = game.player.gen.g;
                            gg[PondGenome.Grad] = looks[k][0]; gg[PondGenome.Showy] = looks[k][1]; gg[PondGenome.Tail] = looks[k][2]; gg[PondGenome.Fins] = looks[k][3];
                            game.bodyVersion++;
                            cr.restPlayer = true;
                            for (int i = 0; i < 50; i++) { d.Frame(0.05f); yield return null; }
                            float L = PondBody.Length(sim.cfg, game.player.gen);
                            View($"fins_{names[k]}_side", new Vector3(-0.15f * L, 0.08f * L, 1.5f * L), new Vector3(-0.2f * L, 0, 0)); yield return null;
                            View($"fins_{names[k]}_back", new Vector3(-1.4f * L, 0.7f * L, 0.8f * L), new Vector3(-0.25f * L, 0, 0)); yield return null;
                            View($"fins_{names[k]}_below", new Vector3(-0.2f * L, -0.9f * L, 0.9f * L), new Vector3(-0.3f * L, 0.05f * L, 0)); yield return null;
                        }
                        cr.restPlayer = false;
                        for (int k = 0; k < 2; k++)
                        {
                            for (int i = 0; i < 7; i++) { d.Frame(0.05f); yield return null; }
                            float L = PondBody.Length(sim.cfg, game.player.gen);
                            View($"fins_swim_{k}", new Vector3(-0.3f * L, 1.3f * L, 0.5f * L), new Vector3(-0.3f * L, 0, 0)); yield return null;
                        }
                        yield break;
                    }

                    if (Arg("-pondSet") == "showy")
                    {
                        // the colour gradient and a male's veil fins, on the player's body in the studio (drawn as a male)
                        var game = sim.game;
                        for (int i = 0; i < 300; i++) d.Advance(1);
                        game.player.hurt = 0f; game.dna = 5000; game.BeginVisit();
                        foreach (int t in new[] { 0, 0, 1, 1, 5, 5 }) game.Raise(t);
                        d.OpenStudio();
                        for (int i = 0; i < 30; i++) { d.Frame(0.05f); yield return null; }
                        float[][] looks = { new[] { 0.5f, 0f }, new[] { 0.3f, 0.4f }, new[] { 0.05f, 0.75f }, new[] { 0.97f, 1f } };
                        string[] names = { "plain", "some", "showy", "complement" };
                        for (int k = 0; k < looks.Length; k++)
                        {
                            game.player.gen.g[PondGenome.Grad] = looks[k][0]; game.player.gen.g[PondGenome.Showy] = looks[k][1];
                            game.bodyVersion++;
                            for (int i = 0; i < 50; i++) { d.Frame(0.05f); yield return null; }
                            Debug.Log($"[PondShots] showy_{names[k]}: grad {looks[k][0]} showy {looks[k][1]} appeal {game.player.gen.Appeal:0.00}");
                            d.Frame(0.02f); Save("showy_" + names[k]); yield return null;
                        }
                        yield break;
                    }

                    if (Arg("-pondSet") == "escape")
                    {
                        // the way out (run with -pondSurvival 1 -pondDayTicks 100000): a body with legs, thick skin and lungs,
                        // the high-water plankton and sea visitors by the bank, then the walk up the sand to the sea
                        var game = sim.game; int P = Mathf.Max(2, sim.cfg.tidePeriod);
                        for (int i = 0; i < 300; i++) d.Advance(1);
                        game.started = sim.tick - 3 * P;                  // as if three tides were survived: the escape traits unlock
                        // to just before high water (the visitors are in), then the body (bought now: a death on the way resets it)
                        long to = (P - sim.tick % P) % P - P / 40; if (to < 0) to += P;
                        d.Advance((int)to);
                        for (int i = 0; i < 400 && !game.Alive; i++) d.Advance(1);
                        game.dna = 5000; game.BeginVisit();
                        foreach (int t in new[] { 7, 7, 7, 7, 7, 8, 8, 8, 8, 8, 9, 9, 9, 9, 9, 0, 0, 1, 1, 2 }) game.Raise(t);
                        Debug.Log($"[PondShots] escape levels {string.Join("", game.level)} legs {game.Legs:0.0} skin {game.Skin:0.0} lungs {game.Lungs:0.0} deaths {game.deaths}");
                        void Hold(float thrust, float pitch)
                        {
                            if (!game.Alive) return;
                            game.input.yaw = Mathf.PI / 2; game.input.pitch = pitch; game.input.thrust = thrust; game.input.bite = false;
                        }
                        if (game.Alive)
                        {
                            var pc = game.player; float z = W / PondBody.Scale * 0.5f, x = sim.world.bankX0 - 0.1f;
                            pc.pos = new V3(x, Mathf.Max(sim.world.FloorY(x, z) + 0.04f, sim.world.water - 0.06f), z); pc.yaw = Mathf.PI / 2;
                        }
                        for (int i = 0; i < 40; i++) { Hold(0f, 0f); d.SetAim(90f, 15f); d.Frame(0.05f); yield return null; }
                        int plank = 0, sea = 0; foreach (var m in sim.meat) if (m.plankton) plank++;
                        foreach (var c0 in sim.creatures) if (c0.visitor) sea++;
                        Debug.Log($"[PondShots] high water {sim.world.water:0.000}: plankton {plank}, sea visitors {sea}");
                        d.Frame(0.02f); Save("escape_highwater"); yield return null;
                        d.OpenStudio();
                        for (int i = 0; i < 40; i++) { d.Frame(0.05f); yield return null; }
                        d.Frame(0.02f); Save("escape_studio"); yield return null;
                        d.CloseStudio();
                        for (int i = 0; i < 20; i++) { d.Frame(0.05f); yield return null; }
                        // the walk: east, up the bank, a shot when the sand is reached and every ~1.5 s after
                        int shot = 0;
                        for (int i = 0; i < 2400 && shot < 8 && game.Alive && !game.won; i++)
                        {
                            Hold(1f, 0.3f); d.SetAim(90f, game.Alive && game.player.pos.x > sim.cfg.width - 0.45f ? 4f : 18f); d.Frame(0.05f); yield return null;
                            var pc = game.player;
                            if (pc.dry > 0 && (shot == 0 || pc.dry % 60 == 0))
                            {
                                Debug.Log($"[PondShots] escape_{shot}: x {pc.pos.x:0.000} of {sim.cfg.width:0.0} dry {pc.dry} breath {game.breath:0.00} moisture {game.moisture:0.00} health {pc.health / pc.maxH:0.00}");
                                d.Frame(0.02f); Save("escape_walk" + shot); shot++; yield return null;
                            }
                        }
                        Debug.Log($"[PondShots] escape end: won {game.won} alive {game.Alive}");
                        yield break;
                    }

                    if (Arg("-pondSet") == "diagram" || Arg("-pondSet") == "diagramplay")
                    {
                        // the diagram view (M): the whole pool as drawn by default (senses + trails), each overlay on
                        // its own, a hunter's senses, then (the game) high and low water. Trails need frames drawn
                        // while the sim runs: step a few ticks, draw, repeat
                        var dg = d.Diagram;
                        d.SetDiagram(true);
                        void Run(int ticks) { for (int i = 0; i < ticks; i += 6) { d.Advance(6); dg.SampleTrails(); } }
                        // (every Frame queues its draws for the next render: only one Frame before each Save)
                        void Set(bool se, bool cu, bool ca, bool tr) { dg.senses = se; dg.current = cu; dg.sediment = ca; dg.trails = tr; }
                        Run(200);
                        if (sim.game != null) for (int i = 0; i < 400 && !sim.game.Alive; i++) d.Advance(1);
                        Set(true, false, false, false); d.Frame(0.02f); Save("dg_default"); yield return null;
                        Set(false, false, false, false); d.Frame(0.02f); Save("dg_plain"); yield return null;
                        // a meat eater that is after something, if there is one
                        Creature hunter = null; float hs = -1;
                        foreach (var hc in sim.creatures)
                        {
                            float hsc = hc.gen.MeatGain + (hc.otherT != null ? 1f : 0f) + hc.grown * 0.3f;
                            if (!hc.player && hsc > hs) { hs = hsc; hunter = hc; }
                        }
                        if (hunter != null && !d.IsSurvival) dg.focusId = hunter.id;
                        Set(true, false, false, false); d.Frame(0.02f); Save("dg_senses"); yield return null;
                        dg.focusId = -1;
                        Set(false, true, false, false); d.Frame(0.02f); Save("dg_current"); yield return null;
                        Set(false, false, true, false); d.Frame(0.02f); Save("dg_calcium"); yield return null;
                        Set(false, false, false, true); Run(600); d.Frame(0.02f); Save("dg_trails"); yield return null;
                        // the legend's toggles: leaves and depth bands off, time sped up (the chip lit)
                        Set(true, false, false, false);
                        dg.show[PondDiagram.FLeaves] = false; dg.show[PondDiagram.FDepth] = false; d.speedIndex = 5; dg.dragTick = 2;
                        d.Frame(0.02f); Save("dg_toggles"); yield return null;
                        dg.show[PondDiagram.FLeaves] = true; dg.show[PondDiagram.FDepth] = true; d.speedIndex = 0; dg.dragTick = -1;
                        if (sim.cfg.TideOn)
                        {
                            Set(true, false, false, false);
                            // on to high water, then low
                            long per = sim.cfg.tidePeriod;
                            for (int k = 0; k < 2; k++)
                            {
                                float target = k == 0 ? 0f : 0.5f;            // (TidePhase: 0 high water, 0.5 low)
                                int n = (int)((((target - sim.world.TidePhase(sim.tick)) % 1f + 1f) % 1f) * per);
                                d.Advance(Mathf.Max(0, n - 120)); Run(120);
                                if (sim.game != null) for (int i = 0; i < 400 && !sim.game.Alive; i++) d.Advance(1);
                                d.Frame(0.02f);
                                Save(k == 0 ? "dg_high" : "dg_low"); yield return null;
                            }
                        }
                        Debug.Log("[PondShots] diagram end");
                        yield break;
                    }

                    if (Arg("-pondSet") == "look")
                    {
                        // the look under water (fog, light shafts, corals, swaying plants), as a swimmer sees it: low over
                        // the bed in open water looking toward the sun, away from it and across; a plant twice a second
                        // apart (the sway); up at the surface; the whole pool from above
                        float Sc = PondBody.Scale;
                        // a free camera point (sim metres): open water, off the floor, out of the rocks, under the surface
                        bool FreeAt(V3 q)
                        {
                            if (q.x < 0.15f || q.z < 0.15f || q.x > sim.cfg.width - 0.15f || q.z > sim.cfg.width - 0.15f) return false;
                            if (q.y < sim.world.FloorY(q.x, q.z) + 0.04f || q.y > sim.world.water - 0.05f) return false;
                            foreach (var rk in sim.world.rocks)
                            {
                                float dx = q.x - rk.x, dz = q.z - rk.z;
                                if (dx * dx + dz * dz < 1.5f * 1.5f * rk.r * rk.r && q.y < sim.world.SandY(rk.x, rk.z) + rk.h * 1.25f + 0.05f) return false;
                            }
                            return true;
                        }
                        // how far one can see from q along a heading (sim metres, up to 2)
                        float Reach(V3 q, float yawR, float pitchR)
                        {
                            var dv = new V3(Mathf.Sin(yawR) * Mathf.Cos(pitchR), Mathf.Sin(pitchR), Mathf.Cos(yawR) * Mathf.Cos(pitchR));
                            for (float d0 = 0.05f; d0 <= 2f; d0 += 0.05f) if (!FreeAt(q + dv * d0) && (q + dv * d0).y < sim.world.water - 0.05f) return d0;
                            return 2f;
                        }
                        void Shot(V3 camP, float yawDeg, float pitchDeg, string name)
                        {
                            // the rig orbits a target: put it 1 m ahead
                            float yr = yawDeg * Mathf.Deg2Rad, pr = -pitchDeg * Mathf.Deg2Rad;
                            var dv = new Vector3(Mathf.Sin(yr) * Mathf.Cos(pr), Mathf.Sin(pr), Mathf.Cos(yr) * Mathf.Cos(pr));
                            var cpw = new Vector3(camP.x, camP.y, camP.z) * Sc;
                            rig.follow = null; rig.target = cpw + dv * 10f; rig.yaw = yawDeg; rig.pitch = pitchDeg; rig.dist = 10f; rig.Apply();
                        }
                        float sunYaw = SunYaw() + 180f;                     // the rig's sun-behind yaw, turned to face the sun
                        var lrng = new System.Random(7);
                        V3 spot = default; float spotR = -1;
                        for (int k = 0; k < 400; k++)
                        {
                            var q = new V3((float)lrng.NextDouble() * sim.cfg.width, 0, (float)lrng.NextDouble() * sim.cfg.width);
                            q.y = sim.world.FloorY(q.x, q.z) + 0.1f;
                            if (!FreeAt(q)) continue;
                            float r = Mathf.Min(Reach(q, sunYaw * Mathf.Deg2Rad, 0), Reach(q, (sunYaw + 180) * Mathf.Deg2Rad, 0)) + 0.3f * Reach(q, (sunYaw + 90) * Mathf.Deg2Rad, 0);
                            if (r > spotR) { spotR = r; spot = q; }
                        }
                        Debug.Log($"[PondShots] look spot {spot.x:0.00},{spot.y:0.00},{spot.z:0.00} reach {spotR:0.00}");
                        Shot(spot, sunYaw, -8f, "vista_sun"); d.Frame(0.02f); Save("vista_sun"); yield return null;
                        Shot(spot, sunYaw + 180f, 4f, "vista_away"); d.Frame(0.02f); Save("vista_away"); yield return null;
                        Shot(spot, sunYaw + 90f, 0f, "vista_side"); d.Frame(0.02f); Save("vista_side"); yield return null;
                        // a plant with open water round it, side-lit
                        Plant gp = null; V3 gcam = default; float gyaw = 0;
                        foreach (var p0 in sim.plants)
                        {
                            if (p0.leaves.Count < 2 || (gp != null && p0.leaves.Count <= gp.leaves.Count)) continue;
                            for (int k = 0; k < 8; k++)
                            {
                                float yd = sunYaw + 70f + k * 45f, dd = Mathf.Max(0.35f, p0.height * 1.3f);
                                var tgt = new V3(p0.root.x, p0.root.y + p0.height * 0.5f, p0.root.z);
                                var cq = tgt - new V3(Mathf.Sin(yd * Mathf.Deg2Rad), 0, Mathf.Cos(yd * Mathf.Deg2Rad)) * dd;
                                if (!FreeAt(cq) || Reach(cq, yd * Mathf.Deg2Rad, 0) < dd * 0.6f) continue;
                                gp = p0; gcam = cq; gyaw = yd; break;
                            }
                        }
                        if (gp != null)
                            for (int f = 0; f < 2; f++)
                            {
                                Shot(gcam, gyaw, 3f, "garden"); d.Frame(0.02f); Save("garden_" + f); yield return null;
                                d.Advance(56);                  // ~2.8 s of sim time: half a surge apart
                            }
                        // near the bed among the corals: low, looking across
                        Shot(new V3(spot.x, spot.y - 0.04f, spot.z), sunYaw + 135f, 10f, "bed"); d.Frame(0.02f); Save("bed"); yield return null;
                        Shot(spot, sunYaw + 20f, -50f, "look_up"); d.Frame(0.02f); Save("look_up"); yield return null;
                        Pose(new Vector3(W * 0.5f, 0, W * 0.5f), 0f, 58f, W * 1.05f); d.Frame(0.02f); Save("pool_above"); yield return null;
                        yield break;
                    }

                    if (Arg("-pondSet") == "tide")
                    {
                        // the tide (run with -pondSurvival 1 and a long day, e.g. -pondDayTicks 100000, so both are lit):
                        // at the next high water and the low after it, the whole pool from above and the bank from the pool
                        int P = Mathf.Max(2, sim.cfg.tidePeriod);
                        Plant tidePlant = null;
                        d.Advance((int)((P - sim.tick % P) % P));
                        for (int ph = 0; ph < 2; ph++)
                        {
                            string tn = ph == 0 ? "high" : "low";
                            Debug.Log($"[PondShots] {tn} water {sim.world.water:0.000} at tick {sim.tick}: {sim.creatures.Count} creatures");
                            Pose(new Vector3(W * 0.5f, 0, W * 0.5f), 0f, 62f, W * 1.1f);
                            d.Frame(0.02f); Save("tide_" + tn + "_pool"); yield return null;
                            rig.follow = null; rig.target = new Vector3(sim.world.bankX0 * PondBody.Scale, sim.world.water * PondBody.Scale, W * 0.5f);
                            rig.yaw = 90f; rig.pitch = 28f; rig.dist = W * 0.45f; rig.Apply();
                            d.Frame(0.02f); Save("tide_" + tn + "_bank"); yield return null;
                            if (tidePlant == null) { foreach (var p0 in sim.plants) if (p0.root.y < 0.12f && p0.height > 0.3f && (tidePlant == null || p0.leaves.Count > tidePlant.leaves.Count)) tidePlant = p0; }
                            if (tidePlant != null)
                            {
                                var pm = new Vector3(tidePlant.root.x, tidePlant.root.y + 0.15f, tidePlant.root.z) * PondBody.Scale;
                                Pose(pm, 0f, 8f, 5f); d.Frame(0.02f); Save("tide_" + tn + "_plant"); yield return null;
                            }
                            if (ph == 0) d.Advance(P / 2);
                        }
                        yield break;
                    }

                    Pose(new Vector3(W * 0.5f, 0, W * 0.5f), 0f, 58f, W * 1.05f);
                    d.Frame(0.02f); Save("pool_day"); yield return null;

                    var c = Busiest();
                    var cp = c != null ? new Vector3(c.pos.x, c.pos.y, c.pos.z) * PondBody.Scale : new Vector3(W * 0.5f, 2f, W * 0.5f);
                    Pose(cp, 10f, 62f, 12f);
                    d.Frame(0.02f); Save("crowd_day"); yield return null;

                    if (c != null)
                    {
                        float cd = Mathf.Max(3f, c.len * PondBody.Scale * 5f);
                        float cy = ClearYaw(cp, SunYaw() + 30f, 14f, cd, true);
                        if (!float.IsNaN(cy)) { Pose(cp, 0f, 14f, cd); rig.yaw = cy; rig.Apply(); d.Frame(0.02f); Save("creature_close"); yield return null; }
                    }

                    if (c != null && Arg("-pondDiag") == "1")
                    {
                        Pose(cp, 30f, 14f, Mathf.Max(3f, c.len * PondBody.Scale * 5f));
                        d.Frame(0.02f);
                        Debug.Log($"[PondShots] diag cam y {cam.transform.position.y:0.00} fog {RenderSettings.fog} {RenderSettings.fogMode} {RenderSettings.fogStartDistance}-{RenderSettings.fogEndDistance} col {RenderSettings.fogColor} sun {d.Lighting.sun.intensity:0.00} {d.Lighting.sun.color} amb {RenderSettings.ambientLight} clear {cam.clearFlags}");
                        d.Lighting.sun.enabled = false; Save("diag_nosun"); d.Lighting.sun.enabled = true; yield return null;
                        d.Scenery.GroundMaterial.DisableKeyword("_EVO_GROUND"); d.Frame(0.02f); Save("diag_nogroundkw"); yield return null;
                        d.Scenery.GroundMaterial.EnableKeyword("_EVO_GROUND");
                        d.Scenery.drawFloor = false; d.Frame(0.02f); Save("diag_nofloor"); yield return null;
                        d.Scenery.drawFloor = true;
                    }
                    // a tadpole from above and behind, three moments apart: the wave runs sideways down it, so look down on it
                    Creature sw = null; float best = -1, swYaw = 0;
                    foreach (var x in sim.creatures)
                    {
                        float sc = x.speed / Mathf.Max(0.005f, x.len) + (x.grown > 0.9f ? 1f : 0f);
                        if (sc <= best) continue;
                        var xp = new Vector3(x.pos.x, x.pos.y, x.pos.z) * PondBody.Scale;
                        float side = x.yaw * Mathf.Rad2Deg + 90f, dd = Mathf.Max(2.2f, x.len * PondBody.Scale * 3.2f);
                        if (Clear(xp, side, 50f, dd, true)) { best = sc; sw = x; swYaw = side; }
                        else if (Clear(xp, side + 180f, 50f, dd, true)) { best = sc; sw = x; swYaw = side + 180f; }
                    }
                    if (sw != null)
                    {
                        var sp = new Vector3(sw.pos.x, sw.pos.y, sw.pos.z) * PondBody.Scale;
                        Debug.Log($"[PondShots] swim subject {sw.id} pos {sw.pos.x:0.00},{sw.pos.y:0.00},{sw.pos.z:0.00} len {sw.len:0.000} yaw {swYaw:0}");
                        for (int f = 0; f < 3; f++)
                        {
                            rig.follow = null; rig.target = sp; rig.yaw = swYaw; rig.pitch = 50f;
                            rig.dist = Mathf.Max(2.2f, sw.len * PondBody.Scale * 3.2f); rig.Apply();
                            d.Frame(0.11f); Save("swim_" + f); yield return null;
                        }
                    }
                    // the rock rim: from over the water, and from under it
                    Pose(new Vector3(W * 0.5f, sim.cfg.depth * PondBody.Scale, 4f), 0f, 35f, 22f);
                    rig.yaw = 180f; rig.Apply();
                    d.Frame(0.02f); Save("rim_above"); yield return null;
                    Pose(new Vector3(W * 0.5f, sim.cfg.depth * 0.5f * PondBody.Scale, 8f), 0f, 6f, 9f);
                    rig.yaw = 180f; rig.Apply();
                    d.Frame(0.02f); Save("rim_under"); yield return null;

                    var p = Fullest();
                    if (p != null)
                    {
                        var pp = new Vector3(p.root.x, sim.cfg.depth * 0.35f, p.root.z) * PondBody.Scale;
                        Pose(pp, 60f, 12f, 9f);
                        d.Frame(0.02f); Save("plant"); yield return null;
                    }

                    // midnight: three quarters into the day
                    d.Advance(day / 2);
                    Pose(new Vector3(W * 0.5f, 0, W * 0.5f), 0f, 58f, W * 1.05f);
                    d.Frame(0.02f); yield return null;
                    d.Frame(0.02f); Save("pool_night"); yield return null;
                    c = Busiest();
                    if (c != null)
                    {
                        Pose(new Vector3(c.pos.x, c.pos.y, c.pos.z) * PondBody.Scale, 30f, 14f, Mathf.Max(3f, c.len * PondBody.Scale * 5f));
                        d.Frame(0.02f); Save("crowd_night"); yield return null;
                    }
                }
                var all = All();
                void Tick()
                {
                    try { if (all.MoveNext()) return; Debug.Log($"[PondShots] done: {shot} stills in {outDir}"); }
                    catch (Exception e) { Debug.LogError($"[PondShots] failed: {e}"); code = 1; }
                    EditorApplication.update -= Tick;
                    d.StopPool();
                    EditorApplication.Exit(code);
                }
                EditorApplication.update += Tick;
                return;
            }
            catch (Exception e)
            {
                Debug.LogError($"[PondShots] failed: {e}");
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
