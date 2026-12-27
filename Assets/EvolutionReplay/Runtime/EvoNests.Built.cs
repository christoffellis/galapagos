using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The huts you shaped yourself (HutDesign, CampHut.Blocks; TRIBAL.md section 15): each has its own meshes, made
    /// again when its shape or its style changes. The detailed one is made on another thread, the plain one standing in till
    /// it's done, and all the while a shape is being dragged.</summary>
    public sealed partial class EvoNests
    {
        /// <summary>From the director: each hut's own design (null: as its people build), the one being dragged about, and the one being
        /// shaped (-1).</summary>
        public List<HutDesign> hutDesign; public int shapeLive = -1, shapeOpen = -1;
        sealed class Built { public HutDesign d; public int key, cult; public Mesh near, far; public bool nearOld, farOld; public CampHut.Making job; public int jobKey; public float settled = -9f; }
        readonly List<Built> built = new List<Built>();
        /// <summary>How long the last detailed one took to make (ms).</summary>
        public float builtMs;
        /// <summary>Make them at once, not on another thread (stills).</summary>
        public static bool builtAtOnce = Application.isBatchMode;

        HutDesign DesignAt(int q) => hutDesign != null && q < hutDesign.Count && hutDesign[q] != null && hutDesign[q].Count > 0 ? hutDesign[q] : null;

        /// <summary>Begun again from nothing: there's no hut there till it has a shape.</summary>
        bool Cleared(int q) => q == shapeOpen && hutDesign != null && q < hutDesign.Count && hutDesign[q] != null && hutDesign[q].Count == 0;

        void Drop(ref Mesh m)
        {
            if (m == null) return;
            EvoBRG.Current?.Forget(m); batch.Remove(m); if (Application.isPlaying) Object.Destroy(m); else Object.DestroyImmediate(m); m = null;
        }

        /// <summary>Meshes of huts gone, or back to their people's own shape.</summary>
        void BuiltTidy() { for (int q = 0; q < built.Count; q++) if (built[q] != null && (q >= hutP.Count || DesignAt(q) == null)) { Drop(ref built[q].near); Drop(ref built[q].far); built[q] = null; } }

        Mesh BuiltMesh(int q, HutDesign d, bool close)
        {
            while (built.Count <= q) built.Add(null);
            var b = built[q] ??= new Built(); var c = gear.c;
            if (!ReferenceEquals(b.d, d) || b.cult != c.Key) { int key; unchecked { key = d.Key * 31 + c.Key; } b.d = d; b.cult = c.Key; if (key != b.key) { b.key = key; b.nearOld = b.farOld = true; } }
            int seed = c.seed * 29 + q;
            Mesh Far() { if (b.far == null || b.farOld) { Drop(ref b.far); b.far = CampHut.Build(d, c, seed, true, campSx); b.farOld = false; } return b.far; }
            if (!close) return Far();
            if (!b.nearOld) return b.near != null ? b.near : Far();
            if (q == shapeLive) return Far();
            float t = Time.realtimeSinceStartup; Mesh m;
            if (builtAtOnce) m = CampHut.Build(d, c, seed, false, campSx);
            else
            {
                if (b.job == null) { b.job = new CampHut.Making(d, c, seed, campSx); b.jobKey = b.key; }
                if (!b.job.Ready) return Far();
                bool stale = b.jobKey != b.key; m = stale ? null : b.job.Take(); b.job = null; if (stale) return Far();      // (changed since: the next)
            }
            builtMs = (Time.realtimeSinceStartup - t) * 1000f; Drop(ref b.near); b.near = m; b.nearOld = false; if (!builtAtOnce && q == shapeOpen) b.settled = Time.realtimeSinceStartup; return m != null ? m : Far();
        }

        void DrawBuilt(int q, HutDesign d, bool close, float bt)
        {
            float k = Drop(bt, 0.1f, out float rise); if (k <= 0.001f) return; var m = BuiltMesh(q, d, close); var up = hutP[q].normalized;
            float st = Time.realtimeSinceStartup - built[q].settled, give = st < 0.6f ? 0.035f * Mathf.Exp(-7f * st) * Mathf.Sin(24f * st) : 0f;      // (its details land: it gives a little)
            var px = Matrix4x4.Translate(up * rise) * HutStand(q) * Matrix4x4.Scale(new Vector3(k * (1f - 0.5f * give), k * (1f + give), k * (1f - 0.5f * give))); Add(m, px); if (close && DeckOf(q) == null) Contact(m, px, k);
        }

        /// <summary>Where the q-th hut's model stands (as CampPart puts it).</summary>
        Matrix4x4 HutStand(int q)
        {
            CampFrame(hutP[q], homeOn ? homeP : Vector3.zero, out var f, out var s, FaceAt(hutFace, q)); var up = hutP[q].normalized; var deck = DeckOf(q); var at = up * (world.BaseR + (deck != null ? deck.h : world.HeightP(hutP[q]))); float a = EvoPossession.HutDoor(q) * Mathf.Deg2Rad;
            return Matrix4x4.TRS(at, (deck != null ? Quaternion.identity : world.Tilt(at, 35f, 0.3f)) * CampFace(up, f * Mathf.Cos(a) + s * Mathf.Sin(a)), Vector3.one);
        }

        /// <summary>From a hut's own frame (HutDesign's: x to its front, z up) to the world.</summary>
        public Matrix4x4 HutPlace(int q)
        {
            var z = Matrix4x4.zero; z.SetColumn(0, new Vector4(campSx, 0f, 0f, 0f)); z.SetColumn(1, new Vector4(0f, 0f, campSx, 0f)); z.SetColumn(2, new Vector4(0f, 1f, 0f, 0f)); z.m33 = 1f; return HutStand(q) * z;
        }

        void BuiltGlow(int q, HutDesign d)
        {
            foreach (var w in CampHut.DoorsOf(d)) { if (w.z < 0.05f) { var g = HutPlace(q).MultiplyPoint3x4(w.at + w.dir * 0.75f); doorGlow.Add(g.normalized * (world.BaseR + (DeckOf(q)?.h ?? world.HeightP(g)) + 0.6f)); } return; }
        }

        /// <summary>The people the q-th hut is built by, and the shape it would have if they'd had their way.</summary>
        public CampCulture HutCulture(int q) => CultAt(hutCult, q) ?? culture;
        public HutDesign HutAsBuilt(int q) { var c = HutCulture(q); return c == null ? HutDesign.Base(0, null) : HutDesign.Like(c.shape.Kin(c.seed * 17 + q % HutKinds, HutRoles[q % HutKinds]), c.roof); }
    }
}
