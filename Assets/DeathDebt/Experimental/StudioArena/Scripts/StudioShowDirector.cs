using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.UIElements;
using DeathDebt.Experimental.CourseKit;

namespace DeathDebt.Experimental.StudioArena
{
    /// <summary>
    /// EXPERIMENTAL (TNC-F06-NEXT-03, completed in TNC-F06-COMPLETE). The studio-to-arena show loop:
    ///
    ///   Presentation  establishing shot, then the Host's welcome on the presentation camera; the contestant cannot move.
    ///        | Enter
    ///   Handoff       the Host acknowledges the contestant on a studio camera (short, fixed length); still no control.
    ///        | (handoffSeconds)
    ///   Gameplay      player camera + normal controls; the existing course runs unchanged (start zone, countdown, clock, finish).
    ///        | CourseRun.ResultPosted (finish, time up or defeat — the course's own result, once per run)
    ///   ResultHold    the course has already locked movement; input goes to Menu so nothing (Backspace, R, stations) can restart
    ///        |        the course under the pending cut. The course's result panel stays on the player camera (restart hint hidden).
    ///        | (resultHoldSeconds)
    ///   ResultPresentation  back to the studio; the Host reacts to the real outcome; a compact result card + ENTER prompt.
    ///        | Enter -> CourseRun.FullRestart() -> Presentation again
    ///
    /// It owns NO course rules: it listens to CourseRun.ResultPosted, calls CourseRun.FullRestart(), switches InputRouter between
    /// its existing Gameplay and Menu modes, enables one camera + one AudioListener at a time, hides the course HUD document while the
    /// studio owns the screen, and switches the player rig's review hotkeys (F1-F7) off while it runs (restored on disable).
    /// Keys while the studio owns control: Enter or gamepad Start (PT-01) = go / play again, 1-4 = studio cameras, K = technical
    /// diagnostics panel. During play gamepad Start keeps its own job (pause through PauseController); the director never reads it then.
    /// </summary>
    // Late execution order: the one-camera / one-listener and HUD enforcement in LateUpdate must run AFTER every component that can
    // switch cameras back on, e.g. CourseRagdollBridge (200) -> CourseKnockdownCamera.End() restores the player camera when a
    // knocked-down contestant gets up, which can happen after the studio has taken the screen (found by the F06-COMPLETE defeat test).
    [DefaultExecutionOrder(5000)]
    public sealed class StudioShowDirector : MonoBehaviour
    {
        public enum Phase { Presentation, Handoff, Gameplay, ResultHold, ResultPresentation }

        [Header("Studio cameras (keys 1-4 while the studio owns control)")]
        [Tooltip("Studio cameras. While the studio owns control exactly one of them is enabled (with its AudioListener).")]
        public Camera[] showCameras = new Camera[0];
        [Tooltip("Opening shot of each presentation (0 = CamA establishing). Set it equal to Intro Camera to skip the establishing beat.")]
        public int establishingCamera = 0;
        [Tooltip("Seconds on the establishing shot before the cut to the intro camera and the Host's welcome. 0 = start on the intro camera.")]
        public float establishingSeconds = 2.5f;
        [Tooltip("Camera for the Host's welcome (1 = CamB host presentation).")]
        public int introCamera = 1;
        [Tooltip("Camera for the hand-off beat after Enter (3 = CamD: Host, gateway and course start in one frame).")]
        public int handoffCamera = 3;
        [Tooltip("Studio camera used when the show cuts back after a result.")]
        public int resultCamera = 1;

        [Header("Existing course and player (used through their public API only)")]
        public CourseRun course;
        public InputRouter input;
        [Tooltip("The player's own third-person camera (Player/PlayerCamera).")]
        public Camera playerCamera;
        [Tooltip("Other player-side cameras that must stay off while the studio owns control (e.g. the knockdown camera).")]
        public Camera[] playerSideCameras = new Camera[0];
        [Tooltip("The player's character rig. Its F1-F7 review hotkeys (outfit, hair, inspection camera...) are switched off while the show runs.")]
        public PlayerCharacterRig playerRig;
        [Tooltip("The course HUD UIDocument (TNC_SandboxObjectives/HUD). Hidden while the studio owns the screen; shown during play.")]
        public UIDocument courseHud;
        [Tooltip("Hide the course result panel's 'Backspace: restart / [ ]: stations' line in this scene (Enter in the studio is the replay).")]
        public bool hideCourseRestartHint = true;

