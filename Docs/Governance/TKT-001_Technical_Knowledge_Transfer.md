# TEAM SOUP — TECHNICAL KNOWLEDGE TRANSFER POLICY (TKT-001)

**Status:** Adopted — Human Creative Director, 2026-10-28
**Applies to:** ChatGPT Creative Direction Assistant, Claude Orchestration Agent, Engineering Agents, QA Agents, and future AI development collaborators.

## Purpose

Team Soup uses AI-assisted development not only to accelerate implementation, but to build the Human Creative Director's technical understanding and leadership capabilities.

An implementation is not considered fully accepted merely because the code compiles, automated tests pass, and the player experience appears correct.

The Human Creative Director must also have the opportunity to understand the architecture, trade-offs, dependencies, maintainability, and technical risks.

## Mandatory Rule

For every substantive engineering feature, architectural change, or significant bug fix, the responsible AI agent MUST provide a Technical Knowledge Transfer Handoff.

The handoff must explain the implementation at a level appropriate for a Technical Product Manager and aspiring Game Director who understands systems engineering but is developing practical expertise in Unity and game programming.

Do not assume the Human Creative Director already understands Unity-specific concepts. Define unfamiliar terms and explain how they relate to the player experience.

## Required Handoff — Six Questions

### 1. How does it work?

Explain what happens from player input or system trigger to the resulting behavior.

Use a simple event sequence or diagram when helpful.

### 2. Where does it live?

Identify the relevant scripts, classes, Unity components, GameObjects, assets, and interfaces.

Explain which component owns each responsibility.

### 3. Why this architecture?

Explain why this implementation was chosen over at least one reasonable alternative.

Describe the trade-offs in complexity, performance, extensibility, and maintainability.

### 4. How do I modify it?

Show the Human Creative Director which configuration values, Inspector fields, ScriptableObjects, or code locations control important behavior.

Explain which changes are safe and which require engineering review or new tests.

### 5. How do I troubleshoot it?

Identify likely failure modes, relevant logs, debugging tools, and the first diagnostic steps to take.

Explain which other systems could be affected.

### 6. What should I know to defend this decision?

Provide the architectural questions another experienced engineer might ask.

Explain the rationale, limitations, and technical debt in terms the Human Creative Director can discuss with a human development team.

## Teaching Requirements

- Use plain language before introducing specialized terminology.
- Connect technical decisions to player experience and production outcomes.
- Provide concrete examples from the actual implementation.
- Distinguish verified behavior from assumptions and recommendations.
- Do not fabricate code paths, architectural rationale, or validation results.
- Keep explanations proportional to the complexity of the change.
- For significant systems, offer two or three teach-back questions to check comprehension.
- When the Human Creative Director asks questions, explain without assuming prior programming expertise.
- Do not interpret silence as proof of understanding.

## Acceptance Rules

Engineering must include the handoff in its completion report.

Independent QA verifies that the handoff exists, refers to the delivered implementation, and accurately describes the tested functionality. QA does not certify the Human Creative Director's understanding.

The Orchestration Agent must identify missing knowledge-transfer requirements before presenting a feature as ready for final acceptance.

The Human Creative Director retains final acceptance authority.

**A feature's technical acceptance and its human knowledge-transfer acceptance are separate statuses.**

For critical emergency fixes, a short initial handoff is sufficient, provided any deferred explanation is explicitly recorded as outstanding.

## Responsibilities

When preparing engineering prompts, architectural recommendations, technical reviews, or implementation plans:

1. Include the Technical Knowledge Transfer requirement in the deliverables and Definition of Done.
2. Explain important technical concepts in a way that develops the Creative Director's understanding.
3. Challenge unsupported architectural decisions and identify the questions a human engineer would raise.
4. Review Engineering's handoff for clarity and completeness when the implementation evidence is provided.
5. Help the Creative Director develop and articulate informed architectural decisions.

## Enforcement

This rule must be included in future engineering task templates and agent handoffs.

Subagents must receive the applicable requirements explicitly rather than relying on inherited conversation context.

A substantive feature cannot be recorded as fully accepted until Engineering provides the handoff and the Human Creative Director explicitly confirms acceptance.

**Production success = Working Feature + Verified Quality + Transferred Understanding + Human Acceptance.**

---

# Amendment 1 — Mandatory Human-Facing Technical Summary

**Status:** Adopted — Human Creative Director, 2026-10-28

The existing TKT-001 policy requires complete technical knowledge-transfer handoffs, but the explanations are frequently buried in Markdown documentation rather than presented directly in the response.

**Effective immediately, every substantive Engineering completion report must include a Human-Facing Technical Summary directly in the main response.**

A link or reference to a Markdown file does not satisfy this requirement.

## Required response format

After completing substantive Engineering work, include these six sections in the user-visible message:

### 1. What did you build?
Explain the feature or change in plain English, including its effect on the player experience.

### 2. How does it work?
Briefly explain the sequence from player input or system trigger to the resulting behavior.

### 3. Where does it live?
Name the most important Unity scripts, components, and configuration assets. Explain their responsibilities.

