using System;
using System.IO;
using DeathDebt.Core.Economy;

namespace DeathDebt.Core.Profile
{
    /// <summary>
    /// Sole writer of saved profile data. Commit applies a change to a copy, saves it, and only then swaps it in,
    /// so a failed save leaves the in-memory profile unchanged. Profile-scoped transaction ids are persisted with it.
    /// <para>G3 commit contract: a commit is acknowledged (returns) only after the store has durably saved it; the in-memory
    /// profile never runs ahead of the file. A failing save is retried <see cref="SaveAttempts"/> times; if it still fails the
    /// commit throws, nothing changes, and the caller keeps the transaction (same id) to retry later. Duplicate ids are
    /// recorded with the data, so a retried or replayed commit applies at most once — also across relaunch.</para>
    /// </summary>
    public sealed class ProfileService
    {
        readonly IProfileStore store;
        ProfileData current = new ProfileData();
        TransactionLog applied = new TransactionLog();

        public ProfileService(IProfileStore store) { this.store = store; }

        public ProfileLoadResult LastLoad { get; private set; }

        /// <summary>Total save attempts per commit (bounded retry for transient locks / I/O errors).</summary>
        public int SaveAttempts { get; set; } = 3;
        /// <summary>Called between save attempts with the attempt number (1-based). Default: a short sleep (≤ ~60 ms total).</summary>
        public Action<int> RetryDelay { get; set; } = attempt => System.Threading.Thread.Sleep(10 * attempt);
        /// <summary>Message of the last failed save, or null after a successful one.</summary>
        public string LastSaveError { get; private set; }
        /// <summary>Successful durable saves this session (diagnostics).</summary>
        public int SavesCompleted { get; private set; }
        /// <summary>False when the load could not open an existing file; every save is refused until a later Load succeeds.</summary>
        public bool IsAvailable { get { return LastLoad == null || LastLoad.Outcome != ProfileLoadOutcome.Unavailable; } }

        public long Debt { get { return current.debt; } }
        public long Wallet { get { return current.wallet; } }
        public bool FinalUnlocked { get { return current.finalUnlocked; } }
        public bool FinaleWon { get { return current.finaleWon; } }

        /// <summary>Copy of the profile; mutate only through Commit.</summary>
        public ProfileData Snapshot() { return current.Clone(); }

        public bool HasTransaction(string id) { return applied.Contains(id); }

        public ProfileLoadResult Load()
        {
            var r = store.Load();
            current = r.Data;
            applied = new TransactionLog(current.appliedTransactionIds);
            LastLoad = r;
            return r;
        }

        /// <summary>Persists the current profile unchanged (e.g. right after a fresh Load). Throws if the save fails.</summary>
        public void Save() { SaveWithRetry(current); }

        /// <summary>
        /// Applies <paramref name="change"/>, records <paramref name="transactionId"/> (if any) and saves durably, retrying a
        /// failing save. Throws IOException / UnauthorizedAccessException if every attempt fails; the profile is then unchanged.
        /// </summary>
        public void Commit(string transactionId, Action<ProfileData> change)
        {
            var next = current.Clone();
            change(next);
            if (!string.IsNullOrEmpty(transactionId)) next.appliedTransactionIds.Add(transactionId);
            SaveWithRetry(next);
            current = next;
            applied.TryRecord(transactionId);
        }

        void SaveWithRetry(ProfileData data)
        {
            int attempts = Math.Max(1, SaveAttempts);
            for (int i = 1; ; i++)
            {
                try
                {
                    store.Save(data);
                    LastSaveError = null;
                    SavesCompleted++;
                    return;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    LastSaveError = e.Message;
                    if (i >= attempts) throw;
                    if (RetryDelay != null) RetryDelay(i);
                }
            }
        }

        public void MarkNarrativeSeen(string flag)
        {
            if (current.narrativeSeen.Contains(flag)) return;
            Commit(null, d => d.narrativeSeen.Add(flag));
        }

        public bool HasSeen(string flag) { return current.narrativeSeen.Contains(flag); }
    }
}