        [Header("Host (state names inside CinematicLab_Host.controller)")]
        public Animator hostAnimator;
        [Tooltip("Plays during the establishing shot and while the contestant is on the course.")]
        public string idleState = "Idle";
        [Tooltip("Welcome gesture (one-shot; the controller returns to Talk by itself).")]
        public string introState = "Show_Welcome";
        [Tooltip("Acknowledges the contestant at the hand-off (one-shot; returns to Idle by itself).")]
        public string handoffState = "Show_Handoff";
        [Tooltip("Reaction to a finished course (one-shot; returns to Talk by itself).")]
        [FormerlySerializedAs("resultState")] public string winState = "Show_Win";
        [Tooltip("Reaction to time up or defeat (one-shot, restrained; returns to Idle by itself).")]
        public string loseState = "Show_Lose";
        [Tooltip("Blend into each Host state (s). 0.5 s chosen in TNC-F06-COMPLETE from the measured blend comparison (QA-D4 follow-up).")]
        public float crossFadeSeconds = 0.5f;

        [Header("Timing")]
        [Tooltip("Length of the hand-off beat on the studio camera before the player gets control (s).")]
        public float handoffSeconds = 1.8f;
        [Tooltip("Seconds the player camera stays on the course after the result before the cut back to the studio.")]
        public float resultHoldSeconds = 3f;
        [Tooltip("PT-05/07, WIN only: the player camera stays on the dancing contestant until the course HUD's victory panel is fully " +
                 "in (its Win Panel Delay + Fade), plus this many seconds to read it, then the studio cut. Used only when that HUD has " +
                 "a win-panel delay; otherwise (and for time up / defeat) Result Hold Seconds applies. TEMP.")]
        [Min(0f)] public float victoryReadSeconds = 3f;
        [Tooltip("Enter is ignored for this long after the studio takes the screen, so a key mash cannot skip a beat (s).")]
        public float minSecondsBeforeGo = 0.75f;
        [Tooltip("How long the 'your run' banner stays after control is handed over (s).")]
        public float gameplayBannerSeconds = 4f;

        [Header("Keys and on-screen text")]
        public Key goKey = Key.Enter;
        [Tooltip("PT-01: gamepad Start does what the go key does while the studio owns control (go / play again). During play Start keeps " +
                 "its own job (pause), and a Start still held at the end of the hand-off delays control until it is released (max 3 s).")]
        public bool gamepadStartIsGo = true;
        [Tooltip("Shown next to ENTER in the studio prompts while a gamepad is connected.")]
        public string gamepadGoLabel = "START";
        [Tooltip("PT-01 TEMP (engineering value, not an HCD ruling): longest extra wait (s) for a held Start to be released at the end of the hand-off before control is given anyway. Safe 1-5.")]
        public float heldStartGraceSeconds = 3f;
        [Tooltip("Toggles the technical diagnostics panel. Avoid F1-F7 (player rig review hotkeys), L (course HUD legend) and H (Heal).")]
        public Key legendKey = Key.K;
        [Tooltip("Technical diagnostics panel (phase, camera, counters). Off by default; K shows it.")]
        public bool showLegend = false;
        [TextArea] public string introPrompt = "Press ENTER to step up as the next contestant";
        [TextArea] public string handoffPrompt = "Contestant, take your mark!";
        [TextArea] public string gameplayBanner = "YOUR RUN - walk forward into the glowing start zone";
        [TextArea] public string replayPrompt = "Press ENTER to play again";

