using System.Collections.Generic;

namespace EvolutionReplay
{
    /// <summary>What your tribe has found it can make (TRIBAL.md section 12), and the craft table's rules. Discovery only:
    /// nothing here is made in amounts. The tribe owns its knowledge: a material thrown over the nest (once the tribe has fire)
    /// joins the table for good, and what the table turns up is known by the whole tribe.
    ///
    /// The table has two gestures. Dragging one piece across another <b>works</b> it (see <see cref="Work"/>): a stone or a
    /// flake is the tool, the piece it passes over the target, and each target takes a few passes to change. The torch dries
    /// a twig held over it (stiff: hammer and axe handles later) and the water bowl wets one (bendy: the fishing rod and the bow
    /// later); a wet twig is what pounds into rope.</summary>
    public sealed class EvoCraft
    {
        public enum Mat { Stone, Pebble, Twig, Trunk, Flake, Bark, Twine, Plank, Rope, Dugout, Count }
        public const int MatCount = (int)Mat.Count;
        /// <summary>A twig's state: as found, soaked in the bowl, or dried at the torch.</summary>
        public enum Wet { Plain, Wet, Dry }

        public static readonly string[] Names = { "stone", "pebbles", "twig", "log", "sharp flake", "bark", "twine", "plank", "rope", "hollow log" };
        /// <summary>Known, it sits on the rim (a later recipe needs it); otherwise it's a discovery only (the hollow log opens
        /// boats, which come later).</summary>
        public static readonly bool[] OnRim = { true, true, true, true, true, true, true, true, true, false };
        /// <summary>What a discovery opens, said when it's found.</summary>
        public static readonly string[] Found = {
            "", "", "", "",
            "A flake splits off the stone: its edge is sharp enough to cut",
            "The bark peels away in strips",
            "The bark pounds into fibre: twine, to tie things with",
            "A plank splits off along the grain: flat and springy",
            "The wet, mossy twig mashes into long fibres: rope",
            "You scrape out the log's heart: it's hollow, and it would float" };

        /// <summary>The four things that can be thrown in; the rest only come from the table.</summary>
        public static bool Base(Mat m) => m <= Mat.Trunk;

        public readonly bool[] known = new bool[MatCount];
        /// <summary>Bumped whenever something new is known (the table lays its rim out again).</summary>
        public int version;
        public int KnownCount { get { int n = 0; foreach (bool k in known) if (k) n++; return n; } }

        /// <summary>Know m now; false if the tribe knew it already.</summary>
        public bool Learn(Mat m)
        {
            if (known[(int)m]) return false;
            known[(int)m] = true; version++;
            return true;
        }

        /// <summary>The materials on the rim, in a fixed order (the order things were found in would shuffle the ring).</summary>
        public List<Mat> Rim()
        {
            var l = new List<Mat>();
            for (int i = 0; i < MatCount; i++) if (known[i] && OnRim[i]) l.Add((Mat)i);
            return l;
        }

        /// <summary>A ground pickup by its name (EvoGroundCover.Item.Name) as a table material: rocks, pebbles, sticks, logs.</summary>
        public static bool FromItem(string name, out Mat m)
        {
            switch (name)
            {
                case "stone": case "rock": m = Mat.Stone; return true;
                case "pebble": m = Mat.Pebble; return true;
                case "twig": case "branch": case "stick": m = Mat.Twig; return true;
                case "log": case "piece of driftwood": m = Mat.Trunk; return true;
            }
            m = Mat.Stone; return false;
        }

        /// <summary>What one finished pass of a tool across a target does.</summary>
        public struct Outcome
        {
            /// <summary>Passes the target needs (0: nothing happens at all, the pass isn't counted).</summary>
            public int passes;
            /// <summary>Said when the passes are done (or, for a dud, at once).</summary>
            public string say;
            /// <summary>A new piece split off beside the target (Count: none).</summary>
            public Mat spawn;
            /// <summary>The target becomes this (Count: stays itself).</summary>
            public Mat becomes;
            /// <summary>The target's next stage (a log: 0 bark on, 1 bare, 2 a plank taken; -1 unchanged).</summary>
            public int stage;
            /// <summary>The target breaks and is gone.</summary>
            public bool breaks;
            /// <summary>A visible failure: it doesn't work this way (the passes aren't counted).</summary>
            public bool dud;
        }

