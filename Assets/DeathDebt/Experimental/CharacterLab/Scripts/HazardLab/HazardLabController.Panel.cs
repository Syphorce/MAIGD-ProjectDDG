using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-HAZLAB-UX-01: the Hazard Lab panel (lab only, IMGUI). Replaces the R1 single 430 px scroll list with a scalable,
    /// three-tab panel: IMPACT TEST (default; impulse, shot, Fire/Reset/Replay, repeat-hit volley), RECOVERY (separate knockdown-hold
    /// and get-up clocks), ADVANCED (expert sliders, statistics, ledger, trace, panel size). A persistent badge shows state and
    /// Health. Every control calls the same controller setters/actions as the hotkeys; the panel holds no test state of its own.
    /// Sizes are designed at 1080p and scale with the Game view height × the profile's UI scale; the panel never takes more than
    /// half the Game view width.
    /// </summary>
    public partial class HazardLabController
    {
        public enum PanelTab { ImpactTest, Recovery, Advanced, Cannons, Experiments }   // Cannons: TNC-F06-006, Experiments: TNC-LEP-003 (appended; ordinals kept)

        /// <summary>The visible tab (Impact Test by default).</summary>
        public PanelTab Tab { get; private set; }
        public void SetTab(PanelTab t) => Tab = t;

        /// <summary>True while a panel number box has the keyboard: lab hotkeys are then suppressed (typing 4 must not cycle the view).</summary>
        public bool TypingInPanel { get; private set; }
        /// <summary>QA hook: screen rects (GUI coordinates, top-left origin) of key controls from the last repaint.</summary>
        public readonly Dictionary<string, Rect> LayoutRects = new Dictionary<string, Rect>();
        /// <summary>QA hook: the scale used at the last repaint (Game view height / 1080 × UI scale).</summary>
        public float PanelScale { get; private set; } = 1f;
        /// <summary>QA hook: the visible tab's content fitted its viewport at the last repaint (no scrolling needed).</summary>
        public bool TabContentFits { get; private set; }
        /// <summary>QA hook: the smallest font size (px) any panel text uses at the current scale.</summary>
        public int SmallestFontPx { get; private set; }
        /// <summary>QA hook: the badge's state and HP texts fit side by side at the last repaint (QA D-UX-QA-02).</summary>
        public bool BadgeFits { get; private set; } = true;
        /// <summary>QA hook: repaints drawn (lets a test wait for a fresh layout).</summary>
        public int PanelRepaints { get; private set; }

        /// <summary>True when the control's last recorded rect lies inside both the Game view and the unscrolled tab viewport.</summary>
        public bool IsVisibleWithoutScroll(string key)
        {
            if (!LayoutRects.TryGetValue(key, out var r) || !LayoutRects.TryGetValue("panel", out var panel)) return false;
            var screen = new Rect(0f, 0f, Screen.width, Screen.height);
            bool inViewport = !LayoutRects.TryGetValue("viewport", out var vp) || !InsideTabBody(key) ||
                              (r.yMin >= vp.yMin - 0.5f && r.yMax <= vp.yMax + 0.5f && scrolls[(int)Tab].y < 0.5f);
            return r.width > 0f && Contains(screen, r) && Contains(panel, r) && inViewport;
        }

        static bool InsideTabBody(string key) => !(key == "panel" || key == "badge" || key == "save" || key == "viewport" || key.StartsWith("tab_"));
        static bool Contains(Rect outer, Rect r) => r.xMin >= outer.xMin - 0.5f && r.yMin >= outer.yMin - 0.5f && r.xMax <= outer.xMax + 0.5f && r.yMax <= outer.yMax + 0.5f;

        readonly Vector2[] scrolls = new Vector2[System.Enum.GetValues(typeof(PanelTab)).Length];   // one scroll position per tab
        readonly Dictionary<string, string> numBuf = new Dictionary<string, string>();
        bool foldTools = true, foldTune, foldLegs, foldTiming, foldVolley, foldStats = true, foldLedger, foldTrace, foldPanel;

        // ======================= OnGUI =======================

        void OnGUI()
        {
            if (!showPanel || Profile == null) { TypingInPanel = false; return; }
            var p = Profile;
            float scale = Mathf.Clamp(Screen.height / 1080f, 0.4f, 3f) * Mathf.Clamp(p.uiScale, 0.7f, 1.6f);
            EnsureSkin(scale);
            var ev = Event.current;
            if (TypingInPanel && ev.type == EventType.KeyDown &&
                (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter || ev.keyCode == KeyCode.Escape || ev.keyCode == KeyCode.Tab))
            {
                GUIUtility.keyboardControl = 0; // leave the number box; the value is already applied
                ev.Use();
            }

            float w = Mathf.Min(Mathf.Clamp(p.panelWidth, 480f, 960f) * scale, Screen.width * 0.5f);
            float m = S(10f);
            var area = new Rect(Screen.width - w - m, m, w, Screen.height - 2f * m);
            if (ev.type == EventType.Repaint) LayoutRects["panel"] = area;
            GUILayout.BeginArea(area, sk.panel);
            Header();
            Badge();
            Tabs();
            int ti = (int)Tab;
            scrolls[ti] = GUILayout.BeginScrollView(scrolls[ti], false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            switch (Tab)
            {
                case PanelTab.ImpactTest: ImpactTab(p); break;
                case PanelTab.Recovery: RecoveryTab(p); break;
                case PanelTab.Cannons: CannonsTab(p); break;
                case PanelTab.Experiments: if (ExperimentsTabVisible) ExperimentsTab(p); else AdvancedTab(p); break;   // TNC-LEP-003
                default: AdvancedTab(p); break;
            }
            GUILayout.Label(GUIContent.none, GUIStyle.none, GUILayout.Height(1f));
            Mark("content_end");
            GUILayout.EndScrollView();
            Mark("viewport");
            Footer(p);
            GUILayout.EndArea();

            if (ev.type == EventType.Repaint)
            {
                if (LayoutRects.TryGetValue("content_end", out var ce) && LayoutRects.TryGetValue("viewport", out var vp))
                    TabContentFits = ce.yMax + scrolls[ti].y <= vp.yMax + 0.5f;
                PanelScale = scale;
                PanelRepaints++;
            }
            string focused = GUI.GetNameOfFocusedControl();
            TypingInPanel = GUIUtility.keyboardControl != 0 && focused != null && focused.StartsWith("hl:");
        }

        // ======================= persistent parts =======================

        void Header()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("HAZARD LAB", sk.title);
            GUILayout.FlexibleSpace();
            GUILayout.Label("Character Lab · experimental · all values TEMP", sk.dimRight);
            GUILayout.EndHorizontal();
        }

        void Badge()
        {
            var st = reaction != null ? reaction.Current : HazardLabReactionController.State.Controlled;
            GUIStyle bg; string main;
            switch (st)
            {
                case HazardLabReactionController.State.Ragdolled:
                    bg = sk.badgeOrange;
                    main = reaction.HoldRemaining > 0f ? $"KNOCKED DOWN · hold {reaction.HoldTime:F1}/{Profile.minRagdollSeconds:F1} s"
                         : reaction.RecoveryWaitingForSpace ? "KNOCKED DOWN · waiting for space" : "KNOCKED DOWN · settling";
                    break;
                case HazardLabReactionController.State.Recovering:
                    bg = sk.badgeAmber;
                    main = Profile.getUpTargetSeconds > 0f ? $"GETTING UP · {reaction.RecoveryElapsed:F1}/{Profile.getUpTargetSeconds:F1} s" : $"GETTING UP · {reaction.RecoveryElapsed:F1} s";
                    break;
                case HazardLabReactionController.State.Dead:
                    bg = sk.badgeRed; main = "DEAD · stays down until Reset (R)"; break;
                default:
                    bg = sk.badgeGreen; main = "CONTROLLED"; break;
            }
            string hp = health != null ? $"HP {health.Current}/{health.Max}{(health.IsImmune ? $" · i-frames {health.ImmuneRemaining:F1}s" : "")}" : "HP -";
            GUILayout.BeginHorizontal(bg);
            GUILayout.Label(new GUIContent(main, "Lab state of the worn body. Control (movement) returns only when the get-up and its blend-out have finished."), sk.badgeText);
            GUILayout.FlexibleSpace();
            GUILayout.Label(new GUIContent(hp, $"Health is the only damage authority. Lab i-frame window {IFrameWindow:0.00} s after each accepted hit (production: 0.5 s)."), sk.badgeText);
            GUILayout.EndHorizontal();
            Mark("badge");
            if (Event.current.type == EventType.Repaint && LayoutRects.TryGetValue("badge", out var br))
                BadgeFits = sk.badgeText.CalcSize(new GUIContent(main)).x + sk.badgeText.CalcSize(new GUIContent(hp)).x + bg.padding.horizontal <= br.width + 0.5f;
            if (VolleyActive) GUILayout.Label($"Volley running: {VolleyShotsLeft} follow-up shot(s) still to launch", sk.accent);
            if (ActiveSelection != null)   // TNC-LEP-003
                GUILayout.Label($"EXPERIMENT {ActiveSelection.SelectionId} · {ActiveSelection.Mode} · {(motor != null && motor.feel != null ? motor.feel.name : "-")}" +
                                (AutoResetPending ? $" · DEFEATED, automatic reset in {AutoResetRemaining:F1} s" : ""), AutoResetPending ? sk.warn : sk.accent);
            if (HandlerConflict != null) GUILayout.Label($"Hit handler owned by {HandlerConflict}: lab hits disabled", sk.warn);
        }

        void Tabs()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("IMPACT TEST", "Impulse, shot, Fire / Reset / Replay and the repeat-hit volley"), Tab == PanelTab.ImpactTest ? sk.tabOn : sk.tab)) Tab = PanelTab.ImpactTest;
            Mark("tab_impact");
            if (GUILayout.Button(new GUIContent("RECOVERY", "Knockdown hold and get-up: separate clocks, clips, hit interrupts"), Tab == PanelTab.Recovery ? sk.tabOn : sk.tab)) Tab = PanelTab.Recovery;
            Mark("tab_recovery");
            if (GUILayout.Button(new GUIContent("ADVANCED", "Lab tools, expert tuning, statistics, ledger, trace and panel size"), Tab == PanelTab.Advanced ? sk.tabOn : sk.tab)) Tab = PanelTab.Advanced;
            Mark("tab_advanced");
            if (Families != null)
            {
                if (GUILayout.Button(new GUIContent("CANNONS", "F06-006: Linear / Half-Moon / Cone families, per-family damage and push, distinct-hit rule"), Tab == PanelTab.Cannons ? sk.tabOn : sk.tab)) Tab = PanelTab.Cannons;
                Mark("tab_cannons");
            }
            if (ExperimentsTabVisible)   // TNC-LEP-003: only when at least one experiment selection is registered
            {
                if (GUILayout.Button(new GUIContent("EXPERIMENTS", "TNC-LEP-003: select EXP-01/02/03 configurations, modules or single hazards (Movement_V2), back to Existing Lab Tests"), Tab == PanelTab.Experiments ? sk.tabOn : sk.tab)) Tab = PanelTab.Experiments;
                Mark("tab_experiments");
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(S(4f));
        }

        void Footer(HazardLabProfile p)
        {
            GUILayout.Space(S(4f));
            string tip = GUI.tooltip;
            GUILayout.Label(string.IsNullOrEmpty(tip)
                ? (panelMode ? "Mouse FREE for the panel (movement paused) · Tab: back to play · F6: camera · 0: hide panel"
                             : "Tab: free the mouse to use the panel · F6: camera · 0: hide panel · hover a control for help")
                : "ⓘ " + tip, sk.help);
            GUILayout.BeginHorizontal();
#if UNITY_EDITOR
            if (profile != null)
            {
                if (GUILayout.Button(new GUIContent("Save to profile", "Writes every panel value (TEMP) to HazardLab_Profile.asset so it survives Play Mode. Moving sliders alone only edits a runtime copy."), sk.btn, GUILayout.Width(S(170f)))) SaveToProfile();
                Mark("save");
            }
#endif
            GUILayout.Label($"Camera [F6] {View} · i-frames {IFrameWindow:0.00} s · Station [8] {StationName}", sk.dimRight);
            Mark("footer_status");
            GUILayout.EndHorizontal();
        }

        // ======================= IMPACT TEST =======================

        void ImpactTab(HazardLabProfile p)
        {
            // ---- impulse ----
            if (p.FamilyActive) GUILayout.Label("Cannon family ON (CANNONS tab): each hit uses its family's Push; this card applies with the family Off.", sk.warn);
            GUILayout.BeginVertical(sk.card);
            GUILayout.BeginHorizontal();
            GUILayout.Label("IMPACT IMPULSE", sk.h);
            GUILayout.FlexibleSpace();
            GUILayout.Label("Override", sk.bodyRight);
            if (Switch(p.impulseOverride, "ON: the number below is the push for every hit. OFF: the Light/Heavy preset supplies the push (Light 100, Heavy 300 N·s)."))
                SetImpulseOverride(!p.impulseOverride);
            Mark("override");
            GUILayout.EndHorizontal();
            GUILayout.Label(p.impulseOverride ? "Changes the ragdoll push only — not damage, shot speed or joint limits."
                : $"Override OFF: the {p.impact} preset pushes {p.EffectiveImpulse:F0} N·s. Moving the slider or a quick value turns override ON.", sk.dim);
            GUILayout.BeginHorizontal();
            float imp = p.EffectiveImpulse;
            float nImp = SliderCore(imp, 0f, 600f, 5f, "impulse_slider", "Impact impulse: total momentum the hit adds to the ragdoll (N·s). Tested 0–500.");
            nImp = NumberField("impulse", nImp, 0f, 600f, "0");
            Mark("field_impulse");
            GUILayout.Label("N·s", sk.unit, GUILayout.Width(S(46f)));
            GUILayout.EndHorizontal();
            if (!Mathf.Approximately(nImp, imp)) SetImpulseValue(nImp);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Quick set", sk.btnLabel, GUILayout.Width(S(110f)));
            foreach (var q in QuickImpulses)
            {
                bool on = p.impulseOverride && Mathf.Abs(p.impactImpulse - q) < 0.5f;
                if (GUILayout.Button(new GUIContent(q.ToString("0"), $"Override ON at {q:0} N·s{(q == 400f ? " (the HCD's preferred push)" : "")}"), on ? sk.btnOn : sk.btn)) SetImpulseOverride(true, q);
                Mark("quick_" + q.ToString("0"));
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Stiffness [−]", "Light / Heavy preset: leg resistance always; also the push while override is OFF."), sk.btnLabel, GUILayout.Width(S(110f)));
            if (GUILayout.Button(new GUIContent($"Light ({PresetTotal(p.light):0} N·s)", "Stiff legs, controlled fall"), p.impact == HazardLabProfile.ImpactStrength.Light ? sk.btnOn : sk.btn)) SetImpact(HazardLabProfile.ImpactStrength.Light);
            Mark("light");
            if (GUILayout.Button(new GUIContent($"Heavy ({PresetTotal(p.heavy):0} N·s)", "Loose legs, dramatic fold (inside the leg limits)"), p.impact == HazardLabProfile.ImpactStrength.Heavy ? sk.btnOn : sk.btn)) SetImpact(HazardLabProfile.ImpactStrength.Heavy);
            Mark("heavy");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            float bias = p.EffectiveUpwardBias;
            GUILayout.Label(new GUIContent("Upward bias", "0 = flat along the shot, 1 = 45° upward. Presets: Light 0.05, Heavy 0.2."), sk.rowLabel, GUILayout.Width(S(110f)));
            float nBias = SliderCore(bias, 0f, 1f, 0.05f, "bias_slider", "Upward bias of the push");
            nBias = NumberField("bias", nBias, 0f, 1f, "0.00");
            if (!Mathf.Approximately(nBias, bias))
            {
                if (p.impulseOverride) p.impactUpwardBias = nBias;
                else SetImpulseOverride(true, p.EffectiveImpulse, nBias);
            }
            if (GUILayout.Button(new GUIContent(p.impulseScalesWithSpeed ? "× speed ON" : "× speed off", "ON: impulse × shot speed / reference speed (clamped 0.5–2). OFF (default): impulse is exactly the number set."),
                    p.impulseScalesWithSpeed ? sk.btnOn : sk.btn, GUILayout.Width(S(120f)))) SetImpulseScalesWithSpeed(!p.impulseScalesWithSpeed);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // ---- shot ----
            GUILayout.BeginVertical(sk.card);
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Shot origin", "Where the shot comes from, relative to the character's facing"), sk.h, GUILayout.Width(S(150f)));
            OriginButton("Front", 0f, "origin_front");
            OriginButton("Right", 90f, "origin_right");
            OriginButton("Back", 180f, "origin_back");
            OriginButton("Left", -90f, "origin_left");
            GUILayout.EndHorizontal();
            bool custom = !IsBearing(0f) && !IsBearing(90f) && !IsBearing(180f) && !IsBearing(-90f);
            if (custom) GUILayout.Label($"Custom bearing {p.fireBearing:F0}° (Advanced ▸ Lab tools)", sk.dim);
            if (FloorRoomAhead < 7f)
                GUILayout.Label(new GUIContent($"Only {FloorRoomAhead:F1} m of floor in the push direction — Reset re-centres the body.",
                    "Strong or repeated pushes can carry the body off the floor edge (recovery then relocates it). Reset returns to the spawn; Back has the most room there."), sk.warn);
            p.fireDistance = SliderRow("dist", "Launch distance", "Distance from the body at launch (m)", p.fireDistance, 2f, 12f, 0.1f, "0.0", "m");
            p.fireHeight = SliderRow("height", "Launch height", LaunchHeight > p.fireHeight + 1e-3f ? $"Raised to {LaunchHeight:0.00} m so the box clears the floor" : "Height above the feet (m); linear shots fly flat",
                p.fireHeight, 0.3f, 1.9f, 0.05f, "0.00", "m");
            p.projectileSpeed = SliderRow("speed", "Shot speed", "m/s; 0 = the hazard's own speed (Cube 4). Does not change the push unless × speed is ON.", p.projectileSpeed, 0f, 20f, 0.5f, "0.0", "m/s");
            GUILayout.EndVertical();

            // ---- fire / reset / replay ----
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("FIRE  [1]", "Fire one real Cube hazard at the character"), sk.fire, GUILayout.Width(S(220f)))) Fire();
            Mark("fire");
            if (GUILayout.Button(new GUIContent("RESET  [R]", "Reset the character, Health and the test cycle (also Backspace)"), sk.big)) ResetLab("panel");
            Mark("reset");
            if (GUILayout.Button(new GUIContent("REPLAY  [2]", "Reset, then the same shot (or volley) again"), sk.big)) Replay();
            Mark("replay");
            GUILayout.EndHorizontal();
            GUILayout.Label(new GUIContent(LastHitText(), "Requested = the impulse set. Measured = horizontal momentum the whole ragdoll gained along the shot, one physics step after the hit (contacts and friction make it vary a little)."), sk.lastHit);
            Mark("lasthit");

            // ---- repeat-hit volley ----
            GUILayout.BeginVertical(sk.card);
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("REPEAT-HIT TEST", $"Several real projectiles at a knocked-down body (lab only). Health decides damage with the lab i-frame window ({IFrameWindow:0.00} s)."), sk.h);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent($"FIRE ×{Mathf.Clamp(p.volleyShots, 1, 5)}  [=]", "Shot 1 now; the rest launch after the knockdown, aimed at the downed body"), sk.accentBtn, GUILayout.Width(S(170f)))) FireVolley();
            Mark("volley");
            GUILayout.EndHorizontal();
            p.volleyShots = Mathf.RoundToInt(SliderRow("shots", "Shots", "Projectiles in one volley (each is a distinct real hazard)", p.volleyShots, 1f, 5f, 1f, "0", ""));
            p.volleySpacing = SliderRow("spacing", "Spacing", "Seconds between follow-up LAUNCHES. Shots arriving inside Health's i-frame window (row below) are rejected (no damage), unless the Distinct hits rule applies. Physics checks hits every 0.02 s, so a hit right at the window's end can still be rejected; the note below gives the first gap that always counts. Arrival gaps differ a little from launch spacing.", p.volleySpacing, 0.05f, 2f, 0.01f, "0.00", "s");
            // TNC-F06-007: the lab-only post-hit window (HCD: 0.10 s for testing). Production stays 0.5 s.
            float win = SliderRow("iframes", "I-frame window (lab)", "Health's post-hit invulnerability in this lab only (TEMP, default 0.10 s; production 0.5 s is unchanged). Applies from the next hit. Kept after Play only with 'Save to profile'.", p.iFrameSeconds, 0f, 1f, 0.01f, "0.00", "s");
            if (!Mathf.Approximately(win, p.iFrameSeconds)) SetIFrameWindow(win);
            string note = SpacingNote(out bool noteIsWarning);
            if (note != null) { GUILayout.Label(note, noteIsWarning ? sk.warn : sk.dim); Mark("spacing_note"); }   // TNC-F06-007A: mark for the UI test
            else LayoutRects.Remove("spacing_note");
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Policy [3]", "What happens to hits while the body is not in control"), sk.btnLabel, GUILayout.Width(S(110f)));
            PresetButton("Protected", HazardLabProfile.HitPreset.Protected);
            PresetButton("Unprotected", HazardLabProfile.HitPreset.Unprotected);
            PresetButton("Immune", HazardLabProfile.HitPreset.Immune);
            PresetButton("Lethal", HazardLabProfile.HitPreset.Lethal);
            PresetButton("Distinct", HazardLabProfile.HitPreset.DistinctHits);
            GUILayout.EndHorizontal();
            GUILayout.Label(PresetShort, sk.dim);
            if (p.preset == HazardLabProfile.HitPreset.Protected)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Protected blocks every shot while knocked down.", sk.warn);
                if (GUILayout.Button(new GUIContent("Use repeat-hit setup", "Unprotected · override 400 N·s · re-hits restart the hold (Health i-frames unchanged)"), sk.btn, GUILayout.Width(S(210f)))) ApplyRepeatHitSetup();
                Mark("repeat_setup");
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Lab-only: push on i-frame-rejected shots", "OFF (default) = production rule: Health rejects, no push. ON = a shot Health rejects inside its i-frames still pushes the knocked-down body once — no damage, Health unchanged. Default ON needs HCD approval."), sk.body);
            if (Switch(p.pushOnIFrameRejected, "Lab-only comparison; Health's i-frames are never bypassed")) SetPushOnIFrameRejected(!p.pushOnIFrameRejected);
            Mark("iframe_push");
            GUILayout.EndHorizontal();
            GUILayout.Label($"This cycle: fired {CycleFired} · body contacts {CyclePhysicalContacts} · impulses {CycleImpulses} · Health hits {CycleAccepted} (−{CycleDamageHp} HP) · " +
                            $"i-frame rejected {CycleIFrameRejected}{(CyclePushOnly > 0 ? $" (lab push {CyclePushOnly})" : "")} · blocked {CycleBlocked}", sk.body);
            Mark("counters");
            int from = Mathf.Max(0, Ledger.Count - 3);
            for (int i = from; i < Ledger.Count; i++) GUILayout.Label(new GUIContent(LedgerShort(Ledger[i]), LedgerLine(Ledger[i])), sk.smallLine);
            GUILayout.EndVertical();
        }

        static readonly float[] QuickImpulses = { 100f, 200f, 300f, 400f, 500f };

        void SetImpulseValue(float v)
        {
            if (Profile.impulseOverride) Profile.impactImpulse = v;
            else SetImpulseOverride(true, v, Profile.EffectiveUpwardBias);
        }

        static float PresetTotal(HazardLabProfile.ImpactSettings s) => s.contactImpulse + s.bodyImpulse;
        bool IsBearing(float b) => Mathf.Abs(Mathf.DeltaAngle(Profile.fireBearing, b)) < 0.5f;

        void OriginButton(string label, float bearing, string key)
        {
            if (GUILayout.Button(new GUIContent(label, $"Shot from {label.ToLowerInvariant()} ({bearing:0}°)"), IsBearing(bearing) ? sk.btnOn : sk.btn)) SetBearing(bearing);
            Mark(key);
        }

        void PresetButton(string label, HazardLabProfile.HitPreset preset)
        {
            if (GUILayout.Button(new GUIContent(label, PresetTip(preset)), Profile.preset == preset ? sk.btnOn : sk.btn)) SetPreset(preset);
            Mark("preset_" + preset);
        }

        /// <summary>TNC-F06-006 CANNONS tab: family card, the shot settings, Fire / Reset, and the last-hit readout.</summary>
        void CannonsTab(HazardLabProfile p)
        {
            CannonFamiliesCard(p);
            ExternalHazardsCard();
            GUILayout.BeginVertical(sk.card);
            p.fireDistance = SliderRow("c_dist", "Launch distance", "Distance from the body at launch (m)", p.fireDistance, 2f, 12f, 0.1f, "0.0", "m");
            p.fireHeight = SliderRow("c_height", "Launch height", "Height above the feet (m)", p.fireHeight, 0.3f, 1.9f, 0.05f, "0.00", "m");
            p.projectileSpeed = SliderRow("c_speed", "Shot speed", "m/s; 0 = the family's own speed (Linear 4, Half-Moon 5, Cone 2.8). Changes the push only with × speed ON.", p.projectileSpeed, 0f, 20f, 0.5f, "0.0", "m/s");
            GUILayout.EndVertical();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("FIRE  [1]", "Fire one real projectile of the selected family"), sk.fire, GUILayout.Width(S(220f)))) Fire();
            if (GUILayout.Button(new GUIContent("RESET  [R]", "Reset the character, Health and the test cycle"), sk.big)) ResetLab("panel");
            GUILayout.EndHorizontal();
            GUILayout.Label($"This cycle: {CycleAccepted} accepted ({CycleDistinctHits} by the distinct-hit rule), {CycleDamageHp} HP lost, {CycleIFrameRejected} window-rejected, {CycleBlocked} blocked", sk.dim);
            GUILayout.Label(new GUIContent(LastHitText()), sk.lastHit);
        }

        /// <summary>TNC PT-04b: hazards placed in the lab that are not cannons (e.g. the course box dispenser): arm/disarm and status.
        /// RESET [R] also resets them.</summary>
        void ExternalHazardsCard()
        {
            var list = HazardLabExternalHazards.All;
            if (list.Count == 0) return;
            GUILayout.BeginVertical(sk.card);
            GUILayout.Label(new GUIContent("PLACED HAZARDS", "Hazards placed in this scene that are not lab cannons. Their hits go through the normal player Health and knockdown; RESET [R] clears and restarts them."), sk.h);
            for (int i = 0; i < list.Count; i++)
            {
                var h = list[i];
                if (h == null) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label(h.LabLabel, GUILayout.Width(S(170f)));
                if (GUILayout.Button(new GUIContent("On", "Arm: it starts its own warning/release cycle"), h.LabArmed ? sk.btnOn : sk.btn)) h.SetLabArmed(true);
                if (GUILayout.Button(new GUIContent("Off", "Disarm: stops it and removes everything it emitted"), !h.LabArmed ? sk.btnOn : sk.btn)) h.SetLabArmed(false);
                GUILayout.EndHorizontal();
                string st = h.LabStatus;
                if (!string.IsNullOrEmpty(st)) GUILayout.Label(st, sk.dim);
            }
            GUILayout.EndVertical();
        }

        /// <summary>TNC-F06-006: compact cannon-family card (family, damage, push, bias, distinct-hit rule, reset to original).</summary>
        void CannonFamiliesCard(HazardLabProfile p)
        {
            if (Families == null) return;
            GUILayout.BeginVertical(sk.card);
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("CANNON FAMILY", "F06-006: fire the real Linear / Half-Moon / Cone cannon hazards; each accepted hit uses its own family's damage and push."), sk.h);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("Off", "Back to the pre-F06 lab (profile hazard, Light/Heavy or override push)"), !Families.enabled ? sk.btnOn : sk.btn)) DisableFamilies();
            foreach (var k in new[] { HazardKind.Cube, HazardKind.HalfMoon, HazardKind.Cone })
            {
                var f = Families.For(k);
                if (GUILayout.Button(f.label, Families.enabled && SelectedFamily == k ? sk.btnOn : sk.btn)) SelectFamily(k);
            }
            GUILayout.EndHorizontal();
            if (Families.enabled)
            {
                var f = Families.For(SelectedFamily);
                f.damage = Mathf.RoundToInt(SliderRow("fam_damage", "Damage", "Health removed by one accepted hit of this family (HP). The hazard asset keeps its own value.", f.damage, 1f, 100f, 1f, "0", "HP"));
                f.impulse = SliderRow("fam_impulse", "Push", "Ragdoll push of one hit (N·s) — the ONLY force setting. Damage never changes it; speed changes it only with × speed ON.", f.impulse, 0f, 600f, 5f, "0", "N·s");
                f.upwardBias = SliderRow("fam_bias", "Upward bias", "0 = flat along the shot, 1 = 45° up", f.upwardBias, 0f, 1f, 0.05f, "0.00", "");
                GUILayout.Label("Speed: Shot speed below. Size and mass are fixed by the projectile (not modelled as settings).", sk.dim);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent("Distinct hits rule", "Down: each distinct projectile damages once, even inside the i-frame window"), p.preset == HazardLabProfile.HitPreset.DistinctHits ? sk.btnOn : sk.btn)) SetPreset(HazardLabProfile.HitPreset.DistinctHits);
                if (GUILayout.Button(new GUIContent("Reset tuning to original", "Restore the saved profile and family values (does not reset the body; use RESET)"), sk.btn)) ResetTuningToOriginal();
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        string PresetTip(HazardLabProfile.HitPreset p)
        {
            switch (p)
            {
                case HazardLabProfile.HitPreset.Unprotected: return $"Hits while knocked down reach Health ({IFrameWindow:0.00} s i-frames apply) and push again";
                case HazardLabProfile.HitPreset.Immune: return "Health QA immunity: every hit rejected, no damage, no ragdoll";
                case HazardLabProfile.HitPreset.Lethal: return "Next accepted hit takes all Health: ragdoll, then Dead until Reset";
                case HazardLabProfile.HitPreset.DistinctHits: return "F06: every distinct shot hits a downed body once, even inside the i-frame window";
                default: return "Default: hits while knocked down never reach Health";
            }
        }

        /// <summary>One line for the Impact tab (the full text stays in Advanced ▸ Lab tools).</summary>
        public string PresetShort
        {
            get
            {
                switch (Profile.preset)
                {
                    case HazardLabProfile.HitPreset.Unprotected: return $"Hits while down reach Health ({IFrameWindow:0.00} s i-frames apply) and push again.";
                    case HazardLabProfile.HitPreset.Immune: return "Health rejects every hit: no damage, no knockdown; shots fly on.";
                    case HazardLabProfile.HitPreset.Lethal: return "The next accepted hit takes all Health; Dead until Reset.";
                    case HazardLabProfile.HitPreset.DistinctHits: return "Down: each distinct shot damages once, even inside the i-frame window. Upright: normal rules.";
                    default: return "Hits while down are blocked before Health (no damage, no push).";
                }
            }
        }

        string LastHitText()
        {
            if (reaction == null || reaction.ImpulsesApplied == 0) return "Last hit: none yet — Fire to measure the push";
            return $"Last hit: {reaction.LastImpulseRequested:F0} N·s requested{(reaction.LastImpulseSpeedScale != 1f ? $" (×{reaction.LastImpulseSpeedScale:F2} speed)" : "")} · " +
                   $"{reaction.LastImpulseDeliveredH:F0} N·s measured (horizontal of {reaction.LastImpulseRequestedH:F0})";
        }

        /// <summary>One line per shot for the Impact tab (hover for the full row; Advanced ▸ Shot ledger lists them all).</summary>
        static string LedgerShort(ShotRecord r)
        {
            string tag = r.volleyIndex > 0 ? $"#{r.serial} volley {r.volleyIndex}" : $"#{r.serial} single";
            string what = r.firstContactTime < 0f ? "no contact yet"
                : r.healthAccepted ? $"accepted −{r.damage} HP" + (r.stateAtContact == HazardLabReactionController.State.Controlled ? " · knockdown" : r.stateAtContact == HazardLabReactionController.State.Recovering ? " · get-up interrupted" : " · re-hit")
                : r.result.Contains("LAB PUSH") ? "i-frames: no damage · LAB PUSH"
                : r.result.StartsWith("blocked") ? "blocked by the lab"
                : r.result.Contains("i-frames") ? "i-frames: rejected, no damage" : "rejected by Health";
            return $"{tag} · {what}{(r.impulse ? " · impulse" : "")}";
        }

        string LedgerLine(ShotRecord r)
        {
            string tag = r.volleyIndex > 0 ? $"volley {r.volleyIndex}" : "single";
            string when = r.firstContactTime >= 0f ? $"contact +{r.firstContactTime - r.launchTime:F2}s while {StateName(r.stateAtContact)}" : "no contact";
            return $"#{r.serial} {tag} · {when} · {r.result}{(r.impulse ? " · impulse" : "")}";
        }

        // ======================= RECOVERY =======================

        void RecoveryTab(HazardLabProfile p)
        {
            var st = reaction != null ? reaction.Current : HazardLabReactionController.State.Controlled;
            // ---- clocks ----
            GUILayout.BeginVertical(sk.card);
            GUILayout.Label(new GUIContent("TWO SEPARATE CLOCKS", "The knockdown hold (ragdoll, no control) runs first; the animated get-up clock starts only when the get-up begins."), sk.h);
            bool down = st == HazardLabReactionController.State.Ragdolled;
            float hold = reaction != null && down ? reaction.HoldTime : 0f;
            Bar("bar_hold", "Knockdown hold", down ? Mathf.Clamp01(hold / Mathf.Max(0.01f, p.minRagdollSeconds)) : 0f, sk.fillOrange,
                down ? $"{hold:F2} / {p.minRagdollSeconds:F2} s minimum" : $"idle · minimum {p.minRagdollSeconds:F2} s");
            GUILayout.Label(HoldStatus(st, p), sk.dim);
            bool rec = st == HazardLabReactionController.State.Recovering;
            float gu = rec ? reaction.RecoveryElapsed : 0f;
            float target = p.getUpTargetSeconds;
            Bar("bar_getup", "Animated get-up", rec && target > 0f ? Mathf.Clamp01(gu / target) : rec ? 1f : 0f, sk.fillAmber,
                rec ? (target > 0f ? $"{gu:F2} / {target:F2} s target" : $"{gu:F2} s (manual speed)") : (target > 0f ? $"idle · target {target:F2} s" : "idle · manual speed"));
            GUILayout.Label(rec ? $"Phase: {PhaseName(reaction.Phase)}{(reaction.GetUpPlaying ? $" · {reaction.GetUpClipName} clip {reaction.GetUpClock:F2}s" : "")}"
                                : "Starts when the hold has run, the body has settled (or timed out) and a clear standing spot exists.", sk.dim);
            if (reaction != null)
            {
                GUILayout.Label($"Without control now: {reaction.UncontrolledElapsed:F2} s · last full cycle (hit → control): {(reaction.Recoveries > 0 ? reaction.LastLostControlSeconds.ToString("F2") + " s" : "—")}", sk.body);
                GUILayout.Label($"Control returned {reaction.Recoveries}× · hold restarts by re-hits {reaction.HoldRestarts} · get-ups interrupted {reaction.Interruptions}", sk.dim);
            }
            GUILayout.EndVertical();

            // ---- knockdown hold ----
            GUILayout.BeginVertical(sk.card);
            GUILayout.Label("KNOCKDOWN HOLD", sk.h);
            p.minRagdollSeconds = SliderRow("hold", "Minimum hold", "Minimum time the body stays a ragdoll without control before it may get up (s)", p.minRagdollSeconds, 0.2f, 5f, 0.05f, "0.00", "s");
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Each hit while down restarts the hold", "ON (TEMP default): every impact on the knocked-down body starts the minimum hold again. OFF: the hold counts from the first knockdown (R1)."), sk.body);
            if (Switch(p.rehitRestartsHold, "Restart the hold clock on re-hits")) SetRehitRestartsHold(!p.rehitRestartsHold);
            Mark("hold_restart");
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // ---- get-up ----
            GUILayout.BeginVertical(sk.card);
            bool animated = p.recoveryMode == HazardLabProfile.RecoveryMode.AnimatedWithFallback;
            GUILayout.Label("ANIMATED GET-UP", sk.h);
            p.getUpTargetSeconds = SliderRow("getup", "Duration target", "From the start of the get-up to control (blend-in, clip and blend-out included). 0 = manual speed.", p.getUpTargetSeconds, 0f, 8f, 0.05f, "0.00", "s");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Quick", sk.btnLabel, GUILayout.Width(S(110f)));
            if (GUILayout.Button(new GUIContent("2 s", "R1 default (measured 1.93–1.95 s)"), Mathf.Abs(p.getUpTargetSeconds - 2f) < 0.01f ? sk.btnOn : sk.btn)) SetGetUpTarget(2f);
            if (GUILayout.Button(new GUIContent("3 s", "More readable; not validated in R1"), Mathf.Abs(p.getUpTargetSeconds - 3f) < 0.01f ? sk.btnOn : sk.btn)) SetGetUpTarget(3f);
            if (GUILayout.Button(new GUIContent("Manual", "Target 0: use the manual clip speed"), p.getUpTargetSeconds <= 0f ? sk.btnOn : sk.btn)) SetGetUpTarget(0f);
            GUILayout.EndHorizontal();
            if (p.getUpTargetSeconds <= 0f) p.getUpSpeed = SliderRow("gu_speed", "Manual speed", "× authored clip speed (only when the target is 0)", p.getUpSpeed, 0.5f, 2f, 0.05f, "0.00", "×");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Mode", sk.btnLabel, GUILayout.Width(S(110f)));
            if (GUILayout.Button(new GUIContent("Animated", "Face-up / face-down clip; the prototype blend only where a clip cannot play"), animated ? sk.btnOn : sk.btn) && !animated) ToggleRecoveryMode();
            if (GUILayout.Button(new GUIContent("Prototype blend", HazardLabReactionController.FallbackLabel + " only (comparison)"), !animated ? sk.btnOn : sk.btn) && animated) ToggleRecoveryMode();
            GUILayout.EndHorizontal();
            ClipRow(p, true);
            ClipRow(p, false);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Fire front → face-up", "Shot from 0°: the body usually lands on its back"), sk.btn)) FireFront();
            if (GUILayout.Button(new GUIContent("Fire back → face-down", "Shot from 180°: the body usually lands on its stomach"), sk.btn)) FireBack();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // ---- hit during get-up ----
            GUILayout.BeginVertical(sk.card);
            GUILayout.Label("HIT DURING GET-UP", sk.h);
            GUILayout.Label(p.preset == HazardLabProfile.HitPreset.Immune
                ? "Immune: hits are rejected; the get-up continues."
                : "An accepted hit cancels the get-up at the pose on screen → ragdoll and a new knockdown hold (Lethal → Dead). Control returns only when a complete get-up and blend-out finish.", sk.dim);
            if (reaction != null)
            {
                GUILayout.Label(reaction.Interruptions > 0
                    ? $"Interrupted get-ups: {reaction.Interruptions} (last in {PhaseName(reaction.LastInterruptPhase)}, {reaction.LastInterruptRecoveryTime:F2} s in)"
                    : "Interrupted get-ups: 0", sk.body);
                if (reaction.LastRecoveryKind != HazardLabReactionController.RecoveryKind.None)
                {
                    bool fb = reaction.LastRecoveryKind == HazardLabReactionController.RecoveryKind.PrototypeBlend;
                    GUILayout.Label($"Last get-up: {(fb ? "PROTOTYPE BLEND (fallback) — " + reaction.LastFallbackReason : reaction.LastRecoveryKind.ToString())}" +
                                    (reaction.Recoveries > 0 ? $" · took {reaction.LastRecoverySeconds:F2} s{(fb ? "" : $" at clip ×{reaction.LastGetUpSpeed:F2}")}" : ""), fb ? sk.warn : sk.body);
                }
                GUILayout.Label($"Recoveries: face-up {reaction.AnimatedFaceUpRecoveries} · face-down {reaction.AnimatedFaceDownRecoveries} · fallback {reaction.FallbackRecoveries}", sk.dim);
            }
            GUILayout.EndVertical();
        }

        string HoldStatus(HazardLabReactionController.State st, HazardLabProfile p)
        {
            if (reaction == null) return "";
            switch (st)
            {
                case HazardLabReactionController.State.Ragdolled:
                    if (reaction.HoldRemaining > 0f) return $"Holding: {reaction.HoldRemaining:F2} s left, no control{(p.rehitRestartsHold ? " · a re-hit restarts it" : "")}";
                    if (reaction.RecoveryWaitingForSpace) return "Hold done · RECOVERY BLOCKED: no clear standing spot (R resets)";
                    var rd = reaction.Ragdoll;
                    return rd != null ? $"Hold done · settling: hips {rd.HipsSpeed:F2} m/s (needs < {p.settleSpeed:F2} for {p.settleHoldSeconds:F2} s) · timeout at {p.maxRagdollSeconds:F1} s ({reaction.StateTime:F1} s now)" : "Hold done";
                case HazardLabReactionController.State.Recovering: return "Hold finished; getting up.";
                case HazardLabReactionController.State.Dead: return "Dead: no hold, no get-up until Reset (R).";
                default: return "In control. A knockdown starts the hold.";
            }
        }

        static string PhaseName(HazardLabReactionController.RecoveryPhase ph)
        {
            switch (ph)
            {
                case HazardLabReactionController.RecoveryPhase.GetUpBlendIn: return "blend into clip";
                case HazardLabReactionController.RecoveryPhase.GetUpPlaying: return "clip playing";
                case HazardLabReactionController.RecoveryPhase.GetUpBlendOut: return "blend to standing";
                case HazardLabReactionController.RecoveryPhase.PrototypeBlend: return "prototype blend (fallback)";
                default: return "none";
            }
        }

        void ClipRow(HazardLabProfile p, bool faceUp)
        {
            var list = faceUp ? p.faceUpClips : p.faceDownClips;
            var c = p.GetUpClip(faceUp);
            int n = list != null ? list.Length : 0;
            int i = n > 0 ? (((faceUp ? p.faceUpVariant : p.faceDownVariant) % n) + n) % n : 0;
            GUILayout.BeginHorizontal();
            GUILayout.Label(faceUp ? "Face-up clip" : "Face-down clip", sk.btnLabel, GUILayout.Width(S(150f)));
            GUILayout.Label(c != null ? $"{c.name} ({i + 1}/{n}, {c.length:F1}s)" : "none assigned", c != null ? sk.dim : sk.warn);
            if (GUILayout.Button(new GUIContent("Next", "Cycle the clip variant"), sk.btn, GUILayout.Width(S(80f)))) NextGetUpVariant(faceUp);
            GUILayout.EndHorizontal();
        }

        // ======================= ADVANCED =======================

        void AdvancedTab(HazardLabProfile p)
        {
            if (Fold(ref foldTools, "LAB TOOLS  (hotkeys 3–9, −, =)"))
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent($"Camera [F6]: {View}", "Main (full-screen) camera: Gameplay (MovementV1 third person) → Follow → Orbit → Fixed → First person. 4 does the same."), sk.btn)) CycleView();
                Mark("view_button");
                if (GUILayout.Button(new GUIContent($"Inset [Shift+F6]: {InsetView}", "Optional corner view of the character rig, drawn lower-left so it never sits under this panel. Off by default."), sk.btn)) CycleInset();
                Mark("inset_button");
                if (GUILayout.Button($"Clip [5]: {(reaction != null && reaction.PreviewActive ? reaction.PreviewState : "off")}", sk.btn)) NextClip();
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("VFX [6]", sk.btn)) PreviewVfx();
                if (GUILayout.Button("Clear FX [7]", sk.btn)) ClearVfx();
                if (GUILayout.Button($"Station [8]: {StationName}", sk.btn)) SetStation(Station + 1);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button($"Blocked shots [9]: {p.blockedShots}", sk.btn)) SetBlockedShots(p.blockedShots == HazardLabProfile.BlockedShotPolicy.Remove ? HazardLabProfile.BlockedShotPolicy.FlyOn : HazardLabProfile.BlockedShotPolicy.Remove);
                if (GUILayout.Button($"Preset [3]: {p.preset}", sk.btn)) SetPreset((HazardLabProfile.HitPreset)(((int)p.preset + 1) % 5));
                GUILayout.EndHorizontal();
                GUILayout.Label($"{View}: {ViewHelp(View)}. Mouse free (Tab): right-drag outside the panel orbits.", sk.dim);
                GUILayout.Label(PresetText, sk.dim);
                p.fireBearing = SliderRow("bearing", "Bearing", "Shot origin in degrees (0 front, 90 right, 180 back, −90 left)", p.fireBearing, -180f, 180f, 1f, "0", "°");
                GUILayout.Label("F1–F5 change outfit / head on the character rig. In this lab F6 is the main camera; the rig's inset is Shift+F6.", sk.dim);
            }
            if (Fold(ref foldTune, $"IMPACT PRESET FINE-TUNING ({p.impact})"))
            {
                var im = p.Active;
                string k = p.impact == HazardLabProfile.ImpactStrength.Heavy ? "hv_" : "lt_";
                GUILayout.Label(p.impulseOverride ? "Override ON: the two push values only set the split between the struck part and hips+torso." : "Edits apply to the next hit.", sk.dim);
                im.contactImpulse = SliderRow(k + "contact", "Push at struck part", "N·s at the body part the shot touched", im.contactImpulse, 0f, 400f, 5f, "0", "N·s");
                im.bodyImpulse = SliderRow(k + "body", "Push hips + torso", "N·s shared by hips and torso", im.bodyImpulse, 0f, 400f, 5f, "0", "N·s");
                im.upwardShare = SliderRow(k + "up", "Upward share", "Preset upward share (0 flat)", im.upwardShare, 0f, 1f, 0.05f, "0.00", "");
                im.hipSpring = SliderRow(k + "hip", "Hip resistance", "N·m/rad; 0 = limp", im.hipSpring, 0f, 2000f, 10f, "0", "N·m/rad");
                im.kneeSpring = SliderRow(k + "knee", "Knee resistance", "N·m/rad; 0 = limp", im.kneeSpring, 0f, 2000f, 10f, "0", "N·m/rad");
                im.legDamper = SliderRow(k + "damp", "Leg damping", "N·m·s/rad", im.legDamper, 0f, 200f, 1f, "0", "");
                im.legMaxTorque = SliderRow(k + "torque", "Leg torque cap", "N·m; above this the leg gives way", im.legMaxTorque, 0f, 3000f, 10f, "0", "N·m");
                p.referenceSpeed = SliderRow("refspeed", "× speed reference", "Only with × speed ON: impulse × shot speed / this (clamped 0.5–2)", p.referenceSpeed, 1f, 20f, 0.5f, "0.0", "m/s");
            }
            if (Fold(ref foldLegs, "LEG LIMITS (both presets; Engineering review before changing)"))
            {
                p.kneeMaxBend = SliderRow("knee_max", "Knee max bend", "0 straight, 90 right angle", p.kneeMaxBend, 30f, 150f, 1f, "0", "°");
                p.hipFlexMax = SliderRow("hip_fwd", "Hip forward swing", "max", p.hipFlexMax, 10f, 130f, 1f, "0", "°");
                p.hipExtendMax = SliderRow("hip_back", "Hip backward swing", "max", p.hipExtendMax, 0f, 45f, 1f, "0", "°");
                p.hipSideSwing = SliderRow("hip_side", "Hip sideways swing", "each way", p.hipSideSwing, 0f, 60f, 1f, "0", "°");
                p.hipRoll = SliderRow("hip_roll", "Hip roll", "each way; small = knees stay forward", p.hipRoll, 0f, 45f, 1f, "0", "°");
            }
            if (Fold(ref foldTiming, "RECOVERY TIMING (expert)"))
            {
                p.settleSpeed = SliderRow("settle", "Settled below", "Hips speed that counts as settled (m/s)", p.settleSpeed, 0.02f, 2f, 0.01f, "0.00", "m/s");
                p.settleHoldSeconds = SliderRow("settle_hold", "Settled for", "Settled this long before getting up (s)", p.settleHoldSeconds, 0.05f, 3f, 0.05f, "0.00", "s");
                p.maxRagdollSeconds = SliderRow("timeout", "Recovery timeout", "Get up after this long even if never settled (s; never cuts the hold short)", p.maxRagdollSeconds, 1f, 15f, 0.5f, "0.0", "s");
                p.blendSeconds = SliderRow("proto_blend", "Prototype blend", "Fallback standing blend (s); not timed to the get-up target", p.blendSeconds, 0.1f, 3f, 0.05f, "0.00", "s");
                p.getUpBlendIn = SliderRow("blend_in", "Blend into clip", "s; look only; max", p.getUpBlendIn, 0.05f, 1.5f, 0.05f, "0.00", "s");
                p.getUpBlendOut = SliderRow("blend_out", "Blend to standing", "s; max", p.getUpBlendOut, 0.05f, 1f, 0.05f, "0.00", "s");
                p.getUpSettleSeconds = SliderRow("upright_hold", "Hold after upright", "s; control time", p.getUpSettleSeconds, 0f, 1f, 0.05f, "0.00", "s");
                p.sideThreshold = SliderRow("side_band", "Side-lying band", "belly·up; between ± this = side-lying (prototype blend)", p.sideThreshold, 0.05f, 0.9f, 0.05f, "0.00", "");
            }
            if (Fold(ref foldVolley, "VOLLEY AIM (expert)"))
            {
                p.volleyDistance = SliderRow("v_dist", "Follow-up distance", "Launch distance of follow-up shots (m); shorter = easier to hit a sliding body", p.volleyDistance, 1.5f, 12f, 0.1f, "0.0", "m");
                p.volleyFirstDelay = SliderRow("first_delay", "First follow-up delay", "s after the knockdown", p.volleyFirstDelay, 0f, 2f, 0.05f, "0.00", "s");
                GUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent("Lead the moving body", "Follow-ups aim where the hips will be (velocity × flight time, max 2.5 m)"), sk.body);
                if (Switch(p.volleyLead, "Aim ahead of the sliding body")) { p.volleyLead = !p.volleyLead; Trace($"volley lead {(p.volleyLead ? "on" : "off")}"); }
                GUILayout.EndHorizontal();
            }
            if (Fold(ref foldStats, "STATISTICS")) Statistics();
            if (Fold(ref foldLedger, $"SHOT LEDGER (this cycle: {Ledger.Count})"))
            {
                if (Ledger.Count == 0) GUILayout.Label("No shots since the last Reset.", sk.dim);
                foreach (var r in Ledger) GUILayout.Label(LedgerLine(r), sk.small);
            }
            if (Fold(ref foldTrace, "RECENT TRACE"))
            {
                for (int i = Mathf.Max(0, TraceLines.Count - 10); i < TraceLines.Count; i++) GUILayout.Label(TraceLines[i], sk.small);
            }
            if (Fold(ref foldPanel, "PANEL SIZE"))
            {
                p.uiScale = SliderRow("ui_scale", "UI scale", "× the automatic scaling (1 = designed for 1080p)", p.uiScale, 0.7f, 1.6f, 0.05f, "0.00", "×");
                p.panelWidth = SliderRow("panel_w", "Panel width", "pixels at 1080p; capped at half the Game view", p.panelWidth, 480f, 960f, 10f, "0", "px");
                if (GUILayout.Button("Default size (1.00 × 640 px)", sk.btn)) { p.uiScale = 1f; p.panelWidth = 640f; }
            }
        }

        void Statistics()
        {
            GUILayout.Label($"This cycle: shots {CycleFired} · body contacts {CyclePhysicalContacts} · impulses {CycleImpulses} · Health accepted {CycleAccepted} · deductions {CycleDeductions} (−{CycleDamageHp} HP) · " +
                            $"rejected {CycleRejected} (i-frames {CycleIFrameRejected}) · lab push {CyclePushOnly} · blocked {CycleBlocked}", sk.small);
            if (reaction == null) return;
            GUILayout.Label($"Totals: fired {Fired} · contacts {PhysicalContacts} · accepted {Accepted} · deductions {HealthDeductions} · ragdolls {reaction.RagdollStarts} · impulses {reaction.ImpulsesApplied} " +
                            $"(lab push {reaction.PhysicalOnlyImpulses}) · hold restarts {reaction.HoldRestarts} · recoveries {reaction.Recoveries} · interrupts {reaction.Interruptions} · resets {Resets} · volleys {VolleysStarted}", sk.small);
            var lc = LastContact;
            if (lc.serial > 0) GUILayout.Label($"Last contact #{lc.serial}: {lc.outcome} −{lc.damage} → {lc.healthAfter} HP · {lc.speed:F1} m/s · part {reaction.LastImpulsePart}", sk.small);
            var rd = reaction.Ragdoll;
            if (rd != null)
            {
                float elbow = 0f;
                foreach (var part in rd.Parts) if (part.name.StartsWith("LowerArm")) elbow = Mathf.Max(elbow, part.maxArticulation);
                GUILayout.Label($"Ragdoll CV{characterRig?.OutfitId:00}: {rd.BodyCount} bodies · {rd.JointCount} joints · {rd.ColliderCount} colliders · dynamic {rd.DynamicBodyCount} · " +
                                $"max joint gap {rd.MaxJointSeparation * 100f:F1} cm · knee bend {rd.MinKneeBend:F0}–{rd.MaxKneeBend:F0}° · knee sideways {rd.MaxKneeOffHinge:F1}° · elbow {elbow:F0}°", sk.small);
            }
            else GUILayout.Label("Ragdoll: building…", sk.small);
            var r = reaction.LastRecovery;
            if (reaction.Recoveries > 0 || reaction.RecoveryBlockedAttempts > 0)
                GUILayout.Label($"Recovery placement: {r.method}{(r.Relocated ? " RELOCATED" : "")} ({r.note}) · {(reaction.LastFaceUp ? "face-up" : "face-down")}", sk.small);
            if (reaction.LastRecoveryKind != HazardLabReactionController.RecoveryKind.None)
            {
                var gp = reaction.LastGetUpPlan;
                GUILayout.Label($"Get-up plan: belly·up {reaction.LastBellyUp:+0.00;-0.00} · upright {gp.uprightTime:F2}s · hand-off {gp.exitTime:F2}s of {gp.length:F2}s", sk.small);
                GUILayout.Label($"Continuity: start {reaction.LastStartJump * 100f:F1} cm · hand-off {reaction.LastHandoffJump * 100f:F1} cm · control {reaction.LastControlJump * 100f:F1} cm · " +
                                $"min clearance {reaction.LastPlayedMinClearance * 100f:F1} cm", sk.small);
            }
            GUILayout.Label($"Hit handler: {(HandlerInstalled ? "lab installed" : HandlerConflict != null ? "owned by " + HandlerConflict : "not installed")} (installs {HandlerInstalls}) · recovery contacts {RecoveryContacts}", sk.small);
        }

        // ======================= widgets =======================

        float S(float v) => v * sk.scale;

        void Mark(string key)
        {
            if (Event.current.type != EventType.Repaint) return;
            var r = GUILayoutUtility.GetLastRect();
            LayoutRects[key] = new Rect(GUIUtility.GUIToScreenPoint(r.position), r.size);
        }

        bool Fold(ref bool open, string title)
        {
            if (GUILayout.Button((open ? "▼  " : "▶  ") + title, sk.fold)) open = !open;
            return open;
        }

        /// <summary>A pill switch; returns true when clicked (the caller flips the value through a controller setter).</summary>
        bool Switch(bool on, string tip) =>
            GUILayout.Button(new GUIContent(on ? "ON" : "OFF", tip), on ? sk.switchOn : sk.switchOff, GUILayout.Width(S(76f)));

        float SliderRow(string id, string label, string tip, float v, float min, float max, float step, string fmt, string unit)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent(label, tip), sk.rowLabel, GUILayout.Width(S(190f)));
            float nv = SliderCore(v, min, max, step, null, tip);
            nv = NumberField(id, nv, min, max, fmt);
            GUILayout.Label(unit, sk.unit, GUILayout.Width(S(46f)));
            GUILayout.EndHorizontal();
            Mark("row_" + id);
            return nv;
        }

        /// <summary>Thick slider with a filled track; a dragged value snaps to <paramref name="step"/> (an untouched value is returned as is).</summary>
        float SliderCore(float v, float min, float max, float step, string key, string tip)
        {
            var r = GUILayoutUtility.GetRect(new GUIContent("", tip), sk.slider, GUILayout.ExpandWidth(true), GUILayout.Height(S(30f)));
            float nv = GUI.HorizontalSlider(r, v, min, max, sk.slider, sk.thumb);
            if (Event.current.type == EventType.Repaint)
            {
                float t = Mathf.InverseLerp(min, max, v);
                float tw = sk.thumb.fixedWidth;
                GUI.DrawTexture(new Rect(r.x, r.y + r.height * 0.36f, (r.width - tw) * t, r.height * 0.28f), sk.fillTex);
            }
            if (key != null && Event.current.type == EventType.Repaint) LayoutRects[key] = new Rect(GUIUtility.GUIToScreenPoint(r.position), r.size);
            if (nv != v && step > 0f) nv = Mathf.Clamp(Mathf.Round(nv / step) * step, min, max);
            return nv;
        }

        /// <summary>Typed number box (invariant culture). The value applies as you type, clamped; Enter / Esc / Tab leaves the box.</summary>
        float NumberField(string id, float v, float min, float max, string fmt)
        {
            string name = "hl:" + id;
            bool focused = GUI.GetNameOfFocusedControl() == name;
            string shown = focused && numBuf.TryGetValue(id, out var b) ? b : v.ToString(fmt, CultureInfo.InvariantCulture);
            GUI.SetNextControlName(name);
            string ed = GUILayout.TextField(shown, 8, sk.num, GUILayout.Width(S(86f)), GUILayout.Height(S(30f)));
            if (focused) numBuf[id] = ed; else numBuf.Remove(id);
            if (ed != shown && float.TryParse(ed, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return Mathf.Clamp(f, min, max);
            return v;
        }

        void Bar(string key, string label, float frac, GUIStyle fill, string text)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, sk.body, GUILayout.Width(S(170f)));
            var r = GUILayoutUtility.GetRect(GUIContent.none, sk.barBg, GUILayout.ExpandWidth(true), GUILayout.Height(S(30f)));
            if (Event.current.type == EventType.Repaint)
            {
                sk.barBg.Draw(r, false, false, false, false);
                if (frac > 0f) fill.Draw(new Rect(r.x, r.y, r.width * Mathf.Clamp01(frac), r.height), false, false, false, false);
                sk.barText.Draw(r, new GUIContent(text), false, false, false, false);
                LayoutRects[key] = new Rect(GUIUtility.GUIToScreenPoint(r.position), r.size);
            }
            GUILayout.EndHorizontal();
        }

        // ======================= skin =======================

        sealed class Skin
        {
            public float scale = -1f;
            public GUIStyle panel, card, title, h, body, rowLabel, btnLabel, bodyRight, dim, dimRight, small, smallLine, help, warn, accent, unit, lastHit,
                btn, btnOn, accentBtn, big, fire, tab, tabOn, switchOn, switchOff, fold, num, slider, thumb,
                badgeGreen, badgeOrange, badgeAmber, badgeRed, badgeText, barBg, barText, fillOrange, fillAmber;
            public Texture2D fillTex;
        }

        Skin sk = new Skin();
        readonly List<Texture2D> skinTextures = new List<Texture2D>();

        static readonly Color CText = new Color(0.94f, 0.95f, 0.97f), CDim = new Color(0.72f, 0.76f, 0.82f), CDark = new Color(0.07f, 0.07f, 0.09f),
            CAccent = new Color(1f, 0.76f, 0.12f), CWarn = new Color(1f, 0.62f, 0.32f);

        Texture2D Tex(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixel(0, 0, c);
            t.Apply();
            skinTextures.Add(t);
            return t;
        }

        void DestroySkin()
        {
            foreach (var t in skinTextures) if (t != null) Destroy(t);
            skinTextures.Clear();
            sk = new Skin();
        }

        void EnsureSkin(float scale)
        {
            if (Mathf.Abs(sk.scale - scale) < 0.001f && sk.panel != null && sk.fillTex != null) return;
            DestroySkin();
            sk.scale = scale;
            int F(float px) => Mathf.Max(8, Mathf.RoundToInt(px * scale));
            RectOffset O(float l, float r, float t, float b) => new RectOffset(Mathf.RoundToInt(l * scale), Mathf.RoundToInt(r * scale), Mathf.RoundToInt(t * scale), Mathf.RoundToInt(b * scale));
            var baseLabel = GUI.skin.label;
            GUIStyle Lbl(float size, Color c, FontStyle fs = FontStyle.Normal, TextAnchor a = TextAnchor.MiddleLeft, bool wrap = true)
            {
                var s = new GUIStyle(baseLabel) { fontSize = F(size), fontStyle = fs, alignment = a, wordWrap = wrap, richText = true, margin = O(2, 2, 2, 2), padding = O(2, 2, 1, 1) };
                s.normal.textColor = c; s.hover.textColor = c;
                return s;
            }
            GUIStyle Btn(Color bg, Color hover, Color active, Color text, float size, float height, FontStyle fs = FontStyle.Bold)
            {
                var s = new GUIStyle(GUI.skin.button) { fontSize = F(size), fontStyle = fs, alignment = TextAnchor.MiddleCenter, wordWrap = false, fixedHeight = Mathf.Round(height * scale), margin = O(3, 3, 3, 3), padding = O(8, 8, 2, 2), border = new RectOffset(0, 0, 0, 0) };
                s.normal.background = Tex(bg); s.hover.background = Tex(hover); s.active.background = Tex(active);
                s.focused.background = s.normal.background; s.onNormal.background = s.normal.background; s.onHover.background = s.hover.background; s.onActive.background = s.active.background;
                s.normal.textColor = s.hover.textColor = s.active.textColor = s.focused.textColor = text;
                return s;
            }
            GUIStyle Box(Color bg, float pad, float marginBottom)
            {
                var s = new GUIStyle(GUIStyle.none) { padding = O(pad, pad, pad, pad), margin = O(0, 0, 0, marginBottom) };
                s.normal.background = Tex(bg);
                return s;
            }

            sk.panel = Box(new Color(0.06f, 0.08f, 0.11f, 0.93f), 12f, 0f);
            sk.card = Box(new Color(0.12f, 0.15f, 0.20f, 0.97f), 9f, 8f);
            sk.title = Lbl(26f, CAccent, FontStyle.BoldAndItalic, TextAnchor.MiddleLeft, false);
            sk.h = Lbl(18f, CText, FontStyle.Bold, TextAnchor.MiddleLeft, false);
            sk.body = Lbl(16f, CText);
            sk.bodyRight = Lbl(16f, CText, FontStyle.Normal, TextAnchor.MiddleRight, false);
            sk.dim = Lbl(15f, CDim);
            sk.dimRight = Lbl(14f, CDim, FontStyle.Normal, TextAnchor.MiddleRight, false);
            sk.small = Lbl(14f, CDim);
            sk.smallLine = Lbl(14f, CDim, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            sk.smallLine.clipping = TextClipping.Clip;
            sk.help = Lbl(14f, CDim, FontStyle.Italic);
            sk.warn = Lbl(15f, CWarn, FontStyle.Bold);
            sk.accent = Lbl(15f, CAccent, FontStyle.Bold);
            sk.unit = Lbl(15f, CDim, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            sk.unit.fixedHeight = Mathf.Round(30f * scale);
            sk.rowLabel = Lbl(16f, CText, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            sk.rowLabel.fixedHeight = Mathf.Round(30f * scale);
            sk.btnLabel = Lbl(16f, CText, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            sk.btnLabel.fixedHeight = Mathf.Round(36f * scale);
            sk.lastHit = Lbl(15f, CText);
            sk.lastHit.normal.background = Tex(new Color(0.10f, 0.13f, 0.17f, 0.97f));
            sk.lastHit.padding = O(10, 10, 6, 6);
            sk.lastHit.margin = O(0, 0, 4, 8);

            var bg = new Color(0.22f, 0.26f, 0.33f); var hv = new Color(0.30f, 0.35f, 0.44f); var ac = new Color(0.38f, 0.44f, 0.55f);
            sk.btn = Btn(bg, hv, ac, CText, 15f, 34f, FontStyle.Normal);
            sk.btnOn = Btn(CAccent, new Color(1f, 0.83f, 0.35f), new Color(0.9f, 0.66f, 0.05f), CDark, 15f, 34f);
            sk.accentBtn = Btn(CAccent, new Color(1f, 0.83f, 0.35f), new Color(0.9f, 0.66f, 0.05f), CDark, 17f, 40f);
            sk.big = Btn(bg, hv, ac, CText, 19f, 56f);
            sk.fire = Btn(CAccent, new Color(1f, 0.83f, 0.35f), new Color(0.9f, 0.66f, 0.05f), CDark, 24f, 56f);
            sk.fire.fontStyle = FontStyle.BoldAndItalic;
            sk.tab = Btn(new Color(0.17f, 0.20f, 0.26f), hv, ac, CDim, 17f, 42f);
            sk.tabOn = Btn(CAccent, CAccent, CAccent, CDark, 17f, 42f);
            sk.switchOn = Btn(new Color(0.15f, 0.62f, 0.33f), new Color(0.2f, 0.7f, 0.4f), new Color(0.1f, 0.5f, 0.27f), Color.white, 15f, 32f);
            sk.switchOff = Btn(new Color(0.30f, 0.32f, 0.36f), new Color(0.38f, 0.40f, 0.45f), new Color(0.25f, 0.27f, 0.3f), CDim, 15f, 32f);
            sk.fold = Btn(new Color(0.13f, 0.16f, 0.21f), new Color(0.18f, 0.21f, 0.27f), ac, CText, 16f, 36f);
            sk.fold.alignment = TextAnchor.MiddleLeft;
            sk.num = new GUIStyle(GUI.skin.textField) { fontSize = F(17f), alignment = TextAnchor.MiddleRight, padding = O(6, 8, 2, 2), margin = O(4, 2, 0, 0), fontStyle = FontStyle.Bold };
            sk.num.normal.background = sk.num.hover.background = Tex(new Color(0.04f, 0.05f, 0.07f));
            sk.num.focused.background = Tex(new Color(0.10f, 0.12f, 0.06f));
            sk.num.normal.textColor = sk.num.hover.textColor = CText; sk.num.focused.textColor = CAccent;

            // Slider: a 1×7 texture with a 3-pixel stripe in the middle, stretched to the row height.
            var track = new Texture2D(1, 7, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 7; y++) track.SetPixel(0, y, y >= 2 && y <= 4 ? new Color(0.30f, 0.33f, 0.38f) : new Color(0f, 0f, 0f, 0f));
            track.Apply();
            skinTextures.Add(track);
            sk.slider = new GUIStyle(GUI.skin.horizontalSlider) { fixedHeight = 0f, margin = O(4, 4, 0, 0), padding = new RectOffset(0, 0, 0, 0), border = new RectOffset(0, 0, 0, 0), overflow = new RectOffset(0, 0, 0, 0) };
            sk.slider.normal.background = track;
            sk.thumb = new GUIStyle(GUI.skin.horizontalSliderThumb) { fixedWidth = Mathf.Round(16f * scale), fixedHeight = Mathf.Round(26f * scale), border = new RectOffset(0, 0, 0, 0), overflow = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) };
            sk.thumb.normal.background = Tex(CAccent); sk.thumb.hover.background = Tex(new Color(1f, 0.86f, 0.4f)); sk.thumb.active.background = Tex(Color.white);
            sk.fillTex = Tex(new Color(CAccent.r, CAccent.g, CAccent.b, 0.85f));

            GUIStyle BadgeStyle(Color c)
            {
                var s = new GUIStyle(GUIStyle.none) { padding = O(12, 12, 6, 6), margin = O(0, 0, 4, 6) };
                s.normal.background = Tex(c);
                return s;
            }
            sk.badgeGreen = BadgeStyle(new Color(0.10f, 0.42f, 0.22f));
            sk.badgeOrange = BadgeStyle(new Color(0.72f, 0.33f, 0.06f));
            sk.badgeAmber = BadgeStyle(new Color(0.62f, 0.46f, 0.04f));
            sk.badgeRed = BadgeStyle(new Color(0.62f, 0.10f, 0.10f));
            sk.badgeText = Lbl(18f, Color.white, FontStyle.Bold, TextAnchor.MiddleLeft, false);
            sk.badgeText.clipping = TextClipping.Clip;
            sk.barBg = Box(new Color(0.05f, 0.06f, 0.08f), 0f, 0f);
            sk.fillOrange = Box(new Color(0.85f, 0.42f, 0.10f), 0f, 0f);
            sk.fillAmber = Box(new Color(0.85f, 0.65f, 0.08f), 0f, 0f);
            sk.barText = Lbl(15f, Color.white, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            int min = int.MaxValue;
            foreach (var st in new[] { sk.title, sk.h, sk.body, sk.rowLabel, sk.btnLabel, sk.bodyRight, sk.dim, sk.dimRight, sk.small, sk.help, sk.warn, sk.accent, sk.unit, sk.lastHit,
                                       sk.btn, sk.btnOn, sk.accentBtn, sk.big, sk.fire, sk.tab, sk.tabOn, sk.switchOn, sk.switchOff, sk.fold, sk.num, sk.badgeText, sk.barText })
                min = Mathf.Min(min, st.fontSize);
            SmallestFontPx = min;
        }
    }
}
