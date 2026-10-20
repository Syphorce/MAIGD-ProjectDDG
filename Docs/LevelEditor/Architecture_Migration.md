# Death Debt Level Editor: Architecture and Migration

Developer reference for Gate G (G1–G5). Scope record: `Docs/GDD/DEVIATIONS.md` DV-04. Acceptance contract: `Docs/GDD/DeathDebt_GateG_Acceptance_Addendum_v1.md`.

## 1. Data model (`Assets/DeathDebt/Scripts/Runtime/Levels/`)

| Type | Role |
|---|---|
| `DeathDebtLevelDefinition` (ScriptableObject) | `levelId`, `displayName`, `formatVersion` (=1), read-only `arena` (`ExperimentTuning`), `rules`, `hazards`, `powerUps`. `EnsureIds` / `RegenerateIds` / `Validate()` |
| `LevelRules` | `gameMode` (only Survival runs), `seed`, `entrySeparationDegrees`, `authoredMaxWaitSeconds` (2.0), `authoredReleaseGapSeconds` (0.25) |
| `HazardSequence` → `LevelWave : WaveSchedule.Wave` → `SpawnGroup` → `LevelSpawner` | `LevelWave` *inherits* the legacy wave, so the HUD, `RunStateMachine.CurrentWave` and `WaveSpawnPlanner` are unchanged. `mode` is Random / Authored / Mixed |
| `PowerUpSequence` → `CardEvent` | One event per gap between enabled waves: `pool`, `guaranteed`, `cardsPerMenu`, `enabled` |
| `LevelTimeline` | Pure emission math (time, bearing, heading). Shared by the runtime and the editor preview |
| `AuthoredWaveRunner` + `EmissionRecord` | Runtime release of authored emissions under the caps and the 3.5 m hold; statuses Launched / Delayed / ExpiredBlocked / ExpiredWaveEnd |
| `LevelLaunch`, `LevelDraftRecord` | Preview handoff (editor only, `#if UNITY_EDITOR`) |

- All sections are embedded `[Serializable]` classes in one `.asset` (D3), so a Duplicate is a deep copy.
- `HazardDefinition`, `CardDefinition` and `ExperimentTuning` are shared by reference.

**Coordinate convention:** bearings are in degrees, clockwise from north (+Z), on the XZ floor plane with Y up (`HazardEntryPicker.DirectionFromBearing`, `SpawnGeometry`).

## 2. Runtime source switch

`RunStateMachine` resolves its wave source in this order: **`levelOverride`** (Preview Game) → **`level`** (serialized) → **`schedule`** (legacy `WaveSchedule`, the rollback path).
- `levelOverride ??= LevelLaunch.Override` in `Start`. The override is never serialized.
- Random waves run through the legacy scheduler unchanged. Authored and Mixed waves also feed `AuthoredWaveRunner`.
- Hazards still launch through the existing `HazardSpawner` warning, collision and lifetime code (G11).

## 3. Migration and rollback

- `LevelMigration.Convert(WaveSchedule, cardPool, arena)` is a pure, in-memory conversion. Each legacy wave becomes a **Random** `LevelWave` with identical inherited fields. The card pool becomes `CardEvent`s.
- `EnsureFourWaveLevel()` creates `Levels/Level_Exp1B_FourWave.asset` if it is missing, and never overwrites one. Menu: **Death Debt ▸ Levels ▸ Create Four-Wave Level From WaveSchedule**.
- `WaveSchedule.asset` is never modified.
- **Rollback:** clear `RunStateMachine.level` on the arena rig, or rebuild the rig without a level. The run then uses `schedule` exactly as in Gate F. G1 proved field-level and PlayMode equivalence (`LevelDefinitionTests`).
- **Converted levels are Random-mode.** The editor offers **Convert to Authored** (`LevelEditOps.ConvertToAuthored`) per wave. It adds one spawner per family:
  - `interval = spawnInterval × Σweight / weight`, so each family keeps its share of the rate;
  - staggered delays and a 137.5° sweep;
  - emissions stay inside `activeSeconds`.
  
  The conversion is Undo-able, and changes only the draft.
- **Format versioning:** `formatVersion` is 1. A level or draft with a higher version is rejected: a validator error, and draft quarantine. Bump `CurrentFormatVersion` together with a migration whenever the serialized layout changes incompatibly.

## 4. Editor (`Assets/DeathDebt/Scripts/Editor/LevelEditor/`)

