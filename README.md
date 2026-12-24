# Galapagos

An evolution sim and game in Unity (6000.6.4f1): creatures evolve on a living planet while you watch, or you take one
over and play. The project lives in `Assets/EvolutionReplay`. Its [README](Assets/EvolutionReplay/README.md) is an index: it says which doc covers each area
(the sim, bodies, world, game, tribal stage, builds...) and which code to start in.

## Builds

Every push to `main` is a release: GitHub Actions builds Windows, Mac and Linux, tags the commit with the next
semantic version (from [Conventional Commits](https://www.conventionalcommits.org): `feat:` minor, `fix:` patch,
`!` or `BREAKING CHANGE:` major; first release 1.0.0) and uploads it. Get the builds on
[itch.io](https://christoffellis.itch.io/galapagos) (the last three releases) or from [Releases](../../releases)
(all of them).

| Platform | Status |
|---|---|
| Windows 64-bit | **Supported**: the only build that is tested |
| Mac (`- Untested`) | **Unsupported**: exported, but never tested. Not signed: right-click the app and choose Open, or run `xattr -cr Galapagos.app` |
| Linux 64-bit (`- Untested`) | **Unsupported**: exported, but never tested. Run `./Galapagos` from the extracted folder |

Mac and Linux builds may not run, or may run with missing or broken graphics. Issues with them are welcome but may not be fixed.
