using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003: an editable route annotation inside a module prefab. Contestants (and the QA autopilot) follow links from node to
    /// node; the <see cref="kind"/> says what to watch for before moving on (a gap to jump, a platform to wait for, a sweeper gap, a
    /// door choice). Nodes never move anyone: the navigator only turns them into a goal and button presses for the shared motor.
    /// Place nodes so each link is a straight, walkable line (or a deliberate jump / platform step). Cross-module links are made by
    /// the builder: a module's <see cref="L02Module.exitNodes"/> connect to the next module's <see cref="L02Module.entryNodes"/>.
    /// </summary>
    public class L02RouteNode : MonoBehaviour
    {
        [Tooltip("Stable ID inside the module (logs, catalog). Example: M03-BOARD-A.")]
        public string nodeId = "";
        public L02NodeKind kind = L02NodeKind.Waypoint;
        [Tooltip("Next nodes (travel order). Several = a route choice; each contestant picks by its personality.")]
        public List<L02RouteNode> next = new List<L02RouteNode>();
        [Tooltip("Arrival radius in metres (horizontal).")]
        [Min(0.2f)] public float radius = 0.9f;
        [Tooltip("0 = safe/slow route, 1 = risky/fast route. Daredevils prefer high, Cautious contestants prefer low (TEMP weights).")]
        [Range(0f, 1f)] public float routeRisk = 0.5f;

        [Header("Traversal references (only for the matching kind)")]
        [Tooltip("PlatformBoard / PlatformRide: the platform mover this step depends on.")]
        public CourseLinearMover mover;
        [Tooltip("SweeperCross: the rotator to time.")]
        public CourseRotator rotator;
        [Tooltip("SweeperCross: arm reach in metres from the hub (the danger circle).")]
        public float sweeperReach = 5f;
        [Tooltip("Door: the door this node walks through.")]
        public CourseBumperDoor door;
        [Tooltip("TNC-NPC-005 JumpGap: a hop at run speed (no sprint): stepping stones sized for the shared V2 run jump (~4.9 m). Off = sprint jump (~6.7 m).")]
        public bool hop;
        [Tooltip("TNC-NPC-006 GD-20/21: HazardGate nodes: the timed hazard (H09 Piston Crusher / H10 Pulse Floor) this node waits for.")]
        public CoursePiece hazard;

        [System.NonSerialized] public L02Module module;
        [System.NonSerialized] public int order;     // progress order along the course (set at runtime: BFS from the start)

        public Vector3 Position => transform.position;

        void OnDrawGizmos()
        {
            var cfg = Level02Controller.GizmoConfig;
            if (cfg != null && !cfg.showRouteGizmos) return;
            Gizmos.color = KindColor(kind);
            Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.1f, radius);
            foreach (var n in next)
            {
                if (n == null) continue;
                var a = transform.position + Vector3.up * 0.2f;
                var b = n.transform.position + Vector3.up * 0.2f;
                Gizmos.DrawLine(a, b);
                var dir = (b - a).normalized;
                var side = Vector3.Cross(Vector3.up, dir) * 0.25f;
                Gizmos.DrawLine(b, b - dir * 0.5f + side);
                Gizmos.DrawLine(b, b - dir * 0.5f - side);
            }
        }

        public static Color KindColor(L02NodeKind k)
        {
            switch (k)
            {
                case L02NodeKind.Hold: return new Color(0.3f, 0.9f, 1f);
                case L02NodeKind.JumpGap: return new Color(1f, 0.85f, 0.1f);
                case L02NodeKind.PlatformBoard:
                case L02NodeKind.PlatformRide: return new Color(0.7f, 0.4f, 1f);
                case L02NodeKind.SweeperCross: return new Color(1f, 0.45f, 0.1f);
                case L02NodeKind.DoorChoice:
                case L02NodeKind.Door: return new Color(0.4f, 1f, 0.5f);
                case L02NodeKind.Narrow: return new Color(1f, 0.4f, 0.6f);
                case L02NodeKind.Finish: return new Color(1f, 1f, 1f);
                default: return new Color(0.6f, 0.8f, 0.6f);
            }
        }
    }
}
