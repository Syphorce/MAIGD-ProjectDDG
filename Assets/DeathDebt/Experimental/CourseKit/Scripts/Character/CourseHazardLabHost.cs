using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// TNC PT-04b: runs course pieces (normally one GP_BoxDispenser) inside the Hazard Lab, where there is no CourseRun.
    /// Put it on a parent of the pieces. It stands in for the CourseRun's lifecycle and uses the lab's existing controls:
    /// - <b>Activation:</b> the lab panel (Cannons tab, PLACED HAZARDS: On / Off). <see cref="armedOnStart"/> sets the first state.
    /// - <b>Reset / cleanup:</b> every lab Reset (R, panel RESET, Replay, station change, external restart) resets the pieces:
    ///   rolling boxes are removed, warnings hidden, the schedule restarts from its first delay. Off also removes everything.
    /// - <b>Pause:</b> the scene's PauseController stops time; the pieces' standalone clock and the boxes' physics stop with it.
    /// Required scene connections (no hidden course dependencies): the boxes hit only a collider whose parents have a
    /// <see cref="CourseActor"/>. In the lab that is the player, with a CourseActor (motor, Health, ruleset) and a
    /// <see cref="CourseRagdollBridge"/> with Use Reaction Profile ON, so the lab panel keeps owning the knockdown settings.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public sealed class CourseHazardLabHost : MonoBehaviour, IHazardLabExternalHazard
    {
        [Tooltip("Name in the lab panel.")]
        public string label = "Box dispenser";
        [Tooltip("On: the pieces run as soon as the scene starts. Off: they wait for the panel's On button.")]
        public bool armedOnStart = false;
        [Tooltip("Optional: the player's CourseActor, for the panel status line (hits taken, damage). Found in the scene if empty.")]
        public CourseActor target;
        [Tooltip("Lab-only props that exist only while the hazard is armed (e.g. the 45 deg test ramp). Off = removed, so the lab's " +
                 "physics scene is exactly as before PT-04b while the dispenser is off.")]
        public GameObject[] armedOnlyObjects = new GameObject[0];

        CoursePiece[] pieces = new CoursePiece[0];
        bool armed;
        bool initialised;
        int resets;

        public string LabLabel { get { return label; } }
        public bool LabArmed { get { return armed; } }
        /// <summary>Lab resets received (QA).</summary>
        public int Resets { get { return resets; } }

        void OnEnable()
        {
            HazardLabExternalHazards.Register(this);
            if (initialised) SetLabArmed(armed);
        }

        void Start()
        {
            pieces = GetComponentsInChildren<CoursePiece>(true);
            if (target == null) target = FindAnyObjectByType<CourseActor>();
            if (target == null)
                Debug.LogWarning("[CourseKit] " + name + ": no CourseActor in the scene. The dispenser's boxes will fall and roll but hit nobody. " +
                                 "Add a CourseActor (+ CourseRagdollBridge with Use Reaction Profile) to the lab player.", this);
            for (int i = 0; i < pieces.Length; i++) if (pieces[i] != null) pieces[i].CourseInitialize(null);
            initialised = true;
            armed = armedOnStart;
            ResetPieces();
            SetActive(armed);
        }

        void OnDisable()
        {
            HazardLabExternalHazards.Unregister(this);
            // Cleanup: leaving the lab (or disabling this object) removes every box; the pieces stop.
            if (initialised) SetActive(false);
        }

        public void SetLabArmed(bool on)
        {
            armed = on;
            if (!initialised) return;
            ResetPieces();      // a fresh schedule from the first delay each time it is switched on; Off clears the boxes
            SetActive(on);
        }

        public void OnLabReset(string why)
        {
            resets++;
            if (!initialised) return;
            ResetPieces();
            SetActive(armed);
        }

        void ResetPieces()
        {
            for (int i = 0; i < pieces.Length; i++) if (pieces[i] != null) pieces[i].CourseReset(CourseResetScope.FullRestart);
        }

        void SetActive(bool on)
        {
            if (armedOnlyObjects != null)
                for (int i = 0; i < armedOnlyObjects.Length; i++)
                    if (armedOnlyObjects[i] != null && armedOnlyObjects[i].activeSelf != on) armedOnlyObjects[i].SetActive(on);
            for (int i = 0; i < pieces.Length; i++) if (pieces[i] != null) pieces[i].CourseSetActive(on);
        }

        public string LabStatus
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append(armed ? "ON" : "off");
                for (int i = 0; i < pieces.Length; i++)
                {
                    var s = pieces[i] as CourseTumblerSpawner;
                    if (s == null) continue;
                    sb.Append(" · released ").Append(s.Spawned).Append(", rolling ").Append(s.Alive);
                    if (s.WarningActive) sb.Append(", WARNING");
                    if (s.Postponed > 0) sb.Append(", postponed ").Append(s.Postponed);
                }
                if (target != null)
                    sb.Append(" · player: ").Append(target.RagdollsStarted).Append(" knockdowns, ").Append(target.DamageDealt).Append(" HP");
                return sb.ToString();
            }
        }
    }
}
