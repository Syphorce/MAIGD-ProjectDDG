using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6-R02 WP-03 C1 (presentation only). When the third-person boom is pulled in close to the player's head (tight corridors,
    /// a wall behind a respawn point, a hazard passing behind the player) the gameplay camera's view fills with the character's
    /// head. This component hides the player's body from THIS camera only while the camera is closer than <see cref="hideBelow"/>
    /// to the third-person pivot, and shows it again above <see cref="showAbove"/> (hysteresis + <see cref="minHoldSeconds"/>, so it
    /// never flickers at the threshold). The body keeps casting its shadow (ShadowsOnly), so the player still reads where they are.
    ///
    /// What it never does: move or rotate the camera, write to <see cref="ThirdPersonCameraRig"/> or the motor, change layers,
    /// colliders, the PlayerBodyPresenter's state, or any other camera's view. Renderer state is swapped only for the duration of
    /// this camera's own render (RenderPipelineManager.begin/endCameraRendering) and restored right after it, so the knockdown
    /// camera, the observer and review cameras, and the presenter's first-person split all see exactly what they saw before.
    ///
    /// Put it on the gameplay camera (Player/PlayerCamera). It binds lazily to the ThirdPersonCameraRig on the same object, so it
    /// also works in the Hazard Lab where the rig is added at runtime. First person (rig blend 0) is left to PlayerBodyPresenter.
    /// Execution order 450: after the rig (300) and the knockdown camera (400) have placed their cameras this frame.
    /// </summary>
    [DefaultExecutionOrder(450)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class TncCameraProximityFade : MonoBehaviour
    {
        [Tooltip("Hide the body when the camera is closer than this to the third-person pivot (m). TEMP. Safe range 0.6-1.4.")]
        public float hideBelow = 0.9f;
        [Tooltip("Show the body again when the camera is further than this from the pivot (m). Must exceed Hide Below. TEMP. Safe range 0.8-1.8.")]
        public float showAbove = 1.1f;
        [Tooltip("Least time the body stays hidden once hidden (s), so a boom hovering at the threshold cannot flicker. TEMP. Safe range 0-0.5.")]
        public float minHoldSeconds = 0.15f;
        [Tooltip("Only renderers whose bounds come within this distance of the pivot are hidden (m). A ragdoll lying further away " +
                 "(Hazard Lab knockdown without a knockdown camera) stays visible. TEMP. Safe range 0.8-2.")]
        public float bodyRadius = 1.2f;
        [Tooltip("Optional. The gameplay third-person rig. Empty = the ThirdPersonCameraRig on this object, found when it appears.")]
        public ThirdPersonCameraRig rig;

        // ---- QA receipts (read-only) ----------------------------------------------------------------------------------
        /// <summary>True once a rig with a motor is bound.</summary>
        public bool Bound { get { return rig != null && rig.motor != null; } }
        /// <summary>True while the body is hidden from this camera.</summary>
        public bool Hidden { get; private set; }
        /// <summary>Camera-to-pivot distance measured this frame (m); pivot = player root + motor.ThirdPersonPivotHeight (audit metric).</summary>
        public float CamToPivot { get; private set; }
        /// <summary>Number of times the body was hidden.</summary>
        public int HideCount { get; private set; }
        /// <summary>Renderers swapped during the last render of this camera.</summary>
        public int LastSwappedRenderers { get; private set; }
        /// <summary>Renders of this camera during which the body was hidden.</summary>
        public int HiddenRenders { get; private set; }

        Camera cam;
        float stateSince;
        float nextBindTry;
        readonly List<Renderer> scan = new List<Renderer>(64);
        readonly List<Renderer> swapped = new List<Renderer>(64);
        readonly List<bool> swappedWasForceOff = new List<bool>(64);         // true: we set forceRenderingOff (renderer cast no shadow)
        readonly List<ShadowCastingMode> swappedMode = new List<ShadowCastingMode>(64);

        void Awake()
        {
            cam = GetComponent<Camera>();
        }

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            Camera.onPreCull += OnPreCullBuiltIn;          // built-in pipeline fallback (not used by URP)
            Camera.onPostRender += OnPostRenderBuiltIn;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            Camera.onPreCull -= OnPreCullBuiltIn;
            Camera.onPostRender -= OnPostRenderBuiltIn;
            Restore();
            Hidden = false;
        }

        bool TryBind()
        {
            if (Bound) return true;
            if (Time.unscaledTime < nextBindTry) return false;
            nextBindTry = Time.unscaledTime + 0.5f;
            if (rig == null) rig = GetComponent<ThirdPersonCameraRig>();
            return Bound;
        }

        Vector3 Pivot()
        {
            var m = rig.motor;
            return m.transform.position + Vector3.up * m.ThirdPersonPivotHeight;
        }

        void LateUpdate()
        {
            Restore();   // belt and braces: never carry a swap across frames, even if an end-of-render callback was missed
            if (!TryBind())
            {
                Hidden = false;
                return;
            }
            CamToPivot = Vector3.Distance(transform.position, Pivot());
            // First person (blend 0) belongs to PlayerBodyPresenter's split renderer; only the outside view (blend > 0) is handled here.
            bool outside = rig.isActiveAndEnabled && rig.Blend > 0f;
            float now = Time.time;
            if (!Hidden)
            {
                if (outside && CamToPivot < hideBelow)
                {
                    Hidden = true;
                    HideCount++;
                    stateSince = now;
                }
            }
            else if (!outside || (CamToPivot > Mathf.Max(showAbove, hideBelow) && now - stateSince >= minHoldSeconds))
            {
                Hidden = false;
                stateSince = now;
            }
        }

        void OnBeginCameraRendering(ScriptableRenderContext context, Camera c) { Hide(c); }
        void OnEndCameraRendering(ScriptableRenderContext context, Camera c) { if (c == cam) Restore(); }
        void OnPreCullBuiltIn(Camera c) { Hide(c); }
        void OnPostRenderBuiltIn(Camera c) { if (c == cam) Restore(); }

        void Hide(Camera c)
        {
            if (c != cam || !Hidden || !Bound) return;
            Restore();
            var root = rig.motor.transform;
            Vector3 pivot = Pivot();
            float r2 = bodyRadius * bodyRadius;
            root.GetComponentsInChildren(false, scan);   // list overload: no allocation once the list has grown
            for (int i = 0; i < scan.Count; i++)
            {
                var r = scan[i];
                if (r == null || !r.enabled || r.forceRenderingOff) continue;
                if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;   // never particles, trails or lines (feedback VFX)
                if (r.transform.IsChildOf(transform)) continue;                       // anything carried by the camera itself
                var mode = r.shadowCastingMode;
                if (mode == ShadowCastingMode.ShadowsOnly) continue;                  // already invisible to the camera
                if (r.bounds.SqrDistance(pivot) > r2) continue;                       // not near the head (e.g. a ragdoll lying away)
                swapped.Add(r);
                swappedMode.Add(mode);
                if (mode == ShadowCastingMode.Off)
                {
                    // It casts no shadow: hide it outright rather than giving it one.
                    swappedWasForceOff.Add(true);
                    r.forceRenderingOff = true;
                }
                else
                {
                    swappedWasForceOff.Add(false);
                    r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;   // keeps the shadow, drops the camera-visible surface
                }
            }
            scan.Clear();
            LastSwappedRenderers = swapped.Count;
            if (swapped.Count > 0) HiddenRenders++;
        }

        void Restore()
        {
            for (int i = 0; i < swapped.Count; i++)
            {
                var r = swapped[i];
                if (r == null) continue;
                if (swappedWasForceOff[i]) r.forceRenderingOff = false;
                else r.shadowCastingMode = swappedMode[i];
            }
            swapped.Clear();
            swappedMode.Clear();
            swappedWasForceOff.Clear();
        }

        void OnValidate()
        {
            hideBelow = Mathf.Max(0f, hideBelow);
            showAbove = Mathf.Max(hideBelow, showAbove);
            minHoldSeconds = Mathf.Max(0f, minHoldSeconds);
            bodyRadius = Mathf.Max(0.1f, bodyRadius);
        }
    }
}
