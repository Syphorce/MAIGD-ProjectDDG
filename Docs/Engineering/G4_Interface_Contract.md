# G4 Interface Contract (Complete Greybox Path)

Owner: Engineering Lead (Unity integrator). Audience: Independent QA, Producer, HCD.
Authority: HCD G4 authorization (2026-10-23); GDD Rev 2 §3.4, §5.1, §5.3, §5.6, §5.7, §10.6, §10.7.
G3 contract (`G3_Interface_Contract.md`) still applies unless this document says otherwise.
Every pacing, hazard, finale and copy value is **PROVISIONAL** unless marked APPROVED.

## 1. Content and scene

| Item | Value |
|---|---|
| Scene path asset | `Exp1B_Arena` → `RunStateMachine.path` = `Assets/DeathDebt/Settings/NormalPath_G4.asset` (was `NormalPath_G2`, which is kept unchanged as a rollback/regression path) |
| Minigames | `Assets/DeathDebt/Levels/G4/G4_MG1_Survival`, `G4_MG2_Collection`, `G4_MG3_AreaControl`, `G4_MG4_Combination` |
| Finale | `NormalPathDefinition.finale` = `Levels/G4/G4_Finale_Gauntlet.asset` (Survival, 100 s, same arena, known hazard families) |
| Ending | `NormalPathDefinition.ending` = `Settings/Ending_G4.asset` (`EndingSequence`: 12 cards, completion title/subtitle, credits, Title mark) |
| Balance | Same `Settings/RunBalance.asset` as G2/G3 (economy unchanged). Payouts and penalties per minigame type equal G2 ($15k / $20k / $25k / $40k) |
| Reward chest | Copied from G2: minigame 3, (4, 0) (HCD-approved placement) |
| Builders | **Death Debt ▸ G4 ▸ Create Missing Complete Path Content** (never overwrites), **Wire Complete Path Into Active Scene** (assigns the path, adds `EndingView` to the MetaUI object) |

## 2. Run flow (state graph)

`RunState` gains two appended values: `FinaleResult`, `Ending`.

```
Ready -> Intro -> Wave -> Resolve -> Intermission -> ... -> Resolve -> Victory (Run Result)
Victory  [Session.Finale == Offered]  -- ENTER NOW --> Intro -> Wave -> Resolve -> Ending        (won)
                                                                            \-> FinaleResult  (failed)
         -- NOT YET --> Victory (offer closed, CONTINUE) -> Ready -> Shop
FinaleResult -- CONTINUE --> Ready -> Shop
Ending -- last card --> Ready -> Title (Completed mark)
Any normal Live -> Defeat (RunDeathForfeit) as before.
```

- **Offer rule.** `RunSession.CommitVictory` sets `Finale = Offered` only when the path has a finale (`HasFinale`) **and** the profile's `FinalUnlocked` is true **at the moment the victory bank commits**. A debt that reached $0 earlier on the same path, including on the last minigame's payout, gets the offer. A death never gets one.
- **One offer per completed path.** After a decline or a finale attempt (won or failed) the next offer needs a new run's `NormalPathVictoryCommitted`. There is no player-facing rematch.
- **Transactions.** `NormalPathVictoryCommitted` (`run:<runId>:victory`) and `FinaleOutcomeCommitted` (`run:<runId>:finale`) are separate, both once per run.
  - Failed changes no money or flag. It is in-memory only, like G1–G3. Banked cash stays in the wallet and `FinalUnlocked` stays true, and no `RunDeathForfeit` is issued against the settled path.
  - Won persists `finaleWon = true` with its id.
  - A Won whose save fails is held as `PendingCommit.Finale` in Resolve and retried with the G3 backoff under the same id, before any ending shows.
- **Finale entry Health (PROVISIONAL default).** The Health the normal path ended with. `PlayerHealth.Unseal()` lifts the victory seal without a refill.
  - Run cards (and card or Contract Guard charges) already expired at the bank, per the G2/G3 rule.
  - Permanent upgrades (max HP, speed) still apply.
  - **No pre-finale Heal.** The bank has moved carried cash to $0, and the wallet never pays in a run. Escalated to the HCD.
- **Abandoning the finale.** Restart during the finale intro or live commits `FinaleOutcomeCommitted(Failed)` (cause "Finale abandoned (restart)").
- **Keys.** While the offer is open, the Run Result Continue key (`MenuRestart`) is ignored, so only ENTER NOW / NOT YET decide. `RunStateMachine.Retry()` called directly while the offer is open just restarts. The offer is then gone (the session is replaced at the next Run Start); nothing is committed.

## 3. Public API (additions)

