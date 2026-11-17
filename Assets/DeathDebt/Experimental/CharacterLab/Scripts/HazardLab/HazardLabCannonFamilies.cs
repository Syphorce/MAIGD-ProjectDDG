using System;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-F06-006 Increment E (lab only): per-family cannon tuning for the Hazard Lab (Linear = Cube, Half-Moon, Cone).
    /// Every value is TEMP / provisional (not HCD-approved). The lab edits a runtime copy; the shared hazard definition assets and
    /// HazardLab_Profile (also read by the course's CourseRagdollBridge) are never written by this feature.
    /// Force: only <see cref="Family.impulse"/> (N·s) pushes the ragdoll. Damage never changes force; projectile speed changes force
    /// only when the profile's "× speed" switch is ON. Projectile size is baked into the prefab collider and mass is unused
    /// (kinematic trigger), so neither is tunable here.
    /// </summary>
    [CreateAssetMenu(fileName = "HazardLab_CannonFamilies", menuName = "Death Debt/Character Lab/Hazard Lab Cannon Families")]
    public class HazardLabCannonFamilies : ScriptableObject
    {
        [Serializable]
        public class Family
        {
            public string label;
            [Tooltip("The real cannon hazard definition fired by the lab for this family (Settings/CannonHazards). Never edited.")]
            public HazardDefinition definition;
            [Tooltip("Health removed by one accepted hit (HP). Applied through the lab's damage resolver; the definition asset keeps its own value.")]
            [Range(1, 100)] public int damage = 20;
            [Tooltip("Ragdoll push of one accepted hit (N·s): the ONLY force parameter. 150 N·s ≈ 2 m/s on the 70 kg body. Lab tested 0–500.")]
            [Range(0f, 600f)] public float impulse = 100f;
            [Tooltip("Upward share of the push (0 = flat along the shot, 1 = 45° up).")]
            [Range(0f, 1f)] public float upwardBias = 0.05f;
        }

        [Tooltip("Off (default): the lab behaves exactly as before F06-006 (single hazard, Light/Heavy or override push). On: the selected family is fired and every accepted hit uses its own family's damage and push.")]
        public bool enabled;
        public Family linear = new Family { label = "Linear", damage = 20, impulse = 100f, upwardBias = 0.05f };
        public Family halfMoon = new Family { label = "Half-Moon", damage = 25, impulse = 100f, upwardBias = 0.05f };
        public Family cone = new Family { label = "Cone", damage = 30, impulse = 100f, upwardBias = 0.05f };

        public Family For(HazardKind kind)
        {
            switch (kind)
            {
                case HazardKind.HalfMoon: return halfMoon;
                case HazardKind.Cone: return cone;
                default: return linear;
            }
        }

        /// <summary>Original (factory) values: damage = each definition's own damage (20/25/30), push 100 N·s (the Light preset total), bias 0.05.</summary>
        public void ResetToFactory()
        {
            enabled = false;
            linear.damage = 20; halfMoon.damage = 25; cone.damage = 30;
            foreach (var f in new[] { linear, halfMoon, cone }) { f.impulse = 100f; f.upwardBias = 0.05f; }
        }
    }
}
