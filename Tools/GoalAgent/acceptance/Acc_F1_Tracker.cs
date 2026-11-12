// FROZEN acceptance criteria for feature F1 (shared Contract tracker + CC-01 Clean Take + eligibility). Do not edit.
using System;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;

public static class Acc_F1_Tracker
{
    static HitResult Hit(HitOutcome o, int dmg) { return new HitResult { outcome = o, damageApplied = dmg }; }

    static MinigameContractTracker Live(MinigameContractDefinition def = null)
    {
        var t = new MinigameContractTracker(def ?? MinigameContractDefinition.CleanTake());
        A.True(t.Offer("Survival", false), "offer");
        A.True(t.Confirm(), "confirm");
        t.BeginLive();
        return t;
    }

    public static void T_Definition_CleanTake_Data()
    {
        var d = MinigameContractDefinition.CleanTake();
        A.Eq("CC-01", d.Id, "Id");
        A.Eq(ContractMetric.HealthLossEvents, d.Metric, "Metric");
        A.Eq(0, d.Target, "Target");
        A.Eq(2m, d.RewardMultiplier, "RewardMultiplier");
    }

    public static void T_Clean_run_with_base_success_is_earned()
    {
        var t = Live();
        var r = t.Freeze(true);
        A.Eq(ContractOutcome.Earned, r.Outcome, "outcome");
        A.Eq(0, r.Count, "count");
        A.True(r.BaseSucceeded, "base");
    }

    public static void T_Damage_event_forfeits_the_bonus_only()
    {
        var t = Live();
        t.OnHitResult(Hit(HitOutcome.Applied, 25), HitSource.Hazard);
        A.True(!t.StillAchievable, "no longer achievable");
        var r = t.Freeze(true);
        A.Eq(ContractOutcome.Forfeited, r.Outcome, "outcome");
        A.Eq(1, r.Count, "count");
        A.True(r.BaseSucceeded, "base objective is unaffected by the Contract");
        A.True(!r.AffectsBaseObjective, "a failed Contract never fails the minigame or run");
    }

    public static void T_Guard_absorbed_hit_does_not_count()
    {
        var t = Live();
        t.OnHitResult(Hit(HitOutcome.AbsorbedByGuard, 0), HitSource.Hazard);
        var r = t.Freeze(true);
        A.Eq(ContractOutcome.Earned, r.Outcome, "outcome");
        A.Eq(0, r.Count, "count");
    }

    public static void T_Same_step_upgrade_is_one_health_loss_event()
    {
        var t = Live();
        t.OnHitResult(Hit(HitOutcome.Applied, 20), HitSource.Hazard);
        t.OnHitResult(Hit(HitOutcome.UpgradedSameStep, 5), HitSource.Hazard);
        A.Eq(1, t.Count, "one contact = one event");
    }

    public static void T_Ignored_outcomes_do_not_count()
    {
        var t = Live();
        t.OnHitResult(Hit(HitOutcome.IgnoredSameStep, 0), HitSource.Hazard);
        t.OnHitResult(Hit(HitOutcome.IgnoredInvulnerable, 0), HitSource.Hazard);
        t.OnHitResult(Hit(HitOutcome.IgnoredDead, 0), HitSource.Hazard);
        t.OnHitResult(Hit(HitOutcome.IgnoredNoDamage, 0), HitSource.Hazard);
        A.Eq(0, t.Count, "count");
    }

    public static void T_Hits_before_Live_are_ignored_and_BeginLive_resets()
    {
        var t = new MinigameContractTracker(MinigameContractDefinition.CleanTake());
        t.Offer("Collection", false);
        t.Confirm();
        t.OnHitResult(Hit(HitOutcome.Applied, 25), HitSource.Hazard); // Intro: hazards are inactive; must not count
        A.Eq(0, t.Count, "count in Intro");
        t.BeginLive();
        A.Eq(0, t.Count, "count at Live start");
        A.Eq(ContractOutcome.Earned, t.Freeze(true).Outcome, "outcome");
    }

    public static void T_Penalty_damage_and_post_resolve_hits_are_excluded()
    {
        var t = Live();
        t.OnHitResult(Hit(HitOutcome.Applied, 10), HitSource.Penalty);
        A.Eq(0, t.Count, "penalty source");
        var r = t.Freeze(true);
        t.OnHitResult(Hit(HitOutcome.Applied, 25), HitSource.Hazard); // after the result boundary
        A.Eq(ContractOutcome.Earned, r.Outcome, "frozen outcome");
        A.Eq(0, t.Count, "count stays frozen");
    }

    public static void T_Base_objective_failure_forfeits()
    {
        var t = Live();
        var r = t.Freeze(false);
        A.Eq(ContractOutcome.Forfeited, r.Outcome, "outcome");
        A.True(!r.BaseSucceeded, "base");
    }

    public static void T_Declined_contract_is_inert()
    {
        var t = new MinigameContractTracker(MinigameContractDefinition.CleanTake());
        A.True(t.Offer("Survival", false), "offer");
        A.True(t.Decline(), "decline");
        t.BeginLive();
        t.OnHitResult(Hit(HitOutcome.Applied, 25), HitSource.Hazard);
        var r = t.Freeze(true);
        A.Eq(ContractOutcome.Declined, r.Outcome, "outcome");
        A.Eq(0, r.Count, "count");
    }

    public static void T_Freeze_is_idempotent()
    {
        var t = Live();
        var a = t.Freeze(true);
        var b = t.Freeze(false); // a duplicate Resolve call must not change the result
        A.Eq(a.Outcome, b.Outcome, "outcome");
        A.True(b.BaseSucceeded, "base flag stays as first frozen");
    }

    public static void T_Finale_is_never_offered()
    {
        var t = new MinigameContractTracker(MinigameContractDefinition.CleanTake());
        A.True(!t.Offer("Survival", true), "finale offer must be refused");
        A.Eq(ContractPhase.None, t.Phase, "phase");
        A.True(!t.Confirm(), "cannot confirm what was never offered");
        A.Eq(ContractOutcome.NotOffered, t.Freeze(true).Outcome, "outcome");
    }

    public static void T_Objective_type_exclusion_data_works()
    {
        var def = new MinigameContractDefinition { Id = "CC-05", Metric = ContractMetric.None, RewardMultiplier = 2m, ExcludedObjectiveTypes = new[] { "Survival" } };
        var t = new MinigameContractTracker(def);
        A.True(!t.Offer("Survival", false), "Survival excluded");
        var t2 = new MinigameContractTracker(def);
        A.True(t2.Offer("Collection", false), "Collection allowed");
    }

    public static void T_Confirm_and_Decline_need_an_offer()
    {
        var t = new MinigameContractTracker(MinigameContractDefinition.CleanTake());
        A.True(!t.Confirm(), "confirm");
        A.True(!t.Decline(), "decline");
    }

    public static void T_Reset_clears_state_for_the_next_minigame()
    {
        var t = Live();
        t.OnHitResult(Hit(HitOutcome.Applied, 25), HitSource.Hazard);
        t.Freeze(true);
        t.Reset();
        A.Eq(ContractPhase.None, t.Phase, "phase");
        A.Eq(0, t.Count, "count");
        A.True(t.Offer("Collection", false), "offer again");
        t.Confirm();
        t.BeginLive();
        A.Eq(ContractOutcome.Earned, t.Freeze(true).Outcome, "fresh minigame is clean");
    }
}
