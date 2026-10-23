# Death Debt - G1 Greybox UX Spec

Author: Creative / UX Lead. Audience: Engineering Lead (UI Toolkit integrator), Human Creative Director (HCD).
Basis: GDD Rev 2 sections 3.2.2, 4.2, 4.2.1, 4.3.1, 5.2, 5.4, 5.5, 9.1-9.4; G1_Contracts sections 1, 2, 5; current `ExperimentHud.uxml/.uss`, `CombatHudView.cs`.
Labels: **TEMP** = proposal, configurable, not HCD-approved. **PLACEHOLDER - NOT APPROVED** = Host copy. Greybox only: no final art, fonts, palette or audio is locked here.
Reference canvas 1920x1080 (Panel Settings: Scale With Screen Size, 1920x1080, match 0.5). All px are at that canvas.

---------------------------------------------------------------------
## 1. Greybox Health HUD (implemented in G1)

### 1.1 What changes in the existing HUD
| Existing | G1 action |
|---|---|
| `hearts-row`, `hearts-count` ("3/3"), `shield-row` (in `health-panel`) | Remove from UXML (retired M1 model, GDD 4.3.1). Keep `health-panel` as the container. |
| `hit-edge` (26 px border, opacity 0 -> tint) | Keep; retune only (1.6). |
| `threat-layer`, `.threat-arrow` | Keep unchanged (warnings, not damage). Damage direction uses a separate layer. |
| `upgrade-row` | Keep under `health-panel` (will hold run-card chips). |
| `defeat-overlay` `final-hit` label | Reuse for the death cause line (1.7). |

### 1.2 Placement and element tree
Top-left, `top-left` stays at left 28 / top 24. `health-panel` becomes a column, width **400 px**. A sibling `money-panel` (cash at risk, debt; GDD 9.1) goes directly below with margin-top 8: slot reserved only, not built in G1.

```
health-panel                       (column, 400 w)
  hp-row                           (row, align center, height 32)
    hp-value   Label  "HP 75 / 100"        (24 px bold)
    hp-state   Label  "" / "[!] CRITICAL"   (18 px bold, margin-left 12)
    hp-invuln  Label  "" / "INVULN"         (16 px bold, margin-left 8)
  hp-bar                           (400 x 16, border 2 px)
    hp-bar-chip    (loss chip, behind fill)
    hp-bar-fill    (width % = current/max)
    hp-bar-notch   (2 px wide, 24 px tall, at the critical threshold %)
  guard-row                        (row, margin-top 8, height 24; hidden when max charges = 0)
    guard-label Label "GUARD"      (16 px)
    guard-chip x N                 (22 x 22, margin-right 6; created in code, N = max charges)
  hp-float-layer                   (absolute, left 0, top 0, 400 x 60, picking ignore; floating "-N")
hit-dir-layer                      (sibling of threat-layer; absolute full screen, picking ignore)
```
Text is exactly `HP {current} / {max}` (integers, always shown). QA matches on `hp-value.text`.

### 1.3 USS classes (add to `ExperimentHud.uss`; greybox neutrals only)
| Class | Rules |
|---|---|
| `.health-panel` | `flex-direction: column; width: 400px;` (replaces row layout) |
| `.hp-row` | `flex-direction: row; align-items: center; height: 32px;` |
| `.hp-value` | `font-size: 24px; -unity-font-style: bold; color: rgb(235,235,235);` |
| `.hp-state`, `.hp-invuln` | `font-size: 18px / 16px; bold; display: none;` |
| `.hp-bar` | `width: 400px; height: 16px; background-color: rgba(20,20,24,0.85); border-width: 2px; border-color: rgb(200,200,205); margin-top: 4px;` |
| `.hp-bar-fill` | `position: absolute; left: 0; top: 0; bottom: 0; background-color: rgb(225,225,230);` |
| `.hp-bar-chip` | same geometry; `background-color: rgb(205,80,80);` (redundant to the width change, which carries the meaning) |
| `.hp-bar-notch` | `position: absolute; top: -4px; bottom: -4px; width: 2px; background-color: rgb(235,235,235);` `left` = threshold % |
| `.hp-bar--critical` | `height: 22px; border-width: 4px;` |
| `.hp-state--critical` | `display: flex;` |
| `.hp-bar--invuln` | 4 px white border + one fade, see 1.5 |
| `.hp-invuln--on` | `display: flex;` |
| `.guard-chip` | `width: 22px; height: 22px; border-width: 2px; border-color: rgb(200,200,205); border-radius: 3px;` |
| `.guard-chip--full` / `--empty` | filled `rgb(225,225,230)` / transparent (hollow square) |
| `.hp-float` | `position: absolute; font-size: 22px; bold; -unity-text-outline-width: 1px; -unity-text-outline-color: rgb(0,0,0);` plus `.hp-float--heal` (prefix "+") |
| `.hit-dir` | `position: absolute; width: 72px; height: 72px; opacity: 0;` chevron texture (distinct from `.threat-arrow`) |

