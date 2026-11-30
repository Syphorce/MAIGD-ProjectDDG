using System;
using DeathDebt.Core.MinigameContracts;
using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Health;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Run states. Legacy wave loop: Ready → Wave → Cards → … → Victory | Defeat. Normal path (G2): Ready → Intro → Wave
    /// (Live) → Resolve → Intermission → Intro … → Resolve → Victory | Defeat (both are the Run Result). Final gauntlet (G4):
    /// Victory (offer) → Intro → Wave → Resolve → Ending (won) | FinaleResult (failed).
    /// Appended values only: never reorder.
    /// </summary>
    public enum RunState { Ready, Wave, Cards, Defeat, Victory, Intro, Resolve, Intermission, FinaleResult, Ending }

    /// <summary>What the player last asked for in an intermission, with its result (for the HUD's acknowledgment).</summary>
    public enum IntermissionAction { None, Buy, RepayHalf, RepayAll, Save, Heal }

    public sealed class IntermissionFeedback
    {
        public IntermissionAction action;
        public TransactionResult result;
        public CardDefinition card;
        public int healed;
        /// <summary>Set when the request was refused before reaching the economy (e.g. input not armed yet).</summary>
        public string note = "";
    }

    /// <summary>
    /// The run's single progression clock and state, and the G2 MinigameSequencer.
    /// <para><b>Normal path</b> (<see cref="path"/> set): Begin starts a run (<see cref="RunSession"/>: carried cash $0,
    /// Heal price fixed). Each minigame is a level: Intro (prewarn; nothing spawns, no timers) → Live (its waves play back to
    /// back, the objective evaluator ticks, hazards can hit) → Resolve (payout with automatic debt deduction, or the
    /// failure penalty; penalty Health damage applies before any victory bank) → Intermission (paused: BUY / REPAY / SAVE
    /// and the separate Heal) → next Intro. After the last minigame the victory bank commits once; zero Health anywhere
    /// commits the death forfeit once. Health, cards and run Luck carry between minigames. Every transition clears hazards
    /// and objective objects; a committed outcome seals Health so nothing can change it (HCD Decision 3). Restarting
    /// mid-run abandons it, which forfeits carried cash like a death (GDD §8.4 recommended default).</para>
    /// <para><b>Legacy wave loop</b> (no path; GDD v1.1 §6.4): READY → WAVE_1 → CARD_1 → … → WAVE_4 → VICTORY, DEATH from
    /// any wave. Kept unchanged for the M1/G1 regression tests (<see cref="UseLegacyWaveLoop"/>).</para>
    /// Transitions are guarded by the current state, so they are idempotent, and death and victory are mutually exclusive.
    /// </summary>
    public partial class RunStateMachine : MonoBehaviour
    {
        [Tooltip("Legacy wave source; used when no level is assigned (rollback path).")]
        public WaveSchedule schedule;
        [Tooltip("Level source (Gate G). Takes precedence over the schedule.")]
        public DeathDebtLevelDefinition level;
        /// <summary>Preview override (Gate G4). Takes precedence over <see cref="level"/>; never serialized.</summary>
        [NonSerialized] public DeathDebtLevelDefinition levelOverride;
        [Tooltip("G2 normal path. When set, Begin starts the integrated loop (minigames, payouts, intermissions, bank or forfeit). " +
                 "A Level Editor preview plays its draft as a one-minigame path.")]
        public NormalPathDefinition path;
        [Tooltip("Optional per-minigame Contract adapter. Null = no Contracts; the path plays exactly as before.")]
        public MinigameContractHost contractHost;
        public WaveScheduler scheduler;
        public HazardSpawner spawner;
        public HazardRegistry registry;
        public PlayerHealth health;
        public RestartController restart;
        public InputRouter input;
        public FirstPersonPlayerMotor player;
        public PauseController pause;
        public CardSelectionController cards;
        public ObjectiveWorld objectiveWorld;
        [Tooltip("G3: the saved profile (debt, wallet, upgrades, Contracts). None = an in-memory profile for this session only.")]
        public ProfileHost profileHost;
        [Tooltip("G3: Outer Game Loop Shop catalog (upgrade tiers and Contracts). None = built-in TEMP catalog.")]
        public ProgressionSettings progression;
        [Tooltip("G3: seconds before the first retry of a payout / bank whose save failed; doubles each time up to the cap.")]
        [Min(0.1f)] public float commitRetrySeconds = 1f;
        [Min(0.1f)] public float commitRetryMaxSeconds = 8f;

        [Tooltip("QA only: scales every wave's duration (F7 toggles 0.25×).")]
        [Min(0.01f)] public float waveDurationScale = 1f;

        public RunState State { get; private set; } = RunState.Ready;
        /// <summary>0-based index of the current (or last) wave of the current level; -1 before its first wave.</summary>
        public int WaveIndex { get; private set; } = -1;
        public float WaveElapsed { get; private set; }
        public int WavesCompleted { get; private set; }
        /// <summary>Active (in-wave / Live) seconds this attempt.</summary>
        public float AttemptSeconds { get; private set; }
        public HazardDefinition FinalHazard { get; private set; }
        /// <summary>What ended the attempt: the hazard's name or a penalty cause (GDD Rev 2 §5.5). Empty unless defeated.</summary>
        public string FinalCause { get; private set; } = "";

        readonly List<LevelWave> levelWaves = new List<LevelWave>();

        /// <summary>Source order: override → current minigame (normal path) → level → schedule.</summary>
        public DeathDebtLevelDefinition ActiveLevel =>
            levelOverride != null ? levelOverride : IsPathMode && currentMinigame != null ? currentMinigame : level;
        public int WaveCount => ActiveLevel != null ? levelWaves.Count : schedule.Count;
        WaveSchedule.Wave WaveAt(int i) => ActiveLevel != null ? levelWaves[i] : schedule.waves[i];

        public WaveSchedule.Wave CurrentWave => WaveIndex >= 0 && WaveIndex < WaveCount ? WaveAt(WaveIndex) : null;
        public float WaveDuration => CurrentWave != null ? CurrentWave.activeSeconds * waveDurationScale : 0f;
        public float WaveRemaining => Mathf.Max(0f, WaveDuration - WaveElapsed);
        public bool IsShowingResults => State == RunState.Defeat || State == RunState.Victory || State == RunState.FinaleResult;
        /// <summary>The player is in the world and can move (map and threat arrows show).</summary>
        public bool IsInPlay => State == RunState.Ready || State == RunState.Wave || State == RunState.Intro;

        public event Action<RunState> StateChanged;

        // ---------------- normal path (G2) ----------------

        readonly List<DeathDebtLevelDefinition> minigames = new List<DeathDebtLevelDefinition>();
        DeathDebtLevelDefinition currentMinigame;
        RunBalanceSettings balanceSettings;
        RunBalance balance;
        EconomyConfig economyConfig;
        ProfileService profile;
        bool wavesExhausted;
        float stateEnteredUnscaled;
        float resolveRemaining;

        /// <summary>True when Begin starts the G2 normal path rather than the legacy wave loop.</summary>
        public bool IsPathMode { get; private set; }
        /// <summary>Session economy over an in-memory profile: committed debt changes outlive runs (saving to disk is G3).</summary>
        public EconomyService Economy { get; private set; }
        /// <summary>The current (or last) run; null before the first Begin.</summary>
        public RunSession Session { get; private set; }
        public RunBalanceSettings BalanceSettings => balanceSettings;
        public IObjectiveEvaluator Objective { get; private set; }

        /// <summary>
        /// TNC-NPC-004 (opt-in seam, runtime only): an experiment scene may supply the evaluator for a (non-external) minigame spec,
        /// e.g. an individual objective that only counts the human's own progress. Null (default, every production scene) or a
        /// null return = <see cref="ObjectiveFactory.Create"/>, unchanged. Also used for a Contract's scaled Game Clock spec.
        /// </summary>
        [field: System.NonSerialized] public System.Func<ObjectiveSpec, IObjectiveEvaluator> ObjectiveFactoryOverride { get; set; }

        IObjectiveEvaluator CreateObjective(ObjectiveSpec spec) => ObjectiveFactoryOverride?.Invoke(spec) ?? ObjectiveFactory.Create(spec);
        public DeathDebtLevelDefinition CurrentMinigame => currentMinigame;
        public int MinigameIndex => Session != null ? Session.Index : 0;
        public int MinigameCount => minigames.Count;
        public float IntroRemaining { get; private set; }
        public float ResolveRemaining => resolveRemaining;
        /// <summary>The current intermission's two offers.</summary>
        public IReadOnlyList<CardDefinition> Offers => offers;
        readonly List<CardDefinition> offers = new List<CardDefinition>();
        public IntermissionFeedback LastFeedback { get; private set; } = new IntermissionFeedback();
        /// <summary>Health actually restored by the last Heal.</summary>
        public int LastHealed { get; private set; }
        /// <summary>A modal screen ignores input for a moment after it opens, so a held or buffered key can't confirm (GDD §9.2).</summary>
        public bool ModalInputArmed => !PresentationHeld && Time.unscaledTime - stateEnteredUnscaled >= (balanceSettings != null ? balanceSettings.modalInputArmSeconds : 0.35f);
        public bool ResultDismissable => !PresentationHeld && (!IsPathMode || Time.unscaledTime - stateEnteredUnscaled >= (balanceSettings != null ? balanceSettings.resultHoldSeconds : 0.75f));

        /// <summary>Normal path: a run started (Session is new).</summary>
        public event Action RunStarted;
        /// <summary>Normal path: the intermission's offers, choice or feedback changed.</summary>
        public event Action IntermissionChanged;
        /// <summary>G3: a pending payout / bank was retried (saved or still pending), or a save failed.</summary>
        public event Action CommitStatusChanged;
        /// <summary>G3: a reward chest was claimed (the free card) or refused (card null).</summary>
        public event Action<CardDefinition, TransactionResult> ChestClaimed;
        /// <summary>G3: Run Start was refused (e.g. the profile could not be opened); the message says why.</summary>
        public event Action<string> RunStartRefused;
        /// <summary>G4: the finale offer was taken or declined, or the finale started or resolved.</summary>
        public event Action FinaleChanged;

        /// <summary>The Run Start modifiers applied to the current (or last) run.</summary>
        public RunStartModifiers LastRunModifiers { get; private set; } = new RunStartModifiers();
        /// <summary>Unscaled seconds until the next automatic retry of a pending commit.</summary>
        public float CommitRetryRemaining => commitRetryTimer;
        public int CommitRetryCount { get; private set; }
        float commitRetryTimer, commitRetryDelay;

        void OnEnable()
        {
            health.Defeated += OnDefeated;
            restart.Restarted += OnRestarted;
            restart.CanRestart = CanAbandon;
            cards.Chosen += OnCardChosen;
            pause.PausedChanged += OnPausedChanged;
            if (profileHost != null) profileHost.Loaded += OnProfileReloaded;
        }

        void OnDisable()
        {
            health.Defeated -= OnDefeated;
            restart.Restarted -= OnRestarted;
            if (restart.CanRestart == (Func<bool>)CanAbandon) restart.CanRestart = null;
            cards.Chosen -= OnCardChosen;
            pause.PausedChanged -= OnPausedChanged;
            if (profileHost != null) profileHost.Loaded -= OnProfileReloaded;
        }

        /// <summary>A run with an unsaved payout or bank can't be abandoned: that would discard the transaction.</summary>
        bool CanAbandon() => Session == null || !Session.HasPendingCommit;

        // A reloaded profile needs a new economy over it (only between runs).
        void OnProfileReloaded()
        {
            if (Session != null && !Session.IsTerminal) return;
            Economy = null;
        }

        void Start()
        {
            if (contractHost == null) contractHost = GetComponent<MinigameContractHost>();
            if (levelOverride == null && LevelLaunch.Override != null) levelOverride = LevelLaunch.Override; // Preview Game
            ApplySource();
            EnterReady();
        }

        /// <summary>Resolves the wave source (override → path minigame → level → schedule). Safe to call again while in READY.</summary>
        public void ApplySource()
        {
            IsPathMode = path != null;
            minigames.Clear();
            currentMinigame = null;
            if (IsPathMode)
            {
                if (levelOverride != null) minigames.Add(levelOverride);
                else foreach (var m in path.minigames) if (m != null) minigames.Add(m);
                if (minigames.Count == 0)
                {
                    Debug.LogError($"[RunStateMachine] Normal path '{path.name}' has no minigames; using the legacy wave loop.", path);
                    IsPathMode = false;
                }
                else
                {
                    balanceSettings = path.balance;
                    if (balanceSettings == null)
                    {
                        Debug.LogError($"[RunStateMachine] Normal path '{path.name}' has no RunBalance; using built-in provisional defaults.", path);
                        balanceSettings = ScriptableObject.CreateInstance<RunBalanceSettings>();
                    }
                    economyConfig = balanceSettings.ToEconomyConfig();
                    balance = balanceSettings.ToRunBalance();
                    currentMinigame = minigames[0];
                    if (levelOverride == null)
                    {
                        string problems = path.Validate();
                        if (problems.Length > 0) Debug.LogError($"[RunStateMachine] Normal path problems:\n{problems}", path);
                    }
                }
            }
            restart.GameplayKeyEnabled = !IsPathMode;
            ApplyLevelSource();
        }

        /// <summary>Test/rollback hook: runs the M1/G1 wave-and-card loop even though the scene has a normal path. READY only.</summary>
        public void UseLegacyWaveLoop()
        {
            if (State != RunState.Ready || Session != null && !Session.IsTerminal) return;
            path = null;
            ApplySource();
            EnterReady();
        }

        void ApplyLevelSource()
        {
            levelWaves.Clear();
            var lv = ActiveLevel;
            string problems;
            UnityEngine.Object context;
            if (lv != null)
            {
                levelWaves.AddRange(lv.EnabledWaves());
                spawner.entrySeparationDegrees = lv.rules.entrySeparationDegrees;
                scheduler.rules = lv.rules;
                if (lv.rules.seed != 0)
                {
                    scheduler.SetSeed(lv.rules.seed);
                    spawner.SetSeed(lv.rules.seed + 1);
                    cards.SetSeed(lv.rules.seed + 2);
                }
                problems = lv.Validate();
                context = lv;
                health.DamageResolver = lv.DamageFor;
                if (spawner.cannons != null) spawner.cannons.Build(lv);
                if (!IsPathMode && lv.objective.type != ObjectiveType.Survival)
                    Debug.LogWarning($"[RunStateMachine] '{lv.displayName}' has a {lv.objective.type} objective; the legacy wave loop plays it as Survival.", lv);
            }
            else
            {
                health.DamageResolver = null;
                if (spawner.cannons != null) spawner.cannons.Clear();
                spawner.entrySeparationDegrees = schedule.entrySeparationDegrees;
                scheduler.rules = new LevelRules();
                problems = schedule.Validate();
                context = schedule;
            }
            if (problems.Length > 0) Debug.LogError($"[RunStateMachine] Wave source problems:\n{problems}", context);
        }

        void Update()
        {
            switch (State)
            {
                case RunState.Ready:
                    if (input.CurrentMode == InputRouter.Mode.Gameplay && input.Begin.WasPressedThisFrame()) BeginTrial();
                    break;
                case RunState.Intro:
                    if (PresentationHeld) break; // a narrative beat (episode open) holds the countdown; nothing spawns in Intro
                    if (TickContractOfferHold()) break; // TNC-INTEG-003 F04: an undecided Contract offer holds (waitForDecision only; RunStateMachine.ContractHold.cs)
                    IntroRemaining -= Time.deltaTime; // scaled: pause stops the countdown
                    if (IntroRemaining <= 0f) BeginLive();
                    break;
                case RunState.Wave:
                    if (IsPathMode) TickLive();
                    else
                    {
                        WaveElapsed += Time.deltaTime;
                        AttemptSeconds += Time.deltaTime;
                        if (WaveElapsed >= WaveDuration) CompleteWave();
                    }
                    break;
                case RunState.Resolve:
                    if (pause.IsPaused || PresentationHeld) break;
                    if (Session != null && Session.HasPendingCommit)
                    {
                        commitRetryTimer -= Time.unscaledDeltaTime;
                        if (commitRetryTimer <= 0f) RetryPendingCommit();
                        break;
                    }
                    resolveRemaining -= Time.unscaledDeltaTime; // the world is frozen; the banner runs on real time
                    if (resolveRemaining <= 0f) FinishResolve();
                    break;
                case RunState.Intermission:
                    if (!pause.IsPaused && ModalInputArmed) ReadIntermissionKeys(); // ModalInputArmed is false during a narrative hold
                    break;
                case RunState.Defeat:
                case RunState.Victory:
                case RunState.FinaleResult:
                    // While the finale offer is open only its own buttons decide (ENTER NOW / NOT YET), never the Continue key.
                    if (!pause.IsPaused && ResultDismissable && !FinaleOffered && input.MenuRestart.WasPressedThisFrame()) Retry();
                    break;
            }
        }

        // ---- narrative presentation hold (GDD §3.4) ----

        /// <summary>
        /// A narrative beat is on screen. The current state's clocks (Intro countdown, Resolve banner) and menu inputs wait
        /// (<see cref="ModalInputArmed"/> and <see cref="ResultDismissable"/> read false), and gameplay input is off. Only safe
        /// states can hold: never Wave (hazards live) or Ending (it is its own presentation).
        /// </summary>
        public bool PresentationHeld { get; private set; }
        RunState heldState;
        InputRouter.Mode heldMode;
        bool heldPlayerInput;

        public bool HoldForPresentation()
        {
            if (PresentationHeld) return true;
            if (State == RunState.Wave || State == RunState.Ending || State == RunState.Cards) return false;
            PresentationHeld = true;
            heldState = State;
            heldMode = input.CurrentMode;
            heldPlayerInput = player.InputEnabled;
            input.SetMode(InputRouter.Mode.Menu);
            player.InputEnabled = false;
            return true;
        }

        /// <summary>Ends the hold. If the state is unchanged its input comes back and its menu re-arms, so the confirm that
        /// closed the beat can't also act on the screen underneath; if the state moved on, that state's own input stands.</summary>
        public void ReleasePresentation()
        {
            if (!PresentationHeld) return;
            PresentationHeld = false;
            if (State != heldState) return;
            input.SetMode(heldMode);
            player.InputEnabled = heldPlayerInput;
            stateEnteredUnscaled = Time.unscaledTime;
        }

        /// <summary>READY → Wave 1 (legacy) or Run Start → first minigame intro (normal path). Ignored in any other state.</summary>
        public void BeginTrial()
        {
            if (State != RunState.Ready) return;
            if (IsPathMode) StartRun();
            else BeginWave(0);
        }

        /// <summary>
        /// Ends the current wave (timer expiry, or QA F6). Legacy: next wave via the card menu, or Victory after the last.
        /// Normal path: the minigame's next wave starts at once (the objective, not the waves, ends a minigame).
        /// </summary>
        public void CompleteWave()
        {
            if (State != RunState.Wave) return;
            if (IsPathMode) { AdvanceWaveInMinigame(); return; }
            scheduler.Stop();
            registry.ClearAll(); // plan D3: wave-end hazards are cleared at once and can't hit
            WavesCompleted = WaveIndex + 1;
            if (WaveIndex >= WaveCount - 1)
            {
                EndAttempt(RunState.Victory);
                return;
            }
            var cardEvent = ActiveLevel != null ? ActiveLevel.powerUps.EventAfter(WaveIndex) : null;
            if (cardEvent != null && !cardEvent.enabled)
            {
                BeginWave(WaveIndex + 1); // authored: no menu after this wave
                return;
            }
            FreezeForMenu();
            SetState(RunState.Cards);
            if (cardEvent != null) cards.Present(cardEvent.pool, cardEvent.guaranteed, cardEvent.cardsPerMenu);
            else cards.Present();
        }

        /// <summary>Restarts. On the normal path this abandons an unfinished run, which forfeits its carried cash.</summary>
        public void Retry() => restart.Restart();

        void BeginWave(int index)
        {
            WaveIndex = index;
            WaveElapsed = 0f;
            scheduler.Begin(WaveAt(index));
            SetState(RunState.Wave);
        }

        void OnCardChosen(CardDefinition _)
        {
            if (State != RunState.Cards) return;
            Unfreeze();
            BeginWave(WaveIndex + 1);
        }

        void OnDefeated(HazardDefinition finalHazard)
        {
            contractHost?.Cancel(ContractModifierExit.Defeat);
            if (IsPathMode && Session != null && Session.InFinale)
            {
                // Zero Health in the finale: FinaleOutcomeCommitted(Failed). Never a RunDeath against the settled path.
                FinalHazard = finalHazard;
                FinalCause = health.LastDamageCause;
                ResolveFinale(false, FinalCause);
                return;
            }
            if (IsPathMode && Session != null)
            {
                // Zero Health ends the run at once (§4.3.1), from Live or from a fatal objective penalty in Resolve.
                // A committed outcome is final: the session ignores a second terminal request.
                if (Session.IsTerminal) return;
                FinalHazard = finalHazard;
                FinalCause = health.LastDamageCause;
                var r = Session.PlayerDied(FinalCause);
                if (r != null && r.Reason == RejectReason.CommitPending)
                {
                    // Unreachable in play (no damage in Resolve), but never end the run over an unsaved payout / bank.
                    Debug.LogError("[RunStateMachine] Zero Health while a commit is pending; holding the run until it is saved.");
                    return;
                }
                if (r == null || !r.IsApplied) Debug.LogError($"[RunStateMachine] Death forfeit not applied: {r?.Status} {r?.Reason}");
                EndPathRun(RunState.Defeat);
                return;
            }

            // QA spawns can hit in READY. Hazards can't hit during cards, but penalty damage can (GDD Rev 2 §5.5), and
            // zero Health ends the run at once (§4.3.1): close the menu first so no card can be taken at 0 Health.
            // Results are final: a terminal state already reached stays (whichever happens first wins).
            if (State == RunState.Cards)
            {
                cards.CloseOffer();
                Unfreeze();
            }
            else if (State != RunState.Wave && State != RunState.Ready) return;
            FinalHazard = finalHazard;
            FinalCause = health.LastDamageCause;
            scheduler.Stop();
            registry.ClearAll();
            EndAttempt(RunState.Defeat);
        }

        void EndAttempt(RunState result)
        {
            spawner.spawningEnabled = false;
            player.InputEnabled = false;
            input.SetMode(InputRouter.Mode.Menu);
            SetState(result);
        }

        // ---------------- normal path ----------------

        /// <summary>
        /// The economy over the saved profile (G3) — created on first use, so the shop can use it before the first run.
        /// Without a <see cref="profileHost"/> the profile is in memory for this session only (G2 behaviour).
        /// </summary>
        public EconomyService EnsureEconomy()
        {
            if (Economy != null) return Economy;
            if (economyConfig == null)
            {
                var bal = balanceSettings != null ? balanceSettings : path != null ? path.balance : null;
                economyConfig = bal != null ? bal.ToEconomyConfig() : new EconomyConfig();
            }
            if (profileHost != null && profileHost.Service != null) profile = profileHost.Service;
            else
            {
                profile = new ProfileService(new MemoryProfileStore());
                profile.Load();
            }
            var upgrades = progression != null ? progression.ToUpgradeCatalog() : UpgradeCatalog.CreateTemp();
            var contracts = progression != null ? progression.ToContractCatalog() : ContractCatalog.CreateTemp();
            Economy = new EconomyService(profile, upgrades, contracts, economyConfig);
            return Economy;
        }

        /// <summary>The upgrade catalog the economy uses (shop display).</summary>
        public UpgradeCatalog UpgradeCatalogInUse => progression != null ? progression.ToUpgradeCatalog() : UpgradeCatalog.CreateTemp();
        public ContractCatalog ContractCatalogInUse => progression != null ? progression.ToContractCatalog() : ContractCatalog.CreateTemp();
        public ProfileService Profile { get { EnsureEconomy(); return profile; } }

        void StartRun()
        {
            if (profileHost != null && !profileHost.IsAvailable)
            {
                string why = "Your save file could not be opened, so a run can't start (progress could not be saved). " + profileHost.LoadResult?.Message;
                Debug.LogError("[RunStateMachine] " + why);
                RunStartRefused?.Invoke(why);
                return;
            }
            EnsureEconomy();
            var terms = new List<MinigameTerms>();
            foreach (var m in minigames) terms.Add(m.ToMinigameTerms());
            var mods = Economy.GetRunStartModifiers();
            var session = new RunSession(Economy, economyConfig, balance, terms, Guid.NewGuid().ToString("N"), mods.PermanentLuck, FinaleConfigured);
            var r = session.Start();
            if (!r.IsApplied)
            {
                Debug.LogError($"[RunStateMachine] Run start refused: {r.Status} {r.Reason}");
                RunStartRefused?.Invoke($"Run start refused: {r.Reason}");
                return;
            }
            ApplyRunStartModifiers(mods);
            Session = session;
            AttemptSeconds = 0f;
            WavesCompleted = 0;
            FinalHazard = null;
            FinalCause = "";
            LastFeedback = new IntermissionFeedback();
            RunStarted?.Invoke();
            EnterIntro();
        }

        /// <summary>
        /// Run Start (GDD §5.1): Health at the upgraded maximum, permanent move-speed multiplier, Contract Guard charges
        /// (capped). Starter cash and permanent Luck are applied by the economy / session.
        /// </summary>
        void ApplyRunStartModifiers(RunStartModifiers mods)
        {
            LastRunModifiers = mods;
            health.MaxHealthBonus = mods.MaxHealthBonus;
            health.ResetForAttempt();
            player.permanentSpeedMultiplier = (float)mods.MoveSpeedMultiplier;
            for (int i = 0; i < mods.ProtectionCharges; i++)
                if (!health.AddGuardCharge()) break;
        }

        void EnterIntro() => EnterIntroFor(minigames[Session.Index], balanceSettings.introSeconds + (ChestOfferedThisMinigame ? ChestSettings.extraIntroSeconds : 0f)
            + (contractHost != null ? contractHost.ExtraIntroSecondsFor(Session.Index, levelOverride != null, minigames[Session.Index].ToObjectiveSpec().type.ToString(), minigames[Session.Index].ToObjectiveSpec()) : 0f));

        /// <summary>Intro of a minigame or of the finale: objective and objective world built, nothing spawns, no timers.</summary>
        void EnterIntroFor(DeathDebtLevelDefinition level, float introSeconds)
        {
            currentMinigame = level;
            ApplyLevelSource();
            WaveIndex = -1;
            WaveElapsed = 0f;
            wavesExhausted = false;
            ObjectiveSpec spec = currentMinigame.ToObjectiveSpec();
            // TNC-INTEG-003: an external-ruleset level (race) never throws here and never falls back to Survival.
            try { Objective = currentMinigame.UsesExternalRuleset ? CreateExternalObjective(currentMinigame, spec) : CreateObjective(spec); }
            catch (ArgumentException e)
            {
                // Validation already reported it; play it as Survival over its waves so the run can't stall.
                Debug.LogError($"[RunStateMachine] '{currentMinigame.displayName}': {e.Message} — playing it as Survival.", currentMinigame);
                spec = new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = Mathf.Max(1f, currentMinigame.TotalWaveSeconds()) };
                Objective = ObjectiveFactory.Create(spec);
            }
            objectiveWorld.Build(currentMinigame, spec);
            objectiveWorld.TryCollect = TryCollectItem;
            health.AcceptHazardHits = false;
            spawner.spawningEnabled = true;
            IntroRemaining = introSeconds;
            if (contractHost != null) contractHost.OnIntro(Session != null ? Session.Index : 0, spec.type.ToString(), Session != null && Session.InFinale || levelOverride != null, spec); // Finale and one-level previews never offer a Contract
            Unfreeze();
            SetState(RunState.Intro);
        }

        // ---- reward chest (G3, GDD §5.4.1) ----

        /// <summary>The path's chest settings when a chest is enabled (normal path only; never in a one-level preview).</summary>
        public RewardChestSettings ChestSettings =>
            IsPathMode && levelOverride == null && path != null && path.rewardChest != null && path.rewardChest.enabled ? path.rewardChest : null;

        /// <summary>This minigame is the chest's minigame and the chest is still unclaimed this run.</summary>
        public bool ChestOfferedThisMinigame =>
            ChestSettings != null && Session != null && !Session.IsTerminal && Session.Index == ChestSettings.minigameNumber - 1
            && !Session.HasClaimedChest(ChestSettings.chestId);

        /// <summary>The chest can be opened right now (its minigame's intro or live, not paused).</summary>
        public bool ChestClaimable => ChestOfferedThisMinigame && (State == RunState.Intro || State == RunState.Wave) && !pause.IsPaused;

        /// <summary>
        /// Opens the chest: draws one eligible card (rarity weighted by effective Luck, stack caps respected), claims the
        /// chest once for this run and grants the card free. No money moves. Refused (card null) outside the window, after
        /// the claim, or when no card is eligible (the chest then stays closed).
        /// </summary>
        public TransactionResult ClaimChest(out CardDefinition card)
        {
            card = null;
            var cs = ChestSettings;
            string id = cs != null ? cs.chestId : "chest";
            TransactionResult r;
            if (cs == null || Session == null) r = new TransactionResult(id, TransactionStatus.Rejected, RejectReason.WrongPhase);
            else if (Session.HasClaimedChest(cs.chestId)) r = new TransactionResult(id, TransactionStatus.Duplicate, RejectReason.AlreadyClaimed);
            else if (!ChestClaimable) r = new TransactionResult(id, TransactionStatus.Rejected, RejectReason.WrongPhase);
            else
            {
                IReadOnlyList<CardDefinition> pool = cs.cardPool != null && cs.cardPool.Count > 0 ? cs.cardPool : cards.pool;
                var drawn = cards.DrawFrom(pool, 1, balance.Rarity, Session.EffectiveLuck);
                if (drawn.Count == 0) r = new TransactionResult(id, TransactionStatus.Rejected, RejectReason.NotEligible);
                else
                {
                    r = Session.ClaimChest(cs.chestId, drawn[0].id);
                    if (r.IsApplied)
                    {
                        card = drawn[0];
                        if (!cards.Grant(card)) Debug.LogError($"[RunStateMachine] Chest card '{card.displayName}' could not be applied.", card);
                    }
                }
            }
            ChestClaimed?.Invoke(card, r);
            return r;
        }

        void BeginLive()
        {
            if (State != RunState.Intro) return;
            if (Session.InFinale ? !Session.BeginFinaleLive() : !Session.BeginLive()) return;
            ApplyContractClock();
            Objective.Begin();
            objectiveWorld.Detecting = true;
            contractHost?.OnLive(); // before hits are accepted: an undecided offer lapses, a confirmed one starts counting
            health.AcceptHazardHits = true;
            if (WaveCount > 0) BeginWave(0);
            else
            {
                wavesExhausted = true;
                SetState(RunState.Wave);
            }
        }

        /// <summary>
        /// CC-05: a confirmed Game Clock Contract swaps in the objective built from the scaled COPY of the spec, once, before the
        /// objective starts (the authored asset is never changed). If it cannot be built the Contract is cancelled, so no bonus is
        /// ever paid for a clock that was not actually shortened.
        /// </summary>
        void ApplyContractClock()
        {
            var scaled = contractHost != null ? contractHost.ScaledObjectiveForLive() : null;
            if (scaled == null) return;
            try { Objective = CreateObjective(scaled); }
            catch (ArgumentException e)
            {
                Debug.LogError("[RunStateMachine] Contract Game Clock could not be applied; Contract cancelled: " + e.Message);
                contractHost.Cancel(ContractModifierExit.Cancellation);
            }
        }

        void TickLive()
        {
            float dt = Time.deltaTime;
            WaveElapsed += dt;
            AttemptSeconds += dt;
            if (!wavesExhausted && WaveElapsed >= WaveDuration) AdvanceWaveInMinigame();
            Objective.Tick(dt, new ObjectiveFrame(objectiveWorld.OccupiedZoneIds));
            if (Objective.Status == ObjectiveStatus.Succeeded || Objective.Status == ObjectiveStatus.Failed) ResolveMinigame();
        }

        void AdvanceWaveInMinigame()
        {
            if (wavesExhausted) return;
            scheduler.Stop();
            WavesCompleted++;
            if (WaveIndex + 1 < WaveCount)
            {
                WaveIndex++;
                WaveElapsed = 0f;
                scheduler.Begin(WaveAt(WaveIndex));
            }
            else wavesExhausted = true; // hazards in flight finish; the objective decides when the minigame ends
        }

        bool TryCollectItem(string itemId)
        {
            if (State != RunState.Wave || Objective == null || Objective.Status != ObjectiveStatus.Running) return false;
            int before = CollectedCount(Objective.Progress);
            Objective.ReportItemCollected(itemId);
            return CollectedCount(Objective.Progress) > before;
        }

        static int CollectedCount(ObjectiveProgress p)
        {
            int n = p.Collected;
            foreach (var c in p.Children) n += CollectedCount(c);
            return n;
        }

        /// <summary>
        /// Live → Resolve: stop the minigame, commit its payout or penalty, apply any penalty Health damage (which may end
        /// the run), then let the session decide: intermission, or on the last minigame the victory bank.
        /// </summary>
        void ResolveMinigame()
        {
            bool success = Objective.Status == ObjectiveStatus.Succeeded;
            if (Session.InFinale) { ResolveFinale(success, success ? "" : $"Objective failed — {currentMinigame.displayName}"); return; }
            // Freeze the Contract evidence first: before hazards are cleared, any objective penalty is applied, or any transition.
            var contractResult = contractHost != null ? contractHost.Freeze(success) : null;
            StopMinigameWorld();
            var res = IsExternalStage ? ResolveExternalObjective(success, contractResult) // TNC-INTEG-003: race bonus XOR Contract, one payout
                : contractResult != null
                ? Session.ResolveObjective(success, health.Max, health.Current, contractResult.Outcome, contractHost.Multiplier)
                : Session.ResolveObjective(success, health.Max, health.Current);
            if (res == null) return;
            if (res.HealthPenalty != null)
            {
                var rules = new PenaltyApplication
                {
                    canKill = res.HealthPenalty.CanKill,
                    ignoresInvulnerability = res.HealthPenalty.IgnoresInvulnerability,
                    startsInvulnerability = res.HealthPenalty.StartsInvulnerability,
                };
                health.ApplyPenaltyDamage(res.HealthPenalty.Damage, $"Objective penalty — {currentMinigame.displayName}", rules);
            }
            if (Session.IsTerminal) return; // the penalty was fatal: OnDefeated already committed the death
            if (!Session.HasPendingCommit)
            {
                Session.CompleteResolve(health.Current);
                if (Session.Outcome == RunOutcome.Death) { EndPathRun(RunState.Defeat); return; }
                if (Session.Outcome == RunOutcome.NormalPathVictory) SealOutcome();
            }
            commitRetryDelay = commitRetrySeconds;
            commitRetryTimer = commitRetryDelay;
            CommitRetryCount = 0;
            if (Session.HasPendingCommit)
                Debug.LogWarning($"[RunStateMachine] {Session.Pending} could not be saved ({profile?.LastSaveError}); holding the run and retrying.");
            resolveRemaining = balanceSettings.resolveSeconds;
            FreezeForMenu();
            SetState(RunState.Resolve);
            if (Session.HasPendingCommit) CommitStatusChanged?.Invoke();
        }

        /// <summary>
        /// G3: retries the pending payout / victory bank now (also called automatically with backoff while in Resolve).
        /// Once it is saved the resolve continues exactly as if the first save had worked.
        /// </summary>
        public TransactionResult RetryPendingCommit()
        {
            if (Session == null || !Session.HasPendingCommit || State != RunState.Resolve) return null;
            var kind = Session.Pending;
            var r = Session.RetryPendingCommit();
            CommitRetryCount++;
            if (Session.HasPendingCommit)
            {
                commitRetryDelay = Mathf.Min(commitRetryMaxSeconds, commitRetryDelay * 2f);
                commitRetryTimer = commitRetryDelay;
                Debug.LogWarning($"[RunStateMachine] Retry {CommitRetryCount}: {kind} still not saved ({profile?.LastSaveError}); next try in {commitRetryDelay:0.#}s.");
            }
            else
            {
                Debug.Log($"[RunStateMachine] {kind} saved after {CommitRetryCount} retr{(CommitRetryCount == 1 ? "y" : "ies")}.");
                if (kind == PendingCommit.Payout) Session.CompleteResolve(health.Current); // the last minigame's bank may now pend in turn
                if (Session.Outcome == RunOutcome.NormalPathVictory) SealOutcome();
                if (Session.HasPendingCommit) commitRetryTimer = commitRetryDelay;
                else resolveRemaining = balanceSettings.resolveSeconds;
            }
            CommitStatusChanged?.Invoke();
            return r;
        }

        void FinishResolve()
        {
            if (Session.Finale == FinaleStage.Won) { EndPathRun(RunState.Ending); return; }
            if (Session.Finale == FinaleStage.Failed) { EndPathRun(RunState.FinaleResult); return; }
            if (Session.Outcome == RunOutcome.NormalPathVictory) { EndPathRun(RunState.Victory); return; }
            if (Session.Phase != RunPhase.Intermission) return;
            offers.Clear();
            offers.AddRange(cards.DrawOffers(balance.OffersPerIntermission, balance.Rarity, Session.EffectiveLuck));
            LastFeedback = new IntermissionFeedback();
            LastHealed = 0;
            FreezeForMenu();
            SetState(RunState.Intermission);
            IntermissionChanged?.Invoke();
        }

        void StopMinigameWorld()
        {
            scheduler.Stop();
            registry.ClearAll();
            objectiveWorld.Detecting = false;
            health.AcceptHazardHits = false;
        }

        /// <summary>The outcome is committed: Health is sealed, run cards expire (GDD §8.1), the world is cleared.
        /// TNC-FINAL-001 A02 (<see cref="KeepRunCardsThroughFinale"/>): a normal-path Victory whose Final Gauntlet is offered keeps the
        /// run's cards and remaining Guard charges; they expire when the finale resolves, on Restart or at the next run's start.</summary>
        void SealOutcome()
        {
            bool keep = KeepsCardsIntoFinale;
            health.Seal(keep);
            health.AcceptHazardHits = false;
            scheduler.Stop();
            registry.ClearAll();
            objectiveWorld.Clear();
            if (keep)
            {
                CardsKeptIntoFinale++;
                Debug.Log($"[RunStateMachine] Victory bank: {cards.Picked.Count} run card pick(s) and {health.GuardCharges} Guard charge(s) carried into the Final Gauntlet (A02).");
            }
            else cards.ResetForAttempt();
        }

        /// <summary>
        /// TNC-FINAL-001 A02 (HCD mandatory gate; opt-in, default false = production rule unchanged): power-ups bought in the
        /// shops stay active through the Final Gauntlet. Set by the TNC A7 director for its sequence at every run start.
        /// </summary>
        public bool KeepRunCardsThroughFinale { get; set; }
        bool KeepsCardsIntoFinale => KeepRunCardsThroughFinale && Session != null && Session.Outcome == RunOutcome.NormalPathVictory
                                     && Session.Finale == FinaleStage.Offered;
        /// <summary>QA: victory banks that kept the run's cards for the finale.</summary>
        public int CardsKeptIntoFinale { get; private set; }

        void EndPathRun(RunState result)
        {
            contractHost?.Cancel(ContractModifierExit.PathExit);
            SealOutcome();
            pause.AllowPauseFromMenu = false;
            Time.timeScale = 1f;
            EndAttempt(result);
        }

        // ---- final gauntlet (G4, GDD §5.7) ----

        /// <summary>This path has a finale (never in a one-level Level Editor preview).</summary>
        public bool FinaleConfigured => IsPathMode && levelOverride == null && path != null && path.finale != null;
        /// <summary>The Run Result is showing the finale offer (normal path banked, FinalUnlocked).</summary>
        public bool FinaleOffered => State == RunState.Victory && Session != null && Session.FinaleOffered;
        /// <summary>The finale is being played (intro or live).</summary>
        public bool InFinale => Session != null && Session.InFinale;
        public DeathDebtLevelDefinition FinaleLevel => path != null ? path.finale : null;
        /// <summary>Health the finale was entered with: the path's remaining Health (PROVISIONAL default; no Heal, see G4 report).</summary>
        public int FinaleEntryHealth { get; private set; }

        /// <summary>
        /// ENTER NOW: the finale level plays in the same arena at the Health the normal path ended with (no refill; run
        /// cards already expired at the bank, unless <see cref="KeepRunCardsThroughFinale"/> kept them). Its intro → live → resolve reuse the minigame states; the result is the
        /// Ending (won) or the FinaleResult screen (failed). False unless the offer is open and armed.
        /// </summary>
        public bool EnterFinale()
        {
            if (!FinaleOffered || !ResultDismissable || pause.IsPaused || !Session.EnterFinale()) return false;
            health.Unseal();
            FinaleEntryHealth = health.Current;
            FinalHazard = null;
            FinalCause = "";
            Debug.Log($"[RunStateMachine] Final gauntlet '{path.finale.displayName}' entered at HP {health.Current}/{health.Max}.");
            EnterIntroFor(path.finale, path.finaleIntroSeconds);
            FinaleChanged?.Invoke();
            return true;
        }

        /// <summary>NOT YET: the offer closes; the Run Result's CONTINUE goes on to the shop. The next completed path offers it again.</summary>
        public bool DeclineFinale()
        {
            if (!FinaleOffered || !ResultDismissable || pause.IsPaused || !Session.DeclineFinale()) return false;
            stateEnteredUnscaled = Time.unscaledTime; // re-arm, so the same press can't also confirm CONTINUE
            FinaleChanged?.Invoke();
            return true;
        }

        void ResolveFinale(bool won, string cause)
        {
            // Zero Health also counts in the finale intro (scripted / penalty damage; G4-QA-D1): Failed, never a later Won.
            if (!Session.InFinale || won && Session.Finale != FinaleStage.Live) return;
            StopMinigameWorld();
            var r = Session.ResolveFinale(won, cause);
            if (r == null) return;
            if (!r.IsApplied && !r.IsDuplicate && !Session.HasPendingCommit)
                Debug.LogError($"[RunStateMachine] Finale outcome not applied: {r.Status} {r.Reason}");
            SealOutcome();
            commitRetryDelay = commitRetrySeconds;
            commitRetryTimer = commitRetryDelay;
            CommitRetryCount = 0;
            if (Session.HasPendingCommit)
                Debug.LogWarning($"[RunStateMachine] Finale outcome could not be saved ({profile?.LastSaveError}); holding and retrying.");
            resolveRemaining = balanceSettings.resolveSeconds;
            FreezeForMenu();
            SetState(RunState.Resolve);
            FinaleChanged?.Invoke();
            if (Session.HasPendingCommit) CommitStatusChanged?.Invoke();
        }

        /// <summary>The ending's last card was dismissed: back to READY (the front end then shows the Title).</summary>
        public bool CompleteEnding()
        {
            if (State != RunState.Ending) return false;
            CompleteEndingCount++;
            Retry();
            return true;
        }

        /// <summary>How many times <see cref="CompleteEnding"/> handed back (QA: one confirm must complete it exactly once).</summary>
        public int CompleteEndingCount { get; private set; }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
        /// <summary>
        /// QA fixture only (<c>-ddEndingFixture</c>; development builds and the Editor, never a release build): opens the ending
        /// from READY without playing the finale, so its page input can be driven through the real UI in seconds. Touches no
        /// profile, economy or transaction state; completing it returns to READY like the real ending.
        /// </summary>
        public bool QAOpenEndingFixture()
        {
            if (State != RunState.Ready || path == null || path.ending == null) return false;
            FreezeForMenu();
            SetState(RunState.Ending);
            return true;
        }
