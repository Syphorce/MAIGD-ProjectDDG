# Death Debt - G2 Greybox UX Spec (First Integrated Loop)

Author: Creative / UX. Audience: Engineering Lead (UI Toolkit integrator), HCD, Independent QA.
Basis: G2 HCD authorization (2026-10-22) §§4, 6, 8; GDD Rev 2 §§5.1-5.6, 8.1-8.4, 9.1-9.4; `G1_UX_Spec.md` (sections 2-4 and A-01..A-16 still apply unless overridden here).
Labels: **TEMP** = proposal, not HCD-approved. Greybox only: neutral greys, no new art style, no animation beyond show/hide, no juice, no Host presentation. Canvas 1920x1080, Scale With Screen Size.
Files: `Assets/DeathDebt/UI/ExperimentHud.uxml` / `.uss` (G2 block at the end of the USS). All new panels are `display: none` in USS; code shows them with `style.display = Flex`.

---------------------------------------------------------------------
## 1. Screen flow

```
Run Start prompt (ready-prompt) --confirm--> [per minigame n of N]
  Intro (intro-panel, 3 s prewarn, player can move, world live but objective timer not yet running)
  -> Live (objective-panel; money-panel + health always visible)
  -> Resolve (resolve-panel, ~1.5 s, time frozen, not modal)
  -> Payout/Penalty commit (no UI of its own; result shows in Resolve detail and the receipt)
  -> HP > 0 and n < N: Intermission (intermission-overlay, modal, world frozen) --[Enter] CONTINUE--> Intro n+1
  -> HP > 0 and n = N: Path complete -> victory commit -> Run Result (result-overlay)
Any HP = 0 (hazard or fatal penalty) -> death commit -> Run Result (result-overlay) --[R]--> Run Start prompt
```
No intermission after the last minigame (GDD §5.4 default). During G2 the legacy `wave-panel` / `card-overlay` / `defeat-overlay` / `victory-overlay` should stay hidden; `ready-prompt` is reused for the Run Start prompt.

---------------------------------------------------------------------
## 2. Layout per screen

| # | Screen / element | Position and size (px at 1080p) | Notes |
|---|---|---|---|
| 2.1 | `objective-panel` | Top-centre, top 16, width 720, 2 px frame, dark 0.8 backing | Row 1: `objective-title` (18 caps) - `objective-low-time` tag - `objective-time` (30 bold, right). Row 2: `objective-text` (22 bold). Row 3: `objective-progress-bar` (flex, 14 tall) + `objective-progress-text` (24 bold). Row 4: `objective-sub` (Combination lines, 18). Height about 130 (+24 per sub-line). Clears the 400 px health column and the minimap. |
| 2.2 | `money-panel` | Top-left column, under `health-panel`, 12 gap, width 400, 3 px left rule | `cash-value` (24 bold) on line 1; `debt-value` (24) left and `luck-value` (18) right on line 2. About 72 tall; the left rule and gap keep it visually apart from the Health bar. |
| 2.3 | `intro-panel` | Centre-upper, top 20%, width 760; non-modal, picking ignored | `intro-title` (28 bold) with boxed `intro-countdown` (48, 72x72) at right; `intro-text` (22); `intro-terms` (20). Sits above the crosshair, so the player can see and move. |
| 2.4 | `resolve-panel` | Centre, top 32%, width 820 | `resolve-title` (36 bold caps), `resolve-detail` (22, multi-line, centred). Success: 2 px frame + underlined title. Fail: 8 px heavy frame, no underline. |
| 2.5 | `intermission-overlay` | Full-screen modal (pause-overlay look, 0.82 backdrop), panel 1500 wide | Top to bottom: `intermission-title` -> `receipt-panel` (2 columns, cash and debt 26 bold) -> body row: `choice-group` frame (heading, `choice-hint`, `offer-row` with 2 cards 440 wide, then `repay-half`, `repay-all`, `save-button`) and, 28 px apart, `heal-section` (360 wide, darker fill, 6 px left rule, own heading "SEPARATE - HEAL", "Does not use your choice.") -> `intermission-feedback` -> `continue-button` bottom-right. |
| 2.6 | `result-overlay` | Full-screen modal, panel 780 wide | `result-title` (40 bold), `result-subtitle` (22), `result-stats` two-column table (key 20 left, value 22 bold right, 1 px row rules), footer: `result-hint` left, `result-new-run` right. |

