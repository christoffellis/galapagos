using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>What each people builds with (CampCulture): read from the land round its home (trees and which kind, water, how dry,
    /// how warm, stone) and from the people themselves (what they eat, how big, what colour). Worked out once where a home
    /// stands, again if it moves or its people's diet changes: a village doesn't rebuild itself as you watch.</summary>
    public sealed partial class EvoReplayDirector
    {
        sealed class CultureAt { public Vector3 p, diet; public CampCulture c; }
        CultureAt homeCulture; readonly Dictionary<EvoTribes.Tribe, CultureAt> tribeCulture = new Dictionary<EvoTribes.Tribe, CultureAt>(); readonly Dictionary<int, CultureAt> colonyCultures = new Dictionary<int, CultureAt>();
        static readonly Color LeafDefault = new Color(0.40f, 0.47f, 0.25f);
        const float CultureReach = 45f;                        // how far they go for what they build with

        static bool Same(CultureAt a, Vector3 p, Vector3 diet) => a != null && (a.p - p).sqrMagnitude < 9f && (a.diet - diet).sqrMagnitude < 0.09f;

        /// <summary>For stills: your camp as another people would have built it.</summary>
        public static CampCulture shotCulture;

        CampCulture HomeCulture(bool homeOn, Vector3 homeU)
        {
            if (shotCulture != null) return shotCulture;
            if (liveRun == null || possess.Slot < 0) return homeCulture?.c;
            var diet = possess.DietMix(liveRun);
            var at = homeOn ? homeU : EvoPlanet.ToUnity(new Vector3((float)liveRun.k.pos[possess.Slot * 3], (float)liveRun.k.pos[possess.Slot * 3 + 1], (float)liveRun.k.pos[possess.Slot * 3 + 2]));
            if (!homeOn && homeCulture != null) return homeCulture.c;             // (between homes: as the last one, till the next is made)
            if (Same(homeCulture, at, diet)) return homeCulture.c;
            int gi = possess.Slot * SimKernel.NG; var g = liveRun.k.genes;
            int seed = homeCulture?.c.seed ?? Seed((float)g[gi + 12], (float)g[gi + 13], (float)g[gi + 14]);      // (a people keeps its own ways when it moves)
            homeCulture = new CultureAt { p = at, diet = diet, c = CultureHere(at, seed, diet, Body((float)g[gi + 12], (float)g[gi + 13], (float)g[gi + 14]), (float)g[gi]) };
            Debug.Log("Your people build: " + homeCulture.c.why);
            return homeCulture.c;
        }

        // the styles you've picked (EvoPossession.Town), made from your people's own way of building once each
        readonly CampCulture[] styled = new CampCulture[CampCulture.Styles]; CampCulture styledOwn; Color? styledColour;
        CampCulture InStyle(int s)
        {
            s = Mathf.Clamp(s, 0, CampCulture.Styles - 1);
            return styled[s] ??= CampCulture.Styled(styledOwn, (CampStyle)s, styledColour);
        }

        /// <summary>The village's style, and each building's where you gave it another, to EvoNests.</summary>
        void StyleVisuals(EvoNests n, CampCulture own, bool live)
        {
            if (own != styledOwn || possess.tribeColour != styledColour) { styledOwn = own; styledColour = possess.tribeColour; System.Array.Clear(styled, 0, styled.Length); }
            if (own == null || !live) { n.culture = own; return; }
            n.culture = InStyle(possess.tribeStyle);
            CampCulture At(EvoPossession.TownKind k, int i = 0) { int s = possess.StyleSet(new EvoPossession.TownThing(k, i)); return s < 0 ? null : InStyle(s); }
            for (int c = 0; c < SimKernel.NCAMP; c++) n.campCult[c] = At(EvoPossession.TownKind.Camp, c);
            n.hutCult.Clear(); for (int q = 0; q < possess.huts.Count; q++) n.hutCult.Add(At(EvoPossession.TownKind.Hut, q));
            n.hutDesign = possess.hutDesign; n.shapeOpen = possess.shaping; n.shapeLive = possess.townHeld ? possess.shaping : -1; n.linksHeld = possess.townHeld;
            n.onWays = possess.tribes.onWays; if (possess.tribes.waysV != n.waysV) { possess.tribes.ways = new List<(Vector3, int)>(n.ways); possess.tribes.fishing = new List<(Vector3, Vector3, bool)>(n.fishing); possess.tribes.waysV = n.waysV; }      // (its own copy: the sim may be running)
            n.outpostCult.Clear(); for (int q = 0; q < possess.outposts.Count; q++) n.outpostCult.Add(At(EvoPossession.TownKind.Outpost, q));
            n.nestCult = At(EvoPossession.TownKind.Nest); n.hearthCult = At(EvoPossession.TownKind.Hearth); n.larderCult = At(EvoPossession.TownKind.Larder);
            n.middenCult = At(EvoPossession.TownKind.Midden); n.woodCult = At(EvoPossession.TownKind.Wood);
        }

        CampCulture TribeCulture(EvoTribes.Tribe t, Vector3 hU)
        {
            if (tribeCulture.TryGetValue(t, out var a) && (a.p - hU).sqrMagnitude < 9f) return a.c;
            ref var k = ref liveRun.k; var diet = Vector3.zero; float size = 0f; int n = 0;
            for (int i = 0; i < SimKernel.MAXN; i++)
                if (k.alive[i] && k.tribeOf[i] == t.slot + 1) { diet += DietOf(i); size += (float)k.genes[i * SimKernel.NG]; n++; }
            if (n == 0) { diet = new Vector3(1, 0, 0); size = 1f; n = 1; }
            if (tribeCulture.Count > 64) tribeCulture.Clear();
            tribeCulture[t] = a = new CultureAt { p = hU, c = CultureHere(hU, t.lineage * 7 + 3, diet / n, Body((float)t.r, (float)t.g, (float)t.b), size / n) };
            return a.c;
        }

        CampCulture ColonyCulture(EvoColonies.Colony c)
        {
            int key = c.species * 8191 + Mathf.RoundToInt(c.origin.x) * 31 + Mathf.RoundToInt(c.origin.z);
            if (colonyCultures.TryGetValue(key, out var a)) return a.c;
            if (liveRun == null) return null;
            ref var k = ref liveRun.k; int found = -1;
            for (int i = 0; i < SimKernel.MAXN && found < 0; i++) if (k.alive[i] && data.SpeciesOf((int)k.ids[i]) == c.species) found = i;
            if (found < 0) return null;
            int gi = found * SimKernel.NG;
            if (colonyCultures.Count > 200) colonyCultures.Clear();
            colonyCultures[key] = a = new CultureAt { c = CultureHere(c.p, c.species * 13 + 5, DietOf(found), Body((float)k.genes[gi + 12], (float)k.genes[gi + 13], (float)k.genes[gi + 14]), (float)k.genes[gi]) };
            return a.c;
        }

        Vector3 DietOf(int i)
        {
            float d = Mathf.Clamp01((float)liveRun.k.genes[i * SimKernel.NG + 7]), ca = Mathf.Clamp01((float)liveRun.k.genes[i * SimKernel.NG + SimTables.G_CARRION]);
            return new Vector3(1f - d, d * (1f - ca), d * ca);
        }
        static Color Body(float r, float g, float b) { var m = CreatureBuilder.MakePalette(r, g, b).main; return new Color(m.x, m.y, m.z); }
        static int Seed(float r, float g, float b) => 1 + Mathf.RoundToInt(r * 15f) + 16 * Mathf.RoundToInt(g * 15f) + 256 * Mathf.RoundToInt(b * 15f);

        /// <summary>The culture of a people settled at pU (Unity space).</summary>
        CampCulture CultureHere(Vector3 pU, int seed, Vector3 diet, Color body, float size)
        {
            float trees = 0f, cold = 0f, T0 = EvoPlanet.MeanTemperature(pU);      // (the crowns turn narrow, firs, as EvoPlants.CrownMix has it: by the climate and the cold gene)
            float taiga = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.56f, 0.28f, T0)); int iCold = data.plantGeneNames != null ? data.plantGeneNames.IndexOf("cold") : -1;
            for (int b = 0; b < data.bushes.Count; b++)
            {
                var bp = data.BushPosP(b, tick); float d = (bp - pU).magnitude / CultureReach; if (bp.sqrMagnitude < 1f || d >= 1f) continue;
                int kind = data.HasPlantGenes ? data.PlantAt(b, tick).kind : (int)data.bushes[b].z; string kn = kind >= 0 && kind < data.bushKinds.Count ? data.bushKinds[kind] : "";
                if (kn != "tree" && kn != "nut" && kn != "island") continue;
                data.BushAt(b, tick, out _, out _, out _, out bool dead, out float grown); if (dead) continue;
                float w = (1f - 0.5f * d) * Mathf.Clamp(grown, 0.2f, 1f); trees += w;
                cold += w * Mathf.Clamp01(taiga + (iCold >= 0 && data.HasPlantGenes ? 0.5f * Mathf.InverseLerp(0.4f, 0.7f, data.PlantGene(data.PlantAt(b, tick), iCold)) : 0f));
            }
            float wood = Mathf.Clamp01(trees / 14f), conif = trees > 0f ? cold / trees : 0f;
            EvoPlanet.Frame(pU, out var east, out var north, out _);
            float water = 0f; foreach (float r in new[] { 10f, 18f, 28f }) for (int q = 0; q < 12 && water <= 0f; q++) { float a = q / 12f * 6.283f; var p = (pU + (east * Mathf.Cos(a) + north * Mathf.Sin(a)) * r).normalized * pU.magnitude; if (world.SpotAt(p).wet || world.UnderRiver(p)) water = r < 12f ? 1f : r < 20f ? 0.75f : 0.4f; }
            float elev = data.ElevationAt(pU), T = EvoPlanet.MeanTemperature(pU, elev), dry = Mathf.Max(EvoArid.Dry(pU, T), 0.6f * EvoArid.Aridity(pU));
            return CampCulture.Of(new CampPlace
            {
                seed = seed, wood = wood, conifer = conif, broadleaf = wood * (1f - conif), water = water, dry = dry, warmth = T, stone = Mathf.Clamp01(0.2f + elev / 12f),
                diet = diet, leaf = canopy != null ? canopy.LocalLeaf(pU, tick, CultureReach, LeafDefault) : LeafDefault, body = body, bodySize = Mathf.Clamp(size, 0.5f, 2f),
            });
        }
    }
}
