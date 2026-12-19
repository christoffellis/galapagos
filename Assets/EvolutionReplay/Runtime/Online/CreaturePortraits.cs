using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Online
{
    /// <summary>Pictures of saved creatures for the library's tiles. A record's body (genes, seed, custom shape) is forged
    /// into its meshes off the main thread (CreatureForge, the same mesher as the world's animals), then drawn once in
    /// rest pose into a small render texture with Hidden/Evolution/Portrait: a studio of its own, three-quarters from the
    /// front, framed tight on the body. Nothing of the world is needed, so the main menu can show them before one exists.
    /// Get asks for a picture (null until it's ready); Tick, once a frame outside OnGUI, starts builds and draws the
    /// finished ones. Pictures are kept for the most recently shown records and redrawn if the texture is lost.</summary>
    public sealed class CreaturePortraits : IDisposable
    {
        public const int Size = 256;
        const int Cells = 70, MaxRunning = 2, MaxKept = 96;
        static readonly float ViewYaw = 38f, ViewPitch = 16f;   // from the head's side, a little above

        sealed class Entry
        {
            public CreatureRecord rec;
            public RenderTexture rt;
            public int job = -1;              // the forge build under way (-1 none)
            public bool failed;
            public int lastAsked;
        }

        readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();
        readonly Dictionary<int, Entry> jobs = new Dictionary<int, Entry>();
        readonly List<CreatureForge.Result> done = new List<CreatureForge.Result>();
        readonly List<Vector3> verts = new List<Vector3>();
        CreatureForge forge;
        Material mat;
        CommandBuffer cmd;
        int nextJob, frame;
        static readonly int ViewId = Shader.PropertyToID("_EvoPortraitView");

        /// <summary>A record's picture, or null while it's being made (or it has no body to draw: see Has).</summary>
        public Texture Get(CreatureRecord r)
        {
            if (!Has(r)) return null;
            string key = Key(r);
            if (!cache.TryGetValue(key, out var e)) cache[key] = e = new Entry { rec = r };
            e.rec = r; e.lastAsked = frame;
            return e.rt != null && e.rt.IsCreated() && e.job < 0 ? e.rt : null;
        }

        /// <summary>Whether a record can have a picture (the classic "any grazer" start has no one body).</summary>
        public static bool Has(CreatureRecord r) => r != null && r.body != null;

        /// <summary>True if its picture failed to build (show the fallback, not a spinner).</summary>
        public bool Failed(CreatureRecord r) => Has(r) && cache.TryGetValue(Key(r), out var e) && e.failed;

        static string Key(CreatureRecord r) =>
            (r.cloudId ?? r.localId ?? (r.founder >= 0 ? "founder" + r.founder : "obj" + RuntimeHelpers.GetHashCode(r))) + "|" + r.updatedAt;

        /// <summary>Once a frame, outside OnGUI (it draws into textures): finish builds, start new ones for pictures asked
        /// for lately, drop the oldest beyond the budget.</summary>
        public void Tick()
        {
            frame++;
            if (forge == null && cache.Count == 0) return;
            if (forge != null)
            {
                done.Clear();
                forge.Poll(done);
                foreach (var res in done)
                {
                    if (jobs.TryGetValue(res.species, out var e)) { jobs.Remove(res.species); e.job = -1; Draw(e, res); }
                    foreach (var p in res.parts) Kill(p.Value);
                }
            }
            // start builds: the most recently asked first; a picture lost with its texture is redrawn
            while (jobs.Count < MaxRunning)
            {
                Entry best = null;
                foreach (var e in cache.Values)
                    if (e.job < 0 && !e.failed && (e.rt == null || !e.rt.IsCreated()) && frame - e.lastAsked < 3 && (best == null || e.lastAsked > best.lastAsked)) best = e;
                if (best == null) break;
                Start(best);
            }
            if (cache.Count > MaxKept)
            {
                var order = new List<KeyValuePair<string, Entry>>(cache);
                order.Sort((a, b) => a.Value.lastAsked.CompareTo(b.Value.lastAsked));
                for (int i = 0; i < order.Count - MaxKept; i++)
                {
                    var e = order[i].Value;
                    if (e.job >= 0) continue;
                    Release(e);
                    cache.Remove(order[i].Key);
                }
            }
        }

        void Start(Entry e)
        {
            try
            {
                forge ??= new CreatureForge();
                var row = CreatureCodec.Genes(e.rec.body);
                var g = new float[row.Length];
                for (int i = 0; i < g.Length; i++) g[i] = (float)row[i];
                int id = nextJob++;
                forge.Request(id, 0, g, CreatureCodec.Seed(e.rec.body), Cells, Sim.SimTables.G, e.rec.name ?? "portrait", CreatureCodec.Shape(e.rec.body));
                e.job = id; jobs[id] = e;
            }
            catch (Exception ex) { e.failed = true; Debug.LogWarning($"[Portraits] couldn't build \"{e.rec.name}\": {ex.Message}"); }
        }

        void Draw(Entry e, CreatureForge.Result res)
        {
            if (res.parts.Count == 0) { e.failed = true; return; }
            if (mat == null)
            {
                var sh = Shader.Find("Hidden/Evolution/Portrait");
                if (sh == null) { e.failed = true; Debug.LogWarning("[Portraits] Hidden/Evolution/Portrait isn't in the build"); return; }
                mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (e.rt == null)
                e.rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                { antiAliasing = 4, name = "EvoPortrait", hideFlags = HideFlags.HideAndDontSave };
            if (!e.rt.IsCreated()) e.rt.Create();

            // the view: looking at the body from in front of its right shoulder, a little above (+x is its head)
            var look = Quaternion.Euler(ViewPitch, -90f - ViewYaw, 0f);         // camera rotation: forward = from the camera into the scene
            var inv = Quaternion.Inverse(look);
            // frame tight on every vertex, in the view's axes (orthographic: a catalogue picture, nothing foreshortened)
            Vector3 lo = new Vector3(1e9f, 1e9f, 1e9f), hi = -lo;
            foreach (var p in res.parts)
            {
                verts.Clear(); p.Value.GetVertices(verts);
                foreach (var v in verts) { var q = inv * v; lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
            }
            if (lo.x > hi.x) { e.failed = true; return; }
            var mid = (lo + hi) * 0.5f;
            float half = Mathf.Max(hi.x - lo.x, hi.y - lo.y) * 0.5f * 1.1f + 1e-4f;   // a margin round it
            float depth = hi.z - lo.z + 1f;
            var eye = look * new Vector3(mid.x, mid.y, lo.z - 0.5f);
            var view = Matrix4x4.TRS(eye, look, new Vector3(1f, 1f, -1f)).inverse;   // Unity cameras look down -z
            var proj = Matrix4x4.Ortho(-half, half, -half, half, 0.01f, depth + 0.5f);

            cmd ??= new CommandBuffer { name = "EvoPortrait" };
            cmd.Clear();
            cmd.SetRenderTarget(e.rt);
            cmd.ClearRenderTarget(true, true, Color.clear);
            cmd.SetViewProjectionMatrices(view, proj);
            cmd.SetGlobalVector(ViewId, -(look * Vector3.forward));
            foreach (var p in res.parts)
                for (int s = 0; s < p.Value.subMeshCount; s++) cmd.DrawMesh(p.Value, Matrix4x4.identity, mat, s, 0);
            Graphics.ExecuteCommandBuffer(cmd);
            e.failed = false;
        }

        static void Release(Entry e)
        {
            if (e.rt == null) return;
            e.rt.Release();
            Kill(e.rt);
            e.rt = null;
        }

        static void Kill(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        public void Dispose()
        {
            if (forge != null)
            {
                done.Clear();
                forge.Poll(done, true);
                foreach (var res in done) foreach (var p in res.parts) Kill(p.Value);
                forge.Dispose(); forge = null;
            }
            foreach (var e in cache.Values) Release(e);
            cache.Clear(); jobs.Clear();
            if (mat != null) Kill(mat);
            cmd?.Release(); cmd = null;
        }
    }
}
