using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.InputSystem;

namespace EvolutionReplay.Pond
{
    /// <summary>The tide pool scene: the founder screen, then the sim stepped live (1-16x, 20 ticks a second at 1x)
    /// and drawn between ticks. Lighting follows the pool's day (EvoLighting at tick x 600 / dayTicks, so its sun is
    /// the sim's sun), tilt-shift gives the miniature look. Click a creature to follow and inspect it (PondUI).</summary>
    public sealed partial class PondDirector : MonoBehaviour
    {
        public Shader vertexLitShader, waterShader, tiltShiftShader, surfaceUnderShader;
        public PondConfig cfg = new PondConfig();
        [Tooltip("Skip the founder screen (batch shots, quick looks)")]
        public bool autoStart;

        public PondSim sim;
        PondScenery scenery;
        PondRays rays;
        public PondRays Rays => rays;
        PondCreatures creatures;
        EvoLighting lighting;
        EvoTiltShift tilt;
        PondCamera rig;
        Camera cam;

        public static readonly float[] Speeds = { 0, 0.5f, 1, 2, 4, 8, 16, 32 };
        public const int OneX = 2;                          // Speeds[OneX] = 1
        public int speedIndex = OneX;
        double acc;                         // ticks owed
        float frac;                         // how far the drawing is between the last tick and the next
        public int selectedId = -1;
        Creature selected;
        bool started;

        // population per species over time (the HUD graph)
        public readonly List<(long tick, Dictionary<int, int> counts)> history = new List<(long, Dictionary<int, int>)>();
        const int HistoryMax = 240, HistoryEvery = 200;

        public EvoLighting Lighting => lighting;
        public EvoTiltShift Tilt => tilt;
        public PondCamera Rig => rig;
        public PondCreatures Creatures => creatures;
        public PondScenery Scenery => scenery;
        [System.NonSerialized] public bool interactive = true;     // off for batch shots: no input, fixed stepping
        bool inited;

        void Awake() => Init();

        public void Init()
        {
            if (inited) return;
            inited = true;
            if (vertexLitShader == null) vertexLitShader = Shader.Find("Evolution/VertexLit");
            if (waterShader == null) waterShader = Shader.Find("Evolution/Water");
            if (tiltShiftShader == null) tiltShiftShader = Shader.Find("Hidden/Evolution/TiltShift");
            if (surfaceUnderShader == null) surfaceUnderShader = Shader.Find("Hidden/Evolution/PondSurfaceUnder");
            cfg.Apply(System.Environment.GetCommandLineArgs());
            cam = Camera.main;
            if (cam == null) { var go = new GameObject("Pond Camera"); cam = go.AddComponent<Camera>(); go.tag = "MainCamera"; }
            lighting = new EvoLighting(cam);
            if (tiltShiftShader != null) tilt = new EvoTiltShift(tiltShiftShader, cam);
            InitStudio();
        }

        void Start()
        {
            if (HasArg("-pondPlay")) StartPool(true);
            else if (autoStart || HasArg("-pondAuto")) StartPool();
        }

        static bool HasArg(string a) { foreach (var s in System.Environment.GetCommandLineArgs()) if (s == a) return true; return false; }

        public void StartPool() => StartPool(false);

        /// <summary>survival: the game (PondConfig.Survival's pool, the player's tadpole, the chase camera, the game HUD);
        /// else the sandbox, watched from above.</summary>
        public void StartPool(bool survival)
        {
            StopPool();
            var run = cfg.Clone();
            if (survival) run.Survival();
            this.survival = survival;
            sim = new PondSim(run);
            if (survival) StartGame();
            scenery = new PondScenery(sim, vertexLitShader, waterShader, surfaceUnderShader);
            rays = new PondRays(sim);
            diagram?.Dispose(); diagram = new PondDiagram(sim);
            creatures = new PondCreatures(sim, vertexLitShader);
            float W = sim.cfg.width * PondBody.Scale;
            rig = new PondCamera(cam, new Vector3(W * 0.5f, sim.cfg.depth * 0.4f * PondBody.Scale, W * 0.5f), 0f, W);
            history.Clear();
            acc = 0; frac = 0; selectedId = -1; selected = null;
            started = true;
        }

        public void StopPool()
        {
            creatures?.Dispose(); creatures = null;
            scenery?.Dispose(); scenery = null;
            rays?.Dispose(); rays = null;
            SetDiagram(false); diagram?.Dispose(); diagram = null;
            ClearFocus();
            studio = false; studioOutT = -1f;
            if (paper != null) paper.enabled = false;
            sim = null; started = false;
        }

        /// <summary>Runs the sim ahead n ticks at once (shots, tests): no interpolation.</summary>
        public void Advance(int n)
        {
            for (int i = 0; i < n; i++) StepOnce();
            frac = 1f;
        }

