// Prepares a sim run for the replay: finds and names the species, works out each species' genome over time and every
// animal's birth and death, and writes replay/meta.json & co (port of replay.py --prepare-only and the species
// analysis in render.py). Analyse() does the work in memory (thread-safe: no Unity calls), so live play can refresh
// the species on a worker thread while the sim runs.
//
// How species are found: every animal belongs to its parent's species until it differs from that species' founder by
// a clear step (gains or loses a part, changes leg or eye count, switches diet, changes size class). Then it founds a
// new species. Small species that never caught on are folded back into their parent, so only the developments that
// mattered are shown.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using static EvolutionReplay.MiniJson;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public static partial class RunPrepare
    {
        public const int GenomeEvery = 1000;
        public const int LineageRecord = 4 * 4 + 1 + 4 + 4 * NG;    // int32 id, parent, born, died (-1 alive); uint8 cause; int32 kills; float32 genes[NG]
        /// <summary>How many genes a run's lineage records hold: lineage_genes.txt (written since the limb chains), else the
        /// 52 of the runs before.</summary>
        public static int RecordGenes(string run)
        {
            string f = Path.Combine(run, "lineage_genes.txt");
            return File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out int n) ? n : 52;
        }
        static int RecordSize(int ng) => 4 * 4 + 1 + 4 + 4 * ng;

        /// <summary>Live play: species keep the slot they were first shown in (the renderer caches bodies per slot).</summary>
        public sealed class LiveSlots
        {
            public readonly Dictionary<int, int> slotOfFounder = new Dictionary<int, int>();   // founder animal id -> slot (0 = the ancestor)
            public int capacity = 25;
            public int next = 1;
        }

        public sealed class Result
        {
            public List<SpeciesInfo> species; public byte[] speciesOf; public float[] genomes; public int genomeSamples, genomeEvery = GenomeEvery, end;
            public int[] born, died; public byte[] cause; public int animals;
        }

        static readonly string[] PART_GENES = { "leaf", "wings", "horns", "shell", "spikes", "fins", "antennae", "trunk", "claws", "glow", "camo",
            "tail", "gas_sac", "dig_claws", "venom", "tentacles", "fat",
            "eye_stalks", "heat_pits", "ears", "jump_legs", "filter", "poison_skin", "ink", "frill", "brood", "roots" };
        static readonly List<string> CHECK = BuildCheck();
        static List<string> BuildCheck() { var l = new List<string> { "legs", "eyes", "diet", "size" }; l.AddRange(PART_GENES); return l; }
        // A part counts once it is clearly there (0.3; it sprouts at about 0.15 and is lost below 0.08), so new species
        // show as soon as a part takes hold, instead of waiting for it to grow past 0.5.
        const double PartOn = 0.3, PartBig = 1.2;
        static bool IsPartGene(string n) => n != "fat" && IS_PART[G[n]] == 1;
        static double Margin(string n) => n == "legs" ? 1.6 : n == "eyes" ? 0.8 : n == "diet" ? 0.35 : n == "size" ? 0.35 : IsPartGene(n) ? 0.22 : 0.5;

        static int TraitClass(string name, double v)
        {
            if (name == "legs" || name == "eyes") return (int)Math.Floor(v + 0.5);
            if (name == "diet") return v < 0.35 ? 0 : (v > 0.65 ? 2 : 1);
            if (name == "size") return v < 0.8 ? 0 : (v > 1.6 ? 2 : 1);
            if (IsPartGene(name)) return v < PartOn ? 0 : (v < PartBig ? 1 : 2);
            return v < 0.5 ? 0 : (v < 1.5 ? 1 : 2);
        }

        static bool Differs(Lineage L, int ra, int rb, int[] cidx, double[] cm)
        {
            for (int q = 0; q < cidx.Length; q++)
            {
                double a = L.genes[ra * NG + cidx[q]], b = L.genes[rb * NG + cidx[q]];
                if (Math.Abs(a - b) > cm[q] && TraitClass(CHECK[q], a) != TraitClass(CHECK[q], b)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- lineage
        sealed class Lineage { public int n; public int[] ids, prow, born, died; public byte[] cause; public bool[] alive; public float[] genes; public int end; }

        static byte[] ReadShared(string path, long limit, int rec)
        {
            if (!File.Exists(path)) return new byte[0];
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long n = limit >= 0 ? Math.Min(limit, fs.Length) : fs.Length;
            n -= n % rec;
            var b = new byte[n]; int o = 0;
            while (o < n) { int r = fs.Read(b, o, (int)(n - o)); if (r <= 0) break; o += r; }
            return b;
        }

        static Lineage Load(byte[] dead, byte[] alive, int ng)
        {
            int rec = RecordSize(ng);
            int nd = dead.Length / rec, na = alive.Length / rec, n = nd + na;
            var old = ng != NG ? new float[ng] : null;
            var ids = new int[n]; var par = new int[n]; var born = new int[n]; var died = new int[n]; var cause = new byte[n]; var genes = new float[n * NG];
            for (int r = 0; r < n; r++)
            {
                var b = r < nd ? dead : alive; int o = (r < nd ? r : r - nd) * rec;
                ids[r] = BitConverter.ToInt32(b, o); par[r] = BitConverter.ToInt32(b, o + 4); born[r] = BitConverter.ToInt32(b, o + 8); died[r] = BitConverter.ToInt32(b, o + 12);
                cause[r] = b[o + 16];
                if (old == null) Buffer.BlockCopy(b, o + 21, genes, r * NG * 4, NG * 4);
                else
                {   // a run from before the limb chains: widened, chains built from its old limb genes
                    Buffer.BlockCopy(b, o + 21, old, 0, ng * 4);
                    Array.Copy(LimbChains.Widen(old), 0, genes, r * NG, NG);
                }
            }
            var order = new int[n]; for (int i = 0; i < n; i++) order[i] = i;
            var keys = (int[])ids.Clone(); Array.Sort(keys, order);                       // rows in id (= birth) order
            var L = new Lineage { n = n, ids = new int[n], prow = new int[n], born = new int[n], died = new int[n], cause = new byte[n], alive = new bool[n], genes = new float[n * NG] };
            int end = 0;
            for (int r = 0; r < n; r++)
            {
                int s = order[r];
                L.ids[r] = ids[s]; L.born[r] = born[s]; L.died[r] = died[s]; L.cause[r] = cause[s];
                Buffer.BlockCopy(genes, s * NG * 4, L.genes, r * NG * 4, NG * 4);
                end = Math.Max(end, Math.Max(died[s], born[s]));
            }
            int maxId = n > 0 ? L.ids[n - 1] : 0;
            var rowOf = new int[maxId + 1]; for (int i = 0; i <= maxId; i++) rowOf[i] = -1;
            for (int r = 0; r < n; r++) rowOf[L.ids[r]] = r;
            for (int r = 0; r < n; r++)
            {
                int p = par[order[r]];
                L.prow[r] = p >= 0 && p <= maxId ? rowOf[p] : -1;
                L.alive[r] = L.died[r] < 0;
                if (L.alive[r]) L.died[r] = end;
            }
            L.end = end;
            return L;
        }

        // ---------------------------------------------------------------- species
        sealed class Sp
        {
            public int node; public int? parentNode; public int founderId, founded, peak; public bool placeholder;
            public float[] pop; public double[] genes, founderGenes; public List<string> change; public string alien, common;
        }

        static void Speciate(Lineage L, out int[] species, out List<int> founder, out List<int> spParent)
        {
            int n = L.n;
            species = new int[n]; for (int r = 0; r < n; r++) species[r] = -1;
            founder = new List<int>(); spParent = new List<int>();
            var cidx = new int[CHECK.Count]; var cm = new double[CHECK.Count];
            for (int q = 0; q < CHECK.Count; q++) { cidx[q] = G[CHECK[q]]; cm[q] = Margin(CHECK[q]); }
            var roots = new List<int>();          // root species: the starting animals, one per kind (grazers, hunters)
            for (int r = 0; r < n; r++)
            {
                int p = L.prow[r];
                if (p < 0 || species[p] < 0)
                {
                    // a starting animal (or one whose parent is unknown): it joins the root species of its kind, so the
                    // founding hunters are their own species instead of disappearing into the grazers
                    int join = -1;
                    foreach (int rs in roots) if (!Differs(L, founder[rs], r, cidx, cm)) { join = rs; break; }
                    if (join < 0) { join = founder.Count; founder.Add(r); spParent.Add(-1); roots.Add(join); }
                    species[r] = join;
                    continue;
                }
                int s = species[p], f = founder[s];
                if (Differs(L, f, r, cidx, cm)) { species[r] = founder.Count; founder.Add(r); spParent.Add(s); }
                else species[r] = s;
            }
        }

        static List<Sp> FindSpecies(Lineage L, int minMembers, int maxSpecies, LiveSlots slots, out int[] nodeOfRow, string run = null, int ngr = 52)
        {
            int[] species; List<int> founder, spParent;
            if (UseGmm(run, ngr)) SpeciateGmm(L, run, out species, out founder, out spParent);   // genome clusters (RunPrepare.Gmm)
            else Speciate(L, out species, out founder, out spParent);
            int ns = founder.Count, n = L.n;
            var count = new int[ns]; var aliveCount = new int[ns];
            for (int r = 0; r < n; r++) { count[species[r]]++; if (L.alive[r]) aliveCount[species[r]]++; }
            var keep = new bool[ns];
            for (int s = 0; s < ns; s++) keep[s] = count[s] >= minMembers || aliveCount[s] >= Math.Max(8, minMembers / 6);
            // the biggest root species is "the starting animal"; any other kind of starting animal (the founding hunters)
            // is a species of its own when it caught on
            int mainRoot = -1;
            for (int s = 0; s < ns; s++) if (spParent[s] < 0 && (mainRoot < 0 || count[s] > count[mainRoot])) mainRoot = s;
            // fold species that never caught on into their parent; every root (a starting animal) is the shared ancestor
            var target = new int[ns];
            for (int s = 0; s < ns; s++)
            {
                int t = s;
                while (t >= 0 && !keep[t] && spParent[t] >= 0) t = spParent[t];
                if (spParent[t] < 0 && (t == mainRoot || !keep[t])) t = -1;
                target[s] = t;
            }
            var cand = new List<int>(); for (int s = 0; s < ns; s++) if (target[s] == s) cand.Add(s);
            cand.Sort((a, b) => count[b].CompareTo(count[a]));
            var idx = new Dictionary<int, int> { { -1, 0 } };     // raw species -> node (slot); -1 = the ancestor
            int nodeCount;
            if (slots == null)
            {
                var kept = cand.GetRange(0, Math.Min(maxSpecies, cand.Count));
                kept.Sort((a, b) => founder[a].CompareTo(founder[b]));
                for (int q = 0; q < kept.Count; q++) idx[kept[q]] = q + 1;
                nodeCount = kept.Count + 1;
            }
            else
            {
                // live: whoever was shown keeps its slot; newcomers take free slots, biggest first
                for (int s = 0; s < ns; s++)
                    if (slots.slotOfFounder.TryGetValue(L.ids[founder[s]], out int sl)) idx[s] = sl;
                // a slot whose species has died out entirely can go to a newcomer (its history folds into its parent)
                var slotAlive = new int[slots.capacity];
                foreach (var kv in idx) if (kv.Key >= 0 && kv.Value < slotAlive.Length) slotAlive[kv.Value] += aliveCount[kv.Key];
                var taken = new bool[slots.capacity];
                foreach (int s in cand)
                {
                    if (idx.ContainsKey(s) || aliveCount[s] == 0) continue;
                    int slot = -1;
                    if (slots.next < slots.capacity) slot = slots.next++;
                    else
                        for (int q = 1; q < slots.capacity; q++)
                            if (slotAlive[q] == 0 && !taken[q]) { slot = q; break; }
                    if (slot < 0) break;
                    var gone = new List<int>(); foreach (var kv in idx) if (kv.Value == slot && kv.Key >= 0) gone.Add(kv.Key);
                    foreach (int g in gone) { idx.Remove(g); slots.slotOfFounder.Remove(L.ids[founder[g]]); }
                    idx[s] = slot; slots.slotOfFounder[L.ids[founder[s]]] = slot; taken[slot] = true; slotAlive[slot] = aliveCount[s];
                }
                nodeCount = slots.capacity;
            }
            // re-point everything to the nearest shown species up its family line
            var final = new int[ns];
            for (int s = 0; s < ns; s++)
            {
                int t = slots == null ? target[s] : s;
                while (t >= 0 && !idx.ContainsKey(t)) t = slots == null ? (spParent[t] >= 0 ? target[spParent[t]] : -1) : spParent[t];
                final[s] = t;
            }
            nodeOfRow = new int[n];
            var rowsOf = new List<int>[nodeCount]; for (int q = 0; q < nodeCount; q++) rowsOf[q] = new List<int>();
            for (int r = 0; r < n; r++) { int nd = idx[final[species[r]]]; nodeOfRow[r] = nd; rowsOf[nd].Add(r); }
            var rawOfNode = new int[nodeCount]; for (int q = 0; q < nodeCount; q++) rawOfNode[q] = int.MinValue;
            foreach (var kv in idx) rawOfNode[kv.Value] = kv.Key;
            const int bins = 100;
            double endE = Math.Max(1, L.end);
            int Bin(int t) => t >= endE ? bins : Math.Min(bins, Math.Max(0, (int)Math.Floor(t / endE * bins)));
            var outL = new List<Sp>();
            double[] ancestorGenes = null;
            for (int q = 0; q < nodeCount; q++)
            {
                int s = rawOfNode[q]; var rows = rowsOf[q];
                if (rows.Count == 0)
                {
                    if (slots != null) outL.Add(new Sp { node = q, placeholder = true, pop = new float[bins + 1] });
                    continue;
                }
                int frow; int? par;
                if (s < 0) { frow = 0; par = null; }
                else
                {
                    frow = founder[s];
                    int p = spParent[s];
                    int fp = p >= 0 ? final[p] : -1;                 // the nearest shown species up the family line
                    par = idx.TryGetValue(fp, out int pv) ? pv : 0;
                }
                var med = new double[NG]; var col = new float[rows.Count];
                for (int g = 0; g < NG; g++)
                {
                    for (int i = 0; i < rows.Count; i++) col[i] = L.genes[rows[i] * NG + g];
                    Array.Sort(col);
                    int m = col.Length;
                    med[g] = m % 2 == 1 ? col[m / 2] : 0.5 * (col[m / 2 - 1] + (double)col[m / 2]);
                }
                var diff = new double[bins + 2];
                foreach (int r in rows) { diff[Bin(L.born[r])] += 1; diff[Bin(L.died[r]) + 1] -= 1; }
                var pop = new float[bins + 1]; double runSum = 0; int peak = 0;
                for (int b = 0; b <= bins; b++) { runSum += diff[b]; pop[b] = (float)runSum; peak = Math.Max(peak, (int)runSum); }
                var fg = new double[NG]; for (int g = 0; g < NG; g++) fg[g] = L.genes[frow * NG + g];
                if (s < 0) ancestorGenes = med;
                outL.Add(new Sp { node = q, parentNode = par, founderId = L.ids[frow], founded = s >= 0 ? L.born[frow] : 0, peak = peak, pop = pop, genes = med, founderGenes = fg });
            }
            var byNode = new Dictionary<int, Sp>(); foreach (var o in outL) if (!o.placeholder) byNode[o.node] = o;
            foreach (var o in outL)
            {
                if (o.placeholder) { o.genes = ancestorGenes ?? (double[])START.Clone(); o.founderGenes = o.genes; o.change = new List<string>(); continue; }
                if (o.parentNode == null) { o.change = new List<string> { "the starting animal" }; continue; }
                byNode.TryGetValue(o.parentNode.Value, out var par);
                var ch = par != null ? DescribeChange(par.genes, o.genes) : new List<string>();
                if (ch.Count == 0 && par != null) ch = DescribeChange(par.founderGenes, o.founderGenes);
                o.change = ch.Count > 0 ? ch : new List<string> { "drifted apart" };
            }
            return outL;
        }

        static readonly Dictionary<string, string> Nice = new Dictionary<string, string> {
            { "leaf", "leaves" }, { "wings", "wings" }, { "horns", "horns" }, { "shell", "a shell" }, { "spikes", "spikes" }, { "fins", "fins" },
            { "antennae", "antennae" }, { "fat", "fat reserves" }, { "trunk", "a trunk" }, { "claws", "claws" }, { "glow", "glowing spots" },
            { "camo", "camouflage" }, { "tail", "a long tail" }, { "gas_sac", "a gas sac" }, { "dig_claws", "digging claws" }, { "venom", "venom" },
            { "tentacles", "tentacles" }, { "eye_stalks", "eye stalks" }, { "heat_pits", "heat pits" }, { "ears", "ear fans" },
            { "jump_legs", "jumping legs" }, { "filter", "a filter mouth" }, { "poison_skin", "poison skin" }, { "ink", "an ink sac" },
            { "frill", "a frill" }, { "brood", "a brood pouch" }, { "roots", "root tendrils" } };

        /// <summary>Human description of what changed from genome a (ancestor) to b.</summary>
        static List<string> DescribeChange(double[] a, double[] b)
        {
            var o = new List<string>();
            foreach (var name in CHECK)
            {
                double va = a[G[name]], vb = b[G[name]];
                int ca = TraitClass(name, va), cb = TraitClass(name, vb);
                if (ca == cb || Math.Abs(va - vb) <= Margin(name) * 0.8) continue;
                if (name == "legs" || name == "eyes")
                    o.Add(cb == 0 ? (name == "legs" ? "lost its legs" : "went blind") : $"{name} {ca}->{cb}");
                else if (name == "diet") o.Add(new[] { "became a plant-eater", "became an omnivore", "became a meat-eater" }[cb]);
                else if (name == "size") o.Add(cb > ca ? "grew larger" : "shrank");
                else
                {
                    string nice = Nice[name];
                    if (cb > ca) o.Add(ca == 0 ? "grew " + nice : "bigger " + nice.Replace("a ", ""));
                    else o.Add(cb == 0 ? "lost " + nice : "smaller " + nice.Replace("a ", ""));
                }
            }
            return o;
        }

        // ---------------------------------------------------------------- names
        static readonly string[] SYL_A = { "kor", "vel", "zin", "thra", "mol", "ix", "quo", "rha", "sel", "dra", "vor", "nyx", "ul", "fen", "gor",
            "xa", "pel", "tor", "yss", "kae", "mir", "zo", "bru", "lix" };
        static readonly string[] SYL_B = { "ath", "ix", "on", "ura", "eel", "ax", "ith", "ol", "ara", "um", "esh", "ok", "yn", "ae", "orr", "ia" };

        static string Roman(int n) => n switch { 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", _ => n.ToString() };

        public static string AlienName(int seed)
        {
            var r = new SimRng(seed + 7);
            int n = r.Integers(1, 3);
            var s = new StringBuilder();
            for (int i = 0; i < n; i++) s.Append(SYL_A[r.Integers(SYL_A.Length)]);
            s.Append(SYL_B[r.Integers(SYL_B.Length)]);
            return char.ToUpperInvariant(s[0]) + s.ToString(1, s.Length - 1);
        }

        public static string CommonName(double[] g)
        {
            double Gx(string n) => g[G[n]];
            int legs = (int)Math.Floor(Gx("legs") + 0.5), eyes = (int)Math.Floor(Gx("eyes") + 0.5);
            var adj = new List<string>();
            if (Gx("size") > 1.6) adj.Add("Giant"); else if (Gx("size") < 0.7) adj.Add("Tiny");
            foreach (var (gene, word) in new[] { ("spikes", "Spined"), ("shell", "Armoured"), ("horns", "Horned"), ("claws", "Pincered"), ("trunk", "Long-nosed"),
                ("glow", "Glowing"), ("camo", "Hidden"), ("venom", "Venomous"), ("tail", "Long-tailed"), ("poison_skin", "Poison"), ("frill", "Frilled"),
                ("eye_stalks", "Stalk-eyed"), ("ears", "Big-eared"), ("ink", "Inky"), ("heat_pits", "Pit-nosed"), ("brood", "Brooding") })
                if (Gx(gene) > 0.7) adj.Add(word);
            if (eyes == 0) adj.Add("Blind");
            else if (eyes >= 3) adj.Add(new[] { "", "", "", "Three", "Four" }[Math.Min(eyes, 4)] + "-eyed");
            if (Gx("antennae") > 0.7 && eyes == 0) { if (adj.Count > 0) adj.RemoveAt(adj.Count - 1); adj.Add("Feeler"); }
            double diet = Gx("diet"); string noun;
            if (Gx("wings") > 0.7) noun = "Glider";
            else if (Gx("gas_sac") > 0.7) noun = "Floater";
            else if (Gx("tentacles") > 0.7) noun = legs == 0 ? "Squirm" : "Grappler";
            else if (Gx("dig_claws") > 0.7) noun = "Burrower";
            else if (Gx("jump_legs") > 0.7) noun = "Hopper";
            else if (Gx("filter") > 0.7) noun = "Strainer";
            else if (Gx("roots") > 0.7) noun = "Rootwalker";
            else if (Gx("fins") > 0.7) noun = legs == 0 ? "Eel" : "Paddler";
            else if (Gx("leaf") > 1.2 && legs <= 2) noun = legs > 0 ? "Walking Shrub" : "Moss Mound";
            else if (diet > 0.65) noun = "Stalker";
            else if (legs == 0) noun = "Slug";
            else if (legs >= 6) noun = "Crawler";
            else if (legs <= 2) noun = "Strider";
            else if (Gx("leaf") > 0.7) noun = "Frondback";
            else noun = "Grazer";
            if (diet > 0.65 && noun != "Stalker") adj.Add("Hunting");
            var parts = adj.GetRange(0, Math.Min(2, adj.Count)); parts.Add(noun);
            return string.Join(" ", parts);
        }

        // ---------------------------------------------------------------- the analysis
        /// <summary>Species, genome curves and life records for a run. lineageBytes / aliveRecords: a consistent cut of a
        /// run still in progress (from SimRun.Flush); by default the files on disk are read whole.</summary>
        public static Result Analyse(string run, int maxSpecies = 24, LiveSlots slots = null, long lineageBytes = -1, byte[] aliveRecords = null, Action<string> log = null)
        {
            int ngr = RecordGenes(run), rec = RecordSize(ngr);
            var L = Load(ReadShared(Path.Combine(run, "lineage.bin"), lineageBytes, rec),
                         aliveRecords ?? ReadShared(Path.Combine(run, "lineage_alive.bin"), -1, rec), ngr);
            // a fixed bar (it used to grow with the run: 0.3% of every animal ever, ~1,500 by half a million animals)
            int minMembers = 50;
            if (slots != null) slots.capacity = Math.Max(slots.capacity, maxSpecies + 1);
            var sp = FindSpecies(L, minMembers, maxSpecies, slots, out var nodeOfRow, run, ngr);
            log?.Invoke($"{L.n:N0} animals -> {sp.FindAll(o => !o.placeholder).Count} species shown (min {minMembers} members each)");
            var used = new HashSet<string>();
            var res = new Result { species = new List<SpeciesInfo>(), end = L.end, animals = L.n };
            foreach (var o in sp)
            {
                // species go by what they look like (CommonName); only the player names a species (their own: EvoPossession)
                o.common = o.placeholder ? "" : CommonName(o.genes);
                string nm = o.common, bare = nm;
                for (int q = 2; nm.Length > 0 && used.Contains(nm); q++) nm = bare + " " + Roman(q);
                used.Add(nm); o.alien = nm;
                byte C(int gi) => (byte)(255 * Math.Min(1, Math.Max(0, o.genes[gi])));
                var info = new SpeciesInfo { index = o.node, name = o.alien, common = o.common, peak = o.peak, founded = o.founded, pop = o.pop,
                                             seed = o.placeholder ? o.node * 977 : o.founderId, parent = o.placeholder ? -1 : o.parentNode ?? -1,
                                             colour = o.placeholder ? new Color(0.5f, 0.5f, 0.5f) : (Color)new Color32(C(12), C(13), C(14), 255),
                                             founderGenes = Array.ConvertAll(o.genes, v => (float)Math.Round(v, 4)) };
                info.change.AddRange(o.change);
                res.species.Add(info);
            }
            // species of every animal, by id (255 = unknown)
            int maxId = L.n > 0 ? L.ids[L.n - 1] : 0;
            res.speciesOf = new byte[maxId + 1]; for (int i = 0; i < res.speciesOf.Length; i++) res.speciesOf[i] = 255;
            for (int r = 0; r < L.n; r++) res.speciesOf[L.ids[r]] = (byte)Math.Min(nodeOfRow[r], 254);
            // each species' average genome over time (from the animals born in each window), smoothed over neighbours
            int nb = L.end / GenomeEvery + 1, nsp = res.species.Count;
            res.genomeSamples = nb;
            var gout = res.genomes = new float[nsp * nb * NG];
            var sums = new double[nsp * nb * NG]; var cnt = new double[nsp * nb]; var first = new int[nsp];
            for (int s = 0; s < nsp; s++) first[s] = -1;
            for (int r = 0; r < L.n; r++)
            {
                int s = nodeOfRow[r], b = Math.Min(L.born[r] / GenomeEvery, nb - 1);
                for (int g = 0; g < NG; g++) sums[(s * nb + b) * NG + g] += L.genes[r * NG + g];
                cnt[s * nb + b]++;
                if (first[s] < 0 || L.born[r] < L.born[first[s]]) first[s] = r;
            }
            for (int s = 0; s < nsp; s++)
            {
                var last = new double[NG];
                if (first[s] < 0) { for (int g = 0; g < NG; g++) last[g] = res.species[s].founderGenes[g]; }
                else for (int g = 0; g < NG; g++) last[g] = L.genes[first[s] * NG + g];
                int bFirst = first[s] < 0 ? 0 : Math.Min(L.born[first[s]] / GenomeEvery, nb - 1);
                var ss = new double[NG];
                for (int t = 0; t < nb; t++)
                {
                    double cc = 0; Array.Clear(ss, 0, NG);
                    for (int d = -3; d <= 3; d++)
                    {
                        int u = t + d; if (u < 0 || u >= nb) continue;
                        cc += cnt[s * nb + u]; for (int g = 0; g < NG; g++) ss[g] += sums[(s * nb + u) * NG + g];
                    }
                    if (cc > 0) for (int g = 0; g < NG; g++) last[g] = ss[g] / cc;
                    for (int g = 0; g < NG; g++) gout[(s * nb + t) * NG + g] = t < bFirst && first[s] >= 0 ? L.genes[first[s] * NG + g] : (float)last[g];
                }
            }
            // life: when every animal was born and died, and how (0 alive, 1 starved, 2 old age, 3 killed)
            int nl = maxId + 1;
            res.born = new int[nl]; res.died = new int[nl]; res.cause = new byte[nl];
            for (int i = 0; i < nl; i++) { res.born[i] = -1; res.died[i] = -1; }
            for (int r = 0; r < L.n; r++) { int id = L.ids[r]; res.born[id] = L.born[r]; res.died[id] = L.alive[r] ? -1 : L.died[r]; res.cause[id] = L.cause[r]; }
            return res;
        }

        /// <summary>Write replay/meta.json, species_of.bin, genomes.bin and life.bin for a run folder written by SimRun.</summary>
        public static Result Prepare(string run, int maxSpecies = 24, Action<string> log = null, LiveSlots slots = null, long lineageBytes = -1, byte[] aliveRecords = null)
        {
            string rdir = Path.Combine(run, "replay");
            string indexPath = Path.Combine(rdir, "index.json");
            if (!File.Exists(indexPath)) throw new FileNotFoundException("replay/index.json not found: run the sim with replayEvery > 0", indexPath);
            var res = Analyse(run, maxSpecies, slots, lineageBytes, aliveRecords, log);
            File.WriteAllBytes(Path.Combine(rdir, "species_of.bin"), res.speciesOf);
            var gb = new byte[res.genomes.Length * 4]; Buffer.BlockCopy(res.genomes, 0, gb, 0, gb.Length);
            File.WriteAllBytes(Path.Combine(rdir, "genomes.bin"), gb);
            int nl = res.born.Length;
            var lb = new byte[nl * 9];
            Buffer.BlockCopy(res.born, 0, lb, 0, nl * 4); Buffer.BlockCopy(res.died, 0, lb, nl * 4, nl * 4); Buffer.BlockCopy(res.cause, 0, lb, nl * 8, nl);
            File.WriteAllBytes(Path.Combine(rdir, "life.bin"), lb);

            // events, unlocks
            var events = new List<string>();
            string evp = Path.Combine(run, "events.log");
            if (File.Exists(evp))
            {
                string text;
                using (var fs = new FileStream(evp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var sr = new StreamReader(fs)) text = sr.ReadToEnd();
                foreach (var line in text.Split('\n'))
                {
                    var m = Regex.Match(line, @"t=\s*(\d+)\s+(.*)");
                    if (m.Success && !m.Groups[2].Value.Contains("nearly gone")) events.Add($"[{m.Groups[1].Value}, {Json.Str(m.Groups[2].Value.Trim())}]");
                }
            }
            var unl = new List<string>();
            string infoP = Path.Combine(run, "run_info.json");
            if (File.Exists(infoP))
            {
                var u = O(Get(O(Parse(File.ReadAllText(infoP))), "unlocks"));
                var keys = new List<int>(); foreach (var key in u.Keys) keys.Add(int.Parse(key));
                keys.Sort();
                foreach (int t in keys)
                {
                    var names = new List<string>(); foreach (var nm in MiniJson.L(u[t.ToString()])) names.Add(Json.Str(S(nm)));
                    unl.Add($"[{t}, [{string.Join(", ", names)}]]");
                }
            }
            // meta.json
            var j = new StringBuilder();
            j.Append("{\"run\": ").Append(Json.Str(Path.GetFileName(Path.GetFullPath(run).TrimEnd('\\', '/')))).Append(", \"species\": [");
            for (int q = 0; q < res.species.Count; q++)
            {
                var o = res.species[q]; Color32 c = o.colour;
                j.Append(q > 0 ? ", " : "").Append("{\"name\": ").Append(Json.Str(o.name)).Append(", \"common\": ").Append(Json.Str(o.common));
                j.Append(", \"change\": [").Append(string.Join(", ", o.change.ConvertAll(Json.Str))).Append("]");
                j.Append($", \"founded\": {o.founded}, \"peak\": {o.peak}, \"pop\": [");
                for (int b = 0; b < o.pop.Length; b++) j.Append(b > 0 ? ", " : "").Append(o.pop[b].ToString("0.#", CultureInfo.InvariantCulture));
                j.Append($"], \"colour\": \"#{c.r:x2}{c.g:x2}{c.b:x2}\", \"seed\": {o.seed}, \"parent\": {o.parent}, \"genes\": [");
                for (int g = 0; g < NG; g++) j.Append(g > 0 ? ", " : "").Append(o.founderGenes[g].ToString("R", CultureInfo.InvariantCulture));
                j.Append("]}");
            }
            j.Append("], \"events\": [").Append(string.Join(", ", events)).Append("], \"unlocks\": [").Append(string.Join(", ", unl)).Append("], ");
            j.Append("\"world\": ").Append(File.ReadAllText(Path.Combine(run, "bushes.json"))).Append($", \"end\": {res.end}, ");
            j.Append($"\"genome\": {{\"file\": \"genomes.bin\", \"every\": {GenomeEvery}, \"samples\": {res.genomeSamples}, \"genes\": [{string.Join(", ", Array.ConvertAll(GENES, Json.Str))}]}}, ");
            j.Append($"\"life\": {{\"file\": \"life.bin\", \"count\": {nl}}}, \"index\": ").Append(File.ReadAllText(indexPath)).Append("}");
            File.WriteAllText(Path.Combine(rdir, "meta.json"), j.ToString());
            return res;
        }
    }
}
