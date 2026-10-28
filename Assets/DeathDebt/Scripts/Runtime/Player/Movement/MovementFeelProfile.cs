using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Movement R&D (CD-06): optional tuning for <see cref="FirstPersonPlayerMotor"/>. A motor with no profile
    /// (every production scene) runs the production rules from the ExperimentTuning asset unchanged. All values TEMP
    /// (not HCD-approved).
    /// The defaults below equal today's production values, so an untouched profile feels like production plus jump
    /// forgiveness. Edit these in the Inspector; in Play Mode, changes to this asset apply immediately and are kept.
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