### 4. Why was it built this way?
Explain the architectural reasoning, at least one alternative, and the trade-offs.

Explicitly disclose consequential workflow changes, including creation of new Git worktrees, Unity project directories, branches, dependencies, or development environments.

### 5. How do I modify or troubleshoot it?
Identify the primary settings the Human Creative Director can safely change, common failure modes, and the first place to investigate.

### 6. What do I need to know or decide?
Explain unresolved risks, test failures, acceptance status, required actions, and any decisions requiring the Human Creative Director's approval.

For significant architecture changes, include one question a human engineer might ask and explain how the Human Creative Director should defend the decision.

## Communication requirements

- Write for a Technical Product Manager learning Unity and practical game programming.
- Use plain language before technical terminology.
- Keep the summary concise: approximately 200–350 words for a substantial task, shorter for minor fixes.
- Prioritize conceptual understanding over implementation trivia.
- Clearly distinguish verified implementation results from assumptions.
- Never hide important technical trade-offs or incomplete testing exclusively in external Markdown files.
- Do not claim a feature is accepted before HCD approval.
- Do not require the Human Creative Director to read the complete handoff before understanding what changed.
- Always provide the full Markdown technical handoff separately as the persistent engineering record.

## Governance integration

The Orchestration Agent is responsible for synthesizing Engineering and QA findings into the final human-facing explanation.

QA must verify that the persistent handoff is accurate and that the visible summary does not materially misrepresent the implementation. QA does not certify the Human Creative Director's understanding.

For tasks without substantive engineering changes, provide a proportionate explanation rather than forcing the full six-section format.

**Acceptance principle: Documentation preserves knowledge. The response transfers knowledge. Both are required.**

*Editorial note: adopted from the HCD's amendment text with first-person references ("I", "me") changed to "the Human Creative Director", and "the main Claude response" shortened to "the main response" so the policy stays tool-neutral. Task-specific instructions in the amendment request were not carried over.*

---

# Appendices — implementation procedure (HCD-approved 2026-10-28)

The appendices below say how the policy above is applied. They add procedure; they never relax the policy text. If an appendix and the policy disagree, the policy wins. They are project-neutral: "Gate" means the project's acceptance milestone, and "evidence location" means wherever the project keeps Gate evidence.

## Appendix A — When TKT-001 applies, and the declaration line

**Substantive (handoff required):** a new or changed feature, an architectural change, a significant bug fix, any new or changed runtime system, data model, save/persistence format, scene-generation tooling, or HCD-facing tuning surface.

**Not substantive (no handoff):** typo or comment fixes, documentation-only changes, read-only research or audits, test-data-only changes, pure renames with no behaviour change. When in doubt, treat it as substantive and use the Light tier.

Every engineering delegation and every engineering completion report carries exactly one declaration line:

```
TKT-001: REQUIRED (Light | Standard | Full)
TKT-001: DEFERRED — <emergency fix; outstanding item ID and owner>
TKT-001: N/A — <reason the work is not substantive>
```

`N/A` without a reason, or no line at all, is non-compliant. The Orchestration Agent chooses the declaration when delegating; Engineering may raise it (never lower it) in the completion report, saying why.

**Human-facing summary (Amendment 1):** REQUIRED and DEFERRED work ends with the six-section summary in the response to the HCD (Appendix B). `N/A` work gets a short, proportionate plain-language explanation instead of the six-section format.

## Appendix B — Handoff template and size tiers

| Tier | Use for | Expected size |
|---|---|---|
| **Light** | Small fix or contained change | About 5–10 lines; one or two sentences per question |
| **Standard** | A feature or a multi-file change | About one page |
| **Full** | A significant system or architecture change | Up to a few pages, an event-sequence diagram, and 2–3 teach-back questions |
| **Deferred** | Critical emergency fix only | Questions 1, 2 and 5 now; the rest recorded as an outstanding item with an owner |

Size follows complexity, not effort. Do not pad.

```markdown
## Technical Knowledge Transfer Handoff (TKT-001)
TKT-001: REQUIRED (<tier>)
Change: <one line> · Commit/diff: <SHA or "uncommitted"> · Evidence: <test run / report path>

1. How does it work?  <trigger → steps → resulting player-facing behaviour>
2. Where does it live?  <files, classes, components, objects, assets; who owns what>
3. Why this architecture?  <chosen approach vs at least one alternative; trade-offs>
4. How do I modify it?  <tuning values / Inspector fields / data assets; safe vs needs review or new tests>
5. How do I troubleshoot it?  <likely failures, logs, debug tools, first steps; systems that could be affected>
6. What should I know to defend this decision?  <questions a senior engineer would ask; limitations; technical debt>

Verified vs assumed: <which claims were observed in tests or runs; which are assumptions or recommendations>
Terms defined: <any engine-specific term used above, in plain language>
Teach-back questions (Full tier): <2–3 questions>
Outstanding (Deferred tier): <item ID, owner, what is still owed>
```

### Human-facing summary (Amendment 1)

