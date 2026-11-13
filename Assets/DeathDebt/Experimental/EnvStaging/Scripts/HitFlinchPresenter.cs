using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-ENV-01 Phase 4: a controlled, presentation-only hit reaction. When <see cref="PlayerHealth.Hit"/> fires, the worn
    /// character's spine and chest bend briefly away from where the hit came from, then return to the animated pose.
    /// It only rotates bones after the Animator has posed them (LateUpdate, order 150: after CharacterLocomotionAnimator at
    /// 100, before PlayerBodyPresenter at 200). It never moves the player, the CharacterController or the camera: movement
    /// authority stays with the Player Motor. Damage, knockback and knockdown remain the job of PlayerHealth / PlayerImpactReceiver.
    /// Values are TEMP (not HCD-approved).
    /// </summary>
    [DefaultExecutionOrder(150)]
    [AddComponentMenu("Death Debt/Experimental/Hit Flinch Presenter (TNC-ENV-01)")]
    public class HitFlinchPresenter : MonoBehaviour
    {
        public PlayerHealth health;
        public PlayerCharacterRig rig;
        [Tooltip("Peak bend away from the hit, degrees (split between spine and chest). TEMP.")]
        [Range(0f, 30f)] public float peakDegrees = 12f;
        [Tooltip("Seconds from the hit back to the animated pose. TEMP.")]
        [Min(0.05f)] public float recoverSeconds = 0.35f;
        [Tooltip("Share of the duration spent reaching the peak (the rest eases back). TEMP.")]
        [Range(0.05f, 0.5f)] public float attackShare = 0.15f;

        float elapsed = -1f;
        Vector3 hitFrom;

        /// <summary>Flinches started since enable (tests / QA).</summary>
        public int Flinches { get; private set; }
        public bool IsFlinching => elapsed >= 0f;
        /// <summary>Bend applied on the last LateUpdate, degrees (tests / QA).</summary>
        public float CurrentDegrees { get; private set; }

        void OnEnable() { if (health != null) health.Hit += OnHit; }
        void OnDisable() { if (health != null) health.Hit -= OnHit; elapsed = -1f; CurrentDegrees = 0f; }

        void OnHit(HazardDefinition _)
        {
            Flinches++;
            elapsed = 0f;
            hitFrom = health.LastHitFrom ?? (transform.position + transform.forward);
        }

        /// <summary>0 → 1 → 0 envelope over <see cref="recoverSeconds"/>.</summary>
        public static float Envelope(float t, float duration, float attack)
        {
            if (t < 0f || t >= duration) return 0f;
            float a = Mathf.Max(1e-4f, attack * duration);
            if (t < a) return Mathf.SmoothStep(0f, 1f, t / a);
            return Mathf.SmoothStep(1f, 0f, (t - a) / Mathf.Max(1e-4f, duration - a));
        }

        void LateUpdate()
        {
            CurrentDegrees = 0f;
            if (elapsed < 0f) return;
            elapsed += Time.deltaTime;
            if (elapsed >= recoverSeconds) { elapsed = -1f; return; }
            var anim = rig != null && rig.Presenter != null ? rig.Presenter.animator : null;
            if (anim == null || !anim.isHuman) return;
            var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            var chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            if (spine == null) return;
            var toHit = hitFrom - spine.position;
            toHit.y = 0f;
            if (toHit.sqrMagnitude < 1e-6f) toHit = anim.transform.forward;
            // Rotating "up" about (toHit x up) tips it toward -toHit: the torso bends away from the hit.
            var axis = Vector3.Cross(toHit.normalized, Vector3.up);
            float deg = peakDegrees * Envelope(elapsed, recoverSeconds, attackShare);
            CurrentDegrees = deg;
            float spineShare = chest != null ? 0.5f : 1f;
            spine.rotation = Quaternion.AngleAxis(deg * spineShare, axis) * spine.rotation;
            if (chest != null) chest.rotation = Quaternion.AngleAxis(deg * (1f - spineShare), axis) * chest.rotation;
        }
    }
}
