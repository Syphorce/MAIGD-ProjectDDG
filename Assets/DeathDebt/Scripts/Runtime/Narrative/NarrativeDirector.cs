using System.Collections.Generic;
using DeathDebt.Core.Run;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// GDD Rev 2 §3.4 narrative beats (NC-F4), minimum staging: a locked view (the game is held), player-advanced text cards
    /// and one procedural audio cue per beat. Beats come from the existing state owners (<see cref="RunStateMachine.StateChanged"/>,
    /// <see cref="RunStateMachine.RunStarted"/>, the Title of <see cref="MetaFlowView"/>) and only present in a safe state
    /// (<see cref="RunStateMachine.HoldForPresentation"/>; never in Wave or the Ending, which has its own view).
    /// <para>Rules: each beat fires once per occurrence; profile-once beats (first launch, first payout, first intermission,
    /// debt $0) persist through the profile's narrative-seen flags, which are written only when the beat was actually shown to
    /// its end (completed or skipped), never when it was queued or interrupted. A beat seen before can be skipped
    /// (Escape / East-B or SKIP); a first view cannot. Any confirm on either device advances (Enter / Space / click / South-A).
    /// The finale-won ending is <see cref="EndingView"/>.</para>
    /// Inactive when the front end is suppressed (regression tests) or no beat set is assigned.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class NarrativeDirector : MonoBehaviour
    {
        public RunStateMachine run;
        public MetaFlowView view;
        public NarrativeBeatSet beats;

        [Header("TNC-INTEG-003 F05: gameplay HUD while a beat is open (TEMP)")]
        [Tooltip("TEMP (TNC-INTEG-003 F05): the gameplay HUD document (the LoopHudView's UIDocument). Empty = taken at Start from the scene's LoopHudView.")]
        public UIDocument gameplayHud;
        [Tooltip("TEMP (TNC-INTEG-003 F05, not HCD-approved): hide the listed gameplay HUD elements while a beat is open and restore exactly their previous visibility when it closes. Off = pre-F05 behaviour (HUD stays, dimmed, under the card).")]
        public bool hideGameplayHudDuringBeats = true;
        [Tooltip("TEMP (TNC-INTEG-003 F05): gameplay HUD element names hidden while a beat is open; names not found are ignored. Health and the Resolve banner stay visible (TEMP default, HCD to confirm). Add the Contract tracker container's name here if it differs.")]
        public string[] hudElementsHiddenDuringBeats = { "objective-panel", "money-panel", "map-root", "intro-panel", "objective-review", "contract-tracker" };

        // Visibility (not display) is used so this never fights LoopHudView / TacticalMapPresenter, which own display.
        readonly VisibilityLatch<VisualElement, StyleEnum<Visibility>> hudLatch = new VisibilityLatch<VisualElement, StyleEnum<Visibility>>();

        /// <summary>QA: the gameplay HUD elements are currently hidden by an open beat.</summary>
        public bool GameplayHudHidden => hudLatch.IsHidden;

        sealed class Pending
        {
            public NarrativeBeatSet.Beat beat;
            public RunState state;
            public bool title;
            public string occurrence;
        }

        readonly List<Pending> queue = new List<Pending>();
        readonly HashSet<string> occurrences = new HashSet<string>();
        Pending current;
        int card;
        float cardShownAt;
        bool skippable;
        Focusable focusBefore;

        VisualElement overlay, box;
        Label speaker, body, hint;
        Button next, skip;
        AudioSource audioSource;
        static AudioClip publicCue, privateCue, narrationCue;

        /// <summary>
        /// TNC-FINAL-001 (opt-in, default null = unchanged): a queued beat opens only while this returns true (checked every Update, before the
        /// presentation hold is requested). TNC-A7 sets it so the RunStart subtitle opens only after the opening ticker has cleared.
        /// </summary>
        public static System.Func<bool> OpenGate;
        /// <summary>
        /// TNC-FINAL-001 (opt-in, default false = unchanged): <see cref="Close"/> releases the run's presentation hold only if THIS director took it.
        /// <c>RunStateMachine.PresentationHeld</c> is a single bool, so without this a beat opened inside someone else's hold (TNC-A7's opening or shop)
        /// dropped that hold when confirmed, starting the countdown under the show camera.
        /// </summary>
        public static bool ReleaseOnlyOwnHold;
        bool tookHold, gateLogged;

        public bool IsOpen => current != null;
        /// <summary>Beats waiting for their state / hold / gate (QA and TNC-A7: the opening waits for the RunStart subtitle).</summary>
        public int QueuedCount => queue.Count;
        public string CurrentBeatId => current != null ? current.beat.id : "";
        public int Card => card;
        public int CardCount => current != null ? current.beat.cards.Count : 0;
        public bool CanSkip => current != null && skippable;
        public bool IsArmed => current != null && Time.unscaledTime - cardShownAt >= beats.cardArmSeconds;
        public string CurrentText => body != null ? body.text : "";
        /// <summary>QA/log: "id:completed", "id:skipped" or "id:interrupted", in order.</summary>
        public List<string> History { get; } = new List<string>();

        void Start()
        {
            if (MetaFlowView.SuppressFrontEnd || beats == null || run == null || view == null) { enabled = false; return; }
            BuildView(GetComponent<UIDocument>().rootVisualElement);
            if (gameplayHud == null)
            {
                var hud = FindFirstObjectByType<LoopHudView>();
                if (hud != null) gameplayHud = hud.GetComponent<UIDocument>();
            }
            run.StateChanged += OnState;
            run.RunStarted += OnRunStarted;
        }

        void OnDisable() => RestoreGameplayHud();

        void OnDestroy()
        {
            RestoreGameplayHud();
            if (run == null) return;
            run.StateChanged -= OnState;
            run.RunStarted -= OnRunStarted;
        }

        bool Seen(string id)
        {
            var p = run.Profile;
            return p != null && p.HasSeen(id);
        }

        void Enqueue(NarrativeTrigger t, RunState state, bool title = false)
        {
            var b = beats.For(t);
            if (b == null) return;
            if (b.oncePerProfile && Seen(b.id)) return;
            var s = run.Session;
            string occ = b.oncePerProfile ? b.id : $"{b.id}|{s?.RunId}|{run.MinigameIndex}|{state}|{run.InFinale}";
            if (!occurrences.Add(occ)) return; // the same occurrence is never presented twice
            queue.Add(new Pending { beat = b, state = state, title = title, occurrence = occ });
        }

        void OnRunStarted() => Enqueue(NarrativeTrigger.RunStart, RunState.Intro);

        void OnState(RunState s)
        {
            if (current != null && s != current.state) Close("interrupted");
            queue.RemoveAll(p => p.state != s); // a beat for a state that has passed is dropped, never shown late
            var session = run.Session;
            if (session == null || !run.IsPathMode) return;
            switch (s)
            {
                case RunState.Resolve:
                    var r = session.LastResolution;
                    if (run.InFinale || r == null) break;
                    if (r.Success && r.Payout > 0) Enqueue(NarrativeTrigger.FirstPayout, s);
                    else if (!r.Success) Enqueue(NarrativeTrigger.ObjectiveFailed, s);
                    break;
                case RunState.Intermission:
                    Enqueue(NarrativeTrigger.FirstIntermission, s);
                    break;
                case RunState.Defeat:
                    if (session.Outcome == RunOutcome.Death) Enqueue(NarrativeTrigger.RunDeath, s);
                    break;
                case RunState.Victory:
                    Enqueue(NarrativeTrigger.NormalVictory, s);
                    if (run.Economy != null && run.Economy.FinalUnlocked && run.Economy.Debt <= 0) Enqueue(NarrativeTrigger.DebtZero, s);
                    if (run.FinaleOffered) Enqueue(NarrativeTrigger.FinaleOffer, s);
                    break;
                case RunState.FinaleResult:
                    Enqueue(NarrativeTrigger.FinaleLost, s);
                    break;
            }
        }

        void Update()
        {
            if (current != null)
            {
                hint.text = IsArmed ? (skippable ? "[Enter / Space / Click] or [A] Continue   [Esc] or [B] Skip" : "[Enter / Space / Click] or [A] Continue") : "";
                return;
            }
            // First launch: the intake, on the Title before the first run (Title is READY in the Menu map).
            if (view.IsTitleOpen && run.State == RunState.Ready && run.Session == null) Enqueue(NarrativeTrigger.FirstLaunch, RunState.Ready, true);
            if (queue.Count == 0) return;
            var p = queue[0];
            if (run.State != p.state || p.title && !view.IsTitleOpen) return;
            if (OpenGate != null && !OpenGate())
            {
                if (!gateLogged) { gateLogged = true; Debug.Log($"[Narrative] {p.beat.id} waiting for the opening gate t={Time.realtimeSinceStartup:0.00}"); }
                return;
            }
            bool heldBefore = run.PresentationHeld;
            if (!run.HoldForPresentation()) return;
            tookHold = !heldBefore;
            gateLogged = false;
            queue.RemoveAt(0);
            Open(p);
        }

        void Open(Pending p)
        {
            current = p;
            card = 0;
            skippable = Seen(p.beat.id);
            focusBefore = overlay.panel?.focusController?.focusedElement;
            overlay.style.display = DisplayStyle.Flex;
            overlay.BringToFront();
            HideGameplayHud();
            var cold = p.beat.face == HostFace.Private;
            box.style.borderTopColor = cold ? new Color(0.45f, 0.62f, 0.78f, 0.8f) : new Color(0.79f, 0.64f, 0.29f, 0.8f);
            overlay.style.backgroundColor = cold ? new Color(0.02f, 0.03f, 0.06f, 0.72f) : new Color(0.06f, 0.03f, 0.02f, 0.55f);
            skip.style.display = skippable ? DisplayStyle.Flex : DisplayStyle.None;
            audioSource.PlayOneShot(Cue(p.beat.face));
            Debug.Log($"[Narrative] t={Time.realtimeSinceStartup:0.00} {p.beat.id} shown ({p.beat.trigger}, {p.beat.reviewStatus}, {(skippable ? "seen before: skippable" : "first view: not skippable")})");
            ShowCard();
        }

        void ShowCard()
        {
            cardShownAt = Time.unscaledTime;
            var c = current.beat.cards[card];
            string who = string.IsNullOrEmpty(c.speaker) ? "" : c.speaker + (current.beat.face == HostFace.Private ? "  (off camera)" : "");
            speaker.text = who;
            speaker.style.display = who.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            body.text = Fill(c.text);
            next.text = card < current.beat.cards.Count - 1 ? "CONTINUE" : "OK";
            hint.text = "";
            next.schedule.Execute(() => { if (current != null) next.Focus(); });
        }

        /// <summary>Confirm (button, Enter / Space / South, or tests): next card, or close. False before the card is armed.</summary>
        public bool Advance()
        {
            if (!IsArmed) return false;
            if (card < current.beat.cards.Count - 1) { card++; ShowCard(); return true; }
            Close("completed");
            return true;
        }

        /// <summary>Skip (Escape / East-B / SKIP): only for a beat seen before; the first view can't be skipped (§3.4).</summary>
        public bool Skip()
        {
            if (!IsArmed || !skippable) return false;
            Close("skipped");
            return true;
        }

        void Close(string outcome)
        {
            var p = current;
            current = null;
            overlay.style.display = DisplayStyle.None;
            RestoreGameplayHud();
            if (next.focusController?.focusedElement == next || skip.focusController?.focusedElement == skip) next.Blur();
            History.Add(p.beat.id + ":" + outcome);
            Debug.Log($"[Narrative] {p.beat.id} {outcome}");
            if (outcome == "interrupted")
            {
                if (p.beat.oncePerProfile) occurrences.Remove(p.occurrence); // not seen: offered again at its next occurrence
            }
            else
            {
                try { run.Profile?.MarkNarrativeSeen(p.beat.id); }
                catch (System.Exception e) { Debug.LogWarning($"[Narrative] seen flag for {p.beat.id} not saved: {e.Message}"); }
            }
            bool sameState = run.State == p.state;
            if (!ReleaseOnlyOwnHold || tookHold) run.ReleasePresentation();   // opt-in: never drop a hold another system (TNC-A7) took
            tookHold = false;
            if (!sameState) return;
            if (p.title) { if (view.IsTitleOpen) view.ShowTitle(); } // re-arms the Title and puts focus back on START RUN
            else if (focusBefore is VisualElement fe && fe.panel != null && fe.enabledInHierarchy) fe.Focus();
        }

        // ---------------- TNC-INTEG-003 F05: gameplay HUD hidden while a beat is open ----------------
        // A beat only opens through run.HoldForPresentation(), which refuses Wave / Ending / Cards, so a card never appears
        // over live hazards or their warnings; hiding the HUD therefore never hides an active gameplay warning.

        void HideGameplayHud()
        {
            if (!hideGameplayHudDuringBeats || gameplayHud == null || hudLatch.IsHidden || hudElementsHiddenDuringBeats == null) return;
            var root = gameplayHud.rootVisualElement;
            if (root == null) return;
            var targets = new List<VisualElement>();
            foreach (var n in hudElementsHiddenDuringBeats)
            {
                if (string.IsNullOrEmpty(n)) continue;
                var e = root.Q(n);
                if (e != null && !targets.Contains(e)) targets.Add(e);
            }
            hudLatch.Hide(targets, e => e.style.visibility, (e, v) => e.style.visibility = v, new StyleEnum<Visibility>(Visibility.Hidden));
        }

        void RestoreGameplayHud()
        {
            hudLatch.Restore((e, v) => { if (e != null) e.style.visibility = v; });
        }

        /// <summary>
        /// Pure bookkeeping for "hide, then restore exactly what was there": <see cref="Hide"/> reads and remembers each target's
        /// current value, then writes the hidden value; <see cref="Restore"/> writes the remembered values back (in reverse, so a
        /// target listed twice ends at its original value) and forgets them. A second Hide while hidden is ignored, so remembered
        /// values are never overwritten by the hidden value. No Unity calls (EditMode-testable).
        /// </summary>
        public sealed class VisibilityLatch<TTarget, TValue>
        {
            readonly List<KeyValuePair<TTarget, TValue>> saved = new List<KeyValuePair<TTarget, TValue>>();

            public bool IsHidden { get; private set; }
            public int Count => saved.Count;

            public void Hide(IEnumerable<TTarget> targets, System.Func<TTarget, TValue> read, System.Action<TTarget, TValue> write, TValue hidden)
            {
                if (IsHidden) return;
                IsHidden = true;
                foreach (var t in targets)
                {
                    saved.Add(new KeyValuePair<TTarget, TValue>(t, read(t)));
                    write(t, hidden);
                }
            }

            public void Restore(System.Action<TTarget, TValue> write)
            {
                if (!IsHidden) return;
                for (int i = saved.Count - 1; i >= 0; i--) write(saved[i].Key, saved[i].Value);
                saved.Clear();
                IsHidden = false;
            }
        }

        string Fill(string text)
        {
            var eco = run.Economy;
            var s = run.Session;
            var r = s?.LastResolution;
            long penaltyHp = r?.HealthPenalty != null ? r.HealthPenalty.Damage : 0;
            return text
                .Replace("{debt}", LoopHudView.Money(eco != null ? eco.Debt : Core.Profile.ProfileData.StartingDebt))
                .Replace("{wallet}", LoopHudView.Money(eco != null ? eco.Wallet : 0))
                .Replace("{carried}", LoopHudView.Money(s != null ? s.CarriedCash : 0))
                .Replace("{payout}", LoopHudView.Money(r?.Payout ?? 0))
                .Replace("{deduction}", LoopHudView.Money(r?.Deduction ?? 0))
                .Replace("{kept}", LoopHudView.Money(r?.CashToCarried ?? 0))
                .Replace("{penaltyCash}", LoopHudView.Money(r?.CashTaken ?? 0))
                .Replace("{penaltyHp}", penaltyHp.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{forfeited}", LoopHudView.Money(s?.Stats.CashForfeited ?? 0))
                .Replace("{banked}", LoopHudView.Money(s?.Stats.CashBanked ?? 0))
                .Replace("{competition}", CompetitionName != null ? CompetitionName() ?? "the Competition" : "the Competition");
        }

        /// <summary>TNC-A7 (opt-in, null in production): the name of tonight's competition for the {competition} token
        /// (the TNC experiment returns the active stage title, e.g. "Escape the Collapse").</summary>
        public static System.Func<string> CompetitionName;

        void BuildView(VisualElement root)
        {
            overlay = new VisualElement { name = "narrative-overlay" }; // pickable: blocks clicks on the screen underneath
            overlay.style.position = Position.Absolute;
            overlay.style.left = overlay.style.top = overlay.style.right = overlay.style.bottom = 0;
            box = new VisualElement { name = "narrative-box", pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.left = Length.Percent(12);
            box.style.right = Length.Percent(12);
            box.style.bottom = Length.Percent(10);
            box.style.paddingLeft = box.style.paddingRight = 28;
            box.style.paddingTop = box.style.paddingBottom = 18;
            box.style.backgroundColor = new Color(0.043f, 0.039f, 0.063f, 0.92f);
            box.style.borderTopWidth = 3;
            speaker = MakeLabel("narrative-speaker", 20, FontStyle.Bold);
            body = MakeLabel("narrative-text", 24, FontStyle.Normal);
            body.style.whiteSpace = WhiteSpace.Normal;
            var footer = new VisualElement { pickingMode = PickingMode.Ignore };
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.justifyContent = Justify.FlexEnd;
            footer.style.alignItems = Align.Center;
            footer.style.marginTop = 12;
            hint = MakeLabel("narrative-hint", 16, FontStyle.Normal);
            hint.style.marginRight = 16;
            skip = new Button(() => Skip()) { name = "narrative-skip", text = "SKIP" };
            skip.AddToClassList("dd-button");
            skip.style.marginRight = 8;
            next = new Button(() => Advance()) { name = "narrative-next", text = "CONTINUE" };
            next.AddToClassList("dd-button");
            next.style.fontSize = 20;
            footer.Add(hint);
            footer.Add(skip);
            footer.Add(next);
            box.Add(speaker);
            box.Add(body);
            box.Add(footer);
            overlay.Add(box);
            overlay.style.display = DisplayStyle.None;
            // Back (Escape / East-B) skips a seen beat and never reaches the screen underneath (e.g. the Title's quit dialog).
            overlay.RegisterCallback<NavigationCancelEvent>(e => { Skip(); e.StopPropagation(); });
            // Keep keyboard/gamepad focus inside the beat (no navigating to buttons hidden under the overlay).
            overlay.RegisterCallback<NavigationMoveEvent>(e =>
            {
                if (skip.resolvedStyle.display == DisplayStyle.Flex) (next.focusController?.focusedElement == next ? (Focusable)skip : next).Focus();
                e.StopPropagation();
                overlay.focusController?.IgnoreEvent(e);
            });
            root.Add(overlay);

            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.ignoreListenerPause = true;
            audioSource.spatialBlend = 0f;
        }

        static Label MakeLabel(string name, int size, FontStyle style)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.unityFontStyleAndWeight = style;
            l.style.color = new Color(0.957f, 0.851f, 0.659f);
            return l;
        }

        // ---------------- one procedural audio cue per beat (original; GDD §3.2.4 minimum) ----------------

        static AudioClip Cue(HostFace face)
        {
            switch (face)
            {
                case HostFace.Public: return publicCue != null ? publicCue : publicCue = Tone("NarrativeCue_Public", new[] { 523.3f, 659.3f }, 0.9f, 0.22f);
                case HostFace.Private: return privateCue != null ? privateCue : privateCue = Tone("NarrativeCue_Private", new[] { 110f, 116.5f }, 1.4f, 0.25f);
                default: return narrationCue != null ? narrationCue : narrationCue = Tone("NarrativeCue_Narration", new[] { 329.6f }, 0.5f, 0.15f);
            }
        }

        static AudioClip Tone(string name, float[] freqs, float seconds, float amp)
        {
            const int rate = 22050;
            int n = (int)(rate * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate, v = 0f;
                for (int k = 0; k < freqs.Length; k++)
                {
                    float start = k * 0.12f;
                    if (t < start) continue;
                    v += Mathf.Sin(2f * Mathf.PI * freqs[k] * t) * Mathf.Exp(-3f * (t - start));
                }
                data[i] = amp * v * Mathf.Clamp01(t / 0.01f) / freqs.Length;
            }
            var clip = AudioClip.Create(name, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
