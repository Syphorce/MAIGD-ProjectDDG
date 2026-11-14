using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-HAZLAB-02 (lab only, TEMP): plays ONE get-up clip on the worn body through a lab-owned PlayableGraph.
    /// The graph is in Manual time mode: it only writes the pose when <see cref="Sample"/> is called, so the reaction controller
    /// decides exactly when (and in which order with its own blend) the clip pose is written. The Character Locomotion Animator
    /// Controller is never modified: the graph is created for a get-up and destroyed at its hand-off, Reset or interruption.
    /// <see cref="LiveGraphs"/> counts graphs that exist right now (a leak check for QA).
    /// </summary>
    public sealed class GetUpClipPlayer : IDisposable
    {
        public static int LiveGraphs { get; private set; }
        public static int Created { get; private set; }
        /// <summary>
        /// Whether the body's Animator component must be enabled for <see cref="Sample"/> to write the pose. TNC-HAZLAB-02 spike
        /// (Play Mode, CV04): with the Animator DISABLED a manual Evaluate wrote nothing (hips moved 0.000 m); ENABLED it wrote
        /// the clip pose (hips moved 0.948 m to the clip's lying start). So the Animator stays on; its controller evaluates first
        /// each frame and the clip is sampled afterwards in the reaction controller's LateUpdate, so the clip pose is what renders.
        /// </summary>
        public const bool AnimatorEnabledWhilePlaying = true;

        PlayableGraph graph;
        AnimationClipPlayable playable;
        public AnimationClip Clip { get; }
        public Animator Animator { get; }
        public float Length => Clip != null ? Clip.length : 0f;
        public bool IsValid => graph.IsValid();

        public GetUpClipPlayer(Animator animator, AnimationClip clip, bool footIK)
        {
            Animator = animator;
            Clip = clip;
            graph = PlayableGraph.Create("HazardLab_GetUp");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "GetUp", animator);
            playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(footIK);
            output.SetSourcePlayable(playable);
            graph.Play();
            LiveGraphs++;
            Created++;
        }

        /// <summary>Writes the clip pose at <paramref name="time"/> (s, clamped to the clip) to the body's bones now.</summary>
        public void Sample(float time)
        {
            if (!graph.IsValid()) return;
            time = Mathf.Clamp(time, 0f, Length);
            playable.SetTime(time);
            playable.SetTime(time); // twice: no delta between the previous and this time (no root-motion/event sweep)
            graph.Evaluate(0f);
        }

        public void Dispose()
        {
            if (!graph.IsValid()) return;
            graph.Destroy();
            LiveGraphs--;
        }
    }

    /// <summary>Bones the get-up checks follow (clearance, support, slip, continuity), with a body-relative radius each.</summary>
    public static class GetUpBones
    {
        public static readonly HumanBodyBones[] Key =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };
        /// <summary>Surface radius around each bone point at the 1.8 m reference body (m). TEMP.</summary>
        public static readonly float[] Radius =
        {
            0.11f, 0.12f, 0.13f, 0.10f,
            0.05f, 0.045f, 0.04f,
            0.05f, 0.045f, 0.04f,
            0.07f, 0.055f, 0.045f, 0.03f,
            0.07f, 0.055f, 0.045f, 0.03f,
        };
        /// <summary>Contact bones (they may legitimately touch the ground): hands, feet, toes, knees, elbows, hips.</summary>
        public static bool IsContact(HumanBodyBones b) =>
            b == HumanBodyBones.LeftHand || b == HumanBodyBones.RightHand || b == HumanBodyBones.LeftFoot || b == HumanBodyBones.RightFoot ||
            b == HumanBodyBones.LeftToes || b == HumanBodyBones.RightToes || b == HumanBodyBones.LeftLowerLeg || b == HumanBodyBones.RightLowerLeg ||
            b == HumanBodyBones.LeftLowerArm || b == HumanBodyBones.RightLowerArm || b == HumanBodyBones.Hips;
        /// <summary>Planted-contact bones whose sliding is measured (hands and feet).</summary>
        public static bool IsSlip(HumanBodyBones b) =>
            b == HumanBodyBones.LeftHand || b == HumanBodyBones.RightHand || b == HumanBodyBones.LeftFoot || b == HumanBodyBones.RightFoot ||
            b == HumanBodyBones.LeftToes || b == HumanBodyBones.RightToes;

        public static Transform[] Resolve(Animator a)
        {
            var r = new Transform[Key.Length];
            for (int i = 0; i < Key.Length; i++) r[i] = a.GetBoneTransform(Key[i]);
            return r;
        }

        /// <summary>Body-size factor (hips→head distance against the 0.593 m CV reference, as RuntimeRagdollRig).</summary>
        public static float SizeFactor(Animator a)
        {
            var h = a.GetBoneTransform(HumanBodyBones.Hips);
            var d = a.GetBoneTransform(HumanBodyBones.Head);
            return h != null && d != null ? Mathf.Max(0.3f, Vector3.Distance(h.position, d.position) / 0.593f) : 1f;
        }
    }

    /// <summary>The checked plan for one animated get-up (all world values were measured on the worn body).</summary>
    public struct GetUpPlan
    {
        public bool ok;
        public string reason;
        public AnimationClip clip;
        /// <summary>World pose given to the Animator's transform for the whole clip (yaw only).</summary>
        public Vector3 animatorPosition;
        public Quaternion animatorRotation;
        public float groundY, footCorrection;
        public float length, uprightTime, exitTime;
        /// <summary>TNC-HAZLAB-02-R1: clip time the get-up starts from (the leading still frames before it are trimmed; 0 = untrimmed).</summary>
        public float startTime;
        /// <summary>Clip seconds actually played: <see cref="exitTime"/> − <see cref="startTime"/>.</summary>
        public float Retained => exitTime - startTime;
        public Vector3 startHipsClip, endHips, endFeet;
        public float endYaw, hipsTravel, startMismatch;
        /// <summary>Clip's own start orientation: belly·up at frame 0 (+ = face-up).</summary>
        public float clipStartBellyUp;
        public float minClearance, minTorsoHeadClearance;
        public string minClearanceBone;
        public float maxSlip;
        public string maxSlipBone;
        public int samples, overlapQueries;

        public string Summary =>
            ok ? $"{(clip != null ? clip.name : "-")} len {length:F2}s, plays {startTime:F2}→{exitTime:F2}s ({Retained:F2}s retained), upright {uprightTime:F2}s, travel {hipsTravel:F2} m, start mismatch {startMismatch:F2} m, " +
                 $"min clearance {minClearance * 100f:F1} cm ({minClearanceBone}), torso/head {minTorsoHeadClearance * 100f:F1} cm, max slip {maxSlip * 100f:F1} cm ({maxSlipBone}), " +
                 $"foot correction {footCorrection * 100f:F1} cm, {samples} samples / {overlapQueries} overlap queries"
               : $"REJECTED: {reason}";
    }

    /// <summary>
    /// TNC-HAZLAB-02 (lab only, TEMP): decides whether a get-up clip can be played where the body lies, and how it is aligned.
    /// The clip is sampled on the ACTUAL worn body (humanoid retargeting included) at the planned pose, and every sample is checked:
    /// walkable ground under the body and under every ground contact (no edge or gap), no part of the body passing through level
    /// geometry (ground touches excluded), a clear standing capsule and line of sight at the end. Nothing is moved for real until
    /// the caller decides; the caller re-applies the visible fallen pose in the same frame.
    /// </summary>
    public static class GetUpPlanner
    {
        public const float ContactBand = 0.06f;   // a bone surface within this of the ground is "in contact" (m)
        public const float PenetrationTolerance = 0.04f;
        static readonly Collider[] Overlaps = new Collider[32];
        static readonly RaycastHit[] Hits = new RaycastHit[16];

        public struct Input
        {
            public Animator animator;
            public GetUpClipPlayer player;
            public Vector3 hipsLocalForward;
            public Vector3 ragdollHips, ragdollHead;
            /// <summary>Ankle height above the feet in the idle standing pose (m): the end of the clip is matched to it.</summary>
            public float standingAnkleHeight;
            public bool wantFaceUp;
            public float maxSlopeDeg, controllerSlopeDeg, capsuleHeight, capsuleRadius, settleSeconds, clearanceSkin;
            /// <summary>Largest allowed estimated surface penetration below the ground (m); 0 = use <see cref="PenetrationTolerance"/>.</summary>
            public float penetrationTolerance;
            public bool exitAtClipEnd;
            /// <summary>TNC-HAZLAB-02-R1: start at the clip's first real motion instead of frame 0 (leading still frames trimmed).</summary>
            public bool trimLeadingHold;
            public Func<Collider, bool> ignore;
        }

        /// <summary>A key bone moving faster than this (m/s, in the Animator's own space) counts as motion.</summary>
        public const float MotionSpeed = 0.08f;
        /// <summary>The trimmed start is placed this long before the first motion (s), so the motion starts from rest.</summary>
        public const float MotionLead = 0.1f;

        /// <summary>
        /// TNC-HAZLAB-02-R1: the clip time of its first real motion minus <see cref="MotionLead"/> (0 when it moves from the start).
        /// Sampled at 30 Hz in the Animator's own space. The step from frame 0 to the next sample is ignored: two of the Mixamo
        /// get-up clips have a different frame 0 (a 21 cm jump), which is not motion.
        /// </summary>
        public static float FirstMotion(GetUpClipPlayer player, Animator a, float until)
        {
            var at = a.transform;
            float s = Mathf.Max(1e-4f, at.lossyScale.x);
            var bones = GetUpBones.Resolve(a);
            var prev = new Vector3[bones.Length];
            const float dt = 1f / 30f;
            int n = Mathf.FloorToInt(Mathf.Min(until, player.Length) / dt);
            for (int i = 1; i <= n; i++)
            {
                player.Sample(i * dt);
                float m = 0f;
                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b] == null) continue;
                    var q = at.InverseTransformPoint(bones[b].position) * s;
                    if (i > 1) m = Mathf.Max(m, (q - prev[b]).magnitude / dt);
                    prev[b] = q;
                }
                if (i > 1 && m > MotionSpeed) return Mathf.Max(0f, (i - 1) * dt - MotionLead);
            }
            return 0f;
        }

        public static GetUpPlan Plan(Input i)
        {
            var plan = new GetUpPlan { clip = i.player.Clip, length = i.player.Length, minClearance = float.PositiveInfinity, minTorsoHeadClearance = float.PositiveInfinity };
            var a = i.animator;
            var at = a.transform;
            var hips = a.GetBoneTransform(HumanBodyBones.Hips);
            var head = a.GetBoneTransform(HumanBodyBones.Head);
            if (hips == null || head == null) return Reject(ref plan, "avatar has no hips/head bone");
            if (plan.length < 0.2f) return Reject(ref plan, "clip too short");

            // 1. Ground under the body: walkable for a get-up (gentler than the controller's slope limit).
            float minNy = Mathf.Cos(i.maxSlopeDeg * Mathf.Deg2Rad);
            if (!RecoveryPlacement.Ground(i.ragdollHips, minNy, i.ignore, out var ground))
            {
                bool walkable = RecoveryPlacement.Ground(i.ragdollHips, Mathf.Cos(i.controllerSlopeDeg * Mathf.Deg2Rad), i.ignore, out _);
                return Reject(ref plan, walkable ? $"ground steeper than {i.maxSlopeDeg:F0}° (get-up limit)" : "no walkable ground under the body");
            }
            plan.groundY = ground.y;

            // 2. Clip start (frame 0, or the first motion when the leading hold is trimmed) and last frame, in the Animator's own
            //    space (retargeted to this avatar).
            float s = Mathf.Max(1e-4f, at.lossyScale.x);
            float start = i.trimLeadingHold ? FirstMotion(i.player, a, plan.length * 0.8f) : 0f;
            plan.startTime = start;
            i.player.Sample(start);
            var h0 = at.InverseTransformPoint(hips.position);
            var d0 = at.InverseTransformPoint(head.position);
            var belly0 = at.InverseTransformDirection(hips.TransformDirection(i.hipsLocalForward)).normalized;
            plan.clipStartBellyUp = belly0.y;
            if (i.wantFaceUp ? belly0.y < 0.3f : belly0.y > -0.3f)
                return Reject(ref plan, $"clip starts {(belly0.y > 0f ? "face-up" : "face-down")} (belly·up {belly0.y:F2}) but the body lies {(i.wantFaceUp ? "face-up" : "face-down")}");
            i.player.Sample(plan.length);
            float endAnkle = Mathf.Min(at.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.LeftFoot).position).y,
                                       at.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.RightFoot).position).y) * s;
            plan.footCorrection = i.standingAnkleHeight > 0f ? Mathf.Clamp(i.standingAnkleHeight - endAnkle, -0.1f, 0.1f) : 0f;

            // 3. Alignment: the clip's hips→head line onto the body's, the clip's frame-0 hips onto the body's hips (XZ).
            var vc = d0 - h0; var vr = i.ragdollHead - i.ragdollHips;
            float yaw = Mathf.Atan2(vr.x, vr.z) * Mathf.Rad2Deg - Mathf.Atan2(vc.x, vc.z) * Mathf.Rad2Deg;
            var q = Quaternion.Euler(0f, yaw, 0f);
            var off = q * (h0 * s);
            var p = new Vector3(i.ragdollHips.x - off.x, plan.groundY + plan.footCorrection, i.ragdollHips.z - off.z);
            plan.animatorPosition = p;
            plan.animatorRotation = q;
            at.SetPositionAndRotation(p, q);

            // 4. Sample the whole motion at the planned pose.
            var bones = GetUpBones.Resolve(a);
            float k = GetUpBones.SizeFactor(a);
            float span = plan.length - start;
            int n = Mathf.Max(24, Mathf.CeilToInt(span * 15f));
            plan.samples = n + 1;
            var hipsH = new float[n + 1];
            var tilt = new float[n + 1];
            var hipsXZ = new Vector2[n + 1];
            var contactStart = new Vector3?[bones.Length];
            float firstSampleMismatch = 0f;
            for (int si = 0; si <= n; si++)
            {
                float t = start + span * si / n;
                i.player.Sample(t);
                for (int b = 0; b < bones.Length; b++)
                {
                    var bt = bones[b];
                    if (bt == null) continue;
                    var bone = GetUpBones.Key[b];
                    var pos = bt.position;
                    float r = GetUpBones.Radius[b] * k;
                    float clear = pos.y - r - plan.groundY;
                    if (clear < plan.minClearance) { plan.minClearance = clear; plan.minClearanceBone = $"{bone} @{t:F2}s"; }
                    if (!GetUpBones.IsContact(bone) && clear < plan.minTorsoHeadClearance) plan.minTorsoHeadClearance = clear;
                    if (clear < -(i.penetrationTolerance > 0f ? i.penetrationTolerance : PenetrationTolerance))
                        return Reject(ref plan, $"{bone} goes {-clear * 100f:F0} cm below the ground at {t:F2}s");
                    bool contact = clear < ContactBand;
                    if (contact && !SupportUnder(pos, plan.groundY, minNy, i.ignore))
                        return Reject(ref plan, $"no ground under {bone} at {t:F2}s (edge or gap)");
                    var hit = Obstruction(pos, Mathf.Max(0.01f, r - i.clearanceSkin), plan.groundY, minNy, i.ignore, ref plan.overlapQueries);
                    if (hit != null)
                        return Reject(ref plan, $"{bone} would pass through {hit.name} at {t:F2}s");
                    if (GetUpBones.IsSlip(bone))
                    {
                        if (contact)
                        {
                            if (!contactStart[b].HasValue) contactStart[b] = pos;
                            var d = pos - contactStart[b].Value; d.y = 0f;
                            if (d.magnitude > plan.maxSlip) { plan.maxSlip = d.magnitude; plan.maxSlipBone = $"{bone} @{t:F2}s"; }
                        }
                        else contactStart[b] = null;
                    }
                }
                hipsH[si] = hips.position.y - plan.groundY;
                tilt[si] = Vector3.Angle(head.position - hips.position, Vector3.up);
                hipsXZ[si] = new Vector2(hips.position.x, hips.position.z);
                if (si == 0) firstSampleMismatch = Vector3.Distance(hips.position, i.ragdollHips);
            }
            plan.startMismatch = firstSampleMismatch;
            plan.startHipsClip = new Vector3(hipsXZ[0].x, hipsH[0] + plan.groundY, hipsXZ[0].y);

            // 5. End: walkable ground, a clear standing capsule, a clear line from the fallen hips.
            i.player.Sample(plan.length);
            plan.endHips = hips.position;
            var endBelly = hips.TransformDirection(i.hipsLocalForward); endBelly.y = 0f;
            if (endBelly.sqrMagnitude < 1e-4f) endBelly = q * Vector3.forward;
            plan.endYaw = Mathf.Atan2(endBelly.x, endBelly.z) * Mathf.Rad2Deg;
            plan.hipsTravel = Vector2.Distance(hipsXZ[0], hipsXZ[n]);
            if (!RecoveryPlacement.Ground(plan.endHips, minNy, i.ignore, out plan.endFeet))
                return Reject(ref plan, "no walkable ground where the clip ends");
            if (!RecoveryPlacement.CapsuleClear(plan.endFeet, i.capsuleHeight, i.capsuleRadius, i.ignore))
                return Reject(ref plan, "standing capsule blocked where the clip ends");
            if (!LineClear(i.ragdollHips + Vector3.up * 0.15f, plan.endFeet + Vector3.up * Mathf.Min(1f, i.capsuleHeight * 0.5f), i.ignore))
                return Reject(ref plan, "no clear line from the body to the end spot");

            // 6. Upright readiness: the earliest sample from which the body stays upright (hips at ≥ 92 % of the final height,
            //    spine within 20° of vertical, hips nearly still) to the end of the clip. Exit = that time + settle.
            float hEnd = hipsH[n];
            float dt = span / n;
            int first = n;
            for (int si = n; si >= 0; si--)
            {
                float speed = si > 0 ? Vector2.Distance(hipsXZ[si], hipsXZ[si - 1]) / dt : 0f;
                bool upright = hipsH[si] >= 0.92f * hEnd && tilt[si] <= 20f && speed <= 0.6f;
                if (!upright) break;
                first = si;
            }
            plan.uprightTime = start + span * first / n;
            plan.exitTime = i.exitAtClipEnd ? plan.length : Mathf.Min(plan.length, plan.uprightTime + i.settleSeconds);
            plan.ok = true;
            plan.reason = "";
            return plan;
        }

        static GetUpPlan Reject(ref GetUpPlan p, string why)
        {
            p.ok = false;
            p.reason = why;
            return p;
        }

        /// <summary>Walkable ground just below a contact point (within 8 cm of the body's ground height).</summary>
        static bool SupportUnder(Vector3 pos, float groundY, float minNy, Func<Collider, bool> ignore)
        {
            var from = new Vector3(pos.x, Mathf.Max(pos.y, groundY) + 0.4f, pos.z);
            int n = Physics.RaycastNonAlloc(from, Vector3.down, Hits, 1.2f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity; bool ok = false;
            for (int h = 0; h < n; h++)
            {
                if (ignore(Hits[h].collider) || Hits[h].distance >= best) continue;
                best = Hits[h].distance;
                ok = Hits[h].normal.y >= minNy && Mathf.Abs(Hits[h].point.y - groundY) <= 0.08f;
            }
            return ok;
        }

        /// <summary>First collider a body sphere overlaps that is not the ground it rests on (null = clear).</summary>
        static Collider Obstruction(Vector3 c, float r, float groundY, float minNy, Func<Collider, bool> ignore, ref int queries)
        {
            queries++;
            int n = Physics.OverlapSphereNonAlloc(c, r, Overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int o = 0; o < n; o++)
            {
                var col = Overlaps[o];
                if (ignore(col)) continue;
                // Ground: this collider's top surface right under the sphere is walkable and at (or below) the body's ground height.
                var from = new Vector3(c.x, groundY + 0.3f, c.z);
                if (col.Raycast(new Ray(from, Vector3.down), out var hit, 0.6f) && hit.normal.y >= minNy && hit.point.y <= groundY + 0.05f) continue;
                return col;
            }
            return null;
        }

        static bool LineClear(Vector3 a, Vector3 b, Func<Collider, bool> ignore)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 1e-4f) return true;
            int n = Physics.RaycastNonAlloc(a, d / len, Hits, len, ~0, QueryTriggerInteraction.Ignore);
            for (int h = 0; h < n; h++) if (!ignore(Hits[h].collider)) return false;
            return true;
        }
    }

    /// <summary>
    /// TNC-HAZLAB-02: measures a get-up clip on a humanoid body (for the clip inspection table). Samples the clip in the
    /// Animator's own space, so the numbers do not depend on where the body stands. The caller restores the body afterwards
    /// (in Play Mode the next Animator update does; in the Editor the builder destroys its temporary body).
    /// </summary>
    public static class GetUpClipInspector
    {
        public struct Row
        {
            public string clip, avatar;
            public bool humanMotion, avatarValid;
            public float length, frameRate;
            public int frames;
            public float startBellyUp, endBellyUp, startHipsHeight, endHipsHeight, startTilt, endTilt;
            public float hipsTravel, hipsYawChange, minBoneHeight, endAnkleHeight, maxSlip, uprightTime;
            public string minBone, slipBone, startOrientation;

            public override string ToString() =>
                $"| {clip} | {startOrientation} (belly·up {startBellyUp:+0.00;-0.00}) | end upright: hips {endHipsHeight:F2} m, spine tilt {endTilt:F0}°, belly·up {endBellyUp:+0.00;-0.00} | " +
                $"{length:F2} s ({frames} f @ {frameRate:F0} fps) | humanMotion {humanMotion}, avatar {avatar} valid {avatarValid} | " +
                $"hips travel {hipsTravel:F2} m, yaw change {hipsYawChange:F0}° | min bone height {minBoneHeight * 100f:F1} cm ({minBone}), end ankle {endAnkleHeight * 100f:F1} cm | " +
                $"max planted slip {maxSlip * 100f:F1} cm ({slipBone}) | upright from {uprightTime:F2} s |";
        }

        public static Row Inspect(Animator a, AnimationClip clip, Vector3 hipsLocalForward, bool footIK)
        {
            var row = new Row
            {
                clip = clip.name, length = clip.length, frameRate = clip.frameRate, frames = Mathf.RoundToInt(clip.length * clip.frameRate) + 1,
                humanMotion = clip.isHumanMotion, avatar = a.avatar != null ? a.avatar.name : "none", avatarValid = a.avatar != null && a.avatar.isValid && a.avatar.isHuman,
                minBoneHeight = float.PositiveInfinity,
            };
            var at = a.transform;
            float s = Mathf.Max(1e-4f, at.lossyScale.x);
            var hips = a.GetBoneTransform(HumanBodyBones.Hips);
            var head = a.GetBoneTransform(HumanBodyBones.Head);
            var bones = GetUpBones.Resolve(a);
            using (var p = new GetUpClipPlayer(a, clip, footIK))
            {
                int n = Mathf.Max(24, Mathf.CeilToInt(clip.length * 15f));
                var start = Vector3.zero; float yaw0 = 0f;
                var hipsH = new float[n + 1]; var tilt = new float[n + 1]; var xz = new Vector2[n + 1];
                var contactStart = new Vector3?[bones.Length];
                for (int si = 0; si <= n; si++)
                {
                    float t = clip.length * si / n;
                    p.Sample(t);
                    var hl = at.InverseTransformPoint(hips.position) * s;
                    var dl = at.InverseTransformPoint(head.position) * s;
                    var belly = at.InverseTransformDirection(hips.TransformDirection(hipsLocalForward)).normalized;
                    hipsH[si] = hl.y; tilt[si] = Vector3.Angle(dl - hl, Vector3.up); xz[si] = new Vector2(hl.x, hl.z);
                    float yawNow = Mathf.Atan2(belly.x, belly.z) * Mathf.Rad2Deg;
                    if (si == 0)
                    {
                        row.startBellyUp = belly.y; row.startHipsHeight = hl.y; row.startTilt = tilt[0];
                        row.startOrientation = belly.y > 0.3f ? "FACE-UP" : belly.y < -0.3f ? "FACE-DOWN" : "SIDE/UNCLEAR";
                        start = hl; yaw0 = Mathf.Atan2(dl.x - hl.x, dl.z - hl.z) * Mathf.Rad2Deg;
                    }
                    if (si == n)
                    {
                        row.endBellyUp = belly.y; row.endHipsHeight = hl.y; row.endTilt = tilt[n];
                        row.hipsTravel = Vector2.Distance(new Vector2(start.x, start.z), xz[n]);
                        row.hipsYawChange = Mathf.DeltaAngle(yaw0, yawNow);
                        row.endAnkleHeight = Mathf.Min(at.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.LeftFoot).position).y,
                                                       at.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.RightFoot).position).y) * s;
                    }
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (bones[b] == null) continue;
                        var pos = at.InverseTransformPoint(bones[b].position) * s;
                        if (pos.y < row.minBoneHeight) { row.minBoneHeight = pos.y; row.minBone = $"{GetUpBones.Key[b]} @{t:F2}s"; }
                        if (!GetUpBones.IsSlip(GetUpBones.Key[b])) continue;
                        bool contact = pos.y < GetUpBones.Radius[b] + GetUpPlanner.ContactBand;
                        if (contact)
                        {
                            if (!contactStart[b].HasValue) contactStart[b] = pos;
                            var d = pos - contactStart[b].Value; d.y = 0f;
                            if (d.magnitude > row.maxSlip) { row.maxSlip = d.magnitude; row.slipBone = $"{GetUpBones.Key[b]} @{t:F2}s"; }
                        }
                        else contactStart[b] = null;
                    }
                }
                float dt = clip.length / n; int first = n;
                for (int si = n; si >= 0; si--)
                {
                    float speed = si > 0 ? Vector2.Distance(xz[si], xz[si - 1]) / dt : 0f;
                    if (!(hipsH[si] >= 0.92f * hipsH[n] && tilt[si] <= 20f && speed <= 0.6f)) break;
                    first = si;
                }
                row.uprightTime = clip.length * first / n;
            }
            return row;
        }

        public const string Header =
            "| Clip | Start orientation (measured) | Final pose | Duration | Humanoid / avatar | Root displacement | Ground contact | Planted slip | Upright readiness |\n" +
            "|---|---|---|---|---|---|---|---|---|";
    }
}
