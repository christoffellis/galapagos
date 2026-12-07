using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Headless check of the den studio's node placement (batch mode, no graphics): for real animals from a short
    /// sim, move each limb's root onto a socket and each joint to a point, the way the studio's drags do
    /// (EvoReplayDirector.Creator.Drag), rebuild the body, and measure how far each node landed from where it was put
    /// (as a share of the body's size). -executeMethod EvolutionReplay.Editor.EvoStudioCheck.Run [-evoOut file]</summary>
    public static class EvoStudioCheck
    {
        public static void Run()
        {
            var log = new StringBuilder();
            string outFile = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("Temp/studio_check.txt");
            try
            {
                var cfg = new SimConfig { seed = 2, lifeSeed = 1, ticks = 400, outDir = Path.GetFullPath("Temp/studio_check_run") };
                using var run = new SimRun(cfg);
                for (int t = 0; t < 300; t++) run.Tick();
                int tested = 0;
                for (int i = 0; i < SimKernel.MAXN && tested < 6; i++)
                {
                    if (!run.k.alive[i]) continue;
                    var d = new EvoCreatorDesign();
                    d.Reset(ref run.k, i, null);
                    bool anyChain = false;
                    for (int c = 0; c < LimbChains.MAXC; c++) anyChain |= d.Present(c);
                    if (!anyChain) continue;
                    if (i % 7 != 0 && tested > 0) continue;       // a spread of animals, not just the first few
                    tested++;
                    log.AppendLine($"=== animal slot {i} id {run.k.ids[i]}");
                    CheckAnimal(d, log);
                }
            }
            catch (Exception e) { log.AppendLine("FAILED " + e); }
            File.WriteAllText(outFile, log.ToString());
            Debug.Log("[studio check]\n" + log);
            if (Application.isBatchMode) EditorApplicationExit(0);
        }

        static void EditorApplicationExit(int code) => UnityEditor.EditorApplication.Exit(code);

        static void CheckAnimal(EvoCreatorDesign d, StringBuilder log)
        {
            var studio = new EvoStudio();
            var shape = new CreatureBlueprint { line = true };
            var edits = new EvoCreatorDesign.Edit[LimbChains.MAXC];
            for (int c = 0; c < edits.Length; c++) edits[c] = d.Neutral(c);
            var row = d.Designed(edits);
            studio.Show(row, 1, shape);
            float size = Mathf.Max(0.05f, studio.bounds.extents.magnitude);
            var rng = new System.Random(5);
            foreach (var limb in EvoStudio.Limbs(studio.shapeNow))
            {
                int c = limb.chain;
                string kind = limb.leg ? "leg" : "limb";
                // ---- the root: put on a socket (as PickSocket gives it), measured against that socket's point on the
                //      body before (where you pointed) and after (where the skin now is)
                for (int trial = 0; trial < 3; trial++)
                {
                    var before = studio.shapeNow;
                    int iu = rng.Next(8, CreatureShape.SockU - 8), it = limb.leg ? rng.Next(2, 10) : rng.Next(16, 30);
                    int k = iu * CreatureShape.SockT + it;
                    var pointed = before.sockets[k];
                    var e = edits[c];
                    float su = iu / (float)(CreatureShape.SockU - 1), sth = it / (float)(CreatureShape.SockT - 1);
                    e.u = su; e.th = sth; edits[c] = e; shape.rootFree[c] = 1f; shape.rootSide[c] = 1f; shape.Touch();
                    row = d.Designed(edits, row);
                    studio.Show(row, 1, shape);
                    var after = EvoStudio.Limbs(studio.shapeNow).Find(x => x.chain == c);
                    if (after == null) { log.AppendLine($"  chain {c} {kind} root -> ({su:0.00},{sth:0.00}): limb gone (changed kind?)"); continue; }
                    var root = Nearest(after, pointed);
                    var skin = studio.shapeNow.sockets[k];
                    log.AppendLine($"  chain {c} {kind}{(after.leg ? "" : "->limb")} root -> ({su:0.00},{sth:0.00}): off the pointed spot {100f * (root - pointed).magnitude / size:0.0}%, off the skin there now {100f * (root - skin).magnitude / size:0.0}%");
                }
                // ---- each joint and the end: to a point nearby (as at a fixed camera depth), bend + stretch as Drag does
                var cur = EvoStudio.Limbs(studio.shapeNow).Find(x => x.chain == c);
                if (cur == null) continue;
                int si = cur.sideSign.IndexOf(1f); if (si < 0) si = 0;
                for (int j = 1; j < cur.sides[si].Count; j++)
                {
                    cur = EvoStudio.Limbs(studio.shapeNow).Find(x => x.chain == c);
                    if (cur == null || j >= cur.sides[si].Count) break;
                    var pts = cur.sides[si];
                    float sign = cur.sideSign[si];
                    var P = Mirror(pts[j - 1], sign); var C = Mirror(pts[j], sign);
                    var target = C + new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() * 0.6f - 0.2f, (float)rng.NextDouble() * 0.4f - 0.2f) * 0.25f * size;
                    var curV = C - P; var v = target - P;
                    var shape0 = shape.Clone(); var e0 = edits[c].Clone();
                    int bi = CreatureBlueprint.I(c, j - 1);
                    shape.bend[bi] = Quaternion.FromToRotation(curV.normalized, v.normalized) * shape0.bend[bi];
                    var e = edits[c];
                    if (cur.leg)
                    {
                        float sum = 0; for (int q = 0; q + 1 < pts.Count; q++) sum += (pts[q + 1] - pts[q]).magnitude;
                        e.lenMul = Math.Max(0.2, Math.Min(d.MaxLenMul(c), e0.lenMul * (sum - curV.magnitude + v.magnitude) / sum));
                    }
                    else e.segLen[j - 1] = Math.Max(d.MinSegLen(c, j - 1, e.lenMul), Math.Min(d.MaxSegLen(c, j - 1, e.lenMul), e0.segLen[j - 1] * v.magnitude / curV.magnitude));
                    edits[c] = e; shape.Touch();
                    row = d.Designed(edits, row);
                    studio.Show(row, 1, shape);
                    if (cur.leg)
                        for (int it = 0; it < 4; it++)
                        {   // as SettleLeg does on letting go
                            var l = EvoStudio.Limbs(studio.shapeNow).Find(x => x.chain == c);
                            if (l == null || j >= l.sides[si].Count) break;
                            Vector3 P1 = Mirror(l.sides[si][j - 1], l.sideSign[si]), got1 = Mirror(l.sides[si][j], l.sideSign[si]);
                            Vector3 want = target - P + P1, g1 = got1 - P1, w1 = want - P1;
                            if ((got1 - want).magnitude < 0.004f * size) break;
                            shape.bend[bi] = Quaternion.FromToRotation(g1.normalized, w1.normalized) * shape.bend[bi];
                            var e2 = edits[c]; e2.lenMul = Math.Max(0.2, Math.Min(d.MaxLenMul(c), e2.lenMul * w1.magnitude / g1.magnitude)); edits[c] = e2;
                            shape.Touch(); row = d.Designed(edits, row); studio.Show(row, 1, shape);
                        }
                    var now = EvoStudio.Limbs(studio.shapeNow).Find(x => x.chain == c);
                    if (now == null || si >= now.sides.Count || j >= now.sides[si].Count) { log.AppendLine($"  chain {c} {kind} joint {j}: limb changed shape"); continue; }
                    var got = Mirror(now.sides[si][j], now.sideSign[si]);
                    var gotP = Mirror(now.sides[si][j - 1], now.sideSign[si]);
                    if (!cur.leg)
                    {
                        var sb = new StringBuilder("    genes len:");
                        for (int q = 0; q < LimbChains.MAXS; q++) sb.Append($" {row[LimbChains.Off(c) + LimbChains.LEN + q]:0.000}");
                        sb.Append(" | segLen:"); foreach (var x in edits[c].segLen) sb.Append($" {x:0.00}");
                        sb.Append(" | built:"); var bs = now.sides[si]; for (int q = 0; q + 1 < bs.Count; q++) sb.Append($" {(bs[q + 1] - bs[q]).magnitude:0.000}");
                        sb.Append($" | wanted seg {j - 1}: {v.magnitude:0.000} (was {curV.magnitude:0.000})");
                        log.AppendLine(sb.ToString());
                    }
                    log.AppendLine($"  chain {c} {kind} joint {j}/{pts.Count - 1}: off target {100f * (got - target).magnitude / size:0.0}%, from its base {100f * ((got - gotP) - (target - P)).magnitude / size:0.0}% (moved {100f * (target - C).magnitude / size:0.0}%), its base moved {100f * (gotP - P).magnitude / size:0.0}%, direction off {Vector3.Angle(got - gotP, target - P):0}deg, length {(got - gotP).magnitude / Mathf.Max(1e-4f, (target - P).magnitude):0.00}x");
                }
            }
        }

        static Vector3 Mirror(Vector3 p, float sign) => sign < 0 ? new Vector3(p.x, p.y, -p.z) : p;

        /// <summary>The root of the limb's side nearest a point (either side; the left mirrored back).</summary>
        static Vector3 Nearest(EvoStudio.Limb l, Vector3 p)
        {
            Vector3 best = l.sides[0][0]; float bd = 1e9f;
            for (int s = 0; s < l.sides.Count; s++)
            {
                var r = Mirror(l.sides[s][0], l.sideSign[s]);
                if ((r - p).sqrMagnitude < bd) { bd = (r - p).sqrMagnitude; best = r; }
            }
            return best;
        }
    }
}
