using System;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>How much a reset clears.</summary>
    public enum CourseResetScope
    {
        /// <summary>An official run is starting: motion phase, doors, spawned objects, cooldowns. Carryables stay where they are.</summary>
        RunStart,
        /// <summary>Everything back to the authored state, including carryables.</summary>
        FullRestart
    }

    /// <summary>One contact between a course piece and the player. Built by pieces, applied by <see cref="CourseActor"/>.</summary>
    public struct CourseImpact
    {
        public CourseImpactTier tier;
        /// <summary>Piece ID, for logs and Health cause text.</summary>
        public string source;
        public Vector3 sourcePosition;
        public Vector3 contactPoint;
        /// <summary>World direction the player is pushed. Receivers flatten and normalise it.</summary>
        public Vector3 direction;
        /// <summary>Closing speed in m/s (information only for fixed-tier sources).</summary>
        public float speed;
        /// <summary>Light tier: horizontal push speed (m/s). 0 = use the ruleset default.</summary>
        public float pushSpeed;
        public float pushUpSpeed;
        /// <summary>Light tier: how fast the push fades (1/s). 0 = use the ruleset default.</summary>
        public float pushDamping;
        /// <summary>
        /// TNC-LEP-003 Gate 2 (ADR 05 Phase 1): optional activation identity (source, lane, activation). The receiving
        /// <see cref="CourseActor"/> accepts each key once. Default (not valid) = an un-keyed impact, behaviour unchanged.
        /// </summary>
        public CourseHitKey hitKey;
    }

    /// <summary>
    /// Gameplay ragdoll as seen by course code. The implementation lives in a separate assembly
    /// (DeathDebt.Experimental.CourseKit.Character) that wraps the Character Lab ragdoll, so course
    /// pieces never reference lab types.
    /// </summary>
    public interface ICourseRagdoll
    {
        /// <summary>A body is bound and a knockdown can start now.</summary>
        bool Ready { get; }
        /// <summary>The body is ragdolled or getting up (the player does not have control).</summary>
        bool IsDown { get; }
        /// <summary>Where the body is while down (hips), else the player's feet.</summary>
        Vector3 BodyPosition { get; }
        /// <summary>Knockdowns started since the scene loaded.</summary>
        int KnockCount { get; }
        /// <summary>Raised once each time control returns to the player.</summary>
        event Action Recovered;
        /// <summary>Start a knockdown, or shove a body that is already down. Returns false if nothing happened.</summary>
        bool Knock(in CourseImpact impact, bool heavy, float holdSeconds);
        /// <summary>Add one velocity change to the whole body (bounce pads). No effect unless down.</summary>
        void AddVelocity(Vector3 velocityChange);
        /// <summary>Give control back immediately, from any state (respawn, station, restart).</summary>
        void ResetNow(string why);
    }

    /// <summary>Victory celebration. Implemented next to the ragdoll bridge.</summary>
    public interface ICourseEmote
    {
        bool IsPlaying { get; }
        /// <summary>What actually plays, e.g. "Dance_Loop (stand-in clip), third-person camera".</summary>
        string Description { get; }
        /// <summary>Returns false if nothing visible could be started.</summary>
        bool Play();
        void Stop();
    }

    /// <summary>Something the optional objective can be made of (the sphere).</summary>
    public interface ICourseCarryable
    {
        bool IsCarried { get; }
        bool IsLost { get; }
        Vector3 Position { get; }
        /// <summary>Permanent for the run: the object is frozen and marked.</summary>
        void MarkLost(string reason);
        void ResetToHome();
    }

    /// <summary>The player's carry ability.</summary>
    public interface ICourseCarrier
    {
        bool IsCarrying { get; }
        ICourseCarryable Carried { get; }
        /// <summary>HUD hint for the interact control right now, e.g. "E: pick up sphere". Null or empty = nothing to show.</summary>
        string InteractPrompt { get; }
        /// <summary>Drop immediately and restore physics. <paramref name="addVelocity"/> is added to the released object.</summary>
        void ForceDrop(Vector3 addVelocity, string reason);
    }

    /// <summary>A surface the player can ride (moving platform, rotating hub).</summary>
    public interface ICourseMovingSupport
    {
        /// <summary>How far a point riding on this support moved during the current frame (world space).</summary>
        Vector3 SupportPointDelta(Vector3 worldPoint);
        /// <summary>Velocity of that point in m/s (world space).</summary>
        Vector3 SupportPointVelocity(Vector3 worldPoint);
    }

    /// <summary>
    /// Base class for every reusable course piece. A piece owns its own state, so duplicating a module
    /// never shares state. Pieces also work without a <see cref="CourseRun"/> (always active, clock = Time.time),
    /// which lets a prefab be tried on its own.
    /// </summary>
    public abstract class CoursePiece : MonoBehaviour
    {
        [Tooltip("Stable ID for logs, the course record and the authoring check. Example: 07-PAD-A.")]
        public string pieceId;

        float standaloneStart;

        public CourseRun Run { get; private set; }

        /// <summary>False while the course is paused for the countdown or a result screen.</summary>
        public bool PieceActive { get; private set; } = true;

        /// <summary>Seconds on the shared course clock. Restarts at 0 when an official run starts.</summary>
        public float PieceTime
        {
            get { return Run != null ? Run.CourseTime : Time.time - standaloneStart; }
        }

        public void CourseInitialize(CourseRun run)
        {
            Run = run;
            OnCourseInitialize();
        }

        public void CourseReset(CourseResetScope scope)
        {
            standaloneStart = Time.time;
            OnCourseReset(scope);
        }

        public void CourseSetActive(bool active)
        {
            PieceActive = active;
            OnCourseActiveChanged(active);
        }

        protected virtual void OnCourseInitialize() { }
        protected virtual void OnCourseReset(CourseResetScope scope) { }
        protected virtual void OnCourseActiveChanged(bool active) { }

        /// <summary>Authoring check hook: return a short problem description, or null when the piece is configured.</summary>
        public virtual string ValidateConfiguration() { return null; }
    }
}
