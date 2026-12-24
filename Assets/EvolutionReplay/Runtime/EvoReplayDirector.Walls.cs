using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    public partial class EvoReplayDirector
    {
        // ------------------------------------------------------------ the wall view (EvoPossession.Walls)
        // While you lay a wall the camera looks straight down over your home: WASD pans, the wheel zooms, Q / E turn it.
        // A left click sets a post (a post and the stretch to it follow the pointer, drawn as they'll stand); a right click
        // or Backspace takes the last one back. Undo, Cancel and Complete sit at the bottom of the screen.
        bool wallView;
        float wallSavedPitch, wallSavedDist; int wallSavedFollow;
        Vector2 wallRightPress;
        Rect wallUIScreen;                       // the buttons' strip (screen space, top-left origin): clicks there aren't posts
        // the nodes: every point you set (the draft's, and in the path view your laid paths' too) is a handle. Press on one
        // and drag to move it; let go where it can't stand and it goes back. A right click on one removes it.
        const float NodeGrab = 16f;                  // px
        System.Collections.Generic.List<Vector3> dragList; int dragIdx = -1; Vector3 dragFrom; bool dragPath;
        int hoverNode = -1; System.Collections.Generic.List<Vector3> hoverList;
        bool treeHoverOn; Vector3 treeHover; int treeHoverB = -1;   // felling: the tree under the pointer

        /// <summary>Felling: the plant under the pointer, found on screen (its trunk from the foot up to about its crown, as
        /// a line, within TreePx of the pointer; trees win a near tie with the bushes round them), within reach of home. -1: none.</summary>
        int TreeUnder(Vector2 mp)
        {
            ref var k = ref liveRun.k;
            const float TreePx = 30f;
            var homeS = new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ);
            int best = -1; float bestScore = TreePx;
            for (int b = 0; b < k.nb; b++)
            {
                if (k.bfallow[b] != 0 || k.bkind[b] == SimTables.K_KELP) continue;
                var ps = new Vector3((float)k.bpos[b * 3], (float)k.bpos[b * 3 + 1], (float)k.bpos[b * 3 + 2]);
                if ((ps - homeS).magnitude > EvoPossession.TreeReach + 2f) continue;
                var pu = EvoPlanet.ToUnity(ps);
                var up = pu.normalized;
                var foot = up * (data.planet.R + world.WaterOrGroundP(pu));
                bool tree = k.bkind[b] == SimTables.K_TREE || k.bkind[b] == SimTables.K_NUT;
                float h = tree ? 6f : k.bkind[b] == SimTables.K_THORN ? 1.6f : 1.0f;
                var a = cam.WorldToScreenPoint(foot); var c = cam.WorldToScreenPoint(foot + up * h);
                if (a.z <= 0f || c.z <= 0f) continue;
                Vector2 A = a, C = c, AB = C - A;
                float t = Mathf.Clamp01(Vector2.Dot(mp - A, AB) / Mathf.Max(1e-3f, AB.sqrMagnitude));
                float d = (A + AB * t - mp).magnitude;
                float crownPx = tree ? Mathf.Max(12f, AB.magnitude * 0.35f) : 6f;    // a crown seen from above is wide
                float score = d - crownPx * t;
                if (score < bestScore) { bestScore = score; best = b; }
            }
            return best;
        }

        /// <summary>The node under the pointer (within NodeGrab px): which list and which point; false if none.</summary>
        bool NodeAt(Vector2 mp, out System.Collections.Generic.List<Vector3> list, out int idx)
        {
            System.Collections.Generic.List<Vector3> bl = null; int bi = -1; float bd = NodeGrab * NodeGrab;
            void Try(System.Collections.Generic.List<Vector3> l)
            {
                for (int q = 0; q < l.Count; q++)
                {
                    var sp = cam.WorldToScreenPoint(NodeWorld(l[q]));
                    if (sp.z <= 0f) continue;
                    float d = ((Vector2)sp - mp).sqrMagnitude;
                    if (d < bd) { bd = d; bl = l; bi = q; }
                }
            }
            Try(possess.wallDraft);
            if (possess.wallKind == EvoPossession.PlanPath) foreach (var l in possess.customPaths) Try(l);
            list = bl; idx = bi;
            return list != null;
        }

        Vector3 NodeWorld(Vector3 p) => p.normalized * (data.planet.R + world.WaterOrGroundP(p) + 0.25f);
        /// <summary>Where the pointer meets the ground in the wall view, whether a post can go there, and why not.</summary>
        public bool wallHoverOn; public Vector3 wallHover; public string wallHoverWhy;

        /// <summary>Each frame, after the camera's flags are set: in and out of the wall view, the camera, and the clicks.</summary>
        void WallFrame()
        {
            bool on = liveRun != null && possess.Active && possess.Walling && liveView;
            if (on && !wallView)
            {
                wallView = true;
                wallSavedPitch = rig.pitch; wallSavedDist = rig.distance; wallSavedFollow = rig.followId;
                ref var k = ref liveRun.k;
                rig.followId = -1; rig.cinematic = false;
                rig.target = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
                rig.target = rig.target.normalized * (data.planet.R + world.WaterOrGroundP(rig.target));
                rig.pitch = 84f; rig.distance = Mathf.Max(24f, EvoPossession.WallReach(possess.wallKind) * 1.5f);
            }
            else if (!on && wallView)
            {
                wallView = false;
                rig.pitch = wallSavedPitch; rig.distance = wallSavedDist; rig.followId = wallSavedFollow >= 0 ? wallSavedFollow : possess.id;
                wallHoverOn = false;
            }
            if (!on) return;
            rig.possessed = false;                  // the keys pan the camera, not the animal
            rig.toolMouse = true;                   // the left button sets posts (the right still orbits)
            var mouse = Mouse.current;
            if (mouse == null) return;
            var mp = mouse.position.ReadValue();
            var gp = new Vector2(mp.x, Screen.height - mp.y);
            bool overUI = wallUIScreen.Contains(gp);
            wallHoverOn = !overUI && world.RayToSurface(cam.ScreenPointToRay(mp), out wallHover, rig.MaxDistance + data.planet.R * 3f);
            wallHoverWhy = wallHoverOn ? possess.WallWhyNot(liveRun, wallHover, world.SpotAt(wallHover).wet) : "";
            bool trees = possess.wallKind == EvoPossession.PlanTrees;
            treeHoverB = trees && !overUI ? TreeUnder(mp) : -1;
            treeHoverOn = treeHoverB >= 0;
            if (treeHoverOn) { ref var kk = ref liveRun.k; treeHover = EvoPlanet.ToUnity(new Vector3((float)kk.bpos[treeHoverB * 3], (float)kk.bpos[treeHoverB * 3 + 1], (float)kk.bpos[treeHoverB * 3 + 2])); }
            if (trees) wallHoverWhy = treeHoverOn ? null : "Point at a tree or bush";
            bool onNode = !overUI && !trees && NodeAt(mp, out hoverList, out hoverNode);   // (picked trees don't drag: a click lets one be)
            if (!onNode) hoverNode = -1;
            if (mouse.leftButton.wasPressedThisFrame && onNode)
            {   // grab a node
                dragList = hoverList; dragIdx = hoverNode; dragFrom = dragList[dragIdx];
                dragPath = dragList != possess.wallDraft;
            }
            if (dragIdx >= 0)
            {
                if (dragIdx >= dragList.Count) dragIdx = -1;
                else if (mouse.leftButton.isPressed)
                {
                    if (wallHoverOn) dragList[dragIdx] = wallHover;
                    wallHoverWhy = "";                    // (the line under the buttons talks about the drag)
                }
                else
                {   // let go: it stays if it can stand there
                    bool still = (dragList[dragIdx] - dragFrom).magnitude < 0.4f;
                    if (still)
                    {   // a click on a node, not a drag: on a pen's first post it closes the pen
                        dragList[dragIdx] = dragFrom;
                        if (!dragPath && dragIdx == 0 && possess.WallClosing(dragFrom)) possess.WallClick(liveRun, dragFrom, false);
                        else if (!dragPath && possess.wallKind == EvoPossession.PlanTorch) possess.PaintTorch(dragIdx);   // a click on a torch: the colour picked
                        dragIdx = -1;
                        return;
                    }
                    string no = possess.NodeWhyNot(liveRun, dragList[dragIdx], world.SpotAt(dragList[dragIdx]).wet);
                    if (no != null) { dragList[dragIdx] = dragFrom; possess.notice = no; }
                    if (dragPath) possess.wallVersion++;  // (a laid path moved: worn anew)
                    dragIdx = -1;
                }
                return;                                    // a drag is never a click
            }
            if (trees) { if (mouse.leftButton.wasReleasedThisFrame && !overUI && treeHoverOn) possess.TreeToggle(liveRun, treeHoverB); }
            else if (wallHoverOn && mouse.leftButton.wasReleasedThisFrame) possess.WallClick(liveRun, wallHover, world.SpotAt(wallHover).wet);
            if (mouse.rightButton.wasPressedThisFrame) wallRightPress = mp;
            if (mouse.rightButton.wasReleasedThisFrame && (mp - wallRightPress).sqrMagnitude < 36f)
            {   // on a node: remove it (a laid path's too); elsewhere: the last post back
                if (onNode && hoverList == possess.wallDraft) possess.WallRemoveAt(hoverNode);
                else if (onNode) { hoverList.RemoveAt(hoverNode); if (hoverList.Count < 2) possess.customPaths.Remove(hoverList); possess.wallVersion++; }
                else possess.WallUndo();
            }
        }

        Rect nestUIScreen;
        /// <summary>Standing in the nest: a little panel of what you can do from here (keys 1-3), and the food you eat.</summary>
        void NestGUI()
        {
            nestUIScreen = Rect.zero;
            if (liveRun == null || !possess.Active || !possess.AtNest(liveRun)) return;
            ref var k = ref liveRun.k;
            int me = possess.Slot;
            double food = 0; int gi = me * SimKernel.NG;
            for (int s = 0; s < (int)k.glob[5]; s++)
            {
                if (k.storeFood[s] <= 0.0) continue;
                if (SimPlanet.Dist3(k.storePos[s * 3], k.storePos[s * 3 + 1], k.storePos[s * 3 + 2], k.homeX, k.homeY, k.homeZ) > SimKernel.NEST_EAT_R - 1.0) continue;
                double cd = System.Math.Abs(k.storeCol[s * 3] - k.genes[gi + 12]) + System.Math.Abs(k.storeCol[s * 3 + 1] - k.genes[gi + 13]) + System.Math.Abs(k.storeCol[s * 3 + 2] - k.genes[gi + 14]);
                if (cd < SimKernel.KIN_CD) food += k.storeFood[s];
            }
            double en = k.energy[me], mx = k.stats[me * SimKernel.NS + 3];   // (its most energy)
            string eat = food < 0.5 ? "No food in your stores" : mx > 0 && en < SimKernel.NEST_EAT_FULL * mx ? $"Eating from your stores ({food:0} left)" : $"Fed · {food:0} food in your stores";
            // a small card: what you eat, how big your tribe is, and that Q opens the nest's ring (EvoPossession.NestPage)
            string tribeLine = possess.tribes.PlayerTribe ? $"Tribe {possess.TribePop} of {possess.TribeCap}" + (possess.outposts.Count > 0 ? $" · {possess.outposts.Count} outpost{(possess.outposts.Count == 1 ? "" : "s")}" : "") + " · " : "";
            float W = 420f, x0 = (Screen.width - W) * 0.5f, y0 = Screen.height - 150f;
            var panel = new Rect(x0, y0, W, 50f);
            EvoUI.Round(panel, new Color(0.05f, 0.06f, 0.09f, 0.5f), 12f);
            GUI.Label(new Rect(panel.x, y0 + 4f, W, 22f), eat, EvoUI.centreSmallLight);
            GUI.Label(new Rect(panel.x, y0 + 24f, W, 22f), tribeLine + "hold Q: paths, felling, torches, building", EvoUI.centreSmall);
        }

        /// <summary>Clicks on the nest panel or the wall view's buttons don't reach the world.</summary>
        bool PlanUIHasMouse()
        {
            if (Mouse.current == null) return false;
            var p = Mouse.current.position.ReadValue();
            var gp = new Vector2(p.x, Screen.height - p.y);
            return nestUIScreen.Contains(gp) || wallUIScreen.Contains(gp);
        }

        /// <summary>The wall view's hint and buttons (OnGUI).</summary>
        void WallGUI()
        {
            if (!wallView || !possess.Walling) { wallUIScreen = Rect.zero; return; }
            // the nodes: a ring at each point you set; the one under the pointer (or held) bigger and filled
            void Nodes(System.Collections.Generic.List<Vector3> l, Color c)
            {
                for (int q = 0; q < l.Count; q++)
                {
                    var sp = cam.WorldToScreenPoint(NodeWorld(l[q]));
                    if (sp.z <= 0f) continue;
                    bool hot = (l == dragList && q == dragIdx) || (l == hoverList && q == hoverNode);
                    float r = hot ? 13f : 9f;
                    var rr = new Rect(sp.x - r, Screen.height - sp.y - r, 2 * r, 2 * r);
                    EvoUI.Round(rr, new Color(0.05f, 0.06f, 0.09f, hot ? 0.75f : 0.45f), r);
                    EvoUI.Round(rr, new Color(c.r, c.g, c.b, 0.95f), r, hot ? 3f : 2f);
                }
            }
            Nodes(possess.wallDraft, possess.wallKind == EvoPossession.PlanTrees ? EvoUI.Coral : EvoUI.Sun);
            if (treeHoverOn)
            {   // the tree a click would pick: a ring round its foot
                var sp = cam.WorldToScreenPoint(NodeWorld(treeHover));
                if (sp.z > 0f) { float r = 22f; EvoUI.Round(new Rect(sp.x - r, Screen.height - sp.y - r, 2 * r, 2 * r), new Color(EvoUI.Coral.r, EvoUI.Coral.g, EvoUI.Coral.b, 0.8f), r, 2f); }
            }
            if (possess.wallKind == EvoPossession.PlanPath) foreach (var l in possess.customPaths) Nodes(l, EvoUI.Paper);
            string what = EvoPossession.PlanName(possess.wallKind);
            bool torch = possess.wallKind == EvoPossession.PlanTorch;
            float bw = 150f, bh = 46f, gap = 14f;
            float W = bw * 3 + gap * 2, x0 = (Screen.width - W) * 0.5f, y0 = Screen.height - bh - 34f;
            var strip = new Rect(x0 - 18f, y0 - 58f, W + 36f, bh + 58f + 18f);
            wallUIScreen = strip;
            EvoUI.Round(strip, new Color(0.05f, 0.06f, 0.09f, 0.55f), 16f);
            int n = possess.wallDraft.Count;
            float L = possess.WallDraftLength, max = EvoPossession.WallTotalMax(possess.wallKind);
            int left = EvoPossession.MaxTorches - possess.torches.Count - n;
            bool felling = possess.wallKind == EvoPossession.PlanTrees;
            string line = felling ? (wallHoverOn && wallHoverWhy != null ? wallHoverWhy : $"{n} picked to fell · click a tree or bush to pick it, again to let it be")
                        : torch ? (wallHoverOn && wallHoverWhy != null ? wallHoverWhy : $"{n} placed · {left} more you can place · click the ground for each, a torch to give it the colour")
                        : n == 0 ? $"Click the ground to set the first {(possess.wallKind == EvoPossession.PlanPath ? "point of your path" : "post of your " + what)}"
                        : possess.wallDraftClosed ? $"Closed · {L:0} m of fence · the last stretch is the gate"
                        : wallHoverOn && wallHoverWhy != null ? wallHoverWhy
                        : wallHoverOn && possess.WallClosing(wallHover) ? "Click to close the pen"
                        : $"{n} posts · {L:0} of {max:0} m" + (possess.wallKind == SimKernel.CAMP_PEN && n >= 3 ? " · click the first post to close" : "");
            GUI.Label(new Rect(strip.x, y0 - 50f, strip.width, 36f), line, EvoUI.centreSmallLight);
            bool penT = possess.wallKind == SimKernel.CAMP_PEN;
            if (torch || penT)
            {   // the flame's colour: new torches burn with it, a click on a torch gives it this colour. The pen: one colour
                // for all its small torches (on the corner and gate posts), or none (the first swatch)
                int off = penT ? 1 : 0, nc = EvoPossession.TorchColorNames.Length + off;
                float sw = 30f, sg = 10f, sx = (Screen.width - (nc * sw + (nc - 1) * sg)) * 0.5f, sy = strip.y - sw - 12f;
                var sr = new Rect(sx - 10f, sy - 6f, nc * sw + (nc - 1) * sg + 20f, sw + 12f);
                EvoUI.Round(sr, new Color(0.05f, 0.06f, 0.09f, 0.55f), 14f);
                wallUIScreen = new Rect(Mathf.Min(strip.x, sr.x), sr.y, Mathf.Max(strip.xMax, sr.xMax) - Mathf.Min(strip.x, sr.x), strip.yMax - sr.y);
                int pick = penT ? possess.penTorchPick : possess.torchColorPick;
                for (int si = 0; si < nc; si++)
                {
                    int ci = si - off;                                     // (-1: no torches)
                    var r = new Rect(sx + si * (sw + sg), sy, sw, sw);
                    if (ci < 0)
                    {
                        EvoUI.Round(r, new Color(0.16f, 0.17f, 0.2f, 0.95f), sw * 0.5f);
                        GUI.Label(r, "×", EvoUI.centreSmallLight);
                    }
                    else EvoUI.Round(r, EvoPossession.TorchSwatch(ci), sw * 0.5f);
                    if (ci == pick) EvoUI.Round(new Rect(r.x - 3f, r.y - 3f, sw + 6f, sw + 6f), EvoUI.Paper, sw * 0.5f + 3f, 2.5f);
                    if (r.Contains(Event.current.mousePosition) && Event.current.type == EventType.MouseDown)
                    {
                        if (penT) possess.penTorchPick = ci; else possess.torchColorPick = ci;
                        Event.current.Use();
                    }
                }
                if (new Rect(sx, sy, nc * (sw + sg), sw).Contains(Event.current.mousePosition))
                {
                    int hi = Mathf.Clamp((int)((Event.current.mousePosition.x - sx) / (sw + sg)), 0, nc - 1) - off;
                    string nm = hi < 0 ? "No torches" : EvoPossession.TorchColorNames[hi] + (penT ? " torches on the posts" : "");
                    GUI.Label(new Rect(sr.x - 60f, sr.y - 22f, sr.width + 120f, 20f), nm, EvoUI.centreSmallLight);
                }
            }
            if (EvoUI.Button(new Rect(x0, y0, bw, bh), "Undo", new Color(0.24f, 0.22f, 0.28f, 0.95f))) possess.WallUndo();
            if (EvoUI.Button(new Rect(x0 + bw + gap, y0, bw, bh), "Cancel", new Color(0.36f, 0.2f, 0.2f, 0.95f))) possess.WallCancel();
            var done = possess.WallCanComplete ? new Color(0.25f, 0.55f, 0.32f, 0.98f) : new Color(0.25f, 0.3f, 0.27f, 0.6f);
            if (EvoUI.Button(new Rect(x0 + 2 * (bw + gap), y0, bw, bh), "Complete", done)) possess.WallComplete(liveRun);
        }
    }
}
