using System.Collections.Generic;

namespace DeathDebt.Core.Progression
{
    public enum ContractEffectType { StarterCash, ProtectionCharge, Custom }

    public sealed class ContractEffect
    {
        public ContractEffectType Type;
        public long Magnitude;
        public string CustomKey;
        public ContractEffect(ContractEffectType type, long magnitude, string customKey = null)
        { Type = type; Magnitude = magnitude; CustomKey = customKey; }
    }

    /// <summary>Generic permanent-contract slot (GDD 8.5). Behavior is data; services never special-case an id.</summary>
    public sealed class ContractDefinition
    {
        public string Id;
        public string DisplayName;
        public string Description;
        public long Price;
        /// <summary>False = TEMP placeholder, not HCD-approved.</summary>
        public bool Approved;
        public List<ContractEffect> Effects = new List<ContractEffect>();
    }

    public sealed class ContractCatalog
    {
        readonly List<ContractDefinition> list = new List<ContractDefinition>();
        public IList<ContractDefinition> All { get { return list; } }
        public void Add(ContractDefinition c) { list.Add(c); }

        public ContractDefinition Find(string id)
        {
            foreach (var c in list) if (c.Id == id) return c;
            return null;
        }

        public static ContractCatalog CreateTemp()
        {
            var cat = new ContractCatalog();
            cat.Add(new ContractDefinition // TEMP (not HCD-approved)
            {
                Id = "temp_contract_starter_cash", DisplayName = "TEMP Starter Stash",
                Description = "TEMP placeholder: start each run with carried cash.",
                Price = 3000, Approved = false,
                Effects = { new ContractEffect(ContractEffectType.StarterCash, 500) }
            });
            cat.Add(new ContractDefinition // TEMP (not HCD-approved)
            {
                Id = "temp_contract_protection", DisplayName = "TEMP Protection Clause",
                Description = "TEMP placeholder: start each run with one protection charge.",
                Price = 6000, Approved = false,
                Effects = { new ContractEffect(ContractEffectType.ProtectionCharge, 1) }
            });
            return cat;
        }
    }
}
