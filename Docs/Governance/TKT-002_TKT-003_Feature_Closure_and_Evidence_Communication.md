> Installed 2026-11-11 from the HCD-authorized `Team_Soup_TKT002_TKT003_Standards_Draft.md` (sha256 c4534cf60cbd67d9500ae5a65a2faf5ba431539e89c6bc2dc4aa308765008623). Text below is unchanged. Companion procedure: [TKT-002_Cleanup_Precommit_Procedure.md](TKT-002_Cleanup_Precommit_Procedure.md).

# Team Soup — Feature Closure and Evidence Communication

Prepared for the Human Creative Director · November 11, 2026
Revision: HCD clarification — experimental features first; reporting after each feature.

**Status:** The HCD has authorized this operating direction. This document specifies the implementation; it does not establish that Claude has installed it in the repository, moved files, executed the reporting pilot, scheduled anything, committed changes, or completed knowledge-transfer acceptance. Preserve TKT-001 and use TKT-002/TKT-003 consistently.

## Current intent and boundaries

The Next Contestant is still experimental. Its production level, beginning/middle/end, visual design and integration plan are being developed separately by the HCD. A feature may close successfully in its existing runnable experiment or lab.

**Production-level integration, export, scene promotion and a shipping build are not closure gates at this stage.** The absence of a feature from Exp1B_Arena is not a cleanup blocker or permission to discard it. Production promotion requires a later, separately scoped implementation plan.

| Standard | Required outcome | Current trigger |
|---|---|---|
| TKT-001 — Technical Knowledge Transfer | Delivered systems are explained, independently checked and separately accepted by the HCD | Substantive engineering delivery |
| TKT-002 — Feature Closure and Recoverable Archives | Keep the runnable feature and its dependencies in Unity; preserve historical work externally; prepare a focused commit candidate | Every completed feature package, before its commit |
| TKT-003 — Weekly Evidence and Executive Communication | Turn one verified evidence record into professional and commercial communication | Manually invoked after each feature now; weekly rollup is a future mode |

A feature package includes its related implementation, QA and fixes. Do not create a separate reporting package for every test launch or small patch. Write raw evidence externally throughout development; consolidate it at feature closure.

## TKT-002 — Feature Closure and Recoverable Archives

### Purpose and retained scope

Leave a lean, runnable experiment, preserve the rationale and evidence, and separate feature source from historical development material. This improves future integration without performing that integration now.

Retained scope includes the feature's actual scripts, profiles, prefabs, models, materials, Animator/controller assets, assembly dependencies, and the minimum scene/tooling needed to run and review it. Folder names such as Experimental or CharacterLab do not make these disposable.

For MOVE-V1, retain the agreed Movement Lab demonstration, current character/animation and camera dependencies, optional first-person functionality, approved tuning and useful playtest controls/HUD. Archive superseded diagnostics, inactive QA suites, old fixtures, captures, traces, logs, reports and historical checkpoints as dependency checks permit.

The existing TNC_Increment_Cleanup_Precommit_Directive.md is the companion procedure, revised to this experimental-feature scope. Its older production-integration requirements are superseded.

### Mandatory closure sequence

1. Record the retained runnable feature target, HCD gameplay rulings, remaining exceptions, source identity and unrelated HCD work.
2. Inventory changed/increment-related files and actual dependencies. Classify as retained feature, retained supporting tools, external QA, external evidence, unrelated work, or generated content.
3. Select an external archive outside both the Unity project and its main Git worktree. Reuse existing external evidence folders; avoid duplicate copies.
4. Preserve historical tests and fixtures, reasoning, significant failed attempts and QA corrections, logs/captures/traces, relevant source checkpoints and handoffs. Include original paths, .meta/GUIDs, assembly dependencies, versions, hashes and run results.
5. Verify archive copies before removing eligible originals. Keep live feature dependencies intact. If something is referenced by retained Environment/editor modules, decouple safely or retain the dependency; do not broaden cleanup into unrelated systems.
6. Demonstrate selective restore/run/unload of a representative archived suite. Unity-dependent tests require temporary import/restoration or another supported loading method. Merely moving a test outside Assets and leaving a package connected does not unload it.
7. Validate the cleaned feature in its current lab/scene: compile, references, targeted playtest/smoke and preserved behavior. Re-run archive restoration to confirm cleanup returns to the clean state where appropriate.
8. Present one focused commit candidate and one consolidated closure index, with independent QA findings and TKT-001 explanation of the separation/recovery method.

