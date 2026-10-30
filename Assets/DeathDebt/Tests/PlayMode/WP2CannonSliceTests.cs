using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>
    /// WP2 first runnable slice in the real arena: a floor cannon and a wall cannon from saved level data, scheduled fire
    /// with the player in the way (no proximity suppression), muzzle launch, ordinary hit vs. deploy impact (damage,
    /// knockback, knockdown), rejected impact, one hit per activation, and reset. Time-boxed: each test is under ~10 s.
    /// </summary>
    public class WP2CannonSliceTests
    {
        FirstPersonPlayerMotor player;
        HazardRegistry registry;
        HazardSpawner spawner;
        HazardQASpawner qa;
        PlayerHealth health;
        PlayerImpactReceiver receiver;
        CannonRegistry cannons;
        DeathDebtLevelDefinition level;

        IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop();
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            qa = UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>();
            receiver = UnityEngine.Object.FindFirstObjectByType<PlayerImpactReceiver>();
            cannons = UnityEngine.Object.FindFirstObjectByType<CannonRegistry>(FindObjectsInactive.Include);
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            qa.enabled = false;
            for (int i = 0; i < 10; i++) yield return null; // let the run state machine apply its (legacy) source first; it clears cannons
            Assert.IsNotNull(receiver, "PlayerImpactReceiver is wired into Exp1B_Arena");
            Assert.IsNotNull(cannons, "CannonRegistry is wired into Exp1B_Arena");
            Assert.AreSame(cannons, spawner.cannons);
            level = UnityEditorLoad();
            cannons.Build(level);
            for (int i = 0; i < 5; i++) yield return null;
        }

        static DeathDebtLevelDefinition UnityEditorLoad() =>
#if UNITY_EDITOR
            UnityEditor.AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>("Assets/DeathDebt/Levels/WP2/WP2_CannonSlice.asset");
#else
            null;
