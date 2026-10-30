using UnityEngine;

namespace DeathDebt
{
    public enum HazardKind { Cube, HalfMoon, Cone }

    public enum HazardSteering
    {
        /// <summary>Fixed launch vector; never retargets (Cube).</summary>
        Linear,
        /// <summary>Snapshots the player's XZ once at launch, then flies straight (Half-Moon).</summary>
        TargetSnapshot,
        /// <summary>Steers toward the player's latest XZ with a capped turn rate (Cone).</summary>
        BoundedHoming,
    }

    /// <summary>One hazard family's tunables (GDD v1.1 §5). Defaults are the GDD prototype values for the Cube.</summary>
    [CreateAssetMenu(fileName = "Hazard", menuName = "Death Debt/Hazard Definition")]
    public class HazardDefinition : ScriptableObject
    {
        public HazardKind kind = HazardKind.Cube;
        public string displayName = "Cube";
        public HazardSteering steering = HazardSteering.Linear;

        [Header("Motion (GDD §5)")]
        [Min(0.1f)] public float speed = 4f;
        [Min(0.1f)] public float lifetime = 7f;
        [Min(0f)] public float warningTime = 0.9f;
        [Tooltip("Bounded homing only: maximum heading change in degrees per second.")]
        [Min(0f)] public float maxTurnRateDegrees = 120f;
        [Tooltip("Bounded homing only: seconds the hazard keeps re-targeting the player after launch, then it flies straight. 0 = its whole lifetime.")]
        [Min(0f)] public float homingSeconds;

        [Header("Damage (GDD Rev 2 §4.3.1)")]
        [Tooltip("Health removed per accepted hit. A level can override it per hazard. TEMP balance (not HCD-approved).")]
        [Min(0)] public int damage = 20;

        [Header("Reaction (default: none = plain damage, no knockback, no knockdown)")]
        [Tooltip("Horizontal knockback (m/s) on an accepted hit. 0 = none. Leave 0 for ordinary projectiles.")]
        [Min(0f)] public float reactionKnockbackSpeed;
        [Min(0.1f)] public float reactionKnockbackDamping = 8f;
        [Tooltip("A deliberately heavy projectile may request a knockdown on an accepted hit. Default off for every family.")]
        public bool requestsKnockdown;
        [Min(0f)] public float reactionKnockdownSeconds = 1.2f;
        [Min(0f)] public float reactionKnockdownImmunitySeconds = 1.5f;

        [Header("Presentation (GDD §3.1)")]
        [Tooltip("Cube edge, crescent maximum diameter, or cone length, in meters.")]
        [Min(0.05f)] public float size = 0.55f;
        [Tooltip("Secondary cue only; hazards must read by silhouette and motion first.")]
        public Color color = new Color(0.78f, 0.58f, 0.28f);

        [Header("Cannon (optional)")]
        [Tooltip("Set this to make the hazard a CANNON hazard: placed cannons of this hazard emerge from a surface and fire this projectile from their muzzle. Empty = an ordinary wall-fired hazard.")]
        public GameObject cannonPrefab;
        /// <summary>True for a cannon hazard (it fires from placed cannons, never from a wall bearing).</summary>
        public bool IsCannon => cannonPrefab != null;

        [Header("Prefabs (set by Death Debt ▸ Build Hazard Prefabs)")]
        public Hazard hazardPrefab;
        public HazardWarning warningPrefab;

        public HazardFlight Launch(Vector3 start, Vector3 launchDirection, Vector3 playerPosition) =>
            new HazardFlight(steering, start, launchDirection, playerPosition, speed, lifetime, maxTurnRateDegrees, homingSeconds);

        /// <summary>Authored launch: a non-zero override replaces this definition's speed or lifetime.</summary>
        /// <summary>Cannon launch: Half-Moon and Cone aim at the 3D player-body point; Linear keeps its muzzle height.</summary>
        public HazardFlight LaunchFromMuzzle(Vector3 muzzle, Vector3 launchDirection, Vector3 playerBodyPoint, SpawnOverrides ov) =>
            new HazardFlight(steering, muzzle, launchDirection, playerBodyPoint,
                             ov.speed > 0f ? ov.speed : speed, ov.lifetime > 0f ? ov.lifetime : lifetime, maxTurnRateDegrees, homingSeconds, full3D: true);

        public HazardFlight Launch(Vector3 start, Vector3 launchDirection, Vector3 playerPosition, SpawnOverrides ov) =>
            new HazardFlight(steering, start, launchDirection, playerPosition,
                             ov.speed > 0f ? ov.speed : speed, ov.lifetime > 0f ? ov.lifetime : lifetime, maxTurnRateDegrees, homingSeconds);
    }
}
