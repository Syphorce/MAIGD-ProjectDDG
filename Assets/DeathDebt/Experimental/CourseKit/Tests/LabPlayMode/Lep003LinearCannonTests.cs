using System.Collections;
using System.Collections.Generic;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Experimental.CourseKit.Hazards;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 S05 — EXP-01 Linear Cannon in the real CharacterLab. ASSUMES the orchestrator has built the EXP-01 packages into the
    /// scene (Lep003Hooks.PlaceLinearCannon → <see cref="Lep003LinearCannon"/> under the Composition package's Hazards root).
    /// The cannon is found by type under the selected package. Each test selects the package through the lab (S0–S9), then drives
    /// the cannon with its lab API (PAUSE / TRIGGER / STEP) and reads the outcome from the real lab handler, PlayerHealth, ragdoll
    /// and CourseActor. Nothing is saved. Test-only runtime field changes (zone gate off, phase lock off) are disclosed per test.
    /// Budget: each test ≤ ~45 s simulated; fixture well under 240 s (QA-003).
    /// </summary>
    [Category("LEP003_S05_EXP01")]
    public class Lep003LinearCannonTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";

        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        IHazardLabSelectable pkg;
        Lep003LinearCannon cannon;

        int courseImpactedEvents, penaltyResolved, hazardAccepted, damagedEvents;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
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
            yield return null;

            pkg = null; cannon = null;
            foreach (var s in HazardLabController.Selectables())
            {
                var c = s as Component;
                var found = c != null ? c.GetComponentInChildren<Lep003LinearCannon>(true) : null;
                if (found == null) continue;
                if (pkg == null || s.Mode == LabMode.Composition) { pkg = s; cannon = found; }
            }
            Assert.IsNotNull(cannon, "no selectable package contains a Lep003LinearCannon: build EXP-01 into CharacterLab first (S05 hook)");

            courseImpactedEvents = penaltyResolved = hazardAccepted = damagedEvents = 0;
            actor.Impacted += OnCourseImpacted;
            lab.health.HitResolved += OnHitResolved;
            lab.health.Damaged += OnDamaged;
        }

        void OnCourseImpacted(CourseImpact i, ImpactDecision d) { courseImpactedEvents++; }
        void OnHitResolved(HitResult res, HitSource src)
        {
            if (src == HitSource.Penalty) penaltyResolved++;
            if (src == HitSource.Hazard && res.Accepted) hazardAccepted++;
        }
        void OnDamaged(int amount, string cause) { damagedEvents++; }

        [TearDown]
        public void Unhook()
        {
            if (actor != null) actor.Impacted -= OnCourseImpacted;
            if (lab != null && lab.health != null) { lab.health.HitResolved -= OnHitResolved; lab.health.Damaged -= OnDamaged; }
            Time.timeScale = 1f;
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Seconds(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        IEnumerator Until(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        /// <summary>Select the cannon's package, freeze the cannon, pause every other steppable hazard (H10), arm.</summary>
        IEnumerator SelectAndPrepare(bool phaseLock, bool zoneGate, HazardLabProfile.HitPreset preset)
        {
            Assert.IsTrue(lab.Select(pkg, "S05 test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation\n" + lab.LastIsolationReport);
            cannon.LabPaused = true;
            foreach (var st in ((Component)pkg).GetComponentsInChildren<IHazardLabSteppable>(true))
                if (!ReferenceEquals(st, cannon)) st.LabPaused = true;   // H10 paused = no floor impacts during the cannon checks
            if (!pkg.LabArmed) pkg.SetLabArmed(true);                 // Composition is already armed at S8; Solo waits for the panel
            cannon.phaseLock = phaseLock;   // TEST-ONLY runtime change (not saved)
            cannon.zoneGate = zoneGate;     // TEST-ONLY runtime change (not saved)
            lab.SetPreset(preset);
            yield return Frames(2);
            Assert.AreNotEqual(Lep003CannonPhase.Off, cannon.Phase, "cannon armed");
            Assert.AreEqual(0, cannon.BlockedLaunches, "lab hit handler owns the registry slot");
            Assert.IsTrue(lab.HandlerInstalled, "lab hit handler installed (the ONE policy path)");
        }

        /// <summary>A standing spot in front of the cannon with ground, a clear 2.0 m capsule and a clear line from BOTH muzzles.</summary>
        bool FindTestPoint(bool preferFar, out Vector3 point)
        {
            var root = cannon.transform;
            var fwd = root.forward; fwd.y = 0f; fwd.Normalize();
            var right = Vector3.Cross(Vector3.up, fwd);
            float[] dists = preferFar ? new[] { 9f, 8f, 7f, 6f, 5f, 4f } : new[] { 4f, 5f, 6f, 7f, 8f, 3f };
            float[] lats = { 0f, 1f, -1f, 2f, -2f };
            var overlap = new Collider[32];
            foreach (var d in dists)
                foreach (var lat in lats)
                {
                    var p = root.position + fwd * d + right * lat;
                    if (!Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (hit.collider.transform.IsChildOf(lab.motor.transform) || Mathf.Abs(hit.point.y - root.position.y) > 0.6f) continue;
                    var g = hit.point;
                    int n = Physics.OverlapCapsuleNonAlloc(g + Vector3.up * 0.4f, g + Vector3.up * 1.65f, 0.35f, overlap, ~0, QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    for (int i = 0; i < n && !blocked; i++) blocked = !overlap[i].transform.IsChildOf(lab.motor.transform);
                    if (blocked) continue;
                    if (!LineClear(g, root)) continue;
                    point = g;
                    return true;
                }
            point = default;
            return false;
        }

        bool LineClear(Vector3 feet, Transform root)
        {
            var pivot = cannon.aimPivot != null ? cannon.aimPivot : root;
            var flat = feet - pivot.position; flat.y = 0f;
            var look = Quaternion.LookRotation(flat.normalized, Vector3.up);
            foreach (var m in cannon.muzzles)
            {
                var local = pivot.InverseTransformPoint(m.position);
                var from = pivot.position + look * Vector3.Scale(local, pivot.lossyScale);
                var to = new Vector3(feet.x, from.y, feet.z);
                var dir = to - from;
                float dist = dir.magnitude - 0.6f;
                if (dist <= 0f) continue;
                foreach (var h in Physics.BoxCastAll(from, Vector3.one * 0.3f, dir.normalized, Quaternion.LookRotation(dir), dist, ~0, QueryTriggerInteraction.Ignore))
                {
                    var t = h.collider.transform;
                    if (t.IsChildOf(root) || t.IsChildOf(lab.motor.transform) || h.collider.GetComponentInParent<HazardPassThrough>() != null) continue;
                    return false;
                }
            }
            return true;
        }

        IEnumerator PlacePlayer(bool preferFar)
        {
            Assert.IsTrue(FindTestPoint(preferFar, out var p), "no standing spot with a clear line of fire within 9 m of the cannon (EXP-01 layout changed?)");
            var toCannon = cannon.transform.position - p; toCannon.y = 0f;
            lab.motor.Teleport(p, Quaternion.LookRotation(toCannon.normalized).eulerAngles.y);
            yield return Frames(5);
            yield return Until(() => r.Current == S.Controlled, 3f, "player in control after the teleport");
        }

        int CourseImpactSum()
        {
            int s = actor.IgnoredImpacts + actor.DuplicateHitsIgnored + actor.LabImmuneIgnored;
            foreach (CourseImpactTier t in System.Enum.GetValues(typeof(CourseImpactTier))) s += actor.ImpactCount(t);
            return s;
        }

        /// <summary>TRIGGER while paused, then resume: one Warning then exactly one launch; pause again right after it.</summary>
        IEnumerator FireOne()
        {
            int before = cannon.ShotsLaunched;
            cannon.LabTrigger();
            Assert.AreEqual(Lep003CannonPhase.Warning, cannon.Phase, "TRIGGER starts the Warning: " + cannon.LastLabAction);
            Assert.IsTrue(cannon.WarningActive, "production warning plate shown");
            cannon.LabPaused = false;
            yield return Until(() => cannon.ShotsLaunched == before + 1, cannon.WarningSeconds + 2f, "launch after the Warning");
            cannon.LabPaused = true;
        }

        // -------------------------------------------------------------------------------------------------------------------

        [UnityTest, Timeout(120000)]
        public IEnumerator OneShotHit_OneHpDeduction_OneReaction()
        {
            yield return Load();
            yield return SelectAndPrepare(false, false, HazardLabProfile.HitPreset.Protected);
            yield return PlacePlayer(false);
            int hp0 = lab.health.Current, ded0 = lab.HealthDeductions, acc0 = lab.Accepted, rag0 = r.RagdollStarts;
            int expected = Mathf.Min(hp0, lab.health.DamageFor(cannon.hazard));
            hazardAccepted = damagedEvents = 0;

            yield return FireOne();
            Assert.GreaterOrEqual(cannon.LastWarningTicks * Time.fixedDeltaTime, cannon.WarningSeconds - 1e-3f, "telegraph lasted the full Warning");
            yield return Until(() => cannon.LiveShots == 0, 5f, "projectile finished");
            yield return Seconds(1.5f);   // late duplicates (ragdoll parts, recovery synthetic contacts) would show here

            Assert.AreEqual(0, cannon.ShotsBlockedByGeometry, "line of fire was clear");
            Assert.AreEqual(1, cannon.ShotsEnded, "the shot ended in the hit handler (accepted contact)");
            Assert.AreEqual(1, lab.Accepted - acc0, "lab handler accepted exactly one contact");
            Assert.AreEqual(1, lab.HealthDeductions - ded0, "exactly one Health deduction");
            Assert.AreEqual(1, damagedEvents, "exactly one PlayerHealth.Damaged");
            Assert.AreEqual(1, hazardAccepted, "exactly one accepted HitResolved(Hazard)");
            Assert.AreEqual(expected, hp0 - lab.health.Current, "HP removed = the production damage for CannonCubeHazard");
            Assert.AreEqual(1, r.RagdollStarts - rag0, "exactly one lab reaction (knockdown)");
            Assert.AreEqual(0, cannon.BlockedLaunches, "never launched without the lab handler");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator CannonHit_NeverReachesCourseActorOrLedger()
        {
            yield return Load();
            yield return SelectAndPrepare(false, false, HazardLabProfile.HitPreset.Unprotected);
            int ledger0 = actor.HitLedger != null ? actor.HitLedger.Recorded : 0;
            int dmg0 = actor.DamageDealt, sum0 = CourseImpactSum(), ded0 = lab.HealthDeductions;
            courseImpactedEvents = penaltyResolved = 0;
            int hits = 0;
            for (int shot = 0; shot < 2; shot++)
            {
                yield return PlacePlayer(false);
                int ended0 = cannon.ShotsEnded;
                yield return FireOne();
                yield return Until(() => cannon.LiveShots == 0, 5f, "projectile finished");
                hits += cannon.ShotsEnded - ended0;
                // FireOne pauses the cannon right after the launch, so its Flight budget clock is frozen and a second TRIGGER would be
                // refused ("a shot is in progress"). The projectile is gone (asserted above): STEP ends the Flight budget → Cooldown,
                // from which TRIGGER is allowed. The cannon stays paused, so no shot other than the TRIGGERed ones can launch.
                Assert.AreEqual(Lep003CannonPhase.Flight, cannon.Phase, "paused in the Flight budget after the shot");
                cannon.LabStep();
                Assert.AreEqual(Lep003CannonPhase.Cooldown, cannon.Phase, "STEP Flight → Cooldown: " + cannon.LastLabAction);
                Assert.AreEqual(0, cannon.LiveShots, "no live shot after STEP");
                yield return Until(() => r.Current == S.Controlled, 8f, "recovered before the next shot");
                yield return Seconds(lab.IFrameWindow + 0.1f);
            }
            Assert.AreEqual(2, cannon.ShotsLaunched, "exactly the two TRIGGERed shots launched");
            // QA S04/S05 minor: exact, not ≥ 1. Each shot is aimed at a standing, Controlled player on a box-cast-clear line, the preset
            // is Unprotected and the i-frame window has elapsed, so both must hit. A miss would mean geometry or a frame hitch > ~0.14 s
            // (Update-stepped projectile tunnelling, see the S05 handoff Q5); the counters below name which.
            Assert.AreEqual(2, hits, $"both shots hit (blocked by geometry {cannon.ShotsBlockedByGeometry}, expired {cannon.ShotsExpired})");
            Assert.AreEqual(2, lab.HealthDeductions - ded0, "exactly one deduction per shot");
            Assert.AreEqual(0, courseImpactedEvents, "CourseActor.Impacted never raised by the cannon");
            Assert.AreEqual(0, penaltyResolved, "no penalty-path Health call");
            Assert.AreEqual(dmg0, actor.DamageDealt, "CourseActor damage unchanged");
            Assert.AreEqual(sum0, CourseImpactSum(), "CourseActor impact counters unchanged");
            Assert.AreEqual(ledger0, actor.HitLedger != null ? actor.HitLedger.Recorded : 0, "course hit ledger unchanged");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator ResetAndDeselect_MidWarningAndMidFlight_LeaveNothingLive()
        {
            yield return Load();
            yield return SelectAndPrepare(false, false, HazardLabProfile.HitPreset.Immune);   // Immune: a stray contact cannot change HP

            // 1) reset mid-Warning: plate released, no launch afterwards
            cannon.LabTrigger();
            cannon.LabPaused = false;
            yield return Seconds(0.3f);
            Assert.IsTrue(cannon.WarningActive, "in Warning");
            int launched = cannon.ShotsLaunched;
            lab.ResetLab("S05 test mid-warning");
            Assert.IsFalse(cannon.WarningActive, "warning released by reset");
            Assert.AreEqual(0, lab.registry.ActiveWarnings.Count, "no registry warning left");
            cannon.LabPaused = true;
            yield return Seconds(cannon.WarningSeconds + 0.3f);
            Assert.AreEqual(launched, cannon.ShotsLaunched, "no launch after a mid-Warning reset");

            // 2) reset mid-flight
            yield return PlacePlayer(true);
            yield return FireOne();
            Assert.AreEqual(1, cannon.LiveShots, "projectile in flight");
            int ded0 = lab.HealthDeductions;
            lab.ResetLab("S05 test mid-flight");
            Assert.AreEqual(0, cannon.LiveShots, "cannon tracks no live shot after reset");
            Assert.AreEqual(0, lab.registry.ActiveHazards.Count, "no live projectile after reset");
            yield return Seconds(1f);
            Assert.AreEqual(ded0, lab.HealthDeductions, "a cleared shot never damages");

            // 3) deselect mid-flight
            yield return PlacePlayer(true);
            yield return FireOne();
            Assert.AreEqual(1, cannon.LiveShots, "projectile in flight before deselect");
            Assert.IsTrue(lab.Select(null, "S05 test deselect"), "deselect accepted");
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation after deselect\n" + lab.LastIsolationReport);
            Assert.AreEqual(0, cannon.LiveShots, "cannon tracks no live shot");
            Assert.AreEqual(0, lab.registry.ActiveHazards.Count, "no live projectile");
            Assert.AreEqual(0, lab.registry.ActiveWarnings.Count, "no warning");
            Assert.AreEqual(Lep003CannonPhase.Off, cannon.Phase, "cannon disarmed");
            yield return Seconds(1f);
            Assert.AreEqual(ded0, lab.HealthDeductions, "no damage after deselect");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator PauseFreezesClock_StepAdvancesOneBoundary()
        {
            yield return Load();
            yield return SelectAndPrepare(false, false, HazardLabProfile.HitPreset.Immune);
            long t0 = cannon.Tick;
            var p0 = cannon.Phase;
            yield return Seconds(1f);
            Assert.AreEqual(t0, cannon.Tick, "paused: clock frozen");
            Assert.AreEqual(p0, cannon.Phase, "paused: phase unchanged");
            Assert.AreEqual(0, cannon.ShotsLaunched, "paused: no launch");

            // Idle → Warning (free-run)
            cannon.LabStep();
            Assert.AreEqual(Lep003CannonPhase.Warning, cannon.Phase, "STEP from Idle starts the Warning: " + cannon.LastLabAction);
            yield return Seconds(cannon.WarningSeconds + 0.5f);
            Assert.AreEqual(Lep003CannonPhase.Warning, cannon.Phase, "paused Warning holds");
            Assert.AreEqual(0, cannon.ShotsLaunched, "no launch while paused");

            // Warning → launch
            cannon.LabStep();
            Assert.AreEqual(Lep003CannonPhase.Flight, cannon.Phase, "STEP from Warning launches");
            Assert.AreEqual(1, cannon.ShotsLaunched, "exactly one launch per STEP");
            Assert.GreaterOrEqual(cannon.LastWarningTicks * Time.fixedDeltaTime, cannon.WarningSeconds - 1e-3f, "launch at the Warning boundary");

            yield return Seconds(1f);
            Assert.AreEqual(1, cannon.ShotsLaunched, "paused Flight: no further launch");
            cannon.LabStep();
            Assert.AreEqual(Lep003CannonPhase.Cooldown, cannon.Phase, "STEP from Flight → Cooldown");
            cannon.LabStep();
            Assert.AreEqual(Lep003CannonPhase.Warning, cannon.Phase, "STEP from Cooldown → next Warning (free-run)");

            cannon.LabPaused = false;
            yield return Until(() => cannon.ShotsLaunched == 2, cannon.WarningSeconds + 1f, "resumed clock launches");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator PhaseLock_LaunchesOnlyInH10QuietWindow_OnePerWindow()
        {
            yield return Load();
            var floor = cannon.LockedFloor;
            Assert.IsNotNull(floor, "EXP-01 Composition must contain the H10 PulseFloorPiece next to the cannon");
            yield return SelectAndPrepare(true, false, HazardLabProfile.HitPreset.Immune);
            foreach (var st in ((Component)pkg).GetComponentsInChildren<IHazardLabSteppable>(true)) st.LabPaused = false;   // both clocks run
            pkg.SetLabArmed(true);   // fresh schedules for H10 and the cannon from the same instant
            Assert.IsTrue(floor.IsValid, "H10 configuration valid: " + floor.InvalidReason);

            float F = cannon.FlightBudgetSeconds;
            int launches = 0, badAtLaunch = 0, hotDuringFlight = 0, launchesWithoutHotBetween = 0;
            bool hotSinceLast = false;
            var notes = new List<string>();
            System.Action<Hazard, int> onLaunch = (h, shot) =>
            {
                launches++;
                float s, L;
                bool ok = floor.TryGetNextQuietWindow(F, out s, out L, F);
                if (floor.HotGroup >= 0 || !ok || s > 0f) { badAtLaunch++; notes.Add($"shot {shot}: hot={floor.HotGroup} ok={ok} startsIn={s:0.00}"); }
                if (launches > 1 && !hotSinceLast) launchesWithoutHotBetween++;
                hotSinceLast = false;
            };
            cannon.ShotLaunched += onLaunch;
            try
            {
                float t = Time.time;
                while (launches < 2 && Time.time - t < 40f)
                {
                    yield return new WaitForFixedUpdate();
                    if (floor.HotGroup >= 0)
                    {
                        hotSinceLast = true;
                        if (cannon.LiveShots > 0) hotDuringFlight++;
                    }
                }
            }
            finally { cannon.ShotLaunched -= onLaunch; }

            Assert.GreaterOrEqual(launches, 2, "two phase-locked shots within 40 s (" + cannon.LastLabAction + ")");
            Assert.AreEqual(0, badAtLaunch, "every launch inside a quiet window that holds the whole flight: " + string.Join("; ", notes));
            Assert.AreEqual(0, hotDuringFlight, "no H10 group hot while a shot was alive");
            Assert.AreEqual(0, launchesWithoutHotBetween, "one shot per quiet window (H10 went hot between shots)");
            Assert.AreEqual(0, cannon.QuietViolations, "cannon's own quiet-window monitor");
            Assert.AreEqual(0, cannon.BeatsSkipped, "no beat skipped (zone gate off, Immune, player standing): " + cannon.LastSkipReason);
        }
    }
}
