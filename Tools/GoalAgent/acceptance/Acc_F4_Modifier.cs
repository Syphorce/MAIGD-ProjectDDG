// FROZEN acceptance criteria for feature F4 (CC-04 Finish On One Leg: separately owned stat modifier). Do not edit.
using System;
using DeathDebt.Core.MinigameContracts;

public static class Acc_F4_Modifier
{
    const double Sqrt09 = 0.9486832980505138;

    public static void T_Starts_inactive_with_neutral_factors()
    {
        var m = new ContractStatModifier();
        A.True(!m.Active, "active");
        A.Eq(1f, m.MoveSpeedFactor, "speed");
        A.Eq(1f, m.JumpHeightFactor, "height");
        A.Near(1.0, m.JumpVelocityFactor, 1e-9, "velocity factor");
    }

    public static void T_Activate_applies_speed_and_height_factors()
    {
        var m = new ContractStatModifier();
        A.True(m.Activate(0.9f, 0.9f), "activate");
        A.True(m.Active, "active");
        A.Near(0.9, m.MoveSpeedFactor, 1e-6, "speed");
        A.Near(Sqrt09, m.JumpVelocityFactor, 1e-5, "jump launch velocity factor is sqrt(height factor)");
        A.Near(5.4, m.ComposeMoveSpeed(6f, 1f, 1f), 1e-5, "speed 6 -> 5.4");
    }

    public static void T_Jump_apex_falls_by_ten_percent_not_velocity()
    {
        var m = new ContractStatModifier();
        m.Activate(0.9f, 0.9f);
        double v = 7.0, g = 20.0;
        double baseApex = v * v / (2 * g);
        double newV = m.ComposeJumpVelocity((float)v);
        A.Near(0.9, (newV * newV / (2 * g)) / baseApex, 1e-4, "apex ratio");
    }

    public static void T_Does_not_stack_when_activated_twice()
    {
        var m = new ContractStatModifier();
        A.True(m.Activate(0.9f, 0.9f), "first");
        A.True(!m.Activate(0.9f, 0.9f), "second activation is refused");
        A.Near(0.9, m.MoveSpeedFactor, 1e-6, "speed stays 0.9");
        A.Near(0.9, m.JumpHeightFactor, 1e-6, "height stays 0.9");
    }

    public static void T_Card_multiplier_cannot_erase_the_contract()
    {
        var m = new ContractStatModifier();
        m.Activate(0.9f, 0.9f);
        A.Near(6 * 1.0 * 1.1 * 0.9, m.ComposeMoveSpeed(6f, 1.0f, 1.1f), 1e-5, "no card");
        A.Near(6 * 1.5 * 1.1 * 0.9, m.ComposeMoveSpeed(6f, 1.5f, 1.1f), 1e-5, "a card assigning its own multiplier still leaves the contract factor");
        A.Near(6 * 2.0 * 1.1 * 0.9, m.ComposeMoveSpeed(6f, 2.0f, 1.1f), 1e-5, "stronger buff still composes");
    }

    public static void T_Deactivate_on_every_exit_removes_only_the_contract_part()
    {
        foreach (var exit in new[] { ContractModifierExit.Resolution, ContractModifierExit.Defeat, ContractModifierExit.Restart, ContractModifierExit.Cancellation, ContractModifierExit.PathExit })
        {
            var m = new ContractStatModifier();
            m.Activate(0.9f, 0.9f);
            // a buff arrives during the contract; the base value must NOT be restored over it
            A.True(m.Deactivate(exit), "deactivate " + exit);
            A.True(!m.Active, "inactive after " + exit);
            A.Near(6 * 1.5 * 1.1, m.ComposeMoveSpeed(6f, 1.5f, 1.1f), 1e-5, "buffed speed intact after " + exit);
            A.Near(7.0, m.ComposeJumpVelocity(7f), 1e-6, "jump neutral after " + exit);
            A.True(!m.Deactivate(exit), "second deactivate is a no-op");
        }
    }

    public static void T_Can_reactivate_after_removal()
    {
        var m = new ContractStatModifier();
        m.Activate(0.9f, 0.9f); m.Deactivate(ContractModifierExit.Resolution);
        A.True(m.Activate(0.9f, 0.9f), "next minigame");
        A.Near(5.4, m.ComposeMoveSpeed(6f, 1f, 1f), 1e-5, "speed");
    }

    public static void T_Invalid_factors_are_rejected_and_change_nothing()
    {
        var m = new ContractStatModifier();
        A.Throws<ArgumentOutOfRangeException>(() => m.Activate(0f, 0.9f));
        A.Throws<ArgumentOutOfRangeException>(() => m.Activate(0.9f, -1f));
        A.Throws<ArgumentOutOfRangeException>(() => m.Activate(1.1f, 0.9f));
        A.Throws<ArgumentOutOfRangeException>(() => m.Activate(0.9f, float.NaN));
        A.True(!m.Active, "still inactive");
    }
}
