using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The 3D telegraph at a hazard's entry point (GDD v1.1 §5): a flat plate in the hazard's silhouette that fades in
    /// over the first half of the warning and then holds — no flashing. Cubes also show their launch heading on the floor.
    /// Runs on scaled time, so pausing freezes it.
    /// </summary>
    public class HazardWarning : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Range(0f, 1f)] public float maxAlpha = 0.65f;
        public LineRenderer headingLine;

        Renderer[] renderers;
        MaterialPropertyBlock block;
        Color color;
        float duration, elapsed;
        Func<bool> onComplete;
        Action<HazardWarning> released;
        Func<Vector3> aimFrom, aimTo;

        /// <summary>Gap left between the aim line's end and the target, so the line never runs into the player's view.</summary>
        const float AimLineStopShort = 1.2f;

        /// <summary>Cannon shots: the line follows the live aim (muzzle to target) every frame until launch.</summary>
        public bool HasLiveAim => aimFrom != null;
        public Vector3 AimFrom { get; private set; }
        public Vector3 AimTo { get; private set; }

        public HazardDefinition Definition { get; private set; }
        /// <summary>Wall bearing of the entry (degrees clockwise from north), used to keep pending entries apart.</summary>
        public float EntryBearing { get; set; }
        public bool IsActive { get; private set; }
        public float Elapsed => elapsed;

        // Pooled instances start inactive, so Awake may not have run when Begin is first called.
        void EnsureInitialized()
        {
            if (block != null) return;
            renderers = GetComponentsInChildren<Renderer>(true);
            block = new MaterialPropertyBlock();
        }

        /// <param name="tryComplete">Called when the warning time is up; return false to hold the warning a little longer.</param>
        public void Begin(HazardDefinition def, Vector3 position, Quaternion rotation, float seconds, Vector3? floorHeading,
                          Func<bool> tryComplete, Action<HazardWarning> onReleased)
        {
            EnsureInitialized();
            Definition = def;
            color = def.color;
            duration = Mathf.Max(0.01f, seconds);
            elapsed = 0f;
            onComplete = tryComplete;
            released = onReleased;
            transform.SetPositionAndRotation(position, rotation);
            aimFrom = aimTo = null; // pooled: a previous cannon shot's live aim must not leak into a wall shot

            if (headingLine != null)
            {
                headingLine.alignment = LineAlignment.TransformZ; // flat floor heading (the prefab default)
                headingLine.enabled = floorHeading.HasValue;
                if (floorHeading.HasValue)
                {
                    var start = new Vector3(position.x, 0.02f, position.z);
                    headingLine.positionCount = 2;
                    headingLine.SetPosition(0, start);
                    headingLine.SetPosition(1, start + floorHeading.Value.normalized * 3f);
                }
            }
            IsActive = true;
            gameObject.SetActive(true);
            Apply(0f);
        }

        /// <summary>Holds the warning for extra time (cannon shots: while their own cannon finishes deploying).</summary>
        public void Extend(float seconds) => duration += seconds;

        /// <summary>
        /// Shows the attack's real aim in 3D: a camera-facing line from <paramref name="from"/> (the deployed muzzle)
        /// toward <paramref name="to"/>, re-evaluated every frame until launch, so a Half Moon visibly tracks the
        /// player until it snapshots. The line stops short of the target so it never fills the view.
        /// </summary>
        public void SetLiveAim(Func<Vector3> from, Func<Vector3> to)
        {
            aimFrom = from;
            aimTo = to;
            if (headingLine != null)
            {
                headingLine.alignment = LineAlignment.View;
                headingLine.positionCount = 2;
                headingLine.enabled = true;
            }
            UpdateAim();
        }

        void UpdateAim()
        {
            if (aimFrom == null) return;
            AimFrom = aimFrom();
            AimTo = aimTo();
            if (headingLine == null) return;
            var d = AimTo - AimFrom;
            float len = Mathf.Max(0f, d.magnitude - AimLineStopShort);
            headingLine.SetPosition(0, AimFrom);
            headingLine.SetPosition(1, AimFrom + (d.sqrMagnitude > 1e-8f ? d.normalized * len : Vector3.zero));
        }

        void Update()
        {
            if (!IsActive) return;
            UpdateAim();
            elapsed += Time.deltaTime;
            Apply(maxAlpha * Mathf.Clamp01(elapsed / (duration * 0.5f)));
            if (elapsed >= duration && (onComplete == null || onComplete())) Release();
        }

        void Apply(float alpha)
        {
            var c = color;
            c.a = alpha;
            block.SetColor(BaseColorId, c);
            foreach (var r in renderers)
                if (r is MeshRenderer) r.SetPropertyBlock(block);
            if (headingLine != null) headingLine.startColor = headingLine.endColor = c;
        }

        /// <summary>Ends the warning and returns it to its pool. Idempotent.</summary>
        public void Release()
        {
            if (!IsActive) return;
            IsActive = false;
            gameObject.SetActive(false);
            var callback = released;
            released = null;
            onComplete = null;
            aimFrom = aimTo = null;
            callback?.Invoke(this);
        }
    }
}
