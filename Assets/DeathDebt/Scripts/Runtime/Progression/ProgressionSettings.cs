using System;
using System.Collections.Generic;
using System.Text;
using DeathDebt.Core.Progression;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>One purchasable tier of a permanent stat upgrade. Value is cumulative at this tier (not an increment).</summary>
    [Serializable]
    public class UpgradeTierSetting
    {
        [Tooltip("Wallet price of this tier, whole dollars. TEMP (not HCD-approved).")]
        [Min(1)] public long price = 1000;
        [Tooltip("Cumulative effect at this tier. Movement Speed: + fraction of base speed (0.05 = +5%). Max Health: + HP. Luck: + permanent Luck points. TEMP.")]
        [Min(0f)] public float value = 1f;
    }

    /// <summary>A permanent Contract sold in the Outer Game Loop Shop (generic ContractDefinition slot, GDD §8.5).</summary>
    [Serializable]
    public class ContractSetting
    {
        [Tooltip("Stable id saved in profiles. Never rename once players own it.")]
        public string id = "contract";
        public string displayName = "Contract";
        [TextArea] public string description = "";
        [Tooltip("Wallet price, whole dollars. TEMP (not HCD-approved).")]
        [Min(1)] public long price = 3000;
        [Tooltip("StarterCash: + carried cash at Run Start ($). ProtectionCharge: + Guard charges at Run Start (capped by the player's Guard cap).")]
        public ContractEffectType effect = ContractEffectType.StarterCash;
        [Tooltip("Effect size: dollars (StarterCash) or charges (ProtectionCharge).")]
        [Min(0)] public long magnitude = 500;
        [Tooltip("False = TEMP design definition (G3 technical acceptance only), not HCD-approved.")]
        public bool approved;
    }

    /// <summary>
    /// The Outer Game Loop Shop catalog (GDD Rev 2 §8.5): permanent stat upgrade tiers and the purchasable Contracts.
    /// Single authoritative source for shop prices and effects — edit here in the Inspector; changes apply at the next
    /// Run Start and the next shop visit. Every value is TEMP / provisional unless marked approved.
    /// </summary>
    [CreateAssetMenu(fileName = "Progression", menuName = "Death Debt/Progression (Shop Catalog)")]
    public class ProgressionSettings : ScriptableObject
    {
        [Header("Permanent stat upgrades (TEMP prices and values)")]
        [Tooltip("Movement Speed tiers: value = + fraction of base move speed (0.05 = +5%).")]
        public List<UpgradeTierSetting> movementSpeed = new List<UpgradeTierSetting>();
        [Tooltip("Maximum Health tiers: value = + Health points.")]
        public List<UpgradeTierSetting> maxHealth = new List<UpgradeTierSetting>();
        [Tooltip("Luck tiers: value = + permanent Luck points (rounded to whole points).")]
        public List<UpgradeTierSetting> luck = new List<UpgradeTierSetting>();

        [Header("Permanent Contracts (TEMP design definitions)")]
        public List<ContractSetting> contracts = new List<ContractSetting>();

        public List<UpgradeTierSetting> TiersFor(UpgradeType t)
        {
            switch (t)
            {
                case UpgradeType.MovementSpeed: return movementSpeed;
                case UpgradeType.MaxHealth: return maxHealth;
                default: return luck;
            }
        }

        public UpgradeCatalog ToUpgradeCatalog()
        {
            var c = new UpgradeCatalog();
            foreach (UpgradeType t in Enum.GetValues(typeof(UpgradeType)))
            {
                var list = new List<UpgradeTier>();
                foreach (var s in TiersFor(t)) if (s != null) list.Add(new UpgradeTier(s.price, s.value));
                c.SetTiers(t, list.ToArray());
            }
            return c;
        }

        public ContractCatalog ToContractCatalog()
        {
            var cat = new ContractCatalog();
            foreach (var s in contracts)
            {
                if (s == null || string.IsNullOrEmpty(s.id)) continue;
                cat.Add(new ContractDefinition
                {
                    Id = s.id, DisplayName = s.displayName, Description = s.description, Price = s.price, Approved = s.approved,
                    Effects = { new ContractEffect(s.effect, s.magnitude) }
                });
            }
            return cat;
        }

        public ContractSetting FindContract(string id) => contracts.Find(c => c != null && c.id == id);

        /// <summary>Human-readable problems, or an empty string.</summary>
        public string Validate()
        {
            var sb = new StringBuilder();
            foreach (UpgradeType t in Enum.GetValues(typeof(UpgradeType)))
            {
                var tiers = TiersFor(t);
                if (tiers.Count == 0) sb.AppendLine($"{t}: no tiers.");
                for (int i = 1; i < tiers.Count; i++)
                    if (tiers[i].value < tiers[i - 1].value) sb.AppendLine($"{t}: tier {i + 1} value is lower than tier {i} (values are cumulative).");
            }
            var ids = new HashSet<string>();
            foreach (var c in contracts)
            {
                if (c == null) continue;
                if (string.IsNullOrEmpty(c.id)) sb.AppendLine("A Contract has no id.");
                else if (!ids.Add(c.id)) sb.AppendLine($"Duplicate Contract id '{c.id}'.");
                if (c.effect == ContractEffectType.Custom) sb.AppendLine($"Contract '{c.id}': Custom effects have no implementation.");
            }
            return sb.ToString();
        }
    }
}
