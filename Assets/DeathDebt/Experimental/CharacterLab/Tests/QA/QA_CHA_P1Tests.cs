using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Independent QA, P1 verification of D-R3-1 (2026-10-29). Derived from the HCD's requirement as recorded in the Rev 3 QA
    /// report: the feet must not hover above the floor after landing, and must not lift off the floor while walking.
    /// QA_CHA_21 bundles walking hover with the toe-up / toe-dip checks (D-R3-2, D-R3-3), so these tests isolate D-R3-1 and add
    /// landings from a run, which QA_CHA_26 (standing landings) does not cover. Thresholds are QA's, fixed before the first run:
    /// both ankles more than 5 cm above their standing height on at most 10% of walking frames (same as QA_CHA_21); a foot back
    /// within 3 cm of standing height 0.5 s after a landing (same as QA_CHA_26). Heights are sampled after all LateUpdates.
    /// </summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_P1Tests : MovementLabFixture
    {
        PlayerCharacterRig body;
        CharacterLocomotionAnimator Drv => body.Driver;
        Animator Anim => body.Driver.animator;
        QA_CHA_LateHook hook;
        Gamepad pad;
        Transform[] ankles, tips;
        readonly float[] idleAnkle = new float[2], idlePitch = new float[2];

        static void M(string s) => QA_CHA_Util.Metric("p1 " + s);

        static float Surface(Vector3 p)
        {
            float best = float.MaxValue, y = float.NaN;
            foreach (var h in Physics.RaycastAll(p + Vector3.up * 0.6f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider is CharacterController) continue;
                if (h.distance < best) { best = h.distance; y = h.point.y; }
            }
            return y;
        }

        float AnkleH(int i) => ankles[i].position.y - Surface(ankles[i].position);
        float TipH(int i) => tips[i].position.y - Surface(tips[i].position);
        float Pitch(int i)
        {
            var d = tips[i].position - ankles[i].position;
            return Mathf.Asin(Mathf.Clamp(d.y / Mathf.Max(1e-5f, d.magnitude), -1f, 1f)) * Mathf.Rad2Deg;
        }

        class Trace
        {
            public string name;
            public int frames, bothOff, contact;
            public float minLowest = float.PositiveInfinity, tipMin = float.PositiveInfinity;
            public List<float> up = new List<float>();
            public float BothOffShare => frames > 0 ? (float)bothOff / frames : float.NaN;
            public float UpP90 { get { if (up.Count == 0) return float.NaN; var s = up.OrderBy(x => x).ToList(); return s[Mathf.Clamp(Mathf.CeilToInt(0.9f * s.Count) - 1, 0, s.Count - 1)]; } }
        }

        Trace cur;
        float lastLowest, lastHighest;

        void Late()
        {
            float a0 = AnkleH(0) - idleAnkle[0], a1 = AnkleH(1) - idleAnkle[1];
            lastLowest = Mathf.Min(a0, a1); lastHighest = Mathf.Max(a0, a1);
            if (cur == null || float.IsNaN(a0) || float.IsNaN(a1)) return;
            cur.frames++;
            if (a0 > 0.05f && a1 > 0.05f) cur.bothOff++;
            cur.minLowest = Mathf.Min(cur.minLowest, lastLowest);
            for (int i = 0; i < 2; i++)
            {
                if ((i == 0 ? a0 : a1) > 0.02f) continue; // heel not down: not a contact frame (as QA_CHA_21)
                cur.contact++;
                float t = TipH(i);
                if (!float.IsNaN(t)) cur.tipMin = Mathf.Min(cur.tipMin, t);
                cur.up.Add(Pitch(i) - idlePitch[i]);
            }
        }

        static string Line(Trace t) =>
            $"{t.name} frames={t.frames} both_feet_off_share={100f * t.BothOffShare:F0}% min_lowest_ankle_above_standing={QA_CHA_Util.F(t.minLowest)} " +
            $"contact_foot_frames={t.contact} toe_up_p90={t.UpP90:F1}deg tip_min_h={(t.contact > 0 ? QA_CHA_Util.F(t.tipMin) : "n/a")}";

        IEnumerator Load()
        {
            yield return LoadLab();
            body = Object.FindFirstObjectByType<PlayerCharacterRig>();
            Assert.IsNotNull(body, "PlayerCharacterRig missing from MovementLab");
            ankles = new[] { Anim.GetBoneTransform(HumanBodyBones.LeftFoot), Anim.GetBoneTransform(HumanBodyBones.RightFoot) };
            var toes = new[] { Anim.GetBoneTransform(HumanBodyBones.LeftToes), Anim.GetBoneTransform(HumanBodyBones.RightToes) };
            tips = toes.Select(t => t != null && t.childCount > 0 ? t.GetChild(0) : t).ToArray();
            Assert.IsTrue(ankles.All(a => a != null) && tips.All(t => t != null), "foot/toe bones missing");
            hook = new GameObject("QA_P1_LateHook").AddComponent<QA_CHA_LateHook>();
            pad = InputSystem.AddDevice<Gamepad>();
            yield return SettleAt(LaneStation);
            yield return Frames(20);
            var a = new List<float>[] { new List<float>(), new List<float>() };
            var p = new List<float>[] { new List<float>(), new List<float>() };
            for (int f = 0; f < 20; f++) { yield return null; for (int i = 0; i < 2; i++) { a[i].Add(AnkleH(i)); p[i].Add(Pitch(i)); } }
            for (int i = 0; i < 2; i++) { idleAnkle[i] = a[i].Average(); idlePitch[i] = p[i].Average(); }
            M($"idle ankle_h L={QA_CHA_Util.F(idleAnkle[0])} R={QA_CHA_Util.F(idleAnkle[1])}");
            hook.Late = Late;
        }

        IEnumerator Record(Trace t, int frames)
        {
            cur = t;
            for (int f = 0; f < frames; f++) yield return null;
            cur = null;
        }

        /// <summary>Waits for the motor to leave the ground and touch down again; ok[0] = a full airborne phase was seen.</summary>
        IEnumerator Touchdown(bool[] ok, int guard = 240)
        {
            int g = 0; bool left = false;
            while (g++ < guard) { yield return null; if (!motor.IsGrounded) { left = true; break; } }
            while (left && g++ < guard) { yield return null; if (motor.IsGrounded) break; }
            ok[0] = left && motor.IsGrounded;
        }

        IEnumerator Walk(Trace t, Vector2 stick, bool fromFar)
        {
            yield return SettleAt(LaneStation);
            if (fromFar) { motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 14f), 0f); yield return Frames(10); }
            Set(pad.leftStick, stick);
            yield return Frames(30);
            yield return Record(t, 120);
            Set(pad.leftStick, Vector2.zero);
            yield return Frames(30);
        }

        /// <summary>D-R3-1, walking: walking must not leave both feet off the floor (every walking direction, two walk speeds).</summary>
        [UnityTest]
        public IEnumerator QA_CHA_27_DR31_Walking_FeetStayOnFloor_AllDirections()
        {
            yield return Load();
            var fails = new List<string>();
            var walks = new (string n, Vector2 s, bool far)[]
            {
                ("walk_fwd_stick_0.2", new Vector2(0f, 0.2f), false),
                ("walk_fwd_stick_0.3", new Vector2(0f, 0.3f), false),
                ("walk_back_stick_0.3", new Vector2(0f, -0.3f), true),
                ("walk_strafe_right_stick_0.3", new Vector2(0.3f, 0f), false),
                ("walk_diag_fwd_right_stick_0.3", new Vector2(0.21f, 0.21f), false),
            };
            foreach (var w in walks)
            {
                var t = new Trace { name = w.n };
                yield return Walk(t, w.s, w.far);
                M(Line(t));
                if (t.frames < 60) fails.Add($"{t.name}: only {t.frames} frames sampled (scenario did not run as intended)");
                else if (t.BothOffShare > 0.10f) fails.Add($"{t.name}: both feet more than 5 cm off the floor on {100f * t.BothOffShare:F0}% of walking frames (limit 10%)");
            }
            // Control (record only): the clip with the foot IK component disabled.
            Drv.FootLock.enabled = false;
            var c = new Trace { name = "CONTROL_walk_fwd_stick_0.3_footIK_off" };
            yield return Walk(c, new Vector2(0f, 0.3f), false);
            M(Line(c));
            c = new Trace { name = "CONTROL_walk_back_stick_0.3_footIK_off" };
            yield return Walk(c, new Vector2(0f, -0.3f), true);
            M(Line(c));
            Drv.FootLock.enabled = true;
            hook.Late = null;
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        /// <summary>One running jump; keepRunning = hold W through the landing, else release W at touchdown and stand.</summary>
        IEnumerator RunningJump(Trace keepT, bool keepRunning, float[] at30, float[] at240, bool[] ok)
        {
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey); yield return Frames(20);
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            yield return Touchdown(ok);
            if (keepRunning)
            {
                yield return Record(keepT, 30);
                Release(keyboard.wKey); yield return Frames(30);
            }
            else
            {
                Release(keyboard.wKey);
                for (int f = 1; f <= 240; f++)
                {
                    yield return null;
                    if (f == 30) at30[0] = lastLowest;
                    if (f == 240) at240[0] = lastHighest;
                }
            }
        }

        /// <summary>D-R3-1, landing from a run (QA_CHA_26 covers standing landings only).</summary>
        [UnityTest]
        public IEnumerator QA_CHA_28_DR31_LandingFromRun_FeetComeBackToFloor()
        {
            yield return Load();
            var fails = new List<string>();
            var ok = new bool[1]; var at30 = new float[1]; var at240 = new float[1];
            var res = new Dictionary<string, Trace>();
            foreach (bool ikOn in new[] { true, false })
            {
                Drv.FootLock.enabled = ikOn;
                string sfx = ikOn ? "" : "_CONTROL_footIK_off";

                // A: keep running through the landing; a foot must reach the floor within 0.5 s of touchdown.
                var t = new Trace { name = "land_running_jump_keep_running" + sfx };
                yield return RunningJump(t, true, at30, at240, ok);
                M(Line(t) + $" airborne_seen={ok[0]}");
                res[t.name] = t;
                if (ikOn)
                {
                    if (!ok[0] || t.frames < 20) fails.Add($"{t.name}: scenario did not run as intended (airborne={ok[0]}, frames={t.frames})");
                    else if (t.minLowest > 0.03f) fails.Add($"{t.name}: no foot came within 3 cm of its standing height in the 0.5 s after touchdown (lowest {t.minLowest:F3} m)");
                }

                // B: stop at touchdown; the feet must be back down 0.5 s after landing (lowest foot) and 4 s after (both feet).
                yield return RunningJump(null, false, at30, at240, ok);
                M($"land_running_jump_then_stop{sfx} airborne_seen={ok[0]} lowest_ankle_above_standing_at_0.5s={QA_CHA_Util.F(at30[0])} highest_ankle_above_standing_at_4s={QA_CHA_Util.F(at240[0])}");
                if (ikOn)
                {
                    if (!ok[0]) fails.Add("land_running_jump_then_stop: no airborne phase seen");
                    if (at30[0] > 0.03f) fails.Add($"land_running_jump_then_stop: lowest foot still {at30[0]:F3} m above its standing height 0.5 s after landing (limit 0.03 m)");
                    if (at240[0] > 0.03f) fails.Add($"land_running_jump_then_stop: a foot still {at240[0]:F3} m above its standing height 4 s after landing (limit 0.03 m)");
                }
            }
            Drv.FootLock.enabled = true;
            hook.Late = null;
            // The foot IK must not lift the feet beyond what the clip itself does: both-off share at most 10 points over the control.
            var on = res["land_running_jump_keep_running"]; var off = res["land_running_jump_keep_running_CONTROL_footIK_off"];
            if (on.BothOffShare > off.BothOffShare + 0.10f)
                fails.Add($"land_running_jump_keep_running: both feet off on {100f * on.BothOffShare:F0}% of frames vs {100f * off.BothOffShare:F0}% with foot IK off (limit +10 points)");
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        /// <summary>
        /// Record only (no assertion beyond the scenario running): IK on vs IK off for the residual QA_CHA_21 items Engineering
        /// attributes to the clip or the scenario — toe-tip dip on landings, walking and stairs; stairs_up_run contact frames; toe-up.
        /// </summary>
        [UnityTest]
        public IEnumerator QA_CHA_29_Control_RecordOnly_ResidualFeetItems_FootIKOnVsOff()
        {
            yield return Load();
            var ok = new bool[1]; var dummy = new float[1];
            foreach (bool ikOn in new[] { true, false })
            {
                Drv.FootLock.enabled = ikOn;
                string sfx = ikOn ? "_footIK_on" : "_footIK_off";

                var t = new Trace { name = "run_forward_keyboard" + sfx };
                yield return SettleAt(LaneStation);
                Press(keyboard.wKey); yield return Frames(20); yield return Record(t, 90); Release(keyboard.wKey); yield return Frames(30);
                M(Line(t));

                t = new Trace { name = "walk_fwd_stick_0.3" + sfx };
                yield return Walk(t, new Vector2(0f, 0.3f), false);
                M(Line(t));

                t = new Trace { name = "land_running_jump_keep_running" + sfx };
                yield return RunningJump(t, true, dummy, dummy, ok);
                M(Line(t) + $" airborne_seen={ok[0]}");

                t = new Trace { name = "land_ledge_walkoff_1m_keep_running" + sfx };
                yield return SettleAt(LedgeStation);
                Press(keyboard.wKey); yield return Touchdown(ok); yield return Record(t, 25); Release(keyboard.wKey); yield return Frames(30);
                M(Line(t) + $" airborne_seen={ok[0]}");

                t = new Trace { name = "stairs_up_run" + sfx };
                motor.Teleport(new Vector3(44f, 0f, -20f), 0f); yield return Frames(10);
                Press(keyboard.wKey); yield return Record(t, 60); Release(keyboard.wKey); yield return Frames(20);
                M(Line(t));

                t = new Trace { name = "stairs_down_run" + sfx };
                motor.Teleport(new Vector3(44f, 1f, -10f), 180f); yield return Frames(10);
                Press(keyboard.wKey); yield return Record(t, 60); Release(keyboard.wKey); yield return Frames(20);
                M(Line(t));

                // Walking over objects (Rev 3 report counted stairs walking as D-R3-1 evidence: 52% up / 39% down both-off).
                t = new Trace { name = "stairs_up_walk_stick_0.25" + sfx };
                motor.Teleport(new Vector3(44f, 0f, -20f), 0f); yield return Frames(10);
                Set(pad.leftStick, new Vector2(0f, 0.25f)); yield return Record(t, 300); Set(pad.leftStick, Vector2.zero); yield return Frames(20);
                M(Line(t));

                t = new Trace { name = "stairs_down_walk_stick_0.25" + sfx };
                motor.Teleport(new Vector3(44f, 1f, -10f), 180f); yield return Frames(10);
                Set(pad.leftStick, new Vector2(0f, 0.25f)); yield return Record(t, 300); Set(pad.leftStick, Vector2.zero); yield return Frames(20);
                M(Line(t));
            }
            Drv.FootLock.enabled = true;
            hook.Late = null;
            Assert.Pass("record-only control; see METRIC QA p1 lines");
        }
    }
}
