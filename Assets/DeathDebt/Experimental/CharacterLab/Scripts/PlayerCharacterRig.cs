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
        [Tooltip("How far the body sits behind the camera (m). 0.28 keeps the collar and shoulders out of a downward look and the body inside the 0.35 m capsule. TEMP.")]
        public float firstPersonBackOffset = 0.28f;
        [Tooltip("Height of the worn body, top of the skull (m). Visual only: the player capsule and camera keep the production values (HCD 2026-10-29: 2.0 m).")]
        public float characterHeight = 2.0f;
        [Tooltip("What the first-person camera hides (see PlayerBodyPresenter.firstPersonHideFrom). Chest: at 2.0 m the shoulders are at camera height, " +
                 "so showing them gives the collar ring looking down (D-V2) and forces the body back out of view while running (D-V1). TEMP.")]
        public HumanBodyBones firstPersonHideFrom = HumanBodyBones.Chest;
        [Tooltip("Show the player's arms in first person while moving (HCD 2026-10-29: only while moving). See PlayerBodyPresenter arm settings.")]
        public bool firstPersonArms = true;
        [Tooltip("The neck stays at least this far behind the camera even when the run leans the body forward (m). TEMP.")]
        public float firstPersonNeckClearance = 0f; // 0: the neck is hidden from the first-person camera (firstPersonHideFrom = Chest)
        public bool showOverlay = true;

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
            if (kb == null) return;
            if (kb.f1Key.wasPressedThisFrame) Wear(StepOutfit(-1));
            if (kb.f2Key.wasPressedThisFrame) Wear(StepOutfit(1));
            if (kb.f3Key.wasPressedThisFrame) SetHead(Next(Skin), Hair, HairColour);
            if (kb.f4Key.wasPressedThisFrame) SetHead(Skin, Next(Hair), HairColour);
            if (kb.f5Key.wasPressedThisFrame) SetHead(Skin, Hair, Next(HairColour));
            if (kb.f6Key.wasPressedThisFrame) SetView(Next(View));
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
            Presenter = body.AddComponent<PlayerBodyPresenter>();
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

        void LateUpdate()
        {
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
            if (cam == InspectionCamera && Presenter != null) Presenter.SetFullBodyVisible(false);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        void OnGUI()
        {
            if (!showOverlay || Appearance == null) return;
            GUI.Label(new Rect(12, 52, 1200, 22),
                $"CHARACTER CV{OutfitId:00} {Appearance.preset.displayName} (F1/F2)  skin {Skin} (F3)  hair {Hair} (F4)  colour {HairColour} (F5)  " +
                $"inspection [{View}] (F6)  |  anim {Driver?.StateName}  legs {Driver?.LegYaw:0}°{(Driver != null && Driver.Reversed ? " reversed" : "")}");
        }
#endif
    }
}
