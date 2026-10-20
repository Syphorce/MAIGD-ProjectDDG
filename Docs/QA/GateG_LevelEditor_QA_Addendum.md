# Death Debt — Gate G · Live Level Editor · QA Addendum (G5)

Supplements `Experiment1B_FinalQA.md` (Gate F). Contract: `Docs/GDD/DeathDebt_GateG_Acceptance_Addendum_v1.md` (G01–G16). Scope: DV-04.
Unity 6000.3.22f1 · branch `Claude-Playground` (Gate G commit `bdffc7f`, base `895d522`) · 2026-10-19.

**Creator approval (2026-10-19):** `APPROVED: Gate G developer-only Live Level Editor acceptance contract G01–G16; other GDD gap resolutions remain unapproved.`
Evidence files live outside the repo: `Claude-ProjectDDG/logs/test-results/GateG_*` and `logs/2026-10-19_GateG_*`.

Status key:
- **PASS (auto)**: automated test output.
- **PASS (creator)**: the creator verified it by hand.
- **PENDING**: needs the step named in the row.
- **PARTIAL**: covered in part; the gap is named.

## 1. Regression

| Run | Result | Evidence |
|---|---|---|
| Fresh baseline before Gate G | EditMode 61/61, PlayMode 45/45 | `GateG_Stage1_Baseline_*` |
| G1 boundary | EditMode 84/84, PlayMode 51/51 | `GateG_G1_*` |
| G4 boundary | EditMode 117/117, PlayMode 51/51 | `GateG_G4_*_Full.txt` |
| G5 (before banner change) | EditMode 131/131, PlayMode 51/51 | `GateG_G5_EditMode_Final.txt`, `GateG_G5_PlayMode_Full.txt` |
| G5 after banner / pause-menu Return | EditMode 132/132; PlayMode 51/51 (268 s) | `GateG_G5_EditMode_PostBanner.txt`, `GateG_G5_PlayMode_PostBanner.txt` |
| **G5 final** (after the pause-menu button fix, §6) | EditMode **132/132**; PlayMode **51/51** (265 s) | `GateG_G5_EditMode_Demo.txt`, `GateG_G5_PlayMode_Demo.txt` |

## 2. G01–G16 traceability

