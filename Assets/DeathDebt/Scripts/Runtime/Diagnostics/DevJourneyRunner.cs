#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// DEV/QA only (GDD §10.7; development builds and the Editor, never a release build). With <c>-ddSmokeFull</c> the
    /// standalone build plays the complete G4 journey unattended and logs it: Title → normal path → Run Result + finale
    /// offer → finale FAILED → Shop → second normal path → finale WON → ending → Title (Completed). Use it with
    /// <c>-ddPlaytest -ddPlaytestReset</c> so only the labeled playtest profile is touched.
    /// <para>Inputs go through the real UI / gameplay input path with virtual devices. Path 1 uses the keyboard, path 2
    /// the gamepad, and the player walks with the virtual gamepad stick at its real speed. Every input step logs PASS or
    /// FAIL; on FAIL the step is completed through the API so the rest of the journey can still be checked, and that is
    /// logged as "(API fallback)". The normal paths use QA invulnerability: hazards fly but can't decide the run.
    /// The finale is failed by real hazard hits (invulnerability off) and won with it on.</para>
    /// <para>Timing: each normal path is timed from Run Start to the Run Result. Intermissions wait <c>-ddDwell</c>
    /// seconds (default 15) as a stated decision pace.</para>
    /// </summary>
    public class DevJourneyRunner : MonoBehaviour
    {
        const string Flag = "-ddSmokeFull";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public float dwellSeconds = 15f;
        RunStateMachine run;
        MetaFlowView view;
        EndingView ending;
        PlayerHealth health;
        FirstPersonPlayerMotor player;
        ObjectiveWorld world;
        Gamepad pad;
        Keyboard kb;
        int fails;
        bool walk;
        Vector2? target;
        string moveMode = "gamepad stick";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            var args = Environment.GetCommandLineArgs();
            if (!Array.Exists(args, a => string.Equals(a, Flag, StringComparison.OrdinalIgnoreCase))) return;
            var r = new GameObject("DevJourney").AddComponent<DevJourneyRunner>();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-ddDwell", StringComparison.OrdinalIgnoreCase) && float.TryParse(args[i + 1], NumberStyles.Float, Inv, out float d))
                    r.dwellSeconds = Mathf.Max(0f, d);
        }

        static void Log(string msg) => Debug.Log("[DevJourney] " + msg);
        // UI Toolkit navigation/submit needs OS window focus (G3 finding); every check records it.
        void Check(bool ok, string what) { if (!ok) fails++; Log((ok ? "PASS " : "FAIL ") + what + $" [window focused={Application.isFocused}]"); }

        IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(2f);
            run = FindFirstObjectByType<RunStateMachine>();
            view = FindFirstObjectByType<MetaFlowView>();
            ending = FindFirstObjectByType<EndingView>();
            health = FindFirstObjectByType<PlayerHealth>();
            player = FindFirstObjectByType<FirstPersonPlayerMotor>();
            world = FindFirstObjectByType<ObjectiveWorld>();
            var host = FindFirstObjectByType<ProfileHost>();
            if (run == null || view == null || ending == null || host == null) { Log("FAIL arena systems not found"); Application.Quit(1); yield break; }
            var eco = run.EnsureEconomy();
            Log($"persistentDataPath={Application.persistentDataPath} profile='{host.Slot}' playtest={host.IsPlaytestProfile} {host.ProfilePath} load={host.LoadResult.Outcome} " +
                $"debt={eco.Debt} wallet={eco.Wallet} finalUnlocked={eco.FinalUnlocked} finaleWon={eco.FinaleWon} path='{run.path?.name}' finale='{run.FinaleLevel?.name}' dwell={dwellSeconds}s");
            Log($"app focused={Application.isFocused}");
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            pad = InputSystem.AddDevice<Gamepad>("DevJourneyPad");
            kb = InputSystem.AddDevice<Keyboard>("DevJourneyKeyboard");

            if (eco.FinaleWon)
            {
                // A relaunch after completion: only report the persisted state and the Title mark.
                Check(view.IsTitleOpen && TitleMark().Length > 0, $"relaunch after completion: Title open with mark '{TitleMark()}', finaleWon={eco.FinaleWon}, debt={eco.Debt}, wallet={eco.Wallet}");
                Quit();
                yield break;
            }

            Check(view.IsTitleOpen && Focused() == "title-start", $"Title open, focus={Focused()}");
            yield return Tap(GamepadButton.South);
            if (run.State == RunState.Ready) { Check(false, "gamepad South on START RUN"); view.StartRun(); Log("(API fallback) START RUN"); }
            else Check(true, $"gamepad South on START RUN -> {run.State}");

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                bool keyboard = attempt == 1;
                float t0 = Time.realtimeSinceStartup;
                yield return PlayPath(keyboard);
                float pathSeconds = Time.realtimeSinceStartup - t0;
                Log($"TIMING path {attempt}: Run Start -> Run Result {pathSeconds.ToString("F1", Inv)} s ({pathSeconds / 60f:0.00} min; live {run.AttemptSeconds:F1} s; dwell {dwellSeconds}s x3)");
                Check(run.State == RunState.Victory, $"path {attempt} complete: state={run.State} banked={run.Session.Stats.CashBanked} wallet={run.Economy.Wallet} debt={run.Economy.Debt}");
                Check(run.FinaleOffered, $"finale offered after path {attempt} (finalUnlocked={run.Economy.FinalUnlocked})");
                yield return WaitFor(() => run.ResultDismissable, 3f);
                yield return new WaitForSecondsRealtime(0.3f);
                Check(Focused() == "finale-later", $"offer initial focus={Focused()} (NOT YET is the safe default)");
                if (keyboard) yield return TapKey(Key.RightArrow); else yield return Tap(GamepadButton.DpadRight);
                string f = Focused();
                if (keyboard) yield return TapKey(Key.Enter); else yield return Tap(GamepadButton.South);
                bool entered = run.InFinale;
                Check(f == "finale-enter" && entered, $"{(keyboard ? "keyboard Right+Enter" : "gamepad D-pad Right+South")} on ENTER NOW (focus {f}) -> inFinale={entered}");
                if (!entered) { run.EnterFinale(); Log("(API fallback) ENTER NOW"); }
                Log($"finale entered at HP {run.FinaleEntryHealth}/{health.Max}; wallet={run.Economy.Wallet}");

                yield return WaitFor(() => run.State == RunState.Wave, 10f);
                target = Vector2.zero; // stand in the centre
                walk = true;
                health.Invulnerable = attempt == 2; // 1: real hazards decide (deliberate failure); 2: win
                float tf = Time.realtimeSinceStartup;
                yield return WaitFor(() => run.State == RunState.FinaleResult || run.State == RunState.Ending, 200f);
                walk = false;
                Log($"finale {attempt}: {run.Session.Finale} after {Time.realtimeSinceStartup - tf:F1} s; cause='{run.Session.FinaleCause}'; tx={run.Session.FinaleTransaction?.TransactionId} {run.Session.FinaleTransaction?.Status}");
                health.Invulnerable = true;

                if (attempt == 1)
                {
                    Check(run.State == RunState.FinaleResult, $"finale 1 failed by hazards -> FinaleResult (state {run.State})");
                    Check(run.Economy.FinalUnlocked && run.Economy.Wallet == run.Session.Stats.CashBanked + WalletBefore(1), $"after failure: wallet {run.Economy.Wallet} kept, finalUnlocked={run.Economy.FinalUnlocked}, finaleWon={run.Economy.FinaleWon}");
                    yield return WaitFor(() => run.ResultDismissable, 3f);
                    yield return new WaitForSecondsRealtime(0.3f);
                    string rf = Focused();
                    yield return TapKey(Key.Enter);
                    bool shop = view.IsShopOpen;
                    Check(shop, $"keyboard Enter on CONTINUE (focus {rf}) -> shop open={shop}");
                    if (!shop) { run.Retry(); Log("(API fallback) CONTINUE"); }
                    yield return new WaitForSecondsRealtime(0.6f);
                    walletBeforeRun2 = run.Economy.Wallet;
                    view.StartRun();
                    Log($"START NEXT RUN (API; shop input was covered in G3) -> {run.State}");
                }
                else
                {
                    Check(run.State == RunState.Ending && ending.IsOpen, $"finale 2 won -> Ending open={ending.IsOpen}, finaleWon={run.Economy.FinaleWon}");
                    int pages = 0;
                    while (ending.IsOpen && pages < ending.PageCount + 2)
                    {
                        yield return new WaitForSecondsRealtime(0.5f);
                        int before = ending.Page;
                        Log($"ending page {before + 1}/{ending.PageCount}: \"{ending.CurrentText.Replace('\n', ' ')}\"");
                        if (pages % 2 == 0) yield return Tap(GamepadButton.South); else yield return TapKey(Key.Enter);
                        bool advanced = !ending.IsOpen || ending.Page == before + 1;
                        Check(advanced, $"{(pages % 2 == 0 ? "gamepad South" : "keyboard Enter")} advances the ending (page {before + 1} -> {(ending.IsOpen ? (ending.Page + 1).ToString(Inv) : "closed")})");
                        if (!advanced) { ending.Advance(); Log("(API fallback) advance"); }
                        pages++;
                    }
                    yield return new WaitForSecondsRealtime(0.5f);
                    Check(view.IsTitleOpen && TitleMark().Length > 0, $"after the ending: Title open={view.IsTitleOpen} mark='{TitleMark()}'");
                }
            }
            var p = run.Profile.Snapshot();
            Log($"final profile: debt={p.debt} wallet={p.wallet} finalUnlocked={p.finalUnlocked} finaleWon={p.finaleWon} txids={p.appliedTransactionIds.Count}");
            Quit();
        }

        long walletBeforeRun2;
        long WalletBefore(int attempt) => attempt == 1 ? walletAtStart : walletBeforeRun2;
        long walletAtStart;

        void Quit()
        {
            Log(fails == 0 ? "RESULT PASS (no failed checks)" : $"RESULT FAIL ({fails} failed checks)");
            if (pad != null) InputSystem.RemoveDevice(pad);
            if (kb != null) InputSystem.RemoveDevice(kb);
#if UNITY_EDITOR
            Destroy(gameObject);
#else
            Application.Quit(fails == 0 ? 0 : 1);
#endif
        }

        /// <summary>Plays the normal path: walks to items / zones, saves at every intermission after the dwell.</summary>
        IEnumerator PlayPath(bool keyboard)
        {
            if (walletAtStart == 0) walletAtStart = run.Economy.Wallet;
            health.Invulnerable = true;
            int lastIntermission = -1;
            while (run.State != RunState.Victory && run.State != RunState.Defeat)
            {
                if (run.State == RunState.Wave) { target = PickTarget(); walk = true; }
                else walk = false;
                if (run.State == RunState.Intermission && run.MinigameIndex != lastIntermission)
                {
                    lastIntermission = run.MinigameIndex;
                    walk = false;
                    Log($"minigame {run.MinigameIndex + 1} resolved: success={run.Session.LastResolution?.Success} payout={run.Session.LastResolution?.Payout} carried={run.Session.CarriedCash} debt={run.Economy.Debt} live {run.AttemptSeconds:F1} s");
                    yield return new WaitForSecondsRealtime(dwellSeconds);
                    yield return Intermission(keyboard);
                    continue;
                }
                yield return null;
            }
            walk = false;
            Log($"minigame {run.MinigameIndex + 1} resolved: success={run.Session.LastResolution?.Success} -> {run.State}");
        }

        IEnumerator Intermission(bool keyboard)
        {
            int index = run.MinigameIndex;
            if (keyboard)
            {
                yield return TapKey(Key.Digit5);
                Check(run.Session.Choice == PrimaryChoice.Save, $"keyboard [5] SAVE in intermission {index + 1}");
            }
            else
            {
                string path = Focused();
                for (int i = 0; i < 6 && Focused() != "save-button"; i++)
                {
                    yield return Tap(i < 3 ? GamepadButton.DpadDown : GamepadButton.DpadRight);
                    path += " > " + Focused();
                }
                yield return Tap(GamepadButton.South);
                Check(run.Session.Choice == PrimaryChoice.Save, $"gamepad D-pad to SAVE + South in intermission {index + 1} (focus {path})");
            }
            if (run.Session.Choice == PrimaryChoice.None) { run.SaveCash(); Log("(API fallback) SAVE"); }
            yield return new WaitForSecondsRealtime(0.4f);
            string cf = Focused();
            if (keyboard) yield return TapKey(Key.Enter); else yield return Tap(GamepadButton.South);
            bool moved = run.State != RunState.Intermission;
            Check(moved, $"{(keyboard ? "keyboard Enter" : "gamepad South")} CONTINUE from intermission {index + 1} (focus {cf}) -> {run.State}");
            if (!moved) { run.ContinueRun(); Log("(API fallback) CONTINUE"); }
        }

        Vector2? PickTarget()
        {
            var o = run.Objective;
            if (o == null) return null;
            var type = o.Progress.Type;
            if (type == ObjectiveType.Combination)
                foreach (var c in o.Progress.Children)
                    if (c.Status == ObjectiveStatus.Running) { type = c.Type; break; }
            var here = new Vector2(player.transform.position.x, player.transform.position.z);
            if (type == ObjectiveType.Collection && world.TryGetNearestItem(here, out var item)) return item;
            if (world.TryGetFirstZone(out var zone)) return zone;
            return here;
        }

        // ---------------- walking (virtual gamepad stick; direct move if the stick has no effect) ----------------

        Vector3 lastPos;
        float stuckFor;

        void Update()
        {
            if (player == null) return;
            Vector2 stick = Vector2.zero;
            if (walk && target.HasValue && run.State == RunState.Wave)
            {
                var pos = player.transform.position;
                var to = new Vector3(target.Value.x - pos.x, 0f, target.Value.y - pos.z);
                if (to.magnitude > 0.4f)
                {
                    var local = Quaternion.Inverse(player.transform.rotation) * to.normalized;
                    stick = new Vector2(local.x, local.z);
                    if (moveMode == "direct")
                        player.GetComponent<CharacterController>().Move(to.normalized * player.EffectiveMoveSpeed * Time.deltaTime);
                    else
                    {
                        stuckFor = (pos - lastPos).sqrMagnitude < 1e-6f ? stuckFor + Time.deltaTime : 0f;
                        if (stuckFor > 1.5f) { moveMode = "direct"; Log("gamepad stick did not move the player (no OS focus?); walking with direct moves at the player's speed"); }
                    }
                }
                lastPos = pos;
            }
            // Only while walking (or to release the stick): button taps in menus share this virtual pad.
            if (pad != null && moveMode != "direct" && (stick != Vector2.zero || lastStick != Vector2.zero))
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = stick });
            lastStick = stick;
        }

        Vector2 lastStick;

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

        string TitleMark()
        {
            var l = view.GetComponent<UIDocument>().rootVisualElement.Q<Label>("title-complete");
            return l != null && l.resolvedStyle.display == DisplayStyle.Flex ? l.text : "";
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

        /// <summary>Editor helper (MCP / menu): starts the journey in the current Play Mode session.</summary>
        public static DevJourneyRunner StartInPlayMode(float dwell)
        {
            var r = new GameObject("DevJourney").AddComponent<DevJourneyRunner>();
            r.dwellSeconds = dwell;
            return r;
        }
    }
}
#endif