### 1.4 Low-Health critical state (readable without colour)
Threshold **TEMP**: critical when `current <= 25% of MaxHealth` (ceil to int; max 100 -> HP <= 25). Exit hysteresis **TEMP**: leave critical only when `current > 30%`. Config fields `CriticalEnterPct = 0.25`, `CriticalExitPct = 0.30`, both `// TEMP (not HCD-approved)`.

| Channel | Normal | Critical |
|---|---|---|
| Text | `HP 75 / 100` | `HP 20 / 100` plus `[!] CRITICAL` (ASCII, no font-coverage risk) |
| Shape | bar 16 px tall, 2 px border | bar 22 px tall, 4 px border (visibly heavier outline) |
| Marker | notch at the threshold, always visible | same; fill is left of the notch |
| Motion | none | none required. Optional alpha ease on the tag only, at most 1 Hz, off under reduced effects |
Colour may tint the fill redder only as a redundant extra. The state must pass a greyscale test.

### 1.5 Invulnerability indication (window length = the contract value, base 0.5 s)
- On an accepted hit: add `.hp-bar--invuln` and `.hp-invuln--on` ("INVULN"). Remove when the player's real remaining i-frame time ends (driven by the Health model, so card extensions work; not a UI timer).
- `.hp-bar--invuln`: 4 px border, white, then ONE monotonic ease-out of border-color back to normal over the window. No blink, no repeat: no strobing.
- Reduced effects ON: no transition; static 4 px white border and `INVULN` tag for exactly the window.
- The `INVULN` text makes the state readable without seeing the animation.
- World-space player blink is not specified here; if added later: <= 3 Hz and respects reduced effects.

### 1.6 Damage feedback per hit (restrained; no camera shake, roll or FOV kick)
N = damage actually applied. All values TEMP.
| Cue | Element | Spec |
|---|---|---|
| Edge tint | `hit-edge` | Keep 26 px border. Peak opacity `0.2 + 0.15 * clamp(N / (0.25 * Max), 0, 1)` (0.2-0.35), fade-out 0.4 s ease-out, no ramp-up. Existing `hit-feedback-toggle` disables it. |
| Directional indicator | `.hit-dir` in `hit-dir-layer` | Pool of 2. Placed on an ellipse at 40% of the half-screen extents, rotated to the source bearing relative to camera yaw. 72 x 72 px. Opacity 0.9 -> 0 over 0.6 s. No source (penalty damage): none. Chevron shape differs from `.threat-arrow` (warning). |
| Floating number | `.hp-float` in `hp-float-layer` | Text `-N` (ASCII hyphen if the font lacks U+2212). Spawns at the right end of `hp-bar`, rises 24 px over 0.9 s, fades over the last 0.4 s. Pool of 4; stacked hits offset down 26 px. Reduced effects: no rise, static 1.0 s. |
| Bar chip loss | `hp-bar-chip` | Fill drops instantly; chip holds the old width 0.35 s, then shrinks to the fill over 0.25 s. Reduced effects: no chip, instant. |
| Guard absorbs hit | `guard-chip`, `hp-float` | Chip flips `--full` -> `--empty` instantly; float text `BLOCKED`; no edge tint. Whether Guard starts i-frames is an Engineering/Systems answer (P11); UI shows `INVULN` only if the Health model reports it. |
| Heal (G2) | same elements | `+N` float (`.hp-float--heal`), no tint, no chip; fill grows over 0.3 s. |
Hit sound is audio's job. The "restrained camera or vignette response" of GDD 4.3.1 is satisfied by the vignette (edge tint) only; camera motion stays off, consistent with the existing pause note.

