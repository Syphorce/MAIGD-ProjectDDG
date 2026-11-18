using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Course-only race controller (TNC-MGPS-002 I1/I2). Owns the race clock, checkpoints, falls, practice
    /// stations, the piece lifecycle and the single run result. It deliberately does NOT use RunStateMachine:
    /// no Intro, no hazard spawner, no debt or intermission flow.
    /// </summary>
    [DefaultExecutionOrder(-70)]
    [DisallowMultipleComponent]
    public sealed class CourseRun : MonoBehaviour
    {
        [Header("Rules (settings asset)")]
        public CourseRuleset ruleset;

        [Header("Scene references")]
        public CourseActor actor;
        public PlayerHealth health;
        public InputRouter input;
        public PauseController pause;
        public RestartController restart;
        [Tooltip("Optional. The HUD map does not cover the course, so it is hidden on Play (M shows it again).")]
        public TacticalMapPresenter map;

        [Header("Course content")]
        [Tooltip("Every CoursePiece under these roots is initialised, reset and paused by this controller.")]
        public Transform[] pieceRoots;
        [Tooltip("Travel order. Element 0 is the spawn. These are also the practice stations.")]
        public CourseCheckpoint[] checkpoints;
        public CourseStartZone startZone;
        public CourseFinishZone finishZone;
        [Tooltip("Hidden while playing (for example the pawn start marker). Not saved.")]
        public Renderer[] hideOnPlay;

        [Header("Practice / reset keys (keyboard). Gamepad: D-pad right/left = station, down = reset section, up = full restart")]
        public Key nextStationKey = Key.RightBracket;
        public Key previousStationKey = Key.LeftBracket;
        public Key fullRestartKey = Key.Backspace;
        [Tooltip("Reset to the current checkpoint uses the existing Restart action (R).")]
        public bool restartActionResetsSection = true;

        readonly List<CoursePiece> pieces = new List<CoursePiece>();
        readonly List<ICourseCarryable> carryables = new List<ICourseCarryable>();
        CourseRaceMachine machine;
        bool piecesActive = true;
        float lastFallTime = float.NegativeInfinity;
        float practiceFinishToastUntil;
        bool started;
        bool externallyOwned;   // TNC-INTEG-003: a production run machine owns the global run (RaceStageDriver)
        bool armed;             // TNC-INTEG-003: externally owned course is live for one official race

        // ---- State ---------------------------------------------------------------------------------
        public CourseState State { get { return Machine.State; } }
        public bool Practice { get { return Machine.Practice; } }
        public bool PiecesActive { get { return piecesActive; } }
        /// <summary>Shared piece clock: runs while pieces are active, restarts at 0 when an official run starts.</summary>
        public float CourseTime { get; private set; }
        public float ClockRemaining { get { return Machine.ClockRemaining; } }
        public float RaceSeconds { get { return Machine.Rules.raceSeconds; } }
        public float DwellRemaining { get { return Machine.DwellRemaining; } }
        public float DwellProgress01
        {
            get
            {
                float d = Machine.Rules.dwellSeconds;
                return State == CourseState.Dwell ? (d <= 0f ? 1f : Mathf.Clamp01(Machine.DwellElapsed / d)) : 0f;
            }
        }
        public int CountdownNumber { get { return Machine.CountdownNumber; } }
        public float CountdownRemaining { get { return Machine.CountdownRemaining; } }
        public int RunIndex { get { return Machine.RunIndex; } }
        /// <summary>Seed of the current fake-door pattern (recorded in the result).</summary>
        public int RunSeed { get; private set; }
        public CourseCheckpoint ActiveCheckpoint { get; private set; }
        public int StationIndex { get; private set; }
        public CourseBonusLedger Bonus { get; } = new CourseBonusLedger();
        public bool HasResult { get; private set; }
        public CourseResult LastResult { get; private set; }
        /// <summary>True only for the frame-independent fact "this result granted a reward".</summary>
        public bool LastResultGranted { get; private set; }
        public ICourseEmote Emote { get; set; }
        /// <summary>Set by the reward chest when a bonus is granted (shown on the result panel). Cleared when a run starts.</summary>
        public string RewardText { get; set; }
        public IReadOnlyList<CoursePiece> Pieces { get { return pieces; } }
        public IReadOnlyList<ICourseCarryable> Carryables { get { return carryables; } }

        // ---- QA counters ---------------------------------------------------------------------------
        public int FallCount { get; private set; }
        public int ResultsPosted { get; private set; }
        public int RewardsGranted { get; private set; }
        /// <summary>PT-02: spheres put back on their pedestal after going out of bounds before the race.</summary>
        public int SpheresReturned { get; private set; }
        /// <summary>PT-02: spheres currently out of bounds and waiting to return (before the race only).</summary>
        public int SpheresAwaitingReturn { get { return outOfBoundsSince.Count; } }
        readonly Dictionary<ICourseCarryable, float> outOfBoundsSince = new Dictionary<ICourseCarryable, float>();
        bool ReturnSphereBeforeRace { get { return ruleset == null || ruleset.returnSphereBeforeRace; } }
        int sessionDoorSeedOffset;
        /// <summary>PT-03: the seed the fake-door pattern uses: RunSeed plus a per-session random offset when the ruleset asks for one.</summary>
        public int DoorSeed { get { return RunSeed + sessionDoorSeedOffset; } }
        public int StationTeleports { get; private set; }
        public int FinishEventsIgnored { get; private set; }
        public string LastAnnouncement { get; private set; }
        public float LastAnnouncementTime { get; private set; }
        public float LastAnnouncementSeconds { get; private set; }

        public event Action<CourseState> StateChanged;
        /// <summary>(result, grantedNow). Raised once per run.</summary>
        public event Action<CourseResult, bool> ResultPosted;
        public event Action<string> Announced;

        CourseRaceMachine Machine
        {
            get
            {
                if (machine == null) machine = new CourseRaceMachine(ruleset != null ? ruleset.race : CourseRaceRules.Default);
                return machine;
            }
        }

        // ---- Lifecycle -----------------------------------------------------------------------------
        void OnEnable()
        {
            if (health != null) health.Defeated += OnHealthDefeated;
            if (restart != null) restart.Restarted += OnExternalRestart;
        }

        void OnDisable()
        {
            if (health != null) health.Defeated -= OnHealthDefeated;
            if (restart != null) restart.Restarted -= OnExternalRestart;
            // TNC-INTEG-003: an armed external race that is switched off must not leave its movement lock behind
            // (CourseActor would keep re-asserting it against the production run machine).
            if (externallyOwned && armed)
            {
                armed = false;
                if (actor != null) actor.ReleaseMovementLock();
            }
        }

        void Start()
        {
            RunSeed = ruleset != null ? ruleset.baseSeed : 0;
            // PT-03: a fresh door pattern sequence every play session (opt-in per ruleset). The seed actually used is still
            // shown on the HUD and recorded in the result (doorSeed), so any run can be reproduced.
            sessionDoorSeedOffset = ruleset != null && ruleset.randomDoorSeedEachSession ? new System.Random().Next(1, 1000000) : 0;
            CollectPieces();
            foreach (var p in pieces) p.CourseInitialize(this);
            ResetPieces(CourseResetScope.FullRestart);
            ApplyPiecesActive(!Dormant);   // TNC-INTEG-003: a dormant external course starts paused
            Bonus.Reset();

            if (!externallyOwned)   // TNC-INTEG-003: the production run owns R, the map and the player's placement
            {
                if (restart != null) restart.GameplayKeyEnabled = false;   // R is handled here (reset to checkpoint)
                if (map != null) map.MapShown = false;
            }
            if (hideOnPlay != null)
                foreach (var r in hideOnPlay) if (r != null) r.enabled = false;

            StationIndex = 0;
            SetCheckpoint(FirstCheckpoint(), false);
            if (!externallyOwned) RespawnAtCheckpoint(null);
            started = true;
        }

        void CollectPieces()
        {
            pieces.Clear();
            if (pieceRoots == null) return;
            var seen = new HashSet<CoursePiece>();
            foreach (var root in pieceRoots)
            {
                if (root == null) continue;
                foreach (var p in root.GetComponentsInChildren<CoursePiece>(true))
                    if (seen.Add(p)) pieces.Add(p);
            }
        }

        public void RegisterCarryable(ICourseCarryable c)
        {
            if (c != null && !carryables.Contains(c)) carryables.Add(c);
        }

        void Update()
        {
            if (!started) return;
            if (Dormant) return;   // TNC-INTEG-003: no race, no keys, no kill plane until the production run arms it
            if (pause != null && pause.IsPaused) return;

            if (!externallyOwned) HandleKeys();   // TNC-INTEG-003: dev keys ([ ] Backspace, D-pad, R) are off in production

            // Rules may be tuned in the Inspector while playing.
            if (ruleset != null) Machine.SetRules(ruleset.race);

            bool inZone = startZone != null && actor != null && !actor.IsDown && startZone.Contains(actor.Position);
            var before = Machine.State;
            var tick = Machine.Tick(Time.deltaTime, inZone);

            if (tick.countdownStarted) BeginCountdown();
            if (tick.raceStarted) BeginRace();
            if (tick.timedOut) PostResult(false, true, false);
            if (Machine.State != before) RaiseState();

            if (Machine.PiecesActive != piecesActive) ApplyPiecesActive(Machine.PiecesActive);
            if (piecesActive) CourseTime += Time.deltaTime;

            if (actor != null)
            {
                actor.SetMovementLocked(Machine.MovementLocked);
                float kill = ruleset != null ? ruleset.killPlaneY : -12f;
                if (actor.Position.y < kill) NotifyFall(actor, null);
            }

            for (int i = 0; i < carryables.Count; i++)
            {
                var c = carryables[i];
                if (c != null && !c.IsLost && !c.IsCarried && c.Position.y < (ruleset != null ? ruleset.killPlaneY : -12f))
                    NotifyCarryableLost(c, "sphere fell out of bounds");
            }

            if (outOfBoundsSince.Count > 0) ReturnSpheresSentOutBeforeRace();
        }

        /// <summary>
        /// PT-02: a sphere that went out of bounds before the race goes back to its pedestal after the ruleset delay. If the race
        /// starts first (out of bounds late in the countdown), it returns at once, so a race never begins with the sphere out.
        /// </summary>
        void ReturnSpheresSentOutBeforeRace()
        {
            float delay = ruleset != null ? ruleset.sphereReturnSeconds : 1.5f;
            for (int i = 0; i < carryables.Count; i++)
            {
                var c = carryables[i];
                float since;
                if (c == null || !outOfBoundsSince.TryGetValue(c, out since)) continue;
                if (!c.IsLost) { outOfBoundsSince.Remove(c); continue; }   // already reset elsewhere (countdown, restart)
                bool raceBegan = !CourseSphereRecoveryRules.IsBeforeRace(State);
                if (!raceBegan && !CourseSphereRecoveryRules.ShouldReturnHome(ReturnSphereBeforeRace, State, c.IsCarried, Time.time - since, delay)) continue;
                outOfBoundsSince.Remove(c);
                c.ResetToHome();
                SpheresReturned++;
                if (!raceBegan) Announce("Bonus sphere is back on its pedestal", 2f);   // at the start keep "GO!" on screen
            }
        }

        void HandleKeys()
        {
            if (input != null && input.CurrentMode != InputRouter.Mode.Gameplay) return;
            var kb = Keyboard.current;
            var pad = Gamepad.current;

            bool next = (kb != null && kb[nextStationKey].wasPressedThisFrame) || (pad != null && pad.dpad.right.wasPressedThisFrame);
            bool prev = (kb != null && kb[previousStationKey].wasPressedThisFrame) || (pad != null && pad.dpad.left.wasPressedThisFrame);
            bool full = (kb != null && kb[fullRestartKey].wasPressedThisFrame) || (pad != null && pad.dpad.up.wasPressedThisFrame);
            bool section = (restartActionResetsSection && input != null && input.Restart != null && input.Restart.WasPressedThisFrame())
                           || (pad != null && pad.dpad.down.wasPressedThisFrame);

            if (full) { FullRestart(); return; }
            if (next) { GoToStation(StationIndex + 1); return; }
            if (prev) { GoToStation(StationIndex - 1); return; }
            if (section) ResetSection();
        }

        // ---- Race transitions ----------------------------------------------------------------------
        void BeginCountdown()
        {
            // Official run: fresh pattern, fresh Health, pieces to phase 0. Carryables stay where they are.
            RunSeed = ruleset == null ? 0 : (ruleset.rerollDoorsEachOfficialRun ? ruleset.baseSeed + Machine.RunIndex : ruleset.baseSeed);
            CourseTime = 0f;
            HasResult = false;
            LastResultGranted = false;
            RewardText = null;
            if (Emote != null && Emote.IsPlaying) Emote.Stop();
            ResetPieces(CourseResetScope.RunStart);
            ApplyPiecesActive(false);

            // Each official run starts fresh. A sphere on the player's head, or resting in the start area,
            // stays. Anything else (lost in practice, or left further down the course) goes back to its
            // pedestal, so a run can never begin with the sphere already part-way to the finish.
            Bonus.Reset();
            outOfBoundsSince.Clear();   // PT-02: lost spheres are reset just below, so no return is pending
            float keepRadius = ruleset != null ? ruleset.sphereStartRadius : 7f;
            for (int i = 0; i < carryables.Count; i++)
            {
                var c = carryables[i];
                if (c == null) continue;
                if (c.IsCarried) { Bonus.MarkInPlay(); continue; }
                bool nearStart = startZone != null && !c.IsLost
                    && (c.Position - startZone.transform.position).sqrMagnitude <= keepRadius * keepRadius;
                if (!nearStart) c.ResetToHome();
            }

            if (health != null && !externallyOwned) health.ResetForAttempt();   // TNC-INTEG-003: production Health carries between minigames
            FallCount = 0;
            if (startZone != null && startZone.checkpoint != null) SetCheckpoint(startZone.checkpoint, false);
            if (actor != null) actor.SetMovementLocked(true);
            Announce("Get ready", 1.5f);
        }

        void BeginRace()
        {
            CourseTime = 0f;
            ApplyPiecesActive(true);
            if (actor != null) actor.SetMovementLocked(false);
            Announce("GO!", 1.2f);
        }

        /// <summary>Called by the finish zone. Only a finish during an official race counts, and only once.</summary>
        public void NotifyFinish(CourseActor who)
        {
            if (who == null || who != actor) return;
            if (Dormant) return;   // TNC-INTEG-003: the course is not in play
            if (State == CourseState.Running)
            {
                if (Machine.NotifyFinish())
                {
                    PostResult(true, false, false);
                    RaiseState();
                }
                return;
            }
            FinishEventsIgnored++;
            if (State == CourseState.Waiting && Time.time > practiceFinishToastUntil)
            {
                practiceFinishToastUntil = Time.time + 4f;
                Announce(Practice ? "PRACTICE FINISH - not scored, no reward" : "Finish reached outside a race - stand in the start zone to race", 3f);
            }
        }

        void OnHealthDefeated(HazardDefinition _)
        {
            // TNC-INTEG-003: externally owned, zero Health is the production run's death (RunStateMachine.OnDefeated);
            // the course posts no DEFEATED result and never heals or respawns the player.
            if (externallyOwned) return;
            if (State == CourseState.Running)
            {
                if (Machine.NotifyDefeated())
                {
                    PostResult(false, false, true);
                    RaiseState();
                }
                return;
            }
            // Free roam / practice: never a dead end.
            if (health != null) health.ResetForAttempt();
            RespawnAtCheckpoint("Health restored (practice) - back to checkpoint");
        }

        void PostResult(bool completed, bool timedOut, bool defeated)
        {
            var outcome = new CourseResult
            {
                completed = completed,
                timedOut = timedOut,
                defeated = defeated,
                official = true,   // Running is only ever reached through dwell + countdown
                timeRemaining = Machine.ClockRemaining,
                timeElapsed = Machine.ClockElapsed,
                runIndex = Machine.RunIndex,
                doorSeed = DoorSeed
            };

            bool delivered = false;
            if (completed)
            {
                for (int i = 0; i < carryables.Count; i++)
                {
                    var c = carryables[i];
                    if (c == null || c.IsLost) continue;
                    if (c.IsCarried || (finishZone != null && finishZone.Contains(c.Position))) { delivered = true; break; }
                }
            }

            long payout = ruleset != null ? ruleset.levelPayout : 0L;
            decimal mult = ruleset != null ? ruleset.BonusMultiplierDecimal : 2m;
            bool wasResolved = Bonus.Resolved;
            bool grantedNow;
            LastResult = Bonus.Resolve(outcome, delivered, payout, mult, out grantedNow);
            if (wasResolved) return;   // one result per run

            HasResult = true;
            LastResultGranted = grantedNow;
            ResultsPosted++;
            if (grantedNow) RewardsGranted++;
            ApplyPiecesActive(false);
            if (actor != null) actor.SetMovementLocked(true);
            if (completed && Emote != null) Emote.Play();
            ResultPosted?.Invoke(LastResult, grantedNow);
        }

        // ---- Falls, checkpoints, stations ----------------------------------------------------------
        /// <summary>Called by fall zones (and the kill plane, with zone = null).</summary>
        public void NotifyFall(CourseActor who, CourseFallZone zone)
        {
            if (who == null || who != actor) return;
            if (Dormant) return;   // TNC-INTEG-003: placement belongs to the production run while the course is not in play
            if (Time.time - lastFallTime < 0.3f) return;
            lastFallTime = Time.time;
            FallCount++;

            var carrier = who.Carrier;
            if (carrier != null && carrier.IsCarrying)
            {
                bool outOfBounds = zone == null || zone.carryablesAreLost;
                bool lose = outOfBounds && (ruleset == null || ruleset.carriedSphereOnVoidFall == CarriedOnFall.LostWithPlayer);
                if (lose)
                {
                    var carried = carrier.Carried;
                    carrier.ForceDrop(Vector3.zero, "fell out of bounds");
                    NotifyCarryableLost(carried, "the sphere fell out of bounds with you");
                }
            }

            string msg = zone != null && !string.IsNullOrEmpty(zone.message) ? zone.message : "Fell";
            RespawnAtCheckpoint(msg + " - back to checkpoint" + (State == CourseState.Running ? " (clock keeps running)" : ""));
        }

        /// <summary>The optional objective fails for this run only. The race is unaffected (HCD Q4).</summary>
        public void NotifyCarryableLost(ICourseCarryable c, string reason)
        {
            if (c == null || c.IsLost) return;
            // PT-02: before the race the bonus is not in play, so out of bounds is not a lost bonus: the sphere goes inert
            // (frozen, marked) and returns to its pedestal after sphereReturnSeconds (see ReturnSpheresSentOutBeforeRace).
            if (ReturnSphereBeforeRace && CourseSphereRecoveryRules.IsBeforeRace(State))
            {
                c.MarkLost(reason);
                outOfBoundsSince[c] = Time.time;
                Announce("Sphere out of bounds - it returns to its pedestal", 2.5f);
                return;
            }
            c.MarkLost(reason);
            if (Bonus.MarkLost(reason))
                Announce("BONUS LOST - " + reason + ". The race continues.", 4f);
        }

        /// <summary>Called by carryables when first picked up or pushed.</summary>
        public void NotifyCarryableTouched(ICourseCarryable c)
        {
            if (c != null && !c.IsLost) Bonus.MarkInPlay();
        }

        /// <summary>Called by checkpoint gates. Progress only moves forward during play.</summary>
        public void ActivateCheckpoint(CourseCheckpoint cp)
        {
            if (cp == null || cp == ActiveCheckpoint) return;
            if (Dormant) return;   // TNC-INTEG-003
            if (State == CourseState.Countdown || Machine.IsTerminal) return;
            if (ActiveCheckpoint != null && cp.order <= ActiveCheckpoint.order) return;
            SetCheckpoint(cp, true);
        }

        void SetCheckpoint(CourseCheckpoint cp, bool announce)
        {
            if (cp == null) return;
            ActiveCheckpoint = cp;
            int idx = IndexOf(cp);
            if (idx >= 0) StationIndex = idx;
            // pause-menu Restart lands here too. TNC-INTEG-003: externally owned, the production run (StageSpawnRouter) owns the spawn.
            if (restart != null && !externallyOwned) restart.spawnPoint = cp.RespawnTransform;
            if (announce) Announce("Checkpoint: " + cp.DisplayName, 1.8f);
        }

        public void RespawnAtCheckpoint(string message)
        {
            if (Dormant) return;   // TNC-INTEG-003: never pull the player into a course that is not in play (e.g. ragdoll watchdog)
            var cp = ActiveCheckpoint != null ? ActiveCheckpoint : FirstCheckpoint();
            if (cp == null || actor == null) return;
            actor.Respawn(cp.RespawnPosition, cp.RespawnYaw);
            if (!string.IsNullOrEmpty(message)) Announce(message, 2.5f);
        }

        /// <summary>R / D-pad down. During a race the clock keeps running. On a result screen it restarts the course.</summary>
        public void ResetSection()
        {
            if (State == CourseState.Countdown) return;
            if (Dormant) return;   // TNC-INTEG-003
            if (Machine.IsTerminal) { if (!externallyOwned) FullRestart(); return; }   // TNC-INTEG-003: the run machine resolves the result
            RespawnAtCheckpoint("Section reset" + (State == CourseState.Running ? " (clock keeps running)" : ""));
        }

        /// <summary>Practice only: jump to a station. Abandons an official race and can never produce a result or reward.</summary>
        public bool GoToStation(int index)
        {
            if (checkpoints == null || checkpoints.Length == 0) return false;
            if (externallyOwned) return false;   // TNC-INTEG-003: practice stations are a dev tool, off in production
            bool wasRacing = State == CourseState.Running;
            bool wasTerminal = Machine.IsTerminal;
            if (!Machine.EnterPractice())
            {
                Announce("Stations are locked during the countdown", 1.5f);
                return false;
            }
            index = ((index % checkpoints.Length) + checkpoints.Length) % checkpoints.Length;
            StationTeleports++;
            HasResult = false;
            LastResultGranted = false;
            RewardText = null;
            if (wasTerminal && Emote != null && Emote.IsPlaying) Emote.Stop();
            if (ruleset == null || ruleset.practiceRestoresHealth) { if (health != null) health.ResetForAttempt(); }
            ApplyPiecesActive(true);
            if (actor != null) actor.SetMovementLocked(false);
            SetCheckpoint(checkpoints[index], false);
            StationIndex = index;
            RespawnAtCheckpoint(null);
            Announce((wasRacing ? "PRACTICE - official run abandoned. " : "PRACTICE - ") + "Station " + (index + 1) + "/" + checkpoints.Length + ": " + checkpoints[index].DisplayName, 3f);
            RaiseState();
            return true;
        }

        /// <summary>Backspace / D-pad up. Everything back to the authored state, player at the spawn, not practice.</summary>
        public void FullRestart()
        {
            // TNC-INTEG-003: externally owned, a full restart is a disarm (no Health reset, no teleport, no result).
            if (externallyOwned) { Disarm(); return; }
            Machine.ResetToWaiting();
            if (Emote != null && Emote.IsPlaying) Emote.Stop();
            CourseTime = 0f;
            HasResult = false;
            LastResultGranted = false;
            RewardText = null;
            ResetPieces(CourseResetScope.FullRestart);
            ApplyPiecesActive(true);
            Bonus.Reset();
            outOfBoundsSince.Clear();   // PT-02: every carryable is back home after a full restart
            if (health != null) health.ResetForAttempt();
            if (actor != null) actor.SetMovementLocked(false);
            StationIndex = 0;
            SetCheckpoint(FirstCheckpoint(), false);
            RespawnAtCheckpoint("Course reset");
            RaiseState();
        }

        void OnExternalRestart()
        {
            // Pause-menu Restart: RestartController already teleported to the active checkpoint and reset Health.
            if (actor != null && actor.IsDown && actor.Ragdoll != null) actor.Ragdoll.ResetNow("pause-menu restart");
        }

        // ---- External owner (TNC-INTEG-003) --------------------------------------------------------
        // The production RunStateMachine owns the global run; this course owns only the race-local state while ARMED.
        // Externally owned: no PlayerHealth.Defeated handling, no RestartController.GameplayKeyEnabled / map / spawnPoint
        // change, no dev keys, no Health reset, no teleport except a respawn inside an armed race. Not externally owned:
        // every path below is skipped and the MGPS-002 behaviour is unchanged.

        /// <summary>A production run machine owns the global run (set by the Integration RaceStageDriver, before Start).</summary>
        public bool ExternallyOwned { get { return externallyOwned; } }
        /// <summary>Externally owned and live for one official race (dwell in the start zone allowed).</summary>
        public bool Armed { get { return armed; } }
        /// <summary>Externally owned and not armed: pieces paused, start zone ignored, no race, no placement.</summary>
        bool Dormant { get { return externallyOwned && !armed; } }

        /// <summary>
        /// Hand the global run to an external owner (true) or give it back (false). Either way the course returns to its
        /// authored state without touching Health or the player's position: dormant when owned, free roam when released.
        /// Call before Start (e.g. from Awake) so the course never takes R, the map or the spawn point.
        /// </summary>
        public void SetExternalOwner(bool owned)
        {
            if (externallyOwned == owned) return;
            if (owned && armed && actor != null) actor.ReleaseMovementLock();
            externallyOwned = owned;
            armed = false;
            if (!started) return;
            if (actor != null) actor.ReleaseMovementLock();
            ResetCourseQuietly(!owned);
            RaiseState();
        }

        /// <summary>
        /// Externally owned only: the course resets to its authored state, pieces run and the race waits in Waiting; standing in
        /// the start zone for the dwell now starts the official countdown. No Health reset, no teleport (the driver places the player).
        /// </summary>
        public void ArmOfficial()
        {
            if (!externallyOwned)
            {
                Debug.LogWarning("[CourseRun] ArmOfficial ignored: the course is not externally owned.", this);
                return;
            }
            armed = true;
            if (!started) return;   // Start will see Armed and leave the pieces running
            if (actor != null) actor.ReleaseMovementLock();
            ResetCourseQuietly(true);
            Announce("Stand in the glowing start zone to begin the race", 3f);
            RaiseState();
        }

        /// <summary>
        /// Externally owned only: FullRestart semantics without Health or placement: race back to Waiting, result and bonus cleared,
        /// pieces and carryables to the authored state, pieces paused, start zone ignored. The movement lock is released without
        /// touching player input (the run machine owns it). Safe to call repeatedly.
        /// </summary>
        public void Disarm()
        {
            if (!externallyOwned) return;
            bool wasArmed = armed;
            armed = false;
            if (!started) return;
            if (actor != null)
            {
                if (actor.IsDown && actor.Ragdoll != null) actor.Ragdoll.ResetNow("course disarmed");
                actor.ReleaseMovementLock();
            }
            ResetCourseQuietly(false);
            if (wasArmed) RaiseState();
        }

        void ResetCourseQuietly(bool piecesOn)
        {
            Machine.ResetToWaiting();
            if (Emote != null && Emote.IsPlaying) Emote.Stop();
            CourseTime = 0f;
            HasResult = false;
            LastResultGranted = false;
            RewardText = null;
            ResetPieces(CourseResetScope.FullRestart);
            ApplyPiecesActive(piecesOn);
            Bonus.Reset();
            FallCount = 0;
            StationIndex = 0;
            SetCheckpoint(FirstCheckpoint(), false);
        }

        // ---- Pieces --------------------------------------------------------------------------------
        void ResetPieces(CourseResetScope scope)
        {
            for (int i = 0; i < pieces.Count; i++)
                if (pieces[i] != null) pieces[i].CourseReset(scope);
            if (scope == CourseResetScope.FullRestart)
                for (int i = 0; i < carryables.Count; i++)
                    if (carryables[i] != null) carryables[i].ResetToHome();
        }

        void ApplyPiecesActive(bool active)
        {
            piecesActive = active;
            for (int i = 0; i < pieces.Count; i++)
                if (pieces[i] != null) pieces[i].CourseSetActive(active);
        }

        // ---- Helpers -------------------------------------------------------------------------------
        public void Announce(string message, float seconds = 2f)
        {
            if (string.IsNullOrEmpty(message)) return;
            LastAnnouncement = message;
            LastAnnouncementTime = Time.time;
            LastAnnouncementSeconds = seconds;
            Announced?.Invoke(message);
        }

        CourseCheckpoint FirstCheckpoint()
        {
            return checkpoints != null && checkpoints.Length > 0 ? checkpoints[0] : null;
        }

        int IndexOf(CourseCheckpoint cp)
        {
            if (checkpoints == null) return -1;
            for (int i = 0; i < checkpoints.Length; i++) if (checkpoints[i] == cp) return i;
            return -1;
        }

        void RaiseState()
        {
            StateChanged?.Invoke(Machine.State);
        }
    }
}
