using System;
using System.IO;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;

namespace DeathDebt.Tests.Core
{
    /// <summary>Test helper: a profile file in a temp folder plus services over it. Relaunch() = new service instances over the same file.</summary>
    public sealed class EconomyTestEnv
    {
        public readonly string Dir;
        public readonly string ProfilePath;
        public readonly EconomyConfig Config;
        public ProfileService Profile;
        public EconomyService Eco;
        public readonly UpgradeCatalog Upgrades = UpgradeCatalog.CreateTemp();
        public readonly ContractCatalog Contracts = ContractCatalog.CreateTemp();
        int counter;

        public EconomyTestEnv(EconomyConfig config = null)
        {
            Dir = Path.Combine(Path.GetTempPath(), "dd_core_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            ProfilePath = Path.Combine(Dir, "profile.json");
            Config = config ?? new EconomyConfig();
            Relaunch();
        }

        public void Relaunch()
        {
            Profile = new ProfileService(new FileProfileStore(ProfilePath));
            Profile.Load();
            Eco = new EconomyService(Profile, Upgrades, Contracts, Config);
        }

        public string Id() { counter++; return "tx" + counter; }

        /// <summary>Arrange helper: sets profile fields directly (bypasses the economy on purpose).</summary>
        public void Arrange(Action<ProfileData> change) { Profile.Commit(null, change); }

        public EconomyTestEnv StartRun(string runId = "run1")
        {
            Eco.StartRun(runId);
            return this;
        }

        public void Cleanup()
        {
            try { Directory.Delete(Dir, true); } catch (IOException) { }
        }
    }
}