#endif

        static IEnumerator WaitUntil(Func<bool> condition, float timeout)
        {
            float t = 0f;
            while (!condition() && t < timeout) { t += Time.deltaTime; yield return null; }
        }

        CannonMount Floor => cannons.Find(level.cannons[0].cannonId);
        CannonMount Wall => cannons.Find(level.cannons[1].cannonId);

        [UnityTest]
        public IEnumerator Cannons_AreBuiltFromSavedRecords_AtSavedPositionAndMountFrame()
        {
            yield return Load();
            Assert.AreEqual(2, cannons.Mounts.Count);
            Assert.AreEqual(0f, Vector3.Distance(Floor.transform.position, level.cannons[0].position), 1e-4f);
            Assert.AreEqual(0f, Vector3.Distance(Floor.SurfaceNormal, Vector3.up), 1e-3f, "floor cannon emerges perpendicular to the floor");
            Assert.AreEqual(0f, Vector3.Distance(Wall.transform.position, level.cannons[1].position), 1e-4f, "authored Y kept");
            Assert.AreEqual(0f, Vector3.Distance(Wall.SurfaceNormal, Vector3.back), 1e-3f, "wall cannon emerges perpendicular to the wall, into the arena");
            Assert.AreEqual(CannonMount.MountState.Hidden, Floor.State);
            Assert.AreEqual(2, Floor.MuzzleCount, "twin-barrel Linear model");
        }

        [UnityTest]
        public IEnumerator Fire_HappensOnSchedule_WithPlayerStandingOnTheCannon_AndLaunchesFromTheMuzzle()
        {
            yield return Load();
            health.Invulnerable = true; // this test is about firing, not damage
            player.Teleport(Floor.transform.position + new Vector3(0f, 0.1f, 0f), 0f); // directly on the cannon
            Hazard launched = null;
            registry.HazardLaunched += h => launched = h;
            Assert.IsTrue(spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn { def = qa.cube, cannonId = level.cannons[0].cannonId }));
            Assert.AreEqual(1, registry.ActiveWarnings.Count, "mount cue shown first");
            float expected = qa.cube.warningTime + Floor.profile.deploySeconds + 1f;
            yield return WaitUntil(() => launched != null, expected);
            Assert.IsNotNull(launched, "a cannon never waits for the player to move");
            // Origin is the muzzle (it was just placed at the muzzle transform; allow one frame of flight).
            float nearest = float.MaxValue;
            foreach (var m in Floor.GetComponentsInChildren<Transform>()) if (m.name.StartsWith("gunpoint")) nearest = Mathf.Min(nearest, Vector3.Distance(m.position, launched.Flight.Position));
            Assert.LessOrEqual(nearest, 0.1f, "projectile starts within 0.1 m of a muzzle");
            registry.ClearAll();
        }

        [UnityTest]
        public IEnumerator Fire_HappensOnSchedule_WithPlayerDirectlyUnderTheWallCannon()
        {
            yield return Load();
            health.Invulnerable = true;
            var below = Wall.transform.position; below.y = 0f; below += Wall.SurfaceNormal * 0.8f;
            player.Teleport(below, 0f);
            Hazard launched = null;
            registry.HazardLaunched += h => launched = h;
            Assert.IsTrue(spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn { def = qa.halfMoon, cannonId = level.cannons[1].cannonId }));
            yield return WaitUntil(() => launched != null, qa.halfMoon.warningTime + Wall.profile.deploySeconds + 1.5f);
            Assert.IsNotNull(launched);
            Assert.IsTrue(launched.Flight.SnapshotTarget.HasValue);
            Assert.AreNotEqual(0f, launched.Flight.Direction.y, "Half Moon aims in 3D at the body point, not along the muzzle height");
            registry.ClearAll();
        }

        [UnityTest]
        public IEnumerator Random_PicksFromPlacedCannons_NoProximityExclusion()
        {
            yield return Load();
            health.Invulnerable = true;
            player.Teleport(Floor.transform.position, 0f);
            int launches = 0;
            registry.HazardLaunched += h => launches++;
            spawner.SetSeed(5);
            Assert.IsTrue(spawner.RequestSpawn(qa.cube), "Random request with the player on the only Cube cannon still starts");
            yield return WaitUntil(() => launches > 0, qa.cube.warningTime + Floor.profile.deploySeconds + 1f);
            Assert.AreEqual(1, launches);
            registry.ClearAll();
        }

        [UnityTest]
        public IEnumerator Random_FamilyWithoutAPlacedCannon_IsAConfigurationFailure_NotAnInvisibleShot()
        {
            yield return Load();
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("No enabled placed cannon fires 'ConeHazard'"));
            Assert.IsFalse(spawner.RequestSpawn(qa.cone));
            Assert.AreEqual(0, registry.ActiveWarnings.Count);
            Assert.AreEqual(0, registry.ActiveHazards.Count);
        }

        [UnityTest]
        public IEnumerator DeployImpact_DamagesKnocksBackAndKnocksDown_OncePerActivation()
        {
            yield return Load();
            health.Invulnerable = false;
            health.AcceptHazardHits = true;
            health.ResetForAttempt();
            receiver.ResetCounters();
            int start = health.Current;
            player.Teleport(Floor.transform.position, 0f); // standing where the body emerges
            Floor.ScheduleDeploy(0f);
            yield return WaitUntil(() => Floor.IsArmed, 3f);
            for (int i = 0; i < 30; i++) yield return null;
            Assert.IsTrue(Floor.IsArmed);
            Assert.AreEqual(1, receiver.AcceptedImpacts, "exactly one impact for this activation");
            Assert.AreEqual(1, Floor.ImpactsThisActivation);
            Assert.AreEqual(start - Floor.profile.impactDamage, health.Current, "configured impact damage, once");
            Assert.AreEqual(1, receiver.KnockdownsStarted, "fast deploy requests knockdown");
            Assert.AreEqual(ImpactOutcome.DamagedAndKnockedDown, receiver.LastOutcome);
            Assert.Greater(Vector3.Distance(player.transform.position, Floor.transform.position), 0.5f, "knockback moved the player out through the motor");
        }

        [UnityTest]
        public IEnumerator IdleCannon_NeverHurts_ThePlayerStandingOnIt()
        {
            yield return Load();
            health.Invulnerable = false;
            health.ResetForAttempt();
            receiver.ResetCounters();
            Floor.ScheduleDeploy(0f);
            yield return WaitUntil(() => Floor.IsArmed, 3f);
            health.ResetForAttempt();
            player.Teleport(Floor.transform.position + Vector3.up * 0.8f, 0f);
            for (int i = 0; i < 60; i++) yield return null;
            Assert.AreEqual(health.Max, health.Current, "touching or standing on a stationary cannon is harmless");
            Assert.AreEqual(0, receiver.AcceptedImpacts);
        }

        [UnityTest]
        public IEnumerator OrdinaryProjectileHit_ReducesHealth_WithoutKnockdown()
        {
            yield return Load();
            health.Invulnerable = false;
            health.ResetForAttempt();
            receiver.ResetCounters();
            player.Teleport(new Vector3(0f, 0f, -3f), 0f);
            var start = player.transform.position + new Vector3(0f, 0.9f, 4f);
            var h = registry.Launch(qa.cube, qa.cube.Launch(start, Vector3.back, player.transform.position), player.transform, spawner.tuning.arenaRadius);
            yield return WaitUntil(() => !h.IsActive, 3f);
            Assert.AreEqual(health.Max - qa.cube.damage, health.Current, "normal projectile damage");
            Assert.IsFalse(player.IsKnockedDown, "ordinary hits do not knock down");
            Assert.AreEqual(0, receiver.KnockdownsStarted);
        }

        [UnityTest]
        public IEnumerator RejectedImpact_ChangesNoHealth_AndStartsNoKnockdown()
        {
            yield return Load();
            health.ResetForAttempt();
            health.Invulnerable = true; // rejection path
            receiver.ResetCounters();
            var outcome = receiver.Receive(new ImpactRequest { damage = 25, cause = "test", from = player.transform.position + Vector3.back, knockHorizontal = Vector3.forward * 9f,
                knockbackDamping = 8f, requestKnockdown = true, knockdownSeconds = 1f, knockdownImmunitySeconds = 1f, separationSpeed = 3f });
            Assert.AreEqual(ImpactOutcome.Rejected, outcome);
            Assert.AreEqual(health.Max, health.Current);
            Assert.IsFalse(player.IsKnockedDown);
            Assert.AreEqual(0, receiver.KnockdownsStarted);
            health.Invulnerable = false;
        }

        [UnityTest]
        public IEnumerator Knockdown_IsNotRestartedOrExtended_WhileActive_AndHasItsOwnImmunity()
        {
            yield return Load();
            Assert.IsTrue(player.RequestKnockdown(0.5f, 0.5f));
            Assert.IsTrue(player.IsKnockedDown);
            Assert.IsFalse(player.RequestKnockdown(2f, 0f), "no restart during an active knockdown");
            yield return new WaitForSeconds(0.6f);
            Assert.IsFalse(player.IsKnockedDown, "the first duration was not extended");
            Assert.IsFalse(player.RequestKnockdown(0.5f, 0f), "post-knockdown immunity, separate from health i-frames");
            yield return new WaitForSeconds(0.6f);
            Assert.IsTrue(player.RequestKnockdown(0.3f, 0f));
        }

        [UnityTest]
        public IEnumerator WaveEnd_RetractsCannons_AlongTheSamePath_WithoutHurtingAnyone()
        {
            yield return Load();
            health.Invulnerable = false;
            health.ResetForAttempt();
            receiver.ResetCounters();
            Floor.ScheduleDeploy(0f);
            yield return WaitUntil(() => Floor.IsArmed, 3f);
            health.ResetForAttempt();
            receiver.ResetCounters();
            player.Teleport(Floor.transform.position + Vector3.up * 0.8f, 0f); // standing on it while it retracts
            var scheduler = UnityEngine.Object.FindFirstObjectByType<WaveScheduler>();
            scheduler.Stop();
            Assert.AreEqual(CannonMount.MountState.Retracting, Floor.State);
            Assert.AreEqual(0f, Vector3.Distance(Floor.Body.parent.up, Floor.SurfaceNormal), 1e-3f);
            yield return WaitUntil(() => Floor.State == CannonMount.MountState.Hidden, Floor.profile.retractSeconds + 1f);
            Assert.AreEqual(CannonMount.MountState.Hidden, Floor.State);
            Assert.AreEqual(0, receiver.AcceptedImpacts + receiver.RejectedImpacts, "retracting never hits");
            Assert.AreEqual(health.Max, health.Current);
        }

        // ---- cannon hazards: the designer picks the cannon as the Hazard, like ConeHazard ----

        static HazardDefinition[] CannonHazards()
        {
#if UNITY_EDITOR
            var names = new[] { "CannonCubeHazard", "CannonHalfMoonHazard", "CannonConeHazard" };
            var list = new HazardDefinition[names.Length];
            for (int i = 0; i < names.Length; i++)
                list[i] = UnityEditor.AssetDatabase.LoadAssetAtPath<HazardDefinition>($"Assets/DeathDebt/Settings/CannonHazards/{names[i]}.asset");
            return list;
#else
            return null;
#endif
        }

        [UnityTest]
        public IEnumerator CannonHazard_FiresFromThePlacedCannonOfThatHazard_WithNoBindingNeeded_UsingItsOwnDamage()
        {
            yield return Load();
            var ch = CannonHazards();
            var cube = ch[0];
            Assert.IsTrue(cube.IsCannon);
            Assert.AreEqual(2, Floor.MuzzleCount, "model comes from the hazard's Cannon Prefab (twin-barrel)");
            health.Invulnerable = true;
            player.Teleport(new Vector3(-6f, 0f, -6f), 0f);
            Hazard launched = null;
            registry.HazardLaunched += h => launched = h;
            // authored, no cannonId at all
            Assert.IsTrue(spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn { def = cube }), "a cannon hazard resolves its own cannon");
            yield return WaitUntil(() => launched != null, cube.warningTime + Floor.profile.deploySeconds + 1.5f);
            Assert.IsNotNull(launched);
            Assert.AreSame(cube, launched.definition, "the projectile carries the cannon hazard, not the shared prefab's base hazard");
            Assert.AreEqual(1, Floor.ActivationCount, "the Cube cannon fired, not the Half-Moon wall cannon");
            Assert.AreEqual(0, Wall.ActivationCount);
            registry.ClearAll();
        }

        [UnityTest]
        public IEnumerator CannonHazard_Damage_ComesFromTheCannonHazardAsset()
        {
            yield return Load();
            var cube = CannonHazards()[0];
            int original = cube.damage;
            cube.damage = 7; // proves the cannon hazard's own value is read, not CubeHazard's
            try
            {
                health.Invulnerable = false;
                health.ResetForAttempt();
                player.Teleport(new Vector3(0f, 0f, -3f), 0f);
                var h = registry.Launch(cube, cube.Launch(player.transform.position + new Vector3(0f, 0.9f, 4f), Vector3.back, player.transform.position), player.transform, spawner.tuning.arenaRadius);
                yield return WaitUntil(() => !h.IsActive, 3f);
                Assert.AreEqual(health.Max - 7, health.Current);
            }
            finally { cube.damage = original; }
        }

        [UnityTest]
        public IEnumerator CannonHazard_Random_PicksOnlyCannonsOfThatHazard()
        {
            yield return Load();
            var ch = CannonHazards();
            health.Invulnerable = true;
            spawner.SetSeed(2);
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(spawner.RequestSpawn(ch[1]), "Half-Moon cannon hazard");
                yield return WaitUntil(() => Wall.IsArmed, 3f);
                registry.ClearAll();
            }
            Assert.GreaterOrEqual(Wall.ActivationCount, 1);
            Assert.AreEqual(0, Floor.ActivationCount, "the Cube cannon never fires a Half-Moon cannon hazard");
        }

        [UnityTest]
        public IEnumerator CannonHazard_WithNoPlacedCannon_IsAConfigurationFailure_NeverAWallShot()
        {
            yield return Load();
            var cone = CannonHazards()[2]; // the slice level has no Cone cannon
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("No enabled placed cannon fires 'CannonConeHazard'"));
            Assert.IsFalse(spawner.RequestSpawn(cone));
            Assert.IsFalse(spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn { def = cone }));
            Assert.AreEqual(0, registry.ActiveWarnings.Count);
            Assert.AreEqual(0, registry.ActiveHazards.Count);
        }

        [UnityTest]
        public IEnumerator PlainHazard_BoundToACannon_StillFires_Compatibility()
        {
            yield return Load();
            health.Invulnerable = true;
            Hazard launched = null;
            registry.HazardLaunched += h => launched = h;
            Assert.IsTrue(spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn { def = qa.cube, cannonId = level.cannons[0].cannonId }));
            yield return WaitUntil(() => launched != null, qa.cube.warningTime + Floor.profile.deploySeconds + 1.5f);
            Assert.IsNotNull(launched, "the pre-cannon-hazard configuration keeps working");
            registry.ClearAll();
        }

        // ---- option 1: truthful 3D warnings, thin-surface concealment, crush resolution ----

        [UnityTest]
        public IEnumerator HalfMoonWarning_TracksThePlayerLive_UntilLaunch_AndMatchesTheLaunchDirection()
        {
            yield return Load();
            health.Invulnerable = true;
            player.Teleport(new Vector3(-3f, 0f, 4f), 0f);
            Hazard launched = null;
            registry.HazardLaunched += h => launched = h;
            Assert.IsTrue(spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn { def = qa.halfMoon, cannonId = level.cannons[1].cannonId }));
            var w = registry.ActiveWarnings[0];
            Assert.IsTrue(w.HasLiveAim, "cannon warnings show the live 3D aim");
            Assert.IsTrue(w.headingLine.enabled);
            var firstAim = w.AimTo;
            yield return null;
            player.Teleport(new Vector3(4f, 0f, 2f), 0f);
            yield return null; yield return null;
            Assert.Greater(Vector3.Distance(firstAim, w.AimTo), 3f, "the aim follows the player during the warning");
            Vector3 lastAim = default;
            float t = 0f;
            while (launched == null && t < qa.halfMoon.warningTime + 2f)
            {
                if (w.IsActive) lastAim = (w.AimTo - w.AimFrom).normalized;
                t += Time.deltaTime;
                yield return null;
            }
            Assert.IsNotNull(launched);
            float angle = Vector3.Angle(lastAim, launched.Flight.Direction);
            Assert.Less(angle, 5f, $"warning showed the real launch direction (off by {angle:0.0}°)");
            Assert.IsFalse(w.IsActive, "the line is gone once the shot has snapshotted");
            registry.ClearAll();
        }

        [UnityTest]
        public IEnumerator CubeWarning_AimIsLevel_AtTheMuzzleHeight_LikeTheLinearFlight()
        {
            yield return Load();
            health.Invulnerable = true;
            player.Teleport(new Vector3(2f, 0f, -2f), 0f);
            Assert.IsTrue(spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn { def = qa.cube, cannonId = level.cannons[0].cannonId }));
            var w = registry.ActiveWarnings[0];
            yield return null;
            Assert.AreEqual(w.AimFrom.y, w.AimTo.y, 1e-4f, "Linear stays at its launch height");
            Assert.Greater(w.AimFrom.y, 0.2f, "aim starts at the deployed muzzle, not the floor cue");
            registry.ClearAll();
        }

        [UnityTest]
        public IEnumerator Concealment_ThinFloorIsReported_ThickBlockIsNot()
        {
            yield return Load();
            Assert.IsNotEmpty(Floor.ConcealmentIssue, "this arena's 0.5 m floor is thinner than the 1.0 m buried depth: reported, not hidden");
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.transform.position = new Vector3(6f, 1.5f, -6f);
            block.transform.localScale = new Vector3(3f, 3f, 3f);
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            l.cannons.Add(new PlacedCannon { cannonId = "thick", family = HazardKind.Cube, position = new Vector3(6f, 3f, -6f) });
            cannons.Build(l);
            var m = cannons.Find("thick");
            Assert.IsEmpty(m.ConcealmentIssue, "a cannon set into a 3 m block stays hidden");
            UnityEngine.Object.Destroy(block);
            UnityEngine.Object.Destroy(l);
        }

        [UnityTest]
        public IEnumerator Crush_PlayerBoxedInUnderALowCeiling_IsDisclosed_DamagedOnce_NeverEjectedThroughWalls()
        {
            yield return Load();
            health.Invulnerable = false;
            health.ResetForAttempt();
            receiver.ResetCounters();
            var c = Floor.transform.position;
            var parts = new System.Collections.Generic.List<GameObject>();
            GameObject Slab(Vector3 pos, Vector3 size)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.transform.position = pos; g.transform.localScale = size;
                parts.Add(g);
                return g;
            }
            Slab(c + new Vector3(0.75f, 1.25f, 0f), new Vector3(0.2f, 2.5f, 1.7f));
            Slab(c + new Vector3(-0.75f, 1.25f, 0f), new Vector3(0.2f, 2.5f, 1.7f));
            Slab(c + new Vector3(0f, 1.25f, 0.75f), new Vector3(1.7f, 2.5f, 0.2f));
            Slab(c + new Vector3(0f, 1.25f, -0.75f), new Vector3(1.7f, 2.5f, 0.2f));
            Slab(c + new Vector3(0f, 2.05f, 0f), new Vector3(1.7f, 0.2f, 1.7f)); // ceiling just above the head
            Physics.SyncTransforms();
            player.Teleport(c, 0f);
            yield return null;
            Floor.ScheduleDeploy(0f);
            float maxHeadY = 0f;
            float waited = 0f;
            var cc = player.GetComponent<CharacterController>();
            while (!Floor.IsArmed && waited < 3f) { maxHeadY = Mathf.Max(maxHeadY, player.transform.position.y + cc.skinWidth + cc.height); waited += Time.deltaTime; yield return null; }
            for (int i = 0; i < 20; i++) { maxHeadY = Mathf.Max(maxHeadY, player.transform.position.y + cc.skinWidth + cc.height); yield return null; }
            Assert.LessOrEqual(maxHeadY, 1.95f + 0.03f, "never lifted into the ceiling slab (bottom face at 1.95 m) at any frame");
            var pp = player.transform.position;
            string where = $"player at {pp - c} from the cannon, impacts {receiver.AcceptedImpacts}/{receiver.RejectedImpacts}, health {health.Current}";
            // Inner wall faces are 0.65 m from the center; the capsule must not penetrate them (2 cm tolerance).
            float free = 0.65f - player.GetComponent<CharacterController>().radius + 0.02f;
            Assert.LessOrEqual(Mathf.Abs(pp.x - c.x), free, "capsule not pushed into the side walls (x): " + where);
            Assert.LessOrEqual(Mathf.Abs(pp.z - c.z), free, "capsule not pushed into the side walls (z): " + where);
            Assert.Less(pp.y, 2.0f, "not pushed through the ceiling: " + where);
            Assert.AreEqual(1, Floor.UnresolvedCrushes, "the pinned case is counted and logged, not silently ejected: " + where);
            Assert.AreEqual(health.Max - Floor.profile.impactDamage, health.Current, "one impact's damage, no per-frame crush damage");
            foreach (var g in parts) UnityEngine.Object.Destroy(g);
        }

        [UnityTest]
        public IEnumerator Overlap_WithRoomToEscape_IsResolvedThroughTheMotor_NotCountedAsCrush()
        {
            yield return Load();
            health.Invulnerable = true; // geometry only
            Floor.ScheduleDeploy(0f);
            yield return WaitUntil(() => Floor.IsArmed, 3f);
            receiver.ResetCounters();
            player.Teleport(Floor.transform.position + new Vector3(0.2f, 0f, 0f), 0f); // inside the armed body
            for (int i = 0; i < 10; i++) yield return null;
            var pt = player.GetComponent<Collider>();
            var solid = Floor.Body.GetComponentInChildren<BoxCollider>();
            Physics.SyncTransforms();
            bool inside = Physics.ComputePenetration(pt, pt.transform.position, pt.transform.rotation, solid, solid.transform.position, solid.transform.rotation, out _, out float d) && d > 0.03f;
            Assert.IsFalse(inside, "player separated from the body");
            Assert.AreEqual(0, Floor.UnresolvedCrushes);
            Assert.AreEqual(0, receiver.AcceptedImpacts, "an idle body moving nothing deals no damage");
        }

        [UnityTest]
        public IEnumerator Restart_HidesCannons_ClearsImpactHistory_AndAllowsAFreshImpact()
        {
            yield return Load();
            health.Invulnerable = false;
            health.ResetForAttempt();
            receiver.ResetCounters();
            player.Teleport(Floor.transform.position, 0f);
            Floor.ScheduleDeploy(0f);
            yield return WaitUntil(() => Floor.IsArmed, 3f);
            Assert.AreEqual(1, Floor.ImpactsThisActivation);
            cannons.ResetAll();
            Assert.AreEqual(CannonMount.MountState.Hidden, Floor.State);
            Assert.AreEqual(0, Floor.ImpactsThisActivation, "impact history cleared");
            health.ResetForAttempt();
            player.Teleport(Floor.transform.position, 0f);
            yield return new WaitForSeconds(1.7f); // past the knockdown immunity of the first one
            Floor.ScheduleDeploy(0f);
            yield return WaitUntil(() => Floor.IsArmed, 3f);
            Assert.AreEqual(1, Floor.ImpactsThisActivation, "a new activation can hit again");
        }
    }
}
