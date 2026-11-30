using System;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The player's Health pool in the arena (GDD Rev 2 §4.3.1), wrapping <see cref="HealthModel"/>: variable damage
    /// per hazard (minigame overrides via <see cref="DamageResolver"/>), a 0.5 s post-hit invulnerability window on
    /// scaled time (it pauses with the game), highest-damage-wins for contacts in one physics step, Guard charges (C02),
    /// Heal clamped to max, penalty damage, and the second-life hook. Health carries across waves/minigames and is
    /// only refilled by a new run (<see cref="ResetForAttempt"/>). The camera is never touched here.
    /// Replaces the M1 three-heart <c>PlayerHealth</c> (same script GUID, so scenes keep the component).
    /// </summary>
    public class PlayerHealth : MonoBehaviour
    {
        public HazardRegistry registry;
        public RestartController restart;

        [Tooltip("TEMP balance (not HCD-approved): base Max Health before permanent upgrades.")]
        [Min(1)] public int baseMaxHealth = 100;
        [Tooltip("APPROVED base post-hit invulnerability (GDD §4.3.1).")]
        [Min(0f)] public float invulnerabilitySeconds = 0.5f;
        [Tooltip("C02 Guard charge cap (TEMP, cap TBD).")]
        [Min(0)] public int maxGuardCharges = 2;
        [Tooltip("TEMP: damage of a contact with no hazard definition (tests, scripted hits).")]
        [Min(1)] public int fallbackHitDamage = 25;
        [Tooltip("TEMP: at or below this fraction of max, the HUD shows the critical state.")]
        [Range(0f, 1f)] public float lowHealthFraction = 0.25f;

        HealthModel model;

        HealthModel Model => model ??= new HealthModel(UpgradedMaxHealth) { InvulnerabilitySeconds = invulnerabilitySeconds, MaxGuardCharges = maxGuardCharges };

        /// <summary>Permanent Max Health bonus applied at Run Start (Outer Game Loop Shop, G3). 0 until wired.</summary>
        public int MaxHealthBonus { get; set; }
        public int UpgradedMaxHealth => Mathf.Max(1, baseMaxHealth + MaxHealthBonus);

        public int Current => Model.Current;
        public int Max => Model.MaxHealth;
        public bool IsLow => !IsDefeated && Current <= Mathf.CeilToInt(Max * lowHealthFraction);
        public int GuardCharges => Model.GuardCharges;
        public int SecondLifeCharges => Model.SecondLifeCharges;
        public bool IsDefeated => Model.IsDead;
        /// <summary>Inside the post-hit invulnerability window.</summary>
        public bool IsImmune => Model.IsInvulnerable(Time.timeAsDouble);
        /// <summary>Seconds left in the invulnerability window (0 when not immune).</summary>
        public float ImmuneRemaining => Mathf.Max(0f, (float)(Model.InvulnerableUntil - Time.timeAsDouble));
        public HazardDefinition LastHitBy { get; private set; }
        /// <summary>World position of the last accepted hazard contact (drives the directional hit indicator).</summary>
        public Vector3? LastHitFrom { get; private set; }
        /// <summary>Hazard name or penalty cause of the last damage (shown as the cause of death).</summary>
        public string LastDamageCause { get; private set; } = "";
        /// <summary>Contacts ignored by the same-step rule this run (they are also logged).</summary>
        public int IgnoredSameStepContacts { get; private set; }
        /// <summary>QA only: contacts are ignored entirely.</summary>
        public bool Invulnerable { get; set; }
        /// <summary>
        /// Hazard contacts count only while true. The normal path opens it for Live only, so intro, resolve, intermission
        /// and results are mechanically safe (GDD Rev 2 §5.1, §5.4). The legacy wave loop leaves it on.
        /// </summary>
        public bool AcceptHazardHits { get; set; } = true;
        /// <summary>
        /// The run's outcome is committed (HCD G2 Decision 3): no hit, damage or penalty applies until the next run.
        /// Cleared by <see cref="ResetForAttempt"/>.
        /// </summary>
        public bool Sealed { get; private set; }
        /// <summary>Health removed this run (Run Result).</summary>
        public int DamageTakenThisRun { get; private set; }

        /// <summary>Picks the damage of a hazard contact; null = the definition's own damage.</summary>
        public Func<HazardDefinition, int> DamageResolver { get; set; }

        /// <summary>(current, max) after any change.</summary>
        public event Action<int, int> HealthChanged;
        public event Action<int> GuardChanged;
        /// <summary>Any accepted hazard hit (damage or Guard) — drives the edge feedback.</summary>
        public event Action<HazardDefinition> Hit;
        /// <summary>Health removed: (amount, cause).</summary>
        public event Action<int, string> Damaged;
        public event Action<int> Healed;
        public event Action Revived;
        /// <summary>
        /// Raised exactly once per <see cref="HealthModel"/> hit result that reached the model, with its source, BEFORE the
        /// Damaged / Defeated notifications of the same call (so a death in this call is already counted). Gated calls that
        /// never reach the model (sealed, QA-invulnerable, not Live) raise nothing. Consumers filter by outcome; Contracts
        /// count Applied (damage &gt; 0) and AbsorbedByGuard only, never UpgradedSameStep / IgnoredSameStep / IgnoredInvulnerable.
        /// </summary>
        public event Action<HitResult, HitSource> HitResolved;
        /// <summary>Fires exactly once per run, when Health reaches 0 with no second life.</summary>
        public event Action<HazardDefinition> Defeated;

        void Awake() => ResetForAttempt();

        void OnEnable()
        {
            if (registry != null) registry.HitHandler = TryHit;
            if (restart != null) restart.Restarted += ResetForAttempt;
        }

        void OnDisable()
        {
            if (registry != null && registry.HitHandler == (Func<Hazard, bool>)TryHit) registry.HitHandler = null;
            if (restart != null) restart.Restarted -= ResetForAttempt;
        }

        public int DamageFor(HazardDefinition def)
        {
            if (def == null) return fallbackHitDamage;
            return DamageResolver != null ? DamageResolver(def) : def.damage;
        }

        /// <summary>A hazard contact. True when it counted (the hazard is consumed); false lets it fly on.</summary>
        public bool TryHit(Hazard hazard) => TryHitCore(hazard, false);

        /// <summary>
        /// TNC-F06-006 (HCD L-03/L-04), opt-in: a hazard contact from a projectile the CALLER has verified is distinct (one damage per
        /// projectile is the caller's duty). Skips only the 0.5 s post-hit window; Immune, Sealed, death, same-step and Guard still apply.
        /// Used by the Hazard Lab while the body is down. Not installed as the registry hit handler anywhere.
        /// </summary>
        public bool TryHitDistinct(Hazard hazard) => TryHitCore(hazard, true);

        bool TryHitCore(Hazard hazard, bool distinctProjectile)
        {
            if (Invulnerable || Sealed || !AcceptHazardHits) return false;
            var def = hazard != null ? hazard.definition : null;
            var r = Model.ApplyHit(DamageFor(def), Time.timeAsDouble, PhysicsStepKey(), distinctProjectile);
            HitResolved?.Invoke(r, HitSource.Hazard);
            if (r.outcome == HitOutcome.IgnoredSameStep)
            {
                IgnoredSameStepContacts++;
                Debug.Log($"[PlayerHealth] Same-step contact ignored ({(def != null ? def.displayName : "hit")}, {DamageFor(def)} dmg): highest damage in the step already applied.");
            }
            if (!r.Accepted) return false;
            LastHitBy = def;
            LastHitFrom = hazard != null ? hazard.transform.position : (Vector3?)null;
            Publish(r, def != null ? def.displayName : "Hazard", def);
            Hit?.Invoke(def);
            if (r.outcome == HitOutcome.AbsorbedByGuard) GuardChanged?.Invoke(GuardCharges);
            return true;
        }

        /// <summary>Damage from something other than a hazard contact, following the normal hit rules.</summary>
        public HitResult ApplyDamage(int amount, string cause)
        {
            if (Sealed) return new HitResult { outcome = HitOutcome.IgnoredDead, healthAfter = Current };
            var r = Model.ApplyHit(amount, Time.timeAsDouble, PhysicsStepKey());
            HitResolved?.Invoke(r, HitSource.Other);
            if (r.Accepted) Publish(r, cause, null);
            return r;
        }

        /// <summary>
        /// Damage from a deliberate heavy impact (cannon deployment). Honors the same gates as a hazard contact
        /// (QA invulnerable, sealed, Live-only) and the normal guard / invulnerability / same-step / death rules.
        /// A gated or ignored impact returns a non-accepted result and changes nothing.
        /// </summary>
        public HitResult ApplyImpactDamage(int amount, string cause, Vector3 from)
        {
            if (Invulnerable || Sealed || !AcceptHazardHits) return new HitResult { outcome = HitOutcome.IgnoredInvulnerable, healthAfter = Current };
            var r = Model.ApplyHit(amount, Time.timeAsDouble, PhysicsStepKey());
            HitResolved?.Invoke(r, HitSource.Impact);
            if (r.outcome == HitOutcome.IgnoredSameStep) IgnoredSameStepContacts++;
            if (!r.Accepted) return r;
            LastHitBy = null;
            LastHitFrom = from;
            Publish(r, cause, null);
            Hit?.Invoke(null);
            if (r.outcome == HitOutcome.AbsorbedByGuard) GuardChanged?.Invoke(GuardCharges);
            return r;
        }

        /// <summary>Penalty damage (GDD §5.5). APPROVED rules by default (HCD G2 Decision 1); see <see cref="PenaltyApplication"/>.</summary>
        public HitResult ApplyPenaltyDamage(int amount, string cause) => ApplyPenaltyDamage(amount, cause, PenaltyApplication.TempDefault);

        public HitResult ApplyPenaltyDamage(int amount, string cause, PenaltyApplication rules)
        {
            if (Sealed) return new HitResult { outcome = HitOutcome.IgnoredDead, healthAfter = Current };
            var r = Model.ApplyPenalty(amount, Time.timeAsDouble, rules);
            HitResolved?.Invoke(r, HitSource.Penalty); // reported for completeness; Contracts ignore Penalty
            if (r.outcome == HitOutcome.Applied) Publish(r, cause, null);
            return r;
        }

        /// <summary>Heals up to max. Returns the Health restored.</summary>
        public int Heal(int amount)
        {
            int healed = Model.Heal(amount);
            if (healed > 0)
            {
                Healed?.Invoke(healed);
                HealthChanged?.Invoke(Current, Max);
            }
            return healed;
        }

        /// <summary>C02 Guard: +1 charge, capped.</summary>
        public bool AddGuardCharge()
        {
            if (!Model.AddGuardCharge()) return false;
            GuardChanged?.Invoke(GuardCharges);
            return true;
        }

        /// <summary>Design hook (§4.3.1): an acquired once-per-run second life. Nothing grants it in G1.</summary>
        public void GrantSecondLife() => Model.GrantSecondLife();

        /// <summary>
        /// Commits the run's outcome on the Health side: nothing changes Health again until <see cref="ResetForAttempt"/>,
        /// and card-granted Guard / second-life charges expire with the run (GDD §8.1; G2-QA-02).
        /// </summary>
        public void Seal() => Seal(false);

        /// <summary>
        /// TNC-FINAL-001 A02: <paramref name="keepRunCharges"/> true keeps the remaining Guard / second-life charges (a normal-path
        /// Victory whose Final Gauntlet follows; <c>RunStateMachine.KeepRunCardsThroughFinale</c>). Nothing is refilled: spent charges
        /// stay spent. False is the production rule above.
        /// </summary>
        public void Seal(bool keepRunCharges)
        {
            Sealed = true;
            if (!keepRunCharges) Model.ClearRunCharges();
            GuardChanged?.Invoke(GuardCharges);
        }

        /// <summary>
        /// G4 final gauntlet: lifts the normal-path victory seal so the finale plays at the Health the path ended with
        /// (no refill; the expired run charges stay expired).
        /// </summary>
        public void Unseal() => Sealed = false;

        /// <summary>
        /// TNC-F06-007 (HCD, Hazard Lab only): sets THIS instance's post-hit window for hits from now on (it also survives
        /// <see cref="ResetForAttempt"/>). A window already running keeps its end time. No production code calls this: scenes
        /// author <see cref="invulnerabilitySeconds"/> (APPROVED 0.5 s) and <see cref="HealthModel.BaseInvulnerabilitySeconds"/> is
        /// unchanged. The Hazard Lab applies its lab-profile window to its own PlayerHealth and restores the recorded value on disable.
        /// </summary>
        public void SetInvulnerabilitySeconds(float seconds)
        {
            invulnerabilitySeconds = Mathf.Max(0f, seconds);
            Model.InvulnerabilitySeconds = invulnerabilitySeconds;
        }

        /// <summary>New run: full Health at the upgraded maximum; Guard, second life and the window cleared.</summary>
        public void ResetForAttempt()
        {
            Sealed = false;
            DamageTakenThisRun = 0;
            Model.InvulnerabilitySeconds = invulnerabilitySeconds;
            Model.MaxGuardCharges = maxGuardCharges;
            Model.BeginRun(UpgradedMaxHealth);
            LastHitBy = null;
            LastHitFrom = null;
            LastDamageCause = "";
            IgnoredSameStepContacts = 0;
            HealthChanged?.Invoke(Current, Max);
            GuardChanged?.Invoke(GuardCharges);
        }

        void Publish(HitResult r, string cause, HazardDefinition def)
        {
            if (r.damageApplied > 0)
            {
                DamageTakenThisRun += r.damageApplied;
                LastDamageCause = cause;
                Damaged?.Invoke(r.damageApplied, cause);
                HealthChanged?.Invoke(Current, Max);
            }
            if (r.revived)
            {
                Revived?.Invoke();
                HealthChanged?.Invoke(Current, Max);
            }
            if (r.died) Defeated?.Invoke(def);
        }

        // Trigger callbacks of one physics step share the frame and the fixed time; any other call gets its own key.
        static long PhysicsStepKey() =>
            ((long)Time.frameCount << 24) ^ (long)Math.Round(Time.fixedTimeAsDouble / Math.Max(1e-6, Time.fixedDeltaTime));
    }
}
