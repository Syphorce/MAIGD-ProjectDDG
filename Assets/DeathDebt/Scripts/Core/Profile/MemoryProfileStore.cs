namespace DeathDebt.Core.Profile
{
    /// <summary>
    /// Profile kept in memory only (G2: committed debt changes survive between runs of one session; saving to disk is G3).
    /// Load returns a copy of what was last saved, or a fresh profile.
    /// </summary>
    public sealed class MemoryProfileStore : IProfileStore
    {
        ProfileData saved;

        public ProfileLoadResult Load()
        {
            if (saved == null) return new ProfileLoadResult { Data = new ProfileData(), Outcome = ProfileLoadOutcome.NewProfile };
            return new ProfileLoadResult { Data = saved.Clone(), Outcome = ProfileLoadOutcome.Loaded };
        }

        public void Save(ProfileData data) { saved = data.Clone(); }
    }
}
