namespace DeathDebt
{
    /// <summary>
    /// TNC-NPC-001 (experiment seam, opt-in): a non-device source of movement intent for <see cref="FirstPersonPlayerMotor"/>.
    /// When a motor's <see cref="FirstPersonPlayerMotor.InputSource"/> is null (every production scene) the motor reads its
    /// <see cref="InputRouter"/> exactly as before. When it is set (autonomous contestants), the motor reads ONLY this source:
    /// no device, mouse, camera or comfort setting is consulted, so the movement is camera-independent.
    /// <para>Edge events (jump / crouch / sprint-toggle presses) are latched by the source and released to the motor by
    /// <see cref="BeginMotorFrame"/>, once per motor frame, so a press requested between two motor frames is never lost and is
    /// seen by every read of that one frame (the V1 path reads Jump twice per frame).</para>
    /// </summary>
    public interface IMotorInputSource
    {
        /// <summary>Called by the motor at the start of each of its frames, before any read. Moves latched presses into "this frame".</summary>
        void BeginMotorFrame(float deltaTime);

        /// <summary>Desired body yaw (degrees, world). False = keep the current yaw. Applied before the move is read.</summary>
        bool TryGetDesiredYaw(out float yawDegrees);

        /// <summary>Move intent in the motor's local frame (x = right, y = forward), magnitude ≤ 1, read after the yaw is applied.</summary>
        UnityEngine.Vector2 Move { get; }

        bool JumpPressed { get; }
        bool CrouchHeld { get; }
        bool CrouchPressed { get; }
        bool SprintHeld { get; }
        bool SprintTogglePressed { get; }
    }
}
