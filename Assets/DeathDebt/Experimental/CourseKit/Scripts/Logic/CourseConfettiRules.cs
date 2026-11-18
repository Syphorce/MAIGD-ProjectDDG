using System;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>What a hit on a body that is already down (an accepted "re-hit": physical shove, no Health loss) shows.</summary>
    public enum ConfettiRehitMode
    {
        /// <summary>No burst for re-hits.</summary>
        None = 0,
        /// <summary>The Light amount: a re-hit is a shove without damage, like a Light push. (Default.)</summary>
        LightAmount = 1,
        /// <summary>The amount of the re-hit's own tier.</summary>
        SameTier = 2
    }

    /// <summary>
    /// Confetti particles per accepted impact tier. PROVISIONAL (TEMP) engineering proposal (1:2:4), not an HCD numeric ruling.
    /// Only the order Light &lt; Medium &lt; Heavy is an HCD direction (TNC F08 order, 2026-11-18).
    /// </summary>
    [Serializable]
    public struct ConfettiAmounts
    {
        public int light;
        public int medium;
        public int heavy;

        public static ConfettiAmounts Default
        {
            get { return new ConfettiAmounts { light = 12, medium = 24, heavy = 48 }; }
        }

        /// <summary>Keeps the HCD order strict: Light &gt;= 1, Medium &gt; Light, Heavy &gt; Medium.</summary>
        public ConfettiAmounts Sanitized()
        {
            var a = this;
            if (a.light < 1) a.light = 1;
            if (a.medium <= a.light) a.medium = a.light + 1;
            if (a.heavy <= a.medium) a.heavy = a.medium + 1;
            return a;
        }

        public int For(CourseImpactTier tier)
        {
            switch (tier)
            {
                case CourseImpactTier.Light: return light;
                case CourseImpactTier.Medium: return medium;
                case CourseImpactTier.Heavy: return heavy;
                default: return 0;
            }
        }
    }

    /// <summary>
    /// Pure presentation rules for the impact confetti. It never decides whether a hit counts: it only reads the
    /// <see cref="ImpactDecision"/> that <see cref="CourseImpactRules.Decide"/> already produced.
    /// </summary>
    public static class CourseConfettiRules
    {
        /// <summary>Particles to emit for one impact decision. 0 = no burst (ignored/blocked hits, Weak tier, re-hits when switched off).</summary>
        public static int BurstCount(ImpactDecision decision, ConfettiAmounts amounts, ConfettiRehitMode rehitMode)
        {
            if (decision.ignored) return 0;
            var a = amounts.Sanitized();
            if (decision.rehit)
            {
                switch (rehitMode)
                {
                    case ConfettiRehitMode.None: return 0;
                    case ConfettiRehitMode.SameTier: return a.For(decision.tier);
                    default: return a.light;
                }
            }
            return a.For(decision.tier);
        }

        /// <summary>
        /// Safety net against a double report of one contact: the same source again within <paramref name="window"/> seconds
        /// at the same or a lower tier is not shown twice. (Course pieces already apply their own per-actor cooldowns.)
        /// </summary>
        public static bool IsDuplicate(string lastSource, double lastTime, CourseImpactTier lastTier,
                                       string source, double now, CourseImpactTier tier, float window)
        {
            if (window <= 0f || lastSource == null) return false;
            if (!string.Equals(lastSource, source ?? "", StringComparison.Ordinal)) return false;
            double dt = now - lastTime;
            return dt >= 0.0 && dt < window && tier <= lastTier;
        }
    }
}
