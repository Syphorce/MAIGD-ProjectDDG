using System;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Decides which <see cref="CourseBumperDoor"/>s are fake for a group of rows. The pattern comes only from
    /// the seed (<see cref="DoorAssignment"/>), so the same seed always gives the same doors. It is re-applied on
    /// every course reset; checkpoint retries do not reset pieces, so the pattern holds through them.
    /// </summary>
    public sealed class CourseDoorMaze : CoursePiece
    {
        [Serializable]
        public class Row
        {
            [Tooltip("Label for the inspector and logs only.")]
            public string name;
            [Tooltip("The doors of this row, left to right.")]
            public CourseBumperDoor[] doors;
        }

        [Header("Rows")]
        [Tooltip("Door rows in travel order. Every row should have the same number of doors (HCD: three per row).")]
        public Row[] rows;
        [Tooltip("Fake doors per row. Clamped so every row keeps at least one real door.")]
        public int fakesPerRow = 1;

        [Header("Seed")]
        [Tooltip("True: use the course run's door seed (changes per official run if the ruleset says so). False, or no CourseRun: use Fixed Seed.")]
        public bool useRunSeed = true;
        [Tooltip("Seed used when Use Run Seed is off or the maze is not under a CourseRun. The same seed always gives the same doors.")]
        public int fixedSeed = 1;
        [Tooltip("Added to the seed, so two mazes in one course get different patterns.")]
        public int seedOffset = 0;

        const int RowSeedStride = 7919;

        bool[][] pattern;

        // ---- QA ------------------------------------------------------------------------------------
        public int CurrentSeed { get; private set; }
        /// <summary>Copy of the applied pattern: [row][door], true = fake. Null before the first apply.</summary>
        public bool[][] CurrentPattern
        {
            get
            {
                if (pattern == null) return null;
                var copy = new bool[pattern.Length][];
                for (int r = 0; r < pattern.Length; r++) copy[r] = (bool[])pattern[r].Clone();
                return copy;
            }
        }
        public bool HasRoute { get { return DoorAssignment.HasRoute(pattern); } }
        /// <summary>Example: "R1: F R R | R2: R R F | R3: R F R".</summary>
        public string PatternText { get; private set; } = "";
        public int Applies { get; private set; }

        void Start()
        {
            // Standalone (not under a CourseRun's piece roots): still give the doors a pattern.
            if (Run == null && pattern == null) ApplyPattern();
        }

        protected override void OnCourseInitialize() { ApplyPattern(); }
        protected override void OnCourseReset(CourseResetScope scope) { ApplyPattern(); }

        /// <summary>Computes the pattern from the current seed and configures every door.</summary>
        public void ApplyPattern()
        {
            CurrentSeed = (useRunSeed && Run != null ? Run.DoorSeed : fixedSeed) + seedOffset;
            int rowCount = rows != null ? rows.Length : 0;
            pattern = new bool[rowCount][];

            int sharedLength = -1;
            bool uniform = true;
            for (int r = 0; r < rowCount; r++)
            {
                int len = DoorCount(r);
                if (sharedLength < 0) sharedLength = len;
                else if (len != sharedLength) uniform = false;
            }

            if (rowCount > 0 && uniform && sharedLength > 0)
            {
                pattern = DoorAssignment.Assign(CurrentSeed, rowCount, sharedLength, fakesPerRow);
            }
            else
            {
                for (int r = 0; r < rowCount; r++)
                {
                    int len = DoorCount(r);
                    pattern[r] = len > 0 ? DoorAssignment.Assign(CurrentSeed + RowSeedStride * r, 1, len, fakesPerRow)[0] : new bool[0];
                }
            }

            for (int r = 0; r < rowCount; r++)
            {
                var doors = rows[r] != null ? rows[r].doors : null;
                if (doors == null) continue;
                for (int d = 0; d < doors.Length; d++)
                    if (doors[d] != null) doors[d].Configure(pattern[r][d]);
            }

            PatternText = BuildText();
            Applies++;
        }

        int DoorCount(int r)
        {
            return rows[r] != null && rows[r].doors != null ? rows[r].doors.Length : 0;
        }

        string BuildText()
        {
            var sb = new StringBuilder();
            for (int r = 0; r < pattern.Length; r++)
            {
                if (r > 0) sb.Append(" | ");
                sb.Append('R').Append(r + 1).Append(':');
                for (int d = 0; d < pattern[r].Length; d++) sb.Append(' ').Append(pattern[r][d] ? 'F' : 'R');
            }
            return sb.ToString();
        }

        public override string ValidateConfiguration()
        {
            if (rows == null || rows.Length == 0) return "door maze has no rows";
            for (int r = 0; r < rows.Length; r++)
            {
                var row = rows[r];
                string label = row != null && !string.IsNullOrEmpty(row.name) ? row.name : "row " + (r + 1);
                if (row == null || row.doors == null || row.doors.Length == 0) return "door maze " + label + " is empty";
                for (int d = 0; d < row.doors.Length; d++)
                    if (row.doors[d] == null) return "door maze " + label + " has an empty door slot " + (d + 1);
                if (fakesPerRow >= row.doors.Length) return "door maze " + label + ": fakesPerRow must be less than the row length";
            }
            return null;
        }
    }
}
