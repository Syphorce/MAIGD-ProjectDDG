using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>Runs a callback after every other LateUpdate (presenter 200, camera rig), so samples see the final pose of the frame.</summary>
    [DefaultExecutionOrder(10000)]
    public class QA_CHA_LateHook : MonoBehaviour
    {
        public System.Action Late;
        void LateUpdate() => Late?.Invoke();
    }

    /// <summary>
    /// Independent QA, Rev 3 (2026-10-29). Derived from the HCD's words:
    /// feet: "their feet angle up into the air ... The toes should remain on the surface during the step" and "The foot is still
    /// pointed up when the player lands from a jump or walks over an object";
    /// arms: "first person with the arms in view so that the player can clearly tell that they are moving forward" and
    /// "Arms should show only while moving"; Rev 2 decisions D-V1, D-V2, D-V4.
    /// Thresholds are QA's, fixed before the first run and stated in each assertion.
    /// </summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_Rev3LabTests : MovementLabFixture
    {
        PlayerCharacterRig body;
        CharacterLocomotionAnimator Drv => body.Driver;
        Animator Anim => body.Driver.animator;
        Camera Cam => rig.Camera;
        QA_CHA_LateHook hook;
        Gamepad pad;

        IEnumerator Load()
        {
            yield return LoadLab();
            body = Object.FindFirstObjectByType<PlayerCharacterRig>();
            Assert.IsNotNull(body, "PlayerCharacterRig missing from MovementLab");
            hook = new GameObject("QA_LateHook").AddComponent<QA_CHA_LateHook>();
            yield return SettleAt(LaneStation);
            yield return Frames(20);
        }

        static void M(string s) => QA_CHA_Util.Metric("rev3 " + s);

        // ------------------------------------------------------------------ feet

        /// <summary>Nearest surface below <paramref name="p"/>, ignoring the player's own CharacterController and triggers.</summary>
        static float Surface(Vector3 p)
        {
            var hits = Physics.RaycastAll(p + Vector3.up * 0.6f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue, y = float.NaN;
            foreach (var h in hits)
            {
                if (h.collider is CharacterController) continue;
                if (h.distance < best) { best = h.distance; y = h.point.y; }
            }
            return y;
        }

        struct FootSample { public float ankleH, tipH, pitch; }

        Transform[] ankles, tips;

        void BindFeet()
        {
            ankles = new[] { Anim.GetBoneTransform(HumanBodyBones.LeftFoot), Anim.GetBoneTransform(HumanBodyBones.RightFoot) };
            var toes = new[] { Anim.GetBoneTransform(HumanBodyBones.LeftToes), Anim.GetBoneTransform(HumanBodyBones.RightToes) };
            // Toe tip = the end bone under the toe joint (LeftToe_End); fall back to the toe joint.
            tips = toes.Select(t => t != null && t.childCount > 0 ? t.GetChild(0) : t).ToArray();
            Assert.IsTrue(ankles.All(a => a != null) && tips.All(t => t != null), "foot/toe bones missing");
        }

        FootSample Sample(int i)
        {
            var a = ankles[i].position; var t = tips[i].position;
            var d = t - a;
            return new FootSample
            {
                ankleH = a.y - Surface(a),
                tipH = t.y - Surface(t),
                pitch = Mathf.Asin(Mathf.Clamp(d.y / Mathf.Max(1e-5f, d.magnitude), -1f, 1f)) * Mathf.Rad2Deg, // + = tip above ankle
            };
        }

        static float Pct(List<float> v, float p)
        {
            if (v.Count == 0) return float.NaN;
            var s = v.OrderBy(x => x).ToList();
            return s[Mathf.Clamp(Mathf.CeilToInt(p * s.Count) - 1, 0, s.Count - 1)];
        }

        class FootRun
        {
            public string name; public bool tipCheck = true;
            public List<float> up = new List<float>(), tipRise = new List<float>(), tipH = new List<float>(), looseUp = new List<float>();
            public int frames, contact, looseContact, streak, bestStreak, bothAir; public float speed;
            public List<string> trace;
        }

        float[] idlePitch = new float[2], idleTip = new float[2], idleAnkle = new float[2];
        bool recording;
        FootRun current;

        void RecordFeet()
        {
            if (!recording || current == null) return;
            current.frames++;
            if (Sample(0).ankleH > idleAnkle[0] + 0.05f && Sample(1).ankleH > idleAnkle[1] + 0.05f) current.bothAir++;
            bool anyUp = false;
            for (int i = 0; i < 2; i++) { var q = Sample(i); if (q.ankleH <= idleAnkle[i] + 0.02f && q.pitch - idlePitch[i] > 15f) anyUp = true; }
            current.streak = anyUp ? current.streak + 1 : 0;
            current.bestStreak = Mathf.Max(current.bestStreak, current.streak);
            if (current.trace != null)
            {
                var a = Sample(0); var b = Sample(1);
                current.trace.Add($"f{current.frames} {Drv.StateName} L(ankle={a.ankleH:F3} tip={a.tipH:F3} up={a.pitch - idlePitch[0]:F0}) R(ankle={b.ankleH:F3} tip={b.tipH:F3} up={b.pitch - idlePitch[1]:F0}) body_dy={Drv.transform.position.y - motor.transform.position.y:F3} locked={Drv.FootLock.LockedFeet}");
            }
            for (int i = 0; i < 2; i++)
            {
                var s = Sample(i);
                if (float.IsNaN(s.ankleH) || float.IsNaN(s.tipH)) continue;
                if (s.ankleH <= idleAnkle[i] + 0.05f) { current.looseContact++; current.looseUp.Add(s.pitch - idlePitch[i]); }
                if (s.ankleH > idleAnkle[i] + 0.02f) continue; // heel not down (ankle more than 2 cm above its standing height): not a contact frame
                current.contact++;
                current.up.Add(s.pitch - idlePitch[i]);        // toe-up angle versus the standing foot (degrees)
                current.tipRise.Add(s.tipH - idleTip[i]);       // toe tip above where it sits when standing (m)
                current.tipH.Add(s.tipH);
            }
        }

        IEnumerator Run(FootRun r, int warm, int rec, System.Func<int, bool> recordIf = null)
        {
            current = r;
            yield return Frames(warm);
            var p0 = motor.transform.position;
            for (int f = 0; f < rec; f++)
            {
                yield return null;
                recording = recordIf == null || recordIf(f);
            }
            var dp = motor.transform.position - p0; dp.y = 0f;
            r.speed = dp.magnitude / (rec * Dt);
            recording = false;
            current = null;
        }

        /// <summary>Records the frames after touchdown: waits to leave the ground, then records <paramref name="after"/> frames from landing.</summary>
        IEnumerator Landing(FootRun r, int after, int guard = 240)
        {
            current = r;
            bool left = false; int g = 0;
            while (g++ < guard) { yield return null; if (!motor.IsGrounded) { left = true; break; } }
            while (left && g++ < guard) { yield return null; if (motor.IsGrounded) break; }
            for (int f = 0; f < after; f++) { recording = true; yield return null; }
            recording = false;
            current = null;
            r.speed = left ? 1f : 0f; // 1 = airborne phase seen
        }

        [UnityTest]
        public IEnumerator QA_CHA_21_Feet_ToesStayOnSurface_Moving_Landing_StairsAndLedges()
        {
            yield return Load();
            BindFeet();
            pad = InputSystem.AddDevice<Gamepad>();
            hook.Late = RecordFeet;

            // Standing baseline (the foot as it rests flat on the floor).
            var acc = new List<FootSample>[] { new List<FootSample>(), new List<FootSample>() };
            for (int f = 0; f < 20; f++) { yield return null; for (int i = 0; i < 2; i++) acc[i].Add(Sample(i)); }
            for (int i = 0; i < 2; i++)
            {
                idlePitch[i] = acc[i].Average(s => s.pitch);
                idleTip[i] = acc[i].Average(s => s.tipH);
                idleAnkle[i] = acc[i].Average(s => s.ankleH);
                M($"feet idle foot{i} ankle_h={QA_CHA_Util.F(idleAnkle[i])} tip_h={QA_CHA_Util.F(idleTip[i])} ankle_to_tip_pitch={idlePitch[i]:F1}deg");
            }

            var runs = new List<FootRun>();
            FootRun R(string n, bool tip = true, bool trace = false) { var r = new FootRun { name = n, tipCheck = tip, trace = trace ? new List<string>() : null }; runs.Add(r); return r; }

            // Flat ground, every gait the player can produce.
            Press(keyboard.wKey); yield return Run(R("run_forward_keyboard"), 20, 90); Release(keyboard.wKey); yield return Frames(30);
            yield return SettleAt(LaneStation);
            Set(pad.leftStick, new Vector2(0f, 0.3f)); yield return Run(R("walk_stick_0.3"), 30, 120); Set(pad.leftStick, Vector2.zero); yield return Frames(30);
            yield return SettleAt(LaneStation);
            Set(pad.leftStick, new Vector2(0f, 0.6f)); yield return Run(R("jog_stick_0.6"), 30, 90); Set(pad.leftStick, Vector2.zero); yield return Frames(30);
            motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 14f), 0f); yield return Frames(10);
            Press(keyboard.sKey); yield return Run(R("backpedal_keyboard"), 20, 60); Release(keyboard.sKey); yield return Frames(30);
            yield return SettleAt(LaneStation);
            Press(keyboard.dKey); yield return Run(R("strafe_right_keyboard"), 20, 60); Release(keyboard.dKey); yield return Frames(30);

            // Landings.
            yield return SettleAt(LaneStation);
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            yield return Landing(R("land_standing_jump", trace: true), 30);
            yield return Frames(20);
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey); yield return Frames(20);
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            yield return Landing(R("land_running_jump_keep_running", trace: true), 30);
            Release(keyboard.wKey); yield return Frames(30);
            yield return SettleAt(LaneStation);
            motor.Teleport(motor.transform.position + Vector3.up * 2.5f, motor.Yaw);
            yield return Landing(R("land_2.5m_drop", trace: true), 40);
            yield return Frames(20);
            yield return SettleAt(LedgeStation);
            Press(keyboard.wKey);
            yield return Landing(R("land_ledge_walkoff_1m_keep_running"), 25);
            Release(keyboard.wKey); yield return Frames(30);

            // Walking over objects: the 0.25 m stair risers, up and down, at run and walk speed.
            motor.Teleport(new Vector3(44f, 0f, -20f), 0f); yield return Frames(10);
            Press(keyboard.wKey); yield return Run(R("stairs_up_run", tip: false), 0, 60); Release(keyboard.wKey); yield return Frames(20);
            motor.Teleport(new Vector3(44f, 1f, -10f), 180f); yield return Frames(10);
            Press(keyboard.wKey); yield return Run(R("stairs_down_run", tip: false), 0, 60); Release(keyboard.wKey); yield return Frames(20);
            motor.Teleport(new Vector3(44f, 0f, -20f), 0f); yield return Frames(10);
            Set(pad.leftStick, new Vector2(0f, 0.25f)); yield return Run(R("stairs_up_walk_stick_0.25", tip: false), 0, 300); Set(pad.leftStick, Vector2.zero); yield return Frames(20);
            motor.Teleport(new Vector3(44f, 1f, -10f), 180f); yield return Frames(10);
            Set(pad.leftStick, new Vector2(0f, 0.25f)); yield return Run(R("stairs_down_walk_stick_0.25", tip: false), 0, 300); Set(pad.leftStick, Vector2.zero); yield return Frames(20);
            // Control (record only): the same run with the foot IK component disabled, i.e. the clip's own foot angle.
            yield return SettleAt(LaneStation);
            Drv.FootLock.enabled = false;
            Press(keyboard.wKey); yield return Run(R("CONTROL_run_forward_footIK_off"), 20, 90); Release(keyboard.wKey); yield return Frames(30);
            yield return SettleAt(LaneStation);
            Set(pad.leftStick, new Vector2(0f, 0.3f)); yield return Run(R("CONTROL_walk_stick_0.3_footIK_off"), 30, 120); Set(pad.leftStick, Vector2.zero); yield return Frames(30);
            Drv.FootLock.enabled = true;
            hook.Late = null;

            var fails = new List<string>();
            foreach (var r in runs.Where(x => x.trace != null))
                foreach (var line in r.trace) M($"feettrace {r.name} {line}");
            foreach (var r in runs)
            {
                float upP50 = Pct(r.up, 0.5f), upP90 = Pct(r.up, 0.9f), upMax = r.up.Count > 0 ? r.up.Max() : float.NaN;
                float riseP90 = Pct(r.tipRise, 0.9f), tipMin = r.tipH.Count > 0 ? r.tipH.Min() : float.NaN;
                float over15 = r.up.Count > 0 ? r.up.Count(x => x > 15f) / (float)r.up.Count : float.NaN;
                M($"feet {r.name} frames={r.frames} contact_foot_frames={r.contact} speed_or_airborne={r.speed:F2} toe_up_deg p50={upP50:F1} p90={upP90:F1} max={upMax:F1} share_over_15deg={over15 * 100f:F0}% longest_toe_up_streak_frames={r.bestStreak} both_feet_off_floor_share={(r.frames > 0 ? 100f * r.bothAir / r.frames : 0):F0}% loose(ankle<=+5cm)_frames={r.looseContact} loose_up_p90={Pct(r.looseUp, 0.9f):F1} tip_rise_p90={QA_CHA_Util.F(riseP90)} tip_min_h={QA_CHA_Util.F(tipMin)}");
                if (r.name.StartsWith("CONTROL")) continue;
                if (r.contact < 8) { fails.Add($"{r.name}: only {r.contact} contact frames (scenario did not run as intended)"); continue; }
                if (upP90 > 15f) fails.Add($"{r.name}: foot pitched toe-up {upP90:F1}° (p90) on the surface vs standing (limit 15°)");
                if (r.tipCheck && riseP90 > 0.04f) fails.Add($"{r.name}: toe tip {riseP90:F3} m above its standing height on the surface (p90, limit 0.04 m)");
                if (r.name.StartsWith("walk") && r.bothAir > 0.1f * r.frames) fails.Add($"{r.name}: both feet off the floor on {100f * r.bothAir / r.frames:F0}% of frames while walking (limit 10%)");
                if (tipMin < -0.03f) fails.Add($"{r.name}: toe tip {tipMin:F3} m inside the surface (limit -0.03 m)");
            }
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        /// <summary>After a landing the feet must come back down onto the floor (HCD: "still pointed up when the player lands").</summary>
        [UnityTest]
        public IEnumerator QA_CHA_26_Feet_BackOnFloor_AfterLanding_StandingStill()
        {
            yield return Load();
            BindFeet();
            float idle = (Sample(0).ankleH + Sample(1).ankleH) * 0.5f;
            var fails = new List<string>();
            int[] marks = { 5, 10, 20, 30, 60, 120, 240 };
            IEnumerator Watch(string name)
            {
                int g = 0;
                while (g++ < 60 && motor.IsGrounded) yield return null;
                while (g++ < 240 && !motor.IsGrounded) yield return null;
                var line = new List<string>();
                float at30 = 0f;
                for (int f = 1; f <= 240; f++)
                {
                    yield return null;
                    if (System.Array.IndexOf(marks, f) >= 0)
                    {
                        float h = Mathf.Max(Sample(0).ankleH, Sample(1).ankleH) - idle;
                        if (f == 30) at30 = h;
                        line.Add($"f{f}:{h:F3}({Drv.StateName})");
                    }
                }
                float end = Mathf.Max(Sample(0).ankleH, Sample(1).ankleH) - idle;
                M($"landing {name} highest_ankle_above_standing_height_after_touchdown {string.Join(" ", line)}");
                if (at30 > 0.03f) fails.Add($"{name}: feet still {at30:F2} m above their standing height 0.5 s after landing (limit 0.03 m)");
                if (end > 0.03f) fails.Add($"{name}: feet still {end:F2} m above the floor 4 s after landing");
            }
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            yield return Watch("standing_jump");
            motor.Teleport(motor.transform.position + Vector3.up * 2.5f, motor.Yaw);
            yield return Watch("drop_2.5m");
            yield return SettleAt(LedgeStation);
            Press(keyboard.wKey);
            int k = 0; while (k++ < 120 && motor.IsGrounded) yield return null;
            yield return Frames(8); // carry clear of the edge (released at the edge, the capsule can rest on it with the feet over the drop)
            Release(keyboard.wKey);
            yield return Watch("ledge_walkoff_1m");
            // Control (record only): same standing jump with the foot IK component disabled.
            yield return SettleAt(LaneStation); yield return Frames(30);
            Drv.FootLock.enabled = false;
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            var keep = fails.Count;
            yield return Watch("CONTROL_standing_jump_footIK_off");
            fails.RemoveRange(keep, fails.Count - keep);
            Drv.FootLock.enabled = true;
            yield return SettleAt(LaneStation); yield return Frames(30);
            // Does walking away clear it?
            Press(keyboard.wKey); yield return Frames(30); Release(keyboard.wKey); yield return Frames(30);
            float after = Mathf.Max(Sample(0).ankleH, Sample(1).ankleH) - idle;
            M($"landing after_walking_0.5s_then_stop ankle_above_standing={after:F3}");
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        // ------------------------------------------------------------------ first-person arms, D-V1, D-V2

        IEnumerable<SkinnedMeshRenderer> ArmRenderers() =>
            Drv.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.name.EndsWith("_FirstPersonArms"));

        IEnumerable<SkinnedMeshRenderer> ViewBodyRenderers() =>
            Drv.GetComponentsInChildren<SkinnedMeshRenderer>(false).Where(r => !r.name.EndsWith("_FirstPersonArms") && !r.forceRenderingOff
                && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly && r.sharedMesh != null);

        struct View { public int inView, centre, nearCut, upper; public float minX, maxX, minY, maxY; }

        View Project(IEnumerable<SkinnedMeshRenderer> rs, UnityEngine.Mesh scratch, float upperAbove = float.MaxValue)
        {
            var v = new View { minX = 9, minY = 9, maxX = -9, maxY = -9 };
            var proxy = body.Presenter.HeadProxy;
            foreach (var r in rs)
            {
                if (!r.gameObject.activeInHierarchy || r.sharedMesh == null) continue;
                var seen = new HashSet<Vector3Int>();
                var used = Used(r.sharedMesh);
                var baked = QA_CHA_Util.Baked(r, scratch);
                for (int vi = 0; vi < baked.Length; vi++)
                {
                    if (!used[vi]) continue; // a vertex no triangle uses is never drawn
                    var w = baked[vi];
                    var vp = Cam.WorldToViewportPoint(w);
                    if (!(vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f && vp.z > 0f)) continue;
                    if (vp.z < Cam.nearClipPlane) { v.nearCut++; continue; }
                    // Collapsed vertices (all on the hidden proxy) draw nothing: count each position once.
                    if (!seen.Add(Vector3Int.RoundToInt(w * 1000f))) continue;
                    v.inView++;
                    if (vp.x > 0.3f && vp.x < 0.7f && vp.y > 0.3f && vp.y < 0.7f) v.centre++;
                    if (w.y > upperAbove && (proxy == null || (w - proxy.position).sqrMagnitude > 0.0004f)) v.upper++;
                    v.minX = Mathf.Min(v.minX, vp.x); v.maxX = Mathf.Max(v.maxX, vp.x); v.minY = Mathf.Min(v.minY, vp.y); v.maxY = Mathf.Max(v.maxY, vp.y);
                }
            }
            return v;
        }

        static readonly Dictionary<UnityEngine.Mesh, bool[]> usedCache = new Dictionary<UnityEngine.Mesh, bool[]>();
        static bool[] Used(UnityEngine.Mesh m)
        {
            if (usedCache.TryGetValue(m, out var u)) return u;
            u = new bool[m.vertexCount];
            foreach (var i in m.triangles) u[i] = true;
            usedCache[m] = u;
            return u;
        }

        static string S(View v) => $"in_view={v.inView} centre={v.centre} near_cut={v.nearCut} upper={v.upper} vp_x=[{v.minX:F2},{v.maxX:F2}] vp_y=[{v.minY:F2},{v.maxY:F2}]";

        [UnityTest]
        public IEnumerator QA_CHA_22_FirstPersonArms_ShowOnlyWhileMovingForward_NoObstruction_ShadowsUnaffected()
        {
            yield return Load();
            var mesh = new UnityEngine.Mesh();
            var fails = new List<string>();
            var arms = ArmRenderers().ToList();
            M($"arms renderers={arms.Count} presenter_count={body.Presenter.ArmRendererCount} hideFrom={body.firstPersonHideFrom} firstPersonArms={body.firstPersonArms}");
            if (arms.Count == 0) fails.Add("no first-person arm renderer built");

            // Collect per-frame arm stats in LateUpdate (final pose and camera).
            var log = new List<(float blend, bool active, View v)>();
            bool rec = false;
            hook.Late = () =>
            {
                if (!rec) return;
                bool active = ArmRenderers().Any(r => r.gameObject.activeInHierarchy);
                log.Add((body.Presenter.ArmBlend, active, Project(ArmRenderers(), mesh)));
            };
            IEnumerator Phase(int frames) { log.Clear(); rec = true; yield return Frames(frames); rec = false; }
            string Sum(string name)
            {
                int vis = log.Count(l => l.v.inView > 0);
                string s = $"{name} frames={log.Count} visible_frames={vis} ({(log.Count > 0 ? 100f * vis / log.Count : 0):F0}%) max_blend={(log.Count > 0 ? log.Max(l => l.blend) : 0):F2} " +
                           $"centre_frames={log.Count(l => l.v.centre > 0)} max_centre={(log.Count > 0 ? log.Max(l => l.v.centre) : 0)} near_cut_total={log.Sum(l => l.v.nearCut)} " +
                           $"vp_x=[{(vis > 0 ? log.Where(l => l.v.inView > 0).Min(l => l.v.minX) : 0):F2},{(vis > 0 ? log.Where(l => l.v.inView > 0).Max(l => l.v.maxX) : 0):F2}] " +
                           $"vp_y=[{(vis > 0 ? log.Where(l => l.v.inView > 0).Min(l => l.v.minY) : 0):F2},{(vis > 0 ? log.Where(l => l.v.inView > 0).Max(l => l.v.maxY) : 0):F2}]";
                M("arms " + s);
                return s;
            }
            float VisShare() => log.Count == 0 ? 0f : log.Count(l => l.v.inView > 0) / (float)log.Count;

            // Shadow copies before any movement (third-person/shadow body must not be altered by the arms).
            int shadows0 = body.Presenter.ShadowCopyCount;

            // 1 Idle: hidden.
            rig.AddPitch(-rig.Pitch);
            yield return Phase(30); Sum("idle_level");
            if (log.Any(l => l.blend > 0.001f || l.active || l.v.inView > 0)) fails.Add("idle: arms shown while standing still");

            // 2 Run forward, level: shown on most frames, never in the centre, no near-plane clipping.
            Press(keyboard.wKey); yield return Frames(15);
            yield return Phase(90); Sum("run_forward_level");
            if (VisShare() < 0.8f) fails.Add($"run forward: arms in view on only {VisShare() * 100f:F0}% of frames (limit ≥80%)");
            if (log.Any(l => l.v.centre > 0)) fails.Add($"run forward level: arm vertices in the view centre on {log.Count(l => l.v.centre > 0)} frames (limit 0)");
            if (log.Sum(l => l.v.nearCut) > 0) fails.Add("run forward level: arm vertices inside the near plane");
            rig.AddPitch(-rig.Pitch - 45f);
            yield return Phase(60); Sum("run_forward_down45");
            if (log.Sum(l => l.v.nearCut) > 0) fails.Add("run forward down 45: arm vertices inside the near plane");
            rig.AddPitch(-rig.Pitch + 20f);
            yield return Phase(60); Sum("run_forward_up20");
            rig.AddPitch(-rig.Pitch);

            // 3 Stop: gone within 20 frames (0.33 s) and stays gone.
            Release(keyboard.wKey);
            int gone = -1;
            log.Clear(); rec = true;
            for (int f = 0; f < 60; f++) { yield return null; if (gone < 0 && log.Count > 0 && !log[log.Count - 1].active && log[log.Count - 1].v.inView == 0) gone = f; }
            rec = false;
            M($"arms stop hidden_after_frames={gone} still_shown_at_end={log.Last().active}");
            if (gone < 0 || gone > 20) fails.Add($"stop: arms not hidden within 20 frames (hidden after {gone})");
            if (log.Skip(25).Any(l => l.active || l.v.inView > 0)) fails.Add("stop: arms reappear while standing");

            // 4 Backpedal and strafes: not shown.
            motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 14f), 0f); yield return Frames(10);
            foreach (var (k, n, pitch) in new[] { (keyboard.sKey, "backpedal", 0f), (keyboard.sKey, "backpedal_down60", -60f), (keyboard.dKey, "strafe_right", 0f), (keyboard.aKey, "strafe_left", 0f) })
            {
                if (k != keyboard.sKey) { yield return SettleAt(LaneStation); }
                else { motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 14f), 0f); yield return Frames(10); }
                rig.AddPitch(-rig.Pitch + pitch);
                Press(k);
                yield return Phase(60); Sum(n);
                Release(k); yield return Frames(30);
                if (log.Any(l => l.blend > 0.05f || l.v.inView > 0)) fails.Add($"{n}: arms shown (max blend {log.Max(l => l.blend):F2})");
            }
            rig.AddPitch(-rig.Pitch);

            // 5 Diagonal forward and jumps (recorded; forward-diagonal is forward movement).
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey); yield return null; Press(keyboard.dKey); yield return Frames(10); // one keyboard event per frame
            yield return Phase(45); Sum("diagonal_forward_right");
            Release(keyboard.wKey); yield return null; Release(keyboard.dKey); yield return Frames(30);
            if (VisShare() < 0.5f) fails.Add($"forward diagonal: arms in view on only {VisShare() * 100f:F0}% of frames (limit ≥50%)");
            yield return SettleAt(LaneStation);
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            yield return Phase(50); Sum("standing_jump");
            if (log.Any(l => l.v.inView > 0)) fails.Add("standing jump (no horizontal movement): arms shown");

            // 6 Shadows and the third-person inspection view keep the real body.
            int shadows1 = body.Presenter.ShadowCopyCount;
            M($"arms shadow_copies before={shadows0} after={shadows1}");
            if (shadows0 != shadows1) fails.Add("shadow copy count changed");
            foreach (var r in Drv.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.name.EndsWith("_Shadow")))
            {
                if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) fails.Add($"{r.name}: shadow copy not ShadowsOnly");
                if (r.bones.Any(b => b != null && (b.name.StartsWith("FirstPersonArm_") || b.name == "FirstPersonHeadProxy"))) fails.Add($"{r.name}: shadow copy uses first-person proxy bones");
            }
            foreach (var r in ArmRenderers())
                if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) fails.Add($"{r.name}: arm copy casts shadows (double shadow)");
            Press(keyboard.wKey); yield return Frames(20);
            body.Presenter.SetFullBodyVisible(true);
            bool armsOffInReview = ArmRenderers().All(r => r.forceRenderingOff);
            bool shadowsOnInReview = Drv.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.name.EndsWith("_Shadow")).All(r => r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On);
            body.Presenter.SetFullBodyVisible(false);
            bool armsBack = ArmRenderers().All(r => !r.forceRenderingOff);
            Release(keyboard.wKey); yield return Frames(30);
            M($"arms review_view arms_hidden={armsOffInReview} full_body_shown={shadowsOnInReview} arms_restored={armsBack}");
            if (!armsOffInReview || !shadowsOnInReview || !armsBack) fails.Add("inspection (third-person) view does not show the unmodified full body");

            // 7 Every approved outfit builds arms that show while running.
            foreach (int id in QA_CHA_Util.Approved)
            {
                body.Wear(id);
                yield return Frames(10);
                yield return SettleAt(LaneStation);
                Press(keyboard.wKey); yield return Frames(15);
                yield return Phase(40);
                Release(keyboard.wKey); yield return Frames(25);
                int n = ArmRenderers().Count();
                M($"arms outfit CV{id:00} arm_renderers={n} visible_share={VisShare() * 100f:F0}% centre_frames={log.Count(l => l.v.centre > 0)} near_cut={log.Sum(l => l.v.nearCut)}");
                if (n == 0 || VisShare() < 0.8f) fails.Add($"CV{id:00}: arms not in view while running ({VisShare() * 100f:F0}%)");
                if (log.Any(l => l.v.centre > 0) || log.Sum(l => l.v.nearCut) > 0) fails.Add($"CV{id:00}: arms in centre or clipped");
            }
            hook.Late = null;
            Object.Destroy(mesh);
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [UnityTest]
        public IEnumerator QA_CHA_23_FirstPerson_DV1_LegsVisibleRunningLookingDown_DV2_NoCollarRing()
        {
            yield return Load();
            var mesh = new UnityEngine.Mesh();
            var fails = new List<string>();
            View last = default;
            bool want = false;
            float upperLine = 0f;
            hook.Late = () => { if (want) { last = Project(ViewBodyRenderers(), mesh, upperLine); want = false; } };
            IEnumerator At(string name, float pitch)
            {
                rig.AddPitch(-rig.Pitch + pitch);
                upperLine = Cam.transform.position.y - 0.35f; // shoulder/collar zone: within 0.35 m of eye height
                want = true;
                yield return null;
                M($"fpbody {name} pitch={rig.Pitch:F0} {S(last)}");
            }
            foreach (float p in new[] { -45f, -60f, -70f, -80f }) { yield return At($"idle_down{-p:F0}", p); }
            if (last.upper > 0) fails.Add($"D-V2 idle down 80: {last.upper} upper-body/collar vertices visible to the player camera (limit 0)");
            int idle70 = 0;
            yield return At("idle_down70b", -70f); idle70 = last.inView;
            if (idle70 < 200) fails.Add($"idle look-down 70: only {idle70} body vertices visible (limit ≥200)");

            Press(keyboard.wKey); yield return Frames(20);
            var run = new Dictionary<float, int>();
            foreach (float p in new[] { -45f, -60f, -70f, -80f })
            {
                int minIn = int.MaxValue, maxUpper = 0, near = 0;
                for (int k = 0; k < 12; k++) // across a stride
                {
                    yield return At($"run_down{-p:F0}_f{k}", p);
                    minIn = Mathf.Min(minIn, last.inView); maxUpper = Mathf.Max(maxUpper, last.upper); near += last.nearCut;
                    yield return Frames(2);
                }
                run[p] = minIn;
                M($"fpbody run_down{-p:F0} min_in_view_over_stride={minIn} max_upper={maxUpper} near_cut_total={near}");
                if (near > 0) fails.Add($"running down {-p:F0}: body vertices inside the near plane");
                if (maxUpper > 0) fails.Add($"D-V2 running down {-p:F0}: {maxUpper} collar/upper-body vertices visible");
            }
            Release(keyboard.wKey); yield return Frames(20);
            rig.AddPitch(-rig.Pitch);
            if (run[-60f] < 200 || run[-70f] < 200) fails.Add($"D-V1: running and looking down shows too little body (min over stride: -60°={run[-60f]}, -70°={run[-70f]}; limit ≥200)");
            hook.Late = null;
            Object.Destroy(mesh);
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        /// <summary>Review images (HCD judges look): first-person arms and body, side close-ups of the feet. PNGs to DD_QA_CAPTURE_DIR.</summary>
        [UnityTest]
        public IEnumerator QA_CHA_25_Rev3_ReviewCaptures()
        {
            yield return Load();
            string dir = System.Environment.GetEnvironmentVariable("DD_QA_CAPTURE_DIR");
            if (string.IsNullOrEmpty(dir)) dir = System.IO.Path.Combine(Application.temporaryCachePath, "qa_captures");
            System.IO.Directory.CreateDirectory(dir);
            var rt = new RenderTexture(960, 540, 24);
            var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
            var footCam = new GameObject("QA_FootCam").AddComponent<Camera>();
            footCam.enabled = false; footCam.fieldOfView = 30f; footCam.nearClipPlane = 0.05f;
            string pending = null; bool side = false;
            void Write(Camera c, string name)
            {
                var prev = c.targetTexture;
                c.targetTexture = rt; c.Render(); c.targetTexture = prev;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply();
                RenderTexture.active = null;
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"QA_R3_{name}.png"), tex.EncodeToPNG());
            }
            hook.Late = () =>
            {
                if (pending == null) return;
                if (side)
                {
                    var right = motor.transform.right;
                    var target = Drv.transform.position + Vector3.up * 0.25f;
                    footCam.transform.position = target + right * 2.2f + Vector3.up * 0.1f;
                    footCam.transform.LookAt(target);
                    body.Presenter.SetFullBodyVisible(true);
                    Write(footCam, pending);
                    body.Presenter.SetFullBodyVisible(false);
                }
                else Write(Cam, pending);
                pending = null;
            };
            IEnumerator Shot(string n, bool s = false) { pending = n; side = s; yield return null; }

            rig.AddPitch(-rig.Pitch); yield return Shot("FP_Idle_Level");
            rig.AddPitch(-rig.Pitch - 80f); yield return Shot("FP_Idle_Down80");
            rig.AddPitch(-rig.Pitch);
            Press(keyboard.wKey); yield return Frames(20);
            for (int k = 0; k < 4; k++) { yield return Shot($"FP_Run_Level_{k}"); yield return Frames(4); }
            rig.AddPitch(-rig.Pitch - 45f); yield return Shot("FP_Run_Down45");
            rig.AddPitch(-rig.Pitch - 70f); yield return Shot("FP_Run_Down70");
            rig.AddPitch(-rig.Pitch);
            for (int k = 0; k < 4; k++) { yield return Shot($"Side_Run_{k}", true); yield return Frames(3); }
            Release(keyboard.wKey); yield return Frames(6); yield return Shot("FP_Stop_6frames");
            yield return Frames(24); yield return Shot("FP_Stop_30frames");
            motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 14f), 0f); yield return Frames(10);
            Press(keyboard.sKey); yield return Frames(30); rig.AddPitch(-rig.Pitch - 60f); yield return Shot("FP_Back_Down60");
            rig.AddPitch(-rig.Pitch); Release(keyboard.sKey); yield return Frames(20);
            yield return SettleAt(LaneStation);
            Press(keyboard.dKey); yield return Frames(30); yield return Shot("FP_StrafeRight_Level"); Release(keyboard.dKey); yield return Frames(20);

            // Feet: landing from a running jump, stairs up, 2.5 m drop.
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey); yield return Frames(20);
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            int g = 0; while (g++ < 60 && motor.IsGrounded) yield return null;
            while (g++ < 120 && !motor.IsGrounded) yield return null;
            for (int k = 0; k < 4; k++) { yield return Shot($"Side_LandRunningJump_{k}", true); yield return Frames(2); }
            Release(keyboard.wKey); yield return Frames(30);
            yield return SettleAt(LaneStation);
            motor.Teleport(motor.transform.position + Vector3.up * 2.5f, motor.Yaw);
            g = 0; while (g++ < 30 && motor.IsGrounded) yield return null;
            while (g++ < 120 && !motor.IsGrounded) yield return null;
            for (int k = 0; k < 4; k++) { yield return Shot($"Side_Land2.5m_{k}", true); yield return Frames(3); }
            yield return Frames(30); yield return Shot("Side_Land2.5m_plus45frames", true);
            yield return Frames(75); yield return Shot("Side_Land2.5m_plus2s", true);
            rig.AddPitch(-rig.Pitch - 75f); yield return Shot("FP_Land2.5m_plus2s_Down75"); rig.AddPitch(-rig.Pitch);
            yield return SettleAt(LaneStation); yield return Frames(30); yield return Shot("Side_Idle_Reference", true);
            pad = InputSystem.AddDevice<Gamepad>();
            Set(pad.leftStick, new Vector2(0f, 0.3f)); yield return Frames(30);
            for (int k = 0; k < 6; k++) { yield return Shot($"Side_Walk_{k}", true); yield return Frames(4); }
            Set(pad.leftStick, Vector2.zero); yield return Frames(20);
            // (gamepad added above)
            motor.Teleport(new Vector3(44f, 0f, -20f), 0f); yield return Frames(10);
            Set(pad.leftStick, new Vector2(0f, 0.25f));
            for (int k = 0; k < 8; k++) { yield return Frames(20); yield return Shot($"Side_StairsUpWalk_{k}", true); }
            Set(pad.leftStick, Vector2.zero); yield return Frames(10);
            motor.Teleport(new Vector3(44f, 0f, -20f), 0f); yield return Frames(10);
            Press(keyboard.wKey);
            for (int k = 0; k < 6; k++) { yield return Frames(5); yield return Shot($"Side_StairsUpRun_{k}", true); }
            Release(keyboard.wKey); yield return Frames(10);

            hook.Late = null;
            Object.Destroy(rt); Object.Destroy(tex); Object.Destroy(footCam.gameObject);
            QA_CHA_Util.Metric("rev3 captures written to " + dir);
        }
    }

    /// <summary>D-V4: the white streaks on the trousers in gallery close-ups.</summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_Rev3GalleryTests : MovementLabFixture
    {
        [UnityTest]
        public IEnumerator QA_CHA_24_Gallery_DV4_NoWhiteStreaks_InSideCloseUp()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(QA_CHA_Util.GalleryPath, new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return Frames(5);
            var g = Object.FindFirstObjectByType<CharacterGalleryController>();
            Assert.IsNotNull(g);
            foreach (var c in g.characters) c.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var labels = Object.FindObjectsByType<TextMesh>(FindObjectsSortMode.None).Select(t => t.GetComponent<MeshRenderer>()).ToArray();
            var fails = new List<string>();
            string dir = System.Environment.GetEnvironmentVariable("DD_QA_CAPTURE_DIR");
            var rt = new RenderTexture(960, 540, 24);
            var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
            int White(Camera cam, string name)
            {
                var prev = cam.targetTexture;
                cam.targetTexture = rt; cam.Render(); cam.targetTexture = prev;
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply(); RenderTexture.active = null;
                if (!string.IsNullOrEmpty(dir)) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"QA_R3_{name}.png"), tex.EncodeToPNG());
                return tex.GetPixels32().Count(p => p.r > 230 && p.g > 230 && p.b > 230);
            }

            for (int v = 0; v < 5; v++)
            {
                g.SetView(v); yield return null;
                bool hidden = labels.All(l => l.forceRenderingOff);
                bool shown = labels.All(l => !l.forceRenderingOff);
                QA_CHA_Util.Metric($"rev3 gallery view={v} labels_hidden={hidden}");
                if (v >= 2 && !hidden) fails.Add($"view {v}: labels still drawn in a close-up");
                if (v < 2 && !shown) fails.Add($"view {v}: labels missing in an overview");
            }

            int cv04 = System.Array.FindIndex(g.characters, c => c.preset.id == 4);
            foreach (int idx in new[] { cv04, System.Array.FindIndex(g.characters, c => c.preset.id == 19) })
            {
                g.Select(idx); g.SetView(4); g.SetMotion(CharacterGalleryController.Motion.Jog);
                yield return Frames(40);
                int id = g.characters[idx].preset.id;
                int off = White(g.inspectCamera, $"Gallery_CV{id:00}_Jog_Side_labelsHidden");
                foreach (var l in labels) l.forceRenderingOff = false; // control: what the close-up looked like before the fix
                int on = White(g.inspectCamera, $"Gallery_CV{id:00}_Jog_Side_labelsForcedOn_control");
                g.SetView(4); // restore
                QA_CHA_Util.Metric($"rev3 gallery CV{id:00} side_closeup_jog near_white_pixels fixed={off} control_labels_on={on}");
                if (off > 20) fails.Add($"CV{id:00} side close-up: {off} near-white pixels remain (limit 20)");
            }
            g.SetMotion(CharacterGalleryController.Motion.Idle);
            Object.Destroy(rt); Object.Destroy(tex);
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }
    }
}
