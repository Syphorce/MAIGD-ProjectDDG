using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    // Engineering (L1) tests for the pure CourseKit logic. Expected values come from the HCD rules
    // (spec section H), not from reading the implementation. All dt values are exact binary fractions
    // where a boundary matters, so float accumulation cannot flip a result.

    [TestFixture, Category("CourseKit")]
    public class CourseRaceMachineTests
    {
        static CourseRaceMachine New() { return new CourseRaceMachine(CourseRaceRules.Default); }

        static CourseRaceMachine ToDwell()
        {
            var m = New();
            m.Tick(0f, true);
            return m;
        }

        static CourseRaceMachine ToCountdown()
        {
            var m = ToDwell();
            m.Tick(3f, true);
            return m;
        }

        static CourseRaceMachine ToRunning()
        {
            var m = ToCountdown();
            m.Tick(5f, false);
            return m;
        }

        [Test]
        public void Dwell_CompletesAtThreeSeconds_NotBefore()
        {
            var m = ToDwell();
            Assert.AreEqual(CourseState.Dwell, m.State);
            for (int i = 0; i < 5; i++) m.Tick(0.5f, true); // 2.5 s
            Assert.AreEqual(CourseState.Dwell, m.State);
            var t = m.Tick(0.5f, true);                     // 3.0 s
            Assert.AreEqual(CourseState.Countdown, m.State);
            Assert.IsTrue(t.countdownStarted);
        }

        [Test]
        public void Dwell_LeavingAtTwoPointNine_ResetsAndNextDwellStartsFromZero()
        {
            var m = ToDwell();
            m.Tick(1f, true);
            m.Tick(1f, true);
            m.Tick(0.9f, true);
            var t = m.Tick(0.1f, false);
            Assert.IsTrue(t.dwellReset);
            Assert.AreEqual(CourseState.Waiting, m.State);
            Assert.AreEqual(0f, m.DwellElapsed);

            m.Tick(0f, true);
            Assert.AreEqual(CourseState.Dwell, m.State);
            Assert.AreEqual(0f, m.DwellElapsed);
            m.Tick(2.5f, true);
            Assert.AreEqual(CourseState.Dwell, m.State, "old progress must not carry over");
            m.Tick(0.5f, true);
            Assert.AreEqual(CourseState.Countdown, m.State);
        }

        [Test]
        public void Dwell_RepeatedEnterExit_NeverStartsCountdown()
        {
            var m = New();
            for (int i = 0; i < 50; i++)
            {
                m.Tick(0f, true);
                m.Tick(2.5f, true);
                m.Tick(0.25f, false);
                Assert.AreNotEqual(CourseState.Countdown, m.State);
                Assert.AreNotEqual(CourseState.Running, m.State);
            }
            Assert.AreEqual(0, m.RunIndex);
        }

        [Test]
        public void Countdown_ShowsFiveToOne_AndReachesZeroExactlyWhenRunningBegins()
        {
            var m = ToCountdown();
            Assert.AreEqual(5, m.CountdownNumber);
            int[] expected = { 5, 4, 3, 2, 1 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i], m.CountdownNumber, "second " + i);
                Assert.AreEqual(CourseState.Countdown, m.State);
                if (i < expected.Length - 1) m.Tick(1f, false);
            }
            var half = m.Tick(0.5f, false);
            Assert.AreEqual(1, m.CountdownNumber);
            Assert.IsFalse(half.raceStarted);
            var last = m.Tick(0.5f, false);
            Assert.IsTrue(last.raceStarted);
            Assert.AreEqual(CourseState.Running, m.State);
            Assert.AreEqual(0, m.CountdownNumber);
        }

        [Test]
        public void Countdown_IgnoresOccupancy_AndIncrementsRunIndexOnce()
        {
            var m = ToCountdown();
            Assert.AreEqual(1, m.RunIndex);
            m.Tick(2f, false);
            m.Tick(2f, true);
            Assert.AreEqual(CourseState.Countdown, m.State);
            Assert.AreEqual(1, m.RunIndex);
        }

        [Test]
        public void RaceClock_DoesNotMoveDuringDwellOrCountdown()
        {
            var m = ToDwell();
            float dwellClock = m.ClockRemaining;
            m.Tick(1f, true);
            Assert.AreEqual(dwellClock, m.ClockRemaining);
            Assert.IsFalse(m.ClockRunning);

            m.Tick(2f, true); // into countdown
            float countdownClock = m.ClockRemaining;
            Assert.AreEqual(300f, countdownClock);
            m.Tick(1f, true);
            m.Tick(2f, true);
            Assert.AreEqual(countdownClock, m.ClockRemaining);
            Assert.IsFalse(m.ClockRunning);
        }

        [Test]
        public void RaceClock_GoesFrom300ToZero_ThenTimedOut()
        {
            var m = ToRunning();
            Assert.AreEqual(300f, m.ClockRemaining);
            Assert.IsTrue(m.ClockRunning);
            m.Tick(100f, false);
            m.Tick(100f, false);
            m.Tick(99.5f, false);
            Assert.AreEqual(CourseState.Running, m.State);
            Assert.AreEqual(0.5f, m.ClockRemaining, 1e-4f);
            var t = m.Tick(0.5f, false);
            Assert.IsTrue(t.timedOut);
            Assert.AreEqual(CourseState.TimedOut, m.State);
            Assert.AreEqual(0f, m.ClockRemaining);
            Assert.IsFalse(m.ClockRunning);
            m.Tick(10f, false);
            Assert.AreEqual(0f, m.ClockRemaining, "clock must not go negative after the run ended");
        }

        [Test]
        public void Finish_WhileRunning_ReturnsTrueOnce()
        {
            var m = ToRunning();
            m.Tick(10f, false);
            Assert.IsTrue(m.NotifyFinish());
            Assert.AreEqual(CourseState.Won, m.State);
            Assert.IsFalse(m.NotifyFinish());
            float clock = m.ClockRemaining;
            m.Tick(5f, false);
            Assert.AreEqual(clock, m.ClockRemaining, "a valid finish stops the clock");
        }

        [Test]
        public void Finish_OutsideRunning_IsRefused()
        {
            var waiting = New();
            Assert.IsFalse(waiting.NotifyFinish());
            Assert.AreEqual(CourseState.Waiting, waiting.State);

            var dwell = ToDwell();
            Assert.IsFalse(dwell.NotifyFinish());
            Assert.AreEqual(CourseState.Dwell, dwell.State);

            var countdown = ToCountdown();
            Assert.IsFalse(countdown.NotifyFinish());
            Assert.AreEqual(CourseState.Countdown, countdown.State);

            var timedOut = ToRunning();
            timedOut.Tick(300f, false);
            Assert.AreEqual(CourseState.TimedOut, timedOut.State);
            Assert.IsFalse(timedOut.NotifyFinish());
            Assert.AreEqual(CourseState.TimedOut, timedOut.State);
        }

        [Test]
        public void Finish_OnTheSameTickTheClockExpired_IsRefused()
        {
            var m = ToRunning();
            var t = m.Tick(300f, false);
            Assert.IsTrue(t.timedOut);
            Assert.IsFalse(m.NotifyFinish());
            Assert.AreEqual(CourseState.TimedOut, m.State);
        }

        [Test]
        public void Defeat_OnlyWhileRunning()
        {
            Assert.IsFalse(New().NotifyDefeated());
            Assert.IsFalse(ToDwell().NotifyDefeated());
            Assert.IsFalse(ToCountdown().NotifyDefeated());

            var m = ToRunning();
            Assert.IsTrue(m.NotifyDefeated());
            Assert.AreEqual(CourseState.Defeated, m.State);
            Assert.IsFalse(m.NotifyDefeated());
            Assert.IsFalse(m.NotifyFinish(), "a defeated run cannot also be won");
        }

        [Test]
        public void Practice_IsRefusedDuringCountdown()
        {
            var m = ToCountdown();
            Assert.IsFalse(m.EnterPractice());
            Assert.AreEqual(CourseState.Countdown, m.State);
            Assert.IsFalse(m.Practice);
        }

        [Test]
        public void Practice_AbandonsRunningRace_AndFinishIsThenRefused()
        {
            var m = ToRunning();
            m.Tick(20f, false);
            Assert.IsTrue(m.EnterPractice());
            Assert.AreEqual(CourseState.Waiting, m.State);
            Assert.IsTrue(m.Practice);
            Assert.IsFalse(m.NotifyFinish());
            Assert.IsFalse(m.ClockRunning);
        }

        [Test]
        public void Practice_IsClearedByALaterOfficialDwell()
        {
            var m = New();
            Assert.IsTrue(m.EnterPractice());
            Assert.IsTrue(m.Practice);
            m.Tick(0f, true);
            Assert.IsTrue(m.Practice, "still practice while the dwell fills");
            m.Tick(3f, true);
            Assert.AreEqual(CourseState.Countdown, m.State);
            Assert.IsFalse(m.Practice);
        }

        [Test]
        public void ResetToWaiting_ReturnsToFreeRoamFromAnyState()
        {
            var m = ToRunning();
            m.Tick(10f, false);
            m.EnterPractice();
            m.ResetToWaiting();
            Assert.AreEqual(CourseState.Waiting, m.State);
            Assert.IsFalse(m.Practice);
            Assert.AreEqual(0f, m.DwellElapsed);

            var won = ToRunning();
            won.NotifyFinish();
            won.ResetToWaiting();
            Assert.AreEqual(CourseState.Waiting, won.State);
            Assert.IsFalse(won.NotifyFinish());
            Assert.IsFalse(won.IsTerminal);
        }

        [Test]
        public void PiecesActive_AndMovementLocked_FollowTheHcdRules()
        {
            var waiting = New();
            Assert.IsTrue(waiting.PiecesActive); Assert.IsFalse(waiting.MovementLocked);

            var dwell = ToDwell();
            Assert.IsTrue(dwell.PiecesActive); Assert.IsFalse(dwell.MovementLocked);

            var cd = ToCountdown();
            Assert.IsFalse(cd.PiecesActive, "hazards do not run during the countdown");
            Assert.IsTrue(cd.MovementLocked);

            var run = ToRunning();
            Assert.IsTrue(run.PiecesActive); Assert.IsFalse(run.MovementLocked);

            var won = ToRunning(); won.NotifyFinish();
            Assert.IsFalse(won.PiecesActive); Assert.IsTrue(won.MovementLocked);

            var timed = ToRunning(); timed.Tick(300f, false);
            Assert.IsFalse(timed.PiecesActive); Assert.IsTrue(timed.MovementLocked);

            var lost = ToRunning(); lost.NotifyDefeated();
            Assert.IsFalse(lost.PiecesActive); Assert.IsTrue(lost.MovementLocked);
        }

        [Test]
        public void NegativeDt_IsIgnoredInEveryTimedState()
        {
            var dwell = ToDwell();
            dwell.Tick(1f, true);
            dwell.Tick(-5f, true);
            Assert.AreEqual(1f, dwell.DwellElapsed, 1e-5f);

            var cd = ToCountdown();
            cd.Tick(1f, false);
            float before = cd.CountdownRemaining;
            cd.Tick(-5f, false);
            Assert.AreEqual(before, cd.CountdownRemaining, 1e-5f);

            var run = ToRunning();
            run.Tick(10f, false);
            float clock = run.ClockRemaining;
            run.Tick(-5f, false);
            Assert.AreEqual(clock, run.ClockRemaining, 1e-5f);
            Assert.AreEqual(CourseState.Running, run.State);
        }
    }

    [TestFixture, Category("CourseKit")]
    public class DoorAssignmentTests
    {
        static string Text(bool[][] p)
        {
            var parts = new List<string>();
            foreach (var row in p)
            {
                var c = new char[row.Length];
                for (int i = 0; i < row.Length; i++) c[i] = row[i] ? 'F' : 'R';
                parts.Add(new string(c));
            }
            return string.Join("|", parts);
        }

        [Test]
        public void EverySeed_GivesOneFakeAndAtLeastOneRealPerRow_AndARoute()
        {
            for (int seed = 0; seed < 500; seed++)
            {
                var p = DoorAssignment.Assign(seed, 3, 3, 1);
                Assert.AreEqual(3, p.Length);
                for (int r = 0; r < 3; r++)
                {
                    Assert.AreEqual(3, p[r].Length);
                    Assert.AreEqual(1, DoorAssignment.CountFakes(p[r]), "seed " + seed + " row " + r);
                    Assert.IsTrue(Array.IndexOf(p[r], false) >= 0, "seed " + seed + " row " + r + " needs a real door");
                }
                Assert.IsTrue(DoorAssignment.HasRoute(p), "seed " + seed);
            }
        }

        [Test]
        public void SameSeed_GivesTheIdenticalPattern()
        {
            for (int seed = 0; seed < 50; seed++)
                Assert.AreEqual(Text(DoorAssignment.Assign(seed, 3, 3, 1)), Text(DoorAssignment.Assign(seed, 3, 3, 1)));
        }

        [Test]
        public void DifferentSeeds_ProduceMoreThanOnePattern()
        {
            var seen = new HashSet<string>();
            for (int seed = 0; seed < 500; seed++) seen.Add(Text(DoorAssignment.Assign(seed, 3, 3, 1)));
            Assert.GreaterOrEqual(seen.Count, 2);
        }

        [Test]
        public void FakesPerRow_AtOrAboveDoorCount_IsClampedSoARouteExists()
        {
            foreach (int fakes in new[] { 3, 4, 99 })
            {
                var p = DoorAssignment.Assign(7, 3, 3, fakes);
                Assert.IsTrue(DoorAssignment.HasRoute(p), "fakes " + fakes);
                for (int r = 0; r < 3; r++) Assert.AreEqual(2, DoorAssignment.CountFakes(p[r]));
            }
            Assert.IsTrue(DoorAssignment.HasRoute(DoorAssignment.Assign(7, 2, 1, 1)), "a one-door row stays real");
        }

        [Test]
        public void NegativeFakes_MeansNoFakes()
        {
            var p = DoorAssignment.Assign(3, 2, 3, -2);
            Assert.AreEqual(0, DoorAssignment.CountFakes(p[0]));
            Assert.AreEqual(0, DoorAssignment.CountFakes(p[1]));
        }

        [Test]
        public void HasRoute_IsFalseForAnAllFakeRowOrMissingData()
        {
            Assert.IsFalse(DoorAssignment.HasRoute(new[] { new[] { false, true, true }, new[] { true, true, true } }));
            Assert.IsFalse(DoorAssignment.HasRoute(null));
            Assert.IsFalse(DoorAssignment.HasRoute(new bool[][] { null }));
            Assert.IsTrue(DoorAssignment.HasRoute(new[] { new[] { true, false, true } }));
        }
    }

    [TestFixture, Category("CourseKit")]
    public class CourseMotionTests
    {
        const float Amp = 2f, Period = 6f, Bias = 1.5f;

        [Test]
        public void LinearOffset_StaysWithinBiasPlusMinusAmplitude_OverACycle()
        {
            for (float phase = 0f; phase < 1f; phase += 0.25f)
                for (int i = 0; i <= 120; i++)
                {
                    float o = CourseMotion.LinearOffset(i * Period / 120f, Amp, Period, phase, Bias, false);
                    Assert.LessOrEqual(o, Bias + Amp + 1e-4f);
                    Assert.GreaterOrEqual(o, Bias - Amp - 1e-4f);
                }
        }

        [Test]
        public void LinearOffset_AtTimeZeroWithPhaseZero_IsTheBias()
        {
            Assert.AreEqual(Bias, CourseMotion.LinearOffset(0f, Amp, Period, 0f, Bias, false), 1e-5f);
            Assert.AreEqual(Bias, CourseMotion.LinearOffset(0f, Amp, Period, 0f, Bias, true), 1e-5f);
        }

        [Test]
        public void LinearOffset_RepeatsEveryPeriod()
        {
            foreach (float t in new[] { 0.3f, 1.7f, 4.9f })
                Assert.AreEqual(CourseMotion.LinearOffset(t, Amp, Period, 0.2f, Bias, false),
                                CourseMotion.LinearOffset(t + 3f * Period, Amp, Period, 0.2f, Bias, false), 1e-3f);
        }

        [Test]
        public void LinearOffset_Reverse_MirrorsAboutTheBias()
        {
            for (int i = 0; i < 20; i++)
            {
                float t = i * 0.37f;
                float fwd = CourseMotion.LinearOffset(t, Amp, Period, 0.1f, Bias, false) - Bias;
                float rev = CourseMotion.LinearOffset(t, Amp, Period, 0.1f, Bias, true) - Bias;
                Assert.AreEqual(-fwd, rev, 1e-4f);
            }
        }

        [Test]
        public void LinearOffset_PhaseHalf_IsTheMirrorOfPhaseZero()
        {
            for (int i = 0; i < 20; i++)
            {
                float t = i * 0.41f;
                float a = CourseMotion.LinearOffset(t, Amp, Period, 0f, Bias, false) - Bias;
                float b = CourseMotion.LinearOffset(t, Amp, Period, 0.5f, Bias, false) - Bias;
                Assert.AreEqual(-a, b, 1e-4f);
            }
        }

        [Test]
        public void LinearVelocity_MatchesTheNumericDerivativeOfOffset()
        {
            const float h = 0.01f;
            foreach (bool reverse in new[] { false, true })
                for (int i = 0; i < 24; i++)
                {
                    float t = 0.2f + i * 0.25f;
                    float num = (CourseMotion.LinearOffset(t + h, Amp, Period, 0.3f, Bias, reverse)
                               - CourseMotion.LinearOffset(t - h, Amp, Period, 0.3f, Bias, reverse)) / (2f * h);
                    Assert.AreEqual(num, CourseMotion.LinearVelocity(t, Amp, Period, 0.3f, reverse), 2e-2f, "t=" + t + " reverse=" + reverse);
                }
        }

        [Test]
        public void LinearVelocity_NeverExceedsMaxLinearSpeed()
        {
            float max = CourseMotion.MaxLinearSpeed(Amp, Period);
            for (int i = 0; i <= 120; i++)
                Assert.LessOrEqual(Math.Abs(CourseMotion.LinearVelocity(i * 0.05f, Amp, Period, 0f, false)), max + 1e-4f);
        }

        [Test]
        public void ZeroPeriod_IsSafe()
        {
            Assert.AreEqual(Bias, CourseMotion.LinearOffset(3f, Amp, 0f, 0.2f, Bias, false));
            Assert.AreEqual(0f, CourseMotion.LinearVelocity(3f, Amp, 0f, 0.2f, false));
            Assert.AreEqual(0f, CourseMotion.MaxLinearSpeed(Amp, 0f));
        }

        // Smallest signed difference from a to b in degrees, so a wrap from 359 to 1 reads as +2.
        static float Diff(float a, float b) { return ((b - a + 540f) % 360f) - 180f; }

        [Test]
        public void RotatorAngle_Clockwise_Increases()
        {
            float a0 = CourseMotion.RotatorAngle(0f, 60f, 0f, true);
            float a1 = CourseMotion.RotatorAngle(0.1f, 60f, 0f, true);
            Assert.Greater(Diff(a0, a1), 0f);
            Assert.AreEqual(6f, Diff(a0, a1), 1e-3f);
            Assert.AreEqual(60f, CourseMotion.RotatorAngle(1f, 60f, 0f, true), 1e-3f);
        }

        [Test]
        public void RotatorAngle_CounterClockwise_Decreases()
        {
            float a0 = CourseMotion.RotatorAngle(0f, 60f, 0f, false);
            float a1 = CourseMotion.RotatorAngle(0.1f, 60f, 0f, false);
            Assert.Less(Diff(a0, a1), 0f);
            Assert.AreEqual(-6f, Diff(a0, a1), 1e-3f);
            Assert.AreEqual(300f, CourseMotion.RotatorAngle(1f, 60f, 0f, false), 1e-3f);
        }

        [Test]
        public void RotatorAngle_AlwaysWrapsIntoZeroToThreeSixty()
        {
            foreach (bool cw in new[] { true, false })
                foreach (float phase in new[] { -400f, -30f, 0f, 45f, 725f })
                    for (int i = 0; i < 60; i++)
                    {
                        float a = CourseMotion.RotatorAngle(i * 3.3f, 90f, phase, cw);
                        Assert.GreaterOrEqual(a, 0f);
                        Assert.Less(a, 360f);
                    }
            Assert.AreEqual(330f, CourseMotion.RotatorAngle(0f, 60f, -30f, true), 1e-3f);
        }
    }

    [TestFixture, Category("CourseKit")]
    public class CourseImpactRuleTests
    {
        static readonly ImpactTierRules Rules = ImpactTierRules.Default;

        static ImpactDecision Decide(CourseImpactTier tier, bool down = false, bool immune = false, bool ragdoll = true)
        {
            return CourseImpactRules.Decide(tier, Rules, down, immune, ragdoll);
        }

        [Test]
        public void Weak_IsIgnored_WithZeroDamage()
        {
            var d = Decide(CourseImpactTier.Weak);
            Assert.IsTrue(d.ignored);
            Assert.AreEqual(0, d.damage);
            Assert.IsFalse(d.push); Assert.IsFalse(d.ragdoll); Assert.IsFalse(d.dropCarried);
        }

        [Test]
        public void Light_IsPushOnly()
        {
            var d = Decide(CourseImpactTier.Light);
            Assert.IsFalse(d.ignored);
            Assert.IsTrue(d.push);
            Assert.AreEqual(0, d.damage);
            Assert.IsFalse(d.ragdoll); Assert.IsFalse(d.dropCarried);
            Assert.AreEqual(0f, d.holdSeconds);
        }

        [Test]
        public void Light_IgnoresImmunityAndRagdollAvailability()
        {
            var d = Decide(CourseImpactTier.Light, immune: true, ragdoll: false);
            Assert.IsTrue(d.push);
            Assert.AreEqual(0, d.damage);
        }

        [Test]
        public void MediumAndHeavy_CostHealth_Ragdoll_AndDropTheItem()
        {
            foreach (var tier in new[] { CourseImpactTier.Medium, CourseImpactTier.Heavy })
            {
                var d = Decide(tier);
                Assert.Greater(d.damage, 0, tier.ToString());
                Assert.IsTrue(d.ragdoll, tier.ToString());
                Assert.IsTrue(d.dropCarried, tier.ToString());
                Assert.IsFalse(d.ignored); Assert.IsFalse(d.rehit);
            }
        }

        [Test]
        public void Heavy_DamageAndHold_AreNeverBelowMedium()
        {
            var m = Decide(CourseImpactTier.Medium);
            var h = Decide(CourseImpactTier.Heavy);
            Assert.GreaterOrEqual(h.damage, m.damage);
            Assert.GreaterOrEqual(h.holdSeconds, m.holdSeconds);
            Assert.Greater(h.holdSeconds, 0f, "heavy is a timed ground stun");
        }

        [Test]
        public void Sanitized_RepairsAnAssetWhereHeavyIsWeakerThanMedium()
        {
            var bad = ImpactTierRules.Default;
            bad.mediumDamage = 15;
            bad.heavyDamage = 5;
            bad.mediumHoldSeconds = 2f;
            bad.heavyStunSeconds = 0.5f;
            var m = CourseImpactRules.Decide(CourseImpactTier.Medium, bad, false, false, true);
            var h = CourseImpactRules.Decide(CourseImpactTier.Heavy, bad, false, false, true);
            Assert.GreaterOrEqual(h.damage, m.damage);
            Assert.GreaterOrEqual(h.holdSeconds, m.holdSeconds);
            Assert.GreaterOrEqual(bad.Sanitized().heavyDamage, bad.Sanitized().mediumDamage);
        }

        [Test]
        public void Sanitized_ClampsNonPositiveMediumDamageSoAHitStillCosts()
        {
            var bad = ImpactTierRules.Default;
            bad.mediumDamage = 0;
            bad.heavyDamage = -4;
            var d = CourseImpactRules.Decide(CourseImpactTier.Medium, bad, false, false, true);
            Assert.Greater(d.damage, 0);
            Assert.Greater(CourseImpactRules.Decide(CourseImpactTier.Heavy, bad, false, false, true).damage, 0);
        }

        [Test]
        public void HitOnABodyAlreadyDown_IsARehit_WithZeroDamage()
        {
            foreach (var tier in new[] { CourseImpactTier.Medium, CourseImpactTier.Heavy })
            {
                var d = Decide(tier, down: true);
                Assert.IsTrue(d.rehit, tier.ToString());
                Assert.AreEqual(0, d.damage, tier.ToString());
                Assert.IsFalse(d.dropCarried);
            }
        }

        [Test]
        public void PostRecoveryImmunity_IgnoresMediumAndHeavy()
        {
            foreach (var tier in new[] { CourseImpactTier.Medium, CourseImpactTier.Heavy })
            {
                var d = Decide(tier, immune: true);
                Assert.IsTrue(d.ignored, tier.ToString());
                Assert.AreEqual(0, d.damage);
                Assert.IsFalse(d.ragdoll);
            }
        }

        [Test]
        public void NoRagdollAvailable_StillCostsHealthAndDrops_WithAPushFallback()
        {
            foreach (var tier in new[] { CourseImpactTier.Medium, CourseImpactTier.Heavy })
            {
                var d = Decide(tier, ragdoll: false);
                Assert.Greater(d.damage, 0, tier.ToString());
                Assert.IsTrue(d.dropCarried, tier.ToString());
                Assert.IsFalse(d.ragdoll, tier.ToString());
                Assert.IsTrue(d.push, tier.ToString());
            }
        }

        [Test]
        public void TierForSpeed_Boundaries()
        {
            var r = ImpactTierRules.Default;
            Assert.AreEqual(CourseImpactTier.Weak, CourseImpactRules.TierForSpeed(-3f, r));
            Assert.AreEqual(CourseImpactTier.Weak, CourseImpactRules.TierForSpeed(0f, r));
            Assert.AreEqual(CourseImpactTier.Weak, CourseImpactRules.TierForSpeed(r.lightMinSpeed - 0.01f, r));
            Assert.AreEqual(CourseImpactTier.Light, CourseImpactRules.TierForSpeed(r.lightMinSpeed, r));
            Assert.AreEqual(CourseImpactTier.Light, CourseImpactRules.TierForSpeed(r.mediumMinSpeed - 0.01f, r));
            Assert.AreEqual(CourseImpactTier.Medium, CourseImpactRules.TierForSpeed(r.mediumMinSpeed, r));
            Assert.AreEqual(CourseImpactTier.Medium, CourseImpactRules.TierForSpeed(r.heavyMinSpeed - 0.01f, r));
            Assert.AreEqual(CourseImpactTier.Heavy, CourseImpactRules.TierForSpeed(r.heavyMinSpeed, r));
            Assert.AreEqual(CourseImpactTier.Heavy, CourseImpactRules.TierForSpeed(1000f, r));
        }
    }

    [TestFixture, Category("CourseKit")]
    public class CourseBonusLedgerTests
    {
        static CourseResult Completed(bool official = true)
        {
            return new CourseResult { completed = true, official = official, timeRemaining = 120f, timeElapsed = 180f, runIndex = 1, doorSeed = 42 };
        }

        [Test]
        public void CompletedOfficialDelivered_EarnsDoubleTheLevelPayout()
        {
            foreach (long payout in new long[] { 100, 175, 1250 })
            {
                var l = new CourseBonusLedger();
                bool granted;
                var r = l.Resolve(Completed(), true, payout, 2m, out granted);
                Assert.IsTrue(granted, "payout " + payout);
                Assert.IsTrue(r.bonusEarned);
                Assert.IsTrue(r.bonusPowerUp);
                Assert.AreEqual(payout * 2, r.bonusCash, "payout " + payout);
                Assert.AreEqual(BonusState.Delivered, r.bonus);
                Assert.AreEqual(1, l.GrantCount);
            }
        }

        [Test]
        public void SecondResolve_ReturnsTheSameResult_AndNeverGrantsAgain()
        {
            var l = new CourseBonusLedger();
            bool g1, g2;
            var first = l.Resolve(Completed(), true, 100, 2m, out g1);
            var second = l.Resolve(new CourseResult { completed = false, timedOut = true, official = true }, false, 999, 2m, out g2);
            Assert.IsTrue(g1);
            Assert.IsFalse(g2);
            Assert.AreEqual(1, l.GrantCount);
            Assert.AreEqual(first.bonusCash, second.bonusCash);
            Assert.IsTrue(second.completed);
            Assert.IsTrue(l.Resolved);
        }

        [Test]
        public void LostSphere_EarnsNothing_EvenIfDeliveredIsPassed()
        {
            var l = new CourseBonusLedger();
            Assert.IsTrue(l.MarkLost("fell off the course"));
            bool granted;
            var r = l.Resolve(Completed(), true, 100, 2m, out granted);
            Assert.IsFalse(granted);
            Assert.IsFalse(r.bonusEarned);
            Assert.AreEqual(0L, r.bonusCash);
            Assert.AreEqual(BonusState.Lost, r.bonus);
            Assert.IsTrue(r.completed, "losing the sphere does not fail the race");
            Assert.AreEqual(0, l.GrantCount);
        }

        [Test]
        public void NotCompleted_EarnsNothing()
        {
            foreach (var outcome in new[]
            {
                new CourseResult { timedOut = true, official = true },
                new CourseResult { defeated = true, official = true }
            })
            {
                var l = new CourseBonusLedger();
                l.MarkInPlay();
                bool granted;
                var r = l.Resolve(outcome, true, 100, 2m, out granted);
                Assert.IsFalse(granted);
                Assert.IsFalse(r.bonusEarned);
                Assert.AreEqual(0L, r.bonusCash);
                Assert.IsFalse(r.bonusPowerUp);
                Assert.AreNotEqual(BonusState.Delivered, r.bonus);
            }
        }

        [Test]
        public void NotOfficial_EarnsNothing()
        {
            var l = new CourseBonusLedger();
            bool granted;
            var r = l.Resolve(Completed(official: false), true, 100, 2m, out granted);
            Assert.IsFalse(granted);
            Assert.IsFalse(r.bonusEarned);
            Assert.AreEqual(0L, r.bonusCash);
            Assert.AreEqual(0, l.GrantCount);
        }

        [Test]
        public void MarkLost_ReturnsTrueOnce_AndCannotBeRevivedByInPlay()
        {
            var l = new CourseBonusLedger();
            l.MarkInPlay();
            Assert.AreEqual(BonusState.InPlay, l.State);
            Assert.IsTrue(l.MarkLost("out of bounds"));
            Assert.IsFalse(l.MarkLost("again"));
            Assert.AreEqual("out of bounds", l.LostReason);
            l.MarkInPlay();
            Assert.AreEqual(BonusState.Lost, l.State);
        }

        [Test]
        public void MarkLost_AfterResolve_IsRefused()
        {
            var l = new CourseBonusLedger();
            bool granted;
            l.Resolve(Completed(), true, 100, 2m, out granted);
            Assert.IsFalse(l.MarkLost("too late"));
            Assert.AreEqual(BonusState.Delivered, l.State);
        }

        [Test]
        public void CompletionWithoutTheSphere_IsStillCompleted()
        {
            var l = new CourseBonusLedger();
            bool granted;
            var r = l.Resolve(Completed(), false, 100, 2m, out granted);
            Assert.IsTrue(r.completed);
            Assert.IsFalse(r.bonusEarned);
            Assert.IsFalse(granted);
            Assert.AreEqual(BonusState.NotStarted, r.bonus);
            Assert.AreEqual(0L, r.bonusCash);
        }

        [Test]
        public void Reset_AllowsAFreshRunToBeGrantedAgain()
        {
            var l = new CourseBonusLedger();
            bool granted;
            l.Resolve(Completed(), true, 100, 2m, out granted);
            l.Reset();
            Assert.IsFalse(l.Resolved);
            Assert.AreEqual(BonusState.NotStarted, l.State);
            Assert.AreEqual(0, l.GrantCount);
            l.Resolve(Completed(), true, 100, 2m, out granted);
            Assert.IsTrue(granted);
            Assert.AreEqual(1, l.GrantCount);
        }
    }

    [TestFixture, Category("CourseKit")]
    public class CourseValidationTests
    {
        // Three modules laid end to end along +X, each 10 m long, touching but not overlapping.
        static ModuleSnapshot Module(int i, string id)
        {
            float x0 = i * 10f;
            return new ModuleSnapshot
            {
                id = id,
                displayName = id,
                revision = "r1",
                order = i,
                isStart = i == 0,
                isFinish = i == 2,
                hasEntry = true,
                hasExit = true,
                entryX = x0, entryY = 1f, entryZ = 0f,
                exitX = x0 + 10f, exitY = 1f, exitZ = 0f,
                minX = x0, minY = 0f, minZ = -2f,
                maxX = x0 + 10f, maxY = 5f, maxZ = 2f,
                hasCheckpoint = true,
                pieceCount = 2
            };
        }

        static List<ModuleSnapshot> Good()
        {
            return new List<ModuleSnapshot> { Module(0, "MOD-01"), Module(1, "MOD-02"), Module(2, "MOD-03") };
        }

        static List<ValidationIssue> Run(List<ModuleSnapshot> m)
        {
            return CourseValidation.Validate(m, 1f, 0.25f);
        }

        static bool Has(List<ValidationIssue> issues, string code)
        {
            foreach (var i in issues) if (i.code == code) return true;
            return false;
        }

        [Test]
        public void WellFormedThreeModuleCourse_HasNoIssues()
        {
            var issues = Run(Good());
            Assert.AreEqual(0, issues.Count, string.Join("; ", issues.ConvertAll(i => i.ToString())));
        }

        [Test]
        public void NoModules_IsAnError()
        {
            Assert.IsTrue(Has(Run(new List<ModuleSnapshot>()), "NO_MODULES"));
            Assert.IsTrue(Has(CourseValidation.Validate(null, 1f, 0.25f), "NO_MODULES"));
        }

        [Test]
        public void MissingId_IsReported()
        {
            var m = Good(); m[1].id = "";
            Assert.IsTrue(Has(Run(m), "MISSING_ID"));
        }

        [Test]
        public void DuplicateId_IsReported()
        {
            var m = Good(); m[2].id = m[0].id;
            Assert.IsTrue(Has(Run(m), "DUPLICATE_ID"));
        }

        [Test]
        public void MissingEntry_AndMissingExit_AreReported()
        {
            var a = Good(); a[1].hasEntry = false;
            Assert.IsTrue(Has(Run(a), "MISSING_ENTRY"));
            var b = Good(); b[1].hasExit = false;
            Assert.IsTrue(Has(Run(b), "MISSING_EXIT"));
        }

        [Test]
        public void MissingCheckpoint_IsReported()
        {
            var m = Good(); m[1].hasCheckpoint = false;
            Assert.IsTrue(Has(Run(m), "MISSING_CHECKPOINT"));
        }

        [Test]
        public void MissingPieceReference_IsReported()
        {
            var m = Good(); m[1].missingPieceRefs = 1;
            Assert.IsTrue(Has(Run(m), "MISSING_REFERENCE"));
        }

        [Test]
        public void HazardConfiguration_IsReported()
        {
            var m = Good(); m[1].unconfiguredHazards = 2;
            Assert.IsTrue(Has(Run(m), "HAZARD_CONFIG"));
        }

        [Test]
        public void TwoStarts_AndNoFinish_AreReported()
        {
            var a = Good(); a[1].isStart = true;
            Assert.IsTrue(Has(Run(a), "START_COUNT"));
            var b = Good(); b[0].isStart = false;
            Assert.IsTrue(Has(Run(b), "START_COUNT"), "zero starts is also wrong");
            var c = Good(); c[2].isFinish = false;
            Assert.IsTrue(Has(Run(c), "MISSING_FINISH"));
        }

        [Test]
        public void ThreeMetreSeam_IsReported_AndASmallOneIsNot()
        {
            var big = Good();
            big[1].entryX = big[0].exitX + 3f;
            Assert.IsTrue(Has(Run(big), "SEAM"));

            var small = Good();
            small[1].entryX = small[0].exitX + 0.5f;
            Assert.IsFalse(Has(Run(small), "SEAM"));
        }

        [Test]
        public void OverlappingBounds_AreReported()
        {
            var m = Good();
            m[1].minX = 8f; // 2 m inside module 0
            Assert.IsTrue(Has(Run(m), "INTERSECTION"));
        }

        [Test]
        public void BlockedSockets_AreReported()
        {
            var m = Good();
            m[1].entryBlocked = true;
            m[2].exitBlocked = true;
            var issues = Run(m);
            Assert.IsTrue(Has(issues, "ENTRY_BLOCKED"));
            Assert.IsTrue(Has(issues, "EXIT_BLOCKED"));
        }

        [Test]
        public void MissingRevision_IsAWarningNotAnError()
        {
            var m = Good(); m[1].revision = null;
            var issues = Run(m);
            Assert.IsTrue(Has(issues, "MISSING_REVISION"));
            Assert.AreEqual(0, CourseValidation.Count(issues, CourseValidation.Error));
        }

        [Test]
        public void InvertedBounds_AreAnError()
        {
            var m = Good();
            m[1].maxX = m[1].minX - 1f;
            Assert.IsTrue(Has(Run(m), "INVALID_BOUNDS"));
        }

        [Test]
        public void SocketFarOutsideItsBounds_IsAWarning()
        {
            var m = Good();
            m[1].entryX = m[1].minX - 3f;
            var issues = Run(m);
            Assert.IsTrue(Has(issues, "ENTRY_OUTSIDE_BOUNDS"));
            Assert.AreEqual(0, CourseValidation.Count(issues, CourseValidation.Error));
        }

        [Test]
        public void EveryDefectBeyondWarnings_IsCountedAsAnError()
        {
            var m = Good(); m[1].hasCheckpoint = false;
            var issues = Run(m);
            Assert.AreEqual(1, CourseValidation.Count(issues, CourseValidation.Error));
            Assert.AreEqual(0, CourseValidation.Count(issues, CourseValidation.Warning));
        }
    }
}