Focus order (intermission): `offer-1` -> `offer-2` -> `repay-half` -> `repay-all` -> `save-button` -> `heal-button` -> `continue-button`. Initial focus: first enabled offer, else `save-button`. After the primary choice: `heal-button` if usable, else `continue-button`. Result: `result-new-run`.
Buttons (`.dd-button`, `.offer-card`): hover = lighter fill + lighter border; focus = 4 px white border (greyscale-visible, distinct from hover); `:disabled` = 0.4 opacity + dark fill. Child Labels inside offer cards should be created with `pickingMode = Ignore` so the Button keeps hover and click.

---------------------------------------------------------------------
## 3. Copy deck (TEMP; exact strings)

Formats: money `$12,500` (whole dollars, thousands separators, ASCII hyphen for minus: `-$10,000`; U+2212 has a font-coverage risk). Health `HP 75 / 100`. Time `38.2` (one decimal). `{TYPE}` is one of `SURVIVAL`, `COLLECTION`, `AREA CONTROL`, `COMBINATION`.

### 3.1 Run start, intro, live

| Element | String |
|---|---|
| `ready-prompt` (run start) | `CLICK OR PRESS SPACE TO START THE RUN` |
| `intro-title`, `objective-title` | `MINIGAME {n} / {N} · {TYPE}` |
| `intro-countdown` | `3` / `2` / `1` |
| `intro-terms` | Cash penalty: `Pays ${payout} · Failure: -${penalty}` / Health penalty: `Pays ${payout} · Failure: -{hp} HP` / Survival: `Pays ${payout} · Stay alive to collect` |
| `objective-time` | `{secondsLeft:0.0}` |
| `objective-low-time` (static, shown at <= 10 s TEMP) | `[!] LOW TIME` |

| Type | `intro-text` | `objective-text` (Live) | `objective-progress-text` |
|---|---|---|---|
| Survival | `Stay alive until the timer runs out.` | `SURVIVE until the timer ends` | `{elapsed:0.0} / {limit:0.0} s survived` |
| Collection | `Collect all {N} items before time runs out.` | `COLLECT all {N} items` | `{c} / {N} collected` |
| Area Control | `Stand in the marked zone for {req:0.0} s in total. Progress is kept when you step out.` | Inside: `HOLD THE ZONE · [IN] counting` / outside: `HOLD THE ZONE · [OUT] progress kept` | `{t:0.0} / {req:0.0} s in zone` |
| Combination | `Complete every task before time runs out. If one fails, the game fails.` | `COMPLETE EVERY TASK` | `{done} / {total} tasks done` |

`objective-sub-line` (Combination, one per component): `[OK] Collect {c} / {N}` · `[  ] Collect {c} / {N}` · `[  ] Hold zone {t:0.0} / {req:0.0} s` · `[X] {component} failed` · sequential not yet active: `[--] LOCKED · {component}`. Brackets carry state; never colour only.

### 3.2 Resolve

| Case | `resolve-title` | `resolve-detail` (lines joined with `\n`) |
|---|---|---|
| Success | `OBJECTIVE COMPLETE` | `Payout ${P}` / `The House took ${A} toward your debt` / `+${P-A} to your cash` (debt $0: second line `Debt is cleared - all of it is yours`) |
| Fail, cash covers penalty | `OBJECTIVE FAILED` | `Penalty: -${X} cash` / `Cash now ${C}` |
| Fail, partial cash | `OBJECTIVE FAILED` | `Couldn't cover ${X} - paid ${Y}, lost {Z} HP` |
| Fail, zero cash | `OBJECTIVE FAILED` | `No cash to cover ${X} - lost {Z} HP` |
| Fail, Health penalty | `OBJECTIVE FAILED` | `Penalty: -{Z} HP` |
| Any fatal penalty | `OBJECTIVE FAILED` | the line above + `That penalty was fatal.` (then Run Result) |
Survival has no failure banner: dying is run death.

