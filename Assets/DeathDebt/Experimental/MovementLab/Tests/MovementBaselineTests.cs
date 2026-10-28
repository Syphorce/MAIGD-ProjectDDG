using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Phase 0: the current (production) movement, measured and pinned. The golden traces were recorded with the
    /// unmodified motor at 28f442b; any later motor change must reproduce them exactly when no experimental
    /// profile is assigned. METRIC lines feed the baseline-vs-experimental comparison.
    /// </summary>
    public class MovementBaselineTests : MovementLabFixture
    {
        [UnityTest]
        public IEnumerator Golden_ProductionArena_ScriptedSequence()
        {
            yield return LoadArena();
            var rows = new List<string>();
            yield return RecordSequence(rows);
            CompareWithGolden("arena", rows);
        }

        [UnityTest]
        public IEnumerator Golden_LabLedge_ScriptedSequence()
        {
            yield return LoadLab();
            ForceBaseline();
            yield return SettleAt(LedgeStation);
            var rows = new List<string>();
            yield return RecordSequence(rows);
            CompareWithGolden("lab_ledge", rows);
        }

        [UnityTest]
        public IEnumerator Baseline_Fundamentals_InstantSpeedAndJumpShape()
        {
            yield return LoadLab();
            ForceBaseline();
            yield return SettleAt(LaneStation);
            float target = motor.EffectiveMoveSpeed;

            Press(keyboard.wKey);
            Vector3 last = motor.transform.position;
            int toNinety = -1;
            for (int f = 1; f <= 30; f++)
            {
                yield return null;
                var p = motor.transform.position;
                float speed = new Vector2(p.x - last.x, p.z - last.z).magnitude / Dt;
                last = p;
                if (toNinety < 0 && speed >= 0.9f * target) toNinety = f;
            }
            Release(keyboard.wKey);
            int toTen = -1;
            for (int f = 1; f <= 30; f++)
            {
                yield return null;
                var p = motor.transform.position;
                float speed = new Vector2(p.x - last.x, p.z - last.z).magnitude / Dt;
                last = p;
                if (toTen < 0 && speed <= 0.1f * target) toTen = f;
            }

            yield return SettleAt(LaneStation);
            float floor = Y, apex = floor;
            Press(keyboard.spaceKey);
            int lift = -1;
            for (int f = 1; f <= 5 && lift < 0; f++) { yield return null; if (Y > floor + 0.001f) lift = f; }
            Release(keyboard.spaceKey);
            var air = new int[1];
            for (int f = 0; f < 60; f++) { yield return null; apex = Mathf.Max(apex, Y); }
            yield return MeasureAirborneFrames(air);

            Metric($"baseline accel_frames_to_90pct={toNinety} ({S(toNinety * Dt)} s) stop_frames_to_10pct={toTen} ({S(toTen * Dt)} s) move_speed={target:F2}");
            Metric($"baseline jump press_to_lift_frames={lift} apex_m={apex - floor:F3} airborne_frames={air[0]} ({S(air[0] * Dt)} s)");
            Assert.AreEqual(1, toNinety, "Production movement reaches full speed on the first frame");
            Assert.AreEqual(1, toTen, "Production movement stops on the first frame");
            Assert.AreEqual(1, lift, "Jump lifts on the frame the press is seen");
            Assert.AreEqual(motor.tuning.jumpHeight, apex - floor, 0.06f, "Jump apex");
        }

        [UnityTest]
        public IEnumerator Baseline_NoCoyoteTime_LatePressAfterLedgeIsIgnored()
        {
            yield return LoadLab();
            ForceBaseline();
            var r = new bool[1];
            var results = new System.Text.StringBuilder();
            for (int k = 1; k <= 8; k++)
            {
                yield return LatePressTrial(k, r);
                results.Append(r[0] ? '1' : '0');
                Assert.IsFalse(r[0], $"Production movement jumped {k} frame(s) after leaving the ledge");
            }
            Metric($"baseline late_press_after_ledge frames1..8={results} coyote_window_s=0.000");
        }

        [UnityTest]
        public IEnumerator Baseline_NoJumpBuffer_EarlyPressBeforeLandingIsIgnored()
        {
            yield return LoadLab();
            ForceBaseline();
            var air = new int[1];
            yield return MeasureAirborneFrames(air);
            var r = new bool[1];
            var results = new System.Text.StringBuilder();
            for (int m = 1; m <= 10; m++)
            {
                yield return EarlyPressTrial(air[0], m, r);
                results.Append(r[0] ? '1' : '0');
                Assert.IsFalse(r[0], $"Production movement jumped on landing from a press {m} frame(s) early");
            }
            Metric($"baseline early_press_before_landing frames1..10={results} buffer_window_s=0.000 airborne_frames={air[0]}");
        }
    }
}
