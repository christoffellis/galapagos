---
name: unity-batch
description: Compile-check and run Unity headless for this project (Drones, Unity 6000.6.4f1) — fast dotnet compile of the EvolutionReplay assemblies, batch-mode Unity runs with -executeMethod, log grepping, the editor lockfile, stale Unity.exe processes, and keeping all temp/log output on D:. Use whenever C# under Assets/ was changed and needs verifying, or any Editor method (SimMenu, *Shots, TreeMenu, EvoStudioCheck) must run from the command line.
---

# Unity batch work (Drones project)

C: is full. Every temp file, log, build output and NuGet cache goes on D: — scratch root is
`D:/Unity Projects/_claude_scratch`. Never write to `%TEMP%` on C:.

Paths:
- Unity: `/d/Program Files/Unity/Hub/Editor/6000.6.4f1/Editor/Unity.exe`
- dotnet (Unity's bundled SDK): `/d/Program Files/Unity/Hub/Editor/6000.6.4f1/Editor/Data/DotNetSdk/dotnet.exe`
- Project: `D:/Unity Projects/Drones`; headless harness copies: `_claude_scratch/EvoHarness{,2,3,4}`

## 1. Pick the cheapest check that proves the change

| Need | Use | Cost |
|---|---|---|
| Does EvolutionReplay Runtime compile? | dotnet build (below) | ~10-30 s, works while the editor is open |
| Editor scripts / asmdef / other assemblies compile? | batch Unity on a harness copy, or on the main project if the editor is closed | 1-3 min |
| Behaviour (sim results, renders) | `-executeMethod` run | minutes |

Prefer the fastest one; escalate only when it can't answer the question.

### Fast compile (Runtime assembly)

```sh
sh "/d/Unity Projects/_claude_scratch/chains/build.sh"                 # EvolutionReplay.csproj
sh "/d/Unity Projects/_claude_scratch/chains/build.sh" EvolutionReplay.Editor.csproj
```
`build.sh` first runs `syncproj.py`, which adds new Runtime `.cs` files to the Unity-generated csproj (Unity only
regenerates it when the editor refreshes). It prints only `error` lines and `Build succeeded`. New files under
`Editor/` are not synced — if the Editor csproj misses a file, use a batch Unity compile instead.

## 2. Batch Unity runs

Check the main project is free first:
```sh
ls "/d/Unity Projects/Drones/Temp/UnityLockfile" 2>/dev/null && tasklist //FI "IMAGENAME eq Unity.exe" //V
```
If the user's editor has the project open, do **not** batch-run the main project (it fails with "another instance is
running") and do not kill their editor. Run in a harness copy instead (sync scripts first, see the `evo-experiment`
skill) or ask the user to close the editor.

Main project, via the wrapper (sets TEMP to D:, greps the log):
```sh
sh "/d/Unity Projects/_claude_scratch/unity.sh" <logname> -executeMethod <Namespace.Class.Method> [args] -quit
sh "/d/Unity Projects/_claude_scratch/unity_gfx.sh" <logname> ...   # same but WITH graphics, for render/screenshot methods
```
`unity.sh` adds `-nographics`; anything that renders (EvoStoryShots, EvoCreatorShots, EvoIdleShots, TreeShots,
RiverShots, TreeLineup) needs `unity_gfx.sh`. Log lands at `_claude_scratch/<logname>.log`.

Rules:
- Always pass `-quit` with `-executeMethod`, and `-logFile` (the wrappers do).
- Long runs: launch with `run_in_background` and wait for the notification; don't poll or sleep.
- One Unity process per project folder at a time. For parallel work use the four harness copies.
- After the run, report: exit code, count of `error CS`, any `Exception` lines. Read the actual log lines around an
  error before diagnosing — don't guess from the summary grep.

## 3. Stale processes

A crashed batch run can leave `Unity.exe` holding a lockfile. Identify before killing:
```powershell
Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Select ProcessId, CommandLine
```
Kill only processes whose command line contains `-batchmode` **and** a path you launched (a harness or a
`-logFile` under `_claude_scratch`). Never kill an interactive editor (no `-batchmode`) — that's the user's session.

## 4. Gotchas
- Unity's generated `.csproj` files are stale until the editor refreshes; trust batch Unity over csproj when they disagree.
- Scene/`.meta` churn from batch runs on the main project: check `git status` afterwards and don't commit unintended
  `EvolutionReplay.unity` or `.meta` changes.
- `-nographics` runs can't create RenderTextures meaningfully — blank PNGs mean you used the wrong wrapper.
