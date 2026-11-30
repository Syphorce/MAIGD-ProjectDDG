using System.Collections.Generic;
using System.IO;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// G4 Complete Greybox Path content: the authored ~7-minute normal path (the four approved objective types, longer and
    /// rising in intensity; same payouts and penalties as G2 and the same RunBalance), the debt-zero final gauntlet (same
    /// arena, known hazard families at peak intensity), the provisional freedom ending, and the wiring into the arena.
    /// Assets are created only when missing (existing ones are never overwritten, so Inspector / Level Editor tuning
    /// survives). Pacing, hazard and finale values are PROVISIONAL authored content for HCD review.
    /// </summary>
    public static class G4ContentBuilder
    {
        public const string PathAssetPath = "Assets/DeathDebt/Settings/NormalPath_G4.asset";
        public const string EndingPath = "Assets/DeathDebt/Settings/Ending_G4.asset";
        public const string LevelDir = "Assets/DeathDebt/Levels/G4";
        public const string FinalePath = LevelDir + "/G4_Finale_Gauntlet.asset";

        [MenuItem("Death Debt/G4/Create Missing Complete Path Content")]
        static void Menu()
        {
            var path = EnsureContent();
            Selection.activeObject = path;
            EditorGUIUtility.PingObject(path);
        }

        [MenuItem("Death Debt/G4/Wire Complete Path Into Active Scene")]
        static void WireMenu()
        {
            var systems = GameObject.Find(PlayerRigBuilder.SystemsName);
            if (systems == null) { Debug.LogError("[G4ContentBuilder] No ExperimentSystems in the active scene (Create Player Rig first)."); return; }
            Wire(systems);
            EditorSceneManager.MarkSceneDirty(systems.scene);
        }

        /// <summary>Creates whatever G4 content is missing and returns the G4 normal path.</summary>
        public static NormalPathDefinition EnsureContent()
        {
            var g2 = G2ContentBuilder.EnsureContent();
            var existing = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(PathAssetPath);
            if (existing != null) return existing;

            if (!AssetDatabase.IsValidFolder(LevelDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Levels", "G4");
            var p = ScriptableObject.CreateInstance<NormalPathDefinition>();
            p.displayName = "G4 Normal Path (authored ~7 min, PROVISIONAL)";
            p.balance = g2.balance; // the existing RunBalance (economy unchanged)
            p.minigames = new List<DeathDebtLevelDefinition>
            {
                EnsureLevel("G4_MG1_Survival", BuildSurvival),
                EnsureLevel("G4_MG2_Collection", BuildCollection),
                EnsureLevel("G4_MG3_AreaControl", BuildAreaControl),
                EnsureLevel("G4_MG4_Combination", BuildCombination),
            };
            p.rewardChest = JsonUtility.FromJson<RewardChestSettings>(JsonUtility.ToJson(g2.rewardChest)); // HCD-approved placement
            p.finale = EnsureLevel("G4_Finale_Gauntlet", BuildFinale);
            p.finaleIntroSeconds = 4f;
            p.ending = EnsureEnding();
            AssetDatabase.CreateAsset(p, PathAssetPath);
            AssetDatabase.SaveAssets();
            return p;
        }

        /// <summary>Assigns the G4 path and adds the ending view to the meta UI (idempotent). Requires the G2 and G3 wiring.</summary>
        public static void Wire(GameObject systems)
        {
            var path = EnsureContent();
            var run = systems.GetComponentInChildren<RunStateMachine>(true);
            var meta = Object.FindFirstObjectByType<MetaFlowView>(FindObjectsInactive.Include);
            if (run == null || meta == null)
            {
                Debug.LogError("[G4ContentBuilder] Scene is missing the RunStateMachine or the G3 MetaFlowView (run G2 / G3 wiring first).");
                return;
            }
            Undo.RecordObject(run, "Wire G4");
            run.path = path;
            var ending = meta.GetComponent<EndingView>();
            if (ending == null) ending = Undo.AddComponent<EndingView>(meta.gameObject);
            Undo.RecordObject(ending, "Wire G4");
            ending.run = run;
            ending.input = meta.input;
            EditorUtility.SetDirty(run);
            EditorUtility.SetDirty(ending);
        }

        // ---------------- profile slot (QA / Classmate Playtest, GDD §5.7, §10.7) ----------------

        [MenuItem("Death Debt/Profile/Play With QA-Classmate Playtest Profile (debt $0, finale unlocked)")]
        static void UsePlaytest()
        {
            EditorPrefs.SetString(ProfileHost.EditorSlotPrefKey, ProfileHost.PlaytestSlot);
            Debug.Log($"[Profile] Editor Play Mode now uses the labeled playtest slot: {ProfileHost.PathForSlot(ProfileHost.PlaytestSlot)}");
        }

        [MenuItem("Death Debt/Profile/Reset QA-Classmate Playtest Profile")]
        static void ResetPlaytest()
        {
            string path = ProfileHost.PathForSlot(ProfileHost.PlaytestSlot);
            int n = 0;
            foreach (var f in new[] { path, path + ".bak", path + ".tmp" })
                if (File.Exists(f)) { File.Delete(f); n++; }
            Debug.Log($"[Profile] Deleted {n} playtest profile file(s); the next load re-seeds debt $0 / final unlocked: {path}");
        }

        // ---------------- levels ----------------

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

        // Intensity rises minigame to minigame (GDD §5.3, §4.4): linear first, targeted next, homing later, one short spike
        // each. Payouts and penalties equal the G2 values (economy unchanged).

        static void BuildSurvival(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "The Sweep";
            l.objective = new LevelObjective { type = ObjectiveType.Survival, timeLimitSeconds = 120f };
            l.economy = new MinigameEconomy { payout = 15000, penalty = PenaltyKind.None };
            l.hazards.waves.Add(Wave("Warm-up", 30f, 3, 1.8f, F(cube, 1f)));
            l.hazards.waves.Add(Wave("Sweep", 30f, 4, 1.5f, F(cube, 70f), F(halfMoon, 30f)));
            l.hazards.waves.Add(Wave("Spike: Crossfire", 12f, 6, 0.9f, F(cube, 55f), F(halfMoon, 45f)));
            l.hazards.waves.Add(Wave("Breather", 48f, 4, 1.5f, F(cube, 60f), F(halfMoon, 40f)));
        }

        static void BuildCollection(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "Collection Plate";
            l.objective = new LevelObjective { type = ObjectiveType.Collection, timeLimitSeconds = 120f, requiredCount = 10 };
            l.economy = new MinigameEconomy { payout = 20000, penalty = PenaltyKind.Financial, financialPenalty = 10000 };
            // Two rings, staggered, so the route crosses the arena.
            for (int i = 0; i < 5; i++) l.markers.Add(Item($"Token {i + 1}", Polar(i * 72f, 11f)));
            for (int i = 0; i < 5; i++) l.markers.Add(Item($"Token {i + 6}", Polar(36f + i * 72f, 5f)));
            l.hazards.waves.Add(Wave("Plate I", 30f, 4, 1.6f, F(cube, 60f), F(halfMoon, 40f)));
            l.hazards.waves.Add(Wave("Plate II", 30f, 5, 1.4f, F(cube, 50f), F(halfMoon, 50f)));
            l.hazards.waves.Add(Wave("Spike: Pincer", 12f, 7, 0.9f, F(cube, 40f), F(halfMoon, 60f)));
            l.hazards.waves.Add(Wave("Plate III", 48f, 5, 1.3f, F(cube, 45f), F(halfMoon, 55f)));
        }

        static void BuildAreaControl(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "Hold the Floor";
            l.objective = new LevelObjective
            {
                type = ObjectiveType.AreaControl, timeLimitSeconds = 140f, requiredSeconds = 80f, areaMode = AreaControlMode.Cumulative, // APPROVED D4
            };
            l.economy = new MinigameEconomy { payout = 25000, penalty = PenaltyKind.Financial, financialPenalty = 12500 };
            l.markers.Add(Zone("Zone North", new Vector2(0f, 6f), 2.5f));
            l.markers.Add(Zone("Zone South", new Vector2(0f, -6f), 2.5f));
            l.hazards.waves.Add(Wave("Floor I", 30f, 5, 1.3f, F(cube, 40f), F(halfMoon, 40f), F(cone, 20f, 1)));
            l.hazards.waves.Add(Wave("Floor II", 30f, 5, 1.2f, F(cube, 35f), F(halfMoon, 40f), F(cone, 25f, 2)));
            l.hazards.waves.Add(Wave("Spike: Hunters", 12f, 6, 0.9f, F(cube, 25f), F(halfMoon, 35f), F(cone, 40f, 3)));
            l.hazards.waves.Add(Wave("Floor III", 68f, 6, 1.1f, F(cube, 35f), F(halfMoon, 35f), F(cone, 30f, 2)));
        }

        static void BuildCombination(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "The Triple";
            l.objective = new LevelObjective
            {
                type = ObjectiveType.Combination, timeLimitSeconds = 180f, order = CombinationOrder.Sequential,
                components = new List<ObjectiveComponent>
                {
                    new ObjectiveComponent { type = ObjectiveType.Survival, timeLimitSeconds = 55f },
                    new ObjectiveComponent { type = ObjectiveType.Collection, requiredCount = 5 },
                    new ObjectiveComponent { type = ObjectiveType.AreaControl, requiredSeconds = 40f, areaMode = AreaControlMode.Cumulative },
                },
            };
            l.economy = new MinigameEconomy { payout = 40000, penalty = PenaltyKind.Financial, financialPenalty = 20000 };
            for (int i = 0; i < 5; i++) l.markers.Add(Item($"Chip {i + 1}", Polar(36f + i * 72f, 10f)));
            l.markers.Add(Zone("Center", Vector2.zero, 2.5f));
            l.hazards.waves.Add(Wave("Triple I", 40f, 6, 1.1f, F(cube, 35f), F(halfMoon, 35f), F(cone, 30f, 2)));
            l.hazards.waves.Add(Wave("Triple II", 40f, 6, 1.05f, F(cube, 30f), F(halfMoon, 35f), F(cone, 35f, 2)));
            l.hazards.waves.Add(Wave("Spike: Everything", 12f, 8, 0.8f, F(cube, 30f), F(halfMoon, 30f), F(cone, 40f, 3)));
            l.hazards.waves.Add(Wave("Triple III", 88f, 7, 1.0f, F(cube, 30f), F(halfMoon, 35f), F(cone, 35f, 3)));
        }

        /// <summary>
        /// The debt-zero final gauntlet (GDD §5.7): survive the known families at the highest density and caps of the game.
        /// No payout, no penalty (FinaleOutcomeCommitted decides). PROVISIONAL recipe awaiting HCD approval.
        /// </summary>
        static void BuildFinale(DeathDebtLevelDefinition l, HazardDefinition cube, HazardDefinition halfMoon, HazardDefinition cone)
        {
            l.displayName = "The Final Gauntlet";
            l.objective = new LevelObjective { type = ObjectiveType.Survival, timeLimitSeconds = 100f };
            l.economy = new MinigameEconomy
            {
                payout = 0, penalty = PenaltyKind.None,
                briefing = "No cards. No cash. No second chances. Outlast every hazard for 100 seconds.",
            };
            l.hazards.waves.Add(Wave("Overture", 20f, 7, 0.9f, F(cube, 40f), F(halfMoon, 40f), F(cone, 20f, 2)));
            l.hazards.waves.Add(Wave("Crossfire", 25f, 8, 0.75f, F(cube, 35f), F(halfMoon, 40f), F(cone, 25f, 3)));
            l.hazards.waves.Add(Wave("Spike: The Hunt", 15f, 10, 0.6f, F(cube, 25f), F(halfMoon, 30f), F(cone, 45f, 5)));
            l.hazards.waves.Add(Wave("Curtain Call", 40f, 9, 0.7f, F(cube, 30f), F(halfMoon, 35f), F(cone, 35f, 4)));
        }

        // ---------------- ending ----------------

        static EndingSequence EnsureEnding()
        {
            var existing = AssetDatabase.LoadAssetAtPath<EndingSequence>(EndingPath);
            if (existing != null) return existing;
            var e = ScriptableObject.CreateInstance<EndingSequence>();
            // Copy deck: Docs/UX/G4_UX_Spec.md §7–§8 (Creative / UX, PROVISIONAL pending HCD tone approval).
            e.cards = new List<EndingSequence.Card>
            {
                C("", "The last hazard goes quiet. The arena is silent. Your hands will not stop shaking, but you are standing."),
                C("HOST", "Ladies and gentlemen... our contestant! A perfect finish. Let's hear it for them!"),
                C("", "The applause comes from speakers. Up in the box, the faceless shapes sit very still."),
                C("HOST", "That is the end of the show. I wish I could say it was a pleasure.", true),
                C("", "The smile on the mask does not change. The voice under it does. The cameras are off.", true),
                C("HOST", "Go on. The door is open. It is no trick. We honour our contracts. Even this one.", true),
                C("", "The exit door swings wide. Dawn light, cold and real, spills across the stone."),
                C("CONTESTANT", "I don't owe you anything anymore."),
                C("", "No one stops you. The marquee behind you gutters to a dim flicker, then holds."),
                C("", "Under your arm: the recorded broadcast and the ledger. Every number. Every name they used."),
                C("CONTESTANT", "They watched us long enough. Now everyone gets to see what happens in there."),
                C("", "You walk toward the road and the city beyond. You are free. And you are going to tell them."),
            };
            e.credits = "THE NEXT CONTESTANT\nTeam Soup LLC\nHuman Creative Director\nMulti-agent production (Claude)\nOriginal placeholder art and procedural audio\nThank you for playing.";
            AssetDatabase.CreateAsset(e, EndingPath);
            return e;
        }

        static EndingSequence.Card C(string speaker, string text, bool cold = false) =>
            new EndingSequence.Card { speaker = speaker, text = text, cold = cold };

        // ---------------- helpers (same shapes as G2) ----------------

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
