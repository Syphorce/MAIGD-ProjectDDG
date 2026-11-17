using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;
using Ph = DeathDebt.Experimental.HazardLabReactionController.RecoveryPhase;
using P = DeathDebt.Experimental.HazardLabProfile.HitPreset;
using I = DeathDebt.Experimental.HazardLabProfile.ImpactStrength;
using Tab = DeathDebt.Experimental.HazardLabController.PanelTab;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-HAZLAB-UX-01 Engineering L1 (supporting evidence; UX acceptance is the HCD's). Saved CharacterLab scene, real Cube shots,
    /// public lab API only. G = panel layout, readability and saved profile. H = repeat-hit volley, knockdown hold, i-frames.
    /// Each category stays under 120 s (QA-003).
    /// </summary>
    public class HazardLabUXTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        HazardLabController lab;
        HazardLabReactionController r;
        int controlReturns;
        bool prevMotor;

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
            while (!c() && Time.time - t < max) { Sample(); yield return null; }
            Assert.IsTrue(c(), $"timed out after {max}s waiting for: {what} (state {r.Current}, phase {r.Phase})");
        }

        IEnumerator Wait(float s) { float t = Time.time; while (Time.time - t < s) { Sample(); yield return null; } }

        /// <summary>Counts motor off→on transitions (control returning).</summary>
        void Sample()
        {
            bool m = lab.motor.enabled;
            if (m && !prevMotor) controlReturns++;
            prevMotor = m;
        }

        void StartCounting() { controlReturns = 0; prevMotor = lab.motor.enabled; }

        bool VolleySettled => !lab.VolleyActive && lab.registry.ActiveHazards.Count == 0;

        // ------------------------------------------------------------------------------------------------ G: panel

