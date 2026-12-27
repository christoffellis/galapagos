using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using EvolutionReplay.Sim;
using TownKind = EvolutionReplay.EvoPossession.TownKind;
using TownThing = EvolutionReplay.EvoPossession.TownThing;

namespace EvolutionReplay.Editor
{
    /// <summary>A village out on the water (EvoNests.Water): huts, a jetty and torches put in the nearest lake, checked and
    /// photographed. Alone with -townOnly water.</summary>
    public static partial class EvoTownShots
    {
        static void WaterSteps(Queue<Action> q)
        {
            Vector3 home = default, e = default, n = default, mid = default, shore = default; EvoNests nn = null; var set = new List<int>(); int had = 0;
            Vector3 On(Vector3 v) => v.normalized * (d.world.BaseR + d.world.HeightP(v)); float Deep(Vector3 v) => d.world.WaterOver(v, out float s) && d.world.SpotAt(v).wet ? s - d.world.HeightP(v) : 0f;
            void Draws(int k) { for (int i = 0; i < k; i++) Settle(1); }
            q.Enqueue(() =>
            {
                ref var k = ref run.k; home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ)); EvoPlanet.Frame(home, out e, out n, out _); nn = d.world.nests; had = p.customPaths.Count; EvoNests.builtAtOnce = true; mouse = new Vector2(120, 120); p.townSel = default; Draws(3);
                Ok(nn.decksOn == 0 && nn.walksOn == 0, "nothing on the water to begin with"); int spots = 0; float deepest = 0f;
                for (float r = 6f; r < 34f; r += 1f) for (int i = 0; i < 72; i++) { var c = home + (e * Mathf.Cos(i * 0.0873f) + n * Mathf.Sin(i * 0.0873f)) * r; float dp = Deep(c); if (dp > 0.1f) spots++; deepest = Mathf.Max(deepest, dp); } Debug.Log($"[TW] {spots} wet spots near home, {deepest:F1} m at the deepest");
                // each hut to the nearest water it may stand in, clear of the others: three in the shallows, one as deep as there is
                for (int h = 0; h < p.huts.Count && set.Count < 4; h++)
                {
                    var t = new TownThing(TownKind.Hut, h); float R = p.huts[h].magnitude, best = 1e9f; Vector3 at = default; bool far = set.Count == 3;
                    for (float r = 6f; r < 34f; r += 0.8f) for (int i = 0; i < 90; i++) { var w = (home + (e * Mathf.Cos(i * 0.0698f) + n * Mathf.Sin(i * 0.0698f)) * r).normalized * R; float dp = Deep(w); if (dp < 0.3f || Deep(w + e * 1.8f) < 0.1f || Deep(w - e * 1.8f) < 0.1f || Deep(w + n * 1.8f) < 0.1f || Deep(w - n * 1.8f) < 0.1f) continue; bool near = false; foreach (int o in set) near |= (p.huts[o] - w).magnitude < 6.2f; if (near) continue; float cost = far ? -dp * 10f + r * 0.2f : r + (set.Count > 0 ? (p.huts[set[0]] - w).magnitude * 1.5f : 0f); if (cost < best && p.TownWhyNot(run, t, w) == null) { best = cost; at = w; } }
                    if (best > 1e8f) break; var g = p.TownGrab(run, t, true); p.TownMove(run, t, at); p.TownKeep(run, t, g); set.Add(h); Debug.Log($"[TW] hut {h} in {Deep(at):F1} m of water"); Draws(2);
                }
                Ok(set.Count >= 3, $"{set.Count} huts set down in the water"); Draws(4); Ok(nn.decksOn == set.Count, $"{nn.decksOn} decks, {nn.raftsOn} of them rafts"); Ok(nn.walksOn >= 1, $"{nn.walksOn} walkways");
                foreach (int h in set) { bool on = nn.DeckAt(p.huts[h], out float dh); d.world.WaterOver(p.huts[h], out float s); Ok(on && dh > s + 0.2f && dh < s + 1.2f, $"hut {h}'s deck is {dh - s:F2} m over the water"); Ok(Deep(p.huts[h]) > 0.25f, "and the lake's still under it"); Ok(nn.DeckAt(p.DoorSpot(run, h), out _), "its door opens on the deck"); }
                float R2 = d.world.BaseR; foreach (int h in set) { var dr = p.DoorSpot(run, h); bool way = false; for (int i = 0; i < 24; i++) { EvoPlanet.Frame(dr, out var e2, out var n2, out _); for (float r = 1f; r < 3.4f && !way; r += 0.3f) { var w = dr + (e2 * Mathf.Cos(i * 0.2618f) + n2 * Mathf.Sin(i * 0.2618f)) * r; way = nn.OnWalk(w); } } Ok(way, $"hut {h} has a way off its deck"); }
                foreach (int h in set) mid += p.huts[h]; mid /= Mathf.Max(1, set.Count);
            });
            q.Enqueue(() =>
            {   // a path of your own out into the water: a jetty; torches in the shallows
                Vector3 a = default, b = default; float bd = 1e9f; for (float r = 5f; r < 30f; r += 1f) for (int i = 0; i < 90; i++) { var dr = e * Mathf.Cos(i * 0.0698f) + n * Mathf.Sin(i * 0.0698f); var x = On(home + dr * r); if (Deep(x) > 0f) continue; var o = Vector3.ProjectOnPlane(mid - x, x.normalized).normalized; foreach (float tw in new[] { -0.7f, 0f, 0.7f }) { var g = Quaternion.AngleAxis(tw * 57f, x.normalized) * o; var y = On(x + g * 9f); if (Deep(On(x + g * 3f)) < 0.15f || Deep(On(x + g * 6f)) < 0.2f || Deep(y) < 0.25f || nn.DeckAt(y, out _, 2.5f) || nn.DeckAt(On(x + g * 6f), out _, 2f) || nn.DeckAt(On(x + g * 3f), out _, 1.5f)) continue; float c = (x - mid).magnitude; if (c < bd) { bd = c; a = On(x - g * 2f); b = y; } } }
                if (bd > 1e8f) { Debug.Log("[TW] no room for a jetty here"); } else { p.TownPick(run, EvoPossession.TownTool.Path); Ok(p.WallWhyNot(run, b, (bool)Call("WetFor", b)) == null, "a path may run out over the water"); p.customPaths.Add(new List<Vector3> { a, On((a + b) * 0.5f), b }); p.wallVersion++; p.TownPick(run, EvoPossession.TownTool.Arrange); Draws(5); Ok(nn.jettiesOn == 1, $"{nn.jettiesOn} jetty"); shore = b; }
                p.TownPick(run, EvoPossession.TownTool.Torch); int put = 0, tw0 = p.wallDraft.Count; for (float r = 2.5f; r < 14f && put < 3; r += 0.7f) for (int i = 0; i < 24 && put < 3; i++) { var w = On(mid + (e * Mathf.Cos(i * 0.2618f) + n * Mathf.Sin(i * 0.2618f)) * r); if (Deep(w) < 0.25f || Deep(w) > 1.3f || nn.DeckAt(w, out _, 0.5f)) continue; bool near = false; foreach (var t in p.wallDraft) near |= (t - w).magnitude < 5f; if (near) continue; if (p.WallWhyNot(run, w, (bool)Call("WetFor", w)) != null) continue; p.WallClick(run, w, false); put++; } p.TownFinish(run); p.TownPick(run, EvoPossession.TownTool.Arrange); p.townSel = default; Draws(5); Ok(put > 0, "torches go in the shallows"); Debug.Log($"[TW] {put} torches in the water; {nn.linked}");
            });
            bool fish = Array.IndexOf(Environment.GetCommandLineArgs(), "fish") >= 0;
            if (!fish) q.Enqueue(() =>
            {   // animals on the decks: they stand on the boards; one swimming in under a walkway swims on
                var l = new List<AnimalState>(); var an = d.GetType().GetField("animals", NP | System.Reflection.BindingFlags.Public).GetValue(d) as List<AnimalState>; int ok = 0, tried = 0; if (an != null) foreach (int h in set) { if (an.Count <= tried) break; var s = an[tried++]; s.p = p.DoorSpot(run, h); s.id = 900000 + tried; l.Add(s); } nn.OnDecks(l, null); for (int i = 0; i < l.Count; i++) { nn.DeckAt(l[i].p, out float h); var s = d.world.SpotAt(l[i], home); if (Mathf.Abs(s.ground - h) < 1e-3f && !s.wet) ok++; } Ok(ok == l.Count && ok > 0, $"{ok} of {l.Count} animals stand on the boards");
                if (l.Count > 0) { var s = l[0]; s.id = 990000; var o = s; foreach (float r in new[] { 5f, 6f, 7f }) for (int i = 0; i < 16; i++) { var w = p.huts[set[0]] + (e * Mathf.Cos(i * 0.3927f) + n * Mathf.Sin(i * 0.3927f)) * r; if (Deep(w) > 0.1f && !nn.DeckAt(w, out _)) o.p = w; } var one = new List<AnimalState> { o }; nn.OnDecks(one, null); one[0] = s; nn.OnDecks(one, null); Ok(d.world.SpotAt(s, home).wet, "one that swims in under the deck stays in the water"); }
                // some of them out on the boards for the stills (put back after)
                var was = new List<(int s, Vector3 p)>(); var prev = typeof(EvoPossession).GetField("prevPos", NP).GetValue(p) as double[]; int di = 0;
                void Put(int s, Vector3 u) { var v = EvoPlanet.ToSim(u.normalized * d.world.BaseR); for (int z = 0; z < 3; z++) { run.k.pos[s * 3 + z] = v[z]; if (prev != null) prev[s * 3 + z] = v[z]; } }
                for (int s = 0; s < SimKernel.MAXN && di < set.Count * 2; s++) { if (!run.k.alive[s] || s == p.Slot) continue; var at = EvoPlanet.ToUnity(new Vector3((float)run.k.pos[s * 3], (float)run.k.pos[s * 3 + 1], (float)run.k.pos[s * 3 + 2])); if ((at - home).magnitude > 30f) continue; was.Add((s, at)); int h = set[di / 2]; var ds = p.DoorSpot(run, h); var f = Vector3.ProjectOnPlane(ds - p.huts[h], ds.normalized).normalized; Put(s, ds + f * 0.35f + Vector3.Cross(ds.normalized, f) * (di % 2 == 0 ? 0.9f : -0.9f)); di++; } Debug.Log($"[TW] {di} put on the decks for the stills"); Draws(2);
                Call("TownFrameAll"); Shot("50_water_village"); var up = mid.normalized; var o2 = Vector3.ProjectOnPlane(home - mid, up).normalized; var sd = Vector3.Cross(up, o2);
                Photo("51_water", mid, sd * 13f - o2 * 3f, 4.5f, 0.6f); Photo("52_water_b", mid, -sd * 11f - o2 * 7f, 3f, 0.8f); Photo("53_from_shore", mid, o2 * 13f + sd * 4f, 3.2f, 0.8f);
                for (int i = 0; i < set.Count; i++) { var h = p.huts[set[i]]; var f = Vector3.ProjectOnPlane(p.DoorSpot(run, set[i]) - h, h.normalized).normalized; var c = Vector3.Cross(h.normalized, f); Photo("54_hut" + i, h, f * 5.5f + c * (i % 2 == 0 ? 4.5f : -4.5f), 2.2f, 0.9f); }
                {   // the boards close to
                    var lo = nn.LooseEnds(); Ok(lo.Count <= nn.jettiesOn, $"at the photos: {string.Join("; ", lo)}"); foreach (int hh in set) { var pf = Vector3.ProjectOnPlane(p.DoorSpot(run, hh) - p.huts[hh], p.huts[hh].normalized); Debug.Log($"[TW] hut {hh} at {p.huts[hh] - home}, door toward {pf}, deck {nn.DeckAt(p.huts[hh], out float dhh)} {dhh:F2}, drawn {nn.DeckDrawn(hh)}"); }
                    int h = set[0]; var c = p.huts[h]; var f = Vector3.ProjectOnPlane(p.DoorSpot(run, h) - c, c.normalized).normalized; var s = Vector3.Cross(c.normalized, f); Photo("58_boards_deck", c + f * 2.2f, f * 2.2f + s * 1.6f, 1.5f, 0.45f); Photo("58_boards_side", c + s * 1.8f, s * 3.2f + f * 1f, 0.9f, 0.4f);
                    var ws = d.world.nests.ways; var wk = ws.Where(q => q.to >= 0 && nn.OnWalk(q.p)).Select(q => q.p).ToList(); if (wk.Count > 0) { var m = On(wk[wk.Count / 2]); var sd3 = Vector3.Cross(m.normalized, Vector3.ProjectOnPlane(m - home, m.normalized).normalized); Photo("58_boards_walk", m, sd3 * 2.4f + (home - m).normalized * 1.4f, 1.7f, 0.5f); }
                }
                if (shore != default) Photo("58_boards_jetty", On(shore), sd * 2.2f - o2 * 1.2f, 1.9f, 0.5f);
                if (shore != default) Photo("55_jetty", On(shore), sd * 6f - o2 * 2.5f, 2.4f, 0.8f);
                {   // a raft (the lake here is shallow: as if it weren't)
                    int h = set[set.Count - 1]; EvoNests.raftFrom = 0.35f; p.wallVersion++; Draws(4); Ok(nn.raftsOn >= 1, $"{nn.raftsOn} rafts"); foreach (int o in set) if (nn.RaftAt(o)) h = o; var c = p.huts[h]; var f = Vector3.ProjectOnPlane(p.DoorSpot(run, h) - c, c.normalized).normalized; var s = Vector3.Cross(c.normalized, f); Photo("56_raft", c, f * 5.5f + s * 4.5f, 2f, 0.7f); Photo("56_raft_b", c, f * -4f - s * 6f, 1.6f, 0.7f); EvoNests.raftFrom = 1.5f; p.wallVersion++; Draws(3);
                }
                foreach (var (s, at) in was) Put(s, at); Draws(1);
            });
            if (!fish) q.Enqueue(() => WaysCheck(set)); q.Enqueue(() => FishCheck(set, fish ? 20 : 2, fish));
            q.Enqueue(() =>
            {   // back on land, as it was
                while (p.customPaths.Count > had) p.customPaths.RemoveAt(p.customPaths.Count - 1); p.wallVersion++; int guard = 0; while (p.CanUndo && guard++ < 60) p.TownUndo(run); Draws(6); Ok(nn.decksOn == 0 && nn.walksOn == 0, "undone: nothing's left on the water");
            });
        }
    }
}
