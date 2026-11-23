using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;
using P = DeathDebt.Experimental.HazardLabProfile.HitPreset;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-HAZLAB-01 Engineering L1 (supporting evidence only: motion thresholds do not prove articulation; QA inspects Play Mode).
    /// Loads the SAVED CharacterLab scene and fires real Cube hazards through HazardRegistry.Launch; no reaction is ever called
    /// directly. Two categories so each launch stays well under 120 s (QA-003).
    /// </summary>
    public class HazardLabTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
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
            Assert.IsNotNull(lab, "CharacterLab has no Hazard Lab (Death Debt ▸ Character Lab ▸ Add or Update Hazard Lab In Active Scene)");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 5f) yield return null;
            Assert.IsTrue(r.Ready, "ragdoll never built on the worn body");
            lab.traceToConsole = false;
        }

        IEnumerator Until(System.Func<bool> c, float max, string what)
        {
            float t = Time.time;
            while (!c() && Time.time - t < max) yield return null;
            Assert.IsTrue(c(), $"timed out after {max}s waiting for: {what} (state {r.Current})");
        }

        static IEnumerator Wait(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        int RigidbodiesUnderPlayer => lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
        int JointsUnderPlayer => lab.motor.GetComponentsInChildren<CharacterJoint>(true).Length;
        int CollidersUnderPlayer => lab.motor.GetComponentsInChildren<Collider>(true).Length;
        CharacterController Cc => lab.motor.GetComponent<CharacterController>();

        // ------------------------------------------------------------------------------------------------ category A

        [UnityTest, Category("HazardLabA")]
        public IEnumerator HZL00_SavedScene_OpensWithActorProfileAndControls()
        {
            yield return Load();
            Assert.AreEqual(1, Object.FindObjectsByType<HazardLabController>(FindObjectsSortMode.None).Length, "one lab");
            Assert.AreEqual(1, Object.FindObjectsByType<PlayerCharacterRig>(FindObjectsSortMode.None).Length, "one character rig");
            Assert.AreEqual(1, Object.FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None).Length, "one Health");
            Assert.AreEqual(1, lab.motor.GetComponentsInChildren<PlayerBodyPresenter>(true).Length, "one worn body");
            Assert.IsFalse(Object.FindFirstObjectByType<CharacterLabController>().wearOnPlayer, "lineup controller must not dress the player");
            Assert.AreEqual(4, lab.characterRig.OutfitId, "baseline outfit CV04");
            Assert.IsNotNull(lab.profile, "saved profile");
            Assert.AreEqual("CubeHazard", lab.profile.hazard.name);
            Assert.AreEqual(P.Protected, lab.Profile.preset, "default preset");
            Assert.AreEqual("Movement_V1_SyntyStaging", lab.motor.feel.name);
            Assert.IsTrue(lab.HandlerInstalled, "lab owns the hit handler");
            Assert.IsNull(lab.HandlerConflict);
            Assert.AreEqual(11, r.Ragdoll.BodyCount);
            Assert.AreEqual(10, r.Ragdoll.JointCount);
            Assert.AreEqual(0, r.Ragdoll.DynamicBodyCount, "kinematic while in control");
            Assert.AreEqual(4, lab.stations.Length);
            Assert.IsTrue(lab.gameplayCamera.enabled && !lab.observer.Camera.enabled && lab.View == HazardLabController.ViewMode.Gameplay, "Gameplay (MovementV1) view on by default");
            Assert.IsTrue(lab.TraceLines.Any(l => l.Contains("no RunStateMachine / MinigameContractHost")), "no progression writers");
        }

        [UnityTest, Category("HazardLabA")]
        public IEnumerator HZL01_NonlethalHit_OneDeduction_OneImpulse_Ragdoll_Recovers_MotorResponds()
        {
            yield return Load();
            lab.ResetLab("test");
            yield return Wait(0.2f);
            int acc = lab.Accepted, ded = lab.HealthDeductions, imp = r.ImpulsesApplied, hp = lab.health.Current;
            var hips0 = r.Ragdoll.Hips.transform.position;
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
            Assert.AreEqual(acc + 1, lab.Accepted, "one accepted hit");
            Assert.AreEqual(ded + 1, lab.HealthDeductions, "one Health deduction");
            Assert.AreEqual(imp + 1, r.ImpulsesApplied, "one initial impulse");
            Assert.AreEqual(hp - 20, lab.health.Current, "Cube damage 20");
            Assert.AreEqual(11, r.Ragdoll.DynamicBodyCount, "every body dynamic");
            Assert.IsFalse(lab.motor.enabled || Cc.enabled, "motor and capsule off while ragdolled");
            Assert.AreEqual(0, lab.registry.ActiveHazards.Count, "accepted shot consumed");
            int rec = r.Recoveries;
            float maxMove = 0f;
            while (r.Current == S.Ragdolled) { maxMove = Mathf.Max(maxMove, Vector3.Distance(hips0, r.Ragdoll.Hips.transform.position)); yield return null; }
            Assert.Greater(maxMove, 0.3f, "hips moved");
            float knee = r.Ragdoll.Parts.Where(p => p.name.StartsWith("LowerLeg") || p.name.StartsWith("UpperLeg")).Max(p => p.maxArticulation);
            Assert.Greater(knee, 10f, "legs articulated (deg)");
            Assert.Less(r.Ragdoll.MaxJointSeparation, 0.05f, "joints stay together (m)");
            yield return Until(() => r.Current == S.Controlled, 14f, "recovered (animated get-up ~6 s)");
            Assert.AreEqual(acc + 1, lab.Accepted, "still one accepted hit");
            Assert.AreEqual(rec + 1, r.Recoveries, "one recovery");
            Assert.IsTrue(lab.motor.enabled && Cc.enabled, "control returned");
            Assert.AreEqual(0, r.Ragdoll.DynamicBodyCount);
            var p0 = lab.motor.transform.position;
            lab.motor.AddImpulse(lab.motor.transform.forward * 3f, 0f, 4f);
            yield return Wait(0.5f);
            Assert.Greater(Vector3.Distance(p0, lab.motor.transform.position), 0.2f, "motor moves the actor again");
        }

        [UnityTest, Category("HazardLabA")]
        public IEnumerator HZL03_Immune_NoDamage_NoRagdoll_ShotFliesOn()
        {
            yield return Load();
            bool baseInv = lab.health.Invulnerable;
            lab.SetPreset(P.Immune);
            lab.ResetLab("test");
            yield return Wait(0.2f);
            int ded = lab.HealthDeductions, rej = lab.Rejected;
            var h = lab.Fire();
            yield return Wait(1.3f);
            Assert.AreEqual(S.Controlled, r.Current, "no ragdoll");
            Assert.AreEqual(ded, lab.HealthDeductions, "no damage");
            Assert.AreEqual(lab.health.Max, lab.health.Current);
            Assert.Greater(lab.Rejected, rej, "contact was rejected");
            Assert.IsTrue(h.IsActive, "rejected shot flies on (production rule)");
            lab.SetPreset(P.Protected);
            Assert.AreEqual(baseInv, lab.health.Invulnerable, "QA immunity back to the recorded value");
        }

        [UnityTest, Category("HazardLabA")]
        public IEnumerator HZL04_Protected_ShotWhileDown_Blocked_RemovedOrFliesOnPerPolicy()
        {
            yield return Load();
            lab.SetPreset(P.Protected);
            lab.SetBlockedShots(HazardLabProfile.BlockedShotPolicy.Remove);
            lab.Profile.minRagdollSeconds = 5f; // keep the body down while the follow-up shots fly
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
            yield return Wait(0.9f);
            int ded = lab.HealthDeductions, blk = lab.Blocked, rem = lab.BlockedRemoved;
            lab.Profile.fireHeight = 0.35f; // a lying body is low (the cube must still clear the floor)
            lab.Profile.fireDistance = 3f;
            var h2 = lab.Fire();
            yield return Until(() => lab.Blocked > blk, 2.5f, "second shot blocked");
            Assert.AreEqual(ded, lab.HealthDeductions, "Health untouched while down");
            Assert.AreEqual(rem + 1, lab.BlockedRemoved, "Remove policy removes it");
            Assert.IsFalse(h2.IsActive, "removed shot is gone");
            // FlyOn: the next blocked shot stays active
            lab.SetBlockedShots(HazardLabProfile.BlockedShotPolicy.FlyOn);
            blk = lab.Blocked;
            var h3 = lab.Fire();
            yield return Until(() => lab.Blocked > blk, 2.5f, "third shot blocked");
            Assert.IsTrue(h3.IsActive, "FlyOn keeps the blocked shot in flight");
            Assert.AreEqual(ded, lab.HealthDeductions, "still no damage");
            lab.Profile.fireHeight = 1.1f;
            lab.Profile.fireDistance = 6f;
            lab.Profile.minRagdollSeconds = 1.2f;
            lab.SetBlockedShots(HazardLabProfile.BlockedShotPolicy.Remove);
        }

        [UnityTest, Category("HazardLabA")]
        public IEnumerator HZL06_Reset_FromEveryState()
        {
            yield return Load();
            lab.Profile.blendSeconds = 1.5f; // widen the Recovering window
            foreach (var target in new[] { S.Controlled, S.Ragdolled, S.Recovering, S.Dead })
            {
                lab.SetPreset(target == S.Dead ? P.Lethal : P.Protected);
                lab.ResetLab("test");
                yield return Wait(0.2f);
                if (target != S.Controlled)
                {
                    lab.Fire();
                    yield return Until(() => r.Current == target, target == S.Recovering ? 9f : 3f, target.ToString());
                }
                lab.ResetLab("reset from " + target);
                yield return null;
                Assert.AreEqual(S.Controlled, r.Current, $"from {target}");
                Assert.AreEqual(0, r.Ragdoll.DynamicBodyCount, $"bodies kinematic ({target})");
                Assert.IsTrue(r.Ragdoll.Parts.All(p => p.body.linearVelocity == Vector3.zero || p.body.isKinematic), $"velocities cleared ({target})");
                Assert.AreEqual(0, lab.registry.ActiveHazards.Count, $"no live hazards ({target})");
                Assert.AreEqual(lab.health.Max, lab.health.Current, $"Health full ({target})");
                Assert.IsTrue(lab.motor.enabled && Cc.enabled && lab.characterRig.enabled && lab.characterRig.Driver.enabled, $"components back ({target})");
                Assert.AreEqual(HazardLabController.ViewMode.Gameplay, lab.View, $"camera view kept ({target})");
                Assert.Less(Vector3.Distance(lab.motor.transform.position, lab.restart.spawnPoint.position), 0.05f, $"at spawn ({target})");
                Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs, $"no get-up graph left ({target})");
                Assert.AreEqual(HazardLabReactionController.RecoveryPhase.None, r.Phase, $"no recovery phase left ({target})");
            }
            lab.SetPreset(P.Protected);
            Assert.IsNull(lab.health.DamageResolver, "lethal resolver removed (recorded value was none)");
        }

        // ------------------------------------------------------------------------------------------------ category B

        [UnityTest, Category("HazardLabB")]
        public IEnumerator HZL02_Unprotected_RehitWhileDown_ReachesHealthOnce_ExtraImpulse()
        {
            yield return Load();
            lab.SetPreset(P.Unprotected);
            lab.Profile.minRagdollSeconds = 5f; // keep the body down while the follow-up shot flies
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
            yield return Wait(0.8f); // past the 0.5 s i-frames
            int ded = lab.HealthDeductions, imp = r.ImpulsesApplied, acc = lab.Accepted;
            lab.Profile.fireHeight = 0.35f;
            lab.Profile.fireDistance = 3f;
            var h = lab.Fire(); // flies low through several body colliders
            yield return Until(() => lab.Accepted > acc, 2.5f, "re-hit accepted");
            yield return Wait(0.3f);
            Assert.AreEqual(acc + 1, lab.Accepted, "one acceptance for one shot touching several bones");
            Assert.AreEqual(ded + 1, lab.HealthDeductions, "one deduction");
            Assert.AreEqual(imp + 1, r.ImpulsesApplied, "one extra impulse");
            Assert.IsFalse(h.IsActive, "consumed on acceptance");
            lab.Profile.fireHeight = 1.1f;
            lab.Profile.fireDistance = 6f;
            lab.Profile.minRagdollSeconds = 1.2f;
            lab.SetPreset(P.Protected);
        }

        [UnityTest, Category("HazardLabB")]
        public IEnumerator HZL05_Lethal_StaysDeadPastTimeout_UntilReset()
        {
            yield return Load();
            lab.Profile.maxRagdollSeconds = 2f;
            lab.SetPreset(P.Lethal);
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.Fire();
            yield return Until(() => r.Current == S.Dead, 3f, "dead");
            Assert.IsTrue(lab.health.IsDefeated);
            int rec = r.Recoveries;
            yield return Wait(3.5f);
            Assert.AreEqual(S.Dead, r.Current, "still dead after timeout + margin");
            Assert.AreEqual(rec, r.Recoveries, "no recovery");
            Assert.IsFalse(lab.motor.enabled, "no control while dead");
            lab.ResetLab("test");
            yield return null;
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.IsFalse(lab.health.IsDefeated);
            lab.SetPreset(P.Protected);
        }

        [UnityTest, Category("HazardLabB")]
        public IEnumerator HZL07_FiveCycles_CountsStable_HandlerNeverRewrapped()
        {
            yield return Load();
            lab.SetPreset(P.Protected);
            lab.ResetLab("test");
            yield return Wait(0.2f);
            int rb = RigidbodiesUnderPlayer, joints = JointsUnderPlayer, cols = CollidersUnderPlayer, installs = lab.HandlerInstalls, builds = r.RagdollBuilds;
            for (int i = 0; i < 5; i++)
            {
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll " + i);
                yield return Wait(0.3f);
                lab.ResetLab("cycle " + i);
                yield return Wait(0.2f);
            }
            Assert.AreEqual(rb, RigidbodiesUnderPlayer, "Rigidbody count");
            Assert.AreEqual(joints, JointsUnderPlayer, "joint count");
            Assert.AreEqual(cols, CollidersUnderPlayer, "collider count");
            Assert.AreEqual(builds, r.RagdollBuilds, "ragdoll built once");
            Assert.AreEqual(installs, lab.HandlerInstalls, "hit handler never re-installed / re-wrapped");
            Assert.IsTrue(lab.HandlerInstalled);
            Assert.AreEqual(1, lab.motor.GetComponentsInChildren<PlayerBodyPresenter>(true).Length, "one body");
        }

        [UnityTest, Category("HazardLabB")]
        public IEnumerator HZL08_AirborneHit_CarriesMomentum_MotorOffThroughout()
        {
            yield return Load();
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.Profile.fireHeight = 1.6f;
            lab.Fire();
            yield return Wait(0.5f);
            // Jump forward, along the shot line (still hit), so the contact happens moving and in the air.
            lab.motor.AddImpulse(lab.motor.transform.forward * 2f, 4.5f, 4f);
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
            Assert.Greater(r.LastImpact.actorVelocity.magnitude, 0.3f, $"moving/airborne velocity captured at contact {r.LastImpact.actorVelocity}");
            bool alwaysOff = true;
            while (r.Current == S.Ragdolled)
            {
                alwaysOff &= !lab.motor.enabled && !Cc.enabled;
                yield return null;
            }
            Assert.IsTrue(alwaysOff, "motor and capsule stayed off for the whole ragdoll");
            yield return Until(() => r.Current == S.Controlled, 14f, "recovered (animated get-up ~6 s)");
            lab.Profile.fireHeight = 1.1f;
        }

        [UnityTest, Category("HazardLabB")]
        public IEnumerator HZL09_Bays_RecoverOnlyIntoClearSpace()
        {
            yield return Load();
            lab.SetPreset(P.Protected);
            for (int s = 1; s <= 3; s++)
            {
                lab.SetStation(s);
                yield return Wait(0.3f);
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll at " + lab.StationName);
                yield return Until(() => r.Current == S.Controlled, 16f, "recovered at " + lab.StationName);
                var cc = Cc;
                var feet = lab.motor.transform.position;
                Assert.IsTrue(RecoveryPlacement.CapsuleClear(feet, cc.height, cc.radius, RecoveryPlacement.IgnoreActor(lab.motor.transform)),
                    $"{lab.StationName}: standing capsule clear after recovery ({r.LastRecovery.method} {r.LastRecovery.note})");
                if (s == 3) Assert.IsTrue(r.LastRecovery.Relocated, "low ceiling: the stand-up spot was moved out of the alcove");
            }
            lab.SetStation(0);
        }

        [UnityTest, Category("HazardLabB")]
        public IEnumerator HZL10_Lifecycle_OutfitChange_LabDisable_RestoresEverything()
        {
            yield return Load();
            lab.ResetLab("test");
            yield return Wait(0.2f);
            int builds = r.RagdollBuilds;
            lab.characterRig.Wear(5);
            yield return Until(() => r.Ready && r.RagdollBuilds == builds + 1, 2f, "ragdoll on CV05");
            yield return null;
            Assert.AreEqual(1, lab.motor.GetComponentsInChildren<PlayerBodyPresenter>(true).Length, "old body gone");
            Assert.AreEqual(1, lab.motor.GetComponentsInChildren<RuntimeRagdollRig>(true).Length, "one ragdoll");
            Assert.AreEqual(11, RigidbodiesUnderPlayer);
            // hit on the new outfit, then disable the lab mid-ragdoll
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll CV05");
            bool inv = lab.health.Invulnerable;
            lab.enabled = false; // the lab's two components; Health, the registry and the rig stay on
            r.enabled = false;
            yield return null;
            Assert.IsTrue(lab.motor.enabled && Cc.enabled, "components restored when the lab turns off");
            Assert.AreEqual(0, lab.motor.GetComponentsInChildren<Rigidbody>(true).Count(b => !b.isKinematic), "bodies kinematic");
            Assert.IsTrue(lab.restart.GameplayKeyEnabled, "R key flag restored");
            Assert.IsTrue(lab.gameplayCamera.enabled && !lab.observer.Camera.enabled, "cameras restored");
            Assert.IsTrue(lab.registry.HitHandler != null && lab.registry.HitHandler.Target == (object)lab.health, "hit handler given back to Health");
            Assert.AreEqual(inv, lab.health.Invulnerable);
            r.enabled = true;
            lab.enabled = true;
            yield return null;
            Assert.IsTrue(lab.HandlerInstalled, "re-installed on enable");
            lab.ResetLab("test");
            lab.characterRig.Wear(4);
            yield return Until(() => r.Ready && lab.characterRig.OutfitId == 4, 2f, "back on CV04");
        }
    }
}