### 1.7 Death cause line (reuse `defeat-overlay`)
| Element | Text (TEMP copy) |
|---|---|
| `final-hit` (existing; raise 16 -> 20 px) | `CAUSE: {HazardName} - {N} damage`, e.g. `CAUSE: Crossbow Trap - 25 damage` |
| Same, penalty death | `CAUSE: Objective failed - {MinigameName} penalty - {N} damage` |
| New `cash-forfeit` Label (20 px) | `Cash forfeited: ${X}    Debt payments kept: ${Y}` (GDD 9.2) |
| Confirm | `retry-button` ignores confirm for 0.8 s (TEMP) and shows `(wait)` until then (section 4). |

### 1.8 Integration notes (about 1 hour)
1. Edit UXML and USS per 1.2-1.3. 2. In `CombatHudView`: query the new names; subscribe to damaged (amount, source bearing), healed, invulnerability changed; set `hp-bar-fill.style.width = Length.Percent(cur * 100f / max)`. 3. Critical and invuln states via `EnableInClassList` only. 4. Float and chip animation via `schedule.Execute` or USS transitions, skipped when `ReducedEffects`. 5. The UI never mutates Health; it reads the Core health model. 6. All TEMP values live in one `HudTuning` object.

---------------------------------------------------------------------
## 2. Objective-progress UI (G2 integration)

### 2.1 Panel (top-centre; replaces `wave-panel` contents)
`objective-panel`: absolute, top 20, centred, min-width 520, max 760, padding 10 x 20, 2 px border. Height budget <= 120 px so it clears the minimap (top-right) and the 400 px health panel at 16:9.
- `obj-title` Label (18 px caps): `GAME 3 - COLLECTION`
- `obj-timer` Label (28 px) `0:23.4`, same row, right. At <= 10 s (TEMP) it gains an `!` prefix; never colour only.
- `obj-text` Label (22 px bold): one-line instruction
- `obj-body`: type-specific

| Type | `obj-text` (TEMP) | `obj-body` | Resolves |
|---|---|---|---|
| Survival | `SURVIVE` | Timer plus a thin 8 px `obj-bar` (elapsed/limit) | Timer 0: success. No failure banner (death uses 1.7). |
| Collection | `COLLECT ALL` | `obj-count` `ITEMS 3 / 7` (28 px) plus 8 px segmented strip, one segment per item | N reached: success. Timer 0: failed. |
| Area Control | `HOLD THE ZONE` | `obj-bar` (360 x 14) labelled `ZONE 4.2 / 8.0 s`; `obj-zone-state` (20 px bold) `[+] IN ZONE` or `[ ] OUTSIDE` | Meter full: success. Timer 0: failed. Cumulative meter default (TEMP; continuous is an HCD decision and would add a `RESET` text). |
| Combination | `COMPLETE ALL` | `obj-children`: a row per child (20 px): `[ ] Collect 3 / 7`, `[OK] Hold zone`, `[X] ...`. Sequential later rows: `LOCKED` prefix, 60% opacity | All `[OK]`: success. Any `[X]`: failed at once. |
Row marks are text/glyph plus the word status, never colour only. Use U+2713/U+2717 only if the font has them; the bracket text is the default.

### 2.2 Resolve banners
`resolve-banner`: absolute, top 22%, horizontally centred, 720 x 120, hidden by default, `picking-mode: Ignore` so it never eats confirm input. Fires once per `OnObjectiveResolved`.
| State | Text (TEMP) | Non-colour cue | Duration |
|---|---|---|---|
| Success | `[OK] OBJECTIVE COMPLETE   +${payout}` | double-line border | 2.0 s |
| Failure | `[X] OBJECTIVE FAILED   -$500` or `-10 HP` | single heavy 6 px border with notched corners (distinct outline from success) | 2.5 s |
Fade in 0.2 s, out 0.3 s; reduced effects: show/hide only. The penalty line says cash or Health. Zero-cash substitution reads `NO CASH - -{N} HP` (G1_Contracts section 2). No extra gameplay pause is invented: the banner sits in the Resolve state.

### 2.3 World-space marker readability
| Marker | Requirement (TEMP) | Non-colour cue |
|---|---|---|
| Collection item | Visible from 25 m; 0.4 m beacon column plus diamond billboard; at least 48 px on screen at 10 m; 0.2 s shrink on pickup | Diamond silhouette (hazards are angular spikes/arrows, never diamonds); distance text `12 m` within 20 m; off-screen edge arrow with diamond tip, distinct from `.threat-arrow` |
| Area-control zone | Ground ring 0.3 m thick plus 2 m tall fence posts every 90 degrees | Inside: solid ring and `IN ZONE`. Outside: dashed ring and `OUTSIDE`. Pattern, not hue, signals state. |
| Both | Never inside hazard colliders or the safety radius (authoring rule, GDD 5.2). Drawn behind hazard telegraphs so telegraphs win. | Same silhouettes on the tactical map (diamond item, ring zone) |
Reduced effects: no marker pulse; static beacons.

