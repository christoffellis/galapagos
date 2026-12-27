using UnityEngine;

namespace EvolutionReplay
{
    public partial class EvoReplayDirector
    {
        // ------------------------------------------------------------ the craft table (EvoPossession.Craft, EvoCraftTable)
        // "Crafting" on the nest's Q page: the camera closes in over the nest (CraftZoom seconds), then cuts to the table,
        // a separate top-down scene with its own camera. Leaving (Esc, the button) cuts straight back.
        EvoCraftTable craftTable;
        /// <summary>0 not crafting, 1 closing in over the nest, 2 at the table.</summary>
        int craftPhase;
        float craftT, craftSavedPitch, craftSavedDist; int craftSavedFollow, craftSavedMask;
        const float CraftZoom = 0.7f;

        /// <summary>Each frame, after the camera's flags are set: in and out of the table, and its input.</summary>
        void CraftFrame()
        {
            bool on = liveRun != null && possess.Active && possess.Crafting && liveView && !NoGraphicsNow;
            if (!on)
            {
                if (possess.Crafting && (liveRun == null || !possess.Active)) possess.StopCraft();
                if (craftPhase != 0) CraftLeave();
                return;
            }
            if (craftPhase == 0)
            {
                craftPhase = 1; craftT = 0f;
                craftSavedPitch = rig.pitch; craftSavedDist = rig.distance; craftSavedFollow = rig.followId;
                ref var k = ref liveRun.k;
                rig.followId = -1; rig.cinematic = false;
                var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
                rig.target = home.normalized * (data.planet.R + world.WaterOrGroundP(home));
                rig.pitch = 78f; rig.distance = 4f;     // the rig eases in toward these
            }
            rig.possessed = false;                      // (the keys and clicks are the table's)
            rig.toolMouse = true;
            craftT += Time.unscaledDeltaTime;
            if (craftPhase == 1 && craftT >= CraftZoom)
            {
                if (craftTable == null) craftTable = new EvoCraftTable(world.parts, vertexLitShader, flameShader) { sun = lighting.sun, moon = lighting.moon };
                craftTable.Enter(possess.craft);
                craftSavedMask = cam.cullingMask;
                cam.cullingMask = 0;                    // the world isn't seen while the table covers it
                craftPhase = 2;
            }
            if (craftPhase == 2)
            {
                craftTable.Frame(Time.unscaledDeltaTime);
                if (craftTable.wantsClose) possess.StopCraft();
            }
        }

        void CraftLeave()
        {
            if (craftPhase == 2 && craftTable != null)
            {
                int found = craftTable.foundNow;
                craftTable.Exit();
                cam.cullingMask = craftSavedMask;
                if (found > 0) possess.notice = found == 1 ? "Your tribe found something new at the nest" : $"Your tribe found {found} new things at the nest";
            }
            rig.pitch = craftSavedPitch; rig.distance = craftSavedDist;
            rig.followId = craftSavedFollow >= 0 ? craftSavedFollow : possess.id;
            craftPhase = 0;
        }

        /// <summary>At the table: its overlay instead of the game's HUD (OnGUI). True if it drew.</summary>
        bool CraftGUI()
        {
            if (craftPhase != 2 || craftTable == null || !craftTable.Open) return false;
            craftTable.DrawGUI();
            return true;
        }

        void DisposeCraft() { craftTable?.Dispose(); craftTable = null; }
    }
}
