#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Profiling;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// DEV/QA only (G5 workstream B; development builds and the Editor, never a release build). With <c>-ddNormalRules</c>
    /// the standalone build plays the game under ordinary rules and logs it:
    /// <list type="bullet">
    /// <item>no QA invulnerability (asserted every frame), no QA keys, no objective/economy API calls, no direct moves;</item>
    /// <item>every action is a virtual keyboard, gamepad or mouse input through the real gameplay / UI Toolkit path;</item>
    /// <item>the player walks with the gamepad stick at its real speed and dodges hazards by short-horizon prediction.</item>
    /// </list>
    /// A run that dies is reported as a death (forfeit evidence) and the next run starts from the Shop with START NEXT RUN,
    /// up to <c>-ddAttempts</c> (default 4). After a normal-path victory without a finale offer the runner buys one upgrade in
    /// the Shop (cancel, then confirm), returns to the Title and presses QUIT. When the finale is offered (debt $0 / playtest
    /// profile) it enters it and plays it under the same rules; a win plays the ending and QUITs from the Title.
    /// Per-phase frame-time and memory statistics are logged for G5 workstream F.
    /// A step that fails is logged FAIL and is never completed through the API: the journey stops instead.
    /// </summary>
    public class DevNormalRulesRunner : MonoBehaviour
    {
        const string Flag = "-ddNormalRules";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public int maxAttempts = 4;
        /// <summary>-ddDefeatFirst: attempt 1 stops dodging and walks into live hazards (real damage -> real death), then the retry runs under normal play.</summary>
        public bool defeatFirst;
        /// <summary>-ddEndingFixture (C-08): skips the run, opens the ending through <see cref="RunStateMachine.QAOpenEndingFixture"/>
        /// and drives its pages with real virtual mouse / keyboard / gamepad input, logging where each event lands.</summary>
        public bool endingFixture;
        bool seekHazards;
        string restartBoundary = "", runStartBoundary = "";
        bool restartBoundaryClean, runStartBoundaryClean;
        public float dwellSeconds = 4f;

        RunStateMachine run;
        MetaFlowView view;
        EndingView ending;
        NarrativeDirector narrative;
        int narrativeConfirms;
        PlayerHealth health;
        FirstPersonPlayerMotor player;
        ObjectiveWorld world;
        HazardRegistry registry;
        Gamepad pad;
        Keyboard kb;
        Mouse mouse;
        int fails, hits, invulnViolations;
        bool walk, aborted;
        Vector2? goal;
        float arenaRadius, playerRadius;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            var args = Environment.GetCommandLineArgs();
            if (!Array.Exists(args, a => string.Equals(a, Flag, StringComparison.OrdinalIgnoreCase))) return;
            var r = new GameObject("DevNormalRules").AddComponent<DevNormalRulesRunner>();
            r.defeatFirst = Array.Exists(args, a => string.Equals(a, "-ddDefeatFirst", StringComparison.OrdinalIgnoreCase));
            r.endingFixture = Array.Exists(args, a => string.Equals(a, "-ddEndingFixture", StringComparison.OrdinalIgnoreCase));
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "-ddAttempts", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], NumberStyles.Integer, Inv, out int n))
                    r.maxAttempts = Mathf.Max(1, n);
                if (string.Equals(args[i], "-ddDwell", StringComparison.OrdinalIgnoreCase) && float.TryParse(args[i + 1], NumberStyles.Float, Inv, out float d))
                    r.dwellSeconds = Mathf.Max(0f, d);
            }
        }

        static void Log(string msg) => Debug.Log("[NormalRules] " + msg);
        bool Check(bool ok, string what) { if (!ok) fails++; Log((ok ? "PASS " : "FAIL ") + what + $" [window focused={Application.isFocused}]"); return ok; }
        void Abort(string why) { aborted = true; Check(false, "ABORT: " + why); }

        IEnumerator Start()
        {
            Log($"startup: first runner frame at {Time.realtimeSinceStartup.ToString("F2", Inv)} s since process start");
            yield return new WaitForSecondsRealtime(2f);
            run = FindFirstObjectByType<RunStateMachine>();
            view = FindFirstObjectByType<MetaFlowView>();
            ending = FindFirstObjectByType<EndingView>();
            narrative = FindFirstObjectByType<NarrativeDirector>();
            if (narrative != null && !narrative.enabled) narrative = null;
            health = FindFirstObjectByType<PlayerHealth>();
            player = FindFirstObjectByType<FirstPersonPlayerMotor>();
            world = FindFirstObjectByType<ObjectiveWorld>();
            registry = FindFirstObjectByType<HazardRegistry>();
            var host = FindFirstObjectByType<ProfileHost>();
            if (run == null || view == null || ending == null || host == null || player == null || registry == null)
            {
                Log("FAIL arena systems not found"); Application.Quit(1); yield break;
            }
            if (FindFirstObjectByType<DevJourneyRunner>() != null) { Log("FAIL -ddSmokeFull is also active; refusing to mix the QA journey with normal rules"); Application.Quit(1); yield break; }
            arenaRadius = player.tuning.arenaRadius;
            playerRadius = player.GetComponent<CharacterController>().radius;
            var eco = run.EnsureEconomy();
            var qa = FindFirstObjectByType<HazardQASpawner>();
            Log($"persistentDataPath={Application.persistentDataPath} profile='{host.Slot}' playtest={host.IsPlaytestProfile} {host.ProfilePath} load={host.LoadResult.Outcome} " +
                $"debt={eco.Debt} wallet={eco.Wallet} finalUnlocked={eco.FinalUnlocked} finaleWon={eco.FinaleWon} path='{run.path?.name}' attempts={maxAttempts} dwell={dwellSeconds}s");
            Log($"rules: invulnerable={health.Invulnerable} hpMax={health.Max} speed={player.EffectiveMoveSpeed:F2} QA keys component={(qa != null ? (qa.enabled ? "enabled in this dev build (disabled next)" : "disabled") : "absent")} arenaRadius={arenaRadius} playerRadius={playerRadius}");
            Check(!health.Invulnerable, "QA invulnerability is off at start");
            if (qa != null) qa.enabled = false; // F1-F7 (spawn, invulnerable, end/shorten waves) are unreachable for this run
            Check(qa == null || !qa.enabled, "QA keys (HazardQASpawner) disabled for the run");
            Check(Mathf.Approximately(run.waveDurationScale, 1f), $"wave duration scale is 1 (got {run.waveDurationScale})");
            health.Damaged += (amount, cause) => { hits++; Log($"damage -{amount} ({cause}) HP {health.Current}/{health.Max} state={run.State} mg={run.MinigameIndex + 1}{(run.InFinale ? " FINALE" : "")}"); };

            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            pad = InputSystem.AddDevice<Gamepad>("NormalRulesPad");
            kb = InputSystem.AddDevice<Keyboard>("NormalRulesKeyboard");
            mouse = InputSystem.AddDevice<Mouse>("NormalRulesMouse");

            yield return new WaitForSecondsRealtime(0.5f);
            yield return DismissNarrative(); // first launch on a fresh profile: the intake (§3.4) is on the Title
            yield return new WaitForSecondsRealtime(0.4f);
            if (endingFixture)
            {
                yield return EndingFixture();
                yield return Finish(!aborted);
                yield break;
            }
            if (defeatFirst)
            {
                // Retry contract (QA D4): snapshot at the reset boundary itself, before any fresh spawn can hide a leftover.
                run.restart.Restarted += () => SnapshotBoundary("restart", ref restartBoundary, ref restartBoundaryClean);
                run.RunStarted += () => SnapshotBoundary("run start", ref runStartBoundary, ref runStartBoundaryClean);
            }

            if (eco.FinaleWon)
            {
                Check(view.IsTitleOpen && TitleMark().Length > 0, $"relaunch after completion: Title mark '{TitleMark()}', finaleWon={eco.FinaleWon}, debt={eco.Debt}, wallet={eco.Wallet}");
                yield return QuitFromTitle();
                yield break;
            }

            Check(view.IsTitleOpen && Focused() == "title-start", $"Title open, focus={Focused()}");
            yield return Click("title-start");
            if (!Check(run.State != RunState.Ready, $"mouse click START RUN -> {run.State}")) { Abort("run did not start"); yield return Finish(); yield break; }

            bool done = false;
            for (int attempt = 1; attempt <= maxAttempts && !done && !aborted; attempt++)
            {
                bool keyboard = attempt % 2 == 1;
                seekHazards = defeatFirst && attempt == 1;
                if (attempt > 1 && defeatFirst)
                {
                    // The run-start beat holds input while it is shown (by design); check the restored input after it.
                    yield return new WaitForSecondsRealtime(0.3f);
                    yield return DismissNarrative();
                    CheckCleanRetry();
                }
                long walletAtStart = run.Economy.Wallet, debtAtStart = run.Economy.Debt;
                int hitsAtStart = hits;
                float t0 = Time.realtimeSinceStartup;
                Log($"=== attempt {attempt} ({(keyboard ? "keyboard" : "gamepad")} + mouse) wallet={walletAtStart} debt={debtAtStart} HP {health.Current}/{health.Max}");
                yield return PlayPath(keyboard);
                if (aborted) break;
                var st = run.Session.Stats;
                Log($"attempt {attempt} path outcome: state={run.State} after {(Time.realtimeSinceStartup - t0).ToString("F1", Inv)} s (live {run.AttemptSeconds:F1} s); " +
                    $"cleared={st.MinigamesCleared} failedObjectives={st.ObjectivesFailed} hits={hits - hitsAtStart} heals={st.HealsBought} cards={st.CardsBought} repaid={st.Repaid} autoDeduct={st.AutomaticDeductions} " +
                    $"penaltyCash={st.PenaltyCashTaken} penaltyHP={st.PenaltyHealthDamage} banked={st.CashBanked} forfeited={st.CashForfeited} wallet={run.Economy.Wallet} debt={run.Economy.Debt}");

                if (run.State == RunState.Defeat)
                {
                    Check(run.Economy.Wallet == walletAtStart, $"death: wallet unchanged ({walletAtStart} -> {run.Economy.Wallet}); carried cash forfeited={st.CashForfeited}; committed deductions kept (debt {debtAtStart} -> {run.Economy.Debt})");
                    yield return DismissResultToShop(keyboard);
                    if (aborted) break;
                    yield return StartNextRun(keyboard);
                    continue;
                }
                if (!Check(run.State == RunState.Victory, $"attempt {attempt}: normal path resolved to Victory or Defeat (state {run.State})")) { Abort("unexpected state"); break; }
                Check(run.Economy.Wallet == walletAtStart + st.CashBanked, $"VICTORY under normal rules: wallet {walletAtStart} + banked {st.CashBanked} = {run.Economy.Wallet}");

                if (!run.FinaleOffered)
                {
                    yield return DismissResultToShop(keyboard);
                    if (aborted) break;
                    yield return ShopPurchase();
                    if (aborted) break;
                    yield return Click("shop-back");
                    Check(view.IsTitleOpen, $"mouse click BACK TO TITLE -> Title open={view.IsTitleOpen}");
                    done = true;
                    break;
                }

                // Finale (debt $0): ENTER NOW, then play it under the same rules.
                yield return new WaitForSecondsRealtime(0.3f);
                yield return DismissNarrative(); // victory / debt $0 / finale offer beats
                yield return WaitFor(() => run.ResultDismissable, 3f);
                yield return new WaitForSecondsRealtime(0.3f);
                Check(Focused() == "finale-later", $"finale offer initial focus={Focused()} (NOT YET)");
                yield return Click("finale-enter");
                if (!Check(run.InFinale, $"mouse click ENTER NOW -> inFinale={run.InFinale}")) { Abort("finale not entered"); break; }
                long walletAtFinale = run.Economy.Wallet;
                Log($"finale entered at HP {run.FinaleEntryHealth}/{health.Max}");
                yield return WaitFor(() => run.State == RunState.Wave, 10f);
                goal = Vector2.zero;
                walk = true;
                float tf = Time.realtimeSinceStartup;
                yield return WaitFor(() => run.State == RunState.FinaleResult || run.State == RunState.Ending, 300f);
                walk = false;
                Log($"finale: {run.Session.Finale} after {(Time.realtimeSinceStartup - tf).ToString("F1", Inv)} s; cause='{run.Session.FinaleCause}'; tx={run.Session.FinaleTransaction?.TransactionId} {run.Session.FinaleTransaction?.Status}; hits so far {hits}");
                if (run.State == RunState.FinaleResult)
                {
                    Check(run.Economy.FinalUnlocked && run.Economy.Wallet == walletAtFinale, $"finale failed: wallet kept {walletAtFinale} -> {run.Economy.Wallet}, finalUnlocked={run.Economy.FinalUnlocked}");
                    yield return DismissResultToShop(keyboard);
                    if (aborted) break;
                    yield return StartNextRun(keyboard);
                    continue;
                }
                if (!Check(run.State == RunState.Ending && ending.IsOpen, $"finale won -> Ending open={ending.IsOpen} finaleWon={run.Economy.FinaleWon}")) { Abort("ending not open"); break; }
                yield return PlayEnding();
                Check(view.IsTitleOpen && TitleMark().Length > 0, $"after the ending: Title open={view.IsTitleOpen} mark='{TitleMark()}'");
                done = true;
            }
            if (!done && !aborted) Log($"NOT COMPLETED within {maxAttempts} attempts (difficulty observation, not a functional failure by itself)");
            yield return Finish(done);
        }

        IEnumerator Finish(bool completed = false)
        {
            var p = run.Profile.Snapshot();
            Log($"final profile: debt={p.debt} wallet={p.wallet} tiers speed/hp/luck={p.movementSpeedTier}/{p.maxHealthTier}/{p.luckTier} contracts={p.ownedContracts.Count} finalUnlocked={p.finalUnlocked} finaleWon={p.finaleWon} txids={p.appliedTransactionIds.Count}");
            Log($"hazard hits taken in total: {hits}; QA rule violations (invulnerability / wave scale): {invulnViolations}");
            if (!endingFixture && stickSeconds > 1f)
                Check(maxBodySpeed > 0.5f, $"body locomotion follows the gamepad-driven motor: animator '{bodyAnimator?.name}' max Speed {maxBodySpeed:F2} over {stickSeconds:F0} s of stick input (root motion {(bodyAnimator != null && bodyAnimator.applyRootMotion ? "ON" : "off")})");
            FlushPhase();
            foreach (var kv in totals) Log($"PERF total {kv.Key}: {kv.Value.Summary()}");
            Log($"COMPLETION {(completed ? "YES" : "NO")}");
            yield return QuitFromTitle();
        }

        IEnumerator QuitFromTitle()
        {
            Log(fails == 0 ? "RESULT PASS (no failed checks)" : $"RESULT FAIL ({fails} failed checks)");
            if (!view.IsTitleOpen) { Log("Title not open; quitting through the API"); Application.Quit(fails == 0 ? 0 : 1); yield break; }
            yield return Click("title-quit");
            if (view.IsQuitConfirmOpen) { Log("quit confirmation open (unsaved progress); clicking QUIT ANYWAY"); yield return Click("quit-anyway"); }
            yield return new WaitForSecondsRealtime(2f);
            Log("FAIL mouse click QUIT did not close the application");
#if UNITY_EDITOR
            Destroy(gameObject);
#else
            Application.Quit(1);
#endif
        }

        // ---------------- journey steps ----------------

        IEnumerator PlayPath(bool keyboard)
        {
            int lastIntermission = -1;
            while (!aborted && run.State != RunState.Victory && run.State != RunState.Defeat)
            {
                if (narrative != null && narrative.IsOpen) { walk = false; yield return DismissNarrative(); continue; }
                walk = run.State == RunState.Wave;
                if (walk) goal = PickGoal();
                if (run.State == RunState.Intermission && run.MinigameIndex != lastIntermission)
                {
                    lastIntermission = run.MinigameIndex;
                    walk = false;
                    var r = run.Session.LastResolution;
                    Log($"minigame {run.MinigameIndex + 1} resolved: success={r?.Success} payout={r?.Payout} deduction={r?.Deduction} penaltyCash={r?.CashTaken} carried={run.Session.CarriedCash} debt={run.Economy.Debt} HP {health.Current}/{health.Max} live {run.AttemptSeconds:F1} s");
                    yield return new WaitForSecondsRealtime(dwellSeconds);
                    yield return Intermission(keyboard, run.MinigameIndex);
                    continue;
                }
                yield return null;
            }
            walk = false;
        }

        IEnumerator Intermission(bool keyboard, int index)
        {
            yield return DismissNarrative(); // first intermission of the profile: the rules beat (§3.4)
            yield return new WaitForSecondsRealtime(0.4f);
            var s = run.Session;
            if (health.Current < health.Max * 0.7f && s.CarriedCash >= s.HealPrice)
            {
                int before = health.Current;
                long cashBefore = s.CarriedCash;
                if (index == 0) yield return Click("heal-button"); else yield return TapKey(Key.H);
                Check(health.Current > before && s.CarriedCash == cashBefore - s.HealPrice,
                    $"{(index == 0 ? "mouse click" : "key [H]")} HEAL: HP {before} -> {health.Current}, carried {cashBefore} -> {s.CarriedCash} (price {s.HealPrice})");
            }
            long carried = s.CarriedCash, debt = run.Economy.Debt;
            switch (index)
            {
                case 0: // primary choice by mouse: SAVE
                    yield return Click("save-button");
                    Check(s.Choice == PrimaryChoice.Save, $"mouse click SAVE in intermission {index + 1} -> choice {s.Choice}");
                    break;
                case 1: // card [1] when affordable, else SAVE
                    if (keyboard) yield return TapKey(Key.Digit1); else yield return NavigateAndSubmit("offer-1");
                    Log($"{(keyboard ? "key [1]" : "gamepad")} BUY card 1: {run.LastFeedback.action} {run.LastFeedback.result?.Status} '{run.LastFeedback.card?.name}' carried {carried} -> {s.CarriedCash}");
                    if (s.Choice == PrimaryChoice.None)
                    {
                        if (keyboard) yield return TapKey(Key.Digit5); else yield return NavigateAndSubmit("save-button");
                        Check(s.Choice == PrimaryChoice.Save, $"{(keyboard ? "key [5]" : "gamepad")} SAVE after an unaffordable card -> choice {s.Choice}");
                    }
                    else Check(s.CarriedCash < carried, $"card bought: carried {carried} -> {s.CarriedCash}");
                    break;
                default: // REPAY HALF
                    if (keyboard) yield return TapKey(Key.Digit3); else yield return NavigateAndSubmit("repay-half");
                    long half = Math.Min(carried, debt) / 2;
                    bool repayOk = half > 0
                        ? s.Choice == PrimaryChoice.Repay && run.Economy.Debt == debt - half && s.CarriedCash == carried - half
                        : s.Choice == PrimaryChoice.None && run.Economy.Debt == debt; // nothing to repay: refused, choice still open
                    Check(repayOk, $"{(keyboard ? "key [3]" : "gamepad")} REPAY HALF in intermission {index + 1}: expected {(half > 0 ? "-" + half : "refusal")}; choice {s.Choice}, debt {debt} -> {run.Economy.Debt}, carried {carried} -> {s.CarriedCash} ({run.LastFeedback.result?.Status})");
                    if (s.Choice == PrimaryChoice.None)
                    {
                        if (keyboard) yield return TapKey(Key.Digit5); else yield return NavigateAndSubmit("save-button");
                        Check(s.Choice == PrimaryChoice.Save, $"SAVE after the refused repayment -> choice {s.Choice}");
                    }
                    break;
            }
            yield return new WaitForSecondsRealtime(0.4f);
            if (Focused() != "continue-button")
            {
                // G3_UX_Spec §9.1: after the choice an affordable Heal takes focus, so Enter / South would buy it.
                // A player who wants to leave moves focus to CONTINUE (Escape would also open the pause menu here).
                string path = Focused();
                for (int i = 0; i < 8 && Focused() != "continue-button"; i++)
                {
                    if (keyboard) yield return TapKey(Key.DownArrow); else yield return Tap(GamepadButton.DpadDown);
                    path += " > " + Focused();
                }
                Check(Focused() == "continue-button", $"NOTE Heal held focus after the choice; {(keyboard ? "Down arrow" : "D-pad Down")} to CONTINUE: {path}");
            }
            string cf = Focused();
            if (keyboard) yield return TapKey(Key.Enter); else yield return Tap(GamepadButton.South);
            if (!Check(run.State != RunState.Intermission, $"{(keyboard ? "keyboard Enter" : "gamepad South")} CONTINUE from intermission {index + 1} (focus {cf}) -> {run.State}"))
            {
                // A second try with the other device before giving up; still input, never the API.
                yield return Click("continue-button");
                if (!Check(run.State != RunState.Intermission, $"mouse click CONTINUE (retry) -> {run.State}")) Abort("stuck in intermission");
            }
        }

        IEnumerator DismissResultToShop(bool keyboard)
        {
            yield return new WaitForSecondsRealtime(0.3f);
            yield return DismissNarrative(); // death / victory / finale-lost beats
            yield return WaitFor(() => run.ResultDismissable, 3f);
            yield return new WaitForSecondsRealtime(0.3f);
            string f = Focused();
            if (keyboard) yield return TapKey(Key.Enter); else yield return Tap(GamepadButton.South);
            if (!Check(view.IsShopOpen, $"{(keyboard ? "keyboard Enter" : "gamepad South")} on result CONTINUE (focus {f}) -> Shop open={view.IsShopOpen}")) Abort("result screen did not reach the Shop");
            yield return new WaitForSecondsRealtime(0.6f);
        }

        IEnumerator StartNextRun(bool previousKeyboard)
        {
            // The opposite device of the last attempt, so both reach START NEXT RUN over a full session.
            bool gamepad = previousKeyboard;
            string path = Focused();
            for (int i = 0; i < 12 && Focused() != "shop-start"; i++)
            {
                if (gamepad) yield return Tap(GamepadButton.DpadDown); else yield return TapKey(Key.DownArrow);
                path += " > " + Focused();
            }
            if (gamepad) yield return Tap(GamepadButton.South); else yield return TapKey(Key.Enter);
            if (!Check(run.State != RunState.Ready, $"{(gamepad ? "gamepad D-pad + South" : "keyboard Down + Enter")} on START NEXT RUN (focus {path}) -> {run.State}")) Abort("next run did not start");
        }

        IEnumerator ShopPurchase()
        {
            string item = Focused();
            long wallet = run.Economy.Wallet;
            if (!item.StartsWith("shop-item-", StringComparison.Ordinal)) { Log($"no affordable shop item (focus {item}); wallet {wallet}"); yield break; }
            yield return Click(item);
            Check(view.IsConfirmOpen, $"mouse click {item} -> confirm dialog open={view.IsConfirmOpen}");
            yield return Click("confirm-no");
            Check(!view.IsConfirmOpen && run.Economy.Wallet == wallet, $"mouse click CANCEL -> dialog closed={!view.IsConfirmOpen}, wallet unchanged {run.Economy.Wallet}");
            yield return Click(item);
            yield return Click("confirm-yes");
            var p = run.Profile.Snapshot();
            Check(run.Economy.Wallet < wallet, $"mouse click CONFIRM on {item}: wallet {wallet} -> {run.Economy.Wallet}; saved tiers speed/hp/luck={p.movementSpeedTier}/{p.maxHealthTier}/{p.luckTier} contracts={p.ownedContracts.Count}; feedback '{view.LastFeedback}'");
        }

        IEnumerator PlayEnding()
        {
            int pages = 0;
            while (ending.IsOpen && pages < ending.PageCount + 2)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                int before = ending.Page;
                string how = (pages % 3) switch { 0 => "mouse click", 1 => "keyboard Enter", _ => "gamepad South" };
                if (pages % 3 == 0) yield return Click("ending-next");
                else if (pages % 3 == 1) yield return TapKey(Key.Enter);
                else yield return Tap(GamepadButton.South);
                bool advanced = !ending.IsOpen || ending.Page == before + 1;
                if (!Check(advanced, $"{how} advances the ending (page {before + 1}/{ending.PageCount} -> {(ending.IsOpen ? (ending.Page + 1).ToString(Inv) : "closed")})")) { Abort("ending stuck"); yield break; }
                pages++;
            }
            yield return new WaitForSecondsRealtime(0.5f);
        }

        /// <summary>Advances any open narrative beat to its end with real input (click / Enter / South in rotation), one card per
        /// confirm, waiting for each card to arm. A card that does not advance is a FAIL (never closed through the API).</summary>
        IEnumerator DismissNarrative()
        {
            for (int guard = 0; narrative != null && narrative.IsOpen && guard < 12 && !aborted; guard++)
            {
                string id = narrative.CurrentBeatId;
                int card = narrative.Card, count = narrative.CardCount;
                string text = narrative.CurrentText.Replace('\n', ' ');
                float t = 0f;
                while (narrative.IsOpen && !narrative.IsArmed && t < 2f) { t += Time.unscaledDeltaTime; yield return null; }
                int dev = narrativeConfirms++ % 3;
                if (dev == 0) yield return Click("narrative-next"); else if (dev == 1) yield return TapKey(Key.Enter); else yield return Tap(GamepadButton.South);
                bool advanced = !narrative.IsOpen || narrative.CurrentBeatId != id || narrative.Card == card + 1;
                if (!Check(advanced, $"{DeviceNames[dev]} advances narrative {id} card {card + 1}/{count} \"{text}\" -> {(narrative.IsOpen ? narrative.CurrentBeatId + " card " + (narrative.Card + 1) : "closed")}"))
                { Abort("narrative beat stuck"); yield break; }
            }
        }

        // ---------------- C-08 ending fixture (-ddEndingFixture) ----------------

        readonly List<string> uiEvents = new List<string>();
        bool uiTrace;

        /// <summary>Logs every pointer / click / submit event the ending's panel dispatches (target, page, armed), panel-wide.</summary>
        void InstrumentEnding()
        {
            var tree = Find("ending-overlay")?.panel?.visualTree;
            if (tree == null) { Check(false, "ending panel not found for instrumentation"); return; }
            void Note(string what, EventBase e, Vector2 pos)
            {
                if (!uiTrace) return;
                var t = e.target as VisualElement;
                uiEvents.Add(string.Format(Inv, "{0} target='{1}' pos=({2:F0},{3:F0}) page={4} armed={5} age={6:F2}s frame={7}",
                    what, t != null ? t.name : "-", pos.x, pos.y, ending.Page + 1, ending.IsArmed, ending.PageAge, Time.frameCount));
            }
            tree.RegisterCallback<PointerDownEvent>(e => Note("PointerDown", e, e.position), TrickleDown.TrickleDown);
            tree.RegisterCallback<PointerUpEvent>(e => Note("PointerUp", e, e.position), TrickleDown.TrickleDown);
            tree.RegisterCallback<ClickEvent>(e => Note("Click", e, e.position), TrickleDown.TrickleDown);
            tree.RegisterCallback<NavigationSubmitEvent>(e => Note("Submit", e, Vector2.zero), TrickleDown.TrickleDown);
        }

        /// <summary>One confirm on the current page by <paramref name="device"/> (0 mouse, 1 keyboard Enter, 2 gamepad South).
        /// <paramref name="holdSeconds"/> &gt; 0 holds the button that long before releasing.</summary>
        IEnumerator Confirm(int device, float holdSeconds = 0f, float settle = 0.5f)
        {
            uiEvents.Clear();
            uiTrace = true;
            if (device == 0)
            {
                var b = Find("ending-next");
                if (b == null) { Check(false, "ending-next not visible"); uiTrace = false; yield break; }
                var c = b.worldBound.center;
                var picked = b.panel.Pick(c);
                var screen = PanelToScreen(b.panel, c);
                uiEvents.Add(string.Format(Inv, "pre-click: button bound ({0:F0},{1:F0},{2:F0}x{3:F0}) pick='{4}'{5} screen ({6:F0},{7:F0}) armed={8} age={9:F2}s",
                    b.worldBound.x, b.worldBound.y, b.worldBound.width, b.worldBound.height, picked != null ? picked.name : "<null>",
                    picked == b || picked != null && b.Contains(picked) ? "" : " (NOT the button)", screen.x, screen.y, ending.IsArmed, ending.PageAge));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
                for (int i = 0; i < 3; i++) yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                if (holdSeconds > 0f) yield return new WaitForSecondsRealtime(holdSeconds); else for (int i = 0; i < 4; i++) yield return null;
                uiEvents.Add(string.Format(Inv, "pre-release: button bound y={0:F0} h={1:F0}", b.worldBound.y, b.worldBound.height));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
            }
            else if (device == 1)
            {
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter));
                if (holdSeconds > 0f) yield return new WaitForSecondsRealtime(holdSeconds); else for (int i = 0; i < 4; i++) yield return null;
                InputSystem.QueueStateEvent(kb, new KeyboardState());
            }
            else
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                if (holdSeconds > 0f) yield return new WaitForSecondsRealtime(holdSeconds); else for (int i = 0; i < 4; i++) yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
            if (settle > 0f) yield return new WaitForSecondsRealtime(settle); else yield return null;
            uiTrace = false;
        }

        static Vector2 PanelToScreen(IPanel panel, Vector2 c)
        {
            var a = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            var b = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(100f, 100f));
            var topLeft = new Vector2((c.x - a.x) * 100f / (b.x - a.x), (c.y - a.y) * 100f / (b.y - a.y));
            return new Vector2(topLeft.x, Screen.height - topLeft.y);
        }

        static readonly string[] DeviceNames = { "mouse click", "keyboard Enter", "gamepad South" };

        /// <summary>A confirm that must advance exactly one page (or complete the ending exactly once on the last page).</summary>
        IEnumerator ExpectAdvance(string round, int device, float holdSeconds = 0f)
        {
            int before = ending.Page, completed = run.CompleteEndingCount;
            bool last = ending.OnCompletionPage;
            yield return Confirm(device, holdSeconds);
            bool ok = last ? !ending.IsOpen && run.CompleteEndingCount == completed + 1 : ending.IsOpen && ending.Page == before + 1;
            string what = $"{round}: {DeviceNames[device]}{(holdSeconds > 0f ? $" held {holdSeconds:F1}s" : "")} on page {before + 1}/{ending.PageCount} -> " +
                          (ending.IsOpen ? $"page {ending.Page + 1}" : $"closed, completions +{run.CompleteEndingCount - completed}, state {run.State}");
            if (!Check(ok, what)) foreach (var l in uiEvents) Log("  ui " + l);
        }

        /// <summary>A confirm that must NOT advance (sent before the page is armed); it must also not be buffered into a later advance.</summary>
        IEnumerator ExpectIgnored(string round, int device)
        {
            int before = ending.Page;
            yield return Confirm(device, 0f, 0f);
            bool ignored = ending.IsOpen && ending.Page == before;
            float age = ending.PageAge;
            yield return new WaitForSecondsRealtime(0.8f); // well past the arm time, no input
            bool notBuffered = ending.IsOpen && ending.Page == before;
            if (!Check(ignored && notBuffered, $"{round}: {DeviceNames[device]} {age:F2}s after the page opened (arm {run.path.ending.cardArmSeconds:F2}s) is ignored (page {before + 1} -> {ending.Page + 1}) and not buffered"))
                foreach (var l in uiEvents) Log("  ui " + l);
        }

        /// <summary>An armed confirm, then wait (≤0.3 s) until its event has been dispatched and the page changed, so the next
        /// step really lands on a page that has just opened (a mouse ClickEvent is dispatched a frame after the release).</summary>
        IEnumerator ConfirmUntilAdvanced(int device)
        {
            int before = ending.Page;
            yield return Confirm(device, 0f, 0f);
            float w = 0f;
            while (ending.IsOpen && ending.Page == before && w < 0.3f) { w += Time.unscaledDeltaTime; yield return null; }
        }

        IEnumerator OpenFixture(string round)
        {
            if (!run.QAOpenEndingFixture()) { Abort($"{round}: could not open the ending fixture (state {run.State})"); yield break; }
            yield return null;
            Check(ending.IsOpen && ending.Page == 0, $"{round}: ending fixture open at page 1/{ending.PageCount}");
        }

        IEnumerator EndingFixture()
        {
            if (run.path == null || run.path.ending == null) { Abort("the path has no ending"); yield break; }
            Log($"ending fixture: {run.path.ending.cards.Count} cards + completion, arm {run.path.ending.cardArmSeconds:F2}s, screen {Screen.width}x{Screen.height}, mice {Mouse.current?.name}");
            yield return OpenFixture("A all-mouse");
            if (aborted) yield break;
            InstrumentEnding();
            // A: every page (all text geometries, incl. the old failing page 4) confirmed by mouse.
            for (int i = 0; ending.IsOpen && !aborted && i < 20; i++) { yield return new WaitForSecondsRealtime(0.5f); yield return ExpectAdvance("A all-mouse", 0); }
            // B: the journey's rotation (mouse, Enter, South), so a click always follows a gamepad South as in the failed run.
            yield return OpenFixture("B rotation");
            for (int i = 0; ending.IsOpen && !aborted && i < 20; i++) { yield return new WaitForSecondsRealtime(0.5f); yield return ExpectAdvance("B rotation", i % 3); }
            // C: confirm as soon as the page is armed (+0.05 s), South then click alternating: the readiness boundary.
            yield return OpenFixture("C at-arm");
            for (int i = 0; ending.IsOpen && !aborted && i < 20; i++)
            {
                while (ending.IsOpen && ending.PageAge < run.path.ending.cardArmSeconds + 0.05f) yield return null;
                yield return ExpectAdvance("C at-arm", i % 2 == 0 ? 2 : 0);
            }
            // D: guards. Early confirms are ignored and never buffered; holds and double presses advance exactly once.
            // Each early confirm is sent right after a page opens (the fixture open, then an advance with no settle time).
            yield return OpenFixture("D guards");
            yield return ExpectIgnored("D guards", 0);
            yield return ConfirmUntilAdvanced(0);
            yield return ExpectIgnored("D guards", 1);
            yield return ConfirmUntilAdvanced(1);
            yield return ExpectIgnored("D guards", 2);
            Check(ending.Page == 2, $"D guards: the two armed confirms between the early ones advanced exactly two pages (now page {ending.Page + 1})");
            yield return new WaitForSecondsRealtime(0.5f);
            yield return ExpectAdvance("D guards", 1, 1.2f);
            yield return new WaitForSecondsRealtime(0.5f);
            yield return ExpectAdvance("D guards", 2, 1.2f);
            yield return new WaitForSecondsRealtime(0.5f);
            yield return ExpectAdvance("D guards", 0, 1.2f);
            // double click: the second click lands inside the new page's arm window and must be dropped.
            {
                yield return new WaitForSecondsRealtime(0.5f);
                int before = ending.Page;
                yield return Confirm(0, 0f, 0f);
                yield return Confirm(0, 0f, 0.6f);
                Check(ending.Page == before + 1, $"D guards: double click advances exactly one page ({before + 1} -> {ending.Page + 1})");
            }
            for (int i = 0; ending.IsOpen && !aborted && i < 20 && !ending.OnCompletionPage; i++) { yield return new WaitForSecondsRealtime(0.5f); yield return ExpectAdvance("D guards", i % 3); }
            // completion page: a double Enter completes the ending exactly once.
            if (ending.OnCompletionPage)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                int c0 = run.CompleteEndingCount;
                yield return Confirm(1, 0f, 0f);
                yield return Confirm(1, 0f, 0.6f);
                // (In the fixture there is no finished session, so no Title follows; the state after completion is only logged.)
                Check(!ending.IsOpen && run.CompleteEndingCount == c0 + 1,
                    $"D guards: double Enter on the completion page completes once (completions +{run.CompleteEndingCount - c0}, state {run.State})");
            }
        }

        static string Describe(ObjectiveProgress p)
        {
            if (p == null) return "-";
            string d = string.Format(Inv, "{0} {1} t-{2:F0} items {3}/{4} zone {5:F1}/{6:F0}", p.Type, p.Status, p.TimeRemaining, p.Collected, p.RequiredCount, p.ZoneSeconds, p.RequiredZoneSeconds);
            foreach (var c in p.Children) d += " | " + Describe(c);
            return d;
        }

        Vector2? PickGoal()
        {
            var o = run.Objective;
            var here = new Vector2(player.transform.position.x, player.transform.position.z);
            if (o == null) return Vector2.zero;
            var type = o.Progress.Type;
            if (type == ObjectiveType.Combination)
                foreach (var c in o.Progress.Children)
                    if (c.Status == ObjectiveStatus.Running) { type = c.Type; break; }
            if (type == ObjectiveType.Collection && world.TryGetNearestItem(here, out var item)) return item;
            if (type == ObjectiveType.AreaControl && world.TryGetFirstZone(out var zone)) return zone;
            return Vector2.zero;
        }

        // ---------------- walking: virtual gamepad stick with hazard avoidance ----------------

        readonly Dictionary<Hazard, Vector3> lastHazardPos = new Dictionary<Hazard, Vector3>();
        readonly Dictionary<Hazard, Vector3> hazardVel = new Dictionary<Hazard, Vector3>();
        Vector2 lastStick;
        Animator bodyAnimator;
        float maxBodySpeed, stickSeconds;
        Vector3 lastPos;
        float stuckFor, traceTimer, lastRisk;

        void Update()
        {
            if (player == null) return;
            if (health != null && (health.Invulnerable || !Mathf.Approximately(run.waveDurationScale, 1f)))
            {
                invulnViolations++;
                if (invulnViolations == 1) Check(false, $"QA rule change during a normal-rules run: invulnerable={health.Invulnerable} waveDurationScale={run.waveDurationScale}");
            }
            SamplePerf();
            TrackHazards();

            Vector2 stick = Vector2.zero;
            if (walk && run.State == RunState.Wave)
            {
                var pos = player.transform.position;
                var dir = seekHazards ? SeekHazard(new Vector2(pos.x, pos.z)) : Steer(new Vector2(pos.x, pos.z));
                traceTimer += Time.deltaTime;
                if (traceTimer >= 5f)
                {
                    traceTimer = 0f;
                    Log(string.Format(Inv, "trace mg{0} {1}: pos ({2:F1},{3:F1}) goal {4} dist {5:F1} stick ({6:F2},{7:F2}) risk {8:F2} itemsLeft {9} inZone {10} hazards {11} HP {12} progress '{13}'",
                        run.MinigameIndex + 1, run.InFinale ? "FINALE" : "", pos.x, pos.z, goal.HasValue ? goal.Value.ToString("F1") : "-",
                        goal.HasValue ? Vector2.Distance(new Vector2(pos.x, pos.z), goal.Value) : 0f, dir.x, dir.y, lastRisk,
                        world != null ? world.ItemsLeft : -1, world != null && world.InAnyZone, registry.ActiveHazards.Count, health.Current, Describe(run.Objective?.Progress)));
                }
                if (dir != Vector2.zero)
                {
                    var local = Quaternion.Inverse(player.transform.rotation) * new Vector3(dir.x, 0f, dir.y);
                    stick = new Vector2(local.x, local.z);
                    stuckFor = (pos - lastPos).sqrMagnitude < 1e-6f ? stuckFor + Time.deltaTime : 0f;
                    if (stuckFor > 2f && !aborted) Abort("the gamepad stick does not move the player (no direct-move fallback under normal rules)");
                }
                lastPos = pos;
            }
            if (stick != Vector2.zero)
            {
                // The approved body (PlayerBody under the player) must animate from the real stick-driven movement.
                if (bodyAnimator == null) bodyAnimator = player.GetComponentInChildren<Animator>();
                if (bodyAnimator != null && bodyAnimator.isActiveAndEnabled) { stickSeconds += Time.deltaTime; maxBodySpeed = Mathf.Max(maxBodySpeed, bodyAnimator.GetFloat("Speed")); }
            }
            if (pad != null && (stick != Vector2.zero || lastStick != Vector2.zero))
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = stick });
            lastStick = stick;
        }

        /// <summary>Defeat QA only: no dodging; head for the nearest live hazard (or stand still when none is live) so ordinary damage kills.</summary>
        Vector2 SeekHazard(Vector2 here)
        {
            var live = registry.ActiveHazards;
            float best = float.MaxValue; Vector2 target = here;
            for (int i = 0; i < live.Count; i++)
            {
                var p = live[i].transform.position; var q = new Vector2(p.x, p.z);
                float d = (q - here).sqrMagnitude;
                if (d < best) { best = d; target = q; }
            }
            var v = target - here;
            return v.sqrMagnitude < 0.04f ? Vector2.zero : v.normalized;
        }

        /// <summary>
        /// Records the world at a reset boundary (restart after the result, then Run Start), before the new run's intro can
        /// spawn anything: live hazards, live warnings, deployed cannons, knockdown and (at Run Start) carried cash.
        /// </summary>
        void SnapshotBoundary(string where, ref string text, ref bool clean)
        {
            int deployed = 0;
            var mounts = run.spawner != null && run.spawner.cannons != null ? run.spawner.cannons.Mounts : null;
            if (mounts != null) foreach (var m in mounts) if (m != null && m.State != CannonMount.MountState.Hidden) deployed++;
            bool cashOk = where != "run start" || run.Session != null && run.Session.CarriedCash == run.LastRunModifiers.StarterCash;
            clean = registry.ActiveHazards.Count == 0 && registry.ActiveWarnings.Count == 0 && deployed == 0 && !player.IsKnockedDown && cashOk;
            text = $"{where}: state={run.State} liveHazards={registry.ActiveHazards.Count} liveWarnings={registry.ActiveWarnings.Count} " +
                   $"cannonsNotHidden={deployed}/{mounts?.Count ?? 0} knockedDown={player.IsKnockedDown}" +
                   (where == "run start" ? $" carried={run.Session?.CarriedCash} starterCash={run.LastRunModifiers.StarterCash}" : "");
            Log("boundary " + text);
        }

        /// <summary>After a natural defeat + retry (QA D4): every reset item is asserted, at the boundary where it must hold.</summary>
        void CheckCleanRetry()
        {
            Check(restartBoundary.Length > 0 && restartBoundaryClean, $"retry reset at the restart boundary: {(restartBoundary.Length > 0 ? restartBoundary : "never reached")}");
            Check(runStartBoundary.Length > 0 && runStartBoundaryClean, $"retry reset at Run Start (before the intro spawns): {(runStartBoundary.Length > 0 ? runStartBoundary : "never reached")}");
            Check(health.Current == health.Max, $"retry reset: health {health.Current}/{health.Max}");
            Check(run.State == RunState.Intro || run.State == RunState.Wave && run.MinigameIndex == 0, $"retry reset: the new run is in its first minigame (state {run.State}, mg {run.MinigameIndex + 1})");
            Check(!health.Invulnerable, "retry reset: no invulnerability");
            Check(run.input.CurrentMode == InputRouter.Mode.Gameplay && player.InputEnabled, $"retry reset: gameplay input restored (mode {run.input.CurrentMode}, motor input {player.InputEnabled})");
            Check(!player.IsKnockedDown, "retry reset: not knocked down (the character body is snapped to standing by the restart binding)");
        }

        void TrackHazards()
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            var live = registry.ActiveHazards;
            for (int i = 0; i < live.Count; i++)
            {
                var h = live[i];
                var p = h.transform.position;
                hazardVel[h] = lastHazardPos.TryGetValue(h, out var prev) && (p - prev).sqrMagnitude < 4f
                    ? (p - prev) / dt
                    : h.Flight.Direction * h.definition.speed;
                lastHazardPos[h] = p;
            }
            if (lastHazardPos.Count > live.Count * 2 + 16) { lastHazardPos.Clear(); hazardVel.Clear(); }
        }

        static readonly Vector2[] Dirs = BuildDirs(24);
        static Vector2[] BuildDirs(int n)
        {
            var d = new Vector2[n + 1];
            for (int i = 0; i < n; i++) { float a = i * Mathf.PI * 2f / n; d[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); }
            d[n] = Vector2.zero;
            return d;
        }

        /// <summary>Picks the stick direction (or none) that keeps clear of every predicted hazard over the next 1.2 s while
        /// approaching the goal. Hazards are extrapolated at their observed velocity (homing ones re-plan every frame).</summary>
        Vector2 Steer(Vector2 here)
        {
            float speed = player.EffectiveMoveSpeed;
            float limit = arenaRadius - playerRadius - 0.6f;
            var live = registry.ActiveHazards;
            Vector2 best = Vector2.zero;
            float bestCost = float.MaxValue;
            foreach (var d in Dirs)
            {
                float risk = 0f, edge = 0f, toGoal = goal.HasValue ? Vector2.Distance(here, goal.Value) + 0.5f : 0f;
                Vector2 p = here;
                for (int k = 1; k <= 12; k++)
                {
                    float t = k * 0.1f;
                    p = here + d * speed * t;
                    // The plan is redone every frame, so only the next 0.3 s may be pressed against the wall;
                    // later samples just slide along it (an outer-ring item must stay reachable).
                    if (p.magnitude > limit) { if (t <= 0.3f) edge += p.magnitude - limit; p = p.normalized * limit; }
                    if (goal.HasValue) toGoal = Mathf.Min(toGoal, Vector2.Distance(p, goal.Value) + t * 0.05f);
                    for (int i = 0; i < live.Count; i++)
                    {
                        var h = live[i];
                        if (!h.IsActive) continue;
                        var hp = h.transform.position + (hazardVel.TryGetValue(h, out var v) ? v : Vector3.zero) * t;
                        float clear = Vector2.Distance(p, new Vector2(hp.x, hp.z)) - (h.definition.size * 0.6f + playerRadius);
                        // A predicted overlap is what matters; near misses only nudge. Earlier threats weigh more.
                        const float margin = 0.35f;
                        if (clear < 0f) risk += (1f - clear) * 4f / (t + 0.2f);
                        else if (clear < margin) risk += (margin - clear) / (t + 0.2f);
                    }
                }
                float cost = risk * 6f + edge * 10f + toGoal;
                if (cost < bestCost - 1e-4f) { bestCost = cost; best = d; lastRisk = risk; }
            }
            // Close enough to the goal and nothing nearby: stand still rather than jitter.
            if (goal.HasValue && Vector2.Distance(here, goal.Value) < 0.3f && best != Vector2.zero)
            {
                float stillRisk = 0f;
                foreach (var h in live) if (h.IsActive && Vector2.Distance(here, new Vector2(h.transform.position.x, h.transform.position.z)) < 4f) stillRisk++;
                if (stillRisk == 0f) return Vector2.zero;
            }
            return best;
        }

        // ---------------- performance sampling (workstream F) ----------------

        sealed class Perf
        {
            public readonly List<float> ms = new List<float>();
            public int peakHazards;
            public long peakMono, peakAllocated, peakReserved;
            public void Add(Perf o)
            {
                ms.AddRange(o.ms);
                peakHazards = Mathf.Max(peakHazards, o.peakHazards);
                peakMono = Math.Max(peakMono, o.peakMono); peakAllocated = Math.Max(peakAllocated, o.peakAllocated); peakReserved = Math.Max(peakReserved, o.peakReserved);
            }
            public string Summary()
            {
                if (ms.Count == 0) return "no frames";
                var s = new List<float>(ms); s.Sort();
                float sum = 0f; foreach (var x in s) sum += x;
                float P(float q) => s[Mathf.Clamp(Mathf.CeilToInt(q * s.Count) - 1, 0, s.Count - 1)];
                int over50 = 0; foreach (var x in s) if (x > 50f) over50++;
                return string.Format(Inv, "frames={0} avg={1:F2}ms ({2:F0} fps) p50={3:F2} p95={4:F2} p99={5:F2} max={6:F1}ms frames>50ms={7} peakHazards={8} mono={9:F0}MB allocated={10:F0}MB reserved={11:F0}MB",
                    s.Count, sum / s.Count, 1000f * s.Count / sum, P(0.5f), P(0.95f), P(0.99f), s[s.Count - 1], over50, peakHazards,
                    peakMono / 1048576f, peakAllocated / 1048576f, peakReserved / 1048576f);
            }
        }

        readonly Dictionary<string, Perf> totals = new Dictionary<string, Perf>();
        Perf current = new Perf();
        string phase = "";
        int sampleTick;

        string PhaseName()
        {
            if (ending != null && ending.IsOpen) return "ending";
            if (view.IsTitleOpen) return "title";
            if (view.IsShopOpen) return "shop";
            switch (run.State)
            {
                case RunState.Wave: return run.InFinale ? "finale" : "minigame" + (run.MinigameIndex + 1).ToString(Inv);
                case RunState.Intermission: return "intermission";
                default: return run.State.ToString().ToLowerInvariant();
            }
        }

        void SamplePerf()
        {
            string p = PhaseName();
            if (p != phase) { FlushPhase(); phase = p; }
            current.ms.Add(Time.unscaledDeltaTime * 1000f);
            current.peakHazards = Mathf.Max(current.peakHazards, registry.ActiveHazards.Count);
            if (++sampleTick % 30 == 0)
            {
                current.peakMono = Math.Max(current.peakMono, Profiler.GetMonoUsedSizeLong());
                current.peakAllocated = Math.Max(current.peakAllocated, Profiler.GetTotalAllocatedMemoryLong());
                current.peakReserved = Math.Max(current.peakReserved, Profiler.GetTotalReservedMemoryLong());
            }
        }

        void FlushPhase()
        {
            if (phase.Length == 0 || current.ms.Count == 0) { current = new Perf(); return; }
            if (current.ms.Count > 30) Log($"PERF {phase}: {current.Summary()}");
            if (!totals.TryGetValue(phase, out var t)) totals[phase] = t = new Perf();
            t.Add(current);
            current = new Perf();
        }

        // ---------------- input helpers ----------------

        string Focused()
        {
            foreach (var doc in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                var f = doc.rootVisualElement?.panel?.focusController?.focusedElement as VisualElement;
                if (f != null) return f.name;
            }
            return "<none>";
        }

        VisualElement Find(string name)
        {
            foreach (var doc in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                var e = doc.rootVisualElement?.Q<VisualElement>(name);
                if (e != null && e.resolvedStyle.display == DisplayStyle.Flex && e.panel != null) return e;
            }
            return null;
        }

        string TitleMark()
        {
            var l = view.GetComponent<UIDocument>().rootVisualElement.Q<Label>("title-complete");
            return l != null && l.resolvedStyle.display == DisplayStyle.Flex ? l.text : "";
        }

        IEnumerator NavigateAndSubmit(string target)
        {
            string path = Focused();
            for (int i = 0; i < 10 && Focused() != target; i++)
            {
                yield return Tap(i < 4 ? GamepadButton.DpadDown : i < 7 ? GamepadButton.DpadRight : GamepadButton.DpadUp);
                path += " > " + Focused();
            }
            Log($"gamepad navigation to {target}: {path}");
            // A disabled control (e.g. REPAY at debt $0) can't take focus; never press South on whatever else is focused.
            if (Focused() != target) { Log($"gamepad: '{target}' not focusable (disabled?); not submitting"); yield break; }
            yield return Tap(GamepadButton.South);
        }

        /// <summary>Mouse click on a named element, at its centre converted from panel to Input System screen space.</summary>
        IEnumerator Click(string name)
        {
            var e = Find(name);
            if (e == null) { Check(false, $"mouse target '{name}' not found/visible"); yield break; }
            var panel = e.panel;
            var a = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            var b = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(100f, 100f));
            var c = e.worldBound.center;
            var topLeft = new Vector2((c.x - a.x) * 100f / (b.x - a.x), (c.y - a.y) * 100f / (b.y - a.y));
            var screen = new Vector2(topLeft.x, Screen.height - topLeft.y);
            yield return ClickAt(screen);
            Log($"mouse click '{name}' at screen {screen.x:F0},{screen.y:F0} (panel {c.x:F0},{c.y:F0})");
        }

        IEnumerator ClickAt(Vector2 screen)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
            for (int i = 0; i < 3; i++) yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
            for (int i = 0; i < 4; i++) yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
            yield return new WaitForSecondsRealtime(0.5f);
        }

        IEnumerator Tap(GamepadButton button)
        {
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
            for (int i = 0; i < 4; i++) yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return new WaitForSecondsRealtime(0.5f);
        }

        IEnumerator TapKey(Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            for (int i = 0; i < 4; i++) yield return null;
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return new WaitForSecondsRealtime(0.5f);
        }

        static IEnumerator WaitFor(Func<bool> condition, float timeout)
        {
            float t = 0f;
            while (!condition() && t < timeout) { t += Time.unscaledDeltaTime; yield return null; }
        }

        void OnDestroy()
        {
            if (pad != null) InputSystem.RemoveDevice(pad);
            if (kb != null) InputSystem.RemoveDevice(kb);
            if (mouse != null) InputSystem.RemoveDevice(mouse);
        }
    }
}
#endif
