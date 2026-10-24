# Deferred Design-Audit Backlog (post-roadmap)

HCD direction (G3 authorization, 2026-10-23): **finish G0–G5 first; audit, rebalance and polish the complete game afterwards.**

Nothing in this list is authorized for implementation. Items are recorded here so they are not lost, and so nothing is built early. Each needs an HCD decision after the full playable game exists.

| # | Topic | Observation / source | Status |
|---|---|---|---|
| A01 | Economy and repayment horizon | Under the current configuration the $1,000,000 debt takes far more than 5–10 successful runs (see the G3 economy diagnostic in the Gate report). The D21 target is not met. | Design debt, deferred |
| A02 | Cash carried between runs | Banked wallet money is not carried into the next run (by design, D06/D14). The HCD flagged it as a possible concern. | Deferred; no automatic carryover |
| A03 | Luck influencing earnings | Luck affects only card rarity and Heal potency (D13). It has no payout effect, and no payout multiplier exists. | Deferred |
| A04 | Luck visibility / fractional Luck | REPAY Luck is floored per repayment (1 per $10,000), so repayments under $10,000 give 0 Luck. Fractions do **not** accumulate across repayments. Options: accumulate within the run, or change the rate. | Deferred (HCD decision) |
| A05 | New upgrade ideas | Only Movement Speed, Max Health and Luck exist (D05). | Deferred |
| A06 | Additional Contracts and card types | Two TEMP Contracts; the card pool is C01/C02/C04/C05. C06–C10 are candidates in GDD §8.1. | Deferred |
| A07 | Contract names, values and prices | Contract Reprieve (+1 Guard, $6,000) and Opening Credit (+$500, $3,000) are TEMP. The UX spec proposes alternatives ($25,000 / $15,000 / $2,000). | HCD review at G3 |
| A08 | Shop tier prices and values | G1 placeholder catalog ($1,000 / $2,500 / $5,000 per stat). | HCD review |
| A09 | Reward chest | Random weighted card vs. a player choice of two; placement (minigame 3, (4,0)); whether to extend the safe intro (`extraIntroSeconds`, currently 0). | HCD review at G3 |
| A10 | Difficulty and encounter tuning | Wave density, hazard speeds and damage are G2 provisional. | Deferred |
| A11 | Health feedback / hit flash | From the G1/G2 reviews. | Deferred |
| A12 | Sound, VFX, juice | Chest glow and animation, shop presentation, wallet counter animation. | Deferred |
| A13 | Narrative presentation | Host, Investors, intake beat, thematic shop name. | G4 / deferred |
| A14 | Device-aware glyphs | Prompts show combined "[E] / [X]" text. | Deferred (UX) |
| A15 | Directional (spatial) menu navigation | UI Toolkit moves focus in tree order; the 2-row shop grid is navigated linearly. | Deferred (UX polish) |
| A16 | Transaction-id log growth | About 6 ids per run accumulate in the profile; pruning of completed runs is not implemented. | Engineering backlog |
| A17 | Paying debt from the wallet outside a run | G-20: not in MVP. | Deferred |
| A18 | General player-experience improvements | Collected from playtests. | Deferred |
| A19 | BACK TO TITLE placement / discoverability (G3 HCD playtest) | The HCD could not find it during G3 play. Waived as a G3 requirement by the HCD (G4 authorization §4); deferred usability item, not a blocker. | Deferred (UX), recorded G4 |
| A20 | Pre-finale Heal / intermission | GDD §5.7 default is "current Health after one pre-finale intermission with Heal". After the victory bank, carried cash is $0 and the wallet never pays in a run, so the existing Heal can't be bought. G4 enters the finale at current Health with no Heal (PROVISIONAL). | HCD decision (escalated in G4 report) |
| A21 | Ending skip after first view; narrative-seen flags | GDD §3.4: beats skippable after first view. G4's ending is never skippable (no seen flag written). | Deferred |
| A22 | Finale replay after completion | After FinaleWon, completing a normal path offers the finale again (replay); FinaleWon stays true. | HCD review |
| A23 | Enter after the intermission choice can buy Heal (G5 finding, P2) | G3_UX_Spec §9.1 moves focus to an affordable Heal after the primary choice, so Enter / South (labelled "[Enter] CONTINUE") buys the $5,000 Heal; the player must navigate Down to CONTINUE (Escape there also opens the pause menu). Standalone G5 normal-rules run: one unintended Heal. An *unaffordable* Heal no longer takes focus (G5-D01 fix). | HCD decision (UX), recorded G5 |
| A24 | Ending "[Click]" hint (G5 finding, P3) | The ending hint says "[Enter / Space / Click]"; only a click on the CONTINUE button advances (the full-screen card ignores clicks). | Deferred (UX), recorded G5 |
| A25 | Ending open hitch (G5 finding, P3) | One ~230 ms frame when the ending opens (procedural score generated on open). | Engineering backlog, recorded G5 |
| A26 | Third-party Sentis shaders in the player (G5 finding, P3) | `com.unity.ai.inference` (Editor AI tooling dependency) ships its Resources shaders in the player and produces the ~486 build warnings. No runtime effect observed; removing the package is outside G5 scope. | Engineering backlog, recorded G5 |
