using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Three-heart health with shield priority and post-hit immunity (GDD v1.1 §6.1). Decides whether a hazard
    /// contact counts: during immunity (or after defeat) contacts are rejected and the hazard flies on.
    /// Immunity runs on scaled time, so it pauses with the game. The camera is never touched here.
    /// </summary>
    public class PlayerHealthAndShield : MonoBehaviour
    {
        public HazardRegistry registry;
        public RestartController restart;

        [Min(1)] public int maxHearts = 3;
        [Min(0f)] public float immunitySeconds = 1f;
        [Tooltip("Spare Life cap (GDD §6.3).")]
        [Min(0)] public int maxShieldCharges = 2;

        float immuneUntil;

        public int Hearts { get; private set; }
        public int ShieldCharges { get; private set; }
        public bool IsDefeated { get; private set; }
        public bool IsImmune => Time.time < immuneUntil;
        public HazardDefinition LastHitBy { get; private set; }
        /// <summary>QA only: contacts are ignored entirely.</summary>
        public bool Invulnerable { get; set; }

        public event Action<int> HeartsChanged;
        public event Action<int> ShieldChanged;
        /// <summary>Any accepted hit (heart or shield) — drives the low-intensity edge feedback.</summary>
        public event Action<HazardDefinition> Hit;
        /// <summary>Fires exactly once per attempt.</summary>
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

        public bool TryHit(Hazard hazard)
        {
            if (IsDefeated || Invulnerable || IsImmune) return false;
            LastHitBy = hazard != null ? hazard.definition : null;
            immuneUntil = Time.time + immunitySeconds;

            if (ShieldCharges > 0)
            {
                ShieldCharges--;
                ShieldChanged?.Invoke(ShieldCharges);
                Hit?.Invoke(LastHitBy);
                return true;
            }

            Hearts = Mathf.Max(0, Hearts - 1);
            HeartsChanged?.Invoke(Hearts);
            Hit?.Invoke(LastHitBy);
            if (Hearts == 0)
            {
                IsDefeated = true;
                Defeated?.Invoke(LastHitBy);
            }
            return true;
        }

        /// <summary>Spare Life: +1 one-hit shield charge, capped.</summary>
        public bool AddShieldCharge()
        {
            if (ShieldCharges >= maxShieldCharges) return false;
            ShieldCharges++;
            ShieldChanged?.Invoke(ShieldCharges);
            return true;
        }

        public void ResetForAttempt()
        {
            Hearts = maxHearts;
            ShieldCharges = 0;
            IsDefeated = false;
            immuneUntil = 0f;
            LastHitBy = null;
            HeartsChanged?.Invoke(Hearts);
            ShieldChanged?.Invoke(ShieldCharges);
        }
    }
}
