# Death Debt — Gate G1 interface contract (Engineering Lead, 2026-10-22)

Source of truth: Master GDD "Death Debt Rev 2" §4.3.1, §5.1, §5.2, §5.5, §5.6, §5.7, §8.4, §8.5, §10.6, §12.4.
Labels: APPROVED = HCD-approved rule. TEMP = configurable placeholder, NOT approved; must be labeled `// TEMP (not HCD-approved)` in code and data.

## 0. Platform rules for all pure-C# Core code
- Lives under `Assets/DeathDebt/Scripts/Core/` in assembly `DeathDebt.Core` (asmdef `noEngineReferences: true`). Namespace `DeathDebt.Core.<Area>`.
- No `UnityEngine` / `UnityEditor` references. Must compile on Unity 6000.3 (C# 9, .NET Standard 2.1 API) AND on .NET 10 for external tests.
- Forbidden language features (Unity's compiler/runtime lacks them): `record`, `init` accessors, `required`, file-scoped namespaces, global usings, `System.Text.Json`, `Span`-heavy APIs, default interface methods.
- Use `long` whole dollars for money. Use `int` for Health. Use `double` or `float` seconds for time.
- Tests: NUnit, restricted to the API present in Unity's NUnit 3.5: `[Test]`, `[TestCase]`, `[SetUp]`, `[TearDown]`, `Assert.AreEqual/IsTrue/IsFalse/IsNull/IsNotNull/Throws/That(.., Is.EqualTo(..))`, `CollectionAssert`. Do NOT use `Assert.Multiple`, `Assert.ThrowsAsync`, `[TestCaseSource]` with non-static members, or NUnit 4 constraint APIs.
- Test namespace `DeathDebt.Tests.Core`. Test files must compile unchanged in both Unity (assembly DeathDebt.Tests.EditMode) and the external dotnet project.

## 1. Health (Engineering Lead owns; listed so others can reference)
- Health in [0, MaxHealth]. Damage per hazard (int), optionally overridden per minigame. APPROVED.
- Each accepted damaging hit starts a 0.5 s invulnerability window (base, configurable). APPROVED.
- Several contacts inside one physics step resolve as one hit: highest damage applies; rest ignored and logged. APPROVED.
- Health persists between minigames; new run starts at upgraded MaxHealth. Heal clamps to MaxHealth. APPROVED.
- Zero Health ends the run unless an acquired second-life effect is active (revive once; revive Health = TEMP). APPROVED hook.

## 2. Zero-cash financial penalty → Health (Specialist A computes; Health applies)
- APPROVED: a failed objective with a financial penalty, when carried cash is exactly $0, substitutes Health damage of 10%.
- TEMP (pending HCD): basis = MaxHealth; rounding = up (ceiling); minimum damage = 1; can kill = true; ignores hit invulnerability = true; does not start a new invulnerability window = true.
- All TEMP choices must be configurable fields on a config object with those defaults.
- OPEN (do NOT pick a final rule): carried cash > 0 but below the penalty ("partial shortfall"). Implement as a configurable policy enum with at least: `TakeAvailableCashOnly` (TEMP default: cash goes to $0, no Health damage), `TakeCashThenProportionalHealth`, `HealthPenaltyInstead`. Default labeled TEMP.
- A penalty never creates negative cash and is committed exactly once per transaction id.

## 3. Economy and profile (Specialist A)
Ledgers (§8.4): Debt (profile, starts 1,000,000), Wallet (profile, starts 0), CarriedCash (run, starts 0 each run). EconomyService is the ONLY writer of these three. ProfileService is the ONLY writer of saved profile data.
- Payout commit (objective success): payout P; automatic deduction A = floor(P × deductionRate) [rate TEMP default 0.05], A capped at remaining debt, A = 0 when debt is 0. Debt −= A (profile, persisted immediately). CarriedCash += P − A.
- REPAY: amount capped at min(carried cash, debt); debt and carried cash both decrease; returns run-Luck gained (TEMP rate, configurable).
- Spend (BUY card / Heal): only from carried cash; rejected (no change) if insufficient.
- Debt never drops below 0 and is never increased by any operation. Wallet and carried cash never negative.
- Debt reaching 0 by deduction or REPAY sets profile flag FinalUnlocked = true; it never clears.
- NormalPathVictoryCommitted(runId): banks ALL carried cash to the wallet exactly once, sets carried cash 0. Idempotent.
- RunDeathForfeit(runId): only valid before that run's victory bank; forfeits carried cash (set to 0). Committed deductions/repayments/wallet/unlock persist.
- Exactly one of {NormalPathVictory, RunDeath} per runId. The second, conflicting one is rejected with no effect.
- FinaleOutcomeCommitted(runId, Won|Failed): only after that run's NormalPathVictory; at most once per run. Failed: wallet, debt and FinalUnlocked untouched; no RunDeath. Won: sets FinaleWon = true once.
- Every operation carries a transaction id. Profile-affecting ids are persisted with the profile, so a replay after relaunch is a no-op. Repeating any id (run or profile scope) has no effect and returns a "Duplicate" result.
- Shop purchase contract (service-level only, no UI in G1): purchase debits wallet by the catalog price, records the upgrade tier/contract, persists; insufficient wallet = rejected; duplicate id = no-op; max tier = rejected.
- Persistence (§10.6): atomic save — write temp file, replace target, keep one backup, version field. Unreadable/corrupt file is quarantined (renamed `.corrupt`), and load falls back to backup, else to a fresh profile, reporting what happened. Run in progress is not persisted/resumable.

## 4. Progression data (Specialist A)
- UpgradeCatalog: permanent stat upgrades Movement Speed, Maximum Health, Luck — tiers with price and value, all TEMP values.
- ContractDefinition: generic slot {id, displayName, description, price, effect list}. Effects are data (type + magnitude) with types at least StarterCash, ProtectionCharge, Custom. Ship two TEMP placeholder contracts flagged `approved = false`. Do not hard-code contract behavior into services.
- RunStartModifiers: computed from profile + catalog → maxHealthBonus, moveSpeedMultiplier, permanentLuck, starterCash, protectionCharges.

## 5. Objectives (Specialist B)
Types (§5.2): Survival (alive when timer reaches 0), Collection (collect all N before limit), Area Control (stay inside zone(s) for required time before limit; TEMP default cumulative with meter, alternative continuous), Combination (TEMP: every child must succeed; any child failure fails the parent; children simultaneous or sequential as authored).
- Deadline rule: the limit is reached when elapsed >= timeLimit. Events at elapsed < timeLimit count; nothing counts after resolution.
- Area Control: success at the exact crossing time within a tick; success if that time <= timeLimit (frame-rate independent).
- Player death during a live objective resolves it Failed (reason PlayerDied) — for Survival this is the only failure.
- Deterministic: same spec + same inputs → same result regardless of tick size where the contract allows; Reset() returns to NotStarted with zero progress.
