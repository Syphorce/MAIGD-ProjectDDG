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

## Hazard Lab in `CharacterLab` (TNC-HAZLAB-01 → UX-01, experimental)

`Experimental Scenes/CharacterLab.unity` holds the Hazard Lab: real production Cube hazards hit the worn CV character, Health decides damage, and an accepted hit turns the body into a runtime ragdoll. After a knockdown hold, the body gets up with an animated face-up or face-down clip.

**How to run it:**

1. Press Play, click the Game view, then press Tab to free the mouse for the panel on the right.
2. Use FIRE [1], REPLAY [2] and RESET [R]. Quick set **400** gives the HCD's preferred push.
3. **Use repeat-hit setup** then **FIRE ×3** [=] runs the three-projectile test. The RECOVERY tab shows the knockdown hold and the get-up clocks.
4. Press 0 to hide the panel. If the lab is missing, use `Death Debt ▸ Character Lab ▸ Add or Update Hazard Lab In Active Scene`.

**Where things live:**

| What | Where |
|---|---|
| Lab code | `Assets/DeathDebt/Experimental/CharacterLab/Scripts/HazardLab/` (`HazardLabController` + `.Panel`, `HazardLabReactionController`, `RuntimeRagdollRig`, `HazardLabGetUp`, `RecoveryPlacement`, `HazardLabObserverCamera`, `HazardLabProfile`) |
| TEMP values | `Experimental/CharacterLab/HazardLab/Settings/HazardLab_Profile.asset` (panel ▸ Save to profile) |
| Get-up clips | `Experimental/CharacterLab/HazardLab/Animation/GetUp/` |
| Active tests | `Experimental/CharacterLab/Tests/HazardLab/`, categories `HazardLabA`–`HazardLabH` |
| Evidence, usage guide and handoffs | `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-HAZLAB-*` (outside the repo); closure index in `TNC-HAZLAB-UX-01_2026-11-13\closure\` |

The QA suites `QA_HZL_Tests` and `QA_HZL02_Tests` are archived outside the repo. Restore them with `closure\tools\ddg-archive.ps1 -Action restore -Suite hazlab-qa`, and unload them with `-Action unload`.

Health's 0.5 s i-frames are unchanged. All lab values are TEMP. Nothing here is production-integrated.

## LEP-003 experiment bay in `CharacterLab` (experimental)

`CharacterLab.unity` also holds `LEP003_ExperimentBay`, north of the lab back wall (x −16..16, z 14..62). Press Play, press **Tab**, and open the panel's **EXPERIMENTS** tab to pick one of nine packages: EXP-01 Crossfire Atrium (H10 Pulse Floor + Linear Cannon), EXP-02 Compression Run (H09 piston crushers, jaws, slide slot), EXP-03 Fracture Bridge (H15 crumblewalk, nonlethal fall). Selection switches the lab to the `Movement_V2` profile. All values are TEMP; nothing here is production-integrated.

| What | Where |
|---|---|
| Hazard code | `Experimental/CourseKit/Scripts/Hazards/` (asmdef `CourseKit.Hazards`) and pure logic in `Scripts/Logic/Hazards/` |
| Hit ledger | `Experimental/CourseKit/Scripts/Logic/CourseHitLedger.cs` |
| Selector and tuning rows | `Experimental/CharacterLab/Scripts/HazardLab/HazardLabSelection.cs`, `HazardLabController.Selection.cs`, `HazardLabTuning.cs` |
| Bay and package builders (Editor) | `Experimental/CourseKit/Editor/LEP003/` (`Lep003BayBuilder` builds the nine packages) |
| Prefabs | `Experimental/CourseKit/Prefabs/LEP003/` (M07, M08, M09) |
| Tests | EditMode in `CourseKit/Tests/EditMode/`; PlayMode in `CourseKit/Tests/LabPlayMode/` (scene-loading; the first test of a cold Editor run can time out on ragdoll setup, ISSUE-LEP003-05) |
| Evidence, QA, issues, Gate 7 package | `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-LEP-003_2026-11-18\` (outside the repo); closure index in `closure\` |

Commits `681f9fd` (code, assets, tests) and `b9b4a8e` (scene). Gate 8 HCD review and knowledge-transfer acceptance are pending. The LEP-003 QA suites are committed, not archived (see the closure index).

## Three-stage contestant competition (`TNC_NPC001_ART03_Survival_Exp`, TNC-NPC-001 → NPC-006 + Addendum 01, experimental)

`Experimental Scenes/TNC_NPC001_ART03_Survival_Exp.unity` is a copy of ART03 that holds 1 human and 19 AI contestants. The competition has three stages: the Stage 1 Elimination Gauntlet (`L02`), the Stage 2 Obstacle Track (`S2`), then the ART03 Final Survival Arena. Open it with **Death Debt ▸ TNC-NPC-001 ▸ Open Experiment Scene**. Choose **Death Debt ▸ TNC-NPC-006 ▸ Launch ▸ Full Competition (playtest, Standard)**, then press Play and Space. **V** toggles first/third person. All values are TEMP; nothing here is production-integrated.

| What | Where |
|---|---|
| Runtime (Director, Agent, Brain, navigator, courses, competition rules) | `Experimental/Contestants/Scripts/` (`Levels/`, `Competition/`, `Style/`) |
| Config | `Contestants/Config/` (`NPC005_Sequence_ThreeStage.asset` = stage order and experiment), `Contestants/Level02/` (course configs, module prefabs, presets) |
| Builders, launches, dressing (Editor) | `Contestants/Editor/` (`Npc003Level02Builder`, `Npc005Stage02Builder`, `Npc006AddendumContent`, `DeathDebtDressingBuilder`, `Npc006Launch`) |
| QA tooling kept active | `Npc005TestHarness` (async EditMode, watchdog), `Npc006BatchRunner`, `Npc003JourneyProbe`, `Npc005LifecycleProbe`, `Npc006ContinuousProbe`, `Npc003StandalonePerfDriver` (`-npc003Perf`) |
| Tests | EditMode in `Contestants/Tests/EditMode`: run them through `Npc005TestHarness` (EditMode only) with the regex `^DeathDebt\.Experimental\.Contestants\.Tests\.(?!Npc005QA003StallProbe)`. PlayMode `Npc001MotorSeamTests` is in `Tests/PlayMode` and runs from the Test Runner. |
| NPC-004 comparison course | B4 (`*_NPC004.prefab`, **Launch ▸ NPC-004 Baseline**), kept active |
| Evidence, handoffs, closure | `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-NPC-00{1,3,4,5,6}_2026-11-28\` and `TNC-CLOSURE-006_2026-11-29\` (outside the repo) |

TNC-CLOSURE-006 archived seven superseded one-time QA/capture tools outside the repo (NPC-001…005 probes, recorders, capture menus). Restore one with `tools\ddg-archive.ps1 -Action restore -Suite <suite>` from the closure folder (`-Action list` shows the suites), and remove it again with `-Action unload`. HCD gameplay, knowledge-transfer and final acceptance are pending.
