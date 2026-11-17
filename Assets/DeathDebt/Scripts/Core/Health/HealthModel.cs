using System;

namespace DeathDebt.Core.Health
{
    public enum HitOutcome
    {
        /// <summary>Damage applied; the invulnerability window started.</summary>
        Applied,
        /// <summary>A stronger contact in the same physics step: only the difference was applied (highest-wins rule).</summary>
        UpgradedSameStep,
        /// <summary>Another contact in the same physics step that was not stronger; ignored.</summary>
        IgnoredSameStep,
        /// <summary>Inside the post-hit invulnerability window; ignored.</summary>
        IgnoredInvulnerable,
        /// <summary>A Guard charge took the whole hit; the invulnerability window started.</summary>
        AbsorbedByGuard,
        /// <summary>The player is already dead; ignored.</summary>
        IgnoredDead,
        /// <summary>Zero or negative damage; ignored (no invulnerability window).</summary>
        IgnoredNoDamage,
    }

    public struct HitResult
    {
        public HitOutcome outcome;
        /// <summary>Health actually removed by this call (0 when ignored or absorbed).</summary>
        public int damageApplied;
        public int healthAfter;
        /// <summary>This call took Health to 0 with no second life left. Reported once per run.</summary>
        public bool died;
        /// <summary>This call reached 0 Health and a second-life charge revived the player.</summary>
        public bool revived;

        /// <summary>True when the contact counted (the hazard should be consumed).</summary>
        public bool Accepted => outcome == HitOutcome.Applied || outcome == HitOutcome.UpgradedSameStep || outcome == HitOutcome.AbsorbedByGuard;
    }

    /// <summary>How a non-hazard penalty (zero-cash financial penalty, GDD §5.5) interacts with the Health rules.</summary>
    public struct PenaltyApplication
    {
        // TEMP (not HCD-approved): the defaults below are the Systems Design recommendation pending HCD confirmation.
        public bool canKill;
        public bool ignoresInvulnerability;
        public bool startsInvulnerability;

