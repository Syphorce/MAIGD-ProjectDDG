using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests.Integ003
{
    /// <summary>
    /// TNC-INTEG-003 F03 (VS24-02..06, PP26-05/06): truthful cannon cues + D1/D2 regressions. Derived from the order's
    /// acceptance text: cues come from real simulation events in the order Warn → Fire (→ Lock for the snapshot family,
    /// → Homing for the homing family) → End; one Fire per launch; snapshot never retargets after lock; homing bounded;
    /// no stale markers after restart/ClearAll; no unwarned deploy after a retract (D1); no endless warning for a disabled
    /// cannon (D2). EditMode, no scene, each test well under 1 s.
    /// </summary>
    public class CannonCueTests
    {
        readonly List<CannonCue> cues = new List<CannonCue>();
        CannonCueTracker tracker;
        readonly List<Object> created = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            cues.Clear();
            tracker = new CannonCueTracker(c => cues.Add(c));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        static CannonCuePhase[] Phases(List<CannonCue> list)
        {
            var a = new CannonCuePhase[list.Count];
            for (int i = 0; i < list.Count; i++) a[i] = list[i].Phase;
            return a;
        }

        int Begin(HazardSteering family, HazardKind kind, string id = "c1") =>
            tracker.BeginShot(family, kind, id, null, Vector3.zero, 1f, 0.9f);

        // ---- event ordering ----

        [Test]
        public void Linear_Ordering_WarnThenFireThenEnd_NoLockNoHoming()
        {
            var p = new object();
            int s = Begin(HazardSteering.Linear, HazardKind.Cube);
            tracker.Launched(s, p, Vector3.one, null, 7f, false);
            tracker.ProjectileFinished(p, Vector3.zero, blocked: false);
            CollectionAssert.AreEqual(new[] { CannonCuePhase.Warn, CannonCuePhase.Fire, CannonCuePhase.End }, Phases(cues));
            Assert.AreEqual(CannonCueEndReason.Finished, cues[2].EndReason);
            foreach (var c in cues) Assert.AreEqual(s, c.ShotId, "all phases carry the same shot id");
            Assert.AreEqual(0, tracker.OpenShots);
        }

        [Test]
        public void Snapshot_Ordering_WarnFireLock_LockAtTheSameLaunchCall_AtTheCapturedPoint()
        {
            var p = new object();
            var snapshot = new Vector3(3f, 0.9f, 4f);
            int s = Begin(HazardSteering.TargetSnapshot, HazardKind.HalfMoon);
            tracker.Launched(s, p, Vector3.zero, snapshot, 6f, false);
            CollectionAssert.AreEqual(new[] { CannonCuePhase.Warn, CannonCuePhase.Fire, CannonCuePhase.Lock }, Phases(cues),
                                      "Lock is raised by the same launch callback as Fire, immediately after it");
            Assert.AreEqual(snapshot, cues[2].Position, "Lock reports the aim captured at launch");
            tracker.ProjectileFinished(p, Vector3.zero, blocked: true);
            Assert.AreEqual(CannonCuePhase.End, cues[3].Phase);
            Assert.AreEqual(CannonCueEndReason.Blocked, cues[3].EndReason);
        }

        [Test]
        public void Homing_Ordering_WarnFireHoming_ForTheWholeLifetimeWhenHomingSecondsIsZero()
        {
            var p = new object();
            int s = Begin(HazardSteering.BoundedHoming, HazardKind.Cone);
            tracker.Launched(s, p, Vector3.zero, null, 7f, homingIsTimed: false);
            CollectionAssert.AreEqual(new[] { CannonCuePhase.Warn, CannonCuePhase.Fire, CannonCuePhase.Homing }, Phases(cues));
            Assert.AreEqual(7f, cues[2].Seconds, 1e-5f);
            Assert.IsFalse(tracker.HasTimedHoming);
            tracker.ProjectileFinished(p, Vector3.zero, false);
            Assert.AreEqual(CannonCuePhase.End, cues[3].Phase);
        }

        [Test]
        public void TimedHoming_EndsWhenTheFlightStopsSteering_AndTheLaterFinishAddsNoSecondEnd()
        {
            var p = new object();
            int s = Begin(HazardSteering.BoundedHoming, HazardKind.Cone);
            tracker.Launched(s, p, Vector3.zero, null, 2f, homingIsTimed: true);
            Assert.IsTrue(tracker.HasTimedHoming);
            float age = 1.9f;
            tracker.TickHoming(o => age);
            Assert.AreEqual(3, cues.Count, "still homing at 1.9 s");
            age = 2.0f;
            tracker.TickHoming(o => age);
            Assert.AreEqual(CannonCuePhase.End, cues[3].Phase);
            Assert.AreEqual(CannonCueEndReason.HomingStopped, cues[3].EndReason);
            tracker.ProjectileFinished(p, Vector3.zero, false);
            Assert.AreEqual(4, cues.Count, "exactly one End per shot");
            Assert.IsFalse(tracker.HasTimedHoming);
        }

        [Test]
        public void OneFirePerLaunch_ASecondLaunchReportForTheSameShotIsIgnored()
        {
            int s = Begin(HazardSteering.Linear, HazardKind.Cube);
            Assert.IsTrue(tracker.Launched(s, new object(), Vector3.zero, null, 7f, false));
            Assert.IsFalse(tracker.Launched(s, new object(), Vector3.zero, null, 7f, false));
            Assert.IsFalse(tracker.Launched(999, new object(), Vector3.zero, null, 7f, false), "unknown shot: nothing raised");
            int fires = 0;
            foreach (var c in cues) if (c.Phase == CannonCuePhase.Fire) fires++;
            Assert.AreEqual(1, fires);
        }

        [Test]
        public void TwoShots_AreCorrelatedIndependently_ByShotIdAndProjectile()
        {
            var pa = new object(); var pb = new object();
            int a = Begin(HazardSteering.Linear, HazardKind.Cube, "a");
            int b = Begin(HazardSteering.TargetSnapshot, HazardKind.HalfMoon, "b");
            Assert.AreNotEqual(a, b);
            tracker.Launched(b, pb, Vector3.zero, Vector3.one, 6f, false);
            tracker.Launched(a, pa, Vector3.zero, null, 7f, false);
            tracker.ProjectileFinished(pa, Vector3.zero, false);
            Assert.AreEqual(1, tracker.OpenShots);
            var last = cues[cues.Count - 1];
            Assert.AreEqual(CannonCuePhase.End, last.Phase);
            Assert.AreEqual("a", last.CannonId);
        }

        // ---- no stale markers: ClearAll / restart / disable ----

        [Test]
        public void WarningReleasedBeforeLaunch_EndsCancelled_ReleaseAfterLaunchIsANoOp()
        {
            int cancelled = Begin(HazardSteering.Linear, HazardKind.Cube);
            tracker.WarningReleased(cancelled); // ClearAll during the warning
            Assert.AreEqual(CannonCuePhase.End, cues[1].Phase);
            Assert.AreEqual(CannonCueEndReason.Cancelled, cues[1].EndReason);

            var p = new object();
            int fired = Begin(HazardSteering.Linear, HazardKind.Cube);
            tracker.Launched(fired, p, Vector3.zero, null, 7f, false);
            int before = cues.Count;
            tracker.WarningReleased(fired); // the normal release right after the launch
            Assert.AreEqual(before, cues.Count, "a launched shot is not cancelled by its own warning release");
            Assert.AreEqual(1, tracker.OpenShots);
        }

        [Test]
        public void EndAll_ClosesEveryOpenShotExactlyOnce()
        {
            var p = new object();
            Begin(HazardSteering.Linear, HazardKind.Cube);
            int s2 = Begin(HazardSteering.BoundedHoming, HazardKind.Cone);
            tracker.Launched(s2, p, Vector3.zero, null, 2f, homingIsTimed: true);
            tracker.EndAll(CannonCueEndReason.Reset);
            Assert.AreEqual(0, tracker.OpenShots);
            Assert.IsFalse(tracker.HasTimedHoming);
            int ends = 0;
            foreach (var c in cues) if (c.Phase == CannonCuePhase.End) ends++;
            Assert.AreEqual(2, ends);
            // Warn, Warn, Fire, Homing, End, End: a later finish or a second reset raises nothing more.
            tracker.ProjectileFinished(p, Vector3.zero, false);
            tracker.EndAll(CannonCueEndReason.Reset);
            Assert.AreEqual(6, cues.Count, "no further events");
        }

        // ---- true warning time (incl. the deploy lead) ----

        [Test]
        public void WarnSeconds_FirstShotFromAHiddenCannon_IncludesTheDeployLead()
        {
            // Data (TEMP assets): Cube/Cone warn 0.9 s, cue lead 0.6 s, deploy 0.35 s, retry 0.2 s: armed at 0.95 s -> fires at 1.1 s.
            float cube = CannonCueTiming.PredictLaunchSeconds(0.9f, 0.2f, CannonMount.MountState.Hidden, 0f, 0.6f, 0.35f);
            Assert.AreEqual(1.1f, cube, 1e-4f, "the first Cube/Cone shot is really ~1.1 s, not the 0.9 s in data");
            // Half-Moon warn 1.2 s: armed at 0.95 s, fires on time.
            float half = CannonCueTiming.PredictLaunchSeconds(1.2f, 0.2f, CannonMount.MountState.Hidden, 0f, 0.6f, 0.35f);
            Assert.AreEqual(1.2f, half, 1e-4f);
            // Already out: exactly the data warning.
            Assert.AreEqual(0.9f, CannonCueTiming.PredictLaunchSeconds(0.9f, 0.2f, CannonMount.MountState.Armed, 0f, 0f, 0.35f), 1e-4f);
            // Mid-deploy with 0.1 s left: on time.
            Assert.AreEqual(0.9f, CannonCueTiming.PredictLaunchSeconds(0.9f, 0.2f, CannonMount.MountState.Deploying, 0.1f, 0f, 0.35f), 1e-4f);
            // Retracting with 0.5 s left: hidden at 0.5, first check at 0.9 redeploys, armed 1.25 -> fires 1.3.
            Assert.AreEqual(1.3f, CannonCueTiming.PredictLaunchSeconds(0.9f, 0.2f, CannonMount.MountState.Retracting, 0.5f, 0f, 0.35f), 1e-4f);
        }

        [Test]
        public void WarnCue_CarriesThePredictedLaunchTime_AndTheDataWarning()
        {
            tracker.BeginShot(HazardSteering.Linear, HazardKind.Cube, "c", null, new Vector3(1f, 2f, 3f), 1.1f, 0.9f);
            Assert.AreEqual(CannonCuePhase.Warn, cues[0].Phase);
            Assert.AreEqual(1.1f, cues[0].WarnSeconds, 1e-5f);
            Assert.AreEqual(0.9f, cues[0].Seconds, 1e-5f);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), cues[0].Position, "Warn is placed at the mount cue (the real plate)");
        }

        // ---- flight truth (existing HazardFlight API) ----

        [Test]
        public void Snapshot_DirectionNeverChangesAfterLock_EvenWhenThePlayerMoves()
        {
            var muzzle = new Vector3(0f, 1.5f, 0f);
            var body = new Vector3(5f, 0.9f, 5f);
            var f = new HazardFlight(HazardSteering.TargetSnapshot, muzzle, body - muzzle, body, 5f, 6f, 120f, 0f, full3D: true);
            var locked = f.Direction;
            Assert.AreEqual(body, f.SnapshotTarget.Value, "the lock point is the body point at launch");
            for (int i = 0; i < 60; i++)
            {
                f.Step(0.05f, new Vector3(-8f + i, 0.9f, 3f)); // player keeps moving
                Assert.Less(Vector3.Angle(locked, f.Direction), 1e-3f, "no retargeting after the lock");
            }
        }

        [Test]
        public void Homing_TurnsNoFasterThanTheCap_AndKeepsItsSpeed()
        {
            const float cap = 120f, dt = 0.02f, speed = 2.8f;
            var f = new HazardFlight(HazardSteering.BoundedHoming, Vector3.zero, Vector3.forward, new Vector3(0f, 0f, 10f), speed, 7f, cap, 0f, full3D: true);
            var player = new Vector3(10f, 0f, -2f); // far off-axis: the flight wants to turn hard
            for (int i = 0; i < 100; i++)
            {
                var before = f.Direction; var pos = f.Position;
                f.Step(dt, player);
                Assert.LessOrEqual(Vector3.Angle(before, f.Direction), cap * dt + 1e-3f, "turn bounded by maxTurnRateDegrees");
                Assert.AreEqual(speed * dt, Vector3.Distance(pos, f.Position), 1e-4f, "constant speed");
            }
        }

        // ---- D1 / D2 regressions ----

        [Test]
        public void D1_RetractWhileHidden_CancelsThePendingDeploy()
        {
            var go = new GameObject("D1_Cannon"); created.Add(go);
            var m = go.AddComponent<CannonMount>();
            Assert.AreEqual(CannonMount.MountState.Hidden, m.State);
            m.ScheduleDeploy(0.6f); // a warning started (cue lead)
            Assert.IsTrue(m.IsDeployScheduled);
            m.BeginRetract();       // wave end / defeat inside the lead
            Assert.IsFalse(m.IsDeployScheduled, "no deploy may happen later without a warning");
            Assert.AreEqual(CannonMount.MountState.Hidden, m.State);
            Assert.IsTrue(float.IsPositiveInfinity(m.DeployLeadRemaining));
        }

        [Test]
        public void D2_FindSkipsADisabledCannon_AndReportsItAsDisabled()
        {
            var root = new GameObject("D2_Registry"); created.Add(root);
            var registry = root.AddComponent<CannonRegistry>();
            var profile = ScriptableObject.CreateInstance<CannonProfile>(); created.Add(profile);
            var model = new GameObject("D2_Model"); created.Add(model);
            new GameObject("gunpoint").transform.SetParent(model.transform, false);
            profile.cubePrefab = model;
            registry.profile = profile;
            var level = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>(); created.Add(level);
            level.cannons.Add(new PlacedCannon { cannonId = "on", enabled = true, label = "on", family = HazardKind.Cube, position = new Vector3(0f, -50f, 0f) });
            level.cannons.Add(new PlacedCannon { cannonId = "off", enabled = false, label = "off", family = HazardKind.Cube, position = new Vector3(5f, -50f, 0f) });
            registry.Build(level);

            Assert.IsNotNull(registry.Find("on"));
            Assert.IsNull(registry.Find("off"), "a disabled cannon can never deploy, so a bound shot must not be started on it");
            Assert.IsTrue(registry.IsDisabled("off"));
            Assert.IsFalse(registry.IsDisabled("on"));
            Assert.IsFalse(registry.IsDisabled("missing"));
        }

        [Test]
        public void D2_AnInactiveCannon_CanNeverFire_SoItsPendingShotIsAbandoned()
        {
            var go = new GameObject("D2_Inactive"); created.Add(go);
            var m = go.AddComponent<CannonMount>();
            Assert.IsTrue(HazardSpawner.CanEverFire(m));
            go.SetActive(false);
            Assert.IsFalse(HazardSpawner.CanEverFire(m), "the warning-extension loop must abandon instead of waiting forever");
            Assert.IsFalse(HazardSpawner.CanEverFire(null));
        }

        // ---- presenter state machine (pure board) ----

        static CannonCue Cue(int shot, CannonCuePhase phase, HazardSteering fam, HazardKind kind) =>
            new CannonCue(shot, phase, fam, kind, "c" + shot, Vector3.zero, 0f, 0f,
                          phase == CannonCuePhase.End ? CannonCueEndReason.Finished : CannonCueEndReason.None, null);

        [Test]
        public void Board_ShowsADistinctNeutralChipPerFamily_ThroughEachPhase()
        {
            var b = new CannonCueBoard();
            b.Apply(Cue(1, CannonCuePhase.Warn, HazardSteering.Linear, HazardKind.Cube));
            b.Apply(Cue(2, CannonCuePhase.Warn, HazardSteering.TargetSnapshot, HazardKind.HalfMoon));
            b.Apply(Cue(3, CannonCuePhase.Warn, HazardSteering.BoundedHoming, HazardKind.Cone));
            Assert.IsTrue(b.TryGetChip(HazardSteering.Linear, out var l)); Assert.AreEqual("LINEAR — WARNING", l.Text);

            b.Apply(Cue(1, CannonCuePhase.Fire, HazardSteering.Linear, HazardKind.Cube));
            b.Apply(Cue(2, CannonCuePhase.Fire, HazardSteering.TargetSnapshot, HazardKind.HalfMoon));
            b.Apply(Cue(2, CannonCuePhase.Lock, HazardSteering.TargetSnapshot, HazardKind.HalfMoon));
            b.Apply(Cue(3, CannonCuePhase.Fire, HazardSteering.BoundedHoming, HazardKind.Cone));
            b.Apply(Cue(3, CannonCuePhase.Homing, HazardSteering.BoundedHoming, HazardKind.Cone));
            b.TryGetChip(HazardSteering.Linear, out l);
            b.TryGetChip(HazardSteering.TargetSnapshot, out var h);
            b.TryGetChip(HazardSteering.BoundedHoming, out var c);
            Assert.AreEqual("LINEAR — FIRING", l.Text);
            Assert.AreEqual("HALF-MOON — LOCKED", h.Text);
            Assert.AreEqual("CONE — HOMING", c.Text);
            Assert.AreNotEqual(l.Text, h.Text); Assert.AreNotEqual(h.Text, c.Text); Assert.AreNotEqual(l.Text, c.Text);
            Assert.AreEqual(HazardKind.HalfMoon, h.Kind, "the chip uses the family's existing silhouette glyph");
        }

        [Test]
        public void Board_EndRemovesTheChip_AndAPendingWarningOutranksAShotInFlight()
        {
            var b = new CannonCueBoard();
            b.Apply(Cue(1, CannonCuePhase.Warn, HazardSteering.Linear, HazardKind.Cube));
            b.Apply(Cue(1, CannonCuePhase.Fire, HazardSteering.Linear, HazardKind.Cube));
            b.Apply(Cue(2, CannonCuePhase.Warn, HazardSteering.Linear, HazardKind.Cube));
            Assert.IsTrue(b.TryGetChip(HazardSteering.Linear, out var chip));
            Assert.AreEqual(CannonCuePhase.Warn, chip.Phase);
            Assert.AreEqual(2, chip.Count);
            b.Apply(Cue(2, CannonCuePhase.End, HazardSteering.Linear, HazardKind.Cube));
            b.Apply(Cue(1, CannonCuePhase.End, HazardSteering.Linear, HazardKind.Cube));
            Assert.IsFalse(b.TryGetChip(HazardSteering.Linear, out _));
            Assert.IsTrue(b.IsEmpty);
            int v = b.Version;
            b.Apply(Cue(42, CannonCuePhase.End, HazardSteering.Linear, HazardKind.Cube));
            Assert.AreEqual(v, b.Version, "an End for an unknown shot changes nothing");
        }

        [Test]
        public void Board_LateFireOrderIgnored_LockIsNotDowngradedByAFire()
        {
            var b = new CannonCueBoard();
            b.Apply(Cue(1, CannonCuePhase.Lock, HazardSteering.TargetSnapshot, HazardKind.HalfMoon));
            b.Apply(Cue(1, CannonCuePhase.Fire, HazardSteering.TargetSnapshot, HazardKind.HalfMoon));
            b.Apply(Cue(1, CannonCuePhase.Warn, HazardSteering.TargetSnapshot, HazardKind.HalfMoon));
            b.TryGetChip(HazardSteering.TargetSnapshot, out var chip);
            Assert.AreEqual(CannonCuePhase.Lock, chip.Phase);
        }

        [Test]
        public void Board_RestartClearsEverything_AndHasNoClockToAdvanceWhilePaused()
        {
            var b = new CannonCueBoard();
            b.Apply(Cue(1, CannonCuePhase.Warn, HazardSteering.Linear, HazardKind.Cube));
            b.Apply(Cue(2, CannonCuePhase.Fire, HazardSteering.BoundedHoming, HazardKind.Cone));
            int v = b.Version;
            // Paused (timeScale 0): no events arrive, so the board must hold exactly what it shows; it has no Tick/clock.
            Assert.IsNull(typeof(CannonCueBoard).GetMethod("Tick"), "the board must not have its own timer");
            Assert.AreEqual(v, b.Version);
            Assert.AreEqual(2, b.LiveShots);
            b.Clear(); // RestartController.Restarted
            Assert.IsTrue(b.IsEmpty);
            foreach (var f in CannonCueBoard.Families) Assert.IsFalse(b.TryGetChip(f, out _), $"{f} chip cleared on restart");
            Assert.Greater(b.Version, v, "the view refreshes after a restart");
        }

        [Test]
        public void Presenter_ResetCues_ClearsItsBoard_AndShowsNothingAfterwards()
        {
            var go = new GameObject("CueHud"); created.Add(go);
            var p = go.AddComponent<CannonCuePresenter>();
            p.Board.Apply(Cue(1, CannonCuePhase.Warn, HazardSteering.TargetSnapshot, HazardKind.HalfMoon));
            Assert.AreEqual("HALF-MOON — WARNING", p.ChipTextFor(HazardSteering.TargetSnapshot));
            p.ResetCues();
            Assert.AreEqual("", p.ChipTextFor(HazardSteering.TargetSnapshot));
            Assert.IsTrue(p.Board.IsEmpty);
        }
    }
}
