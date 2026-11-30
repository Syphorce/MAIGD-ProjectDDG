using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-A7 (slides 3/5): the giant carnival FINISH marquee — chasing bulbs (Unlit HDR) so it reads as the course's north star.</summary>
    public class TncFinishMarquee : MonoBehaviour
    {
        public List<Renderer> bulbs = new List<Renderer>();
        public Color on = new Color(3.2f, 2.6f, 1.2f), off = new Color(0.55f, 0.38f, 0.12f);
        public float chaseSpeed = 9f;
        Material onMat, offMat;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            onMat = new Material(sh); onMat.SetColor(BaseColor, on);
            offMat = new Material(sh); offMat.SetColor(BaseColor, off);
        }

        void Update()
        {
            int phase = Mathf.FloorToInt(Time.time * chaseSpeed);
            for (int i = 0; i < bulbs.Count; i++) if (bulbs[i] != null) bulbs[i].sharedMaterial = (i + phase) % 3 == 0 ? offMat : onMat;
        }
    }
}