        void StepOnce()
        {
            creatures.BeforeStep();
            sim.Step();
            creatures.AfterStep();
            if (sim.tick % HistoryEvery == 0) Sample();
        }

        void Sample()
        {
            var d = new Dictionary<int, int>();
            foreach (var c in sim.creatures) { d.TryGetValue(c.species, out int n); d[c.species] = n + 1; }
            history.Add((sim.tick, d));
            if (history.Count > HistoryMax) history.RemoveAt(0);
        }

        void Update()
        {
            if (!started) { ClearLandGlobals(); lighting.Apply(150f, Vector3.zero, 30f); return; }
            Frame(Time.unscaledDeltaTime);
        }

        static readonly int BurnOnId = Shader.PropertyToID("_EvoBurnOn"), VentNId = Shader.PropertyToID("_EvoVentN"),
            CanopyOnId = Shader.PropertyToID("_EvoCanopyOn"), CurveId = Shader.PropertyToID("_EvoCurve"),
            PlanetRId = Shader.PropertyToID("_EvoPlanetR"), ShoreOnId = Shader.PropertyToID("_EvoShoreOn"),
            GrassGroundId = Shader.PropertyToID("_EvoGrassGround"), GrassPushNId = Shader.PropertyToID("_EvoGrassPushCount"),
            GlowNId = Shader.PropertyToID("_EvoGlowCount"), GroundSmId = Shader.PropertyToID("_EvoGroundSm"),
            TouchKId = Shader.PropertyToID("_EvoTouchK");

        /// <summary>Shader globals are global to the editor: the land sim's (fire and lava, volcano vents, the planet's
        /// curve, canopy, shore, grass, creature glow lights, spline ground) outlive its scene and would light the pool
        /// up as burning lava after a land session. Switched off every frame (a dozen cheap calls).</summary>
        static void ClearLandGlobals()
        {
            Shader.SetGlobalFloat(BurnOnId, 0f); Shader.SetGlobalFloat(VentNId, 0f);
            Shader.SetGlobalFloat(CanopyOnId, 0f); Shader.SetGlobalFloat(CurveId, 0f); Shader.SetGlobalFloat(PlanetRId, 0f);
            Shader.SetGlobalFloat(ShoreOnId, 0f); Shader.SetGlobalFloat(GrassGroundId, 0f); Shader.SetGlobalFloat(GrassPushNId, 0f);
            Shader.SetGlobalFloat(GlowNId, 0f); Shader.SetGlobalVector(GroundSmId, Vector4.zero); Shader.SetGlobalVector(TouchKId, Vector4.zero);
        }

