using System;

namespace DeathDebt.Core.MinigameContracts
{
    /// <summary>
    /// Separately owned stat modifier for a minigame Contract (e.g. CC-04). Holds only its own factors;
    /// callers compose them with card and permanent multipliers, so nothing is cached or restored over later buffs.
    /// </summary>
    public class ContractStatModifier
    {
        public bool Active { get; private set; }
        public float MoveSpeedFactor { get; private set; } = 1f;
        public float JumpHeightFactor { get; private set; } = 1f;

        /// <summary>Jump height scales with launch velocity squared at constant gravity, so velocity scales by sqrt(height factor).</summary>
        public double JumpVelocityFactor => Math.Sqrt(JumpHeightFactor);

        public bool Activate(float moveSpeedFactor, float jumpHeightFactor)
        {
            if (!IsValid(moveSpeedFactor))
                throw new ArgumentOutOfRangeException(nameof(moveSpeedFactor), "Factor must be finite and in (0, 1].");
            if (!IsValid(jumpHeightFactor))
                throw new ArgumentOutOfRangeException(nameof(jumpHeightFactor), "Factor must be finite and in (0, 1].");
            if (Active) return false;
            Active = true;
            MoveSpeedFactor = moveSpeedFactor;
            JumpHeightFactor = jumpHeightFactor;
            return true;
        }

        public bool Deactivate(ContractModifierExit reason)
        {
            if (!Active) return false;
            Active = false;
            MoveSpeedFactor = 1f;
            JumpHeightFactor = 1f;
            return true;
        }

        public float ComposeMoveSpeed(float baseSpeed, float cardMultiplier, float permanentMultiplier)
        {
            return baseSpeed * cardMultiplier * permanentMultiplier * MoveSpeedFactor;
        }

        public float ComposeJumpVelocity(float baseVelocity)
        {
            return baseVelocity * (float)JumpVelocityFactor;
        }

        static bool IsValid(float f)
        {
            return !float.IsNaN(f) && !float.IsInfinity(f) && f > 0f && f <= 1f;
        }
    }
}
