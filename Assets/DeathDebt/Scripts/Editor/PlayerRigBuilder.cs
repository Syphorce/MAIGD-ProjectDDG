using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Creates the first-person player and the experiment systems in the active scene, wired together.
    /// Re-running replaces both. Requires the arena (for its PlayerSpawn).
    /// </summary>
    public static class PlayerRigBuilder
    {
        public const string PlayerName = "Player";
        public const string SystemsName = "ExperimentSystems";
        const string ComfortPath = "Assets/DeathDebt/Settings/ComfortDefaults.asset";
        /// <summary>The shipped player-movement tuning (jump forgiveness, speed, jump height, gravity). HCD-approved 2026-10-28 (DV-05).</summary>
        public const string PlayerMovementPath = "Assets/DeathDebt/Settings/PlayerMovement.asset";
        const string InputPath = "Assets/DeathDebt/Input/DeathDebtControls.inputactions";
        const string HudUxmlPath = "Assets/DeathDebt/UI/ExperimentHud.uxml";
        const string ThemePath = "Assets/DeathDebt/UI/DeathDebtTheme.tss";
        const string PanelSettingsPath = "Assets/DeathDebt/UI/HudPanelSettings.asset";

        /// <summary>Loads the shipped movement asset, creating it with the approved defaults if it is missing. Never overwrites an existing (tuned) asset.</summary>
        public static MovementFeelProfile EnsurePlayerMovement()
        {
            var existing = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(PlayerMovementPath);
            if (existing != null) return existing;
            var p = ScriptableObject.CreateInstance<MovementFeelProfile>();
            p.overrideMovement = true; // speed, jump height and gravity below are the values the game uses
            p.moveSpeed = MovementFeelProfile.ProductionMoveSpeed;
            p.jumpHeight = MovementFeelProfile.ProductionJumpHeight;
            p.gravity = MovementFeelProfile.ProductionGravity;
            p.jumpForgiveness = true;
            p.coyoteTime = 0.10f;
            p.jumpBufferTime = 0.12f;
            AssetDatabase.CreateAsset(p, PlayerMovementPath);
            return p;
        }

        [MenuItem("Death Debt/Wire Player Movement Into Active Scene")]
        static void WireMovementMenu()
        {
            var motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            if (motor == null) { Debug.LogError("[PlayerRigBuilder] No player motor in the active scene."); return; }
            Undo.RecordObject(motor, "Wire player movement");
            motor.feel = EnsurePlayerMovement();
            EditorSceneManager.MarkSceneDirty(motor.gameObject.scene);
        }

        [MenuItem("Death Debt/Create Player Rig In Active Scene")]
        static void BuildMenu() => Build();

        public static GameObject Build()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath);
            var comfortDefaults = AssetDatabase.LoadAssetAtPath<ComfortDefaults>(ComfortPath);
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputPath);
            var spawn = GameObject.Find($"{ArenaBuilder.RootName}/PlayerSpawn");
            if (tuning == null || comfortDefaults == null || actions == null || spawn == null)
            {
                Debug.LogError("[PlayerRigBuilder] Missing tuning, comfort defaults, input actions or Arena/PlayerSpawn.");
                return null;
            }

            foreach (var name in new[] { PlayerName, SystemsName })
            {
                var old = GameObject.Find(name);
                if (old != null) Undo.DestroyObjectImmediate(old);
            }
            // Any leftover cameras (e.g. a scene default) would fight the player camera.
            foreach (var stray in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
                Undo.DestroyObjectImmediate(stray.gameObject);

            var systems = new GameObject(SystemsName);
            Undo.RegisterCreatedObjectUndo(systems, "Create Player Rig");
            var comfort = systems.AddComponent<ComfortSettingsService>();
            comfort.defaults = comfortDefaults;
            var input = systems.AddComponent<InputRouter>();
            input.actionsAsset = actions;

            var player = new GameObject(PlayerName);
            Undo.RegisterCreatedObjectUndo(player, "Create Player Rig");
            player.transform.SetPositionAndRotation(spawn.transform.position, Quaternion.Euler(0f, spawn.transform.eulerAngles.y, 0f));
            FirstPersonPlayerMotor.ConfigureController(player.AddComponent<CharacterController>(), tuning);
            var motor = player.AddComponent<FirstPersonPlayerMotor>();
            motor.feel = EnsurePlayerMovement();

            var camGo = new GameObject("PlayerCamera");
            camGo.transform.SetParent(player.transform, false);
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.farClipPlane = 100f;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            var rig = camGo.AddComponent<CameraComfortController>();
            rig.tuning = tuning;
            rig.comfort = comfort;
            camGo.transform.localPosition = new Vector3(0f, tuning.eyeHeight, 0f);
            cam.fieldOfView = comfortDefaults.fieldOfView;

            motor.tuning = tuning;
            motor.input = input;
            motor.comfort = comfort;
            motor.cameraRig = rig;

            var restart = systems.AddComponent<RestartController>();
            restart.input = input;
            restart.player = motor;
            restart.spawnPoint = spawn.transform;

            var pause = systems.AddComponent<PauseController>();
            pause.input = input;
            pause.player = motor;
            pause.restart = restart;

            systems.AddComponent<FrameTimeProbe>();
            var (registry, spawner, qa) = BuildHazardSystems(systems, tuning, motor, rig, restart, pause);

            var health = systems.AddComponent<PlayerHealth>();
            health.registry = registry;
            health.restart = restart;
            qa.health = health;

            var (run, cards) = BuildRunSystems(systems, registry, spawner, health, restart, input, motor, pause);
            qa.run = run;

            var hud = BuildHud(systems, pause, comfort);
            var runHud = hud.AddComponent<RunHudView>();
            runHud.run = run;
            runHud.cards = cards;
            var map = hud.AddComponent<TacticalMapPresenter>();
            map.tuning = tuning;
            map.registry = registry;
            map.player = motor.transform;
            map.viewer = rig.transform;
            map.mapUpgrades = cards.mapUpgrades;
            map.comfort = comfort;
            map.input = input;
            map.run = run;
            map.pause = pause;
            var combat = hud.AddComponent<CombatHudView>();
            combat.health = health;
            combat.run = run;
            combat.registry = registry;
            combat.comfort = comfort;
            combat.eye = rig;
            combat.pause = pause;
            combat.qa = qa;

            G2ContentBuilder.Wire(systems); // G2 normal path: objective world, loop HUD, path asset

            EditorSceneManager.MarkSceneDirty(player.scene);
            return player;
        }

        static (HazardRegistry, HazardSpawner, HazardQASpawner) BuildHazardSystems(GameObject systems, ExperimentTuning tuning,
            FirstPersonPlayerMotor motor, CameraComfortController rig, RestartController restart, PauseController pause)
        {
            var hazards = new GameObject("Hazards");
            hazards.transform.SetParent(systems.transform, false);
            var registry = hazards.AddComponent<HazardRegistry>();
            registry.restart = restart;
            registry.viewer = rig.transform;

            var spawner = hazards.AddComponent<HazardSpawner>();
            spawner.tuning = tuning;
            spawner.registry = registry;
            spawner.player = motor;
            spawner.eye = rig;

            var qa = hazards.AddComponent<HazardQASpawner>();
            qa.spawner = spawner;
            qa.registry = registry;
            qa.pause = pause;
            string dir = HazardPrefabBuilder.DefinitionDir;
            qa.cube = AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/CubeHazard.asset");
            qa.halfMoon = AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/HalfMoonHazard.asset");
            qa.cone = AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/ConeHazard.asset");
            return (registry, spawner, qa);
        }

        static (RunStateMachine, CardSelectionController) BuildRunSystems(GameObject systems, HazardRegistry registry,
            HazardSpawner spawner, PlayerHealth health, RestartController restart, InputRouter input,
            FirstPersonPlayerMotor motor, PauseController pause)
        {
            var runGo = new GameObject("Run");
            runGo.transform.SetParent(systems.transform, false);

            var mapUpgrades = runGo.AddComponent<MapUpgradeState>();
            mapUpgrades.restart = restart;

            var cards = runGo.AddComponent<CardSelectionController>();
            cards.pool = RunContentBuilder.EnsureCards();
            cards.input = input;
            cards.pause = pause;
            cards.restart = restart;
            cards.player = motor;
            cards.spawner = spawner;
            cards.health = health;
            cards.mapUpgrades = mapUpgrades;

            var scheduler = runGo.AddComponent<WaveScheduler>();
            scheduler.spawner = spawner;
            scheduler.registry = registry;

            var run = runGo.AddComponent<RunStateMachine>();
            run.schedule = RunContentBuilder.EnsureSchedule(); // rollback path: clear run.level to use it
            run.level = LevelMigration.EnsureFourWaveLevel();
            run.scheduler = scheduler;
            run.spawner = spawner;
            run.registry = registry;
            run.health = health;
            run.restart = restart;
            run.input = input;
            run.player = motor;
            run.pause = pause;
            run.cards = cards;
            return (run, cards);
        }

        static GameObject BuildHud(GameObject systems, PauseController pause, ComfortSettingsService comfort)
        {
            var hud = new GameObject("HUD");
            hud.transform.SetParent(systems.transform, false);
            var doc = hud.AddComponent<UIDocument>();
            doc.panelSettings = GetOrCreatePanelSettings();
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudUxmlPath);
            var view = hud.AddComponent<ExperimentHudView>();
            view.pause = pause;
            view.comfort = comfort;
            return hud;
        }

        static PanelSettings GetOrCreatePanelSettings()
        {
            var existing = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (existing != null) return existing;
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            AssetDatabase.CreateAsset(settings, PanelSettingsPath);
            return settings;
        }
    }
}
