using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>H10 tile-to-group map (EXP-01 README §6.2, tuning H10.P13).</summary>
    public enum PulseFloorPattern
    {
        /// <summary>L1 learnable setup: group = column mod 3 (two hot columns, four safe columns).</summary>
        L1_Stripes = 0,
        /// <summary>E1 escalation: group = (column − row) mod 3 (diagonal chains, the safe strip zig-zags).</summary>
        E1_Diagonal = 1,
        /// <summary>Authored map (one string per row, see <see cref="PulseFloorGrid.Create"/>). Still has to pass the safe-route rules.</summary>
        Custom = 2
    }

    /// <summary>
    /// TNC-LEP-003 S03 H10 Pulse Floor: the grid, its tile groups and the safe-route analysis. Pure logic (no UnityEngine).
    /// <para>Local frame (metres): +Z = travel (row A = 0 is the entry side), +X = the player's right. Cell (row r, column c)
    /// covers x ∈ [c·T − W/2, (c+1)·T − W/2], z ∈ [r·T, (r+1)·T], W = columns·T. The entry landing is z &lt; 0 and the exit
    /// landing is z &gt; rows·T; both are always treated as safe walkable floor (they carry no hit volume).</para>
    /// <para>Cell names follow the EXP-01 package: row letter A.. + column number 1.., e.g. "C4".</para>
    /// </summary>
    public sealed class PulseFloorGrid
    {
        /// <summary>Group value of a blocked cell (cover pylon / no tile).</summary>
        public const int Blocked = -1;

        readonly int[] map;

        public int Columns { get; private set; }
        public int Rows { get; private set; }
        public int GroupCount { get; private set; }
        public double TileSize { get; private set; }
        public double Width { get { return Columns * TileSize; } }
        public double Depth { get { return Rows * TileSize; } }
        public int CellCount { get { return map.Length; } }

        PulseFloorGrid(int cols, int rows, double tile, int[] map, int groups)
        {
            Columns = cols; Rows = rows; TileSize = tile; this.map = map; GroupCount = groups;
        }

        /// <summary>
        /// Builds a grid. <paramref name="blockedCells"/>: names such as "D1" (cover pylons; no tile). <paramref name="customRows"/>
        /// (pattern Custom only): one string per row, row A first, one character per column: '1'…'9' = group, '#' or '.' = blocked.
        /// Groups must be numbered 1…G without gaps, G ≥ 2. Returns null with <paramref name="error"/> set when the input is invalid.
        /// </summary>
        public static PulseFloorGrid Create(PulseFloorPattern pattern, int columns, int rows, double tileSize,
                                            IList<string> blockedCells, IList<string> customRows, out string error)
        {
            error = null;
            if (pattern == PulseFloorPattern.Custom && customRows != null && customRows.Count > 0)
            {
                rows = customRows.Count;
                columns = customRows[0] == null ? 0 : customRows[0].Length;
            }
            if (columns < 2 || columns > 16 || rows < 2 || rows > 16) { error = "grid size " + columns + "x" + rows + " outside 2..16"; return null; }
            if (!(tileSize > 0.5 && tileSize < 10.0)) { error = "tile size " + tileSize + " m outside 0.5..10"; return null; }

            var m = new int[columns * rows];
            int groups;
            switch (pattern)
            {
                case PulseFloorPattern.L1_Stripes:
                case PulseFloorPattern.E1_Diagonal:
                    groups = 3;
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < columns; c++)
                            m[r * columns + c] = pattern == PulseFloorPattern.L1_Stripes ? c % 3 : Mod(c - r, 3);
                    break;
                case PulseFloorPattern.Custom:
                {
                    if (customRows == null || customRows.Count == 0) { error = "pattern Custom needs Custom Rows"; return null; }
                    int max = 0;
                    for (int r = 0; r < rows; r++)
                    {
                        string row = customRows[r] ?? "";
                        if (row.Length != columns) { error = "custom row " + RowLetter(r) + " has " + row.Length + " columns, expected " + columns; return null; }
                        for (int c = 0; c < columns; c++)
                        {
                            char ch = row[c];
                            if (ch == '#' || ch == '.') { m[r * columns + c] = Blocked; continue; }
                            if (ch < '1' || ch > '9') { error = "custom cell " + CellName(r, c) + " = '" + ch + "' (use 1-9, # or .)"; return null; }
                            int g = ch - '1';
                            m[r * columns + c] = g;
                            if (g + 1 > max) max = g + 1;
                        }
                    }
                    groups = max;
                    break;
                }
                default:
                    error = "unknown pattern " + pattern; return null;
            }

            if (blockedCells != null)
            {
                foreach (var s in blockedCells)
                {
                    if (string.IsNullOrEmpty(s)) continue;
                    int r, c;
                    if (!TryParseCell(s.Trim(), out r, out c) || r >= rows || c >= columns) { error = "blocked cell '" + s + "' is not in the " + columns + "x" + rows + " grid"; return null; }
                    m[r * columns + c] = Blocked;
                }
            }

            if (groups < 2) { error = "a pulse floor needs at least 2 groups (has " + groups + ")"; return null; }
            var used = new bool[groups];
            foreach (int g in m) if (g >= 0) used[g] = true;
            for (int g = 0; g < groups; g++)
                if (!used[g]) { error = "group G" + (g + 1) + " has no tiles (number groups 1..G without gaps; check blocked cells)"; return null; }

            return new PulseFloorGrid(columns, rows, tileSize, m, groups);
        }

        /// <summary>Test / tool helper: a grid from a ready map (row-major, Blocked = −1).</summary>
        public static PulseFloorGrid FromRows(IList<string> rows, double tileSize, out string error)
        {
            return Create(PulseFloorPattern.Custom, 0, 0, tileSize, null, rows, out error);
        }

        static int Mod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }

        public static char RowLetter(int row) { return (char)('A' + row); }
        public static string CellName(int row, int col) { return RowLetter(row) + (col + 1).ToString(); }

        public static bool TryParseCell(string s, out int row, out int col)
        {
            row = col = -1;
            if (string.IsNullOrEmpty(s) || s.Length < 2) return false;
            char l = char.ToUpperInvariant(s[0]);
            if (l < 'A' || l > 'P') return false;
            int n;
            if (!int.TryParse(s.Substring(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n) || n < 1) return false;
            row = l - 'A'; col = n - 1;
            return true;
        }

        public bool InGrid(int row, int col) { return row >= 0 && row < Rows && col >= 0 && col < Columns; }
        public int Index(int row, int col) { return row * Columns + col; }
        public int RowOf(int index) { return index / Columns; }
        public int ColOf(int index) { return index % Columns; }

        /// <summary>Group index 0…G−1, or <see cref="Blocked"/> (also outside the grid).</summary>
        public int GroupOf(int row, int col) { return InGrid(row, col) ? map[row * Columns + col] : Blocked; }
        public int GroupOfIndex(int index) { return map[index]; }
        public bool IsTile(int row, int col) { return GroupOf(row, col) >= 0; }

        /// <summary>A cell is safe for <paramref name="hotGroup"/> when it is a tile of another group (−1 = nothing hot).</summary>
        public bool IsSafeTile(int row, int col, int hotGroup)
        {
            int g = GroupOf(row, col);
            return g >= 0 && g != hotGroup;
        }

        public void CellCenter(int row, int col, out double x, out double z)
        {
            x = (col + 0.5) * TileSize - Width * 0.5;
            z = (row + 0.5) * TileSize;
        }

        /// <summary>The cell under a local point (false outside the grid area, e.g. on a landing).</summary>
        public bool TryCellAt(double x, double z, out int row, out int col)
        {
            col = (int)Math.Floor((x + Width * 0.5) / TileSize);
            row = (int)Math.Floor(z / TileSize);
            if (InGrid(row, col)) return true;
            row = col = -1;
            return false;
        }

        /// <summary>Adds the cell indices of one group (blocked cells never belong to a group).</summary>
        public int CellsOfGroup(int group, List<int> into)
        {
            int n = 0;
            for (int i = 0; i < map.Length; i++) if (map[i] == group) { into.Add(i); n++; }
            return n;
        }

        /// <summary>One printable row per grid row, last row first (top-down plan view): group numbers 1…G, '#' = blocked.</summary>
        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            for (int r = Rows - 1; r >= 0; r--)
            {
                sb.Append(RowLetter(r)).Append(' ');
                for (int c = 0; c < Columns; c++) { int g = GroupOf(r, c); sb.Append(g < 0 ? '#' : (char)('1' + g)); }
                if (r > 0) sb.Append('\n');
            }
            return sb.ToString();
        }
    }

    /// <summary>Result of the safe-route analysis for one hot group (SR-1, see <see cref="PulseFloorRoutes"/>).</summary>
    public sealed class PulseFloorRouteReport
    {
        public int hotGroup;
        /// <summary>SR-1a: the non-hot tiles plus both landings connect the entry to the exit.</summary>
        public bool corridor;
        /// <summary>SR-1b: cells of the hot group that have no non-hot 4-neighbour (tile or landing). Must be empty.</summary>
        public readonly List<string> cellsWithoutEscape = new List<string>();
        /// <summary>SR-1c: non-hot tiles not connected to the corridor while this group is hot (safe pockets where the player
        /// must wait ≤ Warning + Active). Allowed only together with SR-5 (a long enough quiet window per cycle).</summary>
        public readonly List<string> strandedCells = new List<string>();
        public bool Valid { get { return corridor && cellsWithoutEscape.Count == 0; } }
    }

    /// <summary>
    /// Safe-route rules (EXP-01 README §6.5, strengthened):
    /// SR-1a corridor — for every group g, the tiles not in g plus both landings contain a 4-connected entry→exit path;
    /// SR-1b escape — every tile of g has a 4-neighbour (tile or landing) outside g;
    /// SR-1c pockets — every non-g tile is connected to that corridor (if not: SR-5 in <see cref="PulseFloorRules"/>).
    /// 4-connectivity is geometrically sound for a capsule: crossing a shared 2 m edge at its middle stays ≥ 1 m from any
    /// diagonal corner, and a hot slab is inset from the tile edge, so the walk never touches a hot volume.
    /// </summary>
    public static class PulseFloorRoutes
    {
        public static PulseFloorRouteReport Analyse(PulseFloorGrid grid, int hotGroup)
        {
            var rep = new PulseFloorRouteReport { hotGroup = hotGroup };
            int n = grid.CellCount;
            int entry = n, exit = n + 1;
            var seen = new bool[n + 2];
            var stack = new Stack<int>();
            seen[entry] = true; stack.Push(entry);
            while (stack.Count > 0)
            {
                int node = stack.Pop();
                // A landing is one walkable area: it links every safe tile of its edge row.
                if (node == entry)
                {
                    for (int c = 0; c < grid.Columns; c++) Visit(grid, hotGroup, 0, c, seen, stack);
                    continue;
                }
                if (node == exit)
                {
                    for (int c = 0; c < grid.Columns; c++) Visit(grid, hotGroup, grid.Rows - 1, c, seen, stack);
                    continue;
                }
                int r = grid.RowOf(node), col = grid.ColOf(node);
                if (r == grid.Rows - 1 && !seen[exit]) { seen[exit] = true; stack.Push(exit); }
                if (r == 0 && !seen[entry]) { seen[entry] = true; stack.Push(entry); }
                Visit(grid, hotGroup, r + 1, col, seen, stack);
                Visit(grid, hotGroup, r - 1, col, seen, stack);
                Visit(grid, hotGroup, r, col + 1, seen, stack);
                Visit(grid, hotGroup, r, col - 1, seen, stack);
            }
            rep.corridor = seen[exit];

            for (int i = 0; i < n; i++)
            {
                int r = grid.RowOf(i), c = grid.ColOf(i);
                int g = grid.GroupOfIndex(i);
                if (g < 0) continue;
                if (g != hotGroup)
                {
                    if (!seen[i]) rep.strandedCells.Add(PulseFloorGrid.CellName(r, c));
                    continue;
                }
                bool escape = r == 0 || r == grid.Rows - 1   // a landing is a neighbour
                              || grid.IsSafeTile(r + 1, c, hotGroup) || grid.IsSafeTile(r - 1, c, hotGroup)
                              || grid.IsSafeTile(r, c + 1, hotGroup) || grid.IsSafeTile(r, c - 1, hotGroup);
                if (!escape) rep.cellsWithoutEscape.Add(PulseFloorGrid.CellName(r, c));
            }
            return rep;
        }

        static void Visit(PulseFloorGrid grid, int hot, int r, int c, bool[] seen, Stack<int> stack)
        {
            if (!grid.IsSafeTile(r, c, hot)) return;
            int i = grid.Index(r, c);
            if (seen[i]) return;
            seen[i] = true; stack.Push(i);
        }

        /// <summary>
        /// Cannon-composition helper: the smallest number of <paramref name="cells"/> (e.g. EXP-01 shadow tiles) that stay
        /// non-hot whichever single group is hot. Unknown or blocked names count as never safe. SR-2 guarantees at most one hot
        /// group, so this is the guaranteed number of safe cells from the list at every instant.
        /// </summary>
        public static int MinSafeAmong(PulseFloorGrid grid, IList<string> cells)
        {
            int min = int.MaxValue;
            for (int g = 0; g < grid.GroupCount; g++)
            {
                int safe = 0;
                foreach (var s in cells)
                {
                    int r, c;
                    if (PulseFloorGrid.TryParseCell(s, out r, out c) && grid.IsSafeTile(r, c, g)) safe++;
                }
                if (safe < min) min = safe;
            }
            return min == int.MaxValue ? 0 : min;
        }
    }

    /// <summary>Where a Light push (and a Medium knock direction) should send a player standing on a hot group.</summary>
    public struct PulseFloorPush
    {
        public bool found;
        /// <summary>Local displacement to the closest clear point (metres, x/z).</summary>
        public double dx, dz;
        public double distance;
        /// <summary>Target cell; row −1 = entry landing, row = Rows = exit landing.</summary>
        public int targetRow, targetCol;
    }

    /// <summary>
    /// Push solver (tuning H10.P23 TowardNearestNonHotNeighbour, made exact): candidate regions are the player's own cell (if it
    /// is safe) and its four neighbours that are safe tiles or landings. In each region the solver finds the closest point whose
    /// distance to every hot hit slab is at least capsule radius + margin, and returns the shortest such displacement. If none of
    /// the local regions works (impossible when SR-1b holds), every safe tile and both landings are searched.
    /// </summary>
    public static class PulseFloorPushSolver
    {
        public struct Geometry
        {
            /// <summary>Hit slab inset from each tile edge (m).</summary>
            public double inset;
            /// <summary>Player capsule radius (m).</summary>
            public double radius;
            /// <summary>Extra clearance beyond the radius (m).</summary>
            public double margin;
            /// <summary>Depth of each landing (m).</summary>
            public double landingDepth;
        }

        struct Rect { public double x0, x1, z0, z1; }

        public static PulseFloorPush Solve(PulseFloorGrid grid, int hotGroup, double x, double z, Geometry geo)
        {
            var hot = HotSlabs(grid, hotGroup, geo.inset);
            double reach = geo.radius + geo.margin;
            int cr = (int)Math.Floor(z / grid.TileSize), cc = (int)Math.Floor((x + grid.Width * 0.5) / grid.TileSize);
            cr = Math.Max(-1, Math.Min(grid.Rows, cr));
            cc = Math.Max(0, Math.Min(grid.Columns - 1, cc));

            var best = new PulseFloorPush { found = false, distance = double.MaxValue };
            TryRegion(grid, hotGroup, cr, cc, x, z, hot, reach, geo, ref best);
            TryRegion(grid, hotGroup, cr + 1, cc, x, z, hot, reach, geo, ref best);
            TryRegion(grid, hotGroup, cr - 1, cc, x, z, hot, reach, geo, ref best);
            TryRegion(grid, hotGroup, cr, cc + 1, x, z, hot, reach, geo, ref best);
            TryRegion(grid, hotGroup, cr, cc - 1, x, z, hot, reach, geo, ref best);
            if (best.found) return best;
            for (int r = -1; r <= grid.Rows; r++)
                for (int c = 0; c < grid.Columns; c++)
                    TryRegion(grid, hotGroup, r, c, x, z, hot, reach, geo, ref best);
            return best;
        }

        /// <summary>True when a capsule centred at (x, z) touches any hit slab of the group.</summary>
        public static bool Overlaps(PulseFloorGrid grid, int hotGroup, double x, double z, double inset, double radius)
        {
            foreach (var h in HotSlabs(grid, hotGroup, inset)) if (Dist(x, z, h) < radius) return true;
            return false;
        }

        static List<Rect> HotSlabs(PulseFloorGrid grid, int hotGroup, double inset)
        {
            var list = new List<Rect>();
            for (int r = 0; r < grid.Rows; r++)
                for (int c = 0; c < grid.Columns; c++)
                    if (grid.GroupOf(r, c) == hotGroup && hotGroup >= 0) list.Add(CellRect(grid, r, c, inset));
            return list;
        }

        static Rect CellRect(PulseFloorGrid grid, int r, int c, double inset)
        {
            double x0 = c * grid.TileSize - grid.Width * 0.5, z0 = r * grid.TileSize;
            return new Rect { x0 = x0 + inset, x1 = x0 + grid.TileSize - inset, z0 = z0 + inset, z1 = z0 + grid.TileSize - inset };
        }

        static void TryRegion(PulseFloorGrid grid, int hotGroup, int r, int c, double x, double z, List<Rect> hot, double reach,
                              Geometry geo, ref PulseFloorPush best)
        {
            Rect reg;
            double halfW = grid.Width * 0.5;
            if (r < 0) reg = new Rect { x0 = -halfW + geo.radius, x1 = halfW - geo.radius, z0 = -geo.landingDepth + geo.radius, z1 = 0 };
            else if (r >= grid.Rows) reg = new Rect { x0 = -halfW + geo.radius, x1 = halfW - geo.radius, z0 = grid.Depth, z1 = grid.Depth + geo.landingDepth - geo.radius };
            else if (grid.IsSafeTile(r, c, hotGroup)) reg = CellRect(grid, r, c, 0);
            else return;

            double tx = Clamp(x, reg.x0, reg.x1), tz = Clamp(z, reg.z0, reg.z1);
            for (int it = 0; it < 12 && !Clear(tx, tz, hot, reach); it++)
            {
                int k = Nearest(tx, tz, hot);
                double qx = Clamp(tx, hot[k].x0, hot[k].x1), qz = Clamp(tz, hot[k].z0, hot[k].z1);
                double vx = tx - qx, vz = tz - qz, len = Math.Sqrt(vx * vx + vz * vz);
                if (len < 1e-9) { tx = (reg.x0 + reg.x1) * 0.5; tz = (reg.z0 + reg.z1) * 0.5; continue; }
                tx = Clamp(qx + vx / len * (reach + 1e-4), reg.x0, reg.x1);
                tz = Clamp(qz + vz / len * (reach + 1e-4), reg.z0, reg.z1);
            }
            if (!Clear(tx, tz, hot, reach)) { tx = (reg.x0 + reg.x1) * 0.5; tz = (reg.z0 + reg.z1) * 0.5; }
            if (!Clear(tx, tz, hot, reach)) return;
            double dx = tx - x, dz = tz - z, d = Math.Sqrt(dx * dx + dz * dz);
            if (d < best.distance)
                best = new PulseFloorPush { found = true, dx = dx, dz = dz, distance = d, targetRow = r, targetCol = c };
        }

        static bool Clear(double x, double z, List<Rect> hot, double reach)
        {
            foreach (var h in hot) if (Dist(x, z, h) < reach) return false;
            return true;
        }

        static int Nearest(double x, double z, List<Rect> hot)
        {
            int k = 0; double best = double.MaxValue;
            for (int i = 0; i < hot.Count; i++) { double d = Dist(x, z, hot[i]); if (d < best) { best = d; k = i; } }
            return k;
        }

        static double Dist(double x, double z, Rect r)
        {
            double dx = Math.Max(Math.Max(r.x0 - x, 0), x - r.x1);
            double dz = Math.Max(Math.Max(r.z0 - z, 0), z - r.z1);
            return Math.Sqrt(dx * dx + dz * dz);
        }

        static double Clamp(double v, double a, double b) { return v < a ? a : (v > b ? b : v); }
    }
}
