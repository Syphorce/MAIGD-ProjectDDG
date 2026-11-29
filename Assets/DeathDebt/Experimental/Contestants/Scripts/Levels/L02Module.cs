using System;
using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003: one reusable challenge composition (a module prefab under Experimental/Contestants/Level02/Modules).
    /// A module is a bay along +Z from local z = 0 (entry) to z = <see cref="length"/> (exit gate). It owns:
    /// <list type="bullet">
    /// <item>its CourseKit hazards (sweepers, movers, dispensers, doors) — switched on only during its own phase;</item>
    /// <item>its cannon sockets (<see cref="L02CannonSocket"/>, turned into level data by the builder);</item>
    /// <item>its route nodes (<see cref="L02RouteNode"/>), exit gate, collapsible floors and optional final zone.</item>
    /// </list>
    /// <see cref="Level02Controller"/> drives every module through the same lifecycle: Reset → (phase) hazards on + previous gate
    /// open → (next phase) hazards off, gate open, warned collapse. Edit the prefab freely; the builder never rewrites prefab content.
    /// </summary>
    public class L02Module : MonoBehaviour
    {
        [Serializable]
        public class HazardGroup
        {
            [Tooltip("Functional hazard group, e.g. 'Linear cannon crossfire'. Decorative objects and identical duplicates are not groups.")]
            public string label = "";
            [Tooltip("Reused source (prefab / asset / component), for the catalog.")]
            public string source = "";
            [Tooltip("Player skill it tests.")]
            public string skill = "";
        }

        [Header("Identity (stable)")]
        [Tooltip("Stable module ID, e.g. L02-M03. Used by logs, the catalog, single-module launch and progress data.")]
        public string moduleId = "L02-M00";
        public string displayName = "Module";
        [Tooltip("1 = introductory, 2 = intermediate, 3 = advanced (TEMP intent).")]
        [Range(0, 3)] public int difficulty = 1;
        [TextArea] public string primaryChallenge = "";
        [Tooltip("Start pad (no hazards; the first gate). Not counted as a challenge module.")]
        public bool isStartPad;

        [Header("Hazard composition (counted by the validator)")]
        public List<HazardGroup> hazardGroups = new List<HazardGroup>();

        [Header("Layout (local space)")]
        [Tooltip("Bay length along +Z (metres). The next module is placed at this offset.")]
        [Min(2f)] public float length = 20f;
        [Tooltip("Bay width along X (metres), for bounds and the overview.")]
        [Min(2f)] public float width = 12f;
        [Tooltip("Highest walkable floor in this module relative to its root (ramps).")]
        public float exitFloorHeight = 0f;

        [Header("Parts")]
        [Tooltip("The barrier at the exit (z = length). Opens (sinks) when the NEXT module's phase starts.")]
        public Transform exitGate;
        [Tooltip("Where contestants wait for the exit gate.")]
        public L02RouteNode holdNode;
        [Tooltip("Nodes a contestant arrives at from the previous module (the builder links the previous exits to these).")]
        public List<L02RouteNode> entryNodes = new List<L02RouteNode>();
        [Tooltip("Last nodes before the exit gate.")]
        public List<L02RouteNode> exitNodes = new List<L02RouteNode>();
        [Tooltip("Spawn points (start pad / single-module tests). Children of the module.")]
        public List<Transform> spawnPoints = new List<Transform>();
        [Tooltip("Final-area zone centre (only the last module). Radius below.")]
        public Transform finalZone;
        [Min(0.5f)] public float finalZoneRadius = 4f;
        [Tooltip("DR-01: this module's floor collapses after its phase (the last module never collapses).")]
        public bool collapses = true;
        [Tooltip("DR-01: seconds over which the floor drops from the entry end to the exit end after the warning (a wave, like crumbling tiles; contestants near the exit get the most time).")]
        [Min(0f)] public float collapseWaveSeconds = 2f;
        [Header("TNC-NPC-006 Addendum 01 GD-26 (TEMP)")]
        [Tooltip("Qualified pen centre (last module only): a protected holding area BEHIND the finish, outside every hazard's reach. " +
                 "In Free Race / Pursuit, entering it = finishing (qualification). Timed Gates (EXP-A) keeps using the final zone above.")]
        public Transform qualifyZone;
        [Tooltip("Half extents (x, z) of the qualified pen's qualification box (metres, module-local axes).")]
        public Vector2 qualifyZoneHalfSize = new Vector2(4.5f, 3f);
        [Tooltip("Route node inside the pen (kind Finish): where qualified contestants wait for the stage to resolve.")]
        public L02RouteNode qualifyNode;
        [Tooltip("Door mazes are re-seeded per attempt (variety).")]
        public CourseDoorMaze doorMaze;

        [Header("TNC-NPC-005 perimeter + catalog (TEMP)")]
        [Tooltip("What falling off this module's edge does in live play. Inherit = the level's pit rule (NPC-003/004 behaviour).")]
        public PerimeterRule perimeterRule = PerimeterRule.InheritLevel;
        [Tooltip("DamageAndReset: health lost per fall (existing penalty path; lethal only when health is that low).")]
        [Min(1)] public int perimeterDamage = 20;
        [Tooltip("Catalog status, e.g. 'NEW (NPC-005) — HCD review pending'. Never 'APPROVED' unless the HCD approved it.")]
        public string catalogStatus = "";
        [Tooltip("Editable difficulty knob used by the builder/validator notes (1 = easy … 3 = hard). Runtime scales are on the course config.")]
        public string difficultyNotes = "";

        // ---- runtime ----
        readonly List<CoursePiece> pieces = new List<CoursePiece>();
        readonly List<L02CollapseFloor> floors = new List<L02CollapseFloor>();
        readonly List<L02RouteNode> nodes = new List<L02RouteNode>();
        readonly List<L02CashPickup> pickups = new List<L02CashPickup>();
        public IReadOnlyList<L02CashPickup> Pickups => pickups;
        Vector3 gateHome;
        bool gateCaptured;
        float gateOpenStart = -1f;
        public bool GateOpen { get; private set; }
        public bool HazardsActive { get; private set; }
        public bool CollapseWarning { get { foreach (var f in floors) if (f != null && f.IsWarning) return true; return false; } }
        public bool Collapsed { get { foreach (var f in floors) if (f != null && f.IsCollapsed) return true; return false; } }
        public IReadOnlyList<L02RouteNode> Nodes => nodes;
        public IReadOnlyList<CoursePiece> Pieces => pieces;
        public IReadOnlyList<L02CollapseFloor> Floors => floors;
        public int SequenceIndex { get; set; } = -1;

        public void Collect()
        {
            pieces.Clear(); floors.Clear(); nodes.Clear();
            GetComponentsInChildren(true, pieces);
            // Tumble cubes spawned at runtime belong to their spawner; only pieces present in the prefab are driven here.
            GetComponentsInChildren(true, floors);
            GetComponentsInChildren(true, nodes);
            GetComponentsInChildren(true, pickups);
            foreach (var n in nodes) n.module = this;
            if (exitGate != null && !gateCaptured) { gateHome = exitGate.localPosition; gateCaptured = true; }
        }

        /// <summary>Attempt start / transition: hazards idle and reset, gate closed, floors solid, door pattern re-seeded.</summary>
        public void ResetModule(int seed)
        {
            if (pieces.Count == 0 && nodes.Count == 0) Collect();
            if (doorMaze != null) doorMaze.fixedSeed = seed;
            foreach (var p in pieces) if (p != null) { p.CourseReset(CourseResetScope.FullRestart); p.CourseSetActive(false); }
            HazardsActive = false;
            foreach (var f in floors) if (f != null) f.ResetNow();
            GateOpen = false;
            BarrierRaised = false;
            gateOpenStart = -1f;
            if (exitGate != null && gateCaptured) { exitGate.localPosition = gateHome; SetGateColliders(true); }
        }

        /// <summary>
        /// This module's phase begins (true) or ends (false). CourseKit pieces run their own clock from the start of the phase.
        /// QA-N3-01: when a phase ENDS ("quiet old module") moving platforms keep moving until the floor collapses (they are traversal,
        /// not a threat; freezing them stranded riders over the pit). Pass <paramref name="includeMovers"/> = true to stop them too
        /// (outcome / reset).
        /// </summary>
        public void SetHazardsActive(bool on, bool includeMovers = false, bool keepRotators = false)
        {
            if (HazardsActive == on && (on || !includeMovers)) return;
            HazardsActive = on;
            foreach (var p in pieces)
            {
                if (p == null) continue;
                if (!on && !includeMovers && p is CourseLinearMover) continue;
                if (!on && !includeMovers && keepRotators && p is CourseRotator) continue; // TNC-NPC-005: sweepers turn until the collapse
                if (on) { if (p is CourseLinearMover && p.PieceActive) continue; p.CourseReset(CourseResetScope.RunStart); }
                p.CourseSetActive(on);
            }
        }

        public void OpenGate()
        {
            if (GateOpen) return;
            GateOpen = true;
            gateOpenStart = Time.time;
            SetGateColliders(false);
        }

        /// <summary>DR-03: after this module has collapsed its exit barrier rises again behind the contestants, so a knockback from
        /// the next module cannot throw anyone back into the void. <see cref="GateOpen"/> stays true (the gate was opened this attempt).</summary>
        public void RaiseBarrierBehind()
        {
            if (exitGate == null || !gateCaptured) return;
            gateOpenStart = -1f;
            exitGate.localPosition = gateHome;
            SetGateColliders(true);
            BarrierRaised = true;
        }

        public bool BarrierRaised { get; private set; }

        void SetGateColliders(bool on)
        {
            if (exitGate == null) return;
            foreach (var c in exitGate.GetComponentsInChildren<Collider>(true)) if (!c.isTrigger) c.enabled = on;
        }

        /// <summary>Every floor warns now; each drops after <paramref name="seconds"/> plus its share of the wave (entry end first).</summary>
        public void BeginCollapseWarning(float seconds)
        {
            foreach (var f in floors)
            {
                if (f == null) continue;
                float z01 = Mathf.Clamp01(transform.InverseTransformPoint(f.transform.position).z / Mathf.Max(0.1f, length));
                f.BeginWarning(seconds + collapseWaveSeconds * z01);
            }
        }
        public void Collapse() { foreach (var f in floors) if (f != null) f.Collapse(); }

        /// <summary>Freezes (or resumes) every floor's warning countdown: nothing collapses outside live play.</summary>
        public void SetCollapsePaused(bool paused) { foreach (var f in floors) if (f != null) f.Paused = paused; }

        void Update()
        {
            if (exitGate == null || gateOpenStart < 0f) return;
            float t = Mathf.Clamp01((Time.time - gateOpenStart) / 0.8f);
            exitGate.localPosition = gateHome + Vector3.down * 3.4f * t;
        }

        /// <summary>World-space test: is <paramref name="p"/> inside this bay (generous height band)?</summary>
        public bool Contains(Vector3 p)
        {
            var l = transform.InverseTransformPoint(p);
            return l.z >= -0.25f && l.z <= length + 0.25f && Mathf.Abs(l.x) <= width * 0.5f + 0.5f && l.y > -3.5f && l.y < exitFloorHeight + 8f;
        }

        public bool InFinalZone(Vector3 p)
        {
            if (finalZone == null) return false;
            var d = p - finalZone.position; d.y = 0f;
            return d.sqrMagnitude <= finalZoneRadius * finalZoneRadius;
        }

        /// <summary>GD-26: is <paramref name="p"/> inside the qualified pen (box, generous height band)?</summary>
        public bool InQualifyZone(Vector3 p)
        {
            if (qualifyZone == null) return false;
            var l = qualifyZone.InverseTransformPoint(p);
            return Mathf.Abs(l.x) <= qualifyZoneHalfSize.x && Mathf.Abs(l.z) <= qualifyZoneHalfSize.y && l.y > -1.5f && l.y < 4f;
        }

        public Vector3 Center => transform.TransformPoint(new Vector3(0f, 0f, length * 0.5f));

        void OnDrawGizmos()
        {
            var cfg = Level02Controller.GizmoConfig;
            if (cfg != null && !cfg.showModuleBounds) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = isStartPad ? new Color(0.5f, 0.5f, 0.5f, 0.6f) : new Color(1f, 0.6f, 0.1f, 0.6f);
            Gizmos.DrawWireCube(new Vector3(0f, 1.5f, length * 0.5f), new Vector3(width, 3f, length));
            Gizmos.matrix = Matrix4x4.identity;
            if (finalZone != null) { Gizmos.color = Color.white; Gizmos.DrawWireSphere(finalZone.position, finalZoneRadius); }
            if (qualifyZone != null) { Gizmos.color = Color.green; Gizmos.matrix = qualifyZone.localToWorldMatrix; Gizmos.DrawWireCube(new Vector3(0f, 1f, 0f), new Vector3(qualifyZoneHalfSize.x * 2f, 2f, qualifyZoneHalfSize.y * 2f)); Gizmos.matrix = Matrix4x4.identity; }
        }
    }
}
