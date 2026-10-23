# G3 Interface and Persistence Contract (Persistent Meta-Loop)

Owner: Engineering Lead (Unity integrator). Audience: Independent QA, Producer, HCD. Authority: HCD G3 authorization (2026-10-23), GDD Rev 2 §5.1, §5.4.1, §8.2–8.5, §9.4, §10.6–10.7, §12.4.
All prices and effect values below are **TEMP / provisional** unless marked APPROVED.

## 1. Profile identity and location

| Item | Value |
|---|---|
| Unity identity | Company `DeathDebtCapstone`, Product `DeathDebt` |
| `Application.persistentDataPath` (Windows) | `%USERPROFILE%\AppData\LocalLow\DeathDebtCapstone\DeathDebt` |
| Save file | `<persistentDataPath>\profiles\<slot>.json` (+ `.bak`, transient `.tmp`, quarantined `.corrupt`) |
| Default slot | `profile` |
| Disposable QA slot | Standalone: command line `-ddProfile <name>` (letters, digits, `-`, `_`). Editor: menu **Death Debt ▸ Profile ▸ Play With Disposable QA Profile** (`qa`), **Delete Disposable QA Profile**, **Play With Default Profile**, **Reveal Profile Folder** (EditorPrefs `DeathDebt.ProfileSlot`). |
| Old shared identity | `LocalLow\DefaultCompany\ProjectDDG` is never read, migrated or written. |
| Tests | PlayMode: `ProfileHost.StoreFactoryOverride` (an in-memory store per scene load, set assembly-wide by `PlayModeTestEnvironment`). EditMode/Core: temp directories. |

## 2. Commit / recovery contract (the durable-transaction rule)

1. **Single writers.** `EconomyService` is the only writer of debt, wallet and carried cash. `ProfileService` is the only writer of the saved profile.
2. **Acknowledged = durable.** A profile-affecting transaction is `Applied` only after `ProfileService.Commit` has written it to disk:
   - write `<file>.tmp` with write-through and `Flush(true)`;
   - `File.Replace` it over the profile, keeping the previous generation as `.bak` (or `Move` when no profile exists yet).
   The in-memory profile is swapped only after that succeeds, so memory never runs ahead of the file.
3. **Bounded retry.** Each commit tries the save `SaveAttempts` times (default 3, short sleeps of ≤ ~60 ms in total). If every attempt fails, the commit throws, nothing changes, and the operation returns `Rejected / SaveFailed` without consuming its transaction id.
4. **Identity and idempotency.** Every profile transaction has a stable id that is stored in the profile's `appliedTransactionIds` with the same atomic write. A repeated id is `Duplicate`, which is a no-op, also after relaunch. Ids:
   - payout: `run:<runId>:mg<i>:payout`
   - REPAY: `run:<runId>:i<i>:primary`
   - victory bank: `run:<runId>:victory`
   - upgrade: `shop:upgrade:<Type>:t<tier>`
   - Contract: `shop:contract:<id>`
5. **Game-event transactions are never discarded** (payout with automatic deduction; normal-path victory bank). When their save fails, `RunSession.Pending` becomes `Payout` or `Victory`:
   - The run stays in **Resolve**. The HUD shows "SAVING… PROGRESS NOT SAVED — retrying" and the `[!] UNSAVED` tag.
   - `RunStateMachine` retries under the **same id** with backoff: 1 s doubling to an 8 s cap, unlimited while the process lives. `RetryPendingCommit()` retries immediately.
   - Nothing else can commit in the meantime. The intermission and result can't open, and `CompleteResolve` refuses.
   - The run can't be abandoned: `RestartController.CanRestart` is false, and `RunSession.PlayerDied` returns `Rejected / CommitPending`.
   - When the save succeeds, the run continues exactly as if the first save had worked.
6. **Player-initiated transactions roll back** (REPAY, shop purchases). On `SaveFailed` nothing changes, no money moves, and the player sees "Couldn't save — … no money spent. Try again." The intermission choice stays open.
7. **Abrupt termination.** A transaction that was never acknowledged (still pending or rejected) is **not** recovered after a crash or kill. That is the explicit limit of this contract. What *is* guaranteed: after relaunch the profile equals the last acknowledged state, never a partial or duplicated one.
8. **Load recovery** (`FileProfileStore.Load`):

   | File state | Outcome | Effect |
   |---|---|---|
   | primary OK | `Loaded` | — |
   | no primary, `.bak` OK | `RecoveredFromBackup` | — |
   | no files | `NewProfile` | — |
   | primary corrupt/semantically invalid, incl. newer `schemaVersion` | renamed `.corrupt`; then `.bak` or fresh (`RecoveredFromBackup` / `FreshAfterCorruption`) | — |
   | primary or `.bak` exists but **can't be opened** (locked / access denied, after 3 read attempts) | `Unavailable` (G3) | Files left untouched; every save refused; Run Start refused with a message; START RUN retries the load |

   A stale `.tmp` is never read. Schema version: `ProfileData.CurrentSchemaVersion = 1`.

## 3. Run Start modifiers (GDD §5.1)

`RunStateMachine.StartRun` → `EconomyService.GetRunStartModifiers()` → `ApplyRunStartModifiers`:

