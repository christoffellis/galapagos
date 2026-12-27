using System;
using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay.Online
{
    /// <summary>The "Your worlds" dialog: save this world, open or delete a saved one (EvoReplayDirector.Save).</summary>
    public sealed partial class EvoOnlineUI
    {
        public Func<string, string> onSaveWorld;         // a name; returns why not
        public Func<SaveInfo, string> onOpenWorld, onDeleteWorld;
        public Func<List<SaveInfo>> worlds;
        public string worldsError;
        List<SaveInfo> worldList = new List<SaveInfo>();
        bool worldCanSave; string worldName = "";
        SaveInfo worldAsk; int worldAskFor; float worldAskUntil;      // a second click does it: 1 delete, 2 open, 3 save over
        Vector2 worldScroll;

        public void OpenWorlds(bool canSave, string name)
        {
            mode = Mode.Worlds; busy = false; worldsError = null; worldCanSave = canSave; worldName = name ?? ""; worldAsk = null; worldAskFor = 0; worldScroll = Vector2.zero;
            WorldsChanged();
            pendingFocus = canSave ? "worldName" : null;
        }

        public void WorldsChanged() => worldList = worlds?.Invoke() ?? new List<SaveInfo>();

        bool Sure(SaveInfo i, int what)
        {
            if (worldAsk == i && worldAskFor == what && Time.realtimeSinceStartup < worldAskUntil) { worldAsk = null; worldAskFor = 0; return true; }
            worldAsk = i; worldAskFor = what; worldAskUntil = Time.realtimeSinceStartup + 4f; return false;
        }
        bool Asking(SaveInfo i, int what) => worldAsk == i && worldAskFor == what && Time.realtimeSinceStartup < worldAskUntil;

        void WorldsWin(Rect r)
        {
            float x = 32f, w = r.width - 64f, y = 26f;
            CloseButton(r, Close);
            GUI.Label(new Rect(x, y, w - 40f, 30f), "Your worlds", sTitle); y += 46f;
            if (worldCanSave)
            {
                GUI.Label(new Rect(x, y, w, 18f), "SAVE THIS WORLD AS", sLabel); y += 20f;
                worldName = Field("worldName", new Rect(x, y, w - 132f, 40f), worldName, 40, false, "A name for it");
                string n = worldName.Trim();
                var same = worldList.Find(q => string.Equals(q.name, n, StringComparison.OrdinalIgnoreCase));
                GUI.enabled = n.Length > 0;
                if (EvoUI.Button(new Rect(x + w - 120f, y, 120f, 40f), same != null && Asking(same, 3) ? "Replace it?" : "Save", EvoUI.Teal) || (submit && n.Length > 0))
                    if (same == null || Sure(same, 3))
                    {
                        worldsError = onSaveWorld?.Invoke(n);
                        if (worldsError == null) { GUI.enabled = true; Close(); return; }
                    }
                GUI.enabled = true; y += 52f;
            }
            if (worldsError != null) { GUI.Label(new Rect(x, y, w, 36f), worldsError, sError); y += 38f; }
            var area = new Rect(x, y, w, r.height - y - 24f);
            if (worldList.Count == 0) { GUI.Label(area, "No saved worlds yet", new GUIStyle(EvoUI.body) { alignment = TextAnchor.MiddleCenter }); return; }
            const float rowH = 64f; float ch = worldList.Count * rowH; bool bar = ch > area.height; float rw = w - (bar ? 18f : 0f);
            worldScroll = GUI.BeginScrollView(area, worldScroll, new Rect(0, 0, rw, ch), false, false, GUIStyle.none, bar ? GUI.skin.verticalScrollbar : GUIStyle.none);
            SaveInfo open = null, drop = null;
            for (int q = 0; q < worldList.Count; q++)
            {
                var i = worldList[q]; float ry = q * rowH; bool ok = i.animals >= 0;
                EvoUI.Round(new Rect(0, ry, rw, rowH - 8f), new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, 0.05f), 12f);
                GUI.Label(new Rect(14f, ry + 7f, rw - 214f, 22f), i.name, sRowName);
                string who = i.species.Length > 0 ? $"{i.stage} of the {i.species}  ·  " : i.stage.Length > 0 ? i.stage + "  ·  " : "";
                GUI.Label(new Rect(14f, ry + 30f, rw - 214f, 20f), ok ? $"{who}{i.animals:N0} animals  ·  {i.When:d MMM, HH:mm}  ·  {i.bytes / 1048576f:0.0} MB" : i.stage, EvoUI.small);
                if (LinkButton(new Rect(rw - 196f, ry + 16f, 84f, 24f), Asking(i, 1) ? "Really?" : "Delete", TextAnchor.MiddleRight) && Sure(i, 1)) drop = i;
                if (ok && EvoUI.Button(new Rect(rw - 102f, ry + 11f, 90f, 34f), Asking(i, 2) ? "Leave this?" : "Open", EvoUI.Ink, EvoUI.centreSmallLight) && (!worldCanSave || Sure(i, 2))) open = i;
            }
            GUI.EndScrollView();
            if (drop != null) { worldsError = onDeleteWorld?.Invoke(drop); WorldsChanged(); }
            if (open != null) worldsError = onOpenWorld?.Invoke(open);
        }
    }
}
