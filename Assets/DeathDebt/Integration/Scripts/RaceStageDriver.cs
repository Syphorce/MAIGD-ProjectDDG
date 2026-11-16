using System.Globalization;
using DeathDebt.Core.Objectives;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Integration
{
    /// <summary>
    /// TNC-INTEG-003 (E1). Runs the CourseKit timed race as one stage of the production run (ruleset id "course.race").
    /// <list type="bullet">
    /// <item>Awake: the course becomes externally owned (dormant) before its Start, so it never takes R, the map or the spawn.</item>
    /// <item>RSM Intro of a "course.race" level: <see cref="CreateEvaluator"/> hands RSM an <see cref="ExternalObjectiveEvaluator"/>
    /// (no clock); the course stays dormant during the intro / Contract / shop time.</item>
    /// <item>RSM Live (state Wave) of that stage: the player is placed at <see cref="courseSpawn"/> and the course is armed. The
    /// CourseRun race clock (dwell, countdown, 300 s) is the only race clock; this driver only mirrors it for display.</item>
    /// <item>CourseRun.ResultPosted while armed and official: completed = success (+ the sphere bonus with the ruleset
    /// multiplier, reported only), timed out = failure (TimeExpired). Defeated is ignored: zero Health is the run's death,
    /// owned by RunStateMachine.OnDefeated.</item>
    /// <item>RSM leaves the stage (Resolve, Defeat, Ready / restart, anything else): the course is disarmed at this
    /// component's next LateUpdate (outside physics and Health callbacks).</item>
    /// </list>
    /// It never calls EconomyService: the payout is RunSession.ResolveObjective's, once.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RaceStageDriver : MonoBehaviour, IExternalRulesetProvider
    {
        public const string RaceRulesetId = DeathDebtLevelDefinition.CourseRaceRulesetId;
        /// <summary>CourseRun's own fallback multiplier when it has no ruleset (CourseRun.PostResult).</summary>
        public const decimal FallbackBonusMultiplier = 2m;

        public RunStateMachine run;
        public CourseRun course;
        [Tooltip("Where the player is placed when the race stage goes live (in or next to the start zone). Empty = the course's first checkpoint.")]
        public Transform courseSpawn;
        [Tooltip("World yaw (degrees) the player faces at courseSpawn.")]
        public float spawnYaw;
        [Tooltip("HCD ruling R2 (2026-11-15), current-candidate setting, provisional: how a confirmed Contract and the sphere race " +
                 "bonus combine. Exclusive (default, the only approved value) = the Contract keeps its own terms and the race bonus is " +
                 "not paid; they never stack. A stacking value needs an HCD-approved formula first; any unapproved value falls back " +
                 "to Exclusive with a warning.")]
        public RaceBonusContractPolicy contractPolicy = RaceBonusContractPolicies.Default;

        ExternalObjectiveEvaluator current;
        bool disarmPending;

        public string RulesetId => RaceRulesetId;
        /// <summary>QA: the evaluator handed to RSM for the current / last race stage.</summary>
        public ExternalObjectiveEvaluator Current => current;
        /// <summary>QA: results mapped to the run, and results ignored (not armed, not official, stale, defeated).</summary>
        public int ResultsMapped { get; private set; }
        public int ResultsIgnored { get; private set; }
        public int Arms { get; private set; }
        public int Disarms { get; private set; }

        void Awake()
        {
            if (course != null) course.SetExternalOwner(true);
        }

        void OnEnable()
        {
            ExternalRulesetRegistry.Register(this);
            if (run != null) run.StateChanged += OnRunState;
            if (course != null) course.ResultPosted += OnResultPosted;
        }

        void OnDisable()
        {
            ExternalRulesetRegistry.Unregister(this);
            if (run != null) run.StateChanged -= OnRunState;
            if (course != null)
            {
                course.ResultPosted -= OnResultPosted;
                if (course.isActiveAndEnabled) DisarmNow();   // skip during teardown once the course itself is gone/disabled
            }
        }

        /// <summary>RSM EnterIntroFor: a fresh, clock-less evaluator; the course stays dormant until Live.</summary>
        public ExternalObjectiveEvaluator CreateEvaluator(RunStateMachine runMachine, DeathDebtLevelDefinition level, ObjectiveSpec spec)
        {
            DisarmNow();
            current = BuildEvaluator(spec, course != null, contractPolicy);
            if (!RaceBonusContractPolicies.IsApproved(contractPolicy))
                Debug.LogWarning($"[RaceStageDriver] contractPolicy '{contractPolicy}' is not HCD-approved; the payout will use " +
                                 $"'{RaceBonusContractPolicies.Default}' (HCD ruling R2).", this);
            return current;
        }

        /// <summary>
        /// The evaluator a race stage starts with (pure, EditMode-tested): no clock, the intro (or missing-course) line, and the
        /// Contract / race-bonus <paramref name="policy"/> (HCD R2) that RSM passes to ExternalObjectiveEvaluator.DecidePayout.
        /// </summary>
        public static ExternalObjectiveEvaluator BuildEvaluator(ObjectiveSpec spec, bool hasCourse, RaceBonusContractPolicy policy)
        {
            var ev = new ExternalObjectiveEvaluator(spec, RaceRulesetId);
            ev.SetContractPolicy(policy);
            ev.SetProgress(0, hasCourse ? IntroStatus : MissingCourseStatus);
            return ev;
        }

        void OnRunState(RunState s)
        {
            bool ours = current != null && run != null && ReferenceEquals(run.Objective, current);
            if (ours && s == RunState.Intro) return;   // dormant through intro / offer time
            if (ours && s == RunState.Wave)
            {
                BeginLive();
                return;
            }
            if (course != null && course.Armed) disarmPending = true;   // left the stage: Resolve, Defeat, Ready, ...
        }

        void BeginLive()
        {
            disarmPending = false;
            if (course == null)
            {
                Debug.LogError("[RaceStageDriver] No CourseRun is assigned: the race stage fails (no payout).", this);
                current.ReportFailed(ObjectiveFailReason.None);
                return;
            }
            course.SetExternalOwner(true);
            course.ArmOfficial();
            if (courseSpawn != null)
            {
                if (course.actor != null) course.actor.Respawn(courseSpawn.position, spawnYaw);
                else if (run != null && run.player != null) run.player.Teleport(courseSpawn.position, spawnYaw);
            }
            else course.RespawnAtCheckpoint(null);
            Arms++;
            Mirror();
        }

        void Update()
        {
            if (course != null && course.Armed && current != null && current.Status == ObjectiveStatus.Running) Mirror();
        }

        void LateUpdate()
        {
            if (!disarmPending) return;
            disarmPending = false;
            bool stillOurs = current != null && run != null && ReferenceEquals(run.Objective, current) && run.State == RunState.Wave;
            if (!stillOurs) DisarmNow();
        }

        void DisarmNow()
        {
            disarmPending = false;
            if (course == null || !course.Armed) return;
            course.Disarm();
            Disarms++;
        }

        void Mirror()
        {
            var st = course.State;
            float elapsed = st == CourseState.Running || st == CourseState.Won || st == CourseState.TimedOut || st == CourseState.Defeated
                ? Mathf.Max(0f, course.RaceSeconds - course.ClockRemaining) : 0f;
            current.SetElapsed(elapsed);
            int count = course.checkpoints != null ? course.checkpoints.Length : 0;
            double progress = count > 1 ? (double)course.StationIndex / (count - 1) : 0;
            current.SetProgress(progress, StatusText(st, course.ClockRemaining, course.CountdownNumber));
        }

        void OnResultPosted(CourseResult result, bool grantedNow)
        {
            bool live = course != null && course.Armed && run != null && run.State == RunState.Wave
                        && current != null && ReferenceEquals(run.Objective, current);
            decimal mult = course != null && course.ruleset != null ? course.ruleset.BonusMultiplierDecimal : FallbackBonusMultiplier;
            if (live && ApplyResult(current, result, mult)) ResultsMapped++;
            else ResultsIgnored++;
        }

        // ---------------- pure rules (EditMode-tested) ----------------

        /// <summary>
        /// Maps one CourseRun result onto the stage evaluator. Only an official result reaches a Running evaluator.
        /// completed = success with the sphere bonus reported (earned flag + multiplier, never cash); timed out = failure
        /// (TimeExpired); defeated = ignored (the run's death rule owns it). Returns true when the evaluator resolved.
        /// </summary>
        public static bool ApplyResult(ExternalObjectiveEvaluator ev, CourseResult result, decimal bonusMultiplier)
        {
            if (ev == null || ev.Status != ObjectiveStatus.Running || !result.official) return false;
            if (result.completed)
            {
                ev.SetElapsed(result.timeElapsed);
                ev.SetBonus(result.bonusEarned, bonusMultiplier);
                ev.ReportSucceeded();
                return true;
            }
            if (result.timedOut)
            {
                ev.SetElapsed(result.timeElapsed);
                ev.ReportFailed(ObjectiveFailReason.TimeExpired);
                return true;
            }
            return false;   // defeated (or an empty result): RunStateMachine.OnDefeated owns death
        }

        // TEMP copy (HCD copy review pending). Plain ASCII: the HUD font has no glyph guarantee beyond it.
        public const string IntroStatus = "RACE: when the show goes live, stand in the glowing start zone";
        public const string MissingCourseStatus = "UNAVAILABLE: the race course is missing from the scene";

        /// <summary>The objective-panel / map line for a race state (TEMP copy).</summary>
        public static string StatusText(CourseState state, float clockRemaining, int countdownNumber)
        {
            switch (state)
            {
                case CourseState.Waiting: return "RACE: stand in the glowing start zone to begin";
                case CourseState.Dwell: return "RACE: hold still in the start zone";
                case CourseState.Countdown: return "RACE: get ready - " + countdownNumber.ToString(CultureInfo.InvariantCulture);
                case CourseState.Running: return "RACE: reach the FINISH - " + Clock(clockRemaining) + " left";
                case CourseState.Won: return "RACE: finished";
                case CourseState.TimedOut: return "RACE: time up";
                default: return "RACE: over";
            }
        }

        static string Clock(float seconds)
        {
            int s = seconds <= 0f ? 0 : Mathf.CeilToInt(seconds - 0.001f);
            return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
