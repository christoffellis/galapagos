using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The journal's Survival page: how your kind dies, against the whole world. Share of each cause of death in
    /// the latest stretch of time, how each share moved over the last ones, how old they get, and who kills them. It shows
    /// numbers only: what to make of them is up to the player (the goal is a kind that mostly dies of old age).</summary>
    public sealed partial class EvoReplayDirector
    {
        const int SurvWindow = 2000, SurvWindows = 15;
        // (SimRun's CAUSE_*: 7 is a body remade in the den, not a death, and isn't shown)
        static readonly string[] CauseNames = { "", "starved", "old age", "killed", "thirst", "heat / cold", "poison", "", "fire" };
        static readonly Color[] CauseCols =
        {
            Color.clear, new Color(0.85f, 0.62f, 0.25f), new Color(0.55f, 0.78f, 0.55f), new Color(0.86f, 0.28f, 0.25f),
            new Color(0.35f, 0.62f, 0.9f), new Color(0.75f, 0.6f, 0.9f), new Color(0.62f, 0.4f, 0.75f),
            Color.clear, EvoPalette.Get(16),
        };
        const int NCause = 9;

        int journalTab;                 // 0 pillars, 1 survival, 2 species (the timeline)
        float survAt = -1f; int survSp = -2;
        int[,] survMine = new int[SurvWindows, NCause], survWorld = new int[SurvWindows, NCause];
        double survAgeMine, survAgeWorld; int survNMine, survNWorld, survEnd;
        readonly List<(string name, int n)> survKillers = new List<(string, int)>();

        /// <summary>The journal's page tabs; returns the page showing.</summary>
        void SpeciesPage(Rect r, GUIStyle head, GUIStyle dim)
        {
            float x0 = r.x + 28, w = r.width - 56;
            GUI.Label(new Rect(x0, r.y + 64, w, 24), "The family tree of the species", head);
            GUI.Label(new Rect(x0, r.y + 90, w, 18), "band thickness = population  ·  each new species branches off its parent  ·  yours in bold", dim);
            SpeciesTimeline(new Rect(x0, r.y + 118, w, r.height - 170), Color.white, true);
            GUI.Label(new Rect(x0, r.yMax - 30, w - 260, 18), "J or Esc to close", dim);
        }

        int JournalTabs(Rect r, GUIStyle dim)
        {
            string[] tabs = { "Pillars", "Survival", "Species" };
            for (int t = 0; t < tabs.Length; t++)
            {
                var b = new Rect(r.x + 230 + t * 96, r.y + 22, 88, 24);
                EvoUI.Round(b, journalTab == t ? new Color(1, 1, 1, 0.22f) : new Color(1, 1, 1, 0.06f), 12f);
                var st = new GUIStyle(dim) { alignment = TextAnchor.MiddleCenter, normal = { textColor = journalTab == t ? Color.white : new Color(1, 1, 1, 0.6f) } };
                if (GUI.Button(b, tabs[t], st)) journalTab = t;
            }
            return journalTab;
        }

        void SurvivalTally()
        {
            int sp = possess.species;
            if (Time.realtimeSinceStartup - survAt < 1f && sp == survSp) return;
            survAt = Time.realtimeSinceStartup; survSp = sp;
            System.Array.Clear(survMine, 0, survMine.Length); System.Array.Clear(survWorld, 0, survWorld.Length);
            survAgeMine = survAgeWorld = 0; survNMine = survNWorld = 0; survKillers.Clear();
            if (!data.HasLife || data.deathTicks == null) return;
            int end = (int)tick; survEnd = end;
            int lo = end - SurvWindows * SurvWindow;
            data.DeathRange(lo, end, out int from, out int to);
            var killers = new Dictionary<int, int>();
            for (int q = from; q < to; q++)
            {
                int id = data.deathIds[q], t = data.deathTicks[q];
                int w = SurvWindows - 1 - (end - t) / SurvWindow;
                if (w < 0 || w >= SurvWindows) continue;
                int c = data.cause != null && id < data.cause.Length ? data.cause[id] : 0;
                if (c <= 0 || c >= NCause || CauseNames[c].Length == 0) continue;
                bool mine = data.SpeciesOf(id) == sp;
                survWorld[w, c]++;
                if (mine) survMine[w, c]++;
                int b = data.BornAt(id);
                if (w == SurvWindows - 1 && b >= 0)
                {
                    survAgeWorld += t - b; survNWorld++;
                    if (mine) { survAgeMine += t - b; survNMine++; }
                }
                if (mine && c == 3 && data.killer.TryGetValue(id, out int kid))
                {
                    int ks = data.SpeciesOf(kid);
                    killers[ks] = killers.TryGetValue(ks, out int n) ? n + 1 : 1;
                }
            }
            foreach (var kv in killers)
                survKillers.Add((kv.Key >= 0 && kv.Key < data.species.Count ? data.species[kv.Key].name : "unknown", kv.Value));
            survKillers.Sort((a, b) => b.n.CompareTo(a.n));
        }

        static int RowTotal(int[,] a, int w) { int s = 0; for (int c = 1; c < NCause; c++) s += a[w, c]; return s; }

        /// <summary>One stacked bar of cause shares (latest window), labelled.</summary>
        void ShareBar(Rect at, int[,] a, string label, GUIStyle body, GUIStyle dim)
        {
            int w = SurvWindows - 1, tot = RowTotal(a, w);
            GUI.Label(new Rect(at.x, at.y, at.width, 20), $"{label}  ·  {tot} deaths in the last {SurvWindow:N0} ticks", body);
            var bar = new Rect(at.x, at.y + 24, at.width, 18);
            EvoUI.Round(bar, new Color(1, 1, 1, 0.08f), 6f);
            if (tot == 0) { GUI.Label(new Rect(bar.x + 8, bar.y, 300, 18), "none yet", dim); return; }
            float x = bar.x;
            for (int c = 1; c < NCause; c++)
            {
                float f = a[w, c] / (float)tot;
                if (f <= 0) continue;
                var seg = new Rect(x, bar.y, Mathf.Max(2f, bar.width * f), bar.height);
                EvoUI.Round(seg, CauseCols[c], 4f);
                if (seg.width > 44) GUI.Label(new Rect(seg.x + 4, seg.y, seg.width - 4, 18), $"{f * 100:0}%", new GUIStyle(dim) { fontSize = 11, normal = { textColor = new Color(0, 0, 0, 0.75f) } });
                x += bar.width * f;
            }
        }

        void SurvivalBody(Rect r, GUIStyle head, GUIStyle body, GUIStyle dim)
        {
            SurvivalTally();
            float x0 = r.x + 28, w = r.width - 56, y = r.y + 64;
            int sp = possess.species;
            string mineName = sp >= 0 && sp < data.species.Count ? data.species[sp].name : "your kind";
            GUI.Label(new Rect(x0, y, w, 24), $"How the {mineName} die", head); y += 30;
            ShareBar(new Rect(x0, y, w, 44), survMine, "Your kind", body, dim); y += 50;
            ShareBar(new Rect(x0, y, w, 44), survWorld, "The whole world", body, dim); y += 54;
            // legend + trends: each cause's share of your kind's deaths over the last windows (oldest left)
            GUI.Label(new Rect(x0, y, w, 20), $"Share of your kind's deaths, last {SurvWindows} stretches of {SurvWindow:N0} ticks (oldest left)", dim); y += 22;
            float colW = (w - 150) / SurvWindows, rowH = 22;
            for (int c = 1; c < NCause; c++)
            {
                if (CauseNames[c].Length == 0) continue;
                EvoUI.Round(new Rect(x0, y + 5, 10, 10), CauseCols[c], 5f);
                GUI.Label(new Rect(x0 + 16, y, 130, rowH), CauseNames[c], body);
                for (int q = 0; q < SurvWindows; q++)
                {
                    int tot = RowTotal(survMine, q);
                    float f = tot > 0 ? survMine[q, c] / (float)tot : 0f;
                    var cell = new Rect(x0 + 150 + q * colW, y + 2, colW - 3, rowH - 4);
                    EvoUI.Round(cell, new Color(1, 1, 1, 0.05f), 2f);
                    if (f > 0) EvoUI.Round(new Rect(cell.x, cell.yMax - cell.height * f, cell.width, cell.height * f), CauseCols[c], 2f);
                }
                y += rowH;
            }
            y += 12;
            string age(double s, int n) => n > 0 ? $"{s / n:N0} ticks" : "-";
            GUI.Label(new Rect(x0, y, w, 20), $"Age at death (latest stretch): your kind {age(survAgeMine, survNMine)}  ·  the world {age(survAgeWorld, survNWorld)}  ·  old age comes at 4,000", body);
            y += 24;
            if (survKillers.Count > 0)
            {
                int tot = 0; foreach (var k in survKillers) tot += k.n;
                var parts = new List<string>();
                for (int q = 0; q < survKillers.Count && q < 4; q++) parts.Add($"{survKillers[q].name} {100f * survKillers[q].n / tot:0}%");
                GUI.Label(new Rect(x0, y, w, 20), "Killed by: " + string.Join("  ·  ", parts), body);
            }
            GUI.Label(new Rect(x0, r.yMax - 30, w - 260, 18), "click a tab to switch pages   ·   J or Esc to close", dim);
        }
    }
}
