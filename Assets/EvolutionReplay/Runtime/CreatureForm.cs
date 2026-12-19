using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace EvolutionReplay
{
    /// <summary>A creature's form: the shape its body and parts are drawn in, continuous everywhere.
    ///
    /// It replaces the old design menus for the head, the growths on the back (spikes, plates, sails, quills, studs),
    /// horns, ears and the frill: instead of picking one of a few fixed designs (which flipped from one to another as genes
    /// drifted), each part is drawn by one generator from a handful of continuous values, so every in-between exists and a
    /// lineage morphs as its genes drift. The part genes (spikes, horns, ears, frill, ...) still say how much of a part there
    /// is; the form says what shape it takes.
    ///
    /// The values come from the form genes (Sim.SimTables.FORM: neutral, inherited, drifting), plus a little of the
    /// lineage's taste so runs from before the form genes (which read 0 for all of them) still differ by lineage.
    /// All -1..1 (0 = the plain middle); the 0..1 ones are the gene's upper half (below 0 = none).
    ///
    /// Pure maths: the same on every thread and machine.</summary>
    public sealed class CreatureForm
    {
        // body grammar
        public float neckRoot, knees, hump, pinch;
        // skull
        public float skullLen, snout, hook, jaw, crest, cheek, keratin;
        // the row of growths on the back
        public float rowPeak, rowSpan, rowFlat, rowWeb, rowCount, rowCurl;
        // growths on the head
        public float hornCurl, hornFlat, hornBranch, frillWeb;

        /// <summary>How much of a lineage's taste is mixed into each value (runs without form genes).</summary>
        const float TasteK = 0.7f;

        /// <summary>How far a lineage's taste moves form gene `gene` (the drawn value is the gene plus this, clamped): the
        /// den studio takes it off when it sets a style, so the style looks as picked. 0 for a gene that isn't a form gene.</summary>
        public static double Offset(string gene, int seed)
        {
            int i = Array.IndexOf(Sim.SimTables.FORM, gene);
            return i < 0 ? 0.0 : TasteK * CreatureLayout.TasteAmount * CreatureLayout.Taste(seed, 40 + i);
        }

        public static CreatureForm Read(Func<string, float> gene, int seed)
        {
            int key = 40;
            float F(string n) => math.clamp(gene(n) + TasteK * CreatureLayout.TasteAmount * CreatureLayout.Taste(seed, key++), -1f, 1f);
            float U(string n) => math.saturate(F(n));       // the upper half: 0 (none) .. 1
            return new CreatureForm
            {
                neckRoot = F("neck_root"), knees = F("knees"), hump = F("hump"), pinch = U("pinch"),
                skullLen = F("skull_len"), snout = F("snout"), hook = F("hook"), jaw = F("jaw"),
                crest = U("crest"), cheek = U("cheek"), keratin = U("keratin"),
                rowPeak = F("row_peak"), rowSpan = F("row_span"), rowFlat = U("row_flat"), rowWeb = U("row_web"),
                rowCount = F("row_count"), rowCurl = F("row_curl"),
                hornCurl = F("horn_curl"), hornFlat = U("horn_flat"), hornBranch = U("horn_branch"), frillWeb = F("frill_web"),
            };
        }

        /// <summary>Which way a leg pair's knee bends (+1 forward, -1 back): the usual is front elbows back and hind
        /// knees forward; `knees` turns the front ones forward too (a strider) or the hind ones back, passing through
        /// straight, so it morphs.</summary>
        public float KneeSign(bool front)
        {
            if (front) return knees > 0f ? math.lerp(-1f, 1f, math.saturate(knees * 1.6f)) : -1f;
            return knees < 0f ? math.lerp(1f, -1f, math.saturate(-knees * 1.6f)) : 1f;
        }

        // ------------------------------------------------------------ words
        /// <summary>The form in a few words, for cards and captions ("long hooked beak; webbed back sail"). g: the genes
        /// (how much of each part there is: only parts it has are described).</summary>
        public string Describe(Func<string, float> g, float show)
        {
            var l = new List<string>();
            // the head
            {
                string len = skullLen > 0.4f ? "long " : skullLen < -0.4f ? "short deep " : "";
                string nose = keratin > 0.55f ? (hook > 0.35f ? "hooked beak" : "beak")
                            : snout > 0.45f ? (hook > 0.4f ? "hooked snout" : "long snout")
                            : snout < -0.45f ? "flat face" : hook > 0.5f ? "hooked snout" : "snout";
                var extra = new List<string>();
                if (crest > 0.35f) extra.Add("crested");
                if (cheek > 0.45f) extra.Add("wide-cheeked");
                if (jaw > 0.5f) extra.Add("heavy-jawed");
                l.Add("head " + (extra.Count > 0 ? string.Join(", ", extra) + " " : "") + len + nose);
            }
            if (g("spikes") >= show) l.Add("back " + RowWords());
            if (g("horns") >= show)
                l.Add("horns " + (hornBranch > 0.4f ? "branched" : hornFlat > 0.45f ? "flat" : hornCurl > 0.45f ? "curled" : hornCurl < -0.4f ? "straight" : "swept"));
            if (g("ears") >= show) l.Add("ears " + (hornFlat > 0.45f ? "broad" : hornBranch > 0.4f ? "tufted" : hornCurl > 0.3f ? "drooping" : "upright"));
            if (g("frill") >= show) l.Add(frillWeb > 0.35f ? "frill webbed" : frillWeb < -0.35f ? "frill spiny" : "frill petalled");
            if (knees > 0.4f) l.Add("knees all forward");
            else if (knees < -0.4f) l.Add("knees all back");
            if (pinch > 0.4f) l.Add("body segmented");
            if (hump > 0.55f) l.Add("shoulder hump");
            return string.Join("; ", l);
        }

        public string RowWords()
        {
            if (rowWeb > 0.5f) return rowFlat > 0.3f ? "webbed plates" : "sail";
            if (rowFlat > 0.35f) return "plates";
            if (rowCount > 0.5f) return "quills";
            if (rowCount < -0.4f) return "great spines";
            return "spines";
        }
    }
}
