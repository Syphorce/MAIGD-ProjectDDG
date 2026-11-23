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
using DeathDebt.Experimental.CourseKit.Hazards;
using S = DeathDebt.Experimental.HazardLabReactionController.State;

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 S03 — H10 Pulse Floor in the real CharacterLab (Hazard Solo). Each test builds a runtime Hazard-Solo package
    /// (permanent transit pad + an inactive package root holding the PulseFloorPiece, which builds its own PBX-05 tiles and
    /// landings), selects it through the lab, arms it, places the real player with the motor's Teleport, and reads the outcome
    /// from the real CourseActor / PlayerHealth / ragdoll path. Nothing is saved. Short TEMP-bounded timings keep every test
    /// under ~15 s of simulated time (fixture budget ≤ 240 s, QA-003).
    /// <para>REQUIRES: the LabPlayMode test asmdef to reference <c>DeathDebt.Experimental.CourseKit.Hazards</c>.</para>
    /// </summary>
    [Category("LEP003_H10")]
    public class PulseFloorTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        // Same lab region as LabSelectionGate2Tests (transit pad z 14..18). Grid origin = near edge of row A; landings 18..21 / 31..34.
        static readonly Vector3 Origin = new Vector3(0f, 0f, 21f);
        // Corner-test map: L1 stripes with a 2×2 G1 block at A5 A6 B5 B6 (passes SR-1, checked offline + by the piece's own validation).
        static readonly string[] CornerMap = { "123111", "123111", "123123", "123123", "123123" };

        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        MovementFeelProfile v2;
        readonly List<ImpactDecision> effects = new List<ImpactDecision>();
        readonly List<CourseImpact> effectImpacts = new List<CourseImpact>();

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V2Path);
#else
            Assert.Ignore("Editor only.");
