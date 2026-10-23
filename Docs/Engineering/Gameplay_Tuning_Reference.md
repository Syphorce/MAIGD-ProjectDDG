# Death Debt — Gameplay Tuning Reference (G3)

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
| Movement speed | `ExperimentTuning.moveSpeed` | 6.5 m/s | Immediate |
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