        static Outcome None => new Outcome { passes = 0, spawn = Mat.Count, becomes = Mat.Count, stage = -1 };
        static Outcome Dud(string say) { var o = None; o.dud = true; o.say = say; return o; }
        static Outcome Do(int passes, Mat spawn = Mat.Count, Mat becomes = Mat.Count, int stage = -1, bool breaks = false, string say = null)
            => new Outcome { passes = passes, spawn = spawn, becomes = becomes, stage = stage, breaks = breaks, say = say };

        /// <summary>The rule for dragging tool across target (a log's stage, a twig's wetness). Only stones and flakes work
        /// things; everything else passes over without effect.</summary>
        public static Outcome Work(Mat tool, Mat target, int stage, Wet wet)
        {
            if (tool == Mat.Pebble) return target == Mat.Pebble || target == Mat.Stone ? Dud("A pebble is too small to strike with") : None;
            if (tool != Mat.Stone && tool != Mat.Flake) return None;
            bool edge = tool == Mat.Flake;
            switch (target)
            {
                case Mat.Stone:
                    return edge ? Dud("The flake skids off the stone") : Do(1, spawn: Mat.Flake);
                case Mat.Pebble:
                    return Dud("Nothing comes off a pebble");
                case Mat.Flake:
                    return edge ? None : Do(1, breaks: true, say: "The flake shatters under the stone");
                case Mat.Trunk:
                    if (stage == 0) return Do(2, spawn: Mat.Bark, stage: 1);
                    if (!edge) return Dud("The stone only bruises the wood: it needs an edge");
                    if (stage == 1) return Do(2, spawn: Mat.Plank, stage: 2);
                    return Do(3, becomes: Mat.Dugout);
                case Mat.Bark:
                    return edge ? Dud("The flake shreds the bark into bits") : Do(2, becomes: Mat.Twine);
                case Mat.Twig:
                    if (edge) return Dud("The flake shaves the twig, but it's still a twig");
                    if (wet == Wet.Wet) return Do(3, becomes: Mat.Rope);
                    return Do(2, breaks: true, say: wet == Wet.Dry ? "The dry twig snaps clean in two" : "The twig snaps: it's too dry to pound");
            }
            return None;
        }

        // ------------------------------------------------------------ snapping parts into tools
        // Parts snap onto a handle at fixed points; twine or rope binds a head on, or is itself the line or the string.
        // Snapping alone holds nothing: whether it works shows only when it's tried (Try), and a failure drops its pieces.
        public enum Tool { Spear, Axe, Hammer, Rod, Bow, Sling, Count }
        public const int ToolCount = (int)Tool.Count;
        public static readonly string[] ToolNames = { "spear", "axe", "hammer", "fishing rod", "bow", "sling" };
        public static readonly string[] ToolFound = {
            "It strikes true and holds: for hunting, and for keeping hunters off",
            "It bites deep into the wood and holds: for felling trees",
            "It comes down hard and holds: for cracking and building",
            "It bends and springs back: for the food in the water",
            "It draws and springs: to hunt from afar",
            "It whirls and lets fly: a weapon that reaches" };
        public readonly bool[] tools = new bool[ToolCount];
        public int ToolsKnown { get { int n = 0; foreach (bool t in tools) if (t) n++; return n; } }
        public bool LearnTool(Tool t) { if (tools[(int)t]) return false; tools[(int)t] = true; version++; return true; }

        /// <summary>Where on a handle a part sits: a twig's tip, its side near the tip, its butt; a plank's ends; a rope's loop.</summary>
        public enum Point { Tip, Side, Butt, Cradle }

        /// <summary>What a part does dropped at a handle's point: a head (snapped on, not yet bound), a line or string (a cord
        /// fixed to the handle), or nothing (it doesn't go there).</summary>
        public enum Snap { None, Head, Line, Bind }