        public static PenaltyApplication TempDefault => new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false };
    }

    /// <summary>
    /// The player's Health pool (GDD Rev 2 §4.3.1): Health in [0, MaxHealth], variable damage per hit, a post-hit
    /// invulnerability window, highest-damage-wins for contacts in one physics step, Guard charges, Heal clamped to max,
    /// and a once-per-charge second life. Pure logic: the caller supplies time and a physics-step key, so the rules are
    /// testable without Unity. One instance lives for one run; <see cref="BeginRun"/> starts the next.
    /// </summary>
    public sealed class HealthModel
    {
        /// <summary>APPROVED base window (§4.3.1). Cards may extend it later.</summary>
        public const double BaseInvulnerabilitySeconds = 0.5;

        double invulnerableUntil = double.NegativeInfinity;
        long lastHitStep = long.MinValue;
        int lastHitDamage;

        public int MaxHealth { get; private set; }
        public int Current { get; private set; }
        public bool IsDead { get; private set; }
        public double InvulnerabilitySeconds { get; set; } = BaseInvulnerabilitySeconds;

        public int GuardCharges { get; private set; }
        public int MaxGuardCharges { get; set; } = 2;

        /// <summary>Design hook (§4.3.1): an acquired second-life effect. Nothing grants it in G1.</summary>
        public int SecondLifeCharges { get; private set; }
        /// <summary>TEMP (not HCD-approved, Appendix G): Health after a revive, as a fraction of MaxHealth (at least 1).</summary>
        public double ReviveHealthFraction { get; set; } = 0.25;
        /// <summary>TEMP (not HCD-approved, Appendix G): a revive starts the invulnerability window.</summary>
        public bool ReviveStartsInvulnerability { get; set; } = true;

        public HealthModel(int maxHealth) { BeginRun(maxHealth); }

        /// <summary>New run (§5.1 Run Start): full Health at the upgraded maximum; run-scoped effects cleared.</summary>
        public void BeginRun(int maxHealth)
        {
            if (maxHealth < 1) throw new ArgumentOutOfRangeException(nameof(maxHealth), "Max Health must be at least 1.");
            MaxHealth = maxHealth;
            Current = maxHealth;
            IsDead = false;
            invulnerableUntil = double.NegativeInfinity;
            lastHitStep = long.MinValue;
            lastHitDamage = 0;
            GuardCharges = 0;
            SecondLifeCharges = 0;
        }

        public bool IsInvulnerable(double now) => now < invulnerableUntil;
        public double InvulnerableUntil => invulnerableUntil;

        /// <summary>
        /// A hazard contact at time <paramref name="now"/> during physics step <paramref name="stepKey"/>.
        /// Contacts sharing a step key resolve as one hit worth the highest damage among them.
        /// </summary>
        public HitResult ApplyHit(int damage, double now, long stepKey) => ApplyHit(damage, now, stepKey, false);

        /// <summary>
        /// TNC-F06-006 (HCD L-03/L-04): <paramref name="ignoreInvulnerabilityWindow"/> = true skips ONLY the post-hit window check, for a
        /// caller that has already established this is a DISTINCT projectile (Hazard Lab, body down). Death, no-damage, the same-step
        /// rule, Guard and the start of a fresh window all still apply. Every existing caller passes false (unchanged behaviour).
        /// </summary>
        public HitResult ApplyHit(int damage, double now, long stepKey, bool ignoreInvulnerabilityWindow)
        {
            if (IsDead) return Result(HitOutcome.IgnoredDead, 0);
            if (damage <= 0) return Result(HitOutcome.IgnoredNoDamage, 0);

            if (stepKey == lastHitStep)
            {
                if (damage <= lastHitDamage) return Result(HitOutcome.IgnoredSameStep, 0);
                int extra = damage - lastHitDamage;
                lastHitDamage = damage;
                return Damage(extra, HitOutcome.UpgradedSameStep);
            }

            if (!ignoreInvulnerabilityWindow && IsInvulnerable(now)) return Result(HitOutcome.IgnoredInvulnerable, 0);

            lastHitStep = stepKey;
            invulnerableUntil = now + InvulnerabilitySeconds;
            if (GuardCharges > 0)
            {
                GuardCharges--;
                lastHitDamage = int.MaxValue; // the Guard took this step's hit, whatever else arrives in the step
                return Result(HitOutcome.AbsorbedByGuard, 0);
            }
            lastHitDamage = damage;
            return Damage(damage, HitOutcome.Applied, now);
        }

        /// <summary>Penalty damage (not a hazard contact): never absorbed by Guard; invulnerability per <paramref name="rules"/>.</summary>
        public HitResult ApplyPenalty(int damage, double now, PenaltyApplication rules)
        {
            if (IsDead) return Result(HitOutcome.IgnoredDead, 0);
            if (damage <= 0) return Result(HitOutcome.IgnoredNoDamage, 0);
            if (!rules.ignoresInvulnerability && IsInvulnerable(now)) return Result(HitOutcome.IgnoredInvulnerable, 0);
            if (!rules.canKill) damage = Math.Min(damage, Current - 1);
            if (damage <= 0) return Result(HitOutcome.IgnoredNoDamage, 0);
            if (rules.startsInvulnerability) invulnerableUntil = now + InvulnerabilitySeconds;
            return Damage(damage, HitOutcome.Applied, now);
        }

        /// <summary>Heals up to MaxHealth. Returns the Health actually restored (0 when dead).</summary>
        public int Heal(int amount)
        {
            if (IsDead || amount <= 0) return 0;
            int healed = Math.Min(amount, MaxHealth - Current);
            Current += healed;
            return healed;
        }

        public bool AddGuardCharge()
        {
            if (GuardCharges >= MaxGuardCharges) return false;
            GuardCharges++;
            return true;
        }

        public void GrantSecondLife() => SecondLifeCharges++;

        /// <summary>Run end (§8.1: run cards clear at RunVictory / RunDeath): card-granted Guard and second-life charges expire.</summary>
        public void ClearRunCharges()
        {
            GuardCharges = 0;
            SecondLifeCharges = 0;
        }

        HitResult Damage(int amount, HitOutcome outcome, double now = double.NaN)
        {
            int before = Current;
            Current = Math.Max(0, Current - amount);
            var r = Result(outcome, before - Current);
            if (Current > 0) return r;

            if (SecondLifeCharges > 0)
            {
                SecondLifeCharges--;
                Current = Math.Max(1, (int)Math.Ceiling(MaxHealth * ReviveHealthFraction));
                if (ReviveStartsInvulnerability && !double.IsNaN(now)) invulnerableUntil = Math.Max(invulnerableUntil, now + InvulnerabilitySeconds);
                lastHitDamage = int.MaxValue; // nothing else lands in the step that triggered the revive
                r.revived = true;
                r.healthAfter = Current;
                return r;
            }
            IsDead = true;
            r.died = true;
            return r;
        }

        HitResult Result(HitOutcome outcome, int applied) =>
            new HitResult { outcome = outcome, damageApplied = applied, healthAfter = Current };
    }
}