### 3.3 Intermission

| Element | String |
|---|---|
| `intermission-title` | `INTERMISSION {n} / {N-1} · THE SHOW IS PAUSED` |
| `receipt-result` | `MINIGAME {n} · {TYPE} · COMPLETE` / `MINIGAME {n} · {TYPE} · FAILED` |
| `receipt-payout` | `Payout +${P}` / failed: `Payout $0 (objective failed)` |
| `receipt-deduction` | Success: `Debt payment (automatic) -${A} [PAID]` (debt $0: `Debt payment (automatic) $0 · debt cleared`). Failed: `Penalty -${X} cash` / `Penalty -${Y} cash, -{Z} HP` / `Penalty -{Z} HP` |
| `receipt-cash` | `Cash ${C} · AT RISK` |
| `receipt-debt` | `Debt ${D}` |
| `receipt-health` | `HP {cur} / {max}` |
| `receipt-luck` | `Luck {L}` (effective) |
| `choice-hint` before | `Choose ONE: buy a card [1] [2], repay debt [3] [4], or save [5]. Heal [H] is separate.` (debt $0: `Choose ONE: buy a card [1] [2] or save [5]. Debt is cleared. Heal [H] is separate.`) |
| `choice-hint` after | `Choice made: {Bought {Card} / Repaid ${X} / Saved ${C}}. Heal [H] is still open. [Enter] to continue.` |
| `offer-key` | `[1]` / `[2]` |
| `offer-name` / `offer-effect` | Card name in caps, e.g. `FLEET FEET` / card UI text, e.g. `MOVE +15%` |
| `offer-meta` | `{RARITY} · ${price} · owned {k}/{max}` e.g. `COMMON · $6,000 · owned 1/2`. Unaffordable: append ` · CAN'T AFFORD`. Bought: `BOUGHT · owned {k}/{max}`. Locked: prefix `LOCKED · ` |
| `repay-half` | `[3] REPAY HALF · ${floor(min(C,D)/2)}`; taken: `[3] REPAID ${X}` |
| `repay-all` | `[4] REPAY ALL · ${min(C,D)}`; taken: `[4] REPAID ${X}`. `repay-row` hidden when debt is $0 |
| `save-button` | `[5] SAVE · keep ${C}`; taken: `[5] SAVED ${C}` |
| `heal-button` | `[H] HEAL +{N} HP · ${price}`; after use: `[H] HEALED`; full: `[H] HEAL · HP is full` |
| `heal-note` | `Fixed price this run: ${price} · once per intermission` |
| `continue-button` | `[Enter] CONTINUE` (with `button--disabled-look` until the primary choice) |

`intermission-feedback` (prefix carries the meaning; `feedback--ok` / `feedback--error` adds a frame cue):

| Outcome | String |
|---|---|
| Bought | `OK: Bought {Card} for ${price}. Owned {k}/{max}. Cash ${C}.` |
| Can't afford card | `NO: Can't afford {Card}: costs ${price}, you have ${C}.` |
| Choice already made | `NO: You already chose this intermission ({choice}). Heal is still open.` |
| Repaid | `OK: Repaid ${X}. Debt now ${D}. Luck +{g} this run (Luck {L}).` |
| Nothing to repay | `NO: Nothing to repay: you have no cash.` (debt $0: `NO: Debt is already $0.`) |
| Saved | `OK: Saved. You keep ${C} at risk.` |
| Heal bought | `OK: Healed +{N} HP for ${price}. HP {cur} / {max}.` |
| Heal already bought | `NO: Heal already bought this intermission.` |
| Health full | `NO: HP is full. No charge.` |
| Can't afford heal | `NO: Can't afford Heal: costs ${price}, you have ${C}.` |
| Continue before choosing | `NO: Make one choice first: BUY, REPAY or SAVE.` |

### 3.4 Run result

