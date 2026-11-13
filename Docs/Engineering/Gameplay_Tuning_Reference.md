# Death Debt — Gameplay Tuning Reference (G3; G4 additions in §G4)

For the HCD and designers: where each player-facing gameplay value lives and when a change takes effect. No C# edit is needed for any row.

- Values are the configured defaults at the G3 snapshot.
- **APPROVED** marks HCD-approved values; everything else is TEMP / provisional balance.
- "Asset" means a ScriptableObject under `Assets/DeathDebt/…` (select it in the Project window and edit it in the Inspector; changes persist when saved).
- "Scene" means a component in `Exp1B_Arena` (select the GameObject, edit, and save the scene).
- Levels can also be edited in the **Live Level Editor** (Death Debt ▸ Level Editor).

**When it takes effect:**

| Code | Meaning |
|---|---|
| **Next run** | Read at Run Start (enter Play Mode, or START RUN / START NEXT RUN) |
| **Next spawn** | Read when a hazard launches |
| **Next minigame** | Read at that minigame's intro |
| **Next shop visit** | Shop list is rebuilt when opened |
| **Next profile** | Only new profiles |

Play Mode edits are discarded on exit. Edit outside Play Mode, or re-apply after exiting.

## 1. Hazards and enemy behaviour — asset `Settings/Hazards/{Cube,HalfMoon,Cone}Hazard.asset` (HazardDefinition)

| Setting | Field | Units | Cube | Half-Moon | Cone | Effect |
|---|---|---|---|---|---|---|
| Movement speed | `speed` | m/s | 4 | 5 | 2.8 | Next spawn |
| Homing turn speed | `maxTurnRateDegrees` | °/s (Cone only) | — | — | 120 | Next spawn |
| Homing duration | `homingSeconds` | s, 0 = whole lifetime (G3) | — | — | 0 | Next spawn |
| Target acquisition | `steering` | Linear (fixed launch) / TargetSnapshot (aims once at launch) / BoundedHoming (re-targets every frame) | Linear | TargetSnapshot | BoundedHoming | Next spawn |
| Telegraph (warning) duration | `warningTime` | s | 0.9 | 1.2 | 0.9 | Next spawn |
| Damage per hit | `damage` | HP | 20 | 25 | 30 | Next hit |
| Lifetime | `lifetime` | s | 7 | 6 | 7 | Next spawn |
| Per-minigame damage override | level `damageOverrides` | HP | — | — | — | Next minigame |

**Spawn pacing** is per level. Use the asset `Levels/G2/G2_MG*.asset` or the Live Level Editor, under `hazards.waves[]`.

| Setting | Field | Units |
|---|---|---|
| Wave length | `activeSeconds` | s |
| Spawn interval | `spawnInterval` | s |
| Maximum simultaneous hazards (live + warning) | `maxActive` | count |
| Per-family cap | `families[].maxActive` | count |
| First spawn delay | `firstSpawnDelay` | s |
| Family mix | `families[].weight` | relative weight |
| Authored spawns | `groups[].spawners[]` | `count`, `interval`, `delay`, `bearingDegrees`, speed/lifetime overrides |

G2 waves (s / max / interval):
- **MG1:** 18 / 3 / 1.8, then 17 / 4 / 1.5
- **MG2:** 22.5 / 4 / 1.6, then 22.5 / 5 / 1.4
- **MG3:** 22.5 / 5 / 1.3, then 22.5 / 5 / 1.2
- **MG4:** 30 / 6 / 1.1, then 30 / 7 / 1.0

## 2. Minigames and objectives — `Levels/G2/G2_MG{1..4}_*.asset` (or Live Level Editor), referenced by `Settings/NormalPath_G2.asset`