### Core — `DeathDebt.Core.Run.RunSession`
| Member | Contract |
|---|---|
| ctor `(…, int permanentLuck = 0, bool hasFinale = false)` | `HasFinale` |
| `FinaleStage Finale` | `None, Offered, Declined, Intro, Live, Won, Failed` |
| `bool FinaleOffered`, `bool InFinale` (Intro or Live) | |
| `bool DeclineFinale()` | Offered → Declined; false otherwise |
| `bool EnterFinale()` | Offered → Intro; false otherwise |
| `bool BeginFinaleLive()` | Intro → Live |
| `TransactionResult ResolveFinale(bool won, string cause = "")` | Live → Won/Failed via `EconomyService.FinaleOutcomeCommitted(run:<id>:finale)`. From Intro, only `won=false` (abandon). Null otherwise or while pending. SaveFailed on Won → `Pending = PendingCommit.Finale` |
| `RetryPendingCommit()` | also retries `PendingCommit.Finale` (same id) |
| `FinaleTransaction`, `FinaleCause` | |

`PendingCommit` gains `Finale` (appended).

### Unity — `DeathDebt.RunStateMachine`
| Member | Contract |
|---|---|
| `bool FinaleConfigured` | path has a finale (never in a Level Editor preview) |
| `bool FinaleOffered` | `State == Victory && Session.FinaleOffered` |
| `bool InFinale`, `DeathDebtLevelDefinition FinaleLevel`, `int FinaleEntryHealth` | |
| `bool EnterFinale()` / `bool DeclineFinale()` | need the offer open, `ResultDismissable` (0.75 s hold) and not paused |
| `bool CompleteEnding()` | `Ending` → Ready (front end shows the Title) |
| `event Action FinaleChanged` | |
| `IsShowingResults` | now also true in `FinaleResult` |

### Unity — UI
| Member | Contract |
|---|---|
| `LoopHudView` | Builds `finale-offer` (buttons `finale-later` "NOT YET", initial focus, and `finale-enter` "ENTER NOW") inside the result panel; `result-new-run` is hidden while offered. Shows the FinaleResult ledger ([KEPT] wallet, [KEPT] unlock, [NEXT] another path), finale intro/resolve and the HUD header "FINAL GAUNTLET" |
| `EndingView` (on the MetaUI object) | `IsOpen`, `Page`, `PageCount` (= cards + 1 completion page), `OnCompletionPage`, `CurrentText`, `bool Advance()`. The focused `ending-next` button submits with Enter/Space/click/gamepad South. Each page ignores confirms for `cardArmSeconds` (0.35 s). Not skippable. Procedural score: `EndingView.ProceduralScore()` |
| `MetaFlowView` | Title `title-complete` shows `EndingSequence.titleCompletedMark` when `FinaleWon`. `title-playtest` / `shop-playtest` show the playtest label in the playtest slot only. After an ending, Ready → Title (otherwise → Shop as G3) |

### Profile — `DeathDebt.ProfileHost`
| Member | Contract |
|---|---|
| `PlaytestSlot = "playtest"`, `PlaytestArg = "-ddPlaytest"`, `PlaytestResetArg = "-ddPlaytestReset"` | |
| `bool IsPlaytestProfile` | Slot == playtest |
| Seeding | A **new** (or fresh-after-corruption) playtest-slot profile is created with debt $0 and FinalUnlocked = true; the wallet, tiers, Contracts and FinaleWon keep their defaults. No other slot is ever seeded differently ($1,000,000 as G3) |
| `bool ResetPlaytestProfile()` | Playtest slot only: debt 0, unlocked, wallet 0, no tiers/Contracts/finale win, transaction log cleared. False in any other slot. `-ddPlaytestReset` runs it once per launch |
| Editor | **Death Debt ▸ Profile ▸ Play With QA-Classmate Playtest Profile (debt $0, finale unlocked)**, **Reset QA-Classmate Playtest Profile** |

## 4. Contract metadata correction (HCD G4 §4)

`Settings/Progression.asset`: `contract_reprieve` ($6,000, +1 Guard at Run Start) and `contract_opening_credit` ($3,000, +$500 carried cash at Run Start) are now `approved = true`. Prices and effects are unchanged. QA_G3 test `QA_G3_EditorTests` (approval assertion) was changed accordingly, with a disclosure comment. The code fallback `ContractCatalog.CreateTemp()` is unchanged (TEMP placeholders used only without an asset).

## 5. Diagnostics (DEV/QA only)

`DevSmokeRunner -ddSmokeFull` (development builds / Editor): an unattended full-journey driver; see the G4 report for its log format.

## 6. Known limits (G4)

- Finale Failed is not persisted as its own record; only `finaleWon` is (as in G1–G3).
- The ending is not skippable, on any view.
- No pre-finale Heal (see §2).
