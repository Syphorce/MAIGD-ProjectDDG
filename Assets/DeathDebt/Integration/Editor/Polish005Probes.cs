using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Run;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-POLISH-005 Play Mode probes, added to the INTEG-003/004 harness (same watchdog, slot guard, ledger and labels).
    /// Engineering evidence, not a playtest. Launch with <c>Integ003Probes.Start("shopfocus")</c> or <c>Start("padwalk")</c> on the
    /// INTEG-003 candidate or the HCD working scene. Extra label: [UI-EVENT-SIM] = a UI Toolkit PointerMoveEvent /
    /// NavigationSubmitEvent / NavigationMoveEvent sent into the HUD panel (what the panel receives from a real mouse move or an
    /// Enter / arrow key press; NOT physical input and NOT the OS cursor).
    /// <list type="bullet">
    /// <item><b>shopfocus</b> (L-27): the HCD scenario (card A keeps keyboard focus, the pointer moves onto card B, Enter) plus
    /// keyboard-only, pointer resting while the row rebuilds, disabled card under the pointer, rapid double confirm, pointer then
    /// arrow keys, repay and Continue through the pointer, and a virtual gamepad navigate/confirm attempt. The assertions state the
    /// player contract ("the card Enter buys is the one visibly selected"); they are the same before and after the fix.</item>
    /// <item><b>padwalk</b> (L-24): the race's bounce pads reached by the player's own movement: a virtual stick plus a jump from
    /// the nearest ledge (setup teleport onto the ledge, then no teleport until the attempt ends), the floor approach measured
    /// separately, the 1 m drop-on kept as its own check, re-landing with control, then a kill-plane checkpoint reset.</item>
    /// </list>
    /// </summary>
    public static partial class Integ003Probes
    {
        static bool Polish005Spec(Spec s)
        {
            switch (s.name)
            {
                case "shopfocus": s.slot = SlotPrefix + "p5shop"; s.fresh = true; s.budget = 240f; return true;
                case "padwalk": s.slot = SlotPrefix + "p5pad"; s.fresh = true; s.budget = 270f; return true;
                case "padui": s.slot = SlotPrefix + "p5padui"; s.fresh = true; s.budget = 200f; return true;
                default: return false;
            }
        }

        static IEnumerator Polish005Root(Ctx x)
        {
            switch (x.spec.name)
            {
                case "shopfocus": return ShopFocusProbe(x);
                case "padwalk": return PadWalkProbe(x);
                case "padui": return PadUiProbe(x);
                default: return null;
            }
        }

        // =========================================================================================== L-27 shop hover vs focus

        static VisualElement Focused(Ctx x)
        {
            var r = HudRoot(x);
            return r != null && r.panel != null ? r.panel.focusController.focusedElement as VisualElement : null;
        }

        static string NameOf(VisualElement e) => e == null ? "<none>" : (string.IsNullOrEmpty(e.name) ? e.GetType().Name : e.name);

        /// <summary>[UI-EVENT-SIM] pointer moved to the centre of <paramref name="target"/> (panel coordinates).</summary>
        static void PointerMoveOnto(Ctx x, VisualElement target, string why, float offsetX = 0f)
        {
            var root = HudRoot(x);
            // offsetX: fraction of the half-width, so a second move onto the same element is a real movement (v3, disclosed)
            Vector2 pos = target.worldBound.center + new Vector2(target.worldBound.width * 0.5f * offsetX, 0f);
            var e = new Event { type = EventType.MouseMove, mousePosition = pos, delta = new Vector2(4f, 2f) };
            using (var pe = PointerMoveEvent.GetPooled(e)) root.panel.visualTree.SendEvent(pe);
            Note(x, "UI-EVENT-SIM", "pointer moved onto '" + NameOf(target) + "' at panel " + pos.ToString("F0") + " (" + why + ")");
        }

        /// <summary>[UI-EVENT-SIM] the panel's submit (what Enter / gamepad South sends) to the focused element.</summary>
        static string SubmitFocused(Ctx x)
        {
            var f = Focused(x);
            if (f == null) return "<none>";
            using (var ev = NavigationSubmitEvent.GetPooled()) { ev.target = f; f.SendEvent(ev); }
            return NameOf(f);
        }

        static void NavigateFocused(Ctx x, NavigationMoveEvent.Direction d)
        {
            var f = Focused(x);
            if (f == null) return;
            using (var ev = NavigationMoveEvent.GetPooled(d)) { ev.target = f; f.SendEvent(ev); }
        }

        static IEnumerator ShopFocusProbe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            // Stages 1-3 transit (as the INTEG-004 shop probe): intermission 3 has the most carried cash.
            for (int i = 0; i < 3; i++)
            {
                yield return PlayStage(x, new StageOpts { decide = Decide.Decline, timescale = true, invuln = true, liveLimitReal = 60f });
                if (x.stageAborted) yield break;
                if (i < 2) { yield return IntermissionQuick(x); if (x.stageAborted) yield break; }
            }
            yield return ShopFocusChecks(x);
            x.completed = true;
        }

        static IEnumerator ShopFocusChecks(Ctx x)
        {
            var run = x.run; var s = run.Session;
            yield return Until(x, () => run.State == RunState.Intermission && run.ModalInputArmed, 20f);
            if (!Check(x, x.ok, "Intermission 3 open and armed", "state=" + run.State)) { x.stageAborted = true; yield break; }
            Check(x, s.MultiPurchase, "multi-purchase (TEMP opt-in) on", "");
            var root = HudRoot(x);
            if (!Check(x, root != null && root.panel != null, "HUD panel present", "")) yield break;

            // FIXTURE: the three cheapest distinct eligible cards, so every purchase below is affordable by construction.
            var offers = run.Offers as List<CardDefinition>;
            var pool = run.cards.pool.Where(c => c != null && run.cards.IsEligible(c)).GroupBy(c => c.id).Select(g => g.First()).OrderBy(c => c.price).ToList();
            if (offers == null || pool.Count < 3) { Check(x, false, "three eligible pool cards for the fixture", "pool=" + pool.Count); yield break; }
            offers.Clear(); offers.Add(pool[0]); offers.Add(pool[1]); offers.Add(pool[2]);
            Note(x, "FIXTURE", "offer list replaced by the three cheapest eligible pool cards: A=" + pool[0].id + " $" + pool[0].price + ", B=" + pool[1].id + " $" + pool[1].price + ", C=" + pool[2].id + " $" + pool[2].price + " (prices/economy unchanged)");
            x.loopHud.SendMessage("RefreshShopMulti", SendMessageOptions.DontRequireReceiver);
            yield return Frames(3);
            var cardA = run.Offers[0]; var cardB = run.Offers[1]; var cardC = run.Offers[2];
            Check(x, s.CarriedCash >= cardA.price + cardB.price + cardC.price, "carried cash covers the three fixture cards", "carried=" + s.CarriedCash + " need=" + (cardA.price + cardB.price + cardC.price));

            // ---- S1: the HCD scenario. A keeps keyboard focus, the pointer moves onto B, ONE Enter.
            var a = root.Q<Button>("offer-1"); var b = root.Q<Button>("offer-2");
            a.Focus();
            yield return Frames(2);
            L(x, "S1 focus placed on A (keyboard focus): focused=" + NameOf(Focused(x)));
            PointerMoveOnto(x, b, "S1: player points at card B");
            yield return Frames(2);
            var f1 = Focused(x);
            Check(x, f1 == b, "L-27 S1: after the pointer moves onto card B, the active selection (focus) is B", "focused=" + NameOf(f1));
            var s0 = Snap(x);
            string sub1 = SubmitFocused(x); // one press; the click handler runs synchronously
            bool boughtA = s.IsBoughtThisIntermission(cardA.id), boughtB = s.IsBoughtThisIntermission(cardB.id);
            var s1 = Snap(x);
            Note(x, "UI-EVENT-SIM", "S1 one submit -> '" + sub1 + "'");
            L(x, "S1 result: boughtA=" + boughtA + " boughtB=" + boughtB + " " + Delta(s0, s1) + " state=" + run.State);
            Check(x, boughtB && !boughtA && s0.carried - s1.carried == cardB.price, "L-27 S1: Enter buys the card the player pointed at (B) once, not the focused-before card (A)", "boughtA=" + boughtA + " boughtB=" + boughtB + " spent=" + (s0.carried - s1.carried) + " (A " + cardA.price + ", B " + cardB.price + ")");
            Check(x, run.State == RunState.Intermission, "S1: one press does not also continue", "state=" + run.State);

            // ---- S2: pointer resting over the rebuilt card row, no movement: focus must not jump onto the card under the pointer.
            yield return Frames(5);
            var b2 = root.Q<Button>("offer-2"); var f2 = Focused(x);
            L(x, "S2 pointer resting over offer-2; focused=" + NameOf(f2) + " offer-2 enabled=" + (b2 != null && b2.enabledInHierarchy));
            Check(x, f2 != null && f2 != b2 && (!(f2 is Button fb) || fb.enabledInHierarchy), "S2: a row rebuild under a resting pointer leaves focus on a usable control (not the card under the pointer)", "focused=" + NameOf(f2));

            // ---- S4: pointer moves onto the bought (disabled) card: focus stays where it was.
            if (b2 != null)
            {
                var before = Focused(x);
                PointerMoveOnto(x, b2, "S4: pointer onto the bought/disabled card");
                yield return Frames(2);
                Check(x, Focused(x) != b2 && Focused(x) == before, "S4: a disabled card never takes focus from the pointer", "before=" + NameOf(before) + " after=" + NameOf(Focused(x)));
            }

            // ---- S3: keyboard only (no pointer event since the focus was placed): focus A, Enter buys A once.
            var a3 = root.Q<Button>("offer-1");
            if (a3 != null && a3.enabledInHierarchy)
            {
                a3.Focus();
                yield return Frames(2);
                var k0 = Snap(x);
                string sub3 = SubmitFocused(x);
                var k1 = Snap(x);
                Note(x, "UI-EVENT-SIM", "S3 keyboard-only submit -> '" + sub3 + "'");
                Check(x, s.IsBoughtThisIntermission(cardA.id) && k0.carried - k1.carried == cardA.price && run.State == RunState.Intermission, "S3: keyboard-only focus + Enter buys the focused card once and stays in the shop", Delta(k0, k1) + " state=" + run.State);
            }
            else Check(x, false, "S3: card A usable for the keyboard-only check", "offer-1 missing or disabled");
            yield return Frames(3);

            // ---- S6: pointer onto REPAY HALF, then arrow keys move focus on from there (mouse -> keyboard).
            var rh = root.Q<Button>("repay-half");
            if (rh != null && rh.enabledInHierarchy)
            {
                PointerMoveOnto(x, rh, "S6: pointer onto REPAY HALF");
                yield return Frames(2);
                Check(x, Focused(x) == rh, "S6: the pointer selects REPAY HALF (focus follows the pointer on every shop button)", "focused=" + NameOf(Focused(x)));
                NavigateFocused(x, NavigationMoveEvent.Direction.Right);
                yield return Frames(2);
                var afterNav = Focused(x);
                Note(x, "UI-EVENT-SIM", "S6 arrow Right -> focused=" + NameOf(afterNav));
                Check(x, afterNav != null && afterNav != rh, "S6: keyboard navigation continues from the pointer's selection (mouse -> keyboard)", "focused=" + NameOf(afterNav));

                // ---- S7: repay through pointer + Enter (one press, one repay).
                // v3: the pointer really moves (to the left part of the same button). In run 3 this was a zero-distance "move"
                // to the same centre point, which is not movement; the arrow-key selection then correctly kept focus.
                PointerMoveOnto(x, rh, "S7: pointer moves within REPAY HALF (real movement)", -0.5f);
                yield return Frames(2);
                var r0 = Snap(x);
                long expect = Math.Min(r0.carried / 2, r0.debt);
                string sub7 = SubmitFocused(x);
                var r1 = Snap(x);
                Note(x, "UI-EVENT-SIM", "S7 submit -> '" + sub7 + "'");
                Check(x, r0.debt - r1.debt == expect && r0.carried - r1.carried == expect && run.State == RunState.Intermission, "S7: pointer + Enter on REPAY HALF repays once (half carried, capped by debt) and stays", "expected " + expect + " " + Delta(r0, r1) + " state=" + run.State);
                yield return Frames(3);
            }
            else L(x, "S6/S7 skipped: REPAY HALF not usable (carried=" + s.CarriedCash + " debt=" + s.Debt + ")");

            // ---- S9: virtual gamepad d-pad (informational: does the device reach UI Toolkit focus in this Editor?).
            var pad = AddVirtualPad(x);
            if (pad != null)
            {
                var fBefore = Focused(x);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadLeft)); yield return Frames(2);
                InputSystem.QueueStateEvent(pad, new GamepadState()); yield return Frames(4);
                Note(x, "INPUT-SIM-GAMEPAD", "S9 d-pad left: focus " + NameOf(fBefore) + " -> " + NameOf(Focused(x)) + (fBefore == Focused(x) ? " (no change: UI navigation by virtual pad NOT VERIFIED in this Editor session)" : " (virtual pad moved UI focus)"));
            }

            // ---- S8a: pointer onto CONTINUE selects it (no press).
            var cont = root.Q<Button>("continue-button");
            PointerMoveOnto(x, cont, "S8a: pointer onto CONTINUE");
            yield return Frames(2);
            Check(x, Focused(x) == cont, "S8a: the pointer selects CONTINUE", "focused=" + NameOf(Focused(x)));

            // ---- S5 + S8b: pointer onto C, a fast double tap (two presses ~6 frames apart), then wherever the run is.
            var c = root.Q<Button>("offer-3");
            PointerMoveOnto(x, c, "S5: pointer onto card C");
            yield return Frames(2);
            Check(x, Focused(x) == c, "S5: the pointer selects card C", "focused=" + NameOf(Focused(x)));
            var d0 = Snap(x); int idx0 = run.MinigameIndex;
            string t1 = SubmitFocused(x);
            var d1 = Snap(x);
            bool boughtC = s.IsBoughtThisIntermission(cardC.id);
            yield return Frames(6);
            string focusBeforeSecond = NameOf(Focused(x));
            string t2 = SubmitFocused(x);
            yield return Frames(4);
            var d2 = Snap(x);
            Note(x, "UI-EVENT-SIM", "S5 double tap: press 1 -> '" + t1 + "', press 2 (6 frames later, focus was '" + focusBeforeSecond + "') -> '" + t2 + "'");
            Check(x, boughtC && d0.carried - d1.carried == cardC.price && d1.carried == d2.carried && d1.debt == d2.debt, "S5: a fast double tap charges card C exactly once (no duplicate charge)", "press1 " + Delta(d0, d1) + "; press2 " + Delta(d1, d2));
            L(x, "S5 MEASURE: after the purchase the shop moved focus to '" + focusBeforeSecond + "'; the second tap " + (run.State == RunState.Intermission ? "stayed in the shop" : "left the shop (state " + run.State + ")") + ". INTEG-003 FocusMulti design: after any action focus goes to CONTINUE. HCD UX question, not changed here.");
            if (run.State == RunState.Intermission)
            {
                PointerMoveOnto(x, cont, "S8b: pointer onto CONTINUE");
                yield return Frames(2);
                SubmitFocused(x);
                yield return Frames(4);
            }
            var e1 = Snap(x);
            Check(x, run.State == RunState.Intro && run.MinigameIndex == idx0 + 1, "S8b: Continue starts the next stage exactly once", "state=" + run.State + " index " + idx0 + "->" + run.MinigameIndex);
            Check(x, d1.carried == e1.carried && d1.debt == e1.debt && d1.wallet == e1.wallet, "S8b: Continue charged nothing", Delta(d1, e1));
            var ov = HudRoot(x).Q("intermission-overlay");
            Check(x, Focused(x) == null || ov == null || !ov.Contains(Focused(x)), "no focus left inside the closed shop (no stale confirm)", "focused=" + NameOf(Focused(x)));
        }

        // =========================================================================================== L-24 bounce pad on foot

        static IEnumerator PadWalkProbe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            var pad = AddVirtualPad(x);
            if (!Check(x, pad != null, "virtual gamepad available", "")) yield break;
            var m = run.player;
            L(x, "vSyncCount=" + QualitySettings.vSyncCount + " targetFrameRate=" + Application.targetFrameRate + " jumpHeight=" + m.EffectiveJumpHeight.ToString("F2") + " stepOffset=" + m.GetComponent<CharacterController>().stepOffset.ToString("F2") + " slopeLimit=" + m.GetComponent<CharacterController>().slopeLimit.ToString("F0"));
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            yield return Transit(x, 4);
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Intro && run.IsExternalStage, "reached the race stage Intro", "state=" + run.State + " index=" + run.MinigameIndex)) yield break;
            yield return PlayStage(x, new StageOpts { decide = Decide.None, invuln = true, liveLimitReal = 100f, expectDefeat = true, live = c => PadWalk(c, pad) });
            x.completed = true;
        }

        sealed class Approach { public CourseBouncePad pad; public Collider mover; public Vector3 start; public float surfaceY; public string surface; public float dist; }

        static bool InFallZone(Vector3 p, List<Collider> zones)
        {
            foreach (var z in zones) if (z != null && z.bounds.Contains(p + Vector3.up * 0.1f)) return true;
            return false;
        }

        /// <summary>
        /// v2 (after run 1): the only in-bounds start surfaces next to the pads are the race's linear movers (the lane walls' tops
        /// and the floor of sections 05-08 are fall zones). For each mover, the nearest pad; the start is the mover's top centre
        /// at the moment of the attempt (the mover keeps moving; the player rides it).
        /// </summary>
        static List<Approach> MoverApproaches(List<CourseBouncePad> pads)
        {
            var list = new List<Approach>();
            foreach (var mv in UnityEngine.Object.FindObjectsByType<CourseLinearMover>(FindObjectsSortMode.None).Where(v => v.isActiveAndEnabled))
            {
                var col = mv.GetComponentInChildren<Collider>();
                if (col == null) continue;
                var b = col.bounds;
                var top = new Vector3(b.center.x, b.max.y, b.center.z);
                var bp = pads.OrderBy(p => Vector3.Distance(Flat(p.transform.position), Flat(top))).First();
                list.Add(new Approach { pad = bp, mover = col, start = top + Vector3.up * 0.05f, surfaceY = b.max.y, surface = mv.name, dist = Vector3.Distance(Flat(bp.transform.position), Flat(top)) });
            }
            return list;
        }

        static Approach FloorApproach(CourseBouncePad bp, List<Collider> zones)
        {
            var c = bp.transform.position;
            for (float r = 2.6f; r <= 6f; r += 0.4f)
                for (int i = 0; i < 24; i++)
                {
                    float ang = i * 15f * Mathf.Deg2Rad;
                    var o = new Vector3(c.x + Mathf.Sin(ang) * r, c.y + 4f, c.z + Mathf.Cos(ang) * r);
                    if (!Physics.Raycast(o, Vector3.down, out RaycastHit h, 20f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (h.point.y > 0.1f || InFallZone(h.point, zones)) continue;
                    return new Approach { pad = bp, start = h.point + Vector3.up * 0.05f, surfaceY = h.point.y, surface = h.collider.name, dist = r };
                }
            return null;
        }

        static Vector2 StickToward(FirstPersonPlayerMotor m, Vector3 worldTarget)
        {
            Vector3 d = worldTarget - m.transform.position; d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) return Vector2.zero;
            d.Normalize();
            float yaw = m.Yaw * Mathf.Deg2Rad;
            // world -> stick relative to the player's view yaw (stick up = forward)
            float sx = d.x * Mathf.Cos(yaw) - d.z * Mathf.Sin(yaw);
            float sy = d.x * Mathf.Sin(yaw) + d.z * Mathf.Cos(yaw);
            return new Vector2(sx, sy).normalized;
        }

        /// <summary>One attempt: SETUP teleport onto the start surface, then only stick + jump until the attempt ends.</summary>
        static IEnumerator PadAttempt(Ctx x, Gamepad gp, Approach ap, string tag, List<string> outcome)
        {
            var run = x.run; var m = run.player; var bp = ap.pad; var target = bp.transform.position; var c = x.course;
            if (ap.mover != null) { var b = ap.mover.bounds; ap.start = new Vector3(b.center.x, b.max.y + 0.05f, b.center.z); }
            Vector3 dir = Flat(target - ap.start).normalized;
            m.Teleport(ap.start, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg); x.teleports++;
            Note(x, "SCRIPTED", tag + ": SETUP teleport onto '" + ap.surface + "' top at " + P(ap.start) + " (" + Vector3.Distance(Flat(ap.start), Flat(target)).ToString("F1") + " m from pad '" + bp.name + "' centre), facing the pad; no teleport from here to the end of the attempt");
            yield return WaitGame(0.3f);
            int tp0 = x.teleports, launches0 = bp.PlayerLaunches, supp0 = bp.SuppressedLaunches, falls0 = c != null ? c.FallCount : 0;
            float y0 = m.transform.position.y, peak = y0, maxFeetOverPad = float.NegativeInfinity; bool jumped = false, landedOnPad = false;
            L(x, "  " + tag + " after settle: feet " + P(m.transform.position) + " grounded=" + m.IsGrounded + " falls=" + falls0);
            float padRadius = Mathf.Min(bp.footprintRadiusX, bp.footprintRadiusZ);
            float end = Time.time + 3.0f; int frame = 0;
            while (Time.time < end && run.State == RunState.Wave && bp.PlayerLaunches == launches0 && (c == null || c.FallCount == falls0))
            {
                var pos = m.transform.position;
                float flat = Vector3.Distance(Flat(pos), Flat(target));
                bool south = false;
                if (!jumped && m.IsGrounded)
                {
                    bool atEdge;
                    if (ap.mover != null)
                    {
                        var b = ap.mover.bounds; var ahead = pos + Flat(target - pos).normalized * 0.45f;
                        atEdge = ahead.x < b.min.x || ahead.x > b.max.x || ahead.z < b.min.z || ahead.z > b.max.z; // feet about to leave the mover top
                    }
                    else atEdge = flat - padRadius <= 0.9f;
                    if (atEdge) { south = true; jumped = true; L(x, "  " + tag + " jump pressed at " + (flat - padRadius).ToString("F2") + " m from the pad edge, feet " + P(pos)); }
                }
                QueuePad(gp, StickToward(m, target), south, false);
                peak = Mathf.Max(peak, pos.y);
                if (flat <= padRadius) { maxFeetOverPad = Mathf.Max(maxFeetOverPad, pos.y); if (m.IsGrounded && pos.y > target.y - 0.1f) landedOnPad = true; }
                if (++frame % 15 == 0) L(x, "    trace " + tag + ": feet " + P(pos) + " grounded=" + m.IsGrounded + " toPadEdge=" + (flat - padRadius).ToString("F2"));
                yield return null;
            }
            QueuePad(gp, Vector2.zero, false, false);
            float risePeak = m.transform.position.y, w = Time.time + 1.2f;
            while (Time.time < w && run.State == RunState.Wave) { risePeak = Mathf.Max(risePeak, m.transform.position.y); yield return null; }
            bool launched = bp.PlayerLaunches > launches0;
            int falls = c != null ? c.FallCount - falls0 : 0;
            string res = tag + ": jumped=" + jumped + " launches " + launches0 + "->" + bp.PlayerLaunches + " suppressed +" + (bp.SuppressedLaunches - supp0) + " falls +" + falls +
                         " peakFeet=" + peak.ToString("F2") + " (start " + y0.ToString("F2") + ", pad top " + target.y.ToString("F2") + ") maxFeetOverFootprint=" + (float.IsNegativeInfinity(maxFeetOverPad) ? "never over" : maxFeetOverPad.ToString("F2")) +
                         " landedOnPad=" + landedOnPad + " launchRise=" + (launched ? (risePeak - target.y).ToString("F2") + " m above pad" : "-") + " teleportsDuring=" + (x.teleports - tp0);
            L(x, "  " + res);
            outcome.Add((launched ? "LAUNCHED " : "no launch ") + res);
        }

        static IEnumerator PadWalk(Ctx x, Gamepad gp)
        {
            var run = x.run; var m = run.player;
            yield return EnterStartZoneAndRace(x);
            if (!x.ok) yield break;
            var pads = UnityEngine.Object.FindObjectsByType<CourseBouncePad>(FindObjectsSortMode.None).Where(b => b.isActiveAndEnabled && b.affectPlayer).ToList();
            var zones = UnityEngine.Object.FindObjectsByType<CourseFallZone>(FindObjectsSortMode.None).Where(z => z.isActiveAndEnabled).Select(z => z.GetComponent<Collider>()).Where(z => z != null).ToList();
            L(x, "race Running; bounce pads active=" + pads.Count + "; pad tops y=" + string.Join(",", pads.Select(p => p.transform.position.y.ToString("F2")).Distinct()) + "; active fall zones=" + zones.Count + " (" + string.Join(", ", zones.Select(z => z.name)) + ")");
            L(x, "GEOMETRY: lane wall tops (1.0 m) and the floor of sections 05-08 are fall zones; in-bounds surfaces next to the pads are the linear movers (run 1 placed the player on a wall top and the red floor: invalid attempts).");

            // ---- A: natural approach from a mover (the player's own stick + jump).
            var movers = MoverApproaches(pads).OrderBy(a => a.dist).ToList();
            foreach (var a in movers) L(x, "GEOMETRY mover '" + a.surface + "' top " + a.surfaceY.ToString("F2") + " -> nearest pad '" + a.pad.name + "' (top " + a.pad.transform.position.y.ToString("F2") + ", rise " + (a.pad.transform.position.y - a.surfaceY).ToString("F2") + " m vs jump apex " + m.EffectiveJumpHeight.ToString("F2") + " m), " + a.dist.ToString("F1") + " m centre to centre");
            var tries = movers.Where(a => a.pad.transform.position.y - a.surfaceY < m.EffectiveJumpHeight - 0.1f).Take(3).ToList();
            bool anyLaunch = false; var res = new List<string>(); Approach won = null;
            for (int i = 0; i < tries.Count && !anyLaunch; i++)
            {
                yield return PadAttempt(x, gp, tries[i], "MOVER attempt " + (i + 1) + " from '" + tries[i].surface + "'", res);
                if (res.Last().StartsWith("LAUNCHED")) { anyLaunch = true; won = tries[i]; }
            }
            Check(x, tries.Count > 0, "L-24: an in-bounds start surface exists from which a pad is within jump reach", tries.Count + " mover(s) qualify");
            Check(x, anyLaunch, "L-24 WALK-ON: the player reaches a bounce pad by their own movement (stick + jump from a mover, no teleport during the attempt) and is launched", string.Join(" || ", res));
            if (anyLaunch)
            {
                // after the launch: no input for 2.5 s; the player must stay controllable (the pad relaunches a player who stays on it).
                int f0 = x.course != null ? x.course.FallCount : 0; float t = Time.time + 2.5f; bool rag = false;
                while (Time.time < t && run.State == RunState.Wave) { rag |= !m.InputEnabled; yield return null; }
                L(x, "after the walk-on launch: feet " + P(m.transform.position) + " grounded=" + m.IsGrounded + " falls +" + ((x.course != null ? x.course.FallCount : 0) - f0) + " lost control at any frame=" + rag);
                Check(x, m.InputEnabled && !rag, "L-24: the player stays controllable through the walk-on launch and re-landing", "input=" + m.InputEnabled + " lostControl=" + rag);
            }

            // ---- B: floor approach outside the red floor (measurement: the floor is 2.25 m below the pad top).
            var floor = pads.Select(p => FloorApproach(p, zones)).Where(a => a != null).OrderBy(a => a.dist).FirstOrDefault();
            if (floor != null)
            {
                var fr = new List<string>();
                yield return PadAttempt(x, gp, floor, "FLOOR attempt", fr);
                L(x, "GEOMETRY floor approach (measurement, not a pass/fail check): rise needed " + (floor.pad.transform.position.y - floor.surfaceY).ToString("F2") + " m vs jump apex " + m.EffectiveJumpHeight.ToString("F2") + " -> " + fr.Last());
            }
            else L(x, "GEOMETRY floor approach: no in-bounds floor within 6 m of any pad");

            // ---- C: drop-on (the INTEG-004 check, kept separate and labelled).
            var bpD = pads.OrderBy(b => b.transform.position.x).First();
            var top = bpD.transform.position;
            int fd0 = x.course != null ? x.course.FallCount : 0;
            m.Teleport(top + Vector3.up * 1.0f, m.Yaw); x.teleports++;
            Note(x, "SCRIPTED", "DROP-ON: teleport 1 m above pad '" + bpD.name + "' (separate from the walk-on check)");
            int l0 = bpD.PlayerLaunches; float pk = top.y; float dEnd = Time.time + 2.5f; bool lost = false;
            while (Time.time < dEnd && run.State == RunState.Wave) { pk = Mathf.Max(pk, m.transform.position.y); lost |= !m.InputEnabled; yield return null; }
            Check(x, bpD.PlayerLaunches > l0, "DROP-ON: landing on a pad from 1 m launches the player", "launches " + l0 + "->" + bpD.PlayerLaunches + " peak " + (pk - top.y).ToString("F2") + " m above pad");
            Check(x, m.InputEnabled && !lost && (x.course == null || x.course.FallCount == fd0), "DROP-ON: the player stays controllable and in bounds while bouncing (no input, 2.5 s)", "input=" + m.InputEnabled + " lostControl=" + lost + " falls +" + ((x.course != null ? x.course.FallCount : 0) - fd0) + " feet " + P(m.transform.position));

            // ---- D: kill-plane checkpoint reset.
            var c = x.course;
            if (c != null)
            {
                int falls0 = c.FallCount;
                var p0 = m.transform.position;
                m.Teleport(new Vector3(p0.x, -60f, p0.z), m.Yaw); x.teleports++;
                Note(x, "SCRIPTED", "teleport below the course (y -60) to trigger the kill plane");
                float fEnd = Time.time + 3f;
                while (Time.time < fEnd && c.FallCount == falls0) yield return null;
                yield return Frames(10);
                Check(x, c.FallCount == falls0 + 1 && m.transform.position.y > -5f && m.InputEnabled, "checkpoint reset: a fall returns the player to a checkpoint with control", "falls " + falls0 + "->" + c.FallCount + " feet " + P(m.transform.position) + " input=" + m.InputEnabled + " course=" + c.State);
            }
            var cc = m.GetComponent<CharacterController>();
            Check(x, cc.enabled && m.InputEnabled && !float.IsNaN(m.transform.position.y), "motor invariants after the pad tests", "ccEnabled=" + cc.enabled + " input=" + m.InputEnabled);

            // End the Live so the harness does not wait for the race clock (not a race result; labelled).
            run.health.Invulnerable = false;
            Note(x, "SCRIPTED", "END PROBE: lethal penalty damage to end the race Live (the race result is not part of this probe)");
            run.health.ApplyPenaltyDamage(run.health.Current + 50, "PROBE end (SCRIPTED)", new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
            yield return Until(x, () => run.State != RunState.Wave, 3f);
            L(x, "padwalk done; state=" + run.State);
        }

        // =========================================================================================== A1.4 gamepad continuity

        static VisualElement FocusedIn(MonoBehaviour owner)
        {
            var doc = owner != null ? owner.GetComponent<UIDocument>() : null;
            var r = doc != null ? doc.rootVisualElement : null;
            return r != null && r.panel != null ? r.panel.focusController.focusedElement as VisualElement : null;
        }

        static IEnumerator PadButton(Gamepad gp, GamepadButton b)
        {
            InputSystem.QueueStateEvent(gp, new GamepadState().WithButton(b)); yield return Frames(2);
            InputSystem.QueueStateEvent(gp, new GamepadState()); yield return Frames(4);
        }

        /// <summary>Advances any armed narrative beat with gamepad South only.</summary>
        static IEnumerator AdvanceBeatsWithSouth(Ctx x, Gamepad gp, string when, float waitOpen)
        {
            var n = x.narrative;
            if (n == null) yield break;
            float until = Time.realtimeSinceStartup + waitOpen;
            while (!n.IsOpen && Time.realtimeSinceStartup < until) yield return null;
            if (!n.IsOpen) { L(x, "narrative (" + when + "): no beat opened within " + waitOpen.ToString("F1") + " s"); yield break; }
            int presses = 0, advanced = 0;
            while (n.IsOpen && presses < 10)
            {
                float armWait = Time.realtimeSinceStartup + 5f;
                while (n.IsOpen && !n.IsArmed && Time.realtimeSinceStartup < armWait) yield return null;
                if (!n.IsOpen) break;
                string before = n.CurrentBeatId + "#" + n.Card;
                yield return PadButton(gp, GamepadButton.South); presses++;
                yield return Frames(3);
                string after = n.IsOpen ? n.CurrentBeatId + "#" + n.Card : "closed";
                if (after != before) advanced++;
                L(x, "  narrative (" + when + ") South: " + before + " -> " + after);
                if (after == before) break;
            }
            Check(x, presses > 0 && advanced == presses && !n.IsOpen, "gamepad South advances every narrative card and closes the beat (" + when + ")", "presses=" + presses + " advanced=" + advanced + " open=" + n.IsOpen);
        }

        static IEnumerator PadUiProbe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            var gp = AddVirtualPad(x);
            if (!Check(x, gp != null, "virtual gamepad available", "")) yield break;
            x.manualNarrative = true;
            Note(x, "INPUT-SIM-GAMEPAD", "every confirm / decline / pause / navigation below is a virtual gamepad button (NOT a physical gamepad); the harness narrative auto-advance is OFF for this probe");

            // 1) front end: South on the focused START button
            yield return WaitReal(0.8f);
            string screen = x.meta.IsTitleOpen ? "Title" : x.meta.IsShopOpen ? "Shop" : "front end";
            L(x, "front end screen=" + screen + " focused=" + NameOf(FocusedIn(x.meta)));
            // v2: a narrative beat can be open over the title (run 1: the first South correctly closed it, not START)
            if (x.narrative != null && x.narrative.IsOpen) yield return AdvanceBeatsWithSouth(x, gp, "front end", 0f);
            yield return WaitReal(0.6f);
            L(x, "front end after beats: focused=" + NameOf(FocusedIn(x.meta)));
            yield return PadButton(gp, GamepadButton.South);
            float t1 = Time.realtimeSinceStartup + 2f;
            while (run.State != RunState.Intro && Time.realtimeSinceStartup < t1) yield return null;
            if (!Check(x, run.State == RunState.Intro && run.Session != null, "gamepad South on the " + screen + " screen starts the run", "state=" + run.State + " focused=" + NameOf(FocusedIn(x.meta))))
            {
                Note(x, "SCRIPTED", "fallback MetaFlowView.StartRun() so the remaining checks can run");
                x.meta.StartRun(); yield return null;
            }
            x.runStart = Snap(x);

            // 2) intake / run-start narrative
            yield return AdvanceBeatsWithSouth(x, gp, "run start", 3f);

            // 3) Contract offer: East declines
            float t3 = Time.realtimeSinceStartup + 8f;
            while (run.State == RunState.Intro && x.contracts != null && x.contracts.Phase != ContractPhase.Offered && Time.realtimeSinceStartup < t3) yield return null;
            if (x.contracts != null && x.contracts.Phase == ContractPhase.Offered)
            {
                // v2: presses inside the offer's arm window (decisionArmSeconds, TEMP >= 0.35 s) are ignored by design
                yield return WaitReal(0.8f);
                yield return PadButton(gp, GamepadButton.East);
                yield return Frames(3);
                Check(x, x.contracts.Phase == ContractPhase.Declined, "gamepad East declines the Contract offer", "phase=" + x.contracts.Phase);
            }
            else L(x, "no Contract offer on stage 1 (phase=" + (x.contracts != null ? x.contracts.Phase.ToString() : "no host") + ")");

            // 4) Live: Start pauses and resumes
            float t4 = Time.realtimeSinceStartup + 20f;
            while (run.State != RunState.Wave && Time.realtimeSinceStartup < t4)
            {
                if (x.narrative != null && x.narrative.IsOpen && x.narrative.IsArmed) yield return AdvanceBeatsWithSouth(x, gp, "intro", 0f);
                yield return null;
            }
            if (!Check(x, run.State == RunState.Wave, "stage 1 Live began", "state=" + run.State)) yield break;
            yield return WaitReal(0.5f);
            yield return PadButton(gp, GamepadButton.Start);
            bool paused = run.pause != null && run.pause.IsPaused;
            Check(x, paused, "gamepad Start pauses the Live", "paused=" + paused);
            yield return WaitReal(0.4f);
            yield return PadButton(gp, GamepadButton.Start);
            Check(x, run.pause != null && !run.pause.IsPaused, "gamepad Start resumes", "paused=" + (run.pause != null && run.pause.IsPaused));

            // finish stage 1 (fixtures), advancing any beat with South
            run.health.Invulnerable = true; Note(x, "INVULN-FIXTURE", "stage 1 rest of Live");
            x.timescaleAllowed = true; Note(x, "TIMESCALE-FIXTURE", "stage 1 rest of Live");
            float t5 = Time.realtimeSinceStartup + 70f;
            while (run.State != RunState.Intermission && Time.realtimeSinceStartup < t5)
            {
                if (x.narrative != null && x.narrative.IsOpen && x.narrative.IsArmed) yield return AdvanceBeatsWithSouth(x, gp, "stage 1 resolve", 0f);
                yield return null;
            }
            x.timescaleAllowed = false; Time.timeScale = 1f; run.health.Invulnerable = false;
            if (!Check(x, run.State == RunState.Intermission, "reached intermission 1", "state=" + run.State)) yield break;
            // v3: the first intermission opens a rules beat over the shop (run 2: the shop presses went to that beat card)
            yield return AdvanceBeatsWithSouth(x, gp, "intermission rules", 3f);
            float t6 = Time.realtimeSinceStartup + 5f;
            while (!run.ModalInputArmed && Time.realtimeSinceStartup < t6) yield return null;
            yield return Frames(3);

            // 5) shop: South buys the focused (first usable) card; d-pad moves focus; East moves focus to CONTINUE; South continues
            var s = run.Session; var focusOpen = Focused(x);
            L(x, "shop open: focused=" + NameOf(focusOpen) + " carried=" + s.CarriedCash + " offers=" + string.Join(", ", run.Offers.Select(c => c.id + " $" + c.price)));
            var b0 = Snap(x);
            if (focusOpen != null && focusOpen.name.StartsWith("offer-"))
            {
                int idx = int.Parse(focusOpen.name.Substring(6)) - 1;
                yield return PadButton(gp, GamepadButton.South);
                var b1 = Snap(x);
                Check(x, s.IsBoughtThisIntermission(run.Offers[idx].id) && b0.carried - b1.carried == run.Offers[idx].price && run.State == RunState.Intermission, "gamepad South buys the focused card once and stays in the shop", Delta(b0, b1) + " state=" + run.State);
            }
            else L(x, "shop: no affordable card focused on open (focused=" + NameOf(focusOpen) + "); purchase by gamepad NOT EXERCISED");
            var fBefore = Focused(x);
            yield return PadButton(gp, GamepadButton.DpadLeft);
            var fAfter = Focused(x);
            L(x, "d-pad left in the shop: " + NameOf(fBefore) + " -> " + NameOf(fAfter));
            Check(x, fAfter != null && fAfter != fBefore, "gamepad d-pad moves the shop focus", NameOf(fBefore) + " -> " + NameOf(fAfter));
            yield return PadButton(gp, GamepadButton.East);
            Check(x, NameOf(Focused(x)) == "continue-button", "gamepad East (Back) moves focus to CONTINUE", "focused=" + NameOf(Focused(x)));
            var c0 = Snap(x); int i0 = run.MinigameIndex;
            yield return PadButton(gp, GamepadButton.South);
            yield return Frames(3);
            Check(x, run.State == RunState.Intro && run.MinigameIndex == i0 + 1, "gamepad South on CONTINUE starts the next stage", "state=" + run.State + " index " + i0 + "->" + run.MinigameIndex + " " + Delta(c0, Snap(x)));

            // 6) results: a lethal hit in stage 2, then South on the focused results button retries
            yield return AdvanceBeatsWithSouth(x, gp, "stage 2 intro", 1.5f);
            float t7 = Time.realtimeSinceStartup + 8f;
            while (run.State == RunState.Intro && x.contracts != null && x.contracts.Phase != ContractPhase.Offered && Time.realtimeSinceStartup < t7) yield return null;
            if (x.contracts != null && x.contracts.Phase == ContractPhase.Offered) { yield return WaitReal(0.8f); yield return PadButton(gp, GamepadButton.East); L(x, "stage 2 offer -> East: phase=" + x.contracts.Phase); }
            float t8 = Time.realtimeSinceStartup + 20f;
            while (run.State != RunState.Wave && Time.realtimeSinceStartup < t8) yield return null;
            if (!Check(x, run.State == RunState.Wave, "stage 2 Live began", "state=" + run.State)) yield break;
            Note(x, "SCRIPTED", "lethal penalty damage to reach the results screen");
            run.health.ApplyPenaltyDamage(run.health.Current + 50, "PROBE lethal (SCRIPTED)", new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
            float t9 = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < t9 && !(run.IsShowingResults && run.ResultDismissable && x.narrative != null && !x.narrative.IsOpen))
            {
                if (x.narrative != null && x.narrative.IsOpen && x.narrative.IsArmed) yield return AdvanceBeatsWithSouth(x, gp, "run death", 0f);
                yield return null;
            }
            yield return Frames(5);
            var rf = Focused(x);
            L(x, "results: state=" + run.State + " dismissable=" + run.ResultDismissable + " focused=" + NameOf(rf));
            Check(x, NameOf(rf) == "result-new-run", "results screen gives the gamepad a focused NEW RUN button", "focused=" + NameOf(rf));
            yield return PadButton(gp, GamepadButton.South);
            yield return Frames(5);
            Check(x, !run.IsShowingResults, "gamepad South on NEW RUN leaves the results screen (retry)", "state=" + run.State);
            x.completed = true;
        }
    }
}
