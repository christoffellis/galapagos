# Builds and releases

CI (GameCI on GitHub Actions), semantic versions from commits, itch.io upload, manual builds, shader stripping.

Part of the [Evolution Replay docs](../README.md).

**Contents** (search for the label to jump to it):

- Releases
- itch.io
- By hand
- Shaders

## Builds

GitHub Actions builds the player (`.github/workflows/build.yml`, GameCI on Linux runners) for three platforms.

| Platform | Download | Status |
|---|---|---|
| Windows 64-bit | `Galapagos-Windows64-<version>` | **Supported**: the only build that is tested |
| Mac | `Galapagos-Mac-<version> - Untested` | **Unsupported**: exported automatically but never tested. Not signed: right-click the app and choose Open, or `xattr -cr Galapagos.app` |
| Linux 64-bit | `Galapagos-Linux64-<version> - Untested` | **Unsupported**: exported automatically but never tested. Run `./Galapagos` |

**Releases.** Every push to `main` (except Markdown-only ones) is a release. Its version comes from the commit
messages since the last `v*` tag, which follow [Conventional Commits](https://www.conventionalcommits.org):

| Commits since the last release include | Bump | Example |
|---|---|---|
| `feat!:` / `fix!:` (any type with `!`) or a `BREAKING CHANGE:` footer | major | 1.4.2 → 2.0.0 |
| `feat:` | minor | 1.4.2 → 1.5.0 |
| anything else (`fix:`, `chore:`, ...) | patch | 1.4.2 → 1.4.3 |

The first release is 1.0.0. When the builds pass, the commit is tagged `vX.Y.Z` and a GitHub Release is published
with the three files; the version is also the game's `Application.version`. Pushing a `v*` tag yourself builds that
exact version.

**itch.io.** Each release is uploaded to [itch.io](https://christoffellis.itch.io/galapagos) with butler, and
the page keeps the last three releases in a fixed order: the channel `windows` holds the latest build,
`windows-previous-1` the release before and `windows-previous-2` the one before that (the same for `mac-untested`
and `linux-untested`). butler can't move or delete builds, so each release re-pushes the older builds one slot down
from their GitHub Release files (only the differences are sent). Set the uploads' titles and order once on the
itch dashboard; they stay. The number of slots is `ITCH_SLOTS` in the workflow. Needs the `BUTLER_API_KEY` secret
and the `ITCH_GAME` repo variable (`christoffellis/galapagos`).

**By hand.** **Actions → Build → Run workflow** builds any branch as `<next version>-pre.<commit>`, with no tag
and no release; tick *Upload to itch.io* to upload it too (into the latest slot, until the next release replaces it). Builds need
the `UNITY_EMAIL` and `UNITY_PASSWORD` repo secrets (a free Personal seat). A platform's first build imports
everything (about 20 minutes); later ones reuse the cached `Library`.

**Shaders.** `Editor/EvoShaderStripping.cs` keeps only the keyword combinations of `Evolution/VertexLit` the game
uses (all 1024 would take hours to compile). When code switches on a new combination of `_EVO_*` keywords, add it
there, or that material draws with the nearest kept variant in builds.
