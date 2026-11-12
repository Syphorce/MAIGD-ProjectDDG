"""Focused checks for the Contract content pipeline. Run: python -I -m unittest discover -s Tools/ContractPipeline/tests"""
import copy, math, pathlib, sys, unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent))
import contractgen as cg


class PipelineTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.ctx = cg.Context()
        cls.results = cg.run_pipeline(cls.ctx, cg.BuiltinGenerator(cls.ctx))

    def test_three_accepted(self):
        self.assertEqual([r["status"] for r in self.results.values()], ["accepted"] * 3)

    def test_round0_drafts_were_really_rejected(self):
        for cid, r in self.results.items():
            self.assertGreater(r["history"][0]["blocking"], 0, cid)
            self.assertEqual(r["history"][-1]["blocking"], 0, cid)

    def test_cc04_jump_velocity_is_sqrt_of_height_factor(self):
        m = self.results["CC-04"]["record"]["modifiers"][1]
        self.assertAlmostEqual(m["velocityFactor"], math.sqrt(0.9), places=5)
        self.assertEqual(m["basis"], "height")

    def test_cc02_counts_guard_absorbs_and_never_early(self):
        o = self.results["CC-02"]["record"]["objective"]
        self.assertTrue(o["counts"]["guardAbsorb"])
        self.assertFalse(o["earlyAward"])
        self.assertEqual(o["target"], 5)
        self.assertEqual(o["overTargetBehavior"], "forfeit_bonus_only")

    def test_every_record_excludes_finale_and_forfeits_bonus_only(self):
        for r in self.results.values():
            rec = r["record"]
            self.assertIn("finale", rec["eligibility"]["excludedModes"])
            self.assertEqual(rec["evaluation"]["failure"], "forfeit_bonus_only")
            self.assertEqual(rec["reward"]["interpretation"], "2x_TOTAL_not_plus_2x")
            self.assertEqual(rec["support"]["runtime"], "not_integrated")

    def test_negative_probes_all_rejected(self):
        base = {cid: r["record"] for cid, r in self.results.items()}
        for p in cg.selftest_probes(self.ctx, base):
            self.assertTrue(p["rejected"], p["probe"])

    def test_cc05_survival_exclusion_is_required(self):
        rec = cg.canonical_record(self.ctx, "CC-05")
        self.assertEqual(rec["eligibility"]["excludedObjectiveTypes"], ["Survival"])
        bad = copy.deepcopy(rec); bad["eligibility"]["excludedObjectiveTypes"] = []
        self.assertTrue([f for f in cg.validate(bad, self.ctx) if f["rule"] == "V-ELIG"])

    def test_unsafe_sources_are_flagged_with_reason(self):
        rec = copy.deepcopy(self.results["CC-02"]["record"]); rec["objective"]["eventSource"] = "PlayerHealth.Hit"
        msgs = [f["message"] for f in cg.validate(rec, self.ctx) if f["rule"] == "V-SRC"]
        self.assertTrue(msgs and "twice" in msgs[0] or "double" in msgs[0].lower() or "same-step" in msgs[0].lower())

    def test_source_hash_tamper_aborts(self):
        import json, tempfile, shutil
        d = pathlib.Path(tempfile.mkdtemp())
        shutil.copytree(cg.ROOT / "sources", d / "sources")
        shutil.copy(cg.ROOT / "requirements.json", d); shutil.copy(cg.ROOT / "capability_catalog.json", d)
        (d / "sources" / "gdd_excerpts.md").write_text("tampered", encoding="utf-8")
        with self.assertRaises(SystemExit): cg.Context(root=d)

    def test_critic_does_not_reject_cc02_for_risk(self):
        rec = self.results["CC-02"]["record"]
        sev = {f["severity"] for f in cg.critic(rec, self.ctx) if f["rule"] == "C-RISK-NOTE"}
        self.assertEqual(sev, {"info"})

    def test_objectiveless_contracts_may_not_promise_normal_pay_on_a_miss(self):
        # CC-04/CC-05 have no separate objective: a miss IS a lost minigame (A5 closure 2026-11-08).
        for cid in ("CC-04", "CC-05"):
            rec = cg.canonical_record(self.ctx, cid)
            self.assertIn("usual minigame penalty", rec["text"]["reward"])
            self.assertFalse([f for f in cg.critic(rec, self.ctx) if f["severity"] == "block" and f["rule"] == "C-REWARD-LOSS"], cid)
            bad = copy.deepcopy(rec); bad["text"]["reward"] = "Win for 2x the normal payout. Miss it and you are paid normally."
            self.assertTrue([f for f in cg.critic(bad, self.ctx) if f["rule"] == "C-REWARD-LOSS"], cid)
            bad["text"]["reward"] = "Win and the Host doubles your payout. Lose it and it pays out as usual."
            self.assertTrue([f for f in cg.critic(bad, self.ctx) if f["rule"] == "C-REWARD-LOSS"], cid)
            for phr in ("Lose and you are paid the regular amount.", "Lose and you still get your normal pay."):
                bad["text"]["reward"] = "Win for 2x the normal payout. " + phr
                self.assertTrue([f for f in cg.critic(bad, self.ctx) if f["rule"] == "C-REWARD-LOSS"], phr)

    def test_cc01_cc02_keep_their_normal_pay_line_because_they_have_a_separate_objective(self):
        for cid in ("CC-01", "CC-02"):
            rec = self.results[cid]["record"]
            self.assertIn("paid normally", rec["text"]["reward"])
            self.assertFalse([f for f in cg.critic(rec, self.ctx) if f["rule"] == "C-REWARD-LOSS"], cid)

    def test_2x_the_normal_payout_wording_is_accepted_and_bonus_on_top_still_rejected(self):
        rec = cg.canonical_record(self.ctx, "CC-04")
        self.assertFalse([f for f in cg.validate(rec, self.ctx) if f["rule"] == "V-REWARD-WORDING"])
        bad = copy.deepcopy(rec); bad["text"]["reward"] = "Win for a 2x bonus on top. Lose and the usual minigame penalty applies."
        self.assertTrue([f for f in cg.validate(bad, self.ctx) if f["rule"] == "V-REWARD-WORDING"])


if __name__ == "__main__":
    unittest.main()
