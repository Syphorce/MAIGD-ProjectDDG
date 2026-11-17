using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.HostAudition
{
    /// <summary>The shared Host performance set (same states on every candidate) and the Animator Controller built from it.</summary>
    [CreateAssetMenu(menuName = "Death Debt/Host Audition/Performance Set")]
    public class HostPerformanceSet : ScriptableObject
    {
        public RuntimeAnimatorController controller;
        public List<HostPerformanceState> states = new List<HostPerformanceState>();
        [Tooltip("Cross-fade between states (s). TEMP audition default.")]
        public float crossFade = 0.25f;
    }
}