#endif
            lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "CharacterLab Hazard Lab");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            Assert.IsTrue(r.Ready, "ragdoll built");
            lab.traceToConsole = false;
            actor = lab.motor.GetComponent<CourseActor>();
            Assert.IsNotNull(actor, "player CourseActor");
            effects.Clear(); effectImpacts.Clear();
            actor.Impacted += OnImpacted;
            yield return null;
        }

        void OnImpacted(CourseImpact i, ImpactDecision d)
        {
            if (!d.ignored && i.source != null && i.source.StartsWith("H10-T")) { effects.Add(d); effectImpacts.Add(i); }
        }

        [TearDown]
        public void Unhook() { if (actor != null) actor.Impacted -= OnImpacted; }

        static IEnumerator Seconds(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        IEnumerator Until(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        /// <summary>Hazard-Solo package with an H10 piece. <paramref name="configure"/> runs before the piece's first reset.</summary>
        CourseHazardLabHost MakePackage(string id, System.Action<PulseFloorPiece> configure, out PulseFloorPiece pf)
        {
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "H10Test_TransitPad_" + id;
            pad.transform.position = new Vector3(0f, -0.5f, 16f);
            pad.transform.localScale = new Vector3(4f, 1f, 4f);
            var safe = new GameObject("H10Test_SafeAnchor_" + id).transform;
            safe.position = new Vector3(0f, 0f, 16f);

            var go = new GameObject("H10Test_Package_" + id);
            go.SetActive(false);
            var floor = new GameObject("H10Test_PulseFloor_" + id);
            floor.transform.SetParent(go.transform, false);
            floor.transform.position = Origin;
            pf = floor.AddComponent<PulseFloorPiece>();   // inactive hierarchy: no Awake yet
            pf.pieceId = "H10-T";
            pf.buildLandings = true;
            pf.order = PulseFloorOrder.FixedOrder;        // G1 first, then G2, G3 (deterministic test targets)
            // short timings inside the TEMP safe ranges; they pass every rule (SR-2 1.6 ≥ 1.5, SR-3 0.8 ≥ 0.796, SR-4 0.7 ≥ 0.683)
            pf.previewSeconds = 0.5f; pf.warningSeconds = 0.8f; pf.activeSeconds = 0.7f; pf.cooldownSeconds = 1.2f;
            pf.strideSeconds = 1.6f; pf.restSeconds = 0.4f; pf.firstDelaySeconds = 5f;   // long first delay: tests start groups with TRIGGER
            configure?.Invoke(pf);
            floor.SetActive(false);   // package geometry exists only while selected (the host would also do this in Start)
            var start = new GameObject("H10Test_Start_" + id).transform;
            start.SetParent(go.transform, false);
            start.position = Origin + new Vector3(0f, 0f, -1.5f);   // entry landing

            var host = go.AddComponent<CourseHazardLabHost>();
            host.selectionId = id;
            host.mode = LabMode.HazardSolo;
            host.label = id;
            host.packageRoots = new[] { floor };
            host.hazardRoots = new[] { floor.transform };
            host.safeAnchor = safe;
            host.startAnchor = start;
            host.target = actor;
            host.movementProfile = v2;
            go.SetActive(true);
            return host;
        }

        IEnumerator SelectAndArm(CourseHazardLabHost host, PulseFloorPiece pf)
        {
            Assert.IsTrue(lab.Select(host, "H10 test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(pf.IsValid, "configuration valid: " + pf.InvalidReason);
            host.SetLabArmed(true);
            Assert.IsTrue(pf.PieceActive, "armed");
            yield return new WaitForFixedUpdate();
        }

        IEnumerator PlaceAt(PulseFloorPiece pf, float localX, float localZ, float up = 0f)
        {
            lab.motor.Teleport(pf.transform.TransformPoint(new Vector3(localX, up, localZ)), 0f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
        }

        Vector3 PlayerLocal(PulseFloorPiece pf) { return pf.transform.InverseTransformPoint(lab.motor.transform.position); }

        static int SlabsTouched(PulseFloorPiece pf, int group, Vector3 local)
        {
            int n = 0;
            var g = pf.Grid;
            for (int row = 0; row < g.Rows; row++)
                for (int col = 0; col < g.Columns; col++)
                {
                    if (g.GroupOf(row, col) != group) continue;
                    double cx, cz;
                    g.CellCenter(row, col, out cx, out cz);
                    float h = (float)g.TileSize * 0.5f - pf.seamInset;
                    float dx = Mathf.Max(0f, Mathf.Abs(local.x - (float)cx) - h), dz = Mathf.Max(0f, Mathf.Abs(local.z - (float)cz) - h);
                    if (Mathf.Sqrt(dx * dx + dz * dz) < pf.capsuleRadius) n++;
                }
            return n;
        }

        // ------------------------------------------------------------------------------------------------

        [UnityTest]
        public IEnumerator H10_01_CornerOfFourSameGroupTiles_OneMediumEffectPerActivation()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_A", p => { p.pattern = PulseFloorPattern.Custom; p.customRows = CornerMap; p.severity = PulseFloorSeverity.Medium; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            yield return PlaceAt(pf, 4f, 2f);   // corner of A5 A6 B5 B6 (all G1)
            Assert.AreEqual(4, SlabsTouched(pf, 0, PlayerLocal(pf)), "the capsule overlaps all four G1 hit slabs");
            int hp0 = lab.health.Current;
            var acceptedBy = new List<string>();
            var acceptedLines = new List<string>();
            System.Action<PulseFloorHitRecord> rec = h => { if (!h.decision.ignored) { acceptedBy.Add(h.by); acceptedLines.Add(h.line); } };
            pf.HitDecided += rec;
            pf.LabTrigger();
            StringAssert.StartsWith("TRIGGER: G1", pf.LastLabAction);
            yield return Until(() => pf.GroupPhase(0) == PulseFloorPhase.Active, 3f, "G1 Active");
            long serial = pf.ActivationSerial;
            // Medium = ragdoll (the lab knockdown lasts ≈ 2 s, longer than this 0.7 s Active): the body must be seen Ragdolled.
            bool sawRagdolled = false;
            float tw = Time.realtimeSinceStartup;
            while (pf.GroupPhase(0) != PulseFloorPhase.Cooldown && Time.realtimeSinceStartup - tw < 3f)
            {
                if (effects.Count > 0 && r.Current == S.Ragdolled) sawRagdolled = true;
                yield return null;
            }
            Assert.AreEqual(PulseFloorPhase.Cooldown, pf.GroupPhase(0), "G1 Active over");
            if (r.Current == S.Ragdolled) sawRagdolled = true;
            pf.HitDecided -= rec;
            host.SetLabArmed(false);
            Debug.Log("[H10_01] " + string.Join(" | ", acceptedLines.ToArray()) + " | QueryMissedController " + pf.QueryMissedController);
            // QA S03 correction 1: real Medium expectations.
            int mediumDamage = (actor.ruleset != null ? actor.ruleset.impact : ImpactTierRules.Default).Sanitized().mediumDamage;
            Assert.AreEqual(1, pf.ImpactsSent, "the piece itself offered the activation once (its own suppression, not the ledger)");
            Assert.AreEqual(0, pf.DuplicatesReported, "nothing left for the ledger to reject");
            Assert.IsTrue(effects.Count == 1 && effects[0].ragdoll, "Medium decision = ragdoll");
            Assert.AreEqual(1, actor.RagdollsStarted, "one knockdown");
            Assert.IsTrue(sawRagdolled, "the body was Ragdolled after the Medium hit");
            Assert.AreEqual(mediumDamage, effects[0].damage, "damage = the ruleset's Medium value");
            Assert.AreEqual(mediumDamage, hp0 - lab.health.Current, "exactly one Medium deduction");
            // ISSUE-LEP003-03: the standing player is hit through the analytic CharacterController capsule, not a ragdoll bone.
            Assert.AreEqual(1, acceptedBy.Count, "one accepted decision");
            Assert.AreEqual("capsule", acceptedBy[0], "hit came from the controller capsule (" + acceptedLines[0] + ")");
            StringAssert.Contains(" by=capsule ", acceptedLines[0], "cause-of-hit line names the collider");
            Assert.AreEqual(1, effects.Count, "exactly one accepted effect for the 4-tile corner");
            Assert.AreEqual(CourseHitKey.For(pf.SourceId, 0, serial).ToString(), effectImpacts[0].hitKey.ToString(), "key = (piece, G1, activation)");
            Assert.AreEqual(1, pf.ImpactsWithEffect);
            Assert.AreEqual(0, pf.Sr2Violations);
        }

        [UnityTest]
        public IEnumerator H10_02_SeamResentEveryStep_LedgerDedupes_LightPushesOffTheGroup()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_B", p => { p.severity = PulseFloorSeverity.Light; p.resendEveryFixedStep = true; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            // The walkable floor is one seamless collider; the tiles carry none (no internal edge at a seam to catch the capsule).
            var floorT = pf.transform.Find(PulseFloorProxy.FloorColliderName);
            Assert.IsNotNull(floorT, "single floor collider built");
            Assert.IsTrue(floorT.GetComponent<BoxCollider>() != null && floorT.GetComponent<BoxCollider>().enabled);
            Assert.AreEqual(0, pf.transform.Find(PulseFloorProxy.TilesRootName).GetComponentsInChildren<Collider>(true).Length, "tiles are visual only");
            yield return PlaceAt(pf, 1f, 2f);   // seam between A4 and B4 (both G1 in L1)
            Assert.AreEqual(2, SlabsTouched(pf, 0, PlayerLocal(pf)), "straddles two G1 slabs");
            int hp0 = lab.health.Current;
            int dup0 = actor.DuplicateHitsIgnored;
            var start = PlayerLocal(pf);
            var plan = PulseFloorPushSolver.Solve(pf.Grid, 0, start.x, start.z, new PulseFloorPushSolver.Geometry
                { inset = pf.seamInset, radius = pf.capsuleRadius, margin = pf.pushClearanceMargin, landingDepth = pf.landingDepth });
            pf.LabTrigger();
            yield return Until(() => effects.Count > 0, 3f, "first Light effect");
            BeginRecording(pf);
            yield return Recording(pf, () => pf.GroupPhase(0) == PulseFloorPhase.Cooldown, 3f);
            Assert.AreEqual(PulseFloorPhase.Cooldown, pf.GroupPhase(0), "G1 Active over");
            // Freeze the hazard clock so no LATER group can act during the settle window. With the test timings (FixedOrder,
            // P 0.5 W 0.8 A 0.7 S 1.6) G1 is Active 1.3–2.0 s after TRIGGER and G2 starts at 1.6 s: G2 Active 2.9–3.6 s, i.e. only
            // 1.6 s after the push. The push lands the player on B5, a G2 tile, so G2's own Active legitimately hits and pushes
            // them back toward B4 (G1 is then safe) — run S03b, 2026-11-19: −x motion from +1.55 s. The settle check below is
            // about THIS activation's push, so it must not race G2. Pausing stops phases and impacts; the player keeps moving.
            pf.LabPaused = true;
            Assert.AreEqual(1, effects.Count, "one push for the activation");
            Assert.IsTrue(effects[0].push && effects[0].damage == 0, "Light = push only, 0 HP");
            Assert.AreEqual(hp0, lab.health.Current);
            // resendEveryFixedStep: the piece re-offered the impact every fixed step; the CourseActor ledger refused them
            Assert.Greater(actor.DuplicateHitsIgnored - dup0, 0, "ledger dedupe exercised");
            Assert.AreEqual(actor.DuplicateHitsIgnored - dup0, pf.DuplicatesReported);
            yield return Recording(pf, () => false, 1.2f);   // the push (≤ 8 m/s fading at 3 /s) settles
            var p = PlayerLocal(pf);
            var cc = lab.motor.GetComponent<CharacterController>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string diag = "start (" + start.x.ToString("0.000", inv) + ", " + start.z.ToString("0.000", inv) + ")"
                + " planned target (" + (start.x + plan.dx).ToString("0.000", inv) + ", " + (start.z + plan.dz).ToString("0.000", inv) + ") dist " + plan.distance.ToString("0.000", inv)
                + " | impulse " + effectImpacts[0].pushSpeed.ToString("0.00", inv) + " m/s dir (" + effectImpacts[0].direction.x.ToString("0.000", inv) + ", "
                + effectImpacts[0].direction.z.ToString("0.000", inv) + ") damping " + effectImpacts[0].pushDamping.ToString("0.0", inv)
                + " | travelled (" + (p.x - start.x).ToString("0.000", inv) + ", " + (p.z - start.z).ToString("0.000", inv) + ")"
                + " | frames " + recFrames + " mean dt " + (recFrames > 0 ? recDt / recFrames : 0f).ToString("0.0000", inv) + " s"
                + (cc != null ? " | CC minMoveDistance " + cc.minMoveDistance.ToString("0.0000", inv) + " skin " + cc.skinWidth.ToString("0.000", inv)
                              + " step " + cc.stepOffset.ToString("0.00", inv) : "")
                + " | effects " + effects.Count + " G2 phase " + pf.GroupPhase(1)
                + "\ntrajectory: " + rec;
            Debug.Log("[H10_02] " + diag);
            Assert.AreEqual(1, effects.Count, "no later impact inside the settle window\n" + diag);
            Assert.AreNotEqual(PulseFloorPhase.Active, pf.GroupPhase(1), "G2 never reached Active while the push settled");
            Assert.IsFalse(PulseFloorPushSolver.Overlaps(pf.Grid, 0, p.x, p.z, pf.seamInset, pf.capsuleRadius),
                           "Light pushed the player clear of G1 (now at " + p + ")\n" + diag);
            pf.LabPaused = false;
            host.SetLabArmed(false);
        }

        // ---- trajectory recorder (diagnostics only; never part of a pass condition) ----
        System.Text.StringBuilder rec;
        float recT0, recNext, recDt;
        int recFrames;

        void BeginRecording(PulseFloorPiece pf)
        {
            rec = new System.Text.StringBuilder();
            recT0 = Time.time; recNext = 0f; recDt = 0f; recFrames = 0;
            Sample(pf);
        }

        void Sample(PulseFloorPiece pf)
        {
            float since = Time.time - recT0;
            if (since + 1e-4f < recNext) return;
            var q = PlayerLocal(pf);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            rec.Append(since.ToString("0.00", inv)).Append("s(").Append(q.x.ToString("0.000", inv)).Append(',').Append(q.z.ToString("0.000", inv)).Append(") ");
            recNext += 0.1f;
        }

        /// <summary>Waits (game time) until <paramref name="done"/> or <paramref name="maxSeconds"/>, sampling the player every 0.1 s.</summary>
        IEnumerator Recording(PulseFloorPiece pf, System.Func<bool> done, float maxSeconds)
        {
            float t = Time.time;
            while (!done() && Time.time - t < maxSeconds)
            {
                yield return null;
                recFrames++; recDt += Time.deltaTime;
                Sample(pf);
            }
        }

        [UnityTest]
        public IEnumerator H10_03_BoundaryOfTwoGroups_SeparateLanes_OneEffectEach_NeverTwoHot()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_C", p => { p.severity = PulseFloorSeverity.Light; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            yield return PlaceAt(pf, -4f, 1f);   // seam A1 (G1) | A2 (G2)
            Assert.AreEqual(1, SlabsTouched(pf, 0, PlayerLocal(pf)));
            Assert.AreEqual(1, SlabsTouched(pf, 1, PlayerLocal(pf)));
            var keys = new List<CourseHitKey>();
            System.Action<PulseFloorHitRecord> rec = h => { if (!h.decision.ignored) keys.Add(h.key); };
            pf.HitDecided += rec;
            int maxHot = 0;
            pf.LabTrigger();   // G1 now; FixedOrder ⇒ G2 follows one stride later
            float t0 = Time.time;
            while (Time.time - t0 < 4.0f && keys.Count < 2)
            {
                maxHot = Mathf.Max(maxHot, pf.Schedule.HotGroupCount());
                yield return new WaitForFixedUpdate();
            }
            pf.HitDecided -= rec;
            host.SetLabArmed(false);
            Assert.LessOrEqual(maxHot, 1, "never two hot groups (SR-2)");
            Assert.AreEqual(0, pf.Sr2Violations);
            Assert.AreEqual(2, keys.Count, "G1 pushed the player onto G2's column; G2 hit once more (" + string.Join(" | ", keys.ConvertAll(k => k.ToString()).ToArray()) + ")");
            Assert.AreEqual(0, keys[0].lane); Assert.AreEqual(1, keys[1].lane);
            Assert.Greater(keys[1].activation, keys[0].activation, "separate activations, increasing");
            Assert.AreEqual(2, effects.Count);
        }

        [UnityTest]
        public IEnumerator H10_04_AirborneAboveTheSlab_NoHit_LandingInActive_OneHit()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_D", p => { p.severity = PulseFloorSeverity.Light; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            yield return PlaceAt(pf, 1f, 5f);   // centre of C4 (G1)
            float hitFeet = float.NaN, hitTime = 0f;
            System.Action<PulseFloorHitRecord> rec = h =>
            {
                if (!h.decision.ignored && float.IsNaN(hitFeet)) { hitFeet = PlayerLocal(pf).y; hitTime = Time.time; }
            };
            pf.HitDecided += rec;
            pf.LabTrigger();
            yield return Until(() => pf.GroupPhase(0) == PulseFloorPhase.Warning, 3f, "G1 Warning");
            // In one frame: freeze the hazard clock, STEP to the Active boundary, lift the feet to 1.2 m, resume. So the player is
            // airborne at the first Active fixed step. Free fall to the 0.3 m slab top: sqrt(2·0.9/20) = 0.30 s < Active 0.7 s.
            pf.LabPaused = true;
            pf.LabStep();
            Assert.AreEqual(PulseFloorPhase.Active, pf.GroupPhase(0));
            lab.motor.Teleport(pf.transform.TransformPoint(new Vector3(1f, 1.2f, 5f)), 0f);
            pf.LabPaused = false;
            float lifted = Time.time;
            yield return Until(() => pf.GroupPhase(0) == PulseFloorPhase.Cooldown, 3f, "G1 Active over");
            pf.HitDecided -= rec;
            host.SetLabArmed(false);
            Assert.AreEqual(1, effects.Count, "landing during Active = exactly one hit");
            Assert.LessOrEqual(hitFeet, pf.hitSlabHeight + 0.05f, "no hit while the feet were above the slab (feet at hit: " + hitFeet + " m)");
            Assert.GreaterOrEqual(hitTime - lifted, 0.2f, "the hit came on landing, not while airborne");
        }

        [UnityTest]
        public IEnumerator H10_05_DisarmAndResetMidCycle_SafeIdle_NoImpacts_RearmRestartsPhase0_SerialKeepsCounting()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_E", p => { p.severity = PulseFloorSeverity.Medium; p.firstDelaySeconds = 1f; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            yield return PlaceAt(pf, 1f, 5f);   // on a G1 tile
            pf.LabTrigger();
            yield return Until(() => pf.GroupPhase(0) == PulseFloorPhase.Warning, 3f, "G1 Warning");
            long s1 = pf.ActivationSerial;
            int sent = pf.ImpactsSent, hp = lab.health.Current;
            host.SetLabArmed(false);                                   // disarm mid-Warning
            Assert.AreEqual(-1, pf.HotGroup, "nothing hot after disarm");
            Assert.AreEqual("Off", pf.LabPhase);
            yield return Seconds(2f);                                  // the Active would have come and gone
            Assert.AreEqual(sent, pf.ImpactsSent, "no impact while disarmed");
            Assert.AreEqual(hp, lab.health.Current);

            host.SetLabArmed(true);                                    // arm again: phase 0
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, pf.LabCycleIndex);
            StringAssert.StartsWith("Idle (first delay)", pf.LabPhase);
            Assert.That(pf.LabPhaseRemaining, Is.InRange(0.9f, 1.0f), "first Preview after the 1.0 s first-cycle delay");
            pf.LabTrigger();
            Assert.Greater(pf.ActivationSerial, s1, "activation serial never reused after disarm/arm");

            yield return PlaceAt(pf, 0f, -1.5f);                      // safe on the entry landing
            yield return Until(() => pf.GroupPhase(0) == PulseFloorPhase.Active, 3f, "G1 Active");
            lab.ResetLab("R");                                         // lab reset mid-Active
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(-1, pf.HotGroup, "reset mid-Active: every tile Idle at once");
            Assert.AreEqual(0, pf.LabCycleIndex);
            Assert.AreEqual(0, pf.Sr2Violations);
            host.SetLabArmed(false);
        }

        [UnityTest]
        public IEnumerator H10_06_PauseAndStep_FreezeTheClock_NoImpactWhilePaused_ResumeHitsOnce()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_F", p => { p.severity = PulseFloorSeverity.Light; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            yield return PlaceAt(pf, 1f, 5f);   // centre of C4 (G1)
            pf.LabTrigger();
            yield return Until(() => pf.GroupPhase(0) == PulseFloorPhase.Warning, 3f, "G1 Warning");
            pf.LabPaused = true;
            float rem = pf.LabPhaseRemaining;
            yield return Seconds(1.0f);
            Assert.AreEqual(PulseFloorPhase.Warning, pf.GroupPhase(0), "paused: no phase advance");
            Assert.AreEqual(rem, pf.LabPhaseRemaining, 1e-4f, "paused: remaining time frozen");
            pf.LabStep();
            Assert.AreEqual(PulseFloorPhase.Active, pf.GroupPhase(0), "STEP: to the next boundary (Active)");
            Assert.IsTrue(pf.LabPaused, "STEP leaves the clock paused");
            yield return Seconds(0.5f);
            Assert.AreEqual(0, effects.Count, "standing on an Active tile while paused: no impact");
            pf.LabPaused = false;
            yield return Until(() => effects.Count > 0, 1f, "impact after resume");
            yield return Until(() => pf.GroupPhase(0) == PulseFloorPhase.Cooldown, 2f, "Active over");
            host.SetLabArmed(false);
            Assert.AreEqual(1, effects.Count);
        }

        [UnityTest]
        public IEnumerator H10_07_SafeCellForecast_HoldsForItsHorizon_QuietWindowHasNoHotGroup()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_G", p => { p.severity = PulseFloorSeverity.Light; p.order = PulseFloorOrder.SeededPermutationPerCycle; p.firstDelaySeconds = 1f; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            yield return PlaceAt(pf, 0f, -1.5f);   // off the grid: no impacts disturb the clock
            // First group: Preview 1.0 s after arm, Warning 1.5–2.3, Active 2.3–3.0; second starts 2.6; third starts 4.2 (Warning 4.7).
            yield return Seconds(1.6f);
            const float horizon = 2.0f;             // [1.6, 3.6]: groups 1 and 2 dangerous, group 3 forecast safe
            var safe = new List<Vector2Int>();
            Assert.Greater(pf.GetCellsSafeFor(horizon, safe), 0, "some tiles are forecast safe");
            var safeGroups = new HashSet<int>();
            foreach (var c in safe) safeGroups.Add(pf.GroupAt(c.y, c.x));
            float startsIn, len;
            // between steps the gap is only 1.6 − 0.8 − 0.7 = 0.1 s; ask for ≥ 0.3 s ⇒ the cycle's rest window (1.6 + 0.4 − 1.5 = 0.5 s)
            Assert.IsTrue(pf.TryGetNextQuietWindow(8f, out startsIn, out len, 0.3f), "a ≥ 0.3 s quiet window exists within 8 s");
            Assert.GreaterOrEqual(len, 0.3f);
            float t0 = Time.time;
            bool quietSeen = false, quietBroken = false;
            while (Time.time - t0 < Mathf.Max(horizon, startsIn + Mathf.Min(len, 1f)))
            {
                float t = Time.time - t0;
                int hot = pf.HotGroup;
                if (t <= horizon - 0.05f && hot >= 0) Assert.IsFalse(safeGroups.Contains(hot), "forecast-safe group G" + (hot + 1) + " became hot at +" + t + " s");
                if (t >= startsIn + 0.05f && t <= startsIn + Mathf.Min(len, 1f) - 0.05f) { quietSeen = true; if (hot >= 0) quietBroken = true; }
                yield return new WaitForFixedUpdate();
            }
            host.SetLabArmed(false);
            Assert.IsTrue(quietSeen && !quietBroken, "no hot group inside the forecast quiet window");
            Assert.AreEqual(0, pf.ImpactsSent);
        }

        [UnityTest]
        public IEnumerator H10_08_SeedAppliesAtNextReset_TuningRowsClampAndRefuseRuleBreaks()
        {
            yield return Load();
            PulseFloorPiece pf;
            var host = MakePackage("H10T_H", p => { p.severity = PulseFloorSeverity.Medium; p.order = PulseFloorOrder.SeededPermutationPerCycle; }, out pf);
            yield return null;
            yield return SelectAndArm(host, pf);
            yield return PlaceAt(pf, 0f, -1.5f);   // entry landing: no impacts
            Assert.AreEqual(1, pf.ActiveSeed);

            // --- seed (QA-H10-22): stored now, applied at the next full Reset; the running cycle is untouched
            pf.LabTrigger();
            yield return Until(() => pf.HotGroup >= 0, 3f, "a group in Warning");
            int hot = pf.HotGroup;
            long serial = pf.ActivationSerial;
            var phase = pf.GroupPhase(hot);
            pf.LabSeed = 4242;
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(4242, pf.LabSeed);
            Assert.AreEqual(1, pf.ActiveSeed, "the running schedule keeps its seed");
            StringAssert.Contains("applies at next Reset", pf.LastLabAction);
            Assert.AreEqual(serial, pf.ActivationSerial, "no restart: same activation");
            Assert.AreNotEqual(PulseFloorPhase.Idle, pf.GroupPhase(hot), "no restart: the group is still live (" + phase + " before)");
            lab.ResetLab("R");
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(4242, pf.ActiveSeed, "applied at the Reset");
            var expected = new PulseFloorSchedule(pf.Grid.GroupCount, PulseFloorOrder.SeededPermutationPerCycle);
            expected.Reset(4242, default(PulseFloorTimings));
            for (int c = 0; c < 4; c++) CollectionAssert.AreEqual(expected.OrderForCycle(c), pf.Schedule.OrderForCycle(c), "order = System.Random(4242), cycle " + c);

            // --- tuning rows (QA S03 major 4)
            var rows = pf.LabTuningRows;
            Assert.GreaterOrEqual(rows.Count, 10);
            foreach (var row in rows)
            {
                Assert.IsFalse(string.IsNullOrEmpty(row.id) || string.IsNullOrEmpty(row.label) || string.IsNullOrEmpty(row.applies), "row text " + row.id);
                Assert.Less(row.min, row.max, row.id);
                Assert.Greater(row.step, 0f, row.id);
                Assert.That(row.get(), Is.InRange(row.min, row.max), row.id + " current value inside its bounds");
            }
            System.Func<string, LabTuningRow> R = id => { foreach (var x in rows) if (x.id == id) return x; Assert.Fail("row " + id); return null; };
            var warning = R("H10.P05.warning");          // test timings: P 0.5, A 0.7, stride 1.6, rest 0.4
            warning.set(5f);                              // clamps to 1.5, but 1.5 + 0.7 > stride 1.6 ⇒ SR-2 ⇒ refused
            Assert.AreEqual(0.8f, warning.get(), 1e-5f, "rule-breaking value refused, old value kept");
            StringAssert.StartsWith("TUNE REFUSED H10.P05.warning", pf.LastLabAction);
            StringAssert.Contains("SR-2", pf.LastLabAction);
            warning.set(0.85f);                           // 0.85 + 0.7 ≤ 1.6, reuse 3.6 ≥ 3.25 ⇒ accepted
            Assert.AreEqual(0.85f, warning.get(), 1e-5f);
            StringAssert.StartsWith("TUNE H10.P05.warning", pf.LastLabAction);
            warning.set(0.1f);                            // clamps to the 0.8 minimum (valid)
            Assert.AreEqual(0.8f, warning.get(), 1e-5f, "clamped to min");
            var sev = R("H10.P19.severity");
            CollectionAssert.AreEqual(new[] { "Medium", "Light" }, sev.options);
            sev.set(7f);                                  // clamps to index 1 = Light (push reach rule passes)
            Assert.AreEqual(PulseFloorSeverity.Light, pf.severity);
            var pat = R("H10.P13.pattern");
            pat.set(2f);                                  // Custom with no Custom Rows ⇒ invalid grid ⇒ refused
            Assert.AreEqual(PulseFloorPattern.L1_Stripes, pf.pattern);
            StringAssert.StartsWith("TUNE REFUSED H10.P13.pattern", pf.LastLabAction);
            host.SetLabArmed(false);
        }
    }
}