---------------------------------------------------------------------
## 3. Temporary intermission UI (G2)

Mechanically safe: no timers, no damage; world frozen; Gameplay action map off, UI map on. `intermission-overlay`: full screen, background rgba(10,10,12,0.75), content width 1400 px centred.

### 3.1 Step A - Receipt (always first)
`receipt-panel` (22 px labels, values right-aligned, totals 26 px):
| Row | Format |
|---|---|
| Payout | `Payout  +$1,000` (or failed-objective wording per the payout rule) |
| Automatic deduction (already committed) | `Debt payment (automatic)  -$50  [PAID]` |
| Penalty (only after failure) | `Penalty taken  -$500` or `-10 HP` |
| Carried cash | `Carried cash  $950  AT RISK` |
| Debt | `Debt  $999,950` |
| Health | `HP 75 / 100` (same format as HUD) |
| Effective Luck | `Luck  +0` |
One control: `receipt-continue` "Continue", focused. Choice controls are `display: none` until Continue is accepted, so a buffered confirm cannot reach them.

### 3.2 Step B - the single primary choice
`choice-panel` keeps a one-line mini-receipt (cash, debt, HP) and three mutually exclusive columns:
| Column | Elements | Notes |
|---|---|---|
| BUY | `offer-card-1`, `offer-card-2` (reuse `.card`, 300 x 190): name, effect, price, stack count | Keys 1 / 2 select. Too expensive: text `CAN'T AFFORD` and disabled. |
| REPAY | `repay-stepper`: `[-] $100 [+]`, `repay-max`, `repay-confirm`; live `Luck gain: +{x} this run` | Step $50 per press (TEMP), no hold-repeat; range 1..min(cash, debt) (HCD default). Hidden when debt = $0. |
| SAVE | `save-button` "SAVE - keep ${cash}" | Counts as the choice. |
Separate region `heal-panel` with its own heading: `heal-button` `HEAL +{N} HP   ${price}`. Price fixed for the run; once per intermission (HCD default). After use: `HEALED`; also `FULL HP` / `CAN'T AFFORD` text states. Heal does not consume the primary choice and can come before or after it.
`continue-button` "Next minigame" stays disabled until the primary choice is committed (SAVE included).

### 3.3 Commit-once feedback
1. On confirm, in the same frame: `SetEnabled(false)` on every choice/purchase control, add `.is-committed`, ignore further confirms for that transaction id (UI passes a unique id).
2. `commit-line` near the control: `COMMITTED: Bought "{card}" -$250` / `REPAID $300 - debt now $X` / `SAVED $950`. Show `...` only if the service takes more than one frame.
3. Receipt mini-line updates; changed numbers get a `->` prefix for 0.4 s (not colour only). Reduced effects: no fade.
4. `Rejected` / `Duplicate` result: `NOT COMPLETED: {reason}`; re-enable only when nothing was committed.
5. Unchosen columns show `LOCKED` and are skipped by focus. Focus moves to `heal-button` if still usable, else `continue-button`.

### 3.4 Delays and held-confirm hygiene
| Rule | Value |
|---|---|
| Minimum receipt display before Continue accepts confirm | 0.8 s TEMP (GDD proposal 0.6-1.2 s) |
| Minimum after the choice screen opens before any confirm | 0.4 s TEMP; focus moves still allowed |
| Confirm already held at screen open | Ignored until released and pressed again (press edge, not held state) |
| Action-map switch | Clear buffered jump, confirm, retry, interact; drain queued callbacks the same frame |
| Waiting visual | `(wait)` suffix on the focused button until input is accepted |

---------------------------------------------------------------------
## 4. Accessibility and gamepad focus requirements (testable)

