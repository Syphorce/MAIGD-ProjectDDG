using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 game-show opening lower-third (canvas sort 55): a purple slanted kicker strip ("Tonight's Competition", italic bold
    /// white) above a larger gold slanted strip carrying the competition name (dark text), bottom-left near (80, 120). Slides in
    /// from the left, holds, slides out; unscaled time so it also runs under Time.timeScale == 0.
    /// API: <c>static Show(kicker, title, seconds)</c> (seconds = hold time after the slide-in), <c>static Hide()</c> (slides out
    /// now), <c>static Visible</c>, <c>static Ensure()</c>. Sizes / timings are TEMP.
    /// </summary>
    public class TncLowerThird : MonoBehaviour
    {
        static TncLowerThird inst;

        [Tooltip("Bottom-left anchor position of the gold strip (canvas px).")] [SerializeField] Vector2 basePos = new Vector2(80f, 120f);
        [Tooltip("Slide-in seconds.")] [SerializeField] float slideIn = 0.45f;
        [Tooltip("Slide-out seconds.")] [SerializeField] float slideOut = 0.35f;

        RectTransform gold, purple;
        Text kickerText, titleText;
        float p, holdUntil;
        bool active, exiting;

        public static bool Visible { get { return inst != null && (inst.active || inst.p > 0f); } }

        public static TncLowerThird Ensure()
        {
            if (inst != null) return inst;
            inst = FindFirstObjectByType<TncLowerThird>();
            if (inst != null) return inst;
            var go = new GameObject("TNC Lower Third (A7)", typeof(RectTransform));
            inst = go.AddComponent<TncLowerThird>();
            return inst;
        }

        public static void Show(string kicker, string title, float seconds)
        {
            var l = Ensure();
            l.kickerText.text = kicker ?? "";
            l.titleText.text = title ?? "";
            l.holdUntil = Time.unscaledTime + l.slideIn + Mathf.Max(0f, seconds);
            l.active = true; l.exiting = false;
            Debug.Log($"[A7] ticker show t={Time.realtimeSinceStartup:0.00} '{title}' hold={seconds:0.0}s (visible until about t={Time.realtimeSinceStartup + l.slideIn + Mathf.Max(0f, seconds) + l.slideOut:0.00})");
            l.gold.gameObject.SetActive(true); l.purple.gameObject.SetActive(true);
        }

        public static void Hide()
        {
            if (inst != null && inst.active) inst.exiting = true;
        }

        void OnDestroy() { if (inst == this) inst = null; }

        void Awake()
        {
            if (inst == null) inst = this;
            TncA7Ui.SetupCanvas(gameObject, 55);
            var z = Vector2.zero;
            purple = TncA7Ui.Rect(transform, "Kicker", z, z, new Vector2(basePos.x + 30f, basePos.y + 88f), new Vector2(470f, 46f));
            TncA7Ui.AddImage(purple, TncA7Ui.Purple);
            purple.gameObject.AddComponent<TncA7SlantEffect>().skew = 0.25f;
            var kRt = TncA7Ui.Stretch(purple, "Holder");
            TncA7Ui.Inset(kRt, 34f, 24f);
            kickerText = TncA7Ui.Label(kRt, "Text", 30, FontStyle.BoldAndItalic, Color.white, TextAnchor.MiddleLeft);
            kickerText.gameObject.AddComponent<TncA7SlantEffect>().skew = 0.25f;

            gold = TncA7Ui.Rect(transform, "Title", z, z, basePos, new Vector2(800f, 86f));
            TncA7Ui.AddImage(gold, TncA7Ui.Yellow);
            gold.gameObject.AddComponent<TncA7SlantEffect>().skew = 0.25f;
            var tRt = TncA7Ui.Stretch(gold, "Holder");
            TncA7Ui.Inset(tRt, 40f, 30f);
            titleText = TncA7Ui.Label(tRt, "Text", 52, FontStyle.BoldAndItalic, TncA7Ui.DarkText, TextAnchor.MiddleLeft);
            titleText.GetComponent<Shadow>().effectColor = new Color(1f, 1f, 1f, 0.3f);
            titleText.gameObject.AddComponent<TncA7SlantEffect>().skew = 0.25f;
            gold.gameObject.SetActive(false); purple.gameObject.SetActive(false);
        }

        void Update()
        {
            if (!active) return;
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
            if (!exiting && now >= holdUntil) exiting = true;
            p = exiting ? Mathf.MoveTowards(p, 0f, dt / Mathf.Max(0.01f, slideOut)) : Mathf.MoveTowards(p, 1f, dt / Mathf.Max(0.01f, slideIn));
            float eg = TncA7Ui.EaseOut(p);
            float ep = TncA7Ui.EaseOut(Mathf.Clamp01((p - 0.15f) / 0.85f));
            gold.anchoredPosition = new Vector2(basePos.x - (1f - eg) * (gold.sizeDelta.x + 200f), basePos.y);
            purple.anchoredPosition = new Vector2(basePos.x + 30f - (1f - ep) * (gold.sizeDelta.x + 200f), basePos.y + 88f);
            if (exiting && p <= 0f)
            {
                active = false; exiting = false;
                Debug.Log($"[A7] ticker clear t={Time.realtimeSinceStartup:0.00}");
                gold.gameObject.SetActive(false); purple.gameObject.SetActive(false);
            }
        }
    }
}