        // ---- read-only state (QA and troubleshooting) ----------------------------------------------------------------------------
        public Phase CurrentPhase { get; private set; } = Phase.Presentation;
        public int CurrentShowCamera { get; private set; } = -1;
        /// <summary>Times control was handed to the player (one per run).</summary>
        public int Handoffs { get; private set; }
        /// <summary>Course results this director reacted to (at most one per handoff).</summary>
        public int ResultsHandled { get; private set; }
        /// <summary>Results raised while the show had not handed control out, or a second result in one run (should stay 0).</summary>
        public int ResultsIgnored { get; private set; }
        public int Resets { get; private set; }
        /// <summary>PT-01: go / play-again presses that came from a gamepad Start button.</summary>
        public int GamepadGoPresses { get; private set; }
        /// <summary>PT-01: hand-offs whose control was delayed because Start was still held (should be rare).</summary>
        public int HeldStartDelays { get; private set; }
        bool _heldStartCounted;
        public string LastResultText { get; private set; } = "";
        public CourseResult LastResult { get; private set; }
        /// <summary>Last Host state the director asked for.</summary>
        public string LastHostState { get; private set; } = "";
        /// <summary>Seconds since the current phase began (unscaled by pause: uses Time.time, which pause freezes).</summary>
        public float PhaseElapsed { get { return Time.time - _phaseStart; } }
        /// <summary>PT-05/07: the length of this result's hold on the player camera: one sequence with the HUD's victory panel
        /// (dance, then the panel's delay + fade, then reading time) for a win; Result Hold Seconds otherwise.</summary>
        public float CurrentResultHoldSeconds
        {
            get
            {
                if (LastResult.completed)
                {
                    var h = VictoryHud;
                    if (h != null && h.winPanelDelaySeconds > 0f) return h.WinPanelFullyVisibleAfter + Mathf.Max(0f, victoryReadSeconds);
                }
                return resultHoldSeconds;
            }
        }
        DeathDebt.Experimental.CourseKit.CourseHud _victoryHud;
        DeathDebt.Experimental.CourseKit.CourseHud VictoryHud
        {
            get
            {
                if (_victoryHud == null && courseHud != null) _victoryHud = courseHud.GetComponentInParent<DeathDebt.Experimental.CourseKit.CourseHud>();
                if (_victoryHud == null) _victoryHud = FindAnyObjectByType<DeathDebt.Experimental.CourseKit.CourseHud>();
                return _victoryHud;
            }
        }
        public bool CourseHudHidden { get; private set; }

        float _phaseStart;
        float _bannerUntil;
        bool _welcomePlayed;
        bool _manualCamera;
        bool _resultTakenThisRun;
        bool _subscribed;
        bool _rigHotkeysBefore = true;
        bool _rigHotkeysTaken;
        Label _hintLabel;
        VisualElement _legendBox;
        GUIStyle _promptStyle, _cardTitleStyle, _cardBodyStyle;

        void OnEnable()
        {
            if (course != null && !_subscribed) { course.ResultPosted += OnCourseResult; _subscribed = true; }
            if (playerRig != null && !_rigHotkeysTaken) { _rigHotkeysBefore = playerRig.reviewHotkeys; playerRig.reviewHotkeys = false; _rigHotkeysTaken = true; }
        }

        void OnDisable()
        {
            if (course != null && _subscribed) { course.ResultPosted -= OnCourseResult; _subscribed = false; }
            if (playerRig != null && _rigHotkeysTaken) { playerRig.reviewHotkeys = _rigHotkeysBefore; _rigHotkeysTaken = false; }
            SetCourseHudHidden(false);
            if (_legendBox != null) _legendBox.style.visibility = Visibility.Visible;
        }

        void Start()
        {
            if (playerRig != null && playerRig.View != PlayerCharacterRig.InspectionView.Off) playerRig.SetView(PlayerCharacterRig.InspectionView.Off);
            EnterPresentation();
        }

        // ---- phases ------------------------------------------------------------------------------------------------------------
        void BeginPhase(Phase p)
        {
            CurrentPhase = p;
            _phaseStart = Time.time;
        }

