using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Point and click: a click on the ground sends the animal there (Shift or a double click: running). It turns
    /// toward the spot and walks, slowing to turn and as it arrives; any steering key takes back control. A marker stands
    /// where you clicked: a ring that pops onto the ground and an arrow bobbing over it, gone with a shrink on arrival.</summary>
    public sealed partial class EvoPossession
    {
        Vector3? moveTo;                       // Unity space, on the ground or water
        bool moveRun;
        float moveBest, moveStuckT;            // closest it has got, and how long it hasn't got closer
        Vector3 markerAt; float markerT = -1f, markerGone = -1f;   // seconds since the click; since it ended (-1: not ending)

        /// <summary>Where it is walking to, if it is.</summary>
        public Vector3? MoveTarget => moveTo;

        /// <summary>Stills: show the marker here without anyone taken over.</summary>
        public void PreviewMarker(Vector3 groundU, float age) { markerAt = groundU; markerT = age; markerGone = -1f; previewing = true; }
        bool previewing;

        public void MoveTo(Vector3 groundU, bool run, bool marker = true)
        {
            if (!Active) return;
            moveTo = groundU; moveRun = run;
            moveBest = float.MaxValue; moveStuckT = 0f;
            if (marker) { markerAt = groundU; markerT = 0f; markerGone = -1f; }
            else { markerT = -1f; markerGone = -1f; }
        }

        void EndMove() { if (moveTo.HasValue && markerT >= 0f) markerGone = 0f; moveTo = null; }
        public void CancelMove() => EndMove();

        /// <summary>Put the animal you control at this point of the sim's sphere, heading toward `toward` (both sim space).
        /// Call only between ticks.</summary>
        public void Place(SimRun run, Vector3 at, Vector3 toward)
        {
            if (!AliveIn(run)) return;
            ref var k = ref run.k;
            int o = slot * 3;
            double R = System.Math.Sqrt(k.pos[o] * k.pos[o] + k.pos[o + 1] * k.pos[o + 1] + k.pos[o + 2] * k.pos[o + 2]);
            var n = at.normalized;
            k.pos[o] = n.x * R; k.pos[o + 1] = n.y * R; k.pos[o + 2] = n.z * R;
            var f = Vector3.ProjectOnPlane(toward - at, n).normalized;
            k.hdir[o] = f.x; k.hdir[o + 1] = f.y; k.hdir[o + 2] = f.z;
            k.last_spd[slot] = 0.0;
            curTurn = curSpeed = 0;
            BeforeTick(run);                         // drawn from here, not slid over from where it was
        }


        /// <summary>The click target as steering: turn toward it, walk (or run), slow to turn and near the end. False when
        /// there's nowhere to go (then the keys are read as usual).</summary>
        bool SteerToTarget(in SimKernel k, float dt, out double turn, out double speed)
        {
            turn = 0; speed = 0;
            if (!moveTo.HasValue) return false;
            var tS = EvoPlanet.ToSim(moveTo.Value);
            int o = slot * 3;
            double px = k.pos[o], py = k.pos[o + 1], pz = k.pos[o + 2];
            double R = System.Math.Sqrt(px * px + py * py + pz * pz);
            double nx = px / R, ny = py / R, nz = pz / R;
            double fx = k.hdir[o], fy = k.hdir[o + 1], fz = k.hdir[o + 2];
            double lx = ny * fz - nz * fy, ly = nz * fx - nx * fz, lz = nx * fy - ny * fx;   // left, as SimPlanet.TurnDir turns
            double tl = System.Math.Sqrt((double)tS.x * tS.x + (double)tS.y * tS.y + (double)tS.z * tS.z);
            double dx = tS.x / tl * R - px, dy = tS.y / tl * R - py, dz = tS.z / tl * R - pz;   // on the sim's sphere
            double along = dx * fx + dy * fy + dz * fz, side = dx * lx + dy * ly + dz * lz;
            float dist = (float)System.Math.Sqrt(along * along + side * side);
            float arrive = (float)k.stats[slot * SimKernel.NS + 4] * 0.5f + 0.6f;
            if (dist < arrive) { EndMove(); return false; }
            // can't get there (a cliff, deep water, a thicket): no closer for a few seconds, give up
            if (dist < moveBest - 0.25f) { moveBest = dist; moveStuckT = 0f; }
            else if (!paused && (moveStuckT += dt) > 4f) { EndMove(); notice = "Can't get there"; return false; }
            double ang = System.Math.Atan2(side, along);                  // > 0: the spot is to the left
            turn = System.Math.Max(-Turn, System.Math.Min(Turn, ang * 1.8));
            double a = System.Math.Abs(ang);
            float slow = a > 1.4 ? 0.15f : a > 0.7 ? 0.5f : 1f;           // mostly turn on the spot first
            slow *= Mathf.Clamp(dist / 2.5f, 0.45f, 1f);                  // ease in
            speed = (wantFly ? (moveRun ? 1.0 : 0.3) : moveRun ? Run : Walk) * slow;   // flying: as W / Shift+W fly
            return true;
        }

        // ------------------------------------------------------------ the marker
        static Mesh ringMesh, arrowMesh;
        static readonly List<Matrix4x4> one = new List<Matrix4x4>(1);
        RenderParams markerRp; Material markerMat;

        static void BuildMarker()
        {
            var rng = new System.Random(3);
            var ball = Prim.Icosphere(1).Smooth();
            var cone = Prim.Cone(6).Smooth();
            var mb = new EvoWorld.MeshBuilder { glow = 0.7f };
            const int Beads = 14;
            for (int i = 0; i < Beads; i++)
            {
                float a = i / (float)Beads * Mathf.PI * 2f;
                mb.Add(ball, Matrix4x4.TRS(new Vector3(Mathf.Cos(a), 0.02f, Mathf.Sin(a)) * 0.42f, Quaternion.Euler(0, -a * Mathf.Rad2Deg, 0),
                                           new Vector3(0.07f, 0.035f, 0.13f)), EvoPalette.Get(42), rng, 0f);
            }
            mb.glow = 0.4f;
            mb.Add(ball, Matrix4x4.TRS(new Vector3(0, 0.01f, 0), Quaternion.identity, new Vector3(0.12f, 0.02f, 0.12f)), EvoPalette.Get(43), rng, 0f);
            ringMesh = mb.ToMesh("Evo Move Ring");
            mb = new EvoWorld.MeshBuilder { glow = 0.55f };
            mb.Add(cone, Matrix4x4.TRS(new Vector3(0, 0.36f, 0), Quaternion.Euler(180f, 0, 0), new Vector3(0.14f, 0.32f, 0.14f)), EvoPalette.Get(18), rng, 0f);   // tip down
            mb.Add(ball, Matrix4x4.TRS(new Vector3(0, 0.37f, 0), Quaternion.identity, new Vector3(0.14f, 0.05f, 0.14f)), EvoPalette.Get(23), rng, 0f);
            arrowMesh = mb.ToMesh("Evo Move Arrow");
        }

        /// <summary>Draw the click marker (call every frame; mat: an instancing vertex-lit material).</summary>
        public void DrawMarker(Material mat, Vector3 camPos, float dt)
        {
            if (markerT < 0f) return;
            if (!Active && !previewing) { moveTo = null; markerT = -1f; return; }
            if (ringMesh == null) BuildMarker();
            if (markerMat != mat)
            {
                markerMat = mat;
                markerRp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            }
            if (!previewing) markerT += dt;
            float k = 1f;
            if (markerGone >= 0f) { markerGone += dt; k = 1f - Mathf.SmoothStep(0f, 1f, markerGone / 0.35f); if (k <= 0f) { markerT = -1f; return; } }
            float size = Mathf.Clamp((camPos - markerAt).magnitude * 0.06f, 0.8f, 2.6f) * k;
            float pop = 1f + 0.6f * Mathf.Exp(-markerT * 7f) * Mathf.Cos(markerT * 18f);     // lands with a little spring
            var up = markerAt.normalized;
            var rot = EvoPlanet.FrameRotation(markerAt) * Quaternion.Euler(0, markerT * 40f, 0);
            one.Clear(); one.Add(Matrix4x4.TRS(markerAt + up * 0.02f, rot, Vector3.one * size * pop));
            Graphics.RenderMeshInstanced(markerRp, ringMesh, 0, one);
            float bob = 0.35f + 0.12f * Mathf.Sin(markerT * 5f) + 1.2f * Mathf.Exp(-markerT * 6f);   // drops in, then bobs
            one.Clear(); one.Add(Matrix4x4.TRS(markerAt + up * bob * size, rot, Vector3.one * size));
            Graphics.RenderMeshInstanced(markerRp, arrowMesh, 0, one);
        }
    }
}
