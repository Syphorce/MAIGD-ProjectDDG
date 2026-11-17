using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using P = DeathDebt.Experimental.HazardLabProfile.HitPreset;
using S = DeathDebt.Experimental.HazardLabReactionController.State;
using Tab = DeathDebt.Experimental.HazardLabController.PanelTab;
using V = DeathDebt.Experimental.HazardLabController.ViewMode;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// TNC-F06-007 Requirement C (documentation evidence, lab only): drives the Hazard Lab in Play Mode through the operating
    /// workflows and saves REAL Game-view screenshots (ScreenCapture, panel included) plus capture_manifest.csv and a numbers
    /// TSV. It never edits assets, never saves, and restores the lab tuning it touches at the end (Reset tuning to original).
    /// Input is labelled truthfully: F6 / Shift+F6 / Tab go through a VIRTUAL keyboard (Input System state events = SIMULATED);
    /// everything else calls the same lab methods the panel buttons call (API). Unity Editor windows (Inspector, Hierarchy,
    /// Project, Animator) are NOT captured by this tool. Watchdog: 240 s.
    /// Usage (Play Mode in CharacterLab.unity): <c>HazardLabF07Captures.Start(outDir, head)</c> or the menu item.
    /// </summary>
    public static class HazardLabF07Captures
    {
        public const float BudgetSeconds = 240f;
        const string Scene = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";

        sealed class Ctx
        {
            public string dir, head;
            public HazardLabController lab;
            public HazardLabReactionController r;
            public Keyboard kb;
            public float t0;
            public readonly StringBuilder log = new StringBuilder(), csv = new StringBuilder(), tsv = new StringBuilder();
            public readonly List<string> errors = new List<string>();
            public int shots;
        }
        static Ctx cur;

        [MenuItem("Death Debt/Character Lab/Hazard Lab/Capture F06-007 guide evidence (Play Mode)")]
        static void Menu()
        {
            string dir = EditorUtility.SaveFolderPanel("Folder for the F06-007 captures (outside the repo)", "", "captures");
            if (!string.IsNullOrEmpty(dir)) Debug.Log("[F07 captures] " + Start(dir, "unknown"));
        }

        public static string Start(string outDir, string head)
        {
            if (!EditorApplication.isPlaying) return "refused: enter Play Mode in " + Scene;
            var lab = UnityEngine.Object.FindFirstObjectByType<HazardLabController>();
            if (lab == null || lab.reaction == null) return "refused: no Hazard Lab in the open scene";
            if (cur != null) return "refused: already running";
            Directory.CreateDirectory(outDir);
            var x = new Ctx { dir = outDir, head = head, lab = lab, r = lab.reaction, t0 = Time.realtimeSinceStartup };
            x.csv.AppendLine("id,file,scene,visible_tab_or_window,object_or_asset,tested_input,timestamp,head,proof_status,limitations");
            x.tsv.AppendLine("case\tfamily\tdamage_hp\tpush_ns\thp_before\thp_after\thips_displacement_m\tledger");
            cur = x;
            Application.logMessageReceived += OnLog;
            lab.StartCoroutine(Guard(x, Run(x)));
            return "started; output -> " + outDir;
        }

        static void OnLog(string msg, string stack, LogType type)
        {
            if (cur != null && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)) cur.errors.Add(type + ": " + msg);
        }

        static IEnumerator Guard(Ctx x, IEnumerator body)
        {
            bool timedOut = false;
            while (true)
            {
                object c;
                try { if (!body.MoveNext()) break; c = body.Current; }
                catch (Exception e) { L(x, "EXCEPTION " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace); break; }
                if (Time.realtimeSinceStartup - x.t0 > BudgetSeconds) { timedOut = true; break; }
                yield return c;
            }
            Time.timeScale = 1f;
            try { x.lab.ResetTuningToOriginal(); x.lab.SetView(V.Follow); x.lab.SetTab(Tab.ImpactTest); x.lab.ResetLab("capture end"); } catch (Exception e) { L(x, "cleanup: " + e.Message); }
            if (x.kb != null) { InputSystem.QueueStateEvent(x.kb, new KeyboardState()); InputSystem.RemoveDevice(x.kb); }
            Application.logMessageReceived -= OnLog;
            L(x, $"console errors/exceptions during the run: {x.errors.Count}" + (x.errors.Count > 0 ? " — " + string.Join(" | ", x.errors.Take(8)) : ""));
            L(x, $"captures {x.shots}; wall {Time.realtimeSinceStartup - x.t0:F1} s (budget {BudgetSeconds} s); RESULT {(timedOut ? "TIMEOUT" : "DONE")}");
            File.WriteAllText(Path.Combine(x.dir, "capture_run_log.txt"), x.log.ToString());
            File.WriteAllText(Path.Combine(x.dir, "capture_manifest_game_view.csv"), x.csv.ToString());
            File.WriteAllText(Path.Combine(x.dir, "C05_damage_vs_push.tsv"), x.tsv.ToString());
            File.WriteAllText(Path.Combine(x.dir, "_DONE.txt"), timedOut ? "TIMEOUT" : "DONE");
            cur = null;
        }

        // ------------------------------------------------------------------ helpers

        static void L(Ctx x, string s) => x.log.AppendLine($"[{Time.realtimeSinceStartup - x.t0:F2}] {s}");

        static string Q(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";

        /// <summary>Saves the Game view (with the IMGUI panel) and writes one manifest row.</summary>
        static IEnumerator Shot(Ctx x, string id, string name, string visible, string obj, string input, string limits = "")
        {
            yield return Frames(3);   // let the panel repaint with the new state
            string file = $"{id}_{name}.png";
            ScreenCapture.CaptureScreenshot(Path.Combine(x.dir, file));
            yield return Frames(3);
            x.shots++;
            x.csv.AppendLine(string.Join(",", Q(id), Q(file), Q(Scene), Q(visible), Q(obj), Q(input), Q(DateTime.Now.ToString("s")), Q(x.head),
                Q("REAL Game-view capture (ScreenCapture, Play Mode); Unity Editor windows not shown"), Q(limits)));
            L(x, $"capture {file} | {visible} | input {input} | state {x.r.Current} HP {x.lab.health.Current} view {x.lab.View}");
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Real(float s) { float t = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t < s) yield return null; }
        static IEnumerator Until(Func<bool> c, float max) { float t = Time.realtimeSinceStartup; while (!c() && Time.realtimeSinceStartup - t < max) yield return null; }

        /// <summary>SIMULATED key press on a virtual keyboard (state event processed by the next frame's input update).</summary>
        static IEnumerator Key(Ctx x, params UnityEngine.InputSystem.Key[] keys)
        {
            if (x.kb == null) x.kb = InputSystem.AddDevice<Keyboard>("F07CaptureVirtualKeyboard");
            x.kb.MakeCurrent();
            InputSystem.QueueStateEvent(x.kb, new KeyboardState(keys));
            yield return Frames(2);
            InputSystem.QueueStateEvent(x.kb, new KeyboardState());
            yield return Frames(2);
        }

        static void Fold(Ctx x, string field, bool open)
        {
            var f = typeof(HazardLabController).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            if (f != null) f.SetValue(x.lab, open); else L(x, "fold field not found: " + field);
        }

        static void StandardShot(HazardLabController lab)
        {
            lab.Profile.fireHeight = 1.1f; lab.Profile.fireDistance = 6f; lab.Profile.projectileSpeed = 8f; lab.Profile.fireBearing = 0f;
        }

        static IEnumerator FreshCycle(Ctx x, string why)
        {
            Time.timeScale = 1f;
            x.lab.ResetLab(why);
            yield return Real(0.4f);
        }

        // ------------------------------------------------------------------ the walkthrough

        static IEnumerator Run(Ctx x)
        {
            var lab = x.lab; var r = x.r;
            yield return Until(() => r.Ready, 5f);
            lab.traceToConsole = false;
            lab.SetPreset(P.Protected);
            lab.SetView(V.Follow);
            lab.SetTab(Tab.ImpactTest);
            yield return FreshCycle(x, "capture start");
            L(x, $"Game view {Screen.width}x{Screen.height}; lab window {lab.IFrameWindow:0.00} s; HEAD {x.head}");

            // CAP-01 entry and interface ------------------------------------------------
            yield return Shot(x, "C01a", "entry_impact_tab_mouse_steers", "Game view: Hazard Lab panel, IMPACT TEST tab, gameplay mode (mouse captured)", "HazardLab (HazardLabController)", "none (Play pressed)");
            yield return Key(x, UnityEngine.InputSystem.Key.Tab);
            yield return Shot(x, "C01b", "tab_frees_mouse_for_panel", "Game view: panel mode after Tab (footer: Mouse FREE)", "InputRouter (ExperimentSystems) Menu mode", "Tab (SIMULATED virtual keyboard)");
            lab.SetTab(Tab.Recovery);
            yield return Shot(x, "C01c", "recovery_tab", "Game view: RECOVERY tab", "HazardLabController.Panel RecoveryTab", "tab button (API SetTab)");
            lab.SetTab(Tab.Advanced);
            yield return Shot(x, "C01d", "advanced_tab_lab_tools_shortcuts", "Game view: ADVANCED tab, LAB TOOLS (Camera [F6], Inset [Shift+F6], hotkeys)", "HazardLabController.Panel AdvancedTab", "tab button (API SetTab)");
            lab.SetTab(Tab.Cannons);
            yield return Shot(x, "C01e", "cannons_tab", "Game view: CANNONS tab", "HazardLab_CannonFamilies (runtime copy)", "tab button (API SetTab)");
            lab.SetTab(Tab.ImpactTest);
            yield return Key(x, UnityEngine.InputSystem.Key.Tab);

            // CAP-02 main camera ---------------------------------------------------------
            yield return Shot(x, "C02a", "F6_follow_controlled", "Game view: main camera Follow", "HazardLab/ObserverCamera (HazardLabObserverCamera)", "start view");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            yield return Real(0.8f);
            yield return Shot(x, "C02b", "F6_orbit_controlled", "Game view: main camera Orbit after F6", "HazardLab/ObserverCamera", "F6 (SIMULATED virtual keyboard)");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            yield return Real(0.8f);
            yield return Shot(x, "C02c", "F6_fixed_controlled", "Game view: main camera Fixed after F6", "HazardLab/ObserverFixedAnchor", "F6 (SIMULATED)");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            yield return Real(0.5f);
            yield return Shot(x, "C02d", "F6_first_person_controlled", "Game view: main camera First person after F6 (player camera)", "Player/PlayerCamera", "F6 (SIMULATED)");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);   // back to Follow
            yield return Real(0.5f);

            // ragdoll: before / after F6 (time frozen so the pose is identical)
            StandardShot(lab);
            lab.Profile.minRagdollSeconds = 3f;
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 4f);
            yield return Real(0.45f);
            Time.timeScale = 0f;
            yield return Real(0.6f);
            yield return Shot(x, "C02e", "ragdoll_BEFORE_follow", "Game view: ragdoll, main camera Follow (BEFORE F6)", "HazardLab/ObserverCamera; ragdoll hips", "Fire (API); time frozen (timeScale 0) for an identical pose");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            lab.observer.yaw += 70f;   // stands in for a mouse orbit (the panel button / API, not physical input)
            yield return Real(1.2f);
            yield return Shot(x, "C02f", "ragdoll_AFTER_F6_orbit", "Game view: same frozen ragdoll, main camera Orbit after F6 + 70° orbit", "HazardLab/ObserverCamera", "F6 (SIMULATED) + yaw +70° set by API (stands in for mouse)", "orbit angle set by API, not by a physical mouse");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            yield return Real(0.8f);
            yield return Shot(x, "C02g", "ragdoll_AFTER_F6_fixed", "Game view: same frozen ragdoll, main camera Fixed", "HazardLab/ObserverFixedAnchor", "F6 (SIMULATED)");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            yield return Real(0.5f);
            yield return Shot(x, "C02h", "ragdoll_AFTER_F6_first_person", "Game view: same frozen ragdoll, First person (player camera at the parked root)", "Player/PlayerCamera", "F6 (SIMULATED)", "first person looks from the parked gameplay root, not the body");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);   // Follow
            Time.timeScale = 1f;
            // get-up: before / after
            yield return Until(() => r.Current == S.Recovering, 8f);
            yield return Real(0.35f);
            Time.timeScale = 0f;
            yield return Real(0.6f);
            yield return Shot(x, "C02i", "getup_BEFORE_follow", "Game view: get-up, main camera Follow (BEFORE F6)", "HazardLab/ObserverCamera", "time frozen");
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            lab.observer.yaw -= 80f;
            lab.observer.pitch = 25f;
            yield return Real(1.2f);
            yield return Shot(x, "C02j", "getup_AFTER_F6_orbit", "Game view: same frozen get-up, Orbit after F6 (−80°, pitch 25)", "HazardLab/ObserverCamera", "F6 (SIMULATED) + yaw/pitch set by API (stands in for mouse/stick)", "orbit angle set by API");
            Time.timeScale = 1f;
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            yield return Key(x, UnityEngine.InputSystem.Key.F6);
            yield return Key(x, UnityEngine.InputSystem.Key.F6);   // Orbit → Fixed → FP → Follow
            yield return Until(() => r.Current == S.Controlled, 8f);
            yield return Key(x, UnityEngine.InputSystem.Key.LeftShift, UnityEngine.InputSystem.Key.F6);
            yield return Real(0.4f);
            yield return Shot(x, "C02k", "ShiftF6_optional_inset_lower_left", "Game view: optional rig inset (rear 3/4) lower-left, panel unobstructed", "HazardLab/PlayerCharacterRig InspectionCamera", "Shift+F6 (SIMULATED)");
            for (int i = 0; i < 3; i++) yield return Key(x, UnityEngine.InputSystem.Key.LeftShift, UnityEngine.InputSystem.Key.F6);   // back to Off
            L(x, "inset after cycling: " + lab.InsetView);

            // CAP-03 i-frames ------------------------------------------------------------
            yield return FreshCycle(x, "C03");
            lab.ApplyRepeatHitSetup();
            lab.SetIFrameWindow(0.10f);
            lab.Profile.volleyShots = 4;
            lab.Profile.volleySpacing = 0.08f;
            yield return Shot(x, "C03a", "iframe_window_010_spacing_008_warning", "Game view: IMPACT TEST, REPEAT-HIT: I-frame window (lab) 0.10 s, spacing 0.08 s, Unprotected warning", "HazardLab_Profile (runtime copy) iFrameSeconds", "panel values set by API");
            lab.FireVolley();
            yield return Until(() => r.Current != S.Controlled, 3f);
            yield return Until(() => !lab.VolleyActive, 5f);
            yield return Real(1.0f);
            yield return Shot(x, "C03b", "iframe_unprotected_008_outcome", "Game view: counters + last ledger rows after the 0.08 s volley", "HazardLab ledger", "FIRE ×4 (API)");
            L(x, "C03b ledger: " + string.Join(" | ", lab.Ledger.Select(s => $"#{s.serial} acc@{s.acceptedAt:F2} rej@{s.firstWindowRejectAt:F2} {s.result}")));
            yield return FreshCycle(x, "C03c");
            lab.SetPreset(P.DistinctHits);
            yield return Shot(x, "C03c", "distinct_rule_note_no_warning", "Game view: Distinct preset at 0.08 s: explanatory note instead of a rejection warning", "HazardLab_Profile preset DistinctHits", "preset button (API)");
            lab.FireVolley();
            yield return Until(() => r.Current != S.Controlled, 3f);
            yield return Until(() => !lab.VolleyActive, 5f);
            yield return Real(1.0f);
            yield return Shot(x, "C03d", "distinct_008_outcome", "Game view: Distinct volley outcome (window skipped while down; one damage per projectile)", "HazardLab ledger", "FIRE ×4 (API)");
            L(x, "C03d ledger: " + string.Join(" | ", lab.Ledger.Select(s => $"#{s.serial} acc@{s.acceptedAt:F2} distinct={s.distinctRule} {s.result}")));
            lab.SetPreset(P.Protected);

            // CAP-04 cannon families + CAP-05 damage vs push ------------------------------
            lab.SetTab(Tab.Cannons);
            foreach (var (kind, id, nm) in new[] { (HazardKind.Cube, "C04a", "linear"), (HazardKind.HalfMoon, "C04b", "halfmoon"), (HazardKind.Cone, "C04c", "cone") })
            {
                yield return FreshCycle(x, id);
                lab.SelectFamily(kind);
                StandardShot(lab);
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 4f);
                yield return Real(0.35f);
                yield return Shot(x, id, nm + "_impact", $"Game view: CANNONS tab, {nm} family, body knocked down", "HazardLab_CannonFamilies " + nm, "family button + FIRE (API)");
            }
            foreach (var (id, dmg, push) in new[] { ("C05a", 20, 100f), ("C05b", 20, 300f), ("C05c", 40, 100f) })
            {
                yield return FreshCycle(x, id);
                lab.SelectFamily(HazardKind.Cube);
                lab.Families.linear.damage = dmg;
                lab.Families.linear.impulse = push;
                StandardShot(lab);
                int hp0 = lab.health.Current;
                var start = lab.motor.transform.position;
                lab.Fire();
                yield return Until(() => r.Current == S.Ragdolled, 4f);
                yield return Real(1.4f);
                var hips = r.Ragdoll.Hips.transform.position;
                float disp = Vector3.Distance(new Vector3(hips.x, 0f, hips.z), new Vector3(start.x, 0f, start.z));
                x.tsv.AppendLine($"{id}\tLinear\t{dmg}\t{push:0}\t{hp0}\t{lab.health.Current}\t{disp:F2}\t{string.Join(" | ", lab.Ledger.Select(s => $"#{s.serial} -{s.damage} {s.result}"))}");
                yield return Shot(x, id, $"linear_damage{dmg}_push{push:0}", $"Game view: CANNONS tab, Linear Damage {dmg} HP, Push {push:0} N·s, 1.4 s after the hit", "HazardLab_CannonFamilies (runtime copy)", "family sliders set by API + FIRE", "displacement measured hips vs start, horizontal");
            }
            lab.ResetTuningToOriginal();

            // CAP-06 shot geometry ---------------------------------------------------------
            lab.DisableFamilies();
            lab.SetTab(Tab.ImpactTest);
            yield return FreshCycle(x, "C06");
            lab.Profile.fireDistance = 6f; lab.Profile.fireHeight = 1.5f; lab.Profile.projectileSpeed = 8f; lab.SetBearing(90f);
            yield return Shot(x, "C06a", "shot_geometry_right_6m_h15", "Game view: IMPACT TEST shot card: origin Right, distance 6 m, height 1.5 m, speed 8 m/s (launch marker visible)", "HazardLab launch marker", "panel values set by API");
            lab.SetImpulseScalesWithSpeed(true);
            yield return Shot(x, "C06b", "x_speed_on", "Game view: × speed ON (push scales with shot speed)", "HazardLab_Profile impulseScalesWithSpeed", "button (API)");
            lab.SetImpulseScalesWithSpeed(false);
            lab.SetBearing(0f);

            // CAP-07 temporary vs saved -----------------------------------------------------
            lab.SetTab(Tab.Cannons);
            lab.SelectFamily(HazardKind.HalfMoon);
            lab.Families.halfMoon.impulse = 250f;
            lab.Families.halfMoon.damage = 45;
            yield return Shot(x, "C07a", "runtime_edit_not_saved", "Game view: CANNONS tab after runtime edits (Half-Moon 45 HP / 250 N·s) — not saved", "HazardLab_CannonFamilies (runtime copy)", "slider values set by API");
            lab.ResetTuningToOriginal();
            yield return Shot(x, "C07b", "after_reset_tuning_to_original", "Game view: after 'Reset tuning to original' (saved asset values back)", "HazardLab_CannonFamilies.asset values", "button (API ResetTuningToOriginal)");
            lab.DisableFamilies();

            // CAP-08 repeat-hit ledger -------------------------------------------------------
            lab.SetTab(Tab.ImpactTest);
            yield return FreshCycle(x, "C08");
            lab.ApplyRepeatHitSetup();
            lab.Profile.volleyShots = 3; lab.Profile.volleySpacing = 0.6f;
            lab.FireVolley();
            yield return Until(() => r.Current != S.Controlled, 3f);
            yield return Until(() => !lab.VolleyActive, 5f);
            yield return Real(1.0f);
            yield return Shot(x, "C08a", "repeat_hit_volley_counters", "Game view: REPEAT-HIT counters and last ledger rows (3 shots, 0.6 s)", "HazardLab ledger", "FIRE ×3 (API)");
            lab.SetTab(Tab.Advanced);
            Fold(x, "foldTools", false); Fold(x, "foldStats", true); Fold(x, "foldLedger", true);
            yield return Shot(x, "C08b", "advanced_ledger", "Game view: ADVANCED tab, statistics + per-shot ledger expanded", "HazardLab ledger", "folds opened by the capture tool");
            Fold(x, "foldLedger", false); Fold(x, "foldTools", true);
            lab.SetPreset(P.Protected);

            // CAP-09 ragdoll / recovery ---------------------------------------------------------
            lab.SetTab(Tab.Recovery);
            yield return FreshCycle(x, "C09");
            lab.Profile.minRagdollSeconds = 1.5f;
            StandardShot(lab);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 4f);
            yield return Real(0.5f);
            yield return Shot(x, "C09a", "recovery_tab_knockdown_hold", "Game view: RECOVERY tab during the knockdown hold", "HazardLab_Profile minRagdollSeconds / get-up settings", "FIRE (API)");
            yield return Until(() => r.Current == S.Recovering, 6f);
            yield return Real(0.4f);
            yield return Shot(x, "C09b", "recovery_tab_getting_up", "Game view: RECOVERY tab during the get-up clip", "get-up clip (HazardLab_Profile faceUp/faceDown clips)", "none");
            lab.SetPreset(P.Unprotected);
            var hips2 = r.Ragdoll.Hips.transform.position;
            lab.Profile.fireHeight = Mathf.Clamp(hips2.y - lab.motor.transform.position.y, 0.3f, 1.1f);
            lab.Profile.fireDistance = 1.2f; lab.Profile.projectileSpeed = 20f; lab.Profile.fireBearing = 0f;
            lab.Fire();
            yield return Real(0.5f);
            yield return Shot(x, "C09c", "rehit_during_getup", "Game view: a hit during the get-up (Unprotected): back to ragdoll if it lands", "HazardLab ledger", "FIRE (API)", "whether the shot lands depends on the moving body; see the badge / ledger");
            L(x, "C09c ledger: " + string.Join(" | ", lab.Ledger.Select(s => $"#{s.serial} {s.stateAtContact} {s.result}")));
            lab.SetPreset(P.Protected);
            yield return Until(() => r.Current == S.Controlled, 10f);

            // CAP-10 VFX preview -----------------------------------------------------------------
            lab.SetTab(Tab.Advanced);
            yield return FreshCycle(x, "C10");
            lab.PreviewVfx();
            yield return Real(0.25f);
            yield return Shot(x, "C10a", "vfx_preview_at_launch_marker", "Game view: VFX [6] preview at the launch marker (particles only, no damage)", "HazardLabController.previewVfx (see survey)", "VFX button (API PreviewVfx)");
            lab.ClearVfx();

            // CAP-12 animation preview --------------------------------------------------------------
            lab.NextClip();
            yield return Real(0.8f);
            yield return Shot(x, "C12a", "clip_preview_5", "Game view: Clip [5] preview on the standing body", "HazardLabReactionController PreviewStates", "Clip button (API NextClip)");
            for (int i = 0; i < 20 && lab.reaction.PreviewActive; i++) lab.NextClip();
            if (lab.reaction.PreviewActive) lab.reaction.StopPreview("capture");
            lab.SetTab(Tab.Recovery);
            lab.NextGetUpVariant(true);
            yield return Shot(x, "C12b", "getup_clip_variant_next", "Game view: RECOVERY tab after 'Next' face-up clip variant", "HazardLab_Profile faceUpClips", "Next button (API NextGetUpVariant)");
            lab.ResetTuningToOriginal();

            // CAP-13 diagnostics -------------------------------------------------------------------
            lab.SetTab(Tab.ImpactTest);
            yield return FreshCycle(x, "C13");
            lab.SetPreset(P.Immune);
            StandardShot(lab);
            lab.Fire();
            yield return Real(1.2f);
            yield return Shot(x, "C13a", "immune_rejected_no_damage", "Game view: Immune preset: shot rejected by Health, no knockdown", "PlayerHealth.Invulnerable (QA immunity)", "preset + FIRE (API)");
            lab.SetPreset(P.Protected);
            yield return FreshCycle(x, "C13b");
            lab.SetImpulseOverride(true, 400f); lab.SetBearing(180f);
            lab.FireVolley();
            yield return Until(() => r.Current != S.Controlled, 3f);
            yield return Until(() => !lab.VolleyActive, 5f);
            yield return Real(0.8f);
            yield return Shot(x, "C13b", "protected_blocked_shots", "Game view: Protected preset: follow-ups blocked while down", "HazardLab Protected gate", "FIRE ×3 (API)");
            lab.SetTab(Tab.Advanced);
            Fold(x, "foldTools", false); Fold(x, "foldStats", true); Fold(x, "foldTrace", true);
            yield return Shot(x, "C13c", "advanced_trace", "Game view: ADVANCED tab, statistics + trace expanded", "HazardLab trace", "folds opened by the capture tool");
            Fold(x, "foldTrace", false); Fold(x, "foldTools", true);
            lab.SetBearing(0f);

            // CAP-11 outfit swap (the supported in-lab body change) — last, because it rebuilds the worn body ------------------
            lab.SetTab(Tab.ImpactTest);
            yield return FreshCycle(x, "C11");
            var rig = lab.characterRig;
            int before = rig.OutfitId;
            yield return Shot(x, "C11a", "outfit_before", $"Game view: worn outfit CV{before:00} before F2", "PlayerCharacterRig.library (CharacterVariationLibrary)", "none");
            yield return Key(x, UnityEngine.InputSystem.Key.F2);
            yield return Real(0.6f);
            yield return Shot(x, "C11b", "outfit_after_F2", $"Game view: worn outfit CV{rig.OutfitId:00} after F2", "PlayerCharacterRig.Wear", "F2 (SIMULATED virtual keyboard)");
            StandardShot(lab);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 4f);
            yield return Real(0.5f);
            yield return Shot(x, "C11c", "ragdoll_after_outfit_swap", $"Game view: knockdown after the swap (CV{rig.OutfitId:00}) — does the ragdoll follow the new body?", "RuntimeRagdollRig / HazardLabReactionController", "FIRE (API)", "observational; see run log for the reaction's bound body");
            L(x, $"C11: outfit {before} → {rig.OutfitId}; reaction state {r.Current}; ragdoll hips {(r.Ragdoll != null && r.Ragdoll.Hips != null ? r.Ragdoll.Hips.name : "none")}; ready {r.Ready}");
            yield return Until(() => r.Current == S.Controlled, 10f);
            yield return Key(x, UnityEngine.InputSystem.Key.F1);   // back to the original outfit
            yield return Real(0.6f);
            L(x, "outfit restored: " + rig.OutfitId);
        }
    }
}
