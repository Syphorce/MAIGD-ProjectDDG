# Death Debt — Rev 2 / M2 stage-gated production (Unity)

Operational rules for agents working in this repository. These rules are self-contained; do not rely on agent memory.

## Identity and isolation
- This repo is the canonical Death Debt Unity project: `D:\3 - MAIGD\MAIGD-ProjectDDG` (Unity 6000.3.22f1, URP 17.3, Input System 1.20). Company `Team Soup LLC`, Product `The Next Contestant` (HCD Addendum A01, 2026-11-30; was `DeathDebtCapstone` / `DeathDebt` from G2 — DEVIATIONS DV-16). Internal namespaces, folders and menus keep the legacy `DeathDebt` name.
- `D:\3 - MAIGD\ProjectDDG` is an unrelated template project. Never write to, build, open or test it; read-only inspection is allowed only to verify isolation (e.g. that profile/persistent-data identities don't collide). Never touch RogueDot or any other Team Soup project or asset.
- Work stays on branch `Claude-Playground`. Don't create branches unless the HCD asks.

## Authority and scope
- Source of truth: the Google Doc "Death Debt Rev 2" (Master GDD, tab "Death Debt — Master GDD Rev 2", ID `1EciKk1gk_G5kyLPdFouI-MjsvnJw9-jpjSoubG5sXzM`) and the HCD's approved Creative Director decisions (D01–D32) and Gate authorizations. Explicit Human Creative Director (HCD) decisions outrank the GDD text.
- Don't edit the GDD or the Decision Matrix sheet without specific HCD authorization. Propose changes; record HCD-approved implementation deviations in [Docs/GDD/DEVIATIONS.md](Docs/GDD/DEVIATIONS.md).
- **Retired:** the M1 / Experiment 1B GDD ([Docs/GDD/Death_Debt_Experiment_1B_GDD_v1_1_Unity_Rebuild.md](Docs/GDD/Death_Debt_Experiment_1B_GDD_v1_1_Unity_Rebuild.md)) and the M1 rules in Rev 2 marked HISTORICAL are reference only. They are not implementation authority. The legacy wave/card loop is kept in code only as a regression path.
- Label unapproved values in data and code as provisional/TEMP. Never call a value APPROVED unless the HCD approved it.

## Stage gates (GDD §13.4, §14.5)
- Production runs Gate by Gate: G0 readiness → G1 Health & Logic → G2 First Integrated Loop → G3 Persistent Meta-Loop → G4 Complete Greybox Path → G5 Release Candidate.
- Each Gate ends with Engineering evidence, an independent QA record, the Producer's forecast-vs-actual comparison, a TKT-001 status table (see below), and an explicit HCD GO / CONDITIONAL GO / NO-GO.
- **A GO authorizes only the next named Gate.** Never start a later Gate's work, even partially, without the HCD's explicit authorization. Stop and report at each Gate's end.
- Scope protection: no unrequested features, polish or "juice" beyond what the authorized Gate needs. Backlog it instead.
- **Validation levels (QA-002, HCD 2026-10-28):** a routine Gate closeout runs L1 targeted Engineering tests plus the L2 ≤120 s functional smoke test (`DeathDebt.Editor.SmokeTestRunner.Run(...)`), **not** the full suites. Full regression (L3) runs at milestones, release candidates and on escalation triggers (shared architecture, serialization, input, core player physics, unexplained smoke regression). See [Docs/Governance/QA-002_Gate_Validation_Levels.md](Docs/Governance/QA-002_Gate_Validation_Levels.md).
- **Test duration and frequency (QA-003, HCD 2026-10-30, overrides conflicting rules):** every test invocation, suite selection or standalone session ends within **300 s** wall time (prefer 30–120 s) under a watchdog; a timeout is never PASS. **Any test over five minutes needs prior explicit HCD approval** (risk, why a short alternative fails, scope, duration, cost); silence is not approval. No seven-minute journeys, debt grinds, soaks or 30-minute tests; no chaining/splitting to evade the limit; no full PlayMode suite rerun (≈530 s). One independent QA agent per coherent fix set, released after its report. Keep a test ledger (purpose, selection, build, profile, timeout, duration, result, evidence; total runtime and launches). G4E05 (seven-minute pacing) is retired from the active gate. See [Docs/Governance/QA-003_Test_Duration_and_Frequency.md](Docs/Governance/QA-003_Test_Duration_and_Frequency.md).

## Roles and ownership
- **One authoritative Unity integration owner** (the Engineering Lead) owns scenes, shared code and the Unity Editor session, and commits the accepted state. Other agents never edit scenes or shared runtime code without the integrator handing that task off.
- **Independent QA** derives tests from requirements, not from the implementation, keeps failing tests failing, and owns the Gate scorecard and metrics. Engineering must not weaken QA tests. A QA test may change only for an HCD decision that supersedes it, and the change must be disclosed in the Gate report.
- Bounded specialists (Creative/UX, temporary helpers) work only in the files they are assigned.
- Delegate to the `worker` agent (Sonnet), not `general-purpose`, unless the task needs Opus; then pass the model explicitly.

## Technical knowledge transfer (TKT-001, adopted by the HCD 2026-10-28)
- The authoritative policy is [Docs/Governance/TKT-001_Technical_Knowledge_Transfer.md](Docs/Governance/TKT-001_Technical_Knowledge_Transfer.md); its appendices define when it applies, the handoff template, the QA checks and the acceptance statuses. Use [Docs/Governance/Engineering_Task_Template.md](Docs/Governance/Engineering_Task_Template.md) for delegations, completion reports and QA verification.
- **Orchestration:** every agent delegation carries one declaration line: `TKT-001: REQUIRED (Light|Standard|Full)`, `TKT-001: DEFERRED — <outstanding item, owner>` or `TKT-001: N/A — <reason>`. REQUIRED and DEFERRED delegations tell the subagent to read the policy file. Before presenting work as ready for acceptance, name any substantive item that lacks a handoff or a QA verification status.
- **Engineering:** substantive work returns the six-question handoff in its completion report, sized to the change. Describe only what was built and verified.
- **Human-facing summary (TKT-001 Amendment 1):** after substantive engineering, the final response to the HCD contains the six-section summary itself (about 200–350 words; template §5), not just a link. Orchestration writes it from the Engineering and QA findings, saves a copy next to the full handoff, and marks it `QA summary check: VERIFIED` or `PENDING`. Non-substantive work gets a proportionate plain explanation.
- **Independent QA:** verifies the handoff against the delivered implementation and tests (policy Appendix C) and records VERIFIED / INACCURATE / MISSING / DEFERRED. QA does not certify the HCD's understanding, and this duty doesn't change QA's ownership of tests or the scorecard.
- **Statuses stay separate:** technical acceptance, QA handoff verification, HCD knowledge-transfer acceptance and final acceptance. Only the HCD sets knowledge-transfer acceptance; no agent may set or imply it. Full GO needs it ACCEPTED for every substantive feature in the Gate. A CONDITIONAL GO lists each outstanding item and owner and is not final feature acceptance.
- Handoffs and QA verification records are Gate evidence and live outside the repo with the other evidence.
- A project hook ([.claude/settings.json](.claude/settings.json) → [.claude/hooks/tkt001_delegation_check.ps1](.claude/hooks/tkt001_delegation_check.ps1)) blocks Agent/Task delegations without a valid declaration line. It does not cover Workflow-internal agents, SendMessage follow-ups or work outside Claude Code; the rules above still apply there.

## Feature closure and reporting (TKT-002 / TKT-003, HCD-authorized 2026-11-11)
- Close **every completed feature package** before its commit: keep the runnable feature and its lab/tools in Unity, move inactive tests, captures and history to a hash-verified external archive with a manifest, show a selective restore/run/unload, and present one focused commit candidate. Production integration, export and shipping builds are not closure conditions while features are experimental. See [Docs/Governance/TKT-002_TKT-003_Feature_Closure_and_Evidence_Communication.md](Docs/Governance/TKT-002_TKT-003_Feature_Closure_and_Evidence_Communication.md) and [Docs/Governance/TKT-002_Cleanup_Precommit_Procedure.md](Docs/Governance/TKT-002_Cleanup_Precommit_Procedure.md); checklist in the task template §6.
- TKT-003: after closure, a manually invoked report turns the closure index into a professional and a commercial draft (outside the repo). No weekly schedule, no external posting without separate authorization.
- Uncommitted does not mean disposable; never use git clean / hard reset / add-all as cleanup.

## Unity Editor access
- Primary path: Unity MCP (`Unity_RunCommand` for Editor scripting, `Unity_GetConsoleLogs` for verification). Run the MCP environment check first (GDD §11.2): the open project's `dataPath` must be this repo.
- After a coherent batch of edits, refresh, check the console, and confirm compilation by querying the Editor.
- Unity batchmode/CLI can't open this project while the Editor has it open; use it only with the Editor closed.
- **Evidence rule:** never claim compile success, Play Mode success, a test PASS or an MCP connection without direct output. Report PASS / FAIL / SKIPPED / NOT RUN with real counts. An isolated re-run never counts as a full-suite pass.
- Tests: call `DeathDebt.Editor.TestReportWriter.Run(...)` or use the menu **Death Debt ▸ Tests**. Each run writes a summary to the per-machine EditorPrefs folder `DeathDebt.TestReportDir`. Copy `TestResults.xml` from `Application.persistentDataPath` right after every run, because the next run overwrites it. Don't touch Assets while a run is in progress. PlayMode tests load `Exp1B_Arena`, which carries the G2 normal path; tests that cover the legacy wave loop opt in with `RunStateMachine.UseLegacyWaveLoop()`.
- Pure-C# `DeathDebt.Core` (no UnityEngine) also builds and tests outside Unity with dotnet (external harness in the Gate evidence folder).
- Scene content is generated:
  - **Death Debt ▸ Build Arena In Active Scene**, then **Create Player Rig In Active Scene**, driven by `Assets/DeathDebt/Settings/*.asset`.
  - G2 content comes from **Death Debt ▸ G2 ▸ Create Missing Normal Path Content** / **Wire Normal Path Into Active Scene**.
  - Change tuning assets and rebuild; don't hand-edit generated objects. Builders never overwrite existing tuning assets.
- Changes made in Play Mode are discarded on exit; persist them through tuning assets.

## Git and source control
- Stage explicit paths only; never `git add -A` / `git add .`. Review `git diff --cached` before committing.
- Never rewrite history, force-push, or modify other branches.
- Binary assets are LFS-tracked via `.gitattributes`; run `git lfs fsck` before committing binaries.
- Never push to `origin` without the HCD's explicit approval **for that push**. Verify the remote SHA afterwards.
- Every accepted Gate gets a snapshot record: full commit SHA, test results, features, known defects, and local-vs-GitHub availability.

## Agent logs and evidence
- Store all agent logs, probe output, test XML and Gate evidence **outside the repo**, at `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\<Gate>_<date>\`. The older `D:\2-Sypher Shared Drive\...` location is not present on every machine.
- Never write logs, scratch files or evidence into this repository; this keeps Unity imports lean.
- Every agent task records its role, model, scope, active time, findings and outcome in the Gate evidence. Measure token usage from session transcripts when they're accessible; otherwise record "Not Available" and never estimate it.
