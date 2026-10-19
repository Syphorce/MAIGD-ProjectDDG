using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests
{
    /// <summary>GDD v1.1 §7.3–7.4 projection invariants: north-up, +Z draws upward, heading from yaw only.</summary>
    public class MapProjectionTests
    {
        static readonly Vector2 Center = new Vector2(150f, 150f);
        const float R = 13f, MapR = 140f;

        static Vector2 P(float x, float z) => WorldToMapProjector.ToMap(new Vector3(x, 1.65f, z), Vector2.zero, R, Center, MapR);

        static void Near(Vector2 expected, Vector2 actual, string what) =>
            Assert.Less(Vector2.Distance(expected, actual), 1e-3f, $"{what}: expected {expected}, got {actual}");

        [Test]
        public void ArenaCenter_IsMapCenter() => Near(Center, P(0f, 0f), "center");

        [Test]
        public void CardinalPoints_LandOnMatchingRingEdges()
        {
            Near(new Vector2(150f, 10f), P(0f, 13f), "+Z (north) at top");
            Near(new Vector2(290f, 150f), P(13f, 0f), "+X (east) at right");
            Near(new Vector2(150f, 290f), P(0f, -13f), "−Z (south) at bottom");
            Near(new Vector2(10f, 150f), P(-13f, 0f), "−X (west) at left");
        }

        [Test]
        public void HeightIsIgnored_AndOriginOffsetApplies()
        {
            Near(P(3f, 4f), WorldToMapProjector.ToMap(new Vector3(3f, 9f, 4f), Vector2.zero, R, Center, MapR), "Y ignored");
            var shifted = WorldToMapProjector.ToMap(new Vector3(5f, 0f, 2f), new Vector2(5f, 2f), R, Center, MapR);
            Near(Center, shifted, "arena origin");
        }

        [Test]
        public void PointOnWall_LiesOnMapRing()
        {
            for (int deg = 0; deg < 360; deg += 15)
            {
                var d = HazardEntryPicker.DirectionFromBearing(deg) * R;
                Assert.AreEqual(MapR, Vector2.Distance(Center, P(d.x, d.z)), 1e-3f, $"bearing {deg}");
            }
        }

        [TestCase(0f, 0f, -1f)]   // facing +Z: tip up
        [TestCase(90f, 1f, 0f)]   // facing +X: tip right
        [TestCase(180f, 0f, 1f)]  // facing −Z: tip down
        [TestCase(270f, -1f, 0f)] // facing −X: tip left
        public void CardinalYaw_PointsTipTheRightWay(float yaw, float x, float y)
        {
            var forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var dir = WorldToMapProjector.HeadingToMapDirection(WorldToMapProjector.HeadingDegrees(forward));
            Near(new Vector2(x, y), dir, $"yaw {yaw}");
        }

        [Test]
        public void Pitch_NeverChangesHeading()
        {
            for (int yaw = 0; yaw < 360; yaw += 30)
            {
                float flat = WorldToMapProjector.HeadingDegrees(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward);
                foreach (float pitch in new[] { -75f, -40f, 20f, 60f, 75f })
                {
                    float h = WorldToMapProjector.HeadingDegrees(Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward);
                    Assert.AreEqual(0f, Mathf.DeltaAngle(flat, h), 1e-3f, $"yaw {yaw} pitch {pitch}");
                }
            }
        }

        [Test]
        public void StraightUpOrDown_DoesNotProduceNaN()
        {
            Assert.AreEqual(0f, WorldToMapProjector.HeadingDegrees(Vector3.up));
            Assert.AreEqual(0f, WorldToMapProjector.HeadingDegrees(Vector3.down));
        }
    }
}
