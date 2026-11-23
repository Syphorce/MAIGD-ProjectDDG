using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S03 H15: the deterministic tile order used by Lab TRIGGER / STEP and the optional lab Sequence mode (H15.P13).
    /// Built at every reset from the seed: authored order (tile index order, i.e. along the route) or a Fisher–Yates shuffle
    /// driven by <c>System.Random(seed)</c>. Same seed + same tile count = same order on every machine (System.Random with an
    /// explicit seed is deterministic across runs of the same .NET runtime). Engine-free.
    /// </summary>
    public sealed class CrumbleSequence
    {
        readonly int[] order;
        int cursor;

        public int Seed { get; private set; }
        public bool Shuffled { get; private set; }
        public int Count { get { return order.Length; } }
        /// <summary>Index into <see cref="Order"/> of the next candidate.</summary>
        public int Cursor { get { return cursor; } }
        public IReadOnlyList<int> Order { get { return order; } }

        public CrumbleSequence(int count, int seed, bool shuffle)
        {
            if (count < 0) count = 0;
            order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            Seed = seed;
            Shuffled = shuffle;
            if (shuffle && count > 1)
            {
                var rng = new Random(seed);
                for (int i = count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
                }
            }
            cursor = 0;
        }

        /// <summary>
        /// The next tile (in order, starting at the cursor, wrapping once) for which <paramref name="eligible"/> is true.
        /// Advances the cursor past it. Returns -1 (cursor unchanged) when no tile is eligible.
        /// </summary>
        public int Next(Func<int, bool> eligible)
        {
            int n = order.Length;
            for (int k = 0; k < n; k++)
            {
                int pos = (cursor + k) % n;
                int tile = order[pos];
                if (eligible == null || eligible(tile))
                {
                    cursor = (pos + 1) % n;
                    return tile;
                }
            }
            return -1;
        }

        /// <summary>The tile <see cref="Next"/> would return, without advancing.</summary>
        public int Peek(Func<int, bool> eligible)
        {
            int n = order.Length;
            for (int k = 0; k < n; k++)
            {
                int tile = order[(cursor + k) % n];
                if (eligible == null || eligible(tile)) return tile;
            }
            return -1;
        }
    }
}
