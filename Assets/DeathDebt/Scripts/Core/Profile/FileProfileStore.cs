using System;
using System.IO;
using System.Text;

namespace DeathDebt.Core.Profile
{
    /// <summary>
    /// GDD 10.6 atomic save: write path.tmp (flushed through to disk), replace path (previous file becomes path.bak),
    /// version field in the JSON. An unreadable file is renamed path.corrupt; load then tries path.bak, then a fresh
    /// profile. A stale path.tmp (interrupted save) is never read.
    /// <para>G3: a file that exists but cannot be opened (locked, access denied) is NOT corruption: reads are retried, and
    /// if it still can't be read the load reports <see cref="ProfileLoadOutcome.Unavailable"/> and the store refuses to
    /// save until a later load succeeds, so a fresh profile can never overwrite a good one.</para>
    /// </summary>
    public sealed class FileProfileStore : IProfileStore
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        readonly string path;
        bool writeBlocked;

        public FileProfileStore(string path) { this.path = path; }

        public string Path { get { return path; } }
        public string TempPath { get { return path + ".tmp"; } }
        public string BackupPath { get { return path + ".bak"; } }
        public string CorruptPath { get { return path + ".corrupt"; } }

        /// <summary>Attempts per file read before the file counts as unavailable.</summary>
        public int ReadAttempts { get; set; } = 3;
        /// <summary>Called between read attempts with the attempt number (1-based). Default: a short sleep.</summary>
        public Action<int> RetryDelay { get; set; } = attempt => System.Threading.Thread.Sleep(20 * attempt);

        public void Save(ProfileData data)
        {
            if (writeBlocked) throw new IOException("profile file could not be read at load; refusing to overwrite it");
            string dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            byte[] bytes = Utf8.GetBytes(ProfileJson.Serialize(data));
            using (var fs = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (File.Exists(path)) File.Replace(TempPath, path, BackupPath);
            else File.Move(TempPath, path);
        }

        public ProfileLoadResult Load()
        {
            writeBlocked = false;
            if (!File.Exists(path))
            {
                ProfileData fromBak;
                string why;
                if (File.Exists(BackupPath))
                {
                    var bakStatus = Read(BackupPath, out fromBak, out why);
                    if (bakStatus == ReadStatus.Ok)
                        return Result(fromBak, ProfileLoadOutcome.RecoveredFromBackup, "profile file missing; restored from backup", null);
                    if (bakStatus == ReadStatus.Unavailable)
                    {
                        writeBlocked = true;
                        return Result(new ProfileData(), ProfileLoadOutcome.Unavailable, "backup profile could not be opened (" + why + "); it was left untouched", null);
                    }
                }
                return Result(new ProfileData(), ProfileLoadOutcome.NewProfile, "no profile file; created a new profile", null);
            }

            ProfileData data;
            string error;
            var status = Read(path, out data, out error);
            if (status == ReadStatus.Ok)
                return Result(data, ProfileLoadOutcome.Loaded, "loaded", null);
            if (status == ReadStatus.Unavailable)
            {
                writeBlocked = true;
                return Result(new ProfileData(), ProfileLoadOutcome.Unavailable, "profile file could not be opened (" + error + "); it was left untouched", null);
            }

            string quarantined = Quarantine(path, CorruptPath);
            if (File.Exists(BackupPath))
            {
                ProfileData bak;
                string bakError;
                if (Read(BackupPath, out bak, out bakError) == ReadStatus.Ok)
                    return Result(bak, ProfileLoadOutcome.RecoveredFromBackup, "profile unreadable (" + error + "); restored from backup", quarantined);
                Quarantine(BackupPath, BackupPath + ".corrupt");
            }
            return Result(new ProfileData(), ProfileLoadOutcome.FreshAfterCorruption, "profile unreadable (" + error + "); started a new profile", quarantined);
        }

        static ProfileLoadResult Result(ProfileData d, ProfileLoadOutcome o, string msg, string quarantined)
        {
            return new ProfileLoadResult { Data = d, Outcome = o, Message = msg, QuarantinedPath = quarantined };
        }

        enum ReadStatus { Ok, Corrupt, Unavailable }

        ReadStatus Read(string file, out ProfileData data, out string error)
        {
            data = null;
            error = null;
            int attempts = Math.Max(1, ReadAttempts);
            for (int i = 1; i <= attempts; i++)
            {
                string text;
                try { text = File.ReadAllText(file, Utf8); }
                catch (IOException e) { error = e.Message; if (i < attempts && RetryDelay != null) RetryDelay(i); continue; }
                catch (UnauthorizedAccessException e) { error = e.Message; if (i < attempts && RetryDelay != null) RetryDelay(i); continue; }
                return ProfileJson.TryParse(text, out data, out error) ? ReadStatus.Ok : ReadStatus.Corrupt;
            }
            return ReadStatus.Unavailable;
        }

        // Never deletes earlier evidence (QA-G3-01): an occupied name gets a unique "<file>.<n>.corrupt" instead.
        static string Quarantine(string file, string dst)
        {
            try
            {
                if (File.Exists(dst))
                {
                    string stem = dst.Substring(0, dst.Length - ".corrupt".Length);
                    for (int n = 1; File.Exists(dst); n++) dst = stem + "." + n + ".corrupt";
                }
                File.Move(file, dst);
                return dst;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