        void EnterPresentation()
        {
            BeginPhase(Phase.Presentation);
            _welcomePlayed = false;
            _manualCamera = false;
            _resultTakenThisRun = false;
            if (input != null) input.SetMode(InputRouter.Mode.Menu);   // gameplay actions off: the contestant waits
            if (hostAnimator != null && HasHostState(idleState)) { hostAnimator.Play(idleState, 0, 0f); LastHostState = idleState; }   // clean reset (hidden by the cut)
            if (establishingSeconds > 0f && establishingCamera != introCamera) ShowCamera(establishingCamera);
            else PlayWelcome();
        }

        void PlayWelcome()
        {
            _welcomePlayed = true;
            if (!_manualCamera) ShowCamera(introCamera);
            PlayHost(introState);
        }

        /// <summary>Studio -> hand-off beat. Called by the go key in Presentation.</summary>
        public void HandOff()
        {
            if (CurrentPhase != Phase.Presentation) return;
            BeginPhase(Phase.Handoff);
            ShowCamera(handoffCamera);
            PlayHost(handoffState);
        }

        void GiveControl()
        {
            BeginPhase(Phase.Gameplay);
            Handoffs++;
            SetShowCamerasOff();
            if (playerCamera != null)
            {
                playerCamera.enabled = true;
                var l = playerCamera.GetComponent<AudioListener>(); if (l != null) l.enabled = true;
            }
            CurrentShowCamera = -1;
            if (input != null) input.SetMode(InputRouter.Mode.Gameplay);
            PlayHost(idleState);
            _bannerUntil = Time.time + gameplayBannerSeconds;
        }

        void OnCourseResult(CourseResult result, bool rewardGranted)
        {
            if (CurrentPhase != Phase.Gameplay || _resultTakenThisRun) { ResultsIgnored++; return; }
            _resultTakenThisRun = true;
            ResultsHandled++;
            LastResult = result;
            LastResultText = result.completed ? "FINISHED" : result.timedOut ? "TIME UP" : result.defeated ? "DEFEATED" : "RESULT";
            BeginPhase(Phase.ResultHold);
            // The course itself has locked movement and shows its result panel. Menu mode also stops the course's own Backspace / R /
            // station keys (CourseRun only reads them in Gameplay mode), so nothing can restart the course under the pending cut.
            if (input != null) input.SetMode(InputRouter.Mode.Menu);
        }

        void EnterResultPresentation()
        {
            BeginPhase(Phase.ResultPresentation);
            _manualCamera = false;
            if (input != null) input.SetMode(InputRouter.Mode.Menu);
            ShowCamera(resultCamera);
            PlayHost(LastResult.completed ? winState : loseState);
        }

        /// <summary>Studio -> new run: the course's own full restart (Waiting, spawn, Health, pieces, bonus), then a new presentation.</summary>
        public void RunAgain()
        {
            if (CurrentPhase != Phase.ResultPresentation) return;
            if (course != null) course.FullRestart();
            Resets++;
            EnterPresentation();
        }

        // ---- cameras -----------------------------------------------------------------------------------------------------------
        /// <summary>Enables exactly one studio camera and its AudioListener; player-side cameras and listeners go off.</summary>
        public void ShowCamera(int index)
        {
            if (showCameras == null || showCameras.Length == 0) return;
            index = Mathf.Clamp(index, 0, showCameras.Length - 1);
            SetPlayerSideOff();
            for (int i = 0; i < showCameras.Length; i++)
            {
                var cam = showCameras[i]; if (cam == null) continue;
                bool on = i == index;
                cam.enabled = on;
                var l = cam.GetComponent<AudioListener>(); if (l != null) l.enabled = on;
            }
            CurrentShowCamera = index;
        }

        void SetShowCamerasOff()
        {
            foreach (var cam in showCameras)
            {
                if (cam == null) continue;
                cam.enabled = false;
                var l = cam.GetComponent<AudioListener>(); if (l != null) l.enabled = false;
            }
        }

