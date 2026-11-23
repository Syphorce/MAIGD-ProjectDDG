using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;
using P = DeathDebt.Experimental.HazardLabProfile.HitPreset;
using I = DeathDebt.Experimental.HazardLabProfile.ImpactStrength;
using V = DeathDebt.Experimental.HazardLabController.ViewMode;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>Shared scene loading for the TNC-F06-007 Hazard Lab tests (CharacterLab.unity, lab API).</summary>
    static class F07Lab
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";

        public static IEnumerator Load(System.Action<HazardLabController> done)
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("Editor only.");
#endif
            var lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "Hazard Lab in CharacterLab.unity");
            float t = Time.realtimeSinceStartup;
            while (!lab.reaction.Ready && Time.realtimeSinceStartup - t < 5f) yield return null;
            Assert.IsTrue(lab.reaction.Ready);
            lab.traceToConsole = false;
            done(lab);
        }

        public static IEnumerator Until(System.Func<bool> c, float max, string what, HazardLabController lab)
        {
            float t = Time.time;
            while (!c() && Time.time - t < max) yield return null;
            Assert.IsTrue(c(), $"timed out after {max}s waiting for: {what} (state {lab.reaction.Current})");
        }

        public static IEnumerator Wait(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }
    }

    /// <summary>
    /// TNC-F06-007 Requirement A (HCD 2026-11-16): the Hazard Lab's 0.10 s post-hit window is lab-scoped, shown and used by the
    /// spacing note, kept separate from Immune / Protected / Guard / death / same-step / distinct dedupe, and one projectile removes
    /// HP once. Engineering L1. The boundary sweep records measured Health timestamps (Time.timeAsDouble) rather than assuming frames.
    /// </summary>
    public class HazardLabF07WindowTests
    {
        HazardLabController lab;
        HazardLabReactionController r;

        IEnumerator Load()
        {
            yield return F07Lab.Load(l => lab = l);
            r = lab.reaction;
            lab.SetImpact(I.Light);
            lab.Profile.minRagdollSeconds = 1.5f;
        }

        IEnumerator Until(System.Func<bool> c, float max, string what) => F07Lab.Until(c, max, what, lab);

        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_A_10_LabWindow_Default010_LabScoped_RestoredOnDisable_SurvivesReset_SavedOnlyByProfile()
        {
            yield return Load();
            Assert.AreEqual(0.10f, lab.Profile.iFrameSeconds, 1e-6f, "lab default (HCD 0.10 s)");
            Assert.AreEqual(0.10f, lab.health.invulnerabilitySeconds, 1e-6f, "applied to the lab's own PlayerHealth");
            Assert.AreEqual(0.10f, lab.IFrameWindow, 1e-6f);
            Assert.AreEqual(0.5, DeathDebt.Core.Health.HealthModel.BaseInvulnerabilitySeconds, 0.0, "production constant unchanged");
            var others = Object.FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None).Where(h => h != lab.health).ToList();
            Assert.IsTrue(others.All(h => Mathf.Approximately(h.invulnerabilitySeconds, 0.5f)), "no other PlayerHealth changed");

            lab.ResetLab("test");
            yield return null;
            Assert.AreEqual(0.10f, lab.health.invulnerabilitySeconds, 1e-6f, "RESET keeps the lab window");

            lab.SetIFrameWindow(0.25f);
            Assert.AreEqual(0.25f, lab.health.invulnerabilitySeconds, 1e-6f, "panel value applies from the next hit");
            lab.ResetTuningToOriginal();
            Assert.AreEqual(0.10f, lab.health.invulnerabilitySeconds, 1e-6f, "'Reset tuning to original' restores the saved value");
            Assert.AreEqual(0.10f, lab.profile.iFrameSeconds, 1e-6f, "the asset was not changed by a panel edit");

            lab.enabled = false;
            Assert.AreEqual(0.5f, lab.health.invulnerabilitySeconds, 1e-6f, "disabling the lab gives Health back its recorded window");
            lab.enabled = true;
            yield return null;
            Assert.AreEqual(0.10f, lab.health.invulnerabilitySeconds, 1e-6f, "re-enabled lab applies its window again");
        }

        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_A_11_SpacingNote_ComparesEffectiveWindow_AndRespectsPolicy()
        {
            yield return Load();
            lab.SetIFrameWindow(0.10f);
            lab.SetPreset(P.Unprotected);
            lab.Profile.volleySpacing = 0.08f;
            string n = lab.SpacingNote(out bool warn);
            Assert.IsTrue(warn && n.Contains("0.10 s"), "Unprotected 0.08 < 0.10: warning naming the effective window: " + n);
            Assert.IsFalse(n.Contains("0.5"), "no stale 0.5 s text: " + n);
            // TNC-F06-007A (disclosed, HCD order D-QA-F07-01): 0.10 s spacing at a 0.10 s window now WARNS (a re-hit right at the
            // window's end can be rejected), so the no-warning case starts at 0.12 s, the first gap Health always accepts. The
            // boundary itself is asserted in F07A_03. Was: { 0.10f, 0.15f, 0.50f }.
            foreach (float s in new[] { 0.12f, 0.15f, 0.50f })
            {
                lab.Profile.volleySpacing = s;
                Assert.IsNull(lab.SpacingNote(out _), $"no warning at {s:0.00} s ≥ first always-accepted gap");
            }
            lab.Profile.volleySpacing = 0.30f;
            lab.SetIFrameWindow(0.5f);
            Assert.IsNotNull(lab.SpacingNote(out warn), "warning follows the window: 0.30 < 0.50");
            Assert.IsTrue(warn);
            lab.SetPreset(P.DistinctHits);
            n = lab.SpacingNote(out warn);
            Assert.IsFalse(warn, "Distinct hits: qualifying shots are not window-limited, so no rejection warning: " + n);
            Assert.IsTrue(n != null && n.Contains("skip"), "Distinct hits explains the skip instead: " + n);
            foreach (var p in new[] { P.Protected, P.Immune, P.Lethal })
            {
                lab.SetPreset(p);
                Assert.IsNull(lab.SpacingNote(out _), $"{p}: spacing is not what decides these shots (preset line explains)");
            }
            lab.SetIFrameWindow(0.10f);
            lab.SetPreset(P.Protected);
        }

        /// <summary>
        /// Requirement A6: volleys at 0.08 / 0.10 / 0.15 / 0.50 s launch spacing with the 0.10 s window (Unprotected: every follow-up
        /// reaches Health under the ordinary rule). Checked from MEASURED Health times, not frame assumptions: every window rejection
        /// lies inside a window opened by an earlier accepted hit, every accepted ordinary re-hit lies at or after the previous
        /// window's end (or in the same physics step), and the panel counters, ledger and HP agree. 0.50 s spacing must see no
        /// window rejection at all. Per-spacing outcomes are logged with the prefix [F07-BOUNDARY] for the evidence report.
        /// </summary>
        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_A_12_BoundarySweep_008_010_015_050_MeasuredTimesAgreeWithCountersAndHp()
        {
            yield return Load();
            lab.ApplyRepeatHitSetup();
            lab.SetIFrameWindow(0.10f);
            lab.Profile.volleyShots = 4;
            lab.Profile.minRagdollSeconds = 3f;
            double w = lab.health.invulnerabilitySeconds;
            const double tol = 1e-6;
            var report = new StringBuilder();
            foreach (float spacing in new[] { 0.08f, 0.10f, 0.15f, 0.50f })
            {
                lab.Profile.volleySpacing = spacing;
                lab.ResetLab("test");
                yield return F07Lab.Wait(0.2f);
                int hp0 = lab.health.Current;
                lab.FireVolley();
                yield return Until(() => r.Current != S.Controlled, 3f, "knockdown");
                yield return Until(() => !lab.VolleyActive, 5f, "volley launched");
                yield return F07Lab.Wait(1.0f);

                var led = lab.Ledger.ToList();
                string rows = string.Join(" | ", led.Select(x => $"#{x.serial} acc@{x.acceptedAt:F4} rej@{x.firstWindowRejectAt:F4} −{x.damage} {x.result}"));
                var accepted = led.Where(x => x.healthAccepted).OrderBy(x => x.acceptedAt).ToList();
                // (1) every window rejection lies inside a window opened by an earlier accepted hit
                foreach (var x in led.Where(x => x.firstWindowRejectAt >= 0))
                {
                    var opener = accepted.Where(a => a.acceptedAt <= x.firstWindowRejectAt + tol).OrderByDescending(a => a.acceptedAt).FirstOrDefault();
                    Assert.IsNotNull(opener, $"{spacing:0.00}: rejection #{x.serial} has an earlier accepted hit: {rows}");
                    Assert.Less(x.firstWindowRejectAt - opener.acceptedAt, w + tol, $"{spacing:0.00}: rejection #{x.serial} inside the window: {rows}");
                    Assert.Greater(x.windowLeftAtReject, 0f, "window time left at the rejection");
                }
                // (2) consecutive ordinary accepts are a window apart (or the same physics step)
                for (int i = 1; i < accepted.Count; i++)
                {
                    double gap = accepted[i].acceptedAt - accepted[i - 1].acceptedAt;
                    if (gap > tol) Assert.GreaterOrEqual(gap, w - 1e-4, $"{spacing:0.00}: accepted #{accepted[i].serial} only {gap:F4}s after #{accepted[i - 1].serial}: {rows}");
                }
                // (3) panel counters, ledger and HP agree
                Assert.AreEqual(accepted.Count, lab.CycleAccepted, "accepted counter = ledger");
                Assert.AreEqual(led.Count(x => x.firstWindowRejectAt >= 0), lab.CycleIFrameRejected, "i-frame counter = ledger");
                Assert.AreEqual(led.Sum(x => x.damage), lab.CycleDamageHp, "HP counter = ledger damage");
                Assert.AreEqual(hp0 - lab.CycleDamageHp, lab.health.Current, "HP lost = counter");
                Assert.IsTrue(led.All(x => x.damage <= 20), "no projectile damaged twice (20 HP per hit): " + rows);
                if (spacing >= 0.5f) Assert.AreEqual(0, lab.CycleIFrameRejected, "0.50 s spacing: nothing arrives inside a 0.10 s window: " + rows);

                var gaps = new List<string>();
                var contacts = led.Select(x => x.acceptedAt >= 0 ? x.acceptedAt : x.firstWindowRejectAt).Where(t => t >= 0).OrderBy(t => t).ToList();
                for (int i = 1; i < contacts.Count; i++) gaps.Add($"{(contacts[i] - contacts[i - 1]):F4}s={(contacts[i] - contacts[i - 1]) / Time.fixedDeltaTime:F1}steps");
                string line = $"[F07-BOUNDARY] spacing {spacing:0.00}s window {w:F10}s: fired {lab.CycleFired}, accepted {lab.CycleAccepted}, " +
                              $"window-rejected {lab.CycleIFrameRejected}, blocked {lab.CycleBlocked}, HP −{lab.CycleDamageHp}; contact gaps [{string.Join(", ", gaps)}]; {rows}";
                report.AppendLine(line);
                Debug.Log(line);
                TestContext.WriteLine("METRIC " + line);
            }
            lab.ResetLab("test end");
        }

        /// <summary>
        /// Requirement A5: one projectile touching several ragdoll colliders, in different physics steps and further apart than the
        /// 0.10 s window, removes HP once, while down, under both Unprotected and Distinct hits. Driven by calling the registry's hit
        /// handler twice with the same live projectile (exactly what a second collider's trigger does).
        /// </summary>
        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_A_13_OneProjectile_SeveralColliderTouches_BeyondWindow_DamagesOnce_WhileDown()
        {
            yield return Load();
            foreach (var preset in new[] { P.Unprotected, P.DistinctHits })
            {
                lab.SetPreset(preset);
                lab.SetIFrameWindow(0.10f);
                lab.Profile.minRagdollSeconds = 3f;
                lab.ResetLab("test");
                yield return F07Lab.Wait(0.2f);
                lab.Profile.fireHeight = 1.1f; lab.Profile.fireDistance = 6f; lab.Profile.projectileSpeed = 8f; lab.Profile.fireBearing = 0f;
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 3f, "knockdown");
                yield return F07Lab.Wait(0.3f);   // past the 0.10 s window
                lab.Profile.fireDistance = 12f; lab.Profile.projectileSpeed = 0.5f; lab.Profile.fireBearing = 90f;
                var h = lab.Fire();
                Assert.IsNotNull(h, "slow second projectile in flight");
                int hp0 = lab.health.Current, dup0 = lab.DuplicateContactsIgnored, acc0 = lab.CycleAccepted;
                Assert.IsTrue(lab.registry.HitHandler(h), $"{preset}: first collider touch accepted");
                int hp1 = lab.health.Current;
                Assert.AreEqual(20, hp0 - hp1, $"{preset}: one hit's damage");
                yield return F07Lab.Wait(0.25f);   // a later physics step, beyond the window
                Assert.IsFalse(lab.health.IsImmune, "the window has ended, so only the dedupe can stop a second damage");
                Assert.IsTrue(lab.registry.HitHandler(h), $"{preset}: second touch consumed (never re-damages)");
                Assert.AreEqual(hp1, lab.health.Current, $"{preset}: the same projectile never removes HP twice");
                Assert.AreEqual(dup0 + 1, lab.DuplicateContactsIgnored, "counted as a duplicate touch");
                Assert.AreEqual(acc0 + 1, lab.CycleAccepted, "one accepted hit for one projectile");
            }
            lab.SetPreset(P.Protected);
            lab.ResetLab("test end");
        }

        /// <summary>Requirement A4: the window, Immune and Protected stay separate concepts (Protected blocks with no window running).</summary>
        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_A_14_WindowIsNotImmune_NotProtected()
        {
            yield return Load();
            lab.SetIFrameWindow(0.10f);
            lab.SetPreset(P.Immune);
            Assert.IsTrue(lab.health.Invulnerable, "Immune = Health's QA immunity flag");
            Assert.AreEqual(0.10f, lab.health.invulnerabilitySeconds, 1e-6f, "Immune does not touch the window");
            lab.SetPreset(P.Protected);
            Assert.IsFalse(lab.health.Invulnerable, "Protected is a lab gate, not Health immunity");
            Assert.AreEqual(0.10f, lab.health.invulnerabilitySeconds, 1e-6f);
            // HZL37 pattern: the knockdown counts; follow-ups (first one 0.3 s later, long after the 0.10 s window) are blocked.
            lab.SetImpulseOverride(true, 400f);
            lab.SetBearing(180f);
            lab.ResetLab("test");
            yield return F07Lab.Wait(0.2f);
            lab.FireVolley();
            yield return Until(() => r.Current != S.Controlled, 3f, "knockdown");
            yield return Until(() => !lab.VolleyActive, 4f, "volley launched");
            yield return F07Lab.Wait(0.8f);
            Assert.AreEqual(1, lab.CycleAccepted, "Protected: only the knockdown reached Health");
            Assert.GreaterOrEqual(lab.CycleBlocked, 1, "follow-ups blocked although the 0.10 s window had ended");
            Assert.AreEqual(0, lab.CycleIFrameRejected, "blocking is not a window rejection");
            Assert.AreEqual(20, lab.CycleDamageHp);
            lab.ResetLab("test end");
        }
    }

    /// <summary>
    /// TNC-F06-007 Requirement B: F6 changes the MAIN camera; mouse / right stick drive that camera (not the character) in camera
    /// views; the rig inset leaves F6, starts off and sits clear of the panel; panel use never moves the camera; the camera tracks
    /// the physical body through ragdoll and get-up. All input here is SIMULATED (Input System test devices), not hardware.
    /// </summary>
    public class HazardLabF07CameraTests : InputTestFixture
    {
        Keyboard keyboard;
        Mouse mouse;
        Gamepad pad;
        HazardLabController lab;

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            pad = InputSystem.AddDevice<Gamepad>();
        }

        IEnumerator Load()
        {
            yield return F07Lab.Load(l => lab = l);
            yield return null;
            yield return null;
        }

        IEnumerator Tap(UnityEngine.InputSystem.Controls.ButtonControl k)
        {
            Press(k);
            yield return null;
            Release(k);
            yield return null;
        }

        IEnumerator MouseMove(Vector2 perFrame, int frames)
        {
            for (int i = 0; i < frames; i++) { Set(mouse.delta, perFrame); yield return null; }
            Set(mouse.delta, Vector2.zero);
            yield return null;
        }

        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_B_01_F6_CyclesMainCamera_InsetStaysOff_ShiftF6Inset_RestoredOnDisable()
        {
            yield return Load();
            var rig = lab.characterRig;
            Assert.IsFalse(rig.inspectionHotkey, "the rig's F6 is taken over while the lab runs");
            Assert.AreEqual(PlayerCharacterRig.InspectionView.Off, rig.View, "inset off during lab testing");
            Assert.AreEqual(V.Gameplay, lab.View, "HCD 2026-11-19: the main F6 camera starts as the MovementV1 third-person Gameplay view");
            var seen = new List<V> { lab.View };
            for (int i = 0; i < 5; i++)
            {
                yield return Tap(keyboard.f6Key);
                seen.Add(lab.View);
                bool cam = lab.View != V.FirstPerson && lab.View != V.Gameplay;
                Assert.AreEqual(cam, lab.observer.Camera.enabled, $"{lab.View}: observer is the full-screen camera");
                Assert.AreEqual(!cam, lab.gameplayCamera.enabled, $"{lab.View}: player camera only in first person / Gameplay");
                Assert.AreEqual(new Rect(0, 0, 1, 1), lab.observer.Camera.rect, "the observer is full screen, not an inset");
                Assert.AreEqual(PlayerCharacterRig.InspectionView.Off, rig.View, "F6 no longer toggles the inset");
            }
            CollectionAssert.AreEqual(new[] { V.Gameplay, V.Follow, V.Orbit, V.Fixed, V.FirstPerson, V.Gameplay }, seen, "F6 order");

            // One full keyboard state with both keys down (the QA_CHA technique), then all keys up.
            // Queued only: the frame's own input update processes it, so the lab sees F6 "pressed this frame" with Shift held.
            InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.LeftShift, Key.F6));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            yield return null;
            yield return null;
            Assert.AreEqual(PlayerCharacterRig.InspectionView.RearThreeQuarter, rig.View, $"Shift+F6 cycles the inset (main view {lab.View}; trace: {string.Join(" / ", lab.TraceLines.Skip(System.Math.Max(0, lab.TraceLines.Count - 4)))})");
            Assert.AreEqual(V.Gameplay, lab.View, "Shift+F6 leaves the main camera alone");
            var vr = rig.InspectionCamera.rect;
            Assert.AreEqual(HazardLabController.LabInsetViewport, vr, "inset drawn lower-left in the lab");
            var panel = lab.LayoutRects["panel"];   // GUI coords, top-left origin
            var insetGui = new Rect(vr.x * Screen.width, (1f - vr.yMax) * Screen.height, vr.width * Screen.width, vr.height * Screen.height);
            Assert.IsFalse(insetGui.Overlaps(panel), $"inset {insetGui} never under the panel {panel}");

            lab.enabled = false;
            yield return null;
            Assert.IsTrue(rig.inspectionHotkey, "rig F6 given back");
            Assert.AreNotEqual(HazardLabController.LabInsetViewport, rig.InspectionCamera.rect, "inset rect given back");
            Assert.AreEqual(PlayerCharacterRig.InspectionView.Off, rig.View, "inset view given back as found (Off)");
            lab.enabled = true;
            yield return null;
        }

        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_B_02_MouseAndStick_OrbitMainCamera_NotTheCharacter_FirstPersonUnchanged()
        {
            yield return Load();
            var obs = lab.observer;
            var motor = lab.motor;
            lab.SetView(V.Follow);   // the orbit-camera look routing is tested in a review view; Gameplay keeps motor look (V1)
            yield return null;
            Assert.AreEqual(V.Follow, lab.View);
            Assert.IsTrue(lab.MotorLookSuppressed, "camera view: motor look off");
            float yaw0 = obs.yaw, motorYaw0 = motor.Yaw;
            yield return MouseMove(new Vector2(40f, 0f), 10);
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(yaw0, obs.yaw)), 10f, "mouse orbits the main camera");
            Assert.AreEqual(motorYaw0, motor.Yaw, 0.01f, "the character does not turn");

            yaw0 = obs.yaw;
            Set(pad.rightStick, new Vector2(1f, 0f));
            for (int i = 0; i < 20; i++) yield return null;
            Set(pad.rightStick, Vector2.zero);
            yield return null;
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(yaw0, obs.yaw)), 10f, "right stick orbits the main camera");
            Assert.AreEqual(motorYaw0, motor.Yaw, 0.01f, "the character does not turn (stick)");

            // First person: the player motor owns look again (production behaviour).
            lab.SetView(V.FirstPerson);
            yield return null;
            Assert.IsFalse(lab.MotorLookSuppressed);
            yield return MouseMove(new Vector2(40f, 0f), 10);
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(motorYaw0, motor.Yaw)), 1f, "first person: the mouse turns the character as before");
            lab.SetView(V.Follow);
            yield return null;
        }

        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_B_03_PanelMode_SliderDragAndWheelOverPanel_NeverMoveCamera_RightDragOutsideOrbits()
        {
            yield return Load();
            var obs = lab.observer;
            lab.SetView(V.Orbit);
            yield return Tap(keyboard.tabKey);
            yield return null;
            Assert.AreEqual(InputRouter.Mode.Menu, lab.input.CurrentMode, "Tab frees the mouse");
            var panel = lab.LayoutRects["panel"];
            var overPanel = new Vector2(panel.center.x, Screen.height - panel.center.y);   // Input System coords
            var outside = new Vector2(Screen.width * 0.2f, Screen.height * 0.5f);
            float yaw0 = obs.yaw, pitch0 = obs.pitch, dist0 = obs.distance;

            Set(mouse.position, overPanel);
            yield return MouseMove(new Vector2(30f, 10f), 8);                       // plain move, mouse free
            Press(mouse.leftButton);
            yield return MouseMove(new Vector2(30f, 0f), 8);                        // left-drag = slider drag
            Release(mouse.leftButton);
            Set(mouse.scroll, new Vector2(0f, 120f)); yield return null;            // wheel over the panel
            Set(mouse.scroll, Vector2.zero); yield return null;
            Assert.AreEqual(yaw0, obs.yaw, 1e-3f, "camera yaw unchanged by panel use");
            Assert.AreEqual(pitch0, obs.pitch, 1e-3f, "camera pitch unchanged by panel use");
            Assert.AreEqual(dist0, obs.distance, 1e-3f, "wheel over the panel scrolls the panel, not the camera");

            Set(mouse.position, outside);
            Press(mouse.rightButton);
            yield return MouseMove(new Vector2(30f, 0f), 8);
            Release(mouse.rightButton);
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(yaw0, obs.yaw)), 10f, "right-drag outside the panel orbits");
            yaw0 = obs.yaw;
            Set(pad.rightStick, new Vector2(1f, 0f));
            for (int i = 0; i < 10; i++) yield return null;
            Set(pad.rightStick, Vector2.zero);
            yield return null;
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(yaw0, obs.yaw)), 5f, "the stick still orbits while the panel has the mouse");

            yield return Tap(keyboard.tabKey);
            yield return null;
            Assert.AreEqual(InputRouter.Mode.Gameplay, lab.input.CurrentMode, "Tab back to play");
            Assert.IsFalse(lab.input.LookMouse.enabled, "motor look stays off after SetMode re-enabled the gameplay map");
            lab.SetView(V.Follow);
        }

        [UnityTest, Category("HazardLabF07")]
        public IEnumerator F07_B_04_Camera_TracksBodyThroughRagdollAndGetUp_NoSnap_BodyOnScreen()
        {
            yield return Load();
            var r = lab.reaction;
            var cam = lab.observer.Camera;
            lab.SetImpact(I.Light);
            lab.SetPreset(P.Protected);
            lab.Profile.minRagdollSeconds = 1.5f;
            lab.ResetLab("test");
            yield return F07Lab.Wait(0.3f);
            lab.Profile.fireHeight = 1.1f; lab.Profile.fireDistance = 6f; lab.Profile.projectileSpeed = 8f; lab.Profile.fireBearing = 0f;
            lab.Fire();
            yield return F07Lab.Until(() => r.Current == S.Ragdolled, 3f, "knockdown", lab);
            int frames = 0, offScreen = 0, occluded = 0;
            float maxStep = 0f;
            var last = cam.transform.position;
            bool sawRecovery = false;
            float t0 = Time.time;
            while (r.Current != S.Controlled && Time.time - t0 < 12f)
            {
                yield return null;
                frames++;
                if (r.Current == S.Recovering) sawRecovery = true;
                var body = r.BodyPoint();
                var vp = cam.WorldToViewportPoint(body);
                float right = lab.LayoutRects.TryGetValue("panel", out var pr) ? pr.xMin / Screen.width : 1f;   // the panel covers the rest
                if (vp.z <= 0f || vp.x < 0.02f || vp.x > right - 0.02f || vp.y < 0.02f || vp.y > 0.98f) offScreen++;
                var p = cam.transform.position;
                maxStep = Mathf.Max(maxStep, (p - last).magnitude / Mathf.Max(Time.unscaledDeltaTime, 1e-4f));
                last = p;
                foreach (var hit in Physics.RaycastAll(p, body - p, Vector3.Distance(p, body) - 0.3f, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.collider.transform.IsChildOf(lab.motor.transform) && hit.collider.GetComponentInParent<Hazard>() == null) { occluded++; break; }
            }
            string cl = $"[F07-CAMERA] tracked {frames} frames: off-screen {offScreen}, occluded {occluded}, max camera speed {maxStep:F2} m/s, get-up seen {sawRecovery}";
            Debug.Log(cl);
            TestContext.WriteLine("METRIC " + cl);
            Assert.AreEqual(S.Controlled, r.Current, "control returned");
            Assert.IsTrue(sawRecovery, "the get-up was tracked");
            Assert.AreEqual(0, offScreen, "the body stayed on screen, left of the panel, through ragdoll and get-up");
            Assert.LessOrEqual(occluded, frames / 20, "the view of the body stays clear (≤5 % of frames)");
            Assert.Less(maxStep, 25f, "no camera snap (glides, < 25 m/s)");
        }
    }

    /// <summary>
    /// TNC-F06-007A (HCD 2026-11-16, D-QA-F07-01): the Repeat-hit spacing warning must tell the truth at the i-frame boundary. A
    /// re-hit exactly one window after an accepted hit can still be rejected, because Health's clock moves in 0.02 s physics steps
    /// and float rounding puts five steps (0.0999999978 s) just short of the 0.10 s window (0.1000000015 s). Health's rule is
    /// NOT changed; these tests check the warning's arithmetic against the real HealthModel, and the panel text and render.
    /// Engineering L1.
    /// </summary>
    public class HazardLabF07AWarningTests
    {
        const float Step = 0.02f;   // the project's fixed step (asserted in F07A_03)

        /// <summary>The 0.02 s step as Unity holds it at runtime (Time.fixedDeltaTime measured in F07A run 1: 0.019999992102384567).</summary>
        const float RuntimeStep = 0.019999992102384567f;

        /// <summary>Health's clock in a trigger callback: whole float physics steps from a step-aligned start.</summary>
        static double At(long k0, long k, float step = Step) => (k0 + k) * (double)step;

        static DeathDebt.Core.Health.HitOutcome Rehit(float window, long k0, int steps, float step = Step)
        {
            var h = new DeathDebt.Core.Health.HealthModel(100) { InvulnerabilitySeconds = window };
            Assert.AreEqual(DeathDebt.Core.Health.HitOutcome.Applied, h.ApplyHit(10, At(k0, 0, step), k0).outcome, "first hit");
            return h.ApplyHit(10, At(k0, steps, step), k0 + steps).outcome;
        }

        [TestCase(0.08f, 5, TestName = "F07A_01a_window_0_08_first_safe_gap_5_steps_0_10s_exact_multiple_is_a_may_case")]
        [TestCase(0.10f, 6, TestName = "F07A_01b_window_0_10_first_safe_gap_6_steps_0_12s")]
        [TestCase(0.15f, 8, TestName = "F07A_01c_window_0_15_first_safe_gap_8_steps_0_16s")]
        [TestCase(0.50f, 26, TestName = "F07A_01d_window_0_50_first_safe_gap_26_steps_0_52s")]
        [Category("HazardLabF07A")]
        public void F07A_01_FirstSafeGap_AtNamedBoundaries(float window, int expectedSteps)
        {
            Assert.AreEqual(expectedSteps, HazardLabController.FirstSafeRehitSteps(window, Step), "steps");
            Assert.AreEqual(expectedSteps * Step, HazardLabController.FirstSafeRehitGap(window, Step), 1e-6f, "seconds");
        }

        /// <summary>
        /// For every window 0.01–1.00 s (the panel's range, 0.01 steps) and three clock starts: the recommended gap is ALWAYS accepted
        /// by HealthModel; every gap clearly under the window is ALWAYS rejected; the only gaps the warning calls "may" are those that
        /// land on the window's end within rounding. So the warning is neither too weak (D-QA-F07-01) nor wider than one step.
        /// </summary>
        [TestCase(Step, TestName = "F07A_02_FirstSafeGap_AgreesWithHealthModel_EveryPanelWindow_ThreeClockStarts_float_0_02")]
        [TestCase(RuntimeStep, TestName = "F07A_02r_FirstSafeGap_AgreesWithHealthModel_EveryPanelWindow_ThreeClockStarts_runtime_step")]
        [Category("HazardLabF07A")]
        public void F07A_02_FirstSafeGap_AgreesWithHealthModel(float step)
        {
            int windows = 0, mayCases = 0;
            foreach (long k0 in new long[] { 0, 50, 50_000 })     // 0 s, 1 s and 1000 s into a session
                for (int c = 1; c <= 100; c++)
                {
                    float w = c / 100f;
                    int n = HazardLabController.FirstSafeRehitSteps(w, step);
                    Assert.AreEqual(DeathDebt.Core.Health.HitOutcome.Applied, Rehit(w, k0, n, step), $"window {w:0.00}: recommended {n} steps must be accepted (k0 {k0}, step {step:R})");
                    for (int m = 1; m < n; m++)
                    {
                        double gap = m * (double)step;
                        bool onTheEdge = gap > (double)w - HazardLabController.BoundaryTolerance;
                        if (onTheEdge) { mayCases++; continue; }   // equals the window within rounding: either outcome is honest "may"
                        Assert.AreEqual(DeathDebt.Core.Health.HitOutcome.IgnoredInvulnerable, Rehit(w, k0, m, step), $"window {w:0.00}: {m} steps ({gap:F10} s) is inside it (k0 {k0}, step {step:R})");
                    }
                    double prev = (n - 1) * (double)step;
                    Assert.LessOrEqual(prev, (double)w + HazardLabController.BoundaryTolerance, $"window {w:0.00}: {n} is the FEWEST safe steps");
                    windows++;
                }
            Assert.AreEqual(300, windows);
            TestContext.Out.WriteLine($"METRIC F07A_02 step={(double)step:R} windows={windows} edge_cases_reported_as_may={mayCases}");
            Assert.AreEqual(0, HazardLabController.FirstSafeRehitSteps(0f, step), "no window: no warning gap");
            foreach (float w in new[] { 0.08f, 0.10f, 0.15f, 0.50f })
                TestContext.Out.WriteLine($"METRIC F07A_02 step={(double)step:R} window={w:0.00} first_safe_steps={HazardLabController.FirstSafeRehitSteps(w, step)} gap={HazardLabController.FirstSafeRehitGap(w, step):0.0000}");
        }

        [Test, Category("HazardLabF07A")]
        public void F07A_02b_HealthRuleUnchanged_Production050_Rejects25Steps_Accepts26()
        {
            Assert.AreEqual(0.5, DeathDebt.Core.Health.HealthModel.BaseInvulnerabilitySeconds, 0.0, "APPROVED production window");
            Assert.AreEqual(DeathDebt.Core.Health.HitOutcome.IgnoredInvulnerable, Rehit(0.5f, 50_000, 25), "25 steps (0.50 s on paper)");
            Assert.AreEqual(DeathDebt.Core.Health.HitOutcome.Applied, Rehit(0.5f, 50_000, 26), "26 steps (0.52 s)");
            Assert.AreEqual(DeathDebt.Core.Health.HitOutcome.IgnoredInvulnerable, Rehit(0.10f, 50_000, 5), "lab 0.10: 5 steps");
            Assert.AreEqual(DeathDebt.Core.Health.HitOutcome.Applied, Rehit(0.10f, 50_000, 6), "lab 0.10: 6 steps");
        }

        /// <summary>
        /// The panel warning in the running lab: text per spacing band and window, Distinct / Protected / Immune / Lethal unchanged, the
        /// note row actually rendered (and removed) on the Impact tab, and the lab window, Health window and camera view untouched.
        /// </summary>
        [UnityTest, Category("HazardLabF07A")]
        public IEnumerator F07A_03_SpacingWarning_BoundaryText_PanelRender_PoliciesAndCameraUnchanged()
        {
            HazardLabController lab = null;
            yield return F07Lab.Load(l => lab = l);
            // Unity stores the 0.02 s step as 0.0199999921 s at runtime (measured in F07A run 1), not the float 0.02f; the warning
            // reads Time.fixedDeltaTime, so its arithmetic uses the real step. F07A_02 covers both values.
            Assert.AreEqual(Step, Time.fixedDeltaTime, 1e-6f, "project fixed step ≈ 0.02 s (the warning quotes it)");
            TestContext.Out.WriteLine($"METRIC F07A_03 runtime_fixedDeltaTime={(double)Time.fixedDeltaTime:R} first_safe_steps_at_0.10={HazardLabController.FirstSafeRehitSteps(0.10f, Time.fixedDeltaTime)}");
            Assert.AreEqual(6, HazardLabController.FirstSafeRehitSteps(0.10f, Time.fixedDeltaTime), "runtime step: 0.10 s window → 6 steps");
            Assert.AreEqual(0.10f, lab.IFrameWindow, 1e-6f, "lab default window");
            var view0 = lab.View;
            float spacing0 = lab.Profile.volleySpacing;
            lab.SetPreset(P.Unprotected);

            string Note(float s, out bool warn) { lab.Profile.volleySpacing = s; return lab.SpacingNote(out warn); }
            bool w;

            string under = Note(0.08f, out w);
            Assert.IsTrue(w && under.Contains("under the 0.10 s") && under.Contains("0.12 s or more"), "under the window: " + under);
            string at = Note(0.10f, out w);
            TestContext.Out.WriteLine("METRIC F07A_03 note_at_0.10=" + at);
            Assert.IsTrue(w, "D-QA-F07-01: spacing equal to the window must warn: " + at);
            StringAssert.Contains("equals the 0.10 s i-frame window", at);
            StringAssert.Contains("may still be rejected", at);
            StringAssert.Contains("every 0.02 s", at);
            StringAssert.Contains("0.12 s or more", at);
            string above = Note(0.11f, out w);
            Assert.IsTrue(w && above.Contains("only just above") && above.Contains("0.12 s"), "0.11 s is still inside the may band: " + above);
            foreach (float s in new[] { 0.12f, 0.15f, 0.50f, 2.0f })
                Assert.IsNull(Note(s, out _), $"{s:0.00} s ≥ 0.12 s: no warning");

            lab.SetIFrameWindow(0.15f);
            Assert.IsTrue(Note(0.15f, out w) != null && w && lab.SpacingNote(out _).Contains("0.16 s"), "0.15 window: 0.15 warns, names 0.16");
            Assert.IsNull(Note(0.16f, out _), "0.15 window: 0.16 is safe");
            lab.SetIFrameWindow(0.5f);
            string half = Note(0.50f, out w);
            Assert.IsTrue(w && half.Contains("equals the 0.50 s") && half.Contains("0.52 s"), "0.50 window at 0.50: " + half);
            Assert.IsNull(Note(0.52f, out _), "0.50 window: 0.52 is safe");
            Assert.IsTrue(Note(0.30f, out w) != null && w, "0.50 window: 0.30 is under it");
            lab.SetIFrameWindow(0.10f);

            // Distinct hits: unchanged (no rejection warning; the skip note only below the window).
            lab.SetPreset(P.DistinctHits);
            Assert.IsNull(Note(0.10f, out w), "Distinct at the window: unchanged, no note");
            string d = Note(0.08f, out w);
            Assert.IsTrue(!w && d != null && d.Contains("skip"), "Distinct below the window: info note, not a warning: " + d);
            foreach (var p in new[] { P.Protected, P.Immune, P.Lethal })
            {
                lab.SetPreset(p);
                Assert.IsNull(Note(0.10f, out _), $"{p}: no spacing note");
            }

            // The note is really drawn on the Impact tab, and removed when it no longer applies.
            lab.SetPreset(P.Unprotected);
            lab.SetTab(HazardLabController.PanelTab.ImpactTest);
            lab.Profile.volleySpacing = 0.10f;
            yield return Repaints(lab);
            Assert.IsTrue(lab.LayoutRects.ContainsKey("spacing_note"), "boundary warning rendered on the panel");
            Assert.Greater(lab.LayoutRects["spacing_note"].height, 0f);
            lab.Profile.volleySpacing = 0.12f;
            yield return Repaints(lab);
            Assert.IsFalse(lab.LayoutRects.ContainsKey("spacing_note"), "no note at 0.12 s");

            // Nothing else moved: lab window, Health's window, production constant, camera view.
            Assert.AreEqual(0.10f, lab.health.invulnerabilitySeconds, 1e-6f, "lab Health window unchanged by the note");
            Assert.AreEqual(0.5, DeathDebt.Core.Health.HealthModel.BaseInvulnerabilitySeconds, 0.0);
            Assert.AreEqual(view0, lab.View, "camera view untouched");
            lab.Profile.volleySpacing = spacing0;
            lab.SetPreset(P.Protected);
        }

        static IEnumerator Repaints(HazardLabController lab)
        {
            int r0 = lab.PanelRepaints;
            float t = Time.realtimeSinceStartup;
            while (lab.PanelRepaints < r0 + 3 && Time.realtimeSinceStartup - t < 3f) yield return null;
            Assert.GreaterOrEqual(lab.PanelRepaints, r0 + 3, "the panel was not repainted (is the Game view visible?)");
        }
    }
}
