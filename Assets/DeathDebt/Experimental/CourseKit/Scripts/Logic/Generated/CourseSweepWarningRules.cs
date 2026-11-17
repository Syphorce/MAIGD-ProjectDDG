using System;

namespace DeathDebt.Experimental.CourseKit
{
    public enum SweepWarningLevel
    {
        None = 0,
        Approaching = 1,
        Imminent = 2
    }

    public static class CourseSweepWarningRules
    {
        public static float ArmSpacingDegrees(int armCount)
        {
            if (armCount < 1)
                throw new ArgumentOutOfRangeException(nameof(armCount), "armCount must be at least 1.");
            return 360f / armCount;
        }

        public static float DegreesUntilNextArm(float degreesFromArmToTarget, int armCount)
        {
            float spacing = ArmSpacingDegrees(armCount);
            if (float.IsNaN(degreesFromArmToTarget) || float.IsInfinity(degreesFromArmToTarget))
                return float.PositiveInfinity;

            float r = degreesFromArmToTarget % spacing;
            if (r < 0f) r += spacing;
            if (r >= spacing || r < 0f || float.IsNaN(r)) return 0f;
            return r;
        }

        public static float SecondsUntilNextArm(float degreesFromArmToTarget, int armCount, float degreesPerSecond)
        {
            float speed = MathF.Abs(degreesPerSecond);
            if (float.IsNaN(speed) || speed < 1e-4f)
                return float.PositiveInfinity;
            float deg = DegreesUntilNextArm(degreesFromArmToTarget, armCount);
            if (float.IsInfinity(deg)) return float.PositiveInfinity;
            return deg / speed;
        }

        public static SweepWarningLevel Evaluate(bool sweeperActive, float distanceFromAxis, float sweepRadius,
            float secondsUntilArm, float approachSeconds, float imminentSeconds)
        {
            if (!sweeperActive) return SweepWarningLevel.None;
            if (!(distanceFromAxis <= sweepRadius)) return SweepWarningLevel.None;
            if (float.IsNaN(secondsUntilArm) || float.IsInfinity(secondsUntilArm) || secondsUntilArm < 0f)
                return SweepWarningLevel.None;
            if (float.IsNaN(approachSeconds) || approachSeconds <= 0f) return SweepWarningLevel.None;

            float imminent = imminentSeconds;
            if (float.IsNaN(imminent)) imminent = -1f;
            if (imminent > approachSeconds) imminent = approachSeconds;

            if (imminent >= 0f && secondsUntilArm <= imminent) return SweepWarningLevel.Imminent;
            if (secondsUntilArm <= approachSeconds) return SweepWarningLevel.Approaching;
            return SweepWarningLevel.None;
        }

        public static bool BlinkOn(float timeSeconds, float blinkHz)
        {
            if (!(blinkHz > 0f)) return true;
            double v = (double)timeSeconds * blinkHz * 2.0;
            if (double.IsNaN(v) || double.IsInfinity(v)) return true;
            double f = Math.Floor(v);
            return f % 2.0 == 0.0;
        }
    }
}
