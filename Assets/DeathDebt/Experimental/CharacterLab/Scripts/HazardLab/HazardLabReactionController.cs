using System.Collections.Generic;
using DeathDebt.Core.Health;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental
{
    /// <summary>Everything about one projectile contact, copied at the moment of contact (the projectile may be pooled right after).</summary>
    public struct HazardLabImpact
    {
        public int serial;
        public string source;
        public int hazardInstanceId;
        public HazardDefinition definition;
        public Vector3 hazardPosition;
        /// <summary>Nearest point on the actor's standing capsule to the projectile centre at contact.</summary>
        public Vector3 contactPoint;
        public Vector3 direction;
        public float speed;
        public HitOutcome outcome;
        public bool resolved;
        public int damage;
        public int healthAfter;
        public bool lethal;
        /// <summary>The actor's velocity at contact (moving / airborne hits keep their momentum).</summary>
        public Vector3 actorVelocity;
        public float time;
        public int frame;
        /// <summary>TNC-HAZLAB-UX-01 (lab-only option, default off): a shot Health rejected inside its i-frames that still pushes the
        /// knocked-down body. No damage, Health untouched.</summary>
        public bool physicalOnly;
    }

    /// <summary>
    /// TNC-HAZLAB-01 (lab only, TEMP): the single owner of the actor's physical state in the Character Lab.
    /// Controlled → Ragdolled → Recovering → Controlled, or Controlled/Ragdolled → Dead (until Reset).
    ///
    /// Handoff to physics (next FixedUpdate after an accepted hit): the clip preview is released, every component that writes the
    /// actor or its bones is disabled (PlayerCharacterRig keys/inspection, body presenter, locomotion adapter, foot IK, Animator,
    /// motor, CharacterController) after recording whether each was enabled; the bodies go dynamic with the actor's velocity; one
    /// impulse is applied. The gameplay root stays where it was hit.
    ///
    /// Recovery (settled, or timed out): a stand-up spot is validated (<see cref="RecoveryPlacement"/>); if none is clear the body
    /// stays a ragdoll and the lab retries — it is never forced upright inside geometry. The visible fallen pose is captured
    /// (hips world pose plus every bone's local position and rotation) before the root moves, put back the same frame, then
    /// blended to the animated standing pose. Components return to exactly the state recorded at the hit.
    /// Runs after the presenter (200) and before the third-person camera (300).
    ///
    /// TNC-HAZLAB-02 animated get-up (Recovering is split into phases; one pose owner at a time):
    /// physics (ragdoll) → get-up clip (<see cref="GetUpClipPlayer"/>, a lab-owned PlayableGraph sampled here in LateUpdate;
    /// driver, foot IK, presenter, rig, motor and capsule stay off) → locomotion (Animator controller + presenter; driver, foot IK,
    /// rig, capsule and motor come back when the out-blend ends). The settled body's belly direction picks the face-up or
    /// face-down clip; <see cref="GetUpPlanner"/> aligns the clip's first frame to the body and checks the whole motion. Anything
    /// it cannot support (side-lying, relocated spot, steep ground, edge, obstruction, no clip) uses the PROTOTYPE STANDING BLEND
    /// fallback above, with the reason recorded.
    ///
    /// TNC-HAZLAB-02-R1:
    /// (1) Impact impulse is its own setting (preset push or explicit override, N·s), never tied to damage, projectile speed or
    ///     joint limits (speed coupling is an opt-in switch).
    /// (2) The animated get-up lasts the profile's duration target (default 2 s, entering recovery → control): leading still frames
    ///     trimmed, playback speed = retained motion / (target − out-blend − guard).
    /// (3) A hit during ANY recovery phase is accepted (Health once, in the lab's handler) and interrupts it
    ///     (<see cref="InterruptRecovery"/>): the drawn pose goes straight back to physics with the new impact, or to Dead.
    /// (4) Joint attach points are re-seated to the drawn pose at every handoff to physics (shoulder fix).
    /// </summary>
    [DefaultExecutionOrder(250)]
    public class HazardLabReactionController : MonoBehaviour
    {
        public enum State { Controlled, Ragdolled, Recovering, Dead }
        public enum RecoveryKind { None, AnimatedFaceUp, AnimatedFaceDown, PrototypeBlend }
        public enum BodyOrientation { FaceUp, FaceDown, Side }
        /// <summary>Who owns the pose inside Recovering.</summary>
        public enum RecoveryPhase { None, PrototypeBlend, GetUpBlendIn, GetUpPlaying, GetUpBlendOut }

        /// <summary>Label shown everywhere the fallback is used.</summary>
        public const string FallbackLabel = "PROTOTYPE STANDING BLEND (fallback)";

        public FirstPersonPlayerMotor motor;
        public PlayerCharacterRig characterRig;
        [Tooltip("Lab camera that always shows the whole body (set by the Hazard Lab).")]
        public Camera observer;

        /// <summary>Runtime copy owned by <see cref="HazardLabController"/>.</summary>
        public HazardLabProfile Profile { get; set; }
        public System.Action<string> Trace { get; set; }

        public State Current { get; private set; } = State.Controlled;
        /// <summary>Bumped by every hit handoff, recovery start and reset: work scheduled under an older value is void.</summary>
        public int Generation { get; private set; }
        public RuntimeRagdollRig Ragdoll { get; private set; }
        public PlayerBodyPresenter BoundPresenter { get; private set; }
        public float StateTime { get; private set; }

        // ---- TNC-HAZLAB-UX-01: knockdown hold clock (separate from the get-up clock) ----
        /// <summary>
        /// Knockdown hold clock (s): time on the physics clock since the knockdown began or, when
        /// <see cref="HazardLabProfile.rehitRestartsHold"/> is on, since the last impact that pushed the knocked-down body. The get-up
        /// may start only once this reaches <see cref="HazardLabProfile.minRagdollSeconds"/> (the minimum knockdown hold). With the
        /// restart option off it equals <see cref="StateTime"/> while Ragdolled (the R1 behaviour).
        /// </summary>
        public float HoldTime { get; private set; }
        /// <summary>Seconds of minimum knockdown hold still to run (0 when it has elapsed or the body is not ragdolled).</summary>
        public float HoldRemaining => Current == State.Ragdolled && Profile != null ? Mathf.Max(0f, Profile.minRagdollSeconds - HoldTime) : 0f;
        /// <summary>How many impacts on an already knocked-down body restarted the hold clock.</summary>
        public int HoldRestarts { get; private set; }
        /// <summary>Lab-only i-frame comparison: pushes from shots Health rejected (no damage).</summary>
        public int PhysicalOnlyImpulses { get; private set; }
        /// <summary>Seconds without control so far (0 while in control).</summary>
        public float UncontrolledElapsed => Current == State.Controlled ? 0f : (float)(Time.timeAsDouble - lostControlStart);
        /// <summary>Settled-hold progress (s) toward <see cref="HazardLabProfile.settleHoldSeconds"/>; 0 while moving.</summary>
        public float SettledFor => settledFor;
        /// <summary>Time.time of the last impulse applied to the body (-1 before any).</summary>
        public float LastImpulseTime { get; private set; } = -1f;
        /// <summary>An accepted hit (or lab push) is queued and will change the body's motion at the next FixedUpdate.</summary>
        public bool HasPendingImpact => pending.HasValue || pendingInterrupt.HasValue || pendingRehits.Count > 0;

        // ---- counters (QA hooks) ----
        public int RagdollStarts { get; private set; }
        public int ImpulsesApplied { get; private set; }
        public int Recoveries { get; private set; }
        public int RagdollBuilds { get; private set; }
        public int RecoveryBlockedAttempts { get; private set; }
        public float LastLostControlSeconds { get; private set; }
        public bool LastFaceUp { get; private set; }
        public bool RecoveryWaitingForSpace { get; private set; }
        public RecoveryPlacement.Result LastRecovery { get; private set; }
        public string LastImpulsePart { get; private set; } = "";
        public HazardLabImpact LastImpact { get; private set; }
        public bool PreviewActive => previewState != null;
        public string PreviewState => previewState;
        public IReadOnlyList<string> PreviewStates => previewStates;
        /// <summary>Recorded "was enabled" state of each actor component at the last handoff (QA hook).</summary>
        public string SnapshotDescription { get; private set; } = "";

        // ---- TNC-HAZLAB-02 get-up (QA hooks) ----
        public RecoveryPhase Phase { get; private set; }
        public RecoveryKind LastRecoveryKind { get; private set; }
        /// <summary>Why the last recovery used the prototype blend ("" when it was animated).</summary>
        public string LastFallbackReason { get; private set; } = "";
        public BodyOrientation LastOrientation { get; private set; }
        /// <summary>Settled belly direction · world up (+1 = lying on the back, −1 = on the stomach).</summary>
        public float LastBellyUp { get; private set; }
        public GetUpPlan LastGetUpPlan { get; private set; }
        public int AnimatedFaceUpRecoveries { get; private set; }
        public int AnimatedFaceDownRecoveries { get; private set; }
        public int FallbackRecoveries { get; private set; }
        public readonly Dictionary<string, int> FallbackReasons = new Dictionary<string, int>();
        /// <summary>Clip time of the playing get-up (s).</summary>
        public float GetUpClock { get; private set; }
        public bool GetUpPlaying => getUp != null && getUp.IsValid;
        public string GetUpClipName => getUp != null && getUp.Clip != null ? getUp.Clip.name : "";
        /// <summary>Ankle height above the feet in the standing pose (m), measured while in control.</summary>
        public float StandingAnkleHeight { get; private set; }
        // Visible-pose continuity: largest one-frame move of any key bone (m) at each hand-off, and over the whole recovery.
        public float LastStartJump { get; private set; }
        public float LastHandoffJump { get; private set; }
        public float LastControlJump { get; private set; }
        public float LastMaxStep { get; private set; }
        public string LastMaxStepBone { get; private set; } = "";
        /// <summary>Largest one-frame key-bone move divided by that frame's time (m/s) during the last recovery.</summary>
        public float LastMaxBoneSpeed { get; private set; }
        /// <summary>Pose when control returned: hips height above the feet (m) and spine angle from vertical (deg).</summary>
        public float LastControlHipsHeight { get; private set; }
        public float LastControlSpineTilt { get; private set; }
        /// <summary>Lowest key-bone surface above the ground seen while the get-up played (m; negative = below the ground).</summary>
        public float LastPlayedMinClearance { get; private set; }
        public string LastPlayedMinClearanceBone { get; private set; } = "";

        // ---- TNC-HAZLAB-02-R1 (QA hooks) ----
        /// <summary>Impact impulse (N·s) the last hit asked for, after any speed scaling; and the speed factor used (1 = not scaled).</summary>
        public float LastImpulseRequested { get; private set; }
        public float LastImpulseSpeedScale { get; private set; } = 1f;
        /// <summary>Part of the last impulse (N·s) moved from a body that would have passed its velocity cap to the whole body.</summary>
        public float LastImpulseSpill { get; private set; }
        /// <summary>Last impulse, horizontal component along the shot (N·s): asked for, and measured on the bodies after one physics step.</summary>
        public float LastImpulseRequestedH { get; private set; }
        public float LastImpulseDeliveredH { get; private set; }
        public float LastUpwardBias { get; private set; }
        /// <summary>Accepted hits that cancelled a recovery (get-up or prototype blend) and returned the body to physics.</summary>
        public int Interruptions { get; private set; }
        public RecoveryPhase LastInterruptPhase { get; private set; }
        /// <summary>Clip time (s) and time since the recovery began (s) when the last interruption happened.</summary>
        public float LastInterruptClipTime { get; private set; }
        public float LastInterruptRecoveryTime { get; private set; }
        /// <summary>Largest one-frame key-bone move (m) on the frame after the last interruption (a snap would show here).</summary>
        public float LastInterruptJump { get; private set; }
        /// <summary>The same move on the frame BEFORE the interruption / the get-up hand-off (m): the motion a jump is compared with.
        /// At ×2.7–3.5 playback the clip itself moves a hand several cm per frame, so a fixed cm limit no longer separates a pop
        /// from motion; a pop is a step clearly larger than the step before it.</summary>
        public float LastInterruptPrevStep { get; private set; }
        public float LastHandoffPrevStep { get; private set; }
        float prevStep;
        /// <summary>Time (s) from entering the last completed recovery to control returning (blend-in, clip, blend-out).</summary>
        public float LastRecoverySeconds { get; private set; }
        /// <summary>What the duration target produced for the current/last get-up: playback speed, blend-in, blend-out (s).</summary>
        public float LastGetUpSpeed { get; private set; } = 1f;
        public float LastGetUpBlendIn { get; private set; }
        public float LastGetUpBlendOut { get; private set; }
        /// <summary>Time since the current recovery began (s); 0 when not recovering.</summary>
        public float RecoveryElapsed => Current == State.Recovering ? (float)(Time.timeAsDouble - recoveryStart) : 0f;
        /// <summary>Planned end-to-end recovery time below the target, absorbing up to two frames of quantisation (s).</summary>
        public const float TimingGuard = 0.05f;
        public const float MaxGetUpSpeed = 6f;
        double recoveryStart;
        HazardLabImpact? pendingInterrupt;
        Vector3 deliveredDir;
        Vector3[] deliveredBefore = new Vector3[0];
        bool deliveredCheck;

        HazardLabImpact? pending;
        readonly List<HazardLabImpact> pendingRehits = new List<HazardLabImpact>();
        RecoveryPlacement.Result? recoverNow;
        float settledFor, nextRecoveryAttempt, nextSample;
        double lostControlStart;
        Vector3? lastSafe;
        int bindFrame;
        bool savedWriteDefaults, haveWriteDefaults;
        Animator boundAnimator;

        struct Snapshot
        {
            public bool valid, motor, controller, animator, driver, footLock, presenter, characterRig;
        }
        Snapshot snap;

        // pose blend
        Transform[] blendBones;
        Vector3[] snapLocalPos;
        Quaternion[] snapLocalRot;
        Vector3 snapHipsPos;
        Quaternion snapHipsRot;
        float blendT;

        // get-up
        GetUpClipPlayer getUp;
        GetUpPlan plan;
        Transform[] keyBones;
        Vector3[] probePrev;
        bool probeValid;
        enum Mark { None, Start, Handoff, Control, Interrupt }
        Mark mark;
        int framesSinceControl = 99;

        // clip preview
        string previewState;
        bool previewDriverWasEnabled;
        readonly List<string> previewStates = new List<string>();
        static readonly string[] PreviewCandidates = { "Locomotion", "JumpRise", "Fall", "Land", "Slide", "CrouchGait" };

        CharacterController Controller => motor != null ? motor.GetComponent<CharacterController>() : null;

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            // Lab disabled or scene closing: give every component back exactly as recorded, bodies kinematic; no teleport.
            ReleaseToControlled("lab disabled");
            Unbind();
        }

        void OnDestroy() => DisposeGetUp();

        void DisposeGetUp()
        {
            if (getUp == null) return;
            getUp.Dispose();
            getUp = null;
        }

        void Log(string s) => Trace?.Invoke(s);

        // ======================= binding (one ragdoll per worn body) =======================

        /// <summary>Follows the worn body: a new outfit gets its own ragdoll (built one frame after the body appears).</summary>
        void Bind()
        {
            var p = characterRig != null ? characterRig.Presenter : null;
            if (p != BoundPresenter)
            {
                if (Current != State.Controlled) ReleaseToControlled("worn body replaced");
                Unbind();
                BoundPresenter = p;
                bindFrame = Time.frameCount;
                previewStates.Clear();
                if (p != null) Log($"bound body {p.name} ({characterRig.OutfitId:00})");
            }
            if (BoundPresenter != null && Ragdoll == null && Time.frameCount > bindFrame && BoundPresenter.animator != null && Profile != null)
            {
                boundAnimator = BoundPresenter.animator;
                bool fresh = boundAnimator.GetComponent<RuntimeRagdollRig>() == null;
                if (fresh && characterRig.Driver != null && characterRig.Driver.isActiveAndEnabled)
                {
                    // TNC-HAZLAB-02: the joints' zero (and the leg resistance target) is the pose at build, so build from the standing
                    // idle, never whatever frame was showing (a walk cycle or a mid-swap pose would skew every limit).
                    characterRig.Driver.SnapToStanding();
                    boundAnimator.Update(0f);
                }
                Ragdoll = RuntimeRagdollRig.Ensure(boundAnimator, Profile);
                if (Ragdoll == null) { boundAnimator = null; return; } // body being torn down: nothing to bind
                if (fresh) RagdollBuilds++;
                // Keep the bones where they are when the Animator is switched off (no snap to the bind pose at the hit).
                savedWriteDefaults = boundAnimator.writeDefaultValuesOnDisable;
                haveWriteDefaults = true;
                boundAnimator.writeDefaultValuesOnDisable = false;
                foreach (var s in PreviewCandidates)
                    if (boundAnimator.HasState(0, Animator.StringToHash(s))) previewStates.Add(s);
                keyBones = GetUpBones.Resolve(boundAnimator);
                probePrev = new Vector3[keyBones.Length];
                probeValid = false;
                MeasureStandingAnkle();
                Log($"ragdoll ready on CV{characterRig.OutfitId:00}: {Ragdoll.BodyCount} bodies, {Ragdoll.JointCount} joints, {Ragdoll.ColliderCount} colliders (builds {RagdollBuilds})");
            }
        }

        void Unbind()
        {
            if (boundAnimator != null && haveWriteDefaults) boundAnimator.writeDefaultValuesOnDisable = savedWriteDefaults;
            haveWriteDefaults = false;
            DisposeGetUp();
            keyBones = null;
            probeValid = false;
            boundAnimator = null;
            Ragdoll = null;
            BoundPresenter = null;
            previewState = null;
        }

        /// <summary>True once the worn body has its ragdoll (a hit before that is damage only and is logged).</summary>
        public bool Ready => Ragdoll != null && BoundPresenter != null;

        // ======================= requests =======================

        /// <summary>An accepted hit (called from the hit handler, inside the physics callback). Applied at the next FixedUpdate.</summary>
        public void RequestRagdoll(HazardLabImpact impact)
        {
            if (Current == State.Controlled)
            {
                if (pending.HasValue) { Log($"second accepted hit #{impact.serial} before the handoff: ignored for the reaction"); return; }
                pending = impact;
            }
            else if (Current == State.Ragdolled) { impact.physicalOnly = false; pendingRehits.Add(impact); } // Unprotected preset: an extra push on the same ragdoll
            else if (Current == State.Recovering)
            {
                // TNC-HAZLAB-02-R1: a hit during the get-up interrupts it (handled at the start of the next FixedUpdate, before physics).
                if (pendingInterrupt.HasValue) Log($"second accepted hit #{impact.serial} before the interruption: ignored for the reaction");
                else pendingInterrupt = impact;
            }
        }

        /// <summary>
        /// TNC-HAZLAB-UX-01, lab-only i-frame comparison (off by default): a distinct shot that Health REJECTED inside its i-frames
        /// still pushes the knocked-down body with the configured impulse. Health is not called again and no damage is applied.
        /// Ragdolled only; ignored in every other state. Returns true when queued.
        /// </summary>
        public bool RequestPhysicalReimpact(HazardLabImpact impact)
        {
            if (Current != State.Ragdolled) return false;
            impact.physicalOnly = true;
            impact.lethal = false;
            pendingRehits.Add(impact);
            return true;
        }

        void FixedUpdate()
        {
            Bind();
            // QA D-R1-QA-01: read the delivered impulse BEFORE any new handoff this step (an interruption applies its impulse here,
            // and reading after it, before the physics step, always gave 0).
            if (deliveredCheck && Ragdoll != null && Current != State.Controlled && Current != State.Recovering)
            {
                // One physics step after the impulse: horizontal momentum gained along the shot, over every body.
                deliveredCheck = false;
                float d = 0f;
                var parts = Ragdoll.Parts;
                for (int i = 0; i < parts.Count && i < deliveredBefore.Length; i++)
                    d += parts[i].body.mass * Vector3.Dot(parts[i].body.linearVelocity - deliveredBefore[i], deliveredDir);
                LastImpulseDeliveredH = d;
                Log($"impulse delivered (one step later): {d:F0} N·s horizontal along the shot (asked {LastImpulseRequestedH:F0})");
            }
            if (pendingInterrupt.HasValue)
            {
                var p = pendingInterrupt.Value;
                pendingInterrupt = null;
                if (Current == State.Recovering) InterruptRecovery(p);
                else Log($"interruption by hit #{p.serial} dropped: state is {Current}");
            }
            if (pending.HasValue)
            {
                var p = pending.Value;
                pending = null;
                EnterRagdoll(p);
            }
            if (pendingRehits.Count > 0)
            {
                foreach (var r in pendingRehits)
                {
                    if (Current != State.Ragdolled) break;
                    ApplyImpulse(r);
                    settledFor = 0f;
                    if (r.physicalOnly) PhysicalOnlyImpulses++;
                    if (Profile.rehitRestartsHold)
                    {
                        Log($"knockdown hold restarted by {(r.physicalOnly ? "i-frame-rejected (push only, no damage)" : "accepted")} re-hit #{r.serial} " +
                            $"(was {HoldTime:F2}s of {Profile.minRagdollSeconds:F2}s)");
                        HoldTime = 0f;
                        HoldRestarts++;
                    }
                    if (r.lethal) { Current = State.Dead; Log($"state Ragdolled → Dead (re-hit #{r.serial})"); }
                }
                pendingRehits.Clear();
            }

            if (Current == State.Controlled)
            {
                if (motor != null && motor.enabled && motor.IsGrounded)
                {
                    lastSafe = motor.transform.position;
                    if (motor.Velocity.sqrMagnitude < 0.04f) MeasureStandingAnkle();
                }
                return;
            }
            if (Ragdoll == null) return;
            StateTime += Time.fixedDeltaTime;
            if (Current == State.Recovering) return;
            HoldTime += Time.fixedDeltaTime;
            Ragdoll.Measure();
            Sample();
            if (Current == State.Dead) return;

            var pr = Profile;
            bool slow = Ragdoll.HipsSpeed < pr.settleSpeed && Ragdoll.MaxBodySpeed < pr.settleSpeed * 3f;
            // TNC-HAZLAB-UX-01: the minimum knockdown hold is measured on its own clock (restarted by re-hits when enabled); the
            // recovery timeout still counts from the knockdown but never cuts a running hold short.
            bool held = HoldTime >= pr.minRagdollSeconds;
            settledFor = slow && held ? settledFor + Time.fixedDeltaTime : 0f;
            bool timeout = StateTime >= pr.maxRagdollSeconds && held;
            if ((settledFor >= pr.settleHoldSeconds || timeout) && Time.time >= nextRecoveryAttempt && !recoverNow.HasValue)
                PlanRecovery(timeout);
        }

        void Sample()
        {
            if (Time.time < nextSample) return;
            nextSample = Time.time + 0.1f;
            var h = Ragdoll.Hips.transform.position;
            Log($"sample {Current} t={StateTime:F2}s hips=({h.x:F2},{h.y:F2},{h.z:F2}) hipsSpeed={Ragdoll.HipsSpeed:F2} maxBody={Ragdoll.MaxBodySpeed:F2} " +
                $"dynamic={Ragdoll.DynamicBodyCount}/{Ragdoll.BodyCount} maxJointGap={Ragdoll.MaxJointSeparation:F3}m");
        }

        // ======================= handoff to physics =======================

        void EnterRagdoll(HazardLabImpact hit)
        {
            Bind();
            LastImpact = hit;
            if (!Ready)
            {
                Log($"hit #{hit.serial} accepted but no ragdoll is ready yet (body just changed): damage only");
                if (hit.lethal) Log("lethal hit without a ragdoll: actor stays upright, Health is 0");
                return;
            }
            StopPreview("projectile hit");
            Generation++;
            var cc = Controller;
            var drv = characterRig.Driver;
            var foot = drv != null ? drv.FootLock : null;
            snap = new Snapshot
            {
                valid = true,
                motor = motor.enabled,
                controller = cc != null && cc.enabled,
                animator = boundAnimator.enabled,
                driver = drv != null && drv.enabled,
                footLock = foot != null && foot.enabled,
                presenter = BoundPresenter.enabled,
                characterRig = characterRig.enabled,
            };
            SnapshotDescription = $"motor={snap.motor} controller={snap.controller} animator={snap.animator} driver={snap.driver} footLock={snap.footLock} presenter={snap.presenter} rig={snap.characterRig}";

            BoundPresenter.SetFullBodyVisible(true); // whole body (head included) for every camera while not in control
            characterRig.enabled = false;            // its F-keys, inspection camera and presentation sync pause
            BoundPresenter.enabled = false;
            if (drv != null) drv.enabled = false;
            if (foot != null) foot.enabled = false;
            boundAnimator.enabled = false;
            motor.enabled = false;
            if (cc != null) cc.enabled = false;

            Physics.SyncTransforms(); // TNC-HAZLAB-02-R1: the limit widening below reads the bodies, which must hold the drawn pose
            Ragdoll.ApplyTuning(Profile);
            Ragdoll.ResetMeasurements();
            Ragdoll.SetPhysical(true, hit.actorVelocity);
            ApplyImpulse(hit);

            Current = hit.lethal ? State.Dead : State.Ragdolled;
            StateTime = 0f;
            HoldTime = 0f; // TNC-HAZLAB-UX-01: a knockdown (or an interrupted get-up) starts a fresh knockdown hold
            settledFor = 0f;
            nextRecoveryAttempt = 0f;
            nextSample = 0f;
            RecoveryWaitingForSpace = false;
            lostControlStart = Time.timeAsDouble;
            RagdollStarts++;
            Log($"state Controlled → {Current} (hit #{hit.serial} {hit.source}, {hit.outcome}, -{hit.damage} → {hit.healthAfter} HP); recorded {SnapshotDescription}; " +
                $"seed velocity ({hit.actorVelocity.x:F2},{hit.actorVelocity.y:F2},{hit.actorVelocity.z:F2})");
        }

        /// <summary>
        /// TNC-HAZLAB-02-R1: an accepted hit during any recovery phase (prototype blend, get-up blend-in, clip, out-blend).
        /// Health has already resolved the hit once (in the lab's contact handler). Here, in FixedUpdate before the physics step:
        /// the get-up graph, pose blend, pending hand-off and adapter stand-in are cancelled (Generation bumped, so nothing scheduled by
        /// the cancelled recovery can return control); every pose writer is switched off WITHOUT restoring anything; the bones keep
        /// the pose last drawn (bone transforms are untouched since the last LateUpdate), the bodies are synced to it and go dynamic
        /// with the new impact. Lethal → Dead. The snapshot taken at the first hit stays the one that is given back at control.
        /// </summary>
        void InterruptRecovery(HazardLabImpact hit)
        {
            LastImpact = hit;
            var was = Phase;
            float clock = GetUpPlaying ? GetUpClock : 0f;
            float elapsed = RecoveryElapsed;
            Generation++;
            recoverNow = null;
            AdapterStandIn(false);
            DisposeGetUp();          // the clip is never sampled again
            blendBones = null;       // no blend writes the bones again
            Phase = RecoveryPhase.None;

            var cc = Controller;
            var drv = characterRig.Driver;
            BoundPresenter.SetFullBodyVisible(true);
            characterRig.enabled = false;
            BoundPresenter.enabled = false;
            if (drv != null) { drv.enabled = false; if (drv.FootLock != null) drv.FootLock.enabled = false; }
            boundAnimator.enabled = false;  // writeDefaultValuesOnDisable is off: the bones stay as drawn
            motor.enabled = false;
            if (cc != null) cc.enabled = false;

            Physics.SyncTransforms(); // the kinematic bodies take the drawn pose now (joint limits are widened to contain it below)
            Ragdoll.ApplyTuning(Profile);
            Ragdoll.ResetMeasurements();
            Ragdoll.SetPhysical(true, Vector3.zero);
            ApplyImpulse(hit);

            Current = hit.lethal ? State.Dead : State.Ragdolled;
            StateTime = 0f;
            HoldTime = 0f; // TNC-HAZLAB-UX-01: a knockdown (or an interrupted get-up) starts a fresh knockdown hold
            settledFor = 0f;
            nextRecoveryAttempt = 0f;
            nextSample = 0f;
            RecoveryWaitingForSpace = false;
            Interruptions++;
            RagdollStarts++;
            LastInterruptPhase = was;
            LastInterruptClipTime = clock;
            LastInterruptRecoveryTime = elapsed;
            mark = Mark.Interrupt;
            Log($"state Recovering ({was}{(clock > 0f ? $", clip {clock:F2}s" : "")}, {elapsed:F2}s into the recovery) → {Current}: INTERRUPTED by hit #{hit.serial} " +
                $"({hit.outcome}, -{hit.damage} → {hit.healthAfter} HP); recovery cancelled, ragdoll from the drawn pose (anchor re-seat max {Ragdoll.LastAnchorRematch * 100f:F1} cm at {Ragdoll.LastAnchorRematchPart}); interruptions {Interruptions}");
        }

        /// <summary>
        /// TNC-HAZLAB-02-R1 impact impulse. The total (N·s) is the profile's <see cref="HazardLabProfile.EffectiveImpulse"/> (the
        /// Light/Heavy preset's own push, or the explicit override), along the shot with the upward bias, split between the struck
        /// part and hips+torso by the preset's ratio. It is NOT tied to projectile speed unless 'impulse scales with speed' is on, and
        /// it never touches Health, the projectile, or the joint limits. A body would silently lose momentum at its velocity cap, so a
        /// share that would push one body past 80 % of the cap is capped there and the excess is spread over the whole body by mass:
        /// the total stays what was asked for.
        /// </summary>
        void ApplyImpulse(HazardLabImpact hit)
        {
            var pr = Profile;
            var dir = hit.direction;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) dir = motor.transform.position - hit.hazardPosition;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : -motor.transform.forward;
            var im = pr.Active; // Light / Heavy preset: leg resistance always; the push unless overridden
            float up = pr.EffectiveUpwardBias;
            var push = (dir + Vector3.up * up).normalized;
            float scale = pr.impulseScalesWithSpeed ? Mathf.Clamp(hit.speed / Mathf.Max(0.1f, pr.referenceSpeed), 0.5f, 2f) : 1f;
            float total = pr.EffectiveImpulse * scale;
            float jContact = total * pr.ContactShare, jBody = total - jContact;
            var part = Ragdoll.ClosestPart(hit.contactPoint, out var at);

            // Per-body totals → cap factors.
            var parts = Ragdoll.Parts;
            var sum = new float[parts.Count];
            int ip = IndexOf(parts, part);
            sum[ip] += jContact; sum[0] += jBody * 0.5f; sum[1] += jBody * 0.5f; // [0] hips, [1] torso
            float vCap = pr.maxBodySpeed * 0.8f, spill = 0f, mass = 0f;
            var factor = new float[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                mass += parts[i].body.mass;
                float cap = parts[i].body.mass * vCap;
                factor[i] = sum[i] > cap ? cap / sum[i] : 1f;
                if (sum[i] > cap) spill += sum[i] - cap;
            }
            if (deliveredBefore.Length != parts.Count) deliveredBefore = new Vector3[parts.Count];
            for (int i = 0; i < parts.Count; i++) deliveredBefore[i] = parts[i].body.linearVelocity;
            part.body.AddForceAtPosition(push * jContact * factor[ip], at, ForceMode.Impulse);
            Ragdoll.Hips.body.AddForce(push * jBody * 0.5f * factor[0], ForceMode.Impulse);
            Ragdoll.Torso.body.AddForce(push * jBody * 0.5f * factor[1], ForceMode.Impulse);
            if (spill > 0f) foreach (var p in parts) p.body.AddForce(push * spill * p.body.mass / mass, ForceMode.Impulse);

            ImpulsesApplied++;
            LastImpulseTime = Time.time;
            LastImpulsePart = part.name;
            LastImpulseRequested = total;
            LastImpulseSpeedScale = scale;
            LastImpulseSpill = spill;
            LastUpwardBias = up;
            LastImpulseRequestedH = total * Vector3.Dot(push, dir);
            deliveredDir = dir;
            deliveredCheck = true;
            Log($"impulse #{ImpulsesApplied} for hit #{hit.serial} ({pr.impact}{(pr.impulseOverride ? ", OVERRIDE" : "")}): {total:F0} N·s total " +
                $"(part {part.name} {jContact:F0} + hips/torso {jBody:F0}{(spill > 0f ? $", {spill:F0} spread over the body at the velocity cap" : "")}) " +
                $"along ({push.x:F2},{push.y:F2},{push.z:F2}), upward bias {up:F2}; speed {hit.speed:F1} m/s {(pr.impulseScalesWithSpeed ? $"→ ×{scale:F2}" : "(not scaled)")}; " +
                $"leg resistance hip {im.hipSpring:F0} / knee {im.kneeSpring:F0} N·m/rad");
        }

        static int IndexOf(IReadOnlyList<RuntimeRagdollRig.Part> parts, RuntimeRagdollRig.Part p)
        {
            for (int i = 0; i < parts.Count; i++) if (parts[i] == p) return i;
            return 0;
        }

        // ======================= recovery =======================

        void PlanRecovery(bool timeout)
        {
            var cc = Controller;
            float height = cc != null ? cc.height : 2f, radius = cc != null ? cc.radius : 0.35f;
            float slope = cc != null ? cc.slopeLimit : 45f;
            var ignore = RecoveryPlacement.IgnoreActor(motor.transform);
            var r = RecoveryPlacement.Find(Ragdoll.Hips.transform.position, lastSafe, height, radius, Profile.searchRadius, slope, ignore);
            LastRecovery = r;
            if (r.method == RecoveryPlacement.Method.Blocked)
            {
                RecoveryBlockedAttempts++;
                if (!RecoveryWaitingForSpace) Log($"recovery BLOCKED ({r.note}, {r.probes} probes{(timeout ? ", after timeout" : "")}): the body stays a ragdoll; retrying every 0.5 s (R resets)");
                RecoveryWaitingForSpace = true;
                nextRecoveryAttempt = Time.time + 0.5f;
                return;
            }
            RecoveryWaitingForSpace = false;
            recoverNow = r; // executed in LateUpdate, on the pose this frame renders
            Log($"recovery planned: {r.method}{(r.Relocated ? " (RELOCATED)" : "")} {r.note}, {r.probes} probes{(timeout ? ", after timeout" : ", settled")}");
        }

        void LateUpdate()
        {
            Bind();
            if (recoverNow.HasValue && Current == State.Ragdolled)
            {
                var r = recoverNow.Value;
                recoverNow = null;
                BeginRecovery(r);
            }
            else recoverNow = null;
            if (Current == State.Recovering)
            {
                if (Phase == RecoveryPhase.GetUpBlendIn || Phase == RecoveryPhase.GetUpPlaying) GetUpStep();
                else Blend();
            }
            Probe();
        }

        void MeasureStandingAnkle()
        {
            if (boundAnimator == null || motor == null || !boundAnimator.isHuman) return;
            var l = boundAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rf = boundAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (l == null || rf == null) return;
            float h = Mathf.Min(l.position.y, rf.position.y) - motor.transform.position.y;
            if (h > 0.01f && h < 0.25f) StandingAnkleHeight = h;
        }

        void BeginRecovery(RecoveryPlacement.Result r)
        {
            Generation++;
            recoveryStart = Time.timeAsDouble; // TNC-HAZLAB-02-R1: the get-up duration is measured from here to control
            var hips = Ragdoll.Hips.transform;
            var upW = hips.TransformDirection(Ragdoll.HipsLocalUp);
            var fwdW = hips.TransformDirection(Ragdoll.HipsLocalForward);
            LastFaceUp = fwdW.y > 0f;
            LastBellyUp = fwdW.normalized.y;
            LastOrientation = LastBellyUp > Profile.sideThreshold ? BodyOrientation.FaceUp
                            : LastBellyUp < -Profile.sideThreshold ? BodyOrientation.FaceDown : BodyOrientation.Side;
            var head = boundAnimator.GetBoneTransform(HumanBodyBones.Head);
            var ragHips = hips.position;
            var ragHead = head != null ? head.position : ragHips + upW;

            CapturePose(hips);
            Ragdoll.SetPhysical(false, Vector3.zero);
            mark = Mark.Start;

            // TNC-HAZLAB-02: the animated get-up when it is supported here; otherwise the labelled prototype blend below.
            string why = AnimatedBlocker(r);
            if (why == null)
            {
                var p = PlanGetUp(ragHips, ragHead);
                if (p.ok) { StartGetUp(p, r); return; }
                why = "get-up check: " + p.reason;
            }
            StartPrototypeBlend(r, why, upW, fwdW);
        }

        /// <summary>Why the animated get-up cannot be used for this recovery (null = try it).</summary>
        string AnimatedBlocker(RecoveryPlacement.Result r)
        {
            if (Profile.recoveryMode == HazardLabProfile.RecoveryMode.PrototypeBlendOnly) return "recovery mode set to prototype blend";
            if (LastOrientation == BodyOrientation.Side) return $"side-lying (belly·up {LastBellyUp:+0.00;-0.00}, side band ±{Profile.sideThreshold:F2})";
            if (r.Relocated) return $"stand-up spot relocated ({r.method}: {r.note})";
            if (boundAnimator == null || !boundAnimator.isHuman || boundAnimator.avatar == null || !boundAnimator.avatar.isValid) return "worn body has no valid humanoid avatar";
            var clip = Profile.GetUpClip(LastOrientation == BodyOrientation.FaceUp);
            if (clip == null) return $"no {(LastOrientation == BodyOrientation.FaceUp ? "face-up" : "face-down")} clip assigned";
            if (!clip.isHumanMotion) return $"clip {clip.name} is not humanoid motion";
            return null;
        }

        GetUpPlan PlanGetUp(Vector3 ragHips, Vector3 ragHead)
        {
            bool faceUp = LastOrientation == BodyOrientation.FaceUp;
            DisposeGetUp();
            if (GetUpClipPlayer.AnimatorEnabledWhilePlaying) boundAnimator.enabled = true;
            getUp = new GetUpClipPlayer(boundAnimator, Profile.GetUpClip(faceUp), Profile.getUpFootIK);
            var cc = Controller;
            var p = GetUpPlanner.Plan(new GetUpPlanner.Input
            {
                animator = boundAnimator,
                player = getUp,
                hipsLocalForward = Ragdoll.HipsLocalForward,
                ragdollHips = ragHips,
                ragdollHead = ragHead,
                standingAnkleHeight = StandingAnkleHeight,
                wantFaceUp = faceUp,
                maxSlopeDeg = Profile.getUpMaxSlope,
                controllerSlopeDeg = cc != null ? cc.slopeLimit : 45f,
                capsuleHeight = cc != null ? cc.height : 2f,
                capsuleRadius = cc != null ? cc.radius : 0.35f,
                settleSeconds = Profile.getUpSettleSeconds,
                clearanceSkin = Profile.getUpClearanceSkin,
                penetrationTolerance = Profile.getUpPenetrationTolerance,
                exitAtClipEnd = Profile.getUpExit == HazardLabProfile.GetUpExit.ClipEnd,
                trimLeadingHold = Profile.getUpTargetSeconds > 0f,
                ignore = RecoveryPlacement.IgnoreActor(motor.transform),
            });
            LastGetUpPlan = p;
            if (!p.ok) DisposeGetUp();
            return p;
        }

        /// <summary>Clip pose owner from here: the graph is sampled in <see cref="GetUpStep"/>; everything else stays off.</summary>
        void StartGetUp(GetUpPlan p, RecoveryPlacement.Result r)
        {
            plan = p;
            // The gameplay root (and its camera) waits where the clip will end, capsule OFF (QA D-QA-01: the capsule only returns
            // with control, so the lab's stand-in contact check (D-QA-03) judges the spot the player will stand on).
            motor.Teleport(p.endFeet, p.endYaw);
            var cc = Controller;
            if (cc != null) cc.enabled = false;
            boundAnimator.enabled = GetUpClipPlayer.AnimatorEnabledWhilePlaying ? snap.animator : false;
            var at = boundAnimator.transform;
            at.SetPositionAndRotation(p.animatorPosition, p.animatorRotation);
            ComputeGetUpTiming(p);
            GetUpClock = p.startTime;
            getUp.Sample(p.startTime);
            ApplyPose(0f); // same frame: the body is drawn exactly where it lay
            blendT = 0f;
            LastPlayedMinClearance = float.PositiveInfinity;
            LastPlayedMinClearanceBone = "";
            Phase = RecoveryPhase.GetUpBlendIn;
            Current = State.Recovering;
            StateTime = 0f;
            LastFallbackReason = "";
            LastRecoveryKind = LastOrientation == BodyOrientation.FaceUp ? RecoveryKind.AnimatedFaceUp : RecoveryKind.AnimatedFaceDown;
            LastRecovery = r;
            Log($"state Ragdolled → Recovering: ANIMATED GET-UP {(LastRecoveryKind == RecoveryKind.AnimatedFaceUp ? "face-up" : "face-down")} " +
                $"(belly·up {LastBellyUp:+0.00;-0.00}) clip {getUp.Clip.name}; {p.Summary}; root waits at ({p.endFeet.x:F2},{p.endFeet.y:F2},{p.endFeet.z:F2}) yaw {p.endYaw:F0}; " +
                $"speed ×{LastGetUpSpeed:F2}, blend in {LastGetUpBlendIn:F2}s / out {LastGetUpBlendOut:F2}s " +
                (Profile.getUpTargetSeconds > 0f ? $"(target {Profile.getUpTargetSeconds:F2}s: {p.Retained:F2}s of clip in {p.Retained / LastGetUpSpeed:F2}s + out-blend)" : "(manual speed)"));
        }

        /// <summary>
        /// TNC-HAZLAB-02-R1: the playback speed and blends that make the whole get-up (blend-in, clip, blend-out) last the profile's
        /// target, measured from entering recovery to control. The blend-in overlaps the clip, so the time is the clip's retained
        /// motion / speed + the out-blend. <see cref="TimingGuard"/> is kept in hand for frame quantisation.
        /// With the target at 0 the manual speed and blends are used unchanged.
        /// </summary>
        void ComputeGetUpTiming(GetUpPlan p)
        {
            var pr = Profile;
            if (pr.getUpTargetSeconds <= 0f)
            {
                LastGetUpSpeed = pr.getUpSpeed; LastGetUpBlendIn = pr.getUpBlendIn; LastGetUpBlendOut = pr.getUpBlendOut;
                return;
            }
            float target = pr.getUpTargetSeconds;
            LastGetUpBlendOut = Mathf.Min(pr.getUpBlendOut, 0.25f * target);
            float window = Mathf.Max(0.1f, target - TimingGuard - LastGetUpBlendOut);
            float want = p.Retained / window;
            LastGetUpSpeed = Mathf.Clamp(want, 0.25f, MaxGetUpSpeed);
            if (want > MaxGetUpSpeed) Log($"get-up target {target:F2}s needs ×{want:F2}, above the ×{MaxGetUpSpeed:F0} cap: it will take longer");
            LastGetUpBlendIn = Mathf.Min(pr.getUpBlendIn, 0.5f * window);
        }

        /// <summary>One frame of the clip: place the Animator, write the clip pose, blend in from the fallen pose, hand off when upright.</summary>
        void GetUpStep()
        {
            if (getUp == null || !getUp.IsValid)
            {
                Log("get-up graph missing: released to control");
                ReleaseToControlled("get-up graph missing");
                return;
            }
            float dt = Time.deltaTime;
            GetUpClock += dt * LastGetUpSpeed;
            boundAnimator.transform.SetPositionAndRotation(plan.animatorPosition, plan.animatorRotation);
            getUp.Sample(Mathf.Min(GetUpClock, plan.exitTime));
            if (Phase == RecoveryPhase.GetUpBlendIn)
            {
                blendT += dt / Mathf.Max(0.05f, LastGetUpBlendIn);
                ApplyPose(Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(blendT)));
                if (blendT >= 1f) { Phase = RecoveryPhase.GetUpPlaying; blendBones = null; }
            }
            TrackPlayedClearance();
            if (GetUpClock >= plan.exitTime) HandoffToLocomotion();
        }

        void TrackPlayedClearance()
        {
            if (keyBones == null) return;
            float k = GetUpBones.SizeFactor(boundAnimator);
            for (int i = 0; i < keyBones.Length; i++)
            {
                if (keyBones[i] == null) continue;
                float c = keyBones[i].position.y - GetUpBones.Radius[i] * k - plan.groundY;
                if (c < LastPlayedMinClearance) { LastPlayedMinClearance = c; LastPlayedMinClearanceBone = $"{GetUpBones.Key[i]} @{GetUpClock:F2}s"; }
            }
        }

        /// <summary>
        /// Upright: the clip's last written pose is captured, the graph is destroyed, the Animator's controller shows standing,
        /// and the root is moved under the body (measured on the evaluated standing pose, so the out-blend does not slide).
        /// Driver, foot IK, rig, capsule and motor wait for the end of the out-blend.
        /// </summary>
        void HandoffToLocomotion()
        {
            var hips = Ragdoll.Hips.transform;
            CapturePose(hips);
            var endHips = hips.position;
            var belly = hips.TransformDirection(Ragdoll.HipsLocalForward); belly.y = 0f;
            float yaw = belly.sqrMagnitude > 1e-4f ? Mathf.Atan2(belly.x, belly.z) * Mathf.Rad2Deg : plan.endYaw;
            var clipName = GetUpClipName;
            float clock = GetUpClock;
            DisposeGetUp();

            var cc = Controller;
            var drv = characterRig.Driver;
            boundAnimator.enabled = snap.animator;
            if (drv != null)
            {
                drv.SnapToStanding(); // Locomotion, speed 0, model transform back to its home pose
                drv.enabled = snap.driver; // runs through the out-blend, fed "grounded, still" (see AdapterStandIn)
                AdapterStandIn(true);
            }
            BoundPresenter.SnapHome();
            BoundPresenter.enabled = snap.presenter;
            motor.Teleport(GroundAt(endHips, motor.transform.position.y), yaw);
            if (cc != null) cc.enabled = false;
            float rootShift = 0f;
            if (boundAnimator.isActiveAndEnabled)
            {
                boundAnimator.Update(0f); // the standing pose now, to measure where its hips are
                var d = endHips - hips.position; d.y = 0f;
                rootShift = d.magnitude;
                if (rootShift > 1e-3f && rootShift < 1f)
                {
                    motor.Teleport(GroundAt(motor.transform.position + d, motor.transform.position.y), yaw);
                    if (cc != null) cc.enabled = false;
                }
            }
            ApplyPose(0f); // same frame: the clip's last pose stays on screen
            // TNC-HAZLAB-02-R1: the real time this frame spent past the hand-off point is already part of the out-blend.
            float over = Mathf.Max(0f, clock - plan.exitTime) / Mathf.Max(0.01f, LastGetUpSpeed);
            blendT = Mathf.Clamp01(over / Mathf.Max(0.05f, LastGetUpBlendOut));
            Phase = RecoveryPhase.GetUpBlendOut;
            mark = Mark.Handoff;
            Log($"get-up hand-off at clip {clock:F2}s/{plan.length:F2}s ({clipName}) after {RecoveryElapsed:F2}s: upright from {plan.uprightTime:F2}s, root under the body (shift {rootShift * 100f:F1} cm), " +
                $"out-blend {LastGetUpBlendOut:F2}s; played min clearance {LastPlayedMinClearance * 100f:F1} cm ({LastPlayedMinClearanceBone})");
        }

        Vector3 GroundAt(Vector3 p, float fallbackY)
        {
            var ignore = RecoveryPlacement.IgnoreActor(motor.transform);
            if (RecoveryPlacement.Ground(new Vector3(p.x, Mathf.Max(p.y, fallbackY) + 0.3f, p.z), Mathf.Cos(Mathf.Deg2Rad * 60f), ignore, out var g)) return g;
            return new Vector3(p.x, fallbackY, p.z);
        }

        /// <summary>The TNC-HAZLAB-01 recovery, kept as the labelled fallback for every case the animated get-up does not support.</summary>
        void StartPrototypeBlend(RecoveryPlacement.Result r, string why, Vector3 upW, Vector3 fwdW)
        {
            DisposeGetUp();
            LastRecoveryKind = RecoveryKind.PrototypeBlend;
            LastFallbackReason = why;
            FallbackReasons.TryGetValue(why, out int count);
            FallbackReasons[why] = count + 1;
            Phase = RecoveryPhase.PrototypeBlend;
            // Face-down: stand facing where the head pointed. Face-up: sit up toward the feet. On the side: keep the chest's facing.
            var face = LastFaceUp ? -upW : upW;
            face.y = 0f;
            if (face.sqrMagnitude < 0.04f) { face = fwdW; face.y = 0f; }
            if (face.sqrMagnitude < 1e-4f) face = motor.transform.forward;
            float yaw = Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg;
            Log($"{FallbackLabel}: {why}");

            motor.Teleport(r.position, yaw); // moves the gameplay root (and the camera); re-enables the CharacterController
            // The capsule (Teleport just switched it on) stays off until the blend ends: hazards detect the player only on trigger
            // ENTRY, so a shot still touching the actor (FlyOn policy) gets its contact when control returns, not while protected
            // (QA D-QA-01). Nothing moves the capsule during the blend: the motor is still off.
            var cc = Controller;
            if (cc != null) cc.enabled = false;
            var drv = characterRig.Driver;
            boundAnimator.enabled = snap.animator;
            if (drv != null)
            {
                drv.enabled = snap.driver;
                drv.SnapToStanding(); // the Animator's target is standing (Locomotion, speed 0)
                AdapterStandIn(true); // capsule is off: the adapter must not read "airborne" and switch to Fall mid-blend
                if (drv.FootLock != null) drv.FootLock.enabled = snap.footLock;
            }
            BoundPresenter.enabled = snap.presenter;
            characterRig.enabled = snap.characterRig;
            ApplyPose(0f); // same frame: the body is drawn exactly where it lay (no pop when the root moved)
            blendT = 0f;
            Current = State.Recovering;
            StateTime = 0f;
            Log($"state Ragdolled → Recovering: {FallbackLabel}, {LastOrientation} (belly·up {LastBellyUp:+0.00;-0.00}), stand at ({r.position.x:F2},{r.position.y:F2},{r.position.z:F2}) yaw {yaw:F0}, " +
                $"{r.method}{(r.Relocated ? " RELOCATED" : "")}; pose captured ({blendBones.Length} bones), blend {Profile.blendSeconds:F2}s");
        }

        void CapturePose(Transform hips)
        {
            blendBones = hips.GetComponentsInChildren<Transform>(true); // parents before children; [0] = hips
            int n = blendBones.Length;
            snapLocalPos = new Vector3[n];
            snapLocalRot = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                snapLocalPos[i] = blendBones[i].localPosition;
                snapLocalRot[i] = blendBones[i].localRotation;
            }
            snapHipsPos = hips.position;
            snapHipsRot = hips.rotation;
            curLocalPos = (Vector3[])snapLocalPos.Clone();
            curLocalRot = (Quaternion[])snapLocalRot.Clone();
            curHipsPos = snapHipsPos;
            curHipsRot = snapHipsRot;
            curW = 0f;
        }

        // TNC-HAZLAB-02-R1: the pose last written by the blend (incremental blending, see ApplyPose).
        Vector3[] curLocalPos;
        Quaternion[] curLocalRot;
        Vector3 curHipsPos;
        Quaternion curHipsRot;
        float curW;

        /// <summary>
        /// Writes the captured pose blended toward the pose just produced (clip or Animator): w = 0 → captured, 1 → produced.
        /// TNC-HAZLAB-02-R1: incremental. Each frame moves from the pose written last frame toward this frame's produced pose by the
        /// share of the remaining distance that w gained, so for a still target it equals Slerp(captured, target, w) exactly. Blending
        /// straight from the fixed captured pose toward a FAST clip (the get-up now plays at ×2.7–3.5) flipped a hand by 30–48 cm in
        /// single frames when a bone's angle to the clip passed 180° (shortest-path switch; measured face-down); the incremental form
        /// never has to rotate a bone the long way round.
        /// </summary>
        void ApplyPose(float w)
        {
            if (blendBones == null || curLocalRot == null) return;
            var hips = blendBones[0];
            if (hips == null) return;
            float beta = w >= 1f ? 1f : w <= curW ? 0f : (w - curW) / Mathf.Max(1e-5f, 1f - curW);
            curW = Mathf.Max(curW, w);
            curHipsPos = Vector3.Lerp(curHipsPos, hips.position, beta);
            curHipsRot = Quaternion.Slerp(curHipsRot, hips.rotation, beta);
            hips.SetPositionAndRotation(curHipsPos, curHipsRot);
            for (int i = 1; i < blendBones.Length; i++)
            {
                var b = blendBones[i];
                if (b == null) continue;
                curLocalPos[i] = Vector3.Lerp(curLocalPos[i], b.localPosition, beta);
                curLocalRot[i] = Quaternion.Slerp(curLocalRot[i], b.localRotation, beta);
                b.localPosition = curLocalPos[i];
                b.localRotation = curLocalRot[i];
            }
        }

        /// <summary>The prototype blend, and the get-up's out-blend into standing locomotion; control returns when it ends.</summary>
        void Blend()
        {
            bool getUpOut = Phase == RecoveryPhase.GetUpBlendOut;
            blendT += Time.deltaTime / Mathf.Max(0.05f, getUpOut ? LastGetUpBlendOut : Profile.blendSeconds);
            float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(blendT));
            ApplyPose(w);
            if (blendT < 1f) return;
            blendBones = null;
            if (getUpOut)
            {
                // The animated path kept these off through the clip (one pose owner at a time); the adapter itself has been
                // running since the hand-off (fed "grounded, still").
                var drv = characterRig.Driver;
                if (drv != null && drv.FootLock != null) drv.FootLock.enabled = snap.footLock;
                characterRig.enabled = snap.characterRig;
            }
            AdapterStandIn(false); // the adapter reads the real capsule again from the frame the capsule returns
            Current = State.Controlled; // before the capsule returns, so a contact it triggers is judged as Controlled
            var cc = Controller;
            if (cc != null) cc.enabled = snap.controller;
            motor.enabled = snap.motor;
            BoundPresenter.SetFullBodyVisible(BoundPresenter.ThirdPerson);
            LastLostControlSeconds = (float)(Time.timeAsDouble - lostControlStart);
            LastRecoverySeconds = (float)(Time.timeAsDouble - recoveryStart);
            Recoveries++;
            if (LastRecoveryKind == RecoveryKind.AnimatedFaceUp) AnimatedFaceUpRecoveries++;
            else if (LastRecoveryKind == RecoveryKind.AnimatedFaceDown) AnimatedFaceDownRecoveries++;
            else FallbackRecoveries++;
            var hips = Ragdoll != null ? Ragdoll.Hips.transform : null;
            var head = boundAnimator != null ? boundAnimator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (hips != null && head != null)
            {
                LastControlHipsHeight = hips.position.y - motor.transform.position.y;
                LastControlSpineTilt = Vector3.Angle(head.position - hips.position, Vector3.up);
            }
            Current = State.Controlled;
            Phase = RecoveryPhase.None;
            StateTime = 0f;
            snap.valid = false;
            mark = Mark.Control;
            Log($"state Recovering → Controlled ({LastRecoveryKind}{(LastFallbackReason.Length > 0 ? ": " + LastFallbackReason : "")}): recovery took {LastRecoverySeconds:F3}s; control returned {LastLostControlSeconds:F2}s after the hit " +
                $"(recoveries {Recoveries}); standing hips {LastControlHipsHeight:F2} m, spine tilt {LastControlSpineTilt:F0}°");
        }

        /// <summary>
        /// Visible-pose continuity: the largest one-frame move of any key bone, read after every pose write of the frame.
        /// A hand-off frame's value is recorded separately (fallen → clip, clip → standing, standing → control).
        /// </summary>
        void Probe()
        {
            if (keyBones == null || Ragdoll == null) { probeValid = false; return; }
            bool active = Current == State.Ragdolled || Current == State.Recovering || mark != Mark.None || framesSinceControl < 3;
            if (Current == State.Controlled) framesSinceControl++; else framesSinceControl = 0;
            if (!active) { probeValid = false; prevStep = 0f; return; }
            float step = 0f; string bone = "";
            for (int i = 0; i < keyBones.Length; i++)
            {
                if (keyBones[i] == null) continue;
                var pos = keyBones[i].position;
                if (probeValid)
                {
                    float d = Vector3.Distance(pos, probePrev[i]);
                    if (d > step) { step = d; bone = GetUpBones.Key[i].ToString(); }
                }
                probePrev[i] = pos;
            }
            if (probeValid)
            {
                if (mark == Mark.Start) { LastStartJump = step; LastMaxStep = 0f; LastMaxBoneSpeed = 0f; LastMaxStepBone = ""; }
                else if (mark == Mark.Handoff) { LastHandoffJump = step; LastHandoffPrevStep = prevStep; }
                else if (mark == Mark.Control) LastControlJump = step;
                else if (mark == Mark.Interrupt) { LastInterruptJump = step; LastInterruptPrevStep = prevStep; }
                prevStep = step;
                if (Current == State.Recovering || mark == Mark.Control)
                {
                    if (step > LastMaxStep) { LastMaxStep = step; LastMaxStepBone = $"{bone} ({Phase})"; }
                    if (Time.deltaTime > 1e-4f) LastMaxBoneSpeed = Mathf.Max(LastMaxBoneSpeed, step / Time.deltaTime);
                }
            }
            mark = Mark.None;
            probeValid = true;
        }

        // ======================= reset / release =======================

        /// <summary>
        /// Lab Reset, from any state: pending work is voided, the bodies go kinematic with zero velocity and every component is
        /// given back as recorded at the hit. The caller then restarts the player (teleport, Health, hazards).
        /// </summary>
        public void ResetState(string why)
        {
            Generation++;
            pending = null;
            pendingInterrupt = null;
            deliveredCheck = false;
            pendingRehits.Clear();
            recoverNow = null;
            StopPreview(why);
            var was = Current;
            ReleaseToControlled(why);
            RecoveryWaitingForSpace = false;
            if (was != State.Controlled) Log($"state {was} → Controlled ({why})");
        }

        // ---- locomotion adapter stand-in (TNC-HAZLAB-02) ----
        // The adapter normally reads the CharacterController, which is OFF until control returns (QA D-QA-01): it would read
        // "airborne" and could switch to Fall mid-blend. While it runs inside a blend it reads "grounded, standing still" instead,
        // and it runs from the START of the out-blend so its procedural pose is part of what the blend eases into (measured:
        // switching it on only at control popped a hand 15 cm on each of the next two frames).
        CharacterController adapterSource;
        bool adapterStandIn;

        void AdapterStandIn(bool on)
        {
            var drv = characterRig ? characterRig.Driver : null;
            if (!drv) { adapterStandIn = false; return; }
            if (on && !adapterStandIn)
            {
                adapterSource = drv.source;
                drv.source = null;
                drv.SetPreviewMotion(Vector3.zero, true);
                adapterStandIn = true;
            }
            else if (!on && adapterStandIn)
            {
                drv.source = adapterSource;
                adapterStandIn = false;
            }
        }

        void ReleaseToControlled(string why)
        {
            AdapterStandIn(false);
            blendBones = null;
            bool hadGetUp = getUp != null;
            DisposeGetUp(); // stale playback never survives a Reset, outfit change or lab disable
            Phase = RecoveryPhase.None;
            if (hadGetUp) Log($"get-up playback cancelled ({why})");
            if (Ragdoll != null) Ragdoll.SetPhysical(false, Vector3.zero);
            if (snap.valid)
            {
                var cc = Controller;
                if (motor) motor.enabled = snap.motor;
                if (cc) cc.enabled = snap.controller;
                if (boundAnimator) boundAnimator.enabled = snap.animator;
                var drv = characterRig ? characterRig.Driver : null;
                if (drv)
                {
                    drv.enabled = snap.driver;
                    if (drv.FootLock) drv.FootLock.enabled = snap.footLock;
                }
                if (BoundPresenter) BoundPresenter.enabled = snap.presenter;
                if (characterRig) characterRig.enabled = snap.characterRig;
                snap.valid = false;
            }
            if (BoundPresenter) BoundPresenter.SetFullBodyVisible(BoundPresenter.ThirdPerson);
            if (characterRig && characterRig.Driver && characterRig.Driver.isActiveAndEnabled) characterRig.Driver.SnapToStanding();
            else if (hadGetUp && characterRig && characterRig.Driver && boundAnimator && boundAnimator.isActiveAndEnabled)
                characterRig.Driver.SnapToStanding(); // model transform back home even when the driver itself is off
            if (hadGetUp && BoundPresenter) BoundPresenter.SnapHome();
            Current = State.Controlled;
            StateTime = 0f;
            HoldTime = 0f;
        }

        // ======================= clip preview (explicit pose ownership) =======================

        /// <summary>Plays an Animator state on the worn body (Controlled only). The locomotion adapter is paused while it plays.</summary>
        public bool StartPreview(string state)
        {
            if (Current != State.Controlled || !Ready || !previewStates.Contains(state)) return false;
            var drv = characterRig.Driver;
            if (previewState == null) previewDriverWasEnabled = drv != null && drv.enabled;
            if (drv != null) drv.enabled = false;
            previewState = state;
            boundAnimator.CrossFadeInFixedTime(state, 0.2f);
            Log($"clip preview {state} (locomotion adapter paused)");
            return true;
        }

        /// <summary>Gives the pose back to the locomotion adapter (a hit, Fire, Reset or the lab turning off all call this).</summary>
        public void StopPreview(string why)
        {
            if (previewState == null) return;
            var drv = characterRig != null ? characterRig.Driver : null;
            if (drv != null)
            {
                drv.enabled = previewDriverWasEnabled;
                if (drv.isActiveAndEnabled) drv.SnapToStanding();
            }
            Log($"clip preview {previewState} released ({why})");
            previewState = null;
        }

        // ======================= cameras =======================

        void BeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (BoundPresenter == null) return;
            if (cam == observer || Current != State.Controlled) BoundPresenter.SetFullBodyVisible(true);
        }

        void EndCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (BoundPresenter == null || cam != observer) return;
            BoundPresenter.SetFullBodyVisible(Current != State.Controlled || BoundPresenter.ThirdPerson);
        }

        static readonly int[,] BodySegments =
        {
            { 0, 1 }, { 1, 2 }, { 2, 3 }, { 3, 3 },                 // hips → spine → chest → head (+ head sphere)
            { 2, 4 }, { 4, 5 }, { 5, 6 }, { 2, 7 }, { 7, 8 }, { 8, 9 }, // shoulders and arms
            { 0, 10 }, { 10, 11 }, { 11, 12 }, { 12, 13 },          // left leg
            { 0, 14 }, { 14, 15 }, { 15, 16 }, { 16, 17 },          // right leg
        };
        public static int BodySegmentCount => BodySegments.GetLength(0);

        /// <summary>
        /// TNC-HAZLAB-02-R1: the body AS DRAWN, as capsules between key bones (world; radius from <see cref="GetUpBones.Radius"/> scaled
        /// to this body). During recovery the ragdoll colliders and the standing capsule are off, so the lab tests projectiles against
        /// these. Returns the number of capsules written.
        /// </summary>
        public int VisibleBodyCapsules(Vector3[] a, Vector3[] b, float[] r)
        {
            if (keyBones == null || boundAnimator == null) return 0;
            float k = GetUpBones.SizeFactor(boundAnimator);
            int n = 0;
            for (int s = 0; s < BodySegments.GetLength(0) && n < a.Length; s++)
            {
                var p = keyBones[BodySegments[s, 0]]; var q = keyBones[BodySegments[s, 1]];
                if (p == null || q == null) continue;
                a[n] = p.position; b[n] = q.position;
                r[n] = Mathf.Max(GetUpBones.Radius[BodySegments[s, 0]], GetUpBones.Radius[BodySegments[s, 1]]) * k;
                n++;
            }
            return n;
        }

        /// <summary>Where the body is: the hips while physical or recovering, otherwise chest height over the gameplay root.</summary>
        public Vector3 BodyPoint()
        {
            if (Current != State.Controlled && Ragdoll != null && Ragdoll.Hips != null) return Ragdoll.Hips.transform.position;
            return motor != null ? motor.transform.position + Vector3.up * 1.0f : transform.position;
        }
    }
}
