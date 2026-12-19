using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The den studio's features (EvoCreatorDesign.Features), down the left: three big buttons (the head, the
    /// back, limbs and tail). Click one: it opens its features in a row beside it, each a picture, full if your design has
    /// it, faint with a plus if not. Click one it hasn't: it grows it (a limb in a free slot, a part at a modest size).
    /// Click one it has: its styles open in a row under it (the mouth's six, the horns' four, the frill's two, the back
    /// row's five; each a picture), with a cross at the end to take it away. Scroll on a feature: bigger or smaller. Parts
    /// and grown limbs cost points (from whichever limbs have some to spare); styles, the mouth and the crest are looks
    /// only, free; taking away is free.</summary>
    public sealed partial class EvoReplayDirector
    {
        const float CatR = 30f, CatSpace = 92f, FeatR = 24f, FeatSpace = 64f, ChipR = 21f, ChipSpace = 52f;
        readonly float[] featFlash = new float[EvoCreatorDesign.NFeat];
        int featCat = -1;                     // the open button (-1 none)

        static readonly string[] FeatCats = { "head", "back", "limbs" };
        static readonly int[][] FeatGroups =
        {
            new[] { EvoCreatorDesign.F_MOUTH, EvoCreatorDesign.F_HORNS, EvoCreatorDesign.F_FEELERS, EvoCreatorDesign.F_EARS, EvoCreatorDesign.F_STALKS, EvoCreatorDesign.F_CREST },
            new[] { EvoCreatorDesign.F_FRILL, EvoCreatorDesign.F_ROW, EvoCreatorDesign.F_SHELL, EvoCreatorDesign.F_GLOW },
            new[] { EvoCreatorDesign.F_TAIL, EvoCreatorDesign.F_FINS, EvoCreatorDesign.F_WINGS },
        };
        static readonly int[] CatGlyph = { EvoCreatorDesign.F_HORNS, EvoCreatorDesign.F_ROW, EvoCreatorDesign.F_TAIL };

        Vector2 CatPos(int g) => new Vector2(48f, 200f + g * CatSpace);
        static int GroupOf(int f) { for (int g = 0; g < FeatGroups.Length; g++) if (System.Array.IndexOf(FeatGroups[g], f) >= 0) return g; return -1; }
        Vector2 FeatPos(int f)
        {
            int g = GroupOf(f);
            return CatPos(g) + new Vector2(CatR + 22f + FeatR + System.Array.IndexOf(FeatGroups[g], f) * FeatSpace, 0f);
        }
        static int ChipCount(int f) => (EvoCreatorDesign.Styles[f]?.Length ?? 0) + (EvoCreatorDesign.Removable(f) ? 1 : 0);
        Vector2 ChipPos(int f, int k) => FeatPos(f) + new Vector2(k * ChipSpace, 78f);

        int CatAt(Vector2 m)
        {
            for (int g = 0; g < FeatGroups.Length; g++) if ((CatPos(g) - m).magnitude < CatR + 3f) return g;
            return -1;
        }

        int FeatAt(Vector2 m)
        {
            if (featCat < 0) return -1;
            foreach (int f in FeatGroups[featCat]) if ((FeatPos(f) - m).magnitude < FeatR + 3f) return f;
            return -1;
        }

        int ChipAt(Vector2 m)
        {
            if (featSel < 0) return -1;
            for (int k = 0; k < ChipCount(featSel); k++) if ((ChipPos(featSel, k) - m).magnitude < ChipR + 3f) return k;
            return -1;
        }

        bool OverFeatures(Vector2 m) => CatAt(m) >= 0 || FeatAt(m) >= 0 || ChipAt(m) >= 0;

        /// <summary>A button clicked: open its row (closing the one open), or close it.</summary>
        void CatClick(int g)
        {
            featCat = featCat == g ? -1 : g;
            featSel = -1;
        }

        bool HasFeat(int f) => designedRow != null && EvoCreatorDesign.HasFeature(designedRow, f, SpeciesSeed());

        EvoCreatorDesign.Edit[] CloneDraft()
        {
            var e = new EvoCreatorDesign.Edit[draft.Length];
            for (int c = 0; c < e.Length; c++) e[c] = draft[c].Clone();
            return e;
        }

        /// <summary>Can the draft be paid for, or at least owes no more than before (a step back is always allowed)?</summary>
        bool DraftAffordable(EvoCreatorDesign.Edit[] before, double[] featBefore)
        {
            var d = possess.design; var lv = possess.levels;
            int pool = 0;
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                int ow = Owes(c, draft[c]);
                if (d.Present(c) && ow > lv.Points(c) && ow > Owes(c, before[c])) return false;
                pool += Mathf.Max(0, lv.Points(c) - ow);
            }
            int fo = Mathf.Max(0, d.FeatureCost(draft, draftFeat) - d.paidFeat);
            int fo0 = Mathf.Max(0, d.FeatureCost(before, featBefore) - d.paidFeat);
            return fo <= pool || fo <= fo0;
        }

        /// <summary>A feature change it can't pay for (or has no room for): it winces, the token flashes.</summary>
        void RefuseFeature(int f)
        {
            if (f >= 0) featFlash[f] = 1f;
            creatures.Poke(possess.id, cam.transform.forward, 0.12f);
            if (life != null && life.Ready(CallKind.Threat, Time.realtimeSinceStartup)) creatures.Call(CallKind.Threat, life.Rnd01);
        }

        void Pleased()
        {
            if (life == null) return;
            if (life.Rnd01 < 0.7f && life.Ready(CallKind.Greet, Time.realtimeSinceStartup)) creatures.Call(CallKind.Greet, life.Rnd01);
        }

        /// <summary>A token clicked: grow the feature (if it hasn't it), else open or close its styles.</summary>
        void FeatureClick(int f)
        {
            if (designedRow == null) return;
            if (HasFeat(f)) { featSel = featSel == f ? -1 : f; return; }
            var d = possess.design; int seed = SpeciesSeed();
            var e0 = CloneDraft(); var f0 = (double[])draftFeat.Clone();
            if (!d.AddFeature(f, draft, draftFeat, designedRow, seed))
            {
                Notify("No room for another limb: take one away first");
                RefuseFeature(f); return;
            }
            if (!DraftAffordable(e0, f0)) { draft = e0; draftFeat = f0; RefuseFeature(f); return; }
            undo.Add((e0, draftShape.Clone(), f0)); if (undo.Count > 60) undo.RemoveAt(0); lastUndoPush = Time.realtimeSinceStartup;
            featSel = EvoCreatorDesign.Styles[f] != null ? f : -1;
            creatorDirty = true; Pleased();
        }

        /// <summary>A chip beside the open feature: a style, or the cross (take it away).</summary>
        void ChipClick(int k)
        {
            int f = featSel; if (f < 0 || designedRow == null) return;
            var d = possess.design; int seed = SpeciesSeed();
            int ns = EvoCreatorDesign.Styles[f]?.Length ?? 0;
            PushUndo();
            if (k < ns) EvoCreatorDesign.SetStyle(f, k, draftFeat, seed);
            else { d.RemoveFeature(f, draft, draftFeat, designedRow, seed); featSel = -1; }
            creatorDirty = true;
            creatures.Poke(possess.id, cam.transform.forward, 0.08f);
        }

        /// <summary>Scroll on a feature's token (or its styles): bigger or smaller.</summary>
        void FeatureScroll(int f, float steps)
        {
            if (designedRow == null || !EvoCreatorDesign.Sizable(f) || !HasFeat(f)) return;
            var d = possess.design;
            var e0 = CloneDraft(); var f0 = (double[])draftFeat.Clone();
            d.SizeFeature(f, steps, draft, draftFeat, designedRow, SpeciesSeed());
            if (!DraftAffordable(e0, f0)) { draft = e0; draftFeat = f0; RefuseFeature(f); return; }
            if (Time.realtimeSinceStartup - lastUndoPush > 0.8f) { undo.Add((e0, draftShape.Clone(), f0)); if (undo.Count > 60) undo.RemoveAt(0); lastUndoPush = Time.realtimeSinceStartup; }
            creatorDirty = true;
        }

        /// <summary>A white token with a soft shadow, a ring when it's under the pointer or chosen.</summary>
        static void Token(Vector2 c, float r, bool hot, bool chosen, Color ink, Color teal)
        {
            EvoGL.Disc(c + new Vector2(0, 3f), r + 2f, new Color(ink.r, ink.g, ink.b, 0.10f));
            EvoGL.Disc(c, hot ? r + 1.5f : r, Color.white);
            if (chosen) EvoGL.Ring(c, r + 3.5f, 3f, teal);
            else if (hot) EvoGL.Ring(c, r + 2.5f, 2f, new Color(ink.r, ink.g, ink.b, 0.35f));
        }

        /// <summary>The buttons, the open one's features and the chosen feature's styles (inside EvoGL).</summary>
        void DrawFeatures(Vector2 m)
        {
            var ink = EvoUI.Ink; var teal = EvoUI.Teal;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            for (int f = 0; f < featFlash.Length; f++) featFlash[f] = Mathf.Max(0f, featFlash[f] - dt * 1.5f);
            bool live = trayDrag < 0 && !Grabbing;
            int hc = live ? CatAt(m) : -1, hf = live ? FeatAt(m) : -1, hk = live ? ChipAt(m) : -1;
            for (int g = 0; g < FeatGroups.Length; g++)
            {
                var c = CatPos(g); bool open = featCat == g;
                Token(c, CatR, hc == g, open, ink, teal);
                EvoGL.FeatureGlyph(CatGlyph[g], c, CatR * 0.6f, new Color(ink.r, ink.g, ink.b, 0.85f));
                float fl = 0f; foreach (int f in FeatGroups[g]) fl = Mathf.Max(fl, featFlash[f]);
                if (fl > 0f && !open) EvoGL.Ring(c, CatR + 4f, 3f, new Color(0.88f, 0.2f, 0.15f, fl));
                // a small arrow on its right edge: it opens (pointing out) or is open (pointing back)
                var ar = c + new Vector2(CatR + 9f, 0f); float dir = open ? -1f : 1f;
                EvoGL.Line(ar + new Vector2(-3f * dir, -5f), ar + new Vector2(3f * dir, 0f), 2f, new Color(ink.r, ink.g, ink.b, open ? 0.6f : 0.35f));
                EvoGL.Line(ar + new Vector2(-3f * dir, 5f), ar + new Vector2(3f * dir, 0f), 2f, new Color(ink.r, ink.g, ink.b, open ? 0.6f : 0.35f));
            }
            if (featCat < 0) { featSel = -1; return; }
            var grp = FeatGroups[featCat];
            // the open row: a soft line from the button under its features
            EvoGL.Line(CatPos(featCat) + new Vector2(CatR + 4f, 0f), FeatPos(grp[grp.Length - 1]), 2f, new Color(ink.r, ink.g, ink.b, 0.12f));
            foreach (int f in grp)
            {
                var c = FeatPos(f); bool has = HasFeat(f);
                Token(c, FeatR, hf == f, featSel == f, ink, teal);
                if (featFlash[f] > 0f) EvoGL.Ring(c, FeatR + 3.5f, 3f, new Color(0.88f, 0.2f, 0.15f, featFlash[f]));
                EvoGL.FeatureGlyph(f, c, FeatR * 0.62f, new Color(ink.r, ink.g, ink.b, has ? 0.85f : 0.22f));
                if (!has)
                {
                    var pc = c + new Vector2(FeatR * 0.7f, FeatR * 0.7f);
                    EvoGL.Disc(pc, 8f, Color.white);
                    EvoGL.Plus(pc, 6f, teal);
                }
            }
            if (featSel < 0) return;
            if (!HasFeat(featSel) || GroupOf(featSel) != featCat) { featSel = -1; return; }
            int fs = featSel, ns = EvoCreatorDesign.Styles[fs]?.Length ?? 0, n = ChipCount(fs);
            int cur = EvoCreatorDesign.StyleOf(designedRow, fs, SpeciesSeed());
            // a stem down from the feature to its styles
            EvoGL.Line(FeatPos(fs) + new Vector2(0f, FeatR + 4f), ChipPos(fs, 0) - new Vector2(0f, ChipR + 4f), 2f, new Color(ink.r, ink.g, ink.b, 0.15f));
            if (n > 1) EvoGL.Line(ChipPos(fs, 0), ChipPos(fs, n - 1), 2f, new Color(ink.r, ink.g, ink.b, 0.12f));
            for (int k = 0; k < n; k++)
            {
                var c = ChipPos(fs, k);
                if (k < ns)
                {
                    Token(c, ChipR, hk == k, k == cur, ink, teal);
                    EvoGL.StyleGlyph(fs, k, c, ChipR * 0.62f, new Color(ink.r, ink.g, ink.b, 0.85f));
                }
                else
                {
                    Token(c, ChipR, false, false, ink, teal);
                    if (hk == k) EvoGL.Ring(c, ChipR + 2.5f, 2f, new Color(0.85f, 0.2f, 0.15f, 0.55f));
                    EvoGL.Cross(c, ChipR * 0.5f, new Color(0.8f, 0.2f, 0.15f, 0.85f));
                }
            }
        }

        /// <summary>The words under the buttons and the open row's features (outside EvoGL).</summary>
        void FeatureLabels()
        {
            var ink = EvoUI.Ink;
            var st = new GUIStyle(EvoUI.small) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter, wordWrap = false,
                                                 normal = { textColor = new Color(ink.r, ink.g, ink.b, 0.75f) } };
            for (int g = 0; g < FeatGroups.Length; g++)
            {
                var c = CatPos(g);
                GUI.Label(new Rect(c.x - 50f, c.y + CatR + 5f, 100f, 18f), FeatCats[g], st);
            }
            if (featCat < 0) return;
            st.fontStyle = FontStyle.Normal; st.fontSize = 11;
            foreach (int f in FeatGroups[featCat])
            {
                var c = FeatPos(f);
                st.normal.textColor = new Color(ink.r, ink.g, ink.b, HasFeat(f) ? 0.75f : 0.45f);
                GUI.Label(new Rect(c.x - 40f, c.y + FeatR + 5f, 80f, 16f), EvoCreatorDesign.Features[f].ToLower(), st);
            }
        }

        /// <summary>The words for the button, feature or style under the pointer (outside EvoGL). True if it showed one.</summary>
        bool FeatureTips(Vector2 m)
        {
            if (trayDrag >= 0 || Grabbing) return false;
            int g = CatAt(m), f = FeatAt(m), k = ChipAt(m);
            var d = possess.design; var lv = possess.levels;
            if (g >= 0)
            {
                int have = 0; foreach (int x in FeatGroups[g]) if (HasFeat(x)) have++;
                Tip(new Vector2(Mathf.Max(m.x, 160f), m.y), $"the {FeatCats[g]}  ·  {have} of {FeatGroups[g].Length} features  ·  click: {(featCat == g ? "close" : "open")}");
                return true;
            }
            if (f >= 0)
            {
                string name = EvoCreatorDesign.Features[f], about = EvoCreatorDesign.FeatureAbout[f];
                string act;
                if (HasFeat(f))
                    act = (EvoCreatorDesign.Styles[f] != null ? "click: its styles" : EvoCreatorDesign.Removable(f) ? "click: to take it away" : "")
                        + (EvoCreatorDesign.Sizable(f) ? "  ·  scroll: bigger, smaller" : "");
                else
                {
                    var e = CloneDraft(); var ft = (double[])draftFeat.Clone();
                    int price = d.AddFeature(f, e, ft, designedRow, SpeciesSeed()) ? d.FeatureCost(e, ft) - featCostNow : -1;
                    act = price < 0 ? "no room for another limb" : "click to add" + (lv.unlimited || price <= 0 ? "  ·  free" : $"  ·  {price} point{(price == 1 ? "" : "s")}");
                }
                Tip(new Vector2(Mathf.Max(m.x, 160f), m.y), $"{name}  ·  {about}" + (act.Length > 0 ? "  ·  " + act : ""));
                return true;
            }
            if (k >= 0)
            {
                int ns = EvoCreatorDesign.Styles[featSel]?.Length ?? 0;
                Tip(m, k < ns ? $"{EvoCreatorDesign.Styles[featSel][k]}  ·  free" : $"take the {EvoCreatorDesign.Features[featSel].ToLower()} away  ·  free");
                return true;
            }
            return false;
        }
    }
}
