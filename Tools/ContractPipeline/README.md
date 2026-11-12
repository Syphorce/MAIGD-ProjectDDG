# Minigame Contract content pipeline (Assignment #4)

Generates, validates, critiques and revises the data records for optional per-minigame **Contracts** in *The Next Contestant*. Output is plain JSON read by the (not yet built) `MinigameContract` tracker; nothing here calls a model at game time.

## Run it

```
python -I Tools/ContractPipeline/contractgen.py --out Tools/ContractPipeline/output --gdd-full "<flattened GDD text, optional>"
python -I -m unittest discover -s Tools/ContractPipeline/tests -v
```
Python 3 standard library only. Exit code 0 = three accepted records and every negative probe rejected. A run aborts if a source file hash does not match `requirements.json`.

## Content
| Record | Contract | What the player does | Reward text |
| --- | --- | --- | --- |
| `output/generated/CC-01.json` | **Clean Take** | Finish the minigame with zero Health-loss events (a Guard-absorbed hit does not count). | payout doubled (2x total) |
| `output/generated/CC-02.json` | **Five for the Cameras** | Finish with exactly five hits; Guard absorbs count; the sixth hit forfeits the bonus (no early award). | same |
| `output/generated/CC-04.json` | **Finish On One Leg** | Finish with Max Move Speed and Jump Height cut by 10% (jump launch velocity x sqrt(0.9)); buffs still help. | same |

CC-05 (Time Shaver 1) is in `requirements.json` with its Survival exclusion but is deliberately not generated in this batch (HCD order; last priority).

**Fit with the game.** The three records use only mechanics the game can support with small additions: Health outcomes, a Contract-owned stat slot, and the existing single `EconomyService.Payout` transaction. Reward policy is fixed: **2x TOTAL** of the ordinary gross payout (win + Contract = 2B, win only = B). That is an authorization working default, **not an earlier explicit HCD clarification**; the multiplier is a configurable value. A failed Contract forfeits only the bonus. Every record excludes the Finale.

## How the loop works
1. **Read** `requirements.json` (HCD decisions, per-Contract fixed values, source hashes), `capability_catalog.json` (what exists vs planned vs unsafe, with file facts) and the GDD excerpts / register snapshot. Hash mismatch aborts.
2. **Draft** each record from the *register's own wording* (which pre-dates the 2026-11-06 decisions).
3. **Validate** deterministically (schema, IDs, capabilities, unsafe event sources, counts, modifier slots, jump physics, scope/eval, Finale exclusion, reward policy and wording, runtime-honesty, batch duplicates, GDD grounding phrases).
4. **Critic** reviews copy only: length, unsupported lore, invented guarantees, missing player-visible rules, missing "what if I miss". Risk is *not* a rejection reason for CC-02 (recorded as an `info` note).
5. **Revise** (max 3 rounds): each blocking finding names a field path; the generator replaces that field with the requirement-derived value. Fewer than 3 accepted records = `OUTCOME: FAIL`.

## Real rejection and revision (from `output/review_log.json`, round 0 -> round 1)
Round-0 drafts had 16 / 24 / 19 blocking findings (CC-01 / CC-02 / CC-04); all cleared in round 1. Examples:
* CC-04: title `Close Call` != `Finish On One Leg`; modifier slot `player.speedMultiplier` rejected ("Cards assign this field"); jump basis `velocity` with factor 0.9 rejected ("a velocity cut is not a height cut", required sqrt(0.9)=0.948683); stacking and missing removal exits (`defeat`, `restart`, `cancellation`, `path_exit`).
* CC-02: raw `PlayerHealth.Damaged` rejected (misses Guard absorbs); counting rules wrong (Guard absorbs excluded, penalty damage counted); copy did not say Guard hits count (critic).
* All three: reward copy `Earn a 2x cash bonus on top of your payout.` rejected as implying 3x (validator) and for not stating the missed-Contract outcome (critic).
Also executed: 13 negative probes (Finale-eligible record, unknown capability, raw Damaged source, 3x reward, "bonus on top" wording, failure-fails-minigame, runtime claimed verified, `speedMultiplier` slot, 0.9 velocity, unknown field, unsupported lore, guarantee copy, duplicate record) - all rejected by the intended rule.
During development one real run ended `FAIL` (CC-02 not accepted after 3 rounds) because the critic's "sixth hit" regex did not recognise an ordinal; the bounded loop reported it, the critic was fixed, and the run above is the re-run. That earlier log was overwritten.

