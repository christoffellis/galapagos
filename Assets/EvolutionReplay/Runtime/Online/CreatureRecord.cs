using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay.Online
{
    /// <summary>What an animal lives as: the sim's founding kinds (SimRun.Found: 0 grazer, 1 hunter, 2 scavenger, 3 swimmer).</summary>
    public enum CreatureKind { Grazer = 0, Predator = 1, BottomFeeder = 2, Swimmer = 3 }

    /// <summary>A saved animal: the player's own (a local file, an upload, or both), a built-in founding species, or one
    /// published by someone else. body and brain are the backend's opaque payloads (CreatureCodec writes and reads them);
    /// a marketplace entry is listed without them and fetched when used.</summary>
    public sealed class CreatureRecord
    {
        public string localId;                    // its file in the local store (null: not saved here)
        public string cloudId;                    // its id on the backend (null: never uploaded)
        public string ownerId, ownerName;
        public string name = "", description = "";
        public bool published;
        public string updatedAt;                  // ISO time, for sorting
        public Dictionary<string, object> body, brain;
        public int schemaVersion = GalapagosConfig.SchemaVersion;
        public int founder = -1;                  // a built-in founding species (FounderSpecies index)
        public PlayerKind? anyOfKind;             // the classic start: "any grazer" (an animal of the kind, picked on arrival)

        public bool HasData => body != null || anyOfKind.HasValue;
        public bool BuiltIn => founder >= 0 || anyOfKind.HasValue;
        public bool Mine => !BuiltIn && (localId != null || (cloudId != null && ownerId != null && ownerId == GalapagosAuth.UserId));
        public bool Uploaded => cloudId != null;

        public CreatureKind Kind
        {
            get
            {
                if (anyOfKind.HasValue) return (CreatureKind)(int)anyOfKind.Value;
                if (body != null && MiniJson.Get(body, "kind") is string k) return CreatureCodec.KindFrom(k);
                return CreatureKind.Grazer;
            }
        }

        public Color Colour
        {
            get
            {
                if (anyOfKind.HasValue) return anyOfKind == PlayerKind.Grazer ? EvoUI.Leaf : anyOfKind == PlayerKind.Predator ? EvoUI.Coral : EvoPalette.Get(26);
                if (body == null || !(MiniJson.Get(body, "genes") is Dictionary<string, object> g)) return EvoUI.Muted;
                float C(string n) => Mathf.Clamp01(g.TryGetValue(n, out var v) ? MiniJson.F(v) : 0.5f);
                return new Color(C("r"), C("g"), C("b"));
            }
        }

        /// <summary>The same animal as another record (a cloud copy of a local save).</summary>
        public bool Same(CreatureRecord o) => o != null && ((localId != null && localId == o.localId) || (cloudId != null && cloudId == o.cloudId)
                                                            || (founder >= 0 && founder == o.founder) || (anyOfKind.HasValue && anyOfKind == o.anyOfKind));

        public CreatureRecord Clone() => (CreatureRecord)MemberwiseClone();

        /// <summary>Fill in from the backend's creature object.</summary>
        public static CreatureRecord FromApi(Dictionary<string, object> o, CreatureRecord into = null)
        {
            var r = into ?? new CreatureRecord();
            r.cloudId = MiniJson.S(MiniJson.Get(o, "id"));
            r.name = MiniJson.S(MiniJson.Get(o, "name"));
            r.description = MiniJson.S(MiniJson.Get(o, "description"));
            r.published = MiniJson.Get(o, "is_published") is bool b && b;
            r.updatedAt = MiniJson.S(MiniJson.Get(o, "updated_at"));
            r.schemaVersion = Math.Max(1, MiniJson.I(MiniJson.Get(o, "schema_version")));
            if (MiniJson.Get(o, "owner") is Dictionary<string, object> ow)
            {
                r.ownerId = MiniJson.S(MiniJson.Get(ow, "id"));
                r.ownerName = MiniJson.Get(ow, "display_name") as string;
            }
            if (MiniJson.Get(o, "body") is Dictionary<string, object> bd) r.body = bd;
            if (MiniJson.Get(o, "brain") is Dictionary<string, object> br) r.brain = br;
            return r;
        }

        /// <summary>The backend's create / update body.</summary>
        public Dictionary<string, object> ToApi(bool withPublish)
        {
            var d = new Dictionary<string, object>
            {
                ["name"] = name, ["description"] = description ?? "", ["schema_version"] = schemaVersion,
                ["body"] = body, ["brain"] = brain ?? new Dictionary<string, object>(),
            };
            if (withPublish) d["publish"] = published;
            return d;
        }
    }

    /// <summary>The creature payload (schema_version 1), the game's side of the backend's opaque brain and body:
    ///   body  { kind, seed, genes: { name: value } (every gene by its SimTables name, so a save survives genes added or
    ///           moved), shape: the custom shape (CreatureBlueprint: bends, free roots, spine) or null }
    ///   brain { ni, nh, no, w: [the inherited brain, gbrain: input->hidden rows, then hidden->output] }
    /// seed is the lineage whose taste the form genes were drawn with (CreatureForm.Offset): loading into another lineage
    /// moves them by the difference so the look comes through as saved.</summary>
    public static class CreatureCodec
    {
        public static string KindName(CreatureKind k) => k switch
        {
            CreatureKind.Predator => "predator", CreatureKind.BottomFeeder => "bottom_feeder", CreatureKind.Swimmer => "swimmer", _ => "grazer",
        };
        public static CreatureKind KindFrom(string s) => s switch
        {
            "predator" => CreatureKind.Predator, "bottom_feeder" => CreatureKind.BottomFeeder, "swimmer" => CreatureKind.Swimmer, _ => CreatureKind.Grazer,
        };
        public static string KindLabel(CreatureKind k) => k switch
        {
            CreatureKind.Predator => "Predator", CreatureKind.BottomFeeder => "Bottom feeder", CreatureKind.Swimmer => "Swimmer", _ => "Grazer",
        };

        /// <summary>What a genome lives as (as EvoReplayDirector.PickBody reads it).</summary>
        public static CreatureKind KindOf(IReadOnlyList<double> g, int o = 0)
        {
            if (g[o + SimTables.G["fins"]] >= 0.5 && g[o + SimTables.G["legs"]] < 0.5) return CreatureKind.Swimmer;
            if (g[o + SimTables.G_CARRION] >= 0.5) return CreatureKind.BottomFeeder;
            return g[o + SimTables.G["diet"]] >= 0.5 ? CreatureKind.Predator : CreatureKind.Grazer;
        }

        public static Dictionary<string, object> Body(double[] row, CreatureBlueprint shape, int seed, CreatureKind? kind = null)
        {
            var genes = new Dictionary<string, object>();
            for (int q = 0; q < SimTables.NG; q++) genes[SimTables.GENES[q]] = Math.Round(row[q], 6);
            return new Dictionary<string, object>
            {
                ["kind"] = KindName(kind ?? KindOf(row)), ["seed"] = seed, ["genes"] = genes,
                ["shape"] = shape != null && !shape.Neutral ? ShapeJson(shape) : null,
            };
        }

        public static Dictionary<string, object> Brain(float[] w) => new Dictionary<string, object>
        {
            ["ni"] = SimKernel.NI, ["nh"] = SimKernel.NH, ["no"] = SimKernel.NO, ["w"] = Rounded(w),
        };

        static List<object> Rounded(float[] w)
        {
            var l = new List<object>(w.Length);
            foreach (var v in w) l.Add(Math.Round(v, 5));
            return l;
        }

        /// <summary>The genome, every gene the save doesn't name at its starting value, all within bounds.</summary>
        public static double[] Genes(Dictionary<string, object> body)
        {
            var row = (double[])SimTables.START.Clone();
            if (body == null || !(MiniJson.Get(body, "genes") is Dictionary<string, object> g)) return row;
            foreach (var kv in g)
                if (SimTables.G.TryGetValue(kv.Key, out int q) && q < row.Length)
                    row[q] = Math.Min(SimTables.HI[q], Math.Max(SimTables.LO[q], Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture)));
            return row;
        }

        public static int Seed(Dictionary<string, object> body) => body != null ? MiniJson.I(MiniJson.Get(body, "seed")) : 0;

        /// <summary>The genome as a lineage with seed `toSeed` would have to carry it to look as saved (form genes moved by
        /// the difference of the two lineages' tastes).</summary>
        public static double[] GenesFor(Dictionary<string, object> body, int toSeed)
        {
            var row = Genes(body);
            int from = Seed(body);
            if (from == toSeed) return row;
            for (int q = SimTables.FORM_BASE; q < SimTables.FORM_END; q++)
            {
                string n = SimTables.GENES[q];
                row[q] = Math.Min(1.0, Math.Max(-1.0, row[q] + CreatureForm.Offset(n, from) - CreatureForm.Offset(n, toSeed)));
            }
            return row;
        }

        /// <summary>The inherited brain in this build's layout, or null if the save's can't be used (a different number of
        /// hidden units or outputs). Inputs added since it was saved come in unwired; inputs since dropped are left out.</summary>
        public static float[] BrainWeights(Dictionary<string, object> brain)
        {
            if (brain == null) return null;
            int ni = MiniJson.I(MiniJson.Get(brain, "ni")), nh = MiniJson.I(MiniJson.Get(brain, "nh")), no = MiniJson.I(MiniJson.Get(brain, "no"));
            if (nh != SimKernel.NH || no != SimKernel.NO || ni <= 0 || !(MiniJson.Get(brain, "w") is List<object> w) || w.Count != ni * nh + nh * no) return null;
            int NI = SimKernel.NI, NH = SimKernel.NH, NO = SimKernel.NO;
            var o = new float[SimKernel.NW];
            for (int q = 0; q < Math.Min(ni, NI); q++)
                for (int h = 0; h < NH; h++) o[q * NH + h] = MiniJson.F(w[q * nh + h]);
            for (int q = 0; q < NH * NO; q++) o[NI * NH + q] = MiniJson.F(w[ni * nh + q]);
            return o;
        }

        // ---- the custom shape
        static Dictionary<string, object> ShapeJson(CreatureBlueprint s)
        {
            var bend = new List<object>(s.bend.Length * 4);
            foreach (var q in s.bend) { bend.Add(Math.Round(q.x, 5)); bend.Add(Math.Round(q.y, 5)); bend.Add(Math.Round(q.z, 5)); bend.Add(Math.Round(q.w, 5)); }
            var spine = new List<object>(s.spine.Length * 3);
            foreach (var p in s.spine) { spine.Add(Math.Round(p.x, 5)); spine.Add(Math.Round(p.y, 5)); spine.Add(Math.Round(p.z, 5)); }
            var free = new List<object>(); foreach (var f in s.rootFree) free.Add(Math.Round(f, 3));
            var side = new List<object>(); foreach (var f in s.rootSide) side.Add(Math.Round(f, 3));
            return new Dictionary<string, object> { ["bend"] = bend, ["root_free"] = free, ["root_side"] = side, ["spine"] = spine };
        }

        /// <summary>The custom shape in a body, or null (none, or saved for a different limb layout).</summary>
        public static CreatureBlueprint Shape(Dictionary<string, object> body)
        {
            if (body == null || !(MiniJson.Get(body, "shape") is Dictionary<string, object> o)) return null;
            var s = new CreatureBlueprint();
            if (MiniJson.Get(o, "bend") is List<object> b && b.Count == s.bend.Length * 4)
                for (int i = 0; i < s.bend.Length; i++)
                {
                    var q = new Quaternion(MiniJson.F(b[i * 4]), MiniJson.F(b[i * 4 + 1]), MiniJson.F(b[i * 4 + 2]), MiniJson.F(b[i * 4 + 3]));
                    float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                    s.bend[i] = m > 1e-4f ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
                }
            if (MiniJson.Get(o, "root_free") is List<object> f && f.Count == s.rootFree.Length) for (int i = 0; i < f.Count; i++) s.rootFree[i] = MiniJson.F(f[i]);
            if (MiniJson.Get(o, "root_side") is List<object> sd && sd.Count == s.rootSide.Length) for (int i = 0; i < sd.Count; i++) s.rootSide[i] = MiniJson.F(sd[i]) < 0 ? -1f : 1f;
            if (MiniJson.Get(o, "spine") is List<object> sp && sp.Count == s.spine.Length * 3)
                for (int i = 0; i < s.spine.Length; i++) s.spine[i] = new Vector3(MiniJson.F(sp[i * 3]), MiniJson.F(sp[i * 3 + 1]), MiniJson.F(sp[i * 3 + 2]));
            s.Touch();
            return s.Neutral ? null : s;
        }

        /// <summary>A record's founding package for the sim (its genome as saved, its brain if usable, what it lives as).</summary>
        public static CustomFounder Founder(CreatureRecord r)
        {
            if (r == null || r.anyOfKind.HasValue) return null;
            if (r.founder >= 0) return FounderFor(r.founder);
            if (r.body == null) return null;
            return new CustomFounder { genes = Genes(r.body), brain = BrainWeights(r.brain), kind = (int)r.Kind };
        }

        /// <summary>A built-in founding species as a saveable package: its baked genome and the evolved brain it was baked on.</summary>
        public static CustomFounder FounderFor(int s)
        {
            var g = new double[SimTables.NG];
            var gs = FounderSpecies.Genes[s];
            for (int q = 0; q < g.Length; q++) g[q] = q < gs.Length ? gs[q] : SimTables.START[q];
            float[] brain = null;
            var bs = FounderSpecies.Kind[s] == 1 ? FounderBase.HuntersBrains : FounderBase.GrazersBrains;
            if (bs.Length > 0 && FounderBase.NH == SimKernel.NH && FounderBase.NO == SimKernel.NO)
            {
                var br = bs[Math.Min(bs.Length - 1, FounderSpecies.Brain[s])];
                brain = new float[SimKernel.NW];
                int fin = FounderBase.NI * SimKernel.NH;
                for (int q = 0; q < SimKernel.NI * SimKernel.NH; q++) brain[q] = q < fin ? br[q] : 0f;
                for (int q = 0; q < SimKernel.NH * SimKernel.NO; q++) brain[SimKernel.NI * SimKernel.NH + q] = br[fin + q];
            }
            // founded as what it was baked as (a founding hunter may carry a carrion gut and still hunt)
            return new CustomFounder { genes = g, brain = brain, kind = FounderSpecies.Kind[s] == 1 ? 1 : 0, wireFire = true };   // (evolved before fire)
        }

        /// <summary>The built-in starts, for the library's first tab: the three classic kinds, then the founding species.</summary>
        public static List<CreatureRecord> BuiltIns()
        {
            var l = new List<CreatureRecord>
            {
                new CreatureRecord { anyOfKind = PlayerKind.Grazer, name = "Any grazer", description = "Eats plants. Safe in the herd, hunted at its edges." },
                new CreatureRecord { anyOfKind = PlayerKind.Predator, name = "Any predator", description = "Hunts the plant eaters. Feast, then fast." },
                new CreatureRecord { anyOfKind = PlayerKind.BottomFeeder, name = "Any bottom feeder", description = "Eats the dead. Follows the hunters, and the smell." },
            };
            if (FounderSpecies.NG != SimTables.NG) return l;
            for (int s = 0; s < FounderSpecies.Names.Length; s++)
            {
                var f = FounderFor(s);
                string n = FounderSpecies.Names[s];
                l.Add(new CreatureRecord
                {
                    founder = s, name = char.ToUpperInvariant(n[0]) + n.Substring(1),
                    description = FounderSpecies.Kind[s] == 1 ? "One of the founding hunters." : "One of the founding plant eaters.",
                    body = Body(f.genes, null, 0, (CreatureKind)f.kind), brain = f.brain != null ? Brain(f.brain) : null,
                });
            }
            return l;
        }
    }

    /// <summary>The player's saves on this machine: one JSON file per animal under persistentDataPath/Galapagos/Creatures
    /// (survives runs, editor and builds alike). Each remembers its backend id once uploaded.</summary>
    public static class LocalCreatureStore
    {
        static string Dir => Path.Combine(Application.persistentDataPath, "Galapagos", "Creatures");

        public static List<CreatureRecord> LoadAll()
        {
            var l = new List<CreatureRecord>();
            try
            {
                if (!Directory.Exists(Dir)) return l;
                foreach (var f in Directory.GetFiles(Dir, "*.json"))
                {
                    try
                    {
                        var o = MiniJson.O(MiniJson.Parse(File.ReadAllText(f)));
                        var r = new CreatureRecord
                        {
                            localId = Path.GetFileNameWithoutExtension(f),
                            cloudId = MiniJson.Get(o, "cloud_id") as string,
                            ownerId = MiniJson.Get(o, "owner_id") as string,
                            name = MiniJson.S(MiniJson.Get(o, "name")), description = MiniJson.S(MiniJson.Get(o, "description")),
                            published = MiniJson.Get(o, "is_published") is bool b && b,
                            updatedAt = MiniJson.S(MiniJson.Get(o, "updated_at")),
                            schemaVersion = Math.Max(1, MiniJson.I(MiniJson.Get(o, "schema_version"))),
                            body = MiniJson.Get(o, "body") as Dictionary<string, object>,
                            brain = MiniJson.Get(o, "brain") as Dictionary<string, object>,
                        };
                        if (r.body != null) l.Add(r);
                    }
                    catch (Exception e) { Debug.LogWarning($"[Galapagos] skipped a damaged save {Path.GetFileName(f)}: {e.Message}"); }
                }
            }
            catch (Exception e) { Debug.LogWarning($"[Galapagos] couldn't list local saves: {e.Message}"); }
            l.Sort((a, b) => string.CompareOrdinal(b.updatedAt ?? "", a.updatedAt ?? ""));
            return l;
        }

        /// <summary>Write (or rewrite) a save; gives it a local id if it has none. False if the disk refused.</summary>
        public static bool Save(CreatureRecord r)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                r.localId ??= Guid.NewGuid().ToString("N");
                if (string.IsNullOrEmpty(r.updatedAt)) r.updatedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(Dir, r.localId + ".json"), MiniJson.Write(new Dictionary<string, object>
                {
                    ["name"] = r.name, ["description"] = r.description ?? "", ["cloud_id"] = r.cloudId, ["owner_id"] = r.ownerId,
                    ["is_published"] = r.published, ["updated_at"] = r.updatedAt, ["schema_version"] = r.schemaVersion,
                    ["body"] = r.body, ["brain"] = r.brain,
                }));
                return true;
            }
            catch (Exception e) { Debug.LogWarning($"[Galapagos] couldn't save '{r.name}': {e.Message}"); return false; }
        }

        public static void Delete(CreatureRecord r)
        {
            if (r.localId == null) return;
            try { var p = Path.Combine(Dir, r.localId + ".json"); if (File.Exists(p)) File.Delete(p); }
            catch (Exception e) { Debug.LogWarning($"[Galapagos] couldn't delete '{r.name}': {e.Message}"); }
            r.localId = null;
        }
    }
}
