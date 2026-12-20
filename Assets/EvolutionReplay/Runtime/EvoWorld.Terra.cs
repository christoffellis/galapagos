using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Planet: the ground redrawn where the player reshaped the land (SimRun.Terra, EvoReplayDirector.Terra), at
    /// once and in place: the grid corners there are worked out again from the new elevation (as a full build would, with
    /// the water as it was built) and the mesh rows round them patched, as the pads do (EvoWorld.Pads). Their colours wait
    /// for the next full rebuild, which follows when the sim has worked the water out again for the new land.</summary>
    public sealed partial class EvoWorld
    {
        readonly HashSet<int> reshapeCorners = new HashSet<int>();

        /// <summary>The land has changed within these spheres (x, y, z: a point on the planet, Unity space; w: radius):
        /// redraw the ground there now (data.elevation already holds the new heights).</summary>
        public void Reshape(List<Vector4> spheres)
        {
            if (!Planet || terrainV0 == null || gridBase == null || spheres.Count == 0) return;
            reshapeCorners.Clear();
            foreach (var s in spheres)
                CornersNear(((Vector3)s).normalized * BaseR, s.w + 3.5f, reshapeCorners);
            if (reshapeCorners.Count == 0) return;
            if (gridOld == null || gridOld.Length != grid.Length) gridOld = new float[grid.Length];
            System.Array.Copy(grid, gridOld, grid.Length);
            foreach (int k in reshapeCorners)
            {
                float h = CornerHeight(cornerDirs[k], builtSd, builtSurf, builtStill, builtRivers);
                gridBase[k] = h; grid[k] = h;
                SmMark(k / (PS * PS), (k / PS) % PS, k % PS);
            }
            PatchMesh(reshapeCorners, gridOld);
            smDirty = true;
            if (padsOn.Count > 0)
            {   // the pads stand on the new ground: level them again (from gridBase)
                var want = new List<Pad>(padsOn);
                padsOn.Clear(); padsH.Clear();
                Level(want);
            }
            if (smDirty) BakeGroundNormals();
            groundVersion++;
            foreach (var s in spheres) cover?.InvalidateNear((Vector3)s, s.w + 6f);
            fire?.GroundMoved();
        }
    }
}
