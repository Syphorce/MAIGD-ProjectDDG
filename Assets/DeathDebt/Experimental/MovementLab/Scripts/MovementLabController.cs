using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Movement R&D lab only (CD-01: isolated experiment, never in a production scene).
    /// F9 switches the motor between the Baseline (production jump) and Experimental (jump forgiveness) profiles.
    /// F10 cycles the station the player restarts at (R restarts, as in the arena).
    /// F11 switches the lab's hazard flight height between the production rule (live eye height at activation)
    /// and the standing eye height (CD-05 experiment), using the spawner's existing setting; hazard code is unchanged.
    /// A defeat in the lab simply restarts the player at the current station.
    /// </summary>
    public class MovementLabController : MonoBehaviour
    {
        public FirstPersonPlayerMotor motor;
        public RestartController restart;
        public HazardSpawner spawner;
        public PlayerHealth health;
        public MovementFeelProfile baselineProfile, experimentalProfile;
        [Tooltip("Restart points, in F10 order.")]
        public Transform[] stations;
        public bool showOverlay = true;

        public int StationIndex { get; private set; }
        public Transform CurrentStation => stations != null && stations.Length > 0 ? stations[StationIndex] : null;
        public int Hits { get; private set; }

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
            var kb = Keyboard.current;
            if (kb == null) return;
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

        public void ToggleHazardEyeLevel()
        {
            spawner.eyeLevelMode = spawner.eyeLevelMode == HazardSpawner.EyeLevelMode.LiveEyeAtActivation
                ? HazardSpawner.EyeLevelMode.StandingEyeHeight
                : HazardSpawner.EyeLevelMode.LiveEyeAtActivation;
        }

        void OnHit(HazardDefinition def) => Hits++;

        void OnDefeated(HazardDefinition def) => restart.Restart();

        void OnGUI()
        {
            if (!showOverlay) return;
            GUI.Label(new Rect(12, 12, 900, 22),
                $"MOVEMENT LAB  profile [{(ExperimentalActive ? "Experimental" : "Baseline")}] (F9)  station [{CurrentStation?.name}] (F10)  hazard height [{spawner.eyeLevelMode}] (F11)  hits {Hits}  hazards F1/F2/F3, trickle F4, invuln F5, restart R");
        }
    }
}
