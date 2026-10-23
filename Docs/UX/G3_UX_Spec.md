# Death Debt - G3 Greybox UX Spec (Persistent Meta-Loop)

Author: Creative / UX. Audience: Engineering Lead (UI Toolkit integrator), HCD, Independent QA.
Basis: G3 HCD scope; GDD Rev 2 §§4.2, 4.2.1, 5.1, 5.4.1, 5.5, 5.6, 8.4, 8.5, 9.2-9.4, 10.6; `G2_UX_Spec.md` (all G2 rules, formats and accessibility rows G2-A1..A6 still apply unless overridden here).
Labels: **TEMP** = provisional proposal, not HCD-approved (every price, tier value, contract value, timing and string below). Greybox only: neutral greys, no art direction, no animation beyond show/hide, no audio. Canvas 1920x1080, Scale With Screen Size.
Formats as G2: money `$12,500`, ASCII `->`, ASCII hyphen minus, health `HP 75 / 100`.
Files: new panels go in `Assets/DeathDebt/UI/` (UXML/USS) per the integrator's choice; all panels `display: none` in USS and shown by code. Non-interactive elements `picking-mode="Ignore"`.

Vocabulary rule (shown wherever both appear): **WALLET** = banked, permanent, spent only in the shop. **CARRIED CASH** = in-run, at risk, lost on death. Never use "cash" alone on shop/title/result screens; always say Wallet or Carried cash.

---------------------------------------------------------------------
## 1. Screen flow

```
Boot -> Load Profile -> TITLE --START RUN--> Run Start prompt (G2) -> run (G2 loop)
TITLE --OUTER GAME LOOP SHOP--> SHOP --BACK TO TITLE--> TITLE
Run end (victory bank or death forfeit) -> RUN RESULT --CONTINUE--> SHOP --START NEXT RUN--> Run Start prompt
TITLE --QUIT--> exit (confirm only if unsaved)
```
The save-status banner (§6) and the quit-unsaved confirm (§6.3) can appear on Title, Shop and Run Result. The `UNSAVED` HUD tag (§8) appears during a run.
Replaces G2's `[R] NEW RUN` on the result: primary button is now CONTINUE (to the shop). [R] is not used.

---------------------------------------------------------------------
## 2. Title screen (`title-overlay`, full-screen, modal, 0.9 backdrop; panel 760 wide, centred)

| Element | Text / copy | Behaviour |
|---|---|---|
| `title-name` | `DEATH DEBT` (56 bold caps) | Static |
| `title-status` | Save status line, see copy deck 7.1 (20) | Set once at load. Persistent while the condition lasts; prefix `[OK]` / `[!]` carries meaning, not colour. |
| `title-profile` | Two rows, 26 bold: `Debt $1,000,000` / `Wallet $0` | Reads the loaded profile. Under it, `title-wallet-note` (18): `Wallet = banked money, spent in the shop.` |
| `title-start` | `START RUN` | Primary. Goes to the Run Start prompt. |
| `title-shop` | `OUTER GAME LOOP SHOP` | Opens shop. (Functional name; thematic name is pending HCD.) |
| `title-quit` | `QUIT` | Quits; if save pending/failed, opens quit confirm (§6.3). |
| `title-hint` | `[Arrows / D-pad] Move  [Enter / A] Select` (18) | Glyph text is placeholder until device-glyph switching (G2 §5, deferred). |

Rules: Title never shows the unsaved banner twice: `title-status` is the first-load message; `save-banner` (§6.1) is the live state. If the profile is "newer version" (save disabled), `save-banner` also shows the read-only variant.
Buttons: same `.dd-button` styles as G2.

### 2.1 Focus order (Title)
| Order | Element | Initial focus | Notes |
|---|---|---|---|
| 1 | `title-start` | YES | Always enabled |
| 2 | `title-shop` | | Always enabled |
| 3 | `title-quit` | | Always enabled |
Down/Right = next, Up/Left = previous, wraps at ends. B / Escape: no effect on Title (it is the root; no accidental quit).

