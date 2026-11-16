using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// TNC-INTEG-003 F04 (VS24-17, PP26-07, HCD H16): the Contract offer hold. Only active when
    /// <see cref="MinigameContractHost.waitForDecision"/> is ON (TEMP opt-in, default OFF = approved lapse-at-Live behaviour).
    /// While the host says the offer holds the Intro (undecided offer, decision younger than the arm delay, or the deciding
    /// key still held), the Intro countdown does not advance and the player motor reads no input. The motor's input lock is
    /// also what suppresses crouch and slide (MOVE-V1 coordinator: InputDisabled lock = no crouch request, no slide entry,
    /// an active slide ends) and look/move, so gamepad East (bound to both Decline and Crouch) cannot crouch while the offer
    /// is open. Nothing else ticks in Intro: the objective clock starts in BeginLive, waves/spawns start in BeginWave, and
    /// hazard hits are refused (AcceptHazardHits false) — so no hazard or game clock runs behind the decision.
    /// </summary>
    public partial class RunStateMachine
    {
        bool contractHoldFrozeInput;

        /// <summary>True on frames where the Contract offer is holding the Intro (HUD: show "waiting" instead of a countdown).</summary>
        public bool ContractOfferHolding { get; private set; }

        /// <summary>
        /// Called once per Intro frame (after the narrative-hold check). Returns true when the Intro countdown must not advance
        /// this frame. Re-applies the input lock every held frame, so closing the pause menu (which re-enables the motor) can't
        /// leak movement into the hold. When the hold ends, motor input comes back exactly once (unless paused).
        /// </summary>
        bool TickContractOfferHold()
        {
            bool hold = contractHost != null && contractHost.HoldsIntro(Time.unscaledTimeAsDouble);
            ContractOfferHolding = hold;
            if (hold)
            {
                if (player != null) player.InputEnabled = false;
                contractHoldFrozeInput = true;
                return true;
            }
            if (contractHoldFrozeInput)
            {
                contractHoldFrozeInput = false;
                if (player != null && (pause == null || !pause.IsPaused)) player.InputEnabled = true;
            }
            return false;
        }
    }
}
