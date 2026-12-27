using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Plays back a run of the Python evolution sim in 3D.
    /// Point runFolder at a run (e.g. ...\animal-sim\runs\r3_seed3) after running
    /// `python replay.py &lt;run&gt; --prepare-only` there, then press Play.
    /// Keys: Space play/pause · [ ] speed · ←/→ jump a day · C cinematic camera · V story mode · T tilt-shift · G globe · F depth of field · H hide UI · Esc stop following.
    /// Live: Enter takes over the followed animal (EvoPossession: W / A / D / Shift / Space / R / X steer it; Enter or Esc let go).</summary>
    public sealed partial class EvoReplayDirector : MonoBehaviour
    {
        [Tooltip("Folder of a sim run (the one containing replay/).")]
        public string runFolder = @"D:\Programming\Python\animal-sim\runs\p_dev";
        [Header("Live sim (the evolution sim runs inside Unity; ignores Run Folder)")]
        [Tooltip("Run the sim live and watch it as it happens, instead of playing back a recorded run.")]
        public bool live = false;
        public int liveSeed = 1;
        public int liveTicks = 500000;
        [Tooltip("The exact serial order of the original sim (about 4x slower); off = look/think/move in parallel.")]
        public bool liveSerial = false;
        [Tooltip("Share of the starting animals that are hunters (0 = plant eaters only).")]
        [Range(0f, 0.5f)] public float livePredators = 0.07f;
        [Tooltip("Live: start with just the land kinds: a plant eater, a hunter and (Live Scavengers) a scavenger; no swimmers.")]
        public bool liveTwoKinds = true;
        [Tooltip("Live: share of the starting animals that are scavengers (small, carrion gut, follow the scent of carcasses).")]
        [Range(0f, 0.2f)] public float liveScavengers = 0.04f;
        [Tooltip("Live: ticks over which the environment grows harsher (heat, cold, slower regrowth); 0 = never.")]
        public int liveRampTicks = 60000;
        [Tooltip("Live: some bushes and trees bear poisonous fruit in a violet warning colour. Off = no toxic plants. With them on, they kill about half the plant eaters early on, and the hunters starve with them.")]
        public bool livePlantPoison = true;
        [Tooltip("Live: the star the world circles (the main menu sets it). With the air it decides which leaf colour grows best (LeafLight).")]
        public StarType liveStar = StarType.G;
        [Tooltip("Live: the air, partial pressures in bar (the main menu sets them). Earth: N2 0.78, O2 0.21, CO2 0.00042, CH4 0.0000019.")]
        public double liveN2 = 0.78, liveO2 = 0.21, liveCO2 = 4.2e-4, liveCH4 = 1.9e-6;
        [Tooltip("Live: how strongly the light favours the best leaf colour: a plant at the worst hue grows this much slower (0 = leaf colour neutral).")]
        [Range(0f, 1f)] public float liveLeafLight = 0.3f;
        [Tooltip("Live: plant cover (the main menu's slider): the planet's plant slots as a share of 4,800. The climate decides where they grow (rain map): the wet tropics fill first, savannah and desert stay open.")]
        [Range(0.5f, 4f)] public float livePlantCover = 2f;
        [Tooltip("Live: the climate's lasting rainfall (SimRun.Rain): rainforest in the wet tropics, savannah and desert in the dry belts and rain shadows. Off = the old even climate.")]
        public bool liveRainMap = true;
        [Tooltip("The live sim's working folder (empty: EvoRuns next to Assets in the editor, persistentDataPath/EvoRuns in a build). Live runs are not saved for replay: the bulky files are deleted when play stops; census.csv and events.log are kept.")]
        public string liveRunsFolder = "";
        [Tooltip("How often the species are re-analysed (ticks of sim time).")]
        public int liveRefreshTicks = 2000;
        [Tooltip("Milliseconds per frame the sim may use.")]
        [Range(2f, 40f)] public float liveBudgetMs = 14f;
        [Tooltip("Live play: start the next sim tick at the end of a frame so its jobs (sensing: most of a tick) run while the frame is drawn")]
        public bool overlapTicks = true;
        /// <summary>With overlapTicks: whole ticks (jobs and serial part) run on the sim's own thread while the frame is
        /// drawn (LiveSimWorker); off: only the jobs of one tick overlap and its serial part runs here.</summary>
        public bool simThread = true;
        LiveSimWorker simWorker;
        /// <summary>Profiling A/B: as simThread off, for every director.</summary>
        public static bool noSimThread;
        bool owedOnTicked;
        EvoBRG brg;             // the creature, plant and ground cover draws (one BatchRendererGroup)      // a tick started for an animal taken over: EvoPossession.OnTicked once it's finished
        [Tooltip("Live: stop drawing and run the sim as fast as it can (N toggles it while playing). Switching back picks up the view at the newest tick.")]
        public bool noGraphics = false;
        [Tooltip("No graphics: the longest the sim runs in one frame. Frames are kept as short as they can be while the frame's own cost (the card, the editor) stays near 5% of the time, so the card redraws often; never longer than this.")]
        [Range(20f, 1000f)] public float noGraphicsBudgetMs = 250f;
        float simRate, rateT0 = -1f; long rateTick0;
        // no graphics: time each frame spends off the sim (ms, smoothed) and when the last LiveStep ended; see NoGraphicsBudget
        float offFrameMs = -1f, liveStepEnd = -1f;
        const float NoGraphicsOffShare = 0.05f, NoGraphicsMinMs = 30f;
        // the species analysis: when the running one started, and the earliest the next may start (see LiveStep)
        float refreshStarted, refreshAllowedAt;
        float nextPullAt;                               // no graphics: the sim's output is merged into the data 4 times a second
        bool NoGraphicsNow => noGraphics && liveRun != null;
        // no graphics: the tick to stop at (-1: none). When the sim gets there it stops, graphics come back and play pauses
        long stopAtTick = -1;
        string stopText = "";
        bool stopFieldFocused;                          // keys go to the field, not the hotkeys
        SimRun liveRun;
        readonly EvoPossession possess = new EvoPossession();
        public EvoPossession Possession => possess;           // (shot tools)
        bool liveView;                                  // drawing the sim's present (an animal is taken over), not the snapshots
        RunPrepare.LiveAnalysis liveAnalysis;      // the species analysis carried from refresh to refresh (no lineage kept)
        System.Threading.Tasks.Task<RunPrepare.Result> liveRefresh;
        long lastRefresh;
        public float startTick = 20000f;
        public bool playOnStart = true;
        [Tooltip("Index into the speed list: 5, 15, 30, 60, 120, 300, 600, 1500, 4000 ticks per second.")]
        public int speedIndex = 2;
        public bool startCinematic = false;
        public bool showUI = true;
        [Tooltip("Log memory use once a minute (managed, native, graphics, live meshes/textures/materials) to find what grows.")]
        public bool logMemory = true;
        float nextMemLog;
        public Shader vertexLitShader;
        public Shader waterShader;
        public Shader grassShader;
        public Shader riverShader;
        public Shader tiltShiftShader;
        public Shader cloudShader;
        public Shader starShader;
        public Shader ringShader;
        public Shader auroraShader;
        public Shader flameShader;       // small fires: a lit stick, the hearth (Evolution/Flame)
        public Shader plumeShader;       // the volcanoes' ash plumes and steam (Evolution/Plume)
        EvoAurora aurora;
        public Shader weatherShader;     // rain and snow round the camera (Evolution/Weather)
        EvoWeatherFx weather;
        EvoAmbient ambient;
        Material markerMat;                 // the point-and-click marker (EvoPossession.Move)
        [Tooltip("Planet runs: how bright nights are (moonlight and night-sky ambient). 1 = default, 0 = pitch dark.")]
        [Range(0f, 3f)] public float nightBrightness = 1.4f;
        EvoStars stars;
        [Tooltip("Miniature look: blur above and below the band the camera looks at (T toggles).")]
        public bool tiltShift = true;
        [Tooltip("Trial: shafts of sunlight between the trees and a little haze in the air (planet runs). Can be changed while playing.")]
        public bool sunRays = true;
        [Range(0f, 3f)] public float sunRaysStrength = 1f;
        [Tooltip("Wait for the banks to be rebuilt when the streams move (for stills); otherwise it happens in the background.")]
        public bool syncWorld = false;
        [Tooltip("Live: draw each species as up to 4 bodies, one per body plan its members really have (EvoMorphs), instead of one average body")]
        public bool drawMorphs = true;
        [Tooltip("Idle life: animals not busy eating or running sniff about, scratch, groom, rest, greet herd-mates and eye or growl at strangers. Visual only.")]
        public bool idleLife = true;
        [Tooltip("Animal calls: songs, greetings, growls and alarms, each species' voice made from its genes (EvoVoices)")]
        public bool creatureVoices = true;
        [Range(0f, 1f)] public float creatureVoiceVolume = 0.8f;
        [Tooltip("The sound of the place: wind always, crickets on warm nights, insects buzzing on warm days (EvoSoundscape)")]
        public bool ambientSound = true;
        [Range(0f, 1f)] public float ambientVolume = 0.7f;
        EvoSoundscape soundscape;
        readonly EvoMorphs morphs = new EvoMorphs();
        [Tooltip("Show what drawing the creatures costs: frame time, creature pose + draw time, bodies built and their mesh memory, morphs")]
        public bool perfReadout = false;
        readonly System.Diagnostics.Stopwatch creatureWatch = new System.Diagnostics.Stopwatch();
        float creatureMs, frameMs, perfAt; string perfLine = "";
        [Tooltip("Start in story mode: the director jumps from one notable moment to the next, with captions (V toggles).")]
        public bool startStory = false;
        [Tooltip("Globe look: the world falls away toward the horizon like a planet (G toggles). Visual only.")]
        public bool globe = true;
        [Tooltip("Radius of the pretend planet (world units). Smaller = rounder.")]
        public float globeRadius = 900f;
        static readonly int CurveId = Shader.PropertyToID("_EvoCurve"), CurveCenterId = Shader.PropertyToID("_EvoCurveCenter");

        public ReplayData data;
        public EvoWorld world;
        public EvoCreatures creatures;
        public EvoLighting lighting;
        public EvoCameraRig rig;
        public EvoTiltShift tilt;
        public EvoSunRays rays;
        public Shader paperShader;       // the den studio's paper world (EvoPaper)
        public EvoStory story;
        public float tick;
        public bool playing;
        public readonly List<AnimalState> animals = new List<AnimalState>();
        /// <summary>Called each Step after the animals are sampled, before they're drawn (editor stills stage animals here).</summary>
        public System.Action<List<AnimalState>> afterSample;

        static readonly float[] Speeds = { 5, 15, 30, 60, 120, 300, 600, 1500, 4000 };
        // while you control an animal: game speeds, slow enough to react to ([ ] still change it)
        static readonly float[] CtlSpeeds = { 3, 5, 7, 10, 14, 20, 30 };
        [Tooltip("Index into the speeds used while you control an animal: 3, 5, 7, 10, 14, 20, 30 ticks per second.")]
        public int controlSpeedIndex = 3;
        readonly EvoGameHud gameHud = new EvoGameHud();
        readonly HudInfo hudInfo = new HudInfo();
        Camera cam;
        Texture2D timelineTex;
        string loadError;
        string banner; float bannerUntil; float lastTick;
        readonly Queue<string> bannerQueue = new Queue<string>();     // game news waits its turn
        bool journalOpen, playingBeforeJournal;
        string gameOverText; float gameOverUntil;
        bool wasChoosing;
        readonly Dictionary<int, int> personalMap = new Dictionary<int, int>();   // id -> personal body slot (EvoPossession.Bodies)

        // ------------------------------------------------------------ loading: steps, with a loader drawn between them
        bool ready, loading;
        float revealStart = -1f;
        const float RevealSecs = 1.3f;
        string loadPhase;
        float loadStart, phaseStart;
        readonly List<(string text, float secs)> loadLog = new List<(string, float)>();
        // the longest the main thread was held at once in each step (a frame the loader couldn't draw), seconds
        readonly Dictionary<string, float> loadHitch = new Dictionary<string, float>();

        /// <summary>One step of the loading on this thread, timed: a long one is a frame the loader couldn't draw.</summary>
        bool StepTimed(System.Collections.IEnumerator steps)
        {
            float t0 = Time.realtimeSinceStartup;
            string at = loadPhase ?? "";
            bool more = steps.MoveNext();
            float held = Time.realtimeSinceStartup - t0;
            if (!loadHitch.TryGetValue(at, out float h) || held > h) loadHitch[at] = held;
            return more;
        }
        const int LiveSteps = 18, ReplaySteps = 5;          // how many steps a start takes (for the progress bar)
        [Header("Loading")]
        [Tooltip("Live: while the world is made, the loader shows it forming: a lava world whose crust cracks into the run's own tectonic plates, which drift and settle; then mountains rise and the seas fill.")]
        public bool showPlanetForming = true;
        [Tooltip("Hold the loader until the planet has finished forming on screen (any key or click skips).")]
        public bool waitForPlanetForming = true;
        public Shader protoplanetShader;
        EvoProtoplanet proto;
        volatile PlanetWater forming;                       // the planet being built (its sketch feeds proto)

        void Phase(string text)
        {
            float now = Time.realtimeSinceStartup;
            if (loadPhase != null) loadLog.Add((loadPhase, now - phaseStart));
            loadPhase = text; phaseStart = now;
        }

        System.Collections.IEnumerator Start()
        {
            if (ShowMenu && !GuestSession && openWorld == null)   // (opening a saved world from inside another: straight on into it)
                                                             // (joining a host from inside a world: straight on into theirs)  the main menu: a seed and a kind to play (EvoReplayDirector.Menu)
            {
                OpenMenu();
                while (menuOpen) yield return null;
            }
            var steps = InitSteps();
            while (StepTimed(steps)) yield return null;      // a frame between steps: the loader stays alive
            if (!ready && openedWorld && ShowMenu) { openFarewell = loadError; Restart(); yield break; }     // back to the menu, which says why
            playing = playOnStart && ready;
            if (ready && openedWorld) EnterOpened();                   // a saved world: back to where you were (EvoReplayDirector.Save)
            else if (ready && !Guest) EnterAsCreature();                    // the world is populated: into a body of the chosen kind
        }

        /// <summary>Load or start the run all at once (the editor's setup uses this; play mode goes step by step).</summary>
        public bool Init()
        {
            var steps = InitSteps();
            while (StepTimed(steps)) { }
            return ready;
        }

        System.Collections.IEnumerator InitSteps()
        {
            loading = true; ready = false;
            loadStart = phaseStart = Time.realtimeSinceStartup; loadLog.Clear(); loadPhase = null; loadHitch.Clear();
            if (live)
            {
                var e = StartLiveSteps();
                while (true)
                {
                    bool more;
                    try { more = e.MoveNext(); }
                    catch (System.Exception ex) { Fail(ex); yield break; }
                    if (!more) break;
                    yield return null;
                }
            }
            else
            {
                Phase("Loading the run");
                yield return null;
                try { data = ReplayData.Load(runFolder); }
                catch (System.Exception ex) { Fail(ex); yield break; }
            }
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
            }
            if (vertexLitShader == null) vertexLitShader = Shader.Find("Evolution/VertexLit");
            if (waterShader == null) waterShader = Shader.Find("Evolution/Water");
            // the shared look (EvoMaterials; the tide pool uses the same): CG skin creatures, ground, painterly plants
            var creatureMat = EvoMaterials.Creature(vertexLitShader);
            var groundMat = EvoMaterials.Ground(vertexLitShader);
            var plantMat = EvoMaterials.Plants(vertexLitShader);
            if (grassShader == null) grassShader = Shader.Find("Evolution/Grass");
            // the soft CG grass (Inspo/STYLE.md); none (the older tufts) if the shader is missing or EVO_OLD_GRASS is set
            var grassMat = grassShader != null && System.Environment.GetEnvironmentVariable("EVO_OLD_GRASS") == null
                ? new Material(grassShader) { name = "Evo Grass", enableInstancing = true } : null;
            var waterMat = EvoMaterials.Water(waterShader);
            if (riverShader == null) riverShader = Shader.Find("Evolution/River");
            Material riverMat = null;
            if (riverShader != null)
            {
                riverMat = new Material(riverShader) { name = "Evo River" };
                riverMat.SetColor("_Shallow", EvoPalette.Get(41)); riverMat.SetColor("_Deep", EvoPalette.WaterDeep);
                riverMat.SetColor("_Foam", EvoPalette.Mist);
            }

            tick = Mathf.Clamp(startTick, data.FirstTick, data.LastTick - data.every);
            Phase("Shaping the ground, water and plants");
            yield return null;
            EvoPlants.LeafCentre = data.planet != null ? data.planet.leafCentre : 0.31f;   // leaves drawn round the hue this world's light favours (live or replay)
            Shader.SetGlobalFloat("_EvoLeafShift", EvoPlants.LeafCentre - 0.31f);          // and moss turns the way the plants do (EvoStyle.hlsl EvoLeafHue)
            EvoWorld.liveWater = liveRun?.water;                        // live: the water drawn from the sim's own standing water
            EvoArid.Init(data);                                         // the dry country, from the run's rain map (if it has one)
            world = new EvoWorld(data, 1234);
            if (data.IsPlanet) { groundMat.EnableKeyword("_EVO_SNOW"); plantMat.EnableKeyword("_EVO_SNOW"); grassMat?.EnableKeyword("_EVO_SNOW"); }
            groundMat.EnableKeyword("_EVO_GROUND");                       // bumpy, mottled ground up close
            // the ground, water and rivers worked out on a worker (seconds), so the loader keeps drawing
            var w0 = world; float t0 = tick;
            var prep = System.Threading.Tasks.Task.Run(() => w0.Prepare(t0));
            while (!prep.IsCompleted) yield return null;
            if (prep.IsFaulted) { Fail(prep.Exception.InnerException ?? prep.Exception); yield break; }
            world.Build(groundMat, plantMat, waterMat, tick, riverMat, prep.Result, grassMat);
            Phase("Clouds, stars and aurora");
            yield return null;
            if (data.IsPlanet) { BuildClouds(); BuildRing(); }
            if (data.IsPlanet)
            {
                if (starShader == null) starShader = Shader.Find("Evolution/Stars");
                if (starShader != null) stars = new EvoStars(starShader);
                if (flameShader == null) flameShader = Shader.Find("Evolution/Flame");
                world.fire?.SetFlameShader(flameShader);
                if (plumeShader == null) plumeShader = Shader.Find("Evolution/Plume");
                world.fire?.SetPlumeShader(plumeShader);
                if (auroraShader == null) auroraShader = Shader.Find("Evolution/Aurora");
                if (auroraShader != null) aurora = new EvoAurora(data, auroraShader);
                if (weatherShader == null) weatherShader = Shader.Find("Evolution/Weather");
                if (weatherShader != null) { weather?.Dispose(); weather = new EvoWeatherFx(weatherShader); }
                else Debug.LogWarning("[EvolutionReplay] Evolution/Weather shader missing: no rain or snow falls");
            }
            Phase("Getting the creatures ready");
            yield return null;
            creatures = new EvoCreatures(data, world, creatureMat);
            if (data.IsPlanet)
            {
                var airMat = new Material(vertexLitShader) { enableInstancing = true, name = "Evo Air" };      // motes, fireflies, seed pods
                airMat.SetFloat("_NoBurn", 1f);      // (aloft: a fire under them doesn't char them)
                ambient = new EvoAmbient(data, world, airMat);
                markerMat = airMat;
            }
            Phase("Light, camera and timeline");
            yield return null;
            lighting = new EvoLighting(cam);
            if (tiltShiftShader == null) tiltShiftShader = Shader.Find("Hidden/Evolution/TiltShift");
            tilt = new EvoTiltShift(tiltShiftShader, cam);
            rays = new EvoSunRays(cam);
            if (paperShader == null) paperShader = Shader.Find("Hidden/Evolution/Paper");
            paper = new EvoPaper(paperShader, cam);
            SetTiltShift(tiltShift);
            rig = new EvoCameraRig(cam, data, world) { cinematic = startCinematic };
            story = new EvoStory(data, rig);
            if (startStory) story.Start();
            lastTick = tick;
            speedIndex = Mathf.Clamp(speedIndex, 0, Speeds.Length - 1);
            BuildTimelineTexture();
            Phase(null);
            loading = false; ready = true;
            revealStart = Time.realtimeSinceStartup;
            Debug.Log($"[EvolutionReplay] ready in {Time.realtimeSinceStartup - loadStart:0.0}s");
            var steps = new System.Text.StringBuilder("[EvolutionReplay] load steps:");
            steps.Append("  (time, then the longest single frame the main thread was held)");
            foreach (var (text, secs) in loadLog)
                steps.Append($"\n  {secs,6:0.00}s {(loadHitch.TryGetValue(text, out float h) ? h * 1000f : 0f),6:0}ms  {text}");
            Debug.Log(steps.ToString());
        }

        void Fail(System.Exception e)
        {
            loadError = e.Message; data = null; loading = false;
            Debug.LogError($"[EvolutionReplay] {e.Message}");
        }

        static void LogMemory()
        {
            const float MB = 1f / (1024 * 1024);
            Debug.Log($"[EvoMem] t={Time.realtimeSinceStartup / 60f:F0}min managed={System.GC.GetTotalMemory(false) * MB:F0}MB " +
                      $"native={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() * MB:F0}MB reserved={UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() * MB:F0}MB " +
                      $"gfx={UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver() * MB:F0}MB meshes={Resources.FindObjectsOfTypeAll<Mesh>().Length} " +
                      $"textures={Resources.FindObjectsOfTypeAll<Texture>().Length} materials={Resources.FindObjectsOfTypeAll<Material>().Length}");
        }

        void OnDestroy()
        {
            try { simWorker?.Dispose(); simWorker = null; } catch (System.Exception e) { Debug.LogException(e); }
            SaveFinish();
            try { if (EvolutionReplay.Net.EvoNet.Current?.host == true) EvolutionReplay.Net.EvoNet.Stop(); } catch (System.Exception e) { Debug.LogException(e); }   // the world goes, and with it the game others are in
            try { online?.Dispose(); } catch (System.Exception e) { Debug.LogException(e); }
            try { DisposeTerra(); } catch (System.Exception e) { Debug.LogException(e); }
            try { DisposeCraft(); } catch (System.Exception e) { Debug.LogException(e); }
            try { brg?.Dispose(); brg = null; } catch (System.Exception e) { Debug.LogException(e); }
            try { world?.plants?.DisposePool(); soundscape?.Dispose(); soundscape = null; weather?.Dispose(); weather = null; creatures?.Dispose(); tilt?.Dispose(); rays?.Dispose(); paper?.Dispose(); proto?.Dispose(); proto = null; }
            catch (System.Exception e) { Debug.LogException(e); }
            finally
            {
                if (timelineTex != null) Destroy(timelineTex);
                if (liveRun != null)
                {
                    // live runs aren't kept for replay: close the files, then delete everything but the census and event log
                    // (the sim's native memory is freed even if closing the files fails)
                    try { liveRefresh?.Wait(); } catch { }
                    try { liveRun.Finish(); }
                    catch (System.Exception e) { Debug.LogException(e); }
                    finally { liveRun.Dispose(); liveRun = null; EvoWorld.liveWater = null; }
                    CleanLiveFolder(runFolder);
                }
            }
        }

        // ------------------------------------------------------------ live sim
        static readonly string[] LiveKeep = { "census.csv", "events.log", "summary.json", "run_info.json" };

        /// <summary>After a live session: delete the replay snapshots, lineage, water epochs and the rest, keeping only the
        /// small census and event log (useful for checking how a run went).</summary>
        static void CleanLiveFolder(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir)) return;
            long freed = 0;
            try
            {
                foreach (var f in System.IO.Directory.GetFiles(dir, "*", System.IO.SearchOption.AllDirectories))
                {
                    if (System.Array.IndexOf(LiveKeep, System.IO.Path.GetFileName(f)) >= 0 && System.IO.Path.GetDirectoryName(f) == dir) continue;
                    freed += new System.IO.FileInfo(f).Length;
                    System.IO.File.Delete(f);
                }
                foreach (var sub in System.IO.Directory.GetDirectories(dir)) System.IO.Directory.Delete(sub, true);
            }
            catch (System.Exception e) { Debug.LogWarning($"[EvolutionReplay] couldn't tidy the live folder {dir}: {e.Message}"); }
            Debug.Log($"[EvolutionReplay] live run ended (not saved for replay; freed {freed / 1048576f:0} MB). Census and event log kept in {dir}");
        }

        System.Collections.IEnumerator StartLiveSteps()
        {
            Phase("Preparing a new world");
            yield return null;
            // editor: EvoRuns next to Assets; build: the user data folder (on a Mac the parent of dataPath is the .app bundle)
            string root = !string.IsNullOrEmpty(liveRunsFolder) ? liveRunsFolder
                        : Application.isEditor ? System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "EvoRuns")
                        : System.IO.Path.Combine(Application.persistentDataPath, "EvoRuns");
            string dir = System.IO.Path.Combine(root, $"live_seed{liveSeed}_{System.DateTime.Now:yyyyMMdd_HHmmss}");
            var cfg = new SimConfig { seed = liveSeed, ticks = liveTicks, parallel = !liveSerial, predators = livePredators, outDir = dir, live = true,
                                      rampTicks = liveRampTicks, toxins = livePlantPoison,
                                      star = liveStar, n2 = liveN2, o2 = liveO2, co2 = liveCO2, ch4 = liveCH4, leafLight = liveLeafLight,
                                      plantCover = livePlantCover, rainMap = liveRainMap };
            cfg.scavengers = liveScavengers;
            cfg.custom = StartFounder();                  // the menu's starting species, in place of one founding pocket
            if (liveTwoKinds) cfg.swimmers = 0;
            bool joining = GuestConfig(cfg);              // a guest: the host's planet, whatever the menu said
            bool opening = !joining && OpenConfig(cfg);   // a saved world: its planet
            // the planet is built on a worker thread, so the loader keeps drawing; its few Burst jobs come back here to
            // run (PlanetWater.OnMain), one at a time between frames
            var jobs = new System.Collections.Concurrent.ConcurrentQueue<(System.Action work, System.Threading.ManualResetEventSlim done, System.Exception[] error)>();
            int mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            PlanetWater.OnMain = work =>
            {
                if (System.Threading.Thread.CurrentThread.ManagedThreadId == mainThread) { work(); return; }
                var item = (work, new System.Threading.ManualResetEventSlim(false), new System.Exception[1]);
                jobs.Enqueue(item);
                item.Item2.Wait();
                if (item.Item3[0] != null) throw item.Item3[0];
            };
            var jobStarts = new System.Collections.Concurrent.ConcurrentQueue<(System.Func<Unity.Jobs.JobHandle> start, System.Action finish, System.Threading.ManualResetEventSlim done, System.Exception[] error)>();
            var running = new List<(Unity.Jobs.JobHandle h, System.Action finish, System.Threading.ManualResetEventSlim done, System.Exception[] error)>();
            PlanetWater.OnMainJob = (start, finish) =>
            {
                if (System.Threading.Thread.CurrentThread.ManagedThreadId == mainThread) { start().Complete(); finish(); return; }
                var item = (start, finish, new System.Threading.ManualResetEventSlim(false), new System.Exception[1]);
                jobStarts.Enqueue(item);
                item.Item3.Wait();
                if (item.Item4[0] != null) throw item.Item4[0];
            };
            string workerStep = null, shown = null;
            if (showPlanetForming && Application.isPlaying && !Application.isBatchMode && proto == null)
            {
                if (protoplanetShader == null) protoplanetShader = Shader.Find("Hidden/Evolution/Protoplanet");
                if (protoplanetShader != null) proto = new EvoProtoplanet(protoplanetShader);
            }
            // the main thread's side of a worker's task: run what it hands over (OnMain), start and finish its jobs
            // (OnMainJob), show its steps; a frame between each look, so the loader keeps drawing
            System.Collections.IEnumerator Pump(System.Threading.Tasks.Task t)
            {
                while (!t.IsCompleted)
                {
                    while (jobs.TryDequeue(out var job))
                    {
                        try { job.work(); } catch (System.Exception ex) { job.error[0] = ex; }
                        job.done.Set();
                    }
                    while (jobStarts.TryDequeue(out var js))                 // start the worker's jobs...
                    {
                        try { running.Add((js.start(), js.finish, js.done, js.error)); }
                        catch (System.Exception ex) { js.error[0] = ex; js.done.Set(); }
                    }
                    for (int q = running.Count - 1; q >= 0; q--)               // ...and hand back the ones that are done
                    {
                        var rj = running[q];
                        if (!rj.h.IsCompleted) continue;
                        try { rj.h.Complete(); rj.finish(); } catch (System.Exception ex) { rj.error[0] = ex; }
                        rj.done.Set();
                        running.RemoveAt(q);
                    }
                    var ws = workerStep;
                    if (ws != null && ws != shown) { shown = ws; Phase(ws); }
                    yield return null;
                }
                if (t.IsFaulted) throw t.Exception.InnerException ?? t.Exception;
            }
            try
            {
                var build = System.Threading.Tasks.Task.Run(() => SimRun.MakeWorld(cfg, st => workerStep = st, w => forming = w));
                for (var e = Pump(build); e.MoveNext();) yield return e.Current;
                // plants and animals on a worker too (growing the founder trees is most of it): the planet keeps forming meanwhile
                var world = build.Result;
                workerStep = "Sowing plants and placing the first animals";
                var sow = System.Threading.Tasks.Task.Run(() => SimRun.FromWorld(cfg, world.rng, world.water));
                for (var e = Pump(sow); e.MoveNext();) yield return e.Current;
                liveRun = sow.Result;
                if (!joining && !opening) ApplyStartShapes();
            }
            finally
            {
                PlanetWater.OnMain = null; PlanetWater.OnMainJob = null;
                foreach (var rj in running) { rj.h.Complete(); rj.done.Set(); }    // never leave a job (or the worker) hanging
            }
            if (proto != null && waitForPlanetForming && !proto.Formed)
            {   // let the planet finish forming on screen (the rest of the loading runs on this thread and would stall it)
                Phase("The world takes shape");
                float giveUp = Time.realtimeSinceStartup + 30f;
                yield return null;                                                   // (the key that began it isn't a skip)
                while (!proto.Formed && Time.realtimeSinceStartup < giveUp && !SkipPressed()) yield return null;
            }
            forming = null;
            Phase("Letting the first animals move");
            yield return null;
            while (liveRun.tick < 3 * liveRun.cfg.replayEvery) liveRun.Tick();      // a few snapshots to start from
            liveRun.Flush(out long lineageBytes, out byte[] alive);
            Phase("Telling the species apart");
            yield return null;
            var liveSlots = new RunPrepare.LiveSlots();
            RunPrepare.Prepare(dir, 24, null, liveSlots, lineageBytes, alive);
            RunPrepare.Forget(dir);                                                   // from here on the live analysis carries it
            liveAnalysis = new RunPrepare.LiveAnalysis(liveSlots);
            Phase("Loading the first moments");
            yield return null;
            var snaps = new List<Snapshot>(liveRun.feed.snapshots);
            liveRun.feed.Clear(); liveRun.feed.snapshots.AddRange(snaps);           // the rest came in through the files
            var d = ReplayData.Load(dir);
            liveRun.writeReplay = false;          // not saved for replay: from here on, history is kept in memory (a window of it)
            d.BeginLive();
            d.PullLive(liveRun);
            runFolder = dir;
            if (joining) for (var e = GuestJoinSteps(d); e.MoveNext();) yield return e.Current;
            if (opening) for (var e = LoadSteps(d); e.MoveNext();) yield return e.Current;
            lastRefresh = liveRun.tick;
            Debug.Log($"[EvolutionReplay] live sim started: seed {liveSeed}, working in {dir}");
            data = d;
        }

        // no graphics: the camera keeps running (Unity warns "No cameras rendering" without one) but sees nothing
        // and clears to a plain backdrop, with post-processing off; all restored when the view comes back
        bool camBlank;
        int savedMask;
        CameraClearFlags savedClear;
        Color savedBg;
        bool savedPost;

        void ApplyNoGraphicsCamera(bool blank)
        {
            if (cam == null || blank == camBlank) return;
            camBlank = blank;
            var extra = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (blank)
            {
                savedMask = cam.cullingMask; savedClear = cam.clearFlags; savedBg = cam.backgroundColor;
                savedPost = extra != null && extra.renderPostProcessing;
                cam.cullingMask = 0;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.Lerp(EvoPalette.Get(8), EvoPalette.Get(9), 0.4f);
                if (extra != null) extra.renderPostProcessing = false;
                if (tilt != null) tilt.enabled = false;
            }
            else
            {
                cam.cullingMask = savedMask; cam.clearFlags = savedClear; cam.backgroundColor = savedBg;
                if (extra != null) extra.renderPostProcessing = savedPost;
                if (tilt != null) tilt.enabled = tiltShift;
            }
        }

        void LiveStep()
        {
            // keep the sim a little ahead of the playhead, within the frame budget
            // (no graphics: flat out, as far as the frame budget allows, whatever the playhead)
            // (live view, an animal taken over: one tick past the playhead, which is the sim's own clock; see EvoPossession)
            float lead = Mathf.Max(3 * data.every, playing ? Speeds[speedIndex] : 0f);
            bool flat = NoGraphicsNow;
            if (flat && liveStepEnd >= 0f)
            {   // what the rest of the last frame cost (an odd long stall counts for no more than 50 ms)
                float off = Mathf.Min(50f, (Time.realtimeSinceStartup - liveStepEnd) * 1000f);
                offFrameMs = offFrameMs < 0f ? off : Mathf.Lerp(offFrameMs, off, 0.2f);
            }
            float budget = flat ? NoGraphicsBudget() : liveBudgetMs;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long lp = EvoFrameProf.Now;
            if (liveView)
            {
                long need = (long)Mathf.Floor(tick) + 1;
                while (!liveRun.Done && liveRun.tick < need && sw.Elapsed.TotalMilliseconds < budget) { if (!TickWaits) break; possess.BeforeTick(liveRun); if (!SimTick()) break; possess.OnTicked(liveRun); }
            }
            else
            {
                long cap = flat && stopAtTick >= 0 ? stopAtTick : long.MaxValue;     // no graphics: never past the stop tick
                while (!liveRun.Done && liveRun.tick < cap && (flat || Guest || liveRun.tick < tick + lead) && sw.Elapsed.TotalMilliseconds < budget) if (!SimTick()) break;
            }
            EvoFrameProf.Lap(EvoFrameProf.L_TICKS, ref lp);
            // how fast the sim is going (ticks per real second, over the last second or so)
            // (measured every quarter second, smoothed over about a second)
            float now = Time.realtimeSinceStartup;
            if (rateT0 < 0f) { rateT0 = now; rateTick0 = liveRun.tick; }
            else if (now - rateT0 >= 0.25f)
            {
                float inst = (liveRun.tick - rateTick0) / (now - rateT0);
                simRate = simRate > 0f ? Mathf.Lerp(simRate, inst, 0.35f) : inst;
                rateT0 = now; rateTick0 = liveRun.tick;
            }
            // (no graphics: frames are short and nothing is drawn, so merge only 4 times a second; PullLive grows the
            // death and story lists by copying them, which adds up over a long run)
            if (!flat || now >= nextPullAt) { data.PullLive(liveRun); nextPullAt = now + 0.25f; }
            EvoFrameProf.Lap(EvoFrameProf.L_PULL, ref lp);
            if (liveRefresh != null && liveRefresh.IsCompleted)
            {
                if (liveRefresh.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) { data.ApplySpecies(liveRefresh.Result); BuildTimelineTexture(); NetSpecies(); }
                else Debug.LogException(liveRefresh.Exception);
                liveRefresh = null;
                // wait twice as long as it took before the next, so it never holds a core more than a third of the time
                // (it reads only what is new, so it stays quick). Only the species display waits; the sim doesn't use it.
                refreshAllowedAt = Time.realtimeSinceStartup + 2f * (Time.realtimeSinceStartup - refreshStarted);
            }
            if (liveRefresh == null && !Guest && liveRun.tick - lastRefresh >= liveRefreshTicks && Time.realtimeSinceStartup >= refreshAllowedAt)
            {
                refreshStarted = Time.realtimeSinceStartup;
                liveRun.Flush(out long lineageBytes, out byte[] alive);
                lastRefresh = liveRun.tick;
                string dir = runFolder; var la = liveAnalysis;
                liveRefresh = System.Threading.Tasks.Task.Run(() => RunPrepare.AnalyseLive(dir, la, 24, lineageBytes, alive));
            }
            EvoFrameProf.Lap(EvoFrameProf.L_ANALYSE, ref lp);
            liveStepEnd = flat ? Time.realtimeSinceStartup : -1f;
        }

        /// <summary>No graphics: how long the sim may run this frame. Short frames let the card redraw often, but each
        /// frame has its own cost (the card, the editor); the frame is made just long enough that this cost stays near
        /// NoGraphicsOffShare of the time (at least NoGraphicsMinMs, at most noGraphicsBudgetMs).</summary>
        float NoGraphicsBudget()
        {
            if (offFrameMs < 0f) return Mathf.Min(noGraphicsBudgetMs, 60f);
            return Mathf.Clamp(offFrameMs * (1f - NoGraphicsOffShare) / NoGraphicsOffShare, NoGraphicsMinMs, noGraphicsBudgetMs);
        }

        /// <summary>Planet: the cloud layer, a shell above the ground cloudy where the weather map rains.</summary>
        Material cloudMat;
        float cloudOpacity = 0.8f;

        void BuildClouds()
        {
            if (cloudShader == null) cloudShader = Shader.Find("Evolution/Clouds");
            if (cloudShader == null) return;
            var ico = Prim.Icosphere(4);
            float r = data.planet.R + 64f;                 // the cloud deck (the top of the air: an eruption's plume, ~130 m, stands through it)
            var v = new Vector3[ico.v.Length];
            for (int i = 0; i < v.Length; i++) v[i] = ico.v[i] * r;
            var m = new Mesh { name = "Evo Clouds", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = v; m.triangles = ico.t; m.RecalculateNormals(); m.RecalculateBounds();
            var go = new GameObject("Evo Clouds");
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = cloudMat = new Material(cloudShader) { name = "Evo Clouds" };
            cloudOpacity = cloudMat.GetFloat("_Opacity"); cloudFadeSet = -1f;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Planet: a banded ring round the equator, tilted a little: a pale arc across the sky.</summary>
        void BuildRing()
        {
            if (ringShader == null) ringShader = Shader.Find("Evolution/Ring");
            if (ringShader == null) return;
            const int seg = 256;
            float r0 = data.planet.R * 1.75f, r1 = data.planet.R * 2.6f;
            var v = new Vector3[seg * 2]; var uv = new Vector2[seg * 2]; var t = new int[seg * 6];
            for (int i = 0; i < seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v[i * 2] = d * r0; v[i * 2 + 1] = d * r1;
                uv[i * 2] = new Vector2(0, 0); uv[i * 2 + 1] = new Vector2(1, 0);
                int j = (i + 1) % seg;
                t[i * 6] = i * 2; t[i * 6 + 1] = i * 2 + 1; t[i * 6 + 2] = j * 2;
                t[i * 6 + 3] = j * 2; t[i * 6 + 4] = i * 2 + 1; t[i * 6 + 5] = j * 2 + 1;
            }
            var m = new Mesh { name = "Evo Ring" };
            m.vertices = v; m.uv = uv; m.triangles = t; m.RecalculateBounds();
            var go = new GameObject("Evo Ring");
            go.transform.rotation = Quaternion.Euler(18f, 0f, 9f);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = new Material(ringShader) { name = "Evo Ring" };
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Tilt-shift and depth of field both blur by distance; only one is on at a time.</summary>
        public void SetTiltShift(bool on)
        {
            tiltShift = on && tilt != null && tilt.Available;
            if (tilt != null) tilt.enabled = tiltShift;
            if (tiltShift) lighting.depthOfField = false;
        }

        /// <summary>Finish a tick started at the end of the last frame (LateUpdate) before anything reads the sim.</summary>
        void SettleLive()
        {
            simWorker?.Settle();
            if (liveRun == null || !liveRun.InFlight) return;
            liveRun.EndTick();
            if (owedOnTicked) { owedOnTicked = false; possess.OnTicked(liveRun); }
        }

        void LateUpdate() => ReleaseLive(Time.deltaTime, 0);

        /// <summary>Start the ticks the next frame will need, to run while this frame is drawn. Taken over: up to the tick
        /// the playhead reaches next frame (no extra input lag); watching: within the usual lead. On the sim's thread
        /// (simThread) they run whole until SettleLive takes the sim back; the old way only one tick's jobs overlap.</summary>
        void ReleaseLive(float dt, int site)
        {
            if (Guest || !overlapTicks || data == null || !ready || liveRun == null || liveRun.Done || liveRun.InFlight || NoGraphicsNow || !playing) return;
            if (simWorker != null && simWorker.Busy) return;
            long target; bool ctl = liveView;
            if (liveView)
            {
                if (!possess.Active || journalOpen || creatorOpen) return;
                float next = tick + CtlSpeeds[Mathf.Clamp(controlSpeedIndex, 0, CtlSpeeds.Length - 1)] * dt;
                target = (long)Mathf.Floor(next) + 1;
            }
            else if (!story.active)
            {
                float next = tick + Speeds[speedIndex] * dt, lead = Mathf.Max(3 * data.every, Speeds[speedIndex]);
                target = (long)Mathf.Ceil(next + lead);
            }
            else return;
            if (liveRun.tick >= target) return;
            if (simThread && !noSimThread) { (simWorker ??= new LiveSimWorker()).Release(liveRun, ctl ? possess : null, target, 250.0, site); return; }
            if (ctl) { possess.BeforeTick(liveRun); liveRun.BeginTick(); owedOnTicked = true; }
            else liveRun.BeginTick();
        }

        static bool SkipPressed()
        {
            var kb = Keyboard.current; var ms = Mouse.current;
            return (kb != null && kb.anyKey.wasPressedThisFrame) || (ms != null && ms.leftButton.wasPressedThisFrame);
        }

        /// <summary>The loader's planet (centre and radius in GUI pixels; the same in LoaderGUI and the tick).</summary>
        static void ProtoLayout(out float cx, out float cy, out float r)
        {
            float W = Screen.width, H = Screen.height;
            r = Mathf.Min(H * 0.27f, W * 0.27f); cx = W * 0.5f; cy = H * 0.4f;
        }

        void Update()
        {
            SettleLive();                               // the sim is this thread's again (its thread ran on while the last frame was drawn)
            EvoDisplay.Tick();                          // F11: fullscreen / window
            SaveFrame();                                // a world being saved (EvoReplayDirector.Save)
            NetFrame();                                 // playing together: messages in and out (EvoReplayDirector.Net)
            online?.Tick();                             // the library's creature pictures (drawn into textures, so not in OnGUI)
            if (proto != null)
            {
                if (loading || revealStart >= 0f) { ProtoLayout(out _, out _, out float pr); proto.Tick(forming?.sketch, pr * 1.25f); }
                else { proto.Dispose(); proto = null; }               // the world is in: the loader's planet is done with
            }
            if (logMemory && Time.realtimeSinceStartup >= nextMemLog) { nextMemLog = Time.realtimeSinceStartup + 60f; LogMemory(); }
            if (data == null || !ready) return;
            if (liveRun != null && !liveRun.InFlight)
            {
                liveRun.TerraFrame();                   // the water after the world tools reshaped the land (holes filling)
                world.TakeLiveWater(liveRun.water);     // and the water's surface after it, at once
            }
            var kb = Keyboard.current;
            bool ctl = possess.Active;
            rig.toolMouse = false;                      // (the world tools take the left button again below, while one is in use)
            rig.possessed = ctl;                        // set before the keys, so the Esc that lets go doesn't also stop following
            TownFrame();                                // editing the village: the camera looks down, the pointer picks things up (EvoReplayDirector.Town)
            CraftFrame();                               // the craft table: zoom into the nest, then its own scene (EvoReplayDirector.Craft)
            OnlineFrame();
            if (kb != null && !(stopFieldFocused && NoGraphicsNow) && !OnlineOpen && !IntroKeys(kb))
            {
                // taken over, Space bites and the arrows steer (EvoPossession); P pauses; C / V would take the camera away
                if (!ctl && !Guest && kb.spaceKey.wasPressedThisFrame) playing = !playing;
                bool choosing = ctl && (possess.choosing || possess.Planning || possess.Crafting);   // (the village view has Enter and Esc)
                bool creatorKey = ctl && !choosing && !(journalOpen && nameEditing) && liveRun != null && !Guest && CreatorKeys(kb);
                if (ctl && !Guest && !choosing && !creatorOpen && !(journalOpen && nameEditing) && kb.pKey.wasPressedThisFrame) playing = !playing;
                if (Guest) { }                                           // (the pace is the host's)
                else if (ctl)
                {
                    if (kb.leftBracketKey.wasPressedThisFrame) controlSpeedIndex = Mathf.Max(0, controlSpeedIndex - 1);
                    if (kb.rightBracketKey.wasPressedThisFrame) controlSpeedIndex = Mathf.Min(CtlSpeeds.Length - 1, controlSpeedIndex + 1);
                }
                else
                {
                    if (kb.leftBracketKey.wasPressedThisFrame) speedIndex = Mathf.Max(0, speedIndex - 1);
                    if (kb.rightBracketKey.wasPressedThisFrame) speedIndex = Mathf.Min(Speeds.Length - 1, speedIndex + 1);
                }
                if (!ctl && liveRun == null && kb.rightArrowKey.wasPressedThisFrame) tick += EvoLighting.DayTicks;   // (live play is always now)
                if (!ctl && liveRun == null && kb.leftArrowKey.wasPressedThisFrame) tick -= EvoLighting.DayTicks;
                if (!ctl && kb.cKey.wasPressedThisFrame) { rig.cinematic = !rig.cinematic; if (rig.cinematic) story.Stop(); }
                if (!ctl && kb.vKey.wasPressedThisFrame) ToggleStory();
                if (!ctl) SpeciesTimelineKeys(kb);
                if (!choosing && !creatorOpen && !EvoDisplay.AltHeld && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) { if (ctl) LetGo("You let go"); else TakeOver(); }
                bool typing = journalOpen && nameEditing;                    // keys go to the name field
                if (ctl && !choosing && !typing && !creatorKey && !creatorOpen && kb.escapeKey.wasPressedThisFrame) { if (journalOpen) ToggleJournal(); else LetGo("You let go"); }
                if (ctl && !choosing && !typing && !creatorOpen && kb.jKey.wasPressedThisFrame) ToggleJournal();
                if (gameOverText != null && (kb.enterKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)) gameOverText = null;
                if (kb.escapeKey.wasPressedThisFrame) story.Stop();
                if (!ctl && kb.fKey.wasPressedThisFrame) { lighting.depthOfField = !lighting.depthOfField; if (lighting.depthOfField) SetTiltShift(false); }
                if (!townView && kb.tKey.wasPressedThisFrame) SetTiltShift(!tiltShift);
                if (!ctl && kb.gKey.wasPressedThisFrame) globe = !globe;           // (controlling: G picks things up)
                if (!townView && kb.lKey.wasPressedThisFrame) lighting.fullSun = !lighting.fullSun;
                if (kb.hKey.wasPressedThisFrame) showUI = !showUI;
                if (kb.nKey.wasPressedThisFrame && liveRun != null && !Together) noGraphics = !noGraphics;
            }
            CheckPossession();
            // no graphics (live): nothing is drawn, the sim runs flat out and the playhead stays at its newest tick
            ApplyNoGraphicsCamera(NoGraphicsNow);
            if (NoGraphicsNow)
            {
                LiveStep();
                if (stopAtTick >= 0 && liveRun.tick >= stopAtTick)
                {   // the stop tick is reached: stop the speed-up, bring the graphics back, paused at the newest tick
                    stopAtTick = -1; stopText = "";
                    noGraphics = false; playing = false;
                    data.PullLive(liveRun); nextPullAt = 0f;
                }
                tick = Mathf.Max(data.FirstTick, data.LastTick - data.every);
                lastTick = tick;                            // no flood of old event banners when it comes back
                return;
            }
            float dt = Time.deltaTime;
            NextBanner();
            if (liveRun != null)
            {
                if (liveView && !possess.Active) EndLiveView();
                else if (!liveView && possess.Active) BeginLiveView();
            }
            if (liveView)
            {
                // an animal taken over: the playhead is the sim's clock and the sim is stepped to just past it, so the
                // keys act on the next tick and everyone is drawn where the sim has them
                float t0 = tick;
                possess.paused = !playing;
                possess.cover = world.cover;
                possess.drawnAt = creatures != null ? creatures.DrawnAt : null;
                possess.heldTip = creatures != null ? creatures.HeldTip : null;
                possess.heldDrawn = creatures != null ? creatures.HeldDrawn : null;
                possess.fire = world.fire;
                creatures.heldLit = possess.Lit ? possess.TorchStrength : 0f;
                if (possess.Holding) world.cover?.RenderIcons();             // the held thing's picture for the slot
                if (!journalOpen && !creatorOpen && !OnlineOpen) possess.ApplyInput(liveRun, data, dt);
                else if (Together) possess.Idle(liveRun);                    // (the world goes on meanwhile)
                if (Guest) GuestHands();
                controlSpeedIndex = Mathf.Clamp(controlSpeedIndex, 0, CtlSpeeds.Length - 1);
                if (Guest) tick += GuestRate(GuestAhead) * dt;
                else if (playing) tick += CtlSpeeds[controlSpeedIndex] * dt;
                LiveStep();
                tick = Mathf.Clamp(tick, liveRun.tick - 1, liveRun.tick);      // can't draw past the sim (if it falls behind, wait)
                possess.AfterTick(liveRun, data, tick);
                if (possess.choosing && !wasChoosing) { if (journalOpen) ToggleJournal(); if (!Together) playing = false; }
                else if (!possess.choosing && wasChoosing && !Together) playing = true;
                wasChoosing = possess.choosing;
                creatures.heldId = possess.Holding ? possess.id : -1;      // what you hold, drawn in your grasping hand
                creatures.heldItem = possess.held;
                creatures.throwId = possess.ThrowT >= 0f ? possess.id : -1; creatures.throwT = possess.ThrowT;
                creatures.heldChain = (possess.Holding || possess.ThrowT >= 0f) && possess.Slot >= 0 ?   // (the arm follows through a throw)
                     EvoPossession.GraspLimb(liveRun.k, possess.Slot) : -1;
                if (possess.Active && !townView) rig.followId = possess.FocusId;       // you (an heir, a swap), or the one you're looking at while choosing
                else if (possess.gameOver != null)
                {
                    if (Guest) GuestNeedsBody(); else { gameOverText = possess.gameOver; gameOverUntil = Time.realtimeSinceStartup + 20f; }
                    possess.gameOver = null;
                    if (journalOpen) ToggleJournal();
                }
                foreach (var n in possess.notices) if (townView) TownSay(n, false); else Notify(n);
                possess.notices.Clear();
                Step(dt, tick - t0, MouseOverUI() || creatorOpen || townWheel);    // the den studio steers the camera itself
                CreatorFrame();
                return;
            }
            if (liveRun != null) LiveStep();
            if (Guest) GuestHands();
            if (liveRun != null && !Guest) TerraUpdate(dt);       // the world tools (zoomed out over the planet)
            float before = tick;
            if (playing && story.active) tick = story.Advance(tick, dt, animals);
            else if (Guest) tick += GuestRate(liveRun.tick - tick - 3f * data.every) * dt;
            else if (playing) tick += Speeds[speedIndex] * dt;
            if (tick >= data.LastTick - data.every) { tick = data.LastTick - data.every; if (liveRun == null || liveRun.Done) playing = false; }   // live: wait for the sim
            tick = Mathf.Max(tick, data.EarliestTick);    // live play forgets snapshots older than its window
            Step(dt, tick - before, MouseOverUI());
        }

        /// <summary>One frame: sample the replay, move the camera, light the world, draw the animals.</summary>
        public void Step(float dt, float dTicks, bool blockMouse = false, bool draw = true)
        {
            long fp = EvoFrameProf.Now;
            if (liveView)
            {
                possess.Sample(tick, animals, liveRun, data); rig.chaseDir = creatorOpen ? Vector3.zero : possess.chaseDir;
                // you (and the ones you're choosing between) in your own bodies, not the species' average
                possess.Bodies(liveRun, data, creatures, personalMap);
                if (personalMap.Count > 0)
                    for (int i = 0; i < animals.Count; i++)
                        if (personalMap.TryGetValue(animals[i].id, out int pb) && creatures.PersonalReady(pb))
                        { var a = animals[i]; a.species = creatures.PersonalBase + pb; animals[i] = a; }
                IntroStep(dt);                           // the opening: you drawn as your ancestors, the camera flown
            }
            else data.Sample(tick, animals);
            EvoFrameProf.Lap(EvoFrameProf.SAMPLE, ref fp);
            if (liveRun != null && drawMorphs)
            {   // live: each species as the body plans its members really have (EvoMorphs), not one average body
                morphs.Update(liveRun, data, creatures);
                for (int i = 0; i < animals.Count; i++)
                {
                    var a = animals[i];
                    if (a.species >= creatures.PersonalBase) continue;       // already in its own body
                    if (morphs.Slot(a.id, creatures, out int ms)) { a.species = ms; animals[i] = a; }
                }
            }
            afterSample?.Invoke(animals);
            EvoFrameProf.Lap(EvoFrameProf.MORPHS, ref fp);
            long kp = fp;
            rig.Update(dt, animals, creatures, blockMouse);
            EvoFrameProf.Lap(EvoFrameProf.K_RIG, ref kp);
            if (rig.clicked.HasValue)
            {   // taken over: a click on the ground is somewhere to go
                if (liveView && possess.Active && !possess.choosing && !creatorOpen && !journalOpen) possess.MoveTo(rig.clicked.Value, rig.clickRun);
                rig.clicked = null;
            }
            // the globe bend, centred under the camera (shaders read these; so do glow lights and picking)
            // a planet run is really round: no fake globe bend; its climate drives snow, clouds and ice
            float bend = globe && !data.IsPlanet ? 1f / (2f * Mathf.Max(50f, globeRadius)) : 0f;
            Shader.SetGlobalFloat(CurveId, bend);
            // the water's soft waterline reads the scene's depth: only where the pipeline makes one
            var urp = UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
            Shader.SetGlobalFloat("_EvoWaterSoft", urp != null && urp.supportsCameraDepthTexture ? 1f : 0f);
            if (data.IsPlanet) data.planet.UploadShaderGlobals(tick); else Shader.SetGlobalFloat("_EvoPlanetR", 0f);
            Shader.SetGlobalVector(CurveCenterId, cam.transform.position);
            EvoFrameProf.Lap(EvoFrameProf.K_GLOBALS, ref kp);
            // what the camera can see this frame: creatures, plants and ground cover skip the rest (EvoCull)
            EvoCull.Begin(cam, lighting?.sun, data.IsPlanet, bend, cam.transform.position);
            (brg ??= new EvoBRG()).BeginFrame();                // this frame's instanced draws (EvoBRG)
            EvoFrameProf.Lap(EvoFrameProf.K_CULL, ref kp);
            world.Follow(rig.target);
            EvoFrameProf.Lap(EvoFrameProf.K_FOLLOW, ref kp);
            EvoFrameProf.Lap(EvoFrameProf.CAMERA, ref fp);
            world.UpdateWater(tick, syncWorld);
            EvoFrameProf.Lap(EvoFrameProf.WATER, ref fp);
            // live, at the present: fruit straight from the sim every frame (a plant you eat from empties as you eat)
            world.plants.liveFruit = liveRun != null && tick >= liveRun.tick - 2 * data.every ? liveFruitFn ??= LiveFruit : null;
            world.plants.Draw(tick, rig.target, data.IsPlanet ? float.MaxValue : 360f, draw);
            EvoFrameProf.Lap(EvoFrameProf.PLANTS, ref fp);
            HomeVisuals();
            EvoFrameProf.Lap(EvoFrameProf.HOME, ref fp);
            if (world.cover != null)
            {
                world.cover.synchronous = syncWorld;                       // stills: the whole floor in view at once
                if (data.IsPlanet) world.cover.SetPushers(animals, cam.transform.position, 0.75f, creatures != null ? creatures.BodyRadius : null);   // the grass leans away from them
                world.cover.Draw(rig.target, cam.transform.position, tick, draw);
            }
            EvoFrameProf.Lap(EvoFrameProf.COVER, ref fp);
            if (draw) world.nests?.Draw(tick, cam.transform.position);
            if (draw) world.fire?.Draw(tick, cam.transform.position, liveRun, creatures);    // (before the creatures: its glow lights go up with theirs)
            EvoFrameProf.Lap(EvoFrameProf.NESTS_FIRE, ref fp);
            ambient?.Draw(rig.target, Vector3.Distance(cam.transform.position, rig.target), tick, draw);
            if (ambientSound && Application.isPlaying && !Application.isBatchMode)
            {
                soundscape ??= new EvoSoundscape();
                soundscape.volume = ambientVolume;
                CampSound(soundscape);
                soundscape.Update(data, world, rig.target, cam.transform.position, tick, dt);
            }
            else if (soundscape != null) { soundscape.Dispose(); soundscape = null; }
            if (draw && markerMat != null) possess.DrawMarker(markerMat, cam.transform.position, dt);
            if (draw) weather?.Draw(data, cam.transform.position, rig.target, tick, dt);
            EvoFrameProf.Lap(EvoFrameProf.AMBIENT, ref fp);
            tilt.FocusOn(rig.target);
            if (rays != null) { rays.enabled = sunRays && cam.cullingMask != 0 && (paper == null || !paper.enabled); rays.strength = sunRaysStrength; }
            lighting.nightBrightness = nightBrightness;
            lighting.Apply(tick, rig.target, Vector3.Distance(cam.transform.position, rig.target), data.planet, cam.transform.position);
            if (stars != null && draw) stars.Draw(cam.transform.position, lighting.starVisibility, lighting.skySpin);
            if (aurora != null && draw && !lighting.fullSun)
            {
                bool hOn = HomeAvailable(out var hP, out var hm);
                aurora.Draw(tick, cam.transform.position, colonies?.colonies, hOn, hP, hOn ? hm.stage : 0, hOn ? hm.colour : default);
            }
            EvoFrameProf.Lap(EvoFrameProf.LIGHT_SKY, ref fp);
            if (liveRun != null) FillColours();
            EvoFrameProf.Lap(EvoFrameProf.COLOURS, ref fp);
            // the fruit you're eating: the animation goes for one real fruit and plays out over the bout
            creatures.playerEat = liveView && possess.Active
                ? new EvoCreatures.PlayerEat { id = possess.id, plant = possess.EatPlant, serial = possess.EatSerial, t = possess.Eating ? possess.EatT01 : -1f }
                : new EvoCreatures.PlayerEat { id = -1, plant = -1, t = -1f };
            // making a home: you scrape the ground out while the ring of stones goes down (EvoNests)
            creatures.homeDig = liveView && possess.Active
                ? new EvoCreatures.HomeDig { id = possess.id, t = possess.HomeGatherT }
                : new EvoCreatures.HomeDig { id = -1, t = -1f };
            creatures.idleLife = idleLife;
            creatures.voices = creatureVoices; creatures.voiceVolume = creatureVoiceVolume;
            creatureWatch.Restart();
            creatures.Draw(animals, rig.target, tick, dTicks, dt, cam, draw);
            creatureWatch.Stop();
            EvoFrameProf.Lap(EvoFrameProf.CREATURES, ref fp);
            if (perfReadout) PerfSample();
            CheckEvents();
            EvoFrameProf.Lap(EvoFrameProf.EVENTS, ref fp);
        }

        float coloursAt = -1f;

        /// <summary>Each living animal's own colour genes, so it's drawn in its own colour, not its species' average
        /// (EvoCreatures.Recolour). Every frame while you play (newborns at once), a few times a second otherwise.</summary>
        void FillColours()
        {
            if (!liveView && Time.realtimeSinceStartup < coloursAt) return;
            coloursAt = Time.realtimeSinceStartup + 0.3f;
            var oc = creatures.ownColour; var ob = creatures.ownBuild;
            oc.Clear(); ob.Clear();
            ref var k = ref liveRun.k;
            int r = EvolutionReplay.Sim.SimTables.G["r"], NG = EvolutionReplay.Sim.SimKernel.NG, fat = EvolutionReplay.Sim.SimTables.G["fat"];
            for (int i = 0; i < EvolutionReplay.Sim.SimKernel.MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int g = i * NG + r, b = i * NG;
                oc[(int)k.ids[i]] = new Vector3((float)k.genes[g], (float)k.genes[g + 1], (float)k.genes[g + 2]);
                // and its own build, drawn within whatever body it wears (EvoCreatures.OwnBuild)
                ob[(int)k.ids[i]] = new Vector4((float)k.genes[b + EvolutionReplay.Sim.SimTables.G_SIZE], (float)k.genes[b + EvolutionReplay.Sim.SimTables.G_BODY_LEN],
                                                (float)k.genes[b + EvolutionReplay.Sim.SimTables.G_BODY_DEPTH], (float)k.genes[b + fat]);
            }
            creatures.PruneColours();
        }

        // ------------------------------------------------------------ taking over an animal (live)
        /// <summary>Take over the followed animal: from now on it moves as the keys say (EvoPossession).</summary>
        void TakeOver()
        {
            if (liveRun == null || NoGraphicsNow) return;
            if (rig.followId < 0) { Notify("Click an animal to follow it, then press Enter to take it over"); return; }
            bool ok = possess.TakeOver(liveRun, data, rig.followId);
            foreach (var n in possess.notices) Notify(n);
            possess.notices.Clear();
            if (!ok) return;
            story.Stop(); rig.cinematic = false;
            playing = true;
            rig.distance = Mathf.Clamp(rig.distance, 4f, 16f); rig.pitch = 18f;
            rig.possessed = true;
            Notify("You're in control · W walk · A/D turn · click to go there · Enter let go");
        }

        /// <summary>From the snapshots to the sim's present: the playhead jumps to the sim's newest tick (the sim normally
        /// runs a little ahead of what is shown, so it's a short step forward).</summary>
        void BeginLiveView()
        {
            liveView = true;
            possess.BeforeTick(liveRun);                 // nothing to come from yet: everyone starts where they are
            tick = liveRun.tick;
        }

        /// <summary>Back to the snapshots: run the sim on until the snapshot after the playhead exists, so the replay can
        /// carry on from exactly here.</summary>
        void EndLiveView()
        {
            liveView = false;
            long need = ((long)Mathf.Floor(tick) / data.every + 2) * data.every;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!liveRun.Done && liveRun.tick < need && sw.Elapsed.TotalMilliseconds < 200) if (!SimTick()) break;
            data.PullLive(liveRun);
        }

        void LetGo(string why)
        {
            if (!possess.Active) return;
            if (possess.choosing && !Guest) playing = true;       // the chooser paused the game
            possess.Release(liveRun);
            wasChoosing = false;
            if (why != null) Notify(why);
        }

        /// <summary>Anything that takes the camera or the present away lets go of the animal.</summary>
        void CheckPossession()
        {
            if (!possess.Active) return;
            // choosing: the camera goes with the card you're on (a click on a card changes it from OnGUI, after Update)
            if (possess.choosing) rig.followId = possess.FocusId;
            if (liveRun == null || NoGraphicsNow) LetGo("You let go");
            else if ((rig.followId != possess.FocusId && !townView && craftPhase == 0) || rig.cinematic || story.active) LetGo("You let go");   // (the village view and the craft table free the camera)
            else if ((liveView || !Guest) && tick < liveRun.tick - 4 * data.every) LetGo("You let go (went back in time)");
        }

        /// <summary>A ring over the animal a bite would go for: coral in reach, faint when too far, green for kin
        /// (never bitten).</summary>
        void BiteReticle()
        {
            if (!possess.BiteTarget(liveRun, out int tid, out _, out int bs)) return;
            foreach (var a in animals)
            {
                if (a.id != tid) continue;
                var wp = creatures.WorldPos(a, rig.target);
                var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(wp + wp.normalized * 0.6f));
                if (sp.z <= 0) return;
                float size = Mathf.Clamp(320f / sp.z, 22f, 72f);
                if (bs == 0) size *= 1f + 0.08f * Mathf.Sin(Time.realtimeSinceStartup * 10f);    // pulses when a bite would land
                var c = bs == 0 ? EvoUI.Coral : bs == 2 ? EvoUI.Leaf : EvoUI.Paper;
                var r = new Rect(sp.x - size / 2, Screen.height - sp.y - size / 2, size, size);
                EvoUI.Round(r, new Color(c.r, c.g, c.b, bs == 1 ? 0.45f : 0.95f), size / 2, bs == 0 ? 3f : 2f);
                string tip = bs == 0 ? "Space: bite" : bs == 2 ? "kin" : null;
                if (tip != null) EvoUI.Shadowed(new Rect(r.center.x - 70, r.yMax + 2, 140, 20), tip, EvoUI.centreSmallLight, c, 1f);
                return;
            }
        }

        /// <summary>A ring over the plant F would eat from: green and pulsing in reach (and while eating), faint when
        /// its fruit is too far, grey when picked clean.</summary>
        System.Func<int, float> liveFruitFn;
        float LiveFruit(int b)
        {
            if (liveRun == null || b < 0 || b >= liveRun.NB) return 0f;
            return liveRun.k.bfallow[b] != 0 ? -1f : (float)(liveRun.k.berries[b] / SimRun.BERRY_MAX);
        }

        void FoodReticle()
        {
            if (!possess.EatTarget(liveRun, out int p, out float ff, out int st) || st == 3) return;
            ref var k = ref liveRun.k;
            var pp = EvoPlanet.ToUnity(new Vector3((float)k.bpos[p * 3], (float)k.bpos[p * 3 + 1], (float)k.bpos[p * 3 + 2]));
            var up = pp.normalized;
            float lift = Mathf.Clamp((float)k.bfh[p], 0.4f, 6f) + 0.4f;                  // about where its fruit hangs
            var wp = up * (world.BaseR + world.HeightP(pp) + lift);
            var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(wp));
            if (sp.z <= 0) return;
            bool eating = possess.Eating && possess.EatPlant == p;
            float size = Mathf.Clamp(300f / sp.z, 20f, 64f);
            if (st == 0 || eating) size *= 1f + 0.08f * Mathf.Sin(Time.realtimeSinceStartup * (eating ? 16f : 8f));
            var c = st == 0 || eating ? EvoUI.Leaf : st == 1 ? EvoUI.Paper : new Color(0.6f, 0.6f, 0.6f, 1f);
            var r = new Rect(sp.x - size / 2, Screen.height - sp.y - size / 2, size, size);
            EvoUI.Round(r, new Color(c.r, c.g, c.b, st == 0 || eating ? 0.95f : 0.45f), size / 2, st == 0 ? 3f : 2f);
            float isz = size * 0.68f;                                                     // the food icon in the ring
            EvoIcons.Draw(new Rect(r.center.x - isz / 2, r.center.y - isz / 2, isz, isz), EvoIcons.Icon.Food, st == 0 || eating ? 1f : 0.6f);
            string tip = eating ? $"eating · {ff * 100f:0}%" : st == 0 ? $"F: eat · fruit {ff * 100f:0}%" : st == 1 ? "fruit · get closer" : "picked clean";
            EvoUI.Shadowed(new Rect(r.center.x - 80, r.yMax + 2, 160, 20), tip, EvoUI.centreSmallLight, c, 1f);
        }

        /// <summary>Controlling an animal with a grasping limb: a ring on the stick or rock G would pick up (nothing shows
        /// without a grasper), or what you hold.</summary>
        void PickReticle()
        {
            if (possess.Looking(liveRun)) LookRings();
            if (!possess.PickTarget(liveRun, out var it)) return;
            var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(it.Pos + it.Pos.normalized * 0.3f));
            if (sp.z <= 0) return;
            float size = Mathf.Clamp(240f / sp.z, 16f, 44f);
            var r = new Rect(sp.x - size / 2, Screen.height - sp.y - size / 2, size, size);
            var c = EvoUI.Sun;
            EvoUI.Round(r, new Color(c.r, c.g, c.b, 0.9f), size / 2, 2.5f);
            string tip = it.IsRock ? "G: pick up rock · hits hardest" : "G: pick up stick · longer reach";
            EvoUI.Shadowed(new Rect(r.center.x - 110, r.yMax + 2, 220, 20), tip, EvoUI.centreSmallLight, c, 1f);
        }

        /// <summary>Testing (editor menu): the fire + hearth kit for the animal you control.</summary>
        public void TestFireKit()
        {
            SettleLive();                                // (an editor menu: any time, the sim's thread may be running)
            if (liveRun == null || !possess.Active) { Debug.Log("Test kit: take over an animal in live play first"); return; }
            possess.TestFireKit(liveRun, data);
        }

        readonly List<EvoGroundCover.Item> lookItems = new List<EvoGroundCover.Item>();
        Vector3 slotSeen; float slotPopAt = -10f;

        /// <summary>Controlling an animal that can hold things: the hand's slot, bottom right. What you hold is shown as a
        /// picture of it (its own mesh, so any kind of thing), with its name and what it does for you; empty, the key.
        /// It pops when something new goes in. Without a grasping limb there's no slot.</summary>
        void InventorySlot()
        {
            if (world.cover == null || !possess.HasGrasper(liveRun)) return;
            bool has = possess.Holding;
            var it = possess.held;
            if (has && it.Pos != slotSeen) { slotSeen = it.Pos; slotPopAt = Time.realtimeSinceStartup; }
            if (!has) slotSeen = Vector3.zero;
            float age = Time.realtimeSinceStartup - slotPopAt;
            float pop = age < 0.45f ? 1f + 0.22f * Mathf.Sin(age / 0.45f * Mathf.PI) * (1f - age / 0.45f) : 1f;
            float S = Mathf.Clamp(Screen.height * 0.085f, 64f, 96f) * pop;
            var c = new Vector2(Screen.width - 30f - S * 0.5f / pop, Screen.height - 60f - S * 0.5f / pop);
            var r = new Rect(c.x - S / 2, c.y - S / 2, S, S);
            EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.5f), 14f * pop);
            var rim = has ? (it.IsRock ? new Color(0.75f, 0.85f, 1f) : EvoUI.Sun) : EvoUI.PaperDim;
            EvoUI.Round(r, new Color(rim.r, rim.g, rim.b, has ? 0.95f : 0.4f), 14f * pop, 2.5f);
            string line1, line2;
            if (has)
            {
                var icon = world.cover.ItemIcon(it);
                var inner = new Rect(r.x + S * 0.1f, r.y + S * 0.1f, S * 0.8f, S * 0.8f);
                if (icon != null) GUI.DrawTexture(inner, icon, ScaleMode.ScaleToFit, true);
                else EvoUI.Shadowed(inner, it.IsRock ? "●" : "/", EvoUI.centreLight, rim, 1f);
                double w = liveRun.k.ctrlWeapon, reach = liveRun.k.ctrlWeaponReach;
                line1 = it.Name;
                line2 = $"+{w * 100:0}% bite" + (reach > 0 ? $" · +{reach:0.0} reach" : "") + " · G throw · Shift+G drop";
                if (possess.Lit)
                {   // burning: the time it has left, and a flame-coloured bar along the slot's foot
                    int sLeft = Mathf.CeilToInt(possess.torchLeft);
                    line1 = $"burning {it.Name} · {sLeft / 60}:{sLeft % 60:00}";
                    var fl = new Color(1f, 0.55f, 0.15f);
                    float f = Mathf.Clamp01(possess.torchLeft / Mathf.Max(1f, possess.torchAll));
                    EvoUI.Round(new Rect(r.x + 6f, r.yMax - 8f, (S - 12f) * f, 4f), new Color(fl.r, fl.g, fl.b, 0.95f), 2f);
                    rim = fl;
                }
            }
            else { line1 = "empty hand"; line2 = "hold G: look · tap G: pick up"; }
            var st = EvoUI.centreSmallLight;
            EvoUI.Shadowed(new Rect(c.x - 120, r.yMax + 3, 240, 18), line1, st, has ? rim : EvoUI.PaperDim, has ? 1f : 0.7f);
            EvoUI.Shadowed(new Rect(c.x - 120, r.yMax + 19, 240, 18), line2, st, EvoUI.PaperDim, 0.7f);
        }

        /// <summary>G held: a soft ring on every stick and stone around you, pulsing, brighter the nearer; the ones
        /// beyond your reach say how far to walk.</summary>
        void LookRings()
        {
            var at = possess.HandsAt(liveRun, out float reach);
            world.cover.ItemsNear(at, EvoPossession.LookRadius, lookItems);
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 6f);
            foreach (var it in lookItems)
            {
                var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(it.Pos + it.Pos.normalized * 0.2f));
                if (sp.z <= 0) continue;
                float d = (it.Pos - at).magnitude;
                bool inReach = d <= reach;
                float near = 1f - Mathf.Clamp01(d / EvoPossession.LookRadius);
                float size = Mathf.Clamp(200f / sp.z, 12f, 36f) * (1f + 0.1f * pulse);
                var r = new Rect(sp.x - size / 2, Screen.height - sp.y - size / 2, size, size);
                var c = it.IsRock ? new Color(0.75f, 0.85f, 1f) : EvoUI.Sun;
                EvoUI.Round(r, new Color(c.r, c.g, c.b, (inReach ? 0.35f : 0.12f) + 0.25f * near * pulse), size / 2, 2f);
                if (near > 0.5f && !inReach)
                    EvoUI.Shadowed(new Rect(r.center.x - 60, r.yMax + 1, 120, 18), $"{it.Name} · {d:0} m", EvoUI.centreSmallLight, c, 0.8f);
            }
        }

        /// <summary>Controlling an animal: a slim see-through strip at the top with the time, the game speed and the keys.</summary>
        void GameStrip()
        {
            float light = Mathf.Max(0, Mathf.Sin(tick / EvoLighting.DayTicks * Mathf.PI * 2));
            string text = $"LIVE  ·  day {Mathf.FloorToInt(tick / EvoLighting.DayTicks) + 1}, {(light > 0.05f ? "daytime" : "night")}  ·  {CtlSpeeds[controlSpeedIndex]:0} ticks/s{(Guest ? "" : "  [ ]")}"
                        + $"  ·  {(journalOpen ? "JOURNAL" : Guest ? (playing ? "host's world" : "PAUSED by the host") : playing ? "P pause" : "PAUSED · P to play")}  ·  J journal  ·  Enter let go";
            if (possess.Holding) text += $"  ·  holding a {possess.held.Name} (G: throw, Shift+G: put down)";
            double load = possess.Carrying(liveRun);
            if (load > 0.05) text += $"  ·  carrying fruit home ({load:0.0})";
            var st = EvoUI.centreSmallLight;
            float w = st.CalcSize(new GUIContent(text)).x + 36f;
            var r = new Rect((Screen.width - w) * 0.5f, 14f, w, 28f);
            EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.38f), 14f);
            GUI.Label(r, text, st);
            gameHud.Pillars(new Vector2(r.xMax + 14f, r.y - 1f), hudInfo.pillars);
        }

        /// <summary>Controlling an animal: the first-step quest under way, top left (gone once they're all done).</summary>
        void QuestCard()
        {
            var qs = possess.quests;
            var q = qs.Current;
            if (q == null) return;
            const float w = 330f, pad = 14f;
            var how = new GUIContent(q.how);
            float hh = EvoUI.small.CalcHeight(how, w - 2 * pad);
            var r = new Rect(16f, 56f, w, 22f + 22f + hh + (q.need > 1 ? 18f : 0f) + 14f);
            EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.5f), 14f);
            float y = r.y + 10f;
            var head = new GUIStyle(EvoUI.centreSmallLight) { alignment = TextAnchor.MiddleLeft };
            head.normal.textColor = EvoUI.Sun;
            GUI.Label(new Rect(r.x + pad, y, w - 2 * pad, 18f), $"{EvoQuests.WaveNames[q.wave]}  ·  {qs.WaveDone(q.wave) + 1} of {qs.WaveCount(q.wave)}", head);
            y += 20f;
            var title = new GUIStyle(EvoUI.bold) { fontSize = 15 };
            title.normal.textColor = EvoUI.Paper;
            GUI.Label(new Rect(r.x + pad, y, w - 2 * pad, 22f), q.title, title);
            y += 24f;
            var sm = new GUIStyle(EvoUI.small);
            sm.normal.textColor = EvoUI.PaperDim;
            GUI.Label(new Rect(r.x + pad, y, w - 2 * pad, hh), how, sm);
            y += hh + 4f;
            if (q.need > 1)
                for (int i = 0; i < q.need; i++)
                {
                    var dot = new Rect(r.x + pad + i * 18f, y + 2f, 12f, 12f);
                    if (i < q.have) EvoUI.Round(dot, EvoUI.Sun, 6f);
                    else EvoUI.Round(dot, new Color(1f, 1f, 1f, 0.5f), 6f, 1.5f);
                }
        }

        void Notify(string text)
        {
            if (introOn) { introHeld.Add(text); return; }    // after the opening
            if (banner == null || Time.realtimeSinceStartup >= bannerUntil - 1f) { banner = text; bannerUntil = Time.realtimeSinceStartup + 4f; }
            else if (bannerQueue.Count < 8) bannerQueue.Enqueue(text);
        }

        void NextBanner()
        {
            if (bannerQueue.Count > 0 && (banner == null || Time.realtimeSinceStartup >= bannerUntil))
            { banner = bannerQueue.Dequeue(); bannerUntil = Time.realtimeSinceStartup + 4f; }
        }

        void ToggleJournal()
        {
            journalOpen = !journalOpen;
            if (Together) return;                       // (never held up while others are here)
            if (journalOpen) { playingBeforeJournal = playing; playing = false; }
            else playing = playingBeforeJournal;
        }

        /// <summary>Where a point in the world is on screen (GUI coordinates); false behind the camera or the globe.</summary>
        bool OnScreen(Vector3 wp, out Vector2 gui)
        {
            gui = default;
            if (data.IsPlanet && Vector3.Dot(wp.normalized, cam.transform.position - wp) < -2f) return false;
            var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(wp));
            if (sp.z <= 0) return false;
            gui = new Vector2(sp.x, Screen.height - sp.y);
            return true;
        }

        bool AnimalOnScreen(int animalId, float lift, out Vector2 gui, out float depth)
        {
            gui = default; depth = 0f;
            foreach (var a in animals)
            {
                if (a.id != animalId) continue;
                var wp = creatures.WorldPos(a, rig.target);
                depth = Vector3.Distance(cam.transform.position, wp);
                return OnScreen(wp + wp.normalized * lift, out gui);
            }
            return false;
        }

        int homeStageShown = -2; Vector3 homePShown; float homeSpreadShown = 1f;
        int coverSig, clearVersion = -1, groundSeen;
        readonly List<EvoWorld.Pad> pads = new List<EvoWorld.Pad>();
        readonly List<(double x, double y, double z, double r)> simClear = new List<(double, double, double, double)>();
        EvoColonies colonies;
        EvoCanopy canopy;

        /// <summary>Live play: hand the player's home to the world (EvoNests draws its stones and cairn, the ground memory
        /// beds the ground round it), and rebuild the floor when the home appears, moves or grows a stage.</summary>
        void HomeVisuals()
        {
            bool on = false; Vector3 pU = default; int stage = 0;
            var h = possess.journal?.current;
            if (liveRun != null && h != null && liveRun.k.homeOn)
            {
                on = true; stage = h.stage;
                pU = EvoPlanet.ToUnity(new Vector3((float)h.x, (float)h.y, (float)h.z));
            }
            if (world.nests != null) { world.nests.homeOn = on; world.nests.homeP = pU; world.nests.homeStage = stage; world.nests.homeBuildT = on ? possess.HomeBuildT : -1f;
                bool gathering = liveView && possess.Active && possess.HomeGatherT >= 0f;
                world.nests.gatherT = gathering ? possess.HomeGatherT : -1f; world.nests.gatherP = possess.HomeGatherAt;
                bool hearthing = liveView && possess.Active && possess.HearthGatherT >= 0f;
                world.nests.hearthGatherT = hearthing ? possess.HearthGatherT : -1f; world.nests.hearthGatherP = possess.HearthGatherAt;
                world.nests.hearthOn = liveRun != null && possess.hearthOn; world.nests.hearthP = possess.hearthAt; world.nests.hearthBuildT = possess.HearthBuildT;
                world.nests.hearthStage = Mathf.Clamp(Mathf.Max(stage, possess.huts.Count >= 6 ? 2 : possess.huts.Count >= 3 ? 1 : 0), 0, 2);      // (it grows with the home, or with the families round it)
                world.nests.hearthPop = h != null ? h.living : 6;
                world.nests.hearthDiet = possess.DietMix(liveRun);
                bool digging = liveView && possess.Active && possess.LarderGatherT >= 0f;
                world.nests.larderGatherT = digging ? possess.LarderGatherT : -1f; world.nests.larderGatherP = possess.LarderGatherAt;
                world.nests.larderOn = liveRun != null && possess.larderOn; world.nests.larderP = possess.larderAt; world.nests.larderBuildT = possess.LarderBuildT;
                world.nests.larderFill = world.nests.larderOn ? LarderFill() : 0f; }
            CampVisuals(on, pU);
            TribeVisuals();
            if (world.fire != null) { world.fire.hearthP = possess.hearthAt; world.fire.hearthLit = liveRun != null && possess.hearthOn && possess.hearthLit ? 1f : 0f; }
            // a new home's nesting ground spreads out from the middle (in steps: each rebuilds the floor round it)
            float bt = on ? possess.HomeBuildT : -1f;
            float spread = bt >= 0f && bt < 3f ? Mathf.Ceil(EaseOut(Mathf.Clamp01(bt / 2.6f)) * 8f) / 8f : 1f;
            var cl = world.plants.clearings;
            cl.Clear();
            if (on) cl.Add((pU, (float)(SimRun.HOME_CLEAR * SimRun.HOME_CLEAR)));
            if (colonies != null)
                foreach (var c in colonies.colonies) { float cr = EvoColonies.ClearRadius(c.stage); cl.Add((c.p, cr * cr)); }
            if (data.IsPlanet)
            {
                long hp = EvoFrameProf.Now;
                canopy ??= new EvoCanopy(data, world.plants);
                canopy.Update(tick);
                EvoFrameProf.Lap(EvoFrameProf.H_CANOPY, ref hp);
                colonies ??= new EvoColonies(data) { isWet = p => world.SpotAt(p).wet || world.UnderRiver(p) };
                colonies.Update(tick);
                EvoFrameProf.Lap(EvoFrameProf.H_COLONIES, ref hp);
                if (world.nests != null) world.nests.colonies = colonies.colonies;
            }
            if (data.IsPlanet)
            {
                // level the ground under what's built (EvoWorld.Pads): the home out past its ring of stones (EvoNests.DrawSite:
                // ring 2.6 + 0.7 a stage, standing stones 0.9 past it), as it spreads; the hearth by its stage; colonies' sites
                pads.Clear();
                if (on) pads.Add(new EvoWorld.Pad(pU, (3.6f + 0.7f * Mathf.Clamp(stage, 0, 3)) * Mathf.Max(0.3f, spread), 4f));
                if (liveRun != null && possess.hearthOn)
                    pads.Add(new EvoWorld.Pad(possess.hearthAt, 1.2f + 0.8f * Mathf.Clamp(stage, 0, 2), 3f));
                if (liveRun != null && possess.larderOn)
                    pads.Add(new EvoWorld.Pad(possess.larderAt, 1.4f, 2.5f));
                CampPads(pads);
                if (colonies != null)
                    foreach (var c in colonies.colonies)
                        if (!on || (c.p - pU).sqrMagnitude > 15f * 15f)
                            pads.Add(new EvoWorld.Pad(c.p, 3.6f + 0.7f * Mathf.Clamp(c.stage, 0, 3), 4f));
                long pp0 = EvoFrameProf.Now;
                if (!possess.townHeld) world.SetPads(pads);        // (a building in hand: levelled where it's put down)
                EvoFrameProf.Lap(EvoFrameProf.H_PADS, ref pp0);
                if (world.groundVersion != groundSeen) { groundSeen = world.groundVersion; world.cover?.Invalidate(); }
            }
            if (world.cover != null && !possess.townHeld)
            {
                // keep the ground clear under the home's bed and each colony's (EvoNests.DrawSite: bed 2.5 m x (1.1 + 0.3 stage))
                var cs = world.cover.sites;
                int before = cs.Count, sig = 0;
                cs.Clear();
                if (on) { cs.Add((pU, (float)SimRun.HOME_CLEAR * Mathf.Max(0.15f, spread))); sig = 1 + stage; }
                if (on && liveRun != null && possess.hearthOn)     // the hearth's floor too (its seats reach ~1.6 m, the oven ~2.5)
                { cs.Add((possess.hearthAt, 1.6f + 0.5f * Mathf.Clamp(stage, 0, 2))); sig = sig * 13 + 5 + Mathf.Clamp(stage, 0, 2); }
                if (on && liveRun != null && possess.larderOn)     // the larder's pit and stones (~1.3 m)
                { cs.Add((possess.larderAt, 1.5f)); sig = sig * 17 + 3 + Mathf.RoundToInt(possess.larderAt.x + 7f * possess.larderAt.z); }
                if (on) CampCover(cs, ref sig);
                if (colonies != null) foreach (var c in colonies.colonies) { cs.Add((c.p, EvoColonies.ClearRadius(c.stage))); sig = sig * 7 + c.stage + 1; }
                if (cs.Count != before || sig != coverSig) world.cover.Invalidate();
                coverSig = sig;
            }
            // live play: the sim keeps the colonies' ground clear too (the home's it clears itself: ClearForHome)
            int campSig = CampClearSig();
            if (liveRun != null && colonies != null && (colonies.version != clearVersion || campSig != campClearSig))
            {
                clearVersion = colonies.version; campClearSig = campSig;
                simClear.Clear();
                foreach (var c in colonies.colonies)
                {
                    var s = EvoPlanet.ToSim(c.p);
                    simClear.Add((s.x, s.y, s.z, EvoColonies.ClearRadius(c.stage)));
                }
                CampClearings(simClear);
                liveRun.SetClearings(simClear);
            }
            if (world.cover != null)
            {
                var m = world.cover.memory;
                m.homeOn = on && spread > 0f; m.homeP = pU; m.homeR = (5f + 2f * stage) * spread;
                int shown = on ? stage : -2;
                if (shown != homeStageShown || (on && (pU - homePShown).sqrMagnitude > 1f)) world.cover.Invalidate();
                else if (on && spread != homeSpreadShown) world.cover.InvalidateNear(pU, 5f + 2f * stage + 2f);
                homeSpreadShown = spread;
                CampPaths(on, pU);
            }
            homeStageShown = on ? stage : -2; homePShown = pU;
        }

        /// <summary>The game's markers in the world: what your young were born with, the one Tab picked out, your home.</summary>
        void GameMarkers()
        {
            ref var k = ref liveRun.k;
            var line = possess.line;
            var small = EvoUI.centreSmallLight;
            // pups with something new (a bud, or genes from another kind), near the camera
            foreach (var kv in line.notes)
            {
                if (!AnimalOnScreen(kv.Key, 1.4f, out var g, out float depth) || depth > 45f) continue;
                var c = kv.Value.hybrid ? EvoUI.Sun : EvoUI.Teal;
                float w = small.CalcSize(new GUIContent(kv.Value.text)).x + 16f;
                var r = new Rect(g.x - w / 2, g.y - 26f, w, 18f);
                EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.45f), 9f);
                EvoUI.Round(new Rect(r.x, r.y, r.width, r.height), new Color(c.r, c.g, c.b, 0.9f), 9f, 1.5f);
                GUI.Label(r, kv.Value.text, small);
            }
            // the one Tab picked out: a teal ring and a small card
            int sel = possess.selected;
            if (sel >= 0 && k.alive[sel])
            {
                int sid = (int)k.ids[sel];
                if (AnimalOnScreen(sid, 0.6f, out var g, out float depth))
                {
                    float size = Mathf.Clamp(340f / Mathf.Max(1f, depth), 24f, 76f);
                    EvoUI.Round(new Rect(g.x - size / 2, g.y - size / 2, size, size), new Color(EvoUI.Teal.r, EvoUI.Teal.g, EvoUI.Teal.b, 0.95f), size / 2, 3f);
                    long age = k.age[sel];
                    float e = (float)(k.energy[sel] / k.stats[sel * SimKernel.NS + 3]);
                    string grown = age >= EvoLineage.Grown ? "grown · hold Tab to become it" : $"grows up in {EvoLineage.Grown - age} ticks";
                    string note = line.notes.TryGetValue(sid, out var nt) ? nt.text : null;
                    string text = $"gen {line.GenOf(sid)} · energy {e * 100f:0}% · {grown}" + (note != null ? "\n" + note : "") + "\nbacked: your heir if you die near it";
                    var st = new GUIStyle(EvoUI.centreSmallLight) { wordWrap = true };
                    var cr = new Rect(g.x - 130f, g.y + size / 2 + 6f, 260f, st.CalcHeight(new GUIContent(text), 248f) + 10f);
                    EvoUI.Round(cr, new Color(0.05f, 0.06f, 0.09f, 0.55f), 10f);
                    GUI.Label(new Rect(cr.x + 6, cr.y + 5, cr.width - 12, cr.height - 10), text, st);
                }
            }
            // home: a marker where it is, or pinned to the screen edge pointing the way
            var home = possess.journal.current;
            if (home != null && k.homeOn)
            {
                var pS = new Vector3((float)home.x, (float)home.y, (float)home.z);
                var pU = EvoPlanet.ToUnity(pS).normalized;
                pU *= data.planet.R + world.WaterOrGroundP(pU * data.planet.R);
                int hs = possess.Slot;
                double d = hs >= 0 ? SimPlanet.Dist3(k.pos[hs * 3], k.pos[hs * 3 + 1], k.pos[hs * 3 + 2], home.x, home.y, home.z) : 0;
                string next = home.Next();
                string label = EvoJournal.StageNames[home.stage] + (next != null ? $" · {next}" : "") + $" · {d:0} away";
                bool vis = OnScreen(pU + pU.normalized * 2f, out var g);
                const float m = 40f;
                if (!vis)
                {
                    // behind: point from the screen centre toward where it is, pinned to the edge
                    var sp = cam.WorldToScreenPoint(pU);
                    var dir = new Vector2(sp.x - Screen.width * 0.5f, -(sp.y - Screen.height * 0.5f));
                    if (sp.z < 0) dir = -dir;
                    if (dir.sqrMagnitude < 1e-3f) dir = Vector2.up;
                    dir.Normalize();
                    float sx = (Screen.width * 0.5f - m) / Mathf.Max(1e-3f, Mathf.Abs(dir.x)), sy = (Screen.height * 0.5f - m) / Mathf.Max(1e-3f, Mathf.Abs(dir.y));
                    g = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f) + dir * Mathf.Min(sx, sy);
                }
                else { g.x = Mathf.Clamp(g.x, m, Screen.width - m); g.y = Mathf.Clamp(g.y, m, Screen.height - m); }
                var hc = home.stage >= 3 ? EvoUI.Sun : home.stage == 2 ? EvoUI.Coral : EvoUI.Teal;
                EvoUI.Round(new Rect(g.x - 7, g.y - 7, 14, 14), new Color(hc.r, hc.g, hc.b, 0.95f), 7f);
                EvoUI.Round(new Rect(g.x - 11, g.y - 11, 22, 22), new Color(1, 1, 1, 0.8f), 11f, 1.5f);
                float w = small.CalcSize(new GUIContent(label)).x + 16f;
                var r = new Rect(Mathf.Clamp(g.x - w / 2, 8f, Screen.width - w - 8f), g.y + 14f, w, 18f);
                EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.45f), 9f);
                GUI.Label(r, label, small);
            }
            NestMarkers(small);
        }

        readonly List<(double d, int q)> nestNear = new List<(double, int)>();

        /// <summary>Clutches near the animal you play (the nearest 10 within 30): what nest, how many eggs, whose (yours, your
        /// kind's, another kind's), and beside one, whether Space smashes it (SimKernel.Smash) or what it would take.</summary>
        void NestMarkers(GUIStyle small)
        {
            ref var k = ref liveRun.k;
            int hs = possess.Slot;
            if (hs < 0 || !k.alive[hs]) return;
            double hx = k.pos[hs * 3], hy = k.pos[hs * 3 + 1], hz = k.pos[hs * 3 + 2];
            nestNear.Clear();
            for (int q = 0; q < SimKernel.NNEST; q++)
            {
                if (k.neggs[q] <= 0) continue;
                double d = SimPlanet.Dist3(k.npos[q * 3], k.npos[q * 3 + 1], k.npos[q * 3 + 2], hx, hy, hz);
                if (d < 30.0) nestNear.Add((d, q));
            }
            if (nestNear.Count == 0) return;
            nestNear.Sort((a, b) => a.d.CompareTo(b.d));
            bool fly = k.flying[hs];
            bool wet = k.wsd[SimPlanet.CellOf(hx, hy, hz, SimKernel.NWW)] > 0f;
            double reach = k.stats[hs * SimKernel.NS + 4] + 1.5;
            long hid = k.ids[hs];
            int gh = hs * SimKernel.NG;
            for (int n = 0; n < nestNear.Count && n < 10; n++)
            {
                var (d, q) = nestNear[n];
                int t = (int)k.ntype[q];
                var pU = EvoPlanet.ToUnity(new Vector3((float)k.npos[q * 3], (float)k.npos[q * 3 + 1], (float)k.npos[q * 3 + 2])).normalized;
                pU *= data.planet.R + world.WaterOrGroundP(pU * data.planet.R) + (t == SimKernel.N_HIGH ? 3f : 0.8f);
                if (!OnScreen(pU, out var g)) continue;
                bool mine = k.nowner[q] == hid;
                int gn = q * SimKernel.NG;
                double cd = System.Math.Abs(k.ngenes[gn + 12] - k.genes[gh + 12]) + System.Math.Abs(k.ngenes[gn + 13] - k.genes[gh + 13]) + System.Math.Abs(k.ngenes[gn + 14] - k.genes[gh + 14]);
                bool kin = cd < SimKernel.KIN_CD;
                long eggs = k.neggs[q];
                string text = $"{SimRun.NestNames[t]} · {eggs} egg{(eggs == 1 ? "" : "s")} · {(mine ? "yours" : kin ? "your kind's" : "another kind's")}";
                if (!mine && d < reach)
                    text += k.SmashReach(hs, q, fly, wet) ? " · Space: smash" :
                            t == SimKernel.N_DEN ? " · needs digging claws" : t == SimKernel.N_SPAWN ? " · in the water" : " · out of reach";
                var c = mine ? EvoUI.Teal : kin ? EvoUI.Sun : EvoUI.Coral;
                float w = small.CalcSize(new GUIContent(text)).x + 16f;
                var r = new Rect(g.x - w / 2, g.y - 9f, w, 18f);
                EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.45f), 9f);
                EvoUI.Round(r, new Color(c.r, c.g, c.b, 0.9f), 9f, 1.5f);
                GUI.Label(r, text, small);
            }
        }

        static readonly (string key, string what)[] PauseKeys = {
            ("W  ·  Shift", "walk  ·  run"),
            ("A / D", "turn"),
            ("click", "go there  ·  Shift / double: run"),
            ("F", "eat from the plant in front of you (it needs fruit; hold to keep eating)"),
            ("Space", "bite  (beside a nest that isn't yours: smash an egg)"),
            ("R", "fly / land  (once your kind has wings)"),
            ("X", "alarm call: warns your kind nearby"),
            ("B", "fed: breed now  ·  not fed: breeding on its own / by hand  ·  by a willing partner: mate"),
            ("Q", "rally call: your kind follows you for a while"),
            ("hold Q", "standing still: make a home here (your kind settles round it)  ·  with a home: build (nest, hearth, larder)"),
            ("Tab", "back the next of your young  (your heir if you die near it)"),
            ("hold Tab", "become that young one, once it's grown"),
            ("J", "field journal: the four pillars and what you've done"),
            ("P  ·  [ ]", "pause / play  ·  game speed"),
            ("Enter / Esc", "let go of the animal"),
            ("mouse", "drag to look around  ·  scroll to zoom"),
            ("F11", "fullscreen / window"),
        };

        /// <summary>Play mode, paused (P): the controls, and what the markers mean.</summary>
        void PausePanel()
        {
            var key = new GUIStyle(EvoUI.body) { fontStyle = FontStyle.Bold, normal = { textColor = EvoUI.Sun } };
            var what = new GUIStyle(EvoUI.body) { wordWrap = true, normal = { textColor = EvoUI.Paper } };
            float w = Mathf.Min(620f, Screen.width - 80f), rowH = 22f;
            float h = 96f + PauseKeys.Length * rowH + 64f + 56f;
            var r = new Rect((Screen.width - w) / 2, Mathf.Max(56f, (Screen.height - h) / 2), w, h);
            EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.78f), 18f);
            GUI.Label(new Rect(r.x, r.y + 16, w, 30), "Paused", new GUIStyle(EvoUI.title) { alignment = TextAnchor.MiddleCenter, normal = { textColor = EvoUI.Paper } });
            GUI.Label(new Rect(r.x, r.y + 48, w, 20), Guest ? "by the host" : "P to play", new GUIStyle(EvoUI.centreSmallLight));
            float y = r.y + 82f, kx = r.x + 30f, kw = 110f;
            foreach (var (k, d) in PauseKeys)
            {
                GUI.Label(new Rect(kx, y, kw, rowH), k, key);
                GUI.Label(new Rect(kx + kw + 10f, y, w - kw - 70f, rowH), d, what);
                y += rowH;
            }
            y += 12f;
            var small = new GUIStyle(EvoUI.small) { wordWrap = true, normal = { textColor = new Color(1, 1, 1, 0.75f) } };
            GUI.Label(new Rect(kx, y, w - 60f, 44f),
                "Markers: the ring over an animal is your bite (coral in reach, green = kin, never bitten). Nests near you are tagged " +
                "teal (yours), yellow (your kind's) or coral (another kind's). Your home is the dot with its stage; off screen it points the way.", small);
            PauseOnlineRow(r, r.yMax - 52f);
        }

        // ---------------------------------------------------------------- the world browser (watching, not playing)
        enum BrowseKind { Nests, Colonies, Home }
        int browseColony = -1;
        BrowseKind browseKind = BrowseKind.Nests;
        int browseNestId = -1;
        Rect browserRect;
        readonly List<NestLife> browseList = new List<NestLife>();
        static readonly string[] NestKindNames = { "Den", "Spawning bed", "Mound", "Tree nest" };

        /// <summary>Nests with eggs in them at the playhead, in the order they were laid.</summary>
        void ActiveNests(List<NestLife> list)
        {
            list.Clear();
            var ns = data.nests;
            for (int i = data.NestIndex(tick); i < ns.Count; i++)
            {
                var n = ns[i];
                if (n.laid > tick) break;
                if (tick < n.end && n.EggsAt(tick) > 0) list.Add(n);
            }
        }

        // the den's stores, summed a few times a second (and how they moved, for the arrow)
        float denFood, denFoodPrev, denFoodAt, denFoodTrend;
        const float DenFoodFull = 60f;           // the bar's full mark (energy: about a dozen loads)

        /// <summary>Controlling an animal with a den: a small card hovering over it, the food in the stores there (every
        /// store within the den's radius: SimKernel stores, fruit your kind carried home) with a bar and which way it's going.</summary>
        void DenStores()
        {
            if (!HomeAvailable(out var denU, out var home)) return;
            ref var k = ref liveRun.k;
            if (!k.storeFood.IsCreated) return;
            if (Time.realtimeSinceStartup >= denFoodAt)
            {
                denFoodAt = Time.realtimeSinceStartup + 0.5f;
                float sum = 0f;
                for (int q = 0; q < SimKernel.NSTORE; q++)
                {
                    if (k.storeFood[q] <= 0.0) continue;
                    if (SimPlanet.Dist3(k.storePos[q * 3], k.storePos[q * 3 + 1], k.storePos[q * 3 + 2], home.x, home.y, home.z) <= EvoJournal.HomeRadius) sum += (float)k.storeFood[q];
                }
                denFoodTrend = Mathf.Lerp(denFoodTrend, sum - denFoodPrev, 0.3f);
                denFoodPrev = sum; denFood = sum;
            }
            var up = denU.normalized;
            var wp = up * (world.BaseR + world.HeightP(denU) + 4f);
            var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(wp));
            if (sp.z <= 0 || sp.z > 220f) return;
            float a = Mathf.Clamp01((220f - sp.z) / 40f);
            const float w = 132f, h = 46f;
            var r = new Rect(sp.x - w / 2, Screen.height - sp.y - h, w, h);
            EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.55f * a), 12f);
            EvoIcons.Draw(new Rect(r.x + 8, r.y + 7, 20, 20), EvoIcons.Icon.Food, a);
            var title = new GUIStyle(EvoUI.centreSmallLight) { alignment = TextAnchor.MiddleLeft };
            title.normal.textColor = new Color(1f, 1f, 1f, a);
            string arrow = denFoodTrend > 0.05f ? "  +" : denFoodTrend < -0.05f ? "  -" : "";   // (Fredoka has no arrow glyphs)
            GUI.Label(new Rect(r.x + 34, r.y + 6, w - 40, 22), denFood < 0.05f ? "den stores · empty" : $"den stores · {denFood:0}{arrow}", title);
            var bar = new Rect(r.x + 10, r.y + 32, w - 20, 6);
            EvoUI.Round(bar, new Color(1f, 1f, 1f, 0.18f * a), 3f);
            float f = Mathf.Clamp01(denFood / DenFoodFull);
            if (f > 0.005f) EvoUI.Round(new Rect(bar.x, bar.y, bar.width * f, bar.height), new Color(EvoUI.Leaf.r, EvoUI.Leaf.g, EvoUI.Leaf.b, a), 3f);
        }

        float larderFill, larderFillAt;
        /// <summary>How full the larder's stores are (0..1 of DenFoodFull), every half second.</summary>
        float LarderFill()
        {
            ref var k = ref liveRun.k;
            if (!k.larderOn || !k.storeFood.IsCreated) return 0f;
            if (Time.realtimeSinceStartup < larderFillAt) return larderFill;
            larderFillAt = Time.realtimeSinceStartup + 0.5f;
            double sum = 0;
            for (int q = 0; q < SimKernel.NSTORE; q++)
                if (k.storeFood[q] > 0.0 && SimPlanet.Dist3(k.storePos[q * 3], k.storePos[q * 3 + 1], k.storePos[q * 3 + 2], k.larderX, k.larderY, k.larderZ) < SimKernel.LARDER_R)
                    sum += k.storeFood[q];
            return larderFill = Mathf.Clamp01((float)sum / DenFoodFull);
        }

        bool HomeAvailable(out Vector3 pU, out EvoJournal.Home home)
        {
            pU = default; home = possess.journal?.current;
            if (liveRun == null || home == null || !liveRun.k.homeOn) return false;
            pU = EvoPlanet.ToUnity(new Vector3((float)home.x, (float)home.y, (float)home.z));
            return true;
        }

        void LookAtObject(Vector3 pU, float dist)
        {
            story.Stop(); rig.cinematic = false; rig.followId = -1;
            rig.LookAt(pU, dist);
        }

        /// <summary>A small card under the HUD: pick a kind of world object (nests, your home) and click through them; the
        /// camera flies to each. Only while watching (in play mode the camera stays on your animal).</summary>
        void WorldBrowser()
        {
            if (!data.IsPlanet) { browserRect = default; return; }
            bool hasHome = HomeAvailable(out var homeP, out var home);
            if (browseKind == BrowseKind.Home && !hasHome) browseKind = BrowseKind.Nests;
            var r = new Rect(Margin, HudRect.yMax + 8f, HudW, 78f);
            browserRect = r;
            EvoUI.Card(r);
            GUI.Label(new Rect(r.x + 16, r.y + 8, 120, 22), "World", EvoUI.heading);
            float cx = r.x + 96f;
            if (EvoUI.Chip(new Rect(cx, r.y + 9, 62, 22), "Nests", browseKind == BrowseKind.Nests)) browseKind = BrowseKind.Nests;
            if (EvoUI.Chip(new Rect(cx + 66, r.y + 9, 80, 22), "Colonies", browseKind == BrowseKind.Colonies)) browseKind = BrowseKind.Colonies;
            if (hasHome && EvoUI.Chip(new Rect(cx + 150, r.y + 9, 62, 22), "Home", browseKind == BrowseKind.Home))
            {
                browseKind = BrowseKind.Home;
                LookAtObject(homeP, 14f);
            }
            var row = new Rect(r.x + 16, r.y + 40, r.width - 32, 28);
            if (browseKind == BrowseKind.Home)
            {
                string next = home.Next();
                string label = $"Your {EvoJournal.StageNames[home.stage]}" + (next != null ? $"  ·  next: {next}" : "");
                if (EvoUI.Button(row, label, EvoUI.Teal)) LookAtObject(homeP, 14f);
                return;
            }
            if (browseKind == BrowseKind.Colonies) { BrowseColonies(row); return; }
            ActiveNests(browseList);
            if (browseList.Count == 0) { GUI.Label(row, "No nests with eggs right now", EvoUI.small); return; }
            int cur = browseList.FindIndex(n => n.id == browseNestId);
            var prev = new Rect(row.x, row.y, 30, row.height);
            var main = new Rect(row.x + 36, row.y, row.width - 72, row.height);
            var nextR = new Rect(row.xMax - 30, row.y, 30, row.height);
            int go = 0;
            if (EvoUI.Button(prev, "<", EvoUI.Ink)) go = -1;
            if (EvoUI.Button(nextR, ">", EvoUI.Ink)) go = 1;
            string text;
            if (cur >= 0)
            {
                var n = browseList[cur];
                int eggs = n.EggsAt(tick);
                text = $"{NestKindNames[Mathf.Clamp(n.type, 0, 3)]} {cur + 1} / {browseList.Count}  ·  {eggs} egg{(eggs == 1 ? "" : "s")}";
            }
            else text = $"{browseList.Count} nest{(browseList.Count == 1 ? "" : "s")} with eggs  ·  click to visit";
            if (EvoUI.Button(main, text, EvoUI.Teal)) go = 1;
            if (go != 0)
            {
                int i = cur < 0 ? (go > 0 ? 0 : browseList.Count - 1) : (cur + go + browseList.Count) % browseList.Count;
                var n = browseList[i];
                browseNestId = n.id;
                LookAtObject(n.type == 3 ? n.p + n.p.normalized * 2f : n.p, 7f);
            }
        }

        /// <summary>The world browser on colonies: biggest first; each click flies to the next.</summary>
        void BrowseColonies(Rect row)
        {
            var list = colonies?.colonies;
            if (list == null || list.Count == 0) { GUI.Label(row, "No colonies yet: no kind keeps nesting in one place", EvoUI.small); return; }
            if (browseColony >= list.Count) browseColony = -1;
            var prev = new Rect(row.x, row.y, 30, row.height);
            var main = new Rect(row.x + 36, row.y, row.width - 72, row.height);
            var nextR = new Rect(row.xMax - 30, row.y, 30, row.height);
            int go = 0;
            if (EvoUI.Button(prev, "<", EvoUI.Ink)) go = -1;
            if (EvoUI.Button(nextR, ">", EvoUI.Ink)) go = 1;
            string text;
            if (browseColony >= 0)
            {
                var c = list[browseColony];
                string name = c.species < data.species.Count ? data.species[c.species].name : "?";
                text = $"{name} {EvoJournal.StageNames[c.stage]}  ·  {c.nests} nests";
            }
            else text = $"{list.Count} colon{(list.Count == 1 ? "y" : "ies")}  ·  click to visit";
            if (EvoUI.Button(main, text, EvoUI.Coral)) go = 1;
            if (go != 0)
            {
                browseColony = browseColony < 0 ? (go > 0 ? 0 : list.Count - 1) : (browseColony + go + list.Count) % list.Count;
                LookAtObject(list[browseColony].p, 22f);
            }
        }

        static Material loaderMat;

        /// <summary>While the world is being made: a spinning wireframe globe, a thin progress bar, the step now running
        /// (and for how long), and the steps before it with their times, so a long step never looks like a hang.</summary>
        /// <summary>reveal: 0 while loading; 0..1 as it goes: the globe pops (a quick springy swell) while the words fade,
        /// then an iris opens from it to the edges of the screen, the globe growing with it and fading away.</summary>
        void LoaderGUI(float reveal)
        {
            EvoUI.Init();
            float W = Screen.width, H = Screen.height, now = Time.realtimeSinceStartup;
            var back = new Color(0.04f, 0.05f, 0.08f, 1f);
            float r = Mathf.Min(H * 0.13f, 110f), cx = W * 0.5f, cy = H * 0.4f;
            bool planet = proto != null && proto.Texture != null;
            if (planet) ProtoLayout(out cx, out cy, out r);
            if (reveal > 0f)
            {
                float pop = reveal < 0.25f ? Mathf.Sin(reveal / 0.25f * Mathf.PI) * 0.18f : 0f;          // the springy swell
                float open = Mathf.Clamp01((reveal - 0.18f) / 0.82f);
                open = open < 0.5f ? 4f * open * open * open : 1f - Mathf.Pow(-2f * open + 2f, 3f) / 2f;   // ease in-out
                float diag = Mathf.Sqrt(W * W + H * H);
                float hole = Mathf.Lerp(r * 0.98f, diag, open);
                if (Event.current.type == EventType.Repaint)
                {
                    DrawIris(cx, cy, hole, diag + 10f, back);
                    if (planet) proto.DrawGUI(cx, cy, r * (1f + pop) * (1f + 2.5f * open), 1f - open);
                    else DrawGlobe(cx, cy, r * (1f + pop) * (1f + 2.5f * open), now * 0.5f, 1f - open);
                }
                GUI.color = new Color(1, 1, 1, 1f - Mathf.Clamp01(reveal / 0.2f));
                var tStyle = new GUIStyle(EvoUI.title) { alignment = TextAnchor.MiddleCenter, normal = { textColor = EvoUI.Paper } };
                GUI.Label(new Rect(0, cy + r + 22, W, 32), "Ready", tStyle);
                GUI.color = Color.white;
                return;
            }
            var prev = GUI.color; GUI.color = back; GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = prev;
            if (Event.current.type == EventType.Repaint)
            {
                DrawStarfield(W, H, Mathf.Clamp(H / 1080f, 0.6f, 2.5f), now, 0.8f);         // the menu's stars carry on behind the loader
                if (planet) proto.DrawGUI(cx, cy, r);                                     // the world itself, forming
                else DrawGlobe(cx, cy, r, now * 0.5f);
            }
            var title = new GUIStyle(EvoUI.title) { alignment = TextAnchor.MiddleCenter, normal = { textColor = EvoUI.Paper } };
            GUI.Label(new Rect(0, cy + r + 22, W, 32), planet ? proto.Caption : live ? "Making a new world" : "Opening the run", title);
            // progress: steps done of about how many a start takes
            int total = live ? LiveSteps : ReplaySteps;
            float frac = Mathf.Clamp01(loadLog.Count / (float)total);
            var bar = new Rect(cx - 140, cy + r + 62, 280, 4);
            EvoUI.Round(bar, new Color(1, 1, 1, 0.12f), 2f);
            if (frac > 0) EvoUI.Round(new Rect(bar.x, bar.y, bar.width * frac, bar.height), EvoUI.Teal, 2f);
            var cur = new GUIStyle(EvoUI.centreLight) { fontSize = 15 };
            string dots = new string('.', 1 + (int)(now * 2.5f) % 3);
            GUI.Label(new Rect(0, cy + r + 76, W, 24), (loadPhase ?? "Starting") + dots, cur);
            var small = new GUIStyle(EvoUI.centreSmallLight) { normal = { textColor = new Color(1, 1, 1, 0.55f) } };
            GUI.Label(new Rect(0, cy + r + 100, W, 18), $"{now - phaseStart:0.0}s  ·  {now - loadStart:0}s in all", small);
            // the steps before, newest first, fading
            float y = cy + r + 130;
            for (int q = loadLog.Count - 1, k = 0; q >= 0 && k < (planet ? 3 : 6); q--, k++)
            {
                var st = new GUIStyle(small) { normal = { textColor = new Color(1, 1, 1, 0.45f - 0.06f * k) } };
                GUI.Label(new Rect(0, y, W, 18), $"{loadLog[q].text}  ·  {loadLog[q].secs:0.0}s", st);
                y += 18;
            }
        }

        static void LoaderMat()
        {
            if (loaderMat == null)
            {
                loaderMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                loaderMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                loaderMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                loaderMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                loaderMat.SetInt("_ZWrite", 0);
                loaderMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
        }

        /// <summary>The backdrop with a round hole (radius inner) in it: a ring out to radius outer.</summary>
        static void DrawIris(float cx, float cy, float inner, float outer, Color col)
        {
            LoaderMat();
            GL.PushMatrix();
            loaderMat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            GL.Begin(GL.QUADS);
            GL.Color(col);
            const int N = 128;
            for (int q = 0; q < N; q++)
            {
                float a0 = q * 2f * Mathf.PI / N, a1 = (q + 1) * 2f * Mathf.PI / N;
                float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0), c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                GL.Vertex3(cx + c0 * inner, cy + s0 * inner, 0); GL.Vertex3(cx + c0 * outer, cy + s0 * outer, 0);
                GL.Vertex3(cx + c1 * outer, cy + s1 * outer, 0); GL.Vertex3(cx + c1 * inner, cy + s1 * inner, 0);
            }
            GL.End();
            GL.PopMatrix();
        }

        /// <summary>A wireframe globe turning (latitude rings and meridians, the far side faint), tilted like a planet.</summary>
        static void DrawGlobe(float cx, float cy, float r, float spin, float alpha = 1f)
        {
            LoaderMat();
            GL.PushMatrix();
            loaderMat.SetPass(0);
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            GL.Begin(GL.LINES);
            var col = EvoUI.Teal;
            float tilt = 0.41f, ct = Mathf.Cos(tilt), stl = Mathf.Sin(tilt), cs = Mathf.Cos(spin), ss = Mathf.Sin(spin);
            Vector3 P(float lat, float lon)
            {
                float x = Mathf.Cos(lat) * Mathf.Cos(lon), y = Mathf.Sin(lat), z = Mathf.Cos(lat) * Mathf.Sin(lon);
                float x1 = x * cs - z * ss, z1 = x * ss + z * cs;               // spin about the axis
                float y2 = y * ct - z1 * stl, z2 = y * stl + z1 * ct;           // tilt toward the viewer
                return new Vector3(x1, y2, z2);
            }
            void Seg(Vector3 a, Vector3 b)
            {
                float front = Mathf.Clamp01((a.z + b.z) * 0.5f * 2f + 0.5f);   // z > 0 faces us
                GL.Color(new Color(col.r, col.g, col.b, Mathf.Lerp(0.12f, 0.9f, front) * alpha));
                GL.Vertex3(cx + a.x * r, cy - a.y * r, 0); GL.Vertex3(cx + b.x * r, cy - b.y * r, 0);
            }
            const int N = 48;
            for (int la = -2; la <= 2; la++)                                     // rings every 30 degrees
            {
                float lat = la * Mathf.PI / 6f;
                for (int q = 0; q < N; q++) Seg(P(lat, q * 2f * Mathf.PI / N), P(lat, (q + 1) * 2f * Mathf.PI / N));
            }
            for (int m = 0; m < 6; m++)                                          // meridians every 30 degrees
            {
                float lon = m * Mathf.PI / 6f;
                for (int q = 0; q < N / 2; q++) Seg(P(-Mathf.PI / 2 + q * Mathf.PI / (N / 2), lon), P(-Mathf.PI / 2 + (q + 1) * Mathf.PI / (N / 2), lon));
                for (int q = 0; q < N / 2; q++) Seg(P(-Mathf.PI / 2 + q * Mathf.PI / (N / 2), lon + Mathf.PI), P(-Mathf.PI / 2 + (q + 1) * Mathf.PI / (N / 2), lon + Mathf.PI));
            }
            GL.Color(new Color(col.r, col.g, col.b, 0.55f * alpha));            // the rim
            for (int q = 0; q < 96; q++)
            {
                float a0 = q * 2f * Mathf.PI / 96, a1 = (q + 1) * 2f * Mathf.PI / 96;
                GL.Vertex3(cx + Mathf.Cos(a0) * r, cy + Mathf.Sin(a0) * r, 0); GL.Vertex3(cx + Mathf.Cos(a1) * r, cy + Mathf.Sin(a1) * r, 0);
            }
            GL.End();
            GL.PopMatrix();
        }

        /// <summary>J: the field journal (the game pauses). The pillars toward a kind that could settle, and the entries:
        /// done, noted (seen but not yet done), and open.</summary>
        // naming your own kind (only the player names a species; the rest go by their description)
        string nameDraft; int nameFor = -1; bool nameEditing;
        GUIStyle nameFieldStyle;
        void NameField(Rect at, GUIStyle body, GUIStyle dim)
        {
            int sp = possess.species;
            if (sp < 0 || sp >= data.species.Count) { nameEditing = false; return; }
            if (nameFor != sp) { nameFor = sp; nameDraft = data.IsNamed(sp) ? data.species[sp].name : ""; }
            GUI.Label(new Rect(at.x - 80, at.y + 3, 78, 20), "Your kind:", dim);
            string was = nameDraft;
            nameFieldStyle ??= EvoUI.FieldStyle(13, false, null, 8);
            nameDraft = EvoUI.TextInput("kindName", at, nameDraft ?? "", 28, $"name it ({data.species[sp].common})", style: nameFieldStyle, radius: 8f);
            nameEditing = GUI.GetNameOfFocusedControl() == "kindName";
            if (nameDraft != was) data.NameSpecies(sp, nameDraft);
            var e = Event.current;
            if (nameEditing && e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.Escape))
            { GUI.FocusControl(null); nameEditing = false; e.Use(); }
        }

        void JournalPanel()
        {
            var jr = possess.journal;
            float w = Mathf.Min(760f, Screen.width - 80f), h = Mathf.Min(560f, Screen.height - 120f);
            var r = new Rect((Screen.width - w) / 2, (Screen.height - h) / 2, w, h);
            EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.72f), 18f);
            var title = new GUIStyle(EvoUI.title) { normal = { textColor = Color.white } };
            var head = new GUIStyle(EvoUI.heading) { normal = { textColor = Color.white } };
            var body = new GUIStyle(EvoUI.body) { normal = { textColor = new Color(1, 1, 1, 0.92f) } };
            var dim = new GUIStyle(EvoUI.body) { normal = { textColor = new Color(1, 1, 1, 0.4f) } };
            GUI.Label(new Rect(r.x + 28, r.y + 18, w - 56, 32), "Field journal", title);
            NameField(new Rect(r.xMax - 248, r.yMax - 36, 220, 24), body, dim);   // bottom right, under every page
            int page = JournalTabs(r, dim);
            if (page == 1) { SurvivalBody(r, head, body, dim); return; }
            if (page == 2) { SpeciesPage(r, head, dim); return; }
            GUI.Label(new Rect(r.x + 28, r.y + 50, w - 56, 20),
                jr.Ready ? "Your kind is ready to settle down." : "Fill the pillars, in any order, and your kind will be ready to settle down.", body);
            var line = possess.line;
            GUI.Label(new Rect(r.x + 28, r.y + 72, w - 56, 20),
                $"Your line: {line.alive} alive · {line.born} born · {line.deepest + 1} generations · {line.branches} branch{(line.branches == 1 ? "" : "es")}", dim);
            float colW = (w - 56) / EvoJournal.PillarCount, top = r.y + 104;
            for (int p = 0; p < EvoJournal.PillarCount; p++)
            {
                float x = r.x + 28 + p * colW, y = top;
                var pc = EvoGameHud.PillarColour(p);
                bool stub = p == (int)EvoJournal.Pillar.Fourth;
                float hx = x;
                if (EvoIcons.ForPillar(p, out var picon) && EvoIcons.Draw(new Rect(x, y - 2, 28, 28), picon)) hx += 34;
                GUI.Label(new Rect(hx, y, colW - 12 - (hx - x), 24), EvoJournal.PillarNames[p], stub ? new GUIStyle(head) { normal = { textColor = new Color(1, 1, 1, 0.4f) } } : head);
                y += 28;
                EvoUI.Round(new Rect(x, y, colW - 20, 6), new Color(1, 1, 1, 0.15f), 3f);
                float f = jr.Fill((EvoJournal.Pillar)p);
                if (f > 0) EvoUI.Round(new Rect(x, y, (colW - 20) * f, 6), pc, 3f);
                y += 16;
                if (stub) { GUI.Label(new Rect(x, y, colW - 16, 40), "still to come", dim); continue; }
                foreach (var e in jr.entries)
                {
                    if ((int)e.pillar != p) continue;
                    if (y > r.yMax - 40) break;
                    var st = new GUIStyle(e.done ? body : dim) { wordWrap = true, fontSize = 12 };
                    if (e.noted && !e.done) st.normal.textColor = new Color(pc.r, pc.g, pc.b, 0.9f);
                    float eh = st.CalcHeight(new GUIContent(e.title), colW - 32);
                    // a dot: filled when done, a ring when seen but not yet done, faint when still open
                    var dot = new Rect(x, y + 4, 9, 9);
                    if (e.done) EvoUI.Round(dot, pc, 4.5f);
                    else if (e.noted) EvoUI.Round(dot, pc, 4.5f, 1.5f);
                    else EvoUI.Round(dot, new Color(1, 1, 1, 0.25f), 4.5f, 1f);
                    GUI.Label(new Rect(x + 15, y, colW - 32, eh), e.title, st);
                    y += eh + 4;
                }
            }
            GUI.Label(new Rect(r.x + 28, r.yMax - 30, w - 316, 18), "filled: done   ·   ring: seen, not yet done   ·   J or Esc to close", dim);
        }

        /// <summary>Choosing who carries your line on: a card for each (A / D or 1-3 to look, Enter to become it).
        /// The camera is on the one you're looking at, drawn in its own body.</summary>
        void ChooserPanel()
        {
            var ch = possess.choiceText;
            int n = ch.Count;
            if (n == 0) return;
            var title = new GUIStyle(EvoUI.title) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            var sub = new GUIStyle(EvoUI.body) { alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(1, 1, 1, 0.85f) } };
            string head = possess.ChooseAlive ? "Who should you become?" : (possess.DeathMessage ?? "You died") + ". Who carries your line on?";
            var hr = new Rect(0, 26, Screen.width, 34);
            EvoUI.Round(new Rect(Screen.width * 0.5f - 330, hr.y - 6, 660, 70), new Color(0.05f, 0.06f, 0.09f, 0.45f), 16f);
            GUI.Label(hr, head, title);
            GUI.Label(new Rect(0, hr.yMax + 2, Screen.width, 20),
                "the freshest of your line, as different from each other as the sim made them  ·  A / D look  ·  Enter become"
                + (possess.ChooseAlive ? "  ·  Esc stay as you are" : ""), sub);

            float cw = 290f, gap = 16f, total = n * cw + (n - 1) * gap;
            float x0 = (Screen.width - total) * 0.5f, y = Screen.height - 60f - 150f;
            var body = new GUIStyle(EvoUI.body) { wordWrap = true, fontSize = 12, normal = { textColor = new Color(1, 1, 1, 0.92f) } };
            var nameS = new GUIStyle(EvoUI.heading) { normal = { textColor = Color.white } };
            for (int i = 0; i < n; i++)
            {
                var r = new Rect(x0 + i * (cw + gap), y, cw, 150f);
                bool on = i == possess.choice;
                EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, on ? 0.7f : 0.45f), 14f);
                if (on) EvoUI.Round(r, EvoUI.Coral, 14f, 2.5f);
                GUI.Label(new Rect(r.x + 16, r.y + 10, cw - 32, 24), $"{i + 1}", nameS);
                GUI.Label(new Rect(r.x + 16, r.y + 38, cw - 32, r.height - 48), ch[i], body);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    if (on) possess.Choose(liveRun, data, i);
                    else possess.choice = i;
                }
            }
        }

        void GameOverCard()
        {
            if (gameOverText == null) return;
            if (Time.realtimeSinceStartup > gameOverUntil) { gameOverText = null; return; }
            float w = 560f, h = 150f;
            var r = new Rect((Screen.width - w) / 2, Screen.height * 0.32f, w, h);
            EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.75f), 18f);
            var title = new GUIStyle(EvoUI.title) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            var body = new GUIStyle(EvoUI.body) { alignment = TextAnchor.MiddleCenter, wordWrap = true, normal = { textColor = new Color(1, 1, 1, 0.9f) } };
            GUI.Label(new Rect(r.x, r.y + 18, w, 32), "Your kind is gone", title);
            GUI.Label(new Rect(r.x + 24, r.y + 56, w - 48, 60), gameOverText, body);
            GUI.Label(new Rect(r.x, r.yMax - 30, w, 18), "Click an animal and press Enter to begin a new line   ·   Enter to close", new GUIStyle(body) { fontSize = 11 });
        }

        public void ToggleStory()
        {
            if (story.active) story.Stop();
            else { story.Start(); playing = true; rig.cinematic = false; }
        }

        void CheckEvents()
        {
            foreach (var e in data.events)
                if (e.Key > lastTick && e.Key <= tick) { banner = $"t={e.Key:N0} · {e.Value}"; bannerUntil = Time.realtimeSinceStartup + 4f; }
            foreach (var u in data.unlocks)
                if (u.Key > lastTick && u.Key <= tick) { banner = $"t={u.Key:N0} · {u.Value} can now evolve"; bannerUntil = Time.realtimeSinceStartup + 4f; }
            lastTick = tick;
        }

        // ------------------------------------------------------------ UI
        // Clean white cards with round corners, ink outlines and hard shadows, pill buttons and chips (EvoUI).
        const float TimelineH = 92f, LegendW = 300f, Margin = 16f, HudW = 372f;
        float hudH = 200f;

        Rect TimelineRect => new Rect(Margin, Screen.height - Margin - TimelineH, Screen.width - 2 * Margin, TimelineH);
        Rect HudRect => new Rect(Margin, Margin, HudW, hudH);
        Rect LegendRect => new Rect(Screen.width - LegendW - Margin, Margin, LegendW,
                                    Mathf.Min(Screen.height - TimelineH - 3 * Margin - 8 - ToolsReserve, 62 + 38 * (data?.species.Count ?? 0)));
        Rect GraphRect => new Rect(TimelineRect.x + 12, TimelineRect.y + 12, TimelineRect.width - 24, TimelineRect.height - 24);

        bool MouseOverUI()
        {
            if (OnlineOpen) return true;                                  // a dialog is up: the world takes no clicks
            if (liveView && possess.Active && possess.BuildMenuBlocksMouse) return true;   // the build menu takes the clicks
            if (liveView && possess.Active && PlanUIHasMouse()) return true;                // the nest panel, the wall view's buttons
            if (!showUI || Mouse.current == null || (liveView && possess.Active)) return false;   // the game HUD has nothing to click
            var p = Mouse.current.position.ReadValue();
            var gp = new Vector2(p.x, Screen.height - p.y);
            return TimelineRect.Contains(gp) || HudRect.Contains(gp) || LegendRect.Contains(gp) || (rig.followId >= 0 && followRect.Contains(gp))
                || browserRect.Contains(gp) || (showSpeciesTimeline && SpeciesTimelineRect.Contains(gp))
                || toolsRect.Contains(gp) || toolOptsRect.Contains(gp) || toolsButtonRect.Contains(gp);
        }

        void BuildTimelineTexture()
        {
            int w = 1024, h = 96, n = data.species.Count > 0 ? data.species[0].pop.Length : 0;
            if (timelineTex == null) timelineTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };   // refilled each refresh
            var px = new Color32[w * h];
            Color32 bg = Color.Lerp(EvoPalette.Get(8), EvoPalette.Get(9), 0.55f);   // pale paper under the populations
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            if (n > 1)
            {
                float max = 1;
                for (int b = 0; b < n; b++) { float s = 0; foreach (var sp in data.species) s += sp.pop[b]; max = Mathf.Max(max, s); }
                for (int x = 0; x < w; x++)
                {
                    float fb = x / (float)(w - 1) * (n - 1); int b0 = Mathf.FloorToInt(fb), b1 = Mathf.Min(n - 1, b0 + 1); float f = fb - b0;
                    float baseY = 0;
                    foreach (var sp in data.species)
                    {
                        float v = Mathf.Lerp(sp.pop[b0], sp.pop[b1], f) / max * (h - 6);
                        Color32 c = sp.colour;
                        for (int y = Mathf.RoundToInt(baseY); y < Mathf.RoundToInt(baseY + v) && y < h; y++) px[y * w + x] = c;
                        baseY += v;
                    }
                }
            }
            timelineTex.SetPixels32(px); timelineTex.Apply();
        }

        /// <summary>The perf readout (perfReadout): smoothed timings every frame, the slower counts twice a second.</summary>
        void PerfSample()
        {
            creatureMs = Mathf.Lerp(creatureMs, (float)creatureWatch.Elapsed.TotalMilliseconds, 0.05f);
            frameMs = Mathf.Lerp(frameMs, Time.unscaledDeltaTime * 1000f, 0.05f);
            if (Time.realtimeSinceStartup < perfAt) return;
            perfAt = Time.realtimeSinceStartup + 0.5f;
            creatures.MeshStats(out int bodies, out float mb);
            perfLine = $"frame {frameMs:0.0} ms · creatures {creatureMs:0.00} ms · {animals.Count} animals · {bodies} bodies built, {mb:0.0} MB meshes · "
                     + (liveRun != null && drawMorphs ? morphs.Summary : "morphs off") + " · " + creatures.BuildStats;
        }

        void OnGUIMain()
        {
            SettleLive();
            if (menuOpen) { MenuGUI(); return; }
            if (perfReadout && perfLine.Length > 0)
            {
                EvoUI.Init();
                GUI.Label(new Rect(12, 4, Screen.width - 24, 22), perfLine, EvoUI.small);
            }
            if (loading) { LoaderGUI(0f); return; }
            if (revealStart >= 0f)
            {
                float rt = (Time.realtimeSinceStartup - revealStart) / RevealSecs;
                if (rt < 1f) { LoaderGUI(rt); return; }               // the overlay opens on the world; the HUD comes after
                revealStart = -1f;
            }
            if (data == null)
            {
                GUI.Label(new Rect(20, 20, 900, 60), $"Evolution replay: couldn't load '{runFolder}'.\n{loadError}");
                return;
            }
            EvoUI.Init();
            // story captions show even with the UI hidden (they are part of the film)
            if (story != null && story.active && story.caption != null && story.captionAlpha > 0.01f)
            {
                float cy = Screen.height - (showUI ? TimelineH + 2 * Margin : 0) - 130;
                EvoUI.Shadowed(new Rect(0, cy, Screen.width, 46), story.caption, EvoUI.caption, EvoUI.Paper, story.captionAlpha);
                EvoUI.Shadowed(new Rect(0, cy + 46, Screen.width, 26), story.subcaption, EvoUI.captionSub, EvoPalette.Get(8), story.captionAlpha);
            }
            if (NoGraphicsNow) { NoGraphicsCard(); return; }
            if (!showUI) return;
            if (liveView && possess.Active && introOn) { IntroGUI(); return; }
            if (liveView && possess.Active)
            {
                // a game HUD instead of the panels: curved bars, the bite ring, a slim strip of game keys, the banner
                if (possess.choosing) { ChooserPanel(); Banner(); return; }
                if (CraftGUI()) return;                  // at the craft table: its own overlay
                if (creatorOpen) { CreatorOverlay(); Banner(); return; }
                if (townView) { TownGUI(); return; }      // editing the village: its own panel and marks, nothing else
                GameMarkers();
                DenScent();
                DenStores();
                BiteReticle();
                FoodReticle();
                if (!Guest) PickReticle();
                if (possess.Read(liveRun, data, hudInfo))
                {
                    gameHud.Draw(hudInfo);
                    if (possess.HomeGather01 >= 0f)
                        gameHud.HoldRing(possess.HomeGather01, hudInfo.colour,
                                         possess.BuildingIcon >= 0 && liveRun != null && liveRun.k.homeOn ? EvoPossession.BuildIcons[possess.BuildingIcon] : EvoIcons.Icon.Range);
                    gameHud.BuildMenu(possess, hudInfo.colour);
                    NestGUI();
                    gameHud.OrderMenu(possess, hudInfo.colour);
                }
                TribeGUI();
                GameStrip();
                if (!Guest) InventorySlot();                          // (building, hands and first steps are the host's)
                if (!journalOpen && !Guest) QuestCard();
                if (journalOpen) JournalPanel();
                else if (!playing && !OnlineOpen) PausePanel();
                Banner();
                return;
            }
            GameOverCard();
            Hud();
            Legend();
            FollowCard();
            WorldBrowser();
            Banner();
            SpeciesTimelineCard();
            Timeline();
            if (!Guest) TerraGUI();
        }

        // the species share right now (no graphics: counted from the newest snapshot four times a second)
        readonly List<KeyValuePair<int, int>> shares = new List<KeyValuePair<int, int>>();
        int shareTotal; float shareAt;

        void UpdateShares()
        {
            if (Time.realtimeSinceStartup < shareAt) return;
            shareAt = Time.realtimeSinceStartup + 0.25f;
            var s = data.Snap(data.LastTick / data.every - 1);
            if (s == null) return;
            var counts = new int[data.species.Count];
            shareTotal = 0;
            for (int i = 0; i < s.n; i++)
            {
                int sp = data.SpeciesOf(s.ids[i]);
                if (sp < 0 || sp >= counts.Length) continue;
                counts[sp]++; shareTotal++;
            }
            shares.Clear();
            for (int q = 0; q < counts.Length; q++) if (counts[q] > 0 && !string.IsNullOrEmpty(data.species[q].name)) shares.Add(new KeyValuePair<int, int>(q, counts[q]));
            shares.Sort((a, b) => b.Value.CompareTo(a.Value));
        }

        GUIStyle shareStyle;

        /// <summary>No graphics: how the sim is getting on, and the species share now and over the run.</summary>
        void NoGraphicsCard()
        {
            UpdateShares();
            const int MaxRows = 10;
            int rows = Mathf.Min(MaxRows, shares.Count);
            float h = 156 + 44 + 40 + 22 + rows * 30 + 18 + 84 + 56;
            var r = new Rect(Screen.width * 0.5f - 290, Mathf.Max(Margin, Screen.height * 0.5f - h * 0.5f), 580, h);
            EvoUI.Card(r);
            float x = r.x + 24, w = r.width - 48, y = r.y + 18;
            GUI.Label(new Rect(x, y, 300, 30), "Evolution", EvoUI.title);
            EvoUI.Tag(new Rect(x + 118, y + 5, 104, 20), "NO GRAPHICS", EvoUI.Teal);
            y += 40;
            GUI.Label(new Rect(x, y, w, 20), $"tick {liveRun.tick:N0} / {liveRun.cfg.ticks:N0}", EvoUI.bold);
            y += 22;
            GUI.Label(new Rect(x, y, w, 20), $"{simRate:N0} ticks a second  ·  {liveRun.Alive:N0} alive  ·  {shares.Count} species", EvoUI.body);
            y += 30;
            EvoUI.Bar(new Rect(x, y, w, 6), liveRun.tick / (float)Mathf.Max(1, liveRun.cfg.ticks), EvoUI.Leaf);
            y += 24;
            string status = liveRun.Done ? "The run is finished."
                : stopAtTick >= 0 ? $"Running as fast as it can… pauses at tick {stopAtTick:N0} ({Mathf.Max(0, stopAtTick - liveRun.tick):N0} to go)"
                : "Running as fast as it can…";
            GUI.Label(new Rect(x, y, w, 18), status, EvoUI.small);
            y += 30;
            StopAtRow(x, y, w);
            y += 44;

            // species share now: one stacked bar, then the biggest species with their share
            GUI.Label(new Rect(x, y, w, 24), "Species share", EvoUI.heading);
            y += 30;
            var bar = new Rect(x, y, w, 12);
            EvoUI.Round(bar, EvoUI.Wash, 6f);
            if (shareTotal > 0)
            {
                // drawn as overlapping round-ended segments, biggest last, so the stack reads as one rounded bar
                float cum = 0f;
                var segs = new List<(float a, float b, Color c)>();
                foreach (var kv in shares) { float f = kv.Value / (float)shareTotal; segs.Add((cum, cum + f, data.species[kv.Key].colour)); cum += f; }
                for (int q = segs.Count - 1; q >= 0; q--)
                {
                    var sg = segs[q];
                    EvoUI.Round(new Rect(bar.x, bar.y, Mathf.Max(bar.height, sg.b * bar.width), bar.height), sg.c, 6f);
                }
            }
            y += 22;
            for (int q = 0; q < rows; q++)
            {
                var kv = shares[q]; var sp = data.species[kv.Key];
                float f = kv.Value / (float)Mathf.Max(1, shareTotal);
                EvoUI.Dot(new Rect(x, y + 7, 12, 12), sp.colour);
                GUI.Label(new Rect(x + 20, y, 170, 26), sp.name, EvoUI.bold);
                GUI.Label(new Rect(x + 194, y, 140, 26), sp.common, EvoUI.small);
                EvoUI.Bar(new Rect(x + 340, y + 10, w - 340 - 96, 6), f, sp.colour);
                shareStyle ??= new GUIStyle(EvoUI.body) { alignment = TextAnchor.MiddleRight };
                GUI.Label(new Rect(x + w - 90, y, 90, 26), $"{f * 100f:0.#}%  ·  {kv.Value:N0}", shareStyle);
                y += 30;
            }
            if (shares.Count > MaxRows) GUI.Label(new Rect(x, y - 4, w, 18), $"and {shares.Count - MaxRows} more", EvoUI.small);
            y += 18;
            // over the run: the stacked populations (from the species analysis, which runs on with no graphics too)
            var g = new Rect(x, y, w, 72);
            EvoUI.Image(g, timelineTex, 8f);
            EvoUI.Round(g, EvoUI.Hairline, 8f, 1f);
            y += 84;
            if (EvoUI.Button(new Rect(r.xMax - 164, y, 140, 32), "Watch it  (N)", EvoUI.Ink)) noGraphics = false;
        }

        GUIStyle stopFieldStyle;

        /// <summary>No graphics: "pause at tick" — a field (Enter or Set applies it, so a half-typed number never
        /// stops the run early), quick "+N ticks from now" buttons, and Clear.</summary>
        void StopAtRow(float x, float y, float w)
        {
            const string Ctl = "stopAt";
            var soft = new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, 0.07f);
            GUI.Label(new Rect(x, y, 96, 32), "Pause at tick", EvoUI.body);
            var field = new Rect(x + 100, y, 120, 32);
            bool focused = GUI.GetNameOfFocusedControl() == Ctl;
            var e = Event.current;
            bool commit = focused && e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
            if (commit) e.Use();
            stopFieldStyle ??= EvoUI.FieldStyle(13, false, null, 10);
            string typed = EvoUI.TextInput(Ctl, field, stopText, 12, style: stopFieldStyle);
            if (typed != stopText)
            {   // digits only
                var sb = new System.Text.StringBuilder();
                foreach (char c in typed) if (c >= '0' && c <= '9') sb.Append(c);
                stopText = sb.ToString();
            }
            stopFieldFocused = GUI.GetNameOfFocusedControl() == Ctl;
            float bx = field.xMax + 8;
            if (EvoUI.Button(new Rect(bx, y, 52, 32), "Set", soft, EvoUI.centreSmall)) commit = true;
            if (commit)
            {
                if (long.TryParse(stopText, out long t) && t > liveRun.tick) stopAtTick = t;
                else stopText = stopAtTick >= 0 ? stopAtTick.ToString() : "";
                GUI.FocusControl(null); stopFieldFocused = false;
            }
            bx += 60;
            // quick picks: so many ticks from now
            foreach (var (label, n) in new[] { ("+10k", 10000L), ("+100k", 100000L), ("+1M", 1000000L) })
            {
                if (EvoUI.Button(new Rect(bx, y, 56, 32), label, soft, EvoUI.centreSmall))
                { stopAtTick = liveRun.tick + n; stopText = stopAtTick.ToString(); GUI.FocusControl(null); stopFieldFocused = false; }
                bx += 62;
            }
            if (stopAtTick >= 0 && EvoUI.Button(new Rect(x + w - 60, y, 60, 32), "Clear", soft, EvoUI.centreSmall))
            { stopAtTick = -1; stopText = ""; GUI.FocusControl(null); stopFieldFocused = false; }
        }

        // The watching panel: what's going on and the clock. The rest sits in two drawers under it, one open at a time.
        enum HudDrawer { None, View, Menu }
        HudDrawer hudDrawer;

        void Hud()
        {
            var hud = HudRect;
            EvoUI.Card(hud);
            float x = hud.x + 20, y = hud.y + 14, w = hud.width - 40;
            GUI.Label(new Rect(x, y, 140, 30), "Evolution", EvoUI.title);
            EvoUI.Tag(new Rect(x + 118, y + 5, liveRun != null ? 48 : 64, 20), liveRun != null ? "LIVE" : "REPLAY", liveRun != null ? EvoUI.Coral : EvoUI.Teal);
            y += 32;
            // one line: how many live, and the weather where the camera looks
            string now, place = "";
            if (data.IsPlanet)
            {
                var tp = rig.target;
                float lat = Mathf.Asin(Mathf.Clamp(tp.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                float T = data.planet.Temperature(tp, tick, data.ElevationAt(tp)); var wx = data.planet.Weather(tp, tick);
                string feel = T < 0.15f ? "freezing" : T < 0.35f ? "cold" : T < 0.6f ? "mild" : T < 0.85f ? "warm" : "hot";
                string sky = wx.y > 0.7f ? "raining" : wx.y > 0.55f ? "cloudy" : "clear";
                now = $"{(data.planet.Daylight(tp, tick) > 0.05f ? "day" : "night")}  ·  {feel}  ·  {sky}";
                place = $"  ·  {Mathf.Abs(lat):0}°{(lat >= 0 ? "N" : "S")}  ·  {data.ElevationAt(tp):0} up";
            }
            else now = Mathf.Sin(tick / EvoLighting.DayTicks * Mathf.PI * 2) > 0.05f ? "day" : "night";
            GUI.Label(new Rect(x, y, w, 20), $"{animals.Count:N0} alive  ·  {now}", EvoUI.body);
            y += 30;
            // play, the speed (a quiet readout between two arrows), the drawers
            if (EvoUI.Button(new Rect(x, y, 72, 32), playing ? "Pause" : "Play", EvoUI.Ink) && !Guest) playing = !playing;
            EvoUI.Round(new Rect(x + 80, y, 114, 32), EvoUI.Wash, 16f);
            if (EvoUI.IconButton(new Rect(x + 82, y + 2, 28, 28), "‹")) speedIndex = Mathf.Max(0, speedIndex - 1);
            GUI.Label(new Rect(x + 106, y, 62, 32), $"{(Guest ? netRate : Speeds[speedIndex]):0} t/s", EvoUI.centre);
            if (EvoUI.IconButton(new Rect(x + 164, y + 2, 28, 28), "›")) speedIndex = Mathf.Min(Speeds.Length - 1, speedIndex + 1);
            void Drawer(float dx, string text, HudDrawer d)
            {
                bool on = hudDrawer == d;
                if (EvoUI.Chip(new Rect(x + dx, y, 60, 32), text, on) != on) hudDrawer = on ? HudDrawer.None : d;
            }
            Drawer(w - 128, "View", HudDrawer.View);
            Drawer(w - 60, "Menu", HudDrawer.Menu);
            y += 32;
            if (hudDrawer != HudDrawer.None)
            {
                y += 12f;
                EvoUI.Round(new Rect(x, y, w, 1f), EvoUI.Hairline, 0f);
                y += 13f;
                y += hudDrawer == HudDrawer.View ? HudView(x, y, w, place) : HudMenu(x, y, w);
            }
            hudH = y - hud.y + 16;
        }

        /// <summary>The View drawer: how the world is shown, and the run's numbers. Returns its height.</summary>
        float HudView(float x, float y, float w, string place)
        {
            float y0 = y, cx = x; const float ch = 26f;
            // chips, wrapping onto a second row when needed
            bool Chip(string text, bool on)
            {
                float cw = EvoUI.ChipWidth(text, ch);
                if (cx + cw > x + w) { cx = x; y += ch + 6f; }
                bool v = EvoUI.Chip(new Rect(cx, y, cw, ch), text, on);
                cx += cw + 6f;
                return v;
            }
            rig.cinematic = Chip("Cinematic", rig.cinematic);
            bool sm = Chip("Story", story.active);
            if (sm != story.active) ToggleStory();
            if (data.IsPlanet) lighting.fullSun = Chip("Sun", lighting.fullSun);
            if (!data.IsPlanet) globe = Chip("Globe", globe);
            bool ts = Chip("Tilt", tiltShift);
            if (ts != tiltShift) SetTiltShift(ts);
            bool dof = Chip("Focus", lighting.depthOfField);
            if (dof != lighting.depthOfField) { lighting.depthOfField = dof; if (dof) SetTiltShift(false); }
            if (liveRun != null && !Together && Chip("No graphics", false)) noGraphics = true;
            y += ch + 10f;
            GUI.Label(new Rect(x, y, w, 18), $"tick {tick:N0}{place}  ·  {world.plants.deadCount} bare", EvoUI.small);
            GUI.Label(new Rect(x, y + 18f, w, 18), data.runName, EvoUI.small);
            return y + 36f - y0;
        }

        void Legend()
        {
            var lr = LegendRect;
            EvoUI.Card(lr);
            GUI.Label(new Rect(lr.x + 18, lr.y + 12, 200, 26), "Species", EvoUI.heading);
            GUI.Label(new Rect(lr.x + 18, lr.y + 36, lr.width - 36, 16), "click: go to one (again: the next) · right-click: show all", EvoUI.small);
            var order = new List<int>();
            for (int i = 0; i < data.species.Count; i++) order.Add(i);
            order.Sort((a, b) => creatures.speciesCounts[b].CompareTo(creatures.speciesCounts[a]));
            float ly = lr.y + 60;
            var mouse = Event.current.mousePosition;
            foreach (int i in order)
            {
                if (ly > lr.yMax - 44) break;
                var sp = data.species[i]; int c = creatures.speciesCounts[i];
                if (string.IsNullOrEmpty(sp.name)) continue;            // live: a slot no species has taken yet
                var row = new Rect(lr.x + 10, ly, lr.width - 20, 34);
                bool on = creatures.highlightSpecies == i, hover = row.Contains(mouse);
                if (on) EvoUI.Round(row, new Color(sp.colour.r, sp.colour.g, sp.colour.b, 0.18f), 10f);
                else if (hover) EvoUI.Round(row, EvoUI.Wash, 10f);
                var old = GUI.color;
                if (c == 0 && !on) GUI.color = new Color(1, 1, 1, 0.45f);      // none alive right now: faded
                EvoUI.Dot(new Rect(row.x + 10, row.y + 10, 14, 14), sp.colour);
                GUI.Label(new Rect(row.x + 34, row.y + 1, row.width - 90, 18), sp.name, EvoUI.bold);
                GUI.Label(new Rect(row.x + 34, row.y + 18, row.width - 90, 15), sp.common, EvoUI.small);
                string count = c.ToString("N0");
                float tw = Mathf.Max(34f, EvoUI.centreSmall.CalcSize(new GUIContent(count)).x + 16f);
                GUI.Label(new Rect(row.xMax - tw - 8, row.y, tw, row.height), count, new GUIStyle(EvoUI.bold) { alignment = TextAnchor.MiddleRight });
                GUI.color = old;
                if (hover && Event.current.type == EventType.MouseDown && Event.current.button == 1)
                {   // right-click: show every species again
                    if (on) creatures.highlightSpecies = -1;
                    Event.current.Use();
                }
                else if (GUI.Button(row, GUIContent.none, GUIStyle.none)) GoToSpecies(i);
                ly += 38;
            }
        }

        /// <summary>Species legend click: show only that species and fly to one of it. Clicking the same species again moves
        /// on to the next of it (by id), so repeated clicks tour the species.</summary>
        void GoToSpecies(int sp)
        {
            creatures.highlightSpecies = sp;
            int first = -1, next = -1, cur = rig.followId;
            foreach (var a in animals)
            {
                if (a.species != sp) continue;
                if (first < 0 || a.id < first) first = a.id;
                if (a.id > cur && (next < 0 || a.id < next)) next = a.id;
            }
            int pick = next >= 0 ? next : first;
            if (pick < 0) { Notify($"No {data.species[sp].name} is alive right now"); return; }
            if (possess.Active) return;                      // you are someone: keep the camera on you, just filter
            story.Stop(); rig.cinematic = false;
            rig.followId = pick;
            if (rig.distance > 25f) rig.distance = 12f;
        }

        /// <summary>The followed animal: its species, what it's doing, its energy and its part designs.</summary>
        Rect followRect;

        void FollowCard()
        {
            if (rig.followId < 0) return;
            float bottom = Screen.height - TimelineH - 2 * Margin - 8;
            AnimalState? f = null;
            foreach (var a in animals) if (a.id == rig.followId) { f = a; break; }
            string design = f.HasValue ? creatures.DesignOf(f.Value.species) : null;
            float dh = design != null ? EvoUI.small.CalcHeight(new GUIContent(design), 296f) + 6f : 0f;
            bool canTake = liveRun != null && f.HasValue;
            float bh = canTake ? 44f : 0f;
            var r = new Rect(Margin, bottom - (96 + dh + bh), 336, 96 + dh + bh);
            followRect = r;
            EvoUI.Card(r);
            if (canTake && EvoUI.Button(new Rect(r.x + 18, r.yMax - 44, 196, 30), "Take over  (Enter)", EvoUI.Coral)) TakeOver();
            if (canTake && EvoUI.Button(new Rect(r.x + 222, r.yMax - 44, 96, 30), "Save", new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, 0.07f), EvoUI.centre)) OpenSaveAnimal(rig.followId);
            int fsp = f.HasValue ? creatures.BaseSpecies(f.Value.species) : -1;    // (drawn as a morph or its own body: its species)
            if (f.HasValue && fsp >= 0 && fsp < data.species.Count)
            {
                var a = f.Value;
                var sp = data.species[fsp];
                EvoUI.Dot(new Rect(r.x + 18, r.y + 20, 16, 16), sp.colour);
                GUI.Label(new Rect(r.x + 42, r.y + 13, 200, 30), sp.name, EvoUI.heading);
                EvoUI.Tag(new Rect(r.xMax - 80, r.y + 17, 62, 20), $"#{a.id}", EvoUI.Ink);
                string doing = a.flying ? "flying" : a.act == 1 ? "eating fruit" : a.act == 2 ? "eating meat" : a.act == 3 ? "drinking"
                             : a.act == 4 ? "biting" : a.moving ? "on the move" : "resting";
                GUI.Label(new Rect(r.x + 18, r.y + 44, 300, 18), $"{sp.common} · {doing}", EvoUI.small);
                EvoUI.Bar(new Rect(r.x + 18, r.y + 72, 300, 6), a.energy, a.energy < 0.25f ? EvoUI.Coral : EvoUI.Leaf);
                if (design != null) GUI.Label(new Rect(r.x + 18, r.y + 90, 300, dh), design, EvoUI.small);   // its part designs
            }
            else GUI.Label(new Rect(r.x + 18, r.y + 14, 300, 40), $"#{rig.followId} isn't alive at this time", EvoUI.body);
        }

        void Banner()
        {
            if (banner == null || Time.realtimeSinceStartup >= bannerUntil) return;
            var size = EvoUI.heading.CalcSize(new GUIContent(banner));
            // fades and slides up into place, fades out at the end
            float left = bannerUntil - Time.realtimeSinceStartup, age = 4f - left;
            float a = Mathf.Clamp01(age / 0.25f) * Mathf.Clamp01(left / 0.4f);
            float ease = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / 0.3f), 3f);
            float bw = size.x + 44, bh = 40;
            var r = new Rect((Screen.width - bw) / 2, Screen.height - TimelineH - 2 * Margin - 56 + (1f - ease) * 12f, bw, bh);
            EvoUI.Toast(r, banner, a);
        }

        /// <summary>The timeline: stacked populations in a rounded window, unlocks as little flags, the playhead as a
        /// knob on a line. Click or drag to seek.</summary>
        void Timeline()
        {
            var tr = TimelineRect;
            EvoUI.Card(tr);
            var g = GraphRect;
            EvoUI.Image(g, timelineTex, 8f);
            float W = Mathf.Max(1f, data.endTick);
            foreach (var u in data.unlocks)
            {
                float ux = g.x + u.Key / W * g.width;
                EvoUI.Round(new Rect(ux - 0.5f, g.y + 3, 1f, g.height - 6), new Color(EvoUI.Paper.r, EvoUI.Paper.g, EvoUI.Paper.b, 0.7f), 0.5f);
                EvoUI.Round(new Rect(ux - 3, g.yMax - 9, 6, 6), EvoUI.Paper, 3f);
            }
            if (data.IsLive && data.EarliestTick > data.FirstTick)
            {
                // live: older history is no longer kept (only the species share above is); it can't be seeked to
                float ex = g.x + Mathf.Clamp01(data.EarliestTick / W) * g.width;
                EvoUI.Round(new Rect(g.x, g.y, ex - g.x, g.height), new Color(EvoUI.Paper.r, EvoUI.Paper.g, EvoUI.Paper.b, 0.55f), 8f);
            }
            EvoUI.Round(g, EvoUI.Hairline, 8f, 1f);
            float px = g.x + Mathf.Clamp01(tick / W) * g.width;
            EvoUI.Round(new Rect(px - 1f, g.y - 3, 2, g.height + 6), EvoUI.Ink, 1f);
            var knob = new Rect(px - 7, g.y - 9, 14, 14);
            EvoUI.Shadow(knob, 7f, 1.5f);
            EvoUI.Round(knob, EvoUI.Paper, 7f);
            EvoUI.Round(new Rect(px - 3, g.y - 5, 6, 6), EvoUI.Ink, 3f);
            var ev = Event.current;
            if (liveRun == null && (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag) && tr.Contains(ev.mousePosition))
            {
                tick = Mathf.Clamp((ev.mousePosition.x - g.x) / g.width * data.endTick, data.EarliestTick, data.LastTick - data.every);
                lastTick = tick;
                ev.Use();
            }
        }
    }
}
