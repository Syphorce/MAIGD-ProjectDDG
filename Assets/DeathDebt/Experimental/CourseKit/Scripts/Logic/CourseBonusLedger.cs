using System;
using DeathDebt.Core.MinigameContracts;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>Optional sphere objective state (TNC-MGPS-002 I5).</summary>
    public enum BonusState
    {
        /// <summary>The sphere has not been touched this run.</summary>
        NotStarted,
        /// <summary>The sphere has been picked up or pushed at least once and is still in bounds.</summary>
        InPlay,
        /// <summary>The sphere left the course. Permanent for this run. Does not end the race.</summary>
        Lost,
        /// <summary>The sphere arrived at the finish together with the player.</summary>
        Delivered
    }

    /// <summary>The single result of one course run. Completion and bonus are independent.</summary>
    [Serializable]
    public struct CourseResult
    {
        public bool completed;
        public bool timedOut;
        public bool defeated;
        /// <summary>False for practice/station runs: nothing is granted.</summary>
        public bool official;
        public float timeRemaining;
        public float timeElapsed;
        public BonusState bonus;
        public bool bonusEarned;
        public long levelPayout;
        /// <summary>Chest cash = floor(levelPayout x multiplier) when the bonus is earned, else 0.</summary>
        public long bonusCash;
        public bool bonusPowerUp;
        public int runIndex;
        public int doorSeed;
    }

    /// <summary>
    /// Tracks the sphere objective and resolves the reward exactly once per run.
    /// Uses the existing <see cref="MinigameContractReward.Total"/> arithmetic for the multiplier.
    /// </summary>
    public sealed class CourseBonusLedger
    {
        CourseResult stored;

        public BonusState State { get; private set; }
        public string LostReason { get; private set; }
        public bool Resolved { get; private set; }
        /// <summary>How many times a reward was actually granted this run (must never exceed 1).</summary>
        public int GrantCount { get; private set; }
        public CourseResult Result { get { return stored; } }

        public void Reset()
        {
            State = BonusState.NotStarted;
            LostReason = null;
            Resolved = false;
            GrantCount = 0;
            stored = new CourseResult();
        }

        public void MarkInPlay()
        {
            if (Resolved) return;
            if (State == BonusState.NotStarted) State = BonusState.InPlay;
        }

        /// <summary>Returns true the first time only. A lost sphere cannot be revived.</summary>
        public bool MarkLost(string reason)
        {
            if (Resolved) return false;
            if (State == BonusState.Lost) return false;
            State = BonusState.Lost;
            LostReason = reason;
            return true;
        }

        /// <summary>
        /// Resolve the run. The first call fixes the result; later calls return the stored result and
        /// <paramref name="grantedNow"/> = false, so a repeated finish event cannot pay twice.
        /// </summary>
        public CourseResult Resolve(CourseResult outcome, bool sphereDeliveredWithPlayer, long levelPayout, decimal multiplier, out bool grantedNow)
        {
            grantedNow = false;
            if (Resolved) return stored;

            if (multiplier < 1m) multiplier = 1m;
            if (levelPayout < 0) levelPayout = 0;

            if (State != BonusState.Lost && outcome.completed && sphereDeliveredWithPlayer)
                State = BonusState.Delivered;

            outcome.bonus = State;
            outcome.levelPayout = levelPayout;
            bool earned = outcome.completed && outcome.official && State == BonusState.Delivered;
            outcome.bonusEarned = earned;
            outcome.bonusCash = earned ? MinigameContractReward.Total(levelPayout, ContractOutcome.Earned, multiplier) : 0L;
            outcome.bonusPowerUp = earned;

            stored = outcome;
            Resolved = true;
            if (earned)
            {
                GrantCount++;
                grantedNow = true;
            }
            return stored;
        }
    }
}
