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

        public bool IsOpen => current != null;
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
            run.StateChanged += OnState;
            run.RunStarted += OnRunStarted;
        }

        void OnDestroy()
        {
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
            if (!run.HoldForPresentation()) return;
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
            var cold = p.beat.face == HostFace.Private;
            box.style.borderTopColor = cold ? new Color(0.45f, 0.62f, 0.78f, 0.8f) : new Color(0.79f, 0.64f, 0.29f, 0.8f);
            overlay.style.backgroundColor = cold ? new Color(0.02f, 0.03f, 0.06f, 0.72f) : new Color(0.06f, 0.03f, 0.02f, 0.55f);
            skip.style.display = skippable ? DisplayStyle.Flex : DisplayStyle.None;
            audioSource.PlayOneShot(Cue(p.beat.face));
            Debug.Log($"[Narrative] {p.beat.id} shown ({p.beat.trigger}, {p.beat.reviewStatus}, {(skippable ? "seen before: skippable" : "first view: not skippable")})");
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
            run.ReleasePresentation();
            if (!sameState) return;
            if (p.title) { if (view.IsTitleOpen) view.ShowTitle(); } // re-arms the Title and puts focus back on START RUN
            else if (focusBefore is VisualElement fe && fe.panel != null && fe.enabledInHierarchy) fe.Focus();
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
                .Replace("{banked}", LoopHudView.Money(s?.Stats.CashBanked ?? 0));
        }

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
