using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-A7 (Assignment 7, HCD playtest feedback 2026-11-29): the three A7 race courses R1 / R2 / R3 as NEW courses. The L02, S2, B4 and
    /// N6 courses and their prefabs are protected sources: never regenerated or edited by this file. A7 module prefabs are either
    /// <b>copies</b> of the already-patched sources (AssetDatabase.CopyAsset keeps every hand patch; ids renamed) or <b>new generators</b>;
    /// every later change is an idempotent tagged pass. All R specs are <c>preserved</c>, so the generic NPC-003 rebuild never regenerates
    /// them. Menu: Death Debt ▸ TNC-A7 ▸ …  All values TEMP unless the HCD approved them (see the A7 decision log).
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        public const string R1ConfigPath = Root + "/NPC008_R1Config.asset";
        public const string R2ConfigPath = Root + "/NPC008_R2Config.asset";
        const string CeilingHazardPath = "Assets/DeathDebt/Settings/CannonHazards/A7_CannonCubeCeilingHazard.asset";
        const string A7Tag = "A7 PATCH";

        public static readonly CourseSpec R1Spec = new CourseSpec
        {
            courseId = "R1", configPath = R1ConfigPath, levelAssetPath = Root + "/NPC008_R1_EscapeTheCollapse.asset", rootName = "NPC008_Race1", hostName = "NPC008 Course R1",
            levelIdSeed = "NPC008-R1", levelDisplayName = "Race 1: Escape the Collapse", startPadFile = "R1_StartPad",
            generators = new (string, Func<GameObject>)[]
            {
                ("R1_StartPad", BuildR1StartPad), ("R1_M01_SteppingStones", BuildR1M01), ("R1_M02_SlideGateRun", null),
                ("R1_M03_PlatformGap", null), ("R1_M04_DoorGauntlet", BuildR1M04), ("R1_M05_TumbleRamp", BuildR1M05),
            },
            sequenceFiles = new[] { "R1_M01_SteppingStones", "R1_M02_SlideGateRun", "R1_M03_PlatformGap", "R1_M04_DoorGauntlet", "R1_M05_TumbleRamp" },
            sequenceSeconds = new[] { 22f, 14f, 18f, 16f, 20f },
            origin = new Vector3(610f, 0f, 0f), expectedHazardDistribution = "", preserved = true,
            sweeperFiles = new[] { "R1_M02_SlideGateRun", "R1_M04_DoorGauntlet" }, dispenserFiles = new[] { "R1_M05_TumbleRamp" },
        };

        public static readonly CourseSpec R2Spec = new CourseSpec
        {
            courseId = "R2", configPath = R2ConfigPath, levelAssetPath = Root + "/NPC008_R2_RouteChoice.asset", rootName = "NPC008_Race2", hostName = "NPC008 Course R2",
            levelIdSeed = "NPC008-R2", levelDisplayName = "Race 2: Route Choice", startPadFile = "R2_StartPad",
            generators = new (string, Func<GameObject>)[]
            {
                ("R2_StartPad", null), ("R2_M01_CannonLane", null), ("R2_M02_SweeperHub", null),
                ("R2_M03_TwinSweepers", BuildR2M03), ("R2_M04_ThreeBridges", null), ("R2_M05_SpiralPlaza", BuildR2M05),
            },
            sequenceFiles = new[] { "R2_M01_CannonLane", "R2_M02_SweeperHub", "R2_M03_TwinSweepers", "R2_M04_ThreeBridges", "R2_M05_SpiralPlaza" },
            sequenceSeconds = new[] { 24f, 24f, 24f, 24f, 24f },
            origin = new Vector3(700f, 0f, 0f), expectedHazardDistribution = "", preserved = true,
            sweeperFiles = new[] { "R2_M02_SweeperHub", "R2_M03_TwinSweepers" }, dispenserFiles = new string[0],
        };

        // ===================================================================================== menus

        [MenuItem("Death Debt/TNC-A7/Build R1 + R2 Module Prefabs (A7, idempotent)", priority = 1)]
        static void BuildA7PrefabsMenu() => Debug.Log(BuildA7Prefabs(false));
        [MenuItem("Death Debt/TNC-A7/Rebuild R1 In Scene", priority = 10)]
        static void RebuildR1Menu() => Debug.Log(RebuildCourse(R1Spec, true));
        [MenuItem("Death Debt/TNC-A7/Rebuild R2 In Scene", priority = 11)]
        static void RebuildR2Menu() => Debug.Log(RebuildCourse(R2Spec, true));

        // ===================================================================================== A7 sequence, cards, launches

        public const string A7SequencePath = "Assets/DeathDebt/Experimental/Contestants/Config/NPC008_Sequence_A7.asset";
        const string A7CardsDir = "Assets/DeathDebt/Experimental/Contestants/Resources/TncA7/Cards";

        [MenuItem("Death Debt/TNC-A7/Wire A7 Sequence + Cards Into Scene (saves)", priority = 20)]
        static void WireA7Menu() => Debug.Log(WireA7(true));
        [MenuItem("Death Debt/TNC-A7/Launch ▸ Full Competition (A7 playtest)", priority = 40)]
        static void LaunchA7Full() => Debug.Log(SetA7Launch(CompetitionLaunch.FullCompetition, 1));
        [MenuItem("Death Debt/TNC-A7/Launch ▸ Race 1 only", priority = 41)]
        static void LaunchA7R1() => Debug.Log(SetA7Launch(CompetitionLaunch.SingleStage, 1));
        [MenuItem("Death Debt/TNC-A7/Launch ▸ Race 2 only", priority = 42)]
        static void LaunchA7R2() => Debug.Log(SetA7Launch(CompetitionLaunch.SingleStage, 2));
        [MenuItem("Death Debt/TNC-A7/Launch ▸ Race 3 only", priority = 43)]
        static void LaunchA7R3() => Debug.Log(SetA7Launch(CompetitionLaunch.SingleStage, 3));

        public static string SetA7Launch(CompetitionLaunch launch, int stage, string module = null)
        {
            var sc = AssetDatabase.LoadAssetAtPath<CompetitionSequenceConfig>(A7SequencePath);
            if (sc == null) return "[A7] no A7 sequence — run Wire A7 first";
            sc.launch = launch; sc.launchStageNumber = stage; if (module != null) sc.launchModuleId = module;
            sc.tuningPreset = Npc006Preset.Standard; sc.experiment = Npc006Experiment.Target;
            EditorUtility.SetDirty(sc); AssetDatabase.SaveAssetIfDirty(sc);
            return $"[A7] launch = {launch} {(launch == CompetitionLaunch.SingleStage ? "stage " + stage : launch == CompetitionLaunch.SingleModule ? module : "")} (applies at the next Play)";
        }

        /// <summary>The A7 competition: R1 → R2 → R3 (the ART03 minigames are not stages; the path's Final Gauntlet follows, entered
        /// automatically). The NPC-005 three-stage preset stays untouched for the regression launches. Also the economy cards.</summary>
        public static string WireA7(bool save)
        {
            var sb = new StringBuilder("[A7] Wire\n");
            var sc = AssetDatabase.LoadAssetAtPath<CompetitionSequenceConfig>(A7SequencePath);
            if (sc == null) { sc = ScriptableObject.CreateInstance<CompetitionSequenceConfig>(); AssetDatabase.CreateAsset(sc, A7SequencePath); sb.AppendLine("  created " + A7SequencePath); }
            sc.presetName = "A7 Assignment 7 (Race 1 → Race 2 → Race 3 → Final Gauntlet)";
            sc.stages = new List<CompetitionStage>
            {
                new CompetitionStage { enabled = true, kind = CompetitionStageKind.Course, courseId = "R1", title = "ESCAPE THE COLLAPSE" },
                new CompetitionStage { enabled = true, kind = CompetitionStageKind.Course, courseId = "R2", title = "CHOOSE YOUR ROUTE" },
                new CompetitionStage { enabled = true, kind = CompetitionStageKind.Course, courseId = "R3", title = "THE FINAL RACE" },
            };
            sc.launch = CompetitionLaunch.FullCompetition; sc.launchStageNumber = 1; sc.devOnlyCourses = new List<string> { "N6" };
            sc.tuningPreset = Npc006Preset.Standard; sc.experiment = Npc006Experiment.Target;
            EditorUtility.SetDirty(sc); AssetDatabase.SaveAssetIfDirty(sc);
            sb.AppendLine("  stages: R1 ESCAPE THE COLLAPSE, R2 CHOOSE YOUR ROUTE, R3 THE FINAL RACE; finale = the path's Final Gauntlet");
            EnsureFolder(A7CardsDir);
            Card(sb, "C06_CashBoost", "C06", "Cash Boost", "+25% value on cash pickups", "CASH+", CardEffect.CashPickupBoost, 0.25f, 5000);
            Card(sb, "C07_TreasureBoost", "C07", "Treasure Boost", "+25% value on treasure chests you claim", "GOLD+", CardEffect.TreasureBoost, 0.25f, 7500);
            Card(sb, "C08_ContractBoost", "C08", "Contract Boost", "+50% Contract bonus", "DEAL+", CardEffect.ContractBoost, 0.5f, 6000);
            // TNC-FINAL-001 (HCD-approved scope, values TEMP / unapproved): movement and mining cards, human only.
            Card(sb, "C09_JumpHeight", "C09", "Jump Height", "+15% jump height", "JUMP+", CardEffect.JumpHeight, 0.15f, 6000);
            Card(sb, "C10_SlideSpeed", "C10", "Slide Speed", "+20% slide speed", "SLIDE+", CardEffect.SlideSpeed, 0.20f, 5000);
            Card(sb, "C11_RunSpeed", "C11", "Run Speed", "+12% run and sprint speed", "RUN+", CardEffect.RunSpeed, 0.12f, 5000);
            Card(sb, "C12_MiningSpeed", "C12", "Mining Speed", "+50% dig rate", "DIG+", CardEffect.MiningSpeed, 0.5f, 5000);
            Card(sb, "C13_MultiBlock", "C13", "Multi-Block", "+2 blocks per dig", "BLOCK+", CardEffect.MultiBlockMining, 2f, 7500, "+2 blocks");
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return sb.Append("  scene not wired (open the experiment scene)").ToString();
            var director = UnityEngine.Object.FindFirstObjectByType<ContestantDirector>();
            if (director == null) return sb.Append("  no ContestantDirector").ToString();
            Undo.RecordObject(director, "A7 sequence");
            director.sequenceConfig = sc;
            EditorUtility.SetDirty(director);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            if (save) UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"  director.sequenceConfig = {A7SequencePath}{(save ? " (scene saved)" : "")}");
            return sb.ToString();
        }

        static void Card(StringBuilder sb, string file, string id, string name, string text, string chip, CardEffect effect, float amount, long price, string unit = null)
        {
            string path = $"{A7CardsDir}/{file}.asset";
            var c = AssetDatabase.LoadAssetAtPath<CardDefinition>(path);
            if (c == null) { c = ScriptableObject.CreateInstance<CardDefinition>(); AssetDatabase.CreateAsset(c, path); }
            c.id = id; c.displayName = name; c.effectText = text + " (TEMP)"; c.chipLabel = chip; c.effect = effect; c.amount = amount;
            c.maxPicks = 2; c.alwaysOffer = false; c.rarity = Core.Run.CardRarity.Common; c.price = price;
            EditorUtility.SetDirty(c); AssetDatabase.SaveAssetIfDirty(c);
            string per = unit ?? $"+{amount * 100f:0}%";
            sb.AppendLine($"  card {id} {name}: {effect} {per} per pick, ${price:N0}, max 2 (TEMP)");
        }

        // ===================================================================================== the A7 build

        /// <summary>Creates (copies / generates) the R1 and R2 module prefabs that are missing, then runs every idempotent A7 pass and the
        /// configs. <paramref name="regenerateGenerated"/> overwrites the GENERATED R prefabs only (never a source, never a copy).</summary>
        public static string BuildA7Prefabs(bool regenerateGenerated)
        {
            var sb = new StringBuilder("[A7] Build R1 + R2 prefabs\n");
            EnsureFolder(ModulesDir);
            EnsureCeilingHazard(sb);
            // ---- copies of patched sources (ids renamed; content kept)
            CopyModule("S2_M02_SlideGateRun", "R1_M02_SlideGateRun", "R1-M02", ("S2M02-", "R1M02-"), sb);
            CopyModule("L02_M03_PlatformGap", "R1_M03_PlatformGap", "R1-M03", ("M03-", "R1M03-"), sb);
            CopyModule("S2_StartPad", "R2_StartPad", "R2-START", ("S2-START-", "R2-START-"), sb);
            CopyModule("L02_M01_CannonLane", "R2_M01_CannonLane", "R2-M01", ("M01-", "R2M01-"), sb);
            CopyModule("L02_M02_SweeperHub", "R2_M02_SweeperHub", "R2-M02", ("M02-", "R2M02-"), sb);
            CopyModule("S2_M04_ThreeBridges", "R2_M04_ThreeBridges", "R2-M04", ("S2M04-", "R2M04-"), sb);
            // ---- generated
            foreach (var spec in new[] { R1Spec, R2Spec })
                foreach (var (file, build) in spec.generators)
                {
                    if (build == null) continue;
                    string path = $"{ModulesDir}/{file}.prefab";
                    if (!regenerateGenerated && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) { sb.AppendLine($"  kept   {path}"); continue; }
                    var go = build();
                    PrefabUtility.SaveAsPrefabAsset(go, path);
                    UnityEngine.Object.DestroyImmediate(go);
                    sb.AppendLine($"  generated {path}");
                }
            // ---- configs (A7-owned fields rewritten every time)
            A7Config(R1Spec, sb, total: 117f, deadlines: new List<float> { 34f, 52f, 73f, 94f, 117f }, warn: 6f, /* TNC-FINAL-001 D-F-01 (HCD): +30 % (was 90 s, 26/40/56/72/90), same for every contestant, after the traversal fixes */ /* A7 journey retune (TEMP): Stepping Stones +4 s (20 start together) */ progression: L02Progression.Pursuit, cash: true);
            A7Config(R2Spec, sb, total: 120f, deadlines: new List<float> { 24f, 48f, 72f, 96f, 120f }, warn: 7f, progression: L02Progression.FreeRace, cash: true);
            // ---- hazard geometry (low/high arms from the R config; dispensers) on the R prefabs only
            sb.Append(Npc004Builder.ApplyHazardGeometry(R1ConfigPath, R1Spec.sweeperPrefabs, R1Spec.dispenserPrefabs));
            sb.Append(Npc004Builder.ApplyHazardGeometry(R2ConfigPath, R2Spec.sweeperPrefabs, R2Spec.dispenserPrefabs));
            // ---- A7 content passes
            sb.AppendLine(PatchR1M03Cannons());
            sb.AppendLine(PatchR1M05Assist());
            sb.AppendLine(PatchR2M01CeilingTurrets());
            sb.AppendLine(PatchR2M04Bridges());
            sb.AppendLine(PatchTutorial("R1_M02_SlideGateRun", TncTutorialMark.Action.CrouchSlide, new Vector3(0f, 0f, 6.3f), 5f));
            sb.AppendLine(PatchTutorial("R1_M03_PlatformGap", TncTutorialMark.Action.Interact, new Vector3(0.8f, 0f, 2.2f), 5f));
            sb.AppendLine(PatchWaterAndSigns("R1_M02_SlideGateRun", false));
            sb.AppendLine(PatchWaterAndSigns("R1_M03_PlatformGap", true));
            sb.AppendLine(PatchWaterAndSigns("R2_StartPad", false));
            sb.AppendLine(PatchWaterAndSigns("R2_M01_CannonLane", false));
            sb.AppendLine(PatchWaterAndSigns("R2_M02_SweeperHub", true));
            sb.AppendLine(PatchWaterAndSigns("R2_M04_ThreeBridges", true));
            sb.AppendLine(TncModuleTitleInstaller.InstallOnCoursePrefabs("R1_", "R2_")); // TNC-FINAL-001 A01: every R1/R2 module title is human-only, one-time
            // ---- cash (A7 spot tables replace the copied GD-25 cash)
            foreach (var kv in A7CashSpots()) sb.AppendLine(ApplyCash($"{ModulesDir}/{kv.Key}", kv.Value));
            // ---- finish: pen + Treasure Dig (2× area, 2× depth, 10 chests), lifted to the finish height
            sb.AppendLine(A7FinishArena("R1_M05_TumbleRamp", "R1"));
            sb.AppendLine(A7FinishArena("R2_M05_SpiralPlaza", "R2"));
            AssetDatabase.SaveAssetIfDirty(AssetDatabase.LoadAssetAtPath<Level02Config>(R1ConfigPath));
            AssetDatabase.SaveAssetIfDirty(AssetDatabase.LoadAssetAtPath<Level02Config>(R2ConfigPath));
            return sb.ToString();
        }

        // ===================================================================================== helpers

        /// <summary>Copies a source module prefab once (never overwrites an existing copy), then renames its ids (module, route nodes,
        /// pickups, course-piece ids) so two courses never share an id. The source is not touched.</summary>
        static void CopyModule(string srcFile, string dstFile, string newId, (string from, string to) prefix, StringBuilder sb)
        {
            string src = $"{ModulesDir}/{srcFile}.prefab", dst = $"{ModulesDir}/{dstFile}.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(dst) != null) { sb.AppendLine($"  kept   {dst} (copy)"); return; }
            if (!AssetDatabase.CopyAsset(src, dst)) { sb.AppendLine($"  FAILED copy {src} → {dst}"); return; }
            var root = PrefabUtility.LoadPrefabContents(dst);
            try
            {
                var m = root.GetComponent<L02Module>();
                string oldId = m.moduleId;
                m.moduleId = newId;
                m.catalogStatus = $"A7 copy of {oldId} (TNC-A7) - HCD review pending";
                root.name = $"{newId} {m.displayName}";
                foreach (var n in root.GetComponentsInChildren<L02RouteNode>(true))
                {
                    if (n.nodeId.StartsWith(prefix.from)) n.nodeId = prefix.to + n.nodeId.Substring(prefix.from.Length);
                    else n.nodeId = newId + "-" + n.nodeId;
                    n.gameObject.name = "Node " + n.nodeId;
                }
                foreach (var p in root.GetComponentsInChildren<L02CashPickup>(true)) p.pickupId = p.pickupId.Replace(oldId, newId);
                foreach (var c in root.GetComponentsInChildren<CoursePiece>(true)) if (!string.IsNullOrEmpty(c.pieceId)) c.pieceId = newId + ":" + c.pieceId;
                PrefabUtility.SaveAsPrefabAsset(root, dst);
                sb.AppendLine($"  copied {src} → {dst} as {newId} (ids renamed)");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void EditA7(string file, Action<GameObject, L02Module, Transform> edit, StringBuilder sb, string what)
        {
            string path = $"{ModulesDir}/{file}.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { sb.Append($"  missing {path}"); return; }
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var m = root.GetComponent<L02Module>();
                var old = root.transform.Find(A7Tag + " " + what);
                if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
                var tag = Empty(root.transform, A7Tag + " " + what, Vector3.zero).transform;
                edit(root, m, tag);
                m.Collect();
                foreach (var tr in root.GetComponentsInChildren<Transform>(true)) GameObjectUtility.RemoveMonoBehavioursWithMissingScript(tr.gameObject); // A7-owned prefab: drop stale script refs (pre-split saves)
                PrefabUtility.SaveAsPrefabAsset(root, path);
                sb.Append($"  {file}: {what} applied");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void A7Config(CourseSpec spec, StringBuilder sb, float total, List<float> deadlines, float warn, L02Progression progression, bool cash)
        {
            var cfg = EnsureConfig(spec, sb);
            cfg.sequence = new List<L02SequenceEntry>();
            cfg.startPad = Prefab(spec.startPadFile);
            float prev = 0f;
            for (int i = 0; i < spec.sequenceFiles.Length; i++)
            {
                float sec = i < deadlines.Count ? deadlines[i] - prev : spec.sequenceSeconds[i];
                prev = i < deadlines.Count ? deadlines[i] : prev + sec;
                cfg.sequence.Add(new L02SequenceEntry { module = Prefab(spec.sequenceFiles[i]), enabled = true, phaseSeconds = sec });
            }
            cfg.totalSeconds = total;
            cfg.levelOrigin = spec.origin;
            cfg.launchMode = L02LaunchMode.FullPath;
            cfg.progression = progression;
            cfg.cashPickups = cash;
            cfg.collapsePressure = CollapsePressure.Custom;
            cfg.collapseDeadlines = new List<float>(deadlines);
            cfg.collapseWarningSeconds = warn;
            cfg.sweeperArmPattern = SweeperArmPattern.AlternateLowHigh;
            cfg.useQualifiedPen = true;
            cfg.ordinaryEdgeRule = PerimeterRule.DamageAndReset;
            cfg.firstPlaceBonus = 10000;
            EditorUtility.SetDirty(cfg);
            string bad = cfg.ValidatePacing();
            sb.AppendLine($"  config {spec.configPath}: total {total} s, deadlines {string.Join("/", deadlines)}, warn {warn}, {progression}{(cash ? " + cash" : "")}; pacing {(bad == null ? "OK" : bad)}");
        }

        /// <summary>D-A7-05 (data-only opt-in, no shared code change): a ceiling Cube cannon = the production Cube hazard with SNAPSHOT
        /// steering, i.e. one straight 3D line at the target's body point (Linear cannons are level-only by design).</summary>
        static void EnsureCeilingHazard(StringBuilder sb)
        {
            if (AssetDatabase.LoadAssetAtPath<HazardDefinition>(CeilingHazardPath) != null) { sb.AppendLine("  kept   " + CeilingHazardPath); return; }
            var cube = AssetDatabase.LoadAssetAtPath<HazardDefinition>(CubeHazard);
            var h = UnityEngine.Object.Instantiate(cube);
            h.name = "A7_CannonCubeCeilingHazard";
            h.displayName = "Cube (ceiling, aimed)";
            h.steering = HazardSteering.TargetSnapshot;
            AssetDatabase.CreateAsset(h, CeilingHazardPath);
            sb.AppendLine("  created " + CeilingHazardPath + " (Cube copy, TargetSnapshot steering: straight 3D line from the ceiling)");
        }

        static void Water(Transform parent, Vector3 centre, Vector2 size)
        {
            var w = Empty(parent, "Water (recoverable pit, TncWater)", centre);
            var tw = w.AddComponent<TncWater>();
            tw.size = size;
            tw.cells = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(size.x, size.y) / 1.6f), 6, 40);
        }

        /// <summary>Recoverable pits read as water; module title signs (seen down the lane) are hidden — the human sees a module banner
        /// as they approach instead (A7 slide 2).</summary>
        static string PatchWaterAndSigns(string file, bool water)
        {
            var sb = new StringBuilder();
            EditA7(file, (root, m, tag) =>
            {
                // TNC-FINAL-001 A01 (FINAL-BUG-004): module title signs are no longer hidden for good; TncModuleTitle shows each ONCE to the human
                // on first approach, fades it, and keeps it hidden for the rest of the run (geometry/hazards/nodes untouched).
                TncModuleTitle.Install(root, out _);
                var ab = root.transform.Find("Abyss (no collider)");
                if (water)
                {
                    if (ab != null) ab.gameObject.SetActive(false);
                    Water(tag, new Vector3(0f, -1.6f, m.length * 0.5f), new Vector2(W + 6f, m.length + 2f));
                }
            }, sb, "water+signs");
            return sb.ToString();
        }

        static string PatchTutorial(string file, TncTutorialMark.Action action, Vector3 at, float radius)
        {
            var sb = new StringBuilder();
            EditA7(file, (root, m, tag) =>
            {
                var mk = Empty(tag, "TUTORIAL " + action, at).AddComponent<TncTutorialMark>();
                mk.action = action; mk.radius = radius;
            }, sb, "tutorial " + action);
            return sb.ToString();
        }

        static bool LooksLikeModuleTitle(string s) => !string.IsNullOrEmpty(s) && (s.Contains(" · ") && (char.IsDigit(s[0]) || s.StartsWith("S2")) || s.StartsWith("STAGE ") || s.StartsWith("LEVEL "));

        static void Pylon(Transform t, string id, float side, float z, float muzzleY, string hazardPath, string group, float delay, float interval, int maxActive, float x = 8.0f)
        {
            // A raised pylon INSIDE the bay (D-A7-05 level fire): the muzzle face is open air, so nothing smothers the shot at launch
            // (the old wall towers put the socket 0.18 m inside the side wall and its invisible safety panel).
            var hz = AssetDatabase.LoadAssetAtPath<HazardDefinition>(hazardPath);
            float px = side * (x + 0.7f);
            Box(t, "Pylon " + id, new Vector3(px, -3f + (muzzleY + 1.0f + 3f) * 0.5f, z), new Vector3(1.4f, muzzleY + 1.0f + 3f, 1.6f), Pink);
            Box(t, "PylonCap " + id, new Vector3(px, muzzleY + 1.06f, z), new Vector3(1.5f, 0.14f, 1.7f), Yellow, false);
            Box(t, "PylonStripe " + id, new Vector3(px, muzzleY - 0.6f, z), new Vector3(1.46f, 0.12f, 1.66f), Hazard, false);
            var s = Empty(t, "CannonSocket " + id, new Vector3(side * x, muzzleY, z));
            s.transform.localRotation = Quaternion.LookRotation(new Vector3(-side, 0f, 0f));
            var sock = s.AddComponent<L02CannonSocket>();
            sock.hazard = hz; sock.group = group; sock.firstShotDelay = delay; sock.interval = interval; sock.maxActive = maxActive;
        }

        // ===================================================================================== R1

        static GameObject BuildR1StartPad()
        {
            var go = NewModule("R1-START", "Start Pad", 0, 9f, out var m);
            m.isStartPad = true;
            m.primaryChallenge = "Line-up. Behind the line the floor is already falling away (A7: the threat is visible at the start).";
            m.catalogStatus = "NEW (TNC-A7) - HCD review pending";
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, 9f, 0f, 3f, Blue, DeepPurple);
            SideWall(t, -1f, 0f, 9f); SideWall(t, 1f, 0f, 9f);
            // Low back rail (0.9 m) so the collapse behind is visible from the 3rd-person camera; an invisible panel still holds bodies.
            Box(t, "BackRail", new Vector3(0f, 0.45f, -0.25f), new Vector3(W + 1f, 0.9f, 0.5f), Hazard);
            InvisiblePanel(t, "BackPanel (invisible)", new Vector3(0f, 2.6f, -0.25f), new Vector3(W + 1f, 3.4f, 0.4f));
            for (int i = -3; i <= 3; i++) Box(t, "RunChevron", new Vector3(i * 2.4f, 0.012f, 4.5f), new Vector3(1.1f, 0.02f, 1.1f), Yellow, false, Quaternion.Euler(0f, 45f, 0f));
            // The threat: a red-lit void with debris breaking away (TncCollapseThreat), a ragged edge strip and warning beacons.
            var threat = Empty(t, "COLLAPSE THREAT (A7)", new Vector3(0f, 0f, -0.6f));
            var glowMat = UnlitMat("A7_ThreatRed", new Color(2.4f, 0.25f, 0.15f));
            var glow = Box(threat.transform, "Threat glow", new Vector3(0f, -9f, -6f), new Vector3(W + 8f, 0.2f, 14f), glowMat, false);
            for (int i = 0; i < 9; i++) Box(threat.transform, "Ragged edge", new Vector3(-W * 0.5f + 1f + i * 2f, -0.35f - (i % 3) * 0.25f, -0.4f - (i % 2) * 0.5f), new Vector3(1.8f, 0.5f, 0.8f), DeepPurple, false, Quaternion.Euler((i % 2) * 14f, 0f, (i % 3 - 1) * 9f));
            foreach (float sx in new[] { -1f, 1f }) Cyl(threat.transform, "Beacon", new Vector3(sx * (W * 0.5f + 0.4f), 2.2f, 0.3f), 0.25f, 0.5f, glowMat, false);
            var ct = threat.AddComponent<TncCollapseThreat>(); ct.width = W; ct.depth = 10f; ct.glow = glow.GetComponent<Renderer>(); ct.tileMat = DeepPurple;
            BuildHostPodium(t);
            m.exitGate = Gate(t, 9f, 0f, "", Magenta);
            SpawnGrid(m, t, 2.0f, 0f, 5, 4, 3f, 1.5f);
            m.holdNode = Node(t, "R1-START-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 5.5f), 3f);
            var exit = Node(t, "R1-START-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, 8.3f), 4.0f); // TNC-FINAL-001: wide (no centre funnel into M01)
            Link(m.holdNode, exit); m.entryNodes.Add(m.holdNode); m.exitNodes.Add(exit);
            Abyss(t, -12f, 9f, 0f);
            var tut = Empty(t, "TUTORIAL move+sprint", new Vector3(0f, 0f, 3f)).AddComponent<TncTutorialMark>();
            tut.action = TncTutorialMark.Action.MoveSprint; tut.radius = 30f;
            return go;
        }

        const string HostPrefab = "Assets/DeathDebt/The Next Contestant Synty Export/Characters/SM_Chr_RingLeader_01 Variant.prefab";
        const string HostController = "Assets/DeathDebt/Experimental/CinematicLab/Animation/CinematicLab_Host.controller";

        /// <summary>A7 slide 2: the visible host on a lit podium left of the start line, a small reacting crowd behind, and the opening
        /// shot marks (host / threat behind the line / course to the FINISH). Collider-free presentation.</summary>
        static void BuildHostPodium(Transform t)
        {
            var root = Empty(t, "A7 HOST SET", Vector3.zero).transform;
            var set = root.gameObject.AddComponent<TncHostSet>();
            var pod = Empty(root, "Podium", new Vector3(-W * 0.5f - 3.6f, 0f, 4.5f)).transform;
            Cyl(pod, "Podium base", new Vector3(0f, 0.6f, 0f), 1.6f, 1.2f, Magenta, false);
            Cyl(pod, "Podium rim", new Vector3(0f, 1.22f, 0f), 1.68f, 0.06f, Mat("A7_MarqueeGold", new Color(1f, 0.78f, 0.2f), 0.7f), false);
            Box(pod, "Desk", new Vector3(0.9f, 1.75f, 0f), new Vector3(0.6f, 1.1f, 1.5f), Mat("A7_MarqueeGold", new Color(1f, 0.78f, 0.2f), 0.7f), false);
            var hostPf = AssetDatabase.LoadAssetAtPath<GameObject>(HostPrefab);
            if (hostPf != null)
            {
                var h = (GameObject)PrefabUtility.InstantiatePrefab(hostPf, pod);
                h.name = "Host (RingLeader)";
                h.transform.localPosition = new Vector3(0f, 1.2f, 0f);
                h.transform.localRotation = Quaternion.Euler(0f, 100f, 0f); // faces the line-up (course +x, slightly toward the start)
                foreach (var c in h.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
                var an = h.GetComponentInChildren<Animator>() ?? h.AddComponent<Animator>();
                an.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(HostController);
                an.applyRootMotion = false;
                set.host = an;
            }
            var key = Empty(pod, "Host key light", new Vector3(3f, 6f, 0f)); key.transform.localRotation = Quaternion.LookRotation(new Vector3(-3f, -4.6f, 0f));
            var l = key.AddComponent<Light>(); l.type = LightType.Spot; l.range = 14f; l.spotAngle = 40f; l.intensity = 22f; l.color = new Color(1f, 0.9f, 0.75f); l.shadows = LightShadows.None;
            // a small studio crowd behind the host (same spectator rig as the course stands)
            var ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(SpectatorController);
            var chars = AssetDatabase.FindAssets("t:Prefab SM_Gen_Chr_", new[] { CharactersDir.TrimEnd('/') }).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.Contains("Skeleton") && !p.Contains("Charred") && !p.Contains("Underwear") && !p.Contains("Robot")).OrderBy(p => p).Select(AssetDatabase.LoadAssetAtPath<GameObject>).Where(g => g != null).ToList();
            var stand = Empty(root, "Crowd stand", new Vector3(-W * 0.5f - 8.2f, 0f, 4.5f)).transform;
            stand.localRotation = Quaternion.Euler(0f, 90f, 0f);
            var rng = new System.Random(77);
            for (int tier = 0; tier < 3; tier++)
            {
                float back = tier * 1.4f, hgt = 1.2f + tier * 0.8f;
                Box(stand, "Tier", new Vector3(0f, hgt * 0.5f - 0.5f, -back), new Vector3(12f, hgt, 1.4f), tier % 2 == 0 ? DeepPurple : Purple, false);
                if (chars.Count == 0 || ctrl == null) continue;
                for (int s = 0; s < 7; s++)
                {
                    var c = (GameObject)PrefabUtility.InstantiatePrefab(chars[(s * 5 + tier * 3) % chars.Count], stand);
                    c.name = $"Crowd {tier}-{s}";
                    c.transform.localPosition = new Vector3(-5.4f + s * 1.8f + (float)(rng.NextDouble() - 0.5) * 0.3f, hgt - 0.52f, -back - 0.1f);
                    foreach (var col in c.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(col);
                    var an = c.GetComponentInChildren<Animator>() ?? c.AddComponent<Animator>();
                    an.runtimeAnimatorController = ctrl; an.applyRootMotion = false;
                    foreach (var r in c.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    var sp = an.gameObject.GetComponent<DeathDebt.Experimental.StudioArena.Audience.StudioSpectator>() ?? an.gameObject.AddComponent<DeathDebt.Experimental.StudioArena.Audience.StudioSpectator>();
                    sp.animator = an; sp.restPhase = (float)rng.NextDouble(); sp.restSpeed = 0.9f + (float)rng.NextDouble() * 0.2f;
                    set.crowd.Add(sp);
                }
            }
            Box(stand, "Crowd banner", new Vector3(0f, 4.6f, -3.2f), new Vector3(10f, 1.6f, 0.1f), Magenta, false);
            // shot marks (module-local): camera position + look target
            Transform Mark(string n, Vector3 p) => Empty(root, n, p).transform;
            set.shotHost = Mark("Shot: host", new Vector3(-5.2f, 2.6f, 9.5f)); set.lookHost = Mark("Look: host", new Vector3(-W * 0.5f - 3.6f, 2.9f, 4.5f));
            set.shotThreat = Mark("Shot: threat", new Vector3(3.5f, 4.2f, 14f)); set.lookThreat = Mark("Look: threat", new Vector3(0f, 0.2f, -3f));
            set.shotCourse = Mark("Shot: course", new Vector3(0f, 7.5f, -4f)); set.lookCourse = Mark("Look: course", new Vector3(0f, 14f, 120f));
        }

        /// <summary>A7 slide 10: Stepping Stones at TWICE the traversal length (pit 15 m → 30 m), Linear turrets kept (now on raised pylons,
        /// level fire, with cover posts), and the YELLOW stones are bounce pads that throw you forward to the next yellow stone.</summary>
        static GameObject BuildR1M01()
        {
            float near = 4f, far = 34f, L = 39f;
            var go = NewModule("R1-M01", "Stepping Stones", 1, L, out var m);
            m.primaryChallenge = "Precision jumping and route selection, twice as long: big blue stones on run hops under crossfire, YELLOW bounce stones that throw you forward, or red sprint gaps.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Stepping stones over water (3 lanes; yellow = bounce pads)", source = "L02 collapse floors + CourseBouncePad + perimeter DamageAndReset", skill = "jumping, sprinting, route selection" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Linear crossfire from raised pylons (4 Cube cannons)", source = "Production cannons: CannonCubeHazard (level fire)", skill = "timing, cover" });
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 10;
            m.catalogStatus = "NEW (TNC-A7, from S2-M01) - HCD review pending";
            m.difficultyNotes = "pit 30 m (2× S2-M01 15 m) · L 4.0 m stones / C yellow bounce stones / R 3.9 m sprint gaps · pylons fire level at 1.0 m · fall 10 HP + reset";
            var t = go.transform;
            Tiles(t, "NearLedge", -W * 0.5f, W * 0.5f, 0f, near, 0f, 2f, Pink, Purple);
            Tiles(t, "FarLedge", -W * 0.5f, W * 0.5f, far, L, 0f, 2.5f, Pink, Purple);
            SideWall(t, -1f, 0f, near); SideWall(t, -1f, far, L); SideWall(t, 1f, 0f, near); SideWall(t, 1f, far, L);
            foreach (float side in new[] { -1f, 1f }) InvisiblePanel(t, "PitPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.0f, (near + far) * 0.5f), new Vector3(0.3f, 7f, far - near));
            var lanes = new (string id, float x, float[] nodes, float len, float wid, bool hop, float risk)[]
            {
                ("L", -5.5f, new[] { 3.0f, 7.9f, 12.8f, 17.7f, 22.6f, 27.5f, 32.4f }, 4.0f, 4.0f, true, 0.3f),
                ("C", 0f, new[] { 3.0f, 7.9f, 12.8f, 17.7f, 22.6f, 27.5f, 32.4f }, 2.6f, 3.0f, true, 0.45f),
                ("R", 5.5f, new[] { 2.6f, 9.3f, 16.0f, 22.7f, 29.4f }, 2.8f, 3.0f, false, 0.75f),
            };
            var n0 = Node(t, "R1M01-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 3.0f); // TNC-FINAL-001: wide (no centre funnel)
            m.holdNode = Node(t, "R1M01-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 37.3f), 1.4f);
            foreach (var ln in lanes)
            {
                L02RouteNode prev = null;
                for (int i = 0; i < ln.nodes.Length; i++)
                {
                    float z = ln.nodes[i];
                    bool bounce = ln.id == "C" && i > 0;
                    if (i > 0)
                    {
                        var st = Box(t, $"Stone {ln.id}", new Vector3(ln.x, -0.25f, z), new Vector3(ln.wid, 0.5f, ln.len), ln.id == "R" ? Red : ln.id == "C" ? Yellow : Blue);
                        st.AddComponent<L02CollapseFloor>();
                        Box(t, "StoneRim (paint)", new Vector3(ln.x, 0.006f, z - ln.len * 0.5f + 0.09f), new Vector3(ln.wid + 0.02f, 0.01f, 0.18f), Hazard, false);
                        Box(t, "StonePillar", new Vector3(ln.x, -6f, z), new Vector3(0.8f, 11f, 0.8f), DeepPurple, false);
                        // A7 R1 journey fix: the pad's horizontal push ADDS to the runner's own speed (motor external velocity), so a forward launch
                        // (5.5 m/s + 6.5 m/s run) carried contestants ~10 m, past the next stone (4.9 m). The pad now throws almost straight up
                        // (vy 8.9 m/s, apex 2.0 m, 0.89 s airtime, +0.9 m/s forward): at run speed the landing is the next yellow stone
                        // (~6.6 m vs 4.9 ± 1.3), a sprint over-shoots (skill), a standing contestant bounces in place.
                        // TNC-A7 CAND2 (HCD: bounce on every contact, in place when hands-off): straight up at the same 9 m/s (apex 2.0 m).
                        if (bounce) BouncePadOn(t, $"R1M01-PAD-{i}", new Vector3(ln.x, 0f, z), new Vector2(ln.wid - 0.4f, ln.len - 0.4f), Vector3.up, 9.0f);
                    }
                    var j = Node(t, $"R1M01-{ln.id}-{i}", bounce ? L02NodeKind.Bounce : L02NodeKind.JumpGap, new Vector3(ln.x, 0f, z), 0.7f, ln.risk);
                    j.hop = ln.hop;
                    if (prev == null)
                    {
                        // TNC-FINAL-001 (FINAL-BUG-002, CAND2 WP1 #2): lane line-up node on the start ledge, in line with the first take-off.
                        var up = Node(t, $"R1M01-{ln.id}-UP", L02NodeKind.Waypoint, new Vector3(ln.x, 0f, Mathf.Max(0.5f, z - 2.2f)), 1.3f, ln.risk);
                        Link(n0, up); Link(up, j);
                    }
                    else Link(prev, j);
                    prev = j;
                }
                var land = Node(t, $"R1M01-{ln.id}-LAND", L02NodeKind.Waypoint, new Vector3(ln.x, 0f, far + 2.0f), 1.4f);
                Link(prev, land); Link(land, m.holdNode);
            }
            // Raised pylons (level fire at hip height 1.0 m) — exposure on the stones; cover posts on the blue lane.
            string g = m.hazardGroups[1].label;
            Pylon(t, "R1M01-L1", -1f, 10.5f, 1.0f, CubeHazard, g, 1.0f, 4.0f, 2);
            Pylon(t, "R1M01-R1", 1f, 16.0f, 1.0f, CubeHazard, g, 2.0f, 4.0f, 2);
            Pylon(t, "R1M01-L2", -1f, 24.5f, 1.0f, CubeHazard, g, 3.0f, 4.0f, 2);
            Pylon(t, "R1M01-R2", 1f, 30.0f, 1.0f, CubeHazard, g, 0.5f, 4.0f, 2);
            foreach (var z in new[] { 12.8f, 27.5f }) { Box(t, "CoverPost", new Vector3(-7.0f, 1.0f, z), new Vector3(0.9f, 2.0f, 1.4f), Purple); Box(t, "CoverPostCap", new Vector3(-7.0f, 2.06f, z), new Vector3(0.95f, 0.12f, 1.45f), Yellow, false); }
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.9f, 0f, 10, 2, 1.7f, 1.2f);
            var ex = Node(t, "R1M01-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Water(t, new Vector3(0f, -1.6f, (near + far) * 0.5f), new Vector2(W + 6f, far - near + 2f));
            var tut = Empty(t, "TUTORIAL jump", new Vector3(0f, 0f, 1.5f)).AddComponent<TncTutorialMark>();
            tut.action = TncTutorialMark.Action.Jump; tut.radius = 7f;
            return go;
        }

        /// <summary>A CourseBouncePad trigger lying on a surface (top at <paramref name="top"/>), footprint x × z, launching along the
        /// given local direction at <paramref name="speed"/> m/s (no horizontal damping, so the authored arc is the arc). Glowing rim.</summary>
        static CourseBouncePad BouncePadOn(Transform t, string id, Vector3 top, Vector2 footprint, Vector3 dir, float speed)
        {
            var go = Empty(t, "BouncePad " + id, top + new Vector3(0f, 0.25f, 0f));
            var bc = go.AddComponent<BoxCollider>(); bc.isTrigger = true; bc.size = new Vector3(footprint.x, 0.5f, footprint.y);
            var pad = go.AddComponent<CourseBouncePad>();
            pad.pieceId = id; pad.localLaunchDirection = dir; pad.playerLaunchSpeed = speed; pad.horizontalDamping = 0f;
            // TNC-A7 CAND2 (HCD: "there shouldn't be a cooldown"): one launch per fresh landing, no timer. A character re-arms when it has
            // left the trigger (separation 0.08 s, keyed per CourseActor so capsule + ragdoll parts count once); prolonged contact never re-launches.
            pad.ragdollLaunchSpeed = 5f; pad.rigidbodyLaunchSpeed = 6f; pad.cooldownSeconds = 0f;
            var rim = UnlitMat("A7_PadGlow", new Color(2.6f, 2.1f, 0.4f));
            Box(go.transform, "PadRing (paint)", new Vector3(0f, -0.235f, 0f), new Vector3(footprint.x * 0.75f, 0.02f, footprint.y * 0.75f), rim, false);
            Box(go.transform, "PadChevron (paint)", new Vector3(0f, -0.225f, 0f), new Vector3(footprint.x * 0.32f, 0.02f, footprint.x * 0.32f), White, false, Quaternion.Euler(0f, 45f, 0f));
            return pad;
        }

        /// <summary>A7 slide 6: Door Gauntlet, now module 4. Two door rows (one exploding fake per row), then the sweeper (arm length
        /// unchanged: 5.4 m) over a NARROWED platform that forks into two lanes passing UNDER its sweep — no walk-around exists.</summary>
        static GameObject BuildR1M04()
        {
            float L = 31f;
            var go = NewModule("R1-M04", "Door Gauntlet", 3, L, out var m);
            m.primaryChallenge = "Decision under pressure: pick a door in each row (a false door EXPLODES: 10 damage + knock-down), then take either fork under the sweeper.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Exploding false doors (2 rows × 3, 1 false per row)", source = "CourseKit GP_BumperDoor (fake = Medium impact) + CourseDoorMaze + A7 confetti", skill = "decision making" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Sweeper over a forked narrow platform (arm 5.4 m, low/high)", source = "CourseKit GP_Rotator + CourseImpactSource (Medium)", skill = "jump / slide timing" });
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 10;
            m.catalogStatus = "NEW (TNC-A7, from L02-M05) - HCD review pending";
            m.difficultyNotes = "doors: false = Medium impact (10 HP + ragdoll, 1 s immunity) · fork lanes 2.6 m at x ±3.0 under a 5.4 m sweep (hub 0,21) · water under the fork (10 HP + reset)";
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, 15.5f, 0f, 3f, Pink, Magenta);
            SideWall(t, -1f, 0f, 15.5f); SideWall(t, 1f, 0f, 15.5f);
            var doorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_BumperDoor.prefab");
            var mazeGo = Empty(t, "DoorMaze (CourseDoorMaze)", Vector3.zero);
            var maze = mazeGo.AddComponent<CourseDoorMaze>();
            maze.pieceId = "R1M04-MAZE"; maze.fakesPerRow = 1; maze.useRunSeed = false; maze.fixedSeed = 1;
            var rows = new List<CourseDoorMaze.Row>();
            float[] rowZ = { 5f, 11f }; float[] dx = { -5f, 0f, 5f };
            var doorNodes = new List<List<L02RouteNode>>();
            for (int r = 0; r < 2; r++)
            {
                var doors = new CourseBumperDoor[3]; var nodes = new List<L02RouteNode>();
                for (int i = 0; i < 3; i++)
                {
                    var d = (GameObject)PrefabUtility.InstantiatePrefab(doorPrefab, mazeGo.transform);
                    d.name = $"Door R{r + 1} D{i + 1} (GP_BumperDoor)";
                    d.transform.localPosition = new Vector3(dx[i], 0f, rowZ[r]); d.transform.localScale = new Vector3(1.6f, 1.6f, 1f);
                    var door = d.GetComponent<CourseBumperDoor>();
                    door.pieceId = $"R1M04-R{r + 1}-D{i + 1}";
                    door.fakeImpactTier = CourseImpactTier.Medium; // A7: false doors explode (10 damage + the linear-hit ragdoll)
                    door.rebumpCooldown = 1.2f;
                    doors[i] = door;
                    var dn = Node(t, $"R1M04-R{r + 1}-D{i + 1}", L02NodeKind.Door, new Vector3(dx[i], 0f, rowZ[r] + 0.9f), 0.8f); dn.door = door; nodes.Add(dn);
                    Text(d.transform, "?", new Vector3(0f, 1.5f, -0.2f), 0.35f, new Color(1f, 0.9f, 0.3f));
                }
                rows.Add(new CourseDoorMaze.Row { name = $"Row {r + 1}", doors = doors });
                doorNodes.Add(nodes);
                float half = 1.17f;
                float[] edges = { -W * 0.5f, dx[0] - half, dx[0] + half, dx[1] - half, dx[1] + half, dx[2] - half, dx[2] + half, W * 0.5f };
                for (int k = 0; k < edges.Length; k += 2)
                {
                    float a = edges[k], b = edges[k + 1];
                    Box(t, "DoorWall", new Vector3((a + b) * 0.5f, 2.25f, rowZ[r]), new Vector3(b - a, 4.5f, 0.6f), Purple);
                    Box(t, "DoorWallCap", new Vector3((a + b) * 0.5f, 4.55f, rowZ[r]), new Vector3(b - a + 0.05f, 0.15f, 0.7f), Yellow, false);
                }
            }
            maze.rows = rows.ToArray(); m.doorMaze = maze;
            // Fork: two narrow lanes (2.6 m) over water, both inside the 5.4 m sweep; the hub stands between them on a small plinth.
            const float hubZ = 21f, reach = 5.4f, laneX = 3.0f, laneW = 2.6f, forkZ0 = 15.5f, forkZ1 = 26.5f;
            foreach (float sx in new[] { -1f, 1f })
            {
                var lane = Box(t, sx < 0 ? "ForkLane L" : "ForkLane R", new Vector3(sx * laneX, -0.25f, (forkZ0 + forkZ1) * 0.5f), new Vector3(laneW, 0.5f, forkZ1 - forkZ0), Orange);
                lane.AddComponent<L02CollapseFloor>();
                for (float z = forkZ0 + 0.6f; z < forkZ1; z += 1.6f) Box(t, "LaneEdgePaint", new Vector3(sx * (laneX + laneW * 0.5f - 0.1f), 0.008f, z), new Vector3(0.2f, 0.01f, 0.8f), Yellow, false);
            }
            Cyl(t, "HubPlinth", new Vector3(0f, -0.25f, hubZ), 1.2f, 0.5f, DeepPurple).AddComponent<L02CollapseFloor>();
            var sweep = Sweeper(t, "R1M04", new Vector3(0f, 0f, hubZ), reach, 2, 46f, 90f);
            Tiles(t, "ExitFloor", -W * 0.5f, W * 0.5f, forkZ1, L, 0f, 3f, Pink, Magenta);
            SideWall(t, -1f, forkZ1, L); SideWall(t, 1f, forkZ1, L);
            foreach (float side in new[] { -1f, 1f }) InvisiblePanel(t, "PitPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.0f, (forkZ0 + forkZ1) * 0.5f), new Vector3(0.3f, 7f, forkZ1 - forkZ0));
            // Narrowing walls: nothing outside the two lanes but water.
            Tower(t, "R1M04-L", -1f, 18f, 0f, HalfMoonHazard, "Sweeper over a forked narrow platform (arm 5.4 m, low/high)", 2.0f, 5.0f, 1);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.7f, 0f);
            var n0 = Node(t, "R1M04-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            var c1 = Node(t, "R1M04-CHOICE-1", L02NodeKind.DoorChoice, new Vector3(0f, 0f, 2.8f), 1.6f);
            var mid = Node(t, "R1M04-CHOICE-2", L02NodeKind.DoorChoice, new Vector3(0f, 0f, 8.2f), 1.6f);
            var after2 = Node(t, "R1M04-AFTER-DOORS", L02NodeKind.Waypoint, new Vector3(0f, 0f, 13.6f), 1.6f);
            Link(n0, c1);
            foreach (var d in doorNodes[0]) { Link(c1, d); Link(d, mid); }
            foreach (var d in doorNodes[1]) { Link(mid, d); Link(d, after2); }
            var xl = Node(t, "R1M04-FORK-L", L02NodeKind.SweeperCross, new Vector3(-laneX, 0f, forkZ0 + 0.4f), 0.8f, 0.45f);
            var xr = Node(t, "R1M04-FORK-R", L02NodeKind.SweeperCross, new Vector3(laneX, 0f, forkZ0 + 0.4f), 0.8f, 0.55f);
            xl.rotator = xr.rotator = sweep; xl.sweeperReach = xr.sweeperReach = reach;
            var ll = Node(t, "R1M04-LANE-L", L02NodeKind.Narrow, new Vector3(-laneX, 0f, hubZ), 0.6f, 0.5f);
            var lr = Node(t, "R1M04-LANE-R", L02NodeKind.Narrow, new Vector3(laneX, 0f, hubZ), 0.6f, 0.5f);
            var el = Node(t, "R1M04-LANE-L-END", L02NodeKind.Waypoint, new Vector3(-laneX, 0f, forkZ1 + 0.8f), 1.0f);
            var er = Node(t, "R1M04-LANE-R-END", L02NodeKind.Waypoint, new Vector3(laneX, 0f, forkZ1 + 0.8f), 1.0f);
            m.holdNode = Node(t, "R1M04-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 28.8f), 1.6f);
            var ex = Node(t, "R1M04-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(after2, xl, xr); Link(xl, ll); Link(xr, lr); Link(ll, el); Link(lr, er); Link(el, m.holdNode); Link(er, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            Water(t, new Vector3(0f, -1.6f, (forkZ0 + forkZ1) * 0.5f), new Vector2(W + 6f, forkZ1 - forkZ0 + 1f));
            return go;
        }

        /// <summary>A7 slide 5 + D-A7-04r: Tumble Ramp at a SMOOTH 45° (Movement_V2 walks up to 72°), twice the L02 slope length
        /// (18.25 m → 36.5 m along the slope: 25.8 m run, 25.8 m rise), four dispensers (was three; TEMP after the A7 journey retune) and the finish right after the crest,
        /// under a giant elevated carnival FINISH marquee (the course's north star).</summary>
        static GameObject BuildR1M05()
        {
            const float r0 = 3f, run = 25.8f, rise = 25.8f, crest = 7f;
            float r1 = r0 + run, L = r1 + crest;
            var go = NewModule("R1-M05", "Tumble Ramp", 3, L, out var m);
            m.exitFloorHeight = rise; m.collapses = false;
            m.primaryChallenge = "Climb the 45° ramp against tumbling 3 m boxes (four dispensers), grab the risky cash lines, cross the crest under the FINISH sign.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Tumble-cube dispensers (4, paired) down a 45° ramp", source = "CourseKit GP_BoxDispenser + GP_TumbleCube_3m + L02 tumble assist", skill = "route selection, recovery" });
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 10;
            m.catalogStatus = "NEW (TNC-A7, from L02-M04) - HCD review pending";
            m.difficultyNotes = $"45° smooth ramp, slope 36.5 m (2× L02 18.25 m), run {run} m, rise {rise} m · 4 dispensers (TEMP) · finish {crest} m past the crest";
            var t = go.transform;
            Tiles(t, "FlatEntry", -W * 0.5f, W * 0.5f, 0f, r0, 0f, 3f, Pink, Magenta);
            float slope = Mathf.Atan2(rise, run), slopeLen = Mathf.Sqrt(run * run + rise * rise);
            var rampRoot = Empty(t, "Ramp 45°", Vector3.zero).transform;
            var rot = Quaternion.Euler(-slope * Mathf.Rad2Deg, 0f, 0f);
            var normal = new Vector3(0f, Mathf.Cos(slope), -Mathf.Sin(slope));
            int nz = 12; float seg = slopeLen / nz;
            for (int i = 0; i < 6; i++)
                for (int j = 0; j < nz; j++)
                {
                    float s = seg * (j + 0.5f);
                    var c = new Vector3(-W * 0.5f + 1.5f + i * 3f, s * Mathf.Sin(slope), r0 + s * Mathf.Cos(slope)) - normal * 0.25f;
                    Box(rampRoot, $"RampTile_{i}_{j}", c, new Vector3(2.97f, 0.5f, seg - 0.03f), (i + j) % 2 == 0 ? Pink : Magenta, true, rot).AddComponent<L02CollapseFloor>();
                }
            foreach (float x in new[] { -3f, 3f })
            {
                var mid = new Vector3(x, rise * 0.5f, r0 + run * 0.5f) + normal * 0.2f;
                // A7 R1 journey fix: the 0.4 m curbs (above the 0.3 m step) blocked the diagonal walk from the entry into the side lanes and stood in
                // the cube paths; they are now painted lane stripes (no collider).
                Box(rampRoot, "LaneStripe (paint)", mid - normal * 0.19f, new Vector3(0.3f, 0.02f, slopeLen - 3f), Hazard, false, rot);
            }
            Tiles(t, "Crest", -W * 0.5f, W * 0.5f, r1, L, rise, 3f, Pink, Purple);
            // Tall side walls along the ramp (bodies and cubes stay on it).
            foreach (float side in new[] { -1f, 1f })
            {
                float x = side * (W * 0.5f + 0.25f);
                var wallC = new Vector3(x, rise * 0.5f + 1.5f, r0 + run * 0.5f);
                Box(t, "RampWall", wallC, new Vector3(0.5f, 3f, slopeLen + 0.6f), Purple, true, rot);
                var p = Box(t, "RampPanel (invisible)", wallC + normal * 3f, new Vector3(0.4f, 4f, slopeLen + 0.6f), Purple, true, rot);
                UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshRenderer>()); UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshFilter>());
                Box(t, "RampSupport", new Vector3(x, rise * 0.5f - 0.5f, r0 + run * 0.75f), new Vector3(0.8f, rise - 1f, 0.8f), DeepPurple, false);
            }
            SideWall(t, -1f, 0f, r0); SideWall(t, 1f, 0f, r0); SideWall(t, -1f, r1, L, rise, rise); SideWall(t, 1f, r1, L, rise, rise);
            Box(t, "BackWall", new Vector3(0f, rise + 1.7f, L + 0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            Box(t, "Ramp underside", new Vector3(0f, rise * 0.5f - 1.2f, r0 + run * 0.5f) - normal * 0.8f, new Vector3(W, 0.4f, slopeLen), DeepPurple, false, rot);
            // Four dispensers on the crest edge, facing downhill.
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_BoxDispenser.prefab");
            var cube = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_TumbleCube_3m.prefab");
            var keep = Empty(t, "CubeKeepInside (trigger)", new Vector3(0f, rise * 0.5f + 2f, L * 0.5f));
            var kb = keep.AddComponent<BoxCollider>(); kb.isTrigger = true; kb.size = new Vector3(W, rise + 10f, L);
            var spawners = new List<CourseTumblerSpawner>();
            float[] lanes = { -7.5f, -2.5f, 2.5f, 7.5f }; // A7 R1 journey retune (TEMP): 4 cube paths (L02 had 3), clear lanes at x −5 / 0 / +5 between them
            for (int i = 0; i < lanes.Length; i++)
            {
                var d = (GameObject)PrefabUtility.InstantiatePrefab(prefab, t);
                d.name = $"R1M05 Dispenser {i + 1} (GP_BoxDispenser)";
                d.transform.localPosition = new Vector3(lanes[i], rise, r1 + 1.2f);
                d.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                d.transform.localScale = new Vector3(0.8f, 1f, 1f);
                var sp = d.GetComponent<CourseTumblerSpawner>();
                sp.pieceId = $"R1M05-DISP-{i + 1}";
                if (sp.cubePrefab == null && cube != null) sp.cubePrefab = cube.GetComponent<CourseTumbleCube>();
                sp.firstSpawnDelay = 1.0f + i * 2.5f; sp.interval = 10.0f; sp.warningSeconds = 1.2f; sp.maxAlive = 1; sp.poolSize = 2; // A7 journey retune (TEMP): a knock-down on 45° slides the body to the foot
                sp.keepInside = kb; sp.seedOffset = 31 * (i + 1); sp.maxCubeSpeed = 8f; // L02 original cap
                spawners.Add(sp);
            }
            for (int i = 0; i < spawners.Count; i++) spawners[i].partner = spawners[(i + 1) % spawners.Count];
            // The FINISH marquee: giant, elevated, lit — visible down the course from the start line.
            var arch = Empty(t, "FINISH MARQUEE (A7)", new Vector3(0f, rise, L - 0.6f)).transform;
            var red = Mat("A7_MarqueeRed", new Color(0.86f, 0.12f, 0.3f));
            var gold = Mat("A7_MarqueeGold", new Color(1f, 0.78f, 0.2f), 0.7f);
            foreach (float sx in new[] { -1f, 1f })
            {
                Box(arch, "Tower", new Vector3(sx * 8.5f, 7f, 0f), new Vector3(1.6f, 14f, 1.6f), gold, false);
                Box(arch, "TowerStripe", new Vector3(sx * 8.5f, 4f, 0f), new Vector3(1.7f, 0.8f, 1.7f), red, false);
                Box(arch, "Flag pole", new Vector3(sx * 8.5f, 16f, 0f), new Vector3(0.15f, 4f, 0.15f), White, false);
                Box(arch, "Flag", new Vector3(sx * 8.5f + 0.7f, 17.3f, 0f), new Vector3(1.4f, 0.9f, 0.05f), Yellow, false);
            }
            Box(arch, "Sign board", new Vector3(0f, 14f, 0f), new Vector3(16f, 5.2f, 1.0f), red, false);
            Box(arch, "Sign frame top", new Vector3(0f, 16.75f, 0f), new Vector3(16.6f, 0.4f, 1.2f), gold, false);
            Box(arch, "Sign frame bottom", new Vector3(0f, 11.25f, 0f), new Vector3(16.6f, 0.4f, 1.2f), gold, false);
            var marquee = arch.gameObject.AddComponent<TncFinishMarquee>();
            var bulbMat = UnlitMat("A7_Bulb", new Color(3.2f, 2.6f, 1.2f));
            for (int i = 0; i < 28; i++)
            {
                float u = i / 27f;
                var bTop = Cyl(arch, "Bulb", new Vector3(-7.6f + u * 15.2f, 16.3f, -0.55f), 0.22f, 0.12f, bulbMat, false, Quaternion.Euler(90f, 0f, 0f));
                var bBot = Cyl(arch, "Bulb", new Vector3(-7.6f + u * 15.2f, 11.7f, -0.55f), 0.22f, 0.12f, bulbMat, false, Quaternion.Euler(90f, 0f, 0f));
                marquee.bulbs.Add(bTop.GetComponent<Renderer>()); marquee.bulbs.Add(bBot.GetComponent<Renderer>());
            }
            foreach (var face in new[] { -0.56f, 0.56f })
            {
                var tx = Empty(arch, "Sign: FINISH", new Vector3(0f, 14f, face));
                if (face > 0f) tx.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var tm = tx.AddComponent<TextMesh>(); tm.text = "FINISH"; tm.fontSize = 120; tm.characterSize = 0.26f; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = new Color(1f, 0.95f, 0.7f); tm.fontStyle = FontStyle.Bold;
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); tm.font = font; tx.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
            m.finalZone = Empty(t, "FinalZone", new Vector3(0f, rise, r1 + 4.6f)).transform;
            m.finalZoneRadius = 2.2f;
            Cyl(m.finalZone, "FinalZoneRing (paint)", new Vector3(0f, 0.02f, 0f), 2.2f, 0.02f, Mat("FinalZone", new Color(1f, 0.95f, 0.5f)), false);
            SpawnGrid(m, t, 0.7f, 0f);
            var n0 = Node(t, "R1M05-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.5f), 1.4f);
            var top = Node(t, "R1M05-TOP", L02NodeKind.Waypoint, new Vector3(0f, rise, r1 + 2.4f), 1.6f);
            float[] lx = { -5f, 0f, 5f }; float[] risk = { 0.35f, 0.65f, 0.35f }; string[] nm = { "L", "C", "R" }; // lanes between the cube paths
            for (int i = 0; i < 3; i++)
            {
                // A7 R1 journey fix: line up on the flat entry in the lane before climbing (no diagonal run onto the slope).
                var foot = Node(t, $"R1M05-FOOT-{nm[i]}", L02NodeKind.Waypoint, new Vector3(lx[i], 0f, 2.2f), 1.6f, risk[i]);
                Link(n0, foot);
                L02RouteNode prev = foot;
                foreach (float f in new[] { 0.15f, 0.4f, 0.65f, 0.9f })
                {
                    var n = Node(t, $"R1M05-LANE-{nm[i]}-{Mathf.RoundToInt(f * 100)}", L02NodeKind.Waypoint, new Vector3(lx[i] * (f > 0.85f ? 0.6f : 1f), rise * f, r0 + run * f), 2.0f, risk[i]); // A7: 2.0 m (1.2 m was missed sideways on the slope → walked back down)
                    Link(prev, n); prev = n;
                }
                Link(prev, top);
            }
            m.holdNode = Node(t, "R1M05-FINISH", L02NodeKind.Finish, new Vector3(0f, rise, r1 + 4.6f), 1.2f);
            Link(top, m.holdNode);
            m.entryNodes.Add(n0);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        static string PatchR1M05Assist()
        {
            var sb = new StringBuilder();
            EditA7("R1_M05_TumbleRamp", (root, m, tag) =>
            {
                var a = root.GetComponent<L02RampTumbleAssist>();
                if (a != null) { a.localDownhill = Vector3.back; a.rampStartZ = 3f; a.rampEndZ = 3f + 25.8f; }
                // A7 R1 journey fix: cubes that reached the foot piled up on the flat entry for their 10 s lifetime and walled off the
                // climb (0/10 contestants finished). The keep-inside volume now starts 1.5 m up the ramp: a cube reaching the foot is
                // recycled there (CourseTumblerSpawner.IsOutsideVolume), so the entry stays open.
                var keep = root.transform.Find("CubeKeepInside (trigger)");
                if (keep != null)
                {
                    var kb = keep.GetComponent<BoxCollider>();
                    float z0 = 4.5f, z1 = m.length;
                    var lp = keep.localPosition; lp.z = (z0 + z1) * 0.5f; keep.localPosition = lp;
                    kb.size = new Vector3(kb.size.x, kb.size.y, z1 - z0);
                }
            }, sb, "tumble assist range");
            return sb.ToString();
        }

        /// <summary>A7 slide 4 + D-A7-03: Platform Gap gets FOUR linear cannons on raised pylons across the crossing, each firing every
        /// 2.0 s, phases 0 / 0.5 / 1.0 / 1.5 s (a shot every 0.5 s in sequence), muzzles alternating LOW (0.45 m: jump it) and HIGH
        /// (1.30 m centre, bottom ≥ 1.0 m: slide under; a standing body is hit). The two wall-blocked Cone towers are removed.</summary>
        static string PatchR1M03Cannons()
        {
            var sb = new StringBuilder();
            EditA7("R1_M03_PlatformGap", (root, m, tag) =>
            {
                foreach (var tr in root.GetComponentsInChildren<Transform>(true).Where(x => x != null && x.parent == root.transform && (x.name.StartsWith("Tower ") || x.name.StartsWith("TowerStripe ") || x.name.StartsWith("CannonSocket "))).ToList())
                    UnityEngine.Object.DestroyImmediate(tr.gameObject);
                m.hazardGroups.RemoveAll(g => g.label.StartsWith("Cone homing"));
                const string grp = "Phased linear cannons (4, every 2.0 s, offsets 0/0.5/1.0/1.5 s; low/high)";
                m.hazardGroups.Add(new L02Module.HazardGroup { label = grp, source = "Production cannons: CannonCubeHazard on raised pylons (A7)", skill = "jump / slide timing" });
                var sched = CannonPhaseSchedule.A7PlatformGap();
                float[] zs = { 7.0f, 10.5f, 14.0f, 17.5f };
                const float baseDelay = 1.0f;
                for (int i = 0; i < 4; i++)
                {
                    float muzzleY = sched.IsLowShot(i) ? 0.45f : 1.30f;
                    Pylon(tag, $"R1M03-P{i + 1}", 1f, zs[i], muzzleY, CubeHazard, grp, sched.FirstShotDelay(i, baseDelay), sched.Interval, 2, 8.2f);
                }
                m.difficultyNotes = "A7: 4 pylons (x +8.2) at z 7/10.5/14/17.5 · interval 2.0 s · first shots 1.0/1.5/2.0/2.5 s · muzzles 0.45 (low) / 1.30 (high) · cube 0.55 m";
            }, sb, "phased cannons");
            return sb.ToString();
        }

        // ===================================================================================== R2

        /// <summary>A7 slide 12: Twin Sweepers with FOUR arms per sweeper (low / high / low / high around the rotation: duck, jump, duck,
        /// jump), the reset pit kept and shown as cyan water.</summary>
        static GameObject BuildR2M03()
        {
            const float reach = 5.6f, R = 5.5f, door = 2.0f;
            float czA = 0.1f + R, czB = czA + 9.6f;
            float gateZ = czB + reach + 0.1f + 0.2f, L = gateZ + 0.2f + 2.3f;
            var go = NewModule("R2-M03", "Twin Sweepers", 3, L, out var m);
            m.primaryChallenge = "Duck, jump, duck, jump: two counter-rotating sweepers with four arms each (two low, two high, alternating). The pit is WATER: fall in and you swim back to the start of the module.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Twin counter-rotating sweepers, 4 arms each (low/high alternating)", source = "CourseKit GP_Rotator ×2 + CourseImpactSource (Medium)", skill = "jump / slide timing" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Cone homing cannon (1)", source = "Production cannons: CannonConeHazard", skill = "awareness under pressure" });
            m.perimeterRule = PerimeterRule.ResetOnly;
            m.catalogStatus = "NEW (TNC-A7, from S2-M03) - HCD review pending";
            m.difficultyNotes = "two discs R 5.5 m, reach 5.6 m, 40°/s counter-rotating, 4 arms (L/H/L/H) · water edge = reset only";
            var t = go.transform;
            Funnel(t, door);
            DiscFloor(t, "R2M03 Disc A Floor", new Vector3(0f, 0f, czA), R);
            DiscFloor(t, "R2M03 Disc B Floor", new Vector3(0f, 0f, czB), R);
            SideWall(t, -1f, 0f, L); SideWall(t, 1f, 0f, L);
            var swA = Sweeper(t, "R2M03-A", new Vector3(0f, 0f, czA), reach, 4, 40f, 0f);
            var swB = Sweeper(t, "R2M03-B", new Vector3(0f, 0f, czB), reach, 4, 40f, 45f);
            swB.clockwise = false;
            Tower(t, "R2M03-C", 1f, czB, 0f, ConeHazard, m.hazardGroups[1].label, 2.5f, 6.5f, 1);
            m.exitGate = NarrowGate(t, gateZ, door, Magenta);
            Box(t, "ExitBridge", new Vector3(0f, -0.25f, (czB + R - 0.3f + L) * 0.5f), new Vector3(door * 2f, 0.5f, L - (czB + R - 0.3f)), Yellow).AddComponent<L02CollapseFloor>();
            RingSpawns(m, t, new Vector3(0f, 0f, czA), 2.6f, 4.0f);
            var n0 = Node(t, "R2M03-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 0.9f), 1.0f);
            var aL = Node(t, "R2M03-A-CROSS-L", L02NodeKind.SweeperCross, new Vector3(-1.8f, 0f, 1.9f), 0.9f, 0.4f);
            var aR = Node(t, "R2M03-A-CROSS-R", L02NodeKind.SweeperCross, new Vector3(1.8f, 0f, 1.9f), 0.9f, 0.6f);
            aL.rotator = aR.rotator = swA; aL.sweeperReach = aR.sweeperReach = reach;
            var sL = Node(t, "R2M03-A-SIDE-L", L02NodeKind.Waypoint, new Vector3(-3.6f, 0f, czA), 1.0f);
            var sR = Node(t, "R2M03-A-SIDE-R", L02NodeKind.Waypoint, new Vector3(3.6f, 0f, czA), 1.0f);
            var waist = Node(t, "R2M03-WAIST", L02NodeKind.SweeperCross, new Vector3(0f, 0f, (czA + czB) * 0.5f - 1.2f), 0.9f, 0.5f);
            waist.rotator = swB; waist.sweeperReach = reach;
            var bL = Node(t, "R2M03-B-SIDE-L", L02NodeKind.Waypoint, new Vector3(-3.6f, 0f, czB), 1.0f);
            var bR = Node(t, "R2M03-B-SIDE-R", L02NodeKind.Waypoint, new Vector3(3.6f, 0f, czB), 1.0f);
            m.holdNode = Node(t, "R2M03-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, czB + 3.0f), 1.4f);
            var ex = Node(t, "R2M03-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.2f);
            Link(n0, aL, aR); Link(aL, sL); Link(aR, sR); Link(sL, waist); Link(sR, waist); Link(waist, bL, bR); Link(bL, m.holdNode); Link(bR, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Water(t, new Vector3(0f, -1.6f, L * 0.5f), new Vector2(W + 6f, L + 2f));
            return go;
        }

        /// <summary>A7 slide 3 / D-A7-05: Cannon Lane (moved to Race 2) — the four wall-blocked towers become four CEILING turrets on an
        /// overhead gantry that aim down at a contestant's body (straight-line snapshot shots); the seven pillars stay as cover.</summary>
        static string PatchR2M01CeilingTurrets()
        {
            var sb = new StringBuilder();
            EditA7("R2_M01_CannonLane", (root, m, tag) =>
            {
                foreach (var tr in root.GetComponentsInChildren<Transform>(true).Where(x => x != null && x.parent == root.transform && (x.name.StartsWith("Tower ") || x.name.StartsWith("TowerStripe ") || x.name.StartsWith("CannonSocket "))).ToList())
                    UnityEngine.Object.DestroyImmediate(tr.gameObject);
                m.hazardGroups.Clear();
                const string grp = "Ceiling turrets (4 aimed Cube cannons) over pillar cover";
                m.hazardGroups.Add(new L02Module.HazardGroup { label = grp, source = "Production cannon (Cube model) with A7 ceiling hazard (snapshot steering)", skill = "cover use, timing" });
                m.primaryChallenge = "Cover: ceiling turrets aim down at you; duck behind the pillars between shots.";
                m.difficultyNotes = "A7: gantry y 7.2, 4 ceiling sockets at z 6 / 11 / 16 / 21 · interval 3.4 s · pillars 1.6 × 3 m";
                var hz = AssetDatabase.LoadAssetAtPath<HazardDefinition>(CeilingHazardPath);
                const float gy = 7.2f;
                Box(tag, "Gantry beam L", new Vector3(-6.5f, gy + 0.6f, 12f), new Vector3(0.5f, 0.5f, 24f), Mat("GS_Steel", new Color(0.208f, 0.231f, 0.298f), 0.5f), false);
                Box(tag, "Gantry beam R", new Vector3(6.5f, gy + 0.6f, 12f), new Vector3(0.5f, 0.5f, 24f), Mat("GS_Steel", new Color(0.208f, 0.231f, 0.298f), 0.5f), false);
                float[] zs = { 6f, 11f, 16f, 21f }; float[] xs = { -4f, 4f, -4f, 4f }; float[] delays = { 0.8f, 1.6f, 2.4f, 3.2f };
                for (int i = 0; i < 4; i++)
                {
                    Box(tag, "Gantry cross", new Vector3(0f, gy + 0.6f, zs[i]), new Vector3(13.5f, 0.4f, 0.4f), Mat("GS_Steel", new Color(0.208f, 0.231f, 0.298f), 0.5f), false);
                    Box(tag, "Turret housing", new Vector3(xs[i], gy + 0.35f, zs[i]), new Vector3(1.6f, 0.5f, 1.6f), Pink, false);
                    var s = Empty(tag, $"CannonSocket R2M01-C{i + 1}", new Vector3(xs[i], gy, zs[i]));
                    s.transform.localRotation = Quaternion.LookRotation(Vector3.forward);
                    var sock = s.AddComponent<L02CannonSocket>();
                    sock.hazard = hz; sock.group = grp; sock.firstShotDelay = delays[i]; sock.interval = 3.4f; sock.maxActive = 1; sock.ceiling = true;
                }
            }, sb, "ceiling turrets");
            return sb.ToString();
        }

        /// <summary>A7 slide 13: Three Bridges — the straight yellow beam (left) becomes four disconnected, offset platforms (an S-shaped
        /// jump route with an intermediate reward). Cash: the MOST under the middle tumble spawner, medium on the S-route, the least on
        /// the easy right (ferry) route.</summary>
        static string PatchR2M04Bridges()
        {
            var sb = new StringBuilder();
            EditA7("R2_M04_ThreeBridges", (root, m, tag) =>
            {
                foreach (var tr in root.GetComponentsInChildren<Transform>(true).Where(x => x != null && x.parent == root.transform && (x.name.StartsWith("Beam (narrow route)") || x.name == "BeamStripe")).ToList())
                    UnityEngine.Object.DestroyImmediate(tr.gameObject);
                // re-route: remove the beam nodes; new S-route JumpGap nodes
                var nodes = root.GetComponentsInChildren<L02RouteNode>(true).ToList();
                var n0 = nodes.First(n => n.nodeId == "R2M04-IN");
                foreach (var b in nodes.Where(n => n.nodeId.StartsWith("R2M04-BEAM")).ToList()) { n0.next.Remove(b); UnityEngine.Object.DestroyImmediate(b.gameObject); }
                // the entry lip gap that served the beam (x −6.4…−5.6) is widened to the S-route take-off (x −8…−4)
                foreach (var lip in root.GetComponentsInChildren<Transform>(true).Where(x => x.name == "EdgeWall" && Mathf.Abs(x.localPosition.z - 3.85f) < 0.05f && x.localPosition.x < -2.3f).ToList())
                    UnityEngine.Object.DestroyImmediate(lip.gameObject);
                Box(tag, "EdgeWall", new Vector3((-W * 0.5f + -8.1f) * 0.5f, 0.6f, 3.85f), new Vector3(-8.1f + W * 0.5f, 1.2f, 0.3f), Hazard).AddComponent<L02CollapseFloor>();
                Box(tag, "EdgeWall", new Vector3((-3.9f + -2.25f) * 0.5f, 0.6f, 3.85f), new Vector3(1.65f, 1.2f, 0.3f), Hazard).AddComponent<L02CollapseFloor>();
                var plats = new (float x, float z)[] { (-5.0f, 6.6f), (-7.2f, 10.4f), (-5.0f, 14.2f), (-7.2f, 18.0f) };
                L02RouteNode prev = null;
                var take = Node(tag, "R2M04-S-TAKEOFF", L02NodeKind.JumpGap, new Vector3(-5.0f, 0f, 3.4f), 0.7f, 0.55f); take.hop = true;
                Link(n0, take); prev = take;
                for (int i = 0; i < plats.Length; i++)
                {
                    var p = plats[i];
                    Box(tag, $"S-Platform {i + 1}", new Vector3(p.x, -0.25f, p.z), new Vector3(2.6f, 0.5f, 2.6f), Yellow).AddComponent<L02CollapseFloor>();
                    Box(tag, "S-PlatformRim (paint)", new Vector3(p.x, 0.006f, p.z - 1.21f), new Vector3(2.62f, 0.01f, 0.18f), Hazard, false);
                    Box(tag, "S-PlatformPillar", new Vector3(p.x, -6f, p.z), new Vector3(0.7f, 11f, 0.7f), DeepPurple, false);
                    var n = Node(tag, $"R2M04-S-{i + 1}", L02NodeKind.JumpGap, new Vector3(p.x, 0f, p.z), 0.6f, 0.6f); n.hop = true;
                    Link(prev, n); prev = n;
                }
                var landS = Node(tag, "R2M04-S-LAND", L02NodeKind.Waypoint, new Vector3(-6.0f, 0f, 23.0f), 1.0f);
                Link(prev, landS); Link(landS, m.holdNode);
                m.hazardGroups[0].label = "S-route: four offset jump platforms (2.6 m) over water";
                foreach (var s in root.GetComponentsInChildren<L02CannonSocket>(true)) if (s.group == "Narrow beam (0.7 m) over the pit") s.group = m.hazardGroups[0].label;
                m.primaryChallenge = "Route choice: the MIDDLE hump bridge pays the most (under the tumble spawner), the S-route of four jump platforms pays medium, the easy RIGHT ferry pays the least.";
                m.difficultyNotes = "A7: S-route platforms 2.6 m at (−5,6.6) (−7.2,10.4) (−5,14.2) (−7.2,18) · water pit 15 HP + reset";
            }, sb, "S-route");
            return sb.ToString();
        }

        /// <summary>A7 slide 14: Final Plaza → four bounce pads ascending in a spiral to the Treasure Dig. Each landing is 3 m above the last
        /// (above the 1.4 m jump + 0.3 m step), each pad's arc tops out ~0.8 m over the NEXT landing only (so no pad skips one), the
        /// central column is too tall to climb, and a missed landing drops into water (reset to the ground pad).</summary>
        static GameObject BuildR2M05()
        {
            // TNC-A7 CAND2 (HCD CAND1 playtest + A2): pad impulse 1.5× the CAND1 value, thrown STRAIGHT UP (a hands-off player bounces on the
            // same pad), and the level step raised 3 → 5 m so the landing after next (+10 m) is above the new apex (9.45 m): no skip is
            // physically possible with any movement upgrade (a pad SETS the vertical speed; the best jump is 1.82 m). TEMP values.
            const float step = 5f, plat = 3.6f, topY = 20f, top0 = 26.5f, L = 35f;
            var go = NewModule("R2-M05", "Spiral Plaza", 3, L, out var m);
            m.collapses = false;
            m.primaryChallenge = "Bounce up the spiral: four pads, in order, each throwing you to the next landing, up to the Treasure Dig. Miss a landing and you swim back to pad 1.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Spiral of four bounce pads (3 m per level, no skipping)", source = "CourseKit CourseBouncePad ×4 + L02 floors", skill = "aiming, air control" });
            m.perimeterRule = PerimeterRule.ResetOnly;
            m.catalogStatus = "NEW (TNC-A7) - HCD review pending";
            var t = go.transform;
            Tiles(t, "Ground", -W * 0.5f, W * 0.5f, 0f, 13f, 0f, 3f, Purple, DeepPurple);
            SideWall(t, -1f, 0f, L); SideWall(t, 1f, 0f, L);
            foreach (float side in new[] { -1f, 1f }) InvisiblePanel(t, "TallPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 15f, L * 0.5f), new Vector3(0.3f, 30f, L));
            // TNC-A7 CAND2 (HCD: "a giant pole in the way"): the central column is removed. It stood in the pad 2 → landing 2 flight line and
            // pierced landing 2 (0.3 m from pad 3); skipping is now prevented by the 5 m level step instead.
            var spots = new Vector3[] { new Vector3(0f, 0f, 10.8f), new Vector3(-4.6f, step, 15.2f), new Vector3(0f, step * 2f, 19.6f), new Vector3(4.6f, step * 3f, 23.6f) };
            var landings = new List<L02RouteNode>();
            var n0 = Node(t, "R2M05-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.5f), 1.4f);
            var groundNode = Node(t, "R2M05-GROUND", L02NodeKind.Waypoint, new Vector3(0f, 0f, 7.5f), 1.4f);
            Link(n0, groundNode);
            L02RouteNode prev = groundNode;
            for (int i = 0; i < 4; i++)
            {
                var p = spots[i];
                if (i > 0)
                {
                    Box(t, $"Landing {i}", new Vector3(p.x, p.y - 0.25f, p.z), new Vector3(plat, 0.5f, plat), Mat("A7_LandingYellow", new Color(1f, 0.82f, 0.18f))).AddComponent<L02CollapseFloor>();
                    Box(t, $"Landing {i} rim", new Vector3(p.x, p.y - 0.62f, p.z), new Vector3(plat + 0.2f, 0.25f, plat + 0.2f), Purple, false);
                    Box(t, $"Landing {i} stem", new Vector3(p.x, (p.y - 0.75f) * 0.5f - 1f, p.z), new Vector3(0.9f, p.y + 0.5f, 0.9f), DeepPurple, false);
                }
                Vector3 next = i < 3 ? spots[i + 1] : new Vector3(0f, topY, top0 + 2.2f);
                var d = next - p; float dh = d.y, horiz = new Vector2(d.x, d.z).magnitude;
                // A7 R2 journey fix: the pad's horizontal push ADDS to the jumper's own air control (motor external velocity), so a full
                // ballistic throw + a held direction over-shot the 3.6 m landing (198 falls, 0 finishers). The pad now throws almost
                // straight up (apex 1.2 m above the next landing, ~1.0 s airtime) with a 1.5 m/s nudge toward it: the jumper steers onto
                // it (run speed covers the 4.6–6.3 m), and the apex is far below the landing after next (no skipping).
                // TNC-A7 CAND2: CAND1 threw vy = sqrt(2g(3 + 1.2)) = 12.96 m/s with a 1.5 m/s nudge; HCD: impulse × 1.5, every contact bounces.
                // Now vy = 1.5 × 12.96 = 19.44 m/s straight up (apex 9.45 m: 4.45 m over the next landing, 0.55 m under the one after).
                float g = 20f, vy = 1.5f * Mathf.Sqrt(2f * g * (3f + 1.2f));
                var pad = BouncePadOn(t, $"R2M05-PAD-{i + 1}", p, new Vector2(1.9f, 1.9f), Vector3.up, vy);
                var bn = Node(t, $"R2M05-PAD-{i + 1}", L02NodeKind.Bounce, p, 0.5f, 0.5f);
                Link(prev, bn);
                var land = Node(t, i < 3 ? $"R2M05-LAND-{i + 1}" : "R2M05-TOP", L02NodeKind.Waypoint, i < 3 ? spots[i + 1] + (spots[i + 1] - p).normalized * 0.0f : new Vector3(0f, topY, top0 + 2.2f), i < 3 ? 1.2f : 1.6f);
                Link(bn, land); landings.Add(land); prev = land;
            }
            // the top plateau (finish) + its front face (no climbing)
            Tiles(t, "Plateau", -W * 0.5f, W * 0.5f, top0, L, topY, 3f, Pink, Purple);
            Box(t, "Plateau face", new Vector3(0f, topY * 0.5f, top0 + 0.25f), new Vector3(W, topY - 0.1f, 0.5f), Purple);
            Box(t, "BackWall", new Vector3(0f, topY + 1.7f, L + 0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            m.exitFloorHeight = topY;
            m.finalZone = Empty(t, "FinalZone", new Vector3(0f, topY, top0 + 4.5f)).transform; m.finalZoneRadius = 2.2f;
            Cyl(m.finalZone, "FinalZoneRing (paint)", new Vector3(0f, 0.02f, 0f), 2.2f, 0.02f, Mat("FinalZone", new Color(1f, 0.95f, 0.5f)), false);
            m.holdNode = Node(t, "R2M05-FINISH", L02NodeKind.Finish, new Vector3(0f, topY, top0 + 4.5f), 1.2f);
            Link(prev, m.holdNode);
            m.entryNodes.Add(n0);
            // re-entry after a miss: the ground near pad 1
            var sg = Empty(t, "SpawnGrid", Vector3.zero).transform;
            for (int i = 0; i < 20; i++) m.spawnPoints.Add(Empty(sg, $"Spawn_{i}", new Vector3(-6.75f + (i % 10) * 1.5f, 0.05f, 2.5f + (i / 10) * 1.6f)).transform);
            Abyss(t, 0f, L, 0f);
            Water(t, new Vector3(0f, -1.6f, 22f), new Vector2(W + 6f, 22f));
            m.difficultyNotes = "A7 CAND2: pads at y 0/5/10/15 → plateau 20 · vertical pads 19.44 m/s (1.5× CAND1), apex 9.45 m = 4.45 m over the next landing, the jumper steers; no skip possible (TEMP) · water below = reset to the ground";
            return go;
        }

        // ===================================================================================== finish arena + cash

        /// <summary>Pen + Treasure Dig (A7: 17 × 14 m × 6 layers, 10 chests) behind the finish, lifted to the module's exit height.</summary>
        static string A7FinishArena(string file, string course)
        {
            string path = $"{ModulesDir}/{file}.prefab";
            var sb = new StringBuilder();
            sb.Append(ApplyPen(path, course)).Append(" | ");
            sb.Append(ApplyDigArena(path, course, 17f, 14f, 6, 10)).Append(" | ");
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var m = root.GetComponent<L02Module>();
                float y = m.exitFloorHeight;
                foreach (var td in root.GetComponentsInChildren<TreasureDig>(true)) { td.a7ValueTable = true; td.chestValueRatio = 0.955; }
                foreach (var tagName in new[] { PenTag, DigTag })
                {
                    var c = root.transform.Find(tagName);
                    if (c != null) { var lp = c.localPosition; lp.y = y; c.localPosition = lp; }
                }
                // supports under a raised arena (decor)
                var old = root.transform.Find(A7Tag + " arena supports"); if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
                if (y > 0.5f)
                {
                    var sup = Empty(root.transform, A7Tag + " arena supports", Vector3.zero).transform;
                    for (int i = 0; i < 4; i++) for (int j = 0; j < 3; j++)
                        Box(sup, "Support", new Vector3(-7.5f + i * 5f, y * 0.5f - 0.6f, m.length + 4f + j * 9f), new Vector3(0.8f, y - 0.6f, 0.8f), DeepPurple, false);
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
                sb.Append($"lifted pen + dig to y {y}");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return sb.ToString();
        }

        static Dictionary<string, List<CashSpot>> A7CashSpots()
        {
            CashSpot S(string id, float x, float z, L02CashPickup.RiskTier tier, long value, string note) => new CashSpot { id = id, x = x, z = z, tier = tier, value = value, note = note };
            var safe = L02CashPickup.RiskTier.Safe; var mod = L02CashPickup.RiskTier.Moderate; var high = L02CashPickup.RiskTier.High;
            // A7 slide 5: MORE contestable cash that rewards the leader (first on the line, near module entries) and risk (exposed spots).
            return new Dictionary<string, List<CashSpot>>
            {
                ["R1_M01_SteppingStones.prefab"] = new List<CashSpot>
                {
                    S("R1-M01-C1", 0f, 2.2f, safe, 2500, "start of the module, on the race line: the leader takes it"),
                    S("R1-M01-C2", -5.5f, 17.7f, mod, 7500, "blue stone in the pylons' crossfire"),
                    S("R1-M01-C3", 5.5f, 22.7f, high, 15000, "red sprint-gap stone: a long jump and full exposure"),
                    S("R1-M01-C4", 0f, 35.5f, safe, 2500, "far ledge, first one across"),
                },
                ["R1_M02_SlideGateRun.prefab"] = new List<CashSpot>
                {
                    S("R1-M02-C1", 0.6f, 2.6f, safe, 2500, "entry, on the race line"),
                    S("R1-M02-C2", -4.45f, 16.5f, high, 12500, "inside the left spinner's sweep"),
                },
                ["R1_M03_PlatformGap.prefab"] = new List<CashSpot>
                {
                    new CashSpot { id = "R1-M03-BOX", x = 0.8f, z = 2.2f, tier = mod, value = 5000, note = "INTERACT cash box on the start ledge (hold E / gamepad X): teaches Interact", interact = true },
                    S("R1-M03-C2", 4.0f, 20.0f, high, 15000, "far ledge, right side: the last landing of the phased cannon lanes (the decks move)"),
                    S("R1-M03-C3", -6.5f, 24.3f, mod, 7500, "far side, off to the left of the exit"),
                },
                ["R1_M04_DoorGauntlet.prefab"] = new List<CashSpot>
                {
                    S("R1-M04-C1", -7.4f, 2.6f, safe, 2500, "entry corner before the doors"),
                    S("R1-M04-C2", 3.0f, 23.0f, high, 12500, "right fork lane, under the sweep"),
                },
                ["R1_M05_TumbleRamp.prefab"] = new List<CashSpot>
                {
                    S("R1-M05-C1", 0.6f, 7.0f, mod, 5000, "foot of the middle lane"),
                    S("R1-M05-C2", 2.6f, 16.0f, high, 10000, "halfway up IN a cube path (x 2.5): the risky line"),
                    S("R1-M05-C3", -6.5f, 22.0f, mod, 7500, "left lane, high on the ramp"),
                    S("R1-M05-C4", 6.5f, 25.0f, high, 15000, "right lane near the crest, right under a dispenser"),
                },
                ["R2_M01_CannonLane.prefab"] = new List<CashSpot>
                {
                    S("R2-M01-C1", 0.6f, 2.0f, safe, 2500, "entry, on the race line"),
                    S("R2-M01-C2", 0.6f, 14f, high, 12500, "open floor between pillars under the ceiling turrets"),
                },
                ["R2_M02_SweeperHub.prefab"] = new List<CashSpot>
                {
                    S("R2-M02-C1", -2.4f, 8.6f, high, 15000, "inside the sweeper's coverage, close to the hub"),
                },
                ["R2_M04_ThreeBridges.prefab"] = new List<CashSpot>
                {
                    new CashSpot { id = "R2-M04-C1", x = 0f, z = 16.75f, tier = high, value = 20000, note = "MIDDLE route: on the crest directly under the tumble spawner (highest)", maxFloorY = 1.6f },
                    S("R2-M04-C2", -5.0f, 14.2f, mod, 7500, "S-route: the third offset platform (intermediate reward)"),
                    S("R2-M04-C3", -7.2f, 18.0f, mod, 5000, "S-route: the fourth platform"),
                    S("R2-M04-C4", 6.0f, 23.6f, safe, 2500, "RIGHT route (ferry): the alighting point (least)"),
                },
            };
        }
    }
}
