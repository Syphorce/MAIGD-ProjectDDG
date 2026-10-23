namespace DeathDebt.Core.Profile
{
    /// <summary>Serialized by value: append only.</summary>
    public enum ProfileLoadOutcome
    {
        Loaded,                 // primary file read fine
        NewProfile,             // no file existed: fresh profile
        RecoveredFromBackup,    // primary missing/unreadable, .bak used
        FreshAfterCorruption,   // primary (and backup) unreadable: fresh profile
        Unavailable             // G3: the file exists but could not be opened (locked/denied); left untouched, saving refused
    }

    public sealed class ProfileLoadResult
    {
        public ProfileData Data;
        public ProfileLoadOutcome Outcome;
        public string Message;
        /// <summary>Path a corrupt file was renamed to, or null.</summary>
        public string QuarantinedPath;
    }

    public interface IProfileStore
    {
        ProfileLoadResult Load();
        /// <summary>Throws System.IO.IOException (or UnauthorizedAccessException) when the save cannot complete; the committed file is then unchanged.</summary>
        void Save(ProfileData data);
    }
}
