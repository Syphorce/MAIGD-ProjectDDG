using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-INTEG-003 F01 (E6): reproducible builder for the full-path integration candidate.
    /// <list type="number">
    /// <item><see cref="CreateRouteAssets"/>: TEMP route assets under <see cref="DataDir"/> (created only when missing; existing
    /// assets are never overwritten; source assets are only read).</item>
    /// <item><see cref="BuildIntegrationScene"/>: copies the MGPS-002 candidate scene to <see cref="TargetScene"/> (the source is
    /// never opened for writing) and wires the production run, meta screens, narrative, race driver and stage spawns.</item>
    /// <item><see cref="Verify"/>: read-only checks of the built scene; returns a report.</item>
    /// </list>
    /// All three are public static so the integrator can call them from Unity_RunCommand; each returns a report string and never
    /// throws for a missing field owned by another agent (it is reported instead). Every value written here is TEMP / provisional,
    /// not HCD-approved. Never calls AssetDatabase.SaveAssets (it would persist unrelated dirty assets): each created asset is
    /// saved with SaveAssetIfDirty, and only the built scene is saved.
    /// </summary>
    public static class Integ003SceneBuilder
    {
        // ---------------- identifiers ----------------
        public const string ConfirmBuild = "BUILD-INTEG003";
        public const string ConfirmRebuild = "REBUILD-INTEG003-DISCARD";
        public const string RaceRulesetId = "course.race";

        public const string DataDir = "Assets/DeathDebt/Integration/Data";
        public const string BalancePath = DataDir + "/INTEG003_RunBalance_TEMP.asset";
        public const string Mg1Path = DataDir + "/INTEG003_MG1_Survival_TEMP.asset";
        public const string RacePath = DataDir + "/INTEG003_MG5_Race_TEMP.asset";
        public const string FinalePath = DataDir + "/INTEG003_Finale_Gauntlet_TEMP.asset";
        public const string RoutePath = DataDir + "/INTEG003_Path_FullRoute_TEMP.asset";

        public const string SourceScene = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_HCDLevel01_Integrated_Candidate.unity";
        public const string TargetScene = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_INTEG003_FullPath_Candidate.unity";

        public const string LedgerPath = @"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-INTEG-003_2026-11-15\test-results\Integ003SceneBuilder_Ledger.tsv";

        // Read-only sources (never modified).
        const string SrcBalance = "Assets/DeathDebt/Experimental/EnvStaging/ENV02/ENV03_Slice_RunBalance.asset";
        const string SrcMg1 = "Assets/DeathDebt/Levels/G4/G4_MG1_Survival.asset";
        const string SrcFinale = "Assets/DeathDebt/Levels/G4/G4_Finale_Gauntlet.asset";
        const string SrcCannonAlley = "Assets/DeathDebt/Experimental/EnvStaging/ENV01_CannonAlley.asset";
        const string SrcM02 = "Assets/DeathDebt/Experimental/EnvStaging/ENV02/ENV02_M02_LongRun.asset";
        const string SrcM03 = "Assets/DeathDebt/Experimental/EnvStaging/ENV02/ENV02_M03_HighStakes.asset";
        const string EndingPath = "Assets/DeathDebt/Settings/Ending_G4.asset";
        const string BeatsPath = "Assets/DeathDebt/Settings/Narrative_Beats_DRAFT.asset";
        const string StubHazardPath = "Assets/DeathDebt/Settings/Hazards/CubeHazard.asset";
        const string ProgressionPath = "Assets/DeathDebt/Settings/Progression.asset";
        const string MetaUxmlPath = "Assets/DeathDebt/UI/MetaScreens.uxml";
        const string PanelSettingsPath = "Assets/DeathDebt/UI/HudPanelSettings.asset";

        // Scene object names.
        const string IntegRootName = "INTEG003_Integration (built by Integ003SceneBuilder - rebuild, do not hand-edit)";
        const string CourseSpawnName = "INTEG003_CourseSpawn";
        const string DriverObjectName = "INTEG003_RaceStageDriver";
        const string RouterObjectName = "INTEG003_StageSpawnRouter";
        const string MetaUiName = "MetaUI";
        const string SystemsName = "ExperimentSystems";
        const string MissionHubRootName = "ENV02_MissionHub";
        const string MovementStagingRootName = "MovementV1_Staging";

        // Locked type / field names owned by other agents (02a). Resolved by name so this file compiles before they exist.
        const string RaceStageDriverType = "RaceStageDriver";
        const string StageSpawnRouterType = "StageSpawnRouter";
        const string MissionHubType = "MissionHub";
        const string FieldExternalRulesetId = "externalRulesetId";           // E1, DeathDebtLevelDefinition
        const string FieldIntermissionMultiPurchase = "intermissionMultiPurchase"; // E2, RunBalanceSettings
        const string FieldWaitForDecision = "waitForDecision";               // E3, MinigameContractHost

        // TEMP values (provisional, not HCD-approved).
        /// <summary>TEMP: race start pose = the MGPS-002 Player start, facing -X down the course.</summary>
        static readonly Vector3 CourseSpawnPosition = new Vector3(59.3f, 0.05f, 52.09f);
        const float CourseSpawnYaw = 270f; // -X
        /// <summary>TEMP: race stage payout on success (one payout through RunSession; any sphere bonus is folded in by RSM).</summary>
        const long RacePayoutTemp = 30000;
        /// <summary>
        /// Smallest whole-second clock ObjectiveSpec.Check accepts for a Survival spec (0 is rejected: "timeLimitSeconds must be
        /// &gt; 0"). The race evaluator (ExternalObjectiveEvaluator, chosen by RSM from externalRulesetId) has no clock of its own and
        /// ignores this value; the CourseKit 300 s race clock is authoritative.
        /// </summary>
        const float RaceSpecClockSeconds = 1f;
        /// <summary>
        /// The stub wave exists only because DeathDebtLevelDefinition.Validate requires an enabled wave ("No enabled waves.",
        /// logged as an error by RSM.ApplyLevelSource). Authored mode (no random spawns), 1 s long, one spawner delayed far past
        /// the wave end, so nothing is ever emitted.
        /// </summary>
        const float StubSpawnerDelaySeconds = 100000f;

        // ===================================================================================================== menu

        [MenuItem("Death Debt/INTEG-003/1 Create Route Assets (TEMP)")]
        static void MenuCreateAssets() => Debug.Log(CreateRouteAssets());

        [MenuItem("Death Debt/INTEG-003/2 Build Integration Scene (copy of the MGPS candidate)")]
        static void MenuBuild()
        {
            bool exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(TargetScene) != null;
            string confirm = ConfirmBuild;
            if (exists)
            {
                if (!EditorUtility.DisplayDialog("INTEG-003", "The integration scene already exists:\n" + TargetScene +
                        "\n\nDiscard it and rebuild from the MGPS-002 candidate? Every hand edit in THIS scene is lost (a byte backup goes to " +
                        "Library/INTEG003_SceneBackups). The source scene and the HCD working scene (" + Integ004Stabilization.WorkingScene +
                        ") are never touched.", "Discard and rebuild", "Cancel"))
                    return;
                confirm = ConfirmRebuild;
            }
            Debug.Log(BuildIntegrationScene(confirm));
        }

        [MenuItem("Death Debt/INTEG-003/3 Verify Integration Scene (read-only)")]
        static void MenuVerify() => Debug.Log(Verify());

        // ===================================================================================================== 1) assets

        /// <summary>Creates the TEMP route assets that are missing. Never overwrites an existing asset; never modifies a source.</summary>
        public static string CreateRouteAssets()
        {
            var log = new Ledger("CreateRouteAssets");
            var r = new Report("INTEG003 CreateRouteAssets");
            try
            {
                CreateRouteAssetsCore(log, r);
            }
            catch (Exception e)
            {
                r.Fail("exception: " + e);
            }
            r.Line(log.Flush());
            return r.ToString();
        }

        static NormalPathDefinition CreateRouteAssetsCore(Ledger log, Report r)
        {
            var srcBalance = Load<RunBalanceSettings>(SrcBalance, r);
            var srcMg1 = Load<DeathDebtLevelDefinition>(SrcMg1, r);
            var srcFinale = Load<DeathDebtLevelDefinition>(SrcFinale, r);
            var cannonAlley = Load<DeathDebtLevelDefinition>(SrcCannonAlley, r);
            var m02 = Load<DeathDebtLevelDefinition>(SrcM02, r);
            var m03 = Load<DeathDebtLevelDefinition>(SrcM03, r);
            var ending = Load<EndingSequence>(EndingPath, r);
            var stubHazard = Load<HazardDefinition>(StubHazardPath, r);
            if (r.Failed) return null;
            if (stubHazard.IsCannon) { r.Fail($"stub hazard {StubHazardPath} is a cannon hazard; a non-cannon hazard is required"); return null; }
            // Preflight: the other agents' fields must be compiled before any asset is created, so no TEMP asset is ever left
            // half-configured (existing assets are never overwritten later).
            if (!TypeHasField<RunBalanceSettings>(FieldIntermissionMultiPurchase, SerializedPropertyType.Boolean))
                r.Fail($"REFUSED: RunBalanceSettings.{FieldIntermissionMultiPurchase} (E2) is not compiled; no asset was created");
            if (!TypeHasField<DeathDebtLevelDefinition>(FieldExternalRulesetId, SerializedPropertyType.String))
                r.Fail($"REFUSED: DeathDebtLevelDefinition.{FieldExternalRulesetId} (E1) is not compiled; no asset was created");
            if (r.Failed) return null;

            EnsureFolder(DataDir, log);

            var balance = EnsureCopy<RunBalanceSettings>(SrcBalance, BalancePath, log, r, b =>
                SetBool(b, FieldIntermissionMultiPurchase, true, log, r, "E2 opt-in flag: multi-purchase intermission ON for this candidate only (TEMP)"));

            var mg1 = EnsureCopy<DeathDebtLevelDefinition>(SrcMg1, Mg1Path, log, r, lv =>
            {
                ReplaceCannons(lv, cannonAlley, log, r);
                lv.RegenerateIds();
                log.Add(Mg1Path, "levelId/ids", srcMg1.levelId, lv.levelId, "RegenerateIds (Save-As semantics) so the copy never shares IDs with G4_MG1_Survival");
            });

            var finale = EnsureCopy<DeathDebtLevelDefinition>(SrcFinale, FinalePath, log, r, lv =>
            {
                ReplaceCannons(lv, cannonAlley, log, r);
                lv.RegenerateIds();
                log.Add(FinalePath, "levelId/ids", srcFinale.levelId, lv.levelId, "RegenerateIds (Save-As semantics)");
            });

            var race = EnsureCreate(RacePath, log, r, () => BuildRaceLevel(stubHazard));
            if (race != null)
            {
                // Created now: set the E1 field. Existing asset: fill the field ONLY when it is still empty (an empty id is never a
                // valid state for this asset; it would play as a 1 s Survival and pay). No other value of an existing asset is touched.
                string current = GetString(race, FieldExternalRulesetId);
                if (current == null) r.Fail($"{RacePath}: field '{FieldExternalRulesetId}' (E1, DeathDebtLevelDefinition) is missing - compile E1's change, then run again");
                else if (current != RaceRulesetId)
                {
                    if (current.Length == 0) SetString(race, FieldExternalRulesetId, RaceRulesetId, log, r, "race stage uses the external ruleset (E1 seam)");
                    else r.Fail($"{RacePath}: {FieldExternalRulesetId} is '{current}', expected '{RaceRulesetId}' (existing asset not overwritten)");
                }
                AssetDatabase.SaveAssetIfDirty(race); // writes only when the field was just set
            }
            if (balance == null || mg1 == null || finale == null || race == null || r.Failed)
            {
                r.Fail("route asset not created/checked: a TEMP stage asset is missing or invalid (see above)");
                return null;
            }

            var route = EnsureCreate(RoutePath, log, r, () =>
            {
                var p = ScriptableObject.CreateInstance<NormalPathDefinition>();
                p.displayName = "INTEG-003 full route (TEMP): MG1 Survival, M2 Long Run, M3 High Stakes, M1 Cannon Alley, MG5 Race + Finale";
                p.minigames = new List<DeathDebtLevelDefinition> { mg1, m02, m03, cannonAlley, race };
                p.balance = balance;
                p.rewardChest = new RewardChestSettings { enabled = false }; // as ENV02_Path_AllThree
                p.finale = finale;
                p.finaleIntroSeconds = 4f;
                p.ending = ending;
                return p;
            });

            if (route != null)
            {
                for (int i = 0; i < route.minigames.Count; i++)
                    r.Line($"route minigame {i + 1}: {AssetDatabase.GetAssetPath(route.minigames[i])}");
                r.Line($"route finale: {AssetDatabase.GetAssetPath(route.finale)}; ending: {AssetDatabase.GetAssetPath(route.ending)}; balance: {AssetDatabase.GetAssetPath(route.balance)}");
                string problems = route.Validate();
                if (problems.Length == 0) r.Line("PASS route.Validate() is empty");
                else r.Fail("route.Validate():\n" + problems);
            }
            if (race != null)
            {
                var specErrors = race.ToObjectiveSpec().Validate();
                if (specErrors.Count == 0) r.Line($"PASS race ObjectiveSpec.Validate() empty (Survival, {RaceSpecClockSeconds} s spec clock, ignored by the external evaluator)");
                else r.Fail("race spec: " + string.Join("; ", specErrors));
            }
            return route;
        }

        static DeathDebtLevelDefinition BuildRaceLevel(HazardDefinition stubHazard)
        {
            var lv = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            lv.displayName = "The Course (TEMP race)";
            lv.formatVersion = DeathDebtLevelDefinition.CurrentFormatVersion;
            lv.arena = null;
            lv.rules = new LevelRules();
            lv.objective = new LevelObjective
            {
                type = ObjectiveType.Survival,
                timeLimitSeconds = RaceSpecClockSeconds,
                requiredCount = 1,
                requiredSeconds = 0f,
            };
            lv.markers = new List<ObjectiveMarker>();
            lv.damageOverrides = new List<HazardDamageOverride>();
            lv.cannons = new List<PlacedCannon>(); // no cannons in the race
            lv.economy = new MinigameEconomy
            {
                payout = RacePayoutTemp,
                penalty = PenaltyKind.None, // Survival-typed levels never assess a penalty anyway (ToMinigameTerms)
                financialPenalty = 0,
                healthPenalty = 0,
                briefing = "Reach the finish before the race clock runs out. Optional: carry the sphere to the finish for a bonus. (TEMP)",
            };
            var stub = new LevelWave
            {
                label = "INTEG003 stub - never fires (Validate needs one enabled wave) TEMP",
                activeSeconds = 1f,
                maxActive = 1,
                spawnInterval = 2f,
                firstSpawnDelay = 0f,
                enabled = true,
                mode = WaveMode.Authored, // no random spawns
            };
            stub.families.Clear();
            var group = new SpawnGroup { name = "stub (never fires)", enabled = true, startTime = 0f, maxActive = 0 };
            group.spawners.Add(new LevelSpawner
            {
                enabled = true,
                hazard = stubHazard,
                cannonId = "",
                delay = StubSpawnerDelaySeconds, // far past the 1 s wave: the emission is never due
                interval = 1f,
                count = 1,
            });
            stub.groups.Add(group);
            lv.hazards = new HazardSequence();
            lv.hazards.waves.Add(stub);
            lv.powerUps = new PowerUpSequence();
            lv.EnsureIds();
            return lv;
        }

        /// <summary>
        /// Replaces <paramref name="target"/>'s placed cannons with copies of <paramref name="source"/>'s. Then, for every hazard family a
        /// Random/Mixed wave of the target fires that no enabled copied cannon can fire, the first disabled copied cannon that can is
        /// enabled (TEMP; logged), so CannonRegistry.PickRandom never reports a missing cannon at runtime.
        /// </summary>
        static void ReplaceCannons(DeathDebtLevelDefinition target, DeathDebtLevelDefinition source, Ledger log, Report r)
        {
            string tPath = AssetDatabase.GetAssetPath(target);
            int before = target.cannons != null ? target.cannons.Count : 0;
            int bound = 0;
            foreach (var w in target.hazards.waves)
                if (w != null) foreach (var g in w.groups)
                    if (g != null) foreach (var s in g.spawners)
                        if (s != null && !string.IsNullOrEmpty(s.cannonId)) bound++;
            if (bound > 0) r.Warn($"{tPath}: {bound} authored spawner(s) are bound to cannon IDs that the replacement removes; level validation will report them");

            var list = new List<PlacedCannon>();
            foreach (var c in source.cannons)
            {
                if (c == null) continue;
                // Field-by-field copy of the PlacedCannon record (all of its serialized fields).
                list.Add(new PlacedCannon
                {
                    cannonId = c.cannonId, enabled = c.enabled, label = c.label, hazard = c.hazard,
                    family = c.family, position = c.position, mountEuler = c.mountEuler,
                });
            }
            foreach (var w in target.EnabledWaves())
            {
                if (w.mode == WaveMode.Authored) continue;
                foreach (var f in w.families)
                {
                    if (f == null || f.hazard == null || AnyEnabledFires(list, f.hazard)) continue;
                    var fix = list.Find(c => !c.enabled && Fires(c, f.hazard));
                    if (fix != null)
                    {
                        fix.enabled = true;
                        log.Add(tPath, "cannons[" + fix.label + "].enabled", "False", "True", $"TEMP: wave '{w.label}' fires {f.hazard.name}; the source placement had this cannon disabled");
                    }
                    else r.Warn($"{tPath}: wave '{w.label}' fires {f.hazard.name} but no copied cannon can fire it (runtime will log a missing cannon)");
                }
            }
            target.cannons = list;
            log.Add(tPath, "cannons", before + " placements (source level)", list.Count + " placements copied from " + AssetDatabase.GetAssetPath(source), "TEMP: Cannon Alley placements");
        }

        /// <summary>Same eligibility rule as CannonRegistry.Eligible.</summary>
        static bool Fires(PlacedCannon c, HazardDefinition def) =>
            c.hazard == def || (c.Kind == def.kind && (!def.IsCannon || c.hazard == null));

        static bool AnyEnabledFires(List<PlacedCannon> list, HazardDefinition def)
        {
            foreach (var c in list) if (c.enabled && Fires(c, def)) return true;
            return false;
        }

        // ===================================================================================================== 2) scene

        /// <summary>
        /// Copies <see cref="SourceScene"/> to <see cref="TargetScene"/> and wires it. <paramref name="confirm"/> must be
        /// <see cref="ConfirmBuild"/>; an existing target is refused unless it is <see cref="ConfirmRebuild"/> (the target is then
        /// deleted and rebuilt). The source scene is only copied, never opened or written (its SHA-256 is checked before and after).
        /// </summary>
        public static string BuildIntegrationScene(string confirm)
        {
            var log = new Ledger("BuildIntegrationScene");
            var r = new Report("INTEG003 BuildIntegrationScene");
            try
            {
                BuildCore(confirm, log, r);
            }
            catch (Exception e)
            {
                r.Fail("exception: " + e);
            }
            r.Line(log.Flush());
            return r.ToString();
        }

        static void BuildCore(string confirm, Ledger log, Report r)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { r.Fail("REFUSED: leave Play Mode first"); return; }
            bool rebuild = confirm == ConfirmRebuild;
            if (confirm != ConfirmBuild && !rebuild) { r.Fail($"REFUSED: confirm must be '{ConfirmBuild}' (or '{ConfirmRebuild}' to discard an existing build)"); return; }
            bool exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(TargetScene) != null;
            if (exists && !rebuild) { r.Fail($"REFUSED: {TargetScene} exists; pass '{ConfirmRebuild}' to discard and rebuild it"); return; }
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null) { r.Fail("FAILED: source scene missing: " + SourceScene); return; }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isDirty) { r.Fail($"REFUSED: open scene '{s.path}' has unsaved changes; save or discard them first (nothing was changed)"); return; }
            }

            // Preflight: other agents' types must be compiled before anything is copied.
            var driverType = FindComponentType(RaceStageDriverType, "Integration");
            var routerType = FindComponentType(StageSpawnRouterType, "Integration");
            if (driverType == null || routerType == null)
            {
                r.Fail($"REFUSED: {(driverType == null ? RaceStageDriverType + " " : "")}{(routerType == null ? StageSpawnRouterType : "")} type not compiled (E1, DeathDebt.Integration). Nothing was changed.");
                return;
            }

            var route = CreateRouteAssetsCore(log, r);
            if (route == null || r.Failed) { r.Fail("FAILED: route assets are not ready (see above); scene not built"); return; }

            string srcHashBefore = Sha256(SourceScene);
            if (exists)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                    if (SceneManager.GetSceneAt(i).path == TargetScene)
                    {
                        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                        break;
                    }
                // TNC-INTEG-004: keep a byte copy of the build being discarded (project Library folder: untracked, never imported).
                try
                {
                    string projectDir = Path.GetDirectoryName(Application.dataPath);
                    string dir = Path.Combine(projectDir, "Library", "INTEG003_SceneBackups");
                    Directory.CreateDirectory(dir);
                    string backup = Path.Combine(dir, Path.GetFileNameWithoutExtension(TargetScene) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".unity");
                    File.Copy(Path.Combine(projectDir, TargetScene), backup);
                    log.Add(TargetScene, "(backup)", "", backup, "INTEG-004: byte copy before discard");
                }
                catch (Exception e) { r.Fail("REFUSED: could not back up the existing build before discarding it (" + e.Message + "); nothing was deleted"); return; }
                if (!AssetDatabase.DeleteAsset(TargetScene)) { r.Fail("FAILED: could not delete the old build " + TargetScene); return; }
                log.Add(TargetScene, "(file)", "existing build", "deleted", "REBUILD confirmed: " + ConfirmRebuild);
            }
            if (!AssetDatabase.CopyAsset(SourceScene, TargetScene)) { r.Fail("FAILED: AssetDatabase.CopyAsset to " + TargetScene); return; }
            log.Add(TargetScene, "(file)", "", "copied from " + SourceScene, "AssetDatabase.CopyAsset (new GUID); source not opened");

            var scene = EditorSceneManager.OpenScene(TargetScene, OpenSceneMode.Single);
            // INTEG-003 integrator fix: OpenScene(Single) unloads unreferenced assets, leaving the pre-open `route` (and its
            // level list) as stale wrappers that read as null -> empty StageSpawnRouter. Reload every asset reference from disk.
            route = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(RoutePath);
            if (route == null || route.minigames == null || route.minigames.Exists(m => m == null) || route.finale == null)
            { r.Fail("FAILED: route asset did not reload cleanly after OpenScene: " + RoutePath); return; }
            WireScene(scene, route, driverType, routerType, log, r);

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            if (saved) r.Line("PASS saved " + TargetScene);
            else r.Fail("FAILED: SaveScene " + TargetScene);
            log.Add(TargetScene, "(scene)", "", saved ? "saved" : "SAVE FAILED", "EditorSceneManager.SaveScene(scene) only");

            string srcHashAfter = Sha256(SourceScene);
            if (srcHashBefore == srcHashAfter) r.Line("PASS source scene unchanged, SHA-256 " + srcHashAfter);
            else r.Fail($"FAILED: source scene hash changed {srcHashBefore} -> {srcHashAfter}");

            r.Line("");
            string verify = Verify();
            r.Line(verify);
            if (verify.Contains("RESULT: FAIL")) r.Fail("Verify reported failures (see above)");
        }

        static void WireScene(Scene scene, NormalPathDefinition route, Type driverType, Type routerType, Ledger log, Report r)
        {
            // ---- run ----
            var runs = FindAll<RunStateMachine>(scene);
            if (runs.Count != 1) { r.Fail($"expected exactly 1 RunStateMachine, found {runs.Count}"); return; }
            var run = runs[0];
            string runPath = PathOf(run.transform);
            log.Add(runPath, "RunStateMachine.enabled", run.enabled.ToString(), "True", "production run owns the global flow");
            run.enabled = true;
            log.Add(runPath, "RunStateMachine.path", AssetName(run.path), AssetName(route), "INTEG-003 full route (TEMP)");
            run.path = route;
            if (run.progression == null)
            {
                var prog = AssetDatabase.LoadAssetAtPath<ProgressionSettings>(ProgressionPath);
                log.Add(runPath, "RunStateMachine.progression", "null", AssetName(prog), "shop catalog");
                run.progression = prog;
            }
            if (run.input == null || run.player == null || run.restart == null || run.objectiveWorld == null)
                r.Fail("RunStateMachine is missing input/player/restart/objectiveWorld references in the source scene");
            EditorUtility.SetDirty(run);

            // ---- profile + meta screens + ending + narrative (as G3/G4/NarrativeContentBuilder wire Exp1B_Arena / ART03) ----
            var systems = run.input != null ? run.input.gameObject : FindRoot(scene, SystemsName);
            if (systems == null) { r.Fail("no ExperimentSystems object"); return; }
            var host = systems.GetComponent<ProfileHost>();
            if (host == null)
            {
                host = systems.AddComponent<ProfileHost>();
                log.Add(PathOf(systems.transform), "+ProfileHost", "", "added", "saved profile (D14 new-profile debt default)");
            }
            log.Add(runPath, "RunStateMachine.profileHost", AssetName(run.profileHost), PathOf(host.transform), "");
            run.profileHost = host;
            EditorUtility.SetDirty(run);

            var metaT = systems.transform.Find(MetaUiName);
            GameObject meta;
            if (metaT != null) meta = metaT.gameObject;
            else
            {
                meta = new GameObject(MetaUiName);
                meta.transform.SetParent(systems.transform, false);
                log.Add(PathOf(meta.transform), "(GameObject)", "", "created", "meta UI (Title/Shop, ending, narrative) as in Exp1B_Arena/ART03");
            }
            var doc = meta.GetComponent<UIDocument>();
            if (doc == null) { doc = meta.AddComponent<UIDocument>(); log.Add(PathOf(meta.transform), "+UIDocument", "", "added", ""); }
            var hudDoc = FindHudDocument(scene, doc);
            var panel = hudDoc != null && hudDoc.panelSettings != null ? hudDoc.panelSettings : AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            doc.panelSettings = panel;
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(MetaUxmlPath);
            doc.sortingOrder = 10; // above the HUD document on the same panel (G3 value)
            log.Add(PathOf(meta.transform), "UIDocument", "", $"panel={AssetName(panel)} uxml={AssetName(doc.visualTreeAsset)} sort=10", "");
            if (doc.visualTreeAsset == null || panel == null) r.Fail("MetaUI UIDocument: uxml or panel settings asset missing");
            EditorUtility.SetDirty(doc);

            var view = meta.GetComponent<MetaFlowView>();
            if (view == null) { view = meta.AddComponent<MetaFlowView>(); log.Add(PathOf(meta.transform), "+MetaFlowView", "", "added", "Title / Shop"); }
            view.run = run;
            view.profileHost = host;
            view.input = run.input;
            view.chest = null; // the route's reward chest is disabled (as ENV02_Path_AllThree)
            log.Add(PathOf(meta.transform), "MetaFlowView.run/profileHost/input/chest", "", "RSM/ProfileHost/InputRouter/null", "chest null: route chest disabled");
            EditorUtility.SetDirty(view);

            var ending = meta.GetComponent<EndingView>();
            if (ending == null) { ending = meta.AddComponent<EndingView>(); log.Add(PathOf(meta.transform), "+EndingView", "", "added", ""); }
            ending.run = run;
            ending.input = run.input;
            log.Add(PathOf(meta.transform), "EndingView.run/input", "", "RSM/InputRouter", "");
            EditorUtility.SetDirty(ending);

            var beats = AssetDatabase.LoadAssetAtPath<NarrativeBeatSet>(BeatsPath);
            if (beats == null) r.Fail("narrative beats asset missing: " + BeatsPath);
            var narrator = meta.GetComponent<NarrativeDirector>();
            if (narrator == null) { narrator = meta.AddComponent<NarrativeDirector>(); log.Add(PathOf(meta.transform), "+NarrativeDirector", "", "added", "DRAFT beats (HCD approval required)"); }
            narrator.run = run;
            narrator.view = view;
            narrator.beats = beats;
            log.Add(PathOf(meta.transform), "NarrativeDirector.run/view/beats", "", "RSM/MetaFlowView/" + AssetName(beats), "");
            EditorUtility.SetDirty(narrator);
            var loopHud = FindFirst<LoopHudView>(scene);
            AutoWireByType(narrator, log, run, loopHud); // fills only still-empty references of exactly these types (E5 may add one)

            // ---- Contracts (E3 opt-in) ----
            var contracts = run.contractHost;
            if (contracts == null) r.Fail("RunStateMachine.contractHost is null in the source scene");
            else
            {
                SetBool(contracts, FieldWaitForDecision, true, log, r, "E3 opt-in: the Intro waits for an explicit Accept/Decline (TEMP)");
                var so = new SerializedObject(contracts);
                var ids = so.FindProperty("offeredIdsByMinigame");
                if (ids == null || !ids.isArray) r.Fail("MinigameContractHost.offeredIdsByMinigame missing");
                else
                {
                    log.Add(PathOf(contracts.transform), "offeredIdsByMinigame", ids.arraySize.ToString(), "(unchanged)", "length 4: stage index 4 (race) gets no offer");
                    if (ids.arraySize != 4) r.Warn($"offeredIdsByMinigame length is {ids.arraySize}, expected 4 (race at index 4 must get no offer)");
                }
            }

            // ---- Contract tracker (E3 opt-in) + truthful cannon cues (E4); integrator addition ----
            if (loopHud == null) r.Fail("no LoopHudView in the scene");
            else
            {
                SetBool(loopHud, "contractTrackerEnabled", true, log, r, "E3 opt-in: small upper-left Contract tracker (TEMP layout)");
                var cue = loopHud.GetComponent<CannonCuePresenter>();
                if (cue == null) { cue = loopHud.gameObject.AddComponent<CannonCuePresenter>(); log.Add(PathOf(loopHud.transform), "+CannonCuePresenter", "", "added", "E4 neutral per-family cue chips (TEMP palette, not HCD-approved)"); }
                cue.spawner = FindFirst<HazardSpawner>(scene);
                cue.restart = run.restart;
                cue.hud = loopHud.GetComponent<UnityEngine.UIElements.UIDocument>();
                cue.showChips = true;
                cue.topPercent = 72f; // TEMP: clear of the upper-right map/legend (capture 17:40 showed 34% overlapping the legend)
                log.Add(PathOf(loopHud.transform), "CannonCuePresenter.spawner/restart/hud/showChips", "", $"{(cue.spawner ? cue.spawner.name : "null")}/{(cue.restart ? cue.restart.name : "null")}/{(cue.hud ? cue.hud.name : "null")}/true", "");
                if (cue.spawner == null) r.Fail("no HazardSpawner for CannonCuePresenter");
                EditorUtility.SetDirty(cue);
            }

            // ---- objective detection (TNC-INTEG-004 HCD-02): the hub's proxy is driven only while ENV02_MissionHub runs (it stays
            // inactive). INTEG-003 pointed ObjectiveWorld at the raw player, which let the area under the raised M3 deck score.
            // StageHeightRules now drives a height-gated proxy per stage (values copied from the hub's missions). Added after
            // the integration root exists (below).

            // ---- integration root: course spawn, race driver, stage spawn router ----
            var root = new GameObject(IntegRootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            log.Add(IntegRootName, "(GameObject)", "", "created", "");
            var spawn = new GameObject(CourseSpawnName).transform;
            spawn.SetParent(root.transform, false);
            spawn.SetPositionAndRotation(CourseSpawnPosition, Quaternion.Euler(0f, CourseSpawnYaw, 0f));
            log.Add(PathOf(spawn), "position/yaw", "", $"{CourseSpawnPosition} / {CourseSpawnYaw}", "TEMP race start pose (MGPS-002 Player start, facing -X)");

            var courses = FindAll<CourseRun>(scene);
            if (courses.Count != 1) r.Fail($"expected exactly 1 CourseRun, found {courses.Count}");
            var course = courses.Count > 0 ? courses[0] : null;

            var driverGo = new GameObject(DriverObjectName);
            driverGo.transform.SetParent(root.transform, false);
            var driver = driverGo.AddComponent(driverType);
            log.Add(PathOf(driverGo.transform), "+" + driverType.FullName, "", "added", "race stage adapter (E1)");
            SetObject(driver, "run", run, log, r, "");
            SetObject(driver, "course", course, log, r, "");
            SetObject(driver, "courseSpawn", spawn, log, r, "");
            SetFloat(driver, "spawnYaw", CourseSpawnYaw, log, r, "TEMP");
            AutoWireByType(driver, log, run, course, run.restart, run.player, run.health, run.input, run.pause);

            var routerGo = new GameObject(RouterObjectName);
            routerGo.transform.SetParent(root.transform, false);
            var router = routerGo.AddComponent(routerType);
            log.Add(PathOf(routerGo.transform), "+" + routerType.FullName, "", "added", "stage placement (E1)");
            // courseActor (optional): the teleport then goes through CourseActor.Respawn, which also ends a course ragdoll.
            AutoWireByType(router, log, run, run.restart, run.player, FindFirst<CourseActor>(scene));
            WireRouterEntries(scene, router, route, spawn, log, r);

            // ---- TNC-INTEG-004 (HCD-02 / D-07): per-stage objective height band + fall reset ----
            var heightLog = new List<string>();
            Integ004Stabilization.Apply(scene, heightLog);
            foreach (var line in heightLog)
            {
                log.Add("StageHeightRules", "(INTEG-004)", "", line, "");
                if (line.StartsWith("FAIL", StringComparison.Ordinal)) r.Fail(line);
            }

            // ---- left as they are (recorded) ----
            var hub = FindRoot(scene, MissionHubRootName);
            log.Add(MissionHubRootName, "activeSelf", hub != null ? hub.activeSelf.ToString() : "missing", "(unchanged)", "kept inactive: its spawns are read, the hub does not run");
            if (hub != null && hub.activeSelf) r.Fail(MissionHubRootName + " is active in the source scene");
            var staging = FindRoot(scene, MovementStagingRootName);
            log.Add(MovementStagingRootName, "activeSelf", staging != null ? staging.activeSelf.ToString() : "missing", "(unchanged)", "kept inactive");
            if (staging != null && staging.activeSelf) r.Fail(MovementStagingRootName + " is active in the source scene");
            var rig = FindFirst<DeathDebt.Experimental.PlayerCharacterRig>(scene);
            log.Add(rig != null ? PathOf(rig.transform) : "PlayerCharacterRig", "enabled", rig != null ? rig.enabled.ToString() : "missing", "(unchanged)",
                "NOT disabled: disabling (StagingCharacterBinding way) also stops SyncPresentation (third-person body facing, crouch posture, V1 speed tiers). " +
                "F1-F7 review keys exist only in UNITY_EDITOR/DEVELOPMENT_BUILD and collide with nothing in this scene (no HazardQASpawner). No field exists to disable only the keys.");

            // ---- missing scripts on objects this builder created or edited ----
            int missing = MissingScripts(root) + MissingScripts(meta) + GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(systems);
            if (missing == 0) r.Line("PASS no missing scripts on the integration root, MetaUI and ExperimentSystems");
            else r.Fail($"{missing} missing script(s) on new/edited objects");
        }

        static void WireRouterEntries(Scene scene, Component router, NormalPathDefinition route, Transform courseSpawn, Ledger log, Report r)
        {
            // MissionHub entries (hub stays inactive): level of each mission's single-level path -> its start transform.
            var levelToStart = new Dictionary<DeathDebtLevelDefinition, Transform>();
            Transform cannonAlleyStart = null;
            var hubGo = FindRoot(scene, MissionHubRootName);
            Component hub = null;
            if (hubGo != null)
                foreach (var mb in hubGo.GetComponentsInChildren<MonoBehaviour>(true))
                    if (mb != null && mb.GetType().Name == MissionHubType) { hub = mb; break; }
            if (hub == null) { r.Fail("MissionHub component not found on " + MissionHubRootName); return; }
            var hubSo = new SerializedObject(hub);
            var missions = hubSo.FindProperty("missions");
            if (missions == null || !missions.isArray) { r.Fail("MissionHub.missions not found"); return; }
            var cannonAlley = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(SrcCannonAlley);
            for (int i = 0; i < missions.arraySize; i++)
            {
                var m = missions.GetArrayElementAtIndex(i);
                var p = m.FindPropertyRelative("path")?.objectReferenceValue as NormalPathDefinition;
                var start = m.FindPropertyRelative("start")?.objectReferenceValue as Transform;
                if (p == null || start == null || p.minigames == null || p.minigames.Count == 0 || p.minigames[0] == null) continue;
                levelToStart[p.minigames[0]] = start;
                if (p.minigames[0] == cannonAlley) cannonAlleyStart = start;
                log.Add(MissionHubRootName, $"missions[{i}]", "", $"{p.minigames[0].name} -> {PathOf(start)}", "read only");
            }
            if (cannonAlleyStart == null) r.Fail("Cannon Alley mission start not found in MissionHub.missions");

            var stages = new List<(DeathDebtLevelDefinition level, Transform spawn, string why)>();
            foreach (var lv in route.minigames)
            {
                if (lv == null) continue;
                string id = GetString(lv, FieldExternalRulesetId);
                if (id == RaceRulesetId) stages.Add((lv, courseSpawn, "race -> course start"));
                else if (levelToStart.TryGetValue(lv, out var t)) stages.Add((lv, t, "MissionHub start"));
                else stages.Add((lv, cannonAlleyStart, "TEMP: Cannon Alley mission start (G4-derived stage played in the Cannon Alley area)"));
            }
            if (route.finale != null) stages.Add((route.finale, cannonAlleyStart, "TEMP: finale in the Cannon Alley area"));

            var so = new SerializedObject(router);
            var entries = so.FindProperty("entries");
            if (entries == null || !entries.isArray) { r.Fail("StageSpawnRouter.entries not found (02a locked name)"); return; }
            entries.arraySize = stages.Count;
            for (int i = 0; i < stages.Count; i++)
            {
                var e = entries.GetArrayElementAtIndex(i);
                var pl = e.FindPropertyRelative("level");
                var ps = e.FindPropertyRelative("spawn");
                if (pl == null || ps == null) { r.Fail("StageSpawnRouter.Entry.level/spawn not found (02a locked names)"); return; }
                pl.objectReferenceValue = stages[i].level;
                ps.objectReferenceValue = stages[i].spawn;
                log.Add(PathOf(router.transform), $"entries[{i}]", "", $"{stages[i].level.name} -> {PathOf(stages[i].spawn)}", stages[i].why);
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(router);
        }

        // ===================================================================================================== 3) verify

        /// <summary>
        /// Read-only checks of the built scene. If the scene is not loaded (Edit Mode) it is opened additively and closed again
        /// without saving. In Play Mode it also reports CourseRun.ExternallyOwned.
        /// </summary>
        public static string Verify() => Verify(TargetScene);

        /// <summary>TNC-INTEG-004: the same read-only checks on another copy of the route scene (e.g. the HCD working scene).</summary>
        public static string Verify(string scenePath)
        {
            var r = new Report("INTEG003 Verify " + scenePath);
            Scene scene = default;
            bool openedHere = false;
            try
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null) { r.Fail("scene file missing: " + scenePath); return r.Summary(); }
                for (int i = 0; i < SceneManager.sceneCount; i++)
                    if (SceneManager.GetSceneAt(i).path == scenePath) scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    if (Application.isPlaying) { r.Fail("scene is not loaded in Play Mode"); return r.Summary(); }
                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                    openedHere = true;
                }
                VerifyCore(scene, r);
            }
            catch (Exception e)
            {
                r.Fail("exception: " + e);
            }
            finally
            {
                if (openedHere && scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            }
            return r.Summary();
        }

        static void VerifyCore(Scene scene, Report r)
        {
            var route = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(RoutePath);
            Check(r, route != null, "route asset resolves: " + RoutePath);

            var runs = FindAll<RunStateMachine>(scene);
            int enabledRuns = 0;
            foreach (var x in runs) if (x.enabled) enabledRuns++;
            Check(r, runs.Count == 1 && enabledRuns == 1, $"exactly one RunStateMachine, enabled (found {runs.Count}, enabled {enabledRuns})");
            var run = runs.Count == 1 ? runs[0] : null;
            if (run == null) return;
            Check(r, route != null && run.path == route, $"RSM.path = {AssetName(run.path)}");

            if (route != null)
            {
                string problems = route.Validate();
                Check(r, problems.Length == 0, "route.Validate() empty" + (problems.Length == 0 ? "" : ":\n" + problems));
                var expected = new[] { Mg1Path, SrcM02, SrcM03, SrcCannonAlley, RacePath };
                bool order = route.minigames.Count == expected.Length;
                for (int i = 0; order && i < expected.Length; i++) order = AssetDatabase.GetAssetPath(route.minigames[i]) == expected[i];
                Check(r, order, "route minigames = MG1 Survival TEMP, M02 Long Run, M03 High Stakes, M01 Cannon Alley, MG5 Race TEMP");
                Check(r, AssetDatabase.GetAssetPath(route.finale) == FinalePath && AssetDatabase.GetAssetPath(route.ending) == EndingPath, "finale = INTEG003 Finale TEMP, ending = Ending_G4");
                Check(r, route.rewardChest == null || !route.rewardChest.enabled, "reward chest disabled");
                for (int i = 0; i < route.minigames.Count; i++)
                {
                    var lv = route.minigames[i];
                    if (lv == null) continue;
                    string id = GetString(lv, FieldExternalRulesetId);
                    if (id == null) { r.Fail($"{lv.name}: field '{FieldExternalRulesetId}' missing (E1)"); continue; }
                    bool isRace = AssetDatabase.GetAssetPath(lv) == RacePath;
                    Check(r, isRace ? id == RaceRulesetId : id.Length == 0, $"{lv.name}.{FieldExternalRulesetId} = '{id}'");
                }
                if (route.balance != null)
                {
                    var flag = GetBool(route.balance, FieldIntermissionMultiPurchase);
                    if (flag == null) r.Warn($"{route.balance.name}: field '{FieldIntermissionMultiPurchase}' missing (E2)");
                    else Check(r, flag.Value, $"{route.balance.name}.{FieldIntermissionMultiPurchase} = {flag.Value}");
                }
            }

            var hosts = FindAll<ProfileHost>(scene);
            Check(r, hosts.Count == 1 && run.profileHost == hosts[0], $"one ProfileHost, wired to RSM (found {hosts.Count})");
            var views = FindAll<MetaFlowView>(scene);
            var view = views.Count == 1 ? views[0] : null;
            Check(r, view != null && view.run == run && view.profileHost == run.profileHost && view.input == run.input, $"one MetaFlowView wired run/profileHost/input (found {views.Count})");
            if (view != null)
            {
                var doc = view.GetComponent<UIDocument>();
                Check(r, doc != null && doc.visualTreeAsset != null && doc.panelSettings != null, "MetaUI UIDocument has uxml + panel settings");
            }
            var endings = FindAll<EndingView>(scene);
            Check(r, endings.Count == 1 && endings[0].run == run && endings[0].input == run.input, $"one EndingView wired run/input (found {endings.Count})");
            var narrators = FindAll<NarrativeDirector>(scene);
            Check(r, narrators.Count == 1 && narrators[0].run == run && narrators[0].view == view && narrators[0].beats != null, $"one NarrativeDirector wired run/view/beats (found {narrators.Count})");

            if (run.contractHost == null) r.Fail("RSM.contractHost null");
            else
            {
                var wait = GetBool(run.contractHost, FieldWaitForDecision);
                if (wait == null) r.Fail($"MinigameContractHost.{FieldWaitForDecision} missing (E3)");
                else Check(r, wait.Value, $"MinigameContractHost.{FieldWaitForDecision} = {wait.Value}");
                Check(r, run.contractHost.offeredIdsByMinigame != null && run.contractHost.offeredIdsByMinigame.Length == 4, "offeredIdsByMinigame length 4 (race index 4 => no offer)");
            }
            var huds = FindAll<LoopHudView>(scene);
            Check(r, huds.Count == 1 && GetBool(huds[0], "contractTrackerEnabled") == true, "one LoopHudView with contractTrackerEnabled = true");
            var cues = FindAll<CannonCuePresenter>(scene);
            Check(r, cues.Count == 1 && cues[0].spawner != null && cues[0].hud != null, $"one CannonCuePresenter wired spawner/hud (found {cues.Count})");

            var courses = FindAll<CourseRun>(scene);
            Check(r, courses.Count == 1, $"exactly one CourseRun (found {courses.Count})");
            var drivers = FindByTypeName(scene, RaceStageDriverType);
            Check(r, drivers.Count == 1, $"exactly one {RaceStageDriverType} (found {drivers.Count})");
            if (drivers.Count == 1)
            {
                var d = drivers[0];
                Check(r, GetObject(d, "run") == run, "driver.run = RSM");
                Check(r, courses.Count == 1 && GetObject(d, "course") == courses[0], "driver.course = the CourseRun");
                Check(r, GetObject(d, "courseSpawn") != null, "driver.courseSpawn set");
                if (Application.isPlaying && courses.Count == 1)
                {
                    var prop = typeof(CourseRun).GetProperty("ExternallyOwned");
                    if (prop == null) r.Fail("CourseRun.ExternallyOwned property missing (E1)");
                    else Check(r, (bool)prop.GetValue(courses[0]), "Play Mode: CourseRun.ExternallyOwned = true");
                }
            }

            var routers = FindByTypeName(scene, StageSpawnRouterType);
            Check(r, routers.Count == 1, $"exactly one {StageSpawnRouterType} (found {routers.Count})");
            if (routers.Count == 1 && route != null)
            {
                var so = new SerializedObject(routers[0]);
                var entries = so.FindProperty("entries");
                var covered = new Dictionary<Object, Object>();
                if (entries != null && entries.isArray)
                    for (int i = 0; i < entries.arraySize; i++)
                    {
                        var e = entries.GetArrayElementAtIndex(i);
                        var lv = e.FindPropertyRelative("level")?.objectReferenceValue;
                        var sp = e.FindPropertyRelative("spawn")?.objectReferenceValue;
                        if (lv != null && sp != null) covered[lv] = sp;
                    }
                else r.Fail("StageSpawnRouter.entries missing");
                var all = new List<DeathDebtLevelDefinition>(route.minigames);
                if (route.finale != null) all.Add(route.finale);
                foreach (var lv in all)
                    if (lv != null) Check(r, covered.ContainsKey(lv), $"router entry with a spawn for {lv.name}");
            }

            if (run.objectiveWorld != null && run.player != null)
            {
                // TNC-INTEG-004 (HCD-02): detection goes through the height-gated proxy of StageHeightRules, never the raw player.
                var heights = FindFirst<StageHeightRules>(scene);
                Check(r, heights != null && heights.detectionProxy != null && run.objectiveWorld.player == heights.detectionProxy && heights.player == run.player,
                    "ObjectiveWorld.player = StageHeightRules proxy (height-gated; INTEG-004 HCD-02)");
            }
            var hub = FindRoot(scene, MissionHubRootName);
            Check(r, hub != null && !hub.activeSelf, MissionHubRootName + " present and inactive");
            var staging = FindRoot(scene, MovementStagingRootName);
            Check(r, staging == null || !staging.activeSelf, MovementStagingRootName + " inactive");

            var root = FindRoot(scene, IntegRootName);
            Check(r, root != null, "integration root present");
            int missing = 0;
            if (root != null) missing += MissingScripts(root);
            if (view != null) missing += MissingScripts(view.gameObject);
            Check(r, missing == 0, $"no missing scripts on the integration root and MetaUI ({missing})");
        }

        // ===================================================================================================== helpers: assets

        static T Load<T>(string path, Report r) where T : Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) r.Fail($"missing source asset {path} ({typeof(T).Name})");
            return a;
        }

        static void EnsureFolder(string path, Ledger log)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent, log);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
            log.Add(path, "(folder)", "", "created", "");
        }

        static T EnsureCopy<T>(string src, string dst, Ledger log, Report r, Action<T> configure) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(dst);
            if (existing != null)
            {
                log.Add(dst, "(asset)", "exists", "kept", "never overwritten");
                r.Line("KEPT existing " + dst);
                return existing;
            }
            if (!AssetDatabase.CopyAsset(src, dst)) { r.Fail($"CopyAsset {src} -> {dst} failed"); return null; }
            var a = AssetDatabase.LoadAssetAtPath<T>(dst);
            if (a == null) { r.Fail("copied asset did not load: " + dst); return null; }
            log.Add(dst, "(asset)", "", "copied from " + src, "TEMP");
            configure?.Invoke(a);
            Save(a);
            r.Line("CREATED " + dst);
            return a;
        }

        static T EnsureCreate<T>(string dst, Ledger log, Report r, Func<T> build) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(dst);
            if (existing != null)
            {
                log.Add(dst, "(asset)", "exists", "kept", "never overwritten");
                r.Line("KEPT existing " + dst);
                return existing;
            }
            var a = build();
            AssetDatabase.CreateAsset(a, dst);
            log.Add(dst, "(asset)", "", "created", "TEMP");
            Save(a);
            r.Line("CREATED " + dst);
            return a;
        }

        static void Save(Object a)
        {
            EditorUtility.SetDirty(a);
            AssetDatabase.SaveAssetIfDirty(a); // never AssetDatabase.SaveAssets (it would persist unrelated dirty assets)
        }

        // ===================================================================================================== helpers: serialized fields

        static SerializedProperty Prop(SerializedObject so, string name, SerializedPropertyType type)
        {
            var p = so.FindProperty(name);
            return p != null && p.propertyType == type ? p : null;
        }

        static void SetBool(Object o, string field, bool value, Ledger log, Report r, string note)
        {
            var so = new SerializedObject(o);
            var p = Prop(so, field, SerializedPropertyType.Boolean);
            if (p == null) { r.Fail($"{o.name}: bool field '{field}' missing (owned by another agent; compile their change first)"); log.Add(Describe(o), field, "", "MISSING", note); return; }
            log.Add(Describe(o), field, p.boolValue.ToString(), value.ToString(), note);
            p.boolValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(o);
        }

        static void SetString(Object o, string field, string value, Ledger log, Report r, string note)
        {
            var so = new SerializedObject(o);
            var p = Prop(so, field, SerializedPropertyType.String);
            if (p == null) { r.Fail($"{o.name}: string field '{field}' missing"); log.Add(Describe(o), field, "", "MISSING", note); return; }
            log.Add(Describe(o), field, p.stringValue, value, note);
            p.stringValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(o);
        }

        static void SetFloat(Object o, string field, float value, Ledger log, Report r, string note)
        {
            var so = new SerializedObject(o);
            var p = Prop(so, field, SerializedPropertyType.Float);
            if (p == null) { r.Fail($"{o.name}: float field '{field}' missing (02a locked name)"); log.Add(Describe(o), field, "", "MISSING", note); return; }
            log.Add(Describe(o), field, p.floatValue.ToString("0.###"), value.ToString("0.###"), note);
            p.floatValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(o);
        }

        static void SetObject(Object o, string field, Object value, Ledger log, Report r, string note)
        {
            var so = new SerializedObject(o);
            var p = Prop(so, field, SerializedPropertyType.ObjectReference);
            if (p == null) { r.Fail($"{o.name}: reference field '{field}' missing (02a locked name)"); log.Add(Describe(o), field, "", "MISSING", note); return; }
            log.Add(Describe(o), field, Describe(p.objectReferenceValue), Describe(value), note);
            p.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (value != null && p.objectReferenceValue != value) r.Fail($"{o.name}.{field}: value of type {value.GetType().Name} was not accepted");
            EditorUtility.SetDirty(o);
        }

        static bool TypeHasField<T>(string field, SerializedPropertyType type) where T : ScriptableObject
        {
            var probe = ScriptableObject.CreateInstance<T>();
            try { return Prop(new SerializedObject(probe), field, type) != null; }
            finally { Object.DestroyImmediate(probe); }
        }

        /// <summary>Null when the field does not exist.</summary>
        static string GetString(Object o, string field)
        {
            var p = Prop(new SerializedObject(o), field, SerializedPropertyType.String);
            return p != null ? p.stringValue : null;
        }

        static bool? GetBool(Object o, string field)
        {
            var p = Prop(new SerializedObject(o), field, SerializedPropertyType.Boolean);
            return p != null ? p.boolValue : (bool?)null;
        }

        static Object GetObject(Object o, string field)
        {
            var p = Prop(new SerializedObject(o), field, SerializedPropertyType.ObjectReference);
            return p != null ? p.objectReferenceValue : null;
        }

        /// <summary>
        /// Fills top-level object-reference fields that are still empty and whose declared type is exactly one of the candidates'
        /// types (e.g. a RestartController field gets the scene's RestartController). Never overwrites a set reference.
        /// </summary>
        static void AutoWireByType(Component c, Ledger log, params Object[] candidates)
        {
            var so = new SerializedObject(c);
            var it = so.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue != null || it.name == "m_Script") continue;
                foreach (var cand in candidates)
                {
                    if (cand == null || it.type != "PPtr<$" + cand.GetType().Name + ">") continue;
                    it.objectReferenceValue = cand;
                    log.Add(Describe(c), it.name, "null", Describe(cand), "auto-wired by type (field was empty)");
                    break;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(c);
        }

        // ===================================================================================================== helpers: scene

        static Type FindComponentType(string name, string preferAssemblyHint)
        {
            Type found = null;
            foreach (var t in TypeCache.GetTypesDerivedFrom<MonoBehaviour>())
            {
                if (t.Name != name || t.IsAbstract) continue;
                if (found == null || t.Assembly.GetName().Name.Contains(preferAssemblyHint)) found = t;
            }
            return found;
        }

        static List<T> FindAll<T>(Scene scene) where T : Component
        {
            var list = new List<T>();
            foreach (var go in scene.GetRootGameObjects()) list.AddRange(go.GetComponentsInChildren<T>(true));
            return list;
        }

        static T FindFirst<T>(Scene scene) where T : Component
        {
            var all = FindAll<T>(scene);
            return all.Count > 0 ? all[0] : null;
        }

        static List<Component> FindByTypeName(Scene scene, string typeName)
        {
            var list = new List<Component>();
            foreach (var go in scene.GetRootGameObjects())
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                    if (mb != null && mb.GetType().Name == typeName) list.Add(mb);
            return list;
        }

        static GameObject FindRoot(Scene scene, string name)
        {
            foreach (var go in scene.GetRootGameObjects()) if (go.name == name) return go;
            return null;
        }

        /// <summary>The production HUD document (the one LoopHudView draws on), not the meta document.</summary>
        static UIDocument FindHudDocument(Scene scene, UIDocument exclude)
        {
            var hud = FindFirst<LoopHudView>(scene);
            var d = hud != null ? hud.GetComponent<UIDocument>() : null;
            return d != exclude ? d : null;
        }

        static int MissingScripts(GameObject root)
        {
            int n = 0;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                n += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
            return n;
        }

        static string PathOf(Transform t)
        {
            if (t == null) return "null";
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        static string AssetName(Object o) => o == null ? "null" : (AssetDatabase.GetAssetPath(o) is string p && p.Length > 0 ? p : o.name);

        static string Describe(Object o)
        {
            if (o == null) return "null";
            if (o is Component c) return PathOf(c.transform) + " (" + c.GetType().Name + ")";
            if (o is GameObject g) return PathOf(g.transform);
            return AssetName(o);
        }

        static string Sha256(string assetPath)
        {
            string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(full))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
        }

        static void Check(Report r, bool ok, string what)
        {
            if (ok) r.Line("PASS " + what);
            else r.Fail(what);
        }

        // ===================================================================================================== report + ledger

        sealed class Report
        {
            readonly StringBuilder sb = new StringBuilder();
            int fails, warns, passes;
            public bool Failed => fails > 0;
            public Report(string title) { sb.AppendLine("== " + title + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")); }
            public void Line(string s) { if (s.StartsWith("PASS")) passes++; sb.AppendLine(s); }
            public void Fail(string s) { fails++; sb.AppendLine("FAIL " + s); }
            public void Warn(string s) { warns++; sb.AppendLine("WARN " + s); }
            public string Summary() { sb.AppendLine($"RESULT: {(fails == 0 ? "PASS" : "FAIL")} (pass {passes}, fail {fails}, warn {warns})"); return sb.ToString(); }
            public override string ToString() => Summary();
        }

        sealed class Ledger
        {
            readonly string op;
            readonly string stamp = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            readonly List<string> rows = new List<string>();
            public Ledger(string op) { this.op = op; }

            public void Add(string target, string field, string before, string after, string note) =>
                rows.Add(string.Join("\t", stamp, op, Clean(target), Clean(field), Clean(before), Clean(after), Clean(note)));

            static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

            /// <summary>Appends the rows to <see cref="LedgerPath"/> (outside the repo). Returns a status line; never throws.</summary>
            public string Flush()
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LedgerPath));
                    bool header = !File.Exists(LedgerPath);
                    using (var w = new StreamWriter(LedgerPath, true, new UTF8Encoding(false)))
                    {
                        if (header) w.WriteLine("time\toperation\ttarget\tfield\tbefore\tafter\tnote");
                        foreach (var row in rows) w.WriteLine(row);
                    }
                    return $"ledger: {rows.Count} row(s) appended to {LedgerPath}";
                }
                catch (Exception e)
                {
                    return $"WARN ledger not written ({e.Message}); {rows.Count} row(s):\n" + string.Join("\n", rows);
                }
            }
        }
    }
}
