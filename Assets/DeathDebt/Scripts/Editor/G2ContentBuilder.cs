using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt.Editor
{
    /// <summary>
    /// G2 first integrated loop content: run balance, the four-minigame normal path (one of each objective type, rising
    /// intensity), objective materials and card offer data, plus wiring of the normal path into the arena scene.
    /// Assets are created only when missing (existing ones are never overwritten, so tuning survives). All economy numbers
    /// are provisional G2 balance for HCD review, not final.
    /// </summary>
    public static class G2ContentBuilder
    {
        public const string BalancePath = "Assets/DeathDebt/Settings/RunBalance.asset";
        public const string PathAssetPath = "Assets/DeathDebt/Settings/NormalPath_G2.asset";
        public const string LevelDir = "Assets/DeathDebt/Levels/G2";
        const string MaterialDir = "Assets/DeathDebt/Materials";

        [MenuItem("Death Debt/G2/Create Missing Normal Path Content")]
        static void Menu()
        {
            var path = EnsureContent();
            Selection.activeObject = path;
            EditorGUIUtility.PingObject(path);
        }

        [MenuItem("Death Debt/G2/Wire Normal Path Into Active Scene")]
        static void WireMenu()
        {
            var systems = GameObject.Find(PlayerRigBuilder.SystemsName);
            if (systems == null) { Debug.LogError("[G2ContentBuilder] No ExperimentSystems in the active scene (Create Player Rig first)."); return; }
            Wire(systems);
            EditorSceneManager.MarkSceneDirty(systems.scene);
        }

        /// <summary>Creates whatever G2 content is missing and returns the normal path.</summary>
        public static NormalPathDefinition EnsureContent()
        {
            EnsureCardOfferData();
            var balance = EnsureBalance();
            var existing = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(PathAssetPath);
            if (existing != null) return existing;

            if (!AssetDatabase.IsValidFolder(LevelDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Levels", "G2");
            var p = ScriptableObject.CreateInstance<NormalPathDefinition>();
            p.displayName = "G2 Normal Path (provisional)";
            p.balance = balance;
            p.minigames = new List<DeathDebtLevelDefinition>
            {
                EnsureLevel("G2_MG1_Survival", BuildSurvival),
                EnsureLevel("G2_MG2_Collection", BuildCollection),
                EnsureLevel("G2_MG3_AreaControl", BuildAreaControl),
                EnsureLevel("G2_MG4_Combination", BuildCombination),
            };
            AssetDatabase.CreateAsset(p, PathAssetPath);
            AssetDatabase.SaveAssets();
            return p;
        }

        /// <summary>Adds the objective world and the loop HUD to an existing rig and assigns the normal path (idempotent).</summary>
        public static void Wire(GameObject systems)
        {
            var path = EnsureContent();
            var run = systems.GetComponentInChildren<RunStateMachine>(true);
            var health = systems.GetComponentInChildren<PlayerHealth>(true);
            var hud = systems.GetComponentInChildren<RunHudView>(true);
            var motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            if (run == null || health == null || hud == null || motor == null)
            {
                Debug.LogError("[G2ContentBuilder] Rig is missing RunStateMachine, PlayerHealth, RunHudView or the player.");
                return;
            }

            var world = run.GetComponent<ObjectiveWorld>();
            if (world == null) world = Undo.AddComponent<ObjectiveWorld>(run.gameObject);
            Undo.RecordObject(world, "Wire G2");
            world.player = motor.transform;
            world.itemMaterial = EnsureMaterial("ObjectiveItem", new Color(1f, 0.82f, 0.2f), 1.6f);
            world.zoneMaterial = EnsureMaterial("ObjectiveZone", new Color(0.15f, 0.55f, 0.6f), 0.4f);
            world.zoneOccupiedMaterial = EnsureMaterial("ObjectiveZoneOccupied", new Color(0.6f, 1f, 1f), 1.4f);

            Undo.RecordObject(run, "Wire G2");
            run.path = path;
            run.objectiveWorld = world;

            var loop = hud.GetComponent<LoopHudView>();
            if (loop == null) loop = Undo.AddComponent<LoopHudView>(hud.gameObject);
            Undo.RecordObject(loop, "Wire G2");
            loop.run = run;
            loop.health = health;
            loop.cards = run.cards;
            loop.world = world;
            EditorUtility.SetDirty(run);
            EditorUtility.SetDirty(world);
            EditorUtility.SetDirty(loop);
        }

        // ---------------- balance and cards ----------------

        static RunBalanceSettings EnsureBalance()
        {
            var existing = AssetDatabase.LoadAssetAtPath<RunBalanceSettings>(BalancePath);
            if (existing != null) return existing;
            var b = ScriptableObject.CreateInstance<RunBalanceSettings>(); // field defaults are the provisional G2 values
            AssetDatabase.CreateAsset(b, BalancePath);
            return b;
        }

        /// <summary>
        /// Provisional G2 offer data (price, rarity) on the existing cards, set once (a card whose price differs from the
        /// field default is treated as already tuned). C02 gets its Rev 2 name and Health-model text (GDD §8.1).
        /// </summary>
        static void EnsureCardOfferData()
        {
            foreach (var c in RunContentBuilder.EnsureCards())
            {
                if (c == null || c.price != 6000 || c.rarity != CardRarity.Common) continue;
                switch (c.effect)
                {
                    case CardEffect.FleetFeet: c.price = 6000; break;
                    case CardEffect.EarlyWarning: c.price = 5000; break;
                    case CardEffect.HeadingTriangle: c.price = 4000; break;
                    case CardEffect.SpareLife:
                        c.price = 9000;
                        c.rarity = CardRarity.Uncommon;
                        c.displayName = "Guard";
                        c.effectText = "BLOCK NEXT HIT: a charge absorbs one damaging hit (hold up to 2)";
                        c.chipLabel = "GUARD";
                        break;
                }
                EditorUtility.SetDirty(c);
            }
        }

        static Material EnsureMaterial(string name, Color color, float emission)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            m.SetColor("_BaseColor", color);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * emission);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        // ---------------- minigames ----------------

        delegate void LevelRecipe(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone);

        static DeathDebtLevelDefinition EnsureLevel(string file, LevelRecipe recipe)
        {
            string path = $"{LevelDir}/{file}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(path);
            if (existing != null) return existing;
            string dir = HazardPrefabBuilder.DefinitionDir;
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            l.arena = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath);
            recipe(l,
                AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/CubeHazard.asset"),
                AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/HalfMoonHazard.asset"),
                AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/ConeHazard.asset"));
            l.EnsureIds();
            AssetDatabase.CreateAsset(l, path);
            return l;
        }

        static void BuildSurvival(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "The Sweep";
            l.objective = new LevelObjective { type = ObjectiveType.Survival, timeLimitSeconds = 35f };
            l.economy = new MinigameEconomy { payout = 15000, penalty = PenaltyKind.None };
            l.hazards.waves.Add(Wave("Warm-up", 18f, 3, 1.8f, F(cube, 1f)));
            l.hazards.waves.Add(Wave("Sweep", 17f, 4, 1.5f, F(cube, 70f), F(halfMoon, 30f)));
        }

        static void BuildCollection(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "Collection Plate";
            l.objective = new LevelObjective { type = ObjectiveType.Collection, timeLimitSeconds = 45f, requiredCount = 5 };
            l.economy = new MinigameEconomy { payout = 20000, penalty = PenaltyKind.Financial, financialPenalty = 10000 };
            for (int i = 0; i < 5; i++) l.markers.Add(Item($"Token {i + 1}", Polar(i * 72f, 9f)));
            l.hazards.waves.Add(Wave("Plate I", 22.5f, 4, 1.6f, F(cube, 60f), F(halfMoon, 40f)));
            l.hazards.waves.Add(Wave("Plate II", 22.5f, 5, 1.4f, F(cube, 50f), F(halfMoon, 50f)));
        }

        static void BuildAreaControl(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "Hold the Floor";
            l.objective = new LevelObjective
            {
                type = ObjectiveType.AreaControl, timeLimitSeconds = 45f, requiredSeconds = 15f, areaMode = AreaControlMode.Cumulative, // APPROVED D4
            };
            l.economy = new MinigameEconomy { payout = 25000, penalty = PenaltyKind.Financial, financialPenalty = 12500 };
            l.markers.Add(Zone("Zone North", new Vector2(0f, 6f), 2.5f));
            l.markers.Add(Zone("Zone South", new Vector2(0f, -6f), 2.5f));
            l.hazards.waves.Add(Wave("Floor I", 22.5f, 5, 1.3f, F(cube, 40f), F(halfMoon, 40f), F(cone, 20f, 1)));
            l.hazards.waves.Add(Wave("Floor II", 22.5f, 5, 1.2f, F(cube, 35f), F(halfMoon, 40f), F(cone, 25f, 2)));
        }

        static void BuildCombination(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "The Double";
            l.objective = new LevelObjective
            {
                type = ObjectiveType.Combination, timeLimitSeconds = 60f, order = CombinationOrder.Simultaneous,
                components = new List<ObjectiveComponent>
                {
                    new ObjectiveComponent { type = ObjectiveType.Collection, requiredCount = 3 },
                    new ObjectiveComponent { type = ObjectiveType.AreaControl, requiredSeconds = 10f, areaMode = AreaControlMode.Cumulative },
                },
            };
            l.economy = new MinigameEconomy { payout = 40000, penalty = PenaltyKind.Financial, financialPenalty = 20000 };
            for (int i = 0; i < 3; i++) l.markers.Add(Item($"Chip {i + 1}", Polar(60f + i * 120f, 10f)));
            l.markers.Add(Zone("Center", Vector2.zero, 2.5f));
            l.hazards.waves.Add(Wave("Double I", 30f, 6, 1.1f, F(cube, 35f), F(halfMoon, 35f), F(cone, 30f, 2)));
            l.hazards.waves.Add(Wave("Double II", 30f, 7, 1.0f, F(cube, 30f), F(halfMoon, 35f), F(cone, 35f, 3)));
        }

        static Vector2 Polar(float bearingDegrees, float radius)
        {
            float r = bearingDegrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(r) * radius, Mathf.Cos(r) * radius);
        }

        static ObjectiveMarker Item(string label, Vector2 pos) =>
            new ObjectiveMarker { label = label, kind = ObjectiveMarkerKind.CollectItem, position = pos, radius = 1.2f };

        static ObjectiveMarker Zone(string label, Vector2 pos, float radius) =>
            new ObjectiveMarker { label = label, kind = ObjectiveMarkerKind.ControlZone, position = pos, radius = radius };

        static LevelWave Wave(string label, float seconds, int maxActive, float interval, params WaveSchedule.Family[] families) =>
            new LevelWave
            {
                label = label, activeSeconds = seconds, maxActive = maxActive, spawnInterval = interval, firstSpawnDelay = 1f,
                mode = WaveMode.Random, families = new List<WaveSchedule.Family>(families),
            };

        static WaveSchedule.Family F(HazardDefinition hazard, float weight, int maxActive = 0) =>
            new WaveSchedule.Family { hazard = hazard, weight = weight, maxActive = maxActive };
    }
}
