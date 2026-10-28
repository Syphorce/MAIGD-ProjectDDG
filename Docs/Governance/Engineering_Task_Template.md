# Engineering Task Template (TKT-001 compliant)

Use this for every engineering delegation, completion report and QA handoff verification. Policy: [TKT-001_Technical_Knowledge_Transfer.md](TKT-001_Technical_Knowledge_Transfer.md). This template is project-neutral; project-specific rules come from the project's agent instructions (for example `CLAUDE.md`).

Subagents do not inherit conversation context. Every delegation states its requirements explicitly, including the TKT-001 declaration line.

## 1. Delegation (Orchestration Agent → Engineering)

```markdown
Role: <Engineering Lead / bounded specialist> · Gate: <authorized Gate> · Authority: <HCD decision or Gate authorization>
Task: <one-paragraph goal>
Assigned files/areas: <explicit list; nothing else may be edited>
Out of scope: <what must not change>
Acceptance criteria: <requirement IDs or concrete pass conditions>
Evidence required: <tests to run, counts to report, artifacts and where to store them>

TKT-001: REQUIRED (<Light | Standard | Full>)
Read Docs/Governance/TKT-001_Technical_Knowledge_Transfer.md (policy + Appendix B template) and include the six-question
handoff in your completion report. Describe only what you actually built and verified; label assumptions.

Definition of Done: technical evidence reported (PASS/FAIL counts) + TKT-001 handoff included. QA verification and
HCD acceptance happen after you report; do not claim them.
```

For read-only research or another non-substantive task, replace the TKT-001 lines with `TKT-001: N/A — <reason>`. For a critical emergency fix, use `TKT-001: DEFERRED — <outstanding item ID and owner>`.

## 2. Completion report (Engineering → Orchestration)

```markdown
Summary: <what changed, one paragraph>
Files changed: <list>
Evidence: <compile result; tests PASS/FAIL/SKIPPED/NOT RUN with real counts; report paths>
Known defects / limits: <list or "none known">

## Technical Knowledge Transfer Handoff (TKT-001)
<Appendix B template, filled at the declared tier>
```

## 3. QA handoff verification (Independent QA)

```markdown
Feature: <name> · Handoff tier: <tier> · Implementation verified against: <commit SHA / diff>
C1 declaration: PASS/FAIL · C2 six questions: PASS/FAIL · C3 references real: PASS/FAIL
C4 behaviour matches tests: PASS/FAIL · C5 verified vs assumed separated: PASS/FAIL
Handoff verification status: VERIFIED / INACCURATE / MISSING / DEFERRED
Defects for Engineering: <list, or none>
```

## 4. Definition of Done — status record (one row per substantive feature, in the Gate report)

| Feature | Technical acceptance | Handoff verification (QA) | HCD knowledge-transfer acceptance | Outstanding KT item / owner |
|---|---|---|---|---|
| <name> | PASS / FAIL | VERIFIED / INACCURATE / MISSING / DEFERRED | ACCEPTED / PENDING / QUESTIONS OPEN / DEFERRED | <item, owner, or —> |

Final acceptance (Gate): GO / CONDITIONAL GO / NO-GO, which only the HCD sets. Full GO requires HCD knowledge-transfer ACCEPTED on every row. CONDITIONAL GO lists every outstanding item and owner, and is not final feature acceptance. The HCD-acceptance column starts PENDING; no agent changes it.

**Production success = Working Feature + Verified Quality + Transferred Understanding + Human Acceptance.**
