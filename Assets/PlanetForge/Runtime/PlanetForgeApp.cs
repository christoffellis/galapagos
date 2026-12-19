using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PlanetForge
{
    /// <summary>
    /// Planet Forge: bodies defined by formulas, built from particles, simulated on the GPU (gravity, bonds that break
    /// and fuse, friction, cohesion, heat, melting, vapour) and drawn with impostor, glow and sky shaders + post.
    /// Drop on an empty GameObject; it creates its own camera rig, sky and post-processing.
    /// Keys: Space pause, . step, R rebuild, F fire a slug at the cursor, Tab view mode, H hide panel, C re-centre,
    /// 1-6 scenarios. Mouse: drag orbit, Shift/middle drag pan, wheel zoom.
    /// </summary>
    public sealed class PlanetForgeApp : MonoBehaviour
    {
        public ComputeShader simShader;
        public Shader particleShader, glowShader, skyShader, surfaceShader;
        public int startScenario;
        public bool startPaused;
        public ForgeSettings settings = new ForgeSettings();

        [System.NonSerialized] public List<PlanetSpec> bodies = new List<PlanetSpec>();
        [System.NonSerialized] public BuildResult lastBuild;
        [System.NonSerialized] public int scenario = -1;
        [System.NonSerialized] public bool paused;
        [System.NonSerialized] public bool showUI = true;

        public ForgeSim sim { get; private set; }
        public ForgeView view { get; private set; }
        public ForgeCamera rig { get; private set; }
        public ForgeStats stats { get; private set; }
        ForgeUI ui;
        bool initialized;
        float frameMs;

        void Awake() => Init();

        public void Init(Camera camOverride = null)
        {
            if (initialized) return;
            if (!SystemInfo.supportsComputeShaders) { Debug.LogError("[PlanetForge] compute shaders are not supported on this device"); enabled = false; return; }
            if (simShader == null || particleShader == null || glowShader == null || skyShader == null || surfaceShader == null)
            {
                if (particleShader == null) particleShader = Shader.Find("PlanetForge/Particle");
                if (glowShader == null) glowShader = Shader.Find("PlanetForge/Glow");
                if (skyShader == null) skyShader = Shader.Find("PlanetForge/Sky");
                if (surfaceShader == null) surfaceShader = Shader.Find("PlanetForge/Surface");
                if (simShader == null) { Debug.LogError("[PlanetForge] assign ForgeSim.compute to the PlanetForgeApp"); enabled = false; return; }
            }
            initialized = true;

            var cam = camOverride != null ? camOverride : Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Forge Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            sim = new ForgeSim(simShader);
            view = new ForgeView(particleShader, glowShader, skyShader, surfaceShader);
            view.SetupScene(cam);
            rig = new ForgeCamera(cam);
            stats = new ForgeStats();
            ui = new ForgeUI(this);
            LoadScenario(Mathf.Clamp(startScenario, 0, Presets.All.Length - 1));
            paused = startPaused;
        }

        public void LoadScenario(int i)
        {
            var sc = Presets.All[i];
            scenario = i;
            var look = settings;
            settings = new ForgeSettings();
            CopyLook(look, settings);
            sc.tune?.Invoke(settings);
            bodies = sc.bodies();
            rig.Set(sc.cameraAngles, sc.cameraDistance);
            Rebuild();
        }

        static void CopyLook(ForgeSettings from, ForgeSettings to)
        {
            to.particleBudget = from.particleBudget;
            to.viewMode = from.viewMode; to.exposure = from.exposure; to.bloom = from.bloom; to.glow = from.glow;
            to.emission = from.emission; to.smoothNormals = from.smoothNormals; to.shadows = from.shadows;
            to.renderScale = from.renderScale; to.followCenter = from.followCenter;
            to.mergedSurface = from.mergedSurface; to.surfaceSmoothing = from.surfaceSmoothing; to.surfaceDetail = from.surfaceDetail;
            to.projectileSpeed = from.projectileSpeed; to.projectileRadius = from.projectileRadius;
        }

        public void Rebuild()
        {
            lastBuild = PlanetBuilder.Build(bodies, settings);
            foreach (var e in lastBuild.errors) Debug.LogWarning("[PlanetForge] " + e);
            Debug.Log($"[PlanetForge] built {lastBuild.count} particles, r={lastBuild.particleRadius:0.###}, {lastBuild.bodyCount} bodies, domain {lastBuild.domainSize:0} in {lastBuild.buildMs:0} ms");
            if (lastBuild.count > 0) sim.Load(lastBuild);
            stats.Reset();
        }

        /// <summary>Fires a bonded iron slug along the ray.</summary>
        public void Fire(Ray ray)
        {
            if (!sim.ready) return;
            float r = sim.particleRadius;
            float R = Mathf.Max(settings.projectileRadius, r * 1.5f);
            var (p, b, anc) = PlanetBuilder.Ball(R, r, ray.origin + ray.direction * (R + 6f), ray.direction * settings.projectileSpeed,
                                            1f, 320f, new Color(0.55f, 0.5f, 0.5f), 0xfffe);
            sim.Spawn(p, b, anc);
        }

        /// <summary>One frame: input, simulation, camera, stats, draw. Called from Update, or by batch tools in edit mode.</summary>
        public void Frame(float dt, bool readInput = true, bool draw = true)
        {
            if (!initialized) return;
            if (readInput) HandleKeys();
            if (!paused) sim.Advance(settings, dt);
            stats.Tick(sim, dt);
            if (settings.followCenter && stats.hasFocus) rig.Follow(stats.focus);
            rig.Tick(dt, readInput && (ui == null || !ui.PointerOverPanel()));
            if (!draw) return;
            sim.UpdateVolume(settings);
            view.Render(sim, settings, rig.cam, rig.distance);
        }

        public void StepOnce() { bool p = paused; paused = false; sim.Advance(settings, 1f / 60f); paused = p; }

        void Update()
        {
            Frame(Time.deltaTime);
            frameMs = Mathf.Lerp(frameMs, Time.unscaledDeltaTime * 1000f, 0.05f);
        }

        public float smoothedFrameMs => frameMs;

        void HandleKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || (ui != null && ui.typing)) return;
            if (kb.spaceKey.wasPressedThisFrame) paused = !paused;
            if (kb.periodKey.wasPressedThisFrame) StepOnce();
            if (kb.rKey.wasPressedThisFrame) Rebuild();
            if (kb.hKey.wasPressedThisFrame) showUI = !showUI;
            if (kb.cKey.wasPressedThisFrame) rig.userPanned = false;
            if (kb.tabKey.wasPressedThisFrame) settings.viewMode = (settings.viewMode + 1) % 6;
            if (kb.fKey.wasPressedThisFrame)
            {
                var mouse = Mouse.current;
                bool free = ui == null || !ui.PointerOverPanel();
                var ray = mouse != null && free ? rig.cam.ScreenPointToRay(mouse.position.ReadValue()) : new Ray(rig.cam.transform.position, rig.cam.transform.forward);
                Fire(ray);
            }
            Key[] digits = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
            for (int i = 0; i < Mathf.Min(digits.Length, Presets.All.Length); i++)
                if (kb[digits[i]].wasPressedThisFrame) LoadScenario(i);
        }

        void OnGUI()
        {
            if (initialized && showUI) ui.Draw();
        }

        void OnDestroy()
        {
            sim?.Dispose();
            view?.Dispose();
        }
    }
}
