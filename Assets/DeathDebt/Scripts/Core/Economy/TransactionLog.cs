using System.Collections.Generic;

namespace DeathDebt.Core.Economy
{
    /// <summary>Idempotency by transaction id. Insertion order is kept so a persisted log round-trips.</summary>
    public sealed class TransactionLog
    {
        readonly HashSet<string> set = new HashSet<string>();
        readonly List<string> order = new List<string>();

        public TransactionLog() { }

        public TransactionLog(IEnumerable<string> existing)
        {
            if (existing == null) return;
            foreach (var id in existing) TryRecord(id);
        }

        public int Count => order.Count;

        public bool Contains(string id) => id != null && set.Contains(id);

        /// <summary>True when the id was new and is now recorded; false when it was already present.</summary>
        public bool TryRecord(string id)
        {
            if (string.IsNullOrEmpty(id) || !set.Add(id)) return false;
            order.Add(id);
            return true;
        }

        public List<string> ToList() => new List<string>(order);
    }
}
