using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests
{
    /// <summary>Gate G1: pure authored-emission math and the D2 wait / expiry / rate-limit rules.</summary>
    public class LevelTimelineTests
    {
        class FakeHost : IAuthoredHost
        {
            public int live;
            public bool allow = true;
            public readonly List<EmissionRecord> begun = new List<EmissionRecord>();
            public int LiveTotal => live;
            public bool BeginWarning(EmissionRecord r)
            {
                if (!allow) return false;
                live++;
                begun.Add(r);
                return true;
            }
        }

        HazardDefinition hazard;

        [SetUp] public void SetUp() => hazard = ScriptableObject.CreateInstance<HazardDefinition>();
        [TearDown] public void TearDown() => Object.DestroyImmediate(hazard);

        LevelSpawner Spawner(float bearing = 0f, float delay = 0f, float interval = 1f, int count = 1, float sweep = 0f, float duration = 0f) =>
            new LevelSpawner { spawnerId = "s", hazard = hazard, bearingDegrees = bearing, delay = delay, interval = interval, count = count, angularSweepPerShot = sweep, duration = duration };

        LevelWave Wave(int maxActive, WaveMode mode, params LevelSpawner[] spawners)
        {
            var g = new SpawnGroup { groupId = "g", spawners = new List<LevelSpawner>(spawners) };
            return new LevelWave { maxActive = maxActive, mode = mode, groups = new List<SpawnGroup> { g } };
        }

        // ---- pure emissions ----

        [Test]
        public void Emissions_TimesFollowGroupStartDelayAndInterval()
        {
            var w = Wave(5, WaveMode.Authored, Spawner(delay: 0.5f, interval: 1f, count: 3));
            w.groups[0].startTime = 2f;
            var e = LevelTimeline.Emissions(w, new LevelRules());
            Assert.AreEqual(3, e.Count);
            Assert.AreEqual(2.5f, e[0].plannedTime, 1e-4f);
            Assert.AreEqual(3.5f, e[1].plannedTime, 1e-4f);
            Assert.AreEqual(4.5f, e[2].plannedTime, 1e-4f);
        }

        [Test]
        public void Emissions_SweepAdvancesBearingAndWraps()
        {
            var w = Wave(5, WaveMode.Authored, Spawner(bearing: 350f, count: 3, sweep: 20f));
            var e = LevelTimeline.Emissions(w, new LevelRules());
            Assert.AreEqual(350f, e[0].bearing, 1e-3f);
            Assert.AreEqual(10f, e[1].bearing, 1e-3f);
            Assert.AreEqual(30f, e[2].bearing, 1e-3f);
        }

        [Test]
        public void EmissionCount_DurationAndCountBoundEachOther()
        {
            Assert.AreEqual(5, LevelTimeline.EmissionCount(Spawner(interval: 0.5f, count: 0, duration: 2f)));
            Assert.AreEqual(3, LevelTimeline.EmissionCount(Spawner(interval: 0.5f, count: 10, duration: 1f)));
            Assert.AreEqual(2, LevelTimeline.EmissionCount(Spawner(interval: 0.5f, count: 2, duration: 5f)));
            Assert.AreEqual(1, LevelTimeline.EmissionCount(Spawner(count: 0, duration: 0f)));
        }

        [Test]
        public void Heading_ModesResolveToTravelBearings()
        {
            var toward = Spawner(bearing: 90f);
            Assert.AreEqual(270f, LevelTimeline.HeadingBearing(toward, 90f), 1e-3f);
            var fixedAngle = Spawner(); fixedAngle.aim = AimMode.HeadingAngle; fixedAngle.aimDegrees = 45f;
            Assert.AreEqual(45f, LevelTimeline.HeadingBearing(fixedAngle, 200f), 1e-3f);
            var offset = Spawner(); offset.aim = AimMode.AimOffsetDegrees; offset.aimDegrees = 10f;
            Assert.AreEqual(190f, LevelTimeline.HeadingBearing(offset, 0f), 1e-3f);
        }

        [Test]
        public void Emissions_SkipRandomWavesDisabledGroupsAndSpawners()
        {
            Assert.AreEqual(0, LevelTimeline.Emissions(Wave(5, WaveMode.Random, Spawner()), new LevelRules()).Count);
            var w = Wave(5, WaveMode.Authored, Spawner(), Spawner());
            w.groups[0].spawners[1].enabled = false;
            Assert.AreEqual(1, LevelTimeline.Emissions(w, new LevelRules()).Count);
            w.groups[0].enabled = false;
            Assert.AreEqual(0, LevelTimeline.Emissions(w, new LevelRules()).Count);
        }

        [Test]
        public void SpawnGeometry_MatchesLegacyEntryMath()
        {
            var entry = SpawnGeometry.EntryPoint(90f, 8f, 0.7f);
            Assert.AreEqual(7.3f, entry.x, 1e-3f);
            Assert.AreEqual(0f, entry.z, 1e-3f);
            var plate = SpawnGeometry.PlatePosition(0f, 8f, 0.12f, 1.65f);
            Assert.AreEqual(7.88f, plate.z, 1e-3f);
            Assert.AreEqual(1.65f, plate.y, 1e-3f);
        }

        // ---- D2 rules ----

        [Test]
        public void D2_UnblockedEventFiresAtPlannedTime_NotDelayed()
        {
            var runner = new AuthoredWaveRunner(Wave(3, WaveMode.Authored, Spawner(delay: 1f)), new LevelRules());
            var host = new FakeHost();
            runner.Tick(0.9f, host);
            Assert.AreEqual(0, host.begun.Count);
            runner.Tick(1.0f, host);
            Assert.AreEqual(1, host.begun.Count);
            Assert.AreEqual(EmissionStatus.Warning, runner.Records[0].status);
            Assert.IsFalse(runner.Records[0].delayed);
            Assert.AreEqual(1.0f, runner.Records[0].warningTime.Value, 1e-4f);
        }

        [Test]
        public void D2_CapBlockedEvent_WaitsThenFires_MarkedDelayed()
        {
            var runner = new AuthoredWaveRunner(Wave(1, WaveMode.Authored, Spawner(delay: 1f)), new LevelRules());
            var host = new FakeHost { live = 1 }; // wave cap reached
            runner.Tick(1.0f, host);
            runner.Tick(1.9f, host);
            Assert.AreEqual(EmissionStatus.Pending, runner.Records[0].status);
            host.live = 0;
            runner.Tick(2.0f, host);
            Assert.AreEqual(EmissionStatus.Warning, runner.Records[0].status);
            Assert.IsTrue(runner.Records[0].delayed);
        }

        [Test]
        public void D2_BlockedEventExpiresAfterMaxWait_AndNeverFiresLater()
        {
            var runner = new AuthoredWaveRunner(Wave(1, WaveMode.Authored, Spawner(delay: 1f)), new LevelRules { authoredMaxWaitSeconds = 2f });
            var host = new FakeHost { live = 1 };
            runner.Tick(2.99f, host);
            Assert.AreEqual(EmissionStatus.Pending, runner.Records[0].status);
            runner.Tick(3.0f, host);
            Assert.AreEqual(EmissionStatus.ExpiredBlocked, runner.Records[0].status);
            host.live = 0;
            runner.Tick(3.5f, host);
            Assert.AreEqual(0, host.begun.Count, "An expired event must not fire late");
        }

        [Test]
        public void D2_DeferredEvents_ReleaseOnePerGap()
        {
            var s = Spawner(delay: 1f, count: 3, interval: 0f + 0.05f);
            var runner = new AuthoredWaveRunner(Wave(10, WaveMode.Authored, s), new LevelRules { authoredReleaseGapSeconds = 0.25f, authoredMaxWaitSeconds = 5f });
            var host = new FakeHost { allow = false };
            runner.Tick(1.2f, host); // all three due, none can start
            host.allow = true;
            runner.Tick(1.5f, host);
            Assert.AreEqual(1, host.begun.Count);
            runner.Tick(1.6f, host);
            Assert.AreEqual(1, host.begun.Count, "Within the release gap");
            runner.Tick(1.75f, host);
            Assert.AreEqual(2, host.begun.Count);
            runner.Tick(2.0f, host);
            Assert.AreEqual(3, host.begun.Count);
        }

        [Test]
        public void D2_WaveEnd_ExpiresPendingAndWarning_ButKeepsLaunched()
        {
            var s = Spawner(delay: 0f, count: 3, interval: 1f);
            var runner = new AuthoredWaveRunner(Wave(10, WaveMode.Authored, s), new LevelRules());
            var host = new FakeHost();
            runner.Tick(0f, host);                       // #0 → Warning
            runner.MarkLaunched(runner.Records[0], 0.9f); // #0 → Launched
            runner.Tick(1f, host);                       // #1 → Warning; #2 not yet due
            runner.End();
            Assert.AreEqual(EmissionStatus.Launched, runner.Records[0].status);
            Assert.AreEqual(EmissionStatus.ExpiredWaveEnd, runner.Records[1].status);
            Assert.AreEqual(EmissionStatus.ExpiredWaveEnd, runner.Records[2].status);
            Assert.IsFalse(runner.Records[1].live);
        }

        [Test]
        public void D2_AbandonedHold_CancelsEvent_AndFreesCaps()
        {
            var w = Wave(10, WaveMode.Authored, Spawner(count: 2, interval: 0.05f));
            w.groups[0].maxActive = 1;
            var runner = new AuthoredWaveRunner(w, new LevelRules());
            var host = new FakeHost();
            runner.Tick(0.1f, host);
            Assert.AreEqual(1, host.begun.Count, "Group cap of 1 holds the second event");
            runner.MarkAbandoned(runner.Records[0]);
            Assert.AreEqual(EmissionStatus.ExpiredBlocked, runner.Records[0].status);
            runner.Tick(0.4f, host);
            Assert.AreEqual(2, host.begun.Count, "Cap freed by the abandoned event");
        }

        [Test]
        public void D2_SpawnerCap_CountsLaunchedUntilFinished()
        {
            var s = Spawner(count: 2, interval: 0.05f);
            s.maxActive = 1;
            var runner = new AuthoredWaveRunner(Wave(10, WaveMode.Authored, s), new LevelRules { authoredMaxWaitSeconds = 10f });
            var host = new FakeHost();
            runner.Tick(0.1f, host);
            runner.MarkLaunched(runner.Records[0], 1f);
            runner.Tick(2f, host);
            Assert.AreEqual(1, host.begun.Count);
            runner.MarkFinished(runner.Records[0]);
            runner.Tick(2.3f, host);
            Assert.AreEqual(2, host.begun.Count);
        }
    }
}
