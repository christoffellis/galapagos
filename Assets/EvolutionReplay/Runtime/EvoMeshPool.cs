using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Meshes drawn one at a time (each L-tree is its own mesh, so is its fruit) through pooled MeshRenderers
    /// rather than Graphics.RenderMeshInstanced. An instanced call costs ~40 us of render-thread setup whatever it
    /// holds, and a one-instance call pays it for one tree, in every shadow cascade and the depth-normals and colour
    /// passes. A renderer goes through Unity's own culling (per cascade, in jobs) and the SRP Batcher instead, at a
    /// fraction of that. Same material, same matrix, same shader: the picture doesn't change.
    ///
    /// Use per frame: Begin, Draw each mesh, End. Renderers persist (immediate draws don't), so End hides whatever wasn't
    /// drawn this frame, and a frame that never called Begin (the owner skipped its draw) is hidden before it renders.
    /// Objects live under the given parent and go with it.</summary>
    public sealed class EvoMeshPool
    {
        public static bool enabled = true;                // false: owners draw instanced as before (profiling A/B)

        sealed class Slot
        {
            public GameObject go; public Transform tr; public MeshFilter mf; public MeshRenderer mr;
            public Mesh mesh; public Matrix4x4 m; public ShadowCastingMode sh; public int used; public bool shown; public float pad;
        }

        readonly Material mat;
        readonly Transform parent;
        readonly string label;
        readonly Dictionary<Mesh, List<Slot>> byMesh = new Dictionary<Mesh, List<Slot>>();
        readonly List<Slot> all = new List<Slot>(), free = new List<Slot>();
        readonly List<Mesh> gone = new List<Mesh>();
        int frame, beganAt = int.MinValue;
        bool hooked;

        public int Shown { get; private set; }

        public EvoMeshPool(Material mat, Transform parent, string label)
        {
            this.mat = mat; this.parent = parent; this.label = label;
            RenderPipelineManager.beginContextRendering += Guard; hooked = true;
        }

        public void Dispose()
        {
            if (hooked) { RenderPipelineManager.beginContextRendering -= Guard; hooked = false; }
            foreach (var s in all)
                if (s.go != null && s.go) { if (Application.isPlaying) Object.Destroy(s.go); else Object.DestroyImmediate(s.go); }
            all.Clear(); free.Clear(); byMesh.Clear();
        }

        public void Begin() { frame++; beganAt = Time.frameCount; Shown = 0; }

        /// <summary>Draw mesh with matrix m this frame. pad (world units) widens its culling box for what the shader
        /// moves past the vertices (breathing crowns, leaf cards).</summary>
        public void Draw(Mesh mesh, in Matrix4x4 m, ShadowCastingMode shadows, float pad)
        {
            if (mesh == null) return;
            Slot s = null;
            if (byMesh.TryGetValue(mesh, out var l))
            {
                for (int i = 0; i < l.Count; i++) if (l[i].used != frame) { s = l[i]; break; }
            }
            else byMesh[mesh] = l = new List<Slot>(1);
            if (s == null)
            {
                s = free.Count > 0 ? Pop() : New();
                s.mesh = mesh; s.mf.sharedMesh = mesh; s.m = default; s.pad = -1f;
                l.Add(s);
            }
            s.used = frame;
            if (s.m != m || s.pad != pad)
            {
                if (s.m != m)
                {
                    s.tr.SetPositionAndRotation(m.GetPosition(), m.rotation);
                    s.tr.localScale = m.lossyScale;
                }
                float sc = Mathf.Max(1e-4f, Mathf.Abs(s.tr.localScale.x));
                var b = mesh.bounds;
                b.Expand(pad * 2f / sc);
                s.mr.localBounds = b;
                s.m = m; s.pad = pad;
            }
            if (s.sh != shadows) { s.mr.shadowCastingMode = shadows; s.sh = shadows; }
            if (!s.shown) { s.mr.enabled = true; s.shown = true; }
            Shown++;
        }

        /// <summary>Hide what wasn't drawn this frame; now and then hand back renderers whose mesh is long unused.</summary>
        public void End()
        {
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i];
                if (s.used != frame && s.shown) { s.mr.enabled = false; s.shown = false; }
            }
            if (frame % 120 != 0) return;
            gone.Clear();
            foreach (var kv in byMesh)
            {
                var l = kv.Value;
                for (int i = l.Count - 1; i >= 0; i--)
                {
                    var s = l[i];
                    if (kv.Key != null && frame - s.used < 120) continue;
                    s.mf.sharedMesh = null; s.mesh = null;
                    if (s.shown) { s.mr.enabled = false; s.shown = false; }
                    l.RemoveAt(i); free.Add(s);
                }
                if (l.Count == 0) gone.Add(kv.Key);
            }
            foreach (var k in gone) byMesh.Remove(k);
        }

        public void HideAll()
        {
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i];
                if (s.shown) { if (s.mr != null) s.mr.enabled = false; s.shown = false; }
            }
            Shown = 0;
        }

        // a frame rendered without Begin: the owner drew nothing, so nothing of ours shows (as with immediate draws)
        void Guard(ScriptableRenderContext ctx, List<Camera> cams)
        {
            if (parent == null) { Dispose(); return; }        // the world went (its renderers with it): let go of the hook
            if (beganAt != Time.frameCount) HideAll();
        }

        Slot Pop() { var s = free[free.Count - 1]; free.RemoveAt(free.Count - 1); return s; }

        Slot New()
        {
            var go = new GameObject(label) { hideFlags = HideFlags.HideAndDontSave };
            if (parent != null) go.transform.SetParent(parent, false);
            var s = new Slot { go = go, tr = go.transform, mf = go.AddComponent<MeshFilter>(), mr = go.AddComponent<MeshRenderer>() };
            var mr = s.mr;
            mr.sharedMaterial = mat;
            mr.receiveShadows = true;
            mr.shadowCastingMode = s.sh = ShadowCastingMode.On;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            mr.allowOcclusionWhenDynamic = false;
            mr.enabled = false;
            all.Add(s);
            return s;
        }
    }
}
