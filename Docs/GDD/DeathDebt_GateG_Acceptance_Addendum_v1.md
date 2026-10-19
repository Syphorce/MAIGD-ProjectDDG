# Death Debt — Gate G Acceptance Contract

**Document:** Developer-facing Live Level Editor / Master GDD addendum  
**Version:** 1.0 proposed for creator approval · October 19, 2026  
**Milestone:** Gate G, Experiment 1B  
**Authority:** Creator approval required. This document supplements the active Experiment 1B GDD; it does not approve unrelated Death Debt gap-resolution proposals.  
**Scope change:** Developer-only live level authoring is Gate G P0. Player-facing UGC/editor, new game modes, art/audio and independent playtesting remain deferred.

## 1. Purpose and gameplay boundaries

A non-programmer designer can create, edit, visually preview, play, return to, and save multiple Death Debt levels without editing C#, adding level-specific gameplay scenes, or modifying the underlying hazard behaviors. One reusable gameplay scene consumes `DeathDebtLevelDefinition` assets. A separate developer-only scene named `Level Editor` hosts authoring and previews. The existing four-wave gameplay experience must continue working.

The authoritative simulation remains the existing 3D Unity runtime. An editor preview may show mathematically exact planned linear paths or explicitly *indicative* targeting/homing trajectories for a documented dummy-player pose. The preview must never pretend player-dependent behavior is deterministic.

### Minimum logical content model

- `DeathDebtLevelDefinition`: unique ID, metadata, references or embedded rules/sequence information.
- `LevelRules`: Survival functional in Gate G; Countdown, Collect and Area may be represented but must be marked **UNSUPPORTED** and blocked from playable launch until separately implemented.
- `HazardSequence`: ordered waves → spawn groups → individual configurable spawners. Include mode (random, authored, mixed), timings, counts, hazard reference, location, angle, sweep, speed, warning and lifetime overrides, caps, seed, enable state.
- `PowerUpSequence`: uses existing `CardDefinition` assets, selection timings, eligible pool, offered choice counts and guaranteed cards. It does not implement new card effects.
- Arena: existing arena and comfort settings remain fixed/read-only for Gate G.

Embedded serialized child sections in one `.asset` per level are approved as a pragmatic Gate G default. Shared hazard/card definition assets must remain read-only. Cloned levels must have independent editable data and stable distinct IDs.

## 2. Acceptance criteria G01–G16

| ID | Required behavior | Evidence / pass condition |
|---|---|---|
| **G01** | Dedicated authoring scene | `Level Editor.unity` opens as a developer-only scene with a usable editing workspace; not a new scene for every level/wave. |
| **G02** | C#-free level creation | Designer creates a `DeathDebtLevelDefinition` with four waves, groups and spawners without changing gameplay scripts. |
| **G03** | Live editing | Changing timing, spawn count, position, angle or speed changes the visible preview in Edit Mode without Unity Play Mode; ordinary change-to-preview target ≤250 ms, measured on the target machine. |
| **G04** | Spatial placement | Spawner bearings/positions and directions are editable through Scene view handles and serializable controls, with the Unity XZ/Y convention documented. |
| **G05** | Timeline | Wave boundaries, warning windows and planned emissions appear on a scrub-able timeline; exact vs indicative visualizations are explicitly labeled. |
| **G06** | Save/load | Save and Save As write ScriptableObject assets; close/reopen Unity and verify all supported values, hazard/card references and ordering. |
| **G07** | Unsaved draft safety | Preview/Return preserves unsaved edits without changing the saved source asset; recover a draft after domain reload or Editor restart, with Recover/Discard choices. Record file hash before/after preview. |
| **G08** | Preview Game | Designer launches the draft level into the existing real gameplay scene and observes actual collisions, health, wave rules, cards, death and win. |
| **G09** | Return to editor | Visible in-preview **Return** button plus optional F10; exit gameplay and restore editor level, selection, timeline and view; unsaved edits remain. |
| **G10** | Scene reuse | At least two different Level Definitions load into the **same** gameplay scene. No per-level or per-wave scene generated. |
| **G11** | Hazard fidelity | Cube linear, Half-Moon target-snapshot and Cone bounded-homing behavior match the established runtime; launch still uses existing warning, collision and lifetime code. |
| **G12** | Power-Up Sequence | Authored card events correctly use eligible/guaranteed choices and preserve existing stack rules, map upgrade behavior, and reset semantics. |
| **G13** | Duplication isolation | Duplicate level has a unique identifier; editing its waves/spawners doesn't modify original; intentionally shared immutable library assets remain shared. |
| **G14** | Existing gameplay regression | Existing four-wave random trial and legacy `WaveSchedule` remain recoverable and functionally equivalent; full 61 EditMode + 45 PlayMode baseline tests plus new relevant tests pass at G1/G4/G5. |
| **G15** | Stability | Five Preview → Return cycles leave no leaked hazards, warnings, event subscriptions or accidental saved changes. Ordinary visual edits do not produce repeated errors or duplicates. |
| **G16** | Validation | Invalid references, negative/out-of-range values, impossible schedules, cap-induced delays and unsupported modes generate actionable errors/warnings; invalid levels are prevented from launching. |

