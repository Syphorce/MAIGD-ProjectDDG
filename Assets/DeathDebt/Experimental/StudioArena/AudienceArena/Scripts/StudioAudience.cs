using UnityEngine;
using UnityEngine.InputSystem;
using DeathDebt.Experimental.CourseKit;

namespace DeathDebt.Experimental.StudioArena.Audience
{
    /// <summary>
    /// EXPERIMENTAL (TNC-F06F07 audience candidate). Presentation-only owner of the seated studio audience.
    ///
    ///   show beat (read from StudioShowDirector.CurrentPhase, edge-detected) ---+
    ///   course injury (CourseActor.Impacted, the course's own damage decision) -+--> pick spectators, delays --> StudioSpectator.Queue
    ///
    ///   Presentation, Host welcome starts  -> light cheer from part of the crowd
    ///   Handoff (contestant steps up)       -> short welcoming cheer from everyone
    ///   Gameplay, meaningful hit (damage>0) -> brief restrained reaction from some, with a cooldown
    ///   ResultHold (director took a result)-> no more injury reactions (results take precedence)
    ///   ResultPresentation (studio cut)     -> win: strong cheer / time up or defeat: restrained head shake (same beat as the Host)
    ///   back to Presentation (replay)       -> cancel everything, seated rest pose
    ///
    /// It never calculates or writes results, Health, rules, cameras, input or the HUD. It does not subscribe to CourseRun.ResultPosted:
    /// results come only from the director's own one-per-run decision (its phases ResultHold/ResultPresentation and LastResult), so a re-enabled director or
    /// audience cannot produce a second result reaction. The only subscription is CourseActor.Impacted, added once in OnEnable and removed
    /// in OnDisable.
    /// </summary>
    [DefaultExecutionOrder(5100)]   // after StudioShowDirector (5000): phase changes are seen in the same frame
    [DisallowMultipleComponent]
    public sealed class StudioAudience : MonoBehaviour
    {
        public enum Reaction { None, Intro, Welcome, Injury, Win, Lose }

        [Header("Sources (read only)")]
        public StudioShowDirector director;
        [Tooltip("The contestant's CourseActor (Player). Only its Impacted event is used, for injury reactions.")]
        public CourseActor contestant;

        [Header("Crowd size (comparison switches)")]
        [Tooltip("Master switch. Off = every spectator GameObject inactive (no rendering, no animation).")]
        public bool audienceOn = true;
        [Tooltip("How many spectators (from the top of the list) are active. Lower it to compare cost.")]
        [Range(0, 40)] public int activeSpectators = 16;
        [Tooltip("Key that toggles the audience on/off in Play Mode for a quick comparison. None = no key.")]
        public Key toggleKey = Key.O;
        public StudioSpectator[] spectators = new StudioSpectator[0];

        [Header("Rendering cost (applied when Play starts)")]
        [Tooltip("Spectators cast shadows. Off is cheaper (each shadow-casting light renders them again).")]
        public bool spectatorShadows = false;
        [Tooltip("CullUpdateTransforms: off-screen spectators keep their animation clock running but skip bone updates (no frozen pose when they come back into view). AlwaysAnimate: always update.")]
        public AnimatorCullingMode animatorCulling = AnimatorCullingMode.CullUpdateTransforms;

        [Header("Animator states (in Audience_Spectator.controller)")]
        public string restState = "Sit_Idle";
        [Tooltip("Second rest loop used by some spectators so the bank does not all do the same thing.")]
        public string restAltState = "Sit_Talk";
        [Range(0f, 1f)] public float restAltFraction = 0.3f;
        public string introState = "Cheer_Low";
        public string welcomeState = "Cheer_Medium";
        public string winState = "Cheer_High";
        [Tooltip("Some spectators use this for the win instead, so the bank is not uniform.")]
        public string winAltState = "Cheer_Medium";
        [Range(0f, 1f)] public float winAltFraction = 0.35f;
        [Tooltip("Brief reaction to a meaningful hit. Empty = no visual injury reaction.")]
        public string injuryState = "React_Injury";
        [Tooltip("Restrained reaction to time up or defeat.")]
        public string loseState = "React_Lose";