| Effect | Applied to |
|---|---|
| Max Health tier value (+HP) | `PlayerHealth.MaxHealthBonus`; the run starts at full upgraded max |
| Movement Speed tier value (+fraction) | `FirstPersonPlayerMotor.permanentSpeedMultiplier = 1 + v`, multiplied with the card multiplier; `EffectiveMoveSpeed` |
| Luck tier value | `RunSession.PermanentLuck`; effective Luck = permanent + run (REPAY) Luck |
| Contract `ProtectionCharge` | + Guard charges at Run Start, capped by `PlayerHealth.maxGuardCharges` (2, HCD G2); they expire at run end like card charges |
| Contract `StarterCash` | carried cash at Run Start (`EconomyService.StartRun`); lost on death like any carried cash. The wallet is **never** carried into a run. |

`RunStateMachine.LastRunModifiers` exposes what was applied.

## 4. Outer Game Loop Shop (`ProgressionSettings` asset: `Assets/DeathDebt/Settings/Progression.asset`)

| Item | Tiers (price → cumulative value), TEMP |
|---|---|
| Movement Speed | $1,000 → +5%, $2,500 → +10%, $5,000 → +15% |
| Maximum Health | $1,000 → +10 HP, $2,500 → +20 HP, $5,000 → +30 HP |
| Luck | $1,000 → +1, $2,500 → +2, $5,000 → +3 |
| Contract Reprieve (`contract_reprieve`) | $6,000; +1 Guard charge at Run Start |
| Opening Credit (`contract_opening_credit`) | $3,000; +$500 carried cash at Run Start |

APIs:
- `EconomyService.PurchaseUpgradeTier(UpgradeType, int tier)` buys exactly that tier. It returns `Duplicate` when that tier is already bought, `StaleRequest` for any other tier that isn't the next one, and `InsufficientFunds`, `MaxTier` or `SaveFailed` with no change.
- `EconomyService.PurchaseContract(string id)` returns `Duplicate`, `AlreadyOwned`, `InsufficientFunds`, `UnknownItem` or `SaveFailed`.
- `MetaFlowView.Purchase(...)` exposes the same calls to tests.

UI: the confirm dialog defaults to CANCEL, both buttons disable when CONFIRM is pressed, and confirms are ignored for 0.35 s after a screen or dialog opens.

## 5. Reward chest (`NormalPathDefinition.rewardChest`; GDD §5.4.1)

`enabled` defaults to off for a path created in code; the authored `NormalPath_G2` asset has it on with these values:

| Setting | Default (PROVISIONAL) |
|---|---|
| `minigameNumber` | 3 (Area Control): present from that minigame's intro until it resolves |
| `position` | (4, 0) |
| `interactRadius` | 1.75 m |
| `extraIntroSeconds` | 0 (revised from 6 after the G3 full PlayMode run: +6 s broke the HCD-accepted G2 pacing, caught by G2 QA test L09; the chest stands through the 3 s safe intro and stays claimable live) |
| `cardPool` | empty = run pool |

- **Claim:** `RunStateMachine.ClaimChest(out CardDefinition)`. It draws one card that is eligible (stack caps respected) and rarity-weighted by effective Luck, then calls `RunSession.ClaimChest(chestId, cardId)` (tx `run:<runId>:chest:<chestId>`, once per run) and grants the card through `CardSelectionController.Grant`. No money moves. A second claim is `Duplicate / AlreadyClaimed`. Outside intro/live it is `Rejected / WrongPhase`. With no eligible card it is `Rejected / NotEligible` and the chest stays closed.
- **Input:** Interact (`E` / gamepad West) when within the radius; a fresh press is required, with a 0.35 s arm window.
- **Events:** `RunStateMachine.ChestClaimed`.
- **Reset:** run cards (including chest cards) clear at run end; a new run issues a new session, so the chest is claimable again.

## 6. Screens and input

| Item | Detail |
|---|---|
| Flow | Title → (START RUN) Run → Run Result → (CONTINUE / R) Shop → (START NEXT RUN) Run. Shop ↔ Title. QUIT (confirm only when progress is unsaved). |
| `MetaFlowView` | Exposes `IsTitleOpen`, `IsShopOpen`, `IsConfirmOpen`, `IsQuitConfirmOpen`, `LastFeedback`, `SaveBannerText`, `ShowTitle()`, `ShowShop()`, `StartRun()`. |
| Front-end switch | `MetaFlowView.SuppressFrontEnd` (tests). `FrontEndActive` is true when the screens run. |
| Input maps | Screens use the Menu map: no gameplay input, cursor free. The run returns to the Gameplay map at the minigame intro. |
| UI navigation | UI Toolkit focus navigation: arrows / WASD / D-pad / left stick to move, Enter / Space / South-A to confirm, Escape / East-B to cancel. |
| Initial focus | Title: START RUN. Shop: first affordable item, else START NEXT RUN. Confirm: CANCEL. Quit: KEEP TRYING. Result: CONTINUE (after the hold). Intermission: first enabled offer, else SAVE; after the choice, Heal if usable, else CONTINUE. |
| Intermission Enter | When another enabled button has focus, Enter submits that button and does **not** also fire Continue (`RunStateMachine.UiOwnsSubmit`). |
| Gameplay map additions | `Interact` (E, gamepad West). |

## 7. Known limits (G3)

- `appliedTransactionIds` grows by about 6 ids per run (no pruning yet; backlog).
- A newer-schema save is quarantined as `.corrupt` (preserved, not overwritten) and a fresh profile starts. This is the G1 QA-tested behaviour.
- An unacknowledged transaction does not survive a crash (§2.7).
