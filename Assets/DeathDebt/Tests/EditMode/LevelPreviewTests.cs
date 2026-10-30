using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using DeathDebt.Editor;

namespace DeathDebt.Tests
{
    /// <summary>Gate G3: preview simulation math (timing, caps, holds, paths, exact vs indicative, budget).</summary>
    public class LevelPreviewTests
    {
        const float Step = PreviewSimulator.DefaultStep;
        const float Tol = Step + 1e-3f;
        readonly List<Object> made = new List<Object>();
        ExperimentTuning arena;
        LevelRules rules;

        [SetUp]
        public void SetUp()
        {
            arena = Make<ExperimentTuning>(); // arenaRadius 13, eyeHeight 1.65
            rules = new LevelRules();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
            made.Clear();
        }

        T Make<T>() where T : ScriptableObject { var o = ScriptableObject.CreateInstance<T>(); made.Add(o); return o; }

        HazardDefinition Hazard(HazardSteering steering, HazardKind kind = HazardKind.Cube)
        {
            var h = Make<HazardDefinition>();
            h.steering = steering;
            h.kind = kind;
            return h; // speed 4, lifetime 7, warning 0.9, size 0.55
        }

        static LevelWave Wave(params LevelSpawner[] spawners)
        {
            var w = new LevelWave { mode = WaveMode.Authored, activeSeconds = 30f, maxActive = 10 };
            var g = new SpawnGroup();
            g.spawners.AddRange(spawners);
            w.groups.Add(g);
            return w;
        }

        static LevelSpawner Spawner(HazardDefinition h, float bearing, float delay = 1f, int count = 1) =>
            new LevelSpawner { hazard = h, bearingDegrees = bearing, delay = delay, count = count, interval = 1f };

        static DummyPlayer Far => new DummyPlayer { position = new Vector2(0f, -10f) };

        float EntryR => SpawnGeometry.EntryRadius(arena.arenaRadius, PreviewSimulator.EntryInset);

