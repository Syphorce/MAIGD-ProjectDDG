using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 GD-17 — NPC healing parity. Pure C# (no UnityEngine): the human's rules mirrored for one contestant's own purse.
    /// <list type="bullet">
    /// <item><b>Earning</b> (<see cref="StageEarning"/>): exactly the human's normal-path payout for the same minigame:
    /// <c>RunSession.ScaledEarning(terms.Payout)</c>, then the economy's automatic deduction <c>floor(P × deductionRate)</c>
    /// (<c>EconomyService.Payout</c>; every contestant is a debtor), only when the contestant met the minigame's own success rule.
    /// Contract bonuses are not mirrored (NPCs are never offered Contracts).</item>
    /// <item><b>Healing</b> (<see cref="TryBuyHeal"/>): <c>RunSession.BuyHeal</c>'s checks in the same order — Intermission only,
    /// at most once per intermission, refused at full health, refused without the price in carried cash — then
    /// <c>HealthModel.Heal</c>'s clamp to max. Price = the run's fixed Heal price, amount = <c>RunBalanceSettings.HealAmount(luck)</c>
    /// with the NPC's Luck (always 0: NPCs never repay debt or buy cards).</item>
    /// <item>The purse is the contestant's OWN (session only, never saved, never banked): no call here can read or write the
    /// human's economy, another contestant's purse or the victory pot.</item>
    /// </list>
    /// </summary>
    public static class NpcHealParity
    {
        public enum Outcome { Applied, NotIntermission, Eliminated, AlreadyBought, HealthFull, InsufficientFunds, Declined }

        /// <summary>The human's payout rule for one successful minigame: scaled base, minus the automatic deduction (floor). ≥ 0.</summary>
        public static long StageEarning(long basePayout, decimal earningsMultiplier, decimal deductionRate)
        {
            if (basePayout <= 0) return 0;
            long scaled = earningsMultiplier == 1m || earningsMultiplier <= 0m ? basePayout : (long)decimal.Floor(basePayout * earningsMultiplier);
            long deduction = deductionRate > 0m ? (long)decimal.Floor(scaled * deductionRate) : 0;
            return Math.Max(0, scaled - deduction);
        }

        /// <summary>One contestant's purse and per-intermission state (lives on the agent; reset at every run start).</summary>
        [Serializable]
        public sealed class Purse
        {
            public long carriedCash;
            public bool healBoughtThisIntermission;
            public int healsBought;
            public long healSpend, earned;
            public int earnings;
            /// <summary>Minigame indices already paid in this run (one payout per minigame, never repeated).</summary>
            public readonly HashSet<int> paidMinigames = new HashSet<int>();
            public void ResetForRun() { carriedCash = 0; healBoughtThisIntermission = false; healsBought = 0; healSpend = 0; earned = 0; earnings = 0; paidMinigames.Clear(); paidPickups.Clear(); pickupCash = 0; pickups = 0; }

            /// <summary>Addendum 01 GD-25: cash pickups already credited ("activation:pickupId"), so one pickup can never pay twice.</summary>
            public readonly HashSet<string> paidPickups = new HashSet<string>();
            public long pickupCash; public int pickups;

            /// <summary>Credits one cash pickup once (key = activation + pickup id). False (no change) for a repeat or a non-positive amount.</summary>
            public bool CreditPickup(string key, long amount)
            {
                if (amount <= 0 || string.IsNullOrEmpty(key) || !paidPickups.Add(key)) return false;
                carriedCash += amount; earned += amount; pickupCash += amount; pickups++;
                return true;
            }

            /// <summary>Credits one minigame's earning once. False (no change) for a repeat or a non-positive amount.</summary>
            public bool Credit(int minigameIndex, long amount)
            {
                if (amount <= 0 || !paidMinigames.Add(minigameIndex)) return false;
                carriedCash += amount; earned += amount; earnings++;
                return true;
            }
        }

        /// <summary>The configurable decision (GD-17: threshold policy, personality through risk tolerance).</summary>
        [Serializable]
        public struct Policy
        {
            /// <summary>Buy when health ≤ this fraction of max for the most CAUTIOUS contestant (risk tolerance 0).</summary>
            public float cautiousThreshold;
            /// <summary>… and this fraction for the most DARING one (risk tolerance 1). Linear in between.</summary>
            public float daringThreshold;
            /// <summary>Never buy when less than this much health is missing (no wasted purchase).</summary>
            public int minMissing;
            /// <summary>TNC-NPC-007 F6 (TEMP): share of the contestant's stage PAYOUTS it keeps as savings (most cautious → most daring,
            /// linear in risk tolerance). Only cash above the reserve buys heals, so windfalls (pickups, treasure, first-place bonus) decide
            /// marginal heals. 0 / 0 = the NPC-006 behaviour (any cash ≥ price).</summary>
            public float reserveShareCautious, reserveShareDaring;
            public static Policy Default => new Policy { cautiousThreshold = 0.80f, daringThreshold = 0.45f, minMissing = 10, reserveShareCautious = 0.95f, reserveShareDaring = 0.6f };
        }

        /// <summary>TNC-NPC-007 F6: the savings reserve = share × (payouts earned excluding windfalls). Never negative.</summary>
        public static long Reserve(Policy p, Purse purse, float riskTolerance)
        {
            if (purse == null) return 0;
            float r = Math.Max(0f, Math.Min(1f, riskTolerance));
            float share = Math.Max(0f, Math.Min(1f, p.reserveShareCautious + (p.reserveShareDaring - p.reserveShareCautious) * r));
            long payouts = System.Math.Max(0L, purse.earned - purse.pickupCash);
            return (long)System.Math.Round(share * payouts);
        }

        public static float ThresholdFraction(Policy p, float riskTolerance)
        {
            float r = riskTolerance < 0f ? 0f : riskTolerance > 1f ? 1f : riskTolerance;
            return p.cautiousThreshold + (p.daringThreshold - p.cautiousThreshold) * r;
        }

        /// <summary>Does this contestant WANT a heal now (before the shop's own checks)? <paramref name="why"/> explains the decision.</summary>
        public static bool Wants(Policy p, int health, int maxHealth, long cash, long price, float riskTolerance, out string why)
        {
            int missing = maxHealth - health;
            float frac = maxHealth > 0 ? (float)health / maxHealth : 1f;
            float th = ThresholdFraction(p, riskTolerance);
            if (missing <= 0) { why = "full health"; return false; }
            if (cash < price) { why = $"cannot afford ({cash} < {price})"; return false; }
            if (missing < p.minMissing) { why = $"only {missing} HP missing (< {p.minMissing})"; return false; }
            if (frac > th) { why = $"health {health}/{maxHealth} above its threshold {th:P0}"; return false; }
            why = $"health {health}/{maxHealth} ≤ threshold {th:P0}, cash {cash} ≥ {price}";
            return true;
        }

        /// <summary>
        /// The shop transaction, mirroring <c>RunSession.BuyHeal</c> + <c>HealthModel.Heal</c>. On Applied: cash −price, health
        /// +min(amount, max − health). Nothing changes otherwise.
        /// </summary>
        public static Outcome TryBuyHeal(Purse purse, bool intermission, bool alive, ref int health, int maxHealth, long price, int amount, out int healed)
        {
            healed = 0;
            if (!intermission) return Outcome.NotIntermission;
            if (!alive) return Outcome.Eliminated;
            if (purse.healBoughtThisIntermission) return Outcome.AlreadyBought;
            if (health >= maxHealth) return Outcome.HealthFull;
            if (price < 0 || purse.carriedCash < price) return Outcome.InsufficientFunds;
            purse.carriedCash -= price;
            purse.healBoughtThisIntermission = true;
            purse.healsBought++;
            purse.healSpend += price;
            int before = health;
            health = Math.Min(maxHealth, health + Math.Max(0, amount));
            healed = health - before;
            return Outcome.Applied;
        }
    }
}
