# Death Debt - G4 Greybox UX Spec (Complete Greybox Path: Finale and Ending)

Author: Creative / UX. Audience: Engineering Lead (UI Toolkit integrator), HCD, Independent QA.
Basis: G4 HCD scope; GDD Rev 2 §§3.1-3.4, 5.7, 9.2-9.4; `G3_UX_Spec.md` (all G3 formats, focus, hold-guard and accessibility rules still apply unless overridden here).
Labels: **PROVISIONAL / pending HCD tone approval** = every string, colour, timing and sound below. No Host line is approved (GDD 3.2.2). Final tone, the ending and any voice/generative asset use are HCD decisions (GDD 3.2.4). Canvas 1920x1080. Formats as G3: money `$12,500`, ASCII `->`, ASCII hyphen minus, health `HP 75 / 100`. Panels `display: none` in USS, shown by code; non-interactive elements `picking-mode="Ignore"`. Vocabulary: Wallet = banked; Carried cash = in-run.

---------------------------------------------------------------------
## 1. Flow

```
Normal path complete (debt $0, FinalUnlocked) -> RUN RESULT + FINALE OFFER
  ENTER NOW -> Finale intro -> Finale (same arena) -> won  -> resolve banner -> ENDING cards -> credits -> Title ("Completed")
                                                   -> fail -> resolve banner -> FINALE-FAILED RESULT -> CONTINUE -> Shop
  NOT YET   -> offer line (§2.2) -> CONTINUE -> Shop
```
Ending cards are not skippable on first view (GDD 3.4); after FinaleWon has been seen once, `[Esc / B]` may skip to credits.

---------------------------------------------------------------------
## 2. Finale Offer (`finale-offer`, panel inside `result-overlay`, below `result-ledger`; shown only after normal-path victory with FinalUnlocked)

| Element | Copy (PROVISIONAL) |
|---|---|
| `offer-heading` (28 bold caps, 3 px frame) | `THE FINAL GAUNTLET IS OPEN` |
| `offer-host` (22, prefix `HOST:`) | `HOST: Your debt is paid in full. One last act, and the house lets you walk. Shall we?` |
| `offer-note` (18, plain) | `Banked money is already safe in your Wallet. You enter with your current Health, HP {h} / {max}. No Heal is available: your carried cash was banked to $0.` |
| `offer-enter` | `ENTER NOW` (fixed label) |
| `offer-later` | `NOT YET` (fixed label) |

Rules: `offer-note` shows live Health. If Health is full, still show the sentence. If the Finale is offered while debt reached $0 during this path, the §6 beat plays first, then the offer.
Focus: `offer-later` is initial focus (safe default; commits a lethal challenge); order `offer-later` -> `offer-enter`; Left/Right toggles; B / Escape = focus `offer-later` (does not decide). Hold guard 0.75 s as Run Result. `result-continue` is hidden while the offer is open.

### 2.1 After NOT YET (`offer-declined`, replaces the panel, 22)
`HOST: Take your time. The door will still be here after your next run.` then `result-continue` appears (focus). Offer returns after the next completed normal path (no separate rematch).

---------------------------------------------------------------------
## 3. Finale intro and HUD

`finale-intro` (modal, 0.85 backdrop, panel 900 wide; input guard 0.35 s):
| Element | Copy |
|---|---|
| `fin-title` (48 bold caps) | `FINAL GAUNTLET` |
| `fin-brief` (24) | `No cards. No cash. No second chances. Outlast every hazard and reach the exit.` |
| `fin-count` (32 bold, large) | `BEGINS IN {n}` (3 -> 1), then hide; auto-start, no confirm |

(The brief is two lines max; engineering may reword to match the actual finale rules, keeping it short and accurate.) HUD header `fin-hud-header` (22 bold caps, top-centre under money panel): `FINAL GAUNTLET`. Optional sub-text `HP {h} / {max}` already shown in the Health HUD; do not duplicate.

### 3.1 Resolve banners (`finale-resolve`, centre, 40 bold + 22, 2.5 s then continue automatically)
| State | Copy |
|---|---|
| Won | `GAUNTLET CLEARED` / `The show is over. Nobody has done this before.` |
| Failed | `GAUNTLET FAILED` / `Your Health is gone. The door stays shut.` |

---------------------------------------------------------------------
## 4. Finale-failed result (`result-overlay`, G3 layout; no cash rows beyond what is shown)

| Element | Copy |
|---|---|
| `result-title` | `GAUNTLET FAILED` |
| `result-subtitle` | `The final act ended. Your debt is still $0.` |
| ledger row 1 | `[KEPT] Banked money stays in your Wallet: ${W}` |
| ledger row 2 | `[KEPT] Final Gauntlet stays unlocked` |
| ledger row 3 | `[NEXT] Complete another normal path to face it again` |
| ledger row 4 | `Wallet ${W}   Debt $0` |
| `result-host` (22) | `HOST: Close. The door doesn't mind waiting. Neither do we.` |
| `result-continue` | `CONTINUE` (to Shop). Hint as G3. |