        void SetPlayerSideOff()
        {
            if (playerCamera != null)
            {
                playerCamera.enabled = false;
                var l = playerCamera.GetComponent<AudioListener>(); if (l != null) l.enabled = false;
            }
            foreach (var cam in playerSideCameras)
            {
                if (cam == null) continue;
                cam.enabled = false;
                var l = cam.GetComponent<AudioListener>(); if (l != null) l.enabled = false;
            }
            if (playerRig != null && playerRig.InspectionCamera != null) playerRig.InspectionCamera.enabled = false;
        }

        // ---- Host ----------------------------------------------------------------------------------------------------------------
        bool HasHostState(string state)
        {
            return hostAnimator != null && !string.IsNullOrEmpty(state) && hostAnimator.HasState(0, Animator.StringToHash(state));
        }

        void PlayHost(string state)
        {
            if (hostAnimator == null || string.IsNullOrEmpty(state)) return;
            if (!HasHostState(state))
            {
                Debug.LogWarning("[StudioArena] The Host controller has no state named '" + state + "'.", this);
                return;
            }
            // Already settled in that state (e.g. Idle after the hand-off gesture): do not restart it with a self-blend.
            int hash = Animator.StringToHash(state);
            if (!hostAnimator.IsInTransition(0) && hostAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash == hash) { LastHostState = state; return; }
            hostAnimator.CrossFadeInFixedTime(state, crossFadeSeconds, 0, 0f);
            LastHostState = state;
        }

        // ---- course HUD (scene-specific presentation adapter; CourseHud itself is unchanged) -------------------------------------
        bool StudioOwnsScreen
        {
            get { return CurrentPhase == Phase.Presentation || CurrentPhase == Phase.Handoff || CurrentPhase == Phase.ResultPresentation; }
        }

        void SetCourseHudHidden(bool hidden)
        {
            CourseHudHidden = hidden;
            if (courseHud == null) return;
            var root = courseHud.rootVisualElement;
            if (root == null) return;
            var want = hidden ? DisplayStyle.None : DisplayStyle.Flex;
            if (root.style.display != want) root.style.display = want;
        }

        void HideRestartHint()
        {
            if (!hideCourseRestartHint || courseHud == null || courseHud.rootVisualElement == null) return;
            if (_hintLabel == null || _hintLabel.panel == null) _hintLabel = courseHud.rootVisualElement.Q<Label>("course-result-hint");
            if (_hintLabel != null && _hintLabel.style.display != DisplayStyle.None) _hintLabel.style.display = DisplayStyle.None;
            // During ResultHold the course's key legend would advertise keys that are off (Backspace, stations, R): Menu mode.
            // CourseHud re-applies the legend box's 'display' every frame, so this uses 'visibility', which CourseHud never sets.
            if (_legendBox == null || _legendBox.panel == null) _legendBox = courseHud.rootVisualElement.Q("course-legend");
            if (_legendBox != null)
            {
                var want = CurrentPhase == Phase.ResultHold ? Visibility.Hidden : Visibility.Visible;
                if (_legendBox.style.visibility != want) _legendBox.style.visibility = want;
            }
        }

        // ---- per frame -----------------------------------------------------------------------------------------------------------
        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb[legendKey].wasPressedThisFrame) showLegend = !showLegend;