---------------------------------------------------------------------
## 3. Run Result additions (`result-overlay`, extends G2 §3.4)

Layout: G2 panel unchanged; insert a **ledger block** (`result-ledger`) between `result-subtitle` and `result-stats`, framed 2 px, rows 24 bold. The G2 rows `Cash banked`, `Wallet`, `Debt`, `Cash forfeited` move into this block and are removed from `result-stats`.

| Element | Victory | Death |
|---|---|---|
| `result-title` | `PATH COMPLETE` (G2) | `YOU DIED` (G2) |
| `result-subtitle` | `${B} banked to your wallet.` | G2 cause line |
| `ledger-heading` (18 caps) | `WHAT HAPPENED TO YOUR MONEY` | same |
| `ledger-carried` | `Carried cash this run  ${C}` | same |
| `ledger-outcome` (frame 2 px `[BANKED]`; death 8 px heavy frame `[LOST]`) | `[BANKED] +${B} moved to your wallet` | `[LOST] ${C} carried cash forfeited` |
| `ledger-kept` | none | `Kept: ${K} paid toward debt (automatic + repaid)` |
| `ledger-wallet` | `Wallet ${Wold} -> ${Wnew}` | `Wallet ${W} (unchanged)` |
| `ledger-debt` | `Debt ${before} -> ${after}` | `Debt ${before} -> ${after}` |
| `result-stats` | G2 rows minus the four moved rows | same |
| `result-continue` | `CONTINUE` (primary; goes to shop) | same |
| `result-hint` | During hold: `Continue (wait)`; then `[Enter / A] Continue` | same |

Edge cases: carried cash $0 on victory: `[BANKED] +$0 moved to your wallet` (still shown). Death with $0 carried: `[LOST] $0 carried cash forfeited`. `result-subtitle` and `ledger-outcome` must agree (single data source).
Finale-offer UI is not part of G3.

### 3.1 Focus order (Run Result)
| Order | Element | Initial focus |
|---|---|---|
| 1 | `result-continue` | YES (only focusable element) |
Input armed only after the 0.75 s hold (G2-A3), which is longer than the 0.35 s open guard; the 0.75 s hold governs. B / Escape: no effect.

---------------------------------------------------------------------
## 4. Outer Game Loop Shop (`shop-overlay`, full-screen, modal, 0.9 backdrop; panel 1500 wide)

Spends the WALLET only. Carried cash is $0 here and is never shown as spendable.

### 4.1 Layout (top to bottom)
| Element | Text / copy | Behaviour |
|---|---|---|
| `shop-title` | `OUTER GAME LOOP SHOP` (36 bold) | Static |
| `shop-wallet` | `WALLET ${W}` (30 bold, boxed 3 px) | Updates after purchase |
| `shop-debt` | `Debt ${D}` (24) | Read only; cannot be paid from here (G-20). |
| `shop-explain` | `Wallet is banked money from finished runs. It is permanent and is spent only here. Carried cash (in a run) is lost if you die.` (18) | Static |
| `shop-stats-heading` | `PERMANENT UPGRADES` (18 caps) | |
| `shop-item-speed`, `shop-item-health`, `shop-item-luck` | Item cards, §4.2 | Selectable |
| `shop-contracts-heading` | `CONTRACTS` (18 caps) | |
| `shop-item-reprieve`, `shop-item-credit` | Contract cards, §4.3 | Selectable |
| `shop-feedback` | Acknowledgment / error line (§7.3), prefix `OK:` / `NO:` | Cleared when selection changes |
| `shop-start` | `START NEXT RUN` | Primary. Goes to the Run Start prompt at full upgraded max HP, carried cash $0. |
| `shop-back` | `BACK TO TITLE` | Goes to Title. |
| `save-banner` | §6.1 | Docked at the top of the panel, never covers buttons. |

Layout: stats in a 3-column row (each 460 wide), contracts in a 2-column row beneath (each 700 wide), feedback line, then buttons bottom-right (START NEXT RUN) and bottom-left (BACK TO TITLE).