No `[LOST]` row (nothing carried was forfeited; no death event). Hold 0.75 s.

---------------------------------------------------------------------
## 5. (reserved: no content; section numbering kept for G3 parity)

## 6. Debt-zero unlock beat (fires once when debt reaches $0, by automatic deduction or REPAY)

| Where | Copy |
|---|---|
| Resolve/receipt line (HUD receipt, 20 bold) | `DEBT PAID IN FULL - FINAL GAUNTLET UNLOCKED` |
| Host line (when beat has a text panel, 22) | `HOST: Zero. Well, well. There is one more act, if you have the nerve.` |
| Run Result line (under `result-subtitle`, 22 bold, frame 2 px) | `[UNLOCKED] Debt is $0. Complete this path to be offered the Final Gauntlet.` |
Run Result variant if the path is already complete when debt hit $0: `[UNLOCKED] Debt is $0. The Final Gauntlet is open.`

---------------------------------------------------------------------
## 7. The ending (`ending-overlay`: full-screen still, text box bottom 22% of frame, `[Enter / A] Continue` hint right-aligned)

Card format: speaker tag `HOST` / `CONTESTANT` (20 bold caps, own line) or none for narration (italic off, 26). Max 160 characters per card. Input: confirm advances; hold guard 0.35 s per card; fade not required. Mask slip: HOST cards 4-6 are shown with the cold treatment in the still (§9 group 8).

| # | Tag | Text |
|---|---|---|
| 1 | | `The last hazard goes quiet. The arena is silent. Your hands will not stop shaking, but you are standing.` |
| 2 | HOST | `Ladies and gentlemen... our contestant! A perfect finish. Let's hear it for them!` |
| 3 | | `The applause comes from speakers. Up in the box, the faceless shapes sit very still.` |
| 4 | HOST | `That is the end of the show. I wish I could say it was a pleasure.` |
| 5 | | `The smile on the mask does not change. The voice under it does. The cameras are off.` |
| 6 | HOST | `Go on. The door is open. It is no trick. We honour our contracts. Even this one.` |
| 7 | | `The exit door swings wide. Dawn light, cold and real, spills across the stone.` |
| 8 | CONTESTANT | `I don't owe you anything anymore.` |
| 9 | | `No one stops you. The marquee behind you gutters to a dim flicker, then holds.` |
| 10 | | `Under your arm: the recorded broadcast and the ledger. Every number. Every name they used.` |
| 11 | CONTESTANT | `They watched us long enough. Now everyone gets to see what happens in there.` |
| 12 | | `You walk toward the road and the city beyond. You are free. And you are going to tell them.` |

All cards verified at or under 160 characters (longest about 105). No twist; the Host's last line is the show releasing its hold, not a trap.

---------------------------------------------------------------------
## 8. Completion card, credits, Title mark

`completion-card` (centred, 52 bold caps, then 24): `YOU ARE FREE` / `Death Debt - the show is over.` then `[Enter / A] Credits`.

`credits` (centred scroll or 3 stills of text, 24; Enter / A advances, 0.35 s guard; 12 s auto-advance each if no input):
```
DEATH DEBT
Human Creative Director
Multi-agent production (Claude)
Original placeholder art and procedural audio
Thank you for playing.
```
Then Title. Title `title-complete` (22 bold, 2 px frame, under `title-name`, shown only when FinaleWon is true): `[COMPLETED] You escaped the show.`

---------------------------------------------------------------------
## 9. Ending still composition (16:9 frame, 1920x1080; Painter2D; 8 shape groups; PROVISIONAL)

Palette: `#0B0A10` night stone, `#2A2630` shadow stone, `#4B4452` stone highlight, `#C9A24A` show gold (marquee), `#F4D9A8` dawn light, `#8A2B3A` curtain red.
| # | Group | Layout (x%, y% of frame; w x h) |
|---|---|---|
| 1 | Back wall | Rect 0,0 100x100 `#2A2630`; vertical gradient to `#0B0A10` at top 0-30% |
| 2 | Stone courses | 5 thin horizontal rects (`#4B4452`, 0.15 opacity) at y 10, 28, 46, 64, 82, full width, 0.6% tall; staggered short vertical joints optional |
| 3 | Curtains | Two polygons: left 0,0 -> 18,0 -> 12,100 -> 0,100; mirror on right; `#8A2B3A` at 0.55 opacity, darker at the edges |
| 4 | Marquee | Rect 30,6 40x7 `#0B0A10`; border 0.5% `#C9A24A` at 0.35 opacity (dimmed); 9 small circles along it at 0.25 opacity, one at 0.7 (flicker) |
| 5 | Luxury box | Rect 38,16 24x7 `#0B0A10`; 3 faceless head-and-shoulder silhouettes as small arcs + rects, `#2A2630`; lit slit `#F4D9A8` 0.2 opacity across the window |
| 6 | Exit door | Arch: rect 43,34 14x56 plus half-ellipse top, filled with radial/linear gradient `#F4D9A8` centre -> `#C9A24A` edge; behind it a soft wide trapezoid beam 40,90 -> 60,90 -> 85,100 -> 15,100 at 0.35 opacity |
| 7 | Floor | Polygon 0,90 -> 100,90 -> 100,100 -> 0,100 `#0B0A10`; light spill ellipse under the door `#F4D9A8` 0.3 |
| 8 | Contestant | Silhouette `#0B0A10` at 48,70 (about 3% wide, 17% tall): circle head, rounded body rect, two leg rects, one rect for the carried ledger. Tiny against the door |
Cold variant for HOST cards 4-6: group 6 opacity 0.6, group 5 slit opacity 0.5 (the box colder); no other change. No animation required.