        [Header("Timing and spread")]
        [Tooltip("Each spectator starts a reaction after a random delay in this range (s).")]
        public Vector2 reactionDelay = new Vector2(0.05f, 0.45f);
        public float introSeconds = 2.0f;
        [Range(0f, 1f)] public float introFraction = 0.5f;
        public float welcomeSeconds = 2.5f;
        public float winSeconds = 6.5f;
        public float loseSeconds = 3.5f;
        public float injurySeconds = 1.4f;
        [Tooltip("Share of the active crowd that reacts to one hit.")]
        [Range(0f, 1f)] public float injuryFraction = 0.4f;
        [Tooltip("Minimum time between two injury reactions (s). Hits inside it are counted but not shown.")]
        public float injuryCooldown = 4f;
        [Tooltip("Blend into and out of reactions (s).")]
        public float blendSeconds = 0.35f;

        [Header("Standing celebration on a win (PT-10) - TEMP")]
        [Tooltip("On a win, some spectators stand up, cheer standing (arms layered over standing legs) and sit back down; the others do " +
                 "the seated cheer. Off = seated cheers only (pre-PT-10).")]
        public bool standOnWin = true;
        [Tooltip("Share of the active spectators that stand (0-1).")]
        [Range(0f, 1f)] public float standFraction = 0.6f;
        [Tooltip("Seconds from standing up to being seated again (includes the 1.0 s stand-up and the 1.3 s sit-down clips).")]
        public float standSeconds = 6.5f;
        [Tooltip("Random seed for who reacts and their delays (same seed = same spread every run).")]
        public int seed = 1806;

        [Header("Optional crowd sound (one emitter; leave empty = visual only)")]
        public AudioSource crowdSource;
        public AudioClip welcomeClip, winClip, loseClip, injuryClip;
        [Range(0f, 1f)] public float crowdVolume = 0.5f;

        [Header("Live status (Play Mode; display only, written by this component)")]
        [Tooltip("Refreshed 4x per second in Play Mode: subscriptions (expect 1 while enabled), active spectators, last reaction and counters. Editing it has no effect.")]
        [SerializeField, TextArea(2, 4)] string liveStatus = "";

        // ---- read-only counters (QA and troubleshooting) ----
        public Reaction LastReaction { get; private set; } = Reaction.None;
        public int Intros { get; private set; }
        public int Welcomes { get; private set; }
        public int Wins { get; private set; }
        public int Losses { get; private set; }
        public int Injuries { get; private set; }
        public int InjuriesSuppressed { get; private set; }
        public int Resets { get; private set; }
        public int Subscriptions { get; private set; }   // CourseActor.Impacted handlers currently added by this component (0 or 1)
        public int ActiveCount { get; private set; }

        StudioShowDirector.Phase _lastPhase;
        bool _havePhase, _subscribed, _introDone, _resultShown, _resultTaken;
        float _injuryReadyAt;
        int _appliedCount = -1; bool _appliedOn;
        System.Random _rng;

        void OnEnable()
        {
            _rng = new System.Random(seed);
            if (contestant != null && !_subscribed) { contestant.Impacted += OnImpacted; _subscribed = true; Subscriptions++; }
            // Join the show where it is, without reacting retroactively to the current beat.
            _havePhase = director != null;
            if (_havePhase) _lastPhase = director.CurrentPhase;
            // Intro still to come only if we are in Presentation and the Host's welcome has not started yet (true at scene start).
            _introDone = director == null || director.CurrentPhase != StudioShowDirector.Phase.Presentation || director.LastHostState == director.introState;
            _resultTaken = director != null && (director.CurrentPhase == StudioShowDirector.Phase.ResultHold || director.CurrentPhase == StudioShowDirector.Phase.ResultPresentation);
            // Joining during ResultPresentation: that result's reaction is not replayed. Joining during ResultHold: it still plays at the cut.
            _resultShown = director != null && director.CurrentPhase == StudioShowDirector.Phase.ResultPresentation;
            ApplyCount(true);
            ApplyRendering();
            ResetAll(false);
        }

