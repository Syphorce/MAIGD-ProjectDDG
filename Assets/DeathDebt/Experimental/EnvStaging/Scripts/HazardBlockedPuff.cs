using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-ENV-01 presentation: when cover stops a hazard (<see cref="HazardRegistry.HazardBlocked"/>), a small puff in the hazard's
    /// colour expands and fades at the contact point, so the player sees that the cover absorbed the shot. Pooled, unlit,
    /// no light or post effect, no collider. Values are TEMP.
    /// </summary>
    [AddComponentMenu("Death Debt/Experimental/Hazard Blocked Puff (TNC-ENV-01)")]
    public class HazardBlockedPuff : MonoBehaviour
    {
        public HazardRegistry registry;
        [Min(0.05f)] public float seconds = 0.3f;
        [Min(0.05f)] public float startDiameter = 0.25f;
        [Min(0.05f)] public float endDiameter = 0.9f;
        [Tooltip("HDR brightness multiplier for the hazard colour.")]
        [Min(0f)] public float intensity = 2.5f;

        sealed class Puff { public Transform t; public Renderer r; public MaterialPropertyBlock block; public float age; public Color color; }
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        readonly List<Puff> live = new List<Puff>();
        readonly Stack<Puff> pool = new Stack<Puff>();
        Material material;

        /// <summary>Puffs shown since enable (tests / QA).</summary>
        public int Shown { get; private set; }
        public int LiveCount => live.Count;

        void OnEnable() { if (registry != null) registry.HazardBlocked += OnBlocked; }
        void OnDisable()
        {
            if (registry != null) registry.HazardBlocked -= OnBlocked;
            foreach (var p in live) { p.t.gameObject.SetActive(false); pool.Push(p); }
            live.Clear();
        }

        void OnBlocked(Hazard h)
        {
            var p = pool.Count > 0 ? pool.Pop() : Create();
            if (p == null) return;
            p.age = 0f;
            p.color = (h.definition != null ? h.definition.color : Color.white) * intensity;
            p.color.a = 1f;
            p.t.position = h.BlockPoint;
            p.t.gameObject.SetActive(true);
            live.Add(p);
            Shown++;
            Apply(p);
        }

        Puff Create()
        {
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) return null;
                material = new Material(shader) { name = "HazardBlockedPuff (runtime)" };
                material.SetFloat("_Surface", 1f); // transparent
                material.SetFloat("_Blend", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "BlockedPuff";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return new Puff { t = go.transform, r = r, block = new MaterialPropertyBlock() };
        }

        void Apply(Puff p)
        {
            float k = Mathf.Clamp01(p.age / seconds);
            p.t.localScale = Vector3.one * Mathf.Lerp(startDiameter, endDiameter, 1f - (1f - k) * (1f - k));
            var c = p.color;
            c.a = 1f - k;
            p.block.SetColor(BaseColorId, c);
            p.r.SetPropertyBlock(p.block);
        }

        void Update()
        {
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var p = live[i];
                p.age += Time.deltaTime;
                if (p.age >= seconds) { p.t.gameObject.SetActive(false); live.RemoveAt(i); pool.Push(p); continue; }
                Apply(p);
            }
        }
    }
}
