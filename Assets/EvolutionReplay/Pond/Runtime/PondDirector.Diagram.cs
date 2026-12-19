using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace EvolutionReplay.Pond
{
    /// <summary>The diagram view (PondDiagram): M swaps the 3D pool for a flat top-down explainer and back, in the sandbox
    /// and the game alike (the sim and the player's steering carry on underneath). 1-4 toggle its overlays. The camera's
    /// own settings are kept and given back on the way out.</summary>
    public sealed partial class PondDirector
    {
        PondDiagram diagram;
        int playSpeed = OneX;                                   // the game's speed while in the diagram (Speeds index)
        bool diagramOn;
        public bool DiagramOn => diagramOn;
        public PondDiagram Diagram => diagram;
        public bool IsSurvival => survival;

        struct CamState
        {
            public bool ortho, post, tilt, fog; public float size, near, far;
            public CameraClearFlags clear; public Color bg; public Vector3 pos; public Quaternion rot;
        }
        CamState saved;

        public void SetDiagram(bool on)
        {
            if (on == diagramOn || (on && (diagram == null || !diagram.Available))) return;
            diagramOn = on;
            var data = cam.GetUniversalAdditionalCameraData();
            if (on)
            {
                saved = new CamState
                {
                    ortho = cam.orthographic, size = cam.orthographicSize, near = cam.nearClipPlane, far = cam.farClipPlane,
                    clear = cam.clearFlags, bg = cam.backgroundColor, pos = cam.transform.position, rot = cam.transform.rotation,
                    post = data != null && data.renderPostProcessing, tilt = tilt != null && tilt.enabled, fog = RenderSettings.fog,
                };
                if (data != null) data.renderPostProcessing = false;
                if (tilt != null) tilt.enabled = false;
                RenderSettings.fog = false;
                Shader.SetGlobalVector(PondCausId, Vector4.zero);
            }
            else
            {
                cam.orthographic = saved.ortho; cam.orthographicSize = saved.size;
                cam.nearClipPlane = saved.near; cam.farClipPlane = saved.far;
                cam.clearFlags = saved.clear; cam.backgroundColor = saved.bg;
                cam.transform.SetPositionAndRotation(saved.pos, saved.rot);
                if (data != null) data.renderPostProcessing = saved.post;
                if (tilt != null) tilt.enabled = saved.tilt;
                RenderSettings.fog = saved.fog;
            }
        }
        static readonly int PondCausId = Shader.PropertyToID("_EvoPondCaus");

        /// <summary>M (not in the studio) and, in the diagram, 1-4 for the overlays.</summary>
        void DiagramKeys(Keyboard kb)
        {
            if (studio && diagramOn) SetDiagram(false);
            if (kb == null || studio) return;
            if (kb.mKey.wasPressedThisFrame) SetDiagram(!diagramOn);
            if (!diagramOn) return;
            if (kb.digit1Key.wasPressedThisFrame) diagram.senses = !diagram.senses;
            if (kb.digit2Key.wasPressedThisFrame) diagram.current = !diagram.current;
            if (kb.digit3Key.wasPressedThisFrame) diagram.sediment = !diagram.sediment;
            if (kb.digit4Key.wasPressedThisFrame) diagram.trails = !diagram.trails;
            if (kb.digit5Key.wasPressedThisFrame) diagram.inset = !diagram.inset;
            if (kb.digit6Key.wasPressedThisFrame) diagram.graph = !diagram.graph;
            if (survival)
            {   // the game runs at 1x outside the diagram; here time can be paused and sped up (the sandbox's keys do it there)
                if (kb.spaceKey.wasPressedThisFrame) playSpeed = playSpeed == 0 ? OneX : 0;
                if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) playSpeed = Mathf.Min(Speeds.Length - 1, playSpeed + 1);
                if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) playSpeed = Mathf.Max(0, playSpeed - 1);
            }
        }

        /// <summary>A click in the diagram picks whose senses to show (the nearest creature under it); off a creature, back to
        /// the default (the player, or the busiest hunter).</summary>
        void DiagramPick(Mouse mouse)
        {
            if (mouse == null) return;
            if (diagram.dragTick >= 0)
            {   // dragging a diet threshold: the rule changes live
                if (mouse.leftButton.isPressed) diagram.DragTick(cam, mouse.position.ReadValue()); else diagram.dragTick = -1;
                return;
            }
            if (!mouse.leftButton.wasPressedThisFrame || (survival && !CursorFree)) return;
            int act = diagram.Hit(cam, mouse.position.ReadValue());
            if (act >= 400 && act < 500) { diagram.dragTick = act - 400; return; }
            if (act >= 1000) { int id = act - 1000; if (!diagram.hiddenSpecies.Remove(id)) diagram.hiddenSpecies.Add(id); return; }
            if (act >= 300) { diagram.show[act - 300] = !diagram.show[act - 300]; return; }
            if (act >= 100) { if (survival) playSpeed = act - 100; else speedIndex = act - 100; return; }
            switch (act)
            {
                case 0: diagram.senses = !diagram.senses; return;
                case 1: diagram.current = !diagram.current; return;
                case 2: diagram.sediment = !diagram.sediment; return;
                case 3: diagram.trails = !diagram.trails; return;
                case 4: diagram.inset = !diagram.inset; return;
                case 5: diagram.graph = !diagram.graph; return;
            }
            var p = diagram.ScreenToPool(cam, mouse.position.ReadValue());
            Creature best = null; float bd = float.MaxValue;
            foreach (var c in sim.creatures)
            {
                float dx = c.pos.x - p.x, dz = c.pos.z - p.y, d = dx * dx + dz * dz;
                float r = Mathf.Max(0.12f, c.len * diagram.glyphScale);
                if (d < r * r && d < bd) { bd = d; best = c; }
            }
            diagram.focusId = best != null ? best.id : -1;
            if (!survival) { if (best != null) Select(best); else { selectedId = -1; selected = null; } }
        }
    }
}