### 4.1 Focus order (top-to-bottom, left-to-right; no wrap, edges stop)
| Screen | Initial focus | Order |
|---|---|---|
| Combat HUD | none (non-interactive) | - |
| Pause | `resume-button` | sliders (fov, sensitivity, map scale, map opacity) -> toggles (invert, smoothing, hit tint, arrows, `reduced-effects-toggle`) -> `preset-button` -> `resume-button` -> `restart-button` |
| Intermission receipt | `receipt-continue` | single control |
| Intermission choice | `offer-card-1` (else REPAY if no card affordable, else SAVE) | `offer-card-1` -> `offer-card-2` -> `repay-stepper` (-, +, MAX, confirm) -> `save-button` -> `heal-button` -> `continue-button`. Left/Right inside the stepper changes the value; Up/Down leaves it. |
| Death | `retry-button` (disabled until min delay) | single control |
| Victory / result | `replay-button` | single control |

### 4.2 Requirements
| ID | Requirement | QA check |
|---|---|---|
| A-01 | Every focusable control shows a focus style: 4 px white outline with a 2 px black gap, plus a leading `>` on text buttons | Gamepad-only walk of every screen; the focused control is identifiable in a greyscale screenshot |
| A-02 | Hover never replaces focus style; mouse hover does not move gamepad focus until the mouse moves | Hover one button while another has focus: both are visible and distinct |
| A-03 | Glyphs switch to the most recently used device within 1 frame; no mixed hints | Press a pad button then a key: `A` becomes `Enter` and back at every hint site |
| A-04 | The first navigation input does not hold-repeat; repeat starts after 0.4 s then every 0.12 s (TEMP) | Hold stick or arrow on screen open: exactly one step in the first 0.35 s |
| A-05 | Buffered jump, confirm and retry are cleared at every action-map change | Hold South/A across minigame end, receipt, choice, death: no screen auto-confirms |
| A-06 | A South/A held before a screen opened never confirms it | Hold A from the previous screen: nothing until release and re-press |
| A-07 | Receipt, results and death reject confirm for the minimum delay (0.8 s TEMP) | Mash confirm at open: no action before 0.8 s |
| A-08 | Every purchase/choice button is disabled in the frame its transaction commits; two confirms in one frame give one transaction | Automated double-submit test; ledger shows one entry |
| A-09 | Minimum text at 1080p: HUD value 24 px, objective text 22 px, labels 18 px, body 16 px, nothing under 14 px (debug `qa-status` excluded) | Scan USS/UXML for `font-size` below 14 |
| A-10 | Text contrast >= 4.5:1 (>= 3:1 for 24 px+ bold text and for bar/outline shapes) on the lightest and darkest arena backdrops; HUD panels use a >= 0.75-alpha dark backing | Contrast checker on screenshots over two backdrops |
| A-11 | No state is encoded by colour alone: critical, invulnerable, objective rows, zone state, affordability each have a text or shape cue | Greyscale / colour-blind filter: every state is still distinguishable |
| A-12 | `reduced-effects-toggle` (saved, applies immediately) removes all HUD opacity/position animation (float rise, chip lag, border fade, banner fades, marker pulse), keeps static indicators, caps `hit-edge` peak at 0.2, removes any blink; never changes gameplay values | Toggle on: nothing animates after a hit; every number and state text still appears |
| A-13 | No UI element flashes more than 3 times per second; no luminance step repeats within one second | Frame-capture a rapid hit sequence |
| A-14 | Host lines and gameplay-relevant audio have captions (`caption-line`, bottom centre, 56 px above bottom, 22 px) | Mute audio: each Host line still appears as text |
| A-15 | The full essential journey is completable gamepad-only and keyboard/mouse-only | Two playthroughs, one device each |
| A-16 | Escape / B goes back one level; no transaction is ever bound to Back | Press B on every screen |

---------------------------------------------------------------------
## 5. Host placeholder lines

All lines: **PLACEHOLDER - NOT APPROVED** (GDD 3.2.2: no line is approved). Voice: public-face charm and theatrical warmth, a thread of menace in the politeness, no gore. The Host never claims to hurt the player directly. Shown as captions (A-14). Which face (Happy/Sad mask) delivers each is an HCD choice.