| Setting | Field | MG1 Survival | MG2 Collection | MG3 Area Control | MG4 Combination | Effect |
|---|---|---|---|---|---|---|
| Time limit | `objective.timeLimitSeconds` (s) | 35 | 45 | 45 | 60 | Next minigame |
| Collection target count | `objective.requiredCount` | — | 5 | — | component: 3 | Next minigame |
| Pickup locations / quantity | `markers[]` (CollectItem: position X,Z m, radius) | — | 5 tokens r 9 m | — | 3 chips r 10 m | Next minigame |
| Area Control threshold | `objective.requiredSeconds` (s in zone) | — | — | 15 | component: 10 | Next minigame |
| Area progress accumulates / resets | `objective.areaMode` (Cumulative APPROVED D4 / Continuous) | — | — | Cumulative | Cumulative | Next minigame |
| Area progress rate | 1 s of progress per second in a zone (fixed rule; tune with the threshold) | | | | | |
| Zones | `markers[]` (ControlZone: position, radius m) | — | — | (0,±6) r 2.5 | centre r 2.5 | Next minigame |
| Combination requirements | `objective.components[]`, `objective.order` | — | — | — | Collect 3 + Hold 10 s, simultaneous | Next minigame |
| Objective payout | `economy.payout` ($) | 15,000 | 20,000 | 25,000 | 40,000 | Next minigame |
| Failure penalty | `economy.penalty` (None/Financial/Health), `financialPenalty` ($), `healthPenalty` (HP) | none | $10,000 | $12,500 | $20,000 | Next minigame |
| Minigame order / count | `NormalPath_G2.minigames[]` | | | | | Next run |

## 3. Player — scene `ExperimentSystems ▸ PlayerHealth`, asset `Settings/Arenas/Claude's Default Arena.asset` (ExperimentTuning)

| Setting | Where | Default | Effect |
|---|---|---|---|
| Base maximum Health | `PlayerHealth.baseMaxHealth` | 100 HP | Next run |
| Post-hit invulnerability | `PlayerHealth.invulnerabilitySeconds` | 0.5 s APPROVED | Next run |
| Guard charge cap | `PlayerHealth.maxGuardCharges` | 2 (HCD G2) | Next run |
| Critical Health threshold | `PlayerHealth.lowHealthFraction` | 0.25 of max | Immediate |
| Hazard damage received | hazard `damage` / level `damageOverrides` (above) | | |
| Movement speed | `Settings/PlayerMovement.asset` ▸ Move Speed (while Override Movement is on; else `ExperimentTuning.moveSpeed`) | 6.5 m/s | Immediate |
| Jump height / gravity | `Settings/PlayerMovement.asset` ▸ Jump Height / Gravity (while Override Movement is on; else `ExperimentTuning`) | 0.65 m / -20 | Immediate |
| Jump forgiveness | `Settings/PlayerMovement.asset` ▸ Jump Forgiveness, Coyote Time, Jump Buffer Time (DV-05, TEMP) | on, 0.10 s, 0.12 s | Immediate |
| Temporary modifiers | card assets `Settings/Cards/*.asset` (`amount`, `maxPicks`, `rarity`, `price`) | see §4 | Next offer / pick |
| Permanent modifiers | `Settings/Progression.asset` (see §5) | | Next run |

## 4. Economy and in-run balance — asset `Settings/RunBalance.asset` (RunBalanceSettings) unless noted

| Setting | Field | Default | Effect |
|---|---|---|---|
| Starting debt (new profiles) | scene `ExperimentSystems ▸ ProfileHost.newProfileStartingDebt` | $1,000,000 APPROVED | Next profile |
| Automatic debt deduction | `deductionRate` | 0.05 (5 %, floored, capped at debt) | Next run |
| Health conversion of a financial penalty | `zeroCashPenaltyPercent` | 0.10 of max HP APPROVED | Next run |
| Heal price / amount | `healPrice` / `healBaseAmount` | $5,000 / 25 HP | Next run (price fixed per run) |
| Luck gain rate (REPAY) | `luckPerDollarRepaid` | 0.0001 (1 Luck per $10,000, floored per repayment) | Next run |
| Luck → Heal potency | `healLuckBonusPerLuck` | +5 % of base per Luck | Next run |
| Luck → card rarity | `uncommonLuckBonus` / `rareLuckBonus`; weights `common/uncommon/rareWeight` | 0.15 / 0.25; 70 / 25 / 5 | Next run |
| Offers per intermission | `offersPerIntermission` | 2 APPROVED | Next run |
| Card purchase prices | card `price` | C01 $6,000; C02 Guard $9,000; C04 $5,000; C05 $4,000 | Next offer |
| Pacing | `introSeconds` / `resolveSeconds` / `modalInputArmSeconds` / `resultHoldSeconds` | 3 / 1.75 / 0.35 / 0.75 s | Next run |

