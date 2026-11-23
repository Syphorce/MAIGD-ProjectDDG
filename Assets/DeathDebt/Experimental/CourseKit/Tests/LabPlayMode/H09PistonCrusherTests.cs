using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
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
    /// TNC-LEP-003 S03 H09 Piston Crusher — shared CharacterLab rig: loads the real scene, builds a runtime Hazard-Solo package
    /// (transit pad, inactive package root with a floor and one H09 gate, CourseHazardLabHost selection with Movement_V2),
    /// selects it, and offers capsule-vs-head overlap monitoring. Nothing is saved.
    /// Gate world placement: centre (X, 0, 28), +Z = travel; the floor spans z 18…36; the package start anchor is (X, 0, 24).
    /// </summary>
    public sealed class H09LabRig
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        public const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        public const float GateZ = 28f;

        public HazardLabController lab;
        public HazardLabReactionController r;
        public CourseActor actor;
        public CharacterController cc;
        public MovementFeelProfile v2;
        public CourseHazardLabHost host;
        public H09PistonCrusher piece;
        public float x;
        public int overlapFrames;
        public float maxOutsideLane;
        readonly Collider[] buf = new Collider[32];

        public IEnumerator Load()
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
            cc = lab.motor.GetComponent<CharacterController>();
            Assert.IsNotNull(actor, "player CourseActor");
            Assert.IsNotNull(cc, "player CharacterController");
            for (int i = 0; i < 3; i++) yield return null;
        }

        /// <summary>Builds and selects the package (Hazard Solo: the gate stays disarmed until <see cref="Arm"/>).</summary>
        public IEnumerator Build(string id, H09PistonCrusher.Variant variant, System.Action<H09PistonCrusher> configure = null, float atX = 0f, float startZ = 24f)
        {
            x = atX;
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "H09Test_TransitPad_" + id;
            pad.transform.position = new Vector3(x, -0.5f, 16f);
            pad.transform.localScale = new Vector3(4f, 1f, 4f);
            var safe = new GameObject("H09Test_SafeAnchor_" + id).transform;
            safe.position = new Vector3(x, 0f, 16f);

            var go = new GameObject("H09Test_Package_" + id);
            go.SetActive(false);
            var root = new GameObject("H09Test_Root_" + id);
            root.transform.SetParent(go.transform, false);
            root.SetActive(false);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "H09Test_Floor_" + id;
            floor.transform.SetParent(root.transform, false);
            floor.transform.position = new Vector3(x, -0.5f, 27f);
            floor.transform.localScale = new Vector3(8f, 1f, 18f);
            var gate = new GameObject("H09Test_Gate_" + id);
            gate.transform.SetParent(root.transform, false);
            gate.transform.position = new Vector3(x, 0f, GateZ);
            piece = gate.AddComponent<H09PistonCrusher>();       // Awake waits until the package is enabled
            piece.variant = variant;
            piece.pieceId = "H09-T-" + id;
            piece.logLevel = H09PistonCrusher.LogLevel.Hits;
            configure?.Invoke(piece);
            var start = new GameObject("H09Test_Start_" + id).transform;
            start.SetParent(go.transform, false);
            start.position = new Vector3(x, 0f, startZ);   // the lab's own selection sequence (S9) teleports the player here

            host = go.AddComponent<CourseHazardLabHost>();
            host.selectionId = id;
            host.mode = LabMode.HazardSolo;
            host.label = id;
            host.packageRoots = new[] { root };
            host.hazardRoots = new[] { gate.transform };
            host.safeAnchor = safe;
            host.startAnchor = start;
            host.target = actor;
            host.movementProfile = v2;
            go.SetActive(true);
            yield return null;
            yield return null;
            Assert.IsTrue(lab.Select(host, "H09 test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation report\n" + lab.LastIsolationReport);
            Assert.AreSame(v2, lab.motor.feel, "Movement_V2 while selected (B-1)");
            Assert.AreEqual(PistonPhase.Off, piece.Phase, "Hazard Solo: disarmed until armed");
            for (int i = 0; i < piece.PistonCount; i++) Assert.LessOrEqual(piece.PistonOffset(i), 0f, "parked retracted");
        }

        public void Arm(bool on) { host.SetLabArmed(on); }

        public Vector3 GateCentre { get { return new Vector3(x, 0f, GateZ); } }

        public static IEnumerator Until(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        /// <summary>Waits (game time) while sampling the safety invariants every frame.</summary>
        public IEnumerator Watch(float seconds, System.Func<bool> stopWhen = null)
        {
            float t = Time.time;
            while (Time.time - t < seconds && (stopWhen == null || !stopWhen()))
            {
                Sample();
                yield return null;
            }
            Sample();
        }

        public IEnumerator WatchUntil(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) { Sample(); yield return null; }
            Sample();
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        /// <summary>Overlap of the ENABLED player capsule with any H09 head (never allowed) and lateral escape from the lane.</summary>
        public void Sample()
        {
            if (cc != null && cc.enabled && piece != null)
            {
                Vector3 c = cc.transform.TransformPoint(cc.center);
                float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
                int n = Physics.OverlapCapsuleNonAlloc(c + Vector3.up * half, c - Vector3.up * half, cc.radius, buf, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                    for (int k = 0; k < piece.PistonCount; k++)
                        if (buf[i] == piece.HeadCollider(k)) overlapFrames++;
                float dz = Mathf.Abs(lab.motor.transform.position.z - GateZ);
                if (dz < piece.gateLength * 0.5f)
                {
                    maxOutsideLane = Mathf.Max(maxOutsideLane, Mathf.Abs(lab.motor.transform.position.x - x) - piece.laneWidth * 0.5f);
                    // Traversal evidence: the capsule centre was inside the gate footprint while LOW (crouch 1.2 or slide 0.9).
                    if (cc.height <= 1.2f + 1e-3f)
                    {
                        lowUnderGateFrames++;
                        if (piece.variant == H09PistonCrusher.Variant.Ceiling)
                            minUndersideWhileLowUnder = Mathf.Min(minUndersideWhileLowUnder, piece.CeilingUnderside);
                    }
                }
            }
        }

        /// <summary>Frames sampled with the player's capsule centre inside the gate footprint while crouched or sliding.</summary>
        public int lowUnderGateFrames;
        /// <summary>Lowest ceiling underside sampled while the player's capsule centre was in the footprint at crouch/slide height.</summary>
        public float minUndersideWhileLowUnder = float.PositiveInfinity;

        /// <summary>
        /// Number of (head, body collider) pairs that penetrate deeper than <paramref name="minDepth"/>: every enabled, non-trigger
        /// collider under the player except the CharacterController (i.e. the ragdoll parts), tested exactly with
        /// Physics.ComputePenetration against each H09 head. The 2 cm default ignores PhysX resting-contact overlap (contact offset
        /// 0.01 m) of a body lying against a parked face; a head driven into a body would exceed it within one 0.069 m step.
        /// </summary>
        public int HeadBodyPenetrations(float minDepth = 0.02f)
        {
            int pen = 0;
            foreach (var c in lab.motor.GetComponentsInChildren<Collider>(false))
            {
                if (c == null || !c.enabled || c.isTrigger || c is CharacterController) continue;
                var mc = c as MeshCollider;
                if (!(c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (mc != null && mc.convex))) continue;
                for (int k = 0; k < piece.PistonCount; k++)
                {
                    var h = piece.HeadCollider(k);
                    Vector3 dir; float dist;
                    if (h != null && Physics.ComputePenetration(h, h.transform.position, h.transform.rotation,
                                                                c, c.transform.position, c.transform.rotation, out dir, out dist)
                        && dist > minDepth) pen++;
                }
            }
            return pen;
        }

        /// <summary>
        /// Teleports the player with the motor's own API (the lab's pattern: no extra SyncTransforms), lets two frames run, then
        /// asserts the transform arrived and logs a DIAG warning if the controller, motor or input is not enabled.
        /// </summary>
        public IEnumerator Place(Vector3 feet)
        {
            lab.motor.Teleport(feet, 0f);
            yield return null;
            yield return null;
            Vector3 d = lab.motor.transform.position - feet;
            d.y = 0f;
            Assert.Less(d.magnitude, 0.1f, "teleported to " + feet + " (transform now " + lab.motor.transform.position + ")");
            // Diagnostic, non-fatal: the hazard must be safe either way (it tests the capsule from the transform).
            if (!cc.enabled || !lab.motor.enabled || !lab.motor.InputEnabled)
                Debug.LogWarning("[H09 test DIAG] after Teleport to " + feet + ": controller enabled=" + cc.enabled + ", motor enabled=" +
                                 lab.motor.enabled + ", input enabled=" + lab.motor.InputEnabled + ", bounds.center=" + cc.bounds.center.ToString("F3"));
        }

        public int MediumDamage
        {
            get { return (actor.ruleset != null ? actor.ruleset.impact : ImpactTierRules.Default).Sanitized().mediumDamage; }
        }

        public void Cleanup()
        {
            if (lab != null && lab.ActiveSelection != null) lab.Select(null, "H09 test end");
        }
    }

    /// <summary>
    /// TNC-LEP-003 S03 H09 — Hazard Solo in the real CharacterLab (B-6, B-9, N10, design 04 §2.2 / §3.1). No input devices:
    /// the player is placed with the motor's Teleport and stands still in the piston path.
    /// </summary>
    [Category("LEP003_S03_H09")]
    public class H09PistonCrusherTests
    {
        H09LabRig rig;

        [SetUp] public void SetUpRig() { rig = new H09LabRig(); }

        [UnityTest]
        public IEnumerator H09_01_Ceiling_StandingPlayer_HaltsAboveTheHead_OneMediumHit_NoOverlap()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_A", H09PistonCrusher.Variant.Ceiling);
            var p = rig.piece;
            yield return rig.Place(rig.GateCentre);
            int hp0 = rig.lab.health.Current;
            rig.Arm(true);
            yield return rig.WatchUntil(() => p.Halts >= 1, 4f, "the ceiling halts on the standing capsule");
            Assert.AreEqual(PistonObstruction.Actor, p.PistonHaltCause(0));
            StringAssert.Contains("(capsule)", p.PistonHaltBy(0), "halted by the player's movement capsule, not a ragdoll bone (QA S03 minor 3)");
            StringAssert.Contains("(capsule)", p.LastHaltBy);
            Assert.GreaterOrEqual(p.CeilingUnderside, 2.02f + p.probeSkin - 1e-3f, "halted ABOVE the 2.02 m capsule top + probe skin");
            Assert.Less(p.CeilingUnderside, 2.02f + p.probeSkin + 0.08f, "…and within one step of it (it really was coming down)");
            Assert.AreEqual(1, p.HitsIssued);
            Assert.AreEqual(1, p.HitsAccepted);
            Assert.AreEqual(1, rig.actor.RagdollsStarted, "Medium → ragdoll (B-6)");
            Assert.AreEqual(rig.MediumDamage, hp0 - rig.lab.health.Current, "exactly one Medium deduction");
            yield return rig.Watch(1.5f);
            Assert.AreEqual(1, p.HitsAccepted, "never a second effect in the same cycle");
            Assert.AreEqual(0, rig.overlapFrames, "the head never overlapped the enabled capsule");
            Assert.AreEqual(0, p.EntrapmentGuardTrips);
            rig.Cleanup();
        }

        [UnityTest]
        public IEnumerator H09_02_Jaws_CentredPlayer_HaltShort_OneDeductionPerGate()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_B", H09PistonCrusher.Variant.OpposingJaws);
            var p = rig.piece;
            yield return rig.Place(rig.GateCentre);
            int hp0 = rig.lab.health.Current;
            rig.Arm(true);
            yield return rig.WatchUntil(() => p.Halts >= 1, 4f, "a jaw halts on the capsule");
            Assert.GreaterOrEqual(p.JawGap, 2f * 0.35f + p.probeSkin, "a halted jaw stops > probe skin from the 0.35 m capsule");
            StringAssert.Contains("(capsule)", p.PistonHaltBy(0), "the first jaw halted on the player's movement capsule (QA S03 minor 3)");
            yield return rig.Watch(2.0f);       // the rest of Advance + Dwell + Retract (the next Advance would hold open while down anyway)
            Assert.AreEqual(1, p.HitsAccepted, "both jaws of one closing = one effect (PerGate)");
            Assert.AreEqual(rig.MediumDamage, hp0 - rig.lab.health.Current, "one Medium deduction for the gate");
            Assert.AreEqual(0, rig.overlapFrames);
            Assert.LessOrEqual(rig.maxOutsideLane, 0.01f, "never pushed through the jaws/housing");
            rig.Cleanup();
        }

        /// <summary>N10: standing in the path through three cycles (Light: push only) → exactly one effect per cycle, 0 HP, no overlap, no ejection.</summary>
        [UnityTest]
        public IEnumerator H09_03_StandingInPathThreeCycles_Light_OneEffectPerCycle_NoOverlap_NoEjection()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_C", H09PistonCrusher.Variant.OpposingJaws, q => q.severity = H09PistonCrusher.Severity.Light);
            var p = rig.piece;
            rig.Arm(true);
            for (int cycle = 0; cycle < 3; cycle++)
            {
                yield return rig.WatchUntil(() => p.Phase == PistonPhase.Warning && p.CycleIndex == cycle, 6f, "Warning of cycle " + cycle);
                yield return rig.Place(rig.GateCentre);  // back into the path before every Advance
                yield return rig.WatchUntil(() => p.HitsIssued >= cycle + 1, 3f, "hit in cycle " + cycle);
                Assert.AreEqual(S.Controlled, rig.r.Current, "Light never ragdolls");
            }
            Assert.AreEqual(3, p.HitsAccepted, "one effect per cycle");
            Assert.AreEqual(3, p.HitsIssued, "and only one impact sent per cycle");
            Assert.AreEqual(0, rig.actor.DamageDealt, "Light = 0 HP (B-6)");
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            Assert.AreEqual(0, rig.overlapFrames, "never squeezed");
            Assert.LessOrEqual(rig.maxOutsideLane, 0.01f, "never ejected sideways through a jaw");
            Assert.Greater(rig.lab.motor.transform.position.y, -0.1f, "never pushed through the floor");
            rig.Cleanup();
        }

        [UnityTest]
        public IEnumerator H09_04_DisarmMidAdvance_ParksRetracted_NoMotion_RearmRestartsAtPhaseZero()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_D", H09PistonCrusher.Variant.Ceiling);
            var p = rig.piece;
            rig.Arm(true);
            yield return H09LabRig.Until(() => p.Phase == PistonPhase.Advance && p.PistonOffset(0) > 0.3f, 3f, "mid-Advance");
            long act0 = p.Activation;
            rig.Arm(false);
            Assert.AreEqual(PistonPhase.Off, p.Phase);
            Assert.AreEqual("Off", p.LabPhase);
            Assert.LessOrEqual(p.PistonOffset(0), 0f, "disarm parks the head retracted (moved away from the lane)");
            float y0 = p.HeadCollider(0).transform.position.y;
            yield return new WaitForSeconds(1.0f);
            Assert.AreEqual(y0, p.HeadCollider(0).transform.position.y, 1e-5f, "no motion while disarmed");
            Assert.AreEqual(PistonPhase.Off, p.Phase);
            rig.Arm(true);
            Assert.AreEqual(PistonPhase.Warning, p.Phase, "arm restarts from phase 0");
            Assert.AreEqual(0, p.LabCycleIndex);
            Assert.Greater(p.Activation, act0, "the activation counter only increases (B-3 key freshness)");
            Assert.IsFalse(p.LabPaused);
            p.LabStep();
            Assert.IsTrue(p.LabPaused, "STEP pauses first (panel contract, QA S03 minor 4)");
            Assert.AreEqual(PistonPhase.Advance, p.Phase, "…and then walks to the next phase boundary");
            rig.Cleanup();
        }

        [UnityTest]
        public IEnumerator H09_05_ResetReplaysTheSameSchedule_ActivationKeepsIncreasing()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_E", H09PistonCrusher.Variant.OpposingJaws, q => { q.idleJitterMaxSeconds = 0.4f; q.seed = 4242; });
            var p = rig.piece;
            rig.Arm(true);
            p.LabPaused = true;
            var first = new List<string>();
            for (int i = 0; i < 16; i++) { p.LabStep(); first.Add(p.LabCycleIndex + ":" + p.LabPhase + ":" + p.LabPhaseRemaining.ToString("F2")); }
            long act0 = p.Activation;
            rig.lab.ResetLab("R");                  // host.OnLabReset → CourseReset(FullRestart) + re-arm
            yield return null;
            Assert.AreEqual(0, p.LabCycleIndex, "reset → cycle 0");
            Assert.AreEqual(PistonPhase.Warning, p.Phase, "reset → phase 0");
            Assert.AreEqual(4242, p.LabSeed, "same seed");
            p.LabPaused = true;
            var second = new List<string>();
            for (int i = 0; i < 16; i++) { p.LabStep(); second.Add(p.LabCycleIndex + ":" + p.LabPhase + ":" + p.LabPhaseRemaining.ToString("F2")); }
            CollectionAssert.AreEqual(first, second, "deterministic schedule after reset (incl. seeded idle jitter)");
            Assert.Greater(p.Activation, act0, "activations are never reused after a reset");
            rig.Cleanup();
        }

        [UnityTest]
        public IEnumerator H09_06_PauseFreezes_StepWalksThePhaseBoundaries_TriggerRunsOneCycle()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_F", H09PistonCrusher.Variant.Ceiling);
            var p = rig.piece;
            p.LabStep();
            Assert.AreEqual(PistonPhase.Off, p.Phase, "STEP while disarmed is refused (nothing scheduled; use TRIGGER)");
            Assert.IsFalse(p.LabPaused, "a refused STEP does not pause");
            // Solo TRIGGER while disarmed: exactly one cycle, then Off again
            p.LabTrigger();
            Assert.AreEqual(PistonPhase.Warning, p.Phase);
            Assert.IsTrue(p.ManualOneShotActive);
            yield return H09LabRig.Until(() => p.Phase == PistonPhase.Advance && p.PistonOffset(0) > 0.2f, 3f, "manual Advance");
            p.LabPaused = true;
            float off = p.PistonOffset(0);
            yield return new WaitForSeconds(0.5f);
            Assert.AreEqual(off, p.PistonOffset(0), 1e-6f, "paused: no motion");
            Assert.AreEqual(PistonPhase.Advance, p.Phase);
            p.LabTrigger();
            Assert.AreEqual(PistonPhase.Advance, p.Phase, "TRIGGER refused mid-cycle");
            p.LabStep();
            Assert.AreEqual(PistonPhase.Dwell, p.Phase);
            Assert.AreEqual(p.ceilingStroke, p.PistonOffset(0), 1e-4f, "full stroke (nothing in the way)");
            Assert.AreEqual(p.ceilingDwellUnderside, p.CeilingUnderside, 1e-4f, "lowest underside = the crouch/slide clearance");
            p.LabStep();
            Assert.AreEqual(PistonPhase.Retract, p.Phase);
            p.LabStep();
            Assert.AreEqual(PistonPhase.Off, p.Phase, "the manual one-shot ends Off (gate not armed)");
            Assert.LessOrEqual(p.PistonOffset(0), 1e-4f);
            Assert.AreEqual(0, p.HitsIssued);
            rig.Cleanup();
        }

        /// <summary>
        /// QA S03 major 1 (QA-H09-08): the hold-open for a DOWN actor. The player is knocked down inside the jaw lane by a direct,
        /// un-keyed course hit (not an H09 impact). A manual cycle then runs while the body is down: no extension, no H09 impact,
        /// no head ever penetrates a ragdoll collider. After recovery (player moved out of the lane) the next cycle reaches full stroke.
        /// </summary>
        [UnityTest]
        public IEnumerator H09_08_ActorDownInTheJaws_HoldsOpen_NoHeadInTheBody_ResumesAfterRecovery()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_H", H09PistonCrusher.Variant.OpposingJaws, q => q.downWatchMargin = 3f);
            var p = rig.piece;
            yield return rig.Place(rig.GateCentre);
            Vector3 feet = rig.lab.motor.transform.position;
            rig.actor.ApplyImpact(new CourseImpact
            {
                tier = CourseImpactTier.Medium, source = "H09 test knockdown",
                sourcePosition = feet - Vector3.right * 1.0f + Vector3.up, contactPoint = feet + Vector3.up,
                direction = Vector3.right, speed = 3f          // sideways: the body stays in the jaw lane
            });
            yield return H09LabRig.Until(() => rig.actor.IsDown, 3f, "player down (ragdoll)");
            // Capture every safety event AS IT HAPPENS: the per-piston latch (PistonHaltCause) is cleared when the manual cycle
            // parks the heads and goes Off (ParkAll → SnapRest), so it cannot be read after the cycle (S06 run: "But was: None").
            var safety = new List<PistonObstruction>[2] { new List<PistonObstruction>(), new List<PistonObstruction>() };
            System.Action<H09PistonCrusher, int, int, PistonObstruction> onSafety = (piece, piston, cycle, cause) =>
            {
                if (piston >= 0 && piston < 2) safety[piston].Add(cause);
            };
            p.SafetyResolved += onSafety;
            p.LabTrigger();                                   // one manual cycle: Warning 1.0 s → Advance
            yield return H09LabRig.Until(() => p.Phase == PistonPhase.Advance, 2f, "Advance");
            Assert.IsTrue(rig.actor.IsDown, "precondition: the player is still down when the Advance starts");
            float maxOffset = float.NegativeInfinity;
            int penetrations = 0;
            float t0 = Time.time;
            while (p.Phase != PistonPhase.Off && Time.time - t0 < 5f)
            {
                maxOffset = Mathf.Max(maxOffset, Mathf.Max(p.PistonOffset(0), p.PistonOffset(1)));
                penetrations += rig.HeadBodyPenetrations();
                yield return null;
            }
            p.SafetyResolved -= onSafety;
            Assert.AreEqual(PistonPhase.Off, p.Phase, "the manual cycle completed");
            Assert.Greater(p.DownHolds, 0, "hold-open fired (ActorDownNearby)");
            for (int k = 0; k < 2; k++)
            {
                Assert.Greater(safety[k].Count, 0, "piston " + k + " raised a safety event while the actor was down");
                CollectionAssert.AreEqual(new[] { PistonObstruction.ActorDownNearby }, safety[k],
                    "piston " + k + ": the only safety event was the hold-open (no Actor/Body halt, no entrapment guard)");
            }
            Assert.AreEqual("actor down nearby", p.PistonHaltBy(0), "attribution survives the end of the cycle");
            Assert.AreEqual("actor down nearby", p.PistonHaltBy(1));
            Assert.AreEqual(PistonObstruction.None, p.PistonHaltCause(0), "the per-cycle latch is cleared when the cycle parks (expected)");
            Assert.LessOrEqual(maxOffset, 0f, "no extension while the actor is down (heads stay at or behind rest)");
            Assert.AreEqual(0, penetrations, "no head ever entered a ragdoll collider");
            Assert.AreEqual(0, p.HitsIssued, "a downed body is never hit by H09");
            Assert.AreEqual(0, p.Halts);

            yield return H09LabRig.Until(() => rig.r.Current == S.Controlled, 15f, "player recovered (get-up finished)");
            yield return rig.Place(new Vector3(rig.x, 0f, 24f));   // out of the lane
            int holds = p.DownHolds;
            p.LabTrigger();
            yield return H09LabRig.Until(() => p.Phase == PistonPhase.Dwell, 3f, "Dwell after recovery");
            Assert.AreEqual(p.jawStroke, p.PistonOffset(0), 1e-3f, "resumes: full stroke after recovery");
            Assert.AreEqual(p.jawStroke, p.PistonOffset(1), 1e-3f);
            Assert.AreEqual(holds, p.DownHolds, "no further hold once the actor is up");
            Assert.AreEqual(0, p.HitsIssued);
            rig.Cleanup();
        }

        /// <summary>QA S03 major 4: IHazardLabTunable rows: labels, units, bounds, clamping, refusal, and when changes apply.</summary>
        [UnityTest]
        public IEnumerator H09_09_TuningRows_ClampValidateAndApplyAtTheRightTime()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_T", H09PistonCrusher.Variant.Ceiling);
            var p = rig.piece;
            var rows = new Dictionary<string, LabTuningRow>();
            foreach (var row in p.LabTuningRows) rows[row.id] = row;
            foreach (var id in new[] { "H09.P12.severity", "H09.P03.warning", "H09.P04.advance", "H09.P05.dwell", "H09.P06.retract", "H09.P07.idle",
                                       "H09.P09.delay", "H09.B9.ceilingDwellUnderside", "H09.P14.lightPush" })
                Assert.IsTrue(rows.ContainsKey(id), "row " + id);
            foreach (var row in p.LabTuningRows)
            {
                Assert.IsFalse(string.IsNullOrEmpty(row.label) || string.IsNullOrEmpty(row.applies), row.id + " label/applies");
                Assert.Less(row.min, row.max, row.id + " bounds");
                Assert.Greater(row.step, 0f, row.id + " step");
            }
            Assert.AreEqual(new[] { "Medium (TEMP 10 HP, ragdoll)", "Light (push only, 0 HP)" }.Length, rows["H09.P12.severity"].options.Length);

            // severity: index, clamped
            rows["H09.P12.severity"].set(1f);
            Assert.AreEqual(H09PistonCrusher.Severity.Light, p.severity);
            rows["H09.P12.severity"].set(7f);
            Assert.AreEqual(H09PistonCrusher.Severity.Light, p.severity, "clamped to the last option");
            rows["H09.P12.severity"].set(0f);
            Assert.AreEqual(H09PistonCrusher.Severity.Medium, p.severity);
            // timing: clamped, NaN refused
            rows["H09.P03.warning"].set(99f);
            Assert.AreEqual(H09PistonCrusher.WarningMax, p.warningSeconds, 1e-6f);
            rows["H09.P03.warning"].set(float.NaN);
            Assert.AreEqual(H09PistonCrusher.WarningMax, p.warningSeconds, 1e-6f, "NaN keeps the old value");
            rows["H09.P03.warning"].set(1f);
            rows["H09.P14.lightPush"].set(0.5f);
            Assert.AreEqual(H09PistonCrusher.LightPushMin, p.lightPushSpeed, 1e-6f);

            // timing applies at the next phase boundary (STEP pauses first and uses the same rule)
            rig.Arm(true);
            rows["H09.P05.dwell"].set(1.0f);
            p.LabStep();                                            // Warning → Advance
            p.LabStep();                                            // Advance → Dwell
            Assert.AreEqual(PistonPhase.Dwell, p.Phase);
            Assert.AreEqual(1.0f, p.LabPhaseRemaining, 1e-4f, "the edited Dwell length is used from the next phase entry");

            // ceiling underside: clamped, validated, applied only at the next reset with the heads parked
            rows["H09.B9.ceilingDwellUnderside"].set(1.40f);       // below the bound → clamped to 1.58 (passes the check)
            Assert.AreEqual(H09PistonCrusher.CeilingUndersideMin, rows["H09.B9.ceilingDwellUnderside"].get(), 1e-5f, "pending value shown");
            Assert.AreEqual(1.60f, p.ceilingDwellUnderside, 1e-5f, "not applied mid-cycle");
            rig.lab.ResetLab("R");
            yield return null;
            Assert.AreEqual(1.58f, p.ceilingDwellUnderside, 1e-5f, "applied at the reset (player at z 24, rest band free)");
            Assert.AreEqual(1.58f + p.ceilingStroke, p.CeilingUnderside, 1e-3f, "parked at the new rest underside");
            p.probeSkin = 0.1f;                                      // candidate 1.60 − 0.10 = 1.50 ≤ 1.52 crouch sweep → must be refused
            rows["H09.B9.ceilingDwellUnderside"].set(1.60f);
            p.probeSkin = 0.05f;
            Assert.AreEqual(1.58f, rows["H09.B9.ceilingDwellUnderside"].get(), 1e-5f, "a value failing the clearance check is refused");
            rig.Cleanup();
        }

        [UnityTest]
        public IEnumerator H09_07_Jaws_SqueezeDummyOffCentre_HaltsShort_NoImpact_NoOverlap()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_G", H09PistonCrusher.Variant.OpposingJaws);
            var p = rig.piece;
            var dummy = GameObject.CreatePrimitive(PrimitiveType.Capsule);     // radius 0.5 × 0.7 = 0.35, height 2
            dummy.name = "H09Test_SqueezeDummy";
            dummy.transform.position = rig.GateCentre + new Vector3(0.4f, 1.0f, 0f);
            dummy.transform.localScale = new Vector3(0.7f, 1f, 0.7f);
            var body = dummy.AddComponent<Rigidbody>();
            body.isKinematic = true;
            Physics.SyncTransforms();
            rig.Arm(true);
            yield return H09LabRig.Until(() => p.Phase == PistonPhase.Retract, 4f, "through Advance and Dwell");
            Assert.IsTrue(p.PistonHalted(1), "the right jaw halts at the dummy");
            Assert.AreEqual(PistonObstruction.Body, p.PistonHaltCause(1));
            Assert.IsFalse(p.PistonHalted(0), "the left jaw never reaches it (full stroke ends at x = −0.30)");
            Assert.AreEqual(0, p.HitsIssued, "a non-actor body is never 'hit'");
            var dc = dummy.GetComponent<Collider>();
            for (int k = 0; k < 2; k++)
            {
                Vector3 dir; float dist;
                var h = p.HeadCollider(k);
                bool pen = Physics.ComputePenetration(h, h.transform.position, h.transform.rotation, dc, dc.transform.position, dc.transform.rotation, out dir, out dist);
                Assert.IsFalse(pen, "head " + k + " never overlaps the dummy");
            }
            Object.Destroy(dummy);
            rig.Cleanup();
        }
    }

    /// <summary>
    /// TNC-LEP-003 S03 H09 — ceiling crouch/slide gate driven by SIMULATED keyboard input (Input System test devices) against the
    /// real FirstPersonPlayerMotor with Movement_V2. Bindings read from Input/DeathDebtControls.inputactions (Gameplay map):
    /// W = Move up, Left Shift = SprintHold, C (or Left Ctrl) = Crouch. The ceiling is frozen at its lowest (Dwell) pose with LabPaused so the clearance is tested statically.
    /// <para>Focus (Gate 0 finding, Q1): the Editor is driven through the MCP relay and is not the focused application. With the default
    /// Input System settings (backgroundBehavior = ResetAndDisableNonBackgroundDevices, editorInputBehaviorInPlayMode =
    /// PointersAndKeyboardsRespectGameViewFocus) keyboard input can be dropped while the Game view has no focus.
    /// <c>InputTestFixture.Setup</c> installs fresh settings, so they are relaxed here AFTER base.Setup (in memory only, never saved) and
    /// restored in TearDown: the same harness relaxation Gate 0 disclosed for its Play drivers.</para>
    /// <para>Every test asserts real traversal under input: start position, the capsule centre inside the ceiling footprint while LOW
    /// (crouch/slide height), and the end position past the footprint.</para>
    /// </summary>
    [Category("LEP003_S03_H09")]
    public class H09PistonCrusherInputTests : InputTestFixture
    {
        Keyboard keyboard;
        H09LabRig rig;
        InputSettings.BackgroundBehavior savedBackground;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode savedEditorBehavior;
#endif

        public override void Setup()
        {
            base.Setup();
            var st = InputSystem.settings;
            savedBackground = st.backgroundBehavior;
            st.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            savedEditorBehavior = st.editorInputBehaviorInPlayMode;
            st.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
            rig = new H09LabRig();
        }

        public override void TearDown()
        {
            var st = InputSystem.settings;
            if (st != null)
            {
                st.backgroundBehavior = savedBackground;
#if UNITY_EDITOR
                st.editorInputBehaviorInPlayMode = savedEditorBehavior;
#endif
            }
            base.TearDown();
        }

        /// <summary>Device -> action -> motor chain, for failure messages (tells "keys not delivered" from "motor not moving").</summary>
        string InputDiag()
        {
            var inp = rig.lab.input;
            var m = rig.lab.motor;
            return " [diag kb.w=" + keyboard.wKey.isPressed + " kb.shift=" + keyboard.leftShiftKey.isPressed + " kb.c=" + keyboard.cKey.isPressed +
                   " move=" + (inp != null && inp.Move != null ? inp.Move.ReadValue<Vector2>().ToString("F2") : "n/a") +
                   " sprintHold=" + (inp != null && inp.SprintHold != null && inp.SprintHold.IsPressed()) +
                   " crouch=" + (inp != null && inp.Crouch != null && inp.Crouch.IsPressed()) +
                   " mode=" + (inp != null ? inp.CurrentMode.ToString() : "n/a") + " motor.input=" + m.InputEnabled + " grounded=" + m.IsGrounded +
                   " planar=" + m.Motion.planarSpeed.ToString("F2") + " pos=" + m.transform.position.ToString("F2") + " appFocused=" + Application.isFocused +
                   " bg=" + InputSystem.settings.backgroundBehavior + "]";
        }

        /// <summary>Game seconds from now until the player has moved 0.1 m along +Z (logged, so a slow input start is visible).</summary>
        IEnumerator LogFirstMotion(string what)
        {
            float t0 = Time.time, z0 = rig.lab.motor.transform.position.z;
            while (Time.time - t0 < 3f && rig.lab.motor.transform.position.z - z0 < 0.1f) { rig.Sample(); yield return null; }
            Debug.Log("[H09 test] " + what + ": first 0.1 m of motion after " + (Time.time - t0).ToString("F2") + " s" + InputDiag());
        }

        float FootprintEndZ { get { return H09LabRig.GateZ + rig.piece.gateLength * 0.5f + rig.cc.radius; } }

        /// <summary>
        /// Presses ONE key and lets exactly one frame run, then checks the device holds it. Rules learned the hard way:
        /// <list type="bullet">
        /// <item>One key per frame. In a [UnityTest], InputTestFixture.Set forces queueEventOnly (InputTestFixture.cs:579-583) and
        /// builds each event from the not-yet-updated device state, so two Press calls in one frame overwrote each other
        /// (S04a diag: kb.w=False kb.shift=True).</item>
        /// <item>NO manual InputSystem.Update(). The queued event must be processed by the player loop's own input update at the
        /// start of the next frame, i.e. in the SAME update step in which FirstPersonPlayerMotor.Update reads
        /// <c>input.Crouch.WasPressedThisFrame()</c> (motor :520/:568 → coordinator crouchPressed → slide entryInput, coordinator
        /// :197). A manual update from the test coroutine runs after that frame's Update, and the next frame's input update
        /// already ends the "pressed this frame" window, so the motor never saw the crouch EDGE and no slide could start
        /// (S04b: "a slide actually started" 0). Held keys (W, Shift, crouch-held) were unaffected, which is why H09_10/12 passed.</item>
        /// </list>
        /// </summary>
        IEnumerator PressHeld(UnityEngine.InputSystem.Controls.ButtonControl k)
        {
            Press(k);
            yield return null;
            Assert.IsTrue(k.isPressed, k.name + " is held on the test keyboard" + InputDiag());
        }

        IEnumerator ReleaseHeld(UnityEngine.InputSystem.Controls.ButtonControl k)
        {
            Release(k);
            yield return null;
        }

        IEnumerator CeilingFrozenLow(string id, float startZ = 24f)
        {
            yield return rig.Load();
            yield return rig.Build(id, H09PistonCrusher.Variant.Ceiling, null, 0f, startZ);
            var p = rig.piece;
            rig.Arm(true);
            yield return H09LabRig.Until(() => p.Phase == PistonPhase.Dwell, 3f, "Dwell");
            p.LabPaused = true;
            Assert.AreEqual(p.ceilingDwellUnderside, p.CeilingUnderside, 1e-4f, "ceiling at its lowest underside");
        }

        [UnityTest]
        public IEnumerator H09_10_Ceiling_CrouchWalk_PassesUnderTheLoweredCeiling_NoHit()
        {
            yield return CeilingFrozenLow("H09T_I1");
            var p = rig.piece;
            yield return rig.Place(new Vector3(rig.x, 0f, 24f));
            float zStart = rig.lab.motor.transform.position.z;
            Assert.Less(zStart, H09LabRig.GateZ - p.gateLength * 0.5f - rig.cc.radius, "starts in front of the ceiling footprint");
            Press(keyboard.cKey);
            yield return rig.Watch(0.3f);
            Assert.LessOrEqual(rig.cc.height, 1.2f + 1e-3f, "crouched before entering" + InputDiag());
            Press(keyboard.wKey);
            yield return LogFirstMotion("H09_10 crouch-walk");
            yield return rig.WatchUntil(() => rig.lab.motor.transform.position.z > FootprintEndZ + 0.15f, 6f, "crouch-walked through the gate" + InputDiag());
            yield return ReleaseHeld(keyboard.wKey);              // one key per update (same-frame events overwrite each other)
            yield return ReleaseHeld(keyboard.cKey);
            Assert.Greater(rig.lowUnderGateFrames, 0, "traversal: the capsule centre was inside the ceiling footprint while crouched");
            Assert.Greater(rig.lab.motor.transform.position.z - zStart, 5f, "traversal: moved past the whole footprint under input");
            Assert.AreEqual(0, p.HitsIssued, "crouch is never hit");
            Assert.AreEqual(0, p.Halts);
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            Assert.AreEqual(0, rig.overlapFrames);
            rig.Cleanup();
        }

        [UnityTest]
        public IEnumerator H09_11_Ceiling_SprintSlide_PassesUnderTheLoweredCeiling_NoHit()
        {
            // Start 9 m before the gate via the SELECTION's own start anchor (lab S9 teleport, as in H09_10/12 which pass),
            // not via an extra test teleport: the first run's only movement failure followed rig.Place to z = 19.
            yield return CeilingFrozenLow("H09T_I2", 19f);
            var p = rig.piece;
            Assert.Less(Mathf.Abs(rig.lab.motor.transform.position.z - 19f), 0.1f, "selection start anchor at z = 19");
            Assert.IsTrue(rig.cc.enabled && rig.lab.motor.enabled && rig.lab.motor.InputEnabled, "controller, motor and input enabled before the run-up");
            float z0 = rig.lab.motor.transform.position.z;
            // One key per input update: a second Press in the same frame overwrote the first (S04a diag: kb.w=False kb.shift=True).
            yield return PressHeld(keyboard.wKey);
            yield return PressHeld(keyboard.leftShiftKey);
            Assert.IsTrue(keyboard.wKey.isPressed && keyboard.leftShiftKey.isPressed, "W and Shift held together" + InputDiag());
            yield return rig.Watch(0.5f);
            Assert.Greater(rig.lab.motor.transform.position.z - z0, 2.5f, "moved forward in the 0.5 s run-up (sprint ≈ 4 m)" + InputDiag());
            Assert.Greater(rig.lab.motor.Motion.planarSpeed, 5f, "sprinting fast enough to slide (≥ 5 m/s, motor planar speed)" + InputDiag());
            Assert.Less(rig.lab.motor.transform.position.z, H09LabRig.GateZ - p.gateLength * 0.5f - 2f, "slide starts ≥ 2 m before the footprint (posture ease 0.165 s ≈ 1.9 m)");
            yield return PressHeld(keyboard.cKey);               // slide (W and Shift stay held)
            Assert.IsTrue(keyboard.wKey.isPressed && keyboard.leftShiftKey.isPressed, "W and Shift still held when C goes down" + InputDiag());
            Assert.Greater(rig.lab.motor.Coordinator.SlideCount, 0, "the slide starts on the C press edge (sprinting, grounded)" + InputDiag() +
                           " [slide sliding=" + rig.lab.motor.Motion.sliding + " lastEnd=" + rig.lab.motor.Motion.lastSlideEnd +
                           " sprinting=" + rig.lab.motor.Motion.sprinting + " posture=" + rig.lab.motor.Motion.posture + "]");
            yield return rig.WatchUntil(() => rig.lab.motor.transform.position.z > FootprintEndZ + 0.15f, 6f, "slid / crawled through the gate" + InputDiag());
            yield return ReleaseHeld(keyboard.cKey);
            yield return ReleaseHeld(keyboard.leftShiftKey);
            yield return ReleaseHeld(keyboard.wKey);
            Assert.Greater(rig.lab.motor.Coordinator.SlideCount, 0, "a slide actually started");
            Assert.Greater(rig.lowUnderGateFrames, 0, "traversal: the capsule centre was inside the ceiling footprint while low (slide/crouch)");
            Assert.AreEqual(0, p.HitsIssued);
            Assert.AreEqual(0, p.Halts);
            Assert.AreEqual(0, rig.overlapFrames);
            rig.Cleanup();
        }

        /// <summary>
        /// QA S03 major 2 (QA-H09-03/-20): a crouched player under a MOVING ceiling. The player crouch-walks under the retracted
        /// ceiling, stops at the centre, the gate is armed and the head descends (Advance) to its 1.60 m dwell over the crouched
        /// capsule; the player crawls out during Dwell/Retract. 0 hits, 0 halts, no overlap.
        /// </summary>
        [UnityTest]
        public IEnumerator H09_13_Ceiling_CrouchedUnderAMovingCeiling_AdvanceThroughDwell_NoHit_CrawlsOut()
        {
            yield return rig.Load();
            yield return rig.Build("H09T_I4", H09PistonCrusher.Variant.Ceiling);   // Hazard Solo: disarmed, ceiling at rest (2.80 m)
            var p = rig.piece;
            yield return rig.Place(new Vector3(rig.x, 0f, 24f));
            yield return PressHeld(keyboard.cKey);
            yield return rig.Watch(0.3f);
            Assert.LessOrEqual(rig.cc.height, 1.2f + 1e-3f, "crouched" + InputDiag());
            yield return PressHeld(keyboard.wKey);
            yield return rig.WatchUntil(() => rig.lab.motor.transform.position.z > H09LabRig.GateZ - 0.2f, 5f, "crouch-walked to the ceiling centre" + InputDiag());
            yield return ReleaseHeld(keyboard.wKey);
            yield return rig.Watch(0.2f);
            Assert.Less(Mathf.Abs(rig.lab.motor.transform.position.z - H09LabRig.GateZ), p.gateLength * 0.5f - rig.cc.radius, "the whole capsule is under the ceiling");
            rig.minUndersideWhileLowUnder = float.PositiveInfinity;
            rig.Arm(true);                                          // Warning → Advance → Dwell over the crouched player
            yield return rig.WatchUntil(() => p.Phase == PistonPhase.Dwell, 3f, "the ceiling descended to Dwell");
            yield return rig.Watch(0.05f);
            Assert.LessOrEqual(rig.minUndersideWhileLowUnder, p.ceilingDwellUnderside + 1e-3f,
                               "the head came all the way down (1.60 m) while the crouched capsule was under it");
            yield return PressHeld(keyboard.wKey);                  // crawl out while the ceiling is still down / retracting
            yield return rig.WatchUntil(() => rig.lab.motor.transform.position.z > FootprintEndZ + 0.15f, 4f, "crawled out" + InputDiag());
            yield return ReleaseHeld(keyboard.wKey);
            yield return ReleaseHeld(keyboard.cKey);
            Assert.AreEqual(0, p.HitsIssued, "a crouched player is never hit by a moving ceiling");
            Assert.AreEqual(0, p.Halts, "…and never halts it (probe bottom 1.55 m > 1.52 m crouch sweep)");
            Assert.AreEqual(0, p.DownHolds);
            Assert.AreEqual(0, p.EntrapmentGuardTrips);
            Assert.AreEqual(0, rig.overlapFrames, "no head/capsule overlap");
            Assert.Greater(rig.lowUnderGateFrames, 0);
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            rig.Cleanup();
        }

        [UnityTest]
        public IEnumerator H09_12_Ceiling_StandUpBlockedUnderIt_NoSoftlock_StandsWhenItRetracts()
        {
            yield return CeilingFrozenLow("H09T_I3");
            var p = rig.piece;
            yield return rig.Place(new Vector3(rig.x, 0f, 24f));
            Assert.Less(rig.lab.motor.transform.position.z, H09LabRig.GateZ - p.gateLength * 0.5f - rig.cc.radius, "starts in front of the ceiling footprint");
            Press(keyboard.cKey);
            yield return rig.Watch(0.3f);
            Press(keyboard.wKey);
            yield return LogFirstMotion("H09_12 crouch-walk");
            yield return rig.WatchUntil(() => rig.lab.motor.transform.position.z > H09LabRig.GateZ, 5f, "under the ceiling centre" + InputDiag());
            Release(keyboard.wKey);
            yield return rig.Watch(0.2f);                         // stop (ground brake) before standing up
            float zUnder = rig.lab.motor.transform.position.z;
            Assert.Less(Mathf.Abs(zUnder - H09LabRig.GateZ), p.gateLength * 0.5f - rig.cc.radius,
                        "traversal: the whole capsule is under the lowered ceiling");
            Assert.Greater(rig.lowUnderGateFrames, 0, "traversal: entered the footprint crouched");
            Release(keyboard.cKey);                              // try to stand under the 1.60 m underside
            yield return rig.Watch(0.6f);
            Assert.LessOrEqual(rig.cc.height, 1.2f + 1e-3f, "the motor's headroom rule keeps the crouch (no motor change)");
            Assert.IsTrue(rig.lab.motor.HeadroomBlocked, "blocked by the ceiling, reported as NoHeadroom");
            Assert.AreEqual(0, rig.overlapFrames);
            p.LabStep();                                          // Dwell → Retract
            p.LabStep();                                          // Retract → Idle (head back at rest, 2.80 m)
            Assert.AreEqual(PistonPhase.Idle, p.Phase);
            yield return rig.WatchUntil(() => rig.cc.height >= 2.0f - 1e-3f, 1.0f, "stands up within 1 s once the ceiling is up (no softlock)");
            Assert.AreEqual(0, p.HitsIssued);
            rig.Cleanup();
        }
    }
}
