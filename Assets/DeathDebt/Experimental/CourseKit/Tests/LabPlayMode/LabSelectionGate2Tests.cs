using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 Gate 2 regression coverage (HCD Gate 2 condition 4, design 04 §3, ADR 05 Phase 1, B-1/B-4/B-5).
    /// Runs in the real CharacterLab scene with runtime-built test packages (a permanent transit pad, an inactive package root with
    /// a floor and a start anchor, optionally an externally owned CourseRun). Nothing is saved. Course impacts are applied through
    /// the real CourseActor → CourseRagdollBridge → lab reaction path. Every switch is checked for leaks: isolation report PASS,
    /// Controlled with no pending impact, full Health, no live hazards, input enabled, the ragdoll's rigidbody count back at its
    /// baseline with every body kinematic (stale ragdoll components), the right movement profile and anchor.
    /// </summary>
    [Category("LEP003_G2")]
    public class LabSelectionGate2Tests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";

        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        MovementFeelProfile v2;
        int bodies0;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V2Path);
#else
            Assert.Ignore("Editor only.");
#endif
            Assert.IsNotNull(v2, "Movement_V2 asset (Gate 1)");
            lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "CharacterLab Hazard Lab");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            Assert.IsTrue(r.Ready, "ragdoll built");
            lab.traceToConsole = false;
            actor = lab.motor.GetComponent<CourseActor>();
            Assert.IsNotNull(actor, "player CourseActor");
            yield return Frames(3);
            bodies0 = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
            Assert.Greater(bodies0, 0, "ragdoll rigidbodies under the player before the test");
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Seconds(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        IEnumerator Until(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        CourseHazardLabHost MakePackage(string id, LabMode mode, bool withRun, float x = 0f)
        {
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "G2Test_TransitPad_" + id;
            pad.transform.position = new Vector3(x, -0.5f, 16f);
            pad.transform.localScale = new Vector3(4f, 1f, 4f);
            var safe = new GameObject("G2Test_SafeAnchor_" + id).transform;
            safe.position = new Vector3(x, 0f, 16f);

            var go = new GameObject("G2Test_Package_" + id);
            go.SetActive(false);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "G2Test_Floor_" + id;
            floor.transform.SetParent(go.transform, false);
            floor.transform.position = new Vector3(x, -0.5f, 27f);
            floor.transform.localScale = new Vector3(8f, 1f, 18f);
            floor.SetActive(false);
            var start = new GameObject("G2Test_Start_" + id).transform;
            start.SetParent(go.transform, false);
            start.position = new Vector3(x, 0f, 24f);

            var host = go.AddComponent<CourseHazardLabHost>();
            host.selectionId = id;
            host.mode = mode;
            host.label = id;
            host.packageRoots = new[] { floor };
            host.safeAnchor = safe;
            host.startAnchor = start;
            host.target = actor;
            host.movementProfile = v2;
            host.defeatAutoResetSeconds = 1.5f;
            if (withRun)
            {
                var runGo = new GameObject("G2Test_Run_" + id);
                runGo.SetActive(false);
                runGo.transform.SetParent(go.transform, false);
                var run = runGo.AddComponent<CourseRun>();
                run.ruleset = actor.ruleset;
                run.actor = actor;
                run.health = lab.health;
                run.input = lab.input;
                run.restart = lab.restart;
                run.pause = Object.FindFirstObjectByType<PauseController>();
                run.pieceRoots = new[] { floor.transform };
                host.run = run;
            }
            go.SetActive(true);   // host Awake (run handed to the lab before its first Start), OnEnable (registers)
            return host;
        }

        IEnumerator Select(IHazardLabSelectable s)
        {
            Assert.IsTrue(lab.Select(s, "test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
        }

        IEnumerator AssertClean(string ctx, IHazardLabSelectable expected)
        {
            Assert.IsTrue(lab.LastIsolationPassed, ctx + ": isolation report\n" + lab.LastIsolationReport);
            Assert.AreSame(expected, lab.ActiveSelection, ctx + ": active selection");
            Assert.AreEqual(S.Controlled, r.Current, ctx + ": reaction");
            Assert.IsFalse(r.HasPendingImpact, ctx + ": pending impact");
            Assert.AreEqual(lab.health.Max, lab.health.Current, ctx + ": Health refilled");
            Assert.IsFalse(lab.health.IsDefeated, ctx + ": not defeated");
            Assert.AreEqual(0, lab.registry.ActiveHazards.Count, ctx + ": live hazards");
            Assert.IsTrue(lab.motor.InputEnabled, ctx + ": input");
            Assert.IsFalse(actor.MovementLocked, ctx + ": course movement lock");
            Assert.AreSame(expected != null ? v2 : lab.BaselineFeel, lab.motor.feel, ctx + ": movement profile");
            // stale ragdoll components: the count must be back at the pre-test value with every body kinematic
            int seenZero = 0, bodies = -1;
            float t = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t < 3f)
            {
                bodies = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
                if (bodies == 0) seenZero++;
                if (bodies == bodies0) break;
                yield return null;
            }
            // ISSUE-LEP003-02 (HZL14 signature "body count 0"): every 0-count frame is recorded in the result XML, pass or fail.
            TestContext.WriteLine($"[LEP003 body-count] {ctx}: final={bodies} baseline={bodies0} zeroCountFrames={seenZero}");
            if (seenZero > 0) Debug.LogWarning($"[LEP003 body-count] {ctx}: {seenZero} frame(s) with 0 rigidbodies under the player (HZL14 signature) before recovery");
            Assert.AreEqual(bodies0, bodies, ctx + ": ragdoll rigidbodies (frames with 0 bodies seen: " + seenZero + ")");
            int dynamic = 0;
            foreach (var p in r.Ragdoll.Parts) if (p.body != null && !p.body.isKinematic) dynamic++;
            Assert.AreEqual(0, dynamic, ctx + ": ragdoll bodies still simulated");
        }

        void CourseHit(CourseImpactTier tier, CourseHitKey key = default(CourseHitKey))
        {
            var fwd = lab.motor.transform.forward;
            actor.ApplyImpact(new CourseImpact
            {
                tier = tier, source = "LEP003 G2 test", hitKey = key,
                sourcePosition = lab.motor.transform.position + fwd * 1.5f + Vector3.up,
                contactPoint = lab.motor.transform.position + Vector3.up, direction = -fwd, speed = 6f
            });
        }

        void SetHealth(int hp)
        {
            int cut = lab.health.Current - hp;
            if (cut > 0) lab.health.ApplyPenaltyDamage(cut, "LEP003 G2 test setup",
                new DeathDebt.Core.Health.PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = false });
        }

        float DistanceXZ(Transform a) { var d = lab.motor.transform.position - a.position; d.y = 0f; return d.magnitude; }

        // ------------------------------------------------------------------------------------------------

        [UnityTest]
        public IEnumerator G2_01_SelectAndBack_V2OnlyInExperiment_RunExternallyOwned_NoLeaks()
        {
            yield return Load();
            var feel0 = lab.motor.feel;
            var spawn = lab.restart.spawnPoint;
            var pkg = MakePackage("G2T_A", LabMode.ModuleSolo, true);
            yield return Frames(2);
            Assert.IsTrue(HazardLabController.Selectables().Contains(pkg), "registered as a selection");
            Assert.IsTrue(lab.ExperimentsTabVisible, "EXPERIMENTS tab visible with a selection registered");

            yield return Select(pkg);
            yield return AssertClean("into package", pkg);
            Assert.AreSame(v2, lab.motor.feel, "Movement_V2 while selected (B-1)");
            Assert.Less(DistanceXZ(pkg.startAnchor), 0.06f, "at the package start");
            Assert.IsTrue(pkg.packageRoots[0].activeInHierarchy, "package geometry on");
            Assert.IsTrue(pkg.run.ExternallyOwned && pkg.run.Armed, "run externally owned and armed (B-4)");
            Assert.AreSame(spawn, lab.restart.spawnPoint, "the run never took the lab spawn point");

            yield return Select(null);
            yield return AssertClean("back to Existing Lab Tests", null);
            Assert.AreSame(feel0, lab.motor.feel, "scene profile restored for Existing Lab Tests");
            Assert.Less(DistanceXZ(spawn), 0.06f, "back at the lab spawn");
            Assert.IsFalse(pkg.packageRoots[0].activeInHierarchy, "package geometry off");
            Assert.IsFalse(pkg.run.Armed || pkg.run.isActiveAndEnabled, "run disarmed and inactive");
        }

        [UnityTest]
        public IEnumerator G2_02_SwitchDuringRagdoll_NoStaleRagdollHealthOrHazards()
        {
            yield return Load();
            var pkg = MakePackage("G2T_B", LabMode.HazardSolo, false);
            yield return Frames(2);
            Assert.IsNotNull(lab.Fire(), "lab Fire in Existing Lab Tests");
            yield return Until(() => r.Current == S.Ragdolled, 4f, "ragdolled by a lab shot");
            Assert.Less(lab.health.Current, lab.health.Max);
            yield return Select(pkg);
            yield return AssertClean("switch during ragdoll", pkg);
        }

        [UnityTest]
        public IEnumerator G2_03_SwitchDuringGetUp_NoStaleRagdoll()
        {
            yield return Load();
            var pkg = MakePackage("G2T_C", LabMode.HazardSolo, false);
            yield return Frames(2);
            lab.Fire();
            yield return Until(() => r.Current == S.Recovering, 10f, "getting up");
            yield return Select(pkg);
            yield return AssertClean("switch during get-up", pkg);
        }

        [UnityTest]
        public IEnumerator G2_04_SwitchDuringDeath_NoStaleDeathState()
        {
            yield return Load();
            var pkg = MakePackage("G2T_D", LabMode.HazardSolo, false);
            yield return Frames(2);
            lab.SetPreset(HazardLabProfile.HitPreset.Lethal);
            lab.Fire();
            yield return Until(() => r.Current == S.Dead, 5f, "Dead from a lethal lab shot");
            Assert.IsTrue(lab.health.IsDefeated);
            yield return Select(pkg);
            yield return AssertClean("switch during death", pkg);
            lab.SetPreset(HazardLabProfile.HitPreset.Protected);
        }

        [UnityTest]
        public IEnumerator G2_05_ResetDuringSelection_StaysSelected_ReturnsToStart_RunRearmed()
        {
            yield return Load();
            var pkg = MakePackage("G2T_E", LabMode.ModuleSolo, true);
            yield return Frames(2);
            yield return Select(pkg);
            lab.motor.Teleport(pkg.startAnchor.position + new Vector3(1.5f, 0f, 3f), 0f);
            CourseHit(CourseImpactTier.Medium);
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdolled by a course hit");
            lab.ResetLab("R");
            yield return Frames(3);
            Assert.AreSame(pkg, lab.ActiveSelection, "R keeps the selection");
            Assert.Less(DistanceXZ(pkg.startAnchor), 0.06f, "R returns to the package start (not the lab spawn)");
            Assert.AreEqual(lab.health.Max, lab.health.Current, "R refills Health");
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.IsTrue(pkg.run.Armed && !pkg.run.HasResult && pkg.run.FallCount == 0, "run re-armed fresh");
            yield return Select(null);
            yield return AssertClean("leave after reset", null);
        }

        [UnityTest]
        public IEnumerator G2_06_Solo_LethalCourseHit_StaysDeadUntilManualReset()
        {
            yield return Load();
            var pkg = MakePackage("G2T_F", LabMode.HazardSolo, false);
            yield return Frames(2);
            yield return Select(pkg);
            SetHealth(5);
            CourseHit(CourseImpactTier.Medium);
            yield return Until(() => r.Current == S.Dead, 3f, "Dead after a lethal course hit (B-5)");
            Assert.IsTrue(lab.health.IsDefeated);
            Assert.AreEqual(1, lab.DefeatsInSelection);
            yield return Seconds(5f);
            Assert.AreEqual(S.Dead, r.Current, "still Dead 5 s later: no get-up at 0 HP (A-PF-17 gap closed)");
            Assert.IsFalse(lab.motor.InputEnabled, "no control while dead");
            Assert.IsFalse(lab.AutoResetPending, "Solo never auto-resets");
            lab.ResetLab("R");
            yield return Frames(3);
            Assert.AreSame(pkg, lab.ActiveSelection);
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.AreEqual(lab.health.Max, lab.health.Current);
            Assert.IsTrue(lab.motor.InputEnabled, "control back after Reset");
            Assert.Less(DistanceXZ(pkg.startAnchor), 0.06f);
        }

        [UnityTest]
        public IEnumerator G2_07_Composition_LethalCourseHit_ShowsDefeat_ThenAutoResets()
        {
            yield return Load();
            var pkg = MakePackage("G2T_G", LabMode.Composition, true);
            yield return Frames(2);
            yield return Select(pkg);
            SetHealth(5);
            CourseHit(CourseImpactTier.Medium);
            yield return Until(() => r.Current == S.Dead, 3f, "Dead (defeat visible)");
            Assert.IsTrue(lab.AutoResetPending, "auto-reset scheduled");
            Assert.That(lab.AutoResetRemaining, Is.InRange(0.5f, 1.5f));
            yield return Until(() => r.Current == S.Controlled && lab.health.Current == lab.health.Max, 5f, "automatic reset (B-5 Composition)");
            Assert.AreEqual(1, lab.AutoResets);
            Assert.AreSame(pkg, lab.ActiveSelection);
            Assert.Less(DistanceXZ(pkg.startAnchor), 0.06f);
            Assert.IsTrue(lab.motor.InputEnabled);
        }

        [UnityTest]
        public IEnumerator G2_08_KeyedCourseHits_OncePerActivation_UnkeyedUnchanged()
        {
            yield return Load();
            var pkg = MakePackage("G2T_H", LabMode.HazardSolo, false);
            yield return Frames(2);
            yield return Select(pkg);
            int hp0 = lab.health.Current;
            var k1 = CourseHitKey.For(4242, 0, 1);
            CourseHit(CourseImpactTier.Medium, k1);
            CourseHit(CourseImpactTier.Medium, k1);     // same activation (Stay / seam / second collider)
            CourseHit(CourseImpactTier.Medium, k1);
            Assert.AreEqual(2, actor.DuplicateHitsIgnored, "two duplicates ignored");
            int dmg1 = hp0 - lab.health.Current;
            Assert.Greater(dmg1, 0, "first keyed hit damaged");
            lab.ResetLab("R");
            yield return Frames(3);
            CourseHit(CourseImpactTier.Medium, CourseHitKey.For(4242, 0, 2));   // next activation
            Assert.AreEqual(dmg1, lab.health.Max - lab.health.Current, "next activation damages once more");
            CourseHit(CourseImpactTier.Medium, k1);     // stale activation after reset
            Assert.AreEqual(3, actor.DuplicateHitsIgnored, "stale activation is a duplicate");
            Assert.AreEqual(dmg1, lab.health.Max - lab.health.Current, "no extra damage");
            // un-keyed: unchanged pre-Phase-1 path (the second one is a rehit on the downed body, 0 damage)
            lab.ResetLab("R");
            yield return Frames(3);
            int dup = actor.DuplicateHitsIgnored;
            int hpU = lab.health.Current;
            CourseHit(CourseImpactTier.Medium);
            Assert.Less(lab.health.Current, hpU, "un-keyed hit still has its effect (QA G2 D5: positive assert)");
            CourseHit(CourseImpactTier.Medium);
            Assert.AreEqual(dup, actor.DuplicateHitsIgnored, "un-keyed impacts never touch the ledger");
        }

        [UnityTest]
        public IEnumerator G2_09_LabImmune_IgnoresCourseHits_OnlyWhileSelected()
        {
            yield return Load();
            var pkg = MakePackage("G2T_I", LabMode.HazardSolo, false);
            yield return Frames(2);
            // Existing Lab Tests: Immune does not change the course penalty path (unchanged pre-LEP-003 behaviour)
            lab.SetPreset(HazardLabProfile.HitPreset.Immune);
            int hp0 = lab.health.Current;
            CourseHit(CourseImpactTier.Medium);
            Assert.Less(lab.health.Current, hp0, "Existing Lab Tests: course penalty path unchanged");
            lab.ResetLab("R");
            yield return Frames(3);
            yield return Select(pkg);
            Assert.IsTrue(actor.LabImmune, "Immune applied to the selected package");
            CourseHit(CourseImpactTier.Medium);
            CourseHit(CourseImpactTier.Light);
            Assert.AreEqual(lab.health.Max, lab.health.Current, "no damage while the lab is Immune");
            Assert.AreEqual(2, actor.LabImmuneIgnored);
            Assert.AreEqual(S.Controlled, r.Current, "no knockdown while Immune");
            lab.SetPreset(HazardLabProfile.HitPreset.Protected);
            Assert.IsFalse(actor.LabImmune, "preset change re-applies the policy");
            yield return Select(null);
            Assert.IsFalse(actor.LabImmune, "cleared on deselect");
        }

        [UnityTest]
        public IEnumerator G2_10_LabFire_OnlyInExistingLabTests()
        {
            yield return Load();
            var pkg = MakePackage("G2T_J", LabMode.HazardSolo, false);
            yield return Frames(2);
            yield return Select(pkg);
            int fired = lab.Fired;
            Assert.IsNull(lab.Fire(), "Fire refused while an experiment is selected");
            Assert.IsNull(lab.FireVolley(), "volley refused");
            Assert.AreEqual(fired, lab.Fired);
            yield return Select(null);
            Assert.IsNotNull(lab.Fire(), "Fire works again in Existing Lab Tests");
        }

        [UnityTest]
        public IEnumerator G2_11_SwitchBetweenPackages_OnlyTargetEnabled_DuringRagdoll()
        {
            yield return Load();
            var a = MakePackage("G2T_K", LabMode.ModuleSolo, true, -6f);
            var b = MakePackage("G2T_L", LabMode.Composition, true, 6f);
            yield return Frames(2);
            yield return Select(a);
            CourseHit(CourseImpactTier.Medium);
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdolled in A");
            yield return Select(b);
            yield return AssertClean("A → B during ragdoll", b);
            Assert.IsFalse(a.IsSelected || a.packageRoots[0].activeInHierarchy || a.run.Armed, "A fully removed");
            Assert.IsTrue(b.IsSelected && b.packageRoots[0].activeInHierarchy && b.run.Armed, "B enabled");
            Assert.IsTrue(b.LabArmed, "Composition arms its hazards on selection");
            yield return Select(null);
            yield return AssertClean("B → Existing Lab Tests", null);
        }

        // ---- QA G2 D5 coverage (added after the independent Gate 2 review) ----

        CourseRagdollBridge Bridge() { var b = actor.GetComponent<CourseRagdollBridge>(); Assert.IsNotNull(b, "player ragdoll bridge"); return b; }

        [UnityTest]
        public IEnumerator G2_12_SwitchAway_FromB5Dead_InsidePackage_FlagsFollowSelection()
        {
            yield return Load();
            var a = MakePackage("G2T_M", LabMode.HazardSolo, false, -6f);
            var b = MakePackage("G2T_N", LabMode.HazardSolo, false, 6f);
            yield return Frames(2);
            var bridge = Bridge();
            Assert.IsFalse(bridge.LethalHitEndsInDead, "B-5 flag off in Existing Lab Tests");
            yield return Select(a);
            Assert.IsTrue(bridge.LethalHitEndsInDead, "B-5 flag on while a package is selected");
            SetHealth(5);
            CourseHit(CourseImpactTier.Medium);
            yield return Until(() => r.Current == S.Dead, 3f, "B-5 Dead inside package A");
            Assert.IsFalse(lab.motor.InputEnabled);
            yield return Select(b);
            yield return AssertClean("A (B-5 Dead) → B", b);
            Assert.IsTrue(bridge.LethalHitEndsInDead, "flag stays on for the new package");
            yield return Select(null);
            yield return AssertClean("B → Existing Lab Tests", null);
            Assert.IsFalse(bridge.LethalHitEndsInDead, "B-5 flag cleared on deselect");
            Assert.IsFalse(actor.LabImmune);
        }

        [UnityTest]
        public IEnumerator G2_13_Composition_DefeatPending_Deselect_NoLateAutoReset()
        {
            yield return Load();
            var pkg = MakePackage("G2T_O", LabMode.Composition, true);
            yield return Frames(2);
            yield return Select(pkg);
            SetHealth(5);
            CourseHit(CourseImpactTier.Medium);
            yield return Until(() => r.Current == S.Dead, 3f, "Composition defeat");
            Assert.IsTrue(lab.AutoResetPending, "auto-reset scheduled");
            yield return Select(null);
            yield return AssertClean("deselect with a pending auto-reset", null);
            Assert.IsFalse(lab.AutoResetPending, "pending auto-reset cancelled by the switch");
            int resets = lab.AutoResets;
            var spawn = lab.restart.spawnPoint;
            yield return Seconds(pkg.defeatAutoResetSeconds + 1f);
            Assert.AreEqual(resets, lab.AutoResets, "no auto-reset after deselect");
            Assert.IsNull(lab.ActiveSelection);
            Assert.Less(DistanceXZ(spawn), 0.06f, "still at the lab spawn (no late teleport into the package)");
        }

        [UnityTest]
        public IEnumerator G2_14_LabDisable_WhileSelected_ClearsLabFlags_RestoresProfile()
        {
            yield return Load();
            var feel0 = lab.motor.feel;
            var pkg = MakePackage("G2T_P", LabMode.HazardSolo, false);
            yield return Frames(2);
            var bridge = Bridge();
            yield return Select(pkg);
            lab.SetPreset(HazardLabProfile.HitPreset.Immune);
            Assert.IsTrue(actor.LabImmune && bridge.LethalHitEndsInDead, "lab-only flags set while selected");
            lab.enabled = false;
            yield return Frames(2);
            Assert.IsFalse(bridge.LethalHitEndsInDead, "B-5 flag cleared on lab disable");
            Assert.IsFalse(actor.LabImmune, "Lab Immune cleared on lab disable");
            Assert.IsFalse(pkg.IsSelected || pkg.packageRoots[0].activeInHierarchy, "package removed on lab disable");
            Assert.AreSame(feel0, lab.motor.feel, "scene movement profile restored on lab disable");
            Assert.IsFalse(lab.SelectionBusy);
            lab.enabled = true;
            yield return Frames(3);
            lab.SetPreset(HazardLabProfile.HitPreset.Protected);
            Assert.IsNull(lab.ActiveSelection);
            Assert.IsTrue(lab.LabFireEnabled, "Fire available again after re-enable");
        }

        [UnityTest]
        public IEnumerator G2_15_FailedIsolation_FallsBackOnce_KeepsFailingReport_BusyRefused()
        {
            yield return Load();
            var feel0 = lab.motor.feel;
            var spawn = lab.restart.spawnPoint;
            var good = MakePackage("G2T_Q", LabMode.HazardSolo, false, 6f);
            var bad = MakePackage("G2T_R", LabMode.ModuleSolo, false, -6f);
            // a package root whose parent stays inactive: it can never be active while selected → I1 FAIL (deterministic)
            var hiddenParent = new GameObject("G2Test_InactiveParent");
            hiddenParent.SetActive(false);
            var stuck = new GameObject("G2Test_UnreachableRoot");
            stuck.transform.SetParent(hiddenParent.transform, false);
            bad.packageRoots = new[] { bad.packageRoots[0], stuck };
            yield return Frames(2);
            int failures = lab.SelectionFailures;
            Assert.IsTrue(lab.Select(bad, "test"), "accepted at S0");
            Assert.IsTrue(lab.SelectionBusy);
            Assert.IsFalse(lab.Select(good, "test"), "a second switch is refused while one runs");
            StringAssert.Contains("busy", lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 15f, "switch + fallback finished");
            Assert.AreEqual(failures + 1, lab.SelectionFailures, "one failed selection, no second failure from the fallback");
            Assert.IsNull(lab.ActiveSelection, "fell back to Existing Lab Tests");
            Assert.IsFalse(lab.LastIsolationPassed, "the panel shows the failure");
            StringAssert.Contains("FAIL I1 G2T_R", lab.LastIsolationReport, "the failing check is kept in the panel report");
            StringAssert.Contains("Fallback to Existing Lab Tests (PASS)", lab.LastIsolationReport);
            Assert.IsFalse(bad.IsSelected || bad.packageRoots[0].activeInHierarchy, "failed package removed");
            Assert.AreSame(feel0, lab.motor.feel);
            Assert.Less(DistanceXZ(spawn), 0.06f);
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.IsTrue(lab.LabFireEnabled, "busy released, Fire available");
            yield return Select(good);
            yield return AssertClean("a good package after a fallback", good);
            yield return Select(null);
            Object.Destroy(hiddenParent);
        }

        [UnityTest]
        public IEnumerator G2_16_SwitchDuringGetUp_FromInsidePackage()
        {
            yield return Load();
            var a = MakePackage("G2T_S", LabMode.ModuleSolo, true, -6f);
            var b = MakePackage("G2T_T", LabMode.HazardSolo, false, 6f);
            yield return Frames(2);
            yield return Select(a);
            CourseHit(CourseImpactTier.Medium);
            yield return Until(() => r.Current == S.Recovering, 10f, "getting up inside package A");
            yield return Select(b);
            yield return AssertClean("A (get-up) → B", b);
            Assert.IsFalse(a.IsSelected || a.run.Armed || a.packageRoots[0].activeInHierarchy, "A fully removed");
            yield return Select(null);
            yield return AssertClean("B → Existing Lab Tests", null);
        }

        [UnityTest]
        public IEnumerator G2_17_SelectedPackageDisabled_ReturnsToExistingLabTests()
        {
            yield return Load();
            var pkg = MakePackage("G2T_U", LabMode.HazardSolo, false);
            yield return Frames(2);
            yield return Select(pkg);
            Assert.IsFalse(lab.LabFireEnabled);
            pkg.gameObject.SetActive(false);   // the package disappears on its own (not through Select)
            yield return Until(() => lab.ActiveSelection == null && !lab.SelectionBusy, 10f, "stale selection recovered");
            yield return AssertClean("package disabled while selected", null);
            Assert.IsTrue(lab.LabFireEnabled, "Fire available again");
            Assert.IsFalse(Bridge().LethalHitEndsInDead);
        }

        [UnityTest]
        public IEnumerator G2_18_SwitchWhileMoving_NoRevivedVelocityAfterTheTeleport()
        {
            // S03 finding (EXP-02 E02_11 I7 drift 0.156 m): a profile change + teleport let the motor re-seed its planar velocity
            // from the pre-teleport controller velocity. The player is moving (Light push) when the switch is requested.
            yield return Load();
            var spawn = lab.restart.spawnPoint;
            var pkg = MakePackage("G2T_V", LabMode.ModuleSolo, true);
            yield return Frames(2);
            yield return Select(pkg);
            lab.motor.Teleport(pkg.startAnchor.position + new Vector3(0f, 0f, 2f), 0f);
            yield return Frames(2);
            CourseHit(CourseImpactTier.Light);                       // push: the controller is moving
            yield return Frames(3);
            Assert.Greater(lab.motor.GetComponent<CharacterController>().velocity.magnitude, 0.5f, "moving when the switch starts");
            yield return Select(null);
            yield return AssertClean("switch while moving → Existing Lab Tests", null);
            Vector3 p0 = lab.motor.transform.position;
            yield return Seconds(1f);
            Vector3 d = lab.motor.transform.position - p0; d.y = 0f;
            Assert.Less(d.magnitude, 0.02f, "no drift after the switch (revived velocity)");
            Assert.Less(DistanceXZ(spawn), 0.06f, "still at the lab spawn 1 s later");
            yield return Select(pkg);
            yield return AssertClean("and back into the package", pkg);
        }
    }
}