### 4.2 Stat upgrade card (3 tiers each) - TEMP values
Card rows: `item-name` (24 bold), `item-level` (20), `item-now` (20), `item-next` (20), `item-price` / status (22 bold).

| Item | Name | Current benefit (`item-now`) | Next (`item-next`) | Price tiers (TEMP) |
|---|---|---|---|---|
| Movement Speed | `MOVEMENT SPEED` | `Now: +{x}% move speed` (Lv 0: `Now: no bonus`) | `Next: +{y}% move speed` | Lv1 $5,000 / Lv2 $10,000 / Lv3 $20,000 (+5% / +10% / +15%) |
| Maximum Health | `MAXIMUM HEALTH` | `Now: +{x} max HP` (Lv 0: `Now: no bonus`) | `Next: +{y} max HP` | Lv1 $5,000 / Lv2 $10,000 / Lv3 $20,000 (+10 / +20 / +30 HP) |
| Luck | `LUCK` | `Now: +{x} permanent Luck` | `Next: +{y} permanent Luck` | Lv1 $8,000 / Lv2 $16,000 / Lv3 $32,000 (+1 / +2 / +3) |

States of `item-level` and `item-price`:
| State | `item-level` | `item-next` | `item-price` | Look |
|---|---|---|---|---|
| Available | `Lv {n} / 3` | `Next: ...` | `${price}` | Normal |
| Unaffordable | `Lv {n} / 3` | `Next: ...` | `Need ${N} more` | Disabled look (0.4 opacity + dark fill) AND text; stays focusable so the player can read it, confirm does nothing and sets the NO feedback |
| Maxed | `Lv 3 / 3` | (hidden) | `MAXED` | Disabled look; focusable; confirm does nothing and sets NO feedback |

(`{n}` is 0-3.) All tier counts, percentages and prices are TEMP and data-defined; UI reads tier count from data and never hardcodes `3`.

### 4.3 Contract card (permanent, bought once) - TEMP definitions

| Contract | `item-name` | `item-desc` (20) | Price | Owned look |
|---|---|---|---|---|
| A | `CONTRACT REPRIEVE` | `Every run starts with +1 Guard charge. It absorbs the damage of your next damaging hit.` | $25,000 (TEMP) | `OWNED` |
| B | `OPENING CREDIT` | `Every run starts with ${X} carried cash. Bought effect only: your wallet is not carried in automatically.` `X` = $2,000 (TEMP) | $15,000 (TEMP) | `OWNED` |

| State | `item-price` | Look |
|---|---|---|
| Available | `${price}` | Normal |
| Unaffordable | `Need ${N} more` | Disabled look + text |
| Owned | `OWNED` (check mark not used; text only) | 5 px frame + disabled fill; focusable; confirm sets NO feedback `Already owned.` |

`Opening Credit` cash is run carried cash, so it is lost on death like any carried cash; the card's desc says "carried cash" to make that explicit.

### 4.4 Purchase flow
1. Focus/hover an item; confirm (A / Enter / Space / click) on an Available item opens `confirm-panel` (non-dismiss-by-backdrop).
2. `confirm-panel` is a centred modal over the shop (0.6 extra backdrop, 640 wide): 

| Element | Text |
|---|---|
| `confirm-title` | `CONFIRM PURCHASE` |
| `confirm-text` | `Buy {item} for ${price}?` (item with tier e.g. `MOVEMENT SPEED Lv 2`) |
| `confirm-wallet` | `Wallet ${A} -> ${B}` (24 bold) |
| `confirm-yes` | `CONFIRM` |
| `confirm-no` | `CANCEL` |

3. CONFIRM: attempt the save-backed purchase. Success: close panel, update card, wallet, set OK feedback (§7.3), return focus to the purchased item (or the next focusable if now Maxed/Owned stays on same item). Failure to save: purchase is NOT made (§6.2).
4. CANCEL / B / Escape: close panel, no change, focus returns to the item. No feedback line.
5. Both buttons disabled the moment CONFIRM is activated (one transaction per confirm; GDD 4.2.1).
6. Shop buttons `START NEXT RUN` / `BACK TO TITLE` are inactive while `confirm-panel` is open.

