using System;
using System.Collections.Generic;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt
{
    /// <summary>
    /// Unity adapter for the optional per-minigame Contract. It owns one Core <see cref="MinigameContractTracker"/> per
    /// minigame, the Contract-owned motor modifier, the Intro confirm/decline input, and the frozen result.
    /// <see cref="RunStateMachine"/> calls it at fixed lifecycle points (intro, live, resolve, defeat, restart, path exit);
    /// it never changes whether the base minigame succeeds or fails.
    /// </summary>
    public class MinigameContractHost : MonoBehaviour
    {
        public PlayerHealth health;
        public FirstPersonPlayerMotor player;
        public InputRouter input;

        [Tooltip("TEMP provisional rotation, not HCD-approved: Contract id offered in minigame 1, 2, 3, ... of the path. Blank or an unloaded/unsupported id = no offer. Index beyond the list = no offer.")]
        public string[] offeredIdsByMinigame = { "CC-01", "CC-02", "CC-04", "CC-05" };
        [Tooltip("Master switch. Off = no Contract is ever offered (ordinary play).")]
        public bool offersEnabled = true;
        [Tooltip("TEMP: extra Intro seconds added when a Contract is offered, so the player can read and decide.")]
        [Min(0f)] public float extraIntroSeconds = 4f;
        [Tooltip("TNC-INTEG-003 F04 (VS24-17, H16) TEMP opt-in, not HCD-approved as a default. OFF (default) = approved behaviour: an undecided offer lapses as declined when the Intro countdown ends. ON = the Intro countdown and the player hold while the offer is undecided (indefinitely), decisions are edge-triggered and consumed, crouch/slide are suppressed, and extraIntroSeconds is not added.")]
        public bool waitForDecision = false;
        [Tooltip("TEMP provisional (minimum 0.35 s): with waitForDecision ON, decision presses are ignored this long after the offer opens or input returns (pause / narrative beat), and the Intro stays held this long after a decision and until the deciding key/button is released.")]
        [Min(0.35f)] public float decisionArmSeconds = 0.35f;

        MinigameContractTracker tracker;
        InputAction confirmAction, declineAction;
        // waitForDecision only: timing / consumption rules, the control that decided (watched until released), and the
        // control being processed by Update (null for direct API calls).
        ContractOfferGate offerGate;
        InputAction decidingAction, pendingDecider;
        Dictionary<string, LoadedContract> catalog;
        ContractLoadReport report;

        /// <summary>CC-05: the planned (scaled copy of the) objective for this minigame, or null.</summary>
        public ContractTimeScale TimePlan { get; private set; }

        /// <summary>The Contract offered/confirmed this minigame, or null.</summary>
        public LoadedContract Current { get; private set; }
        public MinigameContractResult LastResult { get; private set; }
        public ContractPhase Phase => tracker != null ? tracker.Phase : ContractPhase.None;
        public int Count => tracker != null ? tracker.Count : 0;
        public ContractOutcome CurrentOutcome => tracker != null ? tracker.CurrentOutcome : ContractOutcome.NotOffered;
        public decimal Multiplier => Current != null ? (MultiplierFilter != null ? MultiplierFilter(Current.Definition.RewardMultiplier) : Current.Definition.RewardMultiplier) : 1m;
        /// <summary>TNC-A7 (opt-in, null in production): adjusts the Contract's total multiplier (a Contract Boost card raises the bonus part).
        /// The offer text and the payout both use <see cref="Multiplier"/>, so what is shown is what is paid.</summary>
        public static Func<decimal, decimal> MultiplierFilter;
        /// <summary>TNC-A7 (opt-in, false in production): once the offer is decided, the large intro-panel Contract text collapses (the
        /// decision and progress are shown in the compact notification area instead).</summary>
        public static bool CompactAfterDecision;
        public bool ModifierActive => player != null && player.contractModifier.Active;
        public ContractLoadReport LoadReport => report;
        /// <summary>Raised whenever the offer, confirmation, count or result changes (HUD refresh).</summary>
        public event Action Changed;

        void Awake() => EnsureCatalog();

        /// <summary>Loads and validates the records once. Rejections are logged; an empty catalog simply means no offers.</summary>
        public void EnsureCatalog()
        {
            if (catalog != null) return;
            SetCatalog(MinigameContractCatalog.LoadFromResources());
        }

        /// <summary>Replaces the catalog (tests / alternate data). Rejected records are logged and never activated.</summary>
        public void SetCatalog(ContractLoadReport r)
        {
            report = r;
            catalog = new Dictionary<string, LoadedContract>();
            foreach (var c in r.Loaded)
            {
                catalog[c.Definition.Id] = c;
                Debug.Log($"[Contracts] record {c.Definition.Id} '{c.Title}' sha256={c.Sha256}"); // compare with Tools/ContractPipeline/output/generated
            }
            foreach (var why in r.Rejected) Debug.LogWarning("[Contracts] Rejected record — " + why);
            Debug.Log($"[Contracts] Loaded {r.Loaded.Count} record(s), rejected {r.Rejected.Count}.");
        }

        void OnEnable()
        {
            if (health != null) health.HitResolved += OnHitResolved;
            confirmAction = new InputAction("ContractConfirm", InputActionType.Button);
            confirmAction.AddBinding("<Keyboard>/f");
            confirmAction.AddBinding("<Gamepad>/buttonNorth");
            declineAction = new InputAction("ContractDecline", InputActionType.Button);
            declineAction.AddBinding("<Keyboard>/g");
            declineAction.AddBinding("<Gamepad>/buttonEast");
        }

        void OnDisable()
        {
            if (health != null) health.HitResolved -= OnHitResolved;
            confirmAction?.Dispose(); declineAction?.Dispose();
            confirmAction = declineAction = null;
            Cancel(ContractModifierExit.Cancellation);
        }

        void Update()
        {
            if (waitForDecision) { UpdateWaitingOffer(); return; }
            if (Phase != ContractPhase.Offered || input == null || input.CurrentMode != InputRouter.Mode.Gameplay) return;
            if (confirmAction.WasPressedThisFrame()) Confirm();
            else if (declineAction.WasPressedThisFrame()) Decline();
        }

        // ---------------- waitForDecision (TNC-INTEG-003 F04) ----------------

        ContractOfferGate Gate => offerGate ?? (offerGate = new ContractOfferGate(decisionArmSeconds));

        static double Now => Time.unscaledTimeAsDouble;

        /// <summary>
        /// Edge-triggered Accept/Decline while the offer waits. A press counts only once the gate is armed (not in the first
        /// <see cref="decisionArmSeconds"/> after the offer opened or input came back from pause / a narrative beat). After a
        /// decision the deciding action stays enabled only so its release can be observed; it can't decide again (the tracker
        /// is no longer Offered and the gate is closed).
        /// </summary>
        void UpdateWaitingOffer()
        {
            double now = Now;
            if (Phase != ContractPhase.Offered)
            {
                if (decidingAction != null && !decidingAction.IsPressed()) { confirmAction?.Disable(); declineAction?.Disable(); decidingAction = null; }
                return;
            }
            if (!Gate.IsOpen && Gate.Decision == ContractDecision.None) Gate.Open(now); // flag turned on mid-offer
            if (input == null || input.CurrentMode != InputRouter.Mode.Gameplay || confirmAction == null || declineAction == null)
            {
                Gate.InputUnavailable(now);
                return;
            }
            if (!Gate.CanDecideFromInput(now)) return;
            if (confirmAction.WasPressedThisFrame()) { pendingDecider = confirmAction; Confirm(); }
            else if (declineAction.WasPressedThisFrame()) { pendingDecider = declineAction; Decline(); }
            pendingDecider = null;
        }

        /// <summary>
        /// waitForDecision ON only: true while the run's Intro must hold (countdown stopped, player input off, so no crouch /
        /// slide / look-steer): the offer is undecided, or a decision is younger than the arm delay, or the deciding control
        /// is still held. Always false when the flag is OFF or nothing is offered. Called once per Intro frame by the run.
        /// </summary>
        public bool HoldsIntro(double nowUnscaled)
        {
            if (!waitForDecision || offerGate == null) return false;
            if (Phase == ContractPhase.Offered && !offerGate.IsOpen && offerGate.Decision == ContractDecision.None) offerGate.Open(nowUnscaled);
            bool held = decidingAction != null && decidingAction.enabled && decidingAction.IsPressed();
            return offerGate.HoldsIntro(nowUnscaled, held);
        }

        /// <summary>An offer is on screen and undecided (both modes).</summary>
        public bool OfferAwaitingDecision => Phase == ContractPhase.Offered;

        /// <summary>The choice that closed this minigame's offer while waitForDecision is ON (None otherwise).</summary>
        public ContractDecision LastDecision => offerGate != null ? offerGate.Decision : ContractDecision.None;

        /// <summary>Tracker wording state derived from the single source of truth (the Core tracker). Hidden when no Contract.</summary>
        public ContractTrackerState TrackerState => Current == null ? ContractTrackerState.Hidden
            : ContractTrackerRules.StateOf(Phase, CurrentOutcome, Current.Definition.Metric, Count, Current.Definition.Target);

        void ResetOfferGate()
        {
            offerGate?.Clear();
            decidingAction = pendingDecider = null;
        }

        // ---------------- lifecycle (called by RunStateMachine) ----------------

        /// <summary>Extra Intro time for the offer of this minigame (0 when nothing will be offered).</summary>
        public float ExtraIntroSecondsFor(int minigameIndex, bool isFinale, string objectiveType, ObjectiveSpec spec = null)
        {
            EnsureCatalog();
            if (!offersEnabled || isFinale) return 0f;
            var c = Pick(minigameIndex);
            if (c == null) return 0f;
            if (c.HasModifier && player == null) return 0f;
            if (c.HasTimeScale && !ContractTimeScaler.Plan(spec, c.TimeFactor).Eligible) return 0f;
            // Same eligibility test OnIntro applies (excluded objective types), so time is added only when an offer will appear.
            // waitForDecision: the hold replaces the reading time, so no extra countdown is added (TEMP, TNC-INTEG-003 F04).
            return new MinigameContractTracker(c.Definition).Offer(objectiveType, false) ? (waitForDecision ? 0f : extraIntroSeconds) : 0f;
        }

        LoadedContract Pick(int index)
        {
            if (offeredIdsByMinigame == null || index < 0 || index >= offeredIdsByMinigame.Length) return null;
            string id = offeredIdsByMinigame[index];
            return !string.IsNullOrEmpty(id) && catalog.TryGetValue(id, out var c) ? c : null;
        }

        /// <summary>A minigame (or the Finale) enters Intro: clear everything from before, then offer if eligible.</summary>
        public void OnIntro(int minigameIndex, string objectiveType, bool isFinale, ObjectiveSpec spec = null)
        {
            EnsureCatalog();
            Cancel(ContractModifierExit.Cancellation);
            LastResult = null;
            var c = offersEnabled ? Pick(minigameIndex) : null;
            if (c == null) { Changed?.Invoke(); return; }
            if (c.HasModifier && player == null)
            {
                Debug.LogError($"[Contracts] {c.Definition.Id} needs the player motor reference on MinigameContractHost; not offered.");
                Changed?.Invoke();
                return;
            }
            var t = new MinigameContractTracker(c.Definition);
            if (!t.Offer(objectiveType, isFinale)) { Changed?.Invoke(); return; } // Finale / excluded objective type: no offer
            if (c.HasTimeScale)
            {
                var plan = ContractTimeScaler.Plan(spec, c.TimeFactor);
                if (!plan.Eligible)
                {
                    Debug.Log($"[Contracts] {c.Definition.Id} not offered for this minigame: {plan.Reason}.");
                    Changed?.Invoke();
                    return;
                }
                TimePlan = plan;
            }
            tracker = t;
            Current = c;
            if (waitForDecision) { offerGate = new ContractOfferGate(decisionArmSeconds); offerGate.Open(Now); }
            confirmAction?.Enable(); declineAction?.Enable();
            Changed?.Invoke();
        }

        /// <summary>
        /// CC-05: the scaled copy of the objective to play this minigame with, valid only for a confirmed Contract. Called once by
        /// the run when Live begins, before the objective starts. Null for every other case (the authored objective is used).
        /// </summary>
        public ObjectiveSpec ScaledObjectiveForLive()
        {
            return tracker != null && tracker.Phase == ContractPhase.Confirmed && TimePlan != null && TimePlan.Eligible ? TimePlan.Spec : null;
        }

        public bool Confirm()
        {
            if (tracker == null || !tracker.Confirm()) return false;
            if (Current.HasModifier) player.contractModifier.Activate(Current.MoveSpeedFactor, Current.JumpHeightFactor);
            CloseDecisionInput(ContractDecision.Accepted);
            Changed?.Invoke();
            return true;
        }

        public bool Decline()
        {
            if (tracker == null || !tracker.Decline()) return false;
            CloseDecisionInput(ContractDecision.Declined);
            Changed?.Invoke();
            return true;
        }

        // OFF: disable both actions at once (approved behaviour). ON: record the decision in the gate and keep the deciding
        // action enabled until it is released, so the press is consumed (watched by HoldsIntro / UpdateWaitingOffer).
        void CloseDecisionInput(ContractDecision decision)
        {
            if (!waitForDecision)
            {
                confirmAction?.Disable(); declineAction?.Disable();
                return;
            }
            Gate.Decide(decision, Now);
            decidingAction = pendingDecider;
            if (decidingAction != confirmAction) confirmAction?.Disable();
            if (decidingAction != declineAction) declineAction?.Disable();
        }

        /// <summary>Intro → Live. An undecided offer lapses as declined; a confirmed one starts counting.
        /// With waitForDecision ON the run never reaches Live while the offer is undecided (the Intro holds); if Live is forced
        /// anyway (tools/tests), the offer still lapses as declined: no timed dismissal ever counts as consent.</summary>
        public void OnLive()
        {
            if (tracker == null) return;
            if (tracker.Phase == ContractPhase.Offered) Decline();
            if (waitForDecision) { confirmAction?.Disable(); declineAction?.Disable(); ResetOfferGate(); }
            tracker.BeginLive();
            Changed?.Invoke();
        }

        void OnHitResolved(HitResult r, HitSource source)
        {
            if (tracker == null || tracker.Phase != ContractPhase.Live) return;
            int before = tracker.Count;
            tracker.OnHitResult(r, source);
            if (tracker.Count != before) Changed?.Invoke();
        }

        /// <summary>
        /// The base objective just concluded: freeze the Contract result (evidence is closed before any penalty or
        /// transition), remove the Contract-owned modifier and return the result, or null when no Contract applies.
        /// Idempotent: the Core tracker returns the cached result on repeats.
        /// </summary>
        public MinigameContractResult Freeze(bool baseObjectiveSucceeded)
        {
            if (tracker == null) return null;
            LastResult = tracker.Freeze(baseObjectiveSucceeded);
            RemoveModifier(ContractModifierExit.Resolution);
            Changed?.Invoke();
            return LastResult;
        }

        /// <summary>Defeat, restart, path exit or cancellation: no result is produced; the modifier is always removed.</summary>
        public void Cancel(ContractModifierExit reason)
        {
            RemoveModifier(reason);
            confirmAction?.Disable(); declineAction?.Disable();
            ResetOfferGate();
            TimePlan = null;
            if (tracker != null) { tracker.Reset(); tracker = null; Current = null; Changed?.Invoke(); }
        }

        void RemoveModifier(ContractModifierExit reason)
        {
            if (player != null) player.contractModifier.Deactivate(reason);
        }

        // ---------------- HUD text ----------------

        public string OfferText(Func<long, string> money, long baseGross)
        {
            if (Current == null || Phase == ContractPhase.None) return "";
            if (CompactAfterDecision && (Phase == ContractPhase.Confirmed || Phase == ContractPhase.Declined)) return "";
            string pay = $"Pays {money(MinigameContractReward.Total(baseGross, ContractOutcome.Earned, Multiplier))} (x{Multiplier:0.##} total)"; // same formula the payout uses
            switch (Phase)
            {
                case ContractPhase.Offered:
                    // A Contract with no separate objective (CC-04, CC-05) is lost by losing the minigame, so its record's own win/lose reward line is shown;
                    // CC-01/02 keep the generated pay line alone (their miss only forfeits the bonus).
                    string rule = Current.Definition.Metric == ContractMetric.None && !string.IsNullOrWhiteSpace(Current.RewardText) ? "\n" + Current.RewardText : "";
                    // waitForDecision: TEMP copy (not HCD-approved) telling the player nothing starts until they choose.
                    string wait = waitForDecision ? "\nNo timer: the minigame starts after you choose." : "";
                    return $"CONTRACT — {Current.Title}\n{Current.Instruction}{ClockLine()}\n{pay}{rule}\n[F / Y] ACCEPT   [G / B] DECLINE{wait}";
                case ContractPhase.Confirmed:
                    return $"CONTRACT ACCEPTED — {Current.Title}\n{pay}" + ModifierLine() + ClockLine();
                case ContractPhase.Declined:
                    return "Contract declined — normal payout";
                default: return "";
            }
        }

        string ClockLine() => TimePlan != null ? $"\nGame Clock {TimePlan.OriginalClock:0.#} s -> {TimePlan.ScaledClock:0.#} s" : "";

        string ModifierLine() => Current != null && Current.HasModifier
            ? $"\nActive: speed x{Current.MoveSpeedFactor:0.##}, jump height x{Current.JumpHeightFactor:0.##}" : "";

        /// <summary>
        /// Live status for the objective panel: the goal and the progress in one line (empty when no accepted Contract is running).
        /// Counts that can no longer win show BONUS LOST; the minigame itself continues normally.
        /// </summary>
        public string LiveText()
        {
            if (Current == null || Phase != ContractPhase.Live) return "";
            var d = Current.Definition;
            string head = $"CONTRACT · {Current.Title}: ";
            switch (d.Metric)
            {
                case ContractMetric.HealthLossEvents:
                    return Count == 0
                        ? head + "take no damage — clean so far"
                        : head + $"BONUS LOST — you took damage {Count}x (goal: none)";
                case ContractMetric.HitInstances:
                    if (Count > d.Target) return head + $"BONUS LOST — {Count} hits (goal: exactly {d.Target})";
                    return head + $"take exactly {d.Target} hits — {Count} / {d.Target}" + (Count == d.Target ? " (no more!)" : "");
                default:
                    if (TimePlan != null) return head + $"finish within the shortened Game Clock ({TimePlan.OriginalClock:0.#} s -> {TimePlan.ScaledClock:0.#} s)";
                    return head + $"finish the minigame at speed x{Current.MoveSpeedFactor:0.##}, jump height x{Current.JumpHeightFactor:0.##}";
            }
        }
    }
}
