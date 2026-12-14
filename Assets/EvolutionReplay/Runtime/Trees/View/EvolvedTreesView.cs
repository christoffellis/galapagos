using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;

namespace EvolutionReplay.Trees
{
    /// <summary>Evolves trees while you watch: a population of plant genomes competes in stands of ten for light and
    /// strangles with aerial roots (TreeEvolution), and the view shows the current best tree or one of the last stands.
    /// The camera orbits on its own; drag to turn it, scroll to zoom. Add it with
    /// Tools → Evolution Replay → Evolved Trees Viewer, or to any GameObject, and press Play.</summary>
    public sealed class EvolvedTreesView : MonoBehaviour
    {
        public TreeEvoConfig config = new TreeEvoConfig();
        [Tooltip("Stops evolving at this generation.")]
        public int targetGenerations = 250;
        public bool running = true;
        [Tooltip("Time budget per frame for evolving, in ms. One generation takes about 15 ms.")]
        public float msPerFrame = 20;
        public enum Show { BestTree, Stand }
        public Show show = Show.Stand;
        public bool bareWood, aerialRoots = true;
        [Tooltip("Degrees a second; 0 stops the turntable.")]
        public float orbitSpeed = 8;
        [Tooltip("Evolution/VertexLit, found by name when empty.")]
        public Shader shader;

        TreeEvolution evo;
        TreeGenStats last;
        readonly TreeMesher mesher = new TreeMesher();
        Mesh treeMesh, groundMesh;
        Material mat;
        Transform cam;
        float yaw = 35, pitch = 14, zoom = 1, rebuildAt;
        int standIndex;
        bool dirty = true, userTurned;
        float frameRadius = 8, frameHeight = 5;
        string status = "";

        void Start()
        {
            if (shader == null) shader = Shader.Find("Evolution/VertexLit");
            if (shader == null)
            {
                UnityEngine.Debug.LogWarning("EvolvedTreesView: Evolution/VertexLit not found; trees will have no vertex colours.");
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }
            mat = new Material(shader) { name = "Evolved trees" };
            Daylight();
            treeMesh = new Mesh { name = "Evolved trees" };
            groundMesh = Disc(1, new Color(0.36f, 0.42f, 0.30f, 0));
            Child("Trees", treeMesh);
            Child("Ground", groundMesh);

            var c = Camera.main;
            if (c == null) c = new GameObject("Camera", typeof(Camera)).GetComponent<Camera>();
            cam = c.transform;
            if (FindAnyObjectByType<Light>() == null)
            {
                var l = new GameObject("Sun", typeof(Light)).GetComponent<Light>();
                l.type = LightType.Directional; l.shadows = LightShadows.Soft;
                l.transform.rotation = Quaternion.Euler(50, -30, 0);
            }
            Restart();
        }

        /// <summary>Evolution/VertexLit takes its fill light from globals EvoLighting sets each frame in the replay;
        /// a scene without it would leave everything out of the sun black. These are its midday values.</summary>
        public static void Daylight()
        {
            Color sky = EvoPalette.Light(43, 0.82f), ground = EvoPalette.Light(4, 0.64f);
            Shader.SetGlobalColor("_EvoSkyAmbient", sky * 0.75f);
            Shader.SetGlobalColor("_EvoGroundAmbient", ground * 0.6f);
            RenderSettings.ambientLight = sky * 0.5f;
        }

        void Child(string name, Mesh m)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = m;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        public void Restart()
        {
            evo = new TreeEvolution(config);
            standIndex = 0;
            StepOnce();                 // generation 0 as seeded, so there's something to show
        }

        /// <summary>Evaluates a generation and breeds the next. What's shown is the generation just evaluated.</summary>
        void StepOnce()
        {
            last = evo.Step();
            dirty = true;
        }

        void Update()
        {
            if (evo == null) return;
            if (running && evo.generation < targetGenerations)
            {
                var sw = Stopwatch.StartNew();
                do StepOnce(); while (sw.Elapsed.TotalMilliseconds < msPerFrame && evo.generation < targetGenerations);
            }
            if (dirty && Time.unscaledTime >= rebuildAt) { Rebuild(); rebuildAt = Time.unscaledTime + 0.4f; }
            if (!userTurned) yaw += orbitSpeed * Time.deltaTime;
            PlaceCamera();
        }

        void Rebuild()
        {
            dirty = false;
            mesher.Clear();
            mesher.bare = bareWood; mesher.roots = aerialRoots;
            if (show == Show.Stand && evo.lastStands.Count > 0)
            {
                standIndex = Mathf.Clamp(standIndex, 0, evo.lastStands.Count - 1);
                var (plants, r) = evo.lastStands[standIndex];
                mesher.AddStand(plants, r);
                frameRadius = (config.model.plot > 0 ? (float)config.model.plot * 0.6f : (float)config.standRadius) + 3;
            }
            else
            {
                var b = evo.Best;
                mesher.AddTree(b, 0, 0, false);
                frameRadius = Mathf.Max(2.5f, (float)b.stats.width + 1);
            }
            mesher.ToMesh(treeMesh);
            frameHeight = Mathf.Max(2, treeMesh.bounds.max.y);
            var gs = groundMesh;
            gs.Clear();
            var d = Disc(frameRadius * 1.25f, new Color(0.36f, 0.42f, 0.30f, 0));
            gs.SetVertices(d.vertices); gs.SetNormals(d.normals); gs.SetColors(d.colors); gs.SetTriangles(d.triangles, 0);
            Destroy(d);
        }

