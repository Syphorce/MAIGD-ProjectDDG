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
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("none enabled for family Cone"));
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