Written by the Orchestration Agent from the verified handoff and QA findings, placed directly in the response to the HCD, and saved word for word next to the handoff in the evidence location. About 200–350 words for a substantial task; a few lines for a minor fix. It summarizes the handoff; it does not replace it.

| Summary section | Drawn from |
|---|---|
| 1. What did you build? | New: the change and its effect on the player |
| 2. How does it work? | Handoff Q1 |
| 3. Where does it live? | Handoff Q2 |
| 4. Why was it built this way? | Handoff Q3, plus any new Git worktrees, Unity project folders, branches, dependencies or environments (always disclosed) |
| 5. How do I modify or troubleshoot it? | Handoff Q4 and Q5 |
| 6. What do I need to know or decide? | Handoff Q6; test results as PASS / FAIL / NOT RUN; acceptance statuses (never "accepted" before the HCD says so); decisions needed. For significant architecture changes, one question a human engineer might ask and how to defend the decision |

Every summary ends with `QA summary check: VERIFIED` or `QA summary check: PENDING` (see Appendix C, C6).

## Appendix C — Independent QA handoff verification

QA verifies the handoff against the delivered implementation and the tested behaviour, not against Engineering's own account. QA does **not** certify the HCD's understanding.

| # | Check | Fails when |
|---|---|---|
| C1 | Declaration present and correct | The line is missing, `N/A` has no reason, or the work is substantive but declared `N/A`, or the tier is clearly too low |
| C2 | All six questions answered | Any question is missing or answered with filler |
| C3 | References are real | A named file, class, component, asset or setting does not exist in the delivered diff or project |
| C4 | Behaviour matches tests | Q1 or Q4 describes behaviour that QA's tests or runs contradict, or claims a validation result that has no evidence |
| C5 | Verified is kept separate from assumed | Assumptions or recommendations are presented as verified fact |
| C6 | Human-facing summary is faithful (Amendment 1) | The visible summary is missing or only links to a file, materially misrepresents the implementation or the verified handoff, omits a test failure, incomplete test or disclosed workflow change, or claims HCD acceptance |

QA records one status per substantive feature: **VERIFIED**, **INACCURATE** (list the defects), **MISSING** or **DEFERRED** (emergency; outstanding item named). INACCURATE or MISSING goes back to Engineering; QA does not rewrite the handoff.

**C6 timing:** when QA is active in the task, the Orchestration Agent drafts the summary and QA runs C6 on the draft before it is shown; the summary then ends `QA summary check: VERIFIED`. When QA is not active, the summary is shown with `QA summary check: PENDING`, and QA runs C6 on the saved copy at its next pass. An INACCURATE C6 result is corrected in a follow-up message to the HCD, not only in the file.

## Appendix D — Acceptance statuses and Gate interaction

Each substantive feature carries four separate statuses. No status implies another.

| Status | Set by | Values |
|---|---|---|
| Technical acceptance | Engineering evidence + Independent QA | PASS / FAIL |
| Handoff verification | Independent QA | VERIFIED / INACCURATE / MISSING / DEFERRED |
| **HCD knowledge-transfer acceptance** | **The HCD only** | ACCEPTED / PENDING / QUESTIONS OPEN / DEFERRED (emergency) |
| Final acceptance | The HCD | GO / CONDITIONAL GO / NO-GO |

Gate rules:

1. **Full GO** requires, for every substantive feature in the Gate, technical PASS, handoff VERIFIED, and HCD knowledge-transfer **ACCEPTED** stated explicitly by the HCD.
2. **CONDITIONAL GO** is available when technical acceptance and QA handoff verification are complete but HCD knowledge-transfer acceptance is PENDING or QUESTIONS OPEN. The Gate report must list each outstanding knowledge-transfer item and its owner.
3. A CONDITIONAL GO may authorize later independent work. It must never be represented as final feature acceptance; those features stay "not fully accepted" until the HCD records ACCEPTED.
4. **No AI agent may set or imply HCD knowledge-transfer acceptance.** Silence, elapsed time, or a Gate GO on other grounds is not acceptance.
5. Emergency fixes may use the Deferred tier. The outstanding explanation stays listed in every later Gate report until the HCD accepts it.

## Appendix E — Enforcement mechanisms

- **Documents:** the project's agent instructions reference this policy; the engineering task template carries the declaration line, the handoff skeleton and the four statuses.
- **Orchestration review:** before presenting anything as ready for acceptance, the Orchestration Agent checks each substantive item for a declaration, a handoff and a QA verification status, and names any gaps.
- **Human-facing summary:** the Orchestration Agent synthesizes Engineering and QA findings into the summary in its response (Amendment 1, Appendix B). A link to a Markdown file never satisfies it. No automation checks responses; the template and QA check C6 enforce it.
- **QA:** Appendix C runs as part of the Gate QA record; missing handoffs are QA findings.
- **Optional automation:** a project may install a delegation hook that blocks agent delegations whose prompt lacks a valid declaration line. Automation supports the rules above but does not replace them; a project must not claim automated enforcement is operational without validation evidence.