## Runtime status (be careful)
* **Updated 2026-11-07.** CC-01/02/04 are now integrated in Unity (Core tracker, `PlayerHealth.HitResolved`, motor Contract slot, payout fold-in, HUD, loader) with Unity EditMode/PlayMode evidence and HCD functional acceptance for this version; CC-05 is not built. See `status/runtime_status.json` for the per-Contract status history.
* The generated records still carry `support.runtime = "not_integrated"` and capability status `planned`: that is a **snapshot of the state when they were generated** and is intentionally not rewritten (it would change the shipped bytes and their recorded hashes). The authoritative current status is the status file, not this field.
* Superseded text below this point that says the tracker/adapters/UI/payout "do not exist yet" describes the A4-only state.
* Catalog `source_verified` facts mean the Unity source was read on 2026-11-06, not that anything was run.

## Limitations (honest)
* The built-in generator is **rule-based, not a language model** (this describes the deterministic backend only; the model backend added on 2026-11-06 is documented in the update section below). Its drafter reads the stale register text; its reviser applies requirement-derived corrections by field path, so revision success is not independent evidence of design quality. The `--backend cmd --cmd "<command>"` hook pipes JSON to an external model but had **not been exercised** when this section was written; it was exercised later (see the update section below).
* The critic is regex/rule based; it is a consistency check, not a creative-voice judgment. HCD voice review is still needed.
* Assignment PDFs were not accessible; deliverables come from the authorization text. The PDF's "11:59 ET" (no AM/PM) wording is retained; internal target is earlier.
* Source documents (GDD, register) were **not** edited remotely; proposed corrections are in `PROPOSED_SOURCE_CORRECTIONS.md`.
* `requirements.json` and the catalog are authored by the Engineering agent from the authorization and source reads; they are not HCD-approved data.

## Files
`contractgen.py` pipeline · `requirements.json` · `capability_catalog.json` · `sources/` (verbatim GDD excerpts + register snapshot, hashed) · `tests/test_pipeline.py` · `output/` (generated records + review log).

---

## Update: real model generator and critic (executed 2026-11-06)

The **limitation above ("no LLM available; `--backend cmd` not exercised") is superseded for the model path**: the hook is now operational through the authenticated Claude Code CLI (no API key handled by the repo). The deterministic backend and its evidence are kept unchanged and separate.

```
set CG_TRANSCRIPT_DIR=<evidence folder>\transcripts
python -I Tools/ContractPipeline/contractgen.py --out <evidence folder>\out --gdd-full <gdd_text.txt> ^
  --backend cmd --cmd "python -I Tools/ContractPipeline/claude_cmd.py" ^
  --critic-cmd "python -I Tools/ContractPipeline/claude_cmd.py" --fixture-critic
```
* `claude_cmd.py` is the adapter. Every call is a **separate** `claude -p` execution (no shared session): generator calls (`draft`, `revise`) and critic calls (`critique`) never see each other's conversation. Prompts, raw CLI JSON, model, seconds and cost are saved per call.
* **Generation starts from the reconciled requirements** (`requirements.json`, the capability catalog and a template whose structure/values are requirement-derived). The stale register draft is *not* sent. The model authors `text.instruction` and `text.reward`; every other value in the template is requirement-derived. Be precise in claims: the model's contribution is the copy; structure and numbers come from the requirements.
* **Critic.** The deterministic validator (and rule-based copy critic) remain authoritative for every mechanical rule. The model critic reviews only candidates that already pass the validator, on three axes: voice, truthfulness, incentives. A model `block` finding enters the bounded revision loop (max 3 rounds) exactly like a validator finding; `info` findings are recorded only.
* **Revision** is done by the model (`revise` task) from the blocking findings, not by restoring canonical values.

### Actual result (evidence: `Contracts_2026-11-06\a4_model_run1\`)
10 CLI calls (3 draft, 3 revise, 4 critique incl. 1 fixture), sonnet, 156 s summed call time, USD 0.726 (CLI-reported). `PASS`, 3/3 accepted, 13/13 negative probes rejected.

| Record | Round-0 blocking | How it was resolved |
| --- | --- | --- |
| CC-01 | 1 (validator V-REWARD-WORDING) | model revision -> accepted in round 1; model critic: verdict accept, no block |
| CC-02 | 0 | accepted in round 0; model critic: accept (2 info notes) |
| CC-04 | 1 (V-REWARD-WORDING), still 1 after revision 1 | accepted after revision 2; model critic: accept (info notes: "Win the minigame and the Contract" reads as two objectives; "On One Leg" reads literal) |

