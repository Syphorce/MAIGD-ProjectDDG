using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// WP2 placed-cannon content: the shared <see cref="CannonProfile"/> (never overwritten once it exists), a small
    /// two-cannon demo level, and the scene wiring (receiver on the player, <see cref="CannonRegistry"/>, spawner link).
    /// Idempotent. TEMP model mapping (HCD has not approved which model serves which family).
    /// </summary>
    public static class WP2ContentBuilder
    {
        public const string ProfilePath = "Assets/DeathDebt/Settings/CannonProfile_Default.asset";
        public const string LevelDir = "Assets/DeathDebt/Levels/WP2";
        public const string SliceLevelPath = LevelDir + "/WP2_CannonSlice.asset";
        public const string CannonHazardDir = "Assets/DeathDebt/Settings/CannonHazards";
        const string PrefabDir = "Assets/Sci-fi turrets/Sci-fi Turret Prefabs/";
        const string HazardDir = "Assets/DeathDebt/Settings/Hazards/";

        [MenuItem("Death Debt/WP2/Create Missing Cannon Content")]
        static void Menu()
        {
            var level = EnsureContent();
            Selection.activeObject = level;
            EditorGUIUtility.PingObject(level);
        }

        [MenuItem("Death Debt/WP2/Wire Cannons Into Active Scene")]
        static void WireMenu()
        {
            var systems = GameObject.Find(PlayerRigBuilder.SystemsName);
            if (systems == null) { Debug.LogError("[WP2ContentBuilder] No ExperimentSystems in the active scene (Create Player Rig first)."); return; }
            Wire(systems);
            EditorSceneManager.MarkSceneDirty(systems.scene);
        }

        public static CannonProfile EnsureProfile()
        {
            var p = AssetDatabase.LoadAssetAtPath<CannonProfile>(ProfilePath);
            if (p != null) return p;
            p = ScriptableObject.CreateInstance<CannonProfile>();
            p.cubePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "Canon_lvl_3.prefab");     // twin barrel: both Linear barrels fire
            p.halfMoonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "Canon_lvl_2.prefab"); // TEMP mapping
            p.conePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "Canon_lvl_1.prefab");     // TEMP mapping
            AssetDatabase.CreateAsset(p, ProfilePath);
            AssetDatabase.SaveAssets();
            return p;
        }

        /// <summary>
        /// Creates CannonCubeHazard / CannonHalfMoonHazard / CannonConeHazard if missing (never overwrites). Each starts as a
        /// copy of its family's hazard (same speed, damage, warning, shared projectile and warning prefabs) plus the
        /// Cannon Prefab. They live outside Settings/Hazards on purpose: the prefab builder names projectile prefabs by
        /// kind, so a second Cube-kind definition there would overwrite the first one's prefab.
        /// </summary>
        public static HazardDefinition[] EnsureCannonHazards()
        {
            if (!AssetDatabase.IsValidFolder(CannonHazardDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Settings", "CannonHazards");
            return new[]
            {
                EnsureCannonHazard("CannonCubeHazard", "Cannon Cube", HazardDir + "CubeHazard.asset", "Canon_lvl_3.prefab"),     // twin barrel
                EnsureCannonHazard("CannonHalfMoonHazard", "Cannon Half-Moon", HazardDir + "HalfMoonHazard.asset", "Canon_lvl_2.prefab"),
                EnsureCannonHazard("CannonConeHazard", "Cannon Cone", HazardDir + "ConeHazard.asset", "Canon_lvl_1.prefab"),
            };
        }

        static HazardDefinition EnsureCannonHazard(string assetName, string display, string basePath, string prefabFile)
        {
            string path = $"{CannonHazardDir}/{assetName}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<HazardDefinition>(path);
            if (existing != null) return existing;
            var baseDef = AssetDatabase.LoadAssetAtPath<HazardDefinition>(basePath);
            var def = ScriptableObject.CreateInstance<HazardDefinition>();
            if (baseDef != null) EditorUtility.CopySerialized(baseDef, def);
            def.displayName = display;
            def.cannonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + prefabFile); // TEMP model mapping
            AssetDatabase.CreateAsset(def, path);
            AssetDatabase.SaveAssets();
            return def;
        }

        /// <summary>Creates the profile and the demo level if missing; returns the level.</summary>
        public static DeathDebtLevelDefinition EnsureContent()
        {
            EnsureProfile();
            var cannonHazards = EnsureCannonHazards();
            var existing = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(SliceLevelPath);
            if (existing != null) return existing;
            if (!AssetDatabase.IsValidFolder(LevelDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Levels", "WP2");

            var cube = cannonHazards[0];
            var half = cannonHazards[1];
            var reference = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>("Assets/DeathDebt/Levels/G2/G2_MG1_Survival.asset");

            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            l.displayName = "WP2 Cannon Slice (TEMP demo)";
            l.arena = reference != null ? reference.arena : null;
            float r = l.arena != null ? l.arena.arenaRadius : 12.3f;
            l.cannons = new List<PlacedCannon>
            {
                new PlacedCannon { label = "Floor Cannon", hazard = cube, family = cube.kind, position = new Vector3(0f, 0f, 5f), mountEuler = Vector3.zero },
                new PlacedCannon { label = "Wall Cannon", hazard = half, family = half.kind, position = new Vector3(0f, 1.5f, r - 0.05f), mountEuler = new Vector3(-90f, 0f, 0f) },
            };
            l.EnsureIds();

            var wave = new LevelWave { label = "Slice", mode = WaveMode.Authored, activeSeconds = 40f, maxActive = 4 };
            var g = new SpawnGroup { name = "Slice" };
            // No cannon binding: a spawner whose Hazard is a cannon hazard fires from the placed cannon of that hazard.
            g.spawners.Add(new LevelSpawner { hazard = cube, delay = 1f, interval = 4f, count = 0, duration = 36f });
            g.spawners.Add(new LevelSpawner { hazard = half, delay = 2.5f, interval = 5f, count = 0, duration = 34f });
            wave.groups.Add(g);
            l.hazards.waves.Add(wave);
            l.EnsureIds();
            AssetDatabase.CreateAsset(l, SliceLevelPath);
            AssetDatabase.SaveAssets();
            return l;
        }

        /// <summary>Adds the receiver, the cannon registry and the spawner link to an existing rig (idempotent).</summary>
        public static void Wire(GameObject systems)
        {
            var profile = EnsureProfile();
            var spawner = systems.GetComponentInChildren<HazardSpawner>(true);
            var health = systems.GetComponentInChildren<PlayerHealth>(true);
            var restart = systems.GetComponentInChildren<RestartController>(true);
            var motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            if (spawner == null || health == null || motor == null)
            {
                Debug.LogError("[WP2ContentBuilder] Rig is missing HazardSpawner, PlayerHealth or the player.");
                return;
            }

            var receiver = motor.GetComponent<PlayerImpactReceiver>();
            if (receiver == null) receiver = Undo.AddComponent<PlayerImpactReceiver>(motor.gameObject);
            Undo.RecordObject(receiver, "Wire WP2");
            receiver.health = health;
            receiver.motor = motor;
            EditorUtility.SetDirty(receiver);

            var registry = Object.FindFirstObjectByType<CannonRegistry>(FindObjectsInactive.Include);
            if (registry == null)
            {
                var go = new GameObject("Cannons");
                Undo.RegisterCreatedObjectUndo(go, "Wire WP2");
                go.transform.SetParent(spawner.transform.parent, false);
                registry = go.AddComponent<CannonRegistry>();
            }
            Undo.RecordObject(registry, "Wire WP2");
            registry.profile = profile;
            registry.player = motor;
            registry.receiver = receiver;
            registry.restart = restart;
            EditorUtility.SetDirty(registry);

            Undo.RecordObject(spawner, "Wire WP2");
            spawner.cannons = registry;
            EditorUtility.SetDirty(spawner);
        }
    }
}
