# Galapagos

An evolution sim and game in Unity (6000.6.4f1): creatures evolve on a living planet while you watch, or you take one
over and play. The project lives in `Assets/EvolutionReplay` (see its [README](Assets/EvolutionReplay/README.md)).

## Builds

Builds are made by GitHub Actions for Windows, Mac and Linux and uploaded to itch.io. Get them there, from
[Releases](../../releases) or from a run's artifacts on the [Actions](../../actions/workflows/build.yml) tab.

| Platform | Status |
|---|---|
| Windows 64-bit | **Supported**: the only build that is tested |
| Mac (`- Untested`) | **Unsupported**: exported, but never tested. Not signed: right-click the app and choose Open, or run `xattr -cr Galapagos.app` |
| Linux 64-bit (`- Untested`) | **Unsupported**: exported, but never tested. Run `./Galapagos` from the extracted folder |

Mac and Linux builds may not run, or may run with missing or broken graphics. Issues with them are welcome but may not be fixed.
