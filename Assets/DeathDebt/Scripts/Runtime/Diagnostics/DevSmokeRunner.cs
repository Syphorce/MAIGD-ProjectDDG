#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// DEV/QA only (GDD §10.7; development builds and the Editor, never a release build): with the command-line flag
    /// <c>-ddSmoke</c> the standalone smoke test runs unattended. It logs the loaded profile, presses START RUN on the Title,
    /// logs the run entering the arena (intro → live), then quits. Use it with <c>-ddProfile &lt;disposable slot&gt;</c> so a
    /// player's profile is never touched; launching twice shows the profile surviving a relaunch.
    /// </summary>
    public class DevSmokeRunner : MonoBehaviour
    {
        const string Flag = "-ddSmoke";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            if (Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, Flag, StringComparison.OrdinalIgnoreCase)))
                new GameObject("DevSmoke").AddComponent<DevSmokeRunner>();
        }

        IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(2f);
            var view = FindFirstObjectByType<MetaFlowView>();
            var run = FindFirstObjectByType<RunStateMachine>();
            var host = FindFirstObjectByType<ProfileHost>();
            if (view == null || run == null || host == null) { Debug.LogError("[DevSmoke] FAIL: arena systems not found"); Application.Quit(1); yield break; }
            var eco = run.EnsureEconomy();
            var p = run.Profile.Snapshot();
            Debug.Log($"[DevSmoke] persistentDataPath={Application.persistentDataPath} profile='{host.Slot}' {host.ProfilePath} load={host.LoadResult.Outcome} " +
                      $"debt={eco.Debt} wallet={eco.Wallet} tiers={p.movementSpeedTier}/{p.maxHealthTier}/{p.luckTier} contracts={p.ownedContracts.Count} txids={p.appliedTransactionIds.Count}");
            Debug.Log($"[DevSmoke] title open={view.IsTitleOpen} inputMode={run.input.CurrentMode} focus={Focused(view)}");

            // Menu navigation through the real UI input path (UI Toolkit + Input System UI actions), with virtual devices.
            // An unattended launch may not get the OS foreground. UI Toolkit navigation needs window focus even with
            // IgnoreFocus (G3 smoke evidence), so the navigation check is only meaningful when "app focused=True".
            Debug.Log($"[DevSmoke] app focused={Application.isFocused} backgroundBehavior={InputSystem.settings.backgroundBehavior}");
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            var pad = InputSystem.AddDevice<Gamepad>("DevSmokePad");
            var kb = InputSystem.AddDevice<Keyboard>("DevSmokeKeyboard");
            yield return Tap(pad, GamepadButton.DpadDown);
            string afterPadDown = Focused(view);
            yield return Tap(pad, GamepadButton.DpadUp);
            string afterPadUp = Focused(view);
            yield return TapKey(kb, Key.DownArrow);
            string afterKeyDown = Focused(view);
            yield return TapKey(kb, Key.UpArrow);
            string afterKeyUp = Focused(view);
            bool navOk = afterPadDown == "title-shop" && afterPadUp == "title-start" && afterKeyDown == "title-shop" && afterKeyUp == "title-start";
            Debug.Log($"[DevSmoke] {(navOk ? "PASS" : "FAIL")} menu navigation: gamepad D-pad down->{afterPadDown}, up->{afterPadUp}; keyboard Down->{afterKeyDown}, Up->{afterKeyUp}");
            yield return Tap(pad, GamepadButton.South); // START RUN with gamepad South/A
            bool padStart = run.State != RunState.Ready;
            Debug.Log($"[DevSmoke] {(padStart ? "PASS" : "FAIL")} gamepad South on START RUN -> state={run.State}");
            if (!padStart) view.StartRun();
            InputSystem.RemoveDevice(pad);
            InputSystem.RemoveDevice(kb);
            Debug.Log($"[DevSmoke] START RUN -> state={run.State} title open={view.IsTitleOpen} inputMode={run.input.CurrentMode}");
            float t = 0f;
            while (run.State != RunState.Wave && t < 15f) { t += Time.unscaledDeltaTime; yield return null; }
            var health = FindFirstObjectByType<PlayerHealth>();
            Debug.Log($"[DevSmoke] state={run.State} minigame={run.MinigameIndex + 1}/{run.MinigameCount} '{run.CurrentMinigame?.displayName}' HP {health.Current}/{health.Max} carried={run.Session?.CarriedCash}");
            yield return new WaitForSecondsRealtime(3f);
            bool ok = run.State == RunState.Wave || run.State == RunState.Resolve || run.IsShowingResults;
            Debug.Log(ok ? "[DevSmoke] PASS: launched, loaded the profile, started a run and entered live arena play"
                         : $"[DevSmoke] FAIL: run did not go live (state {run.State})");
            // Play the first minigame out (QA invulnerability) so a payout + automatic deduction is committed to the
            // profile; the next launch must show it.
            health.Invulnerable = true;
            t = 0f;
            while (ok && run.State == RunState.Wave && t < 90f) { t += Time.unscaledDeltaTime; yield return null; }
            yield return new WaitForSecondsRealtime(0.5f);
            var after = run.Profile.Snapshot();
            Debug.Log($"[DevSmoke] after minigame 1: state={run.State} debt={after.debt} wallet={after.wallet} carried={run.Session?.CarriedCash} txids={after.appliedTransactionIds.Count} unsaved={run.Session?.HasPendingCommit}");
            Application.Quit(ok ? 0 : 1);
        }

        static string Focused(MetaFlowView view)
        {
            var f = view.GetComponent<UIDocument>().rootVisualElement.panel?.focusController?.focusedElement as VisualElement;
            return f != null ? f.name : "<none>";
        }

        static IEnumerator Tap(Gamepad pad, GamepadButton button)
        {
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
            for (int i = 0; i < 4; i++) yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return new WaitForSecondsRealtime(0.5f); // past the 0.35 s arm window and any navigation repeat
        }

        static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            for (int i = 0; i < 4; i++) yield return null;
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }
}
#endif
