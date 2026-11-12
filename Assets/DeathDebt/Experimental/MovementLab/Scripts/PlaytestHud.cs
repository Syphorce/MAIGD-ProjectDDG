using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DeathDebt.Experimental
{
    /// <summary>Optional extra diagnostics line for the HUD (e.g. the character rig). Lets MovementLab show data from assemblies it does not reference.</summary>
    public interface IPlaytestInfoSource
    {
        string PlaytestInfo { get; }
    }

    /// <summary>
    /// Movement R&amp;D playtest HUD on a scene Canvas (uGUI, legacy Text: TMP essentials are not imported; the production HUD is UI Toolkit).
    /// Layout, colours, fonts and sizes live in the scene hierarchy under "PlaytestHUD" and are edited in the Inspector.
    /// This component ONLY writes .text strings and SetActive on the diagnostics group; it never touches layout or style.
    /// Essential group is always on. Diagnostics group is collapsible (showDiagnostics / toggleKey); data keeps being
    /// computed while hidden, and telemetry components are unaffected.
    /// </summary>
    public class PlaytestHud : MonoBehaviour
    {
        [Header("Sources (auto-found when empty)")]
        public MovementLabController lab;

        [Header("Essential group (always visible)")]
        public GameObject essentialGroup;
        public Text profileText, stationText, routeText, controlsText;

        [Header("Diagnostics group (collapsible)")]
        public GameObject diagnosticsGroup;
        public Text tuningText, motionText, postureText, slideText, viewText, characterText;

        [Header("Behaviour")]
        public bool showDiagnostics = true;
        [Tooltip("F1-F11 are used by the lab and the character lab.")]
        public Key toggleKey = Key.F12;
        [Min(0.02f)] public float refreshInterval = 0.1f;
        [Tooltip("Drives the route's world-anchored station labels (applied only when this value changes).")]
        public bool showStationLabels = true;

        readonly List<IPlaytestInfoSource> sources = new List<IPlaytestInfoSource>();
        ThirdPersonCameraRig viewRig;
        float sinceRefresh = float.MaxValue;
        int appliedDiagnostics = -1, appliedLabels = -1;

        public void AddInfoSource(IPlaytestInfoSource s) { if (s != null && !sources.Contains(s)) sources.Add(s); }

        /// <summary>Every line Text of both groups (null parts skipped).</summary>
        public List<Text> Lines()
        {
            var all = new List<Text> { profileText, stationText, routeText, controlsText, tuningText, motionText, postureText, slideText, viewText, characterText };
            all.RemoveAll(t => t == null);
            return all;
        }

        // P07 R1: while enabled this HUD is the only on-screen statistics display (producers such as the character rig stop drawing).
        // A disabled HUD component would otherwise leave its last (stale) text on the Canvas while the legacy OnGUI producers take
        // over, i.e. two displays. So while disabled it hides its own groups, and restores their authored state when re-enabled.
        bool hiddenByDisable, essentialWasActive;
        void OnEnable()
        {
            PlaytestStatsHost.Register(this);
            if (hiddenByDisable)
            {
                hiddenByDisable = false;
                if (essentialGroup != null) essentialGroup.SetActive(essentialWasActive);
                appliedDiagnostics = -1; // ApplyVisibility re-applies showDiagnostics
                sinceRefresh = float.MaxValue;
            }
        }
        void OnDisable()
        {
            PlaytestStatsHost.Unregister(this);
            if (!gameObject.activeInHierarchy) return; // the whole HUD is hidden already
            hiddenByDisable = true;
            essentialWasActive = essentialGroup != null && essentialGroup.activeSelf;
            if (essentialGroup != null) essentialGroup.SetActive(false);
            if (diagnosticsGroup != null) diagnosticsGroup.SetActive(false);
        }

        void Start()
        {
            if (lab == null) lab = FindFirstObjectByType<MovementLabController>();
            if (lab != null && lab.motor != null && lab.motor.cameraRig != null)
                viewRig = lab.motor.cameraRig.GetComponent<ThirdPersonCameraRig>();
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (mb is IPlaytestInfoSource s) AddInfoSource(s);
            // Integrator / P07 R1: the lab's animated body (CharacterLab) reports its line here, gated by the rig's Show Overlay
            // checkbox; the rig's own OnGUI line is suppressed while this HUD is enabled (PlaytestStatsHost).
            var rig = FindFirstObjectByType<PlayerCharacterRig>();
            if (rig != null) AddInfoSource(new CharacterRigInfo(rig));
        }

        /// <summary>The character line the rig used to draw with OnGUI, now shown in the diagnostics group.</summary>
        sealed class CharacterRigInfo : IPlaytestInfoSource
        {
            readonly PlayerCharacterRig rig;
            public CharacterRigInfo(PlayerCharacterRig rig) { this.rig = rig; }
            public string PlaytestInfo => rig == null || rig.Appearance == null || !rig.showOverlay ? "" :
                $"CHARACTER  CV{rig.OutfitId:00} {rig.Appearance.preset.displayName} (F1/F2)  skin {rig.Skin} (F3)  hair {rig.Hair} (F4)  colour {rig.HairColour} (F5)  " +
                $"inspection [{rig.View}] (F6)  anim {rig.Driver?.StateName}  body yaw {rig.Driver?.LegYaw:0}°";
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb[toggleKey].wasPressedThisFrame) { showDiagnostics = !showDiagnostics; sinceRefresh = float.MaxValue; }
            ApplyVisibility();
            sinceRefresh += Time.unscaledDeltaTime;
            if (sinceRefresh < refreshInterval) return;
            sinceRefresh = 0f;
            Refresh();
        }

        void ApplyVisibility()
        {
            int d = showDiagnostics ? 1 : 0;
            if (d != appliedDiagnostics)
            {
                appliedDiagnostics = d;
                if (diagnosticsGroup != null) diagnosticsGroup.SetActive(showDiagnostics);
            }
            int l = showStationLabels ? 1 : 0;
            if (l != appliedLabels)
            {
                appliedLabels = l;
                if (lab != null && lab.route != null) lab.route.showLabels = showStationLabels;
            }
        }

        static void Set(Text t, string s) { if (t != null && t.text != s) t.text = s; }

        static string Fmt(float s) => float.IsNaN(s) ? "--" : $"{s:0.00} s";

        void Refresh()
        {
            if (lab == null || lab.motor == null) return;
            var motor = lab.motor;
            string profile = lab.ExperimentalActive ? $"EXPERIMENTAL: {motor.feel.name}" : "BASELINE";
            Set(profileText, $"PROFILE  {profile}  (F9)");
            Set(stationText, $"STATION  {(lab.CurrentStation != null ? lab.CurrentStation.name : "--")}  (F10 next, R retry)");
            var route = lab.route;
            if (route != null)
            {
                string state = route.State == MovementLabRoute.RunState.Running ? $"RUNNING {route.Elapsed:0.00} s"
                    : route.State == MovementLabRoute.RunState.Finished ? $"FINISHED {route.LastTime:0.00} s" : "ready: cross START";
                Set(routeText, $"ROUTE  {state}   last {Fmt(route.LastTime)}   best {Fmt(route.BestTime)} (this session)   F8 restart route");
            }
            else Set(routeText, "ROUTE  (none in this scene)");
            Set(controlsText, $"WASD move  mouse look  Space jump  Shift sprint  C/Ctrl crouch-slide  V view  R retry station  F8 route  F9 Baseline/V1  F10 next station  {toggleKey} diagnostics");

            // Diagnostics: always computed, even while the group is hidden.
            var t = motor.tuning;
            var f = motor.feel;
            bool over = f != null && f.overrideMovement;
            float speed = over ? f.moveSpeed : t.moveSpeed, height = over ? f.jumpHeight : t.jumpHeight, g = over ? f.gravity : t.gravity;
            string forgive = f != null && f.jumpForgiveness ? $"coyote {f.coyoteTime:0.00}s  buffer {f.jumpBufferTime:0.00}s" : "no jump forgiveness";
            Set(tuningText, $"TUNING  speed {speed:0.0} (prod {t.moveSpeed:0.0})  jump {height:0.00} m (prod {t.jumpHeight:0.00})  gravity {g:0} (prod {t.gravity:0})  {forgive}");
            if (motor.UsesLocomotionV1)
            {
                var m = motor.Motion;
                Set(motionText, $"V1  speed {m.planarSpeed:0.0} m/s  {(m.grounded ? "ground" : "air")}  sprint {(m.sprinting ? "ON" : "off")}{(m.sprintLatched ? " (L3 latched)" : "")}");
                Set(postureText, $"POSTURE  {m.posture}->{m.targetPosture}  h {m.height:0.00} m  lock {m.motionLock}  blocked {m.blocked}");
                Set(slideText, $"SLIDE  {(m.sliding ? $"ON {m.slideElapsed:0.00}s" : "off")}  #{m.slideCount}  last end {m.lastSlideEnd}");
                if (f != null)
                    Set(viewText, $"VIEW  {(viewRig != null && viewRig.IsThirdPerson ? "3RD" : "1ST")} (V)  accel {f.groundAccel:0} brake {f.groundBrake:0} air {f.airAccel:0}  sprint {f.sprintSpeed:0.0}  crouch {f.crouchSpeed:0.0} ({(f.crouchToggleMode ? "toggle" : "hold")}) (TEMP, D5)");
            }
            else
            {
                Set(motionText, ""); Set(postureText, ""); Set(slideText, ""); Set(viewText, "");
            }
            string info = "";
            foreach (var s in sources) { var line = s.PlaytestInfo; if (!string.IsNullOrEmpty(line)) info += (info.Length > 0 ? "  |  " : "") + line; }
            Set(characterText, info);
        }
    }
}
