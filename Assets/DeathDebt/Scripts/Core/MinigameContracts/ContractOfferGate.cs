using System;

namespace DeathDebt.Core.MinigameContracts
{
    /// <summary>Which explicit choice closed a Contract offer.</summary>
    public enum ContractDecision { None, Accepted, Declined }

    /// <summary>
    /// TNC-INTEG-003 F04 (VS24-17 / PP26-07 / HCD H16): pure timing and press-consumption rules for a Contract offer that
    /// waits for an explicit Accept/Decline instead of lapsing when the Intro countdown ends. Pure C# (no UnityEngine);
    /// times are caller-supplied seconds on any monotonic clock (the host passes unscaled real time).
    /// <list type="bullet">
    /// <item>While the offer is open the Intro is held (no countdown, no player input) for as long as it takes.</item>
    /// <item>Input decisions are accepted only <see cref="ArmSeconds"/> after the offer opened (or after input was last
    /// unavailable, e.g. pause / narrative beat), so a press that belonged to the previous screen cannot decide.</item>
    /// <item>After a decision the hold continues for <see cref="ArmSeconds"/> AND until the deciding control is released:
    /// the deciding press is consumed and cannot also crouch, slide or advance the next panel.</item>
    /// </list>
    /// The gate never decides anything itself and never changes the Contract's phase; the Core tracker stays the single
    /// source of truth for Offered / Confirmed / Declined.
    /// </summary>
    public sealed class ContractOfferGate
    {
        /// <summary>Lower bound for the arm delay (TNC-INTEG-003 order: at least 0.35 s; same value as RunBalance modalInputArmSeconds).</summary>
        public const double MinArmSeconds = 0.35;

        double decisionsArmedFrom;
        bool deciderReleased;

        /// <param name="armSeconds">TEMP provisional arm delay; values below <see cref="MinArmSeconds"/> (or NaN) are raised to it.</param>
        public ContractOfferGate(double armSeconds = MinArmSeconds)
        {
            ArmSeconds = double.IsNaN(armSeconds) || armSeconds < MinArmSeconds ? MinArmSeconds : armSeconds;
            DecidedAt = double.NaN;
        }

        public double ArmSeconds { get; }
        /// <summary>An offer is on screen and undecided.</summary>
        public bool IsOpen { get; private set; }
        /// <summary>The choice that closed the current offer (None while open or after <see cref="Clear"/>).</summary>
        public ContractDecision Decision { get; private set; }
        /// <summary>Time of the decision, NaN when none.</summary>
        public double DecidedAt { get; private set; }

        /// <summary>A new offer appears at <paramref name="now"/>. Resets any previous decision.</summary>
        public void Open(double now)
        {
            IsOpen = true;
            Decision = ContractDecision.None;
            DecidedAt = double.NaN;
            deciderReleased = false;
            decisionsArmedFrom = now + ArmSeconds;
        }

        /// <summary>Decision input could not be read this frame (paused, narrative beat, menu mode): re-arm from now.</summary>
        public void InputUnavailable(double now)
        {
            if (IsOpen) decisionsArmedFrom = Math.Max(decisionsArmedFrom, now + ArmSeconds);
        }

        /// <summary>True when a fresh Accept/Decline press may decide the open offer.</summary>
        public bool CanDecideFromInput(double now) => IsOpen && now >= decisionsArmedFrom - TimeEpsilon;

        /// <summary>Floating-point tolerance for time comparisons (1 µs).</summary>
        const double TimeEpsilon = 1e-6;

        /// <summary>
        /// Records the decision. Returns false (and changes nothing) unless an offer is open: a second confirm, or a
        /// decline after a confirm, is refused, so one offer yields exactly one decision. Arming is NOT checked here
        /// (direct API calls are deliberate); input polling must check <see cref="CanDecideFromInput"/> first.
        /// </summary>
        public bool Decide(ContractDecision decision, double now)
        {
            if (!IsOpen || decision == ContractDecision.None) return false;
            IsOpen = false;
            Decision = decision;
            DecidedAt = now;
            deciderReleased = false;
            return true;
        }

        /// <summary>
        /// True while the Intro must stay held: the offer is open, or a decision was made less than <see cref="ArmSeconds"/>
        /// ago, or the deciding control has been held continuously since the decision. Call once per frame;
        /// <paramref name="decidingControlHeld"/> is false for API decisions (no control). Once released, a later press of the
        /// same control is a new, deliberate press and does not re-hold.
        /// </summary>
        public bool HoldsIntro(double now, bool decidingControlHeld)
        {
            if (IsOpen) return true;
            if (Decision == ContractDecision.None) return false;
            if (!decidingControlHeld) deciderReleased = true;
            if (now - DecidedAt < ArmSeconds - TimeEpsilon) return true; // INTEG-003 L1: release AT ArmSeconds despite FP rounding (200.35-200 = 0.3499…)
            return !deciderReleased;
        }

        /// <summary>Forget the offer (cancel, restart, defeat, path exit, Live began).</summary>
        public void Clear()
        {
            IsOpen = false;
            Decision = ContractDecision.None;
            DecidedAt = double.NaN;
            deciderReleased = false;
            decisionsArmedFrom = 0;
        }
    }
}
