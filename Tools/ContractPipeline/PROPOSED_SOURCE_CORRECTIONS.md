# Proposed source corrections (NOT applied remotely)

Remote GDD / register / plan writes were not performed in this session. These are the exact corrections the 2026-11-06 authorization implies. Nothing here has been synchronized; do not read it as done.

## Design Bible register, tab "Challenge ideation register"
* Rename "Challenge" -> "Contract" in titles/notes (IDs stay). Keep purple HCD edits and priority scores.
* CC-01 events: replace "Source: PlayerHealth.Damaged" with a Live-gated Health-loss adapter; Guard-absorbed hits do not count; failure forfeits only the bonus (register says "fail on any Damaged").
* CC-02 events: replace "Count Damaged, not Hit ... Guard absorbs do not count" with: count accepted `Applied` and `AbsorbedByGuard` hit instances once each (new authoritative notification); exclude `UpgradedSameStep`, `IgnoredSameStep`, `IgnoredInvulnerable`; the sixth hit forfeits the bonus only. Resolve the register's internal conflict (behavior cell says shield blocks count). MVP decision: DEFERRED -> selected, survivability need not be guaranteed (HCD).
* CC-04: title "Close Call" -> "Finish On One Leg". Jump Height x0.9 means launch velocity x sqrt(0.9); modifier lives in a Contract-owned slot and is removed on resolution, defeat, restart, cancellation and path exit.
* CC-05: exclude Survival and Finale; apply x0.90 once to a freshly built runtime spec.
* Reward column for all: "2x TOTAL of the ordinary gross payout (win + Contract = 2B)". Authorization working default, not an earlier explicit HCD clarification.
* Add: no Contract applies to the Finale.

## Master GDD Rev 2
* New short section (suggest under 5.x): optional per-minigame Contracts (Intro offer, confirm/decline, Live tracking, result-boundary evaluation, 2x TOTAL payout inside the existing payout transaction, bonus-only forfeiture, Finale excluded).
* Clarify that "Contract" in 8.5 means the permanent-shop Contracts (Contract Reprieve, Opening Credit); code type names for the new feature are `MinigameContract*`.


(2026-11-07) The CC-05 entry above is superseded by HCD decision H-05: reduce the overall Game Clock by 10% (component timers not shortened); see HCD_DECISIONS_2026-11-06.md.
