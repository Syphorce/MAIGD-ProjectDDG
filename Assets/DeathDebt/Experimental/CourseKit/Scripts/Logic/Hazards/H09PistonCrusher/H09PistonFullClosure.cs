using System;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-FINAL-001 H09 opt-in <c>fullClosure</c> (HCD D-A7-06 + A3): engine-free arithmetic. With fullClosure off every
    /// function returns the configured value unchanged, so existing gates and the Hazard Lab are byte-for-byte unaffected.
    /// </summary>
    public static class PistonFullClosure
    {
        // TEMP (provisional, not HCD-approved values): extra clear-away velocity for a ragdolled body, no damage involved.
        public const double EjectSpeed = 7.0, EjectUp = 2.5;
        /// <summary>Distance beyond the gate's entry face where a relocated capsule is put (m).</summary>
        public const double EntryClearance = 0.6;
        /// <summary>Keep a relocated capsule this far inside the lane walls (m).</summary>
        public const double LaneInset = 0.4;

        /// <summary>Effective stroke: jaws laneWidth/2 (faces meet, gap 0); ceiling = rest underside (underside 0, flush). Off = configured.</summary>
        public static double Stroke(bool fullClosure, bool ceiling, double configured, double laneWidth, double restUnderside)
        {
            if (!fullClosure) return configured;
            return ceiling ? restUnderside : laneWidth * 0.5;
        }

        public static double JawGap(double laneWidth, double offset0, double offset1)
        {
            return laneWidth - offset0 - offset1;
        }

        public static double CeilingUnderside(double restUnderside, double offset)
        {
            return restUnderside - offset;
        }

        /// <summary>
        /// Piece-local point (x across the lane, z along it, +Z = travel) on the ENTRY side: z is always negative (never forward),
        /// clear of the gate's own length; x is kept and clamped inside the lane.
        /// </summary>
        public static void EntrySidePoint(double localX, double laneWidth, double gateLength, out double x, out double z)
        {
            double lim = Math.Max(0.0, laneWidth * 0.5 - LaneInset);
            x = Math.Min(lim, Math.Max(-lim, localX));
            z = -(gateLength * 0.5 + EntryClearance);
        }
    }
}