| Element | Victory | Death |
|---|---|---|
| `result-title` | `PATH COMPLETE` | `YOU DIED` |
| `result-subtitle` | `${B} banked to your wallet.` | `Cause: {HazardName} - {N} damage` / `Cause: Objective failed - {Minigame} penalty - {N} HP` |
| Rows (`result-key` : `result-value`) | `Minigames cleared` `{k} / {N}` · `Objectives failed` `{f}` · `Damage taken` `{d} HP` · `Payouts earned` `${}` · `Automatic debt payments` `${}` · `Voluntary repayments` `${}` · `Cards bought` `{c}` · `Heals bought` `{h}` · `Cash banked` `${B}` · `Wallet` `${W}` · `Debt` `${before} -> ${after}` · `Run time` `{m}:{ss}` | `Reached minigame` `{n} / {N}` · `Objectives failed` · `Damage taken` · `Payouts earned` · `Debt payments kept` `${auto + repaid}` · `Cash forfeited` `${C}` · `Cards bought` · `Heals bought` · `Debt` `${before} -> ${after}` · `Run time` |
| `result-new-run` | `[R] NEW RUN` | same |
| `result-hint` | During the 0.75 s hold: `[R] New run (wait)`; then `[R] New run` | same |
Use ASCII `->`; U+2192 is not verified in the font. No Host copy is required in G2; G1 §5 placeholders stay unused until captions land.

---------------------------------------------------------------------
## 4. Accessibility (testable additions to G1 §4)

| ID | Rule |
|---|---|
| G2-A1 | No colour-only state. Low time: 4 px frame + `[!] LOW TIME`. Resolve: title text + 2 px underlined vs 8 px heavy frame. Feedback: `OK:` / `NO:` prefix + left rule vs full frame. Offers: `CAN'T AFFORD` / `BOUGHT` / `LOCKED` text + opacity/frame. Choice taken: 5 px white frame + `REPAID`/`SAVED` text. Zone: `[IN]` / `[OUT]`. Greyscale screenshots must still read. |
| G2-A2 | Reduced motion: G2 adds no motion at all. Panels only show and hide; the countdown and timers are text swaps. With reduced effects on, nothing changes in G2 UI. |
| G2-A3 | Buffered confirms are disarmed. Players often mash Space, Enter or Click at the end of a Live state, and number keys sit next to movement keys. Without a guard, a press meant for the game could buy a card or skip the result. Every choice here is a financial commit made once, so code ignores input for about 0.35 s after a modal opens and acts only on a fresh key-down, never on a held key. The result screen holds about 0.75 s so a death can't be skipped unread (GDD §9.2). Shown as `(wait)` in `result-hint`. |
| G2-A4 | Sizes at 1080p: body >= 18, key numbers >= 24 (time 30, cash/debt 24-26, progress 24, countdown 48). The legacy 13-16 px HUD bits are unchanged. |
| G2-A5 | Non-interactive elements are `picking-mode="Ignore"`. Intro and resolve banners never take input. Modal overlay roots stay pickable to block world clicks, same as `pause-overlay`. |
| G2-A6 | Every action has a key hint in its label (`[1] [2] [3] [4] [5] [H] [Enter] [R]`) and works by mouse alone. |

---------------------------------------------------------------------
## 5. Deferred polish (not G2)
- Leading `>` on the focused button (needs code) and gamepad glyph switching (A-03).
- Changed-number cue in the receipt (`->` prefix for 0.4 s), fades, countdown scale pulse.
- Segmented Collection strip; card rarity icons/shapes; paper-ledger receipt; Host-presented intermission; Host captions.
- REPAY stepper with free amount (GDD default $1-to-cash in steps); G2 ships HALF / ALL only.
- World-space item/zone markers per G1 §2.3, if not already built.

## 6. Open questions for the HCD
1. Receipt and choice share one screen, with the receipt on top and a 0.35 s input disarm. This replaces G1 §3.1's two-step flow, where Continue opens the choice. Accept for G2?
2. REPAY as HALF / ALL presets instead of a free amount: accept for G2?
3. Death title `YOU DIED` and victory title `PATH COMPLETE`: OK as placeholders?
4. Low-time threshold 10 s (TEMP).
