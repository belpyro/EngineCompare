# Engine Compare

Compare engines in the VAB and SPH in KSP 1.12.5. The window uses the game's KSP
skin, including ZTheme textures supplied through HUDReplacer.

## In the editor

- Open the window with the bar-chart button on the application launcher.
- Click **From catalog**, search for a part or RealFuels configuration by name,
  and add it. In Career mode, the catalog shows researched parts and
  configurations, with purchase status when available.
- For an engine already on the craft, open its right-click menu and choose
  **Add to comparison**. Adding the same part again updates its parameters.
  Each mode of a multimode engine gets its own column.
- **Set as baseline** recalculates the differences for all columns. Wide
  comparisons scroll while parameter names remain on the left.

Thrust and minimum throttle use the engine's nominal specifications. For engines
with constant mass flow, sea-level thrust is calculated from vacuum thrust,
vacuum Isp and Isp at 1 atm. Part cost excludes resources and the one-time
configuration unlock cost. A dash means that the parameter is unavailable for
that engine or cannot be calculated reliably from its configuration.

## Building and installation

Requirements: Python 3, Mono with `mcs`, and assemblies from an installed copy
of KSP.

```sh
python3 build.py --ksp-root /path/to/KSP
```

The script compiles the plugin, checks the calculations and validates type
compatibility against the selected installation. Copy the resulting
`dist/GameData/EngineCompare` folder into the game's `GameData` folder.
ModuleManager adds the part-menu button. Restart KSP to load the plugin.

## Release packages and CKAN metadata

`release.json` defines version 0.1.0, KSP 1.12.5 compatibility, dependencies
and the exact list of packaged files. A successful build automatically runs
`scripts/package.py`. Its outputs are:

- `dist/EngineCompare-0.1.0.zip`
- `dist/EngineCompare-0.1.0.zip.sha256`
- `dist/EngineCompare-0.1.0.ckan`
- `dist/EngineCompare.version`

CKAN installs only `GameData/EngineCompare` from the ZIP. It contains this mod's DLLs,
resources, version file, README and MIT license. Game and third-party mod
libraries, working settings, saves and backups are excluded.
`NetKAN/EngineCompare.netkan` is prepared for GitHub Releases; its presence alone
does not add the mod to the public CKAN catalog. Metadata URLs use the
`v0.1.0` release tag and are available once that release is published.

After changing `release.json`, synchronize source metadata before building:

```sh
python3 scripts/package.py --sync-metadata
```

## CI/CD

`.github/workflows/ci.yml` runs on pushes, pull requests and manual workflow
runs. It uses GitHub-hosted Ubuntu 24.04, Python 3.12 and Mono/.NET Framework
4.8 references. Official Actions are pinned to verified commit SHAs. Public KSP
API archives, mod dependencies and CKAN schemas are pinned by SHA-256 in `ci.json`.
No private game DLLs or personal access token are required for the build.

To run the same pipeline locally, install Mono (`mcs`, `mono`, `monodis`) and run:

```sh
python3 -m pip install -r requirements-ci.txt
python3 scripts/ci.py check
```

The pipeline recreates `dist/`, runs checks that do not require a live game,
validates metadata and ZIP contents, and writes `dist/ci-report.json`. The report
separately lists integration checks that require real KSP/Unity. The Actions
artifact contains the ZIP, SHA-256 file, `.ckan`, `.version` and report.

To release, update `release.json` and assembly versions, synchronize metadata
with `python3 scripts/package.py --sync-metadata`, commit the changes and push
a matching `vX.Y.Z` tag. The tag must exactly match the manifest version.
Publication requires a successful build triggered by a tag push to this mod's
`belpyro` repository; PRs, forks and manual checks do not publish releases.
A draft is created first, all uploaded file hashes are checked, and only then
is the release made public. Retries may repair a draft but never replace files
in an existing public release.
