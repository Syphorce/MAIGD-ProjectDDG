using System.Collections.Generic;
using DeathDebt.Experimental.StudioArena.Audience;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 (HCD Visual Reference Directive): the in-world studio audience along Level 02. It REUSES the F06F07 audience
    /// implementation — <see cref="StudioSpectator"/> on Synty characters with the Audience_Spectator animator (sit idle / talk, cheers,
    /// injury and lose reactions, stand-and-cheer) — and only replaces the show director that triggered it there with Level 02 events
    /// observed from the experiment (presentation only; it never touches gameplay, collision, navigation or targeting):
    /// <list type="bullet">
    /// <item>a module phase starts → a cheer ripples through part of the crowd;</item>
    /// <item>a contestant is launched (ragdoll starts) → the nearest stands react (short cooldown);</item>
    /// <item>an elimination / a floor collapse → nearby stands react;</item>
    /// <item>Level 02 victory → everyone cheers, many stand; the human's defeat → a restrained "lose" reaction.</item>
    /// </list>
    /// Spectators are children of the Level 02 root, so they do not exist (no animation cost) outside Level 02. Shadows off, animator
    /// culling on; <see cref="activeSpectators"/> caps the count for performance.
    /// </summary>
    public class L02AudienceDriver : MonoBehaviour
    {
        public ContestantDirector director;
        public Level02Controller level;
        public List<StudioSpectator> spectators = new List<StudioSpectator>();
        [Tooltip("LIVE. Audience on/off (presentation only).")]
        public bool audienceOn = true;
        [Tooltip("LIVE. Spectators shown (performance cap; the first N of the list).")]
        [Range(0, 200)] public int activeSpectators = 64;
        public AnimatorCullingMode animatorCulling = AnimatorCullingMode.CullUpdateTransforms;
        [Header("States (Audience_Spectator controller)")]
        public string restState = "Sit_Idle";
        public string restAltState = "Sit_Talk";
        public string cheerLow = "Cheer_Low", cheerMedium = "Cheer_Medium", cheerHigh = "Cheer_High", injuryState = "React_Injury", loseState = "React_Lose";
        [Header("Reactions (TEMP)")]
        [Tooltip("Metres: stands closer than this to an event react to it.")]
        public float reactRadius = 22f;
        [Tooltip("Seconds between knockdown reactions (the crowd does not react to every single hit).")]
        public float knockdownCooldown = 1.2f;
        [Range(0f, 1f)] public float knockdownFraction = 0.55f;
        [Range(0f, 1f)] public float phaseCheerFraction = 0.6f;
        public int seed = 2811;
        [Tooltip("TNC-NPC-004 GD-12: this driver runs the ART03 arena crowd instead of Level 02's: active while an ART03 minigame is the " +
                 "current stage; cheers when a minigame goes live and when a contestant qualifies, reacts to knockdowns and eliminations, " +
                 "and to the run's outcome when it happens in ART03.")]
        public bool art03Scope;

        // ---- QA / evidence ----
        public int PhaseCheers { get; private set; }
        public int KnockdownReactions { get; private set; }
        public int EliminationReactions { get; private set; }
        public int CollapseReactions { get; private set; }
        public int WinReactions { get; private set; }
        public int LoseReactions { get; private set; }
        public int ActiveCount { get; private set; }

        System.Random rng;
        int lastPhase = -2;
        readonly Dictionary<ContestantAgent, bool> wasDown = new Dictionary<ContestantAgent, bool>();
        readonly Dictionary<ContestantAgent, bool> wasAlive = new Dictionary<ContestantAgent, bool>();
        bool humanWasDown, outcomeShown, rootWasActive;
        float nextKnockdownAt;
        readonly HashSet<L02Module> collapsedSeen = new HashSet<L02Module>();

        void Awake() { rng = new System.Random(seed); }

        RunState lastRunState;
        bool qualifyHooked;

        void Update()
        {
            if (art03Scope) { UpdateArt03(); return; }
            if (director == null || level == null || !director.IsReady) return;
            bool root = level.RootActive;
            if (root && !rootWasActive) OnLevelShown();
            rootWasActive = root;
            if (!root) return;
            ApplyCount();
            if (!audienceOn) return;

            if (level.Phase != lastPhase && level.Phase >= 0) { lastPhase = level.Phase; Cheer(phaseCheerFraction, level.ActiveModule != null ? level.ActiveModule.Center : (Vector3?)null); PhaseCheers++; }

            foreach (var a in director.Roster)
            {
                if (!a.InRoster) continue;
                bool down = a.IsDown;
                wasDown.TryGetValue(a, out var wd);
                if (down && !wd && a.Alive) Knockdown(a.transform.position);
                wasDown[a] = down;
                bool alive = a.Alive;
                if (wasAlive.TryGetValue(a, out var wa) && wa && !alive) { React(a.transform.position, injuryState, 0.7f, 1.6f); EliminationReactions++; }
                wasAlive[a] = alive;
            }
            var hr = director.HumanReaction;
            bool hd = hr != null && hr.Current != HazardLabReactionController.State.Controlled;
            if (hd && !humanWasDown) Knockdown(director.human.transform.position);
            humanWasDown = hd;

            foreach (var m in level.Sequence)
                if (m != null && m.Collapsed && collapsedSeen.Add(m)) { React(m.Center, injuryState, 0.8f, 1.8f); CollapseReactions++; }

            var run = director.run;
            if (!outcomeShown && level.IsCurrentLevel)
            {
                if (run.State == RunState.Victory) { outcomeShown = true; Win(); }
                else if (run.State == RunState.Defeat) { outcomeShown = true; Lose(); }
            }
        }

        void UpdateArt03()
        {
            if (director == null || !director.IsReady) return;
            bool inArt03 = director != null ? !director.Level02Active : (level == null || !level.IsCurrentLevel); // NPC-005: any course
            if (inArt03 && !rootWasActive) OnLevelShown();
            rootWasActive = inArt03;
            if (!inArt03) return;
            ApplyCount();
            if (!audienceOn) return;
            if (!qualifyHooked && director.competition != null) { director.competition.Ledger.Qualified += OnQualified; qualifyHooked = true; }
            var run = director.run;
            if (run.State == RunState.Wave && lastRunState == RunState.Intro) { Cheer(phaseCheerFraction, null); PhaseCheers++; }
            if (run.State == RunState.Intro && lastRunState != RunState.Intro) outcomeShown = false;
            lastRunState = run.State;
            foreach (var a in director.Roster)
            {
                if (!a.InRoster) continue;
                bool down = a.IsDown;
                wasDown.TryGetValue(a, out var wd);
                if (down && !wd && a.Alive) Knockdown(a.transform.position);
                wasDown[a] = down;
                bool alive = a.Alive;
                if (wasAlive.TryGetValue(a, out var wa) && wa && !alive) { React(a.transform.position, injuryState, 0.7f, 1.6f); EliminationReactions++; }
                wasAlive[a] = alive;
            }
            var hr = director.HumanReaction;
            bool hd = hr != null && hr.Current != HazardLabReactionController.State.Controlled;
            if (hd && !humanWasDown) Knockdown(director.human.transform.position);
            humanWasDown = hd;
            if (!outcomeShown)
            {
                if (run.State == RunState.Victory) { outcomeShown = true; Win(); }
                else if (run.State == RunState.Defeat) { outcomeShown = true; Lose(); }
            }
        }

        /// <summary>A contestant qualified in an individual minigame: a short cheer (presentation only).</summary>
        public int QualifyCheers { get; private set; }
        void OnQualified(int id)
        {
            if (!art03Scope || !audienceOn || (director != null ? director.Level02Active : level != null && level.IsCurrentLevel)) return;
            Cheer(0.35f, null);
            QualifyCheers++;
        }

        void OnDestroy()
        {
            if (qualifyHooked && director != null && director.competition != null) director.competition.Ledger.Qualified -= OnQualified;
        }

        void OnLevelShown()
        {
            lastPhase = -2;
            outcomeShown = false;
            wasDown.Clear(); wasAlive.Clear(); collapsedSeen.Clear();
            humanWasDown = false;
            ApplyCount();
            for (int i = 0; i < spectators.Count; i++)
            {
                var s = spectators[i];
                if (s == null) continue;
                if (s.animator != null) { s.animator.cullingMode = animatorCulling; s.animator.applyRootMotion = false; }
                s.ResetToRest(rng.NextDouble() < 0.3 ? restAltState : restState);
            }
        }

        void ApplyCount()
        {
            int n = audienceOn ? Mathf.Min(activeSpectators, spectators.Count) : 0;
            if (n == ActiveCount && Time.frameCount % 30 != 0) return;
            ActiveCount = n;
            for (int i = 0; i < spectators.Count; i++)
                if (spectators[i] != null && spectators[i].gameObject.activeSelf != i < n) spectators[i].gameObject.SetActive(i < n);
        }

        void Knockdown(Vector3 at)
        {
            if (Time.time < nextKnockdownAt) return;
            nextKnockdownAt = Time.time + knockdownCooldown;
            React(at, rng.NextDouble() < 0.5 ? injuryState : cheerMedium, knockdownFraction, 1.5f);
            KnockdownReactions++;
        }

        void React(Vector3 at, string state, float fraction, float seconds)
        {
            for (int i = 0; i < ActiveCount; i++)
            {
                var s = spectators[i];
                if (s == null || s.Reacting) continue;
                if ((s.transform.position - at).sqrMagnitude > reactRadius * reactRadius) continue;
                if (rng.NextDouble() > fraction) continue;
                s.Queue(state, (float)(rng.NextDouble() * 0.4), seconds, 0.25f);
            }
        }

        void Cheer(float fraction, Vector3? near)
        {
            for (int i = 0; i < ActiveCount; i++)
            {
                var s = spectators[i];
                if (s == null || s.Reacting) continue;
                if (rng.NextDouble() > fraction) continue;
                bool close = near.HasValue && (s.transform.position - near.Value).sqrMagnitude < reactRadius * reactRadius * 2f;
                s.Queue(close ? cheerMedium : cheerLow, (float)(rng.NextDouble() * 0.6), 2.2f, 0.3f);
            }
        }

        void Win()
        {
            WinReactions++;
            for (int i = 0; i < ActiveCount; i++)
            {
                var s = spectators[i];
                if (s == null) continue;
                if (rng.NextDouble() < 0.6 && s.CanStand) s.QueueStanding((float)(rng.NextDouble() * 0.5), 6.5f, 0.35f);
                else s.Queue(rng.NextDouble() < 0.65 ? cheerHigh : cheerMedium, (float)(rng.NextDouble() * 0.5), 6.5f, 0.35f);
            }
        }

        void Lose()
        {
            LoseReactions++;
            for (int i = 0; i < ActiveCount; i++)
            {
                var s = spectators[i];
                if (s == null || rng.NextDouble() > 0.7) continue;
                s.Queue(loseState, (float)(rng.NextDouble() * 0.5), 3.5f, 0.35f);
            }
        }
    }
}
