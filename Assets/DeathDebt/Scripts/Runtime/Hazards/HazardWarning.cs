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

            if (headingLine != null)
            {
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

        /// <summary>Holds the warning for extra time (used when the player stands too close to the entry).</summary>
        public void Extend(float seconds) => duration += seconds;

        void Update()
        {
            if (!IsActive) return;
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
            callback?.Invoke(this);
        }
    }
}