### 4.5 Focus order (Shop)
| Order | Element | Initial focus | Notes |
|---|---|---|---|
| 1 | `shop-item-speed` | YES if affordable; else first Available/affordable item; else `shop-start` | |
| 2 | `shop-item-health` | | |
| 3 | `shop-item-luck` | | |
| 4 | `shop-item-reprieve` | | |
| 5 | `shop-item-credit` | | |
| 6 | `shop-start` | | |
| 7 | `shop-back` | | |

Navigation: Left/Right moves within a row (stats row, contracts row; wraps within row); Down/Up moves between rows: stats -> contracts -> `shop-start` -> `shop-back`, preserving column when possible (3-col to 2-col maps col 1,2 -> col 1; col 3 -> col 2). From `shop-back` Right -> `shop-start`; from `shop-start` Left -> `shop-back`. Up from `shop-start`/`shop-back` -> last-focused item.
Disabled/maxed/owned items remain focusable (readable); only confirm is blocked.

### 4.6 Focus order (Shop confirm dialog)
| Order | Element | Initial focus |
|---|---|---|
| 1 | `confirm-no` | YES (CANCEL is the safe default for a financial commit) |
| 2 | `confirm-yes` | |
Left/Right (also Up/Down) toggles. Focus is trapped inside the dialog; nothing behind it receives input. B / Escape = CANCEL. A / Enter / Space acts on the focused button only.

---------------------------------------------------------------------
## 5. Reward chest (world object; presentation placeholder only)

Scope: one physical chest in the arena, present during ONE mid-run minigame's intro and live states (exact minigame is the Producer's/HCD's pick; not in this spec). Claim grants one free temporary run card (this run only). It is not a purchase, grants no cash and no Contract.

| Element | Guidance / copy | Behaviour |
|---|---|---|
| `chest-closed` | Greybox crate: box about 1.4 x 1 x 1 m, lid taller than base, a lighter lid band so the silhouette differs from objective items and hazards. Not a hazard shape. | Placed outside hazard colliders and safety radius (GDD 5.4.1) |
| `chest-open` | Same crate, lid rotated/offset open at about 70 degrees, darker interior face. | Swap on claim; no animation, instant swap |
| `chest-prompt` (world-space label, 22) | `[E] / [X] Open chest` | Shown only while the player is in range and chest is closed and usable. Uses device-aware text if available: `[E] Open chest` on keyboard, `[X] Open chest` on gamepad is the TEMP preference; the combined string is the fallback. |
| `chest-toast` (HUD, 4 s, non-modal) | `CHEST: {CARD NAME} - {EFFECT} (free, this run only)` | Shown on claim. Uses the card name and UI text from the card data (e.g. `CHEST: FLEET FEET - MOVE +15% (free, this run only)`). |
| `chest-none-toast` (3 s) | `Chest: nothing you can hold right now` | When no eligible card exists (all at cap). Chest stays closed; prompt stays; player may try again later. |

Rules: new key/button press required to claim (held interact never claims); input disarmed 0.35 s after the prompt first appears; claim is idempotent per run/chest. No prompt after claiming. No automatic claim. No sound, glow, particles or camera effect in G3.

---------------------------------------------------------------------
## 6. Save-status messaging

States: `Saved` (nothing shown), `Pending` (write in progress or queued for retry), `Failed` (retry exhausted or manual retry needed), `ReadOnly` (newer-version save; progress not saved this session).

### 6.1 `save-banner` (persistent, non-blocking)
Docked top-centre on Title, Shop and Run Result (width 900, 2 px frame, height about 56, text 20 bold, `picking-mode` Ignore, never overlaps a focusable element). Inside a run: only the `UNSAVED` HUD tag (§8), no banner; the banner reappears on Run Result.
| State | Banner text | Notes |
|---|---|---|
| Pending / retrying | `[!] PROGRESS NOT SAVED - retrying... (your last change is kept in memory; don't quit)` | Appears if a save is not confirmed after about 1 s (TEMP) so normal fast saves do not flash |
| Failed | `[!] PROGRESS NOT SAVED - can't write the save file. Still retrying. Don't quit.` | Heavier 6 px frame |
| ReadOnly | `[!] Save file is from a newer version - progress will NOT be saved this session` | Persistent for the session |
| Recovered | `[OK] Progress saved` | Shown 3 s, then hidden |

