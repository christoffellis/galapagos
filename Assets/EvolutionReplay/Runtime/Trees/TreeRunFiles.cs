using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace EvolutionReplay.Trees
{
    /// <summary>A tree run's files: specimens.json (the reference viewer's format: snapshots taken along the way, then
    /// the final population's best and a few stands), gens.csv (one row per generation) and run_info.json.</summary>
    public sealed class TreeRunFiles
    {
        readonly TreeEvolution evo;
        readonly List<string> specimens = new List<string>();

        public TreeRunFiles(TreeEvolution evo) { this.evo = evo; }

        /// <summary>Call right after <see cref="TreeEvolution.Step"/>: keeps the generation just scored.</summary>
        public void Snapshot(bool withStand)
        {
            if (evo.Best == null) return;
            int gen = evo.generation - 1;
            specimens.Add(TreeExport.Tree($"Generation {gen} · top scorer", evo.Best));
            if (withStand && evo.lastStands.Count > 0)
            {
                var (plants, r) = evo.lastStands[0];
                specimens.Add(TreeExport.Stand($"Stand · generation {gen}", plants, r));
            }
        }

        /// <summary>The last population scored: its best 8 and three of its stands.</summary>
        public void SnapshotFinal()
        {
            if (evo.Best == null) return;
            for (int i = 0; i < Math.Min(8, evo.evaluated.Count); i++)
                specimens.Add(TreeExport.Tree($"Final population · specimen {i + 1}", evo.evaluated[i]));
            for (int i = 0; i < Math.Min(3, evo.lastStands.Count); i++)
            {
                var (plants, r) = evo.lastStands[i];
                specimens.Add(TreeExport.Stand($"Final stand {i + 1} · generation {evo.generation - 1}", plants, r));
            }
        }

        /// <summary>Writes the files to &lt;root&gt;/trees_seed&lt;N&gt;_&lt;time&gt;/ and returns that folder.</summary>
        public string Write(string root, string name = null)
        {
            name ??= $"trees_seed{evo.cfg.seed}_{DateTime.Now:yyyyMMdd_HHmmss}";
            string dir = Path.GetFullPath(Path.Combine(root, name));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "specimens.json"), TreeExport.Specimens(specimens));
            var csv = new StringBuilder(TreeGenStats.CsvHeader).Append('\n');
            foreach (var h in evo.history) csv.Append(h.Csv()).Append('\n');
            File.WriteAllText(Path.Combine(dir, "gens.csv"), csv.ToString());
            var c = evo.cfg;
            File.WriteAllText(Path.Combine(dir, "run_info.json"), FormattableString.Invariant(
                $"{{\"seed\":{c.seed},\"generations\":{evo.history.Count},\"population\":{c.population},\"stand\":{c.stand},\"standRadius\":{c.standRadius},\"rounds\":{c.rounds},\"killCost\":{c.killCost},\"noveltyWeight\":{c.noveltyWeight}}}\n"));
            return dir;
        }
    }
}
