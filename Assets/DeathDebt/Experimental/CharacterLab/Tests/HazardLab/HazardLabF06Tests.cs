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
using I = DeathDebt.Experimental.HazardLabProfile.ImpactStrength;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-F06-006 Increment E (HCD L-03/L-04, 2026-11-16), Engineering L1 tests in the Hazard Lab (CharacterLab.unity).
    /// F06-REQ-E2: Linear, Half-Moon and Cone damaging hits ragdoll the player; under the Distinct-hits rule a DISTINCT projectile
    /// can hit a downed body again, also inside the former 0.5 s window and during the get-up; one projectile damages once; fatal
    /// damage ends in Dead; Reset and "Reset tuning to original" restore a clean, reproducible state. Driven through the lab API.
    /// </summary>
    public class HazardLabF06Tests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        static readonly HazardKind[] Families = { HazardKind.Cube, HazardKind.HalfMoon, HazardKind.Cone };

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
            Assert.IsNotNull(lab.Families, "cannon families asset wired");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 5f) yield return null;
            Assert.IsTrue(r.Ready);
            lab.traceToConsole = false;
            lab.SetImpact(I.Light);
            lab.SetPreset(P.DistinctHits);
            lab.Profile.minRagdollSeconds = 1.5f;
        }

        IEnumerator Until(System.Func<bool> c, float max, string what)
        {
            float t = Time.time;
            while (!c() && Time.time - t < max) yield return null;
            Assert.IsTrue(c(), $"timed out after {max}s waiting for: {what} (state {r.Current})");
        }

        static IEnumerator Wait(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        void StandardShot()
        {
            lab.Profile.fireHeight = 1.1f; lab.Profile.fireDistance = 6f; lab.Profile.projectileSpeed = 8f; lab.Profile.fireBearing = 0f;
        }

        void ShotAtBody()
        {
            var hips = r.Ragdoll.Hips.transform.position;
            lab.Profile.fireHeight = Mathf.Clamp(hips.y - lab.motor.transform.position.y, 0.3f, 1.1f);
            lab.Profile.fireDistance = 1.2f; lab.Profile.projectileSpeed = 20f; lab.Profile.fireBearing = 0f;
        }

        int Dmg(HazardKind k) => lab.Families.For(k).damage;

        [UnityTest, Category("HazardLabF06")]
        public IEnumerator F06_E2_01_EachFamily_UprightHit_Ragdolls_WithItsOwnDamage()
        {
            yield return Load();
            foreach (var k in Families)
            {
                lab.SelectFamily(k);
                lab.ResetLab("test " + k);
                yield return Wait(0.3f);
                int hp0 = lab.health.Current, imp0 = r.ImpulsesApplied;
                StandardShot();
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 4f, k + " knockdown");
                Assert.AreEqual(Dmg(k), hp0 - lab.health.Current, k + ": one hit, the family's damage");
                Assert.AreEqual(1, lab.CycleAccepted, k + ": one accepted hit");
                Assert.AreEqual(imp0 + 1, r.ImpulsesApplied, k + ": one push");
                Assert.AreEqual(k, lab.Profile.ImpulseFamily, k + ": push used this family");
            }
            lab.ResetLab("test end");
        }

        [UnityTest, Category("HazardLabF06")]
        public IEnumerator F06_E2_02_EachFamily_SecondDistinctShot_WhileDown_InsideFormerWindow_DamagesOnce()
        {
            yield return Load();
            lab.SetIFrameWindow(0.5f); // TNC-F06-007 (disclosed): the lab now defaults to the HCD's 0.10 s window; this test keeps its original premise, the production 0.5 s window.
            foreach (var k in Families)
            {
                lab.SelectFamily(k);
                lab.ResetLab("test " + k);
                yield return Wait(0.3f);
                int hp0 = lab.health.Current;
                StandardShot();
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 4f, k + " knockdown");
                float firstHit = lab.Ledger[0].firstContactTime;
                ShotAtBody();
                lab.Fire();
                yield return Until(() => lab.CycleAccepted >= 2 || Time.time - firstHit > 1.5f, 2f, k + " second contact");
                var second = lab.Ledger.Count > 1 ? lab.Ledger[1] : null;
                string ledger = string.Join(" | ", lab.Ledger.Select(x => $"#{x.serial} {x.result} t={x.firstContactTime:F2}"));
                Assert.IsNotNull(second, k + ": second shot recorded");
                Assert.AreEqual(2, lab.CycleAccepted, k + ": second distinct shot accepted: " + ledger);
                Assert.Less(second.firstContactTime - firstHit, 0.5f, k + ": second hit landed inside the former 0.5 s window: " + ledger);
                Assert.GreaterOrEqual(lab.CycleDistinctHits, 1, k + ": the distinct-projectile rule was used");
                Assert.AreEqual(0, lab.CycleIFrameRejected, k + ": no window rejection");
                Assert.AreEqual(2 * Dmg(k), hp0 - lab.health.Current, k + ": exactly two damages");
                Assert.AreEqual(lab.CycleAccepted, lab.CycleDeductions, k + ": one deduction per accepted projectile");
                Assert.AreEqual(0.5f, lab.health.invulnerabilitySeconds, 1e-4f, "window length unchanged");
            }
            lab.ResetLab("test end");
        }

        [UnityTest, Category("HazardLabF06")]
        public IEnumerator F06_E2_03_MixedFamilies_HitDuringGetUp_Interrupts_OneDamageEach()
        {
            yield return Load();
            lab.Profile.minRagdollSeconds = 0.6f;
            lab.SelectFamily(HazardKind.Cube);
            lab.ResetLab("test");
            yield return Wait(0.3f);
            int hp0 = lab.health.Current, int0 = r.Interruptions;
            StandardShot();
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 4f, "knockdown");
            yield return Until(() => r.Current == S.Recovering, 8f, "get-up");
            while (r.Current == S.Recovering && r.RecoveryElapsed < 0.3f) yield return null;   // same timing pattern as HazardLabR1Tests.InterruptAt
            Assert.AreEqual(S.Recovering, r.Current, "still getting up when the Cone is fired");
            lab.SelectFamily(HazardKind.Cone);
            ShotAtBody();
            lab.Fire();
            yield return Until(() => r.Interruptions > int0 || r.Current == S.Controlled, 4f, "Cone contact during the get-up");
            string ledger = string.Join(" | ", lab.Ledger.Select(x => $"#{x.serial} {x.result}"));
            Assert.AreEqual(int0 + 1, r.Interruptions, "the get-up was interrupted: " + ledger);
            Assert.AreEqual(Dmg(HazardKind.Cube) + Dmg(HazardKind.Cone), hp0 - lab.health.Current, "one Linear + one Cone damage: " + ledger);
            Assert.AreEqual(HazardKind.Cone, lab.Profile.ImpulseFamily, "the interrupting push used the Cone tuning");
            yield return Until(() => r.Current == S.Controlled, 14f, "control returns after the second get-up");
            lab.ResetLab("test end");
        }

        [UnityTest, Category("HazardLabF06")]
        public IEnumerator F06_E2_04_FatalDistinctHit_EndsDead_FurtherShotsDoNothing_ResetRestores()
        {
            yield return Load();
            lab.SelectFamily(HazardKind.HalfMoon);
            lab.Families.halfMoon.damage = 60;
            lab.ResetLab("test");
            yield return Wait(0.3f);
            StandardShot();
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 4f, "knockdown");
            ShotAtBody();
            lab.Fire();
            yield return Until(() => r.Current == S.Dead, 3f, "dead after the second 60 HP hit");
            Assert.AreEqual(0, lab.health.Current);
            int dmg = lab.CycleDamageHp;
            ShotAtBody();
            lab.Fire();
            yield return Wait(0.8f);
            Assert.AreEqual(dmg, lab.CycleDamageHp, "no damage after death");
            Assert.AreEqual(S.Dead, r.Current);
            lab.ResetTuningToOriginal();
            Assert.AreEqual(25, lab.Families.halfMoon.damage, "tuning restored to the saved original");
            lab.ResetLab("test");
            yield return Wait(0.3f);
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.AreEqual(lab.health.Max, lab.health.Current, "Health full after Reset");
            Assert.AreEqual(0, lab.CycleDistinctHits);
        }

        [UnityTest, Category("HazardLabF06")]
        public IEnumerator F06_E2_06_CannonsTab_Draws_WithoutGuiErrors_AndReturnsToImpactTab()
        {
            yield return Load();
            lab.SetTab(HazardLabController.PanelTab.Cannons);
            lab.SelectFamily(HazardKind.Cone);
            for (int i = 0; i < 10; i++) yield return null;   // any OnGUI exception logs an error, which fails this test
            Assert.AreEqual(HazardLabController.PanelTab.Cannons, lab.Tab);
            lab.DisableFamilies();
            lab.SetTab(HazardLabController.PanelTab.ImpactTest);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsFalse(lab.Profile.FamilyActive);
        }

        [UnityTest, Category("HazardLabF06")]
        public IEnumerator F06_E2_05_DefaultsUnchanged_FamiliesOff_ProtectedStillBlocksWhileDown()
        {
            yield return Load();
            lab.DisableFamilies();
            lab.SetPreset(P.Protected);
            Assert.IsFalse(lab.Profile.FamilyActive);
            Assert.AreEqual(100f, lab.Profile.EffectiveImpulse, 1e-3f, "families off: Light preset push");
            Assert.AreEqual(P.Protected, lab.profile.preset, "the saved profile default is still Protected");
            lab.ResetLab("test");
            yield return Wait(0.3f);
            StandardShot();
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 4f, "knockdown");
            ShotAtBody();
            lab.Fire();
            yield return Wait(0.6f);
            Assert.AreEqual(1, lab.CycleAccepted, "Protected: a shot while down never reaches Health");
            Assert.GreaterOrEqual(lab.CycleBlocked, 1);
            Assert.AreEqual(0, lab.CycleDistinctHits);
            lab.ResetLab("test end");
        }
    }
}
