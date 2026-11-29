using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 (DR-03 fairness, Platform Gap): a low barrier at a pit edge that opens only while a moving platform is docked
    /// against it (its deck edge within <see cref="dockTolerance"/> of this gate). Everyone sees it go down and up; nobody can walk
    /// off the edge into an empty pit while waiting. Reads the mover's current pose (no schedule).
    /// </summary>
    public class L02DockGate : MonoBehaviour
    {
        [Tooltip("The platform this gate serves.")]
        public CourseLinearMover mover;
        [Tooltip("Half the deck length along the travel axis (m).")]
        public float deckHalfLength = 1.75f;
        [Tooltip("+1: the platform docks on this gate's +Z side; −1: on its −Z side (module space).")]
        public float side = 1f;
        [Tooltip("Open while the deck edge is within this distance of the gate (m).")]
        public float dockTolerance = 0.45f;
        [Tooltip("The barrier that sinks when docked.")]
        public Transform barrier;

        public bool Open { get; private set; }

        /// <summary>The dock gate within <paramref name="radius"/> m of <paramref name="p"/> (null = none). NPCs read whether it is open.</summary>
        public static L02DockGate Near(Vector3 p, float radius)
        {
            foreach (var g in all) if (g != null && g.isActiveAndEnabled && (g.transform.position - p).sqrMagnitude <= radius * radius) return g;
            return null;
        }
        static readonly System.Collections.Generic.List<L02DockGate> all = new System.Collections.Generic.List<L02DockGate>();
        void Awake() { if (!all.Contains(this)) all.Add(this); }
        void OnDestroy() { all.Remove(this); }
        Vector3 home;
        bool captured;
        Collider[] cols;

        void Capture()
        {
            if (captured || barrier == null) return;
            captured = true;
            home = barrier.localPosition;
            cols = barrier.GetComponentsInChildren<Collider>(true);
        }

        void OnEnable() { Capture(); Set(false); }

        L02Module module;

        void Update()
        {
            if (mover == null || barrier == null) return;
            Capture();
            if (module == null) module = GetComponentInParent<L02Module>();
            if (module != null && module.Collapsed) { if (barrier.gameObject.activeSelf) barrier.gameObject.SetActive(false); return; }
            if (!barrier.gameObject.activeSelf) barrier.gameObject.SetActive(true);
            var parent = transform.parent != null ? transform.parent : transform;
            float gateZ = parent.InverseTransformPoint(transform.position).z;
            float deckZ = parent.InverseTransformPoint(mover.transform.position).z;
            float edgeZ = deckZ - side * deckHalfLength;           // the deck end facing this gate
            bool docked = Mathf.Abs(edgeZ - gateZ) <= dockTolerance && mover.isActiveAndEnabled;
            if (docked != Open) Set(docked);
            float target = Open ? -1.25f : 0f;
            var p = barrier.localPosition;
            p.y = Mathf.MoveTowards(p.y, home.y + target, Time.deltaTime * 6f);
            barrier.localPosition = p;
        }

        void Set(bool open)
        {
            Open = open;
            if (cols != null) foreach (var c in cols) if (c != null && !c.isTrigger) c.enabled = !open;
        }
    }
}
