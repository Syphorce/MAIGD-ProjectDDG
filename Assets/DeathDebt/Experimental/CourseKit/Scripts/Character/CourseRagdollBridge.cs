using System;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Gameplay ragdoll for the course (TNC-MGPS-002 package E). Wraps the Character Lab's HazardLabReactionController (ragdoll,
    /// knockdown hold, animated get-up) behind <see cref="ICourseRagdoll"/>, so course pieces never see lab types and no lab
    /// code is changed or copied. The lab's Light/Heavy presets are used only as the physical strength behind the course's
    /// Medium/Heavy tiers. Health is never touched here: <see cref="CourseActor"/> has already applied it, once.
    /// Execution order 200 (spec): before the reaction controller (250). Knocks arrive from physics callbacks and are applied at the
    /// reaction's next FixedUpdate whatever the order; the order matters for polling, see <c>FixedUpdate</c> / <c>LateUpdate</c>.
    /// </summary>
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    public sealed class CourseRagdollBridge : MonoBehaviour, ICourseRagdoll
    {
        [Header("Scene references")]
        [Tooltip("The player's course facade. The bridge registers itself as its ragdoll while enabled.")]
        public CourseActor actor;
        [Tooltip("Optional. When set, the watchdog returns the player to the active checkpoint.")]
        public CourseRun run;
        [Tooltip("Character Lab reaction controller on this object (owns the ragdoll and the get-up). Filled from this object if empty.")]
        public HazardLabReactionController reaction;
        [Tooltip("Lab profile asset (ragdoll, hold, get-up clips). A runtime copy is used, so the asset is never changed.")]
        public HazardLabProfile profileAsset;
        [Tooltip("The player's motor. Filled from the reaction controller or the CourseActor if empty. Required: without it the bridge never reports Ready.")]
        public FirstPersonPlayerMotor motor;
        [Tooltip("Supplies the worn body the ragdoll is built on. Filled from the reaction controller if empty. Must stay enabled.")]
        public PlayerCharacterRig characterRig;

        [Header("Knockdown camera (optional)")]
        [Tooltip("Follows the body while the player is down. Empty = the gameplay camera stays where the player was hit.")]
        public CourseKnockdownCamera knockdownCamera;
        [Tooltip("Off = never swap cameras, even when a knockdown camera is assigned.")]
        public bool useKnockdownCamera = true;

        [Header("Course overrides on the lab profile - TEMP")]
        [Tooltip("On: every hit on a body that is already down restarts its minimum time on the ground. Off (default): the hold counts from the first knockdown.")]
        public bool rehitRestartsHold = false;
        [Tooltip("Watchdog (s): a player down longer than this is given control back and returned to the checkpoint. Must exceed the lab's " +
                 "longest knockdown (recovery timeout 6 s + get-up 2 s). Safe range 10-30.")]
        [Min(1f)] public float maxDownSeconds = 12f;
        [Tooltip("Multiplies the lab Light preset's push for Medium hits (1 = the verified lab value). Safe range 0.5-2.")]
        [Min(0f)] public float mediumImpulseScale = 1f;
        [Tooltip("Multiplies the lab Heavy preset's push for Heavy hits (1 = the verified lab value). Safe range 0.5-2.")]
        [Min(0f)] public float heavyImpulseScale = 1f;

        [Header("Hazard Lab (PT-04b)")]
        [Tooltip("On only in the Hazard Lab: the lab controller owns the reaction's profile (its panel presets). The bridge then uses " +
                 "that profile as it is: course tiers still decide damage and knockdown vs push, but the knockdown strength, hold and " +
                 "get-up come from the lab panel. Off (course scenes): the bridge's own runtime copy, as before.")]
        public bool useReactionProfile = false;

        HazardLabProfile runtimeProfile;
        int serial;
        bool knockQueued;      // a fresh knockdown is waiting for the reaction's next FixedUpdate
        bool downLatched;      // the body was seen physically down (Ragdolled / Recovering)
        Vector3 lastHitDirection;
        Func<Vector3> bodyPoint;

        public event Action Recovered;

        // ---- QA ------------------------------------------------------------------------------------
        public int KnockCount { get; private set; }
        /// <summary>Hits passed to a body that was already down (extra push, or a get-up interrupted).</summary>
        public int Rehits { get; private set; }
        /// <summary>Hits dropped because the lab already had a knockdown queued for this physics step.</summary>
        public int IgnoredKnocks { get; private set; }
        public int VelocityPushes { get; private set; }
        public int WatchdogResets { get; private set; }
        public int RecoveredEvents { get; private set; }
        public float DownSeconds { get; private set; }
        public bool LastKnockHeavy { get; private set; }
        public float LastHoldSeconds { get; private set; }
        public string LabState { get { return reaction != null ? reaction.Current.ToString() : "no reaction controller"; } }
        public HazardLabProfile RuntimeProfile { get { return runtimeProfile; } }
        /// <summary>
        /// TNC-LEP-003 Gate 2 (HCD B-5): set only by the Hazard Lab while an experiment selection is active. True: a course knock
        /// that arrives after Health reached zero is delivered to the lab reaction as LETHAL, so the body ends in the lab's Dead
        /// state (stays down until Reset) instead of getting up at 0 HP. Runtime only, default false: every scene that does not
        /// set it (all production/INTEG scenes) keeps the previous behaviour exactly.
        /// </summary>
        public bool LethalHitEndsInDead { get; set; }
        /// <summary>Knocks delivered as lethal because of <see cref="LethalHitEndsInDead"/> (QA).</summary>
        public int LethalKnocks { get; private set; }

        // ---- ICourseRagdoll ------------------------------------------------------------------------
        // The lab's handoff dereferences its motor without a check, so a missing motor must never reach RequestRagdoll.
        public bool Ready { get { return reaction != null && reaction.isActiveAndEnabled && reaction.Ready && reaction.motor != null; } }

        public bool IsDown
        {
            get
            {
                if (reaction == null) return false;
                // A queued fresh knock already counts as down, so a second hit in the same physics step is a rehit (no second Health deduction).
                return reaction.Current != HazardLabReactionController.State.Controlled || (knockQueued && reaction.HasPendingImpact);
            }
        }

        public Vector3 BodyPosition
        {
            get
            {
                if (reaction != null && reaction.Current != HazardLabReactionController.State.Controlled) return reaction.BodyPoint();
                return motor != null ? motor.transform.position : transform.position;
            }
        }

        void Reset()
        {
            reaction = GetComponent<HazardLabReactionController>();
            actor = GetComponent<CourseActor>();
            motor = GetComponent<FirstPersonPlayerMotor>();
        }

        void Awake()
        {
            if (reaction == null) reaction = GetComponent<HazardLabReactionController>();
            if (reaction == null)
            {
                Debug.LogWarning("[CourseKit] CourseRagdollBridge has no HazardLabReactionController: Medium/Heavy hits use the push fallback.", this);
                return;
            }
            if (profileAsset == null)
                Debug.LogWarning("[CourseKit] CourseRagdollBridge has no lab profile asset: lab code defaults are used (no get-up clips, prototype blend only).", this);

            if (useReactionProfile)
            {
                // Hazard Lab: the lab controller assigns its own runtime profile to the reaction (it runs after this Awake).
                if (motor == null && actor != null) motor = actor.motor;
                if (motor == null) motor = reaction.motor;
                if (characterRig == null) characterRig = reaction.characterRig;
                bodyPoint = () => reaction != null ? reaction.BodyPoint() : transform.position;
                return;
            }
            // The reaction never binds a body without a profile; a copy keeps Play-mode overrides out of the asset.
            runtimeProfile = profileAsset != null ? Instantiate(profileAsset) : ScriptableObject.CreateInstance<HazardLabProfile>();
            runtimeProfile.name = (profileAsset != null ? profileAsset.name : "HazardLab_Profile") + " (course runtime copy)";
            runtimeProfile.hideFlags = HideFlags.DontSave;
            ApplyOverrides(false);

            reaction.Profile = runtimeProfile;
            if (motor == null && actor != null) motor = actor.motor;
            if (reaction.motor == null) reaction.motor = motor;
            if (reaction.characterRig == null) reaction.characterRig = characterRig;
            if (motor == null) motor = reaction.motor;
            if (characterRig == null) characterRig = reaction.characterRig;
            bodyPoint = () => reaction != null ? reaction.BodyPoint() : transform.position;
        }

        void OnEnable()
        {
            if (actor != null) actor.Ragdoll = this;
            else Debug.LogWarning("[CourseKit] CourseRagdollBridge has no CourseActor: course hits will not ragdoll.", this);
        }

        void OnDisable()
        {
            if (reaction != null && (reaction.Current != HazardLabReactionController.State.Controlled || reaction.HasPendingImpact))
                reaction.ResetState("course ragdoll bridge disabled");
            knockQueued = false;
            downLatched = false;
            DownSeconds = 0f;
            EndCamera();
            if (actor != null && ReferenceEquals(actor.Ragdoll, this)) actor.Ragdoll = null;
        }

        void OnDestroy()
        {
            if (runtimeProfile == null) return;
            // The reaction may outlive this component; without a profile it simply stops binding new bodies.
            if (reaction != null && reaction.Profile == runtimeProfile) reaction.Profile = null;
            Destroy(runtimeProfile);
        }

        /// <summary>The profile the reaction uses for course knocks: the bridge's own copy, or the lab's (Use Reaction Profile).</summary>
        HazardLabProfile KnockProfile { get { return useReactionProfile ? (reaction != null ? reaction.Profile : null) : runtimeProfile; } }

        public bool Knock(in CourseImpact impact, bool heavy, float holdSeconds)
        {
            if (!Ready || KnockProfile == null) return false;
            var state = reaction.Current;
            if (state == HazardLabReactionController.State.Dead) { IgnoredKnocks++; return false; }
            bool fresh = state == HazardLabReactionController.State.Controlled;
            // The lab keeps the first knockdown (Controlled) or get-up interruption (Recovering) of a physics step and drops later
            // ones; do not retune the queued one and do not count the dropped hit as a rehit.
            bool queuedAlready = fresh ? knockQueued && reaction.HasPendingImpact
                                       : state == HazardLabReactionController.State.Recovering && reaction.HasPendingImpact;
            if (queuedAlready)
            {
                IgnoredKnocks++;
                return false;
            }

            // Profile values are read by the reaction at its next FixedUpdate, so they are set just before the request.
            // A shared (lab-owned) profile is never written: the lab panel stays the authority there.
            if (!useReactionProfile)
            {
                ApplyOverrides(heavy);
                if (fresh) runtimeProfile.minRagdollSeconds = Mathf.Max(0f, holdSeconds);
            }

            var hit = BuildImpact(impact);
            reaction.RequestRagdoll(hit);

            if (fresh)
            {
                knockQueued = true;
                KnockCount++;
                LastKnockHeavy = heavy;
                LastHoldSeconds = KnockProfile.minRagdollSeconds;
                lastHitDirection = hit.direction;
            }
            else Rehits++;
            return true;
        }

        public void AddVelocity(Vector3 velocityChange)
        {
            if (reaction == null || reaction.Current != HazardLabReactionController.State.Ragdolled) return;
            var rig = reaction.Ragdoll;
            if (rig == null || !rig.IsPhysical) return;
            var parts = rig.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var body = parts[i].body;
                if (body != null && !body.isKinematic) body.AddForce(velocityChange, ForceMode.VelocityChange);
            }
            VelocityPushes++;
        }

        public void ResetNow(string why)
        {
            if (reaction == null) return;
            // Only when something is down or queued: ResetState also snaps the locomotion pose, a visible pop during normal play.
            if (reaction.Current != HazardLabReactionController.State.Controlled || reaction.HasPendingImpact)
                reaction.ResetState(string.IsNullOrEmpty(why) ? "course reset" : why);
            knockQueued = false;
            DownSeconds = 0f;
            TrackTransition();
        }

        void FixedUpdate()
        {
            // The lab returns control in ITS LateUpdate (250), after this component's LateUpdate (200). Report the recovery here,
            // before the physics step, so the post-recovery immunity is already running when the re-enabled capsule's first trigger
            // contacts arrive (getting up inside a hazard volume must not be a fresh knockdown with a second Health deduction).
            if (reaction != null && downLatched && reaction.Current == HazardLabReactionController.State.Controlled) TrackTransition();
        }

        void LateUpdate()
        {
            if (reaction == null) return;
            if (knockQueued && (reaction.Current != HazardLabReactionController.State.Controlled || !reaction.HasPendingImpact))
                knockQueued = false;
            TrackTransition();

            if (!IsDown) { DownSeconds = 0f; return; }
            DownSeconds += Time.deltaTime;   // 0 while paused (timeScale 0), so a pause never trips the watchdog
            // In the Hazard Lab (Use Reaction Profile) the lab owns recovery and its Reset; no course watchdog there.
            if (!useReactionProfile && DownSeconds > maxDownSeconds) Watchdog();
        }

        /// <summary>Raises <see cref="Recovered"/> once per return to Controlled and drives the knockdown camera.</summary>
        void TrackTransition()
        {
            bool down = reaction != null && reaction.Current != HazardLabReactionController.State.Controlled;
            if (down && !downLatched)
            {
                downLatched = true;
                BeginCamera();
            }
            else if (!down && downLatched)
            {
                downLatched = false;
                EndCamera();
                RecoveredEvents++;
                Recovered?.Invoke();
            }
        }

        void Watchdog()
        {
            WatchdogResets++;
            reaction.ResetState("course watchdog");
            knockQueued = false;
            DownSeconds = 0f;
            TrackTransition();
            if (run != null) run.RespawnAtCheckpoint("Recovered at the checkpoint");
        }

        void ApplyOverrides(bool heavy)
        {
            var p = runtimeProfile;
            p.impact = heavy ? HazardLabProfile.ImpactStrength.Heavy : HazardLabProfile.ImpactStrength.Light;
            p.rehitRestartsHold = rehitRestartsHold;
            p.impulseScalesWithSpeed = false;   // course closing speeds are not the lab's projectile speeds
            float scale = Mathf.Max(0f, heavy ? heavyImpulseScale : mediumImpulseScale);
            // Always from the selected preset: an explicit impulse override left on in the lab asset would give Medium and Heavy
            // the same push, so it is replaced here (on the runtime copy only).
            if (Mathf.Approximately(scale, 1f))
            {
                p.impulseOverride = false;   // exactly the verified preset push
            }
            else
            {
                var a = p.Active;
                p.impulseOverride = true;
                p.impactImpulse = (a.contactImpulse + a.bodyImpulse) * scale;
                p.impactUpwardBias = a.upwardShare;
            }
        }

        bool LethalFromHealth()
        {
            if (!LethalHitEndsInDead || actor == null || actor.health == null || !actor.health.IsDefeated) return false;
            LethalKnocks++;
            return true;
        }

        HazardLabImpact BuildImpact(in CourseImpact impact)
        {
            Vector3 feet = motor != null ? motor.transform.position : transform.position;
            Vector3 dir = impact.direction;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f) { dir = feet - impact.sourcePosition; dir.y = 0f; }
            if (dir.sqrMagnitude < 1e-6f) dir = motor != null ? -motor.transform.forward : -transform.forward;
            dir.Normalize();

            // An unset contact point (exactly zero) would pull the push toward the world origin.
            Vector3 contact = impact.contactPoint != Vector3.zero ? impact.contactPoint : reaction.BodyPoint();
            return new HazardLabImpact
            {
                serial = ++serial,
                source = string.IsNullOrEmpty(impact.source) ? "course" : impact.source,
                hazardPosition = impact.sourcePosition,
                contactPoint = contact,
                direction = dir,
                speed = impact.speed,
                actorVelocity = motor != null ? motor.Velocity : Vector3.zero,
                lethal = LethalFromHealth(),   // TNC-LEP-003: false unless the lab enabled LethalHitEndsInDead
                time = Time.time,
                frame = Time.frameCount
            };
        }

        void BeginCamera()
        {
            if (useKnockdownCamera && knockdownCamera != null && knockdownCamera.isActiveAndEnabled && bodyPoint != null)
                knockdownCamera.Begin(bodyPoint, lastHitDirection);
        }

        void EndCamera()
        {
            if (knockdownCamera != null) knockdownCamera.End();
        }
    }
}