## 5. Outer Game Loop Shop — asset `Settings/Progression.asset` (ProgressionSettings)

| Setting | Field | Default (price → cumulative value) | Effect |
|---|---|---|---|
| Movement Speed tiers | `movementSpeed[]` (`price` $, `value` = + fraction) | $1,000 → +5 %, $2,500 → +10 %, $5,000 → +15 % | Next shop visit / next run |
| Maximum Health tiers | `maxHealth[]` (`value` = + HP) | $1,000 → +10, $2,500 → +20, $5,000 → +30 | Next shop visit / next run |
| Luck tiers | `luck[]` (`value` = + permanent Luck) | $1,000 → +1, $2,500 → +2, $5,000 → +3 | Next shop visit / next run |
| Contract Reprieve | `contracts[contract_reprieve]` (`price`, `effect` ProtectionCharge, `magnitude`) | $6,000; +1 Guard at Run Start | Next shop visit / next run |
| Opening Credit | `contracts[contract_opening_credit]` (`price`, `effect` StarterCash, `magnitude` $) | $3,000; +$500 carried cash at Run Start | Next shop visit / next run |

Tier counts come from the list length (add or remove rows). Never rename a Contract `id` once players own it.

## 6. Reward chest — asset `Settings/NormalPath_G2.asset ▸ rewardChest`

| Setting | Field | Default (PROVISIONAL) | Effect |
|---|---|---|---|
| On / off | `enabled` | on | Next run |
| Placement: which minigame | `minigameNumber` | 3 (Area Control); present during its intro and live | Next run |
| Placement: position | `position` (X, Z m) | (4, 0) | Next minigame |
| Interaction distance | `interactRadius` | 1.75 m | Immediate |
| Safe time to reach it | `extraIntroSeconds` | 0 s (G2 pacing kept; chest also claimable during live play) | Next minigame |
| Eligible rewards | `cardPool` (empty = run card pool) | run pool; eligibility and stack caps apply; Luck weights rarity | Next claim |
| Quantity / claim limit | one card per claim, one claim per chest per run (rule) | | |

## 7. Settings that are deliberately not exposed

- Transaction ids, save file format and schema version.
- Atomic-write mechanics.
- The run state machine order.
- Input bindings: edited in `Input/DeathDebtControls.inputactions` with Unity's Input Actions editor, not in code.

## G4. Complete greybox path and final gauntlet (all PROVISIONAL authored content)

The scene's `RunStateMachine.path` is `Settings/NormalPath_G4.asset`. `NormalPath_G2` is kept unchanged as the regression/rollback path. Every G4 level is a `DeathDebtLevelDefinition`, editable in the Inspector or the **Live Level Editor**.

