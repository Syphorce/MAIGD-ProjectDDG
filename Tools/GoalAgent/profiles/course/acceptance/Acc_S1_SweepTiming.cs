// FROZEN acceptance criteria for C-SWEEP-WARN-LOGIC (Engineering Lead, 2026-11-15, written BEFORE generation).
// Source: GDD Rev 2 Appendix MGPS-V1 / TNC-MGPS-002 order I4 "Sweeping Lane (04): ... observable warning" and the
// piece contract "warning/telegraph". Timing thresholds below are TEMP engineering defaults, not HCD-approved values.
// The coding agent must not edit anything under acceptance/ (hash-checked by FROZEN.json at every start).
using System;
using DeathDebt.Experimental.CourseKit;

public static class Acc_S1_SweepTiming
{
    const double Tol = 1e-3;

    public static void T_01_ArmSpacing_IsFullTurnDividedByArmCount()
    {
        A.Near(90, CourseSweepWarningRules.ArmSpacingDegrees(4), Tol, "4 arms");
        A.Near(360, CourseSweepWarningRules.ArmSpacingDegrees(1), Tol, "1 arm");
        A.Near(120, CourseSweepWarningRules.ArmSpacingDegrees(3), Tol, "3 arms");
    }

    public static void T_02_ArmSpacing_RejectsFewerThanOneArm()
    {
        A.Throws<ArgumentOutOfRangeException>(() => CourseSweepWarningRules.ArmSpacingDegrees(0));
        A.Throws<ArgumentOutOfRangeException>(() => CourseSweepWarningRules.ArmSpacingDegrees(-2));
    }

    public static void T_03_DegreesUntilNextArm_WrapsIntoOneSpacing()
    {
        A.Near(30, CourseSweepWarningRules.DegreesUntilNextArm(30f, 4), Tol, "30 ahead");
        A.Near(0, CourseSweepWarningRules.DegreesUntilNextArm(90f, 4), Tol, "next arm is exactly on the target");
        A.Near(10, CourseSweepWarningRules.DegreesUntilNextArm(100f, 4), Tol, "100 -> 10");
        A.Near(80, CourseSweepWarningRules.DegreesUntilNextArm(-10f, 4), Tol, "target just behind an arm");
        A.Near(10, CourseSweepWarningRules.DegreesUntilNextArm(370f, 4), Tol, "more than a turn");
        A.Near(0.5, CourseSweepWarningRules.DegreesUntilNextArm(720.5f, 4), Tol, "two turns plus a half degree");
    }

    public static void T_04_DegreesUntilNextArm_NeverReturnsAFullSpacing()
    {
        foreach (float x in new[] { 359.99997f, -0.00001f, 89.99999f, 179.99998f, -90f, 1e6f })
        {
            float r = CourseSweepWarningRules.DegreesUntilNextArm(x, 4);
            A.True(r >= 0f && r < 90f, "result for " + x + " must be in [0, 90) but was " + r);
        }
    }

    public static void T_05_DegreesUntilNextArm_NonFiniteInputIsNeverAWarning()
    {
        A.True(float.IsPositiveInfinity(CourseSweepWarningRules.DegreesUntilNextArm(float.NaN, 4)), "NaN -> +Infinity");
        A.True(float.IsPositiveInfinity(CourseSweepWarningRules.DegreesUntilNextArm(float.PositiveInfinity, 4)), "Inf -> +Infinity");
    }

    public static void T_06_SecondsUntilNextArm_UsesSpeedMagnitude()
    {
        A.Near(0.5, CourseSweepWarningRules.SecondsUntilNextArm(30f, 4, 60f), Tol, "30 deg at 60 deg/s");
        A.Near(0.5, CourseSweepWarningRules.SecondsUntilNextArm(30f, 4, -60f), Tol, "direction is already in the angle; speed sign ignored");
        A.Near(0.75, CourseSweepWarningRules.SecondsUntilNextArm(45f, 4, 60f), Tol, "scene example: 45 deg ahead, 60 deg/s");
        A.Near(0, CourseSweepWarningRules.SecondsUntilNextArm(0f, 4, 60f), Tol, "arm on the target now");
    }

    public static void T_07_SecondsUntilNextArm_StoppedSweeperNeverArrives()
    {
        A.True(float.IsPositiveInfinity(CourseSweepWarningRules.SecondsUntilNextArm(30f, 4, 0f)), "0 deg/s");
        A.True(float.IsPositiveInfinity(CourseSweepWarningRules.SecondsUntilNextArm(30f, 4, 0.00001f)), "below 1e-4 deg/s");
    }

    public static void T_08_Evaluate_ThresholdsAreInclusive()
    {
        A.Eq(SweepWarningLevel.None, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 2.0f, 1.0f, 0.4f), "far in time");
        A.Eq(SweepWarningLevel.Approaching, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 1.0f, 1.0f, 0.4f), "exactly approach");
        A.Eq(SweepWarningLevel.Approaching, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 0.8f, 1.0f, 0.4f), "approaching");
        A.Eq(SweepWarningLevel.Imminent, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 0.4f, 1.0f, 0.4f), "exactly imminent");
        A.Eq(SweepWarningLevel.Imminent, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 0f, 1.0f, 0.4f), "arm on the player");
    }

    public static void T_09_Evaluate_OnlyInsideTheSweptDiscAndWhileActive()
    {
        A.Eq(SweepWarningLevel.None, CourseSweepWarningRules.Evaluate(false, 2f, 4.5f, 0.2f, 1.0f, 0.4f), "paused (countdown/result)");
        A.Eq(SweepWarningLevel.None, CourseSweepWarningRules.Evaluate(true, 4.6f, 4.5f, 0.2f, 1.0f, 0.4f), "outside the radius");
        A.Eq(SweepWarningLevel.Imminent, CourseSweepWarningRules.Evaluate(true, 4.5f, 4.5f, 0.2f, 1.0f, 0.4f), "on the radius counts as inside");
        A.Eq(SweepWarningLevel.None, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, float.PositiveInfinity, 1.0f, 0.4f), "stopped sweeper");
        A.Eq(SweepWarningLevel.None, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, float.NaN, 1.0f, 0.4f), "NaN time");
        A.Eq(SweepWarningLevel.None, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, -0.1f, 1.0f, 0.4f), "negative time");
    }

    public static void T_10_Evaluate_BadThresholdsAreSafe()
    {
        A.Eq(SweepWarningLevel.None, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 0.1f, 0f, 0f), "approach 0 disables the warning");
        A.Eq(SweepWarningLevel.Imminent, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 0.9f, 1.0f, 2.0f), "imminent above approach is clamped to approach");
        A.Eq(SweepWarningLevel.Approaching, CourseSweepWarningRules.Evaluate(true, 2f, 4.5f, 0.9f, 1.0f, -1f), "negative imminent = no imminent stage");
    }

    public static void T_11_BlinkOn_HalfPeriodSquareWave()
    {
        A.True(CourseSweepWarningRules.BlinkOn(0f, 6f), "on at t=0");
        A.True(!CourseSweepWarningRules.BlinkOn(1f / 12f + 0.001f, 6f), "off in the second half period");
        A.True(CourseSweepWarningRules.BlinkOn(1f / 6f + 0.001f, 6f), "on again after a full period");
        A.True(CourseSweepWarningRules.BlinkOn(3.3f, 0f), "0 Hz = steady on");
        A.True(CourseSweepWarningRules.BlinkOn(3.3f, -1f), "negative Hz = steady on");
    }
}
