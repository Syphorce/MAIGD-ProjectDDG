using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Movement Lab body (Character Animation, lab only, TEMP). Wears an approved outfit on the player as a visual-only child
    /// (Player/PlayerBody): the motor, CharacterController and camera stay authoritative and are only read.
    /// F1/F2 previous/next approved outfit · F3 skin · F4 hairstyle · F5 hair colour (the head carries over between outfits) ·
    /// F6 inspection view (off / rear three-quarter / side / front): a corner camera that shows the whole body, head included,
    /// without changing the first-person gameplay camera.
    /// </summary>
    public class PlayerCharacterRig : MonoBehaviour
    {
        public enum InspectionView { Off, RearThreeQuarter, Side, Front }

        public FirstPersonPlayerMotor motor;
        public RestartController restart;
        public CharacterVariationLibrary library;
        [Tooltip("Approved outfit worn on Play.")]
        public int startOutfitId = 4;
        public InspectionView startView = InspectionView.RearThreeQuarter;
        [Tooltip("Corner of the screen used by the inspection camera (normalised viewport rect).")]
        public Rect inspectionViewport = new Rect(0.64f, 0.03f, 0.34f, 0.42f);
        public float inspectionDistance = 3.4f;
        [Tooltip("TNC-F06-007: F6 cycles this inset. The Hazard Lab turns it off while the lab runs (there F6 changes the lab's main camera; " +
                 "Shift+F6 or the panel button cycles the inset, drawn lower-left) and gives it back on disable. Other scenes keep F6.")]
        public bool inspectionHotkey = true;
        [Tooltip("TNC-F06-COMPLETE: master switch for ALL the F1-F7 review hotkeys above (outfit, skin, hair, inspection view, speed tiers). " +
                 "On by default, so every scene keeps its behaviour. A scene presenter that owns the screen (StudioShowDirector) switches it " +
                 "off while it runs and gives the previous value back when it is disabled. F6 additionally obeys 'Inspection Hotkey'.")]
        public bool reviewHotkeys = true;
        [Tooltip("How far the body sits behind the camera (m). 0.28 keeps the collar and shoulders out of a downward look and the body inside the 0.35 m capsule. TEMP.")]
        public float firstPersonBackOffset = 0.28f;
        [Tooltip("Height of the worn body, top of the hair (m). Visual only: the player capsule keeps the production values (HCD 2026-10-29: 2.0 m). " +
                 "MOVE-V1-P07: the first-person camera follows this body's eye line through the Movement_V1 profile's 'V1 first-person eye' " +
                 "fields (1.76 / 0.95 / 0.85 m for 2.0 m). If you change this height, re-measure and change those fields too.")]
        public float characterHeight = 2.0f;
        [Tooltip("What the first-person camera hides (see PlayerBodyPresenter.firstPersonHideFrom). Chest: showing the shoulders gives the collar " +
                 "ring looking down (D-V2) and forces the body back out of view while running (D-V1). Unchanged by the P07 eye-level fix. TEMP.")]
        public HumanBodyBones firstPersonHideFrom = HumanBodyBones.Chest;
        [Tooltip("Show the player's arms in first person while moving (HCD 2026-10-29: only while moving). See PlayerBodyPresenter arm settings.")]
        public bool firstPersonArms = true;
        [Tooltip("MOVE-V1-P07 (TEMP). The first-person arms are an artificial copy of the forearms and hands, drawn at the real arms plus an " +
                 "offset tuned for a 1.65 m camera. On = the copy is raised by however far the first-person camera sits above that height, " +
                 "so it keeps the same place on screen whatever the camera height (camera height changes are then invisible in the arms). " +
                 "Off = the copy stays at its tuned spot next to the real arms, so raising the camera shows the arms lower in view. " +
                 "Read every frame: can be switched during Play.")]
        public bool firstPersonArmsFollowCameraHeight;
        [Tooltip("MOVE-V1-P07 R1; HCD value -0.09 for the 1.76 m eye (2026-11-11). Raises (+) or lowers (−) the animated first-person arm copy in the view, " +
                 "in metres. Moves only that arm copy: the camera, motor, capsule and third-person body never move. It is added on top of " +
                 "the arm copy's built-in placement (PlayerBodyPresenter.armOffset, 0.20 m up / 0.85 m forward of the real arms, code default) " +
                 "and, only if 'First Person Arms Follow Camera Height' is on, the automatic camera-height compensation. This field is the " +
                 "one Inspector authority for arm height. Read every frame, so edits apply live in Play; Play-mode edits are lost on exit " +
                 "unless re-entered in Edit mode (or copied with Copy Component / Paste Component Values) and the scene saved.")]
        [Range(-0.6f, 0.6f)] public float firstPersonArmHeightOffset = DefaultArmHeightOffset;
        /// <summary>HCD ruling (P07R2 follow-up, 2026-11-11): -0.09 with the 1.76 m first-person eye and Follow Camera Height off. It reproduces
        /// the look the HCD accepted at +0.15 with the retired 2.0 m camera. History: P07 R1 TEMP +0.15 (2.0 m camera); P07R arms_swing_sheet /
        /// P07R2 arms_176 captures. The authored value lives on the MovementLab PlayerCharacterRig; this default only seeds newly built rigs.</summary>
        public const float DefaultArmHeightOffset = -0.09f;
        [Tooltip("The neck stays at least this far behind the camera even when the run leans the body forward (m). TEMP.")]
        public float firstPersonNeckClearance = 0f; // 0: the neck is hidden from the first-person camera (firstPersonHideFrom = Chest)
        [Tooltip("Character statistics line (outfit, skin, hair, inspection view, animation state, body yaw). P07 R1: with an enabled " +
                 "PlaytestHUD in the scene the line is shown ONLY by the HUD (PlaytestHUD > Panel > Diagnostics > Character; F12 shows/hides " +
                 "the Diagnostics group) and this rig draws nothing itself. Without a HUD the rig draws its legacy one-line on-screen text. " +
                 "Off = the line is hidden in both cases.")]
        public bool showOverlay = true;
        /// <summary>True when this rig draws its own legacy OnGUI line: overlay on and no enabled PlaytestHUD (one display path).</summary>
        public bool DrawsLegacyOverlay => showOverlay && !PlaytestStatsHost.Active;

        public int OutfitId { get; private set; }
        public SkinTone Skin { get; private set; }
        public HairStyle Hair { get; private set; }
        public HairColor HairColour { get; private set; }
        public InspectionView View { get; private set; }
        public PlayerBodyPresenter Presenter { get; private set; }
        public CharacterLocomotionAnimator Driver { get; private set; }
        public CharacterAppearance Appearance { get; private set; }
        public Camera InspectionCamera { get; private set; }

        GameObject body;

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
            if (restart != null) restart.Restarted += OnRestarted;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            if (restart != null) restart.Restarted -= OnRestarted;
        }

        void Start()
        {
            var preset = library.presets[library.IndexOf(startOutfitId)];
            Skin = preset.skin;
            Hair = preset.hair;
            HairColour = preset.hairColor;
            CreateInspectionCamera();
            Wear(startOutfitId);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            SetView(startView);
#else
            SetView(InspectionView.Off); // review-only camera never shows in a release player
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD // review hotkeys are compiled out of release players
        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null || !reviewHotkeys) return;
            if (kb.f1Key.wasPressedThisFrame) Wear(StepOutfit(-1));
            if (kb.f2Key.wasPressedThisFrame) Wear(StepOutfit(1));
            if (kb.f3Key.wasPressedThisFrame) SetHead(Next(Skin), Hair, HairColour);
            if (kb.f4Key.wasPressedThisFrame) SetHead(Skin, Next(Hair), HairColour);
            if (kb.f5Key.wasPressedThisFrame) SetHead(Skin, Hair, Next(HairColour));
            if (inspectionHotkey && kb.f6Key.wasPressedThisFrame) SetView(Next(View));
            // MOVE-V1-P05: speed-tier comparison for the HCD (V1 only): F7 switches Physical ↔ Tier-mapped clip thresholds.
            if (kb.f7Key.wasPressedThisFrame && motor != null && motor.UsesLocomotionV1)
            {
                speedTiers = speedTiers == CharacterLocomotionAnimator.SpeedTierMapping.Physical
                    ? CharacterLocomotionAnimator.SpeedTierMapping.TierMapped : CharacterLocomotionAnimator.SpeedTierMapping.Physical;
                Debug.Log($"[MOVE-V1] Speed tiers: {speedTiers} (F7 toggles)");
            }
        }

