"""Focused tests for GoalAgent 2.1 external-evidence handling (verify_receipt / required_generated_sources).
No Unity, no network, no model calls; everything happens in a temporary fake capstone.
Run:  python -I Tools/GoalAgent/tests/test_verify_receipt.py        (exit code 0 = all pass)"""
import hashlib, importlib.util, json, pathlib, sys, tempfile, unittest

HERE = pathlib.Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("goal_agent", HERE.parent / "agent.py")
agent = importlib.util.module_from_spec(spec); spec.loader.exec_module(agent)

REQ = "C-SWEEP-WARN-PLAYMODE"
SCENE = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_A5_SweeperWarning_Candidate.unity"
SRC = ["Assets/DeathDebt/Experimental/CourseKit/Scripts/Logic/Generated/CourseSweepWarningRules.cs",
       "Assets/DeathDebt/Experimental/CourseKit/Scripts/Generated/CourseSweeperWarning.cs"]


def h(b): return hashlib.sha256(b).hexdigest()


class VerifyReceiptTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.repo = pathlib.Path(self.tmp.name) / "capstone"
        self.files = {SRC[0]: b"rules v1\n", SRC[1]: b"component v1\n", SCENE: b"%YAML scene v1\n"}
        for rel, body in self.files.items():
            p = self.repo / rel; p.parent.mkdir(parents=True, exist_ok=True); p.write_bytes(body)
        self.receipt = pathlib.Path(self.tmp.name) / "receipt.json"

    def tearDown(self): self.tmp.cleanup()

    def write(self, **over):
        d = {"requirement": REQ, "result": "PASS", "scene": SCENE, "sceneSha256": h(self.files[SCENE]),
             "sourceSha256": {s: h(self.files[s]) for s in SRC}}
        d.update(over); self.receipt.write_text(json.dumps(d), encoding="utf-8")

    def check(self): return agent.verify_receipt(self.receipt, REQ, SRC, SCENE, self.repo)

    def test_1_valid_receipt_verifies(self):
        self.write(); ok, why = self.check(); self.assertTrue(ok, why); self.assertIn("not independent QA", why)

    def test_2_pass_without_hashes_is_rejected(self):
        self.receipt.write_text(json.dumps({"result": "PASS"}), encoding="utf-8")
        ok, why = self.check(); self.assertFalse(ok); self.assertIn("requirement", why)
        self.write(sourceSha256={}); ok, why = self.check(); self.assertFalse(ok); self.assertIn("no sourceSha256", why)
        self.write(sourceSha256=None); ok, why = self.check(); self.assertFalse(ok); self.assertIn("no sourceSha256", why)

    def test_3_wrong_requirement_is_rejected(self):
        self.write(requirement="C-SWEEP-WARN-LOGIC"); ok, why = self.check(); self.assertFalse(ok); self.assertIn("expected", why)

    def test_4_omitted_required_source_is_rejected(self):
        self.write(sourceSha256={SRC[0]: h(self.files[SRC[0]])}); ok, why = self.check()
        self.assertFalse(ok); self.assertIn("does not cover", why); self.assertIn(SRC[1], why)

    def test_5_changed_source_is_rejected(self):
        self.write(); (self.repo / SRC[1]).write_bytes(b"component v2\n"); ok, why = self.check()
        self.assertFalse(ok); self.assertIn("source changed", why)

    def test_6_changed_scene_is_rejected(self):
        self.write(); (self.repo / SCENE).write_bytes(b"%YAML scene v2 (HCD tuned)\n"); ok, why = self.check()
        self.assertFalse(ok); self.assertIn("scene changed", why)
        self.write(scene="Assets/Other.unity"); ok, why = self.check(); self.assertFalse(ok); self.assertIn("not the configured scene", why)
        d = json.loads(self.receipt.read_text()); d["scene"] = SCENE; d.pop("sceneSha256")
        self.receipt.write_text(json.dumps(d)); ok, why = self.check(); self.assertFalse(ok); self.assertIn("scene", why)

    def test_7_missing_receipt_is_rejected(self):
        ok, why = self.check(); self.assertFalse(ok); self.assertIn("no external Unity evidence receipt", why)

    def test_8_malformed_receipt_is_rejected(self):
        self.receipt.write_text("{ not json", encoding="utf-8"); ok, why = self.check(); self.assertFalse(ok); self.assertIn("not valid JSON", why)
        self.receipt.write_text("[1,2]", encoding="utf-8"); ok, why = self.check(); self.assertFalse(ok); self.assertIn("not a JSON object", why)

    def test_9_extra_rules(self):
        self.write(result="pass"); ok, why = self.check(); self.assertFalse(ok)                 # PASS must be exact
        self.write(); (self.repo / SRC[0]).unlink(); ok, why = self.check(); self.assertFalse(ok); self.assertIn("missing from the capstone", why)
        ok, why = agent.verify_receipt(self.receipt, REQ, [], SCENE, self.repo); self.assertFalse(ok)   # profile must name sources
        ok, why = agent.verify_receipt(self.receipt, REQ, SRC, None, self.repo); self.assertFalse(ok)  # profile must name the scene

    def test_10_required_sources_come_from_profile_not_receipt(self):
        feats = json.loads((HERE.parent / "profiles" / "course" / "features.json").read_text(encoding="utf-8"))
        for f in feats["features"]: f.setdefault("prerequisites", [])
        agent.FEAT = feats; agent.REPO = self.repo
        f = next(x for x in feats["features"] if x["id"] == REQ)
        self.assertEqual(sorted(SRC), agent.required_generated_sources(f))
        self.assertEqual(SCENE, f["externalScene"])
        (self.repo / SRC[1]).unlink()   # component not generated yet -> placeholder that can never be covered
        self.assertTrue(any("<no generated file yet>" in s for s in agent.required_generated_sources(f)))


if __name__ == "__main__":
    r = unittest.main(exit=False, verbosity=2).result
    print(f"SUMMARY tests={r.testsRun} failures={len(r.failures)} errors={len(r.errors)}")
    sys.exit(0 if r.wasSuccessful() else 1)