        void ApplyRendering()
        {
            foreach (var s in spectators)
            {
                if (s == null) continue;
                if (s.animator != null) { s.animator.cullingMode = animatorCulling; s.animator.applyRootMotion = false; }
                foreach (var r in s.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = spectatorShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        void OnDisable()
        {
            if (contestant != null && _subscribed) { contestant.Impacted -= OnImpacted; _subscribed = false; Subscriptions--; }
            ResetAll(false);
            if (crowdSource != null) crowdSource.Stop();
            RefreshLiveStatus();
        }

        float _nextStatusAt;
        void RefreshLiveStatus()
        {
            _nextStatusAt = Time.unscaledTime + 0.25f;
            liveStatus = "Subscriptions " + Subscriptions + " | active " + ActiveCount + "/" + spectators.Length + (audienceOn ? "" : " (Audience On is off)")
                + " | last " + LastReaction + "\nintro " + Intros + " · welcome " + Welcomes + " · win " + Wins + " · lose " + Losses
                + " · injury " + Injuries + " (suppressed " + InjuriesSuppressed + ") · resets " + Resets;
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (toggleKey != Key.None && kb != null && kb[toggleKey].wasPressedThisFrame) audienceOn = !audienceOn;
            ApplyCount(false);
            if (Time.unscaledTime >= _nextStatusAt) RefreshLiveStatus();
            if (director == null) return;

            var p = director.CurrentPhase;
            if (!_havePhase) { _havePhase = true; _lastPhase = p; }
            if (p != _lastPhase) OnPhase(_lastPhase, p);
            _lastPhase = p;

            // The Host's welcome starts on a timer inside Presentation (after the establishing shot): follow the director's own request.
            if (p == StudioShowDirector.Phase.Presentation && !_introDone && director.LastHostState == director.introState)
            {
                _introDone = true;
                Intros++;
                Perform(Reaction.Intro, introState, null, 0f, introSeconds, introFraction, welcomeClip);
            }
        }

        void OnPhase(StudioShowDirector.Phase from, StudioShowDirector.Phase to)
        {
            switch (to)
            {
                case StudioShowDirector.Phase.Presentation:
                    ResetAll(true);   // replay: cancel pending reactions, seated rest pose (hidden by the director's cut)
                    _introDone = false; _resultShown = false; _resultTaken = false; _injuryReadyAt = 0f;
                    break;
                case StudioShowDirector.Phase.Handoff:
                    Welcomes++;
                    Perform(Reaction.Welcome, welcomeState, null, 0f, welcomeSeconds, 1f, welcomeClip);
                    break;
                case StudioShowDirector.Phase.ResultHold:
                    // The director has taken this run's result: from here on hits no longer cause injury reactions (results win).
                    _resultTaken = true;
                    break;
                case StudioShowDirector.Phase.ResultPresentation:
                    // The crowd reacts when the studio (and the crowd) is on screen — the same beat as the Host's reaction.
                    if (_resultShown) break;   // one result reaction per run
                    _resultShown = true; _resultTaken = true;
                    bool won = director.LastResult.completed;
                    if (won) { Wins++; Perform(Reaction.Win, winState, winAltState, winAltFraction, winSeconds, 1f, winClip, standOnWin ? standFraction : 0f); }
                    else { Losses++; Perform(Reaction.Lose, loseState, null, 0f, loseSeconds, 1f, loseClip); }
                    break;
            }
        }

        void OnImpacted(CourseImpact impact, ImpactDecision d)
        {
            // "Meaningful injury" = the course itself decided the hit costs Health (Medium/Heavy, not ignored, not a re-hit while down).
            if (d.ignored || d.rehit || d.damage <= 0) return;
            if (!isActiveAndEnabled || director == null || director.CurrentPhase != StudioShowDirector.Phase.Gameplay || _resultTaken) { InjuriesSuppressed++; return; }
            if (Time.time < _injuryReadyAt) { InjuriesSuppressed++; return; }
            _injuryReadyAt = Time.time + injuryCooldown;
            Injuries++;
            Perform(Reaction.Injury, injuryState, null, 0f, injurySeconds, injuryFraction, injuryClip);
        }

        /// <summary>PT-10: spectators that stood up for the last win (QA).</summary>
        public int LastStanding { get; private set; }

        void Perform(Reaction r, string state, string altState, float altFraction, float seconds, float fraction, AudioClip clip, float standShare = 0f)
        {
            if (standShare > 0f) LastStanding = 0;
            LastReaction = r;
            if (string.IsNullOrEmpty(state)) return;
            int n = Mathf.Min(ActiveCount, spectators.Length);
            for (int i = 0; i < n; i++)
            {
                var s = spectators[i]; if (s == null) continue;
                if (fraction < 1f && _rng.NextDouble() > fraction) continue;
                string st = (!string.IsNullOrEmpty(altState) && _rng.NextDouble() < altFraction) ? altState : state;
                float delay = Mathf.Lerp(reactionDelay.x, reactionDelay.y, (float)_rng.NextDouble());
                float len = seconds * (0.9f + 0.2f * (float)_rng.NextDouble());
                if (standShare > 0f && _rng.NextDouble() < standShare &&
                    s.QueueStanding(delay, standSeconds * (0.9f + 0.2f * (float)_rng.NextDouble()), blendSeconds)) { LastStanding++; continue; }
                s.Queue(st, delay, len, blendSeconds);
            }
            if (crowdSource != null && clip != null && audienceOn && ActiveCount > 0)
            {
                crowdSource.Stop();   // one cue at a time: a newer beat replaces the older cue, never stacks
                crowdSource.clip = clip; crowdSource.volume = crowdVolume; crowdSource.loop = false;
                crowdSource.Play();
            }
        }

        void ResetAll(bool countReset)
        {
            if (countReset) Resets++;
            if (crowdSource != null && countReset) crowdSource.Stop();
            var rng = new System.Random(seed + 7);
            for (int i = 0; i < spectators.Length; i++)
            {
                var s = spectators[i]; if (s == null) continue;
                bool alt = rng.NextDouble() < restAltFraction;
                if (s.gameObject.activeInHierarchy) s.ResetToRest(alt && !string.IsNullOrEmpty(restAltState) ? restAltState : restState);
            }
        }

        /// <summary>Activates the first <see cref="activeSpectators"/> spectators (all off when <see cref="audienceOn"/> is false).</summary>
        void ApplyCount(bool force)
        {
            int want = audienceOn ? Mathf.Clamp(activeSpectators, 0, spectators.Length) : 0;
            if (!force && want == _appliedCount && audienceOn == _appliedOn) return;
            bool grew = want > _appliedCount;
            _appliedCount = want; _appliedOn = audienceOn; ActiveCount = want;
            for (int i = 0; i < spectators.Length; i++)
                if (spectators[i] != null && spectators[i].gameObject.activeSelf != (i < want)) spectators[i].gameObject.SetActive(i < want);
            if (grew && Application.isPlaying) ResetAll(false);   // newly shown spectators start seated at their own phase
            if (!audienceOn && crowdSource != null) crowdSource.Stop();
        }

        [ContextMenu("Apply crowd size now (Edit Mode)")]
        void ApplyCountInEditor() { ApplyCount(true); }

        // Inspector previews (Play Mode only; right-click the component header). They play the crowd animation only and do not change counters.
        [ContextMenu("Preview (Play Mode): welcome cheer")] void PreviewWelcome() { if (Application.isPlaying) Perform(Reaction.Welcome, welcomeState, null, 0f, welcomeSeconds, 1f, welcomeClip); }
        [ContextMenu("Preview (Play Mode): win cheer")] void PreviewWin() { if (Application.isPlaying) Perform(Reaction.Win, winState, winAltState, winAltFraction, winSeconds, 1f, winClip); }
        [ContextMenu("Preview (Play Mode): injury reaction")] void PreviewInjury() { if (Application.isPlaying) Perform(Reaction.Injury, injuryState, null, 0f, injurySeconds, injuryFraction, injuryClip); }
        [ContextMenu("Preview (Play Mode): time up / defeat reaction")] void PreviewLose() { if (Application.isPlaying) Perform(Reaction.Lose, loseState, null, 0f, loseSeconds, 1f, loseClip); }
        [ContextMenu("Preview (Play Mode): back to seated rest")] void PreviewReset() { if (Application.isPlaying) ResetAll(false); }
    }
}