#endif

        static T Next<T>(T v) where T : System.Enum
        {
            var values = (T[])System.Enum.GetValues(typeof(T));
            return values[(System.Array.IndexOf(values, v) + 1) % values.Length];
        }

        int StepOutfit(int step)
        {
            var ids = library.approvedIds;
            int i = System.Array.IndexOf(ids, OutfitId);
            return ids[(i + step + ids.Length) % ids.Length];
        }

        /// <summary>Replaces the worn body with outfit <paramref name="id"/>, keeping the current head.</summary>
        public void Wear(int id)
        {
            if (body != null)
            {
                body.SetActive(false); // Destroy is deferred to end of frame
                Destroy(body);
            }
            OutfitId = id;
            body = new GameObject("PlayerBody");
            body.SetActive(false); // configure everything before Awake/Start run
            body.transform.SetParent(motor.transform, false);
            var model = library.Spawn(id, body.transform);
            Appearance = model.GetComponent<CharacterAppearance>();
            Appearance.ApplyHead(Skin, Hair, HairColour);
            Driver = model.GetComponent<CharacterLocomotionAnimator>();
            Driver.source = motor.GetComponent<CharacterController>();
            var m = motor;
            Driver.slidingSource = () => m != null && m.UsesLocomotionV1 && m.Motion.sliding; // MOVE-V1-P05: motor state, never keys
            // MOVE-V1-P07: during the motor's supported slide the body shows the motor's slide velocity, not the frame's last contact
            // move (stair step-downs made it read ~0 for a frame at every riser). Read only while slidingSource is true.
            Driver.slideVelocitySource = () => m.Motion.planarVelocity;
            // MOVE-V1-P07R2: the motor refuses to raise the capsule (no headroom) → the body may hold its low pose under a ceiling.
            Driver.headroomBlockedSource = () => m != null && m.UsesLocomotionV1 && m.HeadroomBlocked;
            Presenter = body.AddComponent<PlayerBodyPresenter>();
            var drv = Driver;
            Presenter.velocitySource = () => drv.PresentedVelocity; // same presented velocity for FP arms and standing plant
            // FP arm copy: optionally raised with the first-person eye above the posture reference (P07), so it keeps its place in the
            // view. Off by default (HCD 2026-11-11): the copy stays at its tuned spot. Read live from this rig's Inspector toggle.
            // P07 R1: + the Inspector arm height (live). P07 R3: + the camera's stair-smoothing lift, so the arm copy (a view-space
            // presentation) rides with the smoothed camera instead of jumping in view at each step.
            Presenter.armViewLift = () => firstPersonArmHeightOffset
                + (m != null && m.UsesLocomotionV1 ? (firstPersonArmsFollowCameraHeight ? m.StanceEyeHeight - m.ThirdPersonPivotHeight : 0f) + m.EyeViewLift : 0f);
            Presenter.animator = model.GetComponentInChildren<Animator>();
            Presenter.targetHeight = characterHeight;
            Presenter.bodyBackOffset = firstPersonBackOffset;
            Presenter.neckBehindCamera = firstPersonNeckClearance;
            Presenter.plantWhileStanding = true;
            Presenter.firstPersonHideFrom = firstPersonHideFrom;
            Presenter.firstPersonArms = firstPersonArms;
            Presenter.firstPerson = true;
            body.SetActive(true);
        }

        /// <summary>Changes skin, hairstyle or hair colour; the outfit stays. The body is re-created so the first-person split is rebuilt.</summary>
        public void SetHead(SkinTone skin, HairStyle hair, HairColor colour)
        {
            Skin = skin;
            Hair = hair;
            HairColour = colour;
            Wear(OutfitId);
        }

        public void SetView(InspectionView v)
        {
            View = v;
            if (InspectionCamera != null) InspectionCamera.enabled = v != InspectionView.Off;
        }

        void OnRestarted()
        {
            if (Driver != null) Driver.SnapToStanding();
        }

        void CreateInspectionCamera()
        {
            var go = new GameObject("InspectionCamera (review only)");
            go.transform.SetParent(transform, false);
            InspectionCamera = go.AddComponent<Camera>();
            InspectionCamera.rect = inspectionViewport;
            InspectionCamera.depth = 50f;
            InspectionCamera.fieldOfView = 40f;
            InspectionCamera.nearClipPlane = 0.05f;
        }

        ThirdPersonCameraRig viewRig;
        bool viewRigLooked;

        /// <summary>
        /// MOVE-V1: follows the gameplay camera's view (only scenes with a <see cref="ThirdPersonCameraRig"/>, i.e. the lab) and
        /// gives the animation adapter the capsule heights that mean standing and crouched. Without a third-person rig and
        /// without V1 locomotion both stay at their old behaviour (first person, never crouched).
        /// </summary>
        void SyncPresentation()
        {
            if (!viewRigLooked && motor != null && motor.cameraRig != null)
            {
                viewRig = motor.cameraRig.GetComponent<ThirdPersonCameraRig>();
                viewRigLooked = true;
            }
            // Full body while the camera is outside or still travelling back; first person only once it has arrived.
            if (Presenter != null) Presenter.SetThirdPerson(viewRig != null && (viewRig.IsThirdPerson || viewRig.Blend > 0f));
            if (Driver != null && motor != null)
            {
                float stand = motor.tuning.playerHeight;
                Driver.SetPostureReference(stand, motor.UsesLocomotionV1 ? Mathf.Min(motor.feel.crouchHeight, stand) : stand);
                // Third person: the body faces its travel direction (adapter is the single visual-facing owner); first person unchanged.
                Driver.faceMovement = Presenter != null && Presenter.ThirdPerson;
                Driver.proceduralEnabled = motor.UsesLocomotionV1; // lean spring only with V1 (production pose unchanged)
                // Speed tiers (spec §8.1, HCD picks): only with V1; production always uses the physical thresholds.
                Driver.speedTierMapping = motor.UsesLocomotionV1 ? speedTiers : CharacterLocomotionAnimator.SpeedTierMapping.Physical;
                if (motor.UsesLocomotionV1)
                {
                    float mult = motor.EffectiveMoveSpeed / Mathf.Max(1e-4f, motor.feel.moveSpeed);
                    Driver.SetSpeedTiers(motor.EffectiveMoveSpeed, motor.feel.sprintSpeed * mult);
                }
            }
        }

        [Tooltip("MOVE-V1-P05 (TEMP): which clip-speed mapping V1 uses. F7 toggles in the lab. Production is always Physical.")]
        public CharacterLocomotionAnimator.SpeedTierMapping speedTiers = CharacterLocomotionAnimator.SpeedTierMapping.Physical;

        // ---------------- MOVE-V1-P05 mismatch watchdog (spec §8.3 rule 4; dev/test only, never changes anything) ----------------
        /// <summary>Episodes where the Animator's state category disagreed with the motor's for longer than allowed.</summary>
        public int WatchdogMismatches { get; private set; }
        /// <summary>Longest disagreement seen (s).</summary>
        public float WatchdogLongest { get; private set; }
        float mismatchTime;
        bool mismatchReported;

        /// <summary>
        /// Compares the motor's category (Ground / Air / Slide) with the Animator's (destination state while crossfading).
        /// A disagreement counts once it outlasts 0.2 s plus the active transition's duration, plus the adapter's deliberate
        /// fall delay and Locomotion→Fall blend when the motor is airborne (step-downs are hidden on purpose).
        /// </summary>
        void Watchdog(float dt)
        {
            if (motor == null || Driver == null || Driver.animator == null || !motor.UsesLocomotionV1) { mismatchTime = 0f; mismatchReported = false; return; }
            var mo = motor.Motion;
            int want = mo.sliding ? 2 : mo.grounded ? 0 : 1;
            var anim = Driver.animator;
            bool inTransition = anim.IsInTransition(0);
            var info = inTransition ? anim.GetNextAnimatorStateInfo(0) : anim.GetCurrentAnimatorStateInfo(0);
            int have = info.IsName(CharacterLocomotionAnimator.SlideState) ? 2 : info.IsName("JumpRise") || info.IsName("Fall") ? 1 : 0;
            if (have == want) { mismatchTime = 0f; mismatchReported = false; return; }
            mismatchTime += dt;
            WatchdogLongest = Mathf.Max(WatchdogLongest, mismatchTime);
            float limit = 0.2f + (inTransition ? anim.GetAnimatorTransitionInfo(0).duration : 0f) + (want == 1 ? Driver.fallDelay + 0.2f : 0f);
            if (mismatchTime > limit && !mismatchReported)
            {
                mismatchReported = true;
                WatchdogMismatches++;
                Debug.Log($"[MotionWatchdog] motor={(want == 2 ? "Slide" : want == 1 ? "Air" : "Ground")} animator={Driver.StateName} for {mismatchTime:F2}s (#{WatchdogMismatches})");
            }
        }

        void LateUpdate()
        {
            SyncPresentation();
            Watchdog(Time.deltaTime);
            if (InspectionCamera == null || !InspectionCamera.enabled) return;
            float around = View == InspectionView.Front ? 0f : View == InspectionView.Side ? 90f : 145f;
            var target = motor.transform.position + Vector3.up * 1.0f;
            var dir = Quaternion.Euler(0f, motor.Yaw + around, 0f) * Vector3.forward;
            InspectionCamera.transform.position = target + dir * inspectionDistance + Vector3.up * 0.3f;
            InspectionCamera.transform.LookAt(target);
        }

        void BeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam == InspectionCamera && Presenter != null) Presenter.SetFullBodyVisible(true);
        }

        void EndCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam == InspectionCamera && Presenter != null) Presenter.SetFullBodyVisible(Presenter.ThirdPerson);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        void OnGUI()
        {
            if (!DrawsLegacyOverlay || Appearance == null) return; // P07 R1: never alongside an enabled PlaytestHUD
            GUI.Label(new Rect(12, 52, 1200, 22),
                $"CHARACTER CV{OutfitId:00} {Appearance.preset.displayName} (F1/F2)  skin {Skin} (F3)  hair {Hair} (F4)  colour {HairColour} (F5)  " +
                $"inspection [{View}] ({(inspectionHotkey ? "F6" : "Shift+F6")})  |  anim {Driver?.StateName}  legs {Driver?.LegYaw:0}°{(Driver != null && Driver.Reversed ? " reversed" : "")}");
        }
#endif
    }

    /// <summary>
    /// P07 R1 (HCD 2026-11-11): one owner for on-screen playtest statistics. An enabled PlaytestHUD (MovementLab) registers here;
    /// while any is registered, data producers in assemblies the HUD references (e.g. <see cref="PlayerCharacterRig"/>) supply
    /// their data to the HUD and draw nothing themselves. Lives in this assembly because MovementLab references CharacterLab, not
    /// the other way round.
    /// </summary>
    public static class PlaytestStatsHost
    {
        static readonly System.Collections.Generic.List<Object> hosts = new System.Collections.Generic.List<Object>();
        /// <summary>True while at least one enabled HUD owns the statistics display.</summary>
        public static bool Active { get { hosts.RemoveAll(h => h == null); return hosts.Count > 0; } }
        public static void Register(Object hud) { if (hud != null && !hosts.Contains(hud)) hosts.Add(hud); }
        public static void Unregister(Object hud) => hosts.Remove(hud);
    }
}
