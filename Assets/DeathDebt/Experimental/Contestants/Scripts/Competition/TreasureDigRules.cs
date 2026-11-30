using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 Workstream A (P0-C) — pure Treasure Dig rules (no UnityEngine; L1-tested in Npc007Tests).
    /// <list type="bullet">
    /// <item>The field is a grid of removable blocks: <c>cols × rows × layers</c>; layer 0 is the TOP (topsoil), the last layer the deepest.</item>
    /// <item>A chest occupies one cell (it replaces that block). It is <b>discovered</b> when every cell above it in its column is removed
    /// (its top face exposed). Discovery is NOT acquisition: a chest is <b>claimable</b> only after an arm delay, and is then credited to
    /// the first contestant who completes a hold within range — never automatically to whoever removed the last covering block.</item>
    /// <item>Placement is seeded (reproducible), one chest per column, at least one per depth band when possible, never on the outer ring.</item>
    /// <item>Every value is TEMP (HCD tuning) and lives in <see cref="Level02Config"/>.</item>
    /// </list>
    /// </summary>
    public sealed class TreasureDigRules
    {
        public readonly int cols, rows, layers;
        readonly bool[] removed;
        public readonly List<Chest> chests = new List<Chest>();

        public sealed class Chest
        {
            public int id, col, row, layer;
            public long reward;
            public bool discovered;
            public float discoveredAt = -1f;
            public string claimedBy;
            public bool Claimed => !string.IsNullOrEmpty(claimedBy);
        }

        public TreasureDigRules(int cols, int rows, int layers)
        {
            if (cols < 3 || rows < 3 || layers < 1) throw new ArgumentException("field too small");
            this.cols = cols; this.rows = rows; this.layers = layers;
            removed = new bool[cols * rows * layers];
        }

        public int CellCount => removed.Length;
        public int Index(int c, int r, int l) => (l * rows + r) * cols + c;
        public void Coords(int idx, out int c, out int r, out int l) { c = idx % cols; r = idx / cols % rows; l = idx / (cols * rows); }
        public bool InField(int c, int r, int l) => c >= 0 && c < cols && r >= 0 && r < rows && l >= 0 && l < layers;
        public bool IsRemoved(int idx) => removed[idx];
        public int RemovedCount { get; private set; }

        public Chest ChestAt(int c, int r, int l) { foreach (var k in chests) if (k.col == c && k.row == r && k.layer == l) return k; return null; }
        public bool IsChestCell(int idx) { Coords(idx, out var c, out var r, out var l); return ChestAt(c, r, l) != null; }

        /// <summary>A block may be dug when it exists, is not a chest, and nothing lies on top of it (the cell above is removed or it is the top layer).</summary>
        public bool CanDig(int idx)
        {
            if (idx < 0 || idx >= removed.Length || removed[idx] || IsChestCell(idx)) return false;
            Coords(idx, out var c, out var r, out var l);
            return l == 0 || removed[Index(c, r, l - 1)];
        }

        /// <summary>The topmost diggable block of a column, or -1 (column dug out / down to a chest).</summary>
        public int TopDiggable(int c, int r)
        {
            for (int l = 0; l < layers; l++)
            {
                int i = Index(c, r, l);
                if (removed[i]) continue;
                return CanDig(i) ? i : -1;
            }
            return -1;
        }

        /// <summary>Surface height of a column in blocks above the field base (layers − removed depth from the top, a chest counts as solid).</summary>
        public int SurfaceLayers(int c, int r)
        {
            for (int l = 0; l < layers; l++) if (!removed[Index(c, r, l)]) return layers - l;
            return 0;
        }

        /// <summary>Removes a block once. Returns the chests newly discovered by this removal (usually none).</summary>
        public List<Chest> Remove(int idx, float now)
        {
            var found = new List<Chest>();
            if (!CanDig(idx)) return found;
            removed[idx] = true; RemovedCount++;
            Coords(idx, out var c, out var r, out var l);
            var below = l + 1 < layers ? ChestAt(c, r, l + 1) : null;
            if (below != null && !below.discovered) { below.discovered = true; below.discoveredAt = now; found.Add(below); }
            return found;
        }

        public bool Claimable(Chest k, float now, float armDelay) => k != null && k.discovered && !k.Claimed && now - k.discoveredAt >= armDelay;

        /// <summary>Credits the chest to exactly one claimant. False for any later or ineligible attempt.</summary>
        public bool TryClaim(Chest k, string who, float now, float armDelay)
        {
            if (string.IsNullOrEmpty(who) || !Claimable(k, now, armDelay)) return false;
            k.claimedBy = who;
            return true;
        }

        /// <summary>Seeded chest placement: distinct columns, never on the outer ring, depth spread over layers 1..layers-1 (never the top
        /// layer: a chest must be dug for). Reward grows with depth (<paramref name="rewardByLayer"/>[layer], clamped).</summary>
        public void PlaceChests(int count, int seed, IList<long> rewardByLayer)
        {
            chests.Clear();
            var rng = new Random(seed);
            var cand = new List<(int c, int r)>();
            for (int r = 1; r < rows - 1; r++) for (int c = 1; c < cols - 1; c++) cand.Add((c, r));
            for (int i = cand.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (cand[i], cand[j]) = (cand[j], cand[i]); }
            int minLayer = layers > 1 ? 1 : 0;
            for (int i = 0; i < count && i < cand.Count; i++)
            {
                int span = layers - minLayer;
                int l = minLayer + (span <= 1 ? 0 : i % span == 0 ? span - 1 : rng.Next(span)); // the first chest always deepest band
                long rew = rewardByLayer == null || rewardByLayer.Count == 0 ? 0 : rewardByLayer[Math.Min(l, rewardByLayer.Count - 1)];
                chests.Add(new Chest { id = i + 1, col = cand[i].c, row = cand[i].r, layer = l, reward = rew });
            }
        }

        public int Discovered { get { int n = 0; foreach (var k in chests) if (k.discovered) n++; return n; } }
        public int ClaimedCount { get { int n = 0; foreach (var k in chests) if (k.Claimed) n++; return n; } }
    }
}
