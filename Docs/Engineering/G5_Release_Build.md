# G5 Release Candidate Build (Windows x64)

Owner: Engineering Lead (Unity integrator). Audience: Producer, Independent QA, HCD.
Authority: HCD G5 authorization (2026-10-24), workstream E. No gameplay, economy or content values change in G5.

## Builds

| Build | Menu / method | Options | Use |
|---|---|---|---|
| Release Candidate | **Death Debt ▸ Build ▸ Windows Release Candidate...** or `ReleaseBuilder.Build(dir, id, false)` | `BuildOptions.None`, StandaloneWindows64, Mono | The distributable. No QA keys (`HazardQASpawner` disables itself), no DEV drivers (compiled out) |
| QA harness | **Death Debt ▸ Build ▸ Windows Development (QA harness)...** or `ReleaseBuilder.Build(dir, id, true)` | `BuildOptions.Development` | Same scenes/settings; adds `-ddSmoke`, `-ddSmokeFull`, `-ddNormalRules` |

Batchmode (Editor closed): `Unity.exe -batchmode -quit -projectPath <repo> -executeMethod DeathDebt.Editor.ReleaseBuilder.BuildFromCommandLine -ddBuildOut <dir outside repo> [-ddBuildId <id>] [-ddDevelopment]`.

`ReleaseBuilder`:
- refuses an output folder inside the repository, and a non-empty folder that is not a previous Death Debt build (the folder is wiped);
- **refuses a Release Candidate** when tracked files are modified or a scene / main asset has unsaved Editor changes (a player build packs in-memory assets, so unsaved Inspector edits would otherwise ship without being in any commit);
- restores `PlayerSettings` preloaded assets after the build (Unity adds the Input System actions);
- deletes Unity's `*_BurstDebugInformation_DoNotShip` folder;
- writes `BUILD_INFO.txt` (build id, UTC time, commit, tree state, Unity version, target, scenes, file list, how to play) and two launchers: `Play - QA Classmate Playtest Profile.bat` (`-ddPlaytest`) and `Play - Reset QA Classmate Playtest Profile.bat` (`-ddPlaytestReset`).

Zip the whole output folder (the folder itself at the archive root) and record its SHA-256 outside Unity.

## Scenes

`Assets/DeathDebt/Scenes/Experimental Scenes/Exp1B_Arena.unity` only (moved from `Scenes/` in the TNC-PROD scene reorganization; GUID unchanged). The unused template `Assets/Scenes/SampleScene.unity` was removed from the build list in G5 (nothing loads scenes by name or index); the file itself is kept.

## Profiles and save data

`%USERPROFILE%\AppData\LocalLow\DeathDebtCapstone\DeathDebt\profiles\<slot>.json` (+ `.bak`). Normal slot `profile`; `-ddPlaytest` uses `playtest`; `-ddProfile <name>` any other slot. G5: slot names are lower-cased so a case variant ("PROFILE", "Playtest") can't reach another slot's file under a different identity.

## Normal-rules harness (`-ddNormalRules`, development builds only)

`DevNormalRulesRunner` plays under ordinary rules: QA keys disabled, invulnerability and wave scale asserted every frame, no objective / economy API calls, no direct player moves; every action is a virtual keyboard, gamepad or mouse input through the real input/UI path; the player walks with the gamepad stick and dodges hazards by short-horizon prediction (it sees every hazard, so it proves completability, not human difficulty). Use a fresh disposable slot: `DeathDebt.exe -ddNormalRules -ddProfile <fresh> [-ddAttempts N]`; the finale/ending: `-ddNormalRules -ddPlaytest -ddPlaytestReset`. Evidence needs both `RESULT PASS` and `COMPLETION YES`. The window must have OS focus (UI Toolkit navigation).