        /// <summary>Whether part can go at point of handle, given what's there: headAt (the point of a head on it, -1 none),
        /// headBound, hasLine.</summary>
        public static Snap CanSnap(Mat part, Mat handle, Point at, int headAt, bool headBound, bool hasLine)
        {
            bool cord = part == Mat.Twine || part == Mat.Rope;
            if (handle == Mat.Rope) return part == Mat.Pebble && at == Point.Cradle && headAt < 0 ? Snap.Head : Snap.None;
            if (handle == Mat.Plank) return cord && at != Point.Side && !hasLine ? Snap.Line : Snap.None;
            if (handle != Mat.Twig) return Snap.None;
            if (cord && headAt >= 0 && !headBound && (int)at == headAt) return Snap.Bind;
            if (headAt >= 0 || hasLine) return Snap.None;
            if (part == Mat.Flake && (at == Point.Tip || at == Point.Side)) return Snap.Head;
            if (part == Mat.Stone && at != Point.Side) return Snap.Head;
            if (cord && at != Point.Side) return Snap.Line;
            return Snap.None;
        }

        /// <summary>A put-together thing as it's tried: the handle and its state, a head and where (and what binds it), a line.</summary>
        public struct Rig
        {
            public Mat handle; public Wet wet;
            public Mat head; public Point at; public Mat bind;   // head Count: none; bind Count: loose
            public Mat line;                                     // Count: none
            public bool strung;                                  // the line is tied by both ends, at the handle's two ends
        }

        /// <summary>Try it out: the tool it turns out to be (Count: it fails), what's said, and, failing, whether the head flies
        /// off (else it just comes apart).</summary>
        public static Tool Try(in Rig r, out string say, out bool flies)
        {
            flies = false;
            bool none = r.head == Mat.Count, loose = r.head != Mat.Count && r.bind == Mat.Count;
            if (r.handle == Mat.Rope)
            {
                if (r.head == Mat.Pebble) { say = ToolFound[(int)Tool.Sling]; return Tool.Sling; }
                say = "You whirl the rope: nothing to throw"; return Tool.Count;
            }
            if (r.handle == Mat.Plank)
            {
                if (r.line == Mat.Rope && r.strung) { say = ToolFound[(int)Tool.Bow]; return Tool.Bow; }
                if (r.line == Mat.Twine && r.strung) { say = "The twine string snaps at the first draw: it needs something stronger"; return Tool.Count; }
                say = "Nothing useful comes of it"; return Tool.Count;
            }
            if (r.handle != Mat.Twig) { say = "Nothing useful comes of it"; return Tool.Count; }
            if (none)
            {
                if (r.line == Mat.Twine && r.strung) { say = "The twine string snaps at the first draw: it needs something stronger"; return Tool.Count; }
                if (r.line == Mat.Rope && !r.strung) { say = "The rope just trails off the end: nothing to draw against"; return Tool.Count; }
                if (r.line == Mat.Twine)
                {
                    if (r.wet == Wet.Wet) { say = ToolFound[(int)Tool.Rod]; return Tool.Rod; }
                    say = r.wet == Wet.Dry ? "The stiff rod snaps when a fish pulls: it needs to bend" : "The rod cracks at the first tug: it needed soaking to bend";
                    return Tool.Count;
                }
                if (r.line == Mat.Rope)
                {
                    if (r.wet == Wet.Wet) { say = ToolFound[(int)Tool.Bow]; return Tool.Bow; }
                    say = r.wet == Wet.Dry ? "The dry twig snaps as you draw the string" : "The twig cracks as you draw: it needed soaking to bend";
                    return Tool.Count;
                }
                say = "Nothing useful comes of it"; return Tool.Count;
            }
            if (loose)
            {
                flies = true;
                say = r.head == Mat.Stone ? "The stone flies off at the first blow: nothing holds it on" : "The flake flies off at the first jab: nothing holds it on";
                return Tool.Count;
            }
            Tool t = r.head == Mat.Stone ? Tool.Hammer : r.at == Point.Side ? Tool.Axe : Tool.Spear;
            if (t == Tool.Hammer && r.bind == Mat.Twine) { flies = true; say = "The twine snaps under the stone's weight and the stone flies off: it needs something stronger"; return Tool.Count; }
            if (r.wet == Wet.Wet) { flies = true; say = "The green handle bends and the head twists off: it needs to be stiff"; return Tool.Count; }
            if (r.wet == Wet.Plain) { say = "The handle splits at the binding: it needed drying hard first"; return Tool.Count; }
            say = ToolFound[(int)t];
            return t;
        }
    }
}