### 6.2 Failed shop purchase
If the profile save for a purchase does not succeed, the purchase is rolled back (wallet and level unchanged). `shop-feedback`: `NO: Couldn't save - purchase cancelled, no money spent. Try again.` Item remains selectable. The same message is used in ReadOnly state for every purchase attempt.

### 6.3 Quit confirm while unsaved (`quit-confirm`, same modal pattern as `confirm-panel`, 640 wide)
| Element | Text |
|---|---|
| `quit-title` | `PROGRESS NOT SAVED` |
| `quit-text` | `Progress couldn't be saved. If you quit now, your last change may be lost.` |
| `quit-keep` | `KEEP TRYING` (initial focus; default and B / Escape) |
| `quit-anyway` | `QUIT ANYWAY` |
Shown from `title-quit` only when state is Pending, Failed or ReadOnly. Order: `quit-keep` -> `quit-anyway`.

---------------------------------------------------------------------
## 7. Copy deck (TEMP; exact strings)

### 7.1 Title status (`title-status`)
| Condition | String |
|---|---|
| Profile loaded | `[OK] Profile loaded` |
| First launch / no profile | `[OK] New profile started` |
| Restored from backup | `[!] Profile restored from backup` |
| Corrupt file | `[!] Save file unreadable - a new profile was started (old file kept as {filename}.corrupt)` |
| Newer version | `[!] Save file is from a newer version - progress will NOT be saved this session` |

### 7.2 Run result
See §3 table (`[BANKED]`, `[LOST]`, `Wallet {old} -> {new}`, `Debt {before} -> {after}`).

### 7.3 Shop feedback (`shop-feedback`)
| Outcome | String |
|---|---|
| Stat bought | `OK: Bought {ITEM} Lv {n} / 3 for ${price}. Wallet ${W}.` |
| Contract bought | `OK: {CONTRACT} is now yours. It applies from your next run. Wallet ${W}.` |
| Can't afford | `NO: Need ${N} more in your wallet for {ITEM}.` |
| Maxed | `NO: {ITEM} is already MAXED.` |
| Owned | `NO: Already owned.` |
| Save failed | `NO: Couldn't save - purchase cancelled, no money spent. Try again.` |
| Cancelled | (no message) |

### 7.4 Save and quit
Banner and quit-confirm strings in §6. `UNSAVED` HUD string in §8.

### 7.5 Chest
Strings in §5.

### 7.6 Hints and labels
`Wallet = banked money, spent in the shop.` `Carried cash = this run only, lost if you die.` (second line shown on the shop under `shop-explain` is already merged into `shop-explain`).

---------------------------------------------------------------------
## 8. HUD additions (G2 `money-panel`)

| Element | Text | Behaviour |
|---|---|---|
| `luck-value` (existing) | `Luck {L}` where L = EFFECTIVE Luck (permanent + run). On hover/pause screens (optional, TEMP) `Luck {L} (permanent {p} + run {r})` | Same slot as G2 (18). Intermission `receipt-luck` unchanged (already effective). |
| `unsaved-tag` | `[!] UNSAVED` (18 bold, 2 px frame) | In the `money-panel` right side under `luck-value`, hidden unless save state is Pending/Failed/ReadOnly. No colour-only meaning. `picking-mode` Ignore. Disappears when saved. |
Run cards and Guard-charge display from Contract Reprieve use the existing card/charge HUD; no new element.

---------------------------------------------------------------------
## 9. Input and focus rules (Title, Shop, confirm dialogs, Run Result, G2 Intermission)

