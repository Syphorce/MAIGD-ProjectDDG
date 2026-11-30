using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using DeathDebt.Experimental.CourseKit.Hazards;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-NPC-006 GD-20/21: what a contestant can SEE of a timed course hazard right now (its telegraph), never its schedule.</summary>
    public enum DangerState
    {
        /// <summary>Neutral look; nothing will hurt here now.</summary>
        Safe = 0,
        /// <summary>An early telegraph (H10 Preview outline): safe now, will be dangerous soon.</summary>
        Telegraph = 1,
        /// <summary>The warning telegraph (H09 red pulse, H10 hatch pulse): the dangerous motion follows.</summary>
        Imminent = 2,
        /// <summary>The hazard can hit now (H09 Advance/Dwell, H10 Active).</summary>
        Hot = 3,
        /// <summary>Visibly winding down (H09 jaws retracting): no hit, but not yet open.</summary>
        Recovering = 4,
    }

    /// <summary>One observable danger region: a world box (centre, half extents, rotation) and its visible state.</summary>
    public struct DangerZone
    {
        public Vector3 center, halfExtents;
        public Quaternion rotation;
        public DangerState state;
        /// <summary>Stable identity of the hazard (the piece) and of the zone inside it (gate / tile group).</summary>
        public CoursePiece piece;
        public int zoneId;
        /// <summary>A crouched / sliding body passes under it even when Hot (H09 Ceiling variant).</summary>
        public bool crouchPasses;
        /// <summary>0..1 how open the passage looks (H09 jaw offsets; 1 for floors).</summary>
        public float openness;
        public string label;

        public bool Contains(Vector3 p, float margin)
        {
            var l = Quaternion.Inverse(rotation) * (p - center);
            return Mathf.Abs(l.x) <= halfExtents.x + margin && Mathf.Abs(l.z) <= halfExtents.z + margin && l.y >= -halfExtents.y - 0.5f && l.y <= halfExtents.y + 0.5f;
        }

        /// <summary>Does the flat segment a→b cross this zone (with a body margin)? Sampled every 0.25 m.</summary>
        public bool Crosses(Vector3 a, Vector3 b, float margin)
        {
            var d = b - a; d.y = 0f;
            int n = Mathf.Max(1, Mathf.CeilToInt(d.magnitude / 0.25f));
            for (int i = 0; i <= n; i++) { var p = a + d * (i / (float)n); p.y = center.y; if (Contains(p, margin)) return true; }
            return false;
        }
    }

    /// <summary>
    /// TNC-NPC-006 GD-20/21 shared hazard perception. Reads ONLY the visible state of the existing LEP-003 hazards through their
    /// public read-only members (no hazard code changed):
    /// <list type="bullet">
    /// <item><b>H09 Piston Crusher</b>: one zone per gate = its footprint (laneWidth × gateLength, to the jaw top). Phase → state from
    /// what the player sees: Idle = Safe, Warning (red 2 Hz pulse) = Imminent, Advance/Dwell (solid red, jaws moving) = Hot,
    /// Retract = Recovering (with the observed jaw openness). Off = Safe.</item>
    /// <item><b>H10 Pulse Floor</b>: one zone per TILE of a non-idle group: Preview outline = Telegraph, Warning hatch = Imminent,
    /// Active = Hot; Idle and Cooldown tiles are not listed (Safe).</item>
    /// </list>
    /// No remaining-time, next-group or schedule value is read: anything about the future is learned by watching (see
    /// <see cref="HazardWatch"/>), exactly as a player learns a rhythm.
    /// </summary>
    public static class CourseHazardPerception
    {
        /// <summary>Appends the zones of <paramref name="piece"/> (none when it is not an H09/H10 or is inactive).</summary>
        public static void Collect(CoursePiece piece, List<DangerZone> into, bool includeSafe = false)
        {
            if (piece == null || !piece.isActiveAndEnabled) return;
            if (piece is H09PistonCrusher h9) CollectH09(h9, into, includeSafe);
            else if (piece is PulseFloorPiece h10) CollectH10(h10, into, includeSafe);
        }

        public static bool IsTimedHazard(CoursePiece p) => p is H09PistonCrusher || p is PulseFloorPiece;

        public static DangerState StateOf(PistonPhase ph)
        {
            switch (ph)
            {
                case PistonPhase.Warning: return DangerState.Imminent;
                case PistonPhase.Advance:
                case PistonPhase.Dwell: return DangerState.Hot;
                case PistonPhase.Retract: return DangerState.Recovering;
                default: return DangerState.Safe;
            }
        }

        public static DangerState StateOf(PulseFloorPhase ph)
        {
            switch (ph)
            {
                case PulseFloorPhase.Preview: return DangerState.Telegraph;
                case PulseFloorPhase.Warning: return DangerState.Imminent;
                case PulseFloorPhase.Active: return DangerState.Hot;
                default: return DangerState.Safe;
            }
        }

        static void CollectH09(H09PistonCrusher h, List<DangerZone> into, bool includeSafe)
        {
            var st = h.PieceActive ? StateOf(h.Phase) : DangerState.Safe;
            if (st == DangerState.Safe && !includeSafe) return;
            float open = 1f;
            if (h.Stroke > 1e-3f) for (int i = 0; i < h.PistonCount; i++) open = Mathf.Min(open, 1f - Mathf.Clamp01(h.PistonOffset(i) / h.Stroke));
            float top = h.variant == H09PistonCrusher.Variant.Ceiling ? h.RestUnderside : h.jawTop;
            var t = h.transform;
            into.Add(new DangerZone
            {
                center = t.TransformPoint(new Vector3(0f, top * 0.5f, 0f)),
                halfExtents = new Vector3(h.laneWidth * 0.5f, top * 0.5f, h.gateLength * 0.5f),
                rotation = t.rotation, state = st, piece = h, zoneId = 0,
                crouchPasses = h.variant == H09PistonCrusher.Variant.Ceiling && !h.fullClosure, openness = open,   // fullClosure: flush to the floor = a timing gate
                label = "H09 " + (string.IsNullOrEmpty(h.pieceId) ? h.name : h.pieceId),
            });
        }

        static readonly List<int> cells = new List<int>(32);
        static void CollectH10(PulseFloorPiece f, List<DangerZone> into, bool includeSafe)
        {
            var g = f.Grid;
            if (g == null || !f.IsValid) return;
            var t = f.transform;
            float half = (float)g.TileSize * 0.5f - f.seamInset;
            for (int grp = 0; grp < g.GroupCount; grp++)
            {
                var st = StateOf(f.GroupPhase(grp));
                if (st == DangerState.Safe && !includeSafe) continue;
                cells.Clear();
                g.CellsOfGroup(grp, cells);
                foreach (int idx in cells)
                {
                    g.CellCenter(g.RowOf(idx), g.ColOf(idx), out double x, out double z);
                    into.Add(new DangerZone
                    {
                        center = t.TransformPoint(new Vector3((float)x, f.hitSlabHeight * 0.5f, (float)z)),
                        halfExtents = new Vector3(half, f.hitSlabHeight * 0.5f, half),
                        rotation = t.rotation, state = st, piece = f, zoneId = grp, openness = 1f,
                        label = "H10 " + PulseFloorGrid.CellName(g.RowOf(idx), g.ColOf(idx)),
                    });
                }
            }
        }
    }

    /// <summary>
    /// Per-contestant memory of what it has WATCHED a timed hazard do: when the current visible state began, and how long the last
    /// complete period of each state lasted. A contestant that has not yet watched a full period does not know its length (it waits
    /// and watches, unless it is a daredevil). Pure observation; nothing is read from the hazard's schedule.
    /// </summary>
    public sealed class HazardWatch
    {
        sealed class Seen { public DangerState state; public float since; public bool sawStart; public readonly float[] last = { -1f, -1f, -1f, -1f, -1f }; }
        readonly Dictionary<long, Seen> seen = new Dictionary<long, Seen>();

        static long Key(CoursePiece p, int zone) => ((long)p.GetInstanceID() << 8) ^ (uint)zone;

        /// <summary>Feeds one observation; returns seconds the zone has looked like its current state (0 on first sight).</summary>
        public float Observe(CoursePiece p, int zone, DangerState s, float now)
        {
            var k = Key(p, zone);
            if (!seen.TryGetValue(k, out var e)) { seen[k] = e = new Seen { state = s, since = now, sawStart = false }; return 0f; }
            if (e.state != s)
            {
                if (e.sawStart) e.last[(int)e.state] = now - e.since;   // a whole period of the old state was watched
                e.state = s; e.since = now; e.sawStart = true;
            }
            return now - e.since;
        }

        /// <summary>Length of the last complete period of <paramref name="state"/> this contestant watched, or −1 when unknown.</summary>
        public float Learned(CoursePiece p, int zone, DangerState state) => seen.TryGetValue(Key(p, zone), out var e) ? e.last[(int)state] : -1f;
        public void Clear() => seen.Clear();
    }
}
