using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Designer-editable numbers for the Experiment 1B arena and player (GDD v1.1 §3, §4.1).
    /// Defaults are the GDD's proposed prototype values.
    /// </summary>
    [CreateAssetMenu(fileName = "ExperimentTuning", menuName = "Death Debt/Experiment Tuning")]
    public class ExperimentTuning : ScriptableObject
    {
        [Header("Arena (GDD §3)")]
        [Min(1f)] public float arenaRadius = 13f;
        [Tooltip("Creator-approved deviation DV-01 (2026-10-18): GDD §3 specifies 3.6 m (2 × player height); raised to 12.6 m after the first comfort check. See Docs/GDD/DEVIATIONS.md.")]
        [Min(0.5f)] public float ceilingHeight = 12.6f;
        [Min(8)] public int wallSegments = 64;
        [Min(0.05f)] public float wallThickness = 0.5f;
        public float[] floorRingRadii = { 4f, 8f, 12f };
        [Min(0.01f)] public float floorRingWidth = 0.15f;
        [Min(0.1f)] public float ceilingFixtureRadius = 2.5f;

        [Header("Arena lighting (GDD §3 — diffuse, no blown-out ceiling)")]
        [Tooltip("Absolute height of the downward lights above the floor (independent of ceiling height, so raising the ceiling does not darken the floor).")]
        [Min(0.5f)] public float lightHeight = 3.3f;
        [Tooltip("Candela.")] [Min(0f)] public float centerLightIntensity = 8f;
        [Min(0f)] public float ringLightIntensity = 10f;
        [Min(0f)] public float ringLightRadius = 7.5f;
        [Range(0, 12)] public int ringLightCount = 4;
        [Min(0.1f)] public float lightRange = 16f;
        [Tooltip("Downward spot cone; lights never point at the ceiling.")]
        [Range(30f, 179f)] public float lightSpotAngle = 160f;
        public Color lightColor = new Color(1f, 0.96f, 0.9f);
        [Tooltip("Flat ambient applied by ArenaAmbient (independent of lighting bakes). Color is gamma; the project renders linear, so this must be bright for dark matte surfaces to read.")]
        public Color ambientColor = new Color(0.78f, 0.78f, 0.80f);

        [Header("Static visual anchors (creator-approved DV-02)")]
        [Tooltip("Height of each wall marker's center; eye level keeps them in view.")]
        [Min(0.1f)] public float wallMarkerCenterHeight = 1.65f;
        [Tooltip("Width × height of the E/S/W markers. North is the same width but twice as tall, so it is distinct by shape.")]
        public Vector2 wallMarkerSize = new Vector2(0.6f, 0.6f);
        [Min(0.01f)] public float wallMarkerDepth = 0.05f;
        [Range(0, 12)] public int pillarCount = 4;
        [Min(0f)] public float pillarRingRadius = 6f;
        [Tooltip("Degrees from north for the first pillar; 45 keeps pillars off the marker bearings.")]
        public float pillarAngleOffset = 45f;
        [Min(0.05f)] public float pillarRadius = 0.35f;
        [Tooltip("Kept below eye-level hazard paths so pillars anchor the eye and block the player without blocking hazards.")]
        [Min(0.1f)] public float pillarHeight = 0.9f;

        [Header("Player (GDD §4.1)")]
        [Min(0.5f)] public float playerHeight = 1.8f;
        [Min(0.05f)] public float playerRadius = 0.35f;
        [Min(0.1f)] public float eyeHeight = 1.65f;
        [Min(0f)] public float moveSpeed = 6.5f;
        [Tooltip("Applied by the player motor only; global Physics.gravity is not used.")]
        public float gravity = -20f;
        [Min(0f)] public float jumpHeight = 0.65f;

        [Header("Camera pitch clamp (GDD §4.1)")]
        [Range(-89f, 0f)] public float pitchMin = -75f;
        [Range(0f, 89f)] public float pitchMax = 75f;

        /// <summary>Initial upward speed that reaches <see cref="jumpHeight"/> under <see cref="gravity"/>.</summary>
        public float JumpVelocity => Mathf.Sqrt(2f * Mathf.Abs(gravity) * jumpHeight);

        /// <summary>Returns human-readable problems; empty when the tuning is consistent.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            if (eyeHeight >= playerHeight)
                problems.Add($"Eye height {eyeHeight} m must be below player height {playerHeight} m.");
            if (eyeHeight <= playerRadius)
                problems.Add($"Eye height {eyeHeight} m must be above player radius {playerRadius} m.");
            if (gravity >= 0f)
                problems.Add($"Gravity {gravity} must be negative.");
            if (playerRadius * 2f >= arenaRadius)
                problems.Add("Player is too wide for the arena.");
            if (playerHeight + jumpHeight >= ceilingHeight)
                problems.Add("Jump apex would reach the ceiling.");
            if (floorRingRadii != null)
                foreach (var r in floorRingRadii)
                    if (r + floorRingWidth * 0.5f >= arenaRadius)
                        problems.Add($"Floor ring radius {r} m exceeds the arena.");
            if (lightHeight >= ceilingHeight)
                problems.Add($"Lights ({lightHeight} m) must hang below the ceiling ({ceilingHeight} m).");
            if (pillarCount > 0)
            {
                if (pillarRingRadius + pillarRadius >= arenaRadius - 2f * playerRadius)
                    problems.Add("Pillars leave no walkable gap to the wall.");
                // Eye-level hazards (GDD §4.3) must pass over pillars; keep a clear band below eye height.
                if (pillarHeight > eyeHeight - 0.5f)
                    problems.Add($"Pillar height {pillarHeight} m would intrude on eye-level hazard paths (keep ≤ {eyeHeight - 0.5f:0.##} m).");
                if (pillarRingRadius - pillarRadius < 3.5f)
                    problems.Add("Pillars are inside the 3.5 m spawn-safety radius around the central spawn.");
            }
            if (wallMarkerCenterHeight + wallMarkerSize.y >= ceilingHeight)
                problems.Add("North wall marker would reach the ceiling.");
            return problems;
        }

        void OnValidate()
        {
            foreach (var problem in Validate())
                Debug.LogWarning($"[ExperimentTuning] {problem}", this);
        }
    }
}
