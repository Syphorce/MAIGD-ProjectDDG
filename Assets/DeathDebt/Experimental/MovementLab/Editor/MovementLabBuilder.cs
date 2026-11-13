using System.IO;
using DeathDebt.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// Generates the Movement R&D lab scene (never added to Build Settings, never touches production scenes).
    /// An open movement course with no arena: a 30 m lane, a staircase, a 1 m ledge, and a 2 m and a 3 m gap.
    /// The player is the production motor/camera (same wiring as <see cref="PlayerRigBuilder"/>) with no run, HUD,
    /// front end or hazards, and starts on the Experimental movement profile at the lane start.
    /// Re-running rebuilds the whole scene. Lab geometry values are TEMP.
    /// </summary>
    public static class MovementLabBuilder
    {
        public const string Dir = "Assets/DeathDebt/Experimental/MovementLab";
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/MovementLab.unity";
        const string MaterialDir = Dir + "/Materials";
        public const string BaselineProfilePath = Dir + "/Profiles/Movement_Baseline.asset";
        public const string ExperimentalProfilePath = Dir + "/Profiles/Movement_Experimental.asset";
        const string ComfortPath = "Assets/DeathDebt/Settings/ComfortDefaults.asset";
        const string InputPath = "Assets/DeathDebt/Input/DeathDebtControls.inputactions";

        // Station A layout (TEMP): lane along +Z at x=36; staircase → ledge → 2 m gap → platform → 3 m gap → platform at x=44.
        public const float LedgeTop = 1f;

        [MenuItem("Death Debt/Movement R&D/Build Movement Lab Scene")]
        public static void Build()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath);
            var comfortDefaults = AssetDatabase.LoadAssetAtPath<ComfortDefaults>(ComfortPath);
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputPath);
            if (tuning == null || comfortDefaults == null || actions == null)
            {
                Debug.LogError("[MovementLabBuilder] Missing tuning, comfort defaults or input actions.");
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildLighting();

            var stations = new GameObject("LabStations").transform;
            var laneSpawn = Marker(stations, "A_Lane", new Vector3(36f, 0f, -17f));
            var ledgeSpawn = Marker(stations, "A_Ledge", new Vector3(44f, LedgeTop, -6.5f));
            BuildStationA(new GameObject("StationA").transform);

            var (motor, restart) = BuildRig(tuning, comfortDefaults, actions, laneSpawn);

            var lab = new GameObject("MovementLab").AddComponent<MovementLabController>();
            lab.motor = motor;
            lab.restart = restart;
            lab.stations = new[] { laneSpawn, ledgeSpawn };
            lab.baselineProfile = EnsureProfile(BaselineProfilePath, false);
            EnsureProfile(ExperimentalProfilePath, true); // DV-05 sandbox: kept on disk for comparison, no longer in a lab slot
            // MOVE-V1 (HCD D8): the lab's experimental slot runs the V1 locomotion; F9 compares it with Baseline.
            lab.experimentalProfile = EnsureV1Profile();
            motor.feel = lab.experimentalProfile; // the lab starts on the experimental system; F9 switches to Baseline

            var telemetry = lab.gameObject.AddComponent<MovementTelemetry>();
            telemetry.motor = motor;
            telemetry.input = motor.input;
            telemetry.lab = lab;

            MovementLabRouteBuilder.BuildInto(lab, stations); // MOVE-V1-P06 compact route (stations appended after A_Lane, A_Ledge)
            PlaytestHudBuilder.EnsureIn(lab);                 // P06 feedback: Canvas playtest HUD (a full rebuild starts a new scene, so it gets defaults)

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[MovementLabBuilder] Saved {ScenePath}");
        }

        static void BuildLighting()
        {
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.52f);
        }

        /// <summary>Creates a profile with TEMP defaults if missing; never overwrites an existing (possibly tuned) one.</summary>
        static MovementFeelProfile EnsureProfile(string path, bool forgiveness)
        {
            var existing = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(path);
            if (existing != null) return existing;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var p = ScriptableObject.CreateInstance<MovementFeelProfile>();
            p.jumpForgiveness = forgiveness;
            AssetDatabase.CreateAsset(p, path);
            return p;
        }

        public const string V1ProfilePath = Dir + "/Profiles/Movement_V1.asset";

        /// <summary>
        /// MOVE-V1 profile (TEMP values from the P03 spec §5): production run/jump/gravity and DV-05 jump forgiveness, plus V1
        /// locomotion. Created if missing; never overwrites an existing (possibly tuned) one.
        /// </summary>
        public static MovementFeelProfile EnsureV1Profile()
        {
            var existing = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V1ProfilePath);
            if (existing != null) return existing;
            Directory.CreateDirectory(Path.GetDirectoryName(V1ProfilePath));
            var p = ScriptableObject.CreateInstance<MovementFeelProfile>();
            p.overrideMovement = true;
            p.jumpForgiveness = true;
            p.locomotionV1 = true;
            AssetDatabase.CreateAsset(p, V1ProfilePath);
            return p;
        }

        static Transform Marker(Transform parent, string name, Vector3 position)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(position, Quaternion.identity); // all stations face +Z
            return t;
        }

        static void BuildStationA(Transform root)
        {
            var floor = Mat("LabFloor", new Color(0.42f, 0.42f, 0.44f));
            var block = Mat("LabPlatform", new Color(0.30f, 0.38f, 0.52f));
            var marker = Mat("LabMarker", new Color(0.85f, 0.75f, 0.20f));

            Box(root, "Floor", new Vector3(40f, -0.1f, -3f), new Vector3(24f, 0.2f, 36f), floor);
            // Lane markers every 2 m from the lane start (z = -17).
            for (int i = 0; i <= 14; i++)
                Box(root, $"LaneMark_{i * 2}m", new Vector3(36f, 0.005f, -17f + i * 2f), new Vector3(2f, 0.01f, 0.08f), marker);
            // Staircase with 0.25 m risers (inside the 0.3 m step offset) up to the 1 m ledge.
            for (int i = 0; i < 3; i++)
            {
                float top = 0.25f * (i + 1);
                Box(root, $"Step_{top:0.00}", new Vector3(44f, top * 0.5f, -17f + i * 2f), new Vector3(4f, top, 2f), block);
            }
            Box(root, "Ledge", new Vector3(44f, LedgeTop * 0.5f, -8f), new Vector3(4f, LedgeTop, 8f), block);          // z -12..-4
            Box(root, "Platform_After2mGap", new Vector3(44f, LedgeTop * 0.5f, 0f), new Vector3(4f, LedgeTop, 4f), block); // z -2..2
            Box(root, "Platform_After3mGap", new Vector3(44f, LedgeTop * 0.5f, 7f), new Vector3(4f, LedgeTop, 4f), block); // z 5..9
            Box(root, "LedgeEdgeMark", new Vector3(44f, LedgeTop + 0.005f, -4.04f), new Vector3(4f, 0.01f, 0.08f), marker);
        }

        internal static void Box(Transform parent, string name, Vector3 center, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.isStatic = true;
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        internal static Material Mat(string name, Color color)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            Directory.CreateDirectory(MaterialDir);
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            m.SetColor("_BaseColor", color);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>Production player (same components and wiring as <see cref="PlayerRigBuilder"/>) without run, HUD, hazards or health.</summary>
        public static (FirstPersonPlayerMotor, RestartController) BuildRig(
            ExperimentTuning tuning, ComfortDefaults comfortDefaults, InputActionAsset actions, Transform spawn)
        {
            var systems = new GameObject(PlayerRigBuilder.SystemsName);
            var comfort = systems.AddComponent<ComfortSettingsService>();
            comfort.defaults = comfortDefaults;
            var input = systems.AddComponent<InputRouter>();
            input.actionsAsset = actions;

            var player = new GameObject(PlayerRigBuilder.PlayerName);
            player.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
            FirstPersonPlayerMotor.ConfigureController(player.AddComponent<CharacterController>(), tuning);
            var motor = player.AddComponent<FirstPersonPlayerMotor>();

            var camGo = new GameObject("PlayerCamera");
            camGo.transform.SetParent(player.transform, false);
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.12f, 0.16f);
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

            // MOVE-V1: lab-only third-person gameplay camera on the same camera (one writer at a time). Starts in third person.
            var tp = camGo.AddComponent<ThirdPersonCameraRig>();
            tp.motor = motor;
            tp.comfortRig = rig;
            tp.input = input;
            tp.comfort = comfort;

            var restart = systems.AddComponent<RestartController>();
            restart.input = input;
            restart.player = motor;
            restart.spawnPoint = spawn;

            var pause = systems.AddComponent<PauseController>();
            pause.input = input;
            pause.player = motor;
            pause.restart = restart;

            systems.AddComponent<FrameTimeProbe>();
            return (motor, restart);
        }
    }
}
