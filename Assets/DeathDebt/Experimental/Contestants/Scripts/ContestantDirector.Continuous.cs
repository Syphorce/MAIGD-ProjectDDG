using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 — the director's part of the continuous competition:
    /// <list type="bullet">
    /// <item><b>External-ruleset provider</b> (<see cref="IExternalRulesetProvider"/>, id <see cref="QualifyRulesetId"/>): a Free Race /
    /// Pursuit course stage gets a clock-less <see cref="ExternalObjectiveEvaluator"/> from here; the course's
    /// <see cref="Level02Controller"/> (the single stage owner) reports success / failure through it. The run state machine keeps the
    /// run (intro, live, resolve, the ONE payout through <c>RunSession.ResolveObjective</c>, defeat, intermission).</item>
    /// <item><b>Experiments</b> (§13): <see cref="ApplyExperiment"/> sets the progression mode and the cash prototype on RUNTIME copies of
    /// the Stage 1 / Stage 2 course configs (assets unchanged; single-module and lab launches keep their authored Timed Gates).</item>
    /// <item><b>Cash credit</b> (GD-25): the human through the existing economy (<c>EconomyService.Payout</c>: carried cash + the usual
    /// automatic deduction, idempotent transaction id, nothing banked); an NPC into its own purse (same deduction rule).</item>
    /// <item><b>Cannons</b>: in a continuous stage a cannon fires only at racing contestants inside its own module.</item>
    /// </list>
    /// </summary>
    public partial class ContestantDirector : IExternalRulesetProvider
    {
        public const string QualifyRulesetId = "tnc.course.qualify";
        public string RulesetId => QualifyRulesetId;

        /// <summary>The current course stage is continuous and the human has qualified (protected from course damage).</summary>
        public bool HumanQualifiedNow { get { var lv = Level02; return lv != null && lv.Free && lv.IsCurrentLevel && lv.HumanQualified; } }

        public string ExperimentReport { get; private set; } = "";

        public ExternalObjectiveEvaluator CreateEvaluator(RunStateMachine runMachine, DeathDebtLevelDefinition level, ObjectiveSpec spec)
        {
            Level02Controller owner = null;
            foreach (var c in AllCourses) if (c.RuntimeLevel == level) owner = c;
            var ev = new ExternalObjectiveEvaluator(spec, QualifyRulesetId);
            if (owner != null)
            {
                owner.StageObjective = ev;
                ev.SetProgress(0, owner.Pursuit ? "Reach the finish before the course collapses" : "Race to the finish before time expires");
            }
            return ev;
        }

        void HookContinuous()
        {
            ExternalRulesetRegistry.Register(this);
            if (spawner != null) spawner.CannonFilter = CannonMayFire;
        }

        void UnhookContinuous()
        {
            ExternalRulesetRegistry.Unregister(this);
            if (spawner != null && spawner.CannonFilter == (System.Func<CannonMount, bool>)CannonMayFire) spawner.CannonFilter = null;
        }

        bool CannonMayFire(CannonMount cannon)
        {
            var lv = Level02;
            if (lv == null || !lv.IsLive || !lv.Free || cannon == null) return true;
            return lv.CannonMayFire(cannon.transform.position);
        }

        /// <summary>Continuous stage target pick: racing (unqualified) contestants inside the firing cannon's own module.</summary>
        Transform SelectTargetContinuous(Level02Controller rc)
        {
            var origin = spawner != null ? spawner.PickOrigin : null;
            for (int pass = 0; pass < 2; pass++)
            {
                targetCandidates.Clear(); targetWeights.Clear();
                bool strict = pass == 0 && origin.HasValue;
                if (!humanHealth.IsDefeated && !rc.HumanQualified && (!strict || rc.CannonMayTarget(origin.Value, human.transform.position, false)))
                { targetCandidates.Add(human.transform); targetWeights.Add(config.humanTargetWeight); }
                foreach (var a in roster)
                {
                    if (!a.Alive || a.Qualified) continue;
                    if (strict && !rc.CannonMayTarget(origin.Value, a.transform.position, false)) continue;
                    targetCandidates.Add(a.transform); targetWeights.Add(config.npcTargetWeight);
                }
                if (targetCandidates.Count > 0) break;
            }
            int i = ContestantLogic.PickWeighted(targetWeights, targetRng ??= new System.Random(config.seed + 17));
            return i >= 0 ? targetCandidates[i] : null;
        }

        /// <summary>
        /// §13 experiment on the course of one FULL course stage (not single-module / lab launches): a runtime copy of its config gets the
        /// progression mode and the cash flag. Stage 1 = course "L02", Stage 2 = course "S2"; any other course keeps its authored mode.
        /// </summary>
        void ApplyExperiment(Level02Controller ctl, Npc006Experiment exp)
        {
            if (ctl == null || ctl.config == null) return;
            bool s1 = ctl.courseId == "L02", s2 = ctl.courseId == "S2";
            if (!s1 && !s2) return;
            L02Progression mode; bool cash;
            switch (exp)
            {
                case Npc006Experiment.ExpA_TimedGates: mode = L02Progression.TimedGates; cash = false; break;
                case Npc006Experiment.ExpB_FreeRace: mode = L02Progression.FreeRace; cash = false; break;
                case Npc006Experiment.ExpC_Pursuit: mode = s1 ? L02Progression.Pursuit : L02Progression.FreeRace; cash = false; break;
                default: mode = s1 ? L02Progression.Pursuit : L02Progression.FreeRace; cash = s1; break; // Target = EXP-D
            }
            if (ctl.config.progression == mode && ctl.config.cashPickups == cash) { Note(ctl, mode, cash); return; }
            if (!ctl.config.name.Contains("(runtime")) { ctl.config = Instantiate(ctl.config); ctl.config.name += " (runtime)"; }
            ctl.config.progression = mode;
            ctl.config.cashPickups = cash;
            Note(ctl, mode, cash);
        }

        void Note(Level02Controller ctl, L02Progression mode, bool cash)
        {
            string s = $"{ctl.courseId} {mode}{(cash ? " + cash" : "")}";
            ExperimentReport = string.IsNullOrEmpty(ExperimentReport) ? s : ExperimentReport + ", " + s;
        }

        /// <summary>GD-25 human credit: the existing in-run payout path (carried cash, automatic deduction, idempotent tx id). Returns the
        /// cash added to carried cash (0 if refused).</summary>
        public long CreditHumanPickup(L02CashPickup p, ContinuousCompetition.PickupLedger ledger)
        {
            if (p == null || run == null) return 0;
            var eco = run.EnsureEconomy();
            string runId = run.Session != null ? run.Session.RunId : "run";
            long value = EconomyBoosts.Apply(p.value, A7Economy.Human.cashPickupPercent); // TNC-A7: Cash Boost card (value only)
            var r = eco.Payout(ledger.TransactionId(runId, run.MinigameIndex, p.pickupId), value);
            if (r == null || !r.IsApplied) { Debug.LogWarning($"[NPC006] human cash pickup {p.pickupId} refused by the economy ({r?.Status})"); return 0; }
            TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CashDing); // TNC-NPC-007 presentation
            // TNC-A7: cash events go to the LEFT notification stack (no centre banner obstructing the view) + a world cash pop
            TncNotificationStack.Push("cash-" + p.pickupId, $"YOU · CASH +${value:N0}{(value != p.value ? " (BOOST)" : "")}", TncNotificationStack.Kind.Cash);
            if (human != null) TncCashAwardPop.Spawn(human.transform.position + Vector3.up * 2.2f, value, false);
            PickupLedgerLines.Add($"mg {run.MinigameIndex + 1} | YOU | {p.pickupId} ({p.tier}) value {p.value} boosted {value} → carried +{r.CarriedCashDelta} (debt {r.DebtDelta}) | carried now {eco.CarriedCash}");
            return r.CarriedCashDelta;
        }

        /// <summary>GD-25 NPC credit: the contestant's own purse, the same automatic deduction as the human, once per pickup activation.</summary>
        public long CreditNpcPickup(ContestantAgent a, L02CashPickup p, ContinuousCompetition.PickupLedger ledger)
        {
            if (a == null || p == null || !config.npcHealParity) return 0;
            var econ = run.BalanceSettings != null ? run.BalanceSettings.ToEconomyConfig() : new Core.Economy.EconomyConfig();
            long amount = ContinuousCompetition.NpcPickupCredit(p.value, econ.DeductionRate);
            var lv = Level02;
            string key = $"{(lv != null ? lv.courseId : "?")}:{ledger.Activation}:{p.pickupId}";
            if (!a.Purse.CreditPickup(key, amount)) return 0;
            if (TncPlayerContext.HumanRacing) // A04: NPC race pickups are race news; a digging human doesn't get them
                TncNotificationStack.Push("cash-" + p.pickupId, $"{a.DisplayName} · CASH +${p.value:N0}", TncNotificationStack.Kind.Cash);
            PickupLedgerLines.Add($"mg {run.MinigameIndex + 1} | {a.DisplayName} {a.Archetype} | {p.pickupId} ({p.tier}) value {p.value} → purse +{amount} | purse now {a.Purse.carriedCash}");
            return amount;
        }

        /// <summary>TNC-NPC-007: generic human cash credit (treasure, first-place bonus) through the same in-run payout path as pickups:
        /// carried cash, the automatic deduction, and an idempotent economy transaction id (a repeated id is refused by the economy).
        /// The ×5 earnings multiplier is never applied here.</summary>
        public long CreditHumanCash(string transactionId, long value, string what)
        {
            if (run == null || value <= 0 || string.IsNullOrEmpty(transactionId)) return 0;
            var eco = run.EnsureEconomy();
            var r = eco.Payout(transactionId, value);
            if (r == null || !r.IsApplied) { Debug.LogWarning($"[NPC007] human credit {transactionId} refused by the economy ({r?.Status})"); return 0; }
            TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CashDing);
            // TNC-A7: chest awards are announced by the dig itself (left feed + award pop); other credits (first-place bonus) here.
            if (!what.StartsWith("TREASURE")) TncNotificationStack.Push("credit-" + transactionId, $"YOU · {what} +${value:N0}", TncNotificationStack.Kind.Cash);
            PickupLedgerLines.Add($"mg {run.MinigameIndex + 1} | YOU | {what} [{transactionId}] value {value} → carried +{r.CarriedCashDelta} (debt {r.DebtDelta}) | carried now {eco.CarriedCash}");
            return r.CarriedCashDelta;
        }

        /// <summary>TNC-NPC-007: generic NPC cash credit into its own purse with the human's deduction, once per key.</summary>
        public long CreditNpcCash(ContestantAgent a, string key, long value, string what)
        {
            if (a == null || value <= 0 || !config.npcHealParity) return 0;
            var econ = run.BalanceSettings != null ? run.BalanceSettings.ToEconomyConfig() : new Core.Economy.EconomyConfig();
            long amount = ContinuousCompetition.NpcPickupCredit(value, econ.DeductionRate);
            if (!a.Purse.CreditPickup(key, amount)) return 0;
            PickupLedgerLines.Add($"mg {run.MinigameIndex + 1} | {a.DisplayName} {a.Archetype} | {what} [{key}] value {value} → purse +{amount} | purse now {a.Purse.carriedCash}");
            return amount;
        }

        /// <summary>Every credited pickup of this session (evidence).</summary>
        public readonly List<string> PickupLedgerLines = new List<string>();

        /// <summary>The competition HUD line for a continuous course stage.</summary>
        string ContinuousLine(CompetitionStageRuntimeView st, Level02Controller c, string field)
        {
            float left = c.StageRemaining;
            string clock = $"{Mathf.FloorToInt(left / 60f)}:{Mathf.FloorToInt(left % 60f):00} left";
            string mode = c.Pursuit ? "PURSUIT" : "RACE";
            string you;
            if (c.HumanQualified && c.Qualification.TryGet(Level02Controller.HumanId, out var e)) you = $"YOU QUALIFIED #{e.position} ({e.time:0.0} s)";
            else
            {
                var m = c.ModuleAlong(human.transform.position);
                int idx = m != null ? Mathf.Max(0, m.SequenceIndex - (c.Sequence.Count > 0 && c.Sequence[0].isStartPad ? 1 : 0)) : 0;
                you = m != null && !m.isStartPad ? $"MODULE {idx + 1}/{c.PhaseCount} {m.displayName.ToUpperInvariant()}" : "START";
                if (c.Pursuit && m != null)
                {
                    float dl = c.DeadlineAt(human.transform.position) - c.LevelSeconds;
                    if (dl < c.StageRemaining - 0.5f) you += dl > 0f ? $" · COLLAPSES IN {dl:0} s" : " · COLLAPSING — MOVE!";
                }
            }
            return $"STAGE {st.number} · {mode} · {clock} · {you} · {c.QualifiedCount} qualified · {c.RacingCount} racing · {field}";
        }

        public struct CompetitionStageRuntimeView { public int number; }

        /// <summary>QA recorder: the competition HUD line as the HUD shows it now (empty outside a competition stage).</summary>
        public string HudLineForRecording() => CompetitionLine() ?? "";

        /// <summary>QA recorder: the newest <paramref name="n"/> feed lines, newest last.</summary>
        public string RecentFeed(int n)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = Mathf.Max(0, feed.Count - n); i < feed.Count; i++) sb.Append(feed[i].text).Append(i + 1 < feed.Count ? " / " : "");
            return sb.ToString();
        }
    }
}
