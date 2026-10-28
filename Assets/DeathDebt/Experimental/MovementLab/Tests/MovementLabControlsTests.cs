using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// The lab's hotkeys, driven through real Keyboard key events: F9 profile, F10 station, F11 hazard-height rule.
    /// Each key is pressed and released on separate frames (fixture events carry the whole device state).
    /// </summary>
    public class MovementLabControlsTests : MovementLabFixture
    {
        IEnumerator Tap(UnityEngine.InputSystem.Controls.KeyControl key)
        {
            Press(key);
            yield return null;
            Release(key);
            yield return null;
        }

        [UnityTest]
        public IEnumerator F9_TogglesBaselineAndExperimentalProfile()
        {
            yield return LoadLab();
            Assert.AreSame(lab.baselineProfile, motor.feel, "Lab starts on Baseline");
            Assert.IsFalse(lab.ExperimentalActive);
            yield return Tap(keyboard.f9Key);
            Assert.AreSame(lab.experimentalProfile, motor.feel, "F9 switches to Experimental");
            Assert.IsTrue(lab.ExperimentalActive);
            Assert.IsTrue(motor.feel.jumpForgiveness, "Experimental has jump forgiveness on");
            yield return Tap(keyboard.f9Key);
            Assert.AreSame(lab.baselineProfile, motor.feel, "F9 switches back to Baseline");
            Assert.IsFalse(motor.feel.jumpForgiveness, "Baseline has jump forgiveness off");
        }

        [UnityTest]
        public IEnumerator F10_CyclesStations_TeleportsAndSetsRestartPoint()
        {
            yield return LoadLab();
            var restart = Object.FindFirstObjectByType<RestartController>();
            Assert.AreEqual(0, lab.StationIndex, "Lab starts at the first station");
            for (int press = 1; press <= lab.stations.Length; press++)
            {
                yield return Tap(keyboard.f10Key);
                yield return Frames(4);
                int expected = press % lab.stations.Length;
                var station = lab.stations[expected];
                Assert.AreEqual(expected, lab.StationIndex, $"Station after {press} press(es)");
                Assert.AreSame(station, restart.spawnPoint, "Restart point follows the station");
                var p = motor.transform.position;
                Assert.AreEqual(station.position.x, p.x, 0.05f, $"At {station.name} (x)");
                Assert.AreEqual(station.position.z, p.z, 0.05f, $"At {station.name} (z)");
                Assert.AreEqual(station.position.y, p.y, 0.05f, $"At {station.name} (y)");
            }
            Assert.AreEqual(0, lab.StationIndex, "Cycle wraps around");
        }

        [UnityTest]
        public IEnumerator F11_TogglesHazardEyeLevelRule_OnLabSpawnerOnly()
        {
            yield return LoadLab();
            var spawner = Object.FindFirstObjectByType<HazardSpawner>();
            Assert.AreEqual(HazardSpawner.EyeLevelMode.LiveEyeAtActivation, spawner.eyeLevelMode, "Lab starts on the production rule");
            yield return Tap(keyboard.f11Key);
            Assert.AreEqual(HazardSpawner.EyeLevelMode.StandingEyeHeight, spawner.eyeLevelMode, "F11 switches to standing eye height");
            yield return Tap(keyboard.f11Key);
            Assert.AreEqual(HazardSpawner.EyeLevelMode.LiveEyeAtActivation, spawner.eyeLevelMode, "F11 switches back to the production rule");
        }

        [UnityTest]
        public IEnumerator ProductionArena_DefaultsToProductionRules_AndIgnoresLabKeys()
        {
            yield return LoadArena();
            var spawner = Object.FindFirstObjectByType<HazardSpawner>();
            Assert.IsNull(motor.feel, "Production arena player has no movement profile");
            Assert.AreEqual(HazardSpawner.EyeLevelMode.LiveEyeAtActivation, spawner.eyeLevelMode, "Production hazard-height rule");
            Assert.IsNull(Object.FindFirstObjectByType<MovementLabController>(), "No lab controller in the arena");
            yield return Tap(keyboard.f9Key);
            yield return Tap(keyboard.f11Key);
            Assert.IsNull(motor.feel, "F9 does nothing in the production arena");
            Assert.AreEqual(HazardSpawner.EyeLevelMode.LiveEyeAtActivation, spawner.eyeLevelMode, "F11 does nothing in the production arena");
        }
    }
}
