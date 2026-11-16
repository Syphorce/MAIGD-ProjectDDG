namespace DeathDebt.Core.MinigameContracts
{
    /// <summary>What the small Contract tracker says (TNC-INTEG-003 F04 / VS24-10, VS24-11).</summary>
    public enum ContractTrackerState { Hidden, Active, OnTarget, Failed, Earned }

    /// <summary>Transitions that briefly expand the tracker with one explanatory line.</summary>
    public enum ContractTrackerEvent { None, Accepted, OnTarget, Failed, Completed }

    /// <summary>
    /// Pure mapping from the authoritative Contract state (the Core <see cref="MinigameContractTracker"/> as exposed by the
    /// runtime host) to tracker wording. Rules:
    /// <list type="bullet">
    /// <item>Live, count equals the target before the base objective resolves: ON TARGET, never EARNED.</item>
    /// <item>Live, count past the target (counts only rise, so it can never come back): FAILED (bonus forfeited; the
    /// minigame itself continues).</item>
    /// <item>EARNED only after resolution (phase Frozen with outcome Earned, which already requires base success).</item>
    /// <item>Offered / Confirmed / Declined / None: hidden (the Intro panel owns the offer).</item>
    /// </list>
    /// Wording is TEMP provisional copy (not HCD-approved).
    /// </summary>
    public static class ContractTrackerRules
    {
        public static ContractTrackerState StateOf(ContractPhase phase, ContractOutcome outcome, ContractMetric metric, int count, int target)
        {
            switch (phase)
            {
                case ContractPhase.Live:
                    if (metric == ContractMetric.None) return ContractTrackerState.Active; // CC-04 / CC-05: decided by the base objective alone
                    if (count > target) return ContractTrackerState.Failed;
                    return count == target ? ContractTrackerState.OnTarget : ContractTrackerState.Active;
                case ContractPhase.Frozen:
                    if (outcome == ContractOutcome.Earned) return ContractTrackerState.Earned;
                    if (outcome == ContractOutcome.Forfeited) return ContractTrackerState.Failed;
                    return ContractTrackerState.Hidden; // declined / never live: nothing to track
                default:
                    return ContractTrackerState.Hidden;
            }
        }

        /// <summary>The one-word state label (TEMP copy).</summary>
        public static string Wording(ContractTrackerState s)
        {
            switch (s)
            {
                case ContractTrackerState.Active: return "ACTIVE";
                case ContractTrackerState.OnTarget: return "ON TARGET";
                case ContractTrackerState.Failed: return "FAILED";
                case ContractTrackerState.Earned: return "EARNED";
                default: return "";
            }
        }

        /// <summary>Compact progress line from the authoritative count (TEMP copy).</summary>
        public static string ProgressText(ContractTrackerState s, ContractMetric metric, int count, int target)
        {
            string p;
            switch (metric)
            {
                case ContractMetric.HealthLossEvents:
                    p = count == 0 ? "no damage taken" : $"damage taken {count}x (goal: none)";
                    break;
                case ContractMetric.HitInstances:
                    p = $"{count} / {target} hits (exactly {target})";
                    break;
                default:
                    p = "win the minigame";
                    break;
            }
            return s == ContractTrackerState.Failed ? "bonus forfeited · " + p : p;
        }

        /// <summary>The expansion line shown for a short time after an event (TEMP copy).</summary>
        public static string DetailFor(ContractTrackerEvent e)
        {
            switch (e)
            {
                case ContractTrackerEvent.Accepted: return "Contract accepted. Bonus pays only if you also win the minigame.";
                case ContractTrackerEvent.OnTarget: return "On target. Keep it until the minigame ends: not earned yet.";
                case ContractTrackerEvent.Failed: return "Bonus forfeited. The minigame continues; normal payout if you win.";
                case ContractTrackerEvent.Completed: return "Bonus earned. Paid once, with this minigame's payout.";
                default: return "";
            }
        }
    }

    /// <summary>
    /// Presentation memory for the tracker: detects state transitions frame to frame (it reads the host every frame, so no
    /// event subscription is needed) and keeps a short expansion window after Accepted / OnTarget / Failed / Completed.
    /// Holds no Contract truth of its own: going Hidden (cancel, restart, next Intro) clears everything, so no stale
    /// progress or expansion survives into the next minigame.
    /// </summary>
    public sealed class ContractTrackerModel
    {
        /// <summary>TEMP provisional expansion time (order: about 2.5 s).</summary>
        public const double DefaultExpandSeconds = 2.5;

        double expandedUntil = double.NegativeInfinity;

        public ContractTrackerModel(double expandSeconds = DefaultExpandSeconds)
        {
            ExpandSeconds = double.IsNaN(expandSeconds) || expandSeconds < 0 ? DefaultExpandSeconds : expandSeconds;
        }

        public double ExpandSeconds { get; }
        public ContractTrackerState State { get; private set; } = ContractTrackerState.Hidden;
        /// <summary>The latest expanding event (None after Hidden/Reset).</summary>
        public ContractTrackerEvent LastEvent { get; private set; } = ContractTrackerEvent.None;

        /// <summary>Feed the current state; returns the event raised by this transition (None when unchanged).</summary>
        public ContractTrackerEvent Observe(ContractTrackerState next, double now)
        {
            var prev = State;
            if (next == prev) return ContractTrackerEvent.None;
            State = next;
            if (next == ContractTrackerState.Hidden) { LastEvent = ContractTrackerEvent.None; expandedUntil = double.NegativeInfinity; return ContractTrackerEvent.None; }

            ContractTrackerEvent e;
            switch (next)
            {
                case ContractTrackerState.Earned: e = ContractTrackerEvent.Completed; break;
                case ContractTrackerState.Failed: e = ContractTrackerEvent.Failed; break;
                case ContractTrackerState.OnTarget: e = prev == ContractTrackerState.Hidden ? ContractTrackerEvent.Accepted : ContractTrackerEvent.OnTarget; break;
                default: e = prev == ContractTrackerState.Hidden ? ContractTrackerEvent.Accepted : ContractTrackerEvent.None; break;
            }
            if (e != ContractTrackerEvent.None)
            {
                LastEvent = e;
                expandedUntil = now + ExpandSeconds;
            }
            return e;
        }

        public bool IsExpanded(double now) => LastEvent != ContractTrackerEvent.None && now < expandedUntil;

        public void Reset()
        {
            State = ContractTrackerState.Hidden;
            LastEvent = ContractTrackerEvent.None;
            expandedUntil = double.NegativeInfinity;
        }
    }
}
