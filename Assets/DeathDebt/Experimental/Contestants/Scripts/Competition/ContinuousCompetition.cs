using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 (GD-23 / GD-24 / GD-25 / GD-26). Pure C# rules of the continuous competition, kept free of
    /// UnityEngine so they are unit-tested (L1) independently of the scene:
    /// <list type="bullet">
    /// <item><see cref="BuildCollapseSchedule"/>: the stage-wide elapsed-time collapse schedule (never driven by the leader).</item>
    /// <item><see cref="QualificationBook"/>: individual finish-based qualification (no slots, no duplicates, positions by time).</item>
    /// <item><see cref="Resolve"/>: when a stage ends (deadline, or every contestant terminal) and what happens to the human.</item>
    /// <item><see cref="PickupLedger"/>: single-use cash pickups, exactly-once credit per activation.</item>
    /// <item><see cref="CashScore"/>: the NPC's lightweight risk-versus-reward score for an optional pickup.</item>
    /// </list>
    /// All numbers are TEMP (HCD review pending).
    /// </summary>
    public static class ContinuousCompetition
    {
        // =============================================================================================================
        // GD-23 collapse schedule

        /// <summary>TNC-NPC-007 Workstream B: the escape deadlines (one per challenge module, stage seconds from GO; a 5th entry ≥ the stage
        /// deadline keeps the finish module) and warning seconds of a collapse-pressure profile. Custom → null (use the typed config).</summary>
        public static float[] ProfileDeadlines(CollapsePressure p, out float warningSeconds)
        {
            switch (p)
            {
                case CollapsePressure.Forgiving: warningSeconds = 8f; return new[] { 24f, 48f, 72f, 96f, 120f };
                case CollapsePressure.Standard: warningSeconds = 7f; return new[] { 18f, 36f, 54f, 72f, 120f };
                case CollapsePressure.Aggressive: warningSeconds = 6f; return new[] { 15f, 30f, 45f, 60f, 120f };
                default: warningSeconds = 0f; return null;
            }
        }

        public struct CollapseSlot
        {
            /// <summary>Phase index (0 = first challenge module).</summary>
            public int phase;
            /// <summary>Stage seconds at which the floor warning starts (flashing floors, banner, HUD countdown).</summary>
            public float warnAt;
            /// <summary>Stage seconds at which the first floor tiles drop (entry end first).</summary>
            public float dropStart;
            /// <summary>Escape deadline: stage seconds at which the module is gone (exit-end tiles drop, barrier rises).</summary>
            public float deadline;
        }

        /// <summary>
        /// Builds the collapse schedule from configured escape deadlines (stage seconds from GO, one per challenge module, TEMP
        /// 20/44/70/96/120). Rules: a module whose deadline is at or beyond the stage deadline never collapses (the finish module);
        /// deadlines are clamped to be strictly increasing (≥ 1 s apart) so a later module never goes before an earlier one; the
        /// warning starts <paramref name="warningSeconds"/> + <paramref name="waveSeconds"/> before the deadline but never before
        /// GO + <paramref name="minWarnAt"/>. <paramref name="collapsible"/>[i] = false skips module i (e.g. it never collapses).
        /// </summary>
        public static List<CollapseSlot> BuildCollapseSchedule(IList<float> deadlines, IList<bool> collapsible, int phaseCount, float stageSeconds,
                                                                float warningSeconds, float waveSeconds, float minWarnAt = 1f)
        {
            var list = new List<CollapseSlot>();
            float last = 0f;
            for (int i = 0; i < phaseCount; i++)
            {
                if (deadlines == null || i >= deadlines.Count) break;
                float d = Math.Max(deadlines[i], last + 1f);
                last = d;
                if (d >= stageSeconds - 0.01f) continue;                              // the stage deadline itself: nothing collapses
                if (collapsible != null && i < collapsible.Count && !collapsible[i]) continue;
                float drop = Math.Max(minWarnAt, d - Math.Max(0f, waveSeconds));
                float warn = Math.Max(minWarnAt, drop - Math.Max(0.5f, warningSeconds));
                list.Add(new CollapseSlot { phase = i, warnAt = warn, dropStart = drop, deadline = Math.Max(d, drop) });
            }
            return list;
        }

        // =============================================================================================================
        // GD-26 qualification

        /// <summary>Individual finish-based qualification for one stage attempt. Every finisher qualifies; positions follow the order of
        /// registration (finish time); a contestant can qualify at most once.</summary>
        public sealed class QualificationBook
        {
            readonly Dictionary<string, Entry> byId = new Dictionary<string, Entry>();
            readonly List<Entry> order = new List<Entry>();
            public struct Entry { public string id; public int position; public float time; }
            public int Count => order.Count;
            public IReadOnlyList<Entry> Order => order;
            public int Duplicates { get; private set; }
            public void Clear() { byId.Clear(); order.Clear(); Duplicates = 0; }
            public bool IsQualified(string id) => id != null && byId.ContainsKey(id);
            public bool TryGet(string id, out Entry e) => byId.TryGetValue(id ?? "", out e);

            /// <summary>Registers a finish. Returns the 1-based position, or 0 when this contestant had already qualified (no change).</summary>
            public int Qualify(string id, float time)
            {
                if (string.IsNullOrEmpty(id)) return 0;
                if (byId.ContainsKey(id)) { Duplicates++; return 0; }
                var e = new Entry { id = id, position = order.Count + 1, time = time };
                byId[id] = e; order.Add(e);
                return e.position;
            }
        }

        // =============================================================================================================
        // GD-26 stage resolution

        public enum Resolution
        {
            /// <summary>Keep racing.</summary>
            Continue,
            /// <summary>Everyone is terminal (qualified or eliminated) and the human qualified: the stage resolves now (success).</summary>
            AllTerminal,
            /// <summary>The stage deadline passed and the human qualified (success; unqualified NPCs time out).</summary>
            DeadlineHumanQualified,
            /// <summary>The stage deadline passed and the human did not finish: the human times out (the existing defeat flow).</summary>
            DeadlineHumanTimedOut,
        }

        /// <summary>
        /// Stage decision for one frame. The human's defeat (health 0) is never decided here: the run state machine owns it.
        /// NPCs still racing never end the stage early; the first finisher never ends it either.
        /// </summary>
        public static Resolution Resolve(bool humanAlive, bool humanQualified, int npcsStillRacing, float elapsed, float deadline)
        {
            if (!humanAlive) return Resolution.Continue;   // RSM's defeat flow (OnDefeated) ends the attempt, not this rule
            if (elapsed >= deadline) return humanQualified ? Resolution.DeadlineHumanQualified : Resolution.DeadlineHumanTimedOut;
            if (humanQualified && npcsStillRacing <= 0) return Resolution.AllTerminal;
            return Resolution.Continue;
        }

        // =============================================================================================================
        // GD-25 cash pickups

        /// <summary>
        /// Single-use pickups: each pickup id can be claimed exactly once per activation (attempt). The first registered claim wins;
        /// every later attempt (same or another contestant, same physics step, after a reset or re-entry) is refused and counted.
        /// Invalidated pickups (module collapsed, stage over) refuse every claim.
        /// </summary>
        public sealed class PickupLedger
        {
            readonly Dictionary<string, string> claimedBy = new Dictionary<string, string>();
            readonly HashSet<string> invalid = new HashSet<string>();
            public int Activation { get; private set; }
            public int Claims { get; private set; }
            public int Refused { get; private set; }
            public void NewActivation() { Activation++; claimedBy.Clear(); invalid.Clear(); Claims = 0; Refused = 0; }
            public bool IsAvailable(string id) => !string.IsNullOrEmpty(id) && !claimedBy.ContainsKey(id) && !invalid.Contains(id);
            public string ClaimedBy(string id) => claimedBy.TryGetValue(id ?? "", out var w) ? w : null;
            public void Invalidate(string id) { if (!string.IsNullOrEmpty(id)) invalid.Add(id); }

            /// <summary>True exactly once per pickup per activation, for an eligible claimant.</summary>
            public bool TryClaim(string id, string claimant, bool claimantEligible)
            {
                if (!claimantEligible || string.IsNullOrEmpty(claimant) || !IsAvailable(id)) { Refused++; return false; }
                claimedBy[id] = claimant; Claims++;
                return true;
            }

            /// <summary>Unique economy transaction id of one claim (makes a repeated credit impossible in the economy too).</summary>
            public string TransactionId(string runId, int minigame, string id) => $"pickup:{runId}:{minigame}:{Activation}:{id}";
        }

        /// <summary>
        /// Value semantics (GD-25, TEMP): the configured pickup value is the FINAL cash credited to the claimant before the economy's
        /// automatic debt deduction. The ×5 earnings multiplier is NOT applied to pickups (it applies only to objective payouts), so it
        /// can never be applied twice. NPCs mirror the human's deduction (<c>floor(value × deductionRate)</c>) like their stage earnings.
        /// </summary>
        public static long NpcPickupCredit(long value, decimal deductionRate)
        {
            if (value <= 0) return 0;
            long deduction = (long)decimal.Floor(value * deductionRate);
            return value - deduction;
        }

        // =============================================================================================================
        // §9 NPC risk-versus-reward

        public struct CashFactors
        {
            public long value;              // pickup value
            public float detourSeconds;     // extra travel time vs the route
            public float exposure;          // 0 safe … 1 inside an active hazard's coverage (pickup's authored risk tier + live threats)
            public float health01;          // current health / max
            public float timeLeftSeconds;   // until this module's escape deadline (or the stage deadline)
            public float riskTolerance;     // trait 0..1
            public float greed;             // archetype weight on money (Cautious low, Daredevil high)
            public bool contested;          // another contestant is closer and heading for it
            public bool needsHeal;          // health below the contestant's heal threshold and purse below the heal price
        }

        /// <summary>
        /// Lightweight risk/reward score (higher = more attractive; ≤ 0 = ignore). Money is weighted by greed and by a healing need;
        /// time cost grows sharply as the detour eats into the remaining time; hazard exposure is discounted by risk tolerance and by
        /// health. A contested pickup loses most of its value. Survival and qualification are protected by the hard
        /// <see cref="CashAllowed"/> gate, not by this score.
        /// </summary>
        public static float CashScore(in CashFactors f, float valueUnit = 5000f)
        {
            float money = (float)f.value / Math.Max(1f, valueUnit) * (0.4f + f.greed) * (f.needsHeal ? 1.4f : 1f);
            float slack = f.timeLeftSeconds - f.detourSeconds * 2f;
            float timeCost = f.detourSeconds * 0.25f + (slack < 6f ? (6f - slack) * 0.5f : 0f);
            float exposureCost = f.exposure * (1.6f - f.riskTolerance) * (1.5f - Clamp01(f.health01)) * 3f;
            float s = money - timeCost - exposureCost;
            if (f.contested) s *= 0.3f;
            return s;
        }

        /// <summary>Priority rule (§9): money is considered only when no threat is being dodged, nothing is collapsing under the contestant,
        /// and enough time remains to still qualify after the detour.</summary>
        public static bool CashAllowed(bool threatened, bool collapseUrgent, bool down, bool qualified, float timeLeftSeconds, float detourSeconds, float minSlackSeconds = 8f)
            => !threatened && !collapseUrgent && !down && !qualified && timeLeftSeconds - detourSeconds * 2f >= minSlackSeconds;

        /// <summary>§9 personality parameters (TEMP proposed defaults, not balance rules).</summary>
        [Serializable]
        public struct CashPolicy
        {
            public float greedCautious, greedVeteran, greedDaredevil, greedOpportunist, greedRookie;
            public float thresholdCautious, thresholdVeteran, thresholdDaredevil, thresholdOpportunist, thresholdRookie;
            /// <summary>Rookie: ± this much random error on every score (less efficient assessment).</summary>
            public float rookieNoise;
            /// <summary>Opportunist: extra multiplier on a contested pickup's score (prefers uncontested pickups).</summary>
            public float opportunistContestedFactor;
            /// <summary>Only pickups within this distance (m) in the current or the next module are considered.</summary>
            public float lookRadius;
            /// <summary>A detour is abandoned after this many seconds.</summary>
            public float maxDetourSeconds;
            /// <summary>Time that must remain after the (doubled) detour estimate.</summary>
            public float minSlackSeconds;
            public static CashPolicy Default => new CashPolicy
            {
                greedCautious = 0.15f, greedVeteran = 0.45f, greedDaredevil = 0.85f, greedOpportunist = 0.7f, greedRookie = 0.55f,
                thresholdCautious = 1.2f, thresholdVeteran = 0.6f, thresholdDaredevil = 0.2f, thresholdOpportunist = 0.4f, thresholdRookie = 0.4f,
                rookieNoise = 0.8f, opportunistContestedFactor = 0.5f, lookRadius = 14f, maxDetourSeconds = 7f, minSlackSeconds = 8f,
            };
            public void For(ContestantArchetype a, out float greed, out float threshold)
            {
                switch (a)
                {
                    case ContestantArchetype.Cautious: greed = greedCautious; threshold = thresholdCautious; break;
                    case ContestantArchetype.Daredevil: greed = greedDaredevil; threshold = thresholdDaredevil; break;
                    case ContestantArchetype.Opportunist: greed = greedOpportunist; threshold = thresholdOpportunist; break;
                    case ContestantArchetype.Rookie: greed = greedRookie; threshold = thresholdRookie; break;
                    default: greed = greedVeteran; threshold = thresholdVeteran; break;
                }
            }
        }

        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
