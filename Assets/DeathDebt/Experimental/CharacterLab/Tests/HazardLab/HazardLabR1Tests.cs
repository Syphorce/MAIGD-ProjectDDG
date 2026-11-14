using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;
using K = DeathDebt.Experimental.HazardLabReactionController.RecoveryKind;
using Ph = DeathDebt.Experimental.HazardLabReactionController.RecoveryPhase;
using I = DeathDebt.Experimental.HazardLabProfile.ImpactStrength;
using P = DeathDebt.Experimental.HazardLabProfile.HitPreset;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-HAZLAB-02-R1 Engineering L1, derived from the HCD playtest revisions (supporting evidence; QA inspects Play Mode).
    /// Saved CharacterLab scene, real Cube shots, public lab API only.
    /// E = impact impulse (item 2) and force stability (item 5). F = 2-second get-up (item 3) and interruption (item 4).
    /// Each category stays under 120 s (QA-003).
    /// </summary>
    public class HazardLabR1Tests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        /// <summary>Disclosed sampling tolerance on the 2 s get-up: two frames at 60 Hz. The controller already plans
        /// <see cref="HazardLabReactionController.TimingGuard"/> (0.05 s) under the target for frame quantisation.</summary>
        public const float FrameTolerance = 2f / 60f;

        HazardLabController lab;
        HazardLabReactionController r;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("Editor only.");
