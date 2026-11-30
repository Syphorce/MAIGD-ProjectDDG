
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.UIElements;
using Image = UnityEngine.UI.Image;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 REF-10 / Workstream F — the game-show HUD layout (GameShow style only; created by <see cref="TncStyleMode"/>).
    /// Three dominant groups in dark, bordered panels: TOP-LEFT current objective (+ progress), TOP-CENTRE one authoritative timer,
    /// TOP-RIGHT competition status (qualified / alive, finishing position) and carried cash; plus ONE prioritised threat line under the
    /// timer (collapse warning first). It never computes rules: every value is read from the authoritative sources (LoopHudView's own
    /// labels for objective / time / cash, Level02Controller for qualification and collapse deadlines, the Director for the field).
    /// Duplicates are hidden: LoopHudView "objective-panel" + "money-panel", the in-world CASH/DEBT display, and the contestant HUD's
    /// count/pot/level strips (its announcement banner, feed and transition cards stay).
    /// </summary>
    public class TncGameShowHud : MonoBehaviour
    {
        ContestantDirector director;
        UnityEngine.UI.Text objTitle, objBody, timer, threat, compTop, compCash;
        Image threatBg;
        float next, nextTint;
        UIDocument loopDoc;
        static readonly Color Panel = new Color(0.071f, 0.071f, 0.125f, 0.88f); // #121220 at ~88 % (style guide §HUD)
        /// <summary>True while a game-show HUD is enabled: the older contestant HUD keeps its timer/count strips hidden (QA P07 F01).</summary>
        public static bool Active { get; private set; }
        void OnEnable() { Active = true; }
        void OnDisable() { Active = false; }
        static readonly Color Yellow = new Color(1f, 0.82f, 0.23f), Cyan = new Color(0f, 0.835f, 0.96f), Red = new Color(0.92f, 0.2f, 0.27f);

        public static TncGameShowHud Ensure()
        {
            var e = FindFirstObjectByType<TncGameShowHud>();
            if (e != null) return e;
            var go = new GameObject("TNC GameShow HUD (NPC-007)", typeof(RectTransform));
            return go.AddComponent<TncGameShowHud>();
        }

        void Awake()
        {
            canvas = gameObject.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 40;
            var sc = gameObject.AddComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var left = Box("Objective", new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(430f, 104f), Yellow);
            objTitle = Txt(left, "Title", font, 24, FontStyle.Bold, Color.white, new Vector2(16f, -10f), new Vector2(400f, 30f), TextAnchor.UpperLeft);
            objTitle.resizeTextMinSize = 10; // long minigame titles shrink to one line instead of being cut (visual eval H-05)
            objBody = Txt(left, "Body", font, 30, FontStyle.Bold, Yellow, new Vector2(16f, -42f), new Vector2(400f, 56f), TextAnchor.UpperLeft);
            var mid = Box("Timer", new Vector2(0.5f, 1f), new Vector2(-130f, -20f), new Vector2(260f, 78f), Yellow);
            timer = Txt(mid, "Time", font, 48, FontStyle.Bold, Color.white, new Vector2(0f, -8f), new Vector2(260f, 64f), TextAnchor.MiddleCenter);
            var th = Box("Threat", new Vector2(0.5f, 1f), new Vector2(-300f, -106f), new Vector2(600f, 44f), Red);
            threatBg = th.GetComponent<Image>();
            threat = Txt(th, "ThreatText", font, 24, FontStyle.Bold, Color.white, new Vector2(0f, -4f), new Vector2(600f, 38f), TextAnchor.MiddleCenter);
            var right = Box("Competition", new Vector2(1f, 1f), new Vector2(-454f, -20f), new Vector2(430f, 104f), Cyan);
            compTop = Txt(right, "Status", font, 26, FontStyle.Bold, Color.white, new Vector2(16f, -10f), new Vector2(400f, 36f), TextAnchor.UpperRight);
            compCash = Txt(right, "Cash", font, 36, FontStyle.Bold, Yellow, new Vector2(16f, -48f), new Vector2(400f, 50f), TextAnchor.UpperRight);
        }

        RectTransform Box(string n, Vector2 anchor, Vector2 pos, Vector2 size, Color border)
        {
            // dark translucent fill + a thin coloured frame of four edge strips (REF-10 look). The fill is never laid over a solid
            // border-coloured image (the first build did that, so the translucent dark read as olive/teal — QA P07 F12).
            var go = new GameObject(n, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(transform, false);
            var rt = (RectTransform)go.transform; rt.anchorMin = rt.anchorMax = anchor; rt.pivot = new Vector2(0f, 1f); rt.anchoredPosition = pos; rt.sizeDelta = size;
            var fill = go.GetComponent<Image>(); fill.color = Panel; fill.raycastTarget = false;
            const float B = 3f;
            Edge(go.transform, "Edge T", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -B), Vector2.zero, border);
            Edge(go.transform, "Edge B", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, B), border);
            Edge(go.transform, "Edge L", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(B, 0f), border);
            Edge(go.transform, "Edge R", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-B, 0f), Vector2.zero, border);
            return rt;
        }

        static void Edge(Transform parent, string n, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color c)
        {
            var e = new GameObject(n, typeof(RectTransform), typeof(Image));
            e.transform.SetParent(parent, false);
            var r = (RectTransform)e.transform; r.anchorMin = aMin; r.anchorMax = aMax; r.offsetMin = oMin; r.offsetMax = oMax;
            var i = e.GetComponent<Image>(); i.color = c; i.raycastTarget = false;
        }

        static UnityEngine.UI.Text Txt(RectTransform parent, string n, Font f, int size, FontStyle st, Color c, Vector2 pos, Vector2 sz, TextAnchor a)
        {
            var go = new GameObject(n, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform; rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f); rt.anchoredPosition = pos; rt.sizeDelta = sz;
            var t = go.AddComponent<UnityEngine.UI.Text>(); t.font = f; t.fontSize = size; t.fontStyle = st; t.color = c; t.alignment = a;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate; t.raycastTarget = false;
            t.resizeTextForBestFit = true; t.resizeTextMinSize = 14; t.resizeTextMaxSize = size; // long values shrink instead of being cut off
            var sh = go.AddComponent<Shadow>(); sh.effectColor = new Color(0f, 0f, 0f, 0.7f);
            return t;
        }

        string LoopLabel(string name)
        {
            if (loopDoc == null) { var lh = FindFirstObjectByType<LoopHudView>(); if (lh != null) loopDoc = lh.GetComponent<UIDocument>(); }
            var l = loopDoc != null && loopDoc.rootVisualElement != null ? loopDoc.rootVisualElement.Q<Label>(name) : null;
            return l != null ? l.text : "";
        }

        void HideDuplicates()
        {
            if (loopDoc != null && loopDoc.rootVisualElement != null)
                foreach (var n in new[] { "objective-panel", "money-panel" })
                { var v = loopDoc.rootVisualElement.Q(n); if (v != null) v.style.opacity = 0f; } // opacity keeps LoopHudView's own show/hide logic intact
            if (loopDoc != null && loopDoc.rootVisualElement != null)
                // CP1r1 (visual eval CAND2 §HUD): the player's HP block (top-left) and the tactical-map compass (top-right) sat under the
                // game-show panels. They are kept (player features) and only shifted below them; translate leaves LoopHudView's layout alone.
                foreach (var n in new[] { "top-left", "map-root" })
                { var v = loopDoc.rootVisualElement.Q(n); if (v != null) v.style.translate = new Translate(0f, 126f); }
            foreach (var w in FindObjectsByType<WorldMoneyDisplay>(FindObjectsSortMode.None)) if (w.gameObject.activeSelf) w.gameObject.SetActive(false);
            var ch = GameObject.Find("NPC001_ContestantHUD");
            if (ch != null) foreach (var n in new[] { "Contestants", "Level" }) { var t = ch.transform.Find(n); if (t != null && t.gameObject.activeSelf) t.gameObject.SetActive(false); }
        }

        Canvas canvas;

        /// <summary>
        /// TNC-FINAL-001 A04: the game-show HUD is gameplay presentation. It shows only while the human is playing (race intro, race,
        /// Treasure Dig, the race result, the Final Gauntlet); it is hidden on the title, in the shop and on the victory / defeat /
        /// results screens (it used to stay on top of them, e.g. "LOW HEALTH 0" over YOU DIED). Unknown context = legacy (shown).
        /// </summary>
        public const string FinaleCountdownTitle = "FINAL GAUNTLET";
        public const string FinaleCountdownBody = "GET READY · SURVIVE UNTIL THE TIMER ENDS"; // RC5 D-UI3-03: the HUD font has no em dash

        /// <summary>A04 D-UI-01: the Final Gauntlet has begun (intro countdown) but is not live yet.</summary>
        public static bool FinaleCountdown(RunStateMachine run) => run != null && run.InFinale && run.State != RunState.Wave;

        public static bool ShownIn(PlayerContext c) =>
            c == PlayerContext.Unknown || c == PlayerContext.Intro || c == PlayerContext.Race || c == PlayerContext.TreasureDig ||
            c == PlayerContext.RaceComplete || c == PlayerContext.FinalGauntlet;

        PlayerContext seenCtx;
        void LateUpdate()
        {
            if (TncPlayerContext.Current != seenCtx) { seenCtx = TncPlayerContext.Current; next = 0f; Update(); } // A04: refresh this frame on a context change
            bool on = ShownIn(TncPlayerContext.Current);
            if (canvas != null && canvas.enabled != on) canvas.enabled = on;
        }

        void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.1f;
            if (director == null) director = FindFirstObjectByType<ContestantDirector>();
            HideDuplicates();
            if (director == null) return;
            if (Time.unscaledTime >= nextTint && director.human != null)
            {
                // the human's visible body is (re)built by its rig after the Director's setup: keep its uniform teal (REF-04/06)
                nextTint = Time.unscaledTime + 1f;
                TncUniformTint.Apply(director.human.gameObject, TncUniformTint.HumanTeal);
                if (director.humanRig != null) TncUniformTint.Apply(director.humanRig.gameObject, TncUniformTint.HumanTeal);
            }
            var lv = director.Level02;
            bool a7 = TncA7Show.Active;
            // TNC-A7: the course texts also cover the race intro (no stale "Survival" objective from the course's level asset)
            bool course = lv != null && lv.Free && (lv.IsLive || a7 && lv.IsCurrentLevel && director.run != null && director.run.State == RunState.Intro)
                          && !(director.run != null && director.run.InFinale); // A04: the Final Gauntlet never shows Race 3's header (before-evidence f_01411)
            string oTitle = LoopLabel("objective-title"), oText = LoopLabel("objective-text"), oProg = LoopLabel("objective-progress-text");
            string time = LoopLabel("objective-time");
            string thr = "";
            if (course)
            {
                // A04: at a race intro the course may still hold the previous attempt's qualification: never show "QUALIFIED" then
                bool q = lv.HumanQualified && lv.IsLive && TncPlayerContext.Current != PlayerContext.Intro;
                if (a7)
                {
                    // TNC-FINAL-001 A04 (VIS-05): a qualified, digging human sees the dig as their current activity, not the race title
                    bool digging = q && lv.Dig != null && lv.Dig.IsOpen;
                    objTitle.text = digging ? (director.CurrentStage != null ? $"TREASURE DIG · RACE {director.CurrentStage.number} OF {director.StageTotal}" : "TREASURE DIG")
                        : director.CurrentStage != null ? $"RACE {director.CurrentStage.number} OF {director.StageTotal} · {director.CurrentStage.Title}" : "RACE";
                    objBody.text = q ? (lv.Dig != null && lv.Dig.IsOpen ? "QUALIFIED — DIG FOR TREASURE!" : "QUALIFIED — YOU ARE SAFE")
                        : lv.Pursuit ? "RACE TO THE FINISH BEFORE THE FLOOR COLLAPSES" : "RACE TO THE FINISH — TOP FINISHERS QUALIFY";
                }
                else
                {
                objTitle.text = director.CurrentStage != null ? $"STAGE {director.CurrentStage.number} · {(lv.Pursuit ? "ESCAPE THE COLLAPSE" : "RACE")}" : "RACE";
                objBody.text = q ? (lv.Dig != null && lv.Dig.IsOpen ? "QUALIFIED — DIG FOR TREASURE!" : "QUALIFIED — YOU ARE SAFE") : "REACH THE FINISH";
                }
                float rem = lv.StageRemaining;
                timer.text = $"{(int)rem / 60:00}:{(int)rem % 60:00}";
                int pos = 0; if (q && lv.Qualification.TryGet(Level02Controller.HumanId, out var e)) pos = e.position;
                compTop.text = q ? $"QUALIFIED #{pos}  ·  {lv.QualifiedCount} IN" : a7 ? $"ALIVE {director.LivingContestants} / {director.AttemptPopulation}  ·  QUALIFIED {lv.QualifiedCount}" : $"QUALIFIED {lv.QualifiedCount}  ·  RACING {lv.RacingCount}";
                if (!q && lv.Pursuit && director.human != null)
                {
                    float left = lv.DeadlineAt(director.human.transform.position) - lv.LevelSeconds;
                    if (left < lv.ActiveWarningSeconds + 2.5f && left > 0f) thr = $"⚠ FLOOR COLLAPSES IN {Mathf.CeilToInt(left)} — MOVE ON!";
                }
            }
            else if (FinaleCountdown(director.run))
            {
                // A04 D-UI-01 (RC4): during the Final Gauntlet countdown the loop HUD's objective panel still holds Race 3's last
                // status (it refreshes only once the finale is live), so this header must not mirror it.
                objTitle.text = FinaleCountdownTitle;
                objBody.text = FinaleCountdownBody;
                timer.text = "--:--";
                compTop.text = $"ALIVE {director.LivingContestants} / {director.AttemptPopulation}";
            }
            else
            {
                objTitle.text = string.IsNullOrEmpty(oTitle) ? "OBJECTIVE" : oTitle.ToUpperInvariant();
                // the timer panel already shows the time: the body states the objective, and progress only when it is not a time
                // readout (visual eval H-03: Stage 3 showed "10.6" and "9.4 / 20.0 s survived" — the same quantity twice)
                bool timeLike = !string.IsNullOrEmpty(oProg) && (oProg.Contains(" s ") || oProg.EndsWith(" s") || oProg.Contains("survived"));
                objBody.text = string.IsNullOrEmpty(oProg) || timeLike ? oText : oProg;
                timer.text = string.IsNullOrEmpty(time) ? "--:--" : time;
                compTop.text = $"ALIVE {director.LivingContestants} / {director.AttemptPopulation}";
            }
            string cash = LoopLabel("cash-value");
            compCash.text = string.IsNullOrEmpty(cash) ? "" : cash;
            if (director.humanHealth != null && !course && director.humanHealth.Current <= director.humanHealth.Max * 0.3f && string.IsNullOrEmpty(thr)) thr = $"⚠ LOW HEALTH {director.humanHealth.Current}";
            threat.text = thr;
            threatBg.gameObject.SetActive(!string.IsNullOrEmpty(thr));
            if (threatBg.gameObject.activeSelf) threatBg.color = new Color(0.45f, 0.04f, 0.08f, 0.6f + 0.3f * Mathf.PingPong(Time.unscaledTime * 2f, 1f));
        }
    }
}
