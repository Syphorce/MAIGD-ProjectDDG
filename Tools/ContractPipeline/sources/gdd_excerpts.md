# GDD Rev 2 excerpts used by the Contract pipeline (verbatim)

Source: The Next Contestant GDD Rev 2 (Doc 1EciKk1gk_G5kyLPdFouI-MjsvnJw9-jpjSoubG5sXzM), revisionId AHj4eMRcaA0ZP_0It6gKGqbVZ1oRwTfApbJycxkEiGRudc2TDsxn8DLu7u6VR_UYrxMfhYM9CqVadbEs6ELVrCTIWvA6bkOr9ggRvAkJeg, fetched 2026-11-06. Full flattened text (277,905 chars) sha256 fd3b7864d2bdcfa563275806fbd46b340b4173d06f0cb3ed4f2b170f272a7df4 lives outside the repo.

## GDD-4.3.1 Health and damage contract

4.3.1 Health and damage contract (APPROVED D07, D08, D11, D12, D15, D19)
Pool. The player has Health from 0 to Max Health. Base Max Health is BALANCE PROPOSAL; the permanent store can raise it (§8.5).
Damage. Each hazard definition has a damage value, which a minigame can override. Early minigames teach with low damage; later ones are more lethal. A minimap icon never deals damage.
Invulnerability. Each damaging hit starts a 0.5 s base window during which no further damage applies. Cards can extend it within the stack caps of §8.1. Several contacts inside one physics step resolve as one hit: the highest damage value applies, and the rest are ignored and logged. (Tie rule: REQUIREMENT for determinism.)
Persistence. Health carries between minigames and through intermissions, with no free reset. It is restored only by the Heal and by healing effects (§8.3). A new run starts at the full upgraded Max Health.
Zero Health. The run ends immediately, with no checkpoint (§5.5). If an explicitly acquired second-life effect is active, it revives the player once in that run. Revive Health and its interaction with invulnerability are CREATIVE DIRECTOR DECISION REQUIRED (Appendix G).
Feedback. Health is shown on the always-visible stylized HUD (§9.1). Each hit also produces a directional damage indicator, a restrained camera or vignette response, and a hit sound. Low Health has a critical state that is readable without color alone.

## GDD-5.2 Minigame types and objective contract

5.2 Minigame types and objective contract (APPROVED D01)
Every minigame is a MinigameDefinition authored in the Live Level Editor (§10.5). It holds:
id, type and objective parameters;
the live time limit and the hazard schedule;
damage overrides and an intensity tag;
payout (BALANCE PROPOSAL);
failure-penalty type and amount (BALANCE PROPOSAL);
Host cue IDs, spawn and objective markers, and the safe-exit rule.
Type | Success | Objective failure

## GDD-5.6 Normal-path victory and banking

5.6 Normal-path victory and banking (APPROVED D06)
Completing the final normal minigame with Health > 0 commits NormalPathVictoryCommitted exactly once, moving all unspent carried cash into the persistent wallet and setting carried cash to $0. This banking transaction is distinct from FinaleOutcomeCommitted. A subsequent finale failure never reverses banked money, never clears FinalUnlocked and never fires an incompatible second run-terminal commit. Run Result shows banked funds, debt change and the final-challenge offer when eligible.

## GDD-8.5 Outer Game Loop Shop and permanent Contracts (shop Contracts are a different concept)

8.5 Outer Game Loop Shop and permanent Contracts (APPROVED D05, D26; HCD 2026-10-22)
The Outer Game Loop Shop is accessible between runs, after Run Result and before Run Start. It spends the persistent wallet on permanent upgrades. This is a functional name, not the narrative name; the Human Creative Director will approve a thematic name later.
Items for MVP, all purchasable immediately, none owned for free:

## GDD-10.6 State ownership and transaction contract

10.6 State ownership, save persistence and transaction contract (ACTIVE)
Screen scope: focus state, UI modal and buffered input clear on screen change. Minigame scope: objective progress, spawn queue, hazards, warnings and timers clear at resolution/death/transition. Run scope: Health (persisting between minigames), run-only Luck, stacked cards, carried cash, Heal price and second-life charge. Profile scope: $1,000,000 starting debt minus committed repayments, persistent wallet, paid store stats and Contracts, `FinalUnlocked`, `FinaleWon` and narrative-seen flags. Settings persist separately. A new run begins at upgraded maximum Health and carried cash $0 unless an explicitly purchased Contract changes starter cash.

## GDD-5.7 Final challenge

5.7 Final challenge — the debt-zero gauntlet (APPROVED D18, D20, D23, D24, D25)

## GDD-9 Architecture (EffectStack / EconomyService ownership)

Simulation: RunStateMachine, FirstPersonPlayerMotor, HazardRegistry, movement strategies and collision resolver own real gameplay.Observation: WorldToMapProjector, MapOverlapResolver, TacticalMapPresenter read simulation and render UI only.Modification: card, Contract and store effects apply through one EffectStack that adjusts player, telegraph, healing or map parameters. They never create a parallel rules engine.Economy: EconomyService, through TransactionCommitGuard, is the only writer of debt, wallet and carried cash. UI requests transactions; it never mutates balances.Diagnostics: metrics and QA commands read state / insert declared test stimuli without silently altering ordinary player runs.

## GDD-Scope Delivery gates

Gates: November 6 independently playable full loop • November 13 content/feature freeze • November 24 polished playtest build with a playable final challenge • December 6 assignment deadline (D20, D32). THIS IS THE ACTIVE PROJECT SCOPE.
