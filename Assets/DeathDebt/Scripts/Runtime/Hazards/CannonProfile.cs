using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Every player-felt number of a placed cannon (deploy motion, impact, knockback, knockdown) in one asset.
    /// All values are TEMP balance: none is HCD-approved. Level data (position, orientation, family) lives on the
    /// level; this asset is the shared tuning those cannons use. Change values here, not on generated objects.
    /// </summary>
    [CreateAssetMenu(fileName = "CannonProfile", menuName = "Death Debt/Cannon Profile")]
    public class CannonProfile : ScriptableObject
    {
        [Header("Fallback models (TEMP). Cannon hazards carry their own Cannon Prefab; these serve legacy cannons with no hazard.")]
        [Tooltip("Cube / Linear family. Twin-barrel model: both barrels fire (alternating).")]
        public GameObject cubePrefab;
        public GameObject halfMoonPrefab;
        public GameObject conePrefab;

        [Header("Deploy / retract (along the mount's +Y, perpendicular to the surface)")]
        [Tooltip("Seconds the mount cue shows before the cannon starts to emerge. The impact danger is readable in this window.")]
        [Min(0f)] public float cueLeadSeconds = 0.6f;
        [Tooltip("Seconds to emerge. Faster = harder impact (closing speed).")]
        [Min(0.05f)] public float deploySeconds = 0.35f;
        [Tooltip("Meters the body travels while emerging; it starts this far below the surface (hidden). Must exceed the model's height or the hidden top shows (the concealment check warns).")]
        [Min(0.1f)] public float deployDistance = 1.1f; // > tallest shipped model (1.04 m) so the hidden body is fully below the surface
        [Tooltip("Seconds to retract along the same path.")]
        [Min(0.05f)] public float retractSeconds = 0.5f;

        [Header("Impact (only while the body is moving: deploying)")]
        [Tooltip("Health removed by an accepted deploy impact (goes through guard, invulnerability and death like any hit).")]
        [Min(0)] public int impactDamage = 25;
        [Tooltip("The moving body must close on the player at least this fast (m/s) to count as an impact at all.")]
        [Min(0f)] public float minClosingSpeed = 0.5f;
        [Tooltip("At or above this closing speed (m/s) an accepted impact also requests knockdown.")]
        [Min(0f)] public float knockdownClosingSpeed = 2.5f;
        [Tooltip("Impacts per deployment. 1 = one hit per activation, however many colliders or frames overlap.")]
        [Min(1)] public int maxHitsPerActivation = 1;
        [Tooltip("Minimum seconds between impacts when more than one is allowed.")]
        [Min(0f)] public float rehitCooldownSeconds = 1f;
        [Tooltip("Extra meters around the visible body used for the swept contact volume.")]
        [Min(0f)] public float contactPadding = 0.05f;

        [Header("Knockback (moves the player through the movement owner; walls and ceilings still block)")]
        [Tooltip("Horizontal launch speed, m/s, away from the body / along its motion.")]
        [Min(0f)] public float knockbackSpeed = 9f;
        [Tooltip("Vertical launch speed, m/s.")]
        [Min(0f)] public float knockbackUpSpeed = 3f;
        [Tooltip("How fast the horizontal knockback dies out (1/s). Higher = shorter slide.")]
        [Min(0.1f)] public float knockbackDamping = 8f;
        [Tooltip("Gentle push-out (m/s) when an impact is rejected (guard/immunity/sealed): no damage, no knockdown, but the player is not left inside the cannon.")]
        [Min(0f)] public float separationSpeed = 3f;

        [Header("Knockdown (TEMP placeholder presentation, not ragdoll)")]
        [Tooltip("Seconds the player cannot steer after a knockdown. Never restarted or extended while active.")]
        [Min(0f)] public float knockdownSeconds = 1.2f;
        [Tooltip("Seconds after recovering during which a new knockdown cannot start. Separate from health invulnerability.")]
        [Min(0f)] public float knockdownImmunitySeconds = 1.5f;

        [Header("Fire")]
        [Tooltip("Meters above the player's feet that projectiles aim at (the body point). Never the camera.")]
        [Min(0f)] public float aimHeight = 0.9f;

        public GameObject PrefabFor(HazardKind kind) =>
            kind == HazardKind.Cube ? cubePrefab : kind == HazardKind.HalfMoon ? halfMoonPrefab : conePrefab;
    }
}