Build/export only if needed by a specific current verification requirement; do not make a production build mandatory. Measure performance claims under comparable conditions. Do not delete Library or disable refresh to claim an improvement.

### Git and recoverability rules

**Uncommitted does not mean disposable.**
- Feature code/assets and necessary authoring files belong in the feature commit candidate.
- Historical evidence and unloaded tests belong in the verified external archive.
- Unrelated or unfinished experiments stay protected in place unless explicitly assigned another disposition.
- Generated files follow normal ignore/cache rules.
- Git staging or deletion must use explicit paths; no git add-all, git clean or hard reset as cleanup.
- Commit/push requires the authorization held. This standard is not commit authorization.

Preserve the evidence needed to discuss and reproduce the project later. An archive has a logical feature ID, source version or checkpoint/hash when no commit exists, acceptance status, archive location and restore commands. Do not invent a commit SHA.

The retained experiment must run without loading the evidence archive. Keep a small repo-visible feature/workflow pointer in an existing document where useful; no duplicate source histories under Assets. A clean-checkout claim must state what was actually tested.

### Ownership and outputs

Engineering inventories and archives safely; the integrator coordinates shared files/Unity; independent QA checks retained behavior, archive integrity within the demonstrated scope, and handoff accuracy. The HCD owns scope, exceptions and acceptance.

Expected output per feature:
- Lean runnable feature in Unity.
- Focused Git change/commit list.
- Verified external archive with one index/manifest.
- Working selective restore/run/unload commands.
- Recorded post-cleanup verification and any measured performance change.
- Separate technical, QA, gameplay, knowledge-transfer and final-acceptance statuses.

Extend the feature's existing ledger/handoff rather than creating one report per agent. Cleanup must not imply acceptance of behavior changed by cleanup.

## TKT-003 — Weekly Evidence and Executive Communication
### Current implementation: manually invoked feature reporting

### Purpose and cadence

Reuse TKT-002 closure evidence to explain what was achieved and why it matters. Produce audience-appropriate communication for professional audiences and commercial audiences from the same factual record.

**Run after each completed feature package now. Do not establish a weekly automation or defer evidence consolidation until the end of a week.** A weekly rollup can later aggregate the same feature records after the HCD authorizes a cadence. Do not replace feature IDs with week IDs or double-count features during that transition.

The first pilot is MOVE-V1. It can be reported as a gameplay-approved experimental movement feature, with cleanup/knowledge-transfer/final status stated accurately. It must not be described as integrated into a production level or shipped.

### One source record, two audience versions

Use the existing closure index as the structured source record, or extend it with the necessary reporting fields. Record source versions, period/timezone, feature ID, source access, HCD rulings, outcomes, scope changes, important defects/fixes, evidence links, limitations and next decisions.

| Audience output | Purpose | MOVE-V1 example |
|---|---|---|
| Professional case study / executive review | Explain judgment, technical leadership, agent coordination, quality, trade-offs and outcomes | How requirements, independent QA and HCD playtests produced a more dependable slide; frame-rate clearance bug, serialized prefab settings, low-space escape and archive recovery |
| Commercial showcase | Explain the player promise through actual gameplay for players, fans or prospective publishers | Baseball-slide silhouette, fluid stair/ramp traversal and reliable movement through tight spaces |

Default pilot:
1. One consolidated feature evidence/closure record.
2. One compact editable professional presentation plus PDF, approximately 4–6 slides, expanded only when evidence warrants it.
3. One compact commercial draft, approximately 3–5 visual slides or a short captioned gameplay sequence. Use an editable visual format plus static fallback when slides are chosen.

