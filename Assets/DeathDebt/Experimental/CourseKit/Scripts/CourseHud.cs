using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Course-only overlay (timer, countdown, objective, bonus line, toast, prompt, result, key legend), built in code
    /// inside the existing HUD UIDocument. It only READS CourseRun / CourseActor state; it never changes the race.
    /// Existing HUD panels that would clash (ready prompt, money, objective, intro) are forced hidden every LateUpdate.
    /// Every string it draws is plain ASCII (the HUD font has no glyph guarantee beyond that).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    [DisallowMultipleComponent]
    public sealed class CourseHud : MonoBehaviour
    {
        [Header("Scene references")]
        [Tooltip("The course controller. Falls back to FindFirstObjectByType<CourseRun>() in Awake.")]
        public CourseRun run;
        [Tooltip("Optional. Falls back to run.actor.")]
        public CourseActor actor;
        [Tooltip("The existing HUD UIDocument (TNC_SandboxObjectives/HUD). Falls back to a UIDocument on this object.")]
        public UIDocument hud;

        [Header("Key legend")]
        [Tooltip("Show the key legend when the scene starts.")]
        public bool showLegendOnStart = true;
        [Tooltip("Keyboard key that hides / shows the legend. Ignored while paused.")]
        public Key legendKey = Key.L;

        [Header("Layout (1920x1080 reference pixels, TEMP estimates; not seen in Unity)")]
        [Tooltip("Top of the 'PRACTICE - not scored' badge. Should sit just under the Health block (top-left).")]
        public float practiceBadgeTop = 132f;
        [Tooltip("Top of the key legend panel (left side, under the practice badge).")]
        public float legendTop = 200f;
        [Header("Existing HUD elements to hide while the course is played")]
        [Tooltip("Forced to display:none every LateUpdate. Names that do not exist in the HUD are skipped.")]
        public string[] hideElementNames = { "ready-prompt", "money-panel", "first-run-prompt", "objective-panel", "intro-panel" };

        [Header("Timer (TEMP)")]
        [Tooltip("The timer turns red at or below this many seconds left.")]
        public float lowTimeSeconds = 30f;
        [Tooltip("How long the 'GO!' flash stays after the race starts (seconds).")]
        public float goFlashSeconds = 1f;

        [Header("Victory panel (PT-07) - TEMP")]
        [Tooltip("On a WIN only: seconds the result panel waits after the finish, so the contestant's dance is seen first. " +
                 "0 = the panel appears at once (pre-PT-07). Time up / defeat always show at once. HCD: about 2 s.")]
        [Min(0f)] public float winPanelDelaySeconds = 0f;
        [Tooltip("On a win: fade-in length of the panel (s). 0 = instant. Not specified by the HCD.")]
        [Min(0f)] public float winPanelFadeSeconds = 0f;
        [Tooltip("On a win: the panel moves to the top of the screen, this many percent from the top, with smaller text, so the " +
                 "dancer below stays visible. Negative = the usual centred position (pre-PT-07).")]
        public float winPanelTopPercent = -1f;

        // ---- QA accessors (refreshed every LateUpdate, or by Refresh()) ------------------------------
        public bool Built { get { return layer != null && layer.panel != null; } }
        public string TimerText { get; private set; } = "";
        public string ObjectiveText { get; private set; } = "";
        public string CenterText { get; private set; } = "";
        public string ToastText { get; private set; } = "";
        public string BonusText { get; private set; } = "";
        public string PromptText { get; private set; } = "";
        public string ResultTitle { get; private set; } = "";
        public string ResultBody { get; private set; } = "";
        public bool ResultVisible { get; private set; }
        public bool TimerVisible { get; private set; }
        public bool CenterVisible { get; private set; }
        public bool PracticeVisible { get; private set; }
        public bool LegendVisible { get { return legendVisible; } }
        /// <summary>PT-07: opacity of the result panel now (1 when shown normally, 0 while a win's panel is still waiting).</summary>
        public float ResultOpacity { get; private set; }
        /// <summary>PT-07: Time.time when the current result was first seen (negative = no result).</summary>
        public float ResultSince { get; private set; } = -1f;
        /// <summary>PT-07: seconds after a win until its panel is fully visible (delay + fade). The show director reads this.</summary>
        public float WinPanelFullyVisibleAfter { get { return winPanelDelaySeconds + winPanelFadeSeconds; } }
        /// <summary>PT-07: the win layout (top region, compact text) is in use.</summary>
        public bool ResultInTopRegion { get; private set; }

        const string ResultHint = "Backspace: restart the course     [ / ]: practice stations";
        static readonly Color PanelBg = new Color(0f, 0f, 0f, 0.6f);
        static readonly Color White = Color.white;
        static readonly Color LowTime = new Color(1f, 0.35f, 0.3f);
        static readonly Color Amber = new Color(1f, 0.82f, 0.3f);
        static readonly Color Green = new Color(0.45f, 1f, 0.55f);

        VisualElement layer;
        Label timerLabel, objectiveLabel, centerLabel, practiceLabel, bonusLabel, toastLabel, promptLabel;
        Label resultTitleLabel, resultBodyLabel, resultHintLabel, legendLabel;
        VisualElement timerBox, objectiveBox, centerBox, practiceBox, bonusBox, toastBox, promptBox, resultBox, legendBox;
        readonly Dictionary<string, VisualElement> hidden = new Dictionary<string, VisualElement>();

        bool legendVisible;
        bool legendInitialised;
        string legendText = "";
        Key legendNext, legendPrev, legendRestart, legendToggle;
        bool legendBuilt;

        CourseState lastState = CourseState.Waiting;
        float goUntil = float.NegativeInfinity;
        bool layerHiddenByOwner;   // TNC-INTEG-003: course layer hidden because the external owner has not armed the race

        // TNC-INTEG-003 (TEMP copy): result hint when the production run owns the result (no restart / station keys there).
        const string ExternalResultHint = "Result sent to the show - the minigame resolves now";

        // Small caches so a steady HUD does not allocate every frame.
        int timerTenths = -1;
        string timerCache = "";
        int dwellTenths = -1;
        string dwellCache = "";
        int resultKeyRuns = -1;
        string resultKeyReward, resultKeyEmote;
        bool resultKeyGranted;

        CourseActor Actor { get { return actor != null ? actor : (run != null ? run.actor : null); } }

        void Awake()
        {
            if (hud == null) hud = GetComponent<UIDocument>();
            if (run == null) run = FindFirstObjectByType<CourseRun>();
        }

        void OnEnable()
        {
            // A re-enabled UIDocument builds a new visual tree, so anything we hold is stale.
            layer = null;
            hidden.Clear();
            lastState = run != null ? run.State : CourseState.Waiting;
            goUntil = float.NegativeInfinity;
            legendInitialised = false;
        }

        void OnDisable()
        {
            if (layer != null && layer.parent != null) layer.RemoveFromHierarchy();
            layer = null;
        }

        void Update()
        {
            if (run == null) return;
            if (run.ExternallyOwned) return;   // TNC-INTEG-003: no raw dev-key reads in production (the legend is hidden there)
            if (run.pause != null && run.pause.IsPaused) return;   // never read input while paused
            if (legendKey == Key.None) return;
            var kb = Keyboard.current;
            if (kb != null && kb[legendKey].wasPressedThisFrame) legendVisible = !legendVisible;
        }

        void LateUpdate()
        {
            Refresh();
        }

        /// <summary>Recompute everything from the run state. Called each LateUpdate; public so QA can force a refresh.</summary>
        public void Refresh()
        {
            if (run == null) return;
            if (!EnsureLayer()) return;
            if (!legendInitialised) { legendVisible = showLegendOnStart; legendInitialised = true; }

            // TNC-INTEG-003: an externally owned course that is not armed draws nothing and leaves the production HUD alone.
            if (run.ExternallyOwned && !run.Armed)
            {
                Show(layer, false);
                layerHiddenByOwner = true;
                ClearQaText();
                return;
            }
            if (layerHiddenByOwner || run.ExternallyOwned) { Show(layer, true); layerHiddenByOwner = false; }

            HideExistingElements();

            var state = run.State;
            if (lastState == CourseState.Countdown && state == CourseState.Running) goUntil = Time.time + goFlashSeconds;
            lastState = state;

            UpdateTimer(state);
            UpdateObjective(state);
            UpdateCenter(state);
            UpdatePractice();
            UpdateBonus();
            UpdateToast();
            UpdatePrompt();
            UpdateResult(state);
            UpdateLegend();
        }

        // ---- Sections ------------------------------------------------------------------------------
        void UpdateTimer(CourseState state)
        {
            TimerVisible = state == CourseState.Running;
            if (TimerVisible)
            {
                float left = run.ClockRemaining;
                int tenths = Tenths(left);
                if (tenths != timerTenths)
                {
                    timerTenths = tenths;
                    timerCache = (tenths / 600) + ":" + ((tenths / 10) % 60).ToString("00", CultureInfo.InvariantCulture) + "." + (tenths % 10);
                }
                TimerText = timerCache;
                timerLabel.style.color = left <= lowTimeSeconds ? LowTime : White;
            }
            else TimerText = "";
            Apply(timerBox, timerLabel, TimerText, TimerVisible);
        }

        void UpdateObjective(CourseState state)
        {
            switch (state)
            {
                case CourseState.Waiting:
                    ObjectiveText = run.Practice
                        ? "PRACTICE - not scored. Stand in the start zone for an official run"
                        : "Stand in the glowing start zone to begin";
                    break;
                case CourseState.Dwell: ObjectiveText = "Hold still in the zone..."; break;
                case CourseState.Running: ObjectiveText = "Reach the FINISH before the clock hits 0"; break;
                default: ObjectiveText = ""; break;   // countdown and result screens have their own text
            }
            Apply(objectiveBox, objectiveLabel, ObjectiveText, ObjectiveText.Length > 0);
        }

        void UpdateCenter(CourseState state)
        {
            string text = "";
            if (state == CourseState.Dwell)
            {
                int t = Tenths(run.DwellRemaining);
                if (t != dwellTenths) { dwellTenths = t; dwellCache = "HOLD " + (t / 10) + "." + (t % 10); }
                text = dwellCache;
            }
            else if (state == CourseState.Countdown) text = run.CountdownNumber.ToString(CultureInfo.InvariantCulture);
            else if (state == CourseState.Running && Time.time < goUntil) text = "0  GO!";

            CenterText = text;
            CenterVisible = text.Length > 0;
            Apply(centerBox, centerLabel, text, CenterVisible);
        }

        void UpdatePractice()
        {
            PracticeVisible = run.Practice;
            Apply(practiceBox, practiceLabel, "PRACTICE - not scored", PracticeVisible);
        }

        void UpdateBonus()
        {
            string text;
            switch (run.Bonus.State)
            {
                case BonusState.InPlay: text = "BONUS: sphere in play"; break;
                case BonusState.Lost: text = "BONUS LOST"; break;
                case BonusState.Delivered: text = "BONUS DELIVERED"; break;
                default: text = "BONUS: sphere not collected"; break;
            }
            var a = Actor;
            if (a != null && a.Carrier != null && a.Carrier.IsCarrying && run.Bonus.State != BonusState.Lost) text += " (carrying)";
            BonusText = text;
            bonusLabel.style.color = run.Bonus.State == BonusState.Lost ? LowTime : (run.Bonus.State == BonusState.Delivered ? Green : White);
            // TNC-INTEG-003 integrator (18:10): inside a production run the map stays visible upper-right, and the 1280x720 capture
            // showed this label covering it. While externally owned, use the upper-left slot under Health that the hidden
            // money-panel frees... but the owned-card badge rows under Health vary per run and collided at both y 148 and y 182
            // (captures 2-3). So anchor the bonus line in the course's own top-centre stack, centred under the race objective
            // line (top 168 ref px), where only course HUD lives. Standalone MGPS-002 layout (right 28 / top 24) is unchanged.
            if (run.ExternallyOwned)
            {
                bonusBox.style.right = StyleKeyword.Auto; bonusBox.style.left = new Length(50f, LengthUnit.Percent);
                bonusBox.style.width = 640; bonusBox.style.marginLeft = -320; bonusBox.style.top = 168;
                bonusLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            }
            else
            {
                bonusBox.style.left = StyleKeyword.Auto; bonusBox.style.width = StyleKeyword.Auto; bonusBox.style.marginLeft = 0;
                bonusBox.style.right = 28; bonusBox.style.top = 24; bonusLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            }
            Apply(bonusBox, bonusLabel, text, true);
        }

        void UpdateToast()
        {
            bool show = !string.IsNullOrEmpty(run.LastAnnouncement)
                        && Time.time < run.LastAnnouncementTime + run.LastAnnouncementSeconds;
            ToastText = show ? Ascii(run.LastAnnouncement) : "";
            Apply(toastBox, toastLabel, ToastText, show);
        }

        void UpdatePrompt()
        {
            var a = Actor;
            // While movement is locked (countdown, result) the interact control is not accepted, so the hint would lie.
            string p = a != null && a.Carrier != null && !a.MovementLocked ? Ascii(a.Carrier.InteractPrompt) : null;
            PromptText = string.IsNullOrEmpty(p) ? "" : p;
            Apply(promptBox, promptLabel, PromptText, PromptText.Length > 0);
        }

        void UpdateResult(CourseState state)
        {
            // HasResult stays true after a practice teleport (CourseRun does not clear it), so also require a terminal state.
            bool terminal = state == CourseState.Won || state == CourseState.TimedOut || state == CourseState.Defeated;
            bool hasResult = run.HasResult && terminal;
            if (hasResult && ResultSince < 0f) ResultSince = Time.time;
            if (!hasResult) ResultSince = -1f;
            float opacity = 1f;
            bool topRegion = false;
            if (hasResult && run.LastResult.completed)
            {
                // PT-07: a win holds the panel back so the dance is seen, then fades it in at the top of the screen.
                float since = Time.time - ResultSince - winPanelDelaySeconds;
                opacity = since < 0f ? 0f : (winPanelFadeSeconds > 0f ? Mathf.Clamp01(since / winPanelFadeSeconds) : 1f);
                topRegion = winPanelTopPercent >= 0f;
            }
            ApplyResultLayout(topRegion);
            ResultOpacity = hasResult ? opacity : 0f;
            ResultVisible = hasResult && opacity > 0f;
            resultBox.style.opacity = ResultOpacity;
            if (ResultVisible)
            {
                var r = run.LastResult;
                string title = r.completed ? "COURSE COMPLETE" : (r.timedOut ? "TIME UP" : (r.defeated ? "DEFEATED - COURSE FAILED" : "COURSE ENDED"));
                bool stale = ResultBodyStale();   // always evaluated so the cache key stays current
                if (stale || ResultBody.Length == 0) ResultBody = BuildResultBody(r);
                ResultTitle = title;
                resultTitleLabel.style.color = r.completed ? Green : (r.timedOut ? Amber : LowTime);
                SetText(resultTitleLabel, ResultTitle);
                SetText(resultBodyLabel, ResultBody);
                SetText(resultHintLabel, run.ExternallyOwned ? ExternalResultHint : ResultHint);
            }
            else
            {
                ResultTitle = "";
                ResultBody = "";
                resultKeyRuns = -1;
            }
            Show(resultBox, ResultVisible);
        }

        /// <summary>PT-07: the usual centred panel, or the compact top-of-screen one for a win.</summary>
        void ApplyResultLayout(bool top)
        {
            if (ResultInTopRegion == top) return;
            ResultInTopRegion = top;
            Centered(resultBox, top ? 900 : 1000, top ? winPanelTopPercent : 16f, true);
            resultTitleLabel.style.fontSize = top ? 44 : 64;
            resultBodyLabel.style.fontSize = top ? 20 : 28;
            resultHintLabel.style.fontSize = top ? 18 : 24;
            resultBodyLabel.style.marginTop = top ? 6 : 16;
            resultHintLabel.style.marginTop = top ? 8 : 20;
            resultBox.style.paddingTop = top ? 10 : 20; resultBox.style.paddingBottom = top ? 10 : 20;
            resultBox.style.backgroundColor = new Color(0f, 0f, 0f, top ? 0.65f : 0.8f);
        }

        bool ResultBodyStale()
        {
            string emote = run.Emote != null ? run.Emote.Description : null;
            if (resultKeyRuns == run.ResultsPosted && resultKeyGranted == run.LastResultGranted
                && resultKeyReward == run.RewardText && resultKeyEmote == emote) return false;
            resultKeyRuns = run.ResultsPosted;
            resultKeyGranted = run.LastResultGranted;
            resultKeyReward = run.RewardText;
            resultKeyEmote = emote;
            return true;
        }

        string BuildResultBody(CourseResult r)
        {
            var sb = new StringBuilder(512);
            sb.Append("Time used: ").Append(Clock(r.timeElapsed)).Append("     Time left: ").Append(Clock(r.timeRemaining)).Append('\n');

            if (r.bonus == BonusState.Delivered) sb.Append("Sphere delivered");
            else if (r.bonus == BonusState.Lost) sb.Append("Sphere lost: ").Append(Ascii(run.Bonus.LostReason ?? "out of bounds"));
            else sb.Append("Sphere not delivered");
            sb.Append('\n');

            if (run.ExternallyOwned)
            {
                // TNC-INTEG-003 (TEMP copy): the money is real now and is paid once by the run's resolve; the chest's
                // DEMO line and its display-only power-up name are not shown here.
                decimal mult = run.ruleset != null ? run.ruleset.BonusMultiplierDecimal : 2m;
                sb.Append(r.bonusEarned
                    ? "Race bonus earned: " + mult.ToString("0.##", CultureInfo.InvariantCulture) + "x minigame payout (paid at resolve)"
                    : "No race bonus");
            }
            else if (!string.IsNullOrEmpty(run.RewardText)) sb.Append(Ascii(run.RewardText));
            else if (run.LastResultGranted)
            {
                decimal mult = run.ruleset != null ? run.ruleset.BonusMultiplierDecimal : 2m;
                sb.Append("Bonus earned: ").Append(mult.ToString("0.##", CultureInfo.InvariantCulture)).Append("x level cash (")
                  .Append(r.bonusCash.ToString(CultureInfo.InvariantCulture)).Append(") + one power-up (DEMO - not saved)");
            }
            else sb.Append("No bonus reward");
            sb.Append('\n');

            sb.Append("Door pattern seed: ").Append(r.doorSeed.ToString(CultureInfo.InvariantCulture)).Append('\n');

            if (r.completed)
            {
                string desc = run.Emote != null ? run.Emote.Description : null;
                sb.Append("Victory emote: ").Append(string.IsNullOrEmpty(desc) ? "not available (HUD result only)" : Ascii(desc)).Append('\n');
            }

            if (!run.ExternallyOwned) sb.Append("Demo course: no debt, shop or saved payout is involved.");
            return sb.ToString().TrimEnd('\n');
        }

        void UpdateLegend()
        {
            if (!legendBuilt || legendNext != run.nextStationKey || legendPrev != run.previousStationKey
                || legendRestart != run.fullRestartKey || legendToggle != legendKey)
            {
                legendBuilt = true;
                legendNext = run.nextStationKey; legendPrev = run.previousStationKey;
                legendRestart = run.fullRestartKey; legendToggle = legendKey;
                legendText = BuildLegend();
            }
            // TNC-INTEG-003: the legend lists dev keys (stations, full restart) that are off when externally owned.
            Apply(legendBox, legendLabel, legendText, legendVisible && !run.ExternallyOwned);
        }

        /// <summary>TNC-INTEG-003: QA accessors read empty / hidden while the external owner keeps the course dormant.</summary>
        void ClearQaText()
        {
            TimerText = ObjectiveText = CenterText = ToastText = BonusText = PromptText = ResultTitle = ResultBody = "";
            ResultVisible = TimerVisible = CenterVisible = PracticeVisible = false;
        }

        string BuildLegend()
        {
            return "KEYS  (" + KeyName(legendKey) + " hides / shows this)\n"
                 + "Move: WASD / left stick\n"
                 + "Jump: Space / A\n"
                 + "Sprint: Left Shift / L3\n"
                 + "Crouch-slide: C or Left Ctrl / B\n"
                 + "View: V / R3\n"
                 + "Interact: E / X\n"
                 + "Reset to checkpoint: R / D-pad down\n"
                 + "Full restart: " + KeyName(run.fullRestartKey) + " / D-pad up\n"
                 + "Stations: " + KeyName(run.nextStationKey) + " and " + KeyName(run.previousStationKey) + " / D-pad right and left\n"
                 + "Legend: " + KeyName(legendKey) + "\n"
                 + "Pause: Esc / Start";
        }

        // ---- UI construction -----------------------------------------------------------------------
        bool EnsureLayer()
        {
            if (layer != null && layer.panel != null) return true;
            // The UIDocument root must already be attached to a panel, else the layer would be rebuilt every frame.
            if (hud == null || hud.rootVisualElement == null || hud.rootVisualElement.panel == null) return false;

            if (layer != null && layer.parent != null) layer.RemoveFromHierarchy();
            hidden.Clear();

            layer = new VisualElement { name = "course-layer", pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.right = 0; layer.style.top = 0; layer.style.bottom = 0;

            timerBox = Box("course-timer-box", out timerLabel, "course-timer", 60, FontStyle.Bold, TextAnchor.MiddleCenter);
            Centered(timerBox, 360, 14f, false);

            objectiveBox = Box("course-objective-box", out objectiveLabel, "course-objective", 26, FontStyle.Normal, TextAnchor.MiddleCenter);
            Centered(objectiveBox, 1100, 100f, false);

            centerBox = Box("course-center-box", out centerLabel, "course-center", 120, FontStyle.Bold, TextAnchor.MiddleCenter);
            Centered(centerBox, 900, 30f, true);

            practiceBox = Box("course-practice-box", out practiceLabel, "course-practice", 24, FontStyle.Bold, TextAnchor.MiddleLeft);
            practiceLabel.style.color = Amber;
            practiceBox.style.left = 28; practiceBox.style.top = practiceBadgeTop;

            bonusBox = Box("course-bonus-box", out bonusLabel, "course-bonus", 24, FontStyle.Bold, TextAnchor.MiddleRight);
            bonusBox.style.right = 28; bonusBox.style.top = 24;

            toastBox = Box("course-toast-box", out toastLabel, "course-toast", 30, FontStyle.Bold, TextAnchor.MiddleCenter);
            toastBox.style.left = new Length(50f, LengthUnit.Percent);
            toastBox.style.width = 1100; toastBox.style.marginLeft = -550; toastBox.style.bottom = 200;

            promptBox = Box("course-prompt-box", out promptLabel, "course-prompt", 28, FontStyle.Normal, TextAnchor.MiddleCenter);
            promptBox.style.left = new Length(50f, LengthUnit.Percent);
            promptBox.style.width = 900; promptBox.style.marginLeft = -450; promptBox.style.bottom = 120;

            resultBox = Box("course-result", out resultTitleLabel, "course-result-title", 64, FontStyle.Bold, TextAnchor.MiddleCenter);
            resultBodyLabel = AddLabel(resultBox, "course-result-body", 28, FontStyle.Normal, TextAnchor.UpperLeft);
            resultBodyLabel.style.marginTop = 16;
            resultHintLabel = AddLabel(resultBox, "course-result-hint", 24, FontStyle.Normal, TextAnchor.MiddleCenter);
            resultHintLabel.style.marginTop = 20;
            resultHintLabel.style.color = new Color(0.85f, 0.9f, 1f);
            resultBox.style.paddingLeft = 32; resultBox.style.paddingRight = 32; resultBox.style.paddingTop = 20; resultBox.style.paddingBottom = 20;
            Centered(resultBox, 1000, 16f, true);
            resultBox.style.backgroundColor = new Color(0f, 0f, 0f, 0.8f);

            legendBox = Box("course-legend", out legendLabel, "course-legend-text", 22, FontStyle.Normal, TextAnchor.UpperLeft);
            legendBox.style.left = 28; legendBox.style.top = legendTop; legendBox.style.width = 560;

            layer.Add(timerBox); layer.Add(objectiveBox); layer.Add(centerBox); layer.Add(practiceBox); layer.Add(bonusBox);
            layer.Add(toastBox); layer.Add(promptBox); layer.Add(resultBox); layer.Add(legendBox);
            hud.rootVisualElement.Add(layer);

            // Force the first frame to rewrite every cache against the new elements.
            timerTenths = dwellTenths = -1;
            resultKeyRuns = -1;
            return true;
        }

        void HideExistingElements()
        {
            if (hideElementNames == null || hud == null || hud.rootVisualElement == null) return;
            var root = hud.rootVisualElement;
            for (int i = 0; i < hideElementNames.Length; i++)
            {
                string n = hideElementNames[i];
                if (string.IsNullOrEmpty(n)) continue;
                VisualElement el;
                if (!hidden.TryGetValue(n, out el) || (el != null && el.panel == null))
                {
                    el = root.Q(n);   // null when the name does not exist: remembered so we do not search every frame
                    hidden[n] = el;
                }
                if (el != null) el.style.display = DisplayStyle.None;
            }
        }

        static VisualElement Box(string boxName, out Label label, string labelName, int fontSize, FontStyle style, TextAnchor anchor)
        {
            var b = new VisualElement { name = boxName, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.paddingLeft = 16; b.style.paddingRight = 16; b.style.paddingTop = 6; b.style.paddingBottom = 6;
            b.style.borderTopLeftRadius = 8; b.style.borderTopRightRadius = 8;
            b.style.borderBottomLeftRadius = 8; b.style.borderBottomRightRadius = 8;
            b.style.backgroundColor = PanelBg;
            b.style.display = DisplayStyle.None;
            label = AddLabel(b, labelName, fontSize, style, anchor);
            return b;
        }

        static Label AddLabel(VisualElement parent, string name, int fontSize, FontStyle style, TextAnchor anchor)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = fontSize;
            l.style.unityFontStyleAndWeight = style;
            l.style.unityTextAlign = anchor;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = White;
            parent.Add(l);
            return l;
        }

        /// <summary>Horizontally centred box. <paramref name="top"/> is pixels, or percent of the screen height when percent is true.</summary>
        static void Centered(VisualElement box, float width, float top, bool percent)
        {
            box.style.left = new Length(50f, LengthUnit.Percent);
            box.style.width = width;
            box.style.marginLeft = -width * 0.5f;
            box.style.top = percent ? new Length(top, LengthUnit.Percent) : new Length(top, LengthUnit.Pixel);
        }

        // ---- Helpers -------------------------------------------------------------------------------
        static void Apply(VisualElement box, Label label, string text, bool visible)
        {
            if (visible) SetText(label, text);
            Show(box, visible);
        }

        static void SetText(Label label, string text)
        {
            if (label.text != text) label.text = text;
        }

        static void Show(VisualElement el, bool visible)
        {
            el.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Round up to tenths so a clock never shows 0.0 before it is really at 0.</summary>
        static int Tenths(float seconds)
        {
            if (seconds <= 0f) return 0;
            return Mathf.CeilToInt(seconds * 10f - 0.001f);
        }

        static string Clock(float seconds)
        {
            int t = seconds <= 0f ? 0 : Mathf.RoundToInt(seconds * 10f);
            return (t / 600) + ":" + ((t / 10) % 60).ToString("00", CultureInfo.InvariantCulture) + "." + (t % 10);
        }

        static string KeyName(Key k)
        {
            switch (k)
            {
                case Key.RightBracket: return "]";
                case Key.LeftBracket: return "[";
                default: return k.ToString();
            }
        }

        /// <summary>Texts from other pieces are not under this file's control; replace anything outside printable ASCII.</summary>
        static string Ascii(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            bool clean = true;
            for (int i = 0; i < s.Length; i++)
                if (s[i] > 126 || (s[i] < 32 && s[i] != '\n')) { clean = false; break; }
            if (clean) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                sb.Append(c > 126 || (c < 32 && c != '\n') ? '?' : c);
            }
            return sb.ToString();
        }
    }
}
