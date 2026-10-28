using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Player-movement tuning for <see cref="FirstPersonPlayerMotor"/>. The shipped game assigns
    /// Settings/PlayerMovement.asset (HCD-approved 2026-10-28, DV-05): jump forgiveness on, plus speed, jump height and
    /// gravity (the values the game uses while Override Movement is on). A motor with no profile, or a profile with
    /// Override Movement off, reads the ExperimentTuning asset instead (the original G5 rules).
    /// The Movement Lab keeps its own sandbox profiles (Experimental, Baseline) so tuning can be tried before it is
    /// copied into PlayerMovement. Edit in the Inspector; in Play Mode, changes to an asset apply immediately and are kept.
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/Movement Feel Profile", fileName = "MovementFeelProfile")]
    public class MovementFeelProfile : ScriptableObject
    {
        public const float ProductionMoveSpeed = 6.5f, ProductionJumpHeight = 0.65f, ProductionGravity = -20f;

        [Header("Movement (replaces ExperimentTuning while 'Override Movement' is on)")]
        [Tooltip("Off = use the production values from the ExperimentTuning asset (the Baseline profile keeps this off).")]
        public bool overrideMovement;
        [Tooltip("TEMP. Horizontal speed in metres per second. Production: 6.5. Upgrade multipliers (Fleet Feet, shop) still apply on top.")]
        [Range(1f, 15f)] public float moveSpeed = ProductionMoveSpeed;
        [Tooltip("TEMP. Peak height of a jump in metres. Production: 0.65. The launch speed is derived from this and gravity.")]
        [Range(0.1f, 2f)] public float jumpHeight = ProductionJumpHeight;
        [Tooltip("TEMP. Gravity in m/s^2 (negative = down). Production: -20. Stronger gravity = a snappier, shorter jump for the same height. Airtime scales with jumpHeight / gravity.")]
        [Range(-60f, -5f)] public float gravity = ProductionGravity;

        [Header("Jump forgiveness")]
        [Tooltip("Off = production jump: only on the frame Jump is pressed while grounded.")]
        public bool jumpForgiveness;
        [Tooltip("TEMP. A jump pressed up to this long after walking off a ledge still jumps (coyote time). Not after a jump.")]
        [Range(0f, 0.3f)] public float coyoteTime = 0.10f;
        [Tooltip("TEMP. A jump pressed up to this long before landing fires on landing (jump buffer).")]
        [Range(0f, 0.3f)] public float jumpBufferTime = 0.12f;
    }
}