Do not automatically make separate decks for every audience subtype. Adapt the two versions from the same record. No external posting, messaging or sharing occurs without separate authorization.

Professional framing must connect the feature to player and production outcomes; avoid a transcript of test launches. Commercial framing must show what the player can actually do; omit internal tickets and governance detail.

### Evidence and measurement

- Verify claims against code/checkpoints, QA results and HCD decisions. Keep Completed and Pass distinct where that convention is used.
- Engineering-complete, QA-verified, knowledge-accepted and final-accepted are stages of the same work, not additive deliveries.
- Keep original failures and reasoned test corrections discoverable. Do not call a failure an accepted limitation without an HCD disposition.
- Report timing/cost only when recorded and attributable. Distinguish calendar time, active time, integration, QA and rework; avoid overlapping-run totals.
- File counts, tokens, commits and tests passed are diagnostics, not product velocity or percentage of game completion.
- Use forecasts only from comparable measured work; missing data stays unknown. Do not invent historical story points, commercial traction, revenue or user metrics.
- State lab/prototype status and retained scope. Future production integration is a future activity.

Configure exact project/archive/backlog/media sources in the actual execution environment. Local Windows sources require local execution or a verified export; this chat alone does not establish repository access. Read feature deltas and known source versions, not the whole project repeatedly. Missing/conflicting sources produce a bounded report with gaps.

### Roles and review

The reporting producer reconciles sources; the analyst develops outcome/decision framing; the presentation/media role designs both audience versions; an independent reviewer checks claims, arithmetic, style, media identity and audience suitability. Roles may share execution where practical, but agents must not create competing reports.

Independent review checks the actual finished slides and plays delivered motion. The HCD reviews usefulness, tone and release suitability; review does not imply publication approval.

Every capture identifies source scene/build or checkpoint, date and review status. Preserve originals; link canonical media rather than duplicating it. Remove debug overlays/private material from commercial derivatives. Distinguish delivered gameplay, target art and future concepts.

Use one reusable design template with typography, palette, spacing, clear status labels, screenshot framing and restrained motion. PDF is a static companion, not proof animation works.

### Pilot acceptance and repeatability

1. Configure permitted sources, access and a reusable style.
2. Produce the manually invoked MOVE-V1 pilot using existing closure evidence.
3. Check both audience versions against sources and inspect their rendered output.
4. Re-run against the same feature identity; update the same package with an explicit revision rather than creating duplicates or counting it twice.
5. Verify handling of missing sources, contradictory statuses and absent suitable captures. Return a clear gap instead of fabricating a claim or screenshot.
6. Provide a proportional six-question TKT-001 handoff for the implemented reporting workflow and independent accuracy verification.
7. Preserve each feature's historical record. Add corrections with reasons; do not silently rewrite prior outcomes.
8. Consider weekly aggregation later, only after access, source records and the pilot work reliably and the HCD chooses a cadence.

Store outputs outside Unity. Default to one feature folder with the index, professional draft and commercial draft; link raw media. If footage is unsuitable, report that specific missing deliverable and what authentic capture would complete it.

### Portability

Keep reusable roles, schema, templates, checks and measured results separate from project-specific data. Future client/employer work must use its own approved tools, access and data boundaries. This supports a demonstrable professional method without carrying company data or credentials elsewhere.

## Immediate Claude adoption order

Install this feature-triggered scope into the existing governance/task templates, preserving TKT-001. Do not claim installation until verified in the actual repository.

For MOVE-V1:
1. Record the HCD gameplay PASS and the current runnable lab target.
2. Execute the revised cleanup directive: preserve the working experiment, externalize historical data/inactive tests, verify selective recovery, and prepare the focused Git candidate.
3. Use those closure records for the manually invoked TKT-003 pilot and its professional/commercial versions.
4. Have independent QA review the cleaned feature and reporting accuracy.
5. Return the consolidated outputs and any precise gaps. Do not add production integration, export, weekly scheduling or unapproved commit/publication to the task.

