using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 lower-left stacked resource bars (canvas sort 41): HP (green) at the bottom, Shield (blue, guard charges as pips)
    /// above it; <see cref="AddBar"/> lets more bars stack later. Bars are 320 x 40 px at (24, 24), smooth fill lerp (unscaled),
    /// red pulse under 30 % HP. It reads nothing from game systems: the integrator feeds it.
    /// API: <c>static Ensure()</c>, <c>SetHealth(current, max)</c>, <c>SetShield(charges, maxCharges)</c> (bar hidden when both are
    /// 0), <c>SetVisible(bool)</c>, <c>AddBar(label, colour)</c> + <c>SetBar(index, current, max, text)</c>. Values TEMP.
    /// </summary>
    public class TncStatusStack : MonoBehaviour
    {
        static TncStatusStack inst;

        [Tooltip("Bar size in canvas px.")] [SerializeField] Vector2 barSize = new Vector2(320f, 40f);
        [Tooltip("Gap between stacked bars.")] [SerializeField] float gap = 8f;
        [Tooltip("Bottom-left screen margin.")] [SerializeField] Vector2 margin = new Vector2(24f, 24f);
        [Tooltip("HP fraction below which the bar pulses red.")] [SerializeField] float lowHpFraction = 0.3f;
        [Tooltip("Fill smoothing rate (higher = snappier).")] [SerializeField] float lerpRate = 9f;

        sealed class Bar
        {
            public RectTransform rt;
            public Image fill;
            public Text label;
            public Color baseColor;
            public float target, shown;
            public bool pulseLow;
            public readonly List<Image> pips = new List<Image>();
        }

        Canvas canvas;
        RectTransform stack;
        readonly List<Bar> bars = new List<Bar>();
        int hpIndex = -1, shieldIndex = -1;

        public static TncStatusStack Ensure()
        {
            if (inst != null) return inst;
            inst = FindFirstObjectByType<TncStatusStack>();
            if (inst != null) return inst;
            var go = new GameObject("TNC Status Stack (A7)", typeof(RectTransform));
            inst = go.AddComponent<TncStatusStack>();
            return inst;
        }

        void OnDestroy() { if (inst == this) inst = null; }

        void Awake()
        {
            if (inst == null) inst = this;
            canvas = TncA7Ui.SetupCanvas(gameObject, 41);
            stack = TncA7Ui.Rect(transform, "Stack", Vector2.zero, Vector2.zero, margin, new Vector2(barSize.x, barSize.y));
            hpIndex = AddBar("HP", new Color(0.25f, 0.85f, 0.35f));
            shieldIndex = AddBar("SHIELD", new Color(0.25f, 0.55f, 1f));
            bars[hpIndex].pulseLow = true;
            bars[shieldIndex].rt.gameObject.SetActive(false);
        }

        /// <summary>Append a bar on top of the stack and return its index.</summary>
        public int AddBar(string labelText, Color fillColor)
        {
            int idx = bars.Count;
            var rt = TncA7Ui.Rect(stack, "Bar" + idx, Vector2.zero, Vector2.zero, new Vector2(0f, idx * (barSize.y + gap)), barSize);
            TncA7Ui.AddImage(rt, TncA7Ui.Panel);
            TncA7Ui.Edges(rt, fillColor, 3f);
            var track = TncA7Ui.Stretch(rt, "Track", 5f, 5f, 5f, 5f);
            var fillRt = TncA7Ui.Anchored(track, "Fill", Vector2.zero, Vector2.one, new Vector2(0f, 0.5f), Vector2.zero, Vector2.zero);
            fillRt.offsetMin = Vector2.zero; fillRt.offsetMax = Vector2.zero;
            var fill = TncA7Ui.AddImage(fillRt, new Color(fillColor.r, fillColor.g, fillColor.b, 0.55f));
            var label = TncA7Ui.Label(rt, "Label", 24, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            TncA7Ui.Inset(label.rectTransform, 14f, 10f);
            label.text = labelText;
            var b = new Bar { rt = rt, fill = fill, label = label, baseColor = fillColor, target = 1f, shown = 1f };
            bars.Add(b);
            return idx;
        }

        /// <summary>Set a generic bar. fraction = current / max; text replaces the label.</summary>
        public void SetBar(int index, float current, float max, string text)
        {
            if (index < 0 || index >= bars.Count) return;
            var b = bars[index];
            b.target = max > 0f ? Mathf.Clamp01(current / max) : 0f;
            b.label.text = text;
        }

        public void SetHealth(int current, int max)
        {
            if (bars == null || hpIndex < 0 || hpIndex >= bars.Count) return;
            SetBar(hpIndex, current, max, "HP " + Mathf.Max(0, current));
        }

        /// <summary>Shield is a count of guard charges: "SHIELD x2" plus one pip per charge slot.</summary>
        public void SetShield(int charges, int maxCharges)
        {
            if (bars == null || shieldIndex < 0 || shieldIndex >= bars.Count) return; // not built yet (first frame / teardown)
            var b = bars[shieldIndex];
            bool show = !(maxCharges == 0 && charges == 0);
            if (b.rt.gameObject.activeSelf != show) b.rt.gameObject.SetActive(show);
            if (!show) return;
            int max = Mathf.Max(maxCharges, charges);
            SetBar(shieldIndex, charges, max, "SHIELD x" + Mathf.Max(0, charges));
            int slots = Mathf.Min(max, 8);
            while (b.pips.Count < slots)
            {
                int k = b.pips.Count;
                var p = TncA7Ui.Rect(b.rt, "Pip" + k, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f - k * 20f, 0f), new Vector2(14f, 18f));
                b.pips.Add(TncA7Ui.AddImage(p, Color.white));
            }
            for (int i = 0; i < b.pips.Count; i++)
            {
                bool inUse = i < slots;
                b.pips[i].gameObject.SetActive(inUse);
                if (inUse) b.pips[i].color = i < charges ? new Color(0.7f, 0.9f, 1f, 1f) : new Color(0.2f, 0.25f, 0.4f, 0.8f);
            }
        }

        public void SetVisible(bool visible)
        {
            if (canvas != null) canvas.enabled = visible;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime, now = Time.unscaledTime;
            float k = 1f - Mathf.Exp(-lerpRate * dt);
            for (int i = 0; i < bars.Count; i++)
            {
                var b = bars[i];
                if (!b.rt.gameObject.activeInHierarchy) continue;
                b.shown = Mathf.Lerp(b.shown, b.target, k);
                var fr = b.fill.rectTransform;
                fr.anchorMax = new Vector2(Mathf.Clamp01(b.shown), 1f);
                Color c = b.baseColor;
                if (b.pulseLow && b.target < lowHpFraction)
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(now * 8f);
                    c = Color.Lerp(new Color(0.92f, 0.2f, 0.27f), new Color(1f, 0.55f, 0.55f), pulse);
                }
                b.fill.color = new Color(c.r, c.g, c.b, 0.85f);
            }
        }
    }
}
