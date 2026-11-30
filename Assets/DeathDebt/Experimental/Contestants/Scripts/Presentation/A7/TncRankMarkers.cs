using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 world-space rank markers: a floating gold CROWN over the cash leader and cartoon red DEVIL HORNS (with a dim red
    /// halo) over the last-place contestant. Built from primitives with runtime Unlit HDR materials (no assets, no colliders,
    /// shadows off). Each marker floats about 2.4 m above the target's root, bobs and spins on unscaled time, and swaps with a
    /// scale pop (old target shrinks away, new one pops in).
    /// API: <c>static Ensure()</c>, <c>SetLeader(Transform)</c>, <c>SetLast(Transform)</c> (null hides). Values TEMP.
    /// </summary>
    public class TncRankMarkers : MonoBehaviour
    {
        static TncRankMarkers inst;

        [Tooltip("Height above the target root (m).")] [SerializeField] float height = 2.4f;
        [Tooltip("Bob amplitude (m).")] [SerializeField] float bobAmplitude = 0.08f;
        [Tooltip("Spin speed (deg/s).")] [SerializeField] float spinSpeed = 80f;
        [Tooltip("Scale of the whole marker model (1 = about 0.6 m wide).")] [SerializeField] float markerScale = 1f;

        sealed class Marker
        {
            public Transform root;      // positioned / spun
            public Transform model;     // scaled for the pop
            public Transform current, wanted;
            public float scale;         // 0..1 pop parameter
            public float phase;
        }

        Marker crown, horns;
        Material goldMat, redMat, haloMat;

        public static TncRankMarkers Ensure()
        {
            if (inst != null) return inst;
            inst = FindFirstObjectByType<TncRankMarkers>();
            if (inst != null) return inst;
            var go = new GameObject("TNC Rank Markers (A7)");
            inst = go.AddComponent<TncRankMarkers>();
            return inst;
        }

        public void SetLeader(Transform target) { crown.wanted = target; }
        public void SetLast(Transform target) { horns.wanted = target; }

        void OnDestroy()
        {
            if (inst == this) inst = null;
            TncA7Ui.DestroyObj(goldMat); TncA7Ui.DestroyObj(redMat); TncA7Ui.DestroyObj(haloMat);
        }

        static Material MakeUnlit(Color hdr)
        {
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", hdr);
            if (m.HasProperty("_Color")) m.SetColor("_Color", hdr);
            return m;
        }

        void Awake()
        {
            if (inst == null) inst = this;
            goldMat = MakeUnlit(new Color(2.2f, 1.7f, 0.35f, 1f));
            redMat = MakeUnlit(new Color(2.4f, 0.15f, 0.2f, 1f));
            haloMat = MakeUnlit(new Color(0.9f, 0.05f, 0.1f, 1f));
            crown = NewMarker("Crown");
            BuildCrown(crown.model);
            horns = NewMarker("Horns");
            BuildHorns(horns.model);
            horns.phase = 1.7f;
        }

        Marker NewMarker(string n)
        {
            var m = new Marker();
            var root = new GameObject(n + " Marker");
            root.transform.SetParent(transform, false);
            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            m.root = root.transform; m.model = model.transform;
            root.SetActive(false);
            return m;
        }

        Transform Part(Transform parent, PrimitiveType type, Material mat, Vector3 pos, Vector3 scale, Vector3 euler)
        {
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) { col.enabled = false; TncA7Ui.DestroyObj(col); }
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.transform.localEulerAngles = euler;
            return go.transform;
        }

        void BuildCrown(Transform parent)
        {
            Part(parent, PrimitiveType.Cylinder, goldMat, Vector3.zero, new Vector3(0.5f, 0.06f, 0.5f), Vector3.zero);
            for (int k = 0; k < 5; k++)
            {
                float a = k / 5f * Mathf.PI * 2f;
                var p = new Vector3(Mathf.Cos(a) * 0.22f, 0f, Mathf.Sin(a) * 0.22f);
                Part(parent, PrimitiveType.Cube, goldMat, p + new Vector3(0f, 0.12f, 0f), new Vector3(0.07f, 0.17f, 0.07f), new Vector3(0f, -a * Mathf.Rad2Deg, 0f));
                Part(parent, PrimitiveType.Sphere, goldMat, p + new Vector3(0f, 0.24f, 0f), new Vector3(0.11f, 0.11f, 0.11f), Vector3.zero);
            }
        }

        void BuildHorns(Transform parent)
        {
            // dim red halo disc under the horns ("evil head" glow)
            Part(parent, PrimitiveType.Cylinder, haloMat, new Vector3(0f, -0.04f, 0f), new Vector3(0.62f, 0.012f, 0.62f), Vector3.zero);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 4; i++)
                {
                    float x = side * (0.18f + 0.05f * i - 0.015f * i * i);
                    float y = 0.09f * i + 0.02f * i * i;
                    float w = 0.13f - 0.03f * i;
                    Part(parent, PrimitiveType.Cube, redMat, new Vector3(x, 0.06f + y, 0f), new Vector3(w, 0.13f, w), new Vector3(0f, 0f, side * (-15f + 12f * i)));
                }
            }
        }

        void LateUpdate()
        {
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
            Tick(crown, now, dt);
            Tick(horns, now, dt);
        }

        void Tick(Marker m, float now, float dt)
        {
            if (m == null) return; // not built yet (first frame / teardown)
            bool wantValid = m.wanted != null;
            bool curValid = m.current != null;
            if (curValid && (!wantValid || m.current != m.wanted))
            {
                // shrink the old marker away, then switch
                m.scale = Mathf.MoveTowards(m.scale, 0f, dt / 0.15f);
                if (m.scale <= 0f) { m.current = wantValid ? m.wanted : null; curValid = m.current != null; if (curValid) m.scale = 0f; }
            }
            else if (!curValid)
            {
                m.current = wantValid ? m.wanted : null;
                curValid = m.current != null;
                m.scale = 0f;
            }
            else
            {
                m.scale = Mathf.MoveTowards(m.scale, 1f, dt / 0.35f);
            }

            if (!curValid)
            {
                if (m.root.gameObject.activeSelf) m.root.gameObject.SetActive(false);
                return;
            }
            if (!m.root.gameObject.activeSelf) m.root.gameObject.SetActive(true);
            m.root.position = m.current.position + Vector3.up * (height + Mathf.Sin(now * 2.4f + m.phase) * bobAmplitude);
            m.root.rotation = Quaternion.Euler(0f, now * spinSpeed, 0f);
            float s = m.scale >= 1f ? 1f : TncA7Ui.EaseOutBack(m.scale);
            m.model.localScale = Vector3.one * (Mathf.Max(0f, s) * markerScale);
        }
    }
}