            switch (CurrentPhase)
            {
                case Phase.Presentation:
                    if (!_welcomePlayed && PhaseElapsed >= establishingSeconds) PlayWelcome();
                    ReadStudioKeys(kb);
                    break;
                case Phase.Handoff:
                    if (PhaseElapsed >= handoffSeconds)
                    {
                        // PT-01: never hand control over while Start is still down, so the go press cannot become a pause.
                        bool held = PadStartHeld() && PhaseElapsed < handoffSeconds + heldStartGraceSeconds;
                        if (held) { if (!_heldStartCounted) { _heldStartCounted = true; HeldStartDelays++; } }
                        else { _heldStartCounted = false; GiveControl(); }
                    }
                    break;
                case Phase.ResultHold:
                    if (PhaseElapsed >= CurrentResultHoldSeconds) EnterResultPresentation();
                    break;
                case Phase.ResultPresentation:
                    ReadStudioKeys(kb);
                    break;
            }
        }

        void ReadStudioKeys(Keyboard kb)
        {
            if (kb != null)
                for (int i = 0; i < showCameras.Length && i < 9; i++)
                    if (kb[Key.Digit1 + i].wasPressedThisFrame)
                    {
                        ShowCamera(i);
                        _manualCamera = true;
                        if (CurrentPhase == Phase.Presentation && !_welcomePlayed) PlayWelcome();   // a manual cut skips the establishing wait
                    }
            bool keyGo = kb != null && kb[goKey].wasPressedThisFrame;
            bool padGo = PadStartPressed();
            // One press = one phase: each go moves to a phase that ignores go (Handoff) or re-arms it only after minSecondsBeforeGo.
            if ((keyGo || padGo) && PhaseElapsed >= minSecondsBeforeGo)
            {
                if (padGo && !keyGo) GamepadGoPresses++;
                if (CurrentPhase == Phase.Presentation) HandOff(); else if (CurrentPhase == Phase.ResultPresentation) RunAgain();
            }
        }

        /// <summary>PT-01: Start pressed this frame on any connected gamepad (the studio's go, never read during play).</summary>
        bool PadStartPressed()
        {
            if (!gamepadStartIsGo) return false;
            foreach (var pad in Gamepad.all) if (pad != null && pad.startButton.wasPressedThisFrame) return true;
            return false;
        }

        bool PadStartHeld()
        {
            if (!gamepadStartIsGo) return false;
            foreach (var pad in Gamepad.all) if (pad != null && pad.startButton.isPressed) return true;
            return false;
        }

        /// <summary>Prompt text with "ENTER / START" while a gamepad is connected (serialized prompts stay unchanged).</summary>
        string GoText(string prompt)
        {
            if (!gamepadStartIsGo || string.IsNullOrEmpty(prompt) || Gamepad.all.Count == 0 || string.IsNullOrEmpty(gamepadGoLabel)) return prompt;
            return prompt.Replace("ENTER", "ENTER / " + gamepadGoLabel);
        }

        void LateUpdate()
        {
            // While the studio owns control, nothing on the player side may render or listen (one camera, one listener),
            // and the course HUD (Health, bonus, start-zone text, key legend, result panel) is hidden.
            bool studio = StudioOwnsScreen;
            if (studio) SetPlayerSideOff();
            SetCourseHudHidden(studio);
            HideRestartHint();
        }

        // ---- on-screen text --------------------------------------------------------------------------------------------------------
        void EnsureStyles()
        {
            float s = Mathf.Max(0.5f, Screen.height / 1080f);
            if (_promptStyle == null)
            {
                _promptStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = true };
                _cardTitleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                _cardBodyStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, wordWrap = true };
            }
            _promptStyle.fontSize = Mathf.RoundToInt(34 * s);
            _cardTitleStyle.fontSize = Mathf.RoundToInt(46 * s);
            _cardBodyStyle.fontSize = Mathf.RoundToInt(26 * s);
        }

        static void Shade(Rect r, float alpha)
        {
            var c = GUI.color; GUI.color = new Color(0f, 0f, 0f, alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = c;
        }

        /// <summary>Centred banner. y &gt;= 0: distance from the bottom edge; y &lt; 0: distance from the top edge (reference 1080 px).</summary>
        void Banner(string text, float y, Color color)
        {
            float s = Mathf.Max(0.5f, Screen.height / 1080f);
            float w = Mathf.Min(Screen.width - 32f, 1100f * s), h = 64f * s;
            float top = y >= 0f ? Screen.height - y * s - h : -y * s;
            var r = new Rect((Screen.width - w) * 0.5f, top, w, h);
            Shade(r, 0.55f);
            var c = GUI.color; GUI.color = color; GUI.Label(r, text, _promptStyle); GUI.color = c;
        }

        void ResultCard()
        {
            float s = Mathf.Max(0.5f, Screen.height / 1080f);
            float w = Mathf.Min(Screen.width * 0.36f, 680f * s), h = 230f * s;
            // right third, over the dark backdrop: the Host (centre of the result camera) stays fully visible
            var r = new Rect(Screen.width - w - 40f * s, Screen.height * 0.30f, w, h);
            Shade(r, 0.6f);
            var r0 = LastResult;
            Color title = r0.completed ? new Color(0.45f, 1f, 0.55f) : (r0.timedOut ? new Color(1f, 0.82f, 0.3f) : new Color(1f, 0.4f, 0.35f));
            var c = GUI.color; GUI.color = title;
            GUI.Label(new Rect(r.x, r.y + 8f * s, r.width, 58f * s), r0.completed ? "COURSE COMPLETE!" : (r0.timedOut ? "TIME UP" : (r0.defeated ? "DEFEATED" : "COURSE ENDED")), _cardTitleStyle);
            GUI.color = c;
            string bonus = r0.bonus == BonusState.Delivered ? "Bonus sphere delivered" + (r0.bonusEarned ? " - bonus earned" : "")
                         : r0.bonus == BonusState.Lost ? "Bonus sphere lost" : "Bonus sphere not delivered";
            string body = "Run " + Handoffs + "\nTime used " + Clock(r0.timeElapsed) + "    Time left " + Clock(r0.timeRemaining) + "\n" + bonus;
            GUI.Label(new Rect(r.x + 16f * s, r.y + 74f * s, r.width - 32f * s, h - 80f * s), body, _cardBodyStyle);
        }

        static string Clock(float seconds)
        {
            int t = seconds <= 0f ? 0 : Mathf.RoundToInt(seconds * 10f);
            return (t / 600) + ":" + ((t / 10) % 60).ToString("00") + "." + (t % 10);
        }

        void OnGUI()
        {
            EnsureStyles();
            switch (CurrentPhase)
            {
                case Phase.Presentation:
                    if (PhaseElapsed >= minSecondsBeforeGo) Banner(GoText(introPrompt), 60f, Color.white);
                    break;
                case Phase.Handoff:
                    Banner(handoffPrompt, 60f, new Color(1f, 0.85f, 0.35f));
                    break;
                case Phase.Gameplay:
                    // under the course HUD's own objective line, so it never covers the contestant
                    if (Time.time < _bannerUntil) Banner(gameplayBanner, -178f, new Color(1f, 0.85f, 0.35f));
                    break;
                case Phase.ResultPresentation:
                    ResultCard();
                    if (PhaseElapsed >= minSecondsBeforeGo) Banner(GoText(replayPrompt), 60f, Color.white);
                    break;
            }
            if (showLegend) Diagnostics();
        }

        void Diagnostics()
        {
            string text = "STUDIO SHOW diagnostics (" + legendKey + " hides)\n"
                        + "phase " + CurrentPhase + "  t=" + PhaseElapsed.ToString("0.0") + "s  camera " + (CurrentShowCamera < 0 ? "player" : (CurrentShowCamera + 1).ToString()) + "\n"
                        + "host " + LastHostState + "  course " + (course != null ? course.State.ToString() : "none") + "\n"
                        + "runs " + Handoffs + "  results " + ResultsHandled + "  ignored " + ResultsIgnored + "  resets " + Resets + "  last " + LastResultText + "\n"
                        + "1-" + Mathf.Min(showCameras.Length, 9) + " studio cameras (studio phases)   ENTER" + (gamepadStartIsGo ? " or pad " + gamepadGoLabel : "") + " go / play again\n"
                        + "pad go " + GamepadGoPresses + "  held-start delays " + HeldStartDelays + "  sphere returns " + (course != null ? course.SpheresReturned : 0);
            float y = 12f;
            GUI.Box(new Rect(12, y, 470, 100), GUIContent.none);
            GUI.Label(new Rect(20, y + 4, 460, 96), text);
        }
    }
}