## 3. Additional acceptance clarifications

### Authoring fidelity and spawn fairness

- Keep the established **3.5 m minimum activation distance**, wave active caps, and player safety rules.
- An authored event must expose **planned versus actual activation** if safety/cap constraints delay it.
- Before implementation, document a bounded overdue-event policy (proposed default: **skip/expire after 2.0 s blocked**, configurable), and guarantee that a pending wave's emissions never spill into the next wave or burst simultaneously when a cap clears.
- Marker and angular-separation rules may be warnings rather than hard blocks for authored patterns, but unavoidable or unsafe activation must not be forced.
- Deterministic authored schedules should reproduce with the same seed and simulated player path; player-dependent delays must not be presented as strictly fixed timing.

### Unsaved drafts and asset references

- Distinguish `working draft`, `preview snapshot` and `saved level asset`; Preview and Return **never implicitly Save**.
- If a JSON draft mirror is used under `Library/`, verify restoration of Unity `HazardDefinition`/`CardDefinition` references and all nested child lists **after a genuine Editor restart**. An unverified `EditorJsonUtility` assumption is not acceptance evidence.
- `Library` recovery is temporary working-state resilience, not an archival format; a user must be able to explicitly save the level to `Assets/DeathDebt/Levels`.
- Preserve the authoring scene even if Unity Play Mode replaces the active loaded scene; demonstrate return from ordinary exit and interruption.

### Visual and UX expectations

- Show top-down arena, spawner handles, angle and sweep, timing ticks, warning windows, and ghost positions at scrub time.
- For Half-Moon and Cone projections, document dummy-player assumptions; use distinct solid/dashed rendering for exact/indicative paths.
- Include a visible player-facing **Return** control during gameplay preview, not only an F10 shortcut or editor toolbar item.
- Provide a `Preview Selected Wave` or equivalent direct test path for rapid tuning where the existing runtime state machine can support it without breaking upgrade dependencies. If this cannot be safely done in Gate G, document as a separately approved P1 follow-up.

## 4. Implementation governance

1. **G1** — data model, old-schedule adapter/migration, runtime reuse. Full regression and rollback evidence.
2. **G2** — authoring scene, create/open/duplicate/reorder/edit and Unity Undo. Targeted tests and human authoring check.
3. **G3** — live visualization, handles and timeline. Math tests and human visual confirmation.
4. **G4** — Preview Game / Return, draft staging and recovery. Full regression, five cycles and asset-hash proof.
5. **G5** — save/load, editor restart, invalid-data handling, designer guide and final QA. Full regression and G01–G16 traceability.

After each stage, save a compact external handoff with current Git hash and dirty files, executed tests, known defects, next exact files to inspect, tool/model usage when available, and creator decisions. Start a fresh Claude session for the next stage. No autonomous pushes or commits without separate approval. Batch Unity checks after coherent logical changes, but always check immediately after compilation failures and before Play Mode or the next approved milestone.

## 5. Required human verification scenario

1. Open `Level Editor`, create a new level and four waves.
2. Place and rotate a Cube spawner; change speed and interval and observe live preview changes.
3. Add Half-Moon and Cone and inspect indicative trajectories against a movable dummy player.
4. Scrub the timeline and observe the authored sequence.
5. **Do not save yet**; select Preview Game and play.
6. Click the visible Return button; verify all draft edits and selection/view state remain.
7. Verify that the previously saved asset (if any) has not changed.
8. Save As, restart Unity and reopen the level. Confirm hazard/card references and values.
9. Duplicate and change the copy; verify the original is unaffected.
10. Confirm the original four-wave gameplay scene still operates and passes regression tests.

**Creator approval line:** `APPROVED: Gate G developer-only Live Level Editor acceptance contract G01–G16; other GDD gap resolutions remain unapproved.`
