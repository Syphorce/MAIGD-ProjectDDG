using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeathDebt.Core.Objectives
{
    /// <summary>
    /// TNC-INTEG-003 F05 (PP26-12/13/14): plain-language objective text generated from an <see cref="ObjectiveSpec"/>.
    /// <see cref="FullInstruction"/> is the brief full instruction (Intro panel, detail review overlay); <see cref="CompactLine"/>
    /// and <see cref="CompactHeadline"/> are the compact live counters. Pure text: it reads the spec and a progress snapshot and
    /// never changes clock semantics (component limits and the overall clock are reported exactly as authored / as running).
    /// <para>All wording is TEMP / PROVISIONAL (not HCD-approved; HCD copy review pending).</para>
    /// </summary>
    public static class ObjectiveBriefing
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>"20 s", "7.5 s" (invariant culture; NaN / Infinity / negative read as 0).</summary>
        public static string Seconds(double s)
        {
            if (double.IsNaN(s) || double.IsInfinity(s) || s < 0) s = 0;
            return s.ToString("0.#", Inv) + " s";
        }

        /// <summary>HUD type label, same shape as the objective header ("AREA CONTROL", "COLLECTION", ...).</summary>
        public static string TypeLabel(ObjectiveType t)
        {
            return t == ObjectiveType.AreaControl ? "AREA CONTROL" : t.ToString().ToUpperInvariant();
        }

        /// <summary>
        /// Brief full instruction for any objective. Combination: number of tasks, Sequential ("in order") vs Simultaneous
        /// ("all at once") wording, one numbered line per component with its own target and limit, then the overall clock.
        /// Empty for a null spec.
        /// </summary>
        public static string FullInstruction(ObjectiveSpec spec)
        {
            if (spec == null) return "";
            switch (spec.type)
            {
                case ObjectiveType.Survival:
                    return spec.timeLimitSeconds > 0
                        ? "Stay alive for " + Seconds(spec.timeLimitSeconds) + ", until the timer runs out."
                        : "Stay alive until the timer runs out.";
                case ObjectiveType.Collection:
                    return "Collect " + Items(spec.requiredCount) + Within(spec.timeLimitSeconds) + ".";
                case ObjectiveType.AreaControl:
                    return spec.areaMode == AreaControlMode.Continuous
                        ? "Stand in a marked zone for " + Seconds(spec.requiredSeconds) + " without leaving" + WithinComma(spec.timeLimitSeconds) + ". Leaving the zone resets the meter to zero."
                        : "Stand in a marked zone for " + Seconds(spec.requiredSeconds) + " in total" + Within(spec.timeLimitSeconds) + ". Stepping out keeps your progress.";
                case ObjectiveType.Combination:
                    return CombinationInstruction(spec);
                default:
                    return "";
            }
        }

        /// <summary>One component as a short phrase without a trailing period ("Collect 5 items within 30 s").</summary>
        public static string TaskPhrase(ObjectiveSpec task, double overallLimitSeconds)
        {
            if (task == null) return "";
            double limit = task.timeLimitSeconds;
            // A component whose limit equals (inherits) the overall clock is bounded by that clock, not by its own.
            bool bySharedClock = overallLimitSeconds > 0 && limit >= overallLimitSeconds;
            string within = limit <= 0 ? ""
                : bySharedClock ? " before the overall clock runs out"
                : " within " + Seconds(limit);
            switch (task.type)
            {
                case ObjectiveType.Survival:
                    return limit > 0 ? "Survive " + Seconds(limit) : "Survive";
                case ObjectiveType.Collection:
                    return "Collect " + Items(task.requiredCount) + within;
                case ObjectiveType.AreaControl:
                    return task.areaMode == AreaControlMode.Continuous
                        ? "Hold a marked zone for " + Seconds(task.requiredSeconds) + " without leaving" + (within.Length > 0 ? "," + within : "") + " (leaving resets the meter)"
                        : "Hold a marked zone for " + Seconds(task.requiredSeconds) + " in total" + within + " (stepping out keeps your progress)";
                default:
                    return TypeLabel(task.type);
            }
        }

        /// <summary>Compact live headline for a Combination ("COMPLETE EVERY TASK · IN ORDER" / "· ALL AT ONCE").</summary>
        public static string CompactHeadline(CombinationOrder order)
        {
            return "COMPLETE EVERY TASK · " + (order == CombinationOrder.Sequential ? "IN ORDER" : "ALL AT ONCE");
        }

        /// <summary>
        /// Compact live counter for one Combination component, keeping the HUD's [OK] / [--] / [X] / [  ] shapes and adding
        /// the component's own limit. <paramref name="limitSeconds"/> is the component's authored limit (0 = unknown / none).
        /// </summary>
        public static string CompactLine(ObjectiveProgress c, double limitSeconds)
        {
            if (c == null) return "";
            bool hasLimit = limitSeconds > 0;
            string limit = hasLimit ? Seconds(limitSeconds) : "";
            string what;
            switch (c.Type)
            {
                case ObjectiveType.Collection:
                    what = "Collect " + c.Collected.ToString(Inv) + " / " + c.RequiredCount.ToString(Inv);
                    break;
                case ObjectiveType.AreaControl:
                    what = "Hold zone " + c.ZoneSeconds.ToString("0.0", Inv) + " / " + c.RequiredZoneSeconds.ToString("0.0", Inv) + " s";
                    break;
                default:
                    what = "Survive" + (hasLimit ? " " + limit : "");
                    break;
            }
            switch (c.Status)
            {
                case ObjectiveStatus.Succeeded:
                    return "[OK] " + what;
                case ObjectiveStatus.Failed:
                    return "[X] " + TypeLabel(c.Type) + " failed" + (hasLimit ? " (" + limit + " limit)" : "");
                case ObjectiveStatus.NotStarted:
                    return "[--] LOCKED · " + what + (hasLimit && c.Type != ObjectiveType.Survival ? " · " + limit + " limit" : "");
                default:
                    string left = c.HasTimeLimit ? c.TimeRemaining.ToString("0.0", Inv) + " s left" + (hasLimit ? " of " + limit : "") : "";
                    if (c.Type == ObjectiveType.Survival) return "[  ] Survive" + (left.Length > 0 ? " · " + left : (hasLimit ? " " + limit : ""));
                    return "[  ] " + what + (left.Length > 0 ? " · " + left : "");
            }
        }

        /// <summary>The authored limit of component <paramref name="index"/> (0 when the spec has no such component).</summary>
        public static double ComponentLimit(ObjectiveSpec spec, int index)
        {
            if (spec == null || spec.children == null || index < 0 || index >= spec.children.Count || spec.children[index] == null) return 0;
            return spec.children[index].timeLimitSeconds;
        }

        /// <summary>
        /// Shallow copy with a different overall limit (children shared, original untouched). Used to describe the clock that is
        /// actually running (e.g. a Contract-shortened Game Clock) without re-authoring the spec.
        /// </summary>
        public static ObjectiveSpec WithOverallLimit(ObjectiveSpec spec, double overallLimitSeconds)
        {
            if (spec == null) return null;
            return new ObjectiveSpec
            {
                type = spec.type,
                timeLimitSeconds = overallLimitSeconds,
                requiredCount = spec.requiredCount,
                itemIds = spec.itemIds,
                requiredSeconds = spec.requiredSeconds,
                areaMode = spec.areaMode,
                zoneIds = spec.zoneIds,
                order = spec.order,
                children = spec.children,
            };
        }

        private static string CombinationInstruction(ObjectiveSpec spec)
        {
            var children = spec.children ?? new List<ObjectiveSpec>();
            int n = children.Count;
            bool sequential = spec.order == CombinationOrder.Sequential;
            var sb = new StringBuilder();
            sb.Append(n.ToString(Inv)).Append(n == 1 ? " task, " : " tasks, ");
            sb.Append(sequential
                ? "in order. Each task starts when the one before it is done:"
                : "all at once. They start together and run at the same time:");
            for (int i = 0; i < n; i++)
            {
                sb.Append('\n').Append((i + 1).ToString(Inv)).Append(". ");
                sb.Append(TaskPhrase(children[i], spec.timeLimitSeconds)).Append('.');
            }
            sb.Append('\n');
            sb.Append(spec.timeLimitSeconds > 0
                ? "Overall clock: " + Seconds(spec.timeLimitSeconds) + ". If any task fails, the minigame fails."
                : "No overall clock: each task has its own limit. If any task fails, the minigame fails.");
            return sb.ToString();
        }

        private static string Items(int count)
        {
            return count.ToString(Inv) + (count == 1 ? " item" : " items");
        }

        private static string Within(double limit)
        {
            return limit > 0 ? " within " + Seconds(limit) : "";
        }

        private static string WithinComma(double limit)
        {
            return limit > 0 ? ", within " + Seconds(limit) : "";
        }
    }

    /// <summary>
    /// TNC-INTEG-003 F05: state of the intentional objective detail review (one toggle, edge-triggered by the caller).
    /// Opens/closes only on a press while review is allowed; closes by itself the moment review stops being allowed
    /// (not live play, paused, narrative hold, modal overlay). A press while not allowed is dropped, never remembered.
    /// Pure logic; it never touches any clock.
    /// </summary>
    public sealed class ObjectiveReviewToggle
    {
        public bool IsOpen { get; private set; }

        /// <summary>Per-frame step. <paramref name="pressedThisFrame"/> must be an edge (pressed this frame), not a held state.
        /// Returns true when <see cref="IsOpen"/> changed.</summary>
        public bool Step(bool pressedThisFrame, bool allowed)
        {
            if (!allowed)
            {
                if (!IsOpen) return false;
                IsOpen = false;
                return true;
            }
            if (!pressedThisFrame) return false;
            IsOpen = !IsOpen;
            return true;
        }

        /// <summary>Close without a press (e.g. restart / teardown). Returns true when it was open.</summary>
        public bool ForceClose()
        {
            if (!IsOpen) return false;
            IsOpen = false;
            return true;
        }
    }
}
