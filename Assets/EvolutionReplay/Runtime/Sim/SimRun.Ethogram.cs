// The ethogram: a record of what every animal senses and does, for measuring behaviour (SimConfig.ethogramEvery).
//
// On every ethogramEvery-th tick the kernel keeps each animal's 33+ brain inputs, its 5 outputs and a few extras (ethIn,
// ethOut, ethX: see SimKernel.ethNow), and this writes one record per living animal to ethogram.bin. ethogram.json gives
// the layout. Nothing here changes the sim: no state is written back and no dice are rolled, so a run with the
// ethogram on is the same run as without it.
// Analysis (scripts outside the project, e.g. _claude_scratch/ethogram/ethogram.py) asks conditional questions of it:
// does a thirsty animal turn toward water, a grazer slow near a warning-coloured plant, kin flee after a call?
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        const int ETH_HEAD = 4 * 4 + 12 * 4;
        // extras written here (not by the kernel): lifetime toxin; how far the lived brain has moved from the inherited one
        // (RMS per weight); the speed output's answer to colour (heading for violet fruit minus red fruit, on the
        // animal's inputs now) by the lived brain and by the inherited one (their difference is what it learned); its
        // learn and social genes
        // ... and what learning changed in what it does now: lived minus inherited turn, speed and call outputs
        // ... and the answer to a hunter's colour: speed with the nearest animal coloured like today's hunters (their mean colour) minus
        // coloured like itself, by the lived and the inherited brain
        const int ETH_MORE = 11;       // int32 tick, id, parent, age; float32 x, y, z, energy, speed, poison, diet, r, g, b, clutch, action
        BinaryWriter ethLog;
        byte[] ethBuf;

        readonly double[] cueX = new double[NI];
        /// <summary>The speed output heading for violet fruit minus red fruit, for this animal's inputs now, by brain w.</summary>
        double CueSpeed(Unity.Collections.NativeArray<double> w, int i)
        {
            for (int q = 0; q < NI; q++) cueX[q] = k.ethIn[i * NI + q];
            if (k.ethX[i * SimKernel.ETH_X + 4] < 0) return 0.0;          // only when it is heading for a plant
            double v = 2 * Math.PI * TOX_HUE, r = 2 * Math.PI * 0.97;    // violet vs. red (the founding bushes' fruit)
            cueX[33] = Math.Cos(v); cueX[34] = Math.Sin(v); double on = Speed(w, i);
            cueX[33] = Math.Cos(r); cueX[34] = Math.Sin(r); return on - Speed(w, i);
        }
        readonly double[] outL = new double[NO], outB = new double[NO], hidS = new double[NH];
        void Outs(Unity.Collections.NativeArray<double> w, int i, double[] o)
        {
            int wb = i * NWB;
            for (int h = 0; h < NH; h++) { double a = 0; for (int q = 0; q < NI; q++) a += w[wb + q * NH + h] * cueX[q]; hidS[h] = Math.Tanh(a); }
            for (int c = 0; c < NO; c++) { double s = 0; for (int h = 0; h < NH; h++) s += w[wb + NI * NH + h * NO + c] * hidS[h]; o[c] = Math.Tanh(s); }
        }
        readonly double[] hunterCol = { 0.85, 0.22, 0.18 };   // the living meat eaters' mean colour (updated each ethogram tick)
        double FleeSpeed(Unity.Collections.NativeArray<double> w, int i)
        {
            for (int q = 0; q < NI; q++) cueX[q] = k.ethIn[i * NI + q];
            cueX[35] = 2 * hunterCol[0] - 1; cueX[36] = 2 * hunterCol[1] - 1; cueX[37] = 2 * hunterCol[2] - 1; double h = Speed(w, i, false);
            int gi = i * NG;
            cueX[35] = 2 * k.genes[gi + 12] - 1; cueX[36] = 2 * k.genes[gi + 13] - 1; cueX[37] = 2 * k.genes[gi + 14] - 1;
            return h - Speed(w, i, false);
        }
        double Speed(Unity.Collections.NativeArray<double> w, int i) => Speed(w, i, false);
        double Speed(Unity.Collections.NativeArray<double> w, int i, bool unused)
        {
            int wb = i * NWB; double s = 0;
            for (int h = 0; h < NH; h++)
            {
                double a = 0; for (int q = 0; q < NI; q++) a += w[wb + q * NH + h] * cueX[q];
                s += w[wb + NI * NH + h * NO + 1] * Math.Tanh(a);
            }
            return Math.Tanh(s);
        }

        // Lamarck check (ethogram runs): at each birth, over the mother's weights where her lived brain differs from her
        // inherited one (she learned there), count the newborn's weights that equal the inherited value exactly and those that
        // equal the learned value. Inheritance must give learned = 0 (unmutated weights are exact copies).
        public long lamInherited, lamLearned, lamBirths;
        void LamarckCheck(int c)
        {
            long pid = k.parent[c]; if (pid < 0) return;
            int m = -1;
            for (int j = 0; j < MAXN; j++) if (k.alive[j] && k.ids[j] == pid) { m = j; break; }
            if (m < 0) return;
            lamBirths++;
            for (int q = 0; q < NWB; q++)
            {
                double g = k.gbrain[m * NWB + q], l = k.brain[m * NWB + q], v = k.gbrain[c * NWB + q];
                if (g == l) continue;
                if (v == g) lamInherited++; else if (v == l) lamLearned++;
            }
        }

        void EthogramTick()
        {
            int X = SimKernel.ETH_X, rec = ETH_HEAD + 4 * (NI + NO + X + ETH_MORE);
            if (ethLog == null)
            {
                ethLog = new BinaryWriter(File.Create(Path.Combine(cfg.outDir, "ethogram.bin")));
                ethBuf = new byte[rec * 1024];
                var j = new StringBuilder();
                j.Append("{\n \"record\": ").Append(rec).Append(", \"every\": ").Append(cfg.ethogramEvery);
                j.Append(", \"ni\": ").Append(NI).Append(", \"no\": ").Append(NO).Append(", \"nx\": ").Append(X + ETH_MORE);
                j.Append(",\n \"head\": [\"tick\", \"id\", \"parent\", \"age\", \"x\", \"y\", \"z\", \"energy\", \"speed\", \"poison\", \"diet\", \"r\", \"g\", \"b\", \"clutch\", \"action\"]");
                j.Append(",\n \"head_types\": \"4 x int32 then 12 x float32\"");
                j.Append(",\n \"extras\": [\"target_toxin\", \"food_dist\", \"animal_dist\", \"parent_dist\", \"target_kind\", \"tox_taken\", \"learned_dist\", \"cue_lived\", \"cue_born\", \"learn\", \"social\", \"d_turn\", \"d_speed\", \"d_call\", \"flee_lived\", \"flee_born\"]");
                j.Append(",\n \"toxins\": ").Append(cfg.toxins ? "true" : "false").Append(", \"toxin_off\": ").Append(cfg.toxinOff).Append(", \"toxin_harm\": ").Append(cfg.toxinHarm.ToString(CultureInfo.InvariantCulture));
                j.Append(",\n \"day\": ").Append(SimPlanet.DAY).Append(", \"year\": ").Append(SimPlanet.YEAR).Append(", \"young\": ").Append(SimKernel.YOUNG);
                j.Append(", \"kin_cd\": ").Append(SimKernel.KIN_CD.ToString(CultureInfo.InvariantCulture)).Append("\n}\n");
                File.WriteAllText(Path.Combine(cfg.outDir, "ethogram.json"), j.ToString());
            }
            {   // what hunters look like now (they evolve their colour too)
                double hr = 0, hg = 0, hb = 0; int hn = 0;
                for (int i = 0; i < MAXN; i++)
                    if (k.alive[i] && k.genes[i * NG + 7] > 0.6) { hr += k.genes[i * NG + 12]; hg += k.genes[i * NG + 13]; hb += k.genes[i * NG + 14]; hn++; }
                if (hn > 0) { hunterCol[0] = hr / hn; hunterCol[1] = hg / hn; hunterCol[2] = hb / hn; }
            }
            int n = 0;
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                if (n == 1024) { ethLog.Write(ethBuf, 0, n * rec); n = 0; }
                int o = n * rec, gi = i * NG;
                void I(int v) { System.BitConverter.TryWriteBytes(new System.Span<byte>(ethBuf, o, 4), v); o += 4; }
                void F(double v) { System.BitConverter.TryWriteBytes(new System.Span<byte>(ethBuf, o, 4), (float)v); o += 4; }
                I((int)tick); I((int)k.ids[i]); I((int)k.parent[i]); I((int)k.age[i]);
                F(k.pos[i * 3]); F(k.pos[i * 3 + 1]); F(k.pos[i * 3 + 2]);
                F(k.energy[i] / k.stats[i * NS + 3]); F(k.last_spd[i]); F(k.poison[i]); F(k.genes[gi + 7]);
                F(k.genes[gi + 12]); F(k.genes[gi + 13]); F(k.genes[gi + 14]);
                F(k.nestOf[i] >= 0 ? 1 : 0); F(k.act[i] >> 8);
                for (int q = 0; q < NI; q++) F(k.ethIn[i * NI + q]);
                for (int q = 0; q < NO; q++) F(k.ethOut[i * NO + q]);
                for (int q = 0; q < X; q++) F(k.ethX[i * X + q]);
                F(k.toxTaken[i]);
                double d2 = 0; for (int q = 0; q < NWB; q++) { double dq = k.brain[i * NWB + q] - k.gbrain[i * NWB + q]; d2 += dq * dq; }
                F(Math.Sqrt(d2 / NWB));
                F(CueSpeed(k.brain, i) ); F(CueSpeed(k.gbrain, i));
                F(k.genes[gi + SimKernel.G_LEARN]); F(k.genes[gi + SimKernel.G_SOCIAL]);
                for (int q = 0; q < NI; q++) cueX[q] = k.ethIn[i * NI + q];
                Outs(k.brain, i, outL); Outs(k.gbrain, i, outB);
                F(outL[0] - outB[0]); F(outL[1] - outB[1]); F(outL[4] - outB[4]);
                F(FleeSpeed(k.brain, i)); F(FleeSpeed(k.gbrain, i));
                n++;
            }
            if (n > 0) ethLog.Write(ethBuf, 0, n * rec);
        }
    }
}
