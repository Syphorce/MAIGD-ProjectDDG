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

        MinigameContractTracker tracker;
        InputAction confirmAction, declineAction;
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
        public decimal Multiplier => Current != null ? Current.Definition.RewardMultiplier : 1m;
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
            if (Phase != ContractPhase.Offered || input == null || input.CurrentMode != InputRouter.Mode.Gameplay) return;
            if (confirmAction.WasPressedThisFrame()) Confirm();
            else if (declineAction.WasPressedThisFrame()) Decline();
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
            return new MinigameContractTracker(c.Definition).Offer(objectiveType, false) ? extraIntroSeconds : 0f;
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
            confirmAction?.Disable(); declineAction?.Disable();
            Changed?.Invoke();
            return true;
        }

        public bool Decline()
        {
            if (tracker == null || !tracker.Decline()) return false;
            confirmAction?.Disable(); declineAction?.Disable();
            Changed?.Invoke();
            return true;
        }

        /// <summary>Intro → Live. An undecided offer lapses as declined; a confirmed one starts counting.</summary>
        public void OnLive()
        {
            if (tracker == null) return;
            if (tracker.Phase == ContractPhase.Offered) Decline();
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
            string pay = $"Pays {money(MinigameContractReward.Total(baseGross, ContractOutcome.Earned, Current.Definition.RewardMultiplier))} (x{Current.Definition.RewardMultiplier:0.#} total)"; // same formula the payout uses
            switch (Phase)
            {
                case ContractPhase.Offered:
                    // A Contract with no separate objective (CC-04, CC-05) is lost by losing the minigame, so its record's own win/lose reward line is shown;
                    // CC-01/02 keep the generated pay line alone (their miss only forfeits the bonus).
                    string rule = Current.Definition.Metric == ContractMetric.None && !string.IsNullOrWhiteSpace(Current.RewardText) ? "\n" + Current.RewardText : "";
                    return $"CONTRACT — {Current.Title}\n{Current.Instruction}{ClockLine()}\n{pay}{rule}\n[F / Y] ACCEPT   [G / B] DECLINE";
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
