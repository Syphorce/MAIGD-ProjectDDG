using System.Collections.Generic;
using DeathDebt.Core.Progression;

namespace DeathDebt.Core.Profile
{
    /// <summary>Plain saved profile. Written only through ProfileService (money only via EconomyService).</summary>
    [System.Serializable]
    public sealed class ProfileData
    {
        public const int CurrentSchemaVersion = 1;
        public const long StartingDebt = 1000000; // APPROVED GDD 8.4

        public int schemaVersion = CurrentSchemaVersion;
        public long debt = StartingDebt;
        public long wallet;
        public bool finalUnlocked;
        public bool finaleWon;
        public int movementSpeedTier;
        public int maxHealthTier;
        public int luckTier;
        public List<string> ownedContracts = new List<string>();
        public List<string> appliedTransactionIds = new List<string>();
        public List<string> narrativeSeen = new List<string>();

        public int GetTier(UpgradeType t)
        {
            switch (t)
            {
                case UpgradeType.MovementSpeed: return movementSpeedTier;
                case UpgradeType.MaxHealth: return maxHealthTier;
                default: return luckTier;
            }
        }

        public void SetTier(UpgradeType t, int tier)
        {
            switch (t)
            {
                case UpgradeType.MovementSpeed: movementSpeedTier = tier; break;
                case UpgradeType.MaxHealth: maxHealthTier = tier; break;
                default: luckTier = tier; break;
            }
        }

        public ProfileData Clone()
        {
            var c = (ProfileData)MemberwiseClone();
            c.ownedContracts = new List<string>(ownedContracts);
            c.appliedTransactionIds = new List<string>(appliedTransactionIds);
            c.narrativeSeen = new List<string>(narrativeSeen);
            return c;
        }
    }
}