| ID | Requirement (short) | Evidence | Status |
|---|---|---|---|
| G01 | Dedicated `Level Editor` scene | `Scenes/Level Editor.unity` (`LevelEditorScene`). G2 creator authoring check | PASS (creator) |
| G02 | Level creation without C# | `LevelEditorTests` (CRUD, Undo, IDs). G2 creator check | PASS (auto + creator) |
| G03 | Live edit → preview ≤ 250 ms, no Play Mode | `LevelPreviewTests` asserts sim < 250 ms. G3 creator visual check | PASS (auto + creator) |
| G04 | Handles + fields; XZ convention documented | `LevelSceneGizmos`; `HazardEntryPickerTests.BearingZero_IsNorth_Ninety_IsEast`; Designer Guide §3 | PASS (auto + creator) |
| G05 | Scrub-able timeline; exact vs indicative labeled | `LevelTimelineTests`, `LevelPreviewTests`. G3 creator visual check | PASS (auto + creator) |
| G06 | Save / Save As; restart keeps values, refs, order | `LevelPersistenceTests` (Save, Save As: new IDs, refs kept, original MD5 unchanged). Real Editor restart §4: values, Cube/Half-Moon refs, C01/C05 card refs, and wave order all intact | PASS (auto + creator) |
| G07 | Unsaved draft safety; recover after reload/restart; hash proof | `LevelPreviewSessionTests` (5 cycles, asset MD5 unchanged); `LevelPersistenceTests` (corrupt/newer drafts quarantined, GUID-named mirrors). §4: an unsaved edit survived a force-quit through Recover. Creator G4 preview: file MD5 18d1d4cb… unchanged across Preview/Return | PASS (auto + creator) |
| G08 | Preview Game runs the draft in the real scene | `LevelPreviewSessionTests` (ActiveLevel is the draft); `LevelRuntimeTests.PreviewOverride_TakesPrecedenceOverLevel`. Creator G4 check: draft played, banner shown. End-to-end demo (§6): unsaved draft previewed, then draft and every level file unchanged | PASS (auto + creator) |
| G09 | Visible Return + F10; editor state restored | F10 (`PreviewBanner`) plus a **Return to Editor** button in the pause menu (moved there at the creator's request so the banner text fits). The 5-cycle test asserts the button is inside the pause menu and restores selection, timeline *t* and Scene View. Creator: F10 works, the selection is restored, and the pause-menu button returns to the editor (demo §6, after the fix) | PASS (auto + creator) |
| G10 | ≥ 2 levels in the same gameplay scene | `LevelRuntimeTests`: migrated level and override level both run in `Exp1B_Arena`; no per-level scenes exist | PASS (auto) |
| G11 | Hazard fidelity (Cube, Half-Moon, Cone) | Existing `HazardFlightTests` and PlayMode hazard tests unchanged and passing; authored spawns go through `HazardSpawner` (`AuthoredSpawner_SpawnsAtItsBearingAndTime`) | PASS (auto) |
| G12 | Power-Up Sequence: eligible / guaranteed / counts | `RunLogicTests` (offers, eligibility); `LevelDefinitionTests` (card refs kept); `LevelPersistenceTests.CardEvent_PoolOverrideGuaranteedFirstAndChoiceCount` (pool override, guaranteed first, choice count, default-pool fallback); `RunLoopTests.U12/U13` (menus, reset) | PASS (auto) |
| G13 | Duplicate isolation | `LevelDefinitionTests`, `LevelEditorTests` (new IDs, independent edits, shared definitions); `LevelPersistenceTests` (Save As new IDs; same-levelId copies keep separate drafts) | PASS (auto) |
| G14 | Four-wave regression, legacy recoverable | `LevelRuntimeTests.LevelPath_IsActive_AndPlaysLikeTheLegacySchedule`, `Rollback_ClearingLevel_UsesWaveScheduleAgain`; full suites §1 | PASS (auto) |
| G15 | 5 cycles: no leaks, no accidental saves | `LevelPreviewSessionTests.PreviewReturn_FiveCycles_RestoreDraftAndNeverSave` (88.9 s, PASS at G5) | PASS (auto) |
| G16 | Validation: errors block, warnings explain | `LevelEditorTests`, `LevelPersistenceTests`: NaN/∞, runaway counts (pause preview), newer format, cap warning marked non-blocking, missing refs, unsupported modes | PASS (auto) |

## 3. G5 changes

**Save / Save As / Revert hardening.**
- Save drops the draft mirror. Save As drops the old asset's stale mirror, accepts only `Assets/…​.asset` paths, and leaves the original file byte-identical.
- Revert keeps the selection.
- A level file deleted while open shows "level file missing". Save and Revert refuse, and Save As rescues the draft.
- Duplicate warns that it copies the saved file, not the draft.
- Destroyed drafts clear their Undo entries.

**Draft store.**
- Mirrors are named by asset GUID. Before this, two assets with the same `levelId`, as left by a Project-window copy, overwrote each other's mirror.
- Unreadable or newer-format drafts are renamed `*.corrupt` and reported, never offered for recovery.

**Invalid data.**
- NaN/∞ values are errors.
- Runaway emission counts pause the live preview instead of freezing the Editor.
- A newer `formatVersion` blocks launch.

**UX (creator-approved after G4).**
- Inactive fields are greyed, with a reason shown (Aim Degrees, Sweep/Interval on single-shot spawners, random-only wave fields on Authored waves).
- Random waves show a note in the inspector and timeline.
- **Convert to Authored** per wave (Undo-able, rate-preserving starter spawners).
- The cap warning now reads "Warning only, the level still launches…". The status bar reads "Valid, ready to launch".

**Docs.** `Docs/LevelEditor/Designer_Guide.md`, `Docs/LevelEditor/Architecture_Migration.md`.

## 4. Editor restart probe (G06/G07)

**Done 2026-10-19.** A staged level was saved with Save As (2 waves, Cube 77°/sweep 15/Heading 200, Half-Moon wave 2, card pool C01+C05, C05 guaranteed, 2 per menu). The creator pressed Save, set wave 1 Max Active 3→4 without saving, ended Unity in Task Manager, reopened it, saw *Unsaved draft found*, and clicked **Recover**. Verified over MCP: the asset values and references survive the restart; the recovered draft equals the asset plus maxActive 4; the draft is DontSave and the mirror is kept while dirty. Evidence: `logs/2026-10-19_G5_restart_expected.md`.

**G4 human check (creator, same session):** an unsaved edit (bearing 45, Max Active 4) previewed with the banner shown, F10 returned with the selection restored, and the level file MD5 was unchanged. The creator's feedback: the banner's Return button squeezed the text, so it moved into the pause menu and the banner became text only and sized to fit.

## 5. Known limits and follow-ups

- **Group loop** (Repeat Every / Repeat Count): deferred by the creator, not in Gate G. Workarounds are in Designer Guide §4.
- **Preview Selected Wave** (addendum §3): not implemented. Preview starts at wave 1. Proposed as a P1 follow-up.
- Only crashes and force-quits leave a recoverable draft. A normal close with *Discard* deletes it, by design.
- Mirrors for deleted level assets are not pruned automatically.
- Do not stage `Hazard_HalfMoon.prefab`, `UnityConnectSettings.asset` or `Mobile_RPAsset.asset` (D6, creator-owned).

## 6. End-to-end demo (contract §5)

**Done 2026-10-19 by the creator, verified over MCP.** Evidence: `logs/2026-10-19_G5_Demo_PrePreview.md`.

| Step | Result |
|---|---|
| 1–4. New level, 4 Authored waves; Cube placed, rotated, speed/interval changed; Half-Moon and Cone added; dummy moved; timeline scrubbed | PASS (creator) |
| 5–6. Preview Game without saving, then Return | PASS. Draft fingerprint, selection, timeline *t*, dummy and Scene View identical before and after |
| 7. Saved asset unchanged | PASS. MD5 of every level file unchanged |
| 8. Save As `G5_Demo`, restart Unity, reopen | PASS. Values identical to the draft, all IDs new, original file unchanged; after restart 7/7 references resolve (arena, Cube, Half-Moon, 3 Cone). The level has no card pools |
| 9. Duplicate and change the copy | PASS. Copy shares 0 of 15 IDs; Count 10→5 saved in the copy only; original MD5 unchanged |
| 10. Four-wave game and regression | PASS. Normal run of `Exp1B_Arena` plays, with no Return button in its pause menu (creator); suites in §1 |

**Defect found and fixed in the demo.** The pause-menu **Return to Editor** button was missing. `ExperimentHudView` added it to the first `.pause-actions` row, which belongs to the Defeat overlay. It now goes in the Resume/Restart row. The test only checked the button existed somewhere in the HUD, so it passed; it now looks inside `pause-overlay`.
