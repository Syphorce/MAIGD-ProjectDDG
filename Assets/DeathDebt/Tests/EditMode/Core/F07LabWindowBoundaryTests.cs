using DeathDebt.Core.Health;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests.Core
{
    /// <summary>
    /// TNC-F06-007 Requirement A (HCD 2026-11-16): a 0.10 s post-hit window for the Hazard Lab only. These tests pin the Health
    /// rule at and just below that boundary, using the clock Health really sees in a trigger callback: whole physics steps of
    /// the float 0.02 s fixed step. The lab window is the float 0.10f, which is 0.1000000015 s as a double, while five float
    /// steps add up to 0.0999999978 s. So a contact exactly five steps (nominally 0.10 s) after an accepted hit is REJECTED and
    /// six steps (0.12 s) is the first accepted re-hit at 50 Hz. The rule itself is unchanged: a hit is rejected while now &lt;
    /// windowEnd. Production (0.5 s, APPROVED) is unchanged and checked here too.
    /// </summary>
    [Category("F07")]
    public class F07LabWindowBoundaryTests
    {
        const float LabWindow = 0.10f;                 // the lab default, stored as a float like every Inspector value
        static readonly double Step = (double)0.02f;   // Time.fixedDeltaTime as Unity stores it
        static double AtStep(long k) => 1000.0 + k * Step;   // a late-session clock: large values keep rounding honest

        static HealthModel Lab() => new HealthModel(100) { InvulnerabilitySeconds = LabWindow };

        [Test]
        public void F07_A_01_production_default_is_still_half_a_second()
        {
            Assert.AreEqual(0.5, HealthModel.BaseInvulnerabilitySeconds, 0.0, "APPROVED production window unchanged");
            Assert.AreEqual(0.5, new HealthModel(100).InvulnerabilitySeconds, 0.0, "a fresh model uses the production window");
            var go = new GameObject("F07 health");
            try
            {
                var ph = go.AddComponent<DeathDebt.PlayerHealth>();
                Assert.AreEqual(0.5f, ph.invulnerabilitySeconds, 0f, "PlayerHealth's authored default unchanged");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(4, HitOutcome.IgnoredInvulnerable, TestName = "F07_A_02_four_steps_0_08s_is_rejected")]
        [TestCase(5, HitOutcome.IgnoredInvulnerable, TestName = "F07_A_03_five_steps_nominal_0_10s_is_rejected_by_float_rounding")]
        [TestCase(6, HitOutcome.Applied, TestName = "F07_A_04_six_steps_0_12s_is_the_first_accepted_rehit")]
        [TestCase(8, HitOutcome.Applied, TestName = "F07_A_05_eight_steps_0_16s_spacing_0_15_is_accepted")]
        [TestCase(25, HitOutcome.Applied, TestName = "F07_A_06_twentyfive_steps_0_50s_is_accepted")]
        public void Boundary_in_physics_steps(int steps, HitOutcome expected)
        {
            var h = Lab();
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(20, AtStep(0), 0).outcome);
            var r = h.ApplyHit(20, AtStep(steps), steps);
            Assert.AreEqual(expected, r.outcome, $"{steps} steps = {AtStep(steps) - AtStep(0):F10} s after the hit; window {(double)LabWindow:F10} s");
            Assert.AreEqual(expected == HitOutcome.Applied ? 60 : 80, h.Current, "Health removed only by accepted hits");
        }

        [Test]
        public void F07_A_07_exact_arithmetic_boundary_is_accepted_and_one_tick_below_is_rejected()
        {
            // Away from step quantisation the rule is plain: rejected while now < hit + window; accepted at the end itself.
            var h = new HealthModel(100) { InvulnerabilitySeconds = 0.125 };   // exactly representable
            h.ApplyHit(20, 2.0, 1);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(20, 2.125 - 1e-9, 2).outcome, "just below the end");
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(20, 2.125, 3).outcome, "at the end itself");
        }

        [Test]
        public void F07_A_08_distinct_path_ignores_the_lab_window_but_not_the_same_step_rule()
        {
            var h = Lab();
            h.ApplyHit(20, AtStep(0), 0);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(20, AtStep(2), 2, true).outcome, "distinct projectile inside 0.10 s");
            Assert.AreEqual(HitOutcome.IgnoredSameStep, h.ApplyHit(20, AtStep(2), 2, true).outcome, "same physics step: one hit");
            Assert.AreEqual(60, h.Current);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(20, AtStep(4), 4).outcome, "ordinary path: the distinct hit restarted the window");
        }

        [Test]
        public void F07_A_09_PlayerHealth_setter_changes_only_that_instance_and_survives_a_run_reset()
        {
            var a = new GameObject("F07 lab health");
            var b = new GameObject("F07 other health");
            try
            {
                var lab = a.AddComponent<DeathDebt.PlayerHealth>();
                var other = b.AddComponent<DeathDebt.PlayerHealth>();
                lab.SetInvulnerabilitySeconds(LabWindow);
                Assert.AreEqual(LabWindow, lab.invulnerabilitySeconds, 0f);
                Assert.AreEqual(0.5f, other.invulnerabilitySeconds, 0f, "another PlayerHealth is untouched");
                lab.ResetForAttempt();
                Assert.AreEqual(LabWindow, lab.invulnerabilitySeconds, 0f, "a run reset keeps the instance window");
                lab.SetInvulnerabilitySeconds(-1f);
                Assert.AreEqual(0f, lab.invulnerabilitySeconds, 0f, "clamped at 0");
                lab.SetInvulnerabilitySeconds(0.5f);
                Assert.AreEqual(0.5f, lab.invulnerabilitySeconds, 0f, "restorable to production");
            }
            finally { Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
        }
    }
}
