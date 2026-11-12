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
            Assert.AreSame(lab.experimentalProfile, motor.feel, "Lab starts on Experimental");
            Assert.IsTrue(lab.ExperimentalActive);
            Assert.IsTrue(motor.feel.jumpForgiveness, "Experimental has jump forgiveness on");
            yield return Tap(keyboard.f9Key);
            Assert.AreSame(lab.baselineProfile, motor.feel, "F9 switches to Baseline");
            Assert.IsFalse(lab.ExperimentalActive);
            Assert.IsFalse(motor.feel.jumpForgiveness, "Baseline has jump forgiveness off");
            yield return Tap(keyboard.f9Key);
            Assert.AreSame(lab.experimentalProfile, motor.feel, "F9 switches back to Experimental");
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
        public IEnumerator Lab_IsAnOpenCourse_NoArena_StartsOnExperimentalAtLaneStart()
        {
            yield return LoadLab();
            Assert.IsNull(GameObject.Find("Arena"), "The lab has no arena");
            Assert.IsNull(Object.FindFirstObjectByType<HazardSpawner>(), "No hazards without an arena");
            // P06: the compact route appends its stations after Station A; lane and ledge keep indices 0 and 1.
            Assert.AreEqual("A_Lane", lab.stations[LaneStation].name, "Station 0 is the lane");
            Assert.AreEqual("A_Ledge", lab.stations[LedgeStation].name, "Station 1 is the ledge");
            Assert.AreEqual(9, lab.stations.Length, "Stations: lane, ledge and the seven route stations B0..B6");
            var lane = lab.stations[LaneStation];
            var p = motor.transform.position;
            Assert.AreEqual(lane.position.x, p.x, 0.05f, "Starts at the lane (x)");
            Assert.AreEqual(lane.position.z, p.z, 0.05f, "Starts at the lane (z)");
            Assert.IsTrue(motor.IsGrounded, "Starts on the floor");
            Assert.IsTrue(lab.ExperimentalActive, "Starts on the Experimental profile");
            // Open space: 10 m straight ahead down the lane is free of walls.
            Press(keyboard.wKey);
            yield return Frames(60);
            Release(keyboard.wKey);
            Assert.Greater(motor.transform.position.z - lane.position.z, 5.5f, "Walked about 6.5 m down the lane without hitting anything");
        }

        [UnityTest]
        public IEnumerator F11_IsHarmlessInTheLab()
        {
            yield return LoadLab();
            var pos = motor.transform.position;
            yield return Tap(keyboard.f11Key);
            Assert.AreEqual(pos.y, motor.transform.position.y, 0.05f, "F11 changes nothing without a hazard spawner");
            Assert.IsTrue(lab.ExperimentalActive, "F11 leaves the profile alone");
        }

        [UnityTest]
        public IEnumerator FallingOffTheCourse_RestartsAtCurrentStation()
        {
            yield return LoadLab();
            motor.Teleport(new Vector3(60f, 0.5f, 0f), 0f); // beyond the floor edge
            yield return Frames(120);
            Assert.GreaterOrEqual(lab.FallResets, 1, "A fall restarts the player");
            var lane = lab.stations[LaneStation];
            Assert.AreEqual(lane.position.x, motor.transform.position.x, 0.5f, "Back at the current station");
            Assert.Greater(motor.transform.position.y, -1f, "On the floor again");
        }

        [UnityTest]
        public IEnumerator ProductionArena_DefaultsToProductionRules_AndIgnoresLabKeys()
        {
            yield return LoadArena();
            var spawner = Object.FindFirstObjectByType<HazardSpawner>();
            Assert.IsNotNull(motor.feel, "Production arena player uses the shipped PlayerMovement profile");
            Assert.AreEqual("PlayerMovement", motor.feel.name, "Production uses the shipped asset, never the lab sandbox profiles");
            var shipped = motor.feel;
            Assert.AreEqual(HazardSpawner.EyeLevelMode.LiveEyeAtActivation, spawner.eyeLevelMode, "Production hazard-height rule");
            Assert.IsNull(Object.FindFirstObjectByType<MovementLabController>(), "No lab controller in the arena");
            yield return Tap(keyboard.f9Key);
            yield return Tap(keyboard.f11Key);
            Assert.AreSame(shipped, motor.feel, "F9 does nothing in the production arena");
            Assert.AreEqual(HazardSpawner.EyeLevelMode.LiveEyeAtActivation, spawner.eyeLevelMode, "F11 does nothing in the production arena");
        }
    }
}
