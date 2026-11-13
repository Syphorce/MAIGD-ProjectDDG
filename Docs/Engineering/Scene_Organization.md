# Scene organization (TNC-PROD closure, 2026-11-13)

Scenes were relocated in the TNC-PROD scene reorganization. Every relocated scene kept its GUID, so references by GUID were unaffected; path literals in code, tests, Build Settings and docs were updated.

## Folders under `Assets/DeathDebt/Scenes/`

| Folder | Purpose | Scenes |
|---|---|---|
| `Experimental Scenes/` | Labs and experiments, including the scene the PlayMode tests load | `Exp1B_Arena` (the only scene in Build Settings), `MovementLab`, `CharacterLab`, `CharacterVariationGallery`, `Environment_Staging`, `TNC_SyntyPrototype_MovementV1` |
| `Prebuilt Staged Scenes/` | Project-owned staged or reference scenes | `ART03_Synty_Arena`, `Synty Prototype Demo` |
| `HCD Sandbox/` | The HCD's own working scenes | `Level Editor`, `MyFirst3DScene` |
| `Production Scenes/` | Reserved; empty in this increment | none |

## The two `Synty Prototype Demo` scenes (HCD Decision A, 2026-11-13)

Both are kept for this iteration. They are separate assets with different GUIDs and are not byte-identical: they differ in lighting references and serialized settings.

| Scene | GUID | Role |
|---|---|---|
| `Assets/DeathDebt/Synty - Prototype/PolygonPrototype/Scenes/Synty Prototype Demo.unity` | `e308ad70bb070dd41a0c97e5d8548173` | Vendor scene: the source demonstration and reference scene (renamed from `Demo.unity`). Third-party content; do not build project work in it. |
| `Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/Synty Prototype Demo.unity` | `f98510a0bcd63ae41b6f89eb8080f4cf` | Project-owned reference and staging copy. Copy from here when a new staging scene is needed. |

Content note: the copy under `Prebuilt Staged Scenes/` is byte-identical to the vendor `Demo.unity` as first committed (1a229ea). The scene at the vendor path was re-serialized by Unity during this increment (lighting settings, and `Demo/LightingData.asset` changed), so the vendor-path file is no longer the untouched vendor content. If a pristine vendor scene is ever needed, take the content from the `Prebuilt Staged Scenes/` copy or re-import the pack.

Do not delete, merge or rewrite either scene without an HCD decision. `TNC_SyntyPrototype_MovementV1` is the playable staging scene (Movement V1 player, sandbox objectives and HUD map) and is a third, separate asset.

## TNC environment slice (`TNC_ENV01_StagingSlice`, TNC-ENV-01 → ENV-03, experimental)

`Experimental Scenes/TNC_ENV01_StagingSlice.unity` is the runnable three-mission slice: a mission hub, Cannon Alley, The Long Run and High Stakes. It started as a copy of `TNC_SyntyPrototype_MovementV1`, which is unchanged.

**How to run it:**

1. Press Play. The scene opens in the hub.
2. Use the gold PLAY ALL pad + E (or key 4) for the main run. Pads or keys 1–3 run single missions for debugging.
3. L shows or hides the key legend.

**Where things live:**

| What | Where |
|---|---|
| Hub code | `Assets/DeathDebt/Experimental/EnvStaging/Scripts/` (`MissionHub`, `MissionHudCopy`, beacons) |
| Mission data | Level Definitions in `Experimental/EnvStaging/` and `ENV02/` |
| Active tests | `Experimental/EnvStaging/Tests/`, categories `Env02`, `Env03`, `Env02QA`, `Env03QA` |
| Evidence, Inspector guide and handoff | `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-ENV-03_2026-11-13\` (outside the repo) |

The superseded ENV-01 QA suite (`EnvStagingQATests`) is archived outside the repo. Restore it on demand with `closure\tools\ddg-archive.ps1 -Action restore -Suite env01-qa`, and unload it with `-Action unload`.

All values are TEMP. None is production-integrated.
