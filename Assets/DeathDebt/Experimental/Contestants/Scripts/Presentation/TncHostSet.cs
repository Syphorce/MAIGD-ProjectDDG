using System.Collections.Generic;
using DeathDebt.Experimental.StudioArena.Audience;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 (slide 2): the VISIBLE host (the TNC RingLeader with the CinematicLab host animator: Show_Welcome / Show_Handoff) on a podium
    /// beside the Race 1 start line, a reacting studio crowd (StudioSpectator, the audience-arena rig) and the camera marks of the opening
    /// shots (host, threat behind the line, course to the FINISH). Built into the R1 start-pad prefab by the A7 builder; driven by
    /// <see cref="TncA7Show"/> during the competition introduction. Presentation only (no colliders).
    /// </summary>
    public class TncHostSet : MonoBehaviour
    {
        public Animator host;
        public List<StudioSpectator> crowd = new List<StudioSpectator>();
        public Transform shotHost, shotThreat, shotCourse, lookHost, lookThreat, lookCourse;
        public string welcomeState = "Show_Welcome", handoffState = "Show_Handoff", idleState = "Idle";

        public void PlayHost(string state)
        {
            if (host == null || string.IsNullOrEmpty(state)) return;
            if (host.HasState(0, Animator.StringToHash(state))) host.CrossFadeInFixedTime(state, 0.4f, 0);
        }

        /// <summary>The crowd stands and cheers (or plays its cheer layer), staggered.</summary>
        public void Cheer(float seconds)
        {
            var rng = new System.Random(7);
            foreach (var s in crowd)
            {
                if (s == null || s.Reacting) continue;
                float delay = (float)rng.NextDouble() * 0.5f;
                if (!s.QueueStanding(delay, seconds, 0.3f) && s.Has("Cheer_Upper")) s.Queue("Cheer_Upper", delay, seconds, 0.3f);
            }
        }
    }
}