        void PlaceCamera()
        {
            if (cam == null) return;
            float r = Mathf.Max(frameRadius, frameHeight * 0.75f) * 2.1f / zoom;
            var target = new Vector3(0, frameHeight * 0.45f, 0);
            var rot = Quaternion.Euler(pitch, yaw, 0);
            cam.position = target + rot * new Vector3(0, 0, -r);
            cam.rotation = Quaternion.LookRotation(target - cam.position);
        }

        void OnGUI()
        {
            if (evo == null) return;
            var e = Event.current;
            var panel = new Rect(10, 10, 360, 370);
            if (!panel.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDrag) { yaw += e.delta.x * 0.4f; pitch = Mathf.Clamp(pitch + e.delta.y * 0.3f, -5, 80); userTurned = true; e.Use(); }
                else if (e.type == EventType.ScrollWheel) { zoom = Mathf.Clamp(zoom * (e.delta.y < 0 ? 1.08f : 0.926f), 0.4f, 4); e.Use(); }
            }

            GUILayout.BeginArea(panel, GUI.skin.box);
            GUILayout.Label($"Generation {last.gen}   alive {last.alive}/{config.population}   viable {last.viable}");
            GUILayout.Label($"Strangled {last.strangledShare:P0}   shaded out {last.shadedShare:P0}   grip {last.meanGrip:0.00}");
            GUILayout.Label($"Growth passes {last.meanPasses:0.0}   wind share of load {last.meanWindShare:P0}   wood {last.meanWood:0} m³");
            GUILayout.Label($"Height {last.meanHeight:0.0} m (max {last.maxHeight:0.0})   trunk r {last.meanTrunkR:0.00} m");
            GUILayout.Label($"Net energy {last.meanNet:0} (best {last.bestNet:0})   seeds {last.meanSeeds:0.00}");
            GUILayout.Label($"Best rules  {last.bestRules}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(running ? "Pause" : "Run")) running = !running;
            if (GUILayout.Button("Step")) { StepOnce(); }
            if (GUILayout.Button("Restart")) Restart();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            var ns = (Show)GUILayout.Toolbar((int)show, new[] { "Best tree", "Stand" });
            if (ns != show) { show = ns; dirty = true; }
            GUI.enabled = show == Show.Stand;
            if (GUILayout.Button("<", GUILayout.Width(26))) { standIndex = (standIndex + evo.lastStands.Count - 1) % Math.Max(1, evo.lastStands.Count); dirty = true; }
            if (GUILayout.Button(">", GUILayout.Width(26))) { standIndex = (standIndex + 1) % Math.Max(1, evo.lastStands.Count); dirty = true; }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool nb = GUILayout.Toggle(bareWood, "Bare wood"), nr = GUILayout.Toggle(aerialRoots, "Aerial roots");
            if (nb != bareWood || nr != aerialRoots) { bareWood = nb; aerialRoots = nr; dirty = true; }
            GUILayout.EndHorizontal();
            if (show == Show.Stand && evo.lastStands.Count > 0)
            {
                var (pl, r) = evo.lastStands[Mathf.Clamp(standIndex, 0, evo.lastStands.Count - 1)];
                int dead = 0, shade = 0;
                for (int i = 0; i < r.size; i++) { if (r.shaded[i]) shade++; else if (r.dead[i]) dead++; }
                GUILayout.Label($"Stand {standIndex + 1}/{evo.lastStands.Count}: {dead} strangled, {shade} shaded out, {r.grapples.Count} grappling roots");
            }
            else if (evo.Best != null)
            {
                var b = evo.Best;
                GUILayout.Label($"{b.stats.cells} cells, {b.stats.leaves}×{b.stats.leafK} leaves, {b.stats.fruit} fruit, load {b.stats.stress:0.00}");
            }
            if (GUILayout.Button("Export specimens + history")) status = Export();
            if (status.Length > 0) GUILayout.Label(status);
            GUILayout.EndArea();
        }

        /// <summary>Writes specimens.json (for evolved_trees.html) and gens.csv to EvoRuns/trees_seed&lt;N&gt;_&lt;time&gt;/.</summary>
        public string Export()
        {
            var run = new TreeRunFiles(evo);
            run.SnapshotFinal();
            string dir = run.Write(Application.isEditor ? Path.Combine(Application.dataPath, "..", "EvoRuns") : Path.Combine(Application.persistentDataPath, "EvoRuns"));
            UnityEngine.Debug.Log($"Evolved trees exported to {dir}");
            return "Saved to " + Path.GetFileName(dir);
        }

        static Mesh Disc(float r, Color c)
        {
            const int N = 64;
            var m = new Mesh { name = "Ground" };
            var vs = new Vector3[N + 1]; var ns = new Vector3[N + 1]; var cs = new Color[N + 1]; var ts = new int[N * 3];
            vs[0] = Vector3.zero;
            for (int i = 0; i <= N; i++) { ns[i] = Vector3.up; cs[i] = c; }
            for (int i = 0; i < N; i++)
            {
                float a = i * Mathf.PI * 2 / N;
                vs[i + 1] = new Vector3(Mathf.Cos(a) * r, -0.01f, Mathf.Sin(a) * r);
                ts[i * 3] = 0; ts[i * 3 + 1] = 1 + (i + 1) % N; ts[i * 3 + 2] = 1 + i;
            }
            m.vertices = vs; m.normals = ns; m.colors = cs; m.triangles = ts;
            return m;
        }

        void OnDestroy()
        {
            if (mat != null) Destroy(mat);
            if (treeMesh != null) Destroy(treeMesh);
            if (groundMesh != null) Destroy(groundMesh);
        }
    }
}
