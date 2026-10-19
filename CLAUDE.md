# ProjectDDG — Death Debt Experiment 1B (Unity)

Operational rules for agents working in this repository. These rules are self-contained; do not rely on agent memory.

## Identity and isolation
- This repo is the isolated Death Debt Experiment 1B Unity project (Unity 6000.3.22f1, URP 17.3, Input System 1.20).
- Never read, access, or modify RogueDot or any other Team Soup project or asset.

## Scope
- Source of truth: [Docs/GDD/Death_Debt_Experiment_1B_GDD_v1_1_Unity_Rebuild.md](Docs/GDD/Death_Debt_Experiment_1B_GDD_v1_1_Unity_Rebuild.md).
- The Claude GDD Gap Resolution Plan is **unapproved**; do not implement its recommendations.
- Do not edit authored GDD text. Propose changes to the creator instead; record creator-approved changes in [Docs/GDD/DEVIATIONS.md](Docs/GDD/DEVIATIONS.md).
- Work proceeds gate by gate (GDD §9.2, Gates A–F). Do not start the next gate's implementation until the creator has reviewed the plan for it.

## Unity Editor access
- Primary path: Unity MCP (`com.unity.ai.assistant` bridge) — `Unity_RunCommand` for Editor scripting, `Unity_GetConsoleLogs` for verification.
- Batched verification (creator-approved, Gate G D8): after a coherent batch of Editor writes or code edits, check the console once for errors/warnings and confirm the result by querying the Editor. Verify immediately after any compile error, and at every gate checkpoint (G1–G5). The final full regression run before a gate's handoff is unchanged.
- Unity batchmode/CLI cannot open this project while the Editor has it open; use it only for headless test runs with the Editor closed.
- Evidence rule (GDD §10.2): never claim compile success, Play Mode success, a test PASS, or an MCP connection without direct output. Report PASS / FAIL / NOT RUN.
- Tests: `DeathDebt.Editor.TestReportWriter.Run(...)` (or menu **Death Debt ▸ Tests**) writes a summary to the folder in EditorPrefs `DeathDebt.TestReportDir` (set per machine to the external logs folder below). PlayMode tests load `Exp1B_Arena` from build settings.
- Scene content is generated: **Death Debt ▸ Build Arena In Active Scene** then **Create Player Rig In Active Scene**, driven by `Assets/DeathDebt/Settings/*.asset`. Change tuning assets, then rebuild — don't hand-edit generated objects.
- Changes made in Play Mode are discarded on exit; persist them through tuning assets.

## Git
- Stage explicit paths only; never `git add -A` / `git add .`. Review `git diff --cached` before committing.
- Binary assets are LFS-tracked via `.gitattributes`; run `git lfs fsck` before committing binaries.
- Never push to `origin` without the creator's explicit approval for that push.

## Agent logs and evidence
- Store all agent logs, probe output, and gate evidence **outside the repo** at:
  `D:\2-Sypher Shared Drive\AI Projects\Claude-ProjectDDG\logs\`
- Never write agent logs, scratch files, or evidence into this repository (keeps the Unity project lean for import and load times).
