using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Imported models (GLB, through glTFast) for the plants and the ground cover, drawn in the shared art style:
    /// each keeps its own texture, but is lit by Evolution/VertexLit (_EVO_TEXTURED) like everything else. Leaves are
    /// two-sided alpha cut-outs and can be re-tinted by a plant's genes; bark, rock and flowers keep their colours.
    ///
    /// Put .glb files under any Resources/EvoModels folder; every mesh in them is available by its glTF mesh name.
    /// Models are normalised to stand on y = 0 at the origin; Fit() scales one to a wanted height.</summary>
    public sealed class EvoModels
    {
        public sealed class Model
        {
            public string name;
            public Mesh mesh;
            public Material[] mats;               // per submesh
            public bool[] leafy;                  // per submesh: takes the gene tint
            public Matrix4x4 bake;                // node transform, moved to stand on y = 0 at the origin
            public float height, radius;
            public int tris;
            /// <summary>Scale to a wanted height; flat models (decals, lying branches) are sized by width instead.</summary>
            public Matrix4x4 Fit(float wantHeight) => Matrix4x4.Scale(Vector3.one * (height < radius * 0.3f ? wantHeight / Mathf.Max(1e-4f, radius) : wantHeight / Mathf.Max(1e-4f, height))) * bake;
        }

        readonly Dictionary<string, Model> models = new Dictionary<string, Model>();
        readonly Dictionary<(Material, bool), Material> swayCopies = new Dictionary<(Material, bool), Material>();
        readonly Dictionary<int, MaterialPropertyBlock> tints = new Dictionary<int, MaterialPropertyBlock>();
        readonly MaterialPropertyBlock noTint = new MaterialPropertyBlock();
        static readonly int TintId = Shader.PropertyToID("_Tint");
        static readonly Matrix4x4[] chunk = new Matrix4x4[1023];
        readonly Bounds bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        public int Count => models.Count;

        public Model Get(string name) => name != null && models.TryGetValue(name, out var m) ? m : null;

        static Texture GetTex(Material m)
        {
            foreach (var p in new[] { "baseColorTexture", "_BaseMap", "_MainTex", "_BaseColorMap" })
                if (m.HasProperty(p) && m.GetTexture(p) != null) return m.GetTexture(p);
            return null;
        }

        static Color GetColour(Material m)
        {
            foreach (var p in new[] { "baseColorFactor", "_BaseColor", "_Color" })
                if (m.HasProperty(p)) return m.GetColor(p);
            return Color.white;
        }

        static bool IsCutout(Material m) =>
            m.renderQueue >= 2450 || m.name.Contains("Leaves") || m.name.Contains("Flower") || m.name.Contains("Petal") || m.name.Contains("Leaf") || m.name.Contains("Grass");

        /// <summary>Load every model under Resources/EvoModels. baseMat: the plant material (Evolution/VertexLit with the
        /// plants' keywords); each texture gets a copy of it.</summary>
        public static EvoModels Load(Material baseMat)
        {
            var lib = new EvoModels();
            var made = new Dictionary<(Texture, Color, bool), Material>();
            foreach (var go in Resources.LoadAll<GameObject>("EvoModels"))
            {
                var root = go.transform;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh; var mr = mf.GetComponent<MeshRenderer>();
                    if (mesh == null || mr == null || lib.models.ContainsKey(mesh.name)) continue;
                    var src = mr.sharedMaterials;
                    var model = new Model { name = mesh.name, mesh = mesh, mats = new Material[mesh.subMeshCount], leafy = new bool[mesh.subMeshCount] };
                    for (int s = 0; s < mesh.subMeshCount; s++)
                    {
                        var sm = src[Mathf.Min(s, src.Length - 1)];
                        var tex = sm != null ? GetTex(sm) : null;
                        var col = sm != null ? GetColour(sm) : Color.white;
                        bool cut = sm != null && IsCutout(sm);
                        model.leafy[s] = sm != null && (sm.name.Contains("Leaves") || sm.name.Contains("Leaf") || sm.name.Contains("Grass"));
                        if (!made.TryGetValue((tex, col, cut), out var m))
                        {
                            m = new Material(baseMat) { name = $"Evo {(sm != null ? sm.name : "model")}", enableInstancing = true };
                            m.EnableKeyword("_EVO_TEXTURED");
                            m.SetTexture("_BaseMap", tex != null ? tex : Texture2D.whiteTexture);
                            m.SetColor("_BaseColor", new Color(col.r, col.g, col.b, 1f));
                            m.SetFloat("_Cutoff", cut ? 0.45f : 0f);
                            m.SetFloat("_Cull", cut ? (float)CullMode.Off : (float)CullMode.Back);
                            m.SetColor("_Tint", new Color(1, 1, 1, 0));
                            made[(tex, col, cut)] = m;
                        }
                        model.mats[s] = m;
                    }
                    // the node's transform within its file, then stand it on y = 0 at the origin
                    var node = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    var b = mesh.bounds; var lo = new Vector3(1e9f, 1e9f, 1e9f); var hi = -lo;
                    for (int c = 0; c < 8; c++)
                    {
                        var corner = node.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1)));
                        lo = Vector3.Min(lo, corner); hi = Vector3.Max(hi, corner);
                    }
                    var centre = (lo + hi) * 0.5f;
                    model.bake = Matrix4x4.Translate(new Vector3(-centre.x, -lo.y, -centre.z)) * node;
                    model.height = hi.y - lo.y;
                    model.radius = Mathf.Max(hi.x - lo.x, hi.z - lo.z) * 0.5f;
                    for (int s = 0; s < mesh.subMeshCount; s++) model.tris += (int)mesh.GetIndexCount(s) / 3;
                    lib.models[mesh.name] = model;
                }
            }
            return lib;
        }

        MaterialPropertyBlock Tint(Color c)
        {
            int key = ((int)(c.r * 63) << 12) | ((int)(c.g * 63) << 6) | (int)(c.b * 63);
            if (!tints.TryGetValue(key, out var b)) { b = new MaterialPropertyBlock(); b.SetColor(TintId, new Color(c.r, c.g, c.b, 1f)); tints[key] = b; }
            return b;
        }

        /// <summary>The swaying version of a material (grass, flowers).</summary>
        Material Sway(Material m)
        {
            if (!swayCopies.TryGetValue((m, true), out var s)) { s = new Material(m) { name = m.name + " (sway)" }; s.EnableKeyword("_EVO_SWAY"); swayCopies[(m, true)] = s; }
            return s;
        }

        /// <summary>Draw many copies. tint.a > 0 re-tints the leafy parts; shadows for trees and stones.</summary>
        public void Draw(Model m, List<Matrix4x4> at, Color tint, bool shadows, bool sway = false, bool tintAll = false)
        {
            if (m == null || at.Count == 0) return;
            for (int s = 0; s < m.mesh.subMeshCount; s++)
            {
                var rp = new RenderParams(sway ? Sway(m.mats[s]) : m.mats[s])
                {
                    shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off, receiveShadows = true, worldBounds = bounds,
                    matProps = (m.leafy[s] || tintAll) && tint.a > 0 ? Tint(tint) : noTint,
                };
                for (int o = 0; o < at.Count; o += chunk.Length)
                {
                    int n = Mathf.Min(chunk.Length, at.Count - o);
                    at.CopyTo(o, chunk, 0, n);
                    Graphics.RenderMeshInstanced(rp, m.mesh, s, chunk, n);
                }
            }
        }
    }
}