        [Test]
        public void ConstantsMirrorHazardSpawnerDefaults()
        {
            var go = new GameObject("tmp");
            try
            {
                var s = go.AddComponent<HazardSpawner>();
                Assert.AreEqual(s.entryInset, PreviewSimulator.EntryInset);
                Assert.AreEqual(s.plateInset, PreviewSimulator.PlateInset);
                Assert.AreEqual(s.activationRetrySeconds, PreviewSimulator.ActivationRetrySeconds);
                Assert.AreEqual(s.markerAvoidDegrees, LevelValidator.MarkerAvoidDegrees);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CubePathIsExactAndCrossesTheArena()
        {
            var h = Hazard(HazardSteering.Linear);
            var res = PreviewSimulator.Simulate(Wave(Spawner(h, 90f)), rules, arena, Far);
            var e = res.emissions[0];
            Assert.IsTrue(e.exactPath);
            Assert.AreEqual(EmissionStatus.Launched, e.record.status);
            Assert.AreEqual(1f, e.record.warningTime.Value, Tol);
            Assert.AreEqual(1f + h.warningTime, e.record.activationTime.Value, Tol);

            var start = e.path[0];
            Assert.AreEqual(EntryR, start.x, 1e-3f);
            Assert.AreEqual(arena.eyeHeight, start.y, 1e-4f);
            // Straight toward the center: z stays 0, x falls at speed.
            var p10 = e.path[10];
            Assert.AreEqual(EntryR - h.speed * 10 * Step, p10.x, 1e-3f);
            Assert.AreEqual(0f, p10.z, 1e-4f);

            // Ends at the far wall (radius − size/2) before the 7 s lifetime.
            float travel = EntryR + arena.arenaRadius - h.size * 0.5f;
            Assert.AreEqual(e.record.activationTime.Value + travel / h.speed, e.endTime.Value, 2 * Tol);
            Assert.IsTrue(res.TimingExact);
            StringAssert.StartsWith("EXACT", LevelTimelineView.Badge(res, out bool exact));
            Assert.IsTrue(exact);
        }

        [Test]
        public void PlannedTimesAndBearingsMatchLevelTimeline()
        {
            var s = Spawner(Hazard(HazardSteering.Linear), 10f, delay: 0.5f, count: 5);
            s.angularSweepPerShot = 20f;
            var w = Wave(s);
            var res = PreviewSimulator.Simulate(w, rules, arena, Far);
            var plan = LevelTimeline.Emissions(w, rules);
            Assert.AreEqual(plan.Count, res.emissions.Count);
            for (int i = 0; i < plan.Count; i++)
            {
                Assert.AreEqual(plan[i].plannedTime, res.emissions[i].record.plannedTime, 1e-5f);
                Assert.AreEqual(plan[i].bearing, res.emissions[i].record.bearing, 1e-4f);
                Assert.AreEqual(plan[i].plannedTime, res.emissions[i].record.warningTime.Value, Tol);
            }
        }

        [Test]
        public void WaveCapDelaysThenExpiresPastMaxWait()
        {
            var h = Hazard(HazardSteering.Linear);
            var a = Spawner(h, 90f);
            var b = Spawner(h, 270f);
            var w = Wave(a, b);
            w.maxActive = 1;

            // First hazard lives ~7 s, so the second waits past its 2 s max wait.
            var res = PreviewSimulator.Simulate(w, rules, arena, Far);
            Assert.AreEqual(EmissionStatus.Launched, res.emissions[0].record.status);
            Assert.AreEqual(EmissionStatus.ExpiredBlocked, res.emissions[1].record.status);
            Assert.IsFalse(res.emissions[1].record.activationTime.HasValue);
            Assert.AreEqual(1, res.peakLive);

            // A 1 s lifetime frees the cap at ~2.9 s, before the 3.0 s deadline: delayed, then launched.
            a.lifetime = 1f;
            res = PreviewSimulator.Simulate(w, rules, arena, Far);
            var second = res.emissions[1].record;
            Assert.AreEqual(EmissionStatus.Launched, second.status);
            Assert.IsTrue(second.delayed);
            Assert.AreEqual(1f + h.warningTime + 1f, second.warningTime.Value, 2 * Tol);
            Assert.IsFalse(res.TimingExact);
        }

        // WP2 supersedes the old "DummyAtTheEntryHoldsActivationUntilItExpires": cannons and wall emitters fire
        // regardless of where the player is (HCD 2026-10-29). Disclosed in DEVIATIONS.md.
        [Test]
        public void DummyAtTheEntryDoesNotHoldActivation()
        {
            var w = Wave(Spawner(Hazard(HazardSteering.Linear), 90f));
            var dummy = new DummyPlayer { position = new Vector2(EntryR, 0f) };
            var res = PreviewSimulator.Simulate(w, rules, arena, dummy);
            var e = res.emissions[0];
            Assert.IsFalse(e.held);
            Assert.AreEqual(EmissionStatus.Launched, e.record.status);
            Assert.Greater(e.path.Count, 0);
            Assert.IsFalse(e.record.delayed, "a player standing at the entry must not delay the shot");
        }

        [Test]
        public void HalfMoonAimsAtTheDummyAndIsIndicative()
        {
            var w = Wave(Spawner(Hazard(HazardSteering.TargetSnapshot, HazardKind.HalfMoon), 90f));
            var dummy = new DummyPlayer { position = new Vector2(0f, 5f) };
            var res = PreviewSimulator.Simulate(w, rules, arena, dummy);
            var e = res.emissions[0];
            Assert.IsFalse(e.exactPath);
            var dir = (e.path[5] - e.path[0]).normalized;
            var want = (new Vector3(0f, 0f, 5f) - new Vector3(EntryR, 0f, 0f)).normalized;
            Assert.AreEqual(1f, Vector3.Dot(new Vector3(dir.x, 0, dir.z).normalized, want), 1e-4f);
            StringAssert.Contains("INDICATIVE", LevelTimelineView.Badge(res, out bool exact));
            Assert.IsFalse(exact);
        }

        [Test]
        public void ConeFollowsTheStrafingDummyDeterministically()
        {
            var w = Wave(Spawner(Hazard(HazardSteering.BoundedHoming, HazardKind.Cone), 0f));
            var still = PreviewSimulator.Simulate(w, rules, arena, new DummyPlayer { position = new Vector2(0f, -4f) });
            var strafe1 = PreviewSimulator.Simulate(w, rules, arena, new DummyPlayer { mode = DummyMode.CircleStrafe, position = new Vector2(0f, -4f), degreesPerSecond = 60f });
            var strafe2 = PreviewSimulator.Simulate(w, rules, arena, new DummyPlayer { mode = DummyMode.CircleStrafe, position = new Vector2(0f, -4f), degreesPerSecond = 60f });
            var a = still.emissions[0].path; var b = strafe1.emissions[0].path; var c = strafe2.emissions[0].path;
            Assert.AreEqual(b.Count, c.Count);
            for (int i = 0; i < b.Count; i++) Assert.AreEqual(b[i], c[i]);
            Assert.Greater(Vector3.Distance(a[Mathf.Min(a.Count, b.Count) - 1], b[Mathf.Min(a.Count, b.Count) - 1]), 0.5f);
        }

        [Test]
        public void CircleStrafeKeepsRadiusAndAdvancesBearing()
        {
            var d = new DummyPlayer { mode = DummyMode.CircleStrafe, position = new Vector2(0f, 4f), degreesPerSecond = 90f };
            var p = d.At(1f);
            Assert.AreEqual(4f, new Vector2(p.x, p.z).magnitude, 1e-4f);
            Assert.AreEqual(4f, p.x, 1e-4f); // north → east after 90°
            Assert.AreEqual(0f, p.z, 1e-4f);
        }

        [Test]
        public void RandomWaveShowsTicksOnly()
        {
            var w = new LevelWave { mode = WaveMode.Random, activeSeconds = 10f, firstSpawnDelay = 1f, spawnInterval = 2f };
            var res = PreviewSimulator.Simulate(w, rules, arena, Far);
            Assert.AreEqual(0, res.emissions.Count);
            CollectionAssert.AreEqual(new[] { 1f, 3f, 5f, 7f, 9f }, res.randomTicks);
            StringAssert.Contains("positions vary", LevelTimelineView.Badge(res, out _));
        }

        [Test]
        public void WaveEndExpiresLateEventsAndClearsFlights()
        {
            var h = Hazard(HazardSteering.Linear);
            var w = Wave(Spawner(h, 90f, delay: 1f), Spawner(h, 180f, delay: 40f));
            w.activeSeconds = 3f;
            var res = PreviewSimulator.Simulate(w, rules, arena, Far);
            Assert.AreEqual(EmissionStatus.Launched, res.emissions[0].record.status);
            Assert.AreEqual(3f, res.emissions[0].endTime.Value, 1e-4f);
            Assert.AreEqual(EmissionStatus.ExpiredWaveEnd, res.emissions[1].record.status);
        }

        [Test]
        public void GhostPoseFollowsThePath()
        {
            var h = Hazard(HazardSteering.Linear);
            var res = PreviewSimulator.Simulate(Wave(Spawner(h, 90f)), rules, arena, Far);
            var e = res.emissions[0];
            float act = e.record.activationTime.Value;
            Assert.IsFalse(e.TryPose(act - 0.1f, res.step, out _, out _));
            Assert.IsTrue(e.TryPose(act + 1f, res.step, out var pos, out var dir));
            Assert.AreEqual(EntryR - h.speed, pos.x, 0.01f);
            Assert.AreEqual(-1f, dir.x, 1e-3f);
            Assert.IsFalse(e.TryPose(e.endTime.Value + 0.1f, res.step, out _, out _));
        }

        [Test]
        public void SimulationIsFastAndCreatesNoObjects()
        {
            var h = Hazard(HazardSteering.BoundedHoming, HazardKind.Cone);
            var spawners = new List<LevelSpawner>();
            for (int i = 0; i < 5; i++)
            {
                var s = Spawner(h, i * 72f, delay: 0f, count: 200);
                s.interval = 0.3f;
                s.angularSweepPerShot = 7f;
                spawners.Add(s);
            }
            var w = Wave(spawners.ToArray());
            w.activeSeconds = 60f;
            w.maxActive = 20;
            int before = Resources.FindObjectsOfTypeAll<GameObject>().Length;
            var res = PreviewSimulator.Simulate(w, rules, arena, new DummyPlayer { mode = DummyMode.CircleStrafe });
            Assert.AreEqual(before, Resources.FindObjectsOfTypeAll<GameObject>().Length);
            Assert.AreEqual(1000, res.emissions.Count);
            Assert.Less(res.computeMilliseconds, 250.0, "G03: change → preview within 250 ms");
        }

        [Test]
        public void FourWaveLevelPreviewsWithinBudget()
        {
            var level = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(LevelMigration.LevelDir + "/Level_Exp1B_FourWave.asset");
            Assert.IsNotNull(level);
            Assert.IsNotNull(PreviewSimulator.ResolveArena(level));
            for (int i = 0; i < level.hazards.waves.Count; i++)
            {
                var res = PreviewSimulator.Simulate(level.hazards.waves[i], level.rules, PreviewSimulator.ResolveArena(level), new DummyPlayer());
                Assert.Less(res.computeMilliseconds, 250.0);
                Assert.IsNotEmpty(LevelTimelineView.Badge(res, out _));
            }
        }
    }
}
