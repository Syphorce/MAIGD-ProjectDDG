# QA-002 — Gate Validation Levels (Two-Minute Functional Smoke Test)

Authorized by the HCD on 2026-10-28. This policy replaces running the full suites at every Gate closeout.

## Why

Full regression costs about 8 minutes of wall time per Gate: PlayMode is 137 tests in 480–492 s, EditMode 615 tests in 22–39 s (measured at G5 and at Movement R&D acceptance). On top of that, QA rereads broad context. Most of it re-tests code the Gate didn't touch. QA-002 keeps the full sweep for milestones and risky changes, and gives routine Gates a bounded, real-gameplay check.

## The three levels

| Level | Who | When | What |
|---|---|---|---|
| **L1 — Targeted Engineering verification** | Engineering | Every change | The tests for the changed files and systems, chosen by risk. Not the whole suite unless the change warrants it. |
| **L2 — Functional smoke test** | Independent QA | Every Gate closeout | One bounded Play Mode run of the relevant profile, at most **120 s** of wall time in a warm Editor (Play Mode entry + scenario + assertions + teardown). Cold Editor start, package import and first compilation are reported separately. |
| **L3 — Full milestone regression** | Independent QA | At each milestone and release candidate, and whenever an escalation trigger fires | All suites, every applicable acceptance criterion, previously delivered features, end-to-end player journeys. |

**A routine Gate closeout runs L1 + L2, not L3.**

> **Amendment (HCD, 2026-10-30): [QA-003](QA-003_Test_Duration_and_Frequency.md) caps every test invocation at 300 s.** A full PlayMode suite (≈530 s) or any other test over five minutes now needs prior explicit HCD approval, including at L3; do not split a suite solely to run all of it. QA-003 overrides this document where they conflict. The seven-minute pacing check G4E05 is retired from the active gate.

### Escalation triggers (L2 → L3)
Run L3, or the relevant subset of it, when a change touches:
- shared architecture or assembly layout;
- serialization or persistence;
- the Input System or input routing;
- core player physics or the motor;

or when the smoke result shows an unexplained regression. The Engineering completion report states whether a trigger applies. QA may escalate on its own judgment.

## Running the smoke test

- **MCP:** `DeathDebt.Editor.SmokeTestRunner.Run("MovementLab", gate: "<Gate id>")`
- **Menu:** **Death Debt ▸ Tests ▸ Smoke ▸ Movement Lab**
- **Preconditions:** no test run or Play Mode active, and no unsaved scenes (the runner refuses otherwise). Keep the Editor in focus, because an unfocused Editor throttles its frame rate. One Editor writer at a time: QA uses the Editor only after Engineering hands it over.
- **Output:** `Smoke_<Profile>_<timestamp>.txt` (routine report) and `.json` (every check) in the EditorPrefs `DeathDebt.TestReportDir` folder, which must be outside the repo. `SmokeRunnerLog_<Profile>.txt` is the raw TestReportWriter log.
- **Profiles:**
  - `MovementLab`: checks A1–A14, see `MovementLabSmokeTest.cs`.
  - `MainArena`: backlog. It currently reports **NOT APPLICABLE**, never PASS.
- **Fault injection** (harness validation only; runtime-only, reverted on Play Mode exit):
  - `Run("MovementLab", "BlockLane")`
  - `Run("MovementLab", "NoFloorCollider")`

## Results and severity

- **PASS** means every check is PASS, INFO or NA, there are no logged errors or exceptions, and the run is within budget.
- **FAIL** means any check failed or never ran, or a logged error/exception occurred.
- **INCONCLUSIVE** means no checks were reported, or the run went over budget. It is never presented as a pass.
- An INFO check (e.g. a gap jump predicted too close to call) is a coverage limitation, not a pass.

| Class | Examples | Effect |
|---|---|---|
| **P0 / BLOCKER** | Scene won't load; player can't spawn or move; fall-through; critical interaction impossible; unrecoverable state; blocking exception; persistence corruption | Blocks Gate acceptance |
| **P1** | Significant regression; a required new Gate feature fails; recoverable but significant malfunction | Fix, or explicit HCD disposition before acceptance |
| **P2/P3** | Non-blocking visual, presentation or minor interaction issues | May be documented and deferred |

**A smoke PASS never overrides a failed targeted (L1) or acceptance test.**

## QA input pack (routine Gates)

QA receives only:
- the Gate's requirements;
- the relevant system contracts;
- the changed-file summary;
- these invocation instructions;
- the applicable known defects and prior relevant failures.

No full GDD reread, no repository-wide analysis, no full test discovery. QA expands diagnostics only for failed checks. QA stays independent: this policy reduces what QA reads, not whether QA exists.

## Routine QA report (about 150–250 words)

**Gate** · **Test profile** · **Duration** (measured) · **Result** PASS/FAIL/INCONCLUSIVE · **Assertions** passed/failed/NA · **Blocking exceptions** · **Regression detected** · **Coverage limitations** · **Recommendation** Accept/Fix/Escalate. Add failure details and evidence paths only where relevant.

## Changing the smoke scenario

A smoke check changes only with QA review. Removing an essential check requires HCD approval and must be disclosed in the Gate report. If the profile can't finish within 120 s, report the bottleneck and propose a reduced scenario; never drop a check silently. A full TKT-001 handoff is required when the harness is delivered or materially changed, not for each unchanged run.
