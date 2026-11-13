using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Tests.QA;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>
    /// ART-03 pre-playtest closure fixtures (Engineering, 2026-10-30), all in the playtest scene <c>ART03_Synty_Arena</c>:
    /// <list type="bullet">
    /// <item>G2 coverage (C-06): each of the four G2 levels, selected through the Level Editor's one-minigame preview mechanism
    /// (<see cref="RunStateMachine.levelOverride"/> over <c>NormalPath_G2</c>; G4's route is untouched). Asset identity, objective
    /// initialisation, the placed cannons of the level, a real spawn from one of them that does real contact damage, resolution
    /// and cleanup. The objective is completed by test teleports at 4x time scale: a functional check, not a playthrough.</item>
    /// <item>Lethal impact during an active knockdown reaction (C-03): real damage, Defeat, then restart resets the pose.</item>
    /// <item>Character ownership (step 2): after the outfit is created the rig-setup component is off, while the body, its
    /// locomotion animator and the restart binding stay active under their own components (one movement owner, no root motion).</item>
    /// <item>Narrative minimum (C-07, GDD §3.4): first-launch intake on the Title, run-start beat holding the Intro, first-view
    /// not skippable / later skippable, profile-once persistence, confirm arming.</item>
    /// </list>
    /// Editor only (AssetDatabase). Every test stays well under the 300 s HCD limit.
    /// </summary>
    public class ART03ClosureTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/ART03_Synty_Arena.unity";
        const string G2PathAsset = "Assets/DeathDebt/Settings/NormalPath_G2.asset";

        static readonly string[] G2Levels =
        {
            "00569ad78366af943a8509695ee45b2d", // G2_MG1_Survival
            "33a1a2cb590dfbe4c9bcab090afcf890", // G2_MG2_Collection
            "78525332570ed4e40afa2de65c8842b7", // G2_MG3_AreaControl
            "084acf9bdba7ad24e9ea3d2c4f593585", // G2_MG4_Combination
        };

        RunStateMachine run;
        PlayerHealth health;
        FirstPersonPlayerMotor player;
        HazardRegistry registry;
        HazardSpawner spawner;
        RestartController restart;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            MetaFlowView.SuppressFrontEnd = true; // the assembly default (PlayModeTestEnvironment)
        }

        IEnumerator Load(bool frontEnd = false)
        {
            MetaFlowView.SuppressFrontEnd = !frontEnd;
            // ART03 is not in the shared build scene list (ReleaseBuilder passes it explicitly), so load it by path (Editor only).
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            run = Object.FindFirstObjectByType<RunStateMachine>();
            health = Object.FindFirstObjectByType<PlayerHealth>();
            player = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            registry = Object.FindFirstObjectByType<HazardRegistry>();
            spawner = Object.FindFirstObjectByType<HazardSpawner>();
            restart = Object.FindFirstObjectByType<RestartController>();
            var qa = Object.FindFirstObjectByType<HazardQASpawner>();
            if (qa != null) qa.enabled = false;
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual(RunState.Ready, run.State);
        }

        // ===================== G2 levels in the playtest scene (C-06) =====================

        [UnityTest]
        public IEnumerator G2Level_InART03_InitialisesSpawnsDamagesResolvesAndCleansUp([ValueSource(nameof(G2Levels))] string guid)
        {
            yield return Load();
            var level = UnityEditor.AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
            Assert.IsNotNull(level, "G2 level asset " + guid);
            StringAssert.StartsWith("G2_MG", level.name, "asset identity");
            var g2 = UnityEditor.AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(G2PathAsset);
            Assert.IsTrue(g2.minigames.Contains(level), level.name + " belongs to NormalPath_G2");

            // Preview mechanism: a one-minigame path over the G2 path's balance; G4's NormalPath stays in the scene asset.
            var scenePath = run.path;
            run.path = g2;
            run.levelOverride = level;
            run.ApplySource();
            Assert.AreSame(level, run.ActiveLevel);
            Assert.AreNotSame(g2, scenePath, "the scene still carries the G4 route");

            var placed = level.cannons.Where(c => c != null && c.enabled).ToList();
            var mounts = spawner.cannons.Mounts;
            Assert.AreEqual(placed.Count, mounts.Count, "one mount per enabled placed cannon");
            var families = new HashSet<HazardKind>(placed.Select(c => c.Kind));
            foreach (var m in mounts) Assert.IsTrue(families.Contains(m.Record.Kind), $"mount {m.Record.label} family {m.Record.Kind}");

            run.BeginTrial();
            yield return QA_G2_Arena.Until(() => run.State == RunState.Wave, 15f, "intro -> live");
            Assert.AreSame(level, run.CurrentMinigame);
            Assert.AreEqual(level.objective.type, run.Objective.Progress.Type, "objective type initialised from the level");
            Assert.AreEqual(ObjectiveStatus.Running, run.Objective.Progress.Status);

            // A real spawn from a placed cannon of this level, then real contact damage (no invulnerability).
            health.Invulnerable = false;
            Hazard first = null;
            System.Action<Hazard> onLaunch = h => { if (first == null) first = h; };
            registry.HazardLaunched += onLaunch;
            Time.timeScale = 2f;
            yield return QA_G2_Arena.Until(() => first != null, 30f, "a hazard launches");
            registry.HazardLaunched -= onLaunch;
            Assert.IsTrue(!first.definition.IsCannon || families.Contains(first.definition.kind),
                $"launched {first.definition.name} ({first.definition.kind}) comes from one of the level's cannon families");
            int hits = 0;
            System.Action<int, string> onDamage = (a, c) => hits++;
            health.Damaged += onDamage;
            float t = 0f;
            while (hits == 0 && first != null && first.IsActive && t < 5f)
            {
                var p = first.transform.position;
                player.Teleport(new Vector3(p.x, player.transform.position.y, p.z), 0f);
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            health.Damaged -= onDamage;
            Assert.Greater(hits, 0, $"contact with {first?.definition.name} did damage");
            Assert.Less(health.Current, health.Max);

            // Resolution (test teleports, 4x time), then cleanup.
            health.Invulnerable = true;
            Time.timeScale = 4f;
            var collect = level.markers.Where(m => m != null && m.kind == ObjectiveMarkerKind.CollectItem).ToList();
            foreach (var m in collect) { player.Teleport(new Vector3(m.position.x, player.transform.position.y, m.position.y), 0f); yield return null; yield return null; }
            var zone = level.markers.FirstOrDefault(m => m != null && m.kind == ObjectiveMarkerKind.ControlZone);
            if (zone != null) player.Teleport(new Vector3(zone.position.x, player.transform.position.y, zone.position.y), 0f);
            yield return QA_G2_Arena.Until(() => run.State != RunState.Wave, 90f, "objective resolves");
            Assert.IsTrue(run.Session.LastResolution.Success, level.name + " resolves as a success");
            Time.timeScale = 1f;
            Assert.AreEqual(0, registry.ActiveHazards.Count, "no live hazard after resolution");
            Assert.AreEqual(0, registry.ActiveWarnings.Count, "no live warning after resolution");
            yield return QA_G2_Arena.Until(() => mounts.All(m => m.State == CannonMount.MountState.Hidden), 6f, "cannons retract after the wave");
            yield return QA_G2_Arena.Until(() => run.State == RunState.Victory, 10f, "one-minigame preview path ends in Victory");
            Debug.Log($"[ART03Closure] {level.name}: objective {level.objective.type}, cannons {mounts.Count} ({string.Join(",", families)}), first hazard {first.definition.name}, contact hits {hits}, resolved success, cleanup OK");
        }

        // ===================== concealment (QA D2/D3) =====================

        [UnityTest]
        public IEnumerator Concealment_SixHousingsMatchTheirMarkers_AndEveryG4MountIsConcealed()
        {
            yield return Load();
            var backings = Object.FindObjectsByType<CannonBacking>(FindObjectsSortMode.InstanceID);
            Assert.AreEqual(6, backings.Length, "six ART-03 housings");
            foreach (var b in backings) Assert.IsTrue(b.BackedByHousing(out var why), why);
            var levels = run.path.minigames.Concat(new[] { run.path.finale }).Where(l => l != null).ToList();
            foreach (var level in levels)
            {
                run.levelOverride = level;
                run.ApplySource();
                yield return null;
                foreach (var m in spawner.cannons.Mounts) Assert.AreEqual("", m.ConcealmentIssue, $"{level.name} '{m.Record.label}'");
                Debug.Log($"[ART03Closure] concealment {level.name}: {spawner.cannons.Mounts.Count} mounts, no issue");
            }
            // Marker/mesh divergence (D3): a backing whose housing is hidden no longer counts.
            var r = backings[0].GetComponentInChildren<MeshRenderer>();
            r.enabled = false;
            Assert.IsFalse(backings[0].BackedByHousing(out _), "a hidden housing stops suppressing the warning");
            r.enabled = true;
            run.levelOverride = null;
        }

        // ===================== lethal impact during a knockdown (C-03) =====================

        [UnityTest]
        public IEnumerator LethalImpact_DuringKnockdown_IsDefeat_AndRestartResetsPoseAndWorld()
        {
            yield return Load();
            run.BeginTrial();
            yield return QA_G2_Arena.Until(() => run.State == RunState.Wave, 15f, "intro -> live");
            health.Invulnerable = false;
            Assert.IsTrue(player.RequestKnockdown(3f, 0f), "knockdown reaction started (the reaction a deploy impact requests)");
            Assert.IsTrue(player.IsKnockedDown);
            // Bring health to one hit from death with real hits, then let a real hazard land while still knocked down.
            Hazard live = null;
            System.Action<Hazard> onLaunch = h => live = h;
            registry.HazardLaunched += onLaunch;
            bool lethalWhileKnockedDown = false;
            int hits = 0;
            System.Action<int, string> onDamage = (amount, cause) => { hits++; if (health.Current == 0) lethalWhileKnockedDown = player.IsKnockedDown; };
            health.Damaged += onDamage;
            Time.timeScale = 2f;
            float t = 0f;
            while (run.State == RunState.Wave && t < 60f)
            {
                // No teleport here: FirstPersonPlayerMotor.Teleport clears a knockdown. The player stays put, knocked down,
                // and the cannons' aimed shots land on their own.
                if (!player.IsKnockedDown) player.RequestKnockdown(3f, 0f);
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            registry.HazardLaunched -= onLaunch;
            health.Damaged -= onDamage;
            Time.timeScale = 1f;
            Assert.AreEqual(RunState.Defeat, run.State, $"real hazard damage while knocked down ends the run ({hits} hits)");
            Assert.IsTrue(lethalWhileKnockedDown, "the lethal hit landed during the active knockdown reaction");
            Debug.Log($"[ART03Closure] lethal-in-knockdown: {hits} real hits, lethal while knocked down={lethalWhileKnockedDown}");
            Assert.AreEqual(0, health.Current);
            Assert.AreEqual(Core.Run.RunOutcome.Death, run.Session.Outcome);

            run.Retry();
            yield return null;
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.IsFalse(player.IsKnockedDown, "restart clears the knockdown");
            Assert.AreEqual(0, registry.ActiveHazards.Count);
            Assert.AreEqual(0, registry.ActiveWarnings.Count);
            Assert.IsTrue(spawner.cannons.Mounts.All(m => m.State == CannonMount.MountState.Hidden), "cannons hidden after restart");
            var driver = FindByTypeName(player.gameObject, "CharacterLocomotionAnimator");
            Assert.IsNotNull(driver, "body locomotion driver");
            string state = (string)driver.GetType().GetProperty("StateName").GetValue(driver);
            Debug.Log("[ART03Closure] pose after restart: " + state);
            StringAssert.DoesNotContain("Knock", state, "the body is snapped to standing on restart");
        }

        // ===================== character ownership (step 2) =====================

        [UnityTest]
        public IEnumerator Character_AfterOutfit_RigOff_BodyLocomotionAndRestartBindingActive()
        {
            yield return Load();
            for (int i = 0; i < 3; i++) yield return null;
            var rig = FindByTypeName(null, "PlayerCharacterRig");
            Assert.IsNotNull(rig, "PlayerCharacterRig in the scene");
            Assert.IsFalse(rig.enabled, "the rig-setup component is disabled after it dressed the player");
            var binding = FindByTypeName(null, "StagingCharacterBinding");
            Assert.IsNotNull(binding);
            Assert.IsTrue(binding.enabled && binding.gameObject.activeInHierarchy, "restart binding active");
            var body = player.transform.Find("PlayerBody");
            Assert.IsNotNull(body, "PlayerBody created under the player");
            Assert.IsTrue(body.gameObject.activeInHierarchy);
            var driver = FindByTypeName(body.gameObject, "CharacterLocomotionAnimator");
            var presenter = FindByTypeName(body.gameObject, "PlayerBodyPresenter");
            Assert.IsTrue(driver != null && driver.isActiveAndEnabled, "locomotion animator active");
            Assert.IsTrue(presenter != null && presenter.isActiveAndEnabled, "body presenter active");
            var anim = body.GetComponentInChildren<Animator>();
            Assert.IsTrue(anim != null && anim.isActiveAndEnabled, "animator active");
            Assert.IsFalse(anim.applyRootMotion, "root motion off (the motor is the one movement owner)");
            var skins = body.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Assert.Greater(skins.Count(s => s.enabled), 0, "skinned body renderers enabled");
            Assert.AreEqual(1, player.GetComponentsInChildren<CharacterController>(true).Length, "one CharacterController");

            // That the body's locomotion follows real stick-driven movement is checked in the standalone harness, where the
            // gamepad drives the motor through the real input path (DevNormalRulesRunner: "body locomotion follows ...").
            // Moving the CharacterController directly here would be overwritten by the motor's own Move in the same frame.
            Assert.Less(Vector3.Distance(body.position, player.transform.position), 1f, "the body is carried by the player (no root motion)");
        }

        // ===================== narrative minimum (C-07, GDD §3.4) =====================

        [UnityTest]
        public IEnumerator Narrative_Intake_OnFirstLaunch_NotSkippableFirstView_PersistsOnce_RunStartHoldsIntro()
        {
            yield return Load(frontEnd: true);
            var view = Object.FindFirstObjectByType<MetaFlowView>();
            var n = Object.FindFirstObjectByType<NarrativeDirector>();
            Assert.IsNotNull(n, "NarrativeDirector wired into the playtest scene");
            Assert.IsTrue(n.enabled);
            yield return QA_G2_Arena.Until(() => n.IsOpen, 3f, "the intake opens on the Title");
            Assert.AreEqual("TNC.INTRO.001", n.CurrentBeatId);
            Assert.IsTrue(view.IsTitleOpen);
            Assert.IsFalse(n.CanSkip, "first view is not skippable");
            Assert.IsFalse(n.Skip());
            Assert.IsTrue(run.PresentationHeld);
            int cards = n.CardCount;
            Assert.Greater(cards, 1, "the intake has several cards");
            for (int i = 0; i < cards; i++)
            {
                yield return QA_G2_Arena.Until(() => n.IsArmed, 2f, "card armed");
                StringAssert.DoesNotContain("{", n.CurrentText, "tokens filled");
                Assert.IsTrue(n.Advance());
                // The same frame's second confirm lands on a card that has just opened: ignored, never skipping it.
                if (i < cards - 1) { Assert.IsFalse(n.Advance(), "a confirm before the new card arms is ignored"); Assert.AreEqual(i + 1, n.Card); }
            }
            Assert.IsFalse(n.IsOpen);
            Assert.IsFalse(run.PresentationHeld);
            Assert.IsTrue(run.Profile.HasSeen("TNC.INTRO.001"), "seen written after the last card");
            yield return QA_G2_Arena.Realtime(0.5f);
            Assert.IsFalse(n.IsOpen, "the intake does not repeat for this profile");

            // Run start: the episode beat holds the Intro countdown until it is confirmed.
            view.StartRun();
            yield return QA_G2_Arena.Until(() => n.IsOpen, 3f, "run-start beat");
            Assert.AreEqual("TNC.EPISODE.001", n.CurrentBeatId);
            Assert.AreEqual(RunState.Intro, run.State);
            float intro = run.IntroRemaining;
            yield return QA_G2_Arena.Realtime(1f);
            Assert.AreEqual(intro, run.IntroRemaining, 1e-4f, "Intro held while the beat is shown");
            Assert.IsFalse(player.InputEnabled, "gameplay input held");
            Assert.IsTrue(n.Advance());
            Assert.IsFalse(n.IsOpen);
            Assert.IsTrue(player.InputEnabled, "gameplay input restored");
            yield return QA_G2_Arena.Until(() => run.State == RunState.Wave, 15f, "Intro resumes");
            Assert.AreEqual(1, n.History.Count(h => h == "TNC.EPISODE.001:completed"));

            // Next run: the episode beat fires again (every occurrence) and is now skippable (seen once).
            run.Retry();
            yield return QA_G2_Arena.Until(() => view.IsShopOpen, 3f, "shop after abandoning");
            view.StartRun();
            yield return QA_G2_Arena.Until(() => n.IsOpen, 3f, "run-start beat again");
            Assert.AreEqual("TNC.EPISODE.001", n.CurrentBeatId);
            Assert.IsTrue(n.CanSkip, "seen before: skippable");
            yield return QA_G2_Arena.Until(() => n.IsArmed, 2f, "armed");
            Assert.IsTrue(n.Skip());
            Assert.AreEqual(1, n.History.Count(h => h == "TNC.EPISODE.001:skipped"));
            Assert.AreEqual(0, n.History.Count(h => h.StartsWith("TNC.INTRO.001") && h != "TNC.INTRO.001:completed"));
        }

        [UnityTest]
        public IEnumerator Narrative_ObjectiveFailed_ExplainsActualPenalty_AndHoldsResolveUntilConfirmed()
        {
            yield return Load(frontEnd: true);
            var view = Object.FindFirstObjectByType<MetaFlowView>();
            var n = Object.FindFirstObjectByType<NarrativeDirector>();
            yield return QA_G2_Arena.Until(() => n.IsOpen, 3f, "intake");
            while (n.IsOpen) { yield return QA_G2_Arena.Until(() => n.IsArmed, 2f, "armed"); n.Advance(); }
            // A G2 Collection level through the preview mechanism; standing still lets its objective fail for real.
            var level = UnityEditor.AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(UnityEditor.AssetDatabase.GUIDToAssetPath(G2Levels[1]));
            run.path = UnityEditor.AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(G2PathAsset);
            run.levelOverride = level;
            run.ApplySource();
            view.StartRun();
            yield return QA_G2_Arena.Until(() => n.IsOpen && n.CurrentBeatId == "TNC.EPISODE.001", 3f, "run-start beat");
            yield return QA_G2_Arena.Until(() => n.IsArmed, 2f, "armed");
            n.Advance();
            yield return QA_G2_Arena.Until(() => run.State == RunState.Wave, 15f, "live");
            health.Invulnerable = true;
            Time.timeScale = 4f;
            yield return QA_G2_Arena.Until(() => run.State != RunState.Wave, 120f, "objective resolves");
            Time.timeScale = 1f;
            Assert.IsFalse(run.Session.LastResolution.Success, "standing still fails the Collection objective");
            yield return QA_G2_Arena.Until(() => n.IsOpen, 3f, "objective-failed beat");
            Assert.AreEqual("TNC.OBJECTIVE.FAIL.001", n.CurrentBeatId);
            Assert.AreEqual(RunState.Resolve, run.State);
            float resolve = run.ResolveRemaining;
            yield return QA_G2_Arena.Realtime(1f);
            Assert.AreEqual(resolve, run.ResolveRemaining, 1e-4f, "Resolve banner held while the beat is shown");
            var r = run.Session.LastResolution;
            int guard = 0;
            string all = "";
            while (n.IsOpen && guard++ < 6) { yield return QA_G2_Arena.Until(() => n.IsArmed, 2f, "armed"); all += n.CurrentText + " | "; n.Advance(); }
            StringAssert.Contains(LoopHudView.Money(r.CashTaken), all, "the actual cash penalty is stated");
            Debug.Log($"[ART03Closure] objective-failed beat: \"{all}\" (penalty cash {r.CashTaken}, hp {r.HealthPenalty?.Damage ?? 0})");
            yield return QA_G2_Arena.Until(() => run.State != RunState.Resolve, 10f, "Resolve continues after the beat");
            run.levelOverride = null;
        }

        static MonoBehaviour FindByTypeName(GameObject under, string typeName)
        {
            IEnumerable<MonoBehaviour> all = under != null
                ? under.GetComponentsInChildren<MonoBehaviour>(true)
                : Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            return all.FirstOrDefault(b => b != null && b.GetType().Name == typeName);
        }
    }
}
