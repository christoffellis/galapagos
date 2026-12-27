using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    public partial class EvoReplayDirector
    {
        // ------------------------------------------------------------ the village view's points and trees (EvoReplayDirector.Town), the nest's card
        // the nodes: every point you set (the draft's, and with the path tool your laid paths' too) is a handle. Press on one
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
                if (!OnMyLand(pu)) continue;                     // (only your own trees)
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
        /// <summary>Where the pointer meets the ground in the village view, whether a post can go there, and why not.</summary>
        public bool wallHoverOn; public Vector3 wallHover; public string wallHoverWhy;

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
            GUI.Label(new Rect(panel.x, y0 + 24f, W, 22f), tribeLine + "Hold Q for the menu", EvoUI.centreSmall);
        }

        /// <summary>Clicks on the nest panel or the village view's panel don't reach the world.</summary>
        bool PlanUIHasMouse()
        {
            if (Mouse.current == null) return false;
            var p = Mouse.current.position.ReadValue();
            var gp = new Vector2(p.x, Screen.height - p.y);
            return nestUIScreen.Contains(gp) || (townView && townPanel.Contains(gp));
        }
    }
}
