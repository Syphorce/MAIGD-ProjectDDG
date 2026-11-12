# Engineering Task Template (TKT-001 compliant)

Use this for every engineering delegation, completion report, QA handoff verification and final response to the HCD. Policy: [TKT-001_Technical_Knowledge_Transfer.md](TKT-001_Technical_Knowledge_Transfer.md), including Amendment 1. This template is project-neutral; project-specific rules come from the project's agent instructions (for example `CLAUDE.md`).

It implements the project's task-packet definition (for Death Debt, GDD Appendix A.2) plus TKT-001. If the project's task-packet definition and this template differ, the task-packet fields still apply.

Subagents do not inherit conversation context. Every delegation states its requirements explicitly, including the TKT-001 declaration line.

## 1. Delegation (Orchestration Agent → Engineering)

```markdown
Task ID: <id> · Requirement IDs + GDD revision/date: <…> · Decision IDs (e.g. Decision Matrix): <…>
Authorized Gate / HCD approval: <Gate + date of the HCD decision record>
Project identity: <repo path, branch, engine version> · Role/scope: <Engineering Lead / bounded specialist; scope>
Allowed files/tools: <explicit list; nothing else may be edited> · Out of scope: <what must not change>
Dependencies: <…> · Stop condition: <…> · Time/token ceiling: <…>
Integration owner: <Engineering Lead> · Independent QA owner: <…>
Task: <one-paragraph goal>
Acceptance criteria: <requirement IDs or concrete pass conditions>
Evidence required: <tests to run, counts to report, artifacts and where to store them>
Test budget (QA-003): <exact test names / standalone flags> · per-invocation timeout ≤ 300 s · launches allowed: <n>
(no full PlayMode suite, no test over 5 min without prior HCD approval; reruns only for a named reason)

TKT-001: REQUIRED (<Light | Standard | Full>)
Read Docs/Governance/TKT-001_Technical_Knowledge_Transfer.md (policy + Appendix B template) and include the
six-question handoff in your completion report. Describe only what you actually built and verified; label assumptions.
Disclose any new Git worktree, branch, Unity project folder, dependency or environment you created.

Definition of Done: technical evidence reported (PASS/FAIL counts) + TKT-001 handoff included. QA verification and
HCD acceptance happen after you report; do not claim them.
```

For read-only research or another non-substantive task, replace the TKT-001 lines with `TKT-001: N/A — <reason>`. For a critical emergency fix, use `TKT-001: DEFERRED — <outstanding item ID and owner>`.

## 2. Completion report (Engineering → Orchestration)

```markdown
Summary: <what changed, one paragraph>
Files changed: <list> · Source-control reference: <commit SHA or "uncommitted">
Workflow changes: <new worktrees, branches, project folders, dependencies, environments — or "none">
Evidence: <compile result; tests PASS/FAIL/SKIPPED/NOT RUN with real counts; report paths>
Known defects / limits: <list or "none known">
Human interventions: <list or "none">
Measured active time and token categories: <values, or "Not Available">

## Technical Knowledge Transfer Handoff (TKT-001)
<Appendix B template, filled at the declared tier>
```

## 3. QA handoff verification (Independent QA)

```markdown
Feature: <name> · Handoff tier: <tier> · Implementation verified against: <commit SHA / diff>
C1 declaration: PASS/FAIL · C2 six questions: PASS/FAIL · C3 references real: PASS/FAIL
C4 behaviour matches tests: PASS/FAIL · C5 verified vs assumed separated: PASS/FAIL
C6 human-facing summary faithful: PASS/FAIL/PENDING (summary not yet drafted)
Handoff verification status: VERIFIED / INACCURATE / MISSING / DEFERRED
Defects for Engineering: <list, or none>
Test ledger (QA-003): <one row per launch: purpose · selection · build/snapshot · profile · timeout · duration · result · evidence>
Total test runtime: <s> · Launches: <n> · Token usage: <measured or "Not available">
```

## 4. Definition of Done: status record (one row per substantive feature, in the Gate report)

| Feature | Technical acceptance | Handoff verification (QA) | HCD knowledge-transfer acceptance | Outstanding KT item / owner |
|---|---|---|---|---|
| <name> | PASS / FAIL | VERIFIED / INACCURATE / MISSING / DEFERRED | ACCEPTED / PENDING / QUESTIONS OPEN / DEFERRED | <item, owner, or —> |

Task status chain: Draft → Gate Approved → In Progress → Integrated → QA Verified (technical + handoff) → HCD Knowledge-Transfer Accepted → HCD Accepted.

Final acceptance (Gate): GO / CONDITIONAL GO / NO-GO, which only the HCD sets. Full GO requires HCD knowledge-transfer ACCEPTED on every row. CONDITIONAL GO lists every outstanding item and owner, and is not final feature acceptance. The HCD-acceptance column starts PENDING; no agent changes it.

## 5. Human-facing summary (Orchestration Agent → HCD, in the response itself)

Required after substantive work (TKT-001 Amendment 1). Put it in the message to the HCD, not only in a file; save a word-for-word copy next to the handoff in the evidence location. About 200–350 words for a substantial task, shorter for a minor fix. Plain language first; verified results kept separate from assumptions.

```markdown
**1. What did you build?** <the change and its effect on the player>
**2. How does it work?** <trigger → steps → result>
**3. Where does it live?** <key scripts, components, config assets and what each owns>
**4. Why was it built this way?** <reasoning, at least one alternative, trade-offs; any new worktree/branch/project folder/dependency/environment>
**5. How do I modify or troubleshoot it?** <safe settings to change; common failures; first place to look>
**6. What do I need to know or decide?** <risks; tests PASS/FAIL/NOT RUN; statuses (not "accepted" before the HCD says so); decisions needed>
<Significant architecture change: one question a human engineer might ask, and how to defend the decision.>
Full handoff: <path> · QA summary check: VERIFIED / PENDING
```

For non-substantive work (`TKT-001: N/A`), give a short, proportionate plain-language explanation instead of the six sections.

**Production success = Working Feature + Verified Quality + Transferred Understanding + Human Acceptance.**

## 6. Feature closure (TKT-002) and feature report (TKT-003)

Trigger: every completed feature package, before its commit (not weekly). Standard: [TKT-002_TKT-003_Feature_Closure_and_Evidence_Communication.md](TKT-002_TKT-003_Feature_Closure_and_Evidence_Communication.md); procedure: [TKT-002_Cleanup_Precommit_Procedure.md](TKT-002_Cleanup_Precommit_Procedure.md). Production integration, export and a shipping build are **not** closure conditions at this stage.

```markdown
Feature ID: <TNC-…> · Runnable target: <lab scene> · Source identity: <HEAD + uncommitted hash checkpoint, or commit SHA>
Inventory: <path, git state, purpose, disposition: RETAIN-feature / RETAIN-tools / ARCHIVE-QA / ARCHIVE-evidence / UNRELATED / GENERATED>; source and .meta counted separately
External archive: <evidence-root>\<Feature>-CLOSURE_<date>\ (MANIFEST.csv sha256 + GUID; copies verified before removal)
Recovery: <entry point, suite restored, tests run, unload result; scope demonstrated>
Post-cleanup verification: <compile, missing scripts, lab scene, targeted smoke; perf before/after under the same conditions>
Commit candidate: <explicit paths; counts>; commit/push authorization: <held / not held>
Statuses: technical · QA (disposition + handoff) · gameplay (HCD) · knowledge transfer (HCD) · final (HCD)
TKT-003 report: <closure index → professional + commercial drafts; review status; publication: not authorized unless stated>
```
