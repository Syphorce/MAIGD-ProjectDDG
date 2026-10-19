using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests
{
    public class HazardEntryPickerTests
    {
        [Test]
        public void Picks_StayOnRadius_AwayFromPlayer_AndOffMarkerBearings()
        {
            var rng = new System.Random(1234);
            var player = new Vector3(6f, 0f, 9f); // near the north-east wall: many bearings are too close
            int picked = 0;
            for (int i = 0; i < 500; i++)
            {
                if (!HazardEntryPicker.TryPick(rng, 12.3f, player, 3.5f, 5f, 24, out float bearing, out var entry)) continue;
                picked++;
                Assert.AreEqual(12.3f, new Vector2(entry.x, entry.z).magnitude, 1e-3f, "Entry on inner perimeter");
                Assert.GreaterOrEqual(Vector2.Distance(new Vector2(entry.x, entry.z), new Vector2(player.x, player.z)), 3.5f, "Too close to player");
                Assert.IsFalse(HazardEntryPicker.IsNearMarker(bearing, 5f), $"Bearing {bearing} sits on a wall marker");
                Assert.AreEqual(0f, entry.y);
            }
            Assert.Greater(picked, 450, "Picker failed too often");
        }

        [TestCase(0f, true)] [TestCase(4.9f, true)] [TestCase(5.1f, false)] [TestCase(45f, false)]
        [TestCase(86f, true)] [TestCase(180f, true)] [TestCase(274f, true)] [TestCase(359f, true)] [TestCase(300f, false)]
        public void MarkerBearings_AreDetected(float bearing, bool near) =>
            Assert.AreEqual(near, HazardEntryPicker.IsNearMarker(bearing, 5f));

        [Test]
        public void BearingZero_IsNorth_Ninety_IsEast()
        {
            var n = HazardEntryPicker.DirectionFromBearing(0f);
            var e = HazardEntryPicker.DirectionFromBearing(90f);
            Assert.AreEqual(1f, n.z, 1e-5f); Assert.AreEqual(0f, n.x, 1e-5f);
            Assert.AreEqual(1f, e.x, 1e-5f); Assert.AreEqual(0f, e.z, 1e-5f);
        }
    }
}
