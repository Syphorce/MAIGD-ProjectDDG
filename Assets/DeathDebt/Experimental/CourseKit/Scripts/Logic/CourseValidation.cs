using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>Plain-data copy of one CourseModule, so the authoring check can be tested without a scene.</summary>
    [Serializable]
    public sealed class ModuleSnapshot
    {
        public string id;
        public string displayName;
        public string revision;
        public int order;
        public bool isStart;
        public bool isFinish;
        public bool hasEntry;
        public bool hasExit;
        public float entryX, entryY, entryZ;
        public float exitX, exitY, exitZ;
        public float minX, minY, minZ;
        public float maxX, maxY, maxZ;
        public bool hasCheckpoint;
        public int pieceCount;
        public int missingPieceRefs;
        /// <summary>Hazard pieces with an invalid configuration (zero period, no collider, no tier...).</summary>
        public int unconfiguredHazards;
        public bool entryBlocked;
        public bool exitBlocked;
    }

    [Serializable]
    public struct ValidationIssue
    {
        public string severity;   // "ERROR" or "WARNING"
        public string code;
        public string moduleId;
        public string message;

        public override string ToString()
        {
            return severity + " " + code + " [" + (moduleId ?? "-") + "] " + message;
        }
    }

    /// <summary>
    /// Authoring check for a hand-built course (TNC-MGPS-002 I6). It reports; it never assembles or generates.
    /// </summary>
    public static class CourseValidation
    {
        public const string Error = "ERROR";
        public const string Warning = "WARNING";

        /// <param name="maxSeam">Largest allowed gap (m) between a module's exit and the next module's entry.</param>
        /// <param name="overlapTolerance">Bounds may interpenetrate by this much (m) before it is reported.</param>
        public static List<ValidationIssue> Validate(IList<ModuleSnapshot> modules, float maxSeam, float overlapTolerance)
        {
            var issues = new List<ValidationIssue>();
            if (modules == null || modules.Count == 0)
            {
                issues.Add(Issue(Error, "NO_MODULES", null, "The course has no modules."));
                return issues;
            }

            var sorted = new List<ModuleSnapshot>(modules);
            sorted.Sort((a, b) => a.order.CompareTo(b.order));

            var seenIds = new Dictionary<string, int>(StringComparer.Ordinal);
            int starts = 0, finishes = 0;

            foreach (var m in sorted)
            {
                if (string.IsNullOrEmpty(m.id))
                    issues.Add(Issue(Error, "MISSING_ID", m.displayName, "Module '" + m.displayName + "' has no stable ID."));
                else if (seenIds.ContainsKey(m.id))
                    issues.Add(Issue(Error, "DUPLICATE_ID", m.id, "Module ID is used more than once."));
                else
                    seenIds[m.id] = 1;

                if (string.IsNullOrEmpty(m.revision))
                    issues.Add(Issue(Warning, "MISSING_REVISION", m.id, "No revision label."));

                if (!m.hasEntry) issues.Add(Issue(Error, "MISSING_ENTRY", m.id, "No entry socket."));
                if (!m.hasExit) issues.Add(Issue(Error, "MISSING_EXIT", m.id, "No exit socket."));
                if (!m.hasCheckpoint) issues.Add(Issue(Error, "MISSING_CHECKPOINT", m.id, "No checkpoint anchor."));
                if (m.missingPieceRefs > 0)
                    issues.Add(Issue(Error, "MISSING_REFERENCE", m.id, m.missingPieceRefs + " piece reference(s) are empty."));
                if (m.unconfiguredHazards > 0)
                    issues.Add(Issue(Error, "HAZARD_CONFIG", m.id, m.unconfiguredHazards + " hazard piece(s) have an invalid configuration."));
                if (m.entryBlocked) issues.Add(Issue(Error, "ENTRY_BLOCKED", m.id, "The entry socket is inside solid geometry."));
                if (m.exitBlocked) issues.Add(Issue(Error, "EXIT_BLOCKED", m.id, "The exit socket is inside solid geometry."));

                if (m.maxX < m.minX || m.maxY < m.minY || m.maxZ < m.minZ)
                    issues.Add(Issue(Error, "INVALID_BOUNDS", m.id, "Bounds are inverted or unset."));
                else
                {
                    if (m.hasEntry && !Inside(m, m.entryX, m.entryY, m.entryZ, 0.5f))
                        issues.Add(Issue(Warning, "ENTRY_OUTSIDE_BOUNDS", m.id, "Entry socket is outside the module bounds."));
                    if (m.hasExit && !Inside(m, m.exitX, m.exitY, m.exitZ, 0.5f))
                        issues.Add(Issue(Warning, "EXIT_OUTSIDE_BOUNDS", m.id, "Exit socket is outside the module bounds."));
                }

                if (m.isStart) starts++;
                if (m.isFinish) finishes++;
            }

            if (starts != 1)
                issues.Add(Issue(Error, "START_COUNT", null, "Expected exactly one start module, found " + starts + "."));
            if (finishes < 1)
                issues.Add(Issue(Error, "MISSING_FINISH", null, "No finish module."));

            // Seams between consecutive modules.
            for (int i = 0; i + 1 < sorted.Count; i++)
            {
                var a = sorted[i];
                var b = sorted[i + 1];
                if (!a.hasExit || !b.hasEntry) continue;
                float dx = a.exitX - b.entryX, dy = a.exitY - b.entryY, dz = a.exitZ - b.entryZ;
                float gap = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (gap > maxSeam)
                    issues.Add(Issue(Warning, "SEAM", b.id, "Entry is " + gap.ToString("F2") + " m from the exit of '" + a.id + "' (limit " + maxSeam.ToString("F2") + " m)."));
            }

            // Bounds intersections between any two modules.
            for (int i = 0; i < sorted.Count; i++)
            {
                for (int j = i + 1; j < sorted.Count; j++)
                {
                    float o = OverlapDepth(sorted[i], sorted[j]);
                    if (o > overlapTolerance)
                        issues.Add(Issue(Warning, "INTERSECTION", sorted[j].id, "Bounds overlap '" + sorted[i].id + "' by " + o.ToString("F2") + " m."));
                }
            }
            return issues;
        }

        public static int Count(IList<ValidationIssue> issues, string severity)
        {
            int n = 0;
            if (issues != null) for (int i = 0; i < issues.Count; i++) if (issues[i].severity == severity) n++;
            return n;
        }

        static bool Inside(ModuleSnapshot m, float x, float y, float z, float pad)
        {
            return x >= m.minX - pad && x <= m.maxX + pad
                && y >= m.minY - pad && y <= m.maxY + pad
                && z >= m.minZ - pad && z <= m.maxZ + pad;
        }

        /// <summary>Smallest penetration depth of two boxes; 0 or negative when they do not overlap.</summary>
        static float OverlapDepth(ModuleSnapshot a, ModuleSnapshot b)
        {
            float ox = Math.Min(a.maxX, b.maxX) - Math.Max(a.minX, b.minX);
            float oy = Math.Min(a.maxY, b.maxY) - Math.Max(a.minY, b.minY);
            float oz = Math.Min(a.maxZ, b.maxZ) - Math.Max(a.minZ, b.minZ);
            if (ox <= 0f || oy <= 0f || oz <= 0f) return 0f;
            return Math.Min(ox, Math.Min(oy, oz));
        }

        static ValidationIssue Issue(string severity, string code, string moduleId, string message)
        {
            return new ValidationIssue { severity = severity, code = code, moduleId = moduleId, message = message };
        }
    }
}
