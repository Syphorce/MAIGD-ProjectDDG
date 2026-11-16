using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Shared "a moving piece changed its transform this frame" flag.
    /// The project runs with Physics.autoSyncTransforms OFF, so a platform moved in Update is not seen by
    /// CharacterController.Move or by physics queries until the transforms are synced. Movers mark the flag;
    /// the ground rider flushes it once, before it probes, so all movers cost a single SyncTransforms per frame.
    /// </summary>
    public static class CourseMotionSync
    {
        // Frame stamp instead of a bool: a mark left over from an earlier frame (or an earlier scene / play session
        // when domain reload is off) can never trigger a sync, and can never be mistaken for this frame's motion.
        static int dirtyFrame = -1;

        /// <summary>QA: number of flushes that actually synced transforms since the session started.</summary>
        public static int SyncCount { get; private set; }

        public static void MarkDirty()
        {
            dirtyFrame = Time.frameCount;
        }

        /// <summary>Syncs physics transforms if a piece moved this frame. Returns true when it synced.</summary>
        public static bool Flush()
        {
            bool dirty = dirtyFrame == Time.frameCount;
            dirtyFrame = -1;
            if (!dirty) return false;
            Physics.SyncTransforms();
            SyncCount++;
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            dirtyFrame = -1;
            SyncCount = 0;
        }
    }
}
