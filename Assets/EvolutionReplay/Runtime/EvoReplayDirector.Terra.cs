using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play, zoomed out over the planet (the overview): the world tools. Disasters: raise a volcano, call
    /// down an asteroid, split the ground with a fissure. Shaping: lay a river from a spring and steer it, paint mountain
    /// ranges, and the usual terrain brushes (raise, lower, smooth, flatten). Each shows on the globe where it will act
    /// and how far it reaches (EvoToolOverlay) before you click; the sim does the work (SimRun.Terra) and the ground is
    /// redrawn at once (EvoWorld.Terra), the water finding its new course a moment later.
    /// The palette sits above the timeline; Esc lets go of a tool (or of the fissure / river being drawn).</summary>
    public sealed partial class EvoReplayDirector
    {
        [Header("World tools")]
        public Shader toolOverlayShader;          // Evolution/ToolOverlay (the tools' marks on the ground)

        enum Tool { None, Volcano, Asteroid, Fissure, River, Mountains, Terrain }
        Tool tool;
        EvoToolOverlay overlay;
        bool overlayTried;

        // the brushes (mountains, terrain)
        float brushR = 22f, brushStrength = 0.5f;
        SimRun.TerraBrush terrainBrush = SimRun.TerraBrush.Raise;
        bool stroke; double flattenTo;
        // the asteroid
        int asteroidSize = 1;
        static readonly float[] AsteroidR = { 9f, 18f, 32f };
        static readonly string[] AsteroidName = { "Small", "Medium", "Large" };
        // the fissure: where it starts, once clicked
        Vector3? fissureA;
        const float FissureMax = 220f, FissureW = 2.6f;
        // the river being drawn: from its spring, a point every RiverStep metres
        readonly List<Vector3> riverPts = new List<Vector3>();
        bool riverSteer;
        const float RiverStep = 1.5f, RiverSpeed = 70f;
        const int RiverMaxPts = 1400;
        // under the pointer
        bool pointerOk; Vector3 pointer;
        // what the sim changed (cells), and where to redraw
        readonly List<int> terraCells = new List<int>();
        readonly List<Vector4> terraSpheres = new List<Vector4>();
        int terraSeen = -1;
        // asteroids on their way down, and the impacts' flash and shock wave
        sealed class Strike { public Vector3 at, from; public float r, t, after = -1f; public bool landed; }
        readonly List<Strike> strikes = new List<Strike>();
        const float StrikeFlight = 2.4f, StrikeAfter = 3f;
        // labels on the marks (drawn in OnGUI)
        readonly List<(Vector3 p, string text, Color col)> toolLabels = new List<(Vector3, string, Color)>();
        Rect toolsRect, toolOptsRect, toolsButtonRect;
        bool toolsOpen;                 // the world tools' menu, opened and closed by its round button (bottom right)
        float toolsAnim;                // 0 closed .. 1 open, eased (the card slides and fades in)
        /// <summary>Stills (EvoTerraShots): the size the tools' GUI lays itself out for, instead of the screen's.</summary>
        public static Vector2? shotScreen;
        static float SW => shotScreen?.x ?? Screen.width;
        static float SH => shotScreen?.y ?? Screen.height;

        // the marks' colours
        static readonly Color CraterCol = new Color(0.95f, 0.22f, 0.16f), BlastCol = new Color(1f, 0.55f, 0.12f), FireCol = new Color(1f, 0.85f, 0.25f),
                              LavaCol = new Color(1f, 0.38f, 0.1f), RiverCol = new Color(0.3f, 0.72f, 1f), BrushCol = new Color(0.95f, 0.97f, 1f);

        /// <summary>The menu's button shows on a live planet while watching (not playing an animal), at any height.</summary>
        bool ToolsButtonShown => liveRun != null && data != null && data.IsPlanet && !possess.Active && !liveView && !NoGraphicsNow
                                 && rig != null && showUI && !story.active && !OnlineOpen;
        bool ToolsShown => ToolsButtonShown && toolsOpen;

        // the menu's layout: a round button in the bottom right, just above the timeline; open, the palette stands on it
        // and the chosen tool's card beside the palette
        const float ToolsBtnD = 54f, ToolsPalW = 336f, ToolsPalH = 140f, ToolsOptsW = 620f;
        Rect ToolsButtonRectAt => new Rect(SW - Margin - ToolsBtnD, SH - TimelineH - 2 * Margin - ToolsBtnD, ToolsBtnD, ToolsBtnD);
        /// <summary>How much of the right edge above the timeline the button (and the open menu) takes, so the species
        /// legend stops short of it.</summary>
        float ToolsReserve => !ToolsButtonShown ? 0f : ToolsBtnD + 12f + (toolsAnim > 0f ? ToolsPalH + 10f : 0f);
        bool ToolActive => ToolsShown && tool != Tool.None;

        const float CloudFadeTool = 0.2f;
        float cloudFade = 1f, cloudFadeSet = -1f;

        /// <summary>The cloud deck's opacity, as a share of its own (1: as it is).</summary>
        public void SetCloudFade(float f)
        {
            if (cloudMat == null || Mathf.Abs(f - cloudFadeSet) < 0.002f) return;
            cloudFadeSet = f;
            cloudMat.SetFloat("_Opacity", cloudOpacity * f);
        }

        Color BrushColour => tool == Tool.Mountains ? new Color(0.82f, 0.74f, 1f) : terrainBrush switch
        {
            SimRun.TerraBrush.Raise => new Color(0.55f, 1f, 0.55f), SimRun.TerraBrush.Lower => new Color(1f, 0.7f, 0.45f),
            SimRun.TerraBrush.Smooth => new Color(0.5f, 0.95f, 0.95f), _ => new Color(1f, 0.95f, 0.5f),
        };

        // ------------------------------------------------------------ per frame
        /// <summary>Each frame (live, watching), before the camera moves: the tool's input, the asteroids in flight, the
        /// marks on the ground, and the ground redrawn where the sim changed it.</summary>
        void TerraUpdate(float dt)
        {
            if (liveRun == null || !data.IsPlanet) return;
            float rdt = Time.unscaledDeltaTime;
            bool active = ToolActive;
            // the cloud deck thins while a tool is in hand, so the ground it aims at shows through
            cloudFade = Mathf.MoveTowards(cloudFade, active ? CloudFadeTool : 1f, rdt * 2.5f);
            SetCloudFade(cloudFade);
            bool overUI = MouseOverUI();
            rig.toolMouse = active && !overUI;
            if (!active) { EndStroke(); riverSteer = false; }
            var mouse = Mouse.current; var kb = Keyboard.current;
            pointerOk = false;
            if (active && mouse != null && cam != null && !overUI)
                pointerOk = world.RayToSurface(cam.ScreenPointToRay(mouse.position.ReadValue()), out pointer, rig.MaxDistance + data.planet.R * 3f);
            if (active && kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (fissureA.HasValue) fissureA = null;
                else if (riverPts.Count > 0) { riverPts.Clear(); riverSteer = false; }
                else tool = Tool.None;
            }
            if (active && mouse != null) ToolInput(mouse, overUI, rdt);
            UpdateStrikes(rdt);
            TakeTerraChanges();
            DrawToolMarks();
        }

        void ToolInput(Mouse mouse, bool overUI, float dt)
        {
            bool press = mouse.leftButton.wasPressedThisFrame && !overUI, held = mouse.leftButton.isPressed;
            switch (tool)
            {
                case Tool.Volcano:
                    if (press && pointerOk)
                    {
                        var s = ToSimP(pointer);
                        if (liveRun.AddVolcano(s.x, s.y, s.z, out string why)) Notify("A volcano bursts out of the ground");
                        else Notify(why);
                    }
                    break;
                case Tool.Asteroid:
                    if (press && pointerOk) Launch(pointer, AsteroidR[asteroidSize]);
                    break;
                case Tool.Fissure:
                    if (press && pointerOk)
                    {
                        if (!fissureA.HasValue) fissureA = pointer;
                        else
                        {
                            var b = FissureEnd(fissureA.Value, pointer);
                            if (Arc(fissureA.Value, b) < 6f) { Notify("Drag the crack out further"); break; }
                            var sa = ToSimP(fissureA.Value); var sb = ToSimP(b);
                            liveRun.Fissure(sa.x, sa.y, sa.z, sb.x, sb.y, sb.z, FissureW);
                            Notify("The ground splits open");
                            fissureA = null;
                        }
                    }
                    break;
                case Tool.River:
                    if (press && pointerOk)
                    {
                        if (riverPts.Count == 0)
                        {
                            if (world.StillDistance(pointer) > 0f) { Notify("A river rises on land: pick a spot out of the water"); break; }
                            riverPts.Add(pointer.normalized * data.planet.R);
                        }
                        riverSteer = true;
                    }
                    if (!held) riverSteer = false;
                    if (riverSteer && pointerOk) SteerRiver(pointer, dt);
                    break;
                case Tool.Mountains:
                case Tool.Terrain:
                    if (press && pointerOk)
                    {
                        stroke = true; liveRun.TerraHold = true;
                        var s0 = ToSimP(pointer);
                        flattenTo = liveRun.GroundAt(s0.x, s0.y, s0.z);
                    }
                    if (stroke && !held) EndStroke();
                    if (stroke && pointerOk) Dab(dt);
                    break;
            }
        }

        void EndStroke()
        {
            if (!stroke) return;
            stroke = false;
            if (liveRun != null) liveRun.TerraHold = false;
        }

        /// <summary>One frame of the brush under the pointer.</summary>
        void Dab(float dt)
        {
            var s = ToSimP(pointer);
            var brush = tool == Tool.Mountains ? SimRun.TerraBrush.Mountain : terrainBrush;
            float k = brushStrength * Mathf.Min(dt, 0.1f);
            double amount = brush switch
            {
                SimRun.TerraBrush.Mountain => 14.0 * k,
                SimRun.TerraBrush.Raise or SimRun.TerraBrush.Lower => 9.0 * k,
                _ => 5.0 * k,                                  // smooth, flatten: how far toward the result this frame
            };
            liveRun.Sculpt(s.x, s.y, s.z, brushR, amount, brush, flattenTo);
        }

        /// <summary>The river's head grows toward the pointer (you steer it), a point every RiverStep metres.</summary>
        void SteerRiver(Vector3 to, float dt)
        {
            float R = data.planet.R;
            var target = to.normalized * R;
            int budget = Mathf.Max(1, Mathf.CeilToInt(RiverSpeed * Mathf.Min(dt, 0.1f) / RiverStep));
            for (int n = 0; n < budget && riverPts.Count < RiverMaxPts; n++)
            {
                var head = riverPts[riverPts.Count - 1];
                var d = Vector3.ProjectOnPlane(target - head, head.normalized);
                if (d.magnitude < RiverStep) break;
                var next = (head + d.normalized * RiverStep).normalized * R;
                if (riverPts.Count > 1 && Vector3.Distance(next, riverPts[riverPts.Count - 2]) < RiverStep * 0.5f) break;   // (doubling back)
                riverPts.Add(next);
                if (world.StillDistance(next) > 0.5f) { riverSteer = false; Notify("The river reaches the water: Make river to let it run"); break; }
            }
        }

        /// <summary>From the river's head, on downhill (steepest descent, keeping some of its heading) until it reaches
        /// standing water, a long way, or a hollow it can't climb out of (then it carves straight on a while).</summary>
        void RiverDownhill()
        {
            if (riverPts.Count == 0) return;
            float R = data.planet.R;
            var head = riverPts[riverPts.Count - 1];
            var heading = riverPts.Count > 1 ? (head - riverPts[riverPts.Count - 2]).normalized : Vector3.zero;
            int stuck = 0;
            for (int n = 0; n < 900 && riverPts.Count < RiverMaxPts; n++)
            {
                if (world.StillDistance(head) > 0.5f) break;
                EvoPlanet.Frame(head, out var east, out var north, out var up);
                float e0 = data.ElevationAt(head), best = float.MaxValue; Vector3 bestDir = Vector3.zero;
                for (int q = 0; q < 16; q++)
                {
                    float a = q / 16f * Mathf.PI * 2f;
                    var dir = east * Mathf.Cos(a) + north * Mathf.Sin(a);
                    if (heading != Vector3.zero && Vector3.Dot(dir, heading) < 0.1f) continue;      // no sharp turns back
                    var probe = (head + dir * 3f).normalized * R;
                    bool revisit = false;                                                            // nor into its own course
                    for (int k = Mathf.Max(0, riverPts.Count - 400); k < riverPts.Count - 6 && !revisit; k++)
                        if ((riverPts[k] - probe).sqrMagnitude < 4f * RiverStep * RiverStep) revisit = true;
                    if (revisit) continue;
                    float e = data.ElevationAt(probe) - (heading != Vector3.zero ? 0.12f * Vector3.Dot(dir, heading) : 0f);
                    if (e < best) { best = e; bestDir = dir; }
                }
                if (bestDir == Vector3.zero) break;
                if (best > e0 - 0.005f)
                {
                    if (++stuck > 25) break;
                    if (heading != Vector3.zero) bestDir = Vector3.ProjectOnPlane(heading, up).normalized;   // a hollow: carve straight on
                }
                else stuck = 0;
                var next = (head + bestDir * RiverStep).normalized * R;
                riverPts.Add(next);
                heading = Vector3.Lerp(heading, bestDir, 0.35f).normalized;
                head = next;
            }
        }

        void MakeRiver()
        {
            if (riverPts.Count < 2) { Notify("Press on land for the spring, then hold and steer"); return; }
            var arr = new double[riverPts.Count * 3];
            for (int i = 0; i < riverPts.Count; i++)
            {
                var s = ToSimP(riverPts[i]);
                arr[i * 3] = s.x; arr[i * 3 + 1] = s.y; arr[i * 3 + 2] = s.z;
            }
            if (liveRun.AddRiver(arr, out string why)) { Notify("A new river carves its valley"); riverPts.Clear(); riverSteer = false; }
            else Notify(why);
        }

        /// <summary>Unity space on the planet to sim space at the sphere's radius.</summary>
        Vector3 ToSimP(Vector3 pU) => EvoPlanet.ToSim(pU.normalized * data.planet.R);

        float Arc(Vector3 a, Vector3 b) => Mathf.Acos(Mathf.Clamp(Vector3.Dot(a.normalized, b.normalized), -1f, 1f)) * data.planet.R;

        /// <summary>The fissure's far end: toward b, no further than FissureMax.</summary>
        Vector3 FissureEnd(Vector3 a, Vector3 b)
        {
            float d = Arc(a, b);
            if (d <= FissureMax) return b;
            return Vector3.Slerp(a.normalized, b.normalized, FissureMax / d) * data.planet.R;
        }

        // ------------------------------------------------------------ asteroids
        void Launch(Vector3 at, float r)
        {
            EvoPlanet.Frame(at, out var east, out var north, out var up);
            float a = Random.value * Mathf.PI * 2f;
            var side = east * Mathf.Cos(a) + north * Mathf.Sin(a);
            var from = at.normalized * (data.planet.R + 650f) + side * 520f;          // in at a slant, from out in space
            strikes.Add(new Strike { at = at.normalized * (data.planet.R + world.WaterOrGroundP(at)), from = from, r = r });
        }

        void UpdateStrikes(float dt)
        {
            for (int i = strikes.Count - 1; i >= 0; i--)
            {
                var s = strikes[i];
                if (!s.landed)
                {
                    s.t += dt;
                    if (s.t >= StrikeFlight)
                    {
                        s.landed = true; s.after = 0f;
                        var p = ToSimP(s.at);
                        int killed = liveRun.Asteroid(p.x, p.y, p.z, s.r);
                        Notify(killed > 0 ? $"Impact! {killed} animals die in the blast" : "Impact!");
                    }
                }
                else
                {
                    s.after += dt;
                    if (s.after >= StrikeAfter) strikes.RemoveAt(i);
                }
            }
        }

        // ------------------------------------------------------------ the ground redrawn
        /// <summary>The cells the sim reshaped: their heights into the viewer's elevation, and the ground redrawn round them.</summary>
        void TakeTerraChanges()
        {
            if (liveRun.TerraVersion == terraSeen) return;
            terraSeen = liveRun.TerraVersion;
            liveRun.TakeTerraChanges(terraCells);
            if (terraCells.Count == 0 || data.elevation == null) return;
            var E = liveRun.water.E; var C = liveRun.water.C; var el = data.elevation;
            terraSpheres.Clear();
            const float SR = 16f;
            foreach (int c in terraCells)
            {
                if (c >= el.Length) continue;
                el[c] = (float)E[c];
                var p = EvoPlanet.ToUnity(new Vector3((float)C[c * 3], (float)C[c * 3 + 1], (float)C[c * 3 + 2]));
                bool inside = false;
                for (int q = terraSpheres.Count - 1; q >= 0 && !inside; q--)
                    if ((p - (Vector3)terraSpheres[q]).sqrMagnitude < SR * SR) inside = true;
                if (!inside) terraSpheres.Add(new Vector4(p.x, p.y, p.z, SR + 2.5f));
            }
            world.LvElevChanged(terraCells);          // the water's level map leans on the ground's height too
            world.Reshape(terraSpheres);
        }

        // ------------------------------------------------------------ the marks
        /// <summary>The marks' drawer, made when first needed (the world tools, the village view).</summary>
        bool EnsureOverlay()
        {
            if (overlay != null) return true;
            if (overlayTried) return false;
            overlayTried = true;
            if (toolOverlayShader == null) toolOverlayShader = Shader.Find("Evolution/ToolOverlay");
            if (toolOverlayShader == null) { Debug.LogWarning("[Evo] Evolution/ToolOverlay shader missing: the world tools draw no marks"); return false; }
            overlay = new EvoToolOverlay(toolOverlayShader, world);
            return true;
        }

        void DrawToolMarks()
        {
            toolLabels.Clear();
            bool any = (ToolActive && pointerOk) || strikes.Count > 0 || (ToolActive && (fissureA.HasValue || riverPts.Count > 0));
            if (!any) return;
            if (!EnsureOverlay()) return;
            var o = overlay;
            o.Begin(cam);
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 5f);
            Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);
            if (ToolActive)
            {
                switch (tool)
                {
                    case Tool.Volcano when pointerOk:
                    {
                        float w = o.Px(pointer, 3f);
                        o.Disc(pointer, 10f, A(LavaCol, 0.45f), A(CraterCol, 0.3f));
                        o.Ring(pointer, 10f, w, A(CraterCol, 0.95f));
                        o.Ring(pointer, 55f, w, A(BlastCol, 0.9f));
                        o.Disc(pointer, 55f, A(BlastCol, 0.0f), A(BlastCol, 0.12f));
                        o.Ring(pointer, 140f, o.Px(pointer, 2f), A(LavaCol, 0.6f * pulse), EvoToolOverlay.Dashed, 10f);
                        Label(pointer, 10f, "crater", CraterCol);
                        Label(pointer, 55f, "cone", BlastCol);
                        Label(pointer, 140f, "lava may reach", LavaCol);
                        break;
                    }
                    case Tool.Asteroid when pointerOk:
                        AsteroidMarks(o, pointer, AsteroidR[asteroidSize], pulse, true);
                        break;
                    case Tool.Fissure:
                    {
                        if (fissureA.HasValue)
                        {
                            var b = pointerOk ? FissureEnd(fissureA.Value, pointer) : fissureA.Value;
                            float w = o.Px(fissureA.Value, 3f);
                            o.Line(fissureA.Value, b, 2f * FissureW + 10f, A(BlastCol, 0.16f), EvoToolOverlay.Band);
                            o.Line(fissureA.Value, b, 2f * FissureW, A(LavaCol, 0.85f));
                            o.LineEdges(fissureA.Value, b, FissureW + 5f, w * 0.8f, A(BlastCol, 0.85f * pulse), EvoToolOverlay.Dashed, 5f);
                            o.Ring(fissureA.Value, 3f, w, A(CraterCol, 0.95f));
                            o.Ring(b, 3f, w, A(CraterCol, 0.95f));
                            float len = Arc(fissureA.Value, b);
                            Label(Vector3.Slerp(fissureA.Value.normalized, b.normalized, 0.5f) * data.planet.R, 0f,
                                  $"{len:0} m{(len >= FissureMax - 0.5f ? " (longest)" : "")}", LavaCol);
                        }
                        else if (pointerOk)
                        {
                            o.Ring(pointer, 3f, o.Px(pointer, 3f), A(CraterCol, 0.95f));
                            o.Ring(pointer, FissureMax, o.Px(pointer, 1.5f), A(BlastCol, 0.35f), EvoToolOverlay.Dashed, 12f);
                            Label(pointer, 3f, "click where the crack starts", LavaCol);
                        }
                        break;
                    }
                    case Tool.River:
                    {
                        if (riverPts.Count > 0)
                        {
                            float w = Mathf.Max(3f, o.Px(riverPts[riverPts.Count - 1], 4f));
                            o.Path(riverPts, 32f, A(RiverCol, 0.1f));                         // the valley it will carve
                            o.Path(riverPts, w, A(RiverCol, 0.95f));
                            o.Ring(riverPts[0], 4f, o.Px(riverPts[0], 3f), A(RiverCol, 1f));
                            Label(riverPts[0], 4f, "spring", RiverCol);
                            var head = riverPts[riverPts.Count - 1];
                            if (pointerOk && !riverSteer) o.Line(head, pointer, o.Px(head, 2f), A(RiverCol, 0.6f), EvoToolOverlay.Dashed, 5f);
                        }
                        if (pointerOk)
                        {
                            o.Ring(pointer, 3f, o.Px(pointer, 2.5f), A(RiverCol, 0.9f * pulse));
                            if (riverPts.Count == 0) Label(pointer, 3f, "press for the spring, hold to steer", RiverCol);
                        }
                        break;
                    }
                    case Tool.Mountains when pointerOk:
                    case Tool.Terrain when pointerOk:
                    {
                        var bc = BrushColour;
                        o.Disc(pointer, brushR, A(bc, stroke ? 0.32f : 0.2f), A(bc, 0f));
                        o.Ring(pointer, brushR, o.Px(pointer, 2.5f), A(bc, 0.95f));
                        o.Ring(pointer, brushR * 0.5f, o.Px(pointer, 1.5f), A(bc, 0.45f), EvoToolOverlay.Dashed, 4f);
                        break;
                    }
                }
            }
            foreach (var s in strikes)
            {
                if (!s.landed)
                {
                    float f = Mathf.Clamp01(s.t / StrikeFlight), e = f * f;
                    AsteroidMarks(o, s.at, s.r, 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 14f), false);
                    var head = Vector3.Lerp(s.from, s.at, e);
                    var back = Vector3.Lerp(s.from, s.at, Mathf.Max(0f, e - 0.22f));
                    float hs = Mathf.Max(2.5f, s.r * 0.22f) * (0.8f + 0.4f * f);
                    o.Streak(head, back, hs * 0.9f, hs * 0.1f, new Color(1f, 0.75f, 0.35f, 0.85f), new Color(1f, 0.4f, 0.1f, 0f));
                    o.GlowAt(head, hs * 3.5f, new Color(1f, 0.55f, 0.2f, 0.55f));
                    o.GlowAt(head, hs * 1.3f, new Color(1f, 0.97f, 0.85f, 1f));
                }
                else
                {
                    float u = Mathf.Clamp01(s.after / StrikeAfter);
                    float flash = Mathf.Exp(-s.after * 2.2f);
                    o.Disc(s.at, s.r * 3.2f, new Color(1f, 0.95f, 0.8f, 0.9f * flash), new Color(1f, 0.5f, 0.15f, 0f));
                    o.GlowAt(s.at + s.at.normalized * s.r, s.r * 4f * (0.6f + flash), new Color(1f, 0.85f, 0.55f, 0.9f * flash));
                    float sr = Mathf.Lerp(s.r, s.r * 6f, Mathf.Sqrt(u));
                    o.Ring(s.at, sr, Mathf.Max(o.Px(s.at, 4f), s.r * 0.35f * (1f - u)), new Color(1f, 0.9f, 0.75f, 0.85f * (1f - u)));
                    o.Ring(s.at, sr * 0.8f, o.Px(s.at, 2f), new Color(1f, 0.6f, 0.3f, 0.5f * (1f - u)));
                }
            }
            o.Draw();
        }

        void AsteroidMarks(EvoToolOverlay o, Vector3 at, float r, float pulse, bool labels)
        {
            Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);
            float w = o.Px(at, 3f);
            o.Disc(at, r, A(CraterCol, 0.4f), A(CraterCol, 0.22f));
            o.Ring(at, r, w, A(CraterCol, 0.95f));
            o.Disc(at, 2f * r, A(BlastCol, 0f), A(BlastCol, 0.16f));
            o.Ring(at, 2f * r, w, A(BlastCol, 0.95f));
            o.Ring(at, 3.2f * r, o.Px(at, 2f), A(FireCol, 0.8f * pulse), EvoToolOverlay.Dashed, 8f);
            if (!labels) return;
            Label(at, r, $"crater {2 * r:0} m", CraterCol);
            Label(at, 2f * r, "blast: nothing survives", BlastCol);
            Label(at, 3.2f * r, "fireball: fires start", FireCol);
        }

        /// <summary>A label at the north edge of a ring round p (r = 0: at p).</summary>
        void Label(Vector3 p, float r, string text, Color col)
        {
            EvoPlanet.Frame(p, out _, out var north, out _);
            var q = r > 0f ? (p.normalized * data.planet.R + north * r) : p;
            toolLabels.Add((q.normalized * (data.planet.R + world.WaterOrGroundP(q) + 1f), text, col));
        }

        // ------------------------------------------------------------ the palette
        static readonly (Tool tool, string name)[] Disasters = { (Tool.Volcano, "Volcano"), (Tool.Asteroid, "Asteroid"), (Tool.Fissure, "Fissure") };
        static readonly (Tool tool, string name)[] Shapers = { (Tool.River, "River"), (Tool.Mountains, "Mountains"), (Tool.Terrain, "Terrain") };

        /// <summary>The tool palette above the timeline, the chosen tool's options above it, and the marks' labels.</summary>
        void TerraGUI()
        {
            toolsRect = toolOptsRect = toolsButtonRect = Rect.zero;
            if (!ToolsButtonShown) { if (toolsOpen) CloseTools(); toolsAnim = 0f; return; }
            if (Event.current.type == EventType.Repaint)
                toolsAnim = Mathf.MoveTowards(toolsAnim, toolsOpen ? 1f : 0f, Time.unscaledDeltaTime * 7f);

            var br = ToolsButtonRectAt;
            toolsButtonRect = br;
            float e = 1f - (1f - toolsAnim) * (1f - toolsAnim);
            if (ToolsButton(br, e))
            {
                if (toolsOpen) CloseTools(); else toolsOpen = true;
            }
            if (toolsAnim <= 0.001f) return;

            // the menu: the palette standing on the button, rising into place as it fades in
            var oldCol = GUI.color; GUI.color = new Color(oldCol.r, oldCol.g, oldCol.b, oldCol.a * e);
            const float pad = 14f, gap = 6f, bh = 30f;
            const float w = ToolsPalW;
            LabelsGUI();
            float bw = (w - 2 * pad - 2 * gap) / 3f;
            var r = new Rect(br.xMax - w, br.y - 10f - ToolsPalH + 10f * (1f - e), w, ToolsPalH);
            toolsRect = r;
            EvoUI.Card(r);
            float x = r.x + pad, y = r.y + 12;
            GUI.Label(new Rect(x, y, w - 2 * pad, 16), "DISASTERS", EvoUI.small);
            y += 20;
            foreach (var (t, name) in Disasters) { ToolChip(new Rect(x, y, bw, bh), t, name); x += bw + gap; }
            x = r.x + pad; y += bh + 12;
            GUI.Label(new Rect(x, y, w - 2 * pad, 16), "SHAPE THE LAND", EvoUI.small);
            y += 20;
            foreach (var (t, name) in Shapers) { ToolChip(new Rect(x, y, bw, bh), t, name); x += bw + gap; }
            // the chosen tool's card, to the palette's left, sitting on the same line
            if (tool != Tool.None) ToolOptions(new Rect(r.x - 8f - ToolsOptsW, r.yMax, ToolsOptsW, 0));
            GUI.color = oldCol;
        }

        /// <summary>Close the menu: the tool in hand is put down (its stroke ended, a half-drawn fissure dropped).</summary>
        void CloseTools()
        {
            toolsOpen = false;
            EndStroke();
            fissureA = null;
            tool = Tool.None;
        }

        static Texture2D mountainIcon;
        /// <summary>A white mountain range (a big peak with a snow line, a smaller one behind), alpha only, tinted when drawn.</summary>
        static Texture2D MountainIcon
        {
            get
            {
                if (mountainIcon != null) return mountainIcon;
                const int N = 96;
                var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                var px = new Color32[N * N];
                // signed distance to a peak's outline (triangle, apex (ax, ay), half-width hw at the base y0), in pixels
                float Peak(float x, float y, float ax, float ay, float hw, float y0)
                {
                    float h = ay - y0, k = hw / h;                     // y up
                    float edge = (Mathf.Abs(x - ax) - k * (ay - y)) / Mathf.Sqrt(1 + k * k);
                    return Mathf.Max(edge, y0 - y);
                }
                for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float x = (i + 0.5f) / N * 24f, y = (j + 0.5f) / N * 24f;   // a 24-unit box, y up
                    float big = Peak(x, y, 14.5f, 20f, 9f, 4f), small = Peak(x, y, 7f, 14f, 6.5f, 4f);
                    float d = Mathf.Min(big, small) * N / 24f;
                    float a = Mathf.Clamp01(0.5f - d);
                    // the snow line on the big peak: a zigzag gap cut across it
                    float zig = 15.6f + 0.9f * Mathf.Abs(Mathf.Repeat(x * 0.9f, 2f) - 1f);
                    float gap = Mathf.Abs(y - zig) * N / 24f;
                    if (big < 0f && x > 9.5f) a *= Mathf.Clamp01(gap - 0.9f);
                    // a thin seam between the two peaks
                    if (small < 0f && big > -0.9f && big < 0.25f) a *= Mathf.Clamp01((big + 0.9f) * N / 24f * 0.6f);
                    px[j * N + i] = new Color32(255, 255, 255, (byte)(a * 255));
                }
                t.SetPixels32(px); t.Apply(false, true);
                return mountainIcon = t;
            }
        }

        /// <summary>The menu's round button. Its icon turns from a mountain range into a cross as the menu opens
        /// (open: 0..1, eased), and it fills with ink while open. Closed, the mouse over it names it.</summary>
        bool ToolsButton(Rect r, float open)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            float rad = r.width * 0.5f;
            EvoUI.Shadow(r, rad);
            var fill = Color.Lerp(new Color(EvoUI.Paper.r, EvoUI.Paper.g, EvoUI.Paper.b, 0.96f), EvoUI.Ink, open);
            if (hover) fill = Color.Lerp(fill, open > 0.5f ? EvoUI.Paper : EvoUI.Ink, 0.1f);
            EvoUI.Round(r, fill, rad);
            if (open < 0.5f) EvoUI.Round(r, EvoUI.Hairline, rad, 1f);
            var ink = Color.Lerp(EvoUI.Ink, EvoUI.Paper, open);
            // closed: a mountain range (the land to shape); it turns and fades into a cross as the menu opens
            var c = r.center;
            const float L = 22f, T = 2.6f;
            if (open < 0.999f)
            {
                var old = GUI.color; GUI.color = new Color(ink.r, ink.g, ink.b, ink.a * (1f - open));
                var m0 = GUI.matrix;
                GUIUtility.RotateAroundPivot(-90f * open, c);
                float s = 30f * (1f - 0.3f * open);
                GUI.DrawTexture(new Rect(c.x - s / 2, c.y - s / 2, s, s), MountainIcon, ScaleMode.StretchToFill, true);
                GUI.matrix = m0; GUI.color = old;
            }
            if (open > 0.001f)
            {
                var m = GUI.matrix;
                for (int k = -1; k <= 1; k += 2)
                {
                    GUI.matrix = m;
                    GUIUtility.RotateAroundPivot(45f * k + 90f * (1f - open), c);
                    EvoUI.Round(new Rect(c.x - L * open / 2, c.y - T / 2, L * open, T), new Color(ink.r, ink.g, ink.b, ink.a * open), T / 2);
                }
                GUI.matrix = m;
            }
            if (hover && open < 0.5f)
            {   // its name, to the left
                var tr = new Rect(r.x - 104f, c.y - 13f, 96f, 26f);
                EvoUI.Tag(tr, "World tools", EvoUI.Ink, true);
            }
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        void ToolChip(Rect r, Tool t, string name)
        {
            bool on = EvoUI.Chip(r, name, tool == t);
            if (on && tool != t) { tool = t; fissureA = null; EndStroke(); }
            else if (!on && tool == t) { tool = Tool.None; EndStroke(); }
        }

        /// <summary>The chosen tool's options and what it does, in a card beside the menu (at: its bottom left and width).</summary>
        void ToolOptions(Rect at)
        {
            float h = tool == Tool.Mountains || tool == Tool.Terrain ? (tool == Tool.Terrain ? 132f : 98f) : tool == Tool.River ? 92f : 76f;
            var r = new Rect(at.x, at.y - h, at.width, h);
            toolOptsRect = r;
            EvoUI.Card(r);
            float x = r.x + 16, y = r.y + 12, w = r.width - 32;
            var soft = new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, 0.07f);
            string busy = liveRun.TerraWaterBusy ? "  ·  the water finds its new course…" : "";
            switch (tool)
            {
                case Tool.Volcano:
                    GUI.Label(new Rect(x, y, w, 20), "Volcano", EvoUI.bold);
                    GUI.Label(new Rect(x, y + 22, w, 36), "Click dry land: a cone rises with a crater of lava, and it erupts at once. Its flows run downhill and set the country alight." + busy, EvoUI.small);
                    break;
                case Tool.Asteroid:
                {
                    GUI.Label(new Rect(x, y, 90, 20), "Asteroid", EvoUI.bold);
                    float cx = x + 90;
                    for (int i = 0; i < AsteroidR.Length; i++)
                    {
                        string t = $"{AsteroidName[i]} · {2 * AsteroidR[i]:0} m";
                        float cw = EvoUI.ChipWidth(t, 24f);
                        if (EvoUI.Chip(new Rect(cx, y - 3, cw, 24), t, asteroidSize == i)) asteroidSize = i;
                        cx += cw + 6;
                    }
                    GUI.Label(new Rect(x, y + 26, w, 36), "Click to call it down. Red: the crater. Orange: the blast, which kills everything. Yellow dashes: the fireball sets what can burn alight." + busy, EvoUI.small);
                    break;
                }
                case Tool.Fissure:
                    GUI.Label(new Rect(x, y, w, 20), "Earth fissure", EvoUI.bold);
                    GUI.Label(new Rect(x, y + 22, w - 100, 36), fissureA.HasValue
                        ? $"Click where the crack ends (up to {FissureMax:0} m). Lava wells up along it for a while and flows downhill." + busy
                        : "Click where the crack starts, then where it ends. The ground splits and fills with lava." + busy, EvoUI.small);
                    if (fissureA.HasValue && EvoUI.Button(new Rect(r.xMax - 16 - 84, y + 22, 84, 28), "Cancel", soft, EvoUI.centreSmall)) fissureA = null;
                    break;
                case Tool.River:
                {
                    float len = 0f;
                    for (int i = 1; i < riverPts.Count; i++) len += Vector3.Distance(riverPts[i], riverPts[i - 1]);
                    GUI.Label(new Rect(x, y, w, 20), riverPts.Count > 0 ? $"River · {len:0} m" : "River", EvoUI.bold);
                    GUI.Label(new Rect(x, y + 20, w, 32), riverPts.Count == 0
                        ? "Press on land for the spring, then hold and steer the river with the mouse (release and press again to carry on)."
                        : "Hold to steer it on, or let it find its own way downhill. Make river carves its valley and lets the water run." + busy, EvoUI.small);
                    float bx = x, by = y + 50, bwid = 112;
                    GUI.enabled = riverPts.Count > 0;
                    if (EvoUI.Button(new Rect(bx, by, bwid, 28), "Run downhill", soft, EvoUI.centreSmall)) RiverDownhill();
                    bx += bwid + 8;
                    if (EvoUI.Button(new Rect(bx, by, 80, 28), "Undo", soft, EvoUI.centreSmall))
                        riverPts.RemoveRange(Mathf.Max(1, riverPts.Count - 14), Mathf.Min(riverPts.Count - 1, 14));
                    bx += 88;
                    if (EvoUI.Button(new Rect(bx, by, 80, 28), "Cancel", soft, EvoUI.centreSmall)) { riverPts.Clear(); riverSteer = false; }
                    GUI.enabled = riverPts.Count > 1;
                    if (EvoUI.Button(new Rect(r.xMax - 16 - 130, by, 130, 28), "Make river", EvoUI.Teal)) MakeRiver();
                    GUI.enabled = true;
                    break;
                }
                case Tool.Mountains:
                case Tool.Terrain:
                {
                    GUI.Label(new Rect(x, y, w, 20), tool == Tool.Mountains ? "Mountains" : "Terrain", EvoUI.bold);
                    string what = tool == Tool.Mountains ? "Hold and drag to raise ridges and peaks (they grow taller the more you paint)."
                        : terrainBrush switch
                        {
                            SimRun.TerraBrush.Raise => "Hold and drag to raise the ground.",
                            SimRun.TerraBrush.Lower => "Hold and drag to dig the ground down (below the sea and the sea flows in).",
                            SimRun.TerraBrush.Smooth => "Hold and drag to soften slopes and peaks.",
                            _ => "Hold and drag to level the ground to the height where the stroke began.",
                        };
                    GUI.Label(new Rect(x + 100, y + 2, w - 100, 18), what + busy, EvoUI.small);
                    y += 26;
                    if (tool == Tool.Terrain)
                    {
                        float cx = x;
                        foreach (var (b, name) in new[] { (SimRun.TerraBrush.Raise, "Raise"), (SimRun.TerraBrush.Lower, "Lower"),
                                                          (SimRun.TerraBrush.Smooth, "Smooth"), (SimRun.TerraBrush.Flatten, "Flatten") })
                        {
                            float cw = EvoUI.ChipWidth(name, 26f) + 10;
                            if (EvoUI.Chip(new Rect(cx, y, cw, 26), name, terrainBrush == b)) terrainBrush = b;
                            cx += cw + 6;
                        }
                        y += 34;
                    }
                    brushR = ToolSlider(new Rect(x, y, w * 0.5f - 8, 26), "Size", brushR, 6f, 80f, $"{2 * brushR:0} m");
                    brushStrength = ToolSlider(new Rect(x + w * 0.5f + 8, y, w * 0.5f - 8, 26), "Strength", brushStrength, 0.05f, 1f, $"{brushStrength * 100:0}%");
                    break;
                }
            }
        }

        /// <summary>A slider in the EvoUI style: label, a track with a knob, the value on the right.</summary>
        float ToolSlider(Rect r, string label, float v, float lo, float hi, string shown)
        {
            GUI.Label(new Rect(r.x, r.y, 64, r.height), label, EvoUI.small);
            var track = new Rect(r.x + 66, r.y + r.height * 0.5f - 3, r.width - 66 - 64, 6);
            float f = Mathf.InverseLerp(lo, hi, v);
            EvoUI.Bar(track, f, EvoUI.Ink);
            float kx = track.x + track.width * f;
            var knob = new Rect(kx - 8, track.center.y - 8, 16, 16);
            EvoUI.Shadow(knob, 8f, 1f);
            EvoUI.Round(knob, EvoUI.Paper, 8f);
            EvoUI.Round(knob, EvoUI.Ink, 8f, 1.5f);
            GUI.Label(new Rect(track.xMax + 10, r.y, 56, r.height), shown, EvoUI.small);
            return SliderPull(track, new Rect(track.x - 10, r.y, track.width + 20, r.height), v, lo, hi);
        }
        /// <summary>A slider's hold: v as the pointer has it, while it's held.</summary>
        static float SliderPull(Rect track, Rect hit, float v, float lo, float hi)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && hit.Contains(e.mousePosition)) { GUIUtility.hotControl = id; v = Mathf.Lerp(lo, hi, Mathf.InverseLerp(track.x, track.xMax, e.mousePosition.x)); e.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id) { v = Mathf.Lerp(lo, hi, Mathf.InverseLerp(track.x, track.xMax, e.mousePosition.x)); e.Use(); }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
            }
            return v;
        }

        /// <summary>The marks' labels, as small tags over the ground (only those on the side of the globe facing us).</summary>
        void LabelsGUI()
        {
            if (cam == null) return;
            var cp = cam.transform.position;
            foreach (var (p, text, col) in toolLabels)
            {
                if (Vector3.Dot(p.normalized, cp - p) < 0f) continue;          // round the back of the globe
                var sp = cam.WorldToScreenPoint(p);
                if (sp.z <= 0f) continue;
                float tw = EvoUI.centreSmall.CalcSize(new GUIContent(text)).x + 18f;
                var tr = new Rect(sp.x - tw * 0.5f, SH - sp.y - 24f, tw, 20f);
                EvoUI.Round(tr, new Color(0.08f, 0.07f, 0.1f, 0.72f), 10f);
                EvoUI.Round(new Rect(tr.x + 6, tr.y + 7, 6, 6), col, 3f);
                GUI.Label(new Rect(tr.x + 10, tr.y, tr.width - 10, tr.height), text, EvoUI.centreSmallLight);
            }
        }

        void DisposeTerra()
        {
            overlay?.Dispose(); overlay = null;
        }
    }
}
