using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// STAND-IN victory celebration: the project has no victory clip, so an existing looped clip (Dance_Loop) is played on the
    /// worn body when the course is completed. It is not the requested victory emote.
    /// The clip plays through a PlayableGraph owned by this component, in Manual time mode, sampled in LateUpdate after the
    /// Animator controller has evaluated (the same pattern as the lab's GetUpClipPlayer), so the shared AnimatorController asset
    /// is never touched and destroying the graph hands the body straight back to locomotion.
    /// Execution order 260: after the locomotion adapter (100), body presenter (200) and reaction controller (250).
    /// </summary>
    [DefaultExecutionOrder(260)]
    [DisallowMultipleComponent]
    public sealed class CourseVictoryEmote : MonoBehaviour, ICourseEmote
    {
        [Tooltip("The course run. The emote registers itself as the run's victory emote while enabled.")]
        public CourseRun run;
        [Tooltip("Supplies the worn body (its Animator) at the moment the emote starts.")]
        public PlayerCharacterRig characterRig;
        [Tooltip("Optional. The gameplay camera's third-person rig, used to show the body from outside.")]
        public ThirdPersonCameraRig viewRig;
        [Tooltip("Humanoid clip played on a loop. Assign 'Armature|Dance_Loop' from UAL1_Standard.fbx (stand-in: the project has no victory clip).")]
        public AnimationClip clip;
        [Tooltip("Switch to the third-person view while the emote plays; the previous view is restored when it stops.")]
        public bool switchToThirdPerson = true;
        [Tooltip("Shown on the result panel. Keep it honest about the stand-in clip. Plain ASCII.")]
        public string clipLabel = "Dance_Loop (stand-in: the project has no victory clip)";

        [Header("Victory camera (PT-05) - optional")]
        [Tooltip("A CourseKnockdownCamera on its own camera object (not the gameplay camera). While the dance plays it frames the " +
                 "contestant from the FRONT (the third-person rig only shows their back). Empty = the gameplay view, as before. " +
                 "List its Camera in the show director's Player Side Cameras so the studio cut switches it off.")]
        public CourseKnockdownCamera victoryCamera;

        PlayableGraph graph;
        AnimationClipPlayable playable;
        Animator target;
        float clipTime;
        bool pending;       // the run was won while the player was down: start once control returns
        bool changedView;
        bool cameraBegun;

        // ---- QA ------------------------------------------------------------------------------------
        public int Plays { get; private set; }
        public bool GraphAlive { get { return graph.IsValid(); } }
        public bool Pending { get { return pending; } }
        public string LastFailReason { get; private set; }
        /// <summary>The victory camera is framing the contestant (PT-05).</summary>
        public bool CameraActive { get { return cameraBegun && victoryCamera != null && victoryCamera.Active; } }

        // ---- ICourseEmote --------------------------------------------------------------------------
        public bool IsPlaying { get { return GraphAlive || pending; } }

        public string Description
        {
            get
            {
                string why = IsPlaying ? null : Blocker();
                if (why != null) return "not available: " + why;
                string view = victoryCamera != null ? ", front victory camera"
                    : switchToThirdPerson && viewRig != null ? ", third-person camera" : ", current camera view";
                return clipLabel + view + (pending ? " (starts when the player is back on their feet)" : "");
            }
        }

        public bool Play()
        {
            if (IsPlaying) return true;
            string why = Blocker();
            if (why != null) { LastFailReason = why; return false; }
            if (PlayerDown)
            {
                // The reaction controller owns the Animator while the body is down; wait for control to return.
                pending = true;
                return true;
            }
            return StartGraph();
        }

        public void Stop()
        {
            pending = false;
            if (graph.IsValid()) graph.Destroy();
            target = null;
            if (cameraBegun)
            {
                cameraBegun = false;
                if (victoryCamera != null) victoryCamera.End();
            }
            if (changedView)
            {
                changedView = false;
                // Only undo our own switch: if the player already went back to first person, leave it.
                if (viewRig != null && viewRig.IsThirdPerson) viewRig.SetThirdPerson(false);
            }
        }

        void OnEnable()
        {
            if (run != null) run.Emote = this;
        }

        void OnDisable()
        {
            Stop();
            if (run != null && ReferenceEquals(run.Emote, this)) run.Emote = null;
        }

        void OnDestroy()
        {
            if (graph.IsValid()) graph.Destroy();
        }

        void Update()
        {
            if (pending && !PlayerDown)
            {
                pending = false;
                StartGraph();
            }
        }

        void LateUpdate()
        {
            if (!graph.IsValid()) return;
            var presenter = characterRig != null ? characterRig.Presenter : null;
            // Knocked down, outfit swapped or Animator switched off: the clip has nothing valid to write to.
            if (clip == null || target == null || !target.isActiveAndEnabled || PlayerDown || presenter == null || presenter.animator != target)
            {
                Stop();
                return;
            }
            clipTime += Time.deltaTime;
            float t = clip.length > 0f ? Mathf.Repeat(clipTime, clip.length) : 0f;
            playable.SetTime(t);
            playable.SetTime(t);   // twice: no delta between the previous and this time (no event or root-motion sweep)
            graph.Evaluate(0f);
        }

        bool StartGraph()
        {
            var anim = characterRig != null && characterRig.Presenter != null ? characterRig.Presenter.animator : null;
            if (anim == null || !anim.isActiveAndEnabled)
            {
                // A manual Evaluate writes nothing on a disabled Animator (lab spike evidence, GetUpClipPlayer).
                LastFailReason = "the worn body's Animator is not active";
                return false;
            }
            graph = PlayableGraph.Create("CourseKit_VictoryEmote");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "VictoryEmote", anim);
            playable = AnimationClipPlayable.Create(graph, clip);
            output.SetSourcePlayable(playable);
            graph.Play();
            target = anim;
            clipTime = 0f;
            Plays++;
            LastFailReason = null;

            if (switchToThirdPerson && viewRig != null && !viewRig.IsThirdPerson)
            {
                viewRig.SetThirdPerson(true);
                changedView = true;
            }
            if (victoryCamera != null && victoryCamera.isActiveAndEnabled)
            {
                // Boom on the side the contestant faces: the knockdown camera puts its boom behind the given direction, so pass
                // the body's backward direction to get a camera in front of them, looking back at the dance.
                Transform body = anim.transform;
                Vector3 back = -body.forward; back.y = 0f;
                victoryCamera.Begin(() => target != null ? target.transform.position : body.position, back);
                cameraBegun = true;
            }
            return true;
        }

        bool PlayerDown
        {
            get { return run != null && run.actor != null && run.actor.IsDown; }
        }

        /// <summary>Why the emote cannot play at all (null = it can, now or once the player is back up).</summary>
        string Blocker()
        {
            if (clip == null) return "no clip assigned";
            if (!clip.isHumanMotion) return "clip " + clip.name + " is not a humanoid clip";
            if (characterRig == null) return "no character rig";
            var presenter = characterRig.Presenter;
            if (presenter == null || presenter.animator == null) return "no worn body";
            if (!presenter.animator.isHuman) return "the worn body is not humanoid";
            // While down the reaction controller has the Animator off on purpose; Play() waits for it instead.
            if (!presenter.animator.isActiveAndEnabled && !PlayerDown) return "the worn body's Animator is not active";
            return null;
        }
    }
}
