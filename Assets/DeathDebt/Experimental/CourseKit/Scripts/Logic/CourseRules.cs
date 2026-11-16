using System;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>Small project-owned generator so a seed gives the same result on every machine and Unity version.</summary>
    public struct DeterministicRng
    {
        uint state;

        public DeterministicRng(int seed)
        {
            state = (uint)seed * 2654435761u + 0x9E3779B9u;
            if (state == 0u) state = 0x1234567u;
        }

        public uint NextUInt()
        {
            uint x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return x;
        }

        /// <summary>Uniform in [0, maxExclusive).</summary>
        public int Range(int maxExclusive)
        {
            if (maxExclusive <= 1) return 0;
            return (int)(NextUInt() % (uint)maxExclusive);
        }

        /// <summary>Uniform in [0, 1).</summary>
        public float Value()
        {
            return (NextUInt() & 0xFFFFFF) / 16777216f;
        }
    }

    /// <summary>Fake-door assignment (TNC-MGPS-002 I4). true = fake (solid bumper), false = real (opens).</summary>
    public static class DoorAssignment
    {
        /// <summary>
        /// Chooses <paramref name="fakesPerRow"/> fake doors in every row. The count is clamped so that
        /// every row keeps at least one real door, which guarantees a route through a full-width row.
        /// </summary>
        public static bool[][] Assign(int seed, int rows, int doorsPerRow, int fakesPerRow)
        {
            if (rows < 0) rows = 0;
            if (doorsPerRow < 1) doorsPerRow = 1;
            int fakes = Math.Max(0, Math.Min(fakesPerRow, doorsPerRow - 1));
            var rng = new DeterministicRng(seed);
            var result = new bool[rows][];
            for (int r = 0; r < rows; r++)
            {
                var row = new bool[doorsPerRow];
                // Partial Fisher-Yates over door indices.
                var order = new int[doorsPerRow];
                for (int i = 0; i < doorsPerRow; i++) order[i] = i;
                for (int i = 0; i < fakes; i++)
                {
                    int j = i + rng.Range(doorsPerRow - i);
                    int t = order[i]; order[i] = order[j]; order[j] = t;
                    row[order[i]] = true;
                }
                result[r] = row;
            }
            return result;
        }

        /// <summary>True when every row has at least one real door.</summary>
        public static bool HasRoute(bool[][] fake)
        {
            if (fake == null) return false;
            for (int r = 0; r < fake.Length; r++)
            {
                bool anyReal = false;
                var row = fake[r];
                if (row == null) return false;
                for (int d = 0; d < row.Length; d++) if (!row[d]) { anyReal = true; break; }
                if (!anyReal) return false;
            }
            return true;
        }

        public static int CountFakes(bool[] row)
        {
            int n = 0;
            if (row != null) for (int i = 0; i < row.Length; i++) if (row[i]) n++;
            return n;
        }
    }

    /// <summary>Closed-form motion, so a piece's pose depends only on the course clock (exact phase, instant reset).</summary>
    public static class CourseMotion
    {
        const double TwoPi = Math.PI * 2.0;

        /// <summary>Offset along the axis in metres: bias + amplitude * sin(2*pi*(time/period + phase01)).</summary>
        public static float LinearOffset(float time, float amplitude, float period, float phase01, float bias, bool reverse)
        {
            if (period <= 1e-4f) return bias;
            double s = Math.Sin(TwoPi * (time / period + phase01));
            return bias + (float)(amplitude * s) * (reverse ? -1f : 1f);
        }

        /// <summary>Speed along the axis in metres per second.</summary>
        public static float LinearVelocity(float time, float amplitude, float period, float phase01, bool reverse)
        {
            if (period <= 1e-4f) return 0f;
            double c = Math.Cos(TwoPi * (time / period + phase01));
            return (float)(amplitude * TwoPi / period * c) * (reverse ? -1f : 1f);
        }

        public static float MaxLinearSpeed(float amplitude, float period)
        {
            return period <= 1e-4f ? 0f : (float)(Math.Abs(amplitude) * TwoPi / period);
        }

        /// <summary>
        /// Rotation about the up axis in degrees. Clockwise means clockwise seen from above,
        /// which is a POSITIVE angle about Unity's +Y axis.
        /// </summary>
        public static float RotatorAngle(float time, float degreesPerSecond, float phaseDegrees, bool clockwise)
        {
            float a = phaseDegrees + time * degreesPerSecond * (clockwise ? 1f : -1f);
            a %= 360f;
            if (a < 0f) a += 360f;
            if (a >= 360f) a -= 360f;   // a tiny negative value can round up to exactly 360
            return a;
        }
    }

    /// <summary>The four gameplay impact tiers (HCD Q2). NOT the Hazard Lab's Light/Heavy names.</summary>
    public enum CourseImpactTier
    {
        /// <summary>No reaction.</summary>
        Weak = 0,
        /// <summary>Controlled push. No stagger, no ragdoll, no Health loss.</summary>
        Light = 1,
        /// <summary>Health loss + physical ragdoll + drop the carried item.</summary>
        Medium = 2,
        /// <summary>Health loss + physical ragdoll + timed ground stun + drop the carried item.</summary>
        Heavy = 3
    }

    /// <summary>Tier thresholds and costs. All values PROVISIONAL (TEMP) pending HCD playtest.</summary>
    [Serializable]
    public struct ImpactTierRules
    {
        /// <summary>Closing speed (m/s) at or above which a speed-rated contact is Light / Medium / Heavy.</summary>
        public float lightMinSpeed;
        public float mediumMinSpeed;
        public float heavyMinSpeed;
        public int mediumDamage;
        public int heavyDamage;
        /// <summary>Seconds the body must stay down before a get-up may start.</summary>
        public float mediumHoldSeconds;
        public float heavyStunSeconds;
        /// <summary>Seconds after regaining control during which Medium/Heavy hits are ignored.</summary>
        public float postRecoveryImmunitySeconds;

        public static ImpactTierRules Default
        {
            get
            {
                return new ImpactTierRules
                {
                    lightMinSpeed = 1f,
                    mediumMinSpeed = 3.5f,
                    heavyMinSpeed = 8f,
                    mediumDamage = 10,
                    heavyDamage = 20,
                    mediumHoldSeconds = 0.6f,
                    heavyStunSeconds = 2.5f,
                    postRecoveryImmunitySeconds = 1f
                };
            }
        }

        /// <summary>Heavy never costs less than Medium (HCD Q2); negative values are clamped.</summary>
        public ImpactTierRules Sanitized()
        {
            var r = this;
            if (r.mediumDamage < 1) r.mediumDamage = 1;
            if (r.heavyDamage < r.mediumDamage) r.heavyDamage = r.mediumDamage;
            if (r.mediumMinSpeed < r.lightMinSpeed) r.mediumMinSpeed = r.lightMinSpeed;
            if (r.heavyMinSpeed < r.mediumMinSpeed) r.heavyMinSpeed = r.mediumMinSpeed;
            if (r.mediumHoldSeconds < 0f) r.mediumHoldSeconds = 0f;
            if (r.heavyStunSeconds < r.mediumHoldSeconds) r.heavyStunSeconds = r.mediumHoldSeconds;
            if (r.postRecoveryImmunitySeconds < 0f) r.postRecoveryImmunitySeconds = 0f;
            return r;
        }
    }

    /// <summary>What one impact does. Produced by <see cref="CourseImpactRules.Decide"/>; applied by CourseActor.</summary>
    public struct ImpactDecision
    {
        public CourseImpactTier tier;
        /// <summary>True when the hit had no effect at all.</summary>
        public bool ignored;
        public string reason;
        public int damage;
        public bool push;
        public bool ragdoll;
        /// <summary>The body is already down: add a physical shove only.</summary>
        public bool rehit;
        public bool dropCarried;
        public float holdSeconds;
    }

    public static class CourseImpactRules
    {
        /// <summary>Maps a closing speed to a tier for speed-rated sources (tumbling cubes).</summary>
        public static CourseImpactTier TierForSpeed(float closingSpeed, ImpactTierRules rules)
        {
            var r = rules.Sanitized();
            if (closingSpeed >= r.heavyMinSpeed) return CourseImpactTier.Heavy;
            if (closingSpeed >= r.mediumMinSpeed) return CourseImpactTier.Medium;
            if (closingSpeed >= r.lightMinSpeed) return CourseImpactTier.Light;
            return CourseImpactTier.Weak;
        }

        /// <summary>
        /// The single source of truth for the four-tier contract.
        /// <paramref name="actorDown"/>: body is ragdolled or getting up.
        /// <paramref name="immune"/>: inside the post-recovery window.
        /// <paramref name="ragdollAvailable"/>: a gameplay ragdoll is bound and ready.
        /// </summary>
        public static ImpactDecision Decide(CourseImpactTier tier, ImpactTierRules rules, bool actorDown, bool immune, bool ragdollAvailable)
        {
            var r = rules.Sanitized();
            var d = new ImpactDecision { tier = tier };

            if (tier == CourseImpactTier.Weak)
            {
                d.ignored = true;
                d.reason = "weak";
                return d;
            }

            if (tier == CourseImpactTier.Light)
            {
                if (actorDown) { d.ignored = true; d.reason = "light-while-down"; return d; }
                d.push = true;
                d.reason = "light-push";
                return d;
            }

            // Medium / Heavy
            if (actorDown)
            {
                // One knockdown costs Health once. A hit on a body that is already down only shoves it.
                d.rehit = true;
                d.reason = "rehit-while-down";
                return d;
            }
            if (immune)
            {
                d.ignored = true;
                d.reason = "post-recovery-immunity";
                return d;
            }

            bool heavy = tier == CourseImpactTier.Heavy;
            d.damage = heavy ? r.heavyDamage : r.mediumDamage;
            d.dropCarried = true;
            d.holdSeconds = heavy ? r.heavyStunSeconds : r.mediumHoldSeconds;
            if (ragdollAvailable)
            {
                d.ragdoll = true;
                d.reason = heavy ? "heavy-ragdoll" : "medium-ragdoll";
            }
            else
            {
                // Honest fallback: Health and drop still apply; the caller uses a push + steering lock and reports it.
                d.push = true;
                d.reason = heavy ? "heavy-no-ragdoll-fallback" : "medium-no-ragdoll-fallback";
            }
            return d;
        }
    }
}