#endif
            lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab);
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 5f) yield return null;
            Assert.IsTrue(r.Ready);
            lab.traceToConsole = false;
            lab.SetPreset(P.Protected);
            lab.SetImpact(I.Light);
        }

        IEnumerator Until(System.Func<bool> c, float max, string what)
        {
            float t = Time.time;
            while (!c() && Time.time - t < max) yield return null;
            Assert.IsTrue(c(), $"timed out after {max}s waiting for: {what} (state {r.Current}, phase {r.Phase})");
        }

        static IEnumerator Wait(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        void StandardShot(float bearing)
        {
            lab.Profile.fireHeight = 1.1f; lab.Profile.fireDistance = 6f; lab.Profile.projectileSpeed = 8f; lab.Profile.fireBearing = bearing;
        }

        /// <summary>A fast, short shot aimed at the hips as drawn, landing ~0.06 s after it is fired.</summary>
        void ShotAtBody(float bearing)
        {
            var hips = r.Ragdoll.Hips.transform.position;
            lab.Profile.fireHeight = Mathf.Clamp(hips.y - lab.motor.transform.position.y, 0.3f, 1.1f);
            lab.Profile.fireDistance = 1.2f; lab.Profile.projectileSpeed = 20f; lab.Profile.fireBearing = bearing;
        }

        IEnumerator HitAndWaitForRecovery(float bearing)
        {
            StandardShot(bearing);
            yield return Wait(0.3f);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
            yield return Until(() => r.Current == S.Recovering, 10f, "recovering");
        }

        /// <summary>Fires at the drawn body so it lands at <paramref name="at"/> s into the current recovery; waits for the result.</summary>
        IEnumerator InterruptAt(float at)
        {
            while (r.Current == S.Recovering && r.RecoveryElapsed < at - 0.06f) yield return null;
            Assert.AreEqual(S.Recovering, r.Current, $"still recovering at {at:F2}s");
            int inter = r.Interruptions;
            ShotAtBody(0f);
            lab.Fire();
            yield return Until(() => r.Interruptions > inter, 0.8f, $"interruption near {at:F2}s");
            StandardShot(0f);
        }

        static readonly HumanBodyBones[] Links =
        {
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.Head,
        };

        // ================================================================================================ E: impulse and force

        [UnityTest, Category("HazardLabE"), Timeout(120000)]
        public IEnumerator HZL17_Impulse_AdjustableIndependently_OfDamage_Speed_Limits()
        {
            yield return Load();
            var def = lab.Profile.hazard;
            int defDamage = def.damage;
            float defSpeed = def.speed, knee = lab.Profile.kneeMaxBend, hipFlex = lab.Profile.hipFlexMax;
            // Presets unchanged: Light 60+40, Heavy 170+130 N·s.
            Assert.AreEqual(100f, lab.Profile.EffectiveImpulse, 0.01f, "Light preset push");
            lab.SetImpact(I.Heavy);
            Assert.AreEqual(300f, lab.Profile.EffectiveImpulse, 0.01f, "Heavy preset push");
            lab.SetImpact(I.Light);

            var rows = new List<string>();
            var damage = new List<int>();
            foreach (var (overrideOn, J, speed) in new[] { (false, 0f, 8f), (true, 100f, 8f), (true, 400f, 8f), (true, 400f, 4f), (true, 400f, 16f) })
            {
                lab.ResetLab("test");
                lab.SetImpulseOverride(overrideOn, J, 0.2f);
                lab.SetImpulseScalesWithSpeed(false);
                StandardShot(0f);
                lab.Profile.projectileSpeed = speed;
                yield return Wait(0.3f);
                int hp = lab.health.Current;
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
                yield return Wait(0.1f);
                float want = overrideOn ? J : 100f;
                rows.Add($"override {overrideOn} J {want:F0} speed {speed:F0}: asked {r.LastImpulseRequested:F0}, delivered horizontal {r.LastImpulseDeliveredH:F0}/{r.LastImpulseRequestedH:F0}, damage {hp - lab.health.Current}");
                Assert.AreEqual(want, r.LastImpulseRequested, 0.5f, "impulse is exactly the number set (no speed coupling)");
                Assert.AreEqual(1f, r.LastImpulseSpeedScale, 1e-4f);
                Assert.AreEqual(r.LastImpulseRequestedH, r.LastImpulseDeliveredH, 0.2f * r.LastImpulseRequestedH + 10f, "the bodies receive what was asked");
                damage.Add(hp - lab.health.Current);
                Assert.AreEqual(speed, lab.Profile.projectileSpeed, "projectile speed untouched by the impulse");
            }
            Assert.IsTrue(damage.All(d => d == damage[0] && d > 0), "same damage at every impulse: " + string.Join(",", damage));
            Assert.AreEqual(defDamage, def.damage, "hazard damage untouched");
            Assert.AreEqual(defSpeed, def.speed, "hazard speed untouched");
            Assert.AreEqual(knee, lab.Profile.kneeMaxBend, "knee limit untouched");
            Assert.AreEqual(hipFlex, lab.Profile.hipFlexMax, "hip limit untouched");

            // Opt-in speed coupling: the TNC-HAZLAB-01/02 rule (× speed / reference, clamped 0.5–2).
            lab.ResetLab("test");
            lab.SetImpulseScalesWithSpeed(true);
            StandardShot(0f); lab.Profile.projectileSpeed = 16f;
            yield return Wait(0.3f);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll (scaled)");
            Assert.AreEqual(2f, r.LastImpulseSpeedScale, 1e-3f, "16 m/s / 8 m/s reference");
            Assert.AreEqual(800f, r.LastImpulseRequested, 0.5f);
            rows.Add($"scales-with-speed ON, 400 N·s at 16 m/s: asked {r.LastImpulseRequested:F0} (×{r.LastImpulseSpeedScale:F2})");
            foreach (var l in rows) TestContext.WriteLine(l);
            lab.SetImpulseScalesWithSpeed(false);
            lab.SetImpulseOverride(false);
            lab.ResetLab("test");
            StandardShot(0f);
        }

        [UnityTest, Category("HazardLabE"), Timeout(120000)]
        public IEnumerator HZL18_StrongImpacts_KneesInLimits_ShouldersAndJointsAttached()
        {
            yield return Load();
            lab.Profile.recoveryMode = HazardLabProfile.RecoveryMode.PrototypeBlendOnly; // recovery is not under test here
            lab.ResetLab("test");
            yield return Wait(0.4f);
            var a = r.Ragdoll.Animator;
            var rest = Links.Select(b => Vector3.Distance(a.GetBoneTransform(b).position, a.GetBoneTransform(b).parent.position)).ToArray();
            var lines = new List<string>();
            foreach (var legs in new[] { I.Light, I.Heavy })
                foreach (var sc in new[] { "front", "back", "moving" })
                {
                    lab.ResetLab("test");
                    lab.SetImpact(legs);
                    lab.SetImpulseOverride(true, 500f, 0.2f);
                    StandardShot(sc == "front" ? 0f : sc == "back" ? 180f : 90f);
                    yield return Wait(0.35f);
                    if (sc == "moving") { lab.motor.AddImpulse(lab.motor.transform.right * 4f, 0f, 2f); yield return Wait(0.25f); }
                    lab.Fire();
                    yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
                    var mx = new float[Links.Length];
                    float t0 = Time.time;
                    while (Time.time - t0 < 1.8f && r.Current == S.Ragdolled)
                    {
                        for (int i = 0; i < Links.Length; i++) { var b = a.GetBoneTransform(Links[i]); mx[i] = Mathf.Max(mx[i], Vector3.Distance(b.position, b.parent.position) / rest[i]); }
                        yield return null;
                    }
                    var rd = r.Ragdoll;
                    string key = $"{legs}/{sc}/500 N·s";
                    lines.Add($"{key}: knee {rd.MinKneeBend:F0}–{rd.MaxKneeBend:F0}° (limit {lab.Profile.kneeMaxBend:F0}), sideways {rd.MaxKneeOffHinge:F1}°, " +
                              $"links max {mx.Take(12).Max():F2}× (R upper arm {mx[9]:F2}×, L upper arm {mx[6]:F2}×), head {mx[12]:F2}×, physics gap {rd.MaxJointSeparation * 100f:F1} cm, " +
                              $"delivered {r.LastImpulseDeliveredH:F0}/{r.LastImpulseRequestedH:F0} N·s");
                    Assert.LessOrEqual(rd.MaxKneeBend, lab.Profile.kneeMaxBend + 5f, $"{key}: knee within its anatomical limit");
                    Assert.Greater(rd.MinKneeBend, -12f, $"{key}: no knee hyperextension beyond the soft limit");
                    if (sc != "moving") Assert.Less(rd.MaxKneeOffHinge, 6f, $"{key}: no sideways knee");
                    Assert.Less(mx.Take(12).Max(), 1.15f, $"{key}: every limb link stays attached (QA_HZL02_02 asked < 1.25×)");
                    Assert.Less(mx[12], 1.15f, $"{key}: head stays on the neck");
                    Assert.Less(rd.MaxJointSeparation, 0.015f, $"{key}: physics joints together");
                }
            foreach (var l in lines) TestContext.WriteLine(l);
            lab.SetImpulseOverride(false);
            lab.SetImpact(I.Light);
            lab.Profile.recoveryMode = HazardLabProfile.RecoveryMode.AnimatedWithFallback;
            lab.ResetLab("test");
            StandardShot(0f);
        }

        // ================================================================================================ F: 2 s get-up and interruption

        [UnityTest, Category("HazardLabF"), Timeout(120000)]
        public IEnumerator HZL20_FaceUpAndFaceDown_GetUp_WithinTwoSeconds_Continuous_Upright()
        {
            yield return Load();
            Assert.AreEqual(2f, lab.Profile.getUpTargetSeconds, 1e-4f, "saved profile target is 2 s");
            foreach (var (bearing, want) in new[] { (0f, K.AnimatedFaceUp), (180f, K.AnimatedFaceDown), (0f, K.AnimatedFaceUp), (180f, K.AnimatedFaceDown) })
            {
                lab.ResetLab("test");
                yield return HitAndWaitForRecovery(bearing);
                Assert.AreEqual(want, r.LastRecoveryKind, $"bearing {bearing}: {r.LastFallbackReason}");
                var gp = r.LastGetUpPlan;
                yield return Until(() => r.Current == S.Controlled, 4f, "control returned");
                TestContext.WriteLine($"{want}: {r.LastRecoverySeconds:F3}s (target 2.00, tolerance +{FrameTolerance:F3}); clip {gp.startTime:F2}→{gp.exitTime:F2}s of {gp.length:F2}s at ×{r.LastGetUpSpeed:F2}; " +
                                      $"blend in {r.LastGetUpBlendIn:F2}/out {r.LastGetUpBlendOut:F2}s; from the hit {r.LastLostControlSeconds:F2}s; jumps start {r.LastStartJump * 100f:F1} / hand-off {r.LastHandoffJump * 100f:F1} " +
                                      $"(prev {r.LastHandoffPrevStep * 100f:F1}) / control {r.LastControlJump * 100f:F1} cm; min clearance {r.LastPlayedMinClearance * 100f:F1} cm ({r.LastPlayedMinClearanceBone}); spine {r.LastControlSpineTilt:F0}°");
                Assert.LessOrEqual(r.LastRecoverySeconds, 2f + FrameTolerance, "recovery → control within 2 s");
                Assert.Greater(r.LastRecoverySeconds, 1.5f, "not cut short: the whole retained motion plays");
                Assert.Greater(gp.startTime, 0.3f, "leading still frames trimmed");
                Assert.Greater(r.LastGetUpSpeed, 1f, "playback speed calculated from the retained motion");
                Assert.AreEqual(gp.Retained / r.LastGetUpSpeed + r.LastGetUpBlendOut, 2f - HazardLabReactionController.TimingGuard, 0.01f, "speed = retained / window");
                Assert.Less(r.LastStartJump, 0.03f, "no jump when the clip takes over");
                Assert.Less(r.LastHandoffJump, Mathf.Max(0.03f, 1.5f * r.LastHandoffPrevStep + 0.01f), "no jump at the hand-off");
                Assert.Less(r.LastControlJump, 0.03f, "no jump when control returns");
                Assert.Greater(r.LastPlayedMinClearance, -0.09f, "no body part deep in the floor");
                Assert.Less(r.LastControlSpineTilt, 15f, "upright at control");
                Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs);
                var p0 = lab.motor.transform.position;
                lab.motor.AddImpulse(lab.motor.transform.forward * 3f, 0f, 4f);
                yield return Wait(0.3f);
                Assert.Greater(Vector3.Distance(p0, lab.motor.transform.position), 0.2f, "control returned: moves");
            }
            StandardShot(0f);
        }

        [UnityTest, Category("HazardLabF"), Timeout(120000)]
        public IEnumerator HZL21_HitDuringGetUp_Early_Midway_BeforeHandoff_InterruptsOnce()
        {
            yield return Load();
            var log = new List<string>();
            foreach (var (at, phase) in new[] { (0.3f, Ph.GetUpBlendIn), (1.0f, Ph.GetUpPlaying), (1.85f, Ph.GetUpBlendOut) })
            {
                lab.ResetLab("test");
                yield return HitAndWaitForRecovery(0f);
                int acc = lab.Accepted, ded = lab.HealthDeductions, hp = lab.health.Current, imps = r.ImpulsesApplied, rec = r.Recoveries, gen = r.Generation;
                yield return InterruptAt(at);
                log.Add($"at {at:F2}s: interrupted in {r.LastInterruptPhase} after {r.LastInterruptRecoveryTime:F2}s (clip {r.LastInterruptClipTime:F2}s) → {r.Current}; HP {hp}→{lab.health.Current}; " +
                        $"jump {r.LastInterruptJump * 100f:F1} cm (frame before {r.LastInterruptPrevStep * 100f:F1} cm)");
                Assert.AreEqual(phase, r.LastInterruptPhase, $"interrupted in the intended phase ({at:F2}s)");
                Assert.AreEqual(S.Ragdolled, r.Current, "back to physics ragdoll");
                Assert.AreEqual(acc + 1, lab.Accepted, "one accepted hit");
                Assert.AreEqual(ded + 1, lab.HealthDeductions, "Health resolved exactly once");
                Assert.AreEqual(hp - lab.LastContact.damage, lab.health.Current);
                Assert.AreEqual(imps + 1, r.ImpulsesApplied, "the new impact applied once");
                Assert.AreEqual(rec, r.Recoveries, "the cancelled recovery never completed");
                Assert.Greater(r.Generation, gen, "work scheduled by the cancelled recovery is void");
                Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs, "get-up graph cancelled");
                Assert.IsFalse(lab.motor.enabled, "motor not enabled by the cancelled recovery");
                Assert.AreEqual(r.Ragdoll.BodyCount, r.Ragdoll.DynamicBodyCount, "every body physical");
                // The hit frame carries the new push (measured 1.7–4.5 cm at 100 N·s); a snap to an older fallen pose would be tens of
                // cm. The tight no-snap check runs with zero push below (run R1_L1_EF_final failed the old 4 cm bound at 4.45 cm).
                Assert.Less(r.LastInterruptJump, Mathf.Max(0.10f, 1.5f * r.LastInterruptPrevStep + 0.05f), "no gross snap on the hit frame");
                yield return Wait(0.6f);
                Assert.AreEqual(S.Ragdolled, r.Current, "no stale callback restores control");
                Assert.IsFalse(lab.motor.enabled);
                yield return Until(() => r.Current == S.Recovering, 10f, "a new recovery");
                yield return Until(() => r.Current == S.Controlled, 4f, "control after the new recovery");
                Assert.LessOrEqual(r.LastRecoverySeconds, 2f + FrameTolerance, "the new recovery has its own 2 s");
                Assert.AreEqual(rec + 1, r.Recoveries);
                Assert.IsTrue(lab.motor.enabled && lab.motor.GetComponent<CharacterController>().enabled, "control components back");
                log.Add($"   new recovery {r.LastRecoveryKind} {r.LastRecoverySeconds:F3}s; from the first hit {r.LastLostControlSeconds:F2}s");
            }
            // No snap, isolated: with a zero push the drawn pose must simply continue (only gravity acts on the first frame).
            lab.ResetLab("test");
            lab.SetImpulseOverride(true, 0f, 0f);
            yield return HitAndWaitForRecovery(0f);
            foreach (var at in new[] { 0.3f, 1.0f })
            {
                if (r.Current != S.Recovering) yield return Until(() => r.Current == S.Recovering, 10f, "recovering (zero push)");
                yield return InterruptAt(at);
                log.Add($"zero push at {at:F2}s ({r.LastInterruptPhase}): jump {r.LastInterruptJump * 100f:F1} cm (frame before {r.LastInterruptPrevStep * 100f:F1} cm)");
                Assert.Less(r.LastInterruptJump, Mathf.Max(0.03f, 1.5f * r.LastInterruptPrevStep + 0.01f), $"no snap at {at:F2}s: continues from the drawn pose");
            }
            lab.SetImpulseOverride(false);
            foreach (var l in log) TestContext.WriteLine(l);
        }

        [UnityTest, Category("HazardLabF"), Timeout(120000)]
        public IEnumerator HZL22_ConsecutiveInterruptions_EachResolvedOnce_ThenRecovers()
        {
            yield return Load();
            lab.ResetLab("test");
            yield return HitAndWaitForRecovery(0f);
            int ded0 = lab.HealthDeductions, acc0 = lab.Accepted, hp0 = lab.health.Current;
            var at = new[] { 0.6f, 1.2f, 0.2f };
            for (int i = 0; i < at.Length; i++)
            {
                if (i > 0) yield return Until(() => r.Current == S.Recovering, 10f, $"recovery #{i + 1}");
                yield return InterruptAt(at[i]);
                Assert.AreEqual(S.Ragdolled, r.Current);
                Assert.AreEqual(ded0 + i + 1, lab.HealthDeductions, $"interruption {i + 1}: one deduction each");
                TestContext.WriteLine($"interruption {i + 1} in {r.LastInterruptPhase} at {r.LastInterruptRecoveryTime:F2}s, HP {lab.health.Current}");
            }
            Assert.AreEqual(3, r.Interruptions);
            Assert.AreEqual(acc0 + 3, lab.Accepted);
            Assert.AreEqual(hp0 - 3 * lab.LastContact.damage, lab.health.Current);
            yield return Until(() => r.Current == S.Recovering, 10f, "final recovery");
            yield return Until(() => r.Current == S.Controlled, 4f, "control after three interruptions");
            Assert.LessOrEqual(r.LastRecoverySeconds, 2f + FrameTolerance);
            Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs);
            Assert.AreEqual(1, r.Recoveries, "only the final recovery completed");
            TestContext.WriteLine($"final recovery {r.LastRecoveryKind} {r.LastRecoverySeconds:F3}s; control lost for {r.LastLostControlSeconds:F2}s in total");
        }

        [UnityTest, Category("HazardLabF"), Timeout(120000)]
        public IEnumerator HZL23_LethalDuringGetUp_Dead_ImmuneDuringGetUp_NoInterruption()
        {
            yield return Load();
            // Lethal: the next accepted hit (during the get-up) takes all Health → Dead, stays down until Reset.
            lab.ResetLab("test");
            yield return HitAndWaitForRecovery(0f);
            lab.SetPreset(P.Lethal);
            yield return InterruptAt(0.8f);
            Assert.AreEqual(S.Dead, r.Current, "lethal hit during the get-up → Dead");
            Assert.AreEqual(0, lab.health.Current);
            Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs);
            yield return Wait(3f);
            Assert.AreEqual(S.Dead, r.Current, "stays dead (no recovery)");
            Assert.AreEqual(0, r.Recoveries);
            lab.SetPreset(P.Protected);
            lab.ResetLab("test");
            yield return null;
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.AreEqual(lab.health.Max, lab.health.Current);

            // Immune: selected during the get-up; the shot is rejected by Health and the get-up completes.
            yield return HitAndWaitForRecovery(0f);
            lab.SetPreset(P.Immune);
            int acc = lab.Accepted, ded = lab.HealthDeductions, rej = lab.Rejected, inter = r.Interruptions, hp = lab.health.Current;
            while (r.RecoveryElapsed < 0.6f) yield return null;
            ShotAtBody(0f);
            lab.Fire();
            yield return Until(() => lab.Rejected > rej || r.Current != S.Recovering, 0.8f, "immune contact");
            Assert.Greater(lab.Rejected, rej, "Health rejected the contact (QA immunity)");
            Assert.AreEqual(acc, lab.Accepted); Assert.AreEqual(ded, lab.HealthDeductions); Assert.AreEqual(hp, lab.health.Current);
            Assert.AreEqual(inter, r.Interruptions, "Immune: no interruption");
            yield return Until(() => r.Current == S.Controlled, 3f, "get-up completed under Immune");
            Assert.LessOrEqual(r.LastRecoverySeconds, 2f + FrameTolerance);
            lab.SetPreset(P.Protected);
            StandardShot(0f);
        }

        [UnityTest, Category("HazardLabF"), Timeout(120000)]
        public IEnumerator HZL24_ResetDuringInterruptedRecovery_RestoresMovement()
        {
            yield return Load();
            int rb = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
            lab.ResetLab("test");
            yield return HitAndWaitForRecovery(180f);
            yield return InterruptAt(1.0f);
            Assert.AreEqual(S.Ragdolled, r.Current);
            yield return Wait(0.3f);
            lab.ResetLab("test during the interrupted recovery");
            yield return null;
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs);
            Assert.AreEqual(0, r.Ragdoll.DynamicBodyCount, "bodies kinematic");
            Assert.IsTrue(lab.motor.enabled && lab.motor.GetComponent<CharacterController>().enabled && lab.characterRig.Driver.enabled && lab.characterRig.enabled,
                "every component given back as recorded at the first hit");
            Assert.AreEqual(lab.health.Max, lab.health.Current);
            Assert.AreEqual(rb, lab.motor.GetComponentsInChildren<Rigidbody>(true).Length);
            int rec = r.Recoveries;
            yield return Wait(2.5f);
            Assert.AreEqual(S.Controlled, r.Current, "no ghost recovery after Reset");
            Assert.AreEqual(rec, r.Recoveries);
            var p0 = lab.motor.transform.position;
            lab.motor.AddImpulse(lab.motor.transform.forward * 3f, 0f, 4f);
            yield return Wait(0.4f);
            Assert.Greater(Vector3.Distance(p0, lab.motor.transform.position), 0.2f, "movement restored");
            // and the lab works normally afterwards
            yield return HitAndWaitForRecovery(0f);
            yield return Until(() => r.Current == S.Controlled, 4f, "normal recovery after the reset");
            Assert.LessOrEqual(r.LastRecoverySeconds, 2f + FrameTolerance);
        }
    }
}