| Moment | Lines |
|---|---|
| Intro: Survival | 1. "Welcome back, friend! Tonight's lesson is simple: stay on your feet until the clock runs out." 2. "No cleverness required, darling. Just don't be where the trap lands." 3. "The audience adores a survivor. Do be adorable." |
| Intro: Collection | 1. "Little treasures are scattered about the floor, and every one is yours if you're quick." 2. "Gather them all before time runs dry. I'll be watching, with a wide smile." 3. "Collect, dear contestant! The house loves a tidy pile." |
| Intro: Area Control | 1. "See that glowing ring? Make it your home for a while." 2. "Stand where you're told, for as long as you're told. Charming, isn't it?" 3. "Pick your spot, stay put, and the lights will treat you kindly." |
| Intro: Combination | 1. "Tonight, a double bill! Do two things at once, and do them beautifully." 2. "One task is a warm-up. Several is the show." 3. "Everything on the list, friend. Every single item." |
| Objective success | 1. "Marvellous! The crowd is on its feet. Your payout is on its way." 2. "Look at you, a natural! Your winnings will be waiting at the next stop." 3. "Bravo, bravo! The ledger and I are very pleased." |
| Objective failure | 1. "Oh, so close! Never mind, the house will settle the difference." 2. "A shame, truly. The books must balance, you understand." 3. "Chin up, contestant. Failure is simply a very expensive rehearsal." |
| Zero-cash Health penalty | 1. "No cash on hand? Then the house will take its due another way." 2. "Pockets empty, so we'll collect from you instead. Do keep smiling." 3. "A debt is a debt, dear. You pay in whatever you carry." |
| Low Health (once per minigame, rate-limited) | 1. "Careful now! You're looking rather fragile, friend." 2. "The audience leans in when contestants look like that." 3. "Do mind yourself. A broken toy is no fun for anyone." |
| Run death | 1. "And that's the end of tonight's act. The house thanks you for your contribution." 2. "Curtain, contestant. Don't worry, there's always another show." 3. "What a performance! Your carried winnings, I'm afraid, stay with the house." |

---------------------------------------------------------------------
## 6. Open presentation choices for the HCD (nothing locked)

| # | Decision | Options | Recommendation |
|---|---|---|---|
| P1 | Health bar form | (a) bar plus number, (b) segmented bar, (c) heart/organ iconography | (a) for G1; stylise at the art pass |
| P2 | Critical intensity | (a) text + heavy outline, (b) add slow pulse, (c) add vignette | (a)+(b); pulse off under reduced effects. Threshold 25% / exit 30% TEMP |
| P3 | Damage direction | (a) edge chevron, (b) vignette wedge, (c) tint only | (a) |
| P4 | Floating number vs bar chip | (a) both, (b) chip only, (c) number only | (a) in G1; drop the number if the HUD feels busy |
| P5 | Where Host lines appear | (a) subtitle, (b) speech card by the stage, (c) both | (a) minimum; add (b) when the stage is in view |
| P6 | Intermission look | (a) flat overlay, (b) in-world kiosk, (c) Host-presented table | (a) now; (b) as the thematic target later |
| P7 | Objective panel lifetime | (a) always visible, (b) collapse to timer after 5 s, (c) toggle | (a) |
| P8 | Receipt style | (a) plain list, (b) paper-ledger look, (c) Host reads it aloud | (a) now; (b)+(c) as polish |
| P9 | Minimum result delay | 0.6 / 0.8 / 1.2 s | 0.8 s TEMP, confirm after a reading-speed playtest |
| P10 | REPAY step | $50 fixed / 10% of cash | $50 TEMP; needs Economy input |
| P11 | Guard and i-frames | Guard hit starts i-frames or not | Engineering/Systems answer; UI shows what the model reports |
| P12 | Area Control | continuous / cumulative | Cumulative with meter (GDD default; matches 2.1) |

---------------------------------------------------------------------
## Appendix - UI Toolkit names (Engineering checklist)
New in G1: `hp-row`, `hp-value`, `hp-state`, `hp-invuln`, `hp-bar`, `hp-bar-fill`, `hp-bar-chip`, `hp-bar-notch`, `guard-row`, `guard-label`, `guard-chip`, `hp-float-layer`, `hit-dir-layer`, `cash-forfeit`, `reduced-effects-toggle`, `caption-line`.
G2: `objective-panel`, `obj-title`, `obj-timer`, `obj-text`, `obj-body`, `resolve-banner`, `intermission-overlay`, `receipt-panel`, `receipt-continue`, `choice-panel`, `offer-card-1/2`, `repay-stepper`, `save-button`, `heal-panel`, `heal-button`, `commit-line`, `continue-button`.
Removed: `hearts-row`, `hearts-count`, `shield-row`.
Every TEMP threshold, duration and size lives in one `HudTuning` config marked `// TEMP (not HCD-approved)`.
