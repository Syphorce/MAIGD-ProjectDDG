using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif
using DeathDebt.Experimental.CourseKit.Hazards;
using S = DeathDebt.Experimental.HazardLabReactionController.State;

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 S03 — H15 Crumblewalk in the real CharacterLab (Hazard Solo). Each test builds a runtime H15 package (a
    /// permanent transit pad, the H15 Solo fixture as the package root, the Crumblewalk as its hazard piece, hosted by a
    /// <see cref="CourseHazardLabHost"/> selection), selects it through the lab's own switch sequence and drives the REAL player
    /// (motor teleport + gravity + CharacterController collisions). Nothing is saved.
    /// Proves: contact crack with exact warning length; Absent = no collider and no solid visual (a ray falls through); the player
    /// falls to the catch deck; restore deferred while the capsule is in the volume and completed only after it leaves (never
    /// inside the capsule); Restoring aborted by an entering player; Lab TRIGGER / PAUSE / STEP; CourseReset defers an occupied
    /// tile and reports it, the session activation counter keeps increasing; disarm leaves no Absent tile and is inert;
    /// deselect mid-crumble leaks nothing; no impacts and no Health change from H15.
    /// Budget: each test ≤ 60 s, fixture ≤ 240 s (absent time shortened to its 1.5 s lower bound for speed).
    /// </summary>
    [Category("LEP003_S03_H15")]
    public class CrumblewalkTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        static readonly Vector3 SoloOrigin = new Vector3(0f, 0f, 24f);   // LAB.SOLO.Origin (design 04 §4.2)

        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        MovementFeelProfile v2;
        CourseHazardLabHost host;
        CourseCrumblewalk crumble;
        CourseCrumblewalkSoloFixture fixture;
        int impacts0;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V2Path);
#else
            Assert.Ignore("Editor only.");
