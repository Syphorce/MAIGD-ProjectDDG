using System;
using System.Collections.Generic;
using System.Globalization;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// Player and geometry assumptions the fairness rules are checked against. Defaults = Movement_V2 (Gate 0 preflight:
    /// walk 6.5 m/s, jump apex 1.4 m, gravity 20 m/s², capsule radius 0.35 m) plus TEMP design assumptions.
    /// </summary>
    public struct PulseFloorAssumptions
    {
        /// <summary>Reaction time from the Warning onset (s). 0.25 s = simple visual reaction to an announced cue (Preview came 1.0 s earlier).</summary>
        public double reactionSeconds;
        /// <summary>Extra safety margin on the escape (s).</summary>
        public double escapeMarginSeconds;
        public double walkSpeed;
        public double jumpApex;
        public double gravity;
        public double capsuleRadius;
        /// <summary>How far the capsule centre can be beyond the grid's side edge (m). M07: wall 0.5 m out − radius 0.35 = 0.15.</summary>
        public double sideOverhang;
        public double fixedStep;

        public static PulseFloorAssumptions MovementV2
        {
            get
            {
                return new PulseFloorAssumptions
                {
                    reactionSeconds = 0.25, escapeMarginSeconds = 0.2, walkSpeed = 6.5, jumpApex = 1.4, gravity = 20.0,
                    capsuleRadius = 0.35, sideOverhang = 0.15, fixedStep = 0.02
                };
            }
        }
    }

    /// <summary>Hit-volume and push parameters the rules need.</summary>
    public struct PulseFloorHitGeometry
    {
        public double slabHeight;
        public double seamInset;
        public double landingDepth;
        /// <summary>True when the severity is Light (push only): the push must then be able to clear the hot group.</summary>
        public bool lightSeverity;
        public double pushDamping;
        public double pushMaxSpeed;
        public double pushMargin;
    }

    /// <summary>
    /// TNC-LEP-003 S03 H10 configuration rules. Every rule is checked from the actual values, so a bounded tuning change is
    /// re-proved automatically. Errors make the piece refuse to run (it stays Idle and says why); notes are information.
    /// <list type="bullet">
    /// <item>SR-1a/b/c: <see cref="PulseFloorRoutes"/>.</item>
    /// <item>SR-2 one hot group: stride ≥ Warning + Active.</item>
    /// <item>Reuse: 2·stride + rest ≥ Preview + Warning + Active + Cooldown (a group is Idle before it is chosen again).</item>
    /// <item>SR-3 escape: Warning ≥ reaction + (tile + radius − inset) / walk + margin.</item>
    /// <item>SR-4 no jump-through: Active ≥ time the feet stay above the hit slab in one jump + one fixed step.</item>
    /// <item>SR-5 progress (only when SR-1c finds pockets): the per-cycle quiet window (stride + rest − Warning − Active) ≥
    /// reaction + grid depth / walk, so a player who waited in a pocket can always cross once per cycle.</item>
    /// <item>Hit volume: 0 ≤ inset &lt; radius (any capsule touching a hot slab is hit, including a body overhanging the seam by up to radius − inset); a safe band ≥ one capsule fits between two hot neighbours.</item>
    /// <item>Light push: the largest push needed (sampled over every hot tile) ≤ max push distance (maxSpeed / damping − motor cut-off).</item>
    /// </list>
    /// </summary>
    public static class PulseFloorRules
    {
        /// <summary>Motor cut-off: FirstPersonPlayerMotor zeroes the external velocity below 0.05 m/s (sqrMagnitude &lt; 0.0025).</summary>
        public const double MotorPushCutoff = 0.05;

        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        /// <summary>Seconds the feet stay above <paramref name="height"/> in a jump from flat ground with the given apex.</summary>
        public static double TimeAboveHeight(double apex, double height, double gravity)
        {
            if (apex <= height || gravity <= 0) return 0;
            return 2.0 * Math.Sqrt(2.0 * (apex - height) / gravity);
        }

        /// <summary>Worst escape walk: across a whole tile plus the part of the capsule that reaches past the inset edge.</summary>
        public static double EscapeDistance(double tile, double radius, double inset) { return tile + Math.Max(0, radius - inset); }

        public static double MinWarningSeconds(double tile, PulseFloorAssumptions a, double inset)
        {
            return a.reactionSeconds + EscapeDistance(tile, a.capsuleRadius, inset) / a.walkSpeed + a.escapeMarginSeconds;
        }

        /// <summary>Distance an exponentially fading push of <paramref name="speed"/> m/s travels before the motor cut-off.</summary>
        public static double PushDistance(double speed, double damping)
        {
            if (damping <= 0 || speed <= MotorPushCutoff) return 0;
            return (speed - MotorPushCutoff) / damping;
        }

        /// <summary>Initial speed that travels <paramref name="distance"/> metres (inverse of <see cref="PushDistance"/>).</summary>
        public static double PushSpeedFor(double distance, double damping)
        {
            return Math.Max(0, distance) * damping + MotorPushCutoff;
        }

        /// <summary>Quiet window per cycle: from the last Active end to the next cycle's first Warning (s).</summary>
        public static double CycleQuietSeconds(PulseFloorTimings t, double dt)
        {
            return (t.stride + t.rest - t.warning - t.active) * dt;
        }

        /// <summary>Quiet window between two steps inside a cycle (s); 0 means hot windows are back to back.</summary>
        public static double StepQuietSeconds(PulseFloorTimings t, double dt)
        {
            return Math.Max(0, t.stride - t.warning - t.active) * dt;
        }

        /// <summary>Largest push needed over every hot tile (sampled 5×5 per tile, side overhang included). −1 if a sample has no clear target.</summary>
        public static double WorstPushDistance(PulseFloorGrid grid, PulseFloorHitGeometry hit, PulseFloorAssumptions a)
        {
            var geo = new PulseFloorPushSolver.Geometry { inset = hit.seamInset, radius = a.capsuleRadius, margin = hit.pushMargin, landingDepth = hit.landingDepth };
            double worst = 0, half = grid.Width * 0.5;
            for (int g = 0; g < grid.GroupCount; g++)
                for (int r = 0; r < grid.Rows; r++)
                    for (int c = 0; c < grid.Columns; c++)
                    {
                        if (grid.GroupOf(r, c) != g) continue;
                        double x0 = c * grid.TileSize - half, z0 = r * grid.TileSize;
                        for (int i = 0; i <= 4; i++)
                            for (int j = 0; j <= 4; j++)
                            {
                                double x = x0 + grid.TileSize * i / 4.0, z = z0 + grid.TileSize * j / 4.0;
                                x = Math.Max(-half - a.sideOverhang, Math.Min(half + a.sideOverhang, x));
                                if (c == 0 && i == 0) x = -half - a.sideOverhang;
                                if (c == grid.Columns - 1 && i == 4) x = half + a.sideOverhang;
                                if (!PulseFloorPushSolver.Overlaps(grid, g, x, z, hit.seamInset, a.capsuleRadius)) continue;
                                var p = PulseFloorPushSolver.Solve(grid, g, x, z, geo);
                                if (!p.found) return -1;
                                if (p.distance > worst) worst = p.distance;
                            }
                    }
            return worst;
        }

        /// <summary>Checks everything. Returns true when there is no error. <paramref name="notes"/> may be null.</summary>
        public static bool Validate(PulseFloorGrid grid, PulseFloorTimings t, PulseFloorHitGeometry hit, PulseFloorAssumptions a,
                                    List<string> errors, List<string> notes)
        {
            int before = errors.Count;
            double dt = a.fixedStep > 0 ? a.fixedStep : 0.02;
            if (grid == null) { errors.Add("no grid"); return false; }

            // SR-1
            bool pockets = false;
            for (int g = 0; g < grid.GroupCount; g++)
            {
                var rep = PulseFloorRoutes.Analyse(grid, g);
                if (!rep.corridor) errors.Add("SR-1a: while G" + (g + 1) + " is hot there is no safe entry→exit corridor");
                if (rep.cellsWithoutEscape.Count > 0) errors.Add("SR-1b: G" + (g + 1) + " tiles with no safe neighbour: " + string.Join(" ", rep.cellsWithoutEscape.ToArray()));
                if (rep.strandedCells.Count > 0)
                {
                    pockets = true;
                    if (notes != null) notes.Add("SR-1c: while G" + (g + 1) + " is hot, safe pocket(s) not connected to the corridor: " +
                                                 string.Join(" ", rep.strandedCells.ToArray()) + " (safe; the player waits ≤ Warning + Active)");
                }
            }

            // SR-2 and reuse
            if (t.stride < t.warning + t.active)
                errors.Add("SR-2: stride " + F(t.stride * dt) + " s < Warning + Active " + F((t.warning + t.active) * dt) + " s (two groups could be hot at once)");
            if (2 * t.stride + t.rest < t.Total)
                errors.Add("Reuse: 2·stride + rest " + F((2 * t.stride + t.rest) * dt) + " s < one activation " + F(t.Total * dt) + " s (a group could be re-chosen before it is Idle)");

            // SR-3 escape
            double minWarn = MinWarningSeconds(grid.TileSize, a, hit.seamInset);
            if (t.warning * dt < minWarn - 1e-9)
                errors.Add("SR-3: Warning " + F(t.warning * dt) + " s < reaction " + F(a.reactionSeconds) + " + escape " +
                           F(EscapeDistance(grid.TileSize, a.capsuleRadius, hit.seamInset)) + " m / " + F(a.walkSpeed) + " m/s + margin " +
                           F(a.escapeMarginSeconds) + " = " + F(minWarn) + " s");
            else if (notes != null)
                notes.Add("SR-3: Warning " + F(t.warning * dt) + " s ≥ " + F(minWarn) + " s needed (slack " + F(t.warning * dt - minWarn) + " s); Preview adds " + F(t.preview * dt) + " s notice");

            // SR-4 no jump-through
            double air = TimeAboveHeight(a.jumpApex, hit.slabHeight, a.gravity);
            if (t.active * dt < air + dt - 1e-9)
                errors.Add("SR-4: Active " + F(t.active * dt) + " s < feet-above-slab " + F(air) + " s + one fixed step (a jump could sit out a whole Active)");

            // SR-5 progress when pockets exist
            double quiet = CycleQuietSeconds(t, dt);
            if (pockets)
            {
                double need = a.reactionSeconds + grid.Depth / a.walkSpeed;
                if (quiet < need - 1e-9)
                    errors.Add("SR-5: the pattern has safe pockets (SR-1c) but the cycle quiet window " + F(quiet) + " s < " + F(need) + " s (reaction + grid depth / walk)");
            }
            if (notes != null) notes.Add("Quiet window per cycle " + F(quiet) + " s; between steps " + F(StepQuietSeconds(t, dt)) + " s");

            // hit volume
            if (hit.seamInset < 0 || hit.seamInset >= a.capsuleRadius)
                errors.Add("Seam inset " + F(hit.seamInset) + " m must be ≥ 0 and < capsule radius " + F(a.capsuleRadius) + " m");
            if (grid.TileSize - 2 * (a.capsuleRadius - hit.seamInset) < 2 * a.capsuleRadius)
                errors.Add("Tile " + F(grid.TileSize) + " m too small: no capsule-wide safe band between two hot neighbours");
            if (hit.slabHeight <= 0) errors.Add("Hit slab height must be > 0");
            if (t.preview < 1) errors.Add("Preview must be at least one fixed step");

            // Light push
            if (hit.lightSeverity)
            {
                double worst = WorstPushDistance(grid, hit, a);
                double reach = PushDistance(hit.pushMaxSpeed, hit.pushDamping);
                if (worst < 0) errors.Add("Light push: some hot position has no clear target");
                else if (worst > reach + 1e-9)
                    errors.Add("Light push: worst case needs " + F(worst) + " m but max speed " + F(hit.pushMaxSpeed) + " m/s at damping " +
                               F(hit.pushDamping) + "/s reaches " + F(reach) + " m (the push would not clear the hot group)");
                else if (notes != null)
                    notes.Add("Light push: worst case " + F(worst) + " m ≤ reach " + F(reach) + " m");
            }
            return errors.Count == before;
        }
    }
}
