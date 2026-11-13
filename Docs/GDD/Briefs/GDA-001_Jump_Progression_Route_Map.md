# GDA-001 — Jump progression: route-to-tier map and jump-card rules

Issued by orchestration for the Human Creative Director (HCD) work order "Sandbox win conditions before hazards" (2026-11-13 UTC). Filed 2026-11-12 local. **Status: OPEN, not delivered to any agent** (none was assigned).

## HCD decision (final; supersedes any intermediate spoken values)

| Tier | Jump height | Intended purpose |
|---|---:|---|
| Normal | 0.75 m | Standard movement |
| Super | 1.50 m | A card or upgrade opens additional routes |
| Ultra | 2.25 m | A card or upgrade grants the broadest intended map access |

- These are **height targets**. They are not launch-velocity multipliers, and they don't prove that a ledge of that exact height is reachable. Jump height is not a guarantee of climbable ledge height: approach speed, the 0.3 m controller step, capsule size and landing clearance all matter.
- "Ultra reaches everything" is an aspiration to validate, not a measurement.
- Recorded in the Design Bible tab `Jump progression` (JUMP-01..08).

## Current runtime (do not confuse with the tiers)
- Synty staging scene `Assets/DeathDebt/Scenes/Experimental Scenes/TNC_SyntyPrototype_MovementV1.unity` uses the scene-only profile `Movement_V1_SyntyStaging.asset`: jump **1.40 m**, walkable slope **72°** (both TEMP). That is neither Normal nor Super; it is a staging value kept for the objective pass.
- The accepted Movement Lab profile `Movement_V1.asset` is **0.65 m / 45°**. It is **not** the Normal tier and was not changed to 0.75 m.
- Slides keep their own fixed 45° slope cutoff regardless of the walkable slope.
- No runtime implements the three tiers yet.

## Contract interaction
- CC-04 currently reduces jump height by 10% (launch velocity × √0.9) and composes with card and permanent buffs. Preserve these accepted semantics.
- Nominal heights under CC-04: **0.675 / 1.35 / 2.025 m**.
- Before CC-04 is offered in a map, check that pit escapes and mandatory paths still work at 0.675 m.

## What to propose (HCD approval required; nothing here is approved)
1. **Route map.** List the named routes in the staging map, each with the minimum *tested* jump tier. For each route give rise, horizontal gap, landing space, overhead clearance and the return path. Where a route was not measured, mark it untested; don't infer.
2. **Card rules for jump tiers:** acquisition (shop, chest, offer pool), duration (run, minigame, timed), stacking or replacement (does Super + Super = Ultra?), cap, reset (death, restart, run end), and modifier ordering with CC-04 and permanent buffs.
3. **Objective placement policy.** Say which objectives may require Super or Ultra; each one is a separate HCD decision.

## Recommendation from orchestration (not an HCD-approved rule)
- All mandatory objective placements and recovery routes should work **without** an unguaranteed upgrade, at Normal (0.75 m), and also at Normal under CC-04 (0.675 m) if CC-04 can appear.
- Reserve elevated optional shortcuts and advantageous routes for Super and Ultra.
- Flag any objective that deliberately needs a guaranteed upgrade as its own design decision.

## Boundaries
- Don't implement cards, an upgrade economy or new Contract mechanics. The objective increment that issued this brief doesn't implement them either.
- Use the current stat, card and Contract systems as the reference for proposals.
- Label recommendations and HCD decisions separately in the proposal.

## Evidence available
- `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-TRAVERSAL-FEASIBILITY_2026-11-12\` holds traversal measurements: ledge heights, pit exit thresholds, ramps.
- `D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-SANDBOX-OBJECTIVES_2026-11-12\` holds the objective increment's handoff, including where objectives were placed and their reachability notes.
