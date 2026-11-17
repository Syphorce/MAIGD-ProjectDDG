using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.HostAudition
{
    /// <summary>Audition readiness of one candidate, decided by the roster builder from the prefab and its model import.</summary>
    public enum HostRigStatus
    {
        HumanoidReady,      // Humanoid Avatar, valid: the shared Host clips retarget onto it
        GenericNoRetarget,  // Generic rig: humanoid Host clips cannot drive it (needs its own clips or a re-rig)
        NoAvatar,           // skinned, but no usable Avatar found
        Static,             // no skinned mesh (not animatable)
        Broken,             // missing mesh / material / script
    }

    /// <summary>One inventoried character (TNC-F06-006 Increment B/C). The source prefab is never modified.</summary>
    [Serializable]
    public class HostCandidate
    {
        public string displayName;
        public GameObject prefab;
        [Tooltip("Avatar used by the audition wrapper (from the prefab's Animator or its model's import).")]
        public Avatar avatar;
        public string sourcePack;
        [Tooltip("Path inside the Synty unitypackage.")]
        public string sourcePath;
        public string sourceGuid;
        [Tooltip("Already-present / Already-present-as-TNC-Variant / Imported by F06-006.")]
        public string inventoryStatus;
        public bool humanlike;
        public HostRigStatus rigStatus;
        [Tooltip("Why the candidate is limited or blocked (empty when ready).")]
        public string blocker;
        [Tooltip("Measured height of the prefab's renderers (m), used by the optional scale normalisation.")]
        public float measuredHeight = 1.8f;
        public int skinnedRenderers;
        public int bones;
        [Tooltip("Per-character correction recorded by the HCD or Engineering (1 = none).")]
        public float scaleCorrection = 1f;
    }


    public enum HostClipMode { Loop, StaticPose }

    /// <summary>One proposed Host performance state (audition content, not approved personality).</summary>
    [Serializable]
    public class HostPerformanceState
    {
        public string id;
        public string label;
        public AnimationClip clip;
        public HostClipMode mode = HostClipMode.Loop;
        [Range(0f, 1f)] [Tooltip("StaticPose only: normalised time of the held frame.")]
        public float poseTime = 0.5f;
        [Min(0f)] public float speed = 1f;
        [Tooltip("Direct match / SUBSTITUTE / STATIC POSE SUBSTITUTE, with the gap it leaves.")]
        public string fitNote;
    }

}