**What this does and does not show (read carefully).**
* The natural rejections in this run came from the **deterministic validator** (reward wording), and the model repaired them (CC-04 needed two rounds). The model critic **did not naturally block any candidate**; its natural findings were `info`.
* To show the model critic can reject, a **clearly labeled hand-written invalid fixture** ("Easy money... the Warden guarantees it... 3x on top... You can't lose") was sent to it. It returned `block` findings on truthfulness (false safety claim, off-lore "Warden", wrong 3x), incentives (hides risk) and voice. The fixture was **not** produced by any model and is stored in `review_log.json` under `invalidFixtureReview`.
* Model text is **not shipped**: the game currently loads the earlier deterministic-backend records (the HCD accepted that offer text). Replacing them with the model's copy would change the accepted offer experience and needs HCD review. The model outputs are evidence in `a4_model_run1\out\generated\`.
* The model critic's info notes about CC-04 ("One Leg" metaphor; two-objective phrasing) are voice questions for the HCD; they are not blocking defects under the rules.
* Still not independent evidence of creative quality: voice is judged by another model execution, not by a human.
* The earlier deterministic evidence (`output/`, `a4_final/`) is unchanged and remains the source of the shipped records.

### Source provenance
Hashes prove a snapshot's integrity, not current approval. Requirement values were matched to the authorization (2x TOTAL, no Finale, CC-01 zero loss, CC-02 exactly five including Guard, CC-04 0.9 speed and 0.9 jump height with sqrt velocity, CC-05 last with Survival excluded). The 2x TOTAL reading is the authorization's working interpretation (not an earlier HCD clarification); the HCD later accepted the reward behavior for this version (`HCD_DECISIONS_2026-11-06.md`). `requirements.json` and the catalog remain Engineering-authored. See `PROPOSED_SOURCE_CORRECTIONS.md`; remote documents were not edited.

### Assignment sources
The assignment PDFs were not read (not accessible here); complete rubric verification is not claimed. Known explicit A4 deliverables: runnable GDD-based pipeline (above), three generated outputs the capstone needs (`output/generated` shipped; `a4_model_run1/out/generated` model-produced), this README.

---

## Update 2026-11-07: CC-05 Time Shaver and what it showed about the pipeline

* **Rule (HCD decision H-05):** CC-05 cuts the overall Game Clock by 10% once, on a copy; components with their own timers are not shortened; standalone Survival, the Finale, untimed and infeasible configurations are excluded. `requirements.json` now carries this as `semantics` and `copyGuidance` for CC-05; the catalog copy for `modifier.timer_factor` was rewritten to match.
* **Generated with the model backend** (separate generator and critic executions, as above), output in `output/generated/CC-05.json` (same bytes as the evidence copy and the runtime copy under `Assets/DeathDebt/Resources/MinigameContracts/`, SHA-256 prefix 2523c02e). Three attempts, all recorded in the ledger: attempt 1 failed (3 rounds), attempt 2 produced an accepted record but the pipeline crashed before writing its review log, attempt 3 passed and is the shipped record. Total for CC-05: 15 CLI calls, USD 0.968.
* **A real critic conflict.** For a Contract with no separate objective (CC-04, CC-05) "missing the Contract" can only mean losing the minigame, so the rule-based critic's requirement that reward copy say "paid normally if missed" is misleading for them. The model critic caught this independently on CC-05. It is handled for CC-05 through explicit copy guidance, not by changing the rule-based critic.
* **Open content issue, not changed:** the SHIPPED CC-04 reward text ("Miss it and you are paid normally") has the same weakness: for CC-04 a missed Contract means a lost minigame, which is not paid normally. The HCD accepted the CC-04 offer experience on 2026-11-06; this wording is reported for the HCD to decide, and the shipped text was deliberately not changed.
* **Pipeline defects fixed (found by the CC-05 runs):** the negative probes assumed CC-01/02/04 were in the same run (crash on a single-target run, before the review log was written); and a single-target run required three outputs. Probes now run only when all three base records are present, and an explicit `--targets` run needs every requested target. Unit tests still pass (10/10).
* **Provisional:** the CC-05 copy is model-authored and not yet reviewed by the HCD; the model critic's own info notes say the loss-case phrasing is slightly contradictory ("pays out as usual: no bonus, no payout") and the instruction line is flat.
