using System.Collections.Generic;
using System.Globalization;
using DeathDebt.Core.Objectives;

namespace DeathDebt
{
    /// <summary>
    /// TEMP / experimental (TNC sandbox HUD map, 2026-11-13). Pure read-only rules that decide which objective markers the map
    /// shows as current goals, and the one-line "active task" text. It walks the authored spec tree and the evaluator's progress
    /// snapshot side by side (same shape: spec.children[i] ↔ progress.Children[i]).
    ///
    /// A marker is current when it belongs to an objective node that is Running. Before the objective starts (the intro
    /// countdown) the map previews what will run first: a plain objective, every Simultaneous child, or only the FIRST
    /// Sequential child. A Sequential step that has not started yet, a finished step, or a resolved objective contributes no
    /// markers, so a later Combination stage is never shown as a current goal. It never changes objective state.
    /// </summary>
    public static class ObjectiveMapState
    {
        public static void CollectCurrent(ObjectiveSpec spec, ObjectiveProgress progress, HashSet<string> itemIds, HashSet<string> zoneIds)
        {
            itemIds.Clear();
            zoneIds.Clear();
            if (spec == null || progress == null) return;
            Walk(spec, progress, preview: progress.Status == ObjectiveStatus.NotStarted, itemIds, zoneIds);
        }

        static void Walk(ObjectiveSpec s, ObjectiveProgress p, bool preview, HashSet<string> items, HashSet<string> zones)
        {
            var status = p != null ? p.Status : ObjectiveStatus.NotStarted;
            bool current = status == ObjectiveStatus.Running || (preview && status == ObjectiveStatus.NotStarted);
            if (!current) return;
            if (s.type == ObjectiveType.Combination)
            {
                for (int i = 0; i < s.children.Count; i++)
                {
                    if (s.children[i] == null) continue;
                    // Previewing a Sequential parent: only its first step will start.
                    if (preview && s.order == CombinationOrder.Sequential && i > 0) break;
                    var cp = p != null && i < p.Children.Count ? p.Children[i] : null;
                    Walk(s.children[i], cp, preview, items, zones);
                }
                return;
            }
            foreach (var id in s.itemIds) items.Add(id);
            foreach (var id in s.zoneIds) zones.Add(id);
        }

        /// <summary>
        /// Short HUD text for the current step, e.g. "TASK 2 / 3 NOW: COLLECT 1 / 5" plus "NEXT: HOLD A ZONE 7 s" for a
        /// Sequential Combination; for a single objective just its goal. Empty when nothing is running or previewed.
        /// </summary>
        public static string ActiveTaskText(ObjectiveSpec spec, ObjectiveProgress progress)
        {
            if (spec == null || progress == null) return "";
            bool preview = progress.Status == ObjectiveStatus.NotStarted;
            if (progress.Status != ObjectiveStatus.Running && !preview) return "";
            if (spec.type != ObjectiveType.Combination) return "NOW: " + Leaf(spec, progress);

            int n = spec.children.Count;
            if (spec.order == CombinationOrder.Simultaneous)
            {
                var parts = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var cp = i < progress.Children.Count ? progress.Children[i] : null;
                    if (cp != null && (cp.Status == ObjectiveStatus.Running || preview)) parts.Add(Leaf(spec.children[i], cp));
                }
                return "ALL AT ONCE: " + string.Join(" + ", parts);
            }
            int cur = 0;
            for (int i = 0; i < n; i++)
            {
                var cp = i < progress.Children.Count ? progress.Children[i] : null;
                if (cp != null && cp.Status == ObjectiveStatus.Running) { cur = i; break; }
                if (cp != null && cp.Status == ObjectiveStatus.Succeeded) cur = i + 1;
            }
            if (cur >= n) return "";
            var curP = cur < progress.Children.Count ? progress.Children[cur] : null;
            string text = $"TASK {cur + 1} / {n} NOW: {Leaf(spec.children[cur], curP)}";
            if (cur + 1 < n) text += "\nNEXT: " + Leaf(spec.children[cur + 1], null);
            return text;
        }

        /// <summary>
        /// TNC-INTEG-003 (E1, TEMP copy): map task line for a stage decided by an external ruleset (the race). It has no markers;
        /// the line is the driver's status while the stage is previewed or running, empty once it has resolved.
        /// </summary>
        public static string ExternalTaskText(ExternalObjectiveEvaluator ext)
        {
            if (ext == null) return "";
            if (ext.Status != ObjectiveStatus.Running && ext.Status != ObjectiveStatus.NotStarted) return "";
            return string.IsNullOrWhiteSpace(ext.StatusText) ? "" : "NOW: " + ext.StatusText;
        }

        static string Leaf(ObjectiveSpec s, ObjectiveProgress p)
        {
            var ci = CultureInfo.InvariantCulture;
            switch (s.type)
            {
                case ObjectiveType.Collection:
                    return p != null && p.Status == ObjectiveStatus.Running ? $"COLLECT {p.Collected} / {s.requiredCount}" : $"COLLECT {s.requiredCount}";
                case ObjectiveType.AreaControl:
                    return p != null && p.Status == ObjectiveStatus.Running
                        ? $"HOLD A ZONE {p.ZoneSeconds.ToString("0.0", ci)} / {s.requiredSeconds.ToString("0", ci)} s"
                        : $"HOLD A ZONE {s.requiredSeconds.ToString("0", ci)} s";
                case ObjectiveType.Survival:
                    return p != null && p.Status == ObjectiveStatus.Running && p.HasTimeLimit
                        ? $"SURVIVE {p.TimeRemaining.ToString("0", ci)} s"
                        : $"SURVIVE {s.timeLimitSeconds.ToString("0", ci)} s";
                default:
                    return s.type.ToString().ToUpperInvariant();
            }
        }
    }
}
