# QA-003 — Test duration, frequency and scope (HCD amendment, 2026-10-30)

Authority: the Human Creative Director (HCD), "bounded QA and remaining closure" order of 2026-10-30. It supersedes conflicting earlier work orders, agent instructions, tests and readiness matrices for the current stage. QA-002 (validation levels) still applies where it does not conflict. Historical reports are not rewritten.

## 1. Hard limits

- **300 seconds per test invocation.** Every functional test invocation, suite selection or standalone play session must finish within 300 s of wall time; prefer 30–120 s. Startup, loading and interaction count. Compilation and player builds are engineering operations, timed separately, and are not permission for an unbounded test.
- **Watchdog.** Every run has an external timeout and cleanup. Stop when the assertion is proven, a failure is captured, or the deadline arrives. A timeout is incomplete/failed execution, never PASS. Stop only the owned test process; never Unity, unrelated processes or user work.
- **Over five minutes needs prior HCD approval**, even when you believe it is necessary. Ask with: the unresolved risk, why a short alternative is insufficient, the exact scope and duration, and the cost basis. Continue other authorized work while waiting. Silence is not approval.
- **Not authorized now:** seven-minute journeys, multi-run debt grinds, soaks, endurance runs, repeated whole-finale reliability runs, 30-minute tests.
- **No evasion.** Do not chain short batches into a long end-to-end campaign, and do not split a full suite solely to run all of it anyway.

## 2. Frequency

- Engineering checks its own fixes (L1, targeted by name).
- Activate **one** independent QA agent only after a coherent fix set exists. Give it the small relevant diff and the exact test selection, then release it after its report. No polling QA agent, no continuous context rebuilding. Unity ownership is serialized.
- Default: one focused verification per changed behaviour, plus one final release smoke check. A rerun needs a reason recorded in the ledger: an actual fix, a captured failure needing isolation, or a named uncovered risk.
- Reuse valid existing results for unchanged behaviour, keeping their original build and coverage labels.
- Closure passes plan about **three short standalone batches**, each ≤ 5 minutes. This is a scheduling default, not a 15-minute journey allowance.
- A fast relevant EditMode selection is allowed. **Do not rerun the full PlayMode suite** (529.9 s at ART-03 closure); select impacted fixtures. No whole-suite rerun after minor edits; no exhaustive device permutations for unchanged controls.

## 3. Test ledger (one per closure pass)

One row per launch: purpose · selected test/route · build or source snapshot · profile/slot · timeout · actual duration · result · defect/evidence link. Report total test runtime and number of launches. Token usage: measured if available, otherwise `Not available`.

## 4. Retired pacing gate

`QA_G4_EditorTests.G4E05_AuthoredPathPacing_PlausiblyAroundSevenMinutes` is retired from the active functional gate: **HCD QA/pacing-gate amendment — 2026-10-30**. It is kept in source as `[Explicit]` with category `RetiredPacingGate`, so routine discovery and run-all selections exclude it. It is never counted as passed, its failure history (214 s < 420 s) is preserved, and its threshold was not edited to make it green. No idle time, timing, reward, debt or difficulty change may be made to satisfy pacing. Finite-duration, valid-objective and valid-transition checks stay active.

Continuous fresh-profile progression from the $1M debt to the ending is **not required** at this stage. Economy, unlock and save contracts are proven by short deterministic checks, normal play for the relevant transitions, and a separately labelled seeded finale/ending check. Continuous experiential and balance validation remains for the HCD / later work.

## 5. Readiness checklist (closure / pre-playtest)

- [ ] Every launch in the ledger has a timeout and an actual duration ≤ 300 s (or a recorded HCD approval).
- [ ] Changed behaviours each have one focused verification; unchanged behaviour reuses labelled prior evidence.
- [ ] Release Candidate checks are on the release build; harness/fixture results are labelled as such and never transferred.
- [ ] One independent QA pass on the final fix set, with an exact selection and diff.
- [ ] Retired pacing gate reported as a scope change, not a pass.
- [ ] Seeded ending reported as seeded, not as continuous progression.
- [ ] Total test runtime, number of launches, and token usage (or `Not available`) reported.

## 6. Standard selections (ART-03 stage)

| Purpose | Selection | Typical time |
|---|---|---|
| ART-03 closure fixtures (G2 levels, lethal-in-knockdown, character ownership, narrative) | PlayMode class `DeathDebt.Tests.ART03ClosureTests` | ≈ 2 min |
| Build inclusion / concealment | EditMode class `DeathDebt.Tests.BuildInclusionTests` | < 30 s |
| Full EditMode (fast) | `TestReportWriter.Run(EditMode, "DeathDebt.Tests.EditMode", …)` | ≈ 30–40 s |
| Ending input fixture (standalone dev harness) | `-ddNormalRules -ddEndingFixture` | ≈ 90 s |
| Normal route / defeat-retry (standalone dev harness) | `-ddNormalRules [-ddDefeatFirst] -ddAttempts 2` | ≤ 160 s each |
