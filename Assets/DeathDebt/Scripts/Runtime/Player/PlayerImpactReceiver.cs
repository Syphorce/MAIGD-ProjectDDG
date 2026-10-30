using System;
using DeathDebt.Core.Health;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>One deliberate impact on the player: damage, displacement and knockdown are separate fields.</summary>
    public struct ImpactRequest
    {
        public int damage;
        public string cause;
        public Vector3 from;
        public Vector3 knockHorizontal;
        public float knockUp;
        public float knockbackDamping;
        public bool requestKnockdown;
        public float knockdownSeconds, knockdownImmunitySeconds;
        /// <summary>Gentle push-out (m/s, away from <see cref="from"/>) used when the impact is rejected.</summary>
        public float separationSpeed;
    }

    public enum ImpactOutcome { Rejected, DamagedOnly, DamagedAndKnockedDown, DamagedKnockdownRefused, Lethal }

    /// <summary>
    /// Routes a heavy impact through the existing accepted-damage pipeline (<see cref="PlayerHealth"/>), then asks
    /// the movement owner for knockback and knockdown. A rejected impact (guard-less immunity, sealed, not Live)
    /// changes no health and starts no knockdown; it only pushes the player out of the body. The camera is never touched.
    /// Ordinary projectile hits do not come here unless their <see cref="HazardDefinition"/> asks for a reaction.
    /// </summary>
    public class PlayerImpactReceiver : MonoBehaviour
    {
        public PlayerHealth health;
        public FirstPersonPlayerMotor motor;

        public int AcceptedImpacts { get; private set; }
        public int RejectedImpacts { get; private set; }
        public int KnockdownsStarted { get; private set; }
        public ImpactOutcome LastOutcome { get; private set; }
        /// <summary>(outcome, damage applied) after every impact; drives tests and the temporary placeholder view.</summary>
        public event Action<ImpactOutcome, int> Impacted;

        void Reset()
        {
            health = GetComponent<PlayerHealth>();
            motor = GetComponent<FirstPersonPlayerMotor>();
        }

        void OnEnable()
        {
            if (health != null) health.Hit += OnProjectileHit;
        }

        void OnDisable()
        {
            if (health != null) health.Hit -= OnProjectileHit;
        }

        // Projectile families may carry a reaction; the default (none) leaves ordinary hits as plain damage.
        void OnProjectileHit(HazardDefinition def)
        {
            if (def == null || (def.reactionKnockbackSpeed <= 0f && !def.requestsKnockdown) || !health.LastHitFrom.HasValue) return;
            var away = transform.position - health.LastHitFrom.Value;
            away.y = 0f;
            if (away.sqrMagnitude < 1e-6f) away = -transform.forward;
            motor.AddImpulse(away.normalized * def.reactionKnockbackSpeed, 0f, def.reactionKnockbackDamping);
            if (def.requestsKnockdown && motor.RequestKnockdown(def.reactionKnockdownSeconds, def.reactionKnockdownImmunitySeconds)) KnockdownsStarted++;
        }

        public ImpactOutcome Receive(in ImpactRequest r)
        {
            var result = health.ApplyImpactDamage(r.damage, r.cause, r.from);
            ImpactOutcome outcome;
            if (!result.Accepted)
            {
                RejectedImpacts++;
                var away = transform.position - r.from;
                away.y = 0f;
                if (away.sqrMagnitude < 1e-6f) away = -transform.forward;
                if (r.separationSpeed > 0f) motor.AddImpulse(away.normalized * r.separationSpeed, 0f, r.knockbackDamping);
                outcome = ImpactOutcome.Rejected;
            }
            else
            {
                AcceptedImpacts++;
                motor.AddImpulse(r.knockHorizontal, r.knockUp, r.knockbackDamping);
                if (result.died) outcome = ImpactOutcome.Lethal; // existing death flow owns the rest
                else if (!r.requestKnockdown) outcome = ImpactOutcome.DamagedOnly;
                else if (motor.RequestKnockdown(r.knockdownSeconds, r.knockdownImmunitySeconds)) { KnockdownsStarted++; outcome = ImpactOutcome.DamagedAndKnockedDown; }
                else outcome = ImpactOutcome.DamagedKnockdownRefused;
            }
            LastOutcome = outcome;
            Impacted?.Invoke(outcome, result.damageApplied);
            return outcome;
        }

        /// <summary>Clears counters (new run).</summary>
        public void ResetCounters()
        {
            AcceptedImpacts = RejectedImpacts = KnockdownsStarted = 0;
            LastOutcome = ImpactOutcome.Rejected;
        }
    }
}
