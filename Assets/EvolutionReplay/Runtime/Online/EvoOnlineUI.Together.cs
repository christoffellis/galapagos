using System;
using System.Collections.Generic;
using EvolutionReplay.Net;
using UnityEngine;

namespace EvolutionReplay.Online
{
    /// <summary>The "Play together" dialog: host your world, or join one by its code (EvoNet).</summary>
    public sealed partial class EvoOnlineUI
    {
        public Action<string> onHost;                    // your name
        public Action<string, string> onJoin;            // the code, your name
        public Action onLeave;
        public string togetherError;
        string netName, netCode = "";
        const string NameKey = "evo.net.name";

        public void OpenTogether()
        {
            mode = Mode.Together; busy = false; togetherError = null;
            netName ??= PlayerPrefs.GetString(NameKey, GalapagosAuth.DisplayName ?? "");
            pendingFocus = EvoNet.Current != null ? null : netName.Length == 0 ? "netName" : "netCode";
        }

        string NetName()
        {
            string n = EvoNet.Clean(netName, "Player");
            PlayerPrefs.SetString(NameKey, n); return n;
        }

        void TogetherWin(Rect r)
        {
            float x = 32f, w = r.width - 64f, y = 26f, by = r.height - 66f;
            CloseButton(r, Close);
            GUI.Label(new Rect(x, y, w, 30f), "Play together", sTitle); y += 46f;
            var n = EvoNet.Current;
            if (n != null && n.phase == EvoNet.Phase.Over) { togetherError = n.error; EvoNet.Stop(); n = null; }
            if (n == null)
            {
                GUI.Label(new Rect(x, y, w, 18f), "YOUR NAME", sLabel); y += 20f;
                netName = Field("netName", new Rect(x, y, w, 40f), netName ?? "", 20, false, "Player"); y += 54f;
                if (EvoUI.Button(new Rect(x, y, w, 42f), "Host", EvoUI.Teal)) { togetherError = null; onHost?.Invoke(NetName()); return; }
                y += 60f;
                GUI.Label(new Rect(x, y, w, 18f), "ROOM CODE", sLabel); y += 20f;
                netCode = Array.FindAll(Field("netCode", new Rect(x, y, w - 122f, 40f), netCode, 12).ToUpperInvariant().ToCharArray(), char.IsLetterOrDigit) is char[] cs ? new string(cs, 0, Math.Min(6, cs.Length)) : "";
                bool can = netCode.Length == 6;
                GUI.enabled = can;
                if (EvoUI.Button(new Rect(x + w - 110f, y, 110f, 40f), "Join", EvoUI.Ink) || (submit && can)) { togetherError = null; onJoin?.Invoke(netCode, NetName()); }
                GUI.enabled = true; y += 50f;
                GUI.Label(new Rect(x, y, w, 40f), togetherError ?? "Up to 4 players. They connect directly, so they can see each other's IP address.", togetherError != null ? sError : new GUIStyle(EvoUI.small) { wordWrap = true });
                return;
            }
            var big = new GUIStyle(sTitle) { fontSize = 40, alignment = TextAnchor.MiddleCenter };
            if (n.phase == EvoNet.Phase.Opening)
            {
                GUI.Label(new Rect(x, y + 60f, w, 50f), n.host ? "Opening a room…" : "Connecting…", new GUIStyle(sTitle) { alignment = TextAnchor.MiddleCenter });
                if (EvoUI.Button(new Rect(x, by, w, 40f), "Cancel", EvoUI.Wash, EvoUI.centre)) onLeave?.Invoke();
                return;
            }
            if (n.host)
            {
                GUI.Label(new Rect(x, y, w, 18f), "ROOM CODE", sLabel); y += 20f;
                GUI.Label(new Rect(x, y, w, 54f), n.code, big); y += 60f;
                if (EvoUI.Button(new Rect(x + w / 2 - 60f, y, 120f, 32f), "Copy", EvoUI.Wash, EvoUI.centre)) GUIUtility.systemCopyBuffer = n.code;
                y += 46f;
                if (n.error != null) { GUI.Label(new Rect(x, y, w, 20f), n.error, sError); y += 22f; }
                foreach (var s in n.seats)
                {
                    GUI.Label(new Rect(x, y, w - 90f, 24f), s.joined ? $"{s.name}  ·  {s.Ping} ms" : $"{s.name}  ·  joining…", EvoUI.body);
                    if (LinkButton(new Rect(x + w - 80f, y, 80f, 24f), "Remove", TextAnchor.MiddleRight)) n.Kick(s, "The host removed you.");
                    y += 26f;
                }
                if (n.seats.Count == 0) GUI.Label(new Rect(x, y, w, 24f), "No one has joined yet", new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleCenter });
            }
            else GUI.Label(new Rect(x, y + 50f, w, 60f), $"In the host's world  ·  {n.Host?.Ping ?? 0} ms", new GUIStyle(EvoUI.heading) { alignment = TextAnchor.MiddleCenter });
            if (EvoUI.Button(new Rect(x, by, w, 40f), n.host ? "Stop hosting" : "Leave", EvoUI.Wash, EvoUI.centre)) { onLeave?.Invoke(); Close(); }
        }
    }
}
