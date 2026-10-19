using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Default comfort values (GDD v1.1 §4.2, §8). Players override these at runtime;
    /// the overrides persist and are never reset by death or restart.
    /// </summary>
    [CreateAssetMenu(fileName = "ComfortDefaults", menuName = "Death Debt/Comfort Defaults")]
    public class ComfortDefaults : ScriptableObject
    {
        [Header("Field of view (vertical, degrees)")]
        public float fieldOfView = 70f;
        public float fieldOfViewMin = 60f;
        public float fieldOfViewMax = 85f;

        [Header("Look")]
        [Tooltip("Degrees of rotation per mouse count.")]
        [Min(0.001f)] public float mouseSensitivity = 0.1f;
        [Min(0.01f)] public float mouseSensitivityMin = 0.02f;
        [Min(0.01f)] public float mouseSensitivityMax = 0.5f;
        [Tooltip("Degrees per second at full stick deflection.")]
        [Min(1f)] public float stickSensitivity = 180f;
        public bool invertY = false;
        [Tooltip("Off by default (GDD §4.2). Only enabled by explicit player choice.")]
        public bool lookSmoothing = false;

        [Header("Presets & map")]
        [Tooltip("Comfortable-camera preset: no bob, roll, shake, FOV kicks or post effects.")]
        public bool reduceMotion = true;
        [Min(0.25f)] public float minimapScale = 1f;
        public float minimapScaleMin = 0.5f;
        public float minimapScaleMax = 2f;
        [Tooltip("Tactical map opacity (GDD §8 map opacity option).")]
        [Range(0.3f, 1f)] public float mapOpacity = 0.85f;
        public float mapOpacityMin = 0.3f;
        public float mapOpacityMax = 1f;

        public float ClampFov(float fov) => Mathf.Clamp(fov, fieldOfViewMin, fieldOfViewMax);
        public float ClampMinimapScale(float s) => Mathf.Clamp(s, minimapScaleMin, minimapScaleMax);
        public float ClampMapOpacity(float o) => Mathf.Clamp(o, mapOpacityMin, mapOpacityMax);
        public float ClampMouseSensitivity(float s) => Mathf.Clamp(s, mouseSensitivityMin, mouseSensitivityMax);
    }
}