---------------------------------------------------------------------
## 10. Procedural audio brief (about 30 s, mono or stereo, loop not required; PROVISIONAL)

| Time | Layer | Detail |
|---|---|---|
| 0-12 s | Drone | Sine 55 Hz plus 82.4 Hz (low, tense fifth), detuned +/-1.5 Hz beating; slow tremolo 0.25 Hz; amplitude 0.0 -> 0.35 over 3 s |
| 4-12 s | Cold tone | Triangle 233 Hz (B-flat), 0.08 amplitude, slow vibrato 4 Hz, 5 cents |
| 12-16 s | Door | Filtered noise swell (lowpass 400 -> 3000 Hz), 0 -> 0.18 amplitude, then fade over 2 s; drone drops to 0.2 |
| 14-30 s | Resolve | Warm open chord: C3 130.8, G3 196.0, E4 329.6, C5 523.3 (sine plus a quiet 2nd harmonic), attacks staggered 0.6 s, each 3 s attack, shared release 6 s; chord amplitude 0.3 peak |
| 24-30 s | Fade | Master envelope 1.0 -> 0.0 linear; drone fully gone by 20 s |
Cues: each card advance may tick (sine 880 Hz, 40 ms, 0.1 amplitude); card 2 applause is not synthesized (omit). Audio-only cues have the on-screen text equivalent. Master volume obeys existing volume/mute settings.

---------------------------------------------------------------------
## 11. Playtest profile label (Title, `title-playtest`)

Button `PLAYTEST PROFILE (TESTING ONLY)` (18 bold, 2 px frame, below `title-quit`; last in focus order).
Note under it (18, always visible when the button is focused): `Testing convenience: debt $0 and Final Gauntlet unlocked. Uses a separate save. Your real progress is not changed.`
While the playtest profile is active: persistent tag `[TEST PROFILE] not your real save` (18 bold, 2 px frame) on Title, Shop and Result, next to `save-banner`. Cannot set FinaleWon on the real profile.

---------------------------------------------------------------------
## 12. Input hint strings (18; glyph text is placeholder until device-glyph switching)

| Context | Keyboard / mouse | Gamepad |
|---|---|---|
| Menu select | `[Arrows] Move  [Enter] Select` | `[D-pad] Move  [A] Select` |
| Finale offer | `[Arrows] Choose  [Enter] Confirm` | `[D-pad] Choose  [A] Confirm` |
| Ending card / completion | `[Enter / Space / Click] Continue` | `[A] Continue` |
| Ending skip (after first view) | `[Esc] Skip` | `[B] Skip` |
| Credits | `[Enter] Continue` | `[A] Continue` |
Combined fallback when the device is unknown: `[Enter / A] Continue`, `[Esc / B] Skip`. Hints disappear during the hold guard (`Continue (wait)` as G3).

---------------------------------------------------------------------
## 13. Accessibility additions

| ID | Rule |
|---|---|
| G4-A1 | Every state has text and a frame cue; ending contrast: card text `#F4D9A8` on a `#0B0A10` 0.85 box, at least 7:1. |
| G4-A2 | No flashing: the marquee flicker is at most one slow dip (>= 1 s). Reduced-motion mode: no flicker. |
| G4-A3 | Sizes at 1080p: body >= 18, card text 26, banners >= 40. |
| G4-A4 | Dangerous choice (ENTER NOW) is never the default focus; B / Escape never commits it. |

## 14. Open questions for the HCD
1. Tone: is the Host line "I wish I could say it was a pleasure" (cold, restrained) the right mask slip?
2. Should the Host appear with a named mask change on cards 4-6, or text only (assumed text only)?
3. Failed-finale result: add Health Heal pre-finale intermission (GDD default) or entry at current Health with no Heal (assumed, per G4 scope)?
4. Credits: add a "Thank you" line and auto-advance (assumed) or manual only?
