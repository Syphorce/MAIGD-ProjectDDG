using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.Contestants
{
    // TNC-A7 WP1 - pure rule helpers (no UnityEngine; L1-tested in Npc008Tests). Every number here is TEMP / provisional
    // (not HCD-approved) and is tunable through parameters.

    /// <summary>
    /// Chest value table: $500..$50,000 in $500 steps (100 values, index k = 1..100), weights w_k = r^(k-1).
    /// TEMP r = 0.955. Computed for r = 0.955: P($500) = 0.045455 (4.55%), P($50,000) = 0.000476 (0.0476%, about 1 in 2,100) per chest;
    /// at least one $50,000 in 10 draws = 0.004753 (0.475%).
    /// </summary>
    public sealed class ChestValueTable
    {
        public const long MinValue = 500, MaxValue = 50000, Step = 500;
        public const int Count = 100;
        public const double DefaultRatio = 0.955; // TEMP

        readonly long[] values = new long[Count];
        readonly double[] weights = new double[Count];
        readonly double[] cumulative = new double[Count];
        readonly double total;

        public ChestValueTable(double ratio = DefaultRatio)
        {
            if (!(ratio > 0.0)) throw new ArgumentOutOfRangeException(nameof(ratio));
            double acc = 0, w = 1;
            for (int i = 0; i < Count; i++)
            {
                values[i] = MinValue + i * Step;
                weights[i] = w;
                acc += w;
                cumulative[i] = acc;
                w *= ratio;
            }
            total = acc;
        }

        public IReadOnlyList<long> Values => values;

        static int IndexOf(long value)
        {
            if (value < MinValue || value > MaxValue || value % Step != 0) return -1;
            return (int)(value / Step) - 1;
        }

        /// <summary>Per-chest probability of a value; 0 for values not in the table.</summary>
        public double Probability(long value)
        {
            int i = IndexOf(value);
            return i < 0 ? 0.0 : weights[i] / total;
        }

        /// <summary>Inverse-CDF draw on the cumulative weights.</summary>
        public long Draw(Random rng)
        {
            double u = rng.NextDouble() * total;
            int lo = 0, hi = Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (u < cumulative[mid]) hi = mid; else lo = mid + 1;
            }
            return values[lo];
        }

        /// <summary>P(value appears at least once in <paramref name="draws"/> independent draws) = 1-(1-p)^draws.</summary>
        public double ProbabilityAtLeastOnce(long value, int draws)
        {
            if (draws <= 0) return 0.0;
            double p = Probability(value);
            return 1.0 - Math.Pow(1.0 - p, draws);
        }

        /// <summary>Seeded independent draws with replacement.</summary>
        public long[] DrawMany(int seed, int count)
        {
            var rng = new Random(seed);
            var r = new long[Math.Max(0, count)];
            for (int i = 0; i < r.Length; i++) r[i] = Draw(rng);
            return r;
        }
    }

    /// <summary>Cash ranking entry.</summary>
    public sealed class Entry
    {
        public string id;
        public long cash;
        public int stableOrder;
        public Entry() { }
        public Entry(string id, long cash, int stableOrder) { this.id = id; this.cash = cash; this.stableOrder = stableOrder; }
    }

    /// <summary>Ranks by cash desc; ties by previous rank (present ids first, lower index first), then stableOrder asc.</summary>
    public static class CashRanking
    {
        public static List<string> Rank(IList<Entry> entries, IReadOnlyList<string> previousOrder)
        {
            var prev = new Dictionary<string, int>();
            if (previousOrder != null)
                for (int i = 0; i < previousOrder.Count; i++)
                    if (previousOrder[i] != null && !prev.ContainsKey(previousOrder[i])) prev[previousOrder[i]] = i;
            var list = new List<Entry>(entries);
            list.Sort((a, b) =>
            {
                int c = b.cash.CompareTo(a.cash);
                if (c != 0) return c;
                int pa = prev.TryGetValue(a.id, out var x) ? x : int.MaxValue;
                int pb = prev.TryGetValue(b.id, out var y) ? y : int.MaxValue;
                c = pa.CompareTo(pb);
                if (c != 0) return c;
                return a.stableOrder.CompareTo(b.stableOrder);
            });
            var ids = new List<string>(list.Count);
            foreach (var e in list) ids.Add(e.id);
            return ids;
        }
    }

    /// <summary>
    /// Crown (leader) / horns (last place) markers with incumbent hysteresis (no flicker on ties).
    /// Rules: all cash equal (incl. the all-tied start) -> no markers and incumbents cleared; fewer than 2 contestants -> none
    /// (a lone eligible contestant gets no marker); incumbent leader keeps the crown while its cash >= every other and loses it
    /// only when strictly overtaken; with no incumbent the crown goes to the unique max (tied max -> null). Horns mirrored with
    /// the unique min. Leader and last are never the same id.
    /// </summary>
    public sealed class CashMarkers
    {
        string leader, last;
        public string Leader => leader;
        public string Last => last;

        public void Reset() { leader = null; last = null; }

        public (string leaderId, string lastId) Update(IList<Entry> entries)
        {
            if (entries == null || entries.Count < 2) { Reset(); return (null, null); }
            long max = long.MinValue, min = long.MaxValue;
            foreach (var e in entries) { if (e.cash > max) max = e.cash; if (e.cash < min) min = e.cash; }
            // A7 reconciliation §5: an all-tied START (no incumbent) shows no marker; an incumbent keeps its marker through any tie
            // (including a momentary all-tied field) until strictly overtaken. Resolve() gives exactly that for max == min.
            leader = Resolve(entries, leader, max);
            last = Resolve(entries, last, min);
            if (leader != null && leader == last) last = null; // defensive; cannot occur when max > min
            return (leader, last);
        }

        static string Resolve(IList<Entry> entries, string incumbent, long extreme)
        {
            if (incumbent != null)
                foreach (var e in entries)
                    if (e.id == incumbent) { if (e.cash == extreme) return incumbent; break; }
            string unique = null; int n = 0;
            foreach (var e in entries) if (e.cash == extreme) { unique = e.id; n++; }
            return n == 1 ? unique : null;
        }
    }

    /// <summary>Stage slot for contract rotation.</summary>
    public sealed class StageSlot
    {
        public int index;
        public string objectiveType;
        public bool isFinale;
        public StageSlot() { }
        public StageSlot(int index, string objectiveType, bool isFinale = false) { this.index = index; this.objectiveType = objectiveType; this.isFinale = isFinale; }
    }

    /// <summary>Contract option; excludedObjectiveTypes lists objective types it cannot be offered on (e.g. CC-05 excludes "Survival").</summary>
    public sealed class ContractOption
    {
        public string id;
        public HashSet<string> excludedObjectiveTypes = new HashSet<string>();
        public ContractOption() { }
        public ContractOption(string id, params string[] excluded) { this.id = id; if (excluded != null) foreach (var s in excluded) excludedObjectiveTypes.Add(s); }
        public bool EligibleFor(string objectiveType) => objectiveType == null || !excludedObjectiveTypes.Contains(objectiveType);
    }

    /// <summary>
    /// Seeded contract rotation. One id per slot (null for the finale or when nothing is eligible). Preference tiers per slot:
    /// avoid the previous slot's id AND the previous run's id for this index; else avoid only the adjacent repeat; else avoid only
    /// the previous-run repeat; else any eligible (a single valid choice is simply repeated). Within a tier, least-used so far,
    /// then a seeded random tiebreak. Deterministic for a given seed and inputs.
    /// </summary>
    public static class ContractRotation
    {
        public static List<string> Plan(int seed, IList<StageSlot> slots, IList<ContractOption> catalog, IList<string> previousRunPlan)
        {
            var rng = new Random(seed);
            var usage = new Dictionary<string, int>();
            foreach (var c in catalog) usage[c.id] = 0;
            var plan = new List<string>(slots.Count);
            string prevSlotId = null;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                string chosen = null;
                if (!slot.isFinale)
                {
                    var eligible = new List<string>();
                    foreach (var c in catalog) if (c.EligibleFor(slot.objectiveType)) eligible.Add(c.id);
                    string prevRun = (previousRunPlan != null && i < previousRunPlan.Count) ? previousRunPlan[i] : null;
                    var pool = Filter(eligible, prevSlotId, prevRun);
                    if (pool.Count == 0) pool = Filter(eligible, prevSlotId, null);
                    if (pool.Count == 0) pool = Filter(eligible, null, prevRun);
                    if (pool.Count == 0) pool = eligible;
                    if (pool.Count > 0)
                    {
                        int best = int.MaxValue;
                        foreach (var id in pool) best = Math.Min(best, usage[id]);
                        var ties = new List<string>();
                        foreach (var id in pool) if (usage[id] == best) ties.Add(id);
                        chosen = ties[rng.Next(ties.Count)];
                        usage[chosen]++;
                    }
                }
                plan.Add(chosen);
                prevSlotId = chosen;
            }
            return plan;
        }

        static List<string> Filter(List<string> ids, string a, string b)
        {
            var r = new List<string>();
            foreach (var id in ids) if (id != a && id != b) r.Add(id);
            return r;
        }
    }

    /// <summary>Staggered platform-gap cannon schedule. Cannon i first fires at baseDelay + offsets[i], then every interval.</summary>
    public sealed class CannonPhaseSchedule
    {
        readonly float interval;
        readonly float[] offsets;

        public CannonPhaseSchedule(float interval, float[] offsets)
        {
            if (!(interval > 0f)) throw new ArgumentOutOfRangeException(nameof(interval));
            this.interval = interval;
            this.offsets = (float[])offsets.Clone();
        }

        /// <summary>TEMP: interval 2.0 s, offsets 0 / 0.5 / 1.0 / 1.5 s.</summary>
        public static CannonPhaseSchedule A7PlatformGap() => new CannonPhaseSchedule(2.0f, new[] { 0f, 0.5f, 1.0f, 1.5f });

        public int CannonCount => offsets.Length;
        public float Interval => interval;

        public float FirstShotDelay(int cannon, float baseDelay) => baseDelay + offsets[cannon];

        public IEnumerable<float> FireTimes(int cannon, float baseDelay, float until)
        {
            float first = FirstShotDelay(cannon, baseDelay);
            for (int n = 0; ; n++)
            {
                float t = first + n * interval;
                if (t > until) yield break;
                yield return t;
            }
        }

        /// <summary>Index of the cannon firing at time t (within tolerance), or -1.</summary>
        public int CannonFiringAt(float t, float baseDelay, float tolerance)
        {
            for (int c = 0; c < offsets.Length; c++)
            {
                float x = t - FirstShotDelay(c, baseDelay);
                if (x < -tolerance) continue;
                float n = (float)Math.Round(Math.Max(0f, x) / interval);
                if (Math.Abs(x - n * interval) <= tolerance) return c;
            }
            return -1;
        }

        /// <summary>Alternating low/high starting low: cannons 0,2 low; 1,3 high.</summary>
        public bool IsLowShot(int cannon) => (cannon & 1) == 0;
    }

    /// <summary>Race phase/deadline consistency helpers (TEMP values supplied by the caller).</summary>
    public static class RaceTiming
    {
        /// <summary>Returns null when consistent, else the first error message.</summary>
        public static string Validate(float[] phaseSeconds, float totalSeconds, float[] deadlines, float warningSeconds)
        {
            if (phaseSeconds == null || phaseSeconds.Length == 0) return "no phases";
            if (deadlines == null) return "no deadlines";
            float sum = 0f;
            foreach (var p in phaseSeconds) sum += p;
            if (Math.Abs(sum - totalSeconds) > 0.01f) return "phase sum " + sum + " != total " + totalSeconds;
            if (deadlines.Length != phaseSeconds.Length) return "deadline count " + deadlines.Length + " != phase count " + phaseSeconds.Length;
            for (int i = 1; i < deadlines.Length; i++)
                if (!(deadlines[i] > deadlines[i - 1])) return "deadlines not strictly increasing at index " + i;
            if (Math.Abs(deadlines[deadlines.Length - 1] - totalSeconds) > 0.01f) return "last deadline != total";
            for (int i = 0; i < deadlines.Length; i++)
                if (deadlines[i] - warningSeconds < 1f) return "deadline " + i + " minus warning < 1 s";
            return null;
        }

        /// <summary>Scales proportionally, rounds to 0.5 s; the last deadline is forced to newTotal.</summary>
        public static float[] ScaledDeadlines(float[] baseDeadlines, float baseTotal, float newTotal)
        {
            var r = new float[baseDeadlines.Length];
            for (int i = 0; i < r.Length; i++)
                r[i] = (float)(Math.Round(baseDeadlines[i] * (double)newTotal / baseTotal * 2.0, MidpointRounding.AwayFromZero) / 2.0);
            if (r.Length > 0) r[r.Length - 1] = newTotal;
            return r;
        }

        public static float[] PhasesFromDeadlines(float[] deadlines)
        {
            var r = new float[deadlines.Length];
            float prev = 0f;
            for (int i = 0; i < r.Length; i++) { r[i] = deadlines[i] - prev; prev = deadlines[i]; }
            return r;
        }
    }

    /// <summary>Time-driven notification queue with coalescing by key. Lifetime is clamped to 3 s (TEMP cap).</summary>
    public sealed class NotificationQueue
    {
        public sealed class Item
        {
            public string Key, Text, Kind;
            public float Born;
            public float Alpha;
        }

        readonly int maxLines;
        readonly float lifetime, fade;
        readonly List<Item> items = new List<Item>();

        public NotificationQueue(int maxLines = 4, float lifetime = 3f, float fadeSeconds = 0.6f)
        {
            this.maxLines = Math.Max(1, maxLines);
            this.lifetime = Math.Min(3f, Math.Max(0.01f, lifetime));
            fade = Math.Min(Math.Max(0f, fadeSeconds), this.lifetime);
        }

        public float Lifetime => lifetime;

        public void Push(string key, string text, float now, string kind)
        {
            Prune(now);
            if (key != null)
                foreach (var it in items)
                    if (it.Key == key) { it.Text = text; it.Kind = kind; it.Born = now; return; }
            items.Add(new Item { Key = key, Text = text, Kind = kind, Born = now, Alpha = 1f });
            while (items.Count > maxLines) items.RemoveAt(0);
        }

        void Prune(float now) { items.RemoveAll(i => now - i.Born >= lifetime); }

        public IReadOnlyList<Item> Visible(float now)
        {
            Prune(now);
            foreach (var it in items)
            {
                float age = now - it.Born;
                float fadeStart = lifetime - fade;
                it.Alpha = (age <= fadeStart || fade <= 0f) ? 1f : Math.Max(0f, 1f - (age - fadeStart) / fade);
            }
            return items;
        }
    }

    /// <summary>Per-run card economy percentages (no Unity types).</summary>
    public sealed class CardEconomyModifiers
    {
        public float cashPickupPercent, treasurePercent, contractPercent;
        /// <summary>TNC-FINAL-001 (TEMP): movement (percent on the human's jump height / slide boost+max / run+sprint speed) and mining
        /// (percent on dig rate; whole extra blocks per dig action). Written by the card effect application, reset every run.</summary>
        public float jumpPercent, slidePercent, runPercent, miningSpeedPercent;
        public int extraBlocks;
        public void Reset()
        {
            cashPickupPercent = 0f; treasurePercent = 0f; contractPercent = 0f;
            jumpPercent = 0f; slidePercent = 0f; runPercent = 0f; miningSpeedPercent = 0f; extraBlocks = 0;
        }
    }

    public static class EconomyBoosts
    {
        /// <summary>base * (1 + percent/100) rounded to the nearest $100 (TEMP; half rounds up). Negative percent treated as 0.</summary>
        public static long Apply(long baseValue, float percent)
        {
            double p = Math.Max(0f, percent);
            double v = baseValue * (1.0 + p / 100.0);
            return (long)(Math.Round(v / 100.0, MidpointRounding.AwayFromZero) * 100.0);
        }
    }
}
