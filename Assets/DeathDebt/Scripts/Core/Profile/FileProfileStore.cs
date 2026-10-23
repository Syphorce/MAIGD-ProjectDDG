using System;
using System.IO;
using System.Text;

namespace DeathDebt.Core.Profile
{
    /// <summary>
    /// GDD 10.6 atomic save: write path.tmp, replace path (previous file becomes path.bak), version field in the JSON.
    /// An unreadable file is renamed path.corrupt; load then tries path.bak, then a fresh profile.
    /// A stale path.tmp (interrupted save) is never read.
    /// </summary>
    public sealed class FileProfileStore : IProfileStore
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        readonly string path;

        public FileProfileStore(string path) { this.path = path; }

        public string Path { get { return path; } }
        public string TempPath { get { return path + ".tmp"; } }
        public string BackupPath { get { return path + ".bak"; } }
        public string CorruptPath { get { return path + ".corrupt"; } }

        public void Save(ProfileData data)
        {
            string dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(TempPath, ProfileJson.Serialize(data), Utf8);
            if (File.Exists(path)) File.Replace(TempPath, path, BackupPath);
            else File.Move(TempPath, path);
        }

        public ProfileLoadResult Load()
        {
            if (!File.Exists(path))
            {
                ProfileData fromBak;
                string why;
                if (File.Exists(BackupPath) && TryRead(BackupPath, out fromBak, out why))
                    return Result(fromBak, ProfileLoadOutcome.RecoveredFromBackup, "profile file missing; restored from backup", null);
                return Result(new ProfileData(), ProfileLoadOutcome.NewProfile, "no profile file; created a new profile", null);
            }

            ProfileData data;
            string error;
            if (TryRead(path, out data, out error))
                return Result(data, ProfileLoadOutcome.Loaded, "loaded", null);

            string quarantined = Quarantine(path, CorruptPath);
            if (File.Exists(BackupPath))
            {
                ProfileData bak;
                string bakError;
                if (TryRead(BackupPath, out bak, out bakError))
                    return Result(bak, ProfileLoadOutcome.RecoveredFromBackup, "profile unreadable (" + error + "); restored from backup", quarantined);
                Quarantine(BackupPath, BackupPath + ".corrupt");
            }
            return Result(new ProfileData(), ProfileLoadOutcome.FreshAfterCorruption, "profile unreadable (" + error + "); started a new profile", quarantined);
        }

        static ProfileLoadResult Result(ProfileData d, ProfileLoadOutcome o, string msg, string quarantined)
        {
            return new ProfileLoadResult { Data = d, Outcome = o, Message = msg, QuarantinedPath = quarantined };
        }

        static bool TryRead(string file, out ProfileData data, out string error)
        {
            data = null;
            try
            {
                return ProfileJson.TryParse(File.ReadAllText(file, Utf8), out data, out error);
            }
            catch (IOException e) { error = e.Message; return false; }
            catch (UnauthorizedAccessException e) { error = e.Message; return false; }
        }

        static string Quarantine(string file, string dst)
        {
            try
            {
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(file, dst);
                return dst;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
