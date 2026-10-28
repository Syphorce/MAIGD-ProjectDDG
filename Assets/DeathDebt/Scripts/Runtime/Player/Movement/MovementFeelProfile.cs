using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Movement R&D (CD-06): optional jump forgiveness for <see cref="FirstPersonPlayerMotor"/>. A motor with no
    /// profile, or with <see cref="jumpForgiveness"/> off, runs the production jump rule unchanged. All values TEMP
    /// (not HCD-approved); production scenes assign no profile.
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/Movement Feel Profile", fileName = "MovementFeelProfile")]
    public class MovementFeelProfile : ScriptableObject
    {
        [Tooltip("Off = production jump: only on the frame Jump is pressed while grounded.")]
        public bool jumpForgiveness;
        [Tooltip("TEMP. A jump pressed up to this long after walking off a ledge still jumps (coyote time). Not after a jump.")]
        [Range(0f, 0.3f)] public float coyoteTime = 0.10f;
        [Tooltip("TEMP. A jump pressed up to this long before landing fires on landing (jump buffer).")]
        [Range(0f, 0.3f)] public float jumpBufferTime = 0.12f;
    }
}
