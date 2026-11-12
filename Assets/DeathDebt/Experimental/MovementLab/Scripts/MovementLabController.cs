using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Movement R&D lab only (CD-01: isolated experiment, never in a production scene).
    /// F9 switches the motor between the Baseline (production jump) and Experimental (jump forgiveness) profiles.
    /// F10 cycles the station the player restarts at (R restarts at the current station).
    /// Falling off the course restarts at the current station.
    /// MOVE-V1-P06: the compact route (<see cref="route"/>) adds stations after A_Lane/A_Ledge; F8 restarts the whole route
    /// (R still retries the current station, which the route updates as you pass each station).
    /// The lab has no arena, so it has no hazards. The hazard fields stay optional so a future hazard station can
    /// reuse F11 (the hazard flight-height rule) without changing this class.
    /// </summary>
    public class MovementLabController : MonoBehaviour
    {
        public FirstPersonPlayerMotor motor;
        public RestartController restart;
        public MovementFeelProfile baselineProfile, experimentalProfile;
        [Tooltip("Restart points, in F10 order.")]
        public Transform[] stations;
        [Tooltip("Falling below this world height restarts at the current station.")]
        public float fallResetHeight = -10f;
        public bool showOverlay = true;
        [Tooltip("MOVE-V1-P06 compact route (optional; absent in older builds of the scene).")]
        public MovementLabRoute route;
        [Tooltip("P06 feedback: the Canvas playtest HUD. While it is present and enabled, this component's legacy OnGUI text is not drawn (one display path).")]
        public PlaytestHud hud;
        /// <summary>True when this component's legacy OnGUI text is drawn: overlay on and no enabled HUD.</summary>
        public bool DrawsLegacyOverlay => showOverlay && !(hud != null && hud.isActiveAndEnabled);
        [Header("Optional (a future hazard station)")]
        public HazardSpawner spawner;
        public PlayerHealth health;

        public int StationIndex { get; private set; }
        public Transform CurrentStation => stations != null && stations.Length > 0 ? stations[StationIndex] : null;
        public int Hits { get; private set; }
        public int FallResets { get; private set; }

        void OnEnable()
        {
            if (health != null) { health.Hit += OnHit; health.Defeated += OnDefeated; }
        }

        void OnDisable()
        {
            if (health != null) { health.Hit -= OnHit; health.Defeated -= OnDefeated; }
        }

        void Start() => SelectStation(StationIndex, teleport: false);

        void Update()
        {
            if (motor.transform.position.y < fallResetHeight)
            {
                FallResets++;
                restart.Restart();
            }
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.f8Key.wasPressedThisFrame && route != null) route.RestartRoute(); // whole route (R = current station)
            if (kb.f9Key.wasPressedThisFrame) ToggleProfile();
            if (kb.f10Key.wasPressedThisFrame) SelectStation((StationIndex + 1) % stations.Length, teleport: true);
            if (kb.f11Key.wasPressedThisFrame) ToggleHazardEyeLevel();
        }

        /// <summary>Makes a station the restart point; optionally moves the player there now.</summary>
        public void SelectStation(int index, bool teleport)
        {
            if (stations == null || stations.Length == 0) return;
            StationIndex = Mathf.Clamp(index, 0, stations.Length - 1);
            restart.spawnPoint = stations[StationIndex];
            if (teleport) restart.Restart();
        }

        public bool ExperimentalActive => motor.feel != null && motor.feel == experimentalProfile;

        public void ToggleProfile() => motor.feel = ExperimentalActive ? baselineProfile : experimentalProfile;

        /// <summary>No-op while the lab has no hazard spawner.</summary>
        public void ToggleHazardEyeLevel()
        {
            if (spawner == null) return;
            spawner.eyeLevelMode = spawner.eyeLevelMode == HazardSpawner.EyeLevelMode.LiveEyeAtActivation
                ? HazardSpawner.EyeLevelMode.StandingEyeHeight
                : HazardSpawner.EyeLevelMode.LiveEyeAtActivation;
        }

        /// <summary>Live movement values next to the production values, so tuning in the Inspector is visible in the game view.</summary>
        string TuningLine()
        {
            var t = motor.tuning;
            var f = motor.feel;
            bool over = f != null && f.overrideMovement;
            float speed = over ? f.moveSpeed : t.moveSpeed, height = over ? f.jumpHeight : t.jumpHeight, g = over ? f.gravity : t.gravity;
            string forgive = f != null && f.jumpForgiveness ? $"coyote {f.coyoteTime:0.00}s  buffer {f.jumpBufferTime:0.00}s" : "no jump forgiveness";
            return $"speed {speed:0.0} (prod {t.moveSpeed:0.0})  jump {height:0.00} m (prod {t.jumpHeight:0.00})  gravity {g:0} (prod {t.gravity:0})  {forgive}";
        }

        void OnHit(HazardDefinition def) => Hits++;

        void OnDefeated(HazardDefinition def) => restart.Restart();

        void OnGUI()
        {
            if (!DrawsLegacyOverlay) return;
            string hazard = spawner != null ? $"  hazard height [{spawner.eyeLevelMode}] (F11)  hits {Hits}" : "";
            string profile = ExperimentalActive ? $"EXPERIMENTAL: {motor.feel.name}" : "BASELINE";
            GUI.Label(new Rect(12, 12, 1300, 22),
                $"MOVEMENT LAB  profile [{profile}] (F9)  station [{CurrentStation?.name}] (F10){hazard}  |  WASD move, Space jump, R restart at station");
            GUI.Label(new Rect(12, 32, 1300, 22), TuningLine());
            if (route != null) GUI.Label(new Rect(12, 52, 1300, 22), route.StatusLine());
            if (motor.UsesLocomotionV1) GUI.Label(new Rect(12, 72, 1300, 22), V1Line());
        }

        /// <summary>MOVE-V1 live state: what the coordinator decided and what the motor measured (debug instrumentation).</summary>
        string V1Line()
        {
            var m = motor.Motion;
            var f = motor.feel;
            string view = viewRig != null ? (viewRig.IsThirdPerson ? "3RD" : "1ST") : "1ST";
            return $"V1  speed {m.planarSpeed:0.0} m/s  {(m.grounded ? "ground" : "air")}  posture {m.posture}->{m.targetPosture} h {m.height:0.00} m  " +
                   $"sprint {(m.sprinting ? "ON" : "off")}{(m.sprintLatched ? " (L3 latched)" : "")}  lock {m.motionLock}  blocked {m.blocked}  view {view} (V/R3)  " +
                   $"slide {(m.sliding ? $"ON {m.slideElapsed:0.00}s" : "off")} #{m.slideCount} last end {m.lastSlideEnd}  |  " +
                   $"Shift/L3 sprint  C/Ctrl/B crouch / slide when running{(f.crouchToggleMode ? " (toggle)" : " (hold)")}  accel {f.groundAccel:0} brake {f.groundBrake:0} air {f.airAccel:0}  sprint {f.sprintSpeed:0.0}  crouch {f.crouchSpeed:0.0} (TEMP, D5)";
        }

        ThirdPersonCameraRig viewRig;
        void Awake() => viewRig = motor != null && motor.cameraRig != null ? motor.cameraRig.GetComponent<ThirdPersonCameraRig>() : null;
    }
}
