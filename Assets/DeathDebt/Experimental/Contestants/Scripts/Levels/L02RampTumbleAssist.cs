using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-004 GD-06 — keeps released tumble cubes tumbling DOWN a ramp. A 3 m cube on a gentle (≈ 9.5°), high-friction ramp
    /// only tumbles while it has momentum and loses energy at every face impact, so after the drop from an elevated dispenser most
    /// cubes stalled near the top (Engineering probe E4/E4b). While a live cube from <see cref="spawners"/> is over the ramp
    /// (module-local Z between <see cref="rampStartZ"/> and <see cref="rampEndZ"/>) and not in free fall, this adds ordinary
    /// Rigidbody acceleration until it moves downhill at <see cref="minDownhillSpeed"/> and spins forward at
    /// <see cref="minTumbleDegreesPerSecond"/>. It never adds anything above those minimums (the spawner's speed cap still applies)
    /// and does nothing to a cube that is not alive (pooled/expired). Values come from <see cref="Level02Config"/> at RESET.
    /// Lives on the module root (reusable in any module with a ramp and CourseTumblerSpawners); CourseKit is not modified.
    /// </summary>
    public class L02RampTumbleAssist : MonoBehaviour
    {
        [Tooltip("The dispensers whose cubes are assisted.")]
        public List<CourseTumblerSpawner> spawners = new List<CourseTumblerSpawner>();
        [Tooltip("Module-local downhill direction (horizontal). The NPC-003 Tumble Ramp climbs along +Z, so downhill is −Z.")]
        public Vector3 localDownhill = Vector3.back;
        [Tooltip("Module-local Z where the ramp starts (bottom) and ends (top, plus the dispenser landing zone).")]
        public float rampStartZ = 3f, rampEndZ = 22f;
        [Header("RESET from Level02Config (TEMP)")]
        [Min(0f)] public float minDownhillSpeed = 3.5f;
        [Min(0f)] public float minTumbleDegreesPerSecond = 120f;
        [Min(0f)] public float assistAcceleration = 6f;
        [Min(0f)] public float spinAcceleration = 8f;

        /// <summary>QA: physics steps in which at least one cube was assisted.</summary>
        public int AssistedSteps { get; private set; }

        public void Apply(Level02Config cfg)
        {
            if (cfg == null) return;
            minDownhillSpeed = cfg.cubeMinDownhillSpeed;
            minTumbleDegreesPerSecond = cfg.cubeMinTumbleDegreesPerSecond;
            enabled = cfg.cubeTumbleAssist;
        }

        void FixedUpdate()
        {
            var down = transform.TransformDirection(localDownhill); down.y = 0f;
            if (down.sqrMagnitude < 1e-6f) return;
            down.Normalize();
            var axis = Vector3.Cross(Vector3.up, down); // forward tumble about this axis
            float minSpin = minTumbleDegreesPerSecond * Mathf.Deg2Rad;
            bool any = false;
            foreach (var sp in spawners)
            {
                if (sp == null || !sp.isActiveAndEnabled) continue;
                foreach (var cube in sp.GetComponentsInChildren<CourseTumbleCube>(false))
                {
                    if (!cube.Alive) continue;
                    var rb = cube.Body;
                    if (rb.isKinematic) continue;
                    var local = transform.InverseTransformPoint(rb.position);
                    if (local.z < rampStartZ || local.z > rampEndZ) continue;
                    if (rb.linearVelocity.y < -4f) continue; // still falling out of the dispenser
                    if (Vector3.Dot(rb.linearVelocity, down) < minDownhillSpeed) { rb.AddForce(down * assistAcceleration, ForceMode.Acceleration); any = true; }
                    if (Vector3.Dot(rb.angularVelocity, axis) < minSpin) { rb.AddTorque(axis * spinAcceleration, ForceMode.Acceleration); any = true; }
                }
            }
            if (any) AssistedSteps++;
        }
    }
}
