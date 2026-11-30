using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003: a cannon placement inside a module prefab. Cannons stay LEVEL DATA (production <see cref="PlacedCannon"/> records
    /// built by <see cref="RunStateMachine"/> each intro): the builder (Death Debt ▸ TNC-NPC-003 ▸ Rebuild Level 02) turns every socket
    /// into a placed cannon on the Level 02 level asset plus one authored spawner bound to it, in the module's phase wave.
    /// The socket's blue arrow (+Z) points INTO the bay; the cannon emerges out of the wall behind it (wall cannon convention).
    /// Values are TEMP. Changing a socket needs a Rebuild (the level asset is regenerated from sockets; nothing else is overwritten).
    /// </summary>
    public class L02CannonSocket : MonoBehaviour
    {
        [Tooltip("Cannon hazard (Settings/CannonHazards): Cube = Linear, Half-Moon = Snapshot, Cone = Homing.")]
        public HazardDefinition hazard;
        [Tooltip("Hazard group this cannon belongs to (L02Module.hazardGroups label). Several sockets may share one group.")]
        public string group = "";
        [Header("Fire pattern (TEMP; seconds from the module's phase start)")]
        [Min(0f)] public float firstShotDelay = 1.5f;
        [Min(0.3f)] public float interval = 3f;
        [Tooltip("Live + warning cap for this cannon. 0 = no cap.")]
        [Min(0)] public int maxActive = 2;
        [Tooltip("0 = the hazard's own warning time.")]
        [Min(0f)] public float warningOverride = 0f;

        [Tooltip("TNC-A7: ceiling mount (the cannon hangs from an overhead gantry, +Y of the mount points DOWN). Use it with a hazard " +
                 "whose steering aims in 3D (A7 'CannonCubeCeiling': straight-line snapshot shot at the target's body point).")]
        public bool ceiling;

        /// <summary>Wall-cannon mount angles in the production convention (x = −90, y = outward bearing); ceiling = (180, bearing, 0).</summary>
        public Vector3 MountEuler
        {
            get
            {
                if (ceiling)
                {
                    var f = transform.forward; f.y = 0f;
                    float b = f.sqrMagnitude > 1e-6f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : 0f;
                    return new Vector3(180f, b, 0f);
                }
                var outward = -transform.forward; outward.y = 0f;
                float yaw = outward.sqrMagnitude > 1e-6f ? Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg : 0f;
                return new Vector3(-90f, yaw, 0f);
            }
        }

        void OnDrawGizmos()
        {
            Gizmos.color = hazard == null ? Color.gray : hazard.kind == HazardKind.Cube ? new Color(1f, 0.3f, 0.2f) : hazard.kind == HazardKind.HalfMoon ? new Color(1f, 0.8f, 0.1f) : new Color(0.3f, 0.7f, 1f);
            Gizmos.DrawWireCube(transform.position, Vector3.one * 0.6f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward * 2f);
        }
    }
}
