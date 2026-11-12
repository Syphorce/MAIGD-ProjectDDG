using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DeathDebt
{
    /// <summary>
    /// First-person camera under the comfort contract (GDD v1.1 §4.2): fixed eye offset, user-controlled
    /// clamped pitch, roll always 0, FOV only from settings, no post-processing, no bob/shake/kicks.
    /// LateUpdate re-asserts the pose so nothing else can move the camera.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CameraComfortController : MonoBehaviour
    {
        public ExperimentTuning tuning;
        public ComfortSettingsService comfort;

        Camera cam;

        /// <summary>Look pitch in degrees, positive = up.</summary>
        public float Pitch { get; private set; }
        public Camera Camera => cam;

        /// <summary>
        /// MOVE-V1 (DR-13/D4, lab only): added to the eye height for crouch posture, eased by the motor. Only the motor sets
        /// it, and only while its profile runs V1 locomotion; otherwise it stays 0 and the pose is exactly the production pose.
        /// </summary>
        public float EyeHeightOffset { get; set; }

        void Awake()
        {
            cam = GetComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            var data = GetComponent<UniversalAdditionalCameraData>();
            if (data != null) data.renderPostProcessing = false;
            ApplyPose();
        }

        void OnEnable() { if (comfort != null) comfort.Changed += ApplyFov; ApplyFov(); }
        void OnDisable() { if (comfort != null) comfort.Changed -= ApplyFov; }

        public void AddPitch(float degrees) => Pitch = Mathf.Clamp(Pitch + degrees, tuning.pitchMin, tuning.pitchMax);
        public void ResetPitch() => Pitch = 0f;

        void LateUpdate() => ApplyPose();

        void ApplyPose()
        {
            transform.localPosition = new Vector3(0f, tuning.eyeHeight + EyeHeightOffset, 0f);
            transform.localRotation = Quaternion.Euler(-Pitch, 0f, 0f);
        }

        void ApplyFov()
        {
            if (cam == null) cam = GetComponent<Camera>();
            cam.fieldOfView = comfort != null ? comfort.FieldOfView : 70f;
        }
    }
}
