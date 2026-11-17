using System;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Observable warning for the Sweeping Lane: while the player stands inside the swept disc, the arms
    /// change colour shortly before the next arm reaches the player (steady Approaching colour, blinking
    /// Imminent colour) and return to their own look otherwise. Uses a MaterialPropertyBlock only.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    public sealed class CourseSweeperWarning : MonoBehaviour
    {
        [Header("Sweeper warning - TEMP values")]
        [Tooltip("The rotator that spins the arms.")]
        [SerializeField] CourseRotator rotator;
        [Tooltip("One arm; its direction from the rotator pivot marks arm 0.")]
        [SerializeField] Transform referenceArm;
        [Tooltip("Number of evenly spaced arms.")]
        [SerializeField] int armCount = 4;
        [Tooltip("The player. If empty at Start, the object tagged Player is used.")]
        [SerializeField] Transform target;
        [Tooltip("Horizontal reach of the arms from the axis, in metres. TEMP value.")]
        [SerializeField] float sweepRadius = 4.5f;
        [Tooltip("Warning starts this many seconds before an arm reaches the player. TEMP value.")]
        [SerializeField] float approachSeconds = 1.0f;
        [Tooltip("Blinking stage starts this many seconds before an arm reaches the player. TEMP value.")]
        [SerializeField] float imminentSeconds = 0.4f;
        [Tooltip("Renderers tinted while warning. If empty, the rotator's child renderers are used.")]
        [SerializeField] Renderer[] warningRenderers;
        [Tooltip("Optional marker object, active only while the warning level is not None.")]
        [SerializeField] GameObject warningMarker;
        [Tooltip("Steady colour while an arm is approaching.")]
        [SerializeField] Color approachingColor = new Color(1f, 0.85f, 0.1f, 1f);
        [Tooltip("Blink colour while an arm is imminent.")]
        [SerializeField] Color imminentColor = new Color(1f, 1f, 1f, 1f);
        [Tooltip("Blink frequency in Hz.")]
        [SerializeField] float blinkHz = 6f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        MaterialPropertyBlock block;
        bool tintApplied;
        Color appliedColor;
        bool markerState;
        bool markerStateKnown;

        public SweepWarningLevel Level { get; private set; }
        public float SecondsUntilArm { get; private set; } = float.PositiveInfinity;
        public float DistanceFromAxis { get; private set; }
        public int WarningsStarted { get; private set; }
        public bool TintShown { get { return tintApplied; } }

        void Awake()
        {
            block = new MaterialPropertyBlock();
            if ((warningRenderers == null || warningRenderers.Length == 0) && rotator != null)
                warningRenderers = rotator.GetComponentsInChildren<Renderer>(true);
        }

        void Start()
        {
            if (target == null)
            {
                try
                {
                    var go = GameObject.FindWithTag("Player");
                    if (go != null) target = go.transform;
                }
                catch (UnityException)
                {
                    // The Player tag is not defined in this project; the warning stays off.
                }
            }
        }

        void LateUpdate()
        {
            if (block == null) block = new MaterialPropertyBlock();

            if (rotator == null || target == null)
            {
                SecondsUntilArm = float.PositiveInfinity;
                DistanceFromAxis = 0f;
                ApplyLevel(SweepWarningLevel.None);
                return;
            }

            Vector3 axis = rotator.transform.TransformDirection(rotator.localAxis);
            if (axis.sqrMagnitude < 1e-8f) axis = Vector3.up;
            axis.Normalize();

            Vector3 pivot = rotator.transform.position;
            Vector3 toTarget = Vector3.ProjectOnPlane(target.position - pivot, axis);
            Vector3 armPoint = referenceArm != null ? referenceArm.position : pivot + rotator.transform.forward;
            Vector3 toArm = Vector3.ProjectOnPlane(armPoint - pivot, axis);

            DistanceFromAxis = toTarget.magnitude;

            float degrees;
            if (toArm.magnitude < 1e-3f || toTarget.magnitude < 1e-3f)
            {
                degrees = 0f;
            }
            else
            {
                float signed = Vector3.SignedAngle(toArm, toTarget, axis);
                degrees = rotator.SignedDegreesPerSecond >= 0f ? signed : -signed;
            }

            int arms = Mathf.Max(1, armCount);
            SecondsUntilArm = CourseSweepWarningRules.SecondsUntilNextArm(degrees, arms, rotator.degreesPerSecond);
            SweepWarningLevel level = CourseSweepWarningRules.Evaluate(
                rotator.PieceActive && rotator.isActiveAndEnabled,
                DistanceFromAxis, sweepRadius, SecondsUntilArm, approachSeconds, imminentSeconds);

            ApplyLevel(level);
        }

        void ApplyLevel(SweepWarningLevel level)
        {
            if (level != SweepWarningLevel.None && Level == SweepWarningLevel.None)
                WarningsStarted++;
            Level = level;

            if (level == SweepWarningLevel.None)
            {
                ClearTint();
            }
            else
            {
                Color c = approachingColor;
                if (level == SweepWarningLevel.Imminent && CourseSweepWarningRules.BlinkOn(Time.time, blinkHz))
                    c = imminentColor;
                if (!tintApplied || c != appliedColor)
                    ShowTint(c);
            }

            SetMarker(level != SweepWarningLevel.None);
        }

        void ShowTint(Color c)
        {
            if (block == null) block = new MaterialPropertyBlock();
            block.Clear();
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            if (warningRenderers != null)
            {
                for (int i = 0; i < warningRenderers.Length; i++)
                {
                    Renderer r = warningRenderers[i];
                    if (r == null) continue;
                    r.SetPropertyBlock(block);
                }
            }
            tintApplied = true;
            appliedColor = c;
        }

        void ClearTint()
        {
            if (!tintApplied) return;
            if (warningRenderers != null)
            {
                for (int i = 0; i < warningRenderers.Length; i++)
                {
                    Renderer r = warningRenderers[i];
                    if (r == null) continue;
                    r.SetPropertyBlock(null);
                }
            }
            tintApplied = false;
        }

        void SetMarker(bool on)
        {
            if (warningMarker == null) return;
            if (markerStateKnown && markerState == on) return;
            markerState = on;
            markerStateKnown = true;
            warningMarker.SetActive(on);
        }

        void OnDisable()
        {
            ClearTint();
            SetMarker(false);
            Level = SweepWarningLevel.None;
        }

        public string ValidateConfiguration()
        {
            if (rotator == null) return "sweeper warning: rotator is missing";
            if (armCount < 1) return "sweeper warning: armCount must be at least 1";
            if (sweepRadius <= 0f) return "sweeper warning: sweepRadius must be above 0";
            if (approachSeconds <= 0f) return "sweeper warning: approachSeconds must be above 0";
            return null;
        }
    }
}
