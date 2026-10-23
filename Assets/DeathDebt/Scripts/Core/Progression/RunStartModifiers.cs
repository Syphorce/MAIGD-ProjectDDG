using System;
using DeathDebt.Core.Profile;

namespace DeathDebt.Core.Progression
{
    public sealed class RunStartModifiers
    {
        public int MaxHealthBonus;
        public double MoveSpeedMultiplier = 1.0;
        public int PermanentLuck;
        public long StarterCash;
        public int ProtectionCharges;

        public static RunStartModifiers Compute(ProfileData profile, UpgradeCatalog upgrades, ContractCatalog contracts)
        {
            var m = new RunStartModifiers
            {
                MaxHealthBonus = (int)Math.Round(upgrades.ValueAt(UpgradeType.MaxHealth, profile.GetTier(UpgradeType.MaxHealth))),
                MoveSpeedMultiplier = 1.0 + upgrades.ValueAt(UpgradeType.MovementSpeed, profile.GetTier(UpgradeType.MovementSpeed)),
                PermanentLuck = (int)Math.Round(upgrades.ValueAt(UpgradeType.Luck, profile.GetTier(UpgradeType.Luck)))
            };
            foreach (var id in profile.ownedContracts)
            {
                var def = contracts.Find(id);
                if (def == null) continue;
                foreach (var e in def.Effects)
                {
                    if (e.Type == ContractEffectType.StarterCash) m.StarterCash += e.Magnitude;
                    else if (e.Type == ContractEffectType.ProtectionCharge) m.ProtectionCharges += (int)e.Magnitude;
                }
            }
            return m;
        }
    }
}