#endif
            Assert.IsNotNull(v2, "Movement_V2 asset (Gate 1)");
            lab = UnityEngine.Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "CharacterLab Hazard Lab");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            Assert.IsTrue(r.Ready, "ragdoll built");
            lab.traceToConsole = false;
            actor = lab.motor.GetComponent<CourseActor>();
            Assert.IsNotNull(actor, "player CourseActor");
            yield return Frames(3);
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Fixed(int n) { for (int i = 0; i < n; i++) yield return new WaitForFixedUpdate(); }
        static IEnumerator Seconds(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        static IEnumerator Until(Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        static IEnumerator UntilFixed(Func<bool> cond, int maxSteps, string what)
        {
            int i = 0;
            while (!cond() && i < maxSteps) { yield return new WaitForFixedUpdate(); i++; }
            Assert.IsTrue(cond(), "not within " + maxSteps + " fixed steps: " + what);
        }

        int TotalImpacts()
        {
            int n = 0;
            foreach (CourseImpactTier tier in Enum.GetValues(typeof(CourseImpactTier))) n += actor.ImpactCount(tier);
            return n;
        }

        void MakePackage()
        {
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);   // permanent transit pad (bay entry pad stand-in)
            pad.name = "H15Test_TransitPad";
            pad.transform.position = new Vector3(0f, -0.5f, 16f);
            pad.transform.localScale = new Vector3(4f, 1f, 4f);
            var safe = new GameObject("H15Test_SafeAnchor").transform;
            safe.position = new Vector3(0f, 0f, 16f);

            var go = new GameObject("H15Test_Package");
            go.SetActive(false);
            var fx = new GameObject("H15_SoloFixture");
            fx.transform.SetParent(go.transform, false);
            fx.transform.position = SoloOrigin;
            fixture = fx.AddComponent<CourseCrumblewalkSoloFixture>();
            fixture.BuildFixtureGeometry();
            crumble = fixture.Crumblewalk;
            Assert.IsNotNull(crumble, "fixture built its Crumblewalk");
            crumble.absentTime = 1.5f;          // lower bound, keeps the batch short
            crumble.actor = actor;
            fx.SetActive(false);                // package root: active only while selected

            host = go.AddComponent<CourseHazardLabHost>();
            host.selectionId = "H15_Crumblewalk_Solo_TEST";
            host.mode = LabMode.HazardSolo;
            host.label = host.selectionId;
            host.packageRoots = new[] { fx };
            host.hazardRoots = new[] { crumble.transform };
            host.safeAnchor = safe;
            host.startAnchor = fixture.StartAnchor;
            host.observerAnchor = fixture.ObserverAnchor;
            host.target = actor;
            host.movementProfile = v2;
            go.SetActive(true);
        }

        IEnumerator SelectAndArm()
        {
            MakePackage();
            yield return Frames(2);
            Assert.IsTrue(lab.Select(host, "test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation\n" + lab.LastIsolationReport);
            Assert.AreSame(v2, lab.motor.feel, "Movement_V2 while selected");
            Assert.IsFalse(crumble.PieceActive, "Hazard Solo: H15 waits for the panel On");
            for (int i = 0; i < crumble.TileCount; i++) Assert.IsTrue(crumble.IsColliderOn(i) && crumble.GetState(i) == CrumbleTileState.Intact, "tile " + i + " Intact");
            impacts0 = TotalImpacts();
            host.SetLabArmed(true);
            yield return Fixed(2);
            Assert.IsTrue(crumble.PieceActive, "armed");
        }

        Vector3 Feet { get { return lab.motor.transform.position; } }

        IEnumerator StandOnTileAndDropIntoPit(int tile)
        {
            var top = crumble.GetTileTop(tile);
            lab.motor.Teleport(top + Vector3.up * 0.02f, 0f);
            yield return UntilFixed(() => crumble.GetState(tile) == CrumbleTileState.Cracking, 10, "contact cracks tile " + tile);
            Assert.AreEqual(CrumbleCause.Contact, crumble.GetLastCause(tile));
            int crackedAt = crumble.HazardStep;
            Debug.Log("[H15 test] tile " + tile + " contact by=" + crumble.GetLastContactBy(tile) + " queryMissedController=" + crumble.QueryMissedController);
            StringAssert.EndsWith("(capsule)", crumble.GetLastContactBy(tile),
                "ISSUE-LEP003-03: the crack came from the analytic CharacterController capsule, not only from ragdoll bones");
            Assert.IsTrue(crumble.IsColliderOn(tile), "Cracking is solid");
            yield return UntilFixed(() => crumble.GetState(tile) == CrumbleTileState.Absent, 80, "Absent after Cracking");
            Assert.AreEqual(crumble.GetCrackSteps(tile), crumble.HazardStep - crackedAt, "the warning lasted exactly its fixed steps (never shortened)");
            Assert.IsFalse(crumble.IsColliderOn(tile), "Absent: collider OFF");
            Assert.IsFalse(crumble.IsVisualSolid(tile), "Absent: no solid visual");
            RaycastHit hit;
            Assert.IsTrue(Physics.Raycast(top + new Vector3(0.8f, 3f, 0f), Vector3.down, out hit, 10f, ~0, QueryTriggerInteraction.Ignore), "ray hits something");
            Assert.Less(hit.point.y, -0.9f, "no ghost collider: the ray passes the Absent tile and hits the catch deck (" + hit.collider.name + ")");
            yield return Until(() => Feet.y < -0.9f && lab.motor.IsGrounded, 3f, "player fell through onto the catch deck");
        }

        void AssertNoImpactOrDamage(string ctx)
        {
            Assert.AreEqual(impacts0, TotalImpacts(), ctx + ": H15 emits no course impact");
            Assert.AreEqual(lab.health.Max, lab.health.Current, ctx + ": no Health change");
            Assert.AreEqual(S.Controlled, r.Current, ctx + ": no knockdown");
            Assert.AreEqual(0, crumble.GhostViolations, ctx + ": collider / visual / state always agreed");
        }

        // ------------------------------------------------------------------------------------------------

        [UnityTest]
        public IEnumerator H15_01_Contact_CracksForExactWarning_ThenAbsent_NoGhostCollider_PlayerFalls()
        {
            yield return Load();
            yield return SelectAndArm();
            yield return StandOnTileAndDropIntoPit(0);
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(1), "the other tile is untouched");
            Assert.AreEqual(1, crumble.LabCycleIndex);
            AssertNoImpactOrDamage("fell through S0");
        }

        [UnityTest]
        public IEnumerator H15_02_RestoreWaitsWhilePlayerBelow_RestoresAfterLeaving_NeverInsideCapsule()
        {
            yield return Load();
            yield return SelectAndArm();
            yield return StandOnTileAndDropIntoPit(0);
            // Absent 1.5 s elapses with the capsule standing in the hole (head 1 m above the deck top): restore must wait
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Blocked, 100, "restore deferred while occupied");
            Assert.IsFalse(crumble.IsColliderOn(0), "Blocked: collider OFF");
            StringAssert.Contains(actor.name, crumble.GetOccupant(0), "the occupant is the player");
            Debug.Log("[H15 test] H15_02 restore blocked by=" + crumble.GetOccupant(0) + " capsuleDetections=" + crumble.CapsuleDetections +
                      " queryDetections=" + crumble.QueryDetections + " queryMissedController=" + crumble.QueryMissedController);
            StringAssert.EndsWith("(capsule)", crumble.GetOccupant(0),
                "ISSUE-LEP003-03: the block is attributed to the player's CharacterController capsule (anti-embedding must not rely on bones)");
            yield return Seconds(1f);
            StringAssert.EndsWith("(capsule)", crumble.GetOccupant(0), "re-checks while waiting are still capsule-attributed");
            Assert.AreEqual(CrumbleTileState.Blocked, crumble.GetState(0), "still waiting 1 s later");
            Assert.IsFalse(crumble.IsColliderOn(0));
            lab.motor.Teleport(host.startAnchor.position, 0f);
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Intact, 60, "restored after the player left");
            Assert.IsTrue(crumble.IsColliderOn(0), "collider back");
            var cc = lab.motor.GetComponent<CharacterController>();
            var tileCol = crumble.GetTileCollider(0);
            Vector3 dir; float dist;
            Assert.IsFalse(Physics.ComputePenetration(cc, cc.transform.position, cc.transform.rotation,
                                                      tileCol, tileCol.transform.position, tileCol.transform.rotation, out dir, out dist),
                           "the restored tile does not overlap the player");
            Assert.GreaterOrEqual(crumble.BlockedEvents, 1);
            AssertNoImpactOrDamage("blocked restore");
        }

        [UnityTest]
        public IEnumerator H15_03_LabTrigger_Sequence_Pause_Step()
        {
            yield return Load();
            yield return SelectAndArm();
            Assert.AreEqual(-1, crumble.TileIndexUnderPlayer(), "player at the Solo start, not over a tile");
            crumble.LabTrigger();
            Assert.AreEqual(CrumbleTileState.Cracking, crumble.GetState(0), "TRIGGER: next in sequence = S0");
            Assert.AreEqual(CrumbleCause.Manual, crumble.GetLastCause(0));
            crumble.LabTrigger();
            Assert.AreEqual(CrumbleTileState.Cracking, crumble.GetState(1), "TRIGGER again: S1");
            int ignored = crumble.IgnoredTriggers;
            crumble.LabTrigger();
            Assert.AreEqual(ignored + 1, crumble.IgnoredTriggers, "no Intact tile left: ignored, nothing skipped");

            crumble.LabPaused = true;
            float rem = crumble.LabPhaseRemaining;
            int step = crumble.HazardStep;
            Assert.AreEqual(0.6f, rem, 0.021f, "readout: Cracking 0.6 s remaining");
            yield return Seconds(1f);
            Assert.AreEqual(CrumbleTileState.Cracking, crumble.GetState(0), "paused: frozen");
            Assert.AreEqual(rem, crumble.LabPhaseRemaining, 1e-4f);
            Assert.AreEqual(step, crumble.HazardStep, "hazard clock did not advance while paused");

            crumble.LabStep();
            Assert.AreEqual(CrumbleTileState.Absent, crumble.GetState(0), "STEP → Absent");
            Assert.AreEqual(CrumbleTileState.Absent, crumble.GetState(1));
            Assert.IsFalse(crumble.IsColliderOn(0) || crumble.IsColliderOn(1));
            crumble.LabStep();
            Assert.AreEqual(CrumbleTileState.Restoring, crumble.GetState(0), "STEP → Restoring (volume clear)");
            Assert.IsFalse(crumble.IsColliderOn(0), "Restoring is not solid");
            crumble.LabStep();
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(0), "STEP → Intact");
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(1));
            Assert.IsTrue(crumble.IsColliderOn(0) && crumble.IsColliderOn(1));
            Assert.AreEqual(2, crumble.LabCycleIndex);
            StringAssert.Contains("all Intact", crumble.LabPhase);
            crumble.LabPaused = false;
            AssertNoImpactOrDamage("trigger/step");
        }

        [UnityTest]
        public IEnumerator H15_04_CourseReset_AllIntact_DefersOccupiedTile_ActivationSerialKeepsRising()
        {
            yield return Load();
            yield return SelectAndArm();
            yield return StandOnTileAndDropIntoPit(0);
            crumble.LabTrigger();     // the player is in the pit (not over a tile top): next Intact in sequence = S1
            Assert.AreEqual(CrumbleTileState.Cracking, crumble.GetState(1));
            yield return UntilFixed(() => crumble.GetState(1) == CrumbleTileState.Absent, 40, "S1 Absent");
            long serial = crumble.TotalActivations;
            Assert.AreEqual(2, serial);

            crumble.CourseReset(CourseResetScope.FullRestart);   // a reset that runs BEFORE the player is moved
            Assert.IsTrue(crumble.IsResetDeferred(0), "S0 is over the player: restore deferred");
            Assert.AreEqual(CrumbleTileState.Blocked, crumble.GetState(0));
            Assert.IsFalse(crumble.IsColliderOn(0), "never restored into the player");
            Assert.AreEqual(1, crumble.LastResetDeferred, "reported");
            StringAssert.EndsWith("(capsule)", crumble.GetOccupant(0), "deferral attributed to the player's capsule (ISSUE-LEP003-03)");
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(1), "unoccupied tile Intact at once");
            Assert.IsTrue(crumble.IsColliderOn(1));
            Assert.AreEqual(0, crumble.LabCycleIndex, "cycle 0");
            Assert.AreEqual(0, crumble.HazardStep, "phase clock 0");
            Assert.AreEqual(serial, crumble.TotalActivations, "the session activation serial is not reset");
            yield return Seconds(0.5f);
            Assert.IsTrue(crumble.IsResetDeferred(0), "still deferred while occupied");

            lab.motor.Teleport(host.startAnchor.position, 0f);
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Intact, 5, "deferred tile Intact as soon as clear");
            Assert.IsTrue(crumble.IsColliderOn(0));

            // the lab's own R: player to the Solo start, pieces reset
            crumble.LabTrigger();
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Absent, 40, "S0 Absent again");
            lab.ResetLab("R");
            yield return Frames(3);
            for (int i = 0; i < crumble.TileCount; i++)
            {
                Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(i), "R: tile " + i + " Intact");
                Assert.IsTrue(crumble.IsColliderOn(i));
            }
            Assert.AreEqual(0, crumble.LabCycleIndex);
            Assert.AreEqual(serial + 1, crumble.TotalActivations, "serial only increases");
            AssertNoImpactOrDamage("reset");
        }

        [UnityTest]
        public IEnumerator H15_05_Disarm_LeavesNoAbsentTile_IsInert_RearmRestartsFromPhase0()
        {
            yield return Load();
            yield return SelectAndArm();
            crumble.LabTrigger();
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Absent, 40, "S0 Absent");
            host.SetLabArmed(false);
            Assert.IsFalse(crumble.PieceActive);
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(0), "disarm: no tile left Absent");
            Assert.IsTrue(crumble.IsColliderOn(0));
            StringAssert.Contains("disarmed", crumble.LabPhase);

            lab.motor.Teleport(crumble.GetTileTop(1) + Vector3.up * 0.02f, 0f);
            yield return Seconds(1f);
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(1), "disarmed: inert, standing does not crack");
            Assert.Greater(Feet.y, -0.1f, "still standing on the tile");

            host.SetLabArmed(true);
            Assert.AreEqual(0, crumble.LabCycleIndex, "re-arm: phase 0");
            yield return UntilFixed(() => crumble.GetState(1) == CrumbleTileState.Cracking, 10, "armed again: contact cracks");
            AssertNoImpactOrDamage("disarm");
        }

        [UnityTest]
        public IEnumerator H15_06_DeselectMidCrumble_NoLeak_ReselectAllIntact()
        {
            yield return Load();
            yield return SelectAndArm();
            crumble.LabTrigger();
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Absent, 40, "S0 Absent");
            Assert.IsTrue(lab.Select(null, "test"));
            yield return Until(() => !lab.SelectionBusy, 10f, "back to Existing Lab Tests");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation\n" + lab.LastIsolationReport);
            Assert.IsNull(lab.ActiveSelection);
            Assert.IsFalse(fixture.gameObject.activeInHierarchy, "H15 package geometry removed");
            Assert.IsFalse(host.LabArmed);
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(0), "left Intact (disarm before removal)");

            Assert.IsTrue(lab.Select(host, "test"));
            yield return Until(() => !lab.SelectionBusy, 10f, "reselected");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation\n" + lab.LastIsolationReport);
            host.SetLabArmed(true);
            yield return Fixed(2);
            for (int i = 0; i < crumble.TileCount; i++) Assert.IsTrue(crumble.GetState(i) == CrumbleTileState.Intact && crumble.IsColliderOn(i), "tile " + i);
            Assert.AreEqual(0, crumble.LabCycleIndex);
            Assert.AreEqual(0, crumble.GhostViolations);
        }

        [UnityTest]
        public IEnumerator H15_07_PlayerEntersDuringRestoring_AbortsToBlocked()
        {
            yield return Load();
            yield return SelectAndArm();
            crumble.LabTrigger();
            crumble.LabPaused = true;
            crumble.LabStep();                                   // → Absent
            crumble.LabStep();                                   // → Restoring (clear)
            Assert.AreEqual(CrumbleTileState.Restoring, crumble.GetState(0));
            var top = crumble.GetTileTop(0);
            lab.motor.Teleport(new Vector3(top.x, top.y - fixture.pitDepth, top.z), 0f);   // stand on the catch deck under the hole
            yield return Fixed(2);
            crumble.LabPaused = false;
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Blocked, 3, "Restoring aborts when the volume becomes occupied");
            Debug.Log("[H15 test] H15_07 restore abort by=" + crumble.GetOccupant(0) + " queryMissedController=" + crumble.QueryMissedController);
            StringAssert.EndsWith("(capsule)", crumble.GetOccupant(0), "the abort was caused by the teleported capsule itself (ISSUE-LEP003-03)");
            Assert.IsFalse(crumble.IsColliderOn(0));
            lab.motor.Teleport(host.startAnchor.position, 0f);
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Intact, 60, "restores once clear");
            AssertNoImpactOrDamage("restore abort");
        }

        /// <summary>
        /// ISSUE-LEP003-03 helper: the analytic capsule (from the controller's transform/centre/height/radius) against oriented boxes.
        /// No scene needed. Standing ON a tile is not "inside" it, the contact slab is touched, the capsule's side surface (where no
        /// ragdoll bone sits) is detected to within its radius, and box rotation is honoured.
        /// </summary>
        [Test]
        public void H15_08_CapsuleMath_ControllerCapsuleVsBoxes()
        {
            var go = new GameObject("H15Test_CapsuleProbe");
            try
            {
                go.transform.position = new Vector3(100f, 0f, 100f);
                var cc = go.AddComponent<CharacterController>();
                cc.height = 2f; cc.radius = 0.35f; cc.center = new Vector3(0f, 1.02f, 0f);   // CharacterLab standing capsule
                Vector3 p0, p1; float r;
                CrumbleCapsuleMath.CapsuleOf(cc, out p0, out p1, out r);
                Assert.AreEqual(0.35f, r, 1e-5f);
                Assert.AreEqual(0.37f, p0.y, 1e-4f, "lower sphere centre = feet + 0.02 + radius");
                Assert.AreEqual(1.67f, p1.y, 1e-4f);
                var q = Quaternion.identity;
                var o = go.transform.position;
                float onTile = CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, o + new Vector3(0f, -0.2f, 0f), new Vector3(1f, 0.2f, 1.5f), q);
                Assert.Greater(onTile, r, "a capsule standing on a tile top is not inside the tile");
                float slab = CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, o + new Vector3(0f, 0.125f, 0f), new Vector3(1f, 0.175f, 1.5f), q);
                Assert.LessOrEqual(slab, r, "the 0.30 m contact slab above the top touches the standing capsule");
                float side = CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, o + new Vector3(0.32f, 1f, 0f), new Vector3(0.01f, 0.1f, 0.1f), q);
                Assert.LessOrEqual(side, r, "the capsule's side surface (0.31 m from the axis) is detected");
                float clear = CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, o + new Vector3(0.40f, 1f, 0f), new Vector3(0.01f, 0.1f, 0.1f), q);
                Assert.Greater(clear, r, "0.39 m from the axis is outside");
                var half = new Vector3(0.5f, 0.5f, 0.5f);
                Assert.Greater(CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, o + new Vector3(1f, 1f, 0f), half, q), r, "axis-aligned box face 0.5 m away: clear");
                Assert.LessOrEqual(CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, o + new Vector3(1f, 1f, 0f), half, Quaternion.Euler(0f, 45f, 0f)), r,
                    "the same box yawed 45° puts a corner 0.29 m from the axis: hit (rotation honoured)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static bool Overlaps(Collider a, Collider b)
        {
            Vector3 dir; float dist;
            return Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out dir, out dist);
        }

        /// <summary>Every physical collider of the player except the CharacterController = the ragdoll bone colliders.</summary>
        Collider[] BodyColliders()
        {
            var all = lab.motor.GetComponentsInChildren<Collider>(true);
            var list = new System.Collections.Generic.List<Collider>();
            foreach (var c in all) if (!(c is CharacterController) && !c.isTrigger) list.Add(c);
            return list.ToArray();
        }

        /// <summary>
        /// QA-H15-05 + S06 safety finding: a knocked-down player lying in the hole under an Absent tile keeps that tile Blocked
        /// while down, and the controller never comes back inside a solid tile.
        /// <para>The lab reaction switches the CharacterController OFF for the whole knockdown and get-up, and the bone colliders
        /// OFF from the start of the get-up. In S06 (before the fix) occupancy saw nothing during the get-up, the tile restored, and
        /// the controller was re-enabled inside it at control return. That was caught here as "S0 solid inside the
        /// CharacterController (step 120)".</para>
        /// Invariants checked on EVERY fixed step while S0 is solid:
        /// (a) no enabled ragdoll collider overlaps it;
        /// (b) the ENABLED controller does not overlap it (the real embed);
        /// (c) while the actor is down, its parked (disabled) controller capsule, i.e. where control will return, does not intersect it
        ///     analytically.
        /// Every H15 transition is logged with the reaction state, root, hips and controller-enabled flag (diagnostics for QA).
        /// </summary>
        [UnityTest]
        public IEnumerator H15_09_RagdollBodyInRestoreVolume_KeepsTileBlocked_NeverSolidInsideAnyRagdollCollider()
        {
            yield return Load();
            yield return SelectAndArm();
            crumble.absentTime = 2.0f;      // the restore falls due while the body is still down (lab knockdown ≈ 2 s + get-up)
            var cc = lab.motor.GetComponent<CharacterController>();
            Action<int, CrumbleTileState, float> diag = (tile, phase, next) =>
                Debug.Log("[H15 test] H15_09 S" + tile + " → " + phase + " reaction=" + r.Current + " ccEnabled=" + cc.enabled +
                          " root=" + lab.motor.transform.position.ToString("F2") + " body=" + actor.Position.ToString("F2") +
                          " occupant=" + crumble.GetOccupant(tile));
            crumble.CueRaised += diag;
            yield return StandOnTileAndDropIntoPit(0);
            var pos = lab.motor.transform.position;
            var push = Vector3.back;         // world −Z = toward the pit's south wall
            actor.ApplyImpact(new CourseImpact
            {
                tier = CourseImpactTier.Medium, source = "H15 test ragdoll in pit",
                sourcePosition = pos - push * 1.5f + Vector3.up, contactPoint = pos + Vector3.up, direction = push, speed = 4f
            });
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdolled in the pit under S0");
            Debug.Log("[H15 test] H15_09 knocked down: root=" + lab.motor.transform.position.ToString("F2") + " ccEnabled=" + cc.enabled);

            var tileCol = crumble.GetTileCollider(0);
            Vector3 tileCentre = tileCol.transform.TransformPoint(tileCol.center), tileHalf = 0.5f * tileCol.size;
            var parts = BodyColliders();
            Assert.Greater(parts.Length, 0, "ragdoll colliders found");
            bool sawBlockedWhileDown = false, sawRecovering = false;
            string downBy = "", downPhase = "";
            int solidSteps = 0, steps = 0;
            float t0 = Time.time;
            while (Time.time - t0 < 10f)
            {
                yield return new WaitForFixedUpdate();
                steps++;
                bool down = r.Current != S.Controlled;
                if (r.Current == S.Recovering) sawRecovering = true;
                if (down && crumble.GetState(0) == CrumbleTileState.Blocked && !sawBlockedWhileDown)
                {
                    sawBlockedWhileDown = true;
                    downBy = crumble.GetOccupant(0);
                    downPhase = r.Current.ToString();
                }
                if (crumble.IsColliderOn(0))
                {
                    solidSteps++;
                    foreach (var c in parts)
                    {
                        if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                        Assert.IsFalse(Overlaps(c, tileCol), "S0 solid inside ragdoll collider " + c.name + " (reaction " + r.Current + ", step " + steps + ")");
                    }
                    if (cc.enabled) Assert.IsFalse(Overlaps(cc, tileCol), "S0 solid inside the ENABLED CharacterController (reaction " + r.Current + ", step " + steps + ")");
                    if (down)
                    {
                        Vector3 p0, p1; float rad;
                        CrumbleCapsuleMath.CapsuleOf(cc, out p0, out p1, out rad);
                        Assert.Greater(CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, tileCentre, tileHalf, tileCol.transform.rotation), rad,
                            "S0 solid where the parked controller will be re-enabled (reaction " + r.Current + ", ccEnabled " + cc.enabled + ", step " + steps + ")");
                    }
                }
                if (!down && sawBlockedWhileDown) break;
            }
            crumble.CueRaised -= diag;
            Debug.Log("[H15 test] H15_09 restore blocked while down by=" + downBy + " (reaction " + downPhase + ") capsuleDetections=" + crumble.CapsuleDetections +
                      " downActorDetections=" + crumble.DownActorDetections + " queryDetections=" + crumble.QueryDetections +
                      " queryMissedController=" + crumble.QueryMissedController + " solidSteps=" + solidSteps + "/" + steps +
                      " sawRecovering=" + sawRecovering + " finalReaction=" + r.Current + " root=" + lab.motor.transform.position.ToString("F2"));
            Assert.IsTrue(sawBlockedWhileDown, "the restore fell due while the player was down in the volume and was deferred (Blocked)");
            StringAssert.Contains(actor.name, downBy, "attributed to the player: parked capsule / down body / a ragdoll bone via the query");
            Assert.Greater(crumble.DownActorDetections + crumble.QueryDetections, 0, "a down-actor path (parked capsule, body or bone) did the blocking");

            // control has returned: if the player still stands under the hole, the tile is still waiting (now on the enabled capsule)
            if (S0VolumeHasCapsule(cc)) Assert.AreNotEqual(CrumbleTileState.Intact, crumble.GetState(0), "back in control under the hole: S0 still waiting");
            // leaving the pit lets the tile restore, never inside the player or any of its colliders
            lab.motor.Teleport(host.startAnchor.position, 0f);
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Intact, 60, "restores once the player has left");
            foreach (var c in parts)
                if (c != null && c.enabled && c.gameObject.activeInHierarchy) Assert.IsFalse(Overlaps(c, tileCol), "restored S0 overlaps " + c.name);
            Assert.IsFalse(Overlaps(cc, tileCol), "restored S0 overlaps the controller");
            Assert.AreEqual(0, crumble.GhostViolations);
        }

        bool S0VolumeHasCapsule(CharacterController cc)
        {
            Vector3 c, h; Quaternion q;
            if (!crumble.GetRestoreVolume(0, out c, out h, out q) || !cc.enabled) return false;
            Vector3 p0, p1; float rad;
            CrumbleCapsuleMath.CapsuleOf(cc, out p0, out p1, out rad);
            return CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, c, h, q) <= rad;
        }

        /// <summary>QA S03 major 4: the IHazardLabTunable rows: ids, labels, units, bounds = the Inspector ranges; set clamps and refuses NaN/∞.</summary>
        [Test]
        public void H15_10_TuningRows_BoundsAndValidation()
        {
            var go = new GameObject("H15Test_Tuning");
            go.transform.position = new Vector3(500f, -500f, 500f);   // generated tiles far from any scene content; destroyed in the same frame
            try
            {
                var cw = go.AddComponent<CourseCrumblewalk>();
                cw.logTransitions = false;
                IHazardLabTunable tun = cw;
                Assert.AreEqual(cw.LabHazardName, tun.LabHazardName);
                var rows = tun.LabTuningRows;
                Assert.AreEqual(7, rows.Count);
                Func<string, LabTuningRow> find = id =>
                {
                    foreach (var row in rows) if (row.id == id) return row;
                    Assert.Fail("missing row " + id);
                    return null;
                };
                var expected = new[]
                {
                    new object[] { "H15.P03.crackTime", 0.4f, 1.2f }, new object[] { "H15.P04.absentTime", 1.5f, 6f },
                    new object[] { "H15.P05.restoreTime", 0.3f, 1.5f }, new object[] { "H15.P08.blockedRecheck", 0.02f, 0.5f },
                    new object[] { "H15.P09.triggerMode", 0f, 2f }, new object[] { "H15.P10.contactDelay", 0f, 1f },
                    new object[] { "H15.P13.sequenceInterval", 0.6f, 10f },
                };
                foreach (var e in expected)
                {
                    var row = find((string)e[0]);
                    Assert.AreEqual((float)e[1], row.min, 1e-6f, row.id + " min");
                    Assert.AreEqual((float)e[2], row.max, 1e-6f, row.id + " max");
                    Assert.Greater(row.step, 0f, row.id + " step");
                    Assert.IsFalse(string.IsNullOrEmpty(row.label), row.id + " label");
                    Assert.IsFalse(string.IsNullOrEmpty(row.applies), row.id + " applies");
                    Assert.IsNotNull(row.get, row.id + " get");
                    Assert.IsNotNull(row.set, row.id + " set");
                    Assert.IsTrue(row.temp, row.id + " TEMP");
                    if (row.options == null) Assert.AreEqual("s", row.unit, row.id + " unit");
                }

                var crack = find("H15.P03.crackTime");
                crack.set(0.8f);
                Assert.AreEqual(0.8f, cw.crackTime, 1e-6f, "in range: written");
                crack.set(99f);
                Assert.AreEqual(1.2f, crack.get(), 1e-6f, "above max: clamped");
                crack.set(0.1f);
                Assert.AreEqual(0.4f, crack.get(), 1e-6f, "below min: clamped");
                crack.set(float.NaN);
                Assert.AreEqual(0.4f, crack.get(), 1e-6f, "NaN refused: old value kept");
                StringAssert.Contains("next phase boundary", crack.applies);

                var mode = find("H15.P09.triggerMode");
                Assert.AreEqual(3, mode.options.Length);
                mode.set(1.6f);
                Assert.AreEqual(CourseCrumblewalk.TriggerMode.ManualOnly, cw.triggerMode, "rounded to option 2");
                mode.set(-5f);
                Assert.AreEqual(CourseCrumblewalk.TriggerMode.Contact, cw.triggerMode, "clamped to option 0");
                mode.set(float.PositiveInfinity);
                Assert.AreEqual(CourseCrumblewalk.TriggerMode.Contact, cw.triggerMode, "∞ refused");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
