using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    public enum RunState { Ready, Wave, Cards, Defeat, Victory }

    /// <summary>
    /// The trial's single progression clock and state (GDD v1.1 §6.4):
    /// READY → WAVE_1 → CARD_1 → WAVE_2 → CARD_2 → WAVE_3 → CARD_3 → WAVE_4 → VICTORY, with DEATH from any wave;
    /// retry returns to READY. Transitions are guarded by the current state, so they are idempotent, and death and
    /// victory are mutually exclusive (whichever happens first wins). The clock advances only during a wave, on scaled
    /// time; card menus freeze time. Restart clears everything except comfort settings (§6.1).
    /// </summary>
    public class RunStateMachine : MonoBehaviour
    {
        [Tooltip("Legacy wave source; used when no level is assigned (rollback path).")]
        public WaveSchedule schedule;
        [Tooltip("Level source (Gate G). Takes precedence over the schedule.")]
        public DeathDebtLevelDefinition level;
        /// <summary>Preview override (Gate G4). Takes precedence over <see cref="level"/>; never serialized.</summary>
        [NonSerialized] public DeathDebtLevelDefinition levelOverride;
        public WaveScheduler scheduler;
        public HazardSpawner spawner;
        public HazardRegistry registry;
        public PlayerHealth health;
        public RestartController restart;
        public InputRouter input;
        public FirstPersonPlayerMotor player;
        public PauseController pause;
        public CardSelectionController cards;

        [Tooltip("QA only: scales every wave's duration (F7 toggles 0.25×).")]
        [Min(0.01f)] public float waveDurationScale = 1f;

        public RunState State { get; private set; } = RunState.Ready;
        /// <summary>0-based index of the current (or last) wave; -1 before Wave 1.</summary>
        public int WaveIndex { get; private set; } = -1;
        public float WaveElapsed { get; private set; }
        public int WavesCompleted { get; private set; }
        /// <summary>Active (in-wave) seconds this attempt.</summary>
        public float AttemptSeconds { get; private set; }
        public HazardDefinition FinalHazard { get; private set; }
        /// <summary>What ended the attempt: the hazard's name or a penalty cause (GDD Rev 2 §5.5). Empty unless defeated.</summary>
        public string FinalCause { get; private set; } = "";

        readonly List<LevelWave> levelWaves = new List<LevelWave>();

        /// <summary>Source order: override → level → schedule.</summary>
        public DeathDebtLevelDefinition ActiveLevel => levelOverride != null ? levelOverride : level;
        public int WaveCount => ActiveLevel != null ? levelWaves.Count : schedule.Count;
        WaveSchedule.Wave WaveAt(int i) => ActiveLevel != null ? levelWaves[i] : schedule.waves[i];

        public WaveSchedule.Wave CurrentWave => WaveIndex >= 0 && WaveIndex < WaveCount ? WaveAt(WaveIndex) : null;
        public float WaveDuration => CurrentWave != null ? CurrentWave.activeSeconds * waveDurationScale : 0f;
        public float WaveRemaining => Mathf.Max(0f, WaveDuration - WaveElapsed);
        public bool IsShowingResults => State == RunState.Defeat || State == RunState.Victory;

        public event Action<RunState> StateChanged;

        void OnEnable()
        {
            health.Defeated += OnDefeated;
            restart.Restarted += OnRestarted;
            cards.Chosen += OnCardChosen;
            pause.PausedChanged += OnPausedChanged;
        }

        void OnDisable()
        {
            health.Defeated -= OnDefeated;
            restart.Restarted -= OnRestarted;
            cards.Chosen -= OnCardChosen;
            pause.PausedChanged -= OnPausedChanged;
        }

        void Start()
        {
            if (levelOverride == null && LevelLaunch.Override != null) levelOverride = LevelLaunch.Override; // Preview Game
            ApplySource();
            EnterReady();
        }

        /// <summary>Resolves the wave source (override → level → schedule). Safe to call again while in READY.</summary>
        public void ApplySource()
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
                if (lv.objective.type != DeathDebt.Core.Objectives.ObjectiveType.Survival)
                    Debug.LogWarning($"[RunStateMachine] '{lv.displayName}' has a {lv.objective.type} objective; the arena plays it as Survival until objectives are integrated (G2).", lv);
            }
            else
            {
                health.DamageResolver = null;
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
                case RunState.Wave:
                    WaveElapsed += Time.deltaTime;
                    AttemptSeconds += Time.deltaTime;
                    if (WaveElapsed >= WaveDuration) CompleteWave();
                    break;
                case RunState.Defeat:
                case RunState.Victory:
                    if (!pause.IsPaused && input.MenuRestart.WasPressedThisFrame()) Retry();
                    break;
            }
        }

        /// <summary>READY → WAVE_1. Ignored in any other state.</summary>
        public void BeginTrial()
        {
            if (State == RunState.Ready) BeginWave(0);
        }

        /// <summary>Ends the current wave (timer expiry, or QA F6). Ignored outside a wave.</summary>
        public void CompleteWave()
        {
            if (State != RunState.Wave) return;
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
            if (State == RunState.Cards) FreezeForMenu();
            else if (IsShowingResults)
            {
                player.InputEnabled = false;
                input.SetMode(InputRouter.Mode.Menu);
            }
        }

        void OnRestarted()
        {
            scheduler.Stop();
            Unfreeze();
            spawner.spawningEnabled = true;
            AttemptSeconds = 0f;
            WavesCompleted = 0;
            FinalHazard = null;
            FinalCause = "";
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
            StateChanged?.Invoke(s);
        }

        void OnDestroy() => Time.timeScale = 1f;
    }
}
