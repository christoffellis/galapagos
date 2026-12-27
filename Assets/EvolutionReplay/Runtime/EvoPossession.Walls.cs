using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    public sealed partial class EvoPossession
    {
        // ------------------------------------------------------------ walls: the pen's fence and the windbreak, laid post by post
        // Picked from the build menu, a wall opens the village view (EvoReplayDirector.Town: the camera looks straight down,
        // WASD pans it, the wheel zooms): click the ground to set posts, the wall runs between them; click the first post again
        // to close a pen (its last stretch is the gate). Backspace or a right click takes the last post back, Esc gives up,
        // Enter or the Complete button builds it. The pen's posts go to the sim (SimKernel.wallAt): wild plant eaters can't
        // cross it, and the gate lets them in but not out. The windbreak shelters round its middle as before.

        // The same view lays your own paths (PlanPath: a line of points, smoothed into a curve, CustomPaths) and places
        // torches (PlanTorch: each click one torch, all lit on Complete), from the village view (EvoPossession.Town).
        public const int PlanPath = 100, PlanTorch = 101, PlanTrees = 102;
        /// <summary>Felling trees (PlanTrees): the plant slot of each tree picked (wallDraft holds where it stands), and
        /// where trees were felled (kept clear: SimRun.SetClearings, via EvoReplayDirector.CampClearings).</summary>
        public readonly List<int> treePick = new List<int>();
        public readonly List<Vector3> felled = new List<Vector3>();
        public const float TreeReach = 40f, TreeGrab = 2.5f;
        public static bool IsWall(Build b) => b == Build.Pen || b == Build.Windbreak;
        /// <summary>How far from home a wall's posts (a path's points, a torch) may go, the longest stretch between two, and
        /// the most wall (path) in all (m).</summary>
        public static float WallReach(int c) => c == SimKernel.CAMP_PEN ? 30f : c == PlanPath ? 40f : c == PlanTorch ? TorchRange : c == PlanTrees ? TreeReach : 12f;
        public const float WallSegMax = 10f, WallSegMin = 1f, WallCloseR = 1.5f;
        public static float WallTotalMax(int c) => c == SimKernel.CAMP_PEN ? 80f : c == PlanPath ? 90f : 20f;
        /// <summary>What's being laid, for the view's words.</summary>
        public static string PlanName(int c) => c == PlanPath ? "path" : c == PlanTorch ? "torches" : c == PlanTrees ? "trees" : c == SimKernel.CAMP_PEN ? "pen" : "windbreak";

        /// <summary>Your own paths (Unity space points, laid in the plan view), and the wood cleared from round the camp.</summary>
        public readonly List<List<Vector3>> customPaths = new List<List<Vector3>>();
        public readonly List<(Vector3 p, float r)> woodCleared = new List<(Vector3, float)>();

        /// <summary>The camp kind being walled now (-1: not in the wall view), its posts so far, and whether it's closed.</summary>
        public int wallKind = -1;
        public readonly List<Vector3> wallDraft = new List<Vector3>();
        /// <summary>Torches being placed: each one's colour (as wallDraft).</summary>
        public readonly List<int> wallDraftColor = new List<int>();
        public bool wallDraftClosed;
        public bool Walling => wallKind >= 0;
        /// <summary>Built walls by camp kind (null: none, or not a wall): posts in Unity space, and whether each is closed.</summary>
        public readonly List<Vector3>[] walls = new List<Vector3>[SimKernel.NCAMP];
        public readonly bool[] wallClosed = new bool[SimKernel.NCAMP];
        public bool Walled(int c) => walls[c] != null && walls[c].Count >= 2;
        /// <summary>A change counter for anything that reads the walls (drawing, clearings, paths).</summary>
        public int wallVersion;

        public void StartWall(int c)
        {
            CloseMenu();
            wallKind = c; wallDraft.Clear(); wallDraftColor.Clear(); wallDraftClosed = false; treePick.Clear();
            if (c == SimKernel.CAMP_PEN) penTorchPick = penTorch;
            if (c == PlanTrees) { notice = "Click the trees and bushes to fell; Complete fells them and clears the fallen wood"; return; }
            // what's built already comes in to be edited: its nodes drag, Complete puts it back as it now stands
            if (c == PlanTorch) { wallDraft.AddRange(torches); wallDraftColor.AddRange(torchColor); while (wallDraftColor.Count < wallDraft.Count) wallDraftColor.Add(0); }
            else if (c < SimKernel.NCAMP && Walled(c)) { wallDraft.AddRange(walls[c]); wallDraftClosed = wallClosed[c]; }
            if (wallDraft.Count > 0 && c != PlanTorch) { notice = $"Drag the nodes to move your {PlanName(c)}; click to add more"; return; }
            notice = c == SimKernel.CAMP_PEN ? "Click the ground to set fence posts. Click the first post again to close the pen; that stretch is its gate"
                   : c == PlanPath ? "Click the ground along where the path should go"
                   : c == PlanTorch ? "Click the ground where each torch should stand"
                   : "Click the ground to set the windbreak's line";
        }

        public float WallDraftLength
        {
            get
            {
                float L = 0f;
                for (int q = 1; q < wallDraft.Count; q++) L += (wallDraft[q] - wallDraft[q - 1]).magnitude;
                if (wallDraftClosed && wallDraft.Count > 2) L += (wallDraft[0] - wallDraft[wallDraft.Count - 1]).magnitude;
                return L;
            }
        }

        /// <summary>Why a post can't go at p (null: it can). wet: the ground there is water.</summary>
        public string WallWhyNot(SimRun run, Vector3 p, bool wet)
        {
            if (!Walling) return "";
            if (wallKind == PlanTrees) return TreeWhyNot(run, p);
            if (wallDraftClosed) return "The pen is closed";
            if (wallDraft.Count >= SimKernel.NWALL) return $"Max {SimKernel.NWALL} posts";
            ref var k = ref run.k;
            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            float dh = (p - home).magnitude;
            if (dh > WallReach(wallKind)) return "Too far from home";
            if (dh < 2.5f && wallKind != PlanPath) return "Too close to the nest";
            if (wet) return wallKind == PlanTorch ? "Too deep" : "Not in the water";
            if (wallKind == PlanTorch)
            {
                if (wallDraft.Count >= MaxTorches) return $"Max {MaxTorches} torches";
                foreach (var t in wallDraft) if ((t - p).magnitude < 2f) return "Too close to another torch";
                string near = Crowded(p, TorchSize, -1, true);   // (your torches are all in the draft)
                return near != null ? "Too close to " + near : null;
            }
            if (wallDraft.Count > 0)
            {
                float seg = (p - wallDraft[wallDraft.Count - 1]).magnitude;
                if (WallClosing(p)) return null;
                if (seg < WallSegMin) return wallKind == PlanPath ? "Too close to the last point" : "Too close to the last post";
                if (seg > WallSegMax) return wallKind == PlanPath ? "Too far from the last point" : "Too far from the last post";
                if (wallKind == PlanPath && PathThrough(run, wallDraft[wallDraft.Count - 1], p) is string on) return on;
                if (WallDraftLength + seg > WallTotalMax(wallKind)) return $"Max {WallTotalMax(wallKind):0} m";
            }
            return null;
        }

        /// <summary>A click at p would close the pen (back on its first post).</summary>
        public bool WallClosing(Vector3 p) => wallKind == SimKernel.CAMP_PEN && !wallDraftClosed && wallDraft.Count >= 3 && (p - wallDraft[0]).magnitude < WallCloseR;

        public void WallClick(SimRun run, Vector3 p, bool wet)
        {
            if (wallKind == PlanTrees) { TreeClick(run, p); return; }
            string no = WallWhyNot(run, p, wet);
            if (no != null) { notice = no; return; }
            if (WallClosing(p)) { wallDraftClosed = true; return; }
            wallDraft.Add(p);
            if (wallKind == PlanTorch) wallDraftColor.Add(torchColorPick);
        }

        public void WallUndo()
        {
            if (wallDraftClosed) wallDraftClosed = false;
            else if (wallDraft.Count > 0) { wallDraft.RemoveAt(wallDraft.Count - 1); if (wallDraftColor.Count > wallDraft.Count) wallDraftColor.RemoveAt(wallDraftColor.Count - 1); if (treePick.Count > wallDraft.Count) treePick.RemoveAt(treePick.Count - 1); }
        }

        public void WallCancel()
        {
            if (!Walling) return;
            notice = wallKind >= SimKernel.NCAMP ? "Left as it was" : $"No {BuildNames[wallKind + CampFirst].ToLower()} built";
            wallKind = -1; wallDraft.Clear(); wallDraftClosed = false;
        }

        public bool WallCanComplete => Walling && (wallKind == PlanTorch || wallKind == PlanTrees || wallDraft.Count >= 2 || (wallKind == PlanPath && wallDraft.Count == 0));

        /// <summary>A node dragged to p in the plan view: why it can't stay there (null: it can). Only where it is counts
        /// (in reach of home, dry ground), not the stretches either side.</summary>
        public string NodeWhyNot(SimRun run, Vector3 p, bool wet)
        {
            ref var k = ref run.k;
            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            float dh = (p - home).magnitude;
            if (dh > WallReach(wallKind)) return "Too far from home";
            if (dh < 2.5f && wallKind != PlanPath) return "Too close to the nest";
            return wet ? wallKind == PlanTorch ? "Too deep" : "Not in the water" : null;
        }

        /// <summary>Torch view: give torch q the colour picked.</summary>
        public void PaintTorch(int q)
        {
            if (wallKind != PlanTorch || q < 0 || q >= wallDraft.Count) return;
            while (wallDraftColor.Count < wallDraft.Count) wallDraftColor.Add(0);
            wallDraftColor[q] = torchColorPick;
        }

        /// <summary>Remove one node of the draft (a right click on it).</summary>
        public void WallRemoveAt(int q)
        {
            if (q < 0 || q >= wallDraft.Count) return;
            wallDraft.RemoveAt(q);
            if (q < treePick.Count) treePick.RemoveAt(q);
            if (q < wallDraftColor.Count) wallDraftColor.RemoveAt(q);
            if (wallDraft.Count < 3) wallDraftClosed = false;
        }

        public void WallComplete(SimRun run)
        {
            if (!WallCanComplete) { notice = wallKind == PlanTorch ? "Place a torch first" : "Needs 2 points"; return; }
            ref var k = ref run.k;
            int c = wallKind;
            if (c == PlanTrees)
            {   // fell the picked trees (still standing where they were picked), and clear the fallen wood round the camp
                if (guest) AskFell(run); else Fell(run, treePick, wallDraft);
                wallKind = -1; wallDraft.Clear(); treePick.Clear();
                return;
            }
            if (c == PlanTorch || c == PlanPath)
            {
                int n = wallDraft.Count;
                if (c == PlanTorch)
                {   // the torches as they now stand (the ones there before came in to the draft)
                    torches.Clear(); torchMadeAt.Clear(); torchColor.Clear(); k.torchN = 0;
                    for (int q = 0; q < wallDraft.Count; q++) BuildTorchAt(run, wallDraft[q], q < wallDraftColor.Count ? wallDraftColor[q] : 0);
                }
                else if (n >= 2) customPaths.Add(new List<Vector3>(wallDraft));
                wallKind = -1; wallDraft.Clear(); wallDraftColor.Clear(); wallDraftClosed = false; wallVersion++;
                notice = c == PlanTorch ? $"{n} torch{(n == 1 ? "" : "es")} standing" : n >= 2 ? "A path, worn in" : "Your paths are as you left them";
                return;
            }
            walls[c] = new List<Vector3>(wallDraft); wallClosed[c] = wallDraftClosed && wallDraft.Count >= 3;
            if (c == SimKernel.CAMP_PEN) penTorch = penTorchPick;
            wallKind = -1; wallDraft.Clear(); wallDraftClosed = false;
            var mid = Vector3.zero;
            foreach (var w in walls[c]) mid += w;
            mid /= walls[c].Count;
            mid = mid.normalized * walls[c][0].magnitude;
            bool moved = campOn[c];
            campOn[c] = true; campAt[c] = mid; campMadeAt[c] = Time.realtimeSinceStartup;
            var ms = EvoPlanet.ToSim(mid);
            k.campAt[c * 3] = ms.x; k.campAt[c * 3 + 1] = ms.y; k.campAt[c * 3 + 2] = ms.z;
            k.campMask |= 1 << c;
            int gi = slot * SimKernel.NG;
            k.campColR = k.genes[gi + 12]; k.campColG = k.genes[gi + 13]; k.campColB = k.genes[gi + 14];
            if (c == SimKernel.CAMP_PEN) PenToSim(ref k);
            wallVersion++;
            notice = c == SimKernel.CAMP_PEN
                ? (wallClosed[c] ? "A pen: plant eaters that come in by the gate stay in" : "A fence: plant eaters can't get past it")
                : (moved ? "Your windbreak is here now" : CampMade[c]);
        }

        void Fell(SimRun run, List<int> trees, List<Vector3> at)
        {
            ref var k = ref run.k; int n = 0;
            for (int q = 0; q < trees.Count; q++)
            {
                int b = trees[q];
                if (b < 0 || b >= k.nb || k.bfallow[b] != 0) continue;
                k.bvig[b] = 0.0; k.berries[b] = 0.0; k.bfallow[b] = 1;
                felled.Add(at[q]); n++;
            }
            ClearWood(run);
            wallVersion++;
            notice = n > 0 ? $"{n} {(n == 1 ? "tree" : "trees")} felled" : "Fallen wood cleared";
        }

        void PenToSim(ref SimKernel k)
        {
            int c = SimKernel.CAMP_PEN;
            if (!Walled(c) || !campOn[c]) { k.wallN = 0; k.wallGate1 = 0; return; }
            var w = walls[c];
            for (int q = 0; q < w.Count; q++)
            {
                var s = EvoPlanet.ToSim(w[q]);
                k.campPts[SimKernel.WALL_AT + q * 3] = s.x; k.campPts[SimKernel.WALL_AT + q * 3 + 1] = s.y; k.campPts[SimKernel.WALL_AT + q * 3 + 2] = s.z;
            }
            k.wallN = w.Count; k.wallGate1 = wallClosed[c] ? w.Count : 0;
        }

        /// <summary>Points along a built wall every `step` m (posts included): for clearings and cover.</summary>
        public IEnumerable<Vector3> WallSamples(int c, float step)
        {
            if (!Walled(c)) yield break;
            var w = walls[c]; int segs = wallClosed[c] ? w.Count : w.Count - 1;
            for (int s = 0; s < segs; s++)
            {
                Vector3 a = w[s], b = w[(s + 1) % w.Count];
                int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / step));
                for (int i = 0; i < n; i++) yield return Vector3.Lerp(a, b, i / (float)n);
            }
            if (!wallClosed[c]) yield return w[w.Count - 1];
        }

        /// <summary>The wall's way in (the gate's middle, closed; else the point on it nearest `from`).</summary>
        public Vector3 WallEntry(int c, Vector3 from)
        {
            var w = walls[c];
            if (wallClosed[c]) return (w[w.Count - 1] + w[0]) * 0.5f;
            Vector3 best = w[0]; float bd = float.MaxValue;
            for (int s = 0; s + 1 < w.Count; s++)
            {
                Vector3 a = w[s], ab = w[s + 1] - a;
                float t = Mathf.Clamp01(Vector3.Dot(from - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                var q = a + ab * t; float d = (q - from).sqrMagnitude;
                if (d < bd) { bd = d; best = q; }
            }
            return best;
        }

        /// <summary>Clear the fallen wood (logs, branches, twigs) from round the camp (out to the home's reach).</summary>
        public void ClearWood(SimRun run)
        {
            ref var k = ref run.k;
            if (!k.homeOn) return;
            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            float r = 16f + 3f * HomeStageNow;
            foreach (var w in woodCleared) if ((w.p - home).magnitude < 1f && w.r >= r) { notice = "No fallen wood"; return; }
            woodCleared.Add((home, r)); wallVersion++;
            notice = "Fallen wood cleared";
        }

        /// <summary>Your home's stage now (0..3), as the journal keeps it.</summary>
        int HomeStageNow => journal?.current != null ? Mathf.Clamp(journal.current.stage, 0, 3) : 0;

        /// <summary>Standing in the nest: within NestAt of the home's middle (with a home, nothing else open).</summary>
        public const float NestAt = 3f;
        public bool AtNest(SimRun run)
        {
            if (run == null || slot < 0 || Planning || Walling || menuOpen) return false;
            ref var k = ref run.k;
            return k.homeOn && SimPlanet.Dist3(k.pos[slot * 3], k.pos[slot * 3 + 1], k.pos[slot * 3 + 2], k.homeX, k.homeY, k.homeZ) < NestAt;
        }
        /// <summary>The nest's pop-up actions: 0 edit the village from above (EvoPossession.Town: move and turn buildings, paths,
        /// torches, pen, windbreak, felling), 1 the craft table (needs the tribe to have fire).</summary>
        public static readonly string[] NestActions = { "Edit village", "Crafting" };
        public const int NestEdit = 0, NestCraft = 1;
        public bool NestActionOk(int a) => a != NestCraft || TribeFire;

        public void NestAction(SimRun run, int a)
        {
            if (!AtNest(run)) return;
            if (!NestActionOk(a)) { notice = "Learn fire first: hold a stick to flames"; return; }
            if (a == NestCraft) StartCraft(run);
            else OpenTown(run);
        }

        /// <summary>The land plant nearest p (Unity space) within TreeGrab: its slot and where it stands; false if none.</summary>
        public bool TreeAt(SimRun run, Vector3 p, out int best, out Vector3 at)
        {
            ref var k = ref run.k;
            var s = EvoPlanet.ToSim(p);
            best = -1; at = p; double bd = TreeGrab;
            for (int b = 0; b < k.nb; b++)
            {
                if (k.bfallow[b] != 0 || k.bkind[b] == SimTables.K_KELP) continue;
                double d = SimPlanet.Dist3(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], s.x, s.y, s.z);
                if (d < bd) { bd = d; best = b; }
            }
            if (best < 0) return false;
            at = EvoPlanet.ToUnity(new Vector3((float)k.bpos[best * 3], (float)k.bpos[best * 3 + 1], (float)k.bpos[best * 3 + 2]));
            return true;
        }

        string TreeWhyNot(SimRun run, Vector3 p)
        {
            ref var k = ref run.k;
            if (!TreeAt(run, p, out _, out var at)) return "No tree or bush here";
            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            return (at - home).magnitude > TreeReach ? $"Only within {TreeReach:0} m of your home" : null;
        }

        /// <summary>A click in the felling view: picks the tree there, or (picked already) lets it be.</summary>
        /// <summary>Pick (or let be) plant b, as the felling view found it under the pointer.</summary>
        public void TreeToggle(SimRun run, int b)
        {
            ref var k = ref run.k;
            if (b < 0 || b >= k.nb || k.bfallow[b] != 0) return;
            int had = treePick.IndexOf(b);
            if (had >= 0) { WallRemoveAt(had); return; }
            var at = EvoPlanet.ToUnity(new Vector3((float)k.bpos[b * 3], (float)k.bpos[b * 3 + 1], (float)k.bpos[b * 3 + 2]));
            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            if ((at - home).magnitude > TreeReach) { notice = "Too far from home"; return; }
            if (townLand != null && !townLand(at)) { notice = "Outside your land"; return; }
            treePick.Add(b); wallDraft.Add(at);
        }

        void TreeClick(SimRun run, Vector3 p)
        {
            string no = TreeWhyNot(run, p);
            if (no != null) { notice = no; return; }
            TreeAt(run, p, out int b, out var at);
            int had = treePick.IndexOf(b);
            if (had >= 0) { WallRemoveAt(had); return; }
            treePick.Add(b); wallDraft.Add(at);
        }

        /// <summary>The wall view's keys: Enter builds, Backspace takes a post back, Esc gives up.</summary>
        void WallKeys(SimRun run, Keyboard kb)
        {
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) WallComplete(run);
            else if (kb.backspaceKey.wasPressedThisFrame) WallUndo();
            else if (kb.escapeKey.wasPressedThisFrame) WallCancel();
        }

        /// <summary>The home moved far: walls left behind go (CampFollowsHome turns the kind off); the pen's leave the sim.</summary>
        void WallsFollowHome(SimRun run)
        {
            for (int c = 0; c < SimKernel.NCAMP; c++)
                if (walls[c] != null && !campOn[c]) { walls[c] = null; wallVersion++; }
            PenToSim(ref run.k);
        }
    }
}