#endif

        // ---- intermission requests (UI buttons and keys) ----

        /// <summary>
        /// TNC-FINAL-001 (D-A7-07, opt-in, default false = production keys unchanged): three offers on [1] [2] [3], [4] Repay Half,
        /// [5] Repay All, [6] Save. Set by the TNC A7 director when it applies the A7 path and cleared when it is disabled.
        /// </summary>
        public static bool ThreeOfferKeyLayout;

        void ReadIntermissionKeys()
        {
            bool three = ThreeOfferKeyLayout;
            if (input.MenuCards[0].WasPressedThisFrame()) BuyOffer(0);
            else if (input.MenuCards[1].WasPressedThisFrame()) BuyOffer(1);
            else if (input.MenuCards[2].WasPressedThisFrame()) { if (three) BuyOffer(2); else Repay(IntermissionAction.RepayHalf); }
            else if (input.MenuChoice4.WasPressedThisFrame()) Repay(three ? IntermissionAction.RepayHalf : IntermissionAction.RepayAll);
            else if (input.MenuChoice5.WasPressedThisFrame()) { if (three) Repay(IntermissionAction.RepayAll); else SaveCash(); }
            else if (three && input.MenuChoice6 != null && input.MenuChoice6.WasPressedThisFrame()) SaveCash();
            else if (input.MenuHeal.WasPressedThisFrame()) BuyHeal();
            else if (input.MenuShopContinue != null && input.MenuShopContinue.WasPressedThisFrame())
            {
                // TNC-FINAL-001 A02: C / gamepad North always means Continue (no UI button owns it); same-frame guard as Enter.
                if (ShopActedThisFrame) ContinueKeySuppressedSameFrame++;
                else ContinueRun();
            }
            else if (input.MenuContinue.WasPressedThisFrame() && !(UiOwnsSubmit?.Invoke() ?? false))
            {
                if (ShopActedThisFrame) ContinueKeySuppressedSameFrame++;
                else ContinueRun();
            }
        }

        // TNC-INTEG-004 (D-16): the frame of the last shop action (buy / repay / save / heal, from a key or a UI button). The
        // Continue KEY ignores a press in that same frame, so one Enter / South press can never both act and leave the shop,
        // whatever order UI Toolkit, the HUD (which moves focus to CONTINUE after an action) and this Update run in.
        int lastShopActionFrame = -1;
        bool ShopActedThisFrame => lastShopActionFrame == Time.frameCount;
        /// <summary>QA: Continue key presses ignored because a shop action used the same press (D-16 guard).</summary>
        public int ContinueKeySuppressedSameFrame { get; private set; }

        /// <summary>Set by the HUD: true when a focused UI button owns Enter (the Continue key must not also fire).</summary>
        public Func<bool> UiOwnsSubmit { get; set; }

        bool IntermissionOpen(IntermissionAction action)
        {
            if (State != RunState.Intermission || Session == null) return false;
            if (ModalInputArmed && !pause.IsPaused) return true;
            Feedback(action, null, null, "input not armed");
            return false;
        }

        /// <summary>BUY offer <paramref name="index"/> (primary choice). The card applies only when the payment commits.</summary>
        public TransactionResult BuyOffer(int index)
        {
            if (!IntermissionOpen(IntermissionAction.Buy) || index < 0 || index >= offers.Count) return null;
            var card = offers[index];
            TransactionResult r;
            if (BuyRequiresEligibilityCheck(Session, card.id) && !cards.IsEligible(card)) // F05: every purchase when multi-purchase is on
                r = new TransactionResult(card.id, TransactionStatus.Rejected, RejectReason.NotEligible);
            else
            {
                r = Session.Buy(card.id, card.price);
                if (r.IsApplied && !cards.Grant(card))
                    Debug.LogError($"[RunStateMachine] Paid for '{card.displayName}' but it could not be applied.", card);
            }
            if (r.IsApplied && Session.RepeatBuysPerVisit) RefreshUnusableOffers();
            Feedback(IntermissionAction.Buy, r, card);
            return r;
        }

        /// <summary>
        /// TNC-FINAL-001 A02 (HCD §4; repeat buys only): when EVERY offer has become unusable (its effect can't apply any more, e.g.
        /// Guard full, a one-off owned, a mining card at its verified capacity) the slots are refilled, free, from the same eligible
        /// pool. No reroll cost and no new cards. Nothing changes while at least one offer can still be bought.
        /// </summary>
        void RefreshUnusableOffers()
        {
            if (offers.Count == 0) return;
            foreach (var o in offers) if (o != null && cards.IsEligible(o)) return;
            var rest = new List<CardDefinition>();
            foreach (var c in cards.pool) if (c != null && !offers.Contains(c)) rest.Add(c);
            var fresh = cards.DrawFrom(rest, offers.Count, balance.Rarity, Session.EffectiveLuck);
            if (fresh.Count == 0) return;
            int k = 0;
            for (int i = 0; i < offers.Count && k < fresh.Count; i++) offers[i] = fresh[k++];
            OffersRefreshed++;
            Debug.Log($"[RunStateMachine] All shop offers were unusable: {k} slot(s) refilled from the eligible pool (A02).");
        }

        /// <summary>QA: how often the shop refilled all-unusable offers.</summary>
        public int OffersRefreshed { get; private set; }

        /// <summary>REPAY half or all of the carried cash (primary choice).</summary>
        public TransactionResult Repay(IntermissionAction which)
        {
            if (!IntermissionOpen(which)) return null;
            long cash = Session.CarriedCash;
            long amount = which == IntermissionAction.RepayAll ? cash : cash / 2;
            var r = amount > 0
                ? Session.Repay(amount)
                : Session.Choice != PrimaryChoice.None && !Session.MultiPurchase
                    ? Session.Repay(1) // reports ChoiceAlreadyMade
                    : new TransactionResult("repay", TransactionStatus.Rejected, RejectReason.NothingToRepay);
            Feedback(which, r, null);
            return r;
        }

        /// <summary>SAVE: keep the carried cash (primary choice).</summary>
        public TransactionResult SaveCash()
        {
            if (!IntermissionOpen(IntermissionAction.Save)) return null;
            var r = Session.Save();
            Feedback(IntermissionAction.Save, r, null);
            return r;
        }

        /// <summary>The guaranteed Heal: once per intermission at the run's fixed price, clamped to max Health.</summary>
        public TransactionResult BuyHeal()
        {
            if (!IntermissionOpen(IntermissionAction.Heal)) return null;
            int amount = Session.HealAmount;
            var r = Session.BuyHeal(health.Current, health.Max);
            LastHealed = r.IsApplied ? health.Heal(amount) : 0;
            Feedback(IntermissionAction.Heal, r, null);
            return r;
        }

        /// <summary>Leaves the intermission for the next minigame. Needs the primary choice (SAVE counts).</summary>
        public bool ContinueRun()
        {
            if (State != RunState.Intermission || Session == null || !ModalInputArmed || pause.IsPaused) return false;
            if (!Session.ContinueToNext())
            {
                Feedback(IntermissionAction.None, null, null, "choose first");
                return false;
            }
            offers.Clear();
            if (Session.Phase == RunPhase.Resolve || Session.Phase == RunPhase.RunResult)
            {
                // TNC-FINAL-001 D-F-05: the final shop after the last minigame: the victory was just banked (or pends a save
                // retry); the Resolve state finishes it exactly like a last-minigame resolve (→ Victory → the finale offer).
                commitRetryDelay = commitRetrySeconds;
                commitRetryTimer = commitRetryDelay;
                CommitRetryCount = 0;
                resolveRemaining = 0.2f;
                SetState(RunState.Resolve);
                if (Session.HasPendingCommit)
                {
                    Debug.LogWarning($"[RunStateMachine] {Session.Pending} could not be saved ({profile?.LastSaveError}); holding the run and retrying.");
                    CommitStatusChanged?.Invoke();
                }
                else if (Session.Outcome != RunOutcome.NormalPathVictory)
                    Debug.LogError($"[RunStateMachine] Final shop Continue did not bank the victory (outcome {Session.Outcome}).");
                return true;
            }
            EnterIntro();
            return true;
        }

        void Feedback(IntermissionAction action, TransactionResult r, CardDefinition card, string note = "")
        {
            if (action != IntermissionAction.None && r != null) lastShopActionFrame = Time.frameCount; // D-16 (INTEG-004)
            LastFeedback = new IntermissionFeedback { action = action, result = r, card = card, healed = LastHealed, note = note };
            IntermissionChanged?.Invoke();
        }

        // ---------------- shared ----------------

        void FreezeForMenu()
        {
            Time.timeScale = 0f;
            player.InputEnabled = false;
            input.SetMode(InputRouter.Mode.Menu);
            pause.AllowPauseFromMenu = true;
        }

        void Unfreeze()
        {
            pause.AllowPauseFromMenu = false;
            Time.timeScale = 1f;
            player.InputEnabled = true;
            input.SetMode(InputRouter.Mode.Gameplay);
        }

        // Closing the pause menu restores gameplay defaults; re-apply this state's menu mode on top.
        void OnPausedChanged(bool paused)
        {
            if (paused) return;
            if (State == RunState.Cards || State == RunState.Resolve || State == RunState.Intermission) FreezeForMenu();
            else if (IsShowingResults || State == RunState.Ending)
            {
                player.InputEnabled = false;
                input.SetMode(InputRouter.Mode.Menu);
            }
        }

        void OnRestarted()
        {
            contractHost?.Cancel(ContractModifierExit.Restart);
            if (IsPathMode && Session != null && !Session.IsTerminal)
                Session.PlayerDied("Run abandoned (restart)"); // GDD §8.4 recommended default: quitting mid-run forfeits carried cash
            else if (IsPathMode && Session != null && Session.InFinale)
                Session.ResolveFinale(false, "Finale abandoned (restart)"); // a failed attempt: banked money and the unlock stay
            scheduler.Stop();
            objectiveWorld.Clear();
            Objective = null;
            offers.Clear();
            Unfreeze();
            spawner.spawningEnabled = true;
            health.AcceptHazardHits = true;
            AttemptSeconds = 0f;
            WavesCompleted = 0;
            FinalHazard = null;
            FinalCause = "";
            if (IsPathMode)
            {
                currentMinigame = minigames[0];
                ApplyLevelSource();
            }
            EnterReady();
        }

        void EnterReady()
        {
            WaveIndex = -1;
            WaveElapsed = 0f;
            SetState(RunState.Ready);
        }

        void SetState(RunState s)
        {
            State = s;
            stateEnteredUnscaled = Time.unscaledTime;
            StateChanged?.Invoke(s);
        }

        void OnDestroy() => Time.timeScale = 1f;
    }
}
