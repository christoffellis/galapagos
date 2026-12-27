using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play, the tribal stage (TRIBAL.md): the moment your kind becomes a tribe, the tribe bar (people, who
    /// knows fire, the order in force, the season at home), a card over each neighbouring tribe's home, and their camps
    /// drawn in the world (EvoNests.tribeSites).</summary>
    public sealed partial class EvoReplayDirector
    {
        readonly List<(Vector3 p, int stage)> tribeSites = new List<(Vector3, int)>();
        struct TribeCard { public Vector3 home; public string name, line; public int gen; public Color colour; public bool hostile; public float radius; }
        readonly List<TribeCard> tribeCards = new List<TribeCard>();     // a copy for OnGUI (the tribes change on the sim's thread)
        GUIStyle tribeBarStyle, tribeCardTitle, tribeCardLine;

        /// <summary>Each frame (live; their cards only while you play an animal): the neighbours' camps for EvoNests to draw.</summary>
        void TribeVisuals()
        {
            if (world?.nests == null) return;
            tribeSites.Clear(); tribeCards.Clear(); tribeCamps.Clear();
            if (liveView && liveRun != null)
                lock (possess.tribes.sync)
                    foreach (var t in possess.tribes.tribes)
                    {
                        if (t.pop == 0) continue;
                        int st = EvoTribes.CampStage(t.pop);
                        var hU = EvoPlanet.ToUnity(new Vector3((float)t.hx, (float)t.hy, (float)t.hz));
                        tribeSites.Add((hU, st));
                        tribeCamps.Add(TribeCampOf(t, hU, st, liveRun.tick));
                        if (possess.Active) tribeCards.Add(new TribeCard { home = hU, name = t.name, gen = t.gen, colour = t.Colour, line = $"{t.pop} people  ·  {t.ModeWord}",
                                                       hostile = t.mode == SimKernel.TRIBE_RAID && t.rival == -2, radius = Mathf.Min(28f, 12f + 0.6f * t.pop) });
                    }
            if (world.fire != null) { world.fire.campFires.Clear(); foreach (var c in tribeCamps) if (c.lit) world.fire.campFires.Add(c.fire); }
            world.nests.tribeSites = tribeSites; world.nests.tribeCamps = tribeCamps;
        }

        void TribeGUI()
        {
            var tr = possess.tribes;
            if (liveRun == null) return;
            if (tribeBarStyle == null)
            {
                tribeBarStyle = new GUIStyle(EvoUI.bold) { fontSize = 13, alignment = TextAnchor.MiddleCenter, wordWrap = false, normal = { textColor = Color.white } };
                tribeCardTitle = new GUIStyle(EvoUI.bold) { fontSize = 13, alignment = TextAnchor.MiddleLeft, wordWrap = false, normal = { textColor = Color.white } };
                tribeCardLine = new GUIStyle(EvoUI.bold) { fontSize = 11, alignment = TextAnchor.MiddleLeft, wordWrap = false, normal = { textColor = new Color(1, 1, 1, 0.8f) } };
            }
            ref var k = ref liveRun.k;

            // the moment it happens: night falls round the fire in your mind's eye (a title over the scene)
            if (tr.PlayerTribe)
            {
                float age = Time.realtimeSinceStartup - tr.playerTribeAt;
                if (age < 8f)
                {
                    float a = Mathf.Clamp01(age / 0.8f) * Mathf.Clamp01((8f - age) / 1.2f);
                    EvoUI.Round(new Rect(0, 0, Screen.width, Screen.height), new Color(0.02f, 0.02f, 0.05f, 0.35f * a), 0f);
                    float cy = Screen.height * 0.3f;
                    EvoUI.Shadowed(new Rect(0, cy, Screen.width, 46), "THE TRIBE", EvoUI.caption, EvoUI.Paper, a);
                    EvoUI.Shadowed(new Rect(0, cy + 48, Screen.width, 26), "Your kind stays. Keep its fire alive in its people, and lead it through the lean season.", EvoUI.captionSub, EvoPalette.Get(8), a);
                    EvoUI.Shadowed(new Rect(0, cy + 76, Screen.width, 26), "Others are settling too.", EvoUI.captionSub, EvoPalette.Get(8), a * 0.8f);
                }
            }

            // the bar, top middle, under the live strip: your tribe (or what it still needs), and the season at home
            if (k.homeOn)
            {
                string line;
                if (tr.PlayerTribe)
                {
                    int n = 0, fish = 0; for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.homeBound[j]) { n++; if (k.VillagerDoing(j, out _) is SimKernel.VK_FISH or SimKernel.VK_LAND) fish++; }
                    int know = Guest ? possess.FireKnowers : tr.KnowersAlive(k);
                    line = $"TRIBE  ·  {n} people  ·  {(tr.fishRest && tr.fishing?.Count > 0 ? "fish scarce  ·  " : fish > 0 ? fish + " fishing  ·  " : "")}fire: {(know == 0 ? "no one knows it" : know == 1 ? "1 knows it" : know + " know it")}  ·  {(tr.order == SimKernel.ORDER_RAID ? (Guest ? possess.RaidNow : tr.RaidLine) : EvoTribes.OrderNames[tr.order])}";
                }
                else
                {
                    string need = Guest ? possess.TribeNeeds : EvoTribes.TribeReady(possess, liveRun, possess.journal.current != null ? possess.journal.current.living : 0);
                    line = need == null ? "A TRIBE" : "To become a tribe: " + need;
                }
                string season = !possess.seasonal ? "no lean season here"
                              : possess.seasonLean ? $"LEAN SEASON  ·  {Days(possess.seasonDays)} to go"
                              : $"plenty  ·  lean season in {Days(possess.seasonDays)}";
                var size1 = tribeBarStyle.CalcSize(new GUIContent(line)); var size2 = tribeBarStyle.CalcSize(new GUIContent(season));
                float w = Mathf.Max(size1.x, size2.x) + 36f;
                var r = new Rect((Screen.width - w) / 2f, 48f, w, 48f);   // (under the live strip, GameStrip)
                EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.55f), 12f);
                GUI.Label(new Rect(r.x, r.y + 3, r.width, 22), line, tribeBarStyle);
                var oc = GUI.color;
                GUI.color = possess.seasonLean ? new Color(1f, 0.72f, 0.55f) : new Color(0.75f, 1f, 0.8f);
                GUI.Label(new Rect(r.x, r.y + 23, r.width, 22), season, tribeBarStyle);
                GUI.color = oc;
            }

            // a card over each neighbour's home: its name, its people, what it's doing (red when it's coming for you)
            foreach (var t in tribeCards)
            {
                var wp = t.home.normalized * (world.BaseR + world.HeightP(t.home) + 5f);
                var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(wp));
                if (sp.z <= 0 || sp.z > 320f) continue;
                float a = Mathf.Clamp01((320f - sp.z) / 60f);
                const float cw = 150f, ch = 42f;
                var cr = new Rect(sp.x - cw / 2, Screen.height - sp.y - ch, cw, ch);
                EvoUI.Round(cr, t.hostile ? new Color(0.45f, 0.06f, 0.08f, 0.7f * a) : new Color(0.05f, 0.06f, 0.09f, 0.55f * a), 10f);
                EvoUI.Round(new Rect(cr.x + 8, cr.y + 9, 10, 10), new Color(t.colour.r, t.colour.g, t.colour.b, a), 5f);
                var oc = GUI.color; GUI.color = new Color(1, 1, 1, a);
                GUI.Label(new Rect(cr.x + 24, cr.y + 3, cw - 28, 20), $"the {t.name}" + (t.gen > 0 ? $"  ·  gen {t.gen}" : ""), tribeCardTitle);
                GUI.Label(new Rect(cr.x + 10, cr.y + 21, cw - 14, 18), t.line, tribeCardLine);
                GUI.color = oc;
            }
        }

        static string Days(float d) => d < 0f ? "?" : d < 1f ? "under a day" : d < 1.5f ? "1 day" : $"{d:0} days";
    }
}