        /// <summary>One frame: step the sim for dt (real seconds) at the chosen speed, handle input, draw.</summary>
        public void Frame(float dt)
        {
            PondStats.Reset();
            ClearLandGlobals();
            var kb = interactive ? Keyboard.current : null;
            DiagramKeys(kb);
            if (survival) { PlayKeys(kb); kb = null; }                  // the game has its own keys (and no speed chips)
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame) speedIndex = speedIndex == 0 ? OneX : 0;
                if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) speedIndex = Mathf.Min(Speeds.Length - 1, speedIndex + 1);
                if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) speedIndex = Mathf.Max(0, speedIndex - 1);
                if (kb.escapeKey.wasPressedThisFrame) { selectedId = -1; selected = null; rig.follow = null; }
                if (kb.fKey.wasPressedThisFrame && selected == null && sim.creatures.Count > 0) Select(sim.creatures[Random.Range(0, sim.creatures.Count)]);
            }

            // step: 20 ticks a second x speed, at most ~35 ms of sim a frame (it falls behind rather than stalls)
            if (survival) PlayInput(dt);
            acc += dt * Speeds[speedIndex] / sim.cfg.dt;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (acc >= 1.0)
            {
                StepOnce(); acc -= 1.0;
                if (sw.ElapsedMilliseconds > 35) { acc = System.Math.Min(acc, 1.0); break; }
            }
            frac = Speeds[speedIndex] == 0 ? 1f : (float)acc;

            // selection
            var mouse = interactive ? Mouse.current : null;
            bool overUi = interactive && OverUi(mouse);
            if (diagramOn) DiagramPick(mouse);
            else if (!survival && mouse != null && mouse.leftButton.wasPressedThisFrame && !overUi && !(kb != null && kb.altKey.isPressed))
            {
                var mp = mouse.position.ReadValue();
                var c = creatures.Pick(cam, mp, frac);
                if (c != null) Select(c);
            }
            if (selectedId >= 0)
            {
                selected = null;
                foreach (var c in sim.creatures) if (c.id == selectedId) { selected = c; break; }
                if (selected != null) rig.follow = creatures.DrawnPos(selected, frac);
                else rig.follow = null;
            }

            if (diagramOn)
            {   // the flat explainer: none of the 3D pool's camera, light, haze or drawing
                diagram.history = history; diagram.speeds = Speeds; diagram.speedIndex = speedIndex;
                diagram.Draw(cam, (float)((sim.tick + frac) * sim.cfg.dt));
                return;
            }

            if (survival) { if (studio) StudioCamera(dt); else PlayCamera(dt); }
            else if (interactive) rig.Update(dt, overUi); else rig.Apply();
            float dist = Vector3.Distance(cam.transform.position, rig.Focus);
            lighting.Apply((sim.tick + frac) * EvoLighting.DayTicks / sim.cfg.dayTicks, rig.Focus, dist);
            // depth of field: the far haze only. Bokeh (the land's) smears near stems and leaves into glassy ghost panels
            // in close-ups; Gaussian leaves the near field sharp (the tilt-shift still gives the miniature look)
            if (lighting.dof != null && lighting.dof.active)
            {
                lighting.dof.mode.Override(DepthOfFieldMode.Gaussian);
                // (under the water the far haze already softens things: blur only well past what the fog leaves)
                bool camUnder = cam.transform.position.y < sim.world.water * PondBody.Scale - 0.05f;
                lighting.dof.gaussianStart.Override(camUnder ? Mathf.Max(dist * 1.3f, 28f) : dist * 1.3f);
                lighting.dof.gaussianEnd.Override(camUnder ? Mathf.Max(dist * 4f, 80f) : dist * 4f);
                lighting.dof.gaussianMaxRadius.Override(1f);
                lighting.dof.highQualitySampling.Override(true);
            }
            Underwater();
            if (tilt != null)
            {
                tilt.FocusOn(rig.Focus);
                // under the water the haze already gives depth: a gentler miniature blur (it smeared the surface overhead)
                tilt.maxBlur = cam.transform.position.y < sim.world.water * PondBody.Scale - 0.05f ? 0.006f : 0.011f;
            }
            StudioFrame(dt);

            float t = (float)((sim.tick + frac) * sim.cfg.dt);   // sim time: the plants sway where the sim has their leaves
            scenery.Draw(cam, t, frac);
            rays?.Draw(cam, underwaterClarity, hazeGrad, RenderSettings.fogDensity);
            creatures.Draw(cam, frac, dt * Mathf.Max(0.25f, Mathf.Min(Speeds[speedIndex], 4)), survival ? -1 : selectedId);
        }

        /// <summary>Below the surface the water itself is the air: a teal haze that closes in with distance and darkens
        /// with the light (night, depth), and no sky. Above it, the land sim's far fog.</summary>
        void Underwater()
        {
            float surface = sim.world.water * PondBody.Scale;
            bool under = cam.transform.position.y < surface - 0.05f;
            if (!under)
            {
                RenderSettings.fogMode = FogMode.Linear;
                lighting.sun.shadowStrength = 0.85f;          // (EvoLighting's own)
                RenderSettings.fogStartDistance = 160f; RenderSettings.fogEndDistance = 600f;
                cam.clearFlags = CameraClearFlags.Skybox;
                return;
            }
            float light = Mathf.Max(sim.cfg.moon * 3f, sim.sun);
            float below = Mathf.Clamp01((surface - cam.transform.position.y) / surface);
            var col = Color.Lerp(EvoPalette.Get(39), EvoPalette.Get(41), 0.35f + 0.4f * light * (1f - 0.5f * below));
            col *= 0.25f + 0.75f * light;
            // the haze deepens below the horizon and brightens toward the surface: the fog takes the deep colour, the
            // light shafts' pass adds the rest upward (PondRays: one colour fog read as a flat wall)
            hazeGrad = col * 0.4f; hazeGrad.a = 0f;
            col *= 0.86f;
            col.a = 1f;
            // the water drinks the light: dimmer and bluer down here (else the sunlit sand glares white through the haze)
            lighting.sun.intensity *= 0.45f;
            lighting.sun.color = Color.Lerp(lighting.sun.color, EvoPalette.Light(42, 1f), 0.35f);
            RenderSettings.ambientLight *= 0.85f;
            // the water scatters light into the shade: shadows under it are softer and lighter than in air
            lighting.sun.shadowStrength = 0.72f;
            RenderSettings.fog = true;
            // exponential squared: clear near, then fading off smoothly (linear ended in a hard wall of haze)
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = col;
            RenderSettings.fogDensity = 1.6f / Mathf.Max(1f, underwaterClarity);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = col;
        }

        [Tooltip("How far you can see under water (render units, 10 a metre)")]
        public float underwaterClarity = 85f;
        Color hazeGrad;

        public void Select(Creature c) { selectedId = c.id; selected = c; }

        void OnDestroy()
        {
            StopPool();
            tilt?.Dispose();
            paper?.Dispose();
        }
    }
}