| Rule | Spec |
|---|---|
| Confirm | South/A, Enter, Space, or mouse click on a button |
| Back / cancel | East/B, Escape. Closes a dialog (= CANCEL / KEEP TRYING). On Shop: B/Escape = `BACK TO TITLE` focus-then-confirm is NOT allowed; Escape/B on the Shop with no dialog open moves focus to `shop-back` (does not leave). TEMP |
| Navigate | D-pad, left stick, arrow keys (WASD also accepted per GDD 4.2). First navigation input does not hold-repeat; repeat starts after 0.4 s then 0.12 s (TEMP). Stick deadzone about 0.5 for menu steps. |
| Hold guard | Every screen and dialog ignores all input for about 0.35 s after opening (Run Result keeps 0.75 s). Acts only on a fresh press; a button or key held from the previous screen never confirms. Input action map switches to UI on open and clears buffered presses. |
| One transaction | A purchase button is disabled the moment its transaction commits. Repeated input never makes a second purchase. |
| Focus visibility | Focused element has a 4 px white border (greyscale-visible, as G2), distinct from hover (lighter fill). Focus is never lost: when an element is hidden or disabled by a transaction, focus moves to the next named element in the table. |
| No mouse required | Every screen is operable by gamepad alone and keyboard alone. Mouse hover sets focus; mouse click = confirm. The cursor is not required to appear for gamepad. |
| Number keys | `[1]` `[2]` etc. only on the Intermission (G2). Not used on Title, Shop or Result. |

### 9.1 G2 Intermission focus (re-stated; unchanged order, adds gamepad and back rules)
| Order | Element | Initial focus |
|---|---|---|
| 1 | `offer-1` | YES if enabled, else `save-button` |
| 2 | `offer-2` | |
| 3 | `repay-half` | hidden when debt $0 |
| 4 | `repay-all` | hidden when debt $0 |
| 5 | `save-button` | |
| 6 | `heal-button` | |
| 7 | `continue-button` | |
Navigation: Left/Right between the two offers; Down/Up through the list; after the primary choice, focus moves to `heal-button` if usable, else `continue-button`. A / Enter / Space = confirm; B / Escape = move focus to `continue-button` (does not leave while the primary choice is unmade; the existing "Make one choice first" feedback applies). Hold guard 0.35 s.

### 9.2 Summary table (initial focus)
| Screen | Initial focus | Back / B behaviour |
|---|---|---|
| Title | `title-start` | None |
| Shop | first affordable item, else `shop-start` | Focus to `shop-back` |
| Shop confirm | `confirm-no` | CANCEL |
| Quit confirm | `quit-keep` | KEEP TRYING |
| Run Result | `result-continue` | None |
| Intermission | first enabled offer, else `save-button` | Focus to `continue-button` |

---------------------------------------------------------------------
## 10. Accessibility additions

| ID | Rule |
|---|---|
| G3-A1 | No colour-only state: Unaffordable, MAXED, OWNED, BANKED, LOST, UNSAVED each carry text and a frame/opacity cue. Greyscale screenshots must still read. |
| G3-A2 | Reduced motion: G3 adds no motion; the chest open state is an instant swap. |
| G3-A3 | Sizes at 1080p: body >= 18, key numbers >= 24 (wallet 30, ledger 24, prices 22). |
| G3-A4 | Dialogs trap focus; B/Escape always has a safe meaning; the safe option is the default focus on every confirm. |
| G3-A5 | Save warnings are text and persistent; they never auto-hide while the problem exists, and never block input. |

---------------------------------------------------------------------
## 11. Deferred polish (not G3)
Device glyph switching; animated wallet counter; thematic shop name; shop Host presentation; chest glow/animation/audio; settings screen; item icons; tier-pip graphics.

## 12. Open questions for the HCD
1. Chest reward: one random eligible card (assumed here, simplest) or a player choice of two?
2. Chest placement: which minigame, and may the chest be claimed during the 3 s intro as well as live?
3. Shop tier counts, prices, Contract values (Guard +1, Opening Credit $2,000) and the cost curve: all TEMP, approve or supply values?
4. Title `QUIT` and Shop `B/Escape`: should Escape on the Shop leave to Title directly (faster) or only move focus (safer, assumed)?
5. Result `CONTINUE` always goes to the shop, including on the first death; should a first-launch skip be allowed?
