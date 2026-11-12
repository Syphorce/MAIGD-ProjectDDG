// FROZEN acceptance criteria for feature F2 (CC-02 Five for the Cameras: accepted-hit counting). Do not edit.
using System;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;

public static class Acc_F2_HitCount
{
    static HitResult Hit(HitOutcome o, int dmg) { return new HitResult { outcome = o, damageApplied = dmg }; }

    static MinigameContractTracker Live()
    {
        var t = new MinigameContractTracker(MinigameContractDefinition.FiveForTheCameras());
        t.Offer("Survival", false);
        t.Confirm();
        t.BeginLive();
        return t;
    }

    static void Hits(MinigameContractTracker t, int n)
    {
        for (int i = 0; i < n; i++) t.OnHitResult(Hit(HitOutcome.Applied, 20), HitSource.Hazard);
    }

    public static void T_Definition_FiveForTheCameras_Data()
    {
        var d = MinigameContractDefinition.FiveForTheCameras();
        A.Eq("CC-02", d.Id, "Id");
        A.Eq(ContractMetric.HitInstances, d.Metric, "Metric");
        A.Eq(5, d.Target, "Target");
        A.Eq(2m, d.RewardMultiplier, "RewardMultiplier");
    }

    public static void T_Four_hits_is_not_enough()
    {
        var t = Live(); Hits(t, 4);
        A.True(t.StillAchievable, "still reachable");
        A.Eq(ContractOutcome.Forfeited, t.Freeze(true).Outcome, "outcome");
    }

    public static void T_Exactly_five_with_base_success_is_earned_only_at_freeze()
    {
        var t = Live(); Hits(t, 5);
        A.Eq(ContractOutcome.Pending, t.CurrentOutcome, "the fifth hit does not award early");
        var r = t.Freeze(true);
        A.Eq(ContractOutcome.Earned, r.Outcome, "outcome");
        A.Eq(5, r.Count, "count");
    }

    public static void T_Sixth_hit_forfeits_without_failing_the_minigame()
    {
        var t = Live(); Hits(t, 6);
        A.True(!t.StillAchievable, "over target");
        var r = t.Freeze(true);
        A.Eq(ContractOutcome.Forfeited, r.Outcome, "outcome");
        A.True(r.BaseSucceeded, "base objective result is untouched");
        A.True(!r.AffectsBaseObjective, "never fails the minigame or run");
    }

    public static void T_Guard_absorbed_hits_count()
    {
        var t = Live();
        Hits(t, 3);
        t.OnHitResult(Hit(HitOutcome.AbsorbedByGuard, 0), HitSource.Hazard);
        t.OnHitResult(Hit(HitOutcome.AbsorbedByGuard, 0), HitSource.Impact);
        A.Eq(5, t.Count, "count");
        A.Eq(ContractOutcome.Earned, t.Freeze(true).Outcome, "outcome");
    }

    public static void T_Same_step_upgrade_is_not_a_second_hit()
    {
        var t = Live();
        t.OnHitResult(Hit(HitOutcome.Applied, 20), HitSource.Hazard);
        t.OnHitResult(Hit(HitOutcome.UpgradedSameStep, 5), HitSource.Hazard);
        A.Eq(1, t.Count, "one accepted contact");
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

    public static void T_Penalty_source_and_non_Live_hits_are_excluded()
    {
        var t = new MinigameContractTracker(MinigameContractDefinition.FiveForTheCameras());
        t.Offer("Survival", false); t.Confirm();
        t.OnHitResult(Hit(HitOutcome.Applied, 20), HitSource.Hazard); // Intro
        t.BeginLive();
        t.OnHitResult(Hit(HitOutcome.Applied, 20), HitSource.Penalty);
        A.Eq(0, t.Count, "count");
        Hits(t, 5);
        var r = t.Freeze(true);
        t.OnHitResult(Hit(HitOutcome.Applied, 20), HitSource.Hazard); // after the result boundary
        A.Eq(5, t.Count, "frozen");
        A.Eq(ContractOutcome.Earned, r.Outcome, "outcome");
    }

    public static void T_Five_hits_but_base_objective_failed_is_forfeited()
    {
        var t = Live(); Hits(t, 5);
        A.Eq(ContractOutcome.Forfeited, t.Freeze(false).Outcome, "outcome");
    }

    public static void T_Counter_resets_each_minigame()
    {
        var t = Live(); Hits(t, 3); t.Freeze(true); t.Reset();
        t.Offer("Collection", false); t.Confirm(); t.BeginLive();
        A.Eq(0, t.Count, "count");
    }
}
