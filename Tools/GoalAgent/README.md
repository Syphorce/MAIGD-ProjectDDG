# Goal-oriented coding agent (Assignment #5)

`agent.py` reads requirement records, scans the existing code, classifies each feature, gates on prerequisites, scores eligible work, has a model write the code, then recompiles and re-checks after every write, repairing within bounds or rolling back.

## Version 2.1 (2026-11-15 ~20:30): strict runtime receipts, portable paths

- **Receipts.** `verify_receipt()` replaces the 2.0 check, which accepted `{"result":"PASS"}` alone. A receipt must be a JSON object with the expected `requirement` and `result` exactly `"PASS"`. Its `sourceSha256` must cover every generated source of the requirement's writable prerequisites (`required_generated_sources()`, derived from the profile) with matching hashes. Its `scene` and `sceneSha256` must match the record's `externalScene`. Otherwise the requirement stays `blocked`, with the reason.
- **Paths.** `--repo-root <capstone>` (default: two folders up; the agent refuses non-Unity folders). `--inputs-root <dir>` resolves `{inputs}` in the profile; the submission ships `evidence/inputs/`. Harness paths are passed as MSBuild global properties, so the frozen `.csproj` files are unchanged.
- **Tests.** `python -I Tools/GoalAgent/tests/test_verify_receipt.py` (10 tests, no Unity).
- Generation, scoring and the gameplay files are unchanged. The 2.0 run is kept as history (source copy and diff in the evidence folder `TNC-A5_2026-11-15/history_v2.0/`).

```
python -I Tools/GoalAgent/agent.py --profile course --repo-root <capstone> --inputs-root <dir> --logs-root <dir> --dry-run
```

## Version 2.0 (2026-11-15): profiles, GDD reading, course case study

What changed from 1.0 (the Contracts run documented further down, which still runs unchanged as the default profile):
* **Profiles.** `--profile course` loads `profiles/course/{config.json, features.json, acceptance/, compilecheck/}`. With no `--profile` the agent loads this folder's own files (Contracts, 2026-11-06).
* **Reads the GDD.** `config.json > sources` names the GDD Rev 2 plain-text export (and the MGPS-002 ledger/decision files). Every requirement record cites passages (`sourceRefs`); each scan re-finds them, records line, section and hash, and puts the verbatim text in the writer prompt. A citation that cannot be found makes the record `blocked`. A coverage pass lists the course appendix's must/should statements and marks which ones the manifest cites.
* **Six statuses.** `verified`, `unverified`, `partial`, `missing`, `blocked`, `out-of-scope`. Existing hand-built requirements (`kind: existing`) count as verified only if prior test results name the required passing tests and the source bytes still match the manifest those tests ran on.
* **Weighted, transparent scoring.** `score = 3*hcdDirection + 3*playerImpact + 2*assignmentRelevance + 2*unlocks + 2*gap - 2*uncertainty - 2*changeRisk - effortHours`. Eligibility is a gate (authorized, traceable, writable, prerequisites verified). Ties go to lower change risk, then id. Every scan logs the score of every unverified item, including ineligible ones, with the reason it is ineligible.
* **Unity code check.** `kind: unity-code` features compile offline against the Unity 6000.3.22f1 DLLs (`compilecheck/CourseKitUnityCompile.csproj`) and must satisfy a static contract (required calls into the verified logic, forbidden placeholders). Runtime behaviour is a separate `unity-external` requirement, proven only by an evidence file from the Unity owner that carries the SHA-256 of the generated files it tested.
* **Stops** on: goal met, nothing eligible, iteration cap, writer-call/cost budget, wall time, or no progress (a repair producing byte-identical files).

Course run (2026-11-15, `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-A5_2026-11-15\agent_runs\run_20261116T002543Z`): 2 iterations, 2 writer calls (Sonnet), USD 0.28, 47 s. Generated `CourseKit/Scripts/Logic/Generated/CourseSweepWarningRules.cs` (11/11 frozen tests) and `CourseKit/Scripts/Generated/CourseSweeperWarning.cs` (Unity offline compile + contract), each verified on its first attempt. The repair loop and rollback were not exercised in this run either. The Play Mode requirement stayed blocked until the Unity owner supplied evidence.

