using System;
using DeathDebt.Core.Economy;

namespace DeathDebt.Core.Profile
{
    /// <summary>
    /// Sole writer of saved profile data. Commit applies a change to a copy, saves it, and only then swaps it in,
    /// so a failed save leaves the in-memory profile unchanged. Profile-scoped transaction ids are persisted with it.
    /// </summary>
    public sealed class ProfileService
    {
        readonly IProfileStore store;
        ProfileData current = new ProfileData();
        TransactionLog applied = new TransactionLog();

        public ProfileService(IProfileStore store) { this.store = store; }

        public ProfileLoadResult LastLoad { get; private set; }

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

        /// <summary>Persists the current profile unchanged (e.g. right after a fresh Load).</summary>
        public void Save() { store.Save(current); }

        /// <summary>Applies <paramref name="change"/>, records <paramref name="transactionId"/> (if any) and saves. Throws if the save fails.</summary>
        public void Commit(string transactionId, Action<ProfileData> change)
        {
            var next = current.Clone();
            change(next);
            if (!string.IsNullOrEmpty(transactionId)) next.appliedTransactionIds.Add(transactionId);
            store.Save(next);
            current = next;
            applied.TryRecord(transactionId);
        }

        public void MarkNarrativeSeen(string flag)
        {
            if (current.narrativeSeen.Contains(flag)) return;
            Commit(null, d => d.narrativeSeen.Add(flag));
        }

        public bool HasSeen(string flag) { return current.narrativeSeen.Contains(flag); }
    }
}