| File | Responsibility |
|---|---|
| `LevelEditorWindow` | Toolbar, tree and inspector on the draft's `SerializedObject`, issue list, timeline host, inactive-field hints and Random-wave note (G5) |
| `LevelAssetOps` (`LevelDraft`, `LevelAssetOps`) | The draft is `Instantiate(asset)` with `HideFlags.DontSave`. New / Duplicate / Save / Save As / Revert |
| `LevelEditOps` / `LevelTreeView` | Structural edits with Undo (Add, Clone, Toggle, Move, Remove, ConvertToAuthored), and `NodeRef` addressing |
| `LevelValidator` / `LevelFieldHints` | Errors (block launch) and warnings. `PreviewBlocker` guards the live sim. Field-hint rules |
| `PreviewSimulator`, `LevelTimelineView`, `LevelSceneGizmos` | Live preview: exact vs indicative, the dummy player, handles |
| `LevelDraftStore` | JSON draft mirror in `Library/DeathDebt/LevelDrafts/<assetGuid>.json` |
| `PreviewSession` | Preview Game / Return lifecycle (`playModeStartScene`, SessionState, restore) |
| `LevelEditorScene` | Creates and opens `Scenes/Level Editor.unity` |

### Draft lifecycle and persistence

- **Edits** apply to the DontSave draft. `IsDirty` compares `JsonUtility` output of the draft and the asset.
- **Save:** `CopySerialized(draft → asset)`, keep the name, force `hideFlags = None`, `SaveAssetIfDirty`, delete the mirror. Returns false if the asset is missing.
- **Save As:** only a path under `Assets/` ending `.asset`. It creates a new asset with `RegenerateIds`, deletes the *old* asset's mirror, and continues on the new asset. The old file is unchanged on disk.
- **Revert:** deletes the mirror and re-clones from the asset. The selection is kept if it is still valid.
- **Destroying a draft** calls `Undo.ClearUndo(draft)` first, so Undo never targets a destroyed object.
- **Mirror:** written 500 ms after the last change (debounced), and on `OnDisable` (every domain reload and window close).
  - A temp file is written, then moved into place.
  - Files are named by **asset GUID**, because a Project-window copy shares `levelId`.
  - Reads are matched by the GUID inside the record.
  - Files named by levelId (from G4) are found by GUID and replaced on the next write.
- **Recovery:** when a level opens, the window looks for a record.
  - `TryLoad` handles unreadable JSON and newer formats by quarantining the file to `*.corrupt`, logging one warning, and opening the saved asset.
  - If the record differs from the asset, the window asks **Recover / Discard**. It recovers automatically during a preview return.
- **Domain reload:** `[SerializeField] liveDraft` keeps the in-memory draft and its Undo history.
- **Asset deleted while open:** `AssetMissing`. Save and Revert refuse, Save As keeps the draft, and Preview is disabled.

### Preview Game / Return (G4)

1. `PreviewSession.Start` → `Prepare`: writes the draft file, stores the level GUID, selection, timeline *t* and Scene View pose in SessionState, and sets `playModeStartScene = Exp1B_Arena`. Then `EnterPlaymode`.
2. `LevelLaunch` (`BeforeSceneLoad`) loads the draft into `Override`, then spawns `PreviewBanner`.
   - The banner is a text-only bottom bar sized to its text. Long names are shortened, so "UNSAVED DRAFT" always fits. It also handles F10.
   - `ExperimentHudView` adds a **Return to Editor (F10)** button to the pause menu, only when `LevelLaunch.IsPreview` (G5, creator request). Normal runs and builds are unchanged.
3. On `EnteredEditMode`, the start scene, flags and `LevelLaunch` are cleared. `RestoreAfterPreview` restores from memory, then JSON, then the asset, followed by the selection, time and camera.

## 5. Tests

| Gate | EditMode files |
|---|---|
| G1 | `LevelDefinitionTests` |
| G2 | `LevelEditorTests` |
| G3 | `LevelTimelineTests`, `LevelPreviewTests` |
| G4 | `LevelPreviewSessionTests` (including 5× real Play Mode cycles) |
| G5 | `LevelPersistenceTests` |

- PlayMode coverage of level runs is in the existing PlayMode assembly.
- Run with **Death Debt ▸ Tests**, or `DeathDebt.Editor.TestReportWriter.Run(...)`.
- Temporary assets go in `Levels/_G4Tmp` and `Levels/_G5Tmp`, which are deleted in teardown.

## 6. Known limits and follow-ups (not in Gate G)

- **Group loop** ("Repeat Every" / "Repeat Count"): the creator deferred it. Workarounds are in the Designer Guide §4.
- **Preview Selected Wave** (addendum §3): not implemented. Preview Game always starts at wave 1. This is a P1 follow-up candidate.
- **Draft mirror and discard:** if the editor is closed normally and the user picks *Discard* at the save prompt, the mirror is deleted (by design). Only crashes and force-quits leave a recoverable draft.
- **Orphaned mirrors:** mirrors for deleted level assets are not pruned automatically. They are small and safe to delete from `Library/DeathDebt/LevelDrafts/`.
- **Countdown / Collect / Area** modes can be represented in data but are blocked from launch.