#if UNITY_EDITOR
        static uint resW, resH;
        static bool resSaved;

        [TearDown]
        public void RestoreResolution()
        {
            if (resSaved) { PlayModeWindow.SetCustomRenderingResolution(resW, resH, "HazLabTest"); resSaved = false; }
        }

        IEnumerator Resolution(uint w, uint h)
        {
            if (!resSaved) { PlayModeWindow.GetRenderingResolution(out resW, out resH); resSaved = true; }
            PlayModeWindow.SetCustomRenderingResolution(w, h, "HazLabTest");
            float t = Time.realtimeSinceStartup;
            while ((Screen.width != w || Screen.height != h) && Time.realtimeSinceStartup - t < 3f) yield return null;
            Assert.AreEqual((int)w, Screen.width, "Game view width");
            Assert.AreEqual((int)h, Screen.height, "Game view height");
            yield return Repaints();
        }

        IEnumerator Repaints()
        {
            int r0 = lab.PanelRepaints;
            float t = Time.realtimeSinceStartup;
            while (lab.PanelRepaints < r0 + 3 && Time.realtimeSinceStartup - t < 3f) yield return null;
            Assert.GreaterOrEqual(lab.PanelRepaints, r0 + 3, "the panel was not repainted (is the Game view visible?)");
        }

        static readonly string[] MainControls =
        {
            "badge", "tab_impact", "tab_recovery", "tab_advanced", "override", "impulse_slider", "field_impulse", "quick_400", "light", "heavy",
            "origin_front", "origin_back", "row_dist", "row_height", "row_speed", "fire", "reset", "replay", "lasthit", "volley", "counters", "save",
        };
        static readonly string[] RecoveryControls = { "bar_hold", "bar_getup", "row_hold", "hold_restart", "row_getup" };

        [UnityTest, Category("HazardLabG")]
        public IEnumerator HZL30_Panel_ImpactTabDefault_MainControlsVisibleWithoutScroll_1080p_900p()
        {
            yield return Load();
            Assert.AreEqual(Tab.ImpactTest, lab.Tab, "Impact Test is the default tab");
            foreach (var res in new[] { new Vector2Int(1920, 1080), new Vector2Int(1600, 900) })
            {
                yield return Resolution((uint)res.x, (uint)res.y);
                string at = $"{res.x}x{res.y}";
                var panel = lab.LayoutRects["panel"];
                Assert.LessOrEqual(panel.width, Screen.width * 0.5f + 1f, $"panel ≤ half the Game view ({at})");
                Assert.GreaterOrEqual(panel.xMin, Screen.width * 0.5f - 1f, $"left half of the view clear for the character ({at})");
                Assert.AreEqual(res.y / 1080f, lab.PanelScale, 0.01f, $"scale follows the view height ({at})");
                Assert.GreaterOrEqual(lab.SmallestFontPx, res.y >= 1080 ? 14 : 12, $"smallest font (R1: 11 px everywhere) ({at})");
                Assert.IsTrue(lab.TabContentFits, $"Impact Test content fits without scrolling ({at})");
                foreach (var k in MainControls) Assert.IsTrue(lab.IsVisibleWithoutScroll(k), $"'{k}' visible without scrolling ({at})");
                Assert.GreaterOrEqual(lab.LayoutRects["fire"].height, 40f * lab.PanelScale, $"Fire is a large target ({at})");

                lab.SetTab(Tab.Recovery);
                yield return Repaints();
                Assert.IsTrue(lab.TabContentFits, $"Recovery content fits ({at})");
                foreach (var k in RecoveryControls) Assert.IsTrue(lab.IsVisibleWithoutScroll(k), $"Recovery '{k}' visible ({at})");
                lab.SetTab(Tab.Advanced);
                yield return Repaints();
                Assert.IsTrue(lab.IsVisibleWithoutScroll("badge"), $"state badge stays on every tab ({at})");
                lab.SetTab(Tab.ImpactTest);
                yield return Repaints();

                // QA D-UX-QA-02: the longest badge (knocked down + i-frames showing) must fit beside the HP text.
                lab.SetIFrameWindow(0.5f); // TNC-F06-007 (disclosed): the lab now defaults to the HCD's 0.10 s window; this test keeps its original premise, the production 0.5 s window.
                lab.ResetLab("badge check");
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 3f, "knockdown");
                lab.SetTab(Tab.Recovery);
                yield return Repaints();
                Assert.IsTrue(lab.health.IsImmune, "i-frames still showing in the badge");
                Assert.IsTrue(lab.BadgeFits, $"badge state + HP text fit ({at})");
                lab.SetTab(Tab.ImpactTest);
                lab.ResetLab("badge check end");
                yield return Repaints();
            }
            RestoreResolution();
        }

        [UnityTest, Category("HazardLabG")]
        public IEnumerator HZL31_SaveToProfile_PersistsPanelValues_AssetRestoredAfter()
        {
            yield return Load();
            string path = AssetDatabase.GetAssetPath(lab.profile);
            var original = System.IO.File.ReadAllBytes(path);
            try
            {
                Assert.IsFalse(lab.profile.impulseOverride, "precondition: saved profile has override off");
                lab.ApplyRepeatHitSetup();
                Assert.AreEqual(P.Unprotected, lab.Profile.preset);
                Assert.IsTrue(lab.Profile.impulseOverride);
                Assert.AreEqual(400f, lab.Profile.impactImpulse);
                Assert.AreEqual(400f, lab.Profile.EffectiveImpulse);
                Assert.AreEqual(180f, Mathf.Abs(lab.Profile.fireBearing), 0.01f, "setup shoots from Back (floor room)");
                Assert.IsTrue(lab.Profile.rehitRestartsHold);
                Assert.IsFalse(lab.Profile.pushOnIFrameRejected, "the i-frame push option is never switched on by the setup");
                lab.Profile.volleyShots = 4; lab.Profile.volleySpacing = 0.75f; lab.Profile.minRagdollSeconds = 1.6f;
                lab.Profile.getUpTargetSeconds = 3f; lab.Profile.uiScale = 1.2f; lab.Profile.panelWidth = 700f;
                Assert.IsFalse(lab.profile.impulseOverride, "panel edits go to the runtime copy until saved");
                lab.SaveToProfile();
                var a = lab.profile;
                Assert.IsTrue(a.impulseOverride && a.impactImpulse == 400f && a.preset == P.Unprotected && a.volleyShots == 4 && Mathf.Approximately(a.volleySpacing, 0.75f) &&
                              Mathf.Approximately(a.minRagdollSeconds, 1.6f) && Mathf.Approximately(a.getUpTargetSeconds, 3f) && Mathf.Approximately(a.uiScale, 1.2f) &&
                              Mathf.Approximately(a.panelWidth, 700f) && a.rehitRestartsHold, "asset holds the saved values");
                string text = System.IO.File.ReadAllText(path);
                StringAssert.Contains("impactImpulse: 400", text);
                StringAssert.Contains("impulseOverride: 1", text);
                StringAssert.Contains("volleySpacing: 0.75", text);
                var next = Object.Instantiate(a); // what the next Play session's runtime copy starts from
                Assert.AreEqual(400f, next.EffectiveImpulse);
                Object.Destroy(next);
            }
            finally
            {
                System.IO.File.WriteAllBytes(path, original);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            Assert.IsTrue(System.IO.File.ReadAllBytes(path).SequenceEqual(original), "profile asset restored byte for byte");
        }
#endif

        // ------------------------------------------------------------------------------------------------ H: repeat hits

        [UnityTest, Category("HazardLabH")]
        public IEnumerator HZL33_Volley3_Unprotected_ThreeDistinctShots_CountedSeparately_HoldRestarts_ControlOnce()
        {
            yield return Load();
            lab.SetIFrameWindow(0.5f); // TNC-F06-007 (disclosed): the lab now defaults to the HCD's 0.10 s window; this test keeps its original premise, the production 0.5 s window.
            lab.ApplyRepeatHitSetup();
            Assert.AreEqual(3, lab.Profile.volleyShots, "default volley size");
            Assert.AreEqual(0.5f, lab.health.invulnerabilitySeconds, 1e-4f, "production i-frames untouched");
            lab.ResetLab("test");
            yield return Wait(0.2f);
            int restarts0 = r.HoldRestarts, inter0 = r.Interruptions, rec0 = r.Recoveries, hp0 = lab.health.Current;
            StartCounting();
            lab.FireVolley();
            yield return Until(() => r.Current != S.Controlled, 3f, "knockdown");
            yield return Until(() => VolleySettled, 6f, "all three shots resolved");
            yield return Until(() => r.Current == S.Controlled, 15f, "control back");
            yield return Wait(0.3f);

            Assert.AreEqual(3, lab.CycleFired, "three shots fired");
            Assert.AreEqual(3, lab.Ledger.Select(x => x.serial).Distinct().Count(), "three distinct projectiles");
            Assert.IsTrue(lab.Ledger.All(x => x.contacts >= 1), "every shot touched the body: " + string.Join(" | ", lab.Ledger.Select(x => $"#{x.serial} {x.result}")));
            Assert.AreEqual(3, lab.CyclePhysicalContacts, "physical contacts counted once per projectile");
            Assert.AreNotEqual(S.Controlled, lab.Ledger[1].stateAtContact, "shot 2 hit the knocked-down body");
            Assert.AreNotEqual(S.Controlled, lab.Ledger[2].stateAtContact, "shot 3 hit the knocked-down body");
            Assert.AreEqual(3, lab.CycleAccepted, "spacing 0.6 s > 0.5 s i-frames: Health accepts each shot");
            Assert.AreEqual(0, lab.CycleIFrameRejected);
            Assert.AreEqual(60, lab.CycleDamageHp, "20 HP per accepted shot");
            Assert.AreEqual(hp0 - 60, lab.health.Current);
            Assert.AreEqual(3, lab.CycleImpulses, "one impulse per accepted shot");
            Assert.AreEqual(2, (r.HoldRestarts - restarts0) + (r.Interruptions - inter0), "each follow-up restarted the hold (or interrupted the get-up)");
            Assert.AreEqual(1, r.Recoveries - rec0, "one completed recovery");
            Assert.AreEqual(1, controlReturns, "control returned exactly once");
        }

        [UnityTest, Category("HazardLabH")]
        public IEnumerator HZL34_KnockdownHold_And_GetUpClock_AreSeparate_RestartOption()
        {
            yield return Load();
            lab.Profile.minRagdollSeconds = 2f;
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
            float down = Time.time;
            yield return Until(() => r.Current == S.Recovering, 10f, "recovering");
            float held = Time.time - down;
            Assert.GreaterOrEqual(held, 2f - 0.03f, "get-up never starts before the minimum hold");
            Assert.GreaterOrEqual(r.HoldTime, 2f - 1e-3f, "hold clock reached the minimum");
            Assert.Less(r.RecoveryElapsed, 0.1f, "get-up clock starts at 0 when the get-up begins");
            yield return Until(() => r.Current == S.Controlled, 6f, "control");
            Assert.LessOrEqual(r.LastRecoverySeconds, lab.Profile.getUpTargetSeconds + 2f / 60f, "get-up clock ≤ target");
            Assert.GreaterOrEqual(r.LastLostControlSeconds, held + r.LastRecoverySeconds - 0.06f, "the two clocks add up: hold + get-up ≤ time without control");

            // Restart option: OFF keeps counting from the first knockdown, ON restarts at the re-hit.
            foreach (bool restart in new[] { false, true })
            {
                lab.SetPreset(P.Unprotected);
                lab.SetRehitRestartsHold(restart);
                lab.Profile.minRagdollSeconds = 3f;
                lab.ResetLab("test");
                yield return Wait(0.2f);
                int restarts0 = r.HoldRestarts;
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
                yield return Wait(0.8f);
                int acc = lab.Accepted;
                lab.Profile.volleyShots = 1;
                lab.FireVolley(); // body is down: one shot aimed at it
                yield return Until(() => lab.Accepted > acc, 2.5f, "re-hit accepted");
                yield return Wait(0.1f);
                Assert.AreEqual(S.Ragdolled, r.Current);
                if (restart)
                {
                    Assert.Less(r.HoldTime, 0.3f, "ON: the hold restarted at the re-hit");
                    Assert.AreEqual(restarts0 + 1, r.HoldRestarts);
                }
                else
                {
                    Assert.Greater(r.HoldTime, 0.8f, "OFF: the hold keeps counting from the first knockdown");
                    Assert.AreEqual(restarts0, r.HoldRestarts);
                    Assert.AreEqual(r.StateTime, r.HoldTime, 0.03f, "OFF: hold clock = time since the knockdown (R1 behaviour)");
                }
            }
            lab.ResetLab("test end");
        }

        [UnityTest, Category("HazardLabH")]
        public IEnumerator HZL35_LateGetUpHit_InterruptsAtDrawnPose_RestartsHold_ControlReturnsOnce()
        {
            yield return Load();
            lab.ResetLab("test");
            yield return Wait(0.2f);
            int rec0 = r.Recoveries, inter0 = r.Interruptions, hp0 = lab.health.Current;
            StartCounting();
            lab.Fire();
            yield return Until(() => r.Current == S.Recovering, 10f, "get-up");
            yield return Until(() => r.Current != S.Recovering || r.RecoveryElapsed >= 1.2f, 3f, "late in the get-up");
            Assert.AreEqual(S.Recovering, r.Current);
            lab.Profile.volleyShots = 1; lab.Profile.volleyDistance = 1.5f; lab.Profile.projectileSpeed = 20f;
            lab.FireVolley(); // aimed at the hips as drawn
            yield return Until(() => r.Interruptions > inter0, 2f, "interrupted");
            Assert.AreEqual(S.Ragdolled, r.Current, "back to ragdoll from the drawn pose");
            Assert.GreaterOrEqual(r.LastInterruptRecoveryTime, 1.1f, "the hit landed late in the get-up");
            Assert.Less(r.HoldTime, 0.25f, "a fresh knockdown hold started");
            Assert.AreEqual(0, controlReturns, "no control during the interrupted get-up");
            yield return Until(() => r.Current == S.Controlled, 14f, "control after the second get-up");
            yield return Wait(0.3f);
            Assert.AreEqual(1, r.Recoveries - rec0, "one completed recovery");
            Assert.AreEqual(1, controlReturns, "control returned exactly once, after the complete get-up");
            Assert.AreEqual(hp0 - 40, lab.health.Current, "two accepted hits");
        }

        [UnityTest, Category("HazardLabH")]
        public IEnumerator HZL36_IFrames_RespectedByDefault_PushOnlyIsLabOption_NoDamage()
        {
            yield return Load();
            lab.SetIFrameWindow(0.5f); // TNC-F06-007 (disclosed): the lab now defaults to the HCD's 0.10 s window; this test keeps its original premise, the production 0.5 s window.
            lab.ApplyRepeatHitSetup();
            Assert.IsFalse(lab.Profile.pushOnIFrameRejected, "default: production i-frame rule");
            lab.Profile.volleySpacing = 0.15f; // shot 3 lands inside shot 2's 0.5 s i-frames
            lab.Profile.minRagdollSeconds = 3f;
            foreach (bool push in new[] { false, true })
            {
                lab.SetPushOnIFrameRejected(push);
                lab.ResetLab("test");
                yield return Wait(0.2f);
                int hp0 = lab.health.Current;
                lab.FireVolley();
                yield return Until(() => r.Current != S.Controlled, 3f, "knockdown");
                yield return Until(() => !lab.VolleyActive, 4f, "volley launched");
                yield return Wait(1.2f);
                string ledger = string.Join(" | ", lab.Ledger.Select(x => $"#{x.serial} {x.result}"));
                Assert.AreEqual(3, lab.CycleFired);
                Assert.GreaterOrEqual(lab.CycleIFrameRejected, 1, "a shot inside the i-frames was rejected by Health: " + ledger);
                Assert.AreEqual(20 * lab.CycleAccepted, lab.CycleDamageHp, "damage only from Health-accepted shots");
                Assert.AreEqual(hp0 - lab.CycleDamageHp, lab.health.Current);
                Assert.AreEqual(0.5f, lab.health.invulnerabilitySeconds, 1e-4f, "Health i-frames unchanged");
                if (!push)
                {
                    Assert.AreEqual(0, lab.CyclePushOnly);
                    Assert.AreEqual(lab.CycleAccepted, lab.CycleImpulses, "no push without Health acceptance (production rule)");
                }
                else
                {
                    Assert.GreaterOrEqual(lab.CyclePushOnly, 1, "lab-only push applied: " + ledger);
                    Assert.AreEqual(lab.CycleAccepted + lab.CyclePushOnly, lab.CycleImpulses, "impulses = accepted + lab pushes");
                    Assert.IsTrue(lab.Ledger.Where(x => x.result.Contains("LAB PUSH")).All(x => !x.healthAccepted && x.damage == 0), "pushed shots did no damage");
                }
            }
            lab.SetPushOnIFrameRejected(false);
            lab.ResetLab("test end");
        }

        [UnityTest, Category("HazardLabH")]
        public IEnumerator HZL37_Volley_Protected_Immune_Lethal()
        {
            yield return Load();
            lab.SetImpulseOverride(true, 400f);
            lab.SetBearing(180f);

            // Protected: the knockdown shot counts; follow-ups are blocked before Health while the body is down.
            lab.SetPreset(P.Protected);
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.FireVolley();
            yield return Until(() => r.Current != S.Controlled, 3f, "knockdown");
            yield return Until(() => !lab.VolleyActive, 4f, "volley launched");
            yield return Wait(0.8f);
            Assert.AreEqual(1, lab.CycleAccepted, "Protected: only the knockdown reached Health");
            Assert.GreaterOrEqual(lab.CycleBlocked, 1, "follow-ups blocked while down");
            Assert.AreEqual(20, lab.CycleDamageHp);
            Assert.AreEqual(1, lab.CycleImpulses);

            // Immune: no knockdown; follow-ups still fire at the standing body; Health rejects all.
            lab.SetPreset(P.Immune);
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.FireVolley();
            yield return Wait(3f);
            Assert.AreEqual(S.Controlled, r.Current, "Immune: never knocked down");
            Assert.AreEqual(3, lab.CycleFired);
            Assert.AreEqual(0, lab.CycleAccepted);
            Assert.AreEqual(0, lab.CycleDamageHp);
            Assert.AreEqual(0, lab.CycleImpulses);
            Assert.IsTrue(lab.TraceLines.Any(l => l.Contains("no knockdown from shot 1")), "follow-ups fired without a knockdown");

            // Lethal: Dead stays Dead; the rest of the volley is cancelled.
            lab.SetPreset(P.Lethal);
            lab.ResetLab("test");
            yield return Wait(0.2f);
            lab.FireVolley();
            yield return Until(() => r.Current == S.Dead, 3f, "dead");
            yield return Wait(1.5f);
            Assert.AreEqual(S.Dead, r.Current, "stays Dead");
            Assert.AreEqual(1, lab.CycleFired, "follow-ups cancelled once Dead");
            Assert.IsTrue(lab.TraceLines.Any(l => l.Contains("volley cancelled (the body is Dead)")));
            Assert.IsNull(lab.FireVolley(), "a volley is refused while Dead");
            lab.SetPreset(P.Protected);
            lab.ResetLab("test end");
        }
    }
}
