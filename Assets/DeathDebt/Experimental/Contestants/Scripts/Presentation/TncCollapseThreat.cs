using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 (slide 3): the threat behind the start line — debris tiles keep breaking off the void's edge and falling, with a pulsing red
    /// glow, so a contestant who looks back sees what is chasing them. Visual only (no colliders).
    /// </summary>
    public class TncCollapseThreat : MonoBehaviour
    {
        public float width = 18f, depth = 10f, interval = 0.18f;
        public Renderer glow;
        public Material tileMat;
        float next; readonly List<(Transform t, Vector3 v, float age)> live = new List<(Transform, Vector3, float)>();
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        Material glowMat;

        void Update()
        {
            if (glow != null)
            {
                if (glowMat == null) { glowMat = new Material(glow.sharedMaterial); glow.sharedMaterial = glowMat; }
                glowMat.SetColor(BaseColor, new Color(2.4f, 0.25f, 0.15f) * (0.55f + 0.45f * Mathf.PingPong(Time.time * 1.6f, 1f)));
            }
            if (Time.time >= next && live.Count < 40)
            {
                next = Time.time + interval;
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(g.GetComponent<Collider>());
                g.transform.SetParent(transform, false);
                g.transform.localPosition = new Vector3(Random.Range(-width * 0.5f, width * 0.5f), -0.2f, Random.Range(-depth, -0.5f));
                g.transform.localScale = new Vector3(1.4f, 0.4f, 1.4f);
                g.transform.localRotation = Quaternion.Euler(Random.Range(-20f, 20f), Random.Range(0f, 90f), Random.Range(-20f, 20f));
                var r = g.GetComponent<Renderer>(); if (tileMat != null) r.sharedMaterial = tileMat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                live.Add((g.transform, new Vector3(0f, Random.Range(-1f, 0f), 0f), 0f));
            }
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var (t, v, age) = live[i];
                if (t == null) { live.RemoveAt(i); continue; }
                v += Vector3.down * 9f * Time.deltaTime; age += Time.deltaTime;
                t.localPosition += v * Time.deltaTime; t.Rotate(40f * Time.deltaTime, 25f * Time.deltaTime, 0f);
                if (age > 3f) { Destroy(t.gameObject); live.RemoveAt(i); } else live[i] = (t, v, age);
            }
        }
    }
}