```
python -I Tools/GoalAgent/agent.py --profile course --dry-run   # read GDD, scan, classify, score; no writes, no model
python -I Tools/GoalAgent/agent.py --profile course             # full loop
python -I Tools/GoalAgent/agent.py --profile course --resume <run_dir>   # rescan after Unity evidence arrives
```

---

# Version 1.0 record (Contracts, 2026-11-06)

## Run
```
python -I Tools/GoalAgent/agent.py --dry-run        # scan + score + choose only (no writes, no model calls)
python -I Tools/GoalAgent/agent.py                  # full loop
python -I Tools/GoalAgent/agent.py --resume <run_dir>
```
Host dependencies: Python 3 (stdlib), the `dotnet` SDK (compiles the pure-C# `DeathDebt.Core` plus the frozen acceptance harness outside Unity), and the Claude Code CLI (`CLAUDE_CODE_EXECPATH`, headless `-p`, all tools disabled) as the code-writing model. Source: `agent.py`, `config.json` (limits), `features.json` (requirement records, specs, scoring), `acceptance/` (frozen tests + `FROZEN.json` hashes).

## The reasoning layer
* **Requirements -> features.** `features.json`: F1 shared tracker + CC-01, F2 CC-02 hit counting, F3 2x TOTAL reward math, F4 CC-04 modifier slot, F5 Unity wiring. Each lists requirement IDs, prerequisites, effort estimate, expected symbols and a frozen acceptance file.
* **Gap detection.** `missing` = no expected symbol in `Assets/DeathDebt/Scripts/Core/MinigameContracts/`; `partial` = symbols exist but compile or the frozen tests do not fully pass; `verified` = compiles and every frozen test passes (a class name alone is never proof); `blocked` = unmet prerequisite or needs a check the agent cannot run.
* **Scoring** (estimate, not approved balance): `score = 10*(5-hcdRank) + 6*unlocks + 4*gap - effortHours`; eligible only if all prerequisites are verified; ties -> lower HCD rank, then id.
* **Write.** Writer output must be file blocks under the feature folder only; other paths are refused. `acceptance/` is hash-checked at start; a mismatch aborts, so tests cannot be weakened.
* **Rescan** after every write/repair; **bounded** to 3 repairs per feature, 10 writer calls, USD 4, 1,800 s. A feature that cannot be verified has its own files rolled back; pre-existing files are never touched. State is checkpointed in `state.json` (`--resume`).

## What actually happened (run `run_20261106T175702Z`, redacted copy in `evidence/`)
| Step | Selected | Score inputs | Result |
| --- | --- | --- | --- |
| 1 | F1 tracker + CC-01 | priority 4, unlocks 3, gap 3, effort 2 -> 68 (F4 was 37; F2/F3 gated) | writer call 1 -> 15/15 tests |
| 2 | F3 reward 2x total | eligible after F1 | call 2 -> 6/6 |
| 3 | F2 CC-02 | eligible after F1 | call 3 -> 10/10 |
| 4 | F4 CC-04 modifier | last eligible | call 4 -> 8/8 |
Final: F1-F4 `verified`, F5 `blocked` (needs Unity Editor/MCP). 4 writer calls, USD 0.457, 105 s, human intervention during the run: none. Every feature passed on the first attempt, so the **repair loop and rollback were not exercised in this run** (they are implemented, not demonstrated). Unity then compiled the agent-written files with no console errors (checked by the orchestrator through MCP, not by the agent).

## Manual changes and limits (honest)
* Humans/Orchestration wrote, before the run: the agent, `features.json` (including each feature's API spec), and the frozen acceptance tests. The agent wrote only the seven files in `Assets/DeathDebt/Scripts/Core/MinigameContracts/`.
* Not yet agent-built: **Unity wiring (F5)**, so nothing is playable yet. The delivered feature is the tested rules core (counting, lifecycle, reward math, modifier composition), not an in-game Contract. F5, the CC-05 Time Shaver feature, UI, and the `RunSession` payout fold-in remain. (As of the agent run. Superseded: F5, the UI and the payout fold-in were completed by the host session on 2026-11-06, and CC-05 on 2026-11-07; see the update sections below.)
* The agent has no Unity Editor access; F5 needs an orchestrator-supplied `external/unity_compile.json`.
* Acceptance tests are Engineering-written, not independent QA; independent QA has not run.
* Token counts are the writer's reported usage; orchestration-session token use is not measured here.

---

## Update: integration into the playable capstone (host session, 2026-11-06)

`state.json` in the agent's run is unchanged: F1-F4 `verified`, **F5 `blocked` for the agent** (the CLI writer has no Unity Editor). F5 was then completed by the **host/Orchestration session**, so authorship is split and must be described that way:

| Part | Who | Evidence |
| --- | --- | --- |
| Seven Core files (tracker, definition, result, reward, stat modifier, exit enum, enums) | **Coding agent** (4 writer calls, run `run_20261106T175702Z`) | 39/39 frozen harness checks; Unity compiled them |
| `RunSession` overload + frozen payout, `PlayerHealth.HitResolved`, motor Contract slot, `RunStateMachine` hooks, HUD text, catalog loader, `MinigameContractHost`, editor wiring menu, scene wiring, JSON copies into `Resources/`, tests | **Host/Orchestration** (direct edits + Unity MCP) | Unity EditMode 18/18, PlayMode 13/13, full EditMode 659/659, MovementLab smoke 15/15 (see ledger) |
| Offer/reward/traversal functional playtest | **HCD** | `HCD_DECISIONS_2026-11-06.md` |

The agent-written `MinigameContractTracker`, `MinigameContractReward` and `ContractStatModifier` are used unchanged at runtime (host code calls them; it does not duplicate them). Claim only that **at least one agent-generated feature is wired into the playable capstone**, not that integration was automated.

### Manual host / Editor steps
1. Verify `Application.dataPath` is this repo (Unity_RunCommand).
2. `Death Debt > Contracts > Wire Contracts Into Active Scene` (adds `MinigameContractHost`, assigns health/player/input, sets `RunStateMachine.contractHost`), then save the scene (done for `ART03_Synty_Arena`).
3. Copy `Tools/ContractPipeline/output/generated/CC-*.json` into `Assets/DeathDebt/Resources/MinigameContracts/` byte-for-byte (hashes compared) and refresh.
4. Run the targeted tests via `TestReportWriter.Run(...)`.
5. Play `ART03_Synty_Arena`: Begin; in Intro press F / gamepad Y to accept, G / gamepad B to decline.

### Still not exercised / not done
* The repair loop and rollback were implemented but **never exercised** (every feature passed first time). A disposable-fixture exercise was not run; label them implemented, unexercised.
* (As of 2026-11-06.) CC-05 was not implemented, and a gamepad flow and a packaged-build run were not run. Superseded: see the 2026-11-07 update below (CC-05 implemented; simulated gamepad and a packaged-player loader smoke run; the physical controller check was skipped by HCD decision H-06).
* A5 assignment PDFs were not read; complete rubric verification is not claimed. Known explicit A5 requirements: executable priority/gap/write/rescan logic (above), at least one working agent-generated capstone feature (above), this README on selection and manual changes.

---

## Update 2026-11-07: CC-05, scripted run, packaged build (host session)

* **CC-05 authorship.** `ContractTimeScaler.cs` (Core/MinigameContracts) is **host-written**, not agent-written: CC-05 was added after the agent run and was not routed through GoalAgent (scope protection: no new agent features were requested). The seven agent-written files are unchanged. The agent's `state.json` and `features.json` do not know about CC-05; `owned_files()` in `agent.py` would now scan the folder and include this file, so re-running the agent against the folder would treat it as existing code.
* **Repair loop and rollback** remain implemented but **never exercised** (the HCD did not ask for a disposable-fixture exercise; nothing here claims it).
* **Scripted playable run.** `Tests/PlayMode/ContractFlowPlayModeTests.cs` drives the real `ART03_Synty_Arena` through Intro, Live and Resolve with the real run state machine, health, motor, economy and HUD; hazards are neutralised and damage is injected, keyboard and gamepad are simulated devices (HCD H-06: no physical controller check). It is an engineering test, not a human playtest and not independent QA.
* **Packaged build.** `ReleaseBuilder.Build` with the ART03 scene list, outside the repo; a headless run of the player proves loading and hashes only (release players have no dev drivers).
* **Manual host/Editor steps added:** run the build via the Unity MCP command (the `delayCall` approach does not fire in an unfocused Editor); set `MinigameContractHost.offeredIdsByMinigame` in the scene (the code default does not update an already-serialized component) and save the scene.
