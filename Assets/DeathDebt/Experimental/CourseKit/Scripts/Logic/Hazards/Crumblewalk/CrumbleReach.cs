using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// Movement numbers the H15 skip / reach arithmetic uses. <see cref="MovementV2"/> = the Gate 0 live-verified Movement_V2
    /// (= Movement_V1_SyntyStaging values, disk-identical except m_Name): jump 1.4 m, gravity −20, walk 6.5, sprint 9,
    /// slide boost 1.3 (slide-jump 11.7, cap 12), coyote 0.1 s, capsule radius 0.35.
    /// </summary>
    public struct CrumbleMotorModel
    {
        public double jumpHeight;
        public double gravity;          // magnitude, m/s²
        public double walkSpeed;
        public double sprintSpeed;
        public double slideJumpSpeed;   // nominal (sprint × slideBoost)
        public double slideMaxSpeed;    // the motor's cap (worst case)
        public double coyoteTime;
        public double capsuleRadius;    // edge "lip" a capsule can still stand / catch on (worst case = radius)
        public double earlyTakeoff;     // how far before the edge a normal player leaves the ground (landing-window model)

        public static CrumbleMotorModel MovementV2
        {
            get
            {
                return new CrumbleMotorModel
                {
                    jumpHeight = 1.4, gravity = 20.0, walkSpeed = 6.5, sprintSpeed = 9.0,
                    slideJumpSpeed = 11.7, slideMaxSpeed = 12.0, coyoteTime = 0.1, capsuleRadius = 0.35, earlyTakeoff = 0.8
                };
            }
        }
    }

    /// <summary>A standable surface along a route, as a 1-D interval in metres (route distance).</summary>
    public struct CrumbleRouteSurface
    {
        public double start;
        public double end;
        public bool isTile;

        public static CrumbleRouteSurface Solid(double start, double end) { return new CrumbleRouteSurface { start = start, end = end, isTile = false }; }
        public static CrumbleRouteSurface Tile(double start, double end) { return new CrumbleRouteSurface { start = start, end = end, isTile = true }; }
    }

    /// <summary>
    /// TNC-LEP-003 S03 H15: closed-form jump reach for the Movement_V2 motor and the "cannot skip the Crumblewalk" check.
    /// Model: ballistic jump with v0 = √(2·g·h); planar speed held for the whole flight (the motor's air steer can only add speed up
    /// to max(take-off, run) — it never exceeds the take-off speed when running forward, FirstPersonPlayerMotor.AirSteer).
    /// <para><b>Centre flight</b> = speed × air time, take-off and landing at the capsule centre, same height: the "normal" reach.</para>
    /// <para><b>Worst-case gap</b> = the largest edge-to-edge gap that can physically be cleared: coyote (leave the edge, jump up to
    /// <c>coyoteTime</c> later, from <c>½·g·t²</c> lower) + a capsule-radius lip at take-off + a capsule-radius edge catch at landing.</para>
    /// A landing surface LOWER than the take-off (<paramref name="drop"/> &gt; 0) lengthens the flight; higher shortens it.
    /// Engine-free; EditMode tests pin the Movement_V2 values.
    /// </summary>
    public static class CrumbleReach
    {
        public static double JumpSpeed(double jumpHeight, double gravity)
        {
            return Math.Sqrt(2.0 * Math.Abs(gravity) * Math.Max(0.0, jumpHeight));
        }

        /// <summary>Time from take-off until the feet are back at take-off height − <paramref name="drop"/>.</summary>
        public static double AirTime(double jumpHeight, double gravity, double drop = 0.0)
        {
            double g = Math.Abs(gravity), v0 = JumpSpeed(jumpHeight, g);
            double disc = v0 * v0 + 2.0 * g * drop;
            if (disc < 0.0) return 0.0;   // landing surface above the apex: unreachable
            return (v0 + Math.Sqrt(disc)) / g;
        }

        public static double CentreFlight(double speed, double jumpHeight, double gravity, double drop = 0.0)
        {
            return speed * AirTime(jumpHeight, gravity, drop);
        }

        /// <summary>Largest edge-to-edge gap clearable at <paramref name="speed"/> with coyote + both edge lips (upper bound).</summary>
        public static double WorstCaseGap(double speed, CrumbleMotorModel m, double drop = 0.0)
        {
            double g = Math.Abs(m.gravity);
            double coyoteFall = 0.5 * g * m.coyoteTime * m.coyoteTime;
            return speed * m.coyoteTime + speed * AirTime(m.jumpHeight, g, drop - coyoteFall) + 2.0 * m.capsuleRadius;
        }

        /// <summary>
        /// Walk landing window on the next surface for a take-off between the edge and <c>earlyTakeoff</c> before it:
        /// (near, far) distances past the landing surface's near edge.
        /// </summary>
        public static void WalkLandingWindow(double gap, CrumbleMotorModel m, out double near, out double far)
        {
            double flight = CentreFlight(m.walkSpeed, m.jumpHeight, m.gravity);
            far = flight - gap;
            near = flight - m.earlyTakeoff - gap;
        }

        /// <summary>
        /// Longest time a walking player must stay on a tile of length <paramref name="tileLength"/> (landing at the near end of the
        /// window, walking to the far edge, then jumping). Cracking must be longer than this.
        /// </summary>
        public static double MaxWalkDwell(double tileLength, double gap, CrumbleMotorModel m)
        {
            double near, far;
            WalkLandingWindow(gap, m, out near, out far);
            return Math.Max(0.0, tileLength - Math.Max(0.0, near)) / m.walkSpeed;
        }

        /// <summary>A straight route: solid pad, <paramref name="tiles"/> tiles of length L separated by gaps g, solid pad.</summary>
        public static CrumbleRouteSurface[] StraightRoute(int tiles, double tileLength, double gap, double padLength = 4.0)
        {
            var list = new List<CrumbleRouteSurface> { CrumbleRouteSurface.Solid(-padLength, 0.0) };
            double x = 0.0;
            for (int i = 0; i < tiles; i++)
            {
                x += gap;
                list.Add(CrumbleRouteSurface.Tile(x, x + tileLength));
                x += tileLength;
            }
            x += gap;
            list.Add(CrumbleRouteSurface.Solid(x, x + padLength));
            return list.ToArray();
        }

        /// <summary>
        /// Minimum number of TILE surfaces a player must touch to get from the first to the last surface of
        /// <paramref name="route"/>, when any edge-to-edge gap ≤ <paramref name="reach"/> can be jumped and any gap ≤
        /// <paramref name="walkGap"/> can be walked. −1 = impossible. (Dijkstra, tile = cost 1, solid = cost 0.)
        /// </summary>
        public static int MinTileContacts(CrumbleRouteSurface[] route, double reach, double walkGap = 0.6)
        {
            if (route == null || route.Length == 0) return -1;
            int n = route.Length;
            var dist = new int[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++) dist[i] = int.MaxValue;
            dist[0] = 0;
            double hop = Math.Max(reach, walkGap);
            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                for (int i = 0; i < n; i++) if (!done[i] && dist[i] != int.MaxValue && (u < 0 || dist[i] < dist[u])) u = i;
                if (u < 0) break;
                done[u] = true;
                for (int v = 0; v < n; v++)
                {
                    if (v == u || done[v]) continue;
                    double gapUV = route[v].start > route[u].end ? route[v].start - route[u].end
                                 : route[u].start > route[v].end ? route[u].start - route[v].end : 0.0;
                    if (gapUV > hop) continue;
                    int nd = dist[u] + (route[v].isTile ? 1 : 0);
                    if (nd < dist[v]) dist[v] = nd;
                }
            }
            return dist[n - 1] == int.MaxValue ? -1 : dist[n - 1];
        }
    }
}
