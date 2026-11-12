> Installed 2026-11-11 from the HCD-authorized `TNC_Increment_Cleanup_Precommit_Directive.md` (sha256 1e78e07b03de6cb7462aa9a757614f22c89c2c22c17c4edb8f78985e179f17b1), the TKT-002 companion procedure. Text below is unchanged.

# Team Soup — Feature Cleanup and Pre-commit Gate

HCD clarification · November 11, 2026
Companion to Team_Soup_TKT002_TKT003_Standards_Draft.md.

## Current scope supersedes the older production gate

The project is conducting experiments while the HCD develops the production level/design separately. Clean up **after every completed feature package**, not only once per increment or week.

Retain the minimum required to run, edit and demonstrate the accepted feature in its existing experiment/lab. Separate historical tests, logs, captures and reasoning into a recoverable external archive.

**Do not require production-scene integration, promotion into Exp1B_Arena, game export or a shipping build.** The absence of Experimental assets from the current build-scene closure is not a cleanup blocker. Preserve working experimental code regardless of folder name.

For MOVE-V1, gameplay PASS is recorded. Preserve current Movement Lab access, player/character dependencies, accepted movement/tuning/poses, camera functionality, useful controls and PlaytestHUD. Apply TKT-001's separate knowledge-transfer/final-acceptance rules without resetting gameplay approvals.

## 1. Inventory retained feature dependencies

Read current instructions, code, scene state and evidence. Verify Unity project identity before Editor operations; coordinate the shared Editor and preserve unrelated/unsaved HCD work.

Inventory the feature's files and changes with paths, tracked/untracked/modified state, purpose, dependencies and disposition. Separate .meta counts from source counts.

| Disposition | Action |
|---|---|
| RETAIN — feature | Keep scripts, assets, prefabs, animation, profiles/settings and dependencies required for the accepted experiment |
| RETAIN — supporting tools | Keep the minimum lab scene, controls, HUD and authoring tools needed to use/review the feature |
| ARCHIVE — QA | Externalize inactive QA/Engineering suites, fixtures, capture helpers and test-only assemblies |
| ARCHIVE — evidence | Preserve logs, CSV/XML, captures, rationale, significant failures/corrections, handoffs and historical checkpoints externally |
| UNRELATED | Preserve unfinished or separate HCD/agent work; exclude it from this commit candidate without deleting it |
| GENERATED | Handle caches/build outputs under normal project rules; never confuse them with authored source |

Do not delete by names such as Experimental, CharacterLab, Tests or Editor. Inspect actual serialized GUID references, assembly refs and runtime load paths used by this project.

Environment modules or other live systems may reference CharacterLab. Preserve needed dependencies or decouple the specific connection safely; do not delete those modules to satisfy a smaller count.

For kept files, explain why they are needed. For archived files, establish that the retained experiment does not need them during ordinary operation.

## 2. Preserve before removing

Use a verified external location outside the Unity project and its main Git worktree. Reuse the existing feature evidence root where practical; do not duplicate historical archives.

Keep one consolidated feature index/manifest recording original paths, .meta/GUIDs, assembly/fixture dependencies, versions, source/checkpoint hashes, selections/results and HCD rulings. Record a commit SHA only when one exists.

Copy and verify byte hashes before removing eligible originals. Keep the record of failed approaches, QA corrections and architectural reasoning: the HCD wants to use that history for future presentations.

Do not use git clean/hard reset, delete unrelated work, delete Library to claim an improvement, or treat all uncommitted data as junk.

A permanently connected local package or symlink back into imported folders does not count as unloading archived tests. A .gitignore rule alone does not remove Unity import/compile work.

## 3. Demonstrate selective restore/run/unload

Prefer temporary restore to original project-relative paths if it avoids unnecessary packaging refactors. An optional local package is acceptable where it is demonstrably simpler, but must be disconnected afterward. Unity-dependent tests must be imported through a supported method; independent non-Unity analysis can run outside Unity.

Provide one external entry point that:
1. Restores only the requested suite and dependencies with original GUIDs.
2. Fails on conflicts instead of overwriting live files.
3. Runs selected Unity tests with outputs written externally.
4. Unloads only what it introduced, restoring temporary manifests/settings.
5. Protects files independently modified after restore and reports incomplete cleanup.

Demonstrate a representative suite and state the tested scope. If its test runner lives in the lab test assembly, restore that runner on demand; its absence from the ordinary loaded project is not a requirement to invent a production-arena smoke tool.

No claim that every historical suite is runnable unchanged follows from one successful recovery demonstration.

## 4. Verify the cleaned runnable experiment

After archive integrity is established:
- Remove only verified, eligible historical/inactive content.
- Compile and inspect references/missing scripts.
- Load the agreed feature scene and run targeted checks for the retained accepted behavior.
- Verify the project does not need the archive loaded for ordinary feature use.
- Verify the recovery workflow returns it to that lean state.
- Have independent QA check disposition and preserved behavior.

A retained lab controller/HUD is a valid dependency at this stage. Do not archive the only usable demonstration environment simply because it will not ship.

Keep a short feature dependency/workflow pointer in an existing repository document. Historical reports remain external; do not create a duplicate report tree under Assets.

If cleanup changes behavior, disclose it and verify the changed candidate before carrying forward acceptance.

## 5. Prepare a focused Git candidate

Git status is not a file-purpose classifier:
- Required new feature files must be included even when untracked.
- Evidence/test archives may be intentionally outside the main repo.
- Unrelated uncommitted work remains protected for its own task.
- Generated files follow existing ignore rules.

Present explicit proposed commit paths, kept/archived counts, external archive location, restoration commands, verification, known limits and remaining HCD acceptance items. Do not stage-all, commit or push without the corresponding authorization.

Do not introduce dependencies on absolute external archive paths into feature runtime code. Keep the feature's source/dependencies reproducible from the intended repository snapshot; disclose any unverified clean-checkout portability.

## 6. Performance and file discipline

Measure a lightweight before/after baseline under comparable conditions: active source/test assemblies, compile/domain reload, refresh/import and Play entry where observable. State warm/cold conditions and measurement limits. Do not infer speedup from file counts.

From now on:
- Write logs, captures, traces, checkpoints and analysis outside Unity imported folders immediately.
- Reuse existing test suites/runners and only load suites needed for current work.
- Externalize completed diagnostics regularly.
- Use one feature ledger and consolidated index/handoff; update them rather than create one report per agent/pass.
- Close each completed feature before its commit. Do not wait for the end of a week.
- Do not turn ordinary regression coverage into a large tooling platform.

## 7. Reporting and closure

Extend the feature closure index with the evidence required by TKT-003. Invoke a report manually for each feature now; no weekly schedule is authorized.

For MOVE-V1, produce a pilot professional case-study/executive version and a commercial gameplay-showcase version from authentic evidence. Keep experimental status explicit; do not claim production integration or release.

Include the six TKT-001 answers for the archive/recovery workflow: operation, locations/ownership, rationale versus alternatives, modification, troubleshooting/rollback, and limitations/debt. Independent QA verifies final handoff accuracy.

Expected result: lean runnable experiment, focused Git candidate, verified external history, demonstrated recovery, preserved HCD rulings, and a reviewed reporting pilot. Do not add production integration/export as a closure condition.