| Parameter | Owner (asset ▸ field) | G4 default | Effect |
|---|---|---|---|
| Path order / which minigames | `NormalPath_G4` ▸ `minigames` | MG1 Survival, MG2 Collection, MG3 Area Control, MG4 Combination | Next run |
| Minigame durations | `Levels/G4/G4_MG*.asset` ▸ `objective.timeLimitSeconds` | 120 / 120 / 140 / 180 s | Next minigame |
| Collection target | `G4_MG2_Collection` ▸ `objective.requiredCount`, item `markers` | 10 items (rings r 11 m and 5 m) | Next minigame |
| Area Control goal / accumulation | `G4_MG3_AreaControl` ▸ `objective.requiredSeconds`, `areaMode`, zone `markers` (radius) | 80 s, Cumulative (APPROVED D4), 2 zones r 2.5 m | Next minigame |
| Combination requirements | `G4_MG4_Combination` ▸ `objective.order`, `components[]` | Sequential: Survive 55 s → Collect 5 → Hold 40 s | Next minigame |
| Hazard spawn rate / counts / caps | level ▸ `hazards.waves[]` ▸ `spawnInterval`, `maxActive`, `families[].weight`, `families[].maxActive`, `activeSeconds` | 4 waves per minigame incl. one short spike | Next minigame |
| Hazard turn speed, velocity, tracking | `Settings/Hazards/*.asset` ▸ `maxTurnRateDegrees`, `speed`, `steering`, `homingSeconds` (§1) | unchanged from G3 | Next spawn |
| Hazard damage | `Settings/Hazards/*.asset` ▸ `damage`; per level ▸ `damageOverrides` | unchanged (no overrides) | Next hit |
| Telegraph timing | `Settings/Hazards/*.asset` ▸ `warningTime`; authored spawners ▸ `warningDuration` | unchanged | Next spawn |
| Objective rewards / failure penalties | level ▸ `economy.payout`, `penalty`, `financialPenalty`, `healthPenalty` | Same as G2: $15k / $20k (−$10k) / $25k (−$12.5k) / $40k (−$20k) | Next resolve |
| Intro / resolve / modal timings | `Settings/RunBalance.asset` (§ RunBalance) | unchanged (3 s / 1.75 s) | Next run |
| Reward chest | `NormalPath_G4` ▸ `rewardChest` | minigame 3, (4, 0) (copied from G2, HCD-approved placement) | Next run |
| **Finale** level | `NormalPath_G4` ▸ `finale` → `Levels/G4/G4_Finale_Gauntlet.asset` | Survival 100 s | Next finale |
| Finale gauntlet wave timing | `G4_Finale_Gauntlet` ▸ `hazards.waves[].activeSeconds` | Overture 20, Crossfire 25, Spike 15, Curtain Call 40 s | Next finale |
| Finale intensity and spawn caps | `G4_Finale_Gauntlet` ▸ `waves[].spawnInterval`, `maxActive`, `families[].maxActive`; `damageOverrides` | interval 0.9 → 0.6 s, caps 7–10, cone cap 2–5 | Next finale |
| Finale intro countdown | `NormalPath_G4` ▸ `finaleIntroSeconds` | 4 s | Next finale |
| Finale briefing text | `G4_Finale_Gauntlet` ▸ `economy.briefing` | "No cards. No cash. …" | Next finale |
| Ending text, credits, Title mark, music | `Settings/Ending_G4.asset` (`EndingSequence`) ▸ `cards[]`, `completionTitle`, `credits`, `titleCompletedMark`, `cardArmSeconds`, `music` (None = procedural), `musicVolume` | 12 cards (G4_UX_Spec §7) | Next ending |
| Playtest profile seed | code constant (debt $0, FinalUnlocked) in `ProfileHost` | n/a | Next new playtest profile |

## MOVE-V1. Movement Lab (experimental, lab only; not in `Exp1B_Arena`)

Feature pointer (TKT-002 closure, 2026-11-11). HCD gameplay PASS recorded; knowledge-transfer and final acceptance are separate and pending.

- **Run it:** open `Assets/DeathDebt/Scenes/Experimental Scenes/MovementLab.unity`, press Play. Keys: R restart at station · F8 restart the whole compact route · F9 Baseline ↔ Experimental profile · F10 next station · F12 HUD diagnostics · Sprint LShift (hold) / L3 (toggle) · Crouch-slide C / LCtrl / East · View V / R3.
- **Values:** `Experimental/MovementLab/Profiles/Movement_V1.asset` (motor, slide, camera eye, step-down smoothing) · pose and low-pose values on `Experimental/CharacterVariations/Prefabs/CV_Base.prefab` (`CharacterFootLock`) · arm height on `PlayerCharacterRig` in the lab scene. All TEMP unless the HCD approved them.
- **Code:** `Runtime/Player/FirstPersonPlayerMotor.cs` (moves the player) · `Core/Movement/MovementStateCoordinator.cs` (slide rules) · `Runtime/Player/ThirdPersonCameraRig.cs` · `Experimental/MovementLab` (lab controller, compact route, PlaytestHUD and their builders under Death Debt ▸ Movement R&D).
- **Retained check:** L2 smoke `DeathDebt.Editor.SmokeTestRunner.Run("MovementLab")`.
- **Archived (outside the repo):** 39 MOVE-V1 Engineering/QA test, golden and capture files (14 suites) plus the P01–P08 history, in the Gate evidence root under `MOVE-V1-CLOSURE_2026-11-11\`. Restore one suite on demand with `tools\ddg-archive.ps1 -Action restore|run|unload -Suite <name>`; nothing in the project needs the archive for ordinary use.
