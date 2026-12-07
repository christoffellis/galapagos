---
name: evo-experiment
description: Run and analyse headless EvolutionReplay simulation experiments — A/B arms across seeds on the four parallel harness copies (prun.sh), determinism (bit-identical) checks, live-loop profiling, and the Python analysis scripts (ethogram, compare, seeds, stab, predation, learn, bodyplan). Use when testing whether a sim/genome/behaviour change works, tuning a parameter, comparing settings, checking a refactor didn't change results, or measuring sim speed.
---

# EvolutionReplay experiments

Scratch root: `D:/Unity Projects/_claude_scratch` (call it `$X`). Harness and analysis docs: `$X/ethogram/README.md`.
For compiling and Unity process hygiene see the `unity-batch` skill.

## Design the experiment before running it

1. State the question and the metric that answers it (e.g. "do hunters survive past tick 20k" → `stab.py` minimum
   hunters after the founding crash).
2. **Seeds:** `-simSeed` is the planet, `-simLife` is the plants'/animals' dice. Compare arms on the *same* planet with
   several life seeds (≥3, usually 4-5); one run proves nothing — variance between life seeds is large.
3. Arms differ by flags only. Flags are parsed in `Assets/EvolutionReplay/Editor/SimMenu.cs` (`Config`) — read it to
   find the flag for a setting, or add one there (default = current behaviour) rather than editing constants.
4. Pick ticks to fit the question: 3k for smoke/determinism, 15-30k for behaviour, 40k+ for long-run stability.
   Add `-simEtho N` (sample every N ticks) when the ethogram/learning scripts are needed.

## Run

Write a batch file (one run per line, first token = run name, convention `<prefix>_<arm>_s<seed>` or `..._L<life>`):
```
m_old_L1 -simSeed 2 -simLife 1 -simTicks 15000 -simEtho 200
m_new_L1 -simSeed 2 -simLife 1 -simTicks 15000 -simEtho 200 -simShapeMate 1
```
Put it in `$X/ethogram/` and launch in the background:
```sh
sh "$X/ethogram/prun.sh" "$X/ethogram/batchNN.txt" 4
```
- `prun.sh` copies Runtime, Runtime/Sim, Runtime/Trees(+View) and Editor scripts into each harness, deals lines
  round-robin, runs one Unity per harness, and appends `-simReplay 0`. Don't use the older `evo_sync.sh`/`evo_ab.sh`
  (they skip Runtime/Trees).
- Outputs: `$X/ethogram/runs/<name>/` (`census.csv`, `summary.json`, `events.log`, `lineage.bin`, `ethogram.*`, ...).
  Logs: `runs/_harness<k>.log`. Each line logs `BATCH DONE <name>` or `BATCH FAILED <name>`.
- When it finishes, check the per-harness summary line (exit, `error CS`, done, failed) before analysing. A compile
  error in a harness means every run on it is missing.
- The main project's editor can stay open — harnesses are separate projects.

## Analyse (`python <script>` from `$X/ethogram`)

| Script | Answers |
|---|---|
| `compare.py runA runB ...` | side-by-side ethogram + census trends (runs `ethogram.py` if needed) |
| `seeds.py prefix arm1,arm2 seed1,seed2` | mean ± sd per arm across seeds |
| `stab.py label:r1,r2 ...` | population/hunter stability, predation share, fear responses |
| `predation.py runs...` | hunting, who dies of it, prey fear |
| `learn.py`, `learn_general.py`, `learn_summary.py`, `instinct.py` | in-life learning, imitation, assimilation |
| `bodyplan.py runs...` | body-plan diversity over time |
| `diag.py toxic control` | toxin-avoidance diagnosis |
| `morphexport.py`, `morphtest.py` | what EvoMorphs would build/group at a tick |

Report results as a table with mean ± sd and n; say plainly when the difference is inside the seed noise. If the
user wants a chart, use the `dataviz` skill.

## Determinism / refactor check

A pure refactor or optimisation must not change results. Run the same config on the working tree and on `HEAD`:
```sh
sh "$X/ethogram/detcheck.sh" <label> [ticks]     # harness 1 = working tree, harness 2 = HEAD's SimKernel/SimRun/LimbChains
cmp -s runs/<label>_h1/census.csv runs/<label>_h2/census.csv && echo IDENTICAL
```
Compare `census.csv`, `lineage.bin` and `events.log`. If the refactor touched other sim files, edit the file list in
`detcheck.sh` (or copy it) so harness 2 gets those from HEAD too. Any difference = behaviour change; find it before
claiming "no functional change".

## Profiling

```sh
sh "$X/prof/prof.sh" <label> [-simSeed 5 -simTicks 20000 -profFrameMs 250]
```
Runs `SimMenu.ProfileLive` in harness 1 and prints the `[EvoProf]` phase table. Compare against a baseline label run
from the same commit; pair every speed-up with a determinism check.

## Hygiene
- Runs are large; delete runs from abandoned experiments, and keep only the runs a conclusion depends on.
- Record conclusions (not raw numbers) in the relevant memory file / PROGRESS doc so the experiment isn't re-run.
