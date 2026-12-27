using System.Collections.Generic;
using EvolutionReplay.Net;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Playing together: guests build and lead too. A guest's menus and village view are the host's own, over its
    /// copy of the world; what they'd do to it is asked of the host instead, which does it with the guest's animal in place
    /// of its own (As) and sends the village round again.
    ///   Calls, builds, orders and felling are asked for once (Ask).
    ///   The village's layout is shared by parts (P_*): a guest's changed part goes to the host and everyone takes the
    /// latest, so two can edit at once and only the same part of it is whoever's came last.</summary>
    public sealed partial class EvoPossession
    {
        public enum Ask : byte { Call, Build, Order, Fell, Layout }
        /// <summary>Guest: sends what's asked to the host.</summary>
        public System.Action<NetWriter> toHost;
        readonly NetWriter askOut = new NetWriter(), partOut = new NetWriter();

        /// <summary>Host: the guest being done for just now (null: it's us), and who gave the standing order and the last call
        /// (null: us): whom the tribe follows (SimKernel.G_LEAD, G_CALLER).</summary>
        NetSeat acting;
        public NetSeat orderBy, callBy;

        /// <summary>Guest: someone in the tribe knows fire, food has been carried home, how many know fire, the raid, and
        /// what's still needed to be a tribe, as the host has them.</summary>
        bool tribeFire, storeKnown;
        public int FireKnowers { get; private set; }
        public string RaidNow { get; private set; } = "";
        public string TribeNeeds { get; private set; }

        // ------------------------------------------------------------ guest: asking
        void AskHost(Ask what, int a = 0, int b = 0) { askOut.Clear(); askOut.U8((int)what); askOut.Z(a); askOut.Z(b); toHost?.Invoke(askOut); }

        void AskFell(SimRun run)
        {
            ref var k = ref run.k; int n = Mathf.Min(treePick.Count, FellMost);
            askOut.Clear(); askOut.U8((int)Ask.Fell); askOut.V(n);
            for (int q = 0; q < n; q++) { askOut.V(treePick[q]); askOut.I32((int)k.buid[treePick[q]]); }
            toHost?.Invoke(askOut);
        }
        const int FellMost = 512;

        // ------------------------------------------------------------ the layout, by parts
        const int P_HEARTH = 0, P_LARDER = 1, P_NEST = 2, P_MIDDEN = 3, P_WOOD = 4, P_HUTS = 5, P_TORCHES = 6, P_OUTPOSTS = 7, P_PATHS = 8, P_STYLE = 9, P_CAMP = 10, PARTS = P_CAMP + SimKernel.NCAMP;
        const int PathsMost = 64, PartMost = 60000;

        static void Row(NetWriter o, List<Vector3> at, List<Vector3> face, List<int> style)
        {
            o.V(at.Count);
            for (int q = 0; q < at.Count; q++) { o.Vec(at[q]); o.Vec(q < face.Count ? face[q] : Vector3.zero); o.Z(q < style.Count ? style[q] : -1); }
        }
        static void Row(NetReader r, List<Vector3> at, List<Vector3> face, List<int> style, int most)
        {
            at.Clear(); face.Clear(); style.Clear();
            for (int n = r.Count(most); n > 0; n--) { at.Add(r.Vec()); face.Add(r.Vec()); style.Add(Style(r)); }
        }
        static int Style(NetReader r) => Mathf.Clamp(r.Z(), -1, StyleNames.Length - 1);

        static void PartWrite(NetWriter o, TownState s, int part)
        {
            switch (part)
            {
                case P_HEARTH: o.Vec(s.hearthAt); o.Vec(s.hearthFace); break;
                case P_LARDER: o.Vec(s.larderAt); o.Vec(s.larderFace); break;
                case P_NEST: o.Vec(s.nestFace); break;
                case P_MIDDEN: o.Vec(s.middenFace); Opt(o, s.midden); break;
                case P_WOOD: o.Vec(s.woodFace); Opt(o, s.wood); break;
                case P_HUTS: Row(o, s.huts, s.hutFace, s.hutStyle); for (int q = 0; q < s.huts.Count; q++) HutDesign.Write(o, q < s.hutDesign.Count ? s.hutDesign[q] : null); break;
                case P_OUTPOSTS: Row(o, s.outposts, s.outpostFace, s.outpostStyle); break;
                case P_TORCHES: o.V(s.torches.Count); for (int q = 0; q < s.torches.Count; q++) { o.Vec(s.torches[q]); o.V(q < s.torchColor.Count ? s.torchColor[q] : 0); } break;
                case P_PATHS: o.V(s.paths.Count); foreach (var p in s.paths) Pts(o, p); break;
                case P_STYLE: o.Z(s.style); o.Bool(s.colour.HasValue); if (s.colour.HasValue) Col(o, s.colour.Value); foreach (int v in s.one) o.Z(v); break;
                default:
                    int c = part - P_CAMP;
                    o.Bool(s.campOn[c]); o.Vec(s.campAt[c]); o.Vec(s.campFace[c]); o.Z(s.campStyle[c]); o.Bool(s.wallClosed[c]);
                    if (s.walls[c] == null) o.V(0); else Pts(o, s.walls[c]);
                    if (c == SimKernel.CAMP_PEN) o.Z(s.penTorch);
                    break;
            }
        }

        /// <summary>A part, over how things stand in s. Torches that weren't there before went up at `made`.</summary>
        static void PartRead(NetReader r, TownState s, int part, float made)
        {
            switch (part)
            {
                case P_HEARTH: s.hearthAt = r.Vec(); s.hearthFace = r.Vec(); break;
                case P_LARDER: s.larderAt = r.Vec(); s.larderFace = r.Vec(); break;
                case P_NEST: s.nestFace = r.Vec(); break;
                case P_MIDDEN: s.middenFace = r.Vec(); s.midden = Opt(r); break;
                case P_WOOD: s.woodFace = r.Vec(); s.wood = Opt(r); break;
                case P_HUTS: Row(r, s.huts, s.hutFace, s.hutStyle, SimKernel.NHUT); s.hutDesign.Clear(); for (int q = 0; q < s.huts.Count; q++) s.hutDesign.Add(HutDesign.Read(r)); break;
                case P_OUTPOSTS: Row(r, s.outposts, s.outpostFace, s.outpostStyle, SimKernel.NOUT); break;
                case P_TORCHES:
                    var had = new List<Vector3>(s.torches); var hadMade = new List<float>(s.torchMade);
                    s.torches.Clear(); s.torchMade.Clear(); s.torchColor.Clear();
                    for (int n = r.Count(MaxTorches); n > 0; n--)
                    {
                        var p = r.Vec(); int j = Near(had, p);
                        s.torches.Add(p); s.torchColor.Add(Mathf.Clamp(r.V(), 0, TorchColorNames.Length - 1)); s.torchMade.Add(j < 0 ? made : j < hadMade.Count ? hadMade[j] : -100f);
                    }
                    break;
                case P_PATHS: s.paths.Clear(); for (int n = r.Count(PathsMost); n > 0; n--) { var p = new List<Vector3>(); Pts(r, p, SimKernel.NWALL); s.paths.Add(p); } break;
                case P_STYLE: s.style = Mathf.Max(0, Style(r)); s.colour = r.Bool() ? Col(r) : (Color?)null; for (int q = 0; q < s.one.Length; q++) s.one[q] = Style(r); break;
                default:
                    int c = part - P_CAMP;
                    s.campOn[c] = r.Bool(); s.campAt[c] = r.Vec(); s.campFace[c] = r.Vec(); s.campStyle[c] = Style(r); s.wallClosed[c] = r.Bool();
                    var w = new List<Vector3>(); Pts(r, w, SimKernel.NWALL); s.walls[c] = w.Count > 0 ? w : null;
                    if (c == SimKernel.CAMP_PEN) s.penTorch = Mathf.Clamp(r.Z(), -1, TorchColorNames.Length - 1);
                    break;
            }
        }
        static int Near(List<Vector3> l, Vector3 p) { for (int q = 0; q < l.Count; q++) if ((l[q] - p).sqrMagnitude < 0.01f) return q; return -1; }

        /// <summary>Someone else changed these parts: into the village here, and into what undo would bring back, so undoing
        /// takes back only our own doing. now: what's new goes up as if just built.</summary>
        void PartsApply(SimRun run, TownState s, List<(int part, byte[] body)> parts, float now)
        {
            if (parts.Count == 0) return;
            var torchWas = new List<Vector3>(torches); var on = (bool[])campOn.Clone();
            Put(run, s);
            for (int c = 0; c < SimKernel.NCAMP; c++) if (campOn[c] && !on[c]) campMadeAt[c] = now;
            Made(hutMadeAt, huts.Count, now); Made(outpostMadeAt, outposts.Count, now);
            foreach (var (part, body) in parts)
            {
                foreach (var u in townUndo) PartRead(new NetReader(body), u, part, -100f);
                foreach (var u in townRedo) PartRead(new NetReader(body), u, part, -100f);
                if (part == P_TORCHES && wallKind == PlanTorch) TorchDraftTakes(torchWas);
                if (part == P_CAMP + SimKernel.CAMP_PEN && wallKind != SimKernel.CAMP_PEN) penTorchPick = penTorch;
            }
            if (townSel.Is && !TownHas(townSel)) townSel = default;
        }

        /// <summary>Torches changed under the torch tool: its own set (all of them, being moved about) takes the same changes.</summary>
        void TorchDraftTakes(List<Vector3> was)
        {
            for (int q = wallDraft.Count - 1; q >= 0; q--) if (Near(was, wallDraft[q]) >= 0 && Near(torches, wallDraft[q]) < 0) WallRemoveAt(q);
            for (int q = 0; q < torches.Count && wallDraft.Count < MaxTorches; q++)
                if (Near(was, torches[q]) < 0 && Near(wallDraft, torches[q]) < 0) { wallDraft.Add(torches[q]); wallDraftColor.Add(torchColor[q]); }
        }

        // ------------------------------------------------------------ guest: the layout, there and back
        readonly byte[][] partSent = new byte[PARTS][];           // each part as the host has it (or was last told it)
        readonly int[] partSeq = new int[PARTS];                  // ..and the change it was told that hasn't been taken yet (0: none)
        int layoutSeq; byte[] campLater; float layoutAt;

        /// <summary>Guest, each frame: what we changed goes to the host; the host's village comes in once nothing is in hand.</summary>
        public void LayoutStep(SimRun run)
        {
            if (!guest || !campSeen || townHeld) return;
            if (campLater != null) { var b = campLater; campLater = null; NetCamp(run, new NetReader(b)); return; }
            if (Time.realtimeSinceStartup < layoutAt) return;
            layoutAt = Time.realtimeSinceStartup + 0.15f;
            LayoutSend();
        }

        void LayoutSend()
        {
            if (partSent[0] == null || !guest) return;
            var s = Take();
            for (int p = 0; p < PARTS; p++)
            {
                partOut.Clear(); PartWrite(partOut, s, p);
                if (Same(partOut, partSent[p])) continue;
                partSent[p] = partOut.ToArray(); partSeq[p] = ++layoutSeq;
                askOut.Clear(); askOut.U8((int)Ask.Layout); askOut.V(layoutSeq); askOut.V(p); askOut.Block(partSent[p]);
                toHost?.Invoke(askOut);
            }
        }
        static bool Same(NetWriter a, byte[] b) { if (b == null || a.len != b.Length) return false; for (int i = 0; i < b.Length; i++) if (a.buf[i] != b[i]) return false; return true; }

        /// <summary>Guest: the host has dealt with our changes up to this one; its next word on those parts stands.</summary>
        public void LayoutHeard(int seq) { for (int p = 0; p < PARTS; p++) if (partSeq[p] <= seq) partSeq[p] = 0; }

        void NetParts(NetWriter o) { var s = Take(); for (int p = 0; p < PARTS; p++) { partOut.Clear(); PartWrite(partOut, s, p); o.V(partOut.len); o.Raw(partOut.buf, partOut.len); } }

        void NetParts(SimRun run, NetReader r, float fresh)
        {
            LayoutSend();                                      // (ours that hasn't gone yet isn't overwritten)
            var parts = new List<(int, byte[])>(); var s = Take();
            for (int p = 0; p < PARTS; p++)
            {
                var body = r.Block(PartMost);
                if (partSeq[p] != 0) continue;                 // (sent before the host heard of our change)
                partOut.Clear(); partOut.Raw(body, body.Length);
                if (Same(partOut, partSent[p]) && !campForced) continue;
                PartRead(new NetReader(body), s, p, fresh); parts.Add((p, body));
            }
            PartsApply(run, s, parts, fresh);
            s = Take();
            foreach (var (p, _) in parts) { partOut.Clear(); PartWrite(partOut, s, p); partSent[p] = partOut.ToArray(); }
            campForced = false;
        }
        bool campForced = true;
        /// <summary>Guest: the host turned something down, so its whole village is taken again.</summary>
        public void LayoutAgain() => campForced = true;

        // ------------------------------------------------------------ host: doing it
        /// <summary>Do something as the guest `by` would, with its animal and its voice. Returns what there is to tell it.</summary>
        List<string> As(SimRun run, NetSeat by, System.Action act)
        {
            int slotWas = slot, idWas = id, page = menuPage; long ready = rallyReady; var pick = raidPick;
            Vector3 g = gatherAt, h = hearthGatherAt, l = larderGatherAt, c = campGatherAt;
            var ours = new List<string>(notices); notices.Clear();
            slot = by.slot; id = (int)by.id; rallyReady = by.callReady; acting = by;
            try { act(); }
            finally
            {
                by.callReady = rallyReady; acting = null;
                slot = slotWas; id = idWas; rallyReady = ready; menuPage = page; raidPick = pick;
                gatherAt = g; hearthGatherAt = h; larderGatherAt = l; campGatherAt = c;
            }
            var said = new List<string>(notices); notices.Clear(); notices.AddRange(ours);
            if ((menuOpen || Planning) && AliveIn(run)) MenuLocks(run);            // (they were worked out for the guest)
            return said;
        }

        /// <summary>Host: what a guest asked. say: what to tell it; tell: what to tell everyone else (null: nothing);
        /// heard: the layout change dealt with (0: none), and whether it was turned down.</summary>
        public void Heed(SimRun run, ReplayData data, NetSeat by, bool alive, NetReader r, out List<string> say, out string tell, out int heard, out bool refused)
        {
            say = new List<string>(); tell = null; heard = 0; refused = false;
            ref var k = ref run.k;
            var what = (Ask)r.U8();
            if (what == Ask.Layout)
            {
                heard = r.V(); int part = r.Index(PARTS); var body = r.Block(PartMost);
                refused = !k.homeOn || !LayoutTakes(run, by, alive, part, body, out tell);
                return;
            }
            if (what == Ask.Fell)
            {
                var trees = new List<(int b, int uid)>(); for (int n = r.Count(FellMost); n > 0; n--) trees.Add((r.V(), r.I32()));
                if (k.homeOn) say = As(run, by, () => FellFor(run, trees));
                return;
            }
            int a = r.Z(), foe = r.Z();
            if (!alive) return;
            string did = null;
            switch (what)
            {
                case Ask.Call: say = As(run, by, () => Rally(run, data, false)); break;
                case Ask.Build:
                    if (a < 0 || a >= BuildCount || IsWall((Build)a)) return;      // (walls are laid in the village view)
                    var b = (Build)a;
                    say = As(run, by, () =>
                    {
                        MenuLocks(run);
                        if (menuLock[a] != null) { notice = menuLock[a]; return; }
                        ref var kk = ref run.k; bool had = b == Build.Nest ? kk.homeOn : b == Build.Hearth ? hearthOn : b == Build.Larder ? larderOn : a >= CampFirst && a <= CampLast && campOn[a - CampFirst];
                        gatherAt = larderGatherAt = campGatherAt = EvoPlanet.ToUnity(new Vector3((float)kk.pos[slot * 3], (float)kk.pos[slot * 3 + 1], (float)kk.pos[slot * 3 + 2]));
                        hearthGatherAt = HandsAt(run, out _);
                        Raise(run, data, b);
                        string n = b == Build.Nest ? "home" : BuildNames[a].ToLower();
                        did = had ? $"moved the {n}" : $"made {("aeiou".IndexOf(n[0]) >= 0 ? "an" : "a")} {n}";
                    });
                    break;
                case Ask.Order:
                    if (a < 0 || a >= EvoTribes.OrderNames.Length) return;
                    say = As(run, by, () =>
                    {
                        if (!tribes.PlayerTribe) { notice = "Your kind isn't a tribe yet"; return; }
                        ref var kk = ref run.k;
                        if (a == SimKernel.ORDER_RAID)
                        {
                            raidPick = tribes.tribes.Find(t => t.slot == foe && t.pop > 0);
                            if (raidPick == null || SimPlanet.Dist3(kk.pos[slot * 3], kk.pos[slot * 3 + 1], kk.pos[slot * 3 + 2], raidPick.hx, raidPick.hy, raidPick.hz) > EvoTribes.GrudgeR + 20.0) { notice = "No neighbours near enough"; return; }
                            int fit = EvoTribes.YourParty(kk, out _, out _, out _);
                            if (fit < EvoTribes.RaidFewest) { notice = $"Too few fit to fight: {fit} of {EvoTribes.RaidFewest}"; return; }
                        }
                        GiveOrder(run, a);
                        did = a == SimKernel.ORDER_RAID ? $"called a raid on the {raidPick.name}" : a == SimKernel.ORDER_FOLLOW ? "leads the tribe" : a == SimKernel.ORDER_GATHER ? "gathers the tribe"
                            : a == SimKernel.ORDER_GUARD ? "set the tribe to guard home" : "set the tribe free";
                    });
                    break;
            }
            if (did != null) tell = $"{by.name} {did}";
        }

        void FellFor(SimRun run, List<(int b, int uid)> trees)
        {
            ref var k = ref run.k; var home = HomeU(run);
            treePickFor.Clear(); treeAtFor.Clear();
            foreach (var (b, uid) in trees)
            {
                if (b < 0 || b >= k.nb || (int)k.buid[b] != uid || treePickFor.Contains(b)) continue;
                var at = EvoPlanet.ToUnity(new Vector3((float)k.bpos[b * 3], (float)k.bpos[b * 3 + 1], (float)k.bpos[b * 3 + 2]));
                if ((at - home).magnitude <= TreeReach + 1f) { treePickFor.Add(b); treeAtFor.Add(at); }
            }
            Fell(run, treePickFor, treeAtFor);
        }
        readonly List<int> treePickFor = new List<int>(); readonly List<Vector3> treeAtFor = new List<Vector3>();

        /// <summary>A guest's change to one part of the layout. It kept to the placing rules as it was made (TownWhyNot, over
        /// the same village); here only that it's in reach and makes nothing out of nothing: buildings other than walls,
        /// paths and torches are put up by Ask.Build, and huts by the tribe.</summary>
        bool LayoutTakes(SimRun run, NetSeat by, bool alive, int part, byte[] body, out string tell)
        {
            tell = null;
            var s = Take(); var home = HomeU(run); float now = Time.realtimeSinceStartup;
            PartRead(new NetReader(body), s, part, now);
            bool In(Vector3 p, float reach) => (p - home).magnitude <= reach + 3f;
            bool AllIn(List<Vector3> l, float reach) { foreach (var p in l) if (!In(p, reach)) return false; return true; }
            void Keep(List<Vector3> at, List<Vector3> was, List<Vector3> face, List<Vector3> faceWas, List<int> style, List<int> styleWas)
            {   // (as many as stand here: one may have gone up, or gone, since)
                for (int q = at.Count; q < was.Count; q++) { at.Add(was[q]); face.Add(q < faceWas.Count ? faceWas[q] : Vector3.zero); style.Add(q < styleWas.Count ? styleWas[q] : -1); }
                int over = at.Count - was.Count; if (over > 0) { at.RemoveRange(was.Count, over); face.RemoveRange(was.Count, over); style.RemoveRange(was.Count, over); }
            }
            int c = part - P_CAMP; bool raised = false;
            switch (part)
            {
                case P_HEARTH: if (!hearthOn || !In(s.hearthAt, HearthRange)) return false; break;
                case P_LARDER: if (!larderOn || !In(s.larderAt, HearthRange)) return false; break;
                case P_NEST: case P_STYLE: break;
                case P_MIDDEN: if (s.midden is Vector3 m && !In(m, 20f)) return false; break;
                case P_WOOD: if (s.wood is Vector3 w && !In(w, 22f)) return false; break;
                case P_HUTS:
                    for (int q = s.hutDesign.Count; q < huts.Count; q++) s.hutDesign.Add(DesignOf(q)); if (s.hutDesign.Count > huts.Count) s.hutDesign.RemoveRange(huts.Count, s.hutDesign.Count - huts.Count);
                    Keep(s.huts, huts, s.hutFace, hutFace, s.hutStyle, hutStyle); if (!AllIn(s.huts, 20f)) return false; break;
                case P_OUTPOSTS: Keep(s.outposts, outposts, s.outpostFace, outpostFace, s.outpostStyle, outpostStyle); if (!AllIn(s.outposts, OutpostMax)) return false; break;
                case P_TORCHES: if (!AllIn(s.torches, TorchRange) || (s.torches.Count > torches.Count && !TribeFire)) return false; break;
                case P_PATHS: foreach (var p in s.paths) if (!AllIn(p, WallReach(PlanPath))) return false; break;
                default:
                    if (IsWall((Build)(CampFirst + c)))
                    {
                        if (s.walls[c] != null && !AllIn(s.walls[c], WallReach(c))) return false;
                        if (s.campOn[c] && !campOn[c])
                        {
                            if (s.walls[c] == null || s.walls[c].Count < 2 || (c == SimKernel.CAMP_PEN && !tribes.PlayerTribe && !unlockAll)) return false;
                            raised = true;
                        }
                    }
                    else { if (s.campOn[c] != campOn[c]) return false; s.walls[c] = null; s.wallClosed[c] = false; }
                    if (s.campOn[c] && !In(s.campAt[c], c == SimKernel.CAMP_WEIR ? WeirReach + OutpostMax : IsWall((Build)(CampFirst + c)) ? WallReach(c) : CampMax[c])) return false;
                    break;
            }
            partOut.Clear(); PartWrite(partOut, s, part);
            PartsApply(run, s, new List<(int, byte[])> { (part, partOut.ToArray()) }, now);
            if (raised)
            {
                ref var k = ref run.k;
                if (alive) { int gi = by.slot * SimKernel.NG; k.campColR = k.genes[gi + 12]; k.campColG = k.genes[gi + 13]; k.campColB = k.genes[gi + 14]; }
                tell = $"{by.name} built a {BuildNames[CampFirst + c].ToLower()}";
            }
            return true;
        }
    }
}
