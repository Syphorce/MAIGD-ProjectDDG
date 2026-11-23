using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif
using DeathDebt.Experimental.CourseKit.Hazards;
using DeathDebt.Experimental.CourseKit.Lep003;
using S = DeathDebt.Experimental.HazardLabReactionController.State;

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 S04 EXP-02 — shared rig for the BUILT packages (the integrator runs Lep003BayBuilder and saves CharacterLab
    /// first). Finds a package by SelectionId, selects it through the real lab, and samples "no H09 head ever overlaps the
    /// enabled player capsule". Coordinates: module-local z → world z = 18 + z (Lep003Bay.Origin; the Editor contract is not
    /// referenced from a player-buildable test assembly). Nothing is saved.
    /// </summary>
    public sealed class Exp02LabRig
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        public const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        public const float BayOriginZ = 18f;
        public static readonly Vector3 EntryAnchor = new Vector3(0f, 0f, 17f);
        public static readonly Vector3 TransitAnchor = new Vector3(0f, 0f, 15f);
        public static readonly Vector3 SoloStand = new Vector3(0f, 0f, 18.5f);
        public static readonly Vector3 SoloOrigin = new Vector3(0f, 0f, 24f);

        public HazardLabController lab;
        public HazardLabReactionController r;
        public CourseActor actor;
        public CharacterController cc;
        public MovementFeelProfile v2;
        public CourseHazardLabHost host;
        public CourseModule module;
        public List<H09PistonCrusher> gates = new List<H09PistonCrusher>();
        public int overlapFrames;
        public int bodies0;
        /// <summary>Optional per-frame probe run by <see cref="Sample"/> (test-specific counters).</summary>
        public System.Action extra;
        public float minFeetY = float.PositiveInfinity;
        readonly Collider[] buf = new Collider[32];

        public static Vector3 W(float x, float zModule, float y = 0f) { return new Vector3(x, y, BayOriginZ + zModule); }
        public float Zm { get { return lab.motor.transform.position.z - BayOriginZ; } }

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
            bodies0 = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
        }

        /// <summary>kind = "HazardSolo" / "ModuleSolo" / "Composition".</summary>
        public IEnumerator Select(string kind)
        {
            string id = Exp02Layout.SelectionId(kind);
            host = null;
            foreach (var s in HazardLabController.Selectables())
                if (s.SelectionId == id) host = s as CourseHazardLabHost;
            Assert.IsNotNull(host, "package " + id + " is built into CharacterLab (run Death Debt ▸ LEP-003 ▸ Build Experiment Bay … and Save first)");
            Assert.IsTrue(lab.Select(host, "EXP-02 test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation report\n" + lab.LastIsolationReport);
            Assert.AreSame(host, lab.ActiveSelection);
            Assert.AreSame(v2, lab.motor.feel, "Movement_V2 while selected (B-1)");
            gates = host.GetComponentsInChildren<H09PistonCrusher>(true).OrderBy(g => g.transform.position.z).ThenBy(g => g.transform.position.x).ToList();
            module = host.GetComponentInChildren<CourseModule>(true);
            overlapFrames = 0;
            minFeetY = float.PositiveInfinity;
        }

        public H09PistonCrusher Gate(string id)
        {
            var g = gates.FirstOrDefault(x => x.pieceId == id);
            Assert.IsNotNull(g, "gate " + id);
            return g;
        }

        public static IEnumerator Until(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        public IEnumerator Watch(float seconds)
        {
            float t = Time.time;
            while (Time.time - t < seconds) { Sample(); yield return null; }
            Sample();
        }

        public IEnumerator WatchUntil(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) { Sample(); yield return null; }
            Sample();
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        /// <summary>The ENABLED player capsule never overlaps any H09 head (squeeze / embedding check).</summary>
        public void Sample()
        {
            if (cc == null) return;
            minFeetY = Mathf.Min(minFeetY, lab.motor.transform.position.y);
            extra?.Invoke();
            if (!cc.enabled) return;
            Vector3 c = cc.transform.TransformPoint(cc.center);
            float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
            int n = Physics.OverlapCapsuleNonAlloc(c + Vector3.up * half, c - Vector3.up * half, cc.radius, buf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                foreach (var g in gates)
                    for (int k = 0; k < g.PistonCount; k++)
                        if (buf[i] == g.HeadCollider(k)) overlapFrames++;
        }

        public void Place(Vector3 feet) { lab.motor.Teleport(feet, 0f); Physics.SyncTransforms(); }

        /// <summary>Pause a gate and STEP it (whole fixed steps, probe included) until it is in <paramref name="target"/>.</summary>
        public static void Freeze(H09PistonCrusher p, PistonPhase target)
        {
            p.LabPaused = true;
            for (int i = 0; i < 12 && p.Phase != target; i++) p.LabStep();
            Assert.AreEqual(target, p.Phase, p.pieceId + " frozen at " + target);
            Physics.SyncTransforms();
        }

        /// <summary>Motor-shaped capsule (bottom = feet + skin, top = feet + skin + height) clear of everything but the player.</summary>
        public bool Clear(Vector3 feet, float height)
        {
            var me = lab.motor.transform;
            return RecoveryPlacement.CapsuleClear(feet + Vector3.up * (float)Exp02Layout.Skin, height, (float)Exp02Layout.Radius, c => c.transform.IsChildOf(me));
        }

        public void SetHealth(int hp)
        {
            int cut = lab.health.Current - hp;
            if (cut > 0) lab.health.ApplyPenaltyDamage(cut, "LEP003 EXP-02 test setup",
                new DeathDebt.Core.Health.PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = false });
        }

        public float DistanceXZ(Vector3 p) { var d = lab.motor.transform.position - p; d.y = 0f; return d.magnitude; }

        /// <summary>Deselect and prove nothing leaked (Gate 2 isolation + the S04 package specifics).</summary>
        public IEnumerator DeselectClean(string ctx)
        {
            var h = host;
            var hg = gates.ToList();
            Assert.IsTrue(lab.Select(null, "EXP-02 test end"), ctx + ": deselect accepted");
            yield return Until(() => !lab.SelectionBusy, 10f, "deselect finished");
            Assert.IsTrue(lab.LastIsolationPassed, ctx + ": isolation\n" + lab.LastIsolationReport);
            Assert.IsNull(lab.ActiveSelection, ctx);
            Assert.AreEqual(S.Controlled, r.Current, ctx + ": reaction");
            Assert.IsFalse(r.HasPendingImpact, ctx + ": pending impact");
            Assert.AreEqual(lab.health.Max, lab.health.Current, ctx + ": Health refilled");
            Assert.IsTrue(lab.motor.InputEnabled, ctx + ": input");
            Assert.IsFalse(actor.MovementLocked, ctx + ": course movement lock");
            Assert.AreSame(lab.BaselineFeel, lab.motor.feel, ctx + ": scene profile restored");
            Assert.IsFalse(h.IsSelected || h.LabArmed, ctx + ": package off");
            foreach (var root in h.packageRoots) Assert.IsFalse(root.activeInHierarchy, ctx + ": package root inactive");
            if (h.run != null) Assert.IsFalse(h.run.Armed || h.run.isActiveAndEnabled, ctx + ": run disarmed");
            foreach (var g in hg)
            {
                Assert.AreEqual(PistonPhase.Off, g.Phase, ctx + ": " + g.pieceId + " off");
                for (int k = 0; k < g.PistonCount; k++)
                {
                    Assert.LessOrEqual(g.PistonOffset(k), 1e-4f, ctx + ": " + g.pieceId + " parked retracted");
                    Assert.IsFalse(g.HeadCollider(k).gameObject.activeInHierarchy, ctx + ": " + g.pieceId + " head collider gone");
                }
            }
            int bodies = -1;
            float t = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t < 3f) { bodies = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length; if (bodies == bodies0) break; yield return null; }
            Assert.AreEqual(bodies0, bodies, ctx + ": ragdoll rigidbodies back at baseline");
            foreach (var p in r.Ragdoll.Parts) Assert.IsTrue(p.body == null || p.body.isKinematic, ctx + ": ragdoll body still simulated");
        }

        public void Cleanup() { if (lab != null && lab.ActiveSelection != null && !lab.SelectionBusy) lab.Select(null, "EXP-02 cleanup"); }
    }

    /// <summary>TNC-LEP-003 S04 EXP-02 Compression Run — built-package tests without input devices (teleport + gravity).</summary>
    [Category("LEP003_S04_EXP02")]
    public class Exp02CompressionRunTests
    {
        Exp02LabRig rig;
        static readonly float[] Heights = { 2.0f, 1.2f, 0.9f };

        [SetUp] public void SetUpRig() { rig = new Exp02LabRig(); }
        [TearDown] public void TearDownRig() { rig.Cleanup(); }

        [UnityTest]
        public IEnumerator E02_01_ModuleSolo_MetadataSocketsCheckpoints_NoHazards_RouteAndEscapeVolumesClear()
        {
            yield return rig.Load();
            yield return rig.Select("ModuleSolo");
            var h = rig.host;
            Assert.AreEqual(LabMode.ModuleSolo, h.mode);
            Assert.Less(rig.DistanceXZ(Exp02LabRig.EntryAnchor), 0.06f, "starts on the entry pad (LAB.ANCHOR.BayEntry)");
            Assert.AreEqual(0, rig.gates.Count, "Module Solo has no H09");
            foreach (var hr in h.hazardRoots)
            {
                Assert.AreEqual(0, hr.GetComponentsInChildren<CoursePiece>(true).Length, "no hazard pieces (QA-M08-06)");
                Assert.AreEqual(0, hr.GetComponentsInChildren<Collider>(false).Count(c => c.enabled), "no enabled hazard colliders");
            }

            var m = rig.module;
            Assert.IsNotNull(m, "CourseModule");
            Assert.AreEqual(Exp02Layout.CourseModuleId, m.moduleId);
            Assert.AreEqual(CourseAbility.Walk, m.requiredAbilities, "minimum route = Walk (crouch/slide/sprint optional)");
            Assert.AreEqual("PENDING", m.hcdApproval);
            Assert.AreEqual(Exp02LabRig.W(0, 0).z, m.entry.position.z, 0.01f);
            Assert.AreEqual(Exp02LabRig.W(0, 40).z, m.exit.position.z, 0.01f);
            Assert.Greater(Vector3.Dot(m.entry.forward, Vector3.forward), 0.999f, "entry faces +Z");
            var wb = m.WorldBounds;
            Assert.IsTrue(wb.min.x >= -15.01f && wb.max.x <= 15.01f && wb.min.z >= 17.99f && wb.max.z <= 58.01f, "inside the module frame: " + wb);

            var run = h.run;
            Assert.IsTrue(run != null && run.ExternallyOwned && run.Armed, "externally owned run armed (B-4)");
            Assert.AreEqual(Exp02Layout.Checkpoints.Length, run.checkpoints.Length);
            for (int i = 0; i < run.checkpoints.Length; i++)
            {
                Assert.AreEqual(Exp02Layout.Checkpoints[i].order, run.checkpoints[i].order);
                Assert.Less(Vector3.Distance(Exp02LabRig.W(0, (float)Exp02Layout.Checkpoints[i].z), run.checkpoints[i].RespawnPosition), 0.01f, run.checkpoints[i].pieceId);
            }
            Assert.AreSame(run.checkpoints[0], run.ActiveCheckpoint, "CP.01 active at arm");

            // exit continuity: module floor at z 39.8 and the shell apron at z 40.2 are both at y 0
            foreach (float z in new[] { 39.8f, 40.2f })
            {
                Assert.IsTrue(Physics.Raycast(Exp02LabRig.W(0, z, 1f), Vector3.down, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore), "ground at module z " + z);
                Assert.AreEqual(0f, hit.point.y, 0.01f);
            }

            // capsule sweep (design 04 §2.3): authored route every 0.25 m for 2.0 / 1.2 / 0.9 capsules, plus the step-lift sweep tops
            rig.Place(Exp02LabRig.TransitAnchor);
            yield return null;
            Physics.SyncTransforms();
            for (float z = 0.25f; z <= 39.75f; z += 0.25f)
            {
                foreach (var hgt in Heights) Assert.IsTrue(rig.Clear(Exp02LabRig.W(0, z), hgt), $"{hgt} m capsule at module z {z}");
                Assert.IsTrue(rig.Clear(Exp02LabRig.W(0, z), 2.0f + (float)Exp02Layout.StepOffset), $"standing sweep top at z {z}");
            }
            // escape volumes: every pocket's never-swept feet span and every alcove hold a standing capsule
            foreach (var p in Exp02Layout.Pockets())
                for (float z = (float)p[0] + 0.4f; z <= p[1] - 0.4f + 1e-4f; z += 0.25f)
                    Assert.IsTrue(rig.Clear(Exp02LabRig.W(0, z), 2.0f), "pocket feet z " + z);
            foreach (var a in Exp02Layout.Alcoves)
                Assert.IsTrue(rig.Clear(Exp02LabRig.W(a.side * 2.0f, (float)(a.z0 + a.z1) * 0.5f), 2.0f), a.id);
            yield return rig.DeselectClean("Module Solo → Existing Lab Tests");
        }

        [UnityTest]
        public IEnumerator E02_02_Composition_LoweredCeilingLaneAndClosedSlot_CapsuleClearance_EscapeVolumesUnderFullClosure()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            Assert.IsTrue(rig.host.LabArmed, "Composition hazards armed after S8");
            Assert.AreEqual(Exp02Layout.Gates.Length, rig.gates.Count, "six H09 gates");
            for (int i = 0; i < rig.gates.Count; i++)
            {
                var g = rig.gates[i];
                var d = Exp02Layout.Gates[i];
                Assert.AreEqual(d.id, g.pieceId);
                Assert.AreEqual(d.IsCeiling ? H09PistonCrusher.Variant.Ceiling : H09PistonCrusher.Variant.OpposingJaws, g.variant);
                Assert.AreEqual(H09PistonCrusher.Severity.Medium, g.severity, "B-6 default Medium");
                Assert.AreEqual(H09PistonCrusher.HitScope.PerGate, g.hitScope);
                Assert.AreEqual((float)d.delayGreenWave, g.initialDelaySeconds, 1e-4f, d.id + " preset L");
                Assert.IsNull(g.ValidateConfiguration(), d.id + " configuration");
            }
            var wave = rig.host.GetComponentInChildren<Exp02WaveConfig>(true);
            Assert.IsNotNull(wave, "H09.P10 preset switch");
            Assert.AreEqual(Exp02WaveConfig.Preset.GreenWaveL, wave.preset);
            Assert.IsTrue(rig.module.pieces.Contains(rig.Gate("H09-C1")), "CourseModule.pieces lists the gates");

            rig.Place(Exp02LabRig.TransitAnchor);
            yield return null;
            foreach (var id in new[] { "H09-G1", "H09-G2", "H09-G3" }) Exp02LabRig.Freeze(rig.Gate(id), PistonPhase.Idle);
            foreach (var id in new[] { "H09-G4", "H09-C1", "H09-C2" }) Exp02LabRig.Freeze(rig.Gate(id), PistonPhase.Dwell);
            Assert.AreEqual(1.60f, rig.Gate("H09-C1").CeilingUnderside, 1e-3f);
            Assert.AreEqual(1.60f, rig.Gate("H09-C2").CeilingUnderside, 1e-3f);
            Assert.AreEqual(0.60f, rig.Gate("H09-G4").JawGap, 1e-3f, "slot closed");

            float slideSweep = (float)(DesignPosture.Slide + Exp02Layout.SlideStepOffset);   // 0.95 (+0.02 skin in Clear) = 0.97
            float crouchSweep = (float)(DesignPosture.Crouch + Exp02Layout.StepOffset);       // 1.50 (+0.02) = 1.52
            for (float z = 0.25f; z <= 39.75f; z += 0.25f)
            {
                var feet = Exp02LabRig.W(0, z);
                Assert.IsTrue(rig.Clear(feet, 0.9f) && rig.Clear(feet, slideSweep), "slide capsule clear everywhere, z " + z);
                bool inSlot = Mathf.Abs(z - 19f) < 1.40f;
                if (!inSlot) Assert.IsTrue(rig.Clear(feet, 1.2f) && rig.Clear(feet, crouchSweep), "crouch capsule clear (incl. under C1/C2 at Dwell), z " + z);
                bool inLow = inSlot || Mathf.Abs(z - 24f) < 1.40f || Mathf.Abs(z - 29f) < 1.40f;
                if (!inLow) Assert.IsTrue(rig.Clear(feet, 2.0f), "standing capsule clear outside the low gates, z " + z);
            }
            foreach (float z in new[] { 19f, 24f, 29f }) Assert.IsFalse(rig.Clear(Exp02LabRig.W(0, z), 2.0f), "standing is blocked under the lowered head at z " + z);
            // S04a correction: the closed slot (faces ±0.30, bottom 1.15) blocks a crouch capsule only OFF the lane centre. The 1.22 m
            // apex is on the capsule axis; at the head faces the hemisphere is lower. Fit band = 0.30 − √(0.35² − (1.15 − 0.87)²) = 0.09 m.
            // Probe 0.03 m inside and outside the band: top at the near face = 0.87 + √(0.1225 − u²), u = 0.30 − |x|:
            //   |x| = 0.06 → u 0.24 → 1.125 (< 1.15 by 0.025, clear);  |x| = 0.12 → u 0.18 → 1.170 (> 1.15 by 0.020, blocked).
            float band = (float)Exp02Layout.SlotFitBand(1.2);
            Assert.AreEqual(0.09f, band, 1e-4f);
            foreach (float s in new[] { -1f, 1f })
            {
                Assert.IsTrue(rig.Clear(Exp02LabRig.W(s * (band - 0.03f), 19f), 1.2f), "crouch capsule inside the ±0.09 m centre band fits under the closed slot (geometry finding)");
                Assert.IsFalse(rig.Clear(Exp02LabRig.W(s * (band + 0.03f), 19f), 1.2f), "crouch capsule outside the centre band is blocked by the closed slot");
                Assert.IsFalse(rig.Clear(Exp02LabRig.W(s * 0.30f, 19f), 1.2f), "crouch capsule touching a head face line is blocked");
                Assert.IsTrue(rig.Clear(Exp02LabRig.W(s * 0.80f, 19f), 0.9f), "slide capsule fits under the closed slot off-centre too");
            }

            // full closure: every gate at Dwell → the pockets and alcoves still hold a standing capsule (escape volumes)
            foreach (var id in new[] { "H09-G1", "H09-G2", "H09-G3" }) Exp02LabRig.Freeze(rig.Gate(id), PistonPhase.Dwell);
            Assert.IsFalse(rig.Clear(Exp02LabRig.W(0, 4f), 0.9f), "a closed jaw blocks every posture");
            foreach (var p in Exp02Layout.Pockets())
                for (float z = (float)p[0] + 0.4f; z <= p[1] - 0.4f + 1e-4f; z += 0.25f)
                    Assert.IsTrue(rig.Clear(Exp02LabRig.W(0, z), 2.0f), "pocket feet z " + z + " with all gates closed");
            foreach (var a in Exp02Layout.Alcoves)
                Assert.IsTrue(rig.Clear(Exp02LabRig.W(a.side * 2.0f, (float)(a.z0 + a.z1) * 0.5f), 2.0f), a.id + " with all gates closed");
            foreach (var g in rig.gates) { Assert.AreEqual(0, g.HitsIssued); Assert.AreEqual(0, g.EntrapmentGuardTrips); }
            yield return rig.DeselectClean("Composition static → Existing Lab Tests");
        }

        static class DesignPosture { public const double Crouch = 1.2, Slide = 0.9; }

        [UnityTest]
        public IEnumerator E02_03_Composition_LethalH09Hit_DefeatShown_ThenAutoReset_ActivationsNeverReset()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            var g1 = rig.Gate("H09-G1");
            rig.SetHealth(5);
            yield return Exp02LabRig.Until(() => g1.Phase == PistonPhase.Warning && g1.LabPhaseRemaining > 0.5f, 6f, "G1 Warning with > 0.5 s left");
            var act0 = rig.gates.Select(g => g.Activation).ToArray();
            rig.Place(Exp02LabRig.W(0, 4f));                                    // G1 centre
            yield return rig.WatchUntil(() => rig.r.Current == S.Dead, 4f, "lethal Medium hit → Dead (B-5)");
            Assert.AreEqual(1, g1.HitsAccepted, "one Medium consequence for the jaw pair (PerGate)");
            Assert.IsTrue(rig.lab.health.IsDefeated);
            Assert.AreEqual(1, rig.lab.DefeatsInSelection);
            Assert.IsTrue(rig.lab.AutoResetPending, "Composition schedules the automatic reset");
            Assert.That(rig.lab.AutoResetRemaining, Is.InRange(0.4f, rig.host.defeatAutoResetSeconds + 0.01f));
            Assert.AreEqual(0, rig.overlapFrames, "no squeeze");
            yield return rig.WatchUntil(() => rig.r.Current == S.Controlled && rig.lab.health.Current == rig.lab.health.Max,
                rig.host.defeatAutoResetSeconds + 5f, "automatic reset");
            Assert.AreEqual(1, rig.lab.AutoResets);
            Assert.AreSame(rig.host, rig.lab.ActiveSelection, "still selected");
            Assert.Less(rig.DistanceXZ(Exp02LabRig.EntryAnchor), 0.06f, "back at the start anchor");
            Assert.IsTrue(rig.lab.motor.InputEnabled);
            Assert.AreEqual(0, g1.LabCycleIndex, "gates restarted at cycle 0");
            Assert.AreEqual(0, g1.HitsAccepted, "per-run QA counters cleared by FullRestart");
            for (int i = 0; i < rig.gates.Count; i++)
                Assert.GreaterOrEqual(rig.gates[i].Activation, act0[i], rig.gates[i].pieceId + " activation never decreases (Gate 2 ledger)");
            Assert.Greater(g1.Activation, act0[0], "G1 restarted with a NEW activation (old hit keys stay spent)");
            yield return rig.DeselectClean("after auto-reset");
        }

        [UnityTest]
        public IEnumerator E02_04_Composition_DeselectWhilePinnedMidAdvance_NoLeaks_ReselectStartsClean()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            var g1 = rig.Gate("H09-G1");
            yield return Exp02LabRig.Until(() => g1.Phase == PistonPhase.Warning && g1.LabPhaseRemaining > 0.5f, 6f, "G1 Warning");
            rig.Place(Exp02LabRig.W(0, 4f));
            yield return rig.WatchUntil(() => g1.Halts >= 1, 3f, "G1 halts on the player");
            Assert.That(g1.Phase, Is.EqualTo(PistonPhase.Advance).Or.EqualTo(PistonPhase.Dwell), "mid-stroke");
            var act = rig.gates.Select(g => g.Activation).ToArray();
            var gatesBefore = rig.gates.ToList();
            yield return rig.DeselectClean("deselect while pinned (QA-LAB-03)");
            yield return rig.Select("Composition");
            for (int i = 0; i < rig.gates.Count; i++)
            {
                Assert.AreSame(gatesBefore[i], rig.gates[i]);
                Assert.AreEqual(0, rig.gates[i].LabCycleIndex, "fresh schedule");
                Assert.AreEqual(0, rig.gates[i].HitsIssued);
                Assert.GreaterOrEqual(rig.gates[i].Activation, act[i], "activations only increase");
            }
            yield return rig.DeselectClean("re-select → Existing Lab Tests");
        }

        [UnityTest]
        public IEnumerator E02_05_HazardSolo_OneJawOneCeiling_TriggerOneCycle_LightStaysSelectable()
        {
            yield return rig.Load();
            yield return rig.Select("HazardSolo");
            Assert.IsNull(rig.host.run, "Hazard Solo has no CourseRun");
            Assert.IsFalse(rig.host.LabArmed, "Solo waits for the panel");
            Assert.AreEqual(2, rig.gates.Count);
            var jaws = rig.gates.Single(g => g.variant == H09PistonCrusher.Variant.OpposingJaws);
            var ceil = rig.gates.Single(g => g.variant == H09PistonCrusher.Variant.Ceiling);
            Assert.AreEqual(PistonPhase.Off, jaws.Phase);
            Assert.AreEqual(PistonPhase.Off, ceil.Phase);
            Assert.Less(rig.DistanceXZ(Exp02LabRig.SoloStand), 0.06f, "starts at LAB.ANCHOR.SoloStand");
            Assert.IsTrue(Physics.Raycast(Exp02LabRig.SoloStand + Vector3.up, Vector3.down, out var deck, 2f, ~0, QueryTriggerInteraction.Ignore));
            Assert.AreEqual(0f, deck.point.y, 0.01f, "deck under the start");
            foreach (var g in rig.gates)
            {
                Assert.IsTrue(Physics.Raycast(g.transform.position + new Vector3(0f, 1f, 2f), Vector3.forward, out var back, 6f, ~0, QueryTriggerInteraction.Ignore), "backstop beyond " + g.pieceId);
                Assert.AreEqual(Exp02LabRig.SoloOrigin.z + 6f, back.point.z, 0.05f, "3 m backstop at the deck end");
            }

            float maxJaw = 0f, maxCeil = 0f;
            Assert.AreEqual(2, rig.lab.ExperimentHazardAction("trigger"), "TRIGGER reaches both gates");
            float t = Time.realtimeSinceStartup;
            while ((jaws.Phase != PistonPhase.Off || ceil.Phase != PistonPhase.Off) && Time.realtimeSinceStartup - t < 8f)
            {
                maxJaw = Mathf.Max(maxJaw, jaws.PistonOffset(0));
                maxCeil = Mathf.Max(maxCeil, ceil.PistonOffset(0));
                rig.Sample();
                yield return null;
            }
            Assert.AreEqual(PistonPhase.Off, jaws.Phase, "one manual cycle, then Off");
            Assert.AreEqual(PistonPhase.Off, ceil.Phase);
            Assert.AreEqual(jaws.jawStroke, maxJaw, 0.02f, "full jaw stroke");
            Assert.AreEqual(ceil.ceilingStroke, maxCeil, 0.02f, "full ceiling stroke (down to 1.60 m)");
            Assert.AreEqual(0, jaws.HitsIssued + ceil.HitsIssued);

            // Light (push only, 0 HP) stays selectable per piece (B-6)
            ceil.severity = H09PistonCrusher.Severity.Light;
            rig.Place(ceil.transform.position);
            yield return null;
            ceil.LabTrigger();
            yield return rig.WatchUntil(() => ceil.HitsIssued >= 1, 3f, "ceiling halts above the standing player");
            Assert.AreEqual(1, ceil.HitsAccepted);
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current, "Light = 0 HP");
            Assert.AreEqual(S.Controlled, rig.r.Current, "Light never ragdolls");
            Assert.GreaterOrEqual(ceil.CeilingUnderside, 2.02f + ceil.probeSkin - 1e-3f, "halted above the 2.02 m capsule top");
            yield return rig.Watch(1.0f);
            Assert.AreEqual(0, rig.overlapFrames);
            yield return rig.DeselectClean("Hazard Solo → Existing Lab Tests");
        }

        /// <summary>
        /// QA S04/S05 minor: the H09.P10 sequence preset is reachable from the lab panel (IHazardLabTunable row on Exp02WaveConfig),
        /// switching to E1 writes the E1 delays, and the lab Reset (R) restarts every gate on the E1 schedule; back to L likewise.
        /// </summary>
        [UnityTest]
        public IEnumerator E02_06_Composition_SequencePresetRow_E1AppliesAtReset_BackToL()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            var wave = rig.host.GetComponentInChildren<Exp02WaveConfig>(true);
            Assert.IsNotNull(wave);
            Assert.IsTrue(rig.lab.SelectedTunables.Any(t => ReferenceEquals(t, wave)), "the preset is listed in the EXPERIMENTS tab tuning rows");
            var row = wave.LabTuningRows.Single(r => r.id == "H09.P10.preset");
            Assert.AreEqual(0f, row.get(), "starts on Green wave L");
            Assert.AreEqual("next Reset (R)", row.applies);

            row.set(1f);                                                        // E1, as the panel's "+" would
            Assert.AreEqual(Exp02WaveConfig.Preset.ReverseWaveE1, wave.Applied);
            for (int i = 0; i < Exp02Layout.Gates.Length; i++)
                Assert.AreEqual((float)Exp02Layout.Gates[i].delayReverseWave, rig.Gate(Exp02Layout.Gates[i].id).initialDelaySeconds, 1e-4f, "E1 delay written");
            rig.lab.ResetLab("R");                                              // host.OnLabReset → every gate FullRestart → new schedule
            AssertSchedule(true);
            yield return null;

            row.set(0f);                                                        // back to L
            Assert.AreEqual(Exp02WaveConfig.Preset.GreenWaveL, wave.Applied);
            rig.lab.ResetLab("R");
            AssertSchedule(false);
            yield return rig.DeselectClean("after preset switch");
        }

        /// <summary>Right after a reset (no fixed step yet): delay 0 → Warning; delay d → Idle with d (whole steps) remaining.</summary>
        void AssertSchedule(bool reverse)
        {
            foreach (var d in Exp02Layout.Gates)
            {
                var g = rig.Gate(d.id);
                double delay = Exp02Layout.StepSeconds(reverse ? d.delayReverseWave : d.delayGreenWave);
                Assert.AreEqual(0, g.LabCycleIndex, d.id + " cycle 0 after R");
                if (delay < 0.01) Assert.AreEqual(PistonPhase.Warning, g.Phase, d.id + " (delay 0) starts in Warning");
                else
                {
                    Assert.AreEqual(PistonPhase.Idle, g.Phase, d.id + " waits its initial delay");
                    Assert.AreEqual((float)delay, g.LabPhaseRemaining, 0.021f, d.id + (reverse ? " E1" : " L") + " delay " + delay.ToString("0.00") + " s");
                }
            }
        }
    }

    /// <summary>
    /// TNC-LEP-003 S04 EXP-02 — built packages driven by SIMULATED keyboard input against the real motor with Movement_V2
    /// (bindings as in the S03 H09 input tests: W = forward, Left Shift = sprint, C = crouch/slide).
    /// <para>Input harness rules (S04a findings):</para>
    /// <list type="bullet">
    /// <item>Every key change gets its own input update (<see cref="Hold"/> / <see cref="Let"/> yield a frame per key).
    /// <c>InputTestFixture.Press/Release</c> builds a full keyboard state from the device state that has not yet absorbed earlier
    /// queued events, so two changes in one frame lose the first one (H09_11 diagnostic: kb.w=False kb.shift=True).</item>
    /// <item>Focus is relaxed after base.Setup exactly as in the S03 H09 input fixture (the Editor is driven unfocused) and restored in
    /// TearDown; in memory only, never saved.</item>
    /// <item>Before every deselect the player is brought to rest (<see cref="StopAndRest"/>): the deselect's S5 profile switch lets the
    /// motor re-seed its V1 planar velocity from <c>CharacterController.velocity</c> after the teleport (see the S04a report), so a moving
    /// player drifts away from the lab spawn during the settle.</item>
    /// </list>
    /// </summary>
    [Category("LEP003_S04_EXP02")]
    public class Exp02CompressionRunInputTests : InputTestFixture
    {
        Keyboard kb;
        Exp02LabRig rig;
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
            kb = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
            rig = new Exp02LabRig();
        }

        public override void TearDown()
        {
            rig.Cleanup();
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

        int SlideCount { get { return rig.lab.motor.Coordinator.SlideCount; } }

        /// <summary>
        /// Press keys one per frame (same-frame Press calls overwrite each other) and assert each is held after its frame — the
        /// S03 H09 <c>PressHeld</c> pattern. Never calls InputSystem.Update(): that would consume the pressed-this-frame edge before
        /// the motor's Update reads it.
        /// </summary>
        IEnumerator Hold(params KeyControl[] keys)
        {
            foreach (var k in keys)
            {
                Press(k);
                yield return null;
                rig.Sample();
                Assert.IsTrue(k.isPressed, k.name + " is held on the test keyboard" + Diag());
            }
        }

        /// <summary>Release keys one per frame (the S03 H09 <c>ReleaseHeld</c> pattern).</summary>
        IEnumerator Let(params KeyControl[] keys)
        {
            foreach (var k in keys)
            {
                Release(k);
                yield return null;
                rig.Sample();
                Assert.IsFalse(k.isPressed, k.name + " released" + Diag());
            }
        }

        string SlideDiag()
        {
            var mo = rig.lab.motor.Motion;
            return Diag() + " [slide sliding=" + mo.sliding + " lastEnd=" + mo.lastSlideEnd + " sprinting=" + mo.sprinting +
                   " posture=" + mo.posture + " planarSpeed=" + mo.planarSpeed.ToString("F2") + "]";
        }

        /// <summary>
        /// Sprint run-up, then ONE C press edge at <paramref name="pressAtZ"/> (module z). Slide-entry rules (H09 owner, motor :520/:568,
        /// MovementStateCoordinator.Decide): the slide starts only on the frame C goes down (entry = crouchPressed, i.e.
        /// WasPressedThisFrame), and only if grounded, planar speed ≥ 5 m/s, travel within 50° of facing, slope ≤ 45° and outside the
        /// 0.4 s cooldown. So C must be UP during the run-up, W and Shift held, and the slide is checked right after the C frame.
        /// <paramref name="latestZ"/> is the design latest-start line (Exp02Layout.LatestSlideStartZ).
        /// </summary>
        IEnumerator RunUpAndSlide(float pressAtZ, float latestZ, string what)
        {
            Assert.IsFalse(kb.cKey.isPressed, "C is up before the run-up (holding C never starts a slide)" + Diag());
            yield return rig.WatchUntil(() => rig.lab.motor.IsGrounded, 1f, "grounded before the run-up" + Diag());
            int s0 = SlideCount;
            yield return Hold(kb.wKey);
            yield return Hold(kb.leftShiftKey);
            Assert.IsTrue(kb.wKey.isPressed && kb.leftShiftKey.isPressed, "W and Shift held together" + Diag());
            yield return rig.WatchUntil(() => rig.Zm >= pressAtZ, 4f, "sprint run-up to z " + pressAtZ + " (" + what + ")" + Diag());
            Assert.IsTrue(rig.lab.motor.IsGrounded, "grounded at the C press" + SlideDiag());
            Assert.Greater(rig.lab.motor.Motion.planarSpeed, (float)Exp02Layout.SlideEntryMinSpeed, "planar speed ≥ 5 m/s at the C press" + SlideDiag());
            yield return Hold(kb.cKey);                                         // the press edge (W and Shift stay held)
            Assert.IsTrue(kb.wKey.isPressed && kb.leftShiftKey.isPressed, "W and Shift still held when C goes down" + Diag());
            Assert.Greater(SlideCount, s0, "the slide starts on the C press edge (" + what + ")" + SlideDiag());
            Assert.Less(rig.Zm, latestZ, "slide started before the latest-start line " + latestZ + SlideDiag());
        }

        float PlanarSpeed { get { var v = rig.cc.velocity; v.y = 0f; return v.magnitude; } }

        /// <summary>Release every test key and wait until the controller has been at rest (&lt; 0.05 m/s planar) for 5 frames.</summary>
        IEnumerator StopAndRest()
        {
            foreach (var k in new[] { kb.wKey, kb.leftShiftKey, kb.cKey }) if (k.isPressed) { Release(k); yield return null; }
            int still = 0;
            float t = Time.realtimeSinceStartup;
            while (still < 5 && Time.realtimeSinceStartup - t < 3f)
            {
                still = PlanarSpeed < 0.05f ? still + 1 : 0;
                rig.Sample();
                yield return null;
            }
            Assert.GreaterOrEqual(still, 5, "player at rest before the deselect" + Diag());
        }

        IEnumerator DeselectAtRest(string ctx)
        {
            yield return StopAndRest();
            yield return rig.DeselectClean(ctx);
        }

        /// <summary>Device → action → motor chain for failure messages (keys not delivered vs motor not moving).</summary>
        string Diag()
        {
            var inp = rig.lab.input;
            var m = rig.lab.motor;
            return " [diag kb.w=" + kb.wKey.isPressed + " kb.shift=" + kb.leftShiftKey.isPressed + " kb.c=" + kb.cKey.isPressed +
                   " move=" + (inp != null && inp.Move != null ? inp.Move.ReadValue<Vector2>().ToString("F2") : "n/a") +
                   " motor.input=" + m.InputEnabled + " grounded=" + m.IsGrounded + " planar=" + PlanarSpeed.ToString("F2") +
                   " h=" + rig.cc.height.ToString("F2") + " zModule=" + rig.Zm.ToString("F2") + " slides=" + SlideCount +
                   " appFocused=" + Application.isFocused + " bg=" + InputSystem.settings.backgroundBehavior + "]";
        }

        [UnityTest]
        public IEnumerator E02_10_ModuleSolo_WalkEntryToExit_CheckpointsInOrder_ThenFallReturnsToCheckpoint()
        {
            yield return rig.Load();
            yield return rig.Select("ModuleSolo");
            var run = rig.host.run;
            yield return Hold(kb.wKey);
            // S05c: record the largest per-frame step and frame time while walking, and the z at which each checkpoint went active,
            // so a missed trigger is attributable (CharacterController triggers are evaluated only in the physics simulation).
            float maxStep = 0f, maxDt = 0f, lastZ = rig.Zm;
            float zAt2 = float.NaN, zAt3 = float.NaN;
            float t0 = Time.realtimeSinceStartup;
            while (rig.Zm <= 40.6f && Time.realtimeSinceStartup - t0 < 12f)
            {
                yield return null;
                rig.Sample();
                maxStep = Mathf.Max(maxStep, rig.Zm - lastZ);
                maxDt = Mathf.Max(maxDt, Time.deltaTime);
                lastZ = rig.Zm;
                if (run.ActiveCheckpoint != null && run.ActiveCheckpoint.order == 2 && float.IsNaN(zAt2)) zAt2 = rig.Zm;
                if (run.ActiveCheckpoint != null && run.ActiveCheckpoint.order == 3 && float.IsNaN(zAt3)) zAt3 = rig.Zm;
            }
            string walk = $" [walk: max frame step {maxStep:F3} m, max dt {maxDt:F3} s, trigger span {(Exp02Layout.CheckpointDepth + 2 * Exp02Layout.Radius):F2} m, " +
                          $"CP.02 active at z {zAt2:F2}, CP.03 active at z {zAt3:F2}]";
            TestContext.WriteLine("[LEP003 S05c E02_10]" + walk);
            Assert.Greater(rig.Zm, 40.6f, "walked from the entry pad onto the exit apron" + walk + Diag());
            yield return StopAndRest();
            Assert.Greater(rig.minFeetY, -0.1f, "never left the floor");
            Assert.AreEqual(0, run.FallCount);
            // QA S04/S05 minor: the frame step depends on the Editor's frame rate, so it is a DIAGNOSTIC, not an assertion. By design it
            // cannot exceed 6.5 m/s · 0.3333 s = 2.17 m < 2.70 m (L04); if it ever does, the CP assertion below may fail and this says why.
            if (maxStep >= (float)(Exp02Layout.CheckpointDepth + 2 * Exp02Layout.Radius))
                Debug.LogWarning("[LEP003 E02_10] a frame step reached the checkpoint trigger span (environment hitch)" + walk);
            Assert.AreEqual(3, run.ActiveCheckpoint.order, "CP.03 is the active checkpoint" + walk);
            Assert.AreEqual(1, run.checkpoints[1].Activations, "CP.02 activated once");
            Assert.AreEqual(1, run.checkpoints[2].Activations, "CP.03 activated once");

            // nonlethal fall (B-4): off the side over the void → safety catch → back to CP.03
            int hp = rig.lab.health.Current;
            rig.Place(Exp02LabRig.W(8f, 20f, 0.5f));
            yield return Exp02LabRig.Until(() => run.FallCount == 1, 4f, "fall caught");
            yield return rig.Watch(0.5f);
            Assert.Less(rig.DistanceXZ(run.checkpoints[2].RespawnPosition), 0.1f, "respawned at CP.03");
            Assert.AreEqual(0f, rig.lab.motor.transform.position.y, 0.1f, "standing on the module floor");
            Assert.AreEqual(S.Controlled, rig.r.Current);
            Assert.AreEqual(hp, rig.lab.health.Current, "a fall costs no Health");
            yield return DeselectAtRest("after walk + fall");
        }

        [UnityTest]
        public IEnumerator E02_11_Composition_CrouchUnderLoweredCeilingLane_StandUpBlocked_NoSoftlock()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            var c1 = rig.Gate("H09-C1");
            var c2 = rig.Gate("H09-C2");
            Exp02LabRig.Freeze(c1, PistonPhase.Dwell);
            Exp02LabRig.Freeze(c2, PistonPhase.Dwell);
            rig.Place(Exp02LabRig.W(0f, 21.0f));                              // pocket P4, clear of G4 (probe ends at z 19.98)
            yield return Hold(kb.cKey);
            yield return rig.Watch(0.3f);
            Assert.LessOrEqual(rig.cc.height, 1.2f + 1e-3f, "crouched before the lane" + Diag());
            yield return Hold(kb.wKey);
            yield return rig.WatchUntil(() => rig.Zm > 29.0f, 8f, "crouch-walked under C1 to the centre of C2" + Diag());
            yield return Let(kb.wKey);                                          // stop under C2 (crouch speed 2 m/s: ≤ 0.1 m run-on)
            yield return Let(kb.cKey);                                          // then try to stand under the 1.60 m underside
            yield return rig.Watch(0.6f);
            Assert.That(rig.Zm, Is.InRange(28.0f, 30.0f), "still under C2" + Diag());
            Assert.LessOrEqual(rig.cc.height, 1.2f + 1e-3f, "the motor's headroom rule keeps the crouch" + Diag());
            Assert.IsTrue(rig.lab.motor.HeadroomBlocked, "NoHeadroom under C2" + Diag());
            c2.LabStep();                                                       // Dwell → Retract
            c2.LabStep();                                                       // Retract → Idle (2.80 m)
            Assert.AreEqual(PistonPhase.Idle, c2.Phase);
            yield return rig.WatchUntil(() => rig.cc.height >= 2.0f - 1e-3f, 1.0f, "stands within 1 s once C2 is up (no softlock)" + Diag());
            yield return Hold(kb.wKey);
            yield return rig.WatchUntil(() => rig.Zm > 31.0f, 3f, "leaves the lane" + Diag());
            yield return StopAndRest();
            Assert.AreEqual(0, c1.HitsIssued + c2.HitsIssued, "crouch is never hit by a ceiling");
            Assert.AreEqual(0, c1.Halts + c2.Halts);
            Assert.AreEqual(0, rig.overlapFrames);
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            yield return rig.DeselectClean("after crouch lane");
        }

        [UnityTest]
        public IEnumerator E02_12_Composition_SprintSlideUnderLoweredCeiling_ThenCrawlOut()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            var c1 = rig.Gate("H09-C1");
            var c2 = rig.Gate("H09-C2");
            Exp02LabRig.Freeze(c1, PistonPhase.Dwell);
            Exp02LabRig.Freeze(c2, PistonPhase.Dwell);
            Exp02LabRig.Freeze(rig.Gate("H09-G4"), PistonPhase.Idle);           // run-up through the open slot: full sprint speed by z 20
            rig.Place(Exp02LabRig.W(0f, 17.0f));                              // pocket P3 (G3 probe ends at z 14.98)
            // press at z 20.0: a 1.83 m window to the C1 latest start 21.83 (≥ 0.2 s at 9 m/s, robust to slow Editor frames).
            // Sprint slide 11.7 m/s × 0.6736 = 7.88 m → ends ≈ 27.9 (P5), then crouch-crawls under C2 with C held.
            yield return RunUpAndSlide(20.0f, 21.83f, "before C1");
            yield return Let(kb.leftShiftKey);
            yield return rig.WatchUntil(() => rig.Zm > 30.6f, 8f, "slid under C1 and crawled out of C2" + Diag());
            yield return StopAndRest();
            Assert.AreEqual(0, c1.HitsIssued + c2.HitsIssued, "slide is never hit by a ceiling");
            Assert.AreEqual(0, c1.Halts + c2.Halts);
            Assert.AreEqual(0, rig.overlapFrames);
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            yield return rig.DeselectClean("after slide lane");
        }

        [UnityTest]
        public IEnumerator E02_13_Composition_SprintSlideUnderTheClosedSlotG4()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            foreach (var id in new[] { "H09-G1", "H09-G2", "H09-G3", "H09-C1", "H09-C2" }) Exp02LabRig.Freeze(rig.Gate(id), PistonPhase.Idle);
            var g4 = rig.Gate("H09-G4");
            Exp02LabRig.Freeze(g4, PistonPhase.Dwell);
            Assert.AreEqual(0.60f, g4.JawGap, 1e-3f, "slot closed");
            rig.Place(Exp02LabRig.W(0f, 11.5f));
            // press at z 14.5 (G3 frozen open): a 1.53 m window to the G4 latest start 16.03; slide 7.88 m → ends ≈ 22.4 (C1 open).
            yield return RunUpAndSlide(14.5f, 16.03f, "before the G4 slot");
            yield return Let(kb.leftShiftKey);
            yield return rig.WatchUntil(() => rig.Zm > 20.7f, 3f, "slid under the closed slot" + Diag());
            yield return StopAndRest();
            Assert.AreEqual(0, g4.HitsIssued, "a slide passes a closed slot untouched");
            Assert.AreEqual(0, g4.Halts);
            Assert.AreEqual(0, rig.overlapFrames);
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            yield return rig.DeselectClean("after slot slide");
        }

        [UnityTest]
        public IEnumerator E02_14_Composition_JawGateG2_CrossingInsideItsTimingWindow_NoHit()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            var g2 = rig.Gate("H09-G2");
            rig.Place(Exp02LabRig.W(0f, 6.5f));                                 // pocket P1 (never swept)
            yield return rig.WatchUntil(() => g2.Phase == PistonPhase.Retract, 8f, "G2 retracting");
            yield return rig.WatchUntil(() => g2.Phase == PistonPhase.Idle, 2f, "G2 open window starts (Idle 1.2 + Warning 1.0 = 2.2 s)");
            float tOpen = Time.time;
            int hits0 = rig.gates.Sum(g => g.HitsIssued);
            yield return Hold(kb.wKey);
            yield return rig.WatchUntil(() => rig.Zm > 10.4f, 2f, "capsule + skin out of G2 (feet z > 10.40)" + Diag());
            float tClear = Time.time;
            yield return rig.WatchUntil(() => rig.Zm > 11.0f, 1f, "into pocket P2" + Diag());
            yield return Let(kb.wKey);
            Assert.Less(tClear - tOpen, 2.2f, "crossed inside the 2.2 s window (exposure 2.8 m / 6.5 m/s = 0.43 s + start-up)");
            yield return rig.WatchUntil(() => g2.Phase == PistonPhase.Dwell, 4f, "G2 closes behind the player");
            Assert.That(rig.Zm, Is.InRange(10.4f, 12.6f), "waiting in P2, outside G2 and G3");
            Assert.AreEqual(hits0, rig.gates.Sum(g => g.HitsIssued), "no gate touched the player");
            Assert.AreEqual(0, g2.Halts);
            Assert.AreEqual(0, rig.overlapFrames);
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            yield return DeselectAtRest("after jaw crossing");
        }

        /// <summary>
        /// MEASUREMENT (S04a slot finding): a crouch-walk 0.30 m off the lane centre (outside the ±0.09 m fit band) into the CLOSED,
        /// frozen G4 slot. Whether the CharacterController is stopped at the head's front edge or deflected toward the centre and through
        /// the band is recorded, not asserted (the motor's contact sliding is not predictable from source). Asserted: the safety
        /// properties that must hold either way — no head overlap, no hit while the slot is static, no Health loss, and the player can
        /// stand within 1 s afterwards (no softlock).
        /// </summary>
        [UnityTest]
        public IEnumerator E02_15_Composition_OffCentreCrouchWalkIntoClosedSlot_RecordsOutcome_NoSoftlock()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            foreach (var id in new[] { "H09-G1", "H09-G2", "H09-G3", "H09-C1", "H09-C2" }) Exp02LabRig.Freeze(rig.Gate(id), PistonPhase.Idle);
            var g4 = rig.Gate("H09-G4");
            Exp02LabRig.Freeze(g4, PistonPhase.Dwell);
            rig.Place(Exp02LabRig.W(0.30f, 16.5f));                             // pocket P3, 0.30 m right of centre
            yield return Hold(kb.cKey);
            yield return rig.Watch(0.3f);
            yield return Hold(kb.wKey);
            yield return rig.Watch(3.0f);                                       // unobstructed this would be ≈ 6 m at 2 m/s
            yield return Let(kb.wKey);
            float z = rig.Zm, x = rig.lab.motor.transform.position.x;
            bool passed = z > 20.4f;
            TestContext.WriteLine($"[LEP003 S04a slot finding] off-centre crouch-walk at x 0.30: final x {x:F3}, module z {z:F3} → " +
                                  (passed ? "PASSED under the closed slot (deflected into the centre band)" : "STOPPED before the slot"));
            Debug.Log($"[LEP003 S04a slot finding] crouch x0=0.30 → x {x:F3} z {z:F3} passed={passed}");
            Assert.IsTrue(passed || z < 18.0f, "never left standing inside the slot span (z 18–20.4): z " + z + Diag());
            yield return Let(kb.cKey);
            yield return rig.WatchUntil(() => rig.cc.height >= 2.0f - 1e-3f, 1.0f, "stands within 1 s (no softlock)" + Diag());
            Assert.AreEqual(0, g4.HitsIssued, "a static (Dwell) slot never hits");
            Assert.AreEqual(0, rig.overlapFrames, "no head overlap");
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            yield return DeselectAtRest("after off-centre crouch");
        }

        // ---- QA S04/S05 M3: end-to-end with all six gates LIVE (preset L), real input, crouch lane under cycling ceilings ----

        /// <summary>
        /// Go when the gate's heads are at rest and the remaining open time (rest of Idle + the whole 1.0 s Warning) is at least 1.6 s;
        /// a crossing needs ≤ 1.1 s (worst: 6.4 m from the start anchor to clear G1 at 6.5 m/s + start-up; pocket to pocket ≈ 0.85 s).
        /// Reports the game time at which the open window ends (Advance starts).
        /// </summary>
        IEnumerator WaitOpen(H09PistonCrusher g, System.Action<float> windowEnd)
        {
            float w = (float)Exp02Layout.StepSeconds(Exp02Layout.WarningSeconds);
            yield return rig.WatchUntil(() => g.Phase == PistonPhase.Idle && g.LabPhaseRemaining >= 0f && g.LabPhaseRemaining + w >= 1.6f,
                                        9f, g.pieceId + " open with ≥ 1.6 s left" + Diag());
            windowEnd(Time.time + g.LabPhaseRemaining + w);
        }

        /// <summary>
        /// QA S04/S05 M3: the whole Composition with every gate cycling live on preset L and real keyboard input. Jaws G1–G3 and the
        /// slot G4 are crossed standing from pocket to pocket inside their open windows; the ceiling lane C1–C2 is crossed CROUCHED,
        /// each entered on a Warning so the head descends over the crouched player (the 0.03 m sweep-top/probe margin case).
        /// Expected: 0 hits, 0 halts, no head overlap, CP.01–03 progression, exit apron reached, under 60 s of play.
        /// </summary>
        [UnityTest]
        public IEnumerator E02_16_Composition_EndToEnd_AllGatesLive_PocketWaits_CrouchUnderCyclingCeilings_NoHit()
        {
            yield return rig.Load();
            yield return rig.Select("Composition");
            var run = rig.host.run;
            var wave = rig.host.GetComponentInChildren<Exp02WaveConfig>(true);
            Assert.AreEqual(Exp02WaveConfig.Preset.GreenWaveL, wave.preset, "preset L");
            Assert.AreSame(run.checkpoints[0], run.ActiveCheckpoint, "CP.01 active at the start");
            Assert.Less(rig.DistanceXZ(Exp02LabRig.EntryAnchor), 0.06f, "starts on the entry pad");
            foreach (var g in rig.gates) Assert.IsFalse(g.LabPaused, g.pieceId + " live");
            var c1 = rig.Gate("H09-C1");
            var c2 = rig.Gate("H09-C2");
            int lowC1 = 0, lowC2 = 0;
            // crouched capsule centre inside a ceiling head span while that head is below a STANDING head (2.02 m)
            rig.extra = () =>
            {
                float z = rig.Zm;
                bool low = rig.cc.enabled && rig.cc.height <= 1.2f + 1e-3f;
                if (low && Mathf.Abs(z - 24f) < 1.0f && c1.CeilingUnderside < 2.02f) lowC1++;
                if (low && Mathf.Abs(z - 29f) < 1.0f && c2.CeilingUnderside < 2.02f) lowC2++;
            };
            float tStart = Time.time;

            // 1) jaws G1–G3 and the slot G4, standing, pocket to pocket, each inside its open window
            float[] pockets = { 6.5f, 11.5f, 16.5f, 21.5f };
            for (int i = 0; i < 4; i++)
            {
                var d = Exp02Layout.Gates[i];
                var g = rig.Gate(d.id);
                float end = 0f;
                yield return WaitOpen(g, v => end = v);
                yield return Hold(kb.wKey);
                yield return rig.WatchUntil(() => rig.Zm > (float)d.z + 1.4f, 2.5f, "cleared " + d.id + Diag());
                Assert.Less(Time.time, end, d.id + " cleared before its Advance (open window)" + Diag());
                float target = pockets[i];
                yield return rig.WatchUntil(() => rig.Zm >= target - 1.0f, 2f, "towards the next pocket" + Diag());
                yield return Let(kb.wKey);
                yield return rig.WatchUntil(() => PlanarSpeed < 0.05f, 2f, "stopped" + Diag());
                Assert.That(rig.Zm, Is.InRange((float)d.z + 1.4f, (float)Exp02Layout.Gates[i + 1].z - 1.4f),
                            "waiting inside the never-swept pocket after " + d.id + Diag());
            }

            // 2) ceiling lane crouched while C1 and C2 keep cycling: enter each on a Warning so the head comes down over the player
            yield return Hold(kb.cKey);
            yield return rig.Watch(0.3f);
            Assert.LessOrEqual(rig.cc.height, 1.2f + 1e-3f, "crouched in P4" + Diag());
            yield return rig.WatchUntil(() => c1.Phase == PistonPhase.Warning && c1.LabPhaseRemaining > 0.5f, 9f, "C1 Warning" + Diag());
            yield return Hold(kb.wKey);
            yield return rig.WatchUntil(() => rig.Zm >= 26.1f, 5f, "crouch-walked under C1 into P5" + Diag());
            yield return Let(kb.wKey);
            yield return rig.Watch(0.2f);
            Assert.That(rig.Zm, Is.InRange(25.4f, 27.6f), "waiting crouched in P5" + Diag());
            yield return rig.WatchUntil(() => c2.Phase == PistonPhase.Warning && c2.LabPhaseRemaining > 0.5f, 9f, "C2 Warning" + Diag());
            yield return Hold(kb.wKey);
            yield return rig.WatchUntil(() => rig.Zm >= 31.0f, 5f, "crouch-walked under C2" + Diag());
            yield return Let(kb.cKey);                                          // stand in the open exit run, keep walking
            yield return rig.WatchUntil(() => rig.Zm > 40.6f, 5f, "exit apron reached" + Diag());
            float played = Time.time - tStart;
            yield return StopAndRest();
            rig.extra = null;

            string sum = $" [played {played:F1} s, lowUnderC1 {lowC1} frames, lowUnderC2 {lowC2} frames, hits {rig.gates.Sum(g => g.HitsIssued)}, " +
                         $"halts {rig.gates.Sum(g => g.Halts)}, cycles [{string.Join(",", rig.gates.Select(g => g.CyclesStarted))}]]";
            TestContext.WriteLine("[LEP003 S04 E02_16]" + sum);
            Assert.Less(played, 60f, "under 60 s of play" + sum);
            Assert.Greater(lowC1, 0, "was crouched under C1 while it was lowered below a standing head" + sum);
            Assert.Greater(lowC2, 0, "was crouched under C2 while it was lowered below a standing head" + sum);
            foreach (var g in rig.gates)
            {
                Assert.GreaterOrEqual(g.CyclesStarted, 2, g.pieceId + " was cycling live" + sum);
                Assert.AreEqual(0, g.HitsIssued, g.pieceId + " never hit the player" + sum);
                Assert.AreEqual(0, g.Halts + g.DownHolds, g.pieceId + " never halted on the player" + sum);
                Assert.AreEqual(0, g.EntrapmentGuardTrips, g.pieceId + sum);
            }
            Assert.AreEqual(0, rig.overlapFrames, "no head ever overlapped the capsule");
            Assert.AreEqual(rig.lab.health.Max, rig.lab.health.Current);
            Assert.AreEqual(S.Controlled, rig.r.Current);
            Assert.AreEqual(0, run.FallCount);
            Assert.AreEqual(3, run.ActiveCheckpoint.order, "CP.03 active at the end");
            Assert.AreEqual(1, run.checkpoints[1].Activations, "CP.02 activated");
            Assert.AreEqual(1, run.checkpoints[2].Activations, "CP.03 activated");
            yield return rig.DeselectClean("after the live end-to-end run");
        }
    }
}
