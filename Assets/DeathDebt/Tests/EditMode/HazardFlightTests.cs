using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Tests
{
    /// <summary>Steering contracts from GDD v1.1 §5 (proxies for U05–U07) and the eye-level rule §4.3.</summary>
    public class HazardFlightTests
    {
        const float Dt = 1f / 60f;
        static readonly Vector3 Start = new Vector3(0f, 1.65f, 12f);

        static void Run(HazardFlight f, float seconds, System.Func<float, Vector3> playerAt)
        {
            for (float t = 0f; t < seconds; t += Dt) f.Step(Dt, playerAt(t));
        }

        [Test]
        public void Linear_KeepsLaunchVector_WhilePlayerMoves()
        {
            var f = new HazardFlight(HazardSteering.Linear, Start, new Vector3(1f, 0f, -1f), Vector3.zero, 4f, 7f, 120f);
            var dir = f.Direction;
            Run(f, 3f, t => new Vector3(Mathf.Sin(t * 3f) * 8f, 0f, Mathf.Cos(t * 3f) * 8f));
            Assert.Less(Vector3.Angle(dir, f.Direction), 0.001f, "Cube retargeted");
            var travelled = f.Position - Start;
            Assert.Less(Vector3.Angle(new Vector3(1f, 0f, -1f), new Vector3(travelled.x, 0f, travelled.z)), 0.01f, "Cube left its line");
            Assert.AreEqual(4f * 3f, new Vector2(travelled.x, travelled.z).magnitude, 0.1f, "Speed");
        }

        [Test]
        public void TargetSnapshot_CapturesOnce_IgnoresLateMovement()
        {
            var playerAtLaunch = new Vector3(3f, 0f, 0f);
            var f = new HazardFlight(HazardSteering.TargetSnapshot, Start, Vector3.back, playerAtLaunch, 5f, 6f, 120f);
            Assert.IsTrue(f.SnapshotTarget.HasValue);
            Assert.AreEqual(playerAtLaunch.x, f.SnapshotTarget.Value.x, 1e-4f);
            Assert.AreEqual(playerAtLaunch.z, f.SnapshotTarget.Value.z, 1e-4f);
            var dir = f.Direction;
            Run(f, 2f, t => new Vector3(-6f, 0f, -6f)); // player dodges away
            Assert.Less(Vector3.Angle(dir, f.Direction), 0.001f, "Half-Moon kept tracking after commit");
            // Its straight line passes through the snapshot point.
            var toSnap = f.SnapshotTarget.Value - Start;
            Assert.Less(Vector3.Angle(dir, new Vector3(toSnap.x, 0f, toSnap.z)), 0.01f);
        }

        [Test]
        public void BoundedHoming_NeverTurnsFasterThanCap()
        {
            var f = new HazardFlight(HazardSteering.BoundedHoming, Start, Vector3.back, new Vector3(0f, 0f, 20f), 2.8f, 7f, 120f);
            // Player starts behind the Cone, then circle-strafes: worst case for turning.
            var prev = f.Direction;
            float maxPerStep = 0f;
            for (float t = 0f; t < 5f; t += Dt)
            {
                f.Step(Dt, new Vector3(Mathf.Sin(t * 4f) * 6f, 0f, Mathf.Cos(t * 4f) * 6f));
                maxPerStep = Mathf.Max(maxPerStep, Vector3.Angle(prev, f.Direction));
                prev = f.Direction;
            }
            Assert.LessOrEqual(maxPerStep, 120f * Dt + 0.01f, "Turn rate exceeded 120°/s");
        }

        [Test]
        public void BoundedHoming_ActuallyCurvesTowardPlayer()
        {
            var f = new HazardFlight(HazardSteering.BoundedHoming, Start, Vector3.back, new Vector3(0f, 0f, 0f), 2.8f, 7f, 120f);
            Run(f, 1f, _ => new Vector3(8f, 0f, 6f)); // player moved to the side
            var desired = new Vector3(8f, 0f, 6f) - f.Position;
            desired.y = 0f;
            Assert.Less(Vector3.Angle(f.Direction, desired), 30f, "Cone did not steer toward the player");
        }

        [Test]
        public void AllSteering_FreezeFlightHeight_EvenWhenPlayerJumps()
        {
            foreach (HazardSteering s in System.Enum.GetValues(typeof(HazardSteering)))
            {
                var f = new HazardFlight(s, Start, Vector3.back, Vector3.zero, 4f, 7f, 120f);
                Run(f, 2f, t => new Vector3(1f, 0.65f * Mathf.Abs(Mathf.Sin(t * 5f)), 0f));
                Assert.AreEqual(Start.y, f.Position.y, 1e-5f, $"{s} changed height");
                Assert.AreEqual(0f, f.Direction.y, 1e-6f, $"{s} heading left the XZ plane");
            }
        }

        [Test]
        public void AllSteering_ExpireExactlyAtLifetime_AndStop()
        {
            foreach (HazardSteering s in System.Enum.GetValues(typeof(HazardSteering)))
            {
                var f = new HazardFlight(s, Start, Vector3.back, Vector3.zero, 4f, 6f, 120f);
                Run(f, 5.9f, _ => Vector3.zero);
                Assert.IsFalse(f.IsExpired, $"{s} expired early");
                Run(f, 0.2f, _ => Vector3.zero);
                Assert.IsTrue(f.IsExpired, $"{s} did not expire");
                Assert.AreEqual(6f, f.Age, 1e-4f, $"{s} age overshot lifetime");
                var p = f.Position;
                f.Step(1f, Vector3.zero);
                Assert.AreEqual(p, f.Position, $"{s} moved after expiring");
            }
        }

        [Test]
        public void ZeroLengthAim_FallsBackToLaunchDirection()
        {
            var f = new HazardFlight(HazardSteering.TargetSnapshot, Start, Vector3.left, new Vector3(Start.x, 0f, Start.z), 5f, 6f, 120f);
            Assert.Less(Vector3.Angle(Vector3.left, f.Direction), 0.001f);
        }

        [TestCase("Assets/DeathDebt/Settings/Hazards/CubeHazard.asset", HazardKind.Cube, HazardSteering.Linear, 4.0f, 7.0f, 0.9f, 0.55f)]
        [TestCase("Assets/DeathDebt/Settings/Hazards/HalfMoonHazard.asset", HazardKind.HalfMoon, HazardSteering.TargetSnapshot, 5.0f, 6.0f, 1.2f, 0.65f)]
        [TestCase("Assets/DeathDebt/Settings/Hazards/ConeHazard.asset", HazardKind.Cone, HazardSteering.BoundedHoming, 2.8f, 7.0f, 0.9f, 0.7f)]
        public void HazardAssets_MatchGddTable(string path, HazardKind kind, HazardSteering steering,
                                              float speed, float lifetime, float warning, float size)
        {
            var d = AssetDatabase.LoadAssetAtPath<HazardDefinition>(path);
            Assert.IsNotNull(d, $"Missing {path}");
            Assert.AreEqual(kind, d.kind);
            Assert.AreEqual(steering, d.steering);
            Assert.AreEqual(speed, d.speed, 1e-4f);
            Assert.AreEqual(lifetime, d.lifetime, 1e-4f);
            Assert.AreEqual(warning, d.warningTime, 1e-4f);
            Assert.AreEqual(size, d.size, 1e-4f);
            if (steering == HazardSteering.BoundedHoming) Assert.AreEqual(120f, d.maxTurnRateDegrees, 1e-4f);
        }
    }
}
