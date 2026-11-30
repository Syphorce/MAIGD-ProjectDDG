using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 control-hint callout (canvas sort 44): a speech-bubble on the right-middle of the screen showing an action name and
    /// one or more key-cap chips (e.g. "Jump" + [Space] [A]). Fades 0.2 s in / out with unscaled time.
    /// API: <c>static Show(key, action, keyCaps, seconds)</c> (same key de-duplicates; a different key replaces the old bubble;
    /// seconds &lt;= 0 means stay until Hide), <c>static Hide(key)</c>, <c>static HideAll()</c>, <c>static Visible</c>,
    /// <c>static Ensure()</c>. Sizes / colours are TEMP.
    /// </summary>
    public class TncControlPrompt : MonoBehaviour
    {
        static TncControlPrompt inst;

        [Tooltip("Bubble offset from the right-middle anchor (canvas px).")] [SerializeField] Vector2 offset = new Vector2(-60f, 40f);
        [Tooltip("Fade in / out seconds.")] [SerializeField] float fadeSeconds = 0.2f;

        RectTransform bubble;
        CanvasGroup group;
        Text actionText;
        RectTransform chipRow;
        string currentKey, signature;
        float expireAt, alpha, shownAt;
        bool active;

        public static bool Visible { get { return inst != null && inst.active; } }

        public static TncControlPrompt Ensure()
        {
            if (inst != null) return inst;
            inst = FindFirstObjectByType<TncControlPrompt>();
            if (inst != null) return inst;
            var go = new GameObject("TNC Control Prompt (A7)", typeof(RectTransform));
            inst = go.AddComponent<TncControlPrompt>();
            return inst;
        }

        public static void Show(string key, string action, string[] keyCaps, float seconds)
        {
            Ensure().DoShow(key, action, keyCaps, seconds);
        }

        public static void Hide(string key)
        {
            if (inst != null && inst.active && inst.currentKey == key) inst.active = false;
        }

        public static void HideAll()
        {
            if (inst != null) inst.active = false;
        }

        void OnDestroy() { if (inst == this) inst = null; }

        void Awake()
        {
            if (inst == null) inst = this;
            TncA7Ui.SetupCanvas(gameObject, 44);
            bubble = TncA7Ui.Rect(transform, "Bubble", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), offset, new Vector2(300f, 124f));
            group = bubble.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            bubble.gameObject.SetActive(false);
        }

        void DoShow(string key, string action, string[] caps, float seconds)
        {
            string sig = action + "|" + (caps != null ? string.Join("|", caps) : "");
            bool same = active && key == currentKey && sig == signature;
            currentKey = key; signature = sig;
            expireAt = seconds > 0f ? Time.unscaledTime + seconds : float.PositiveInfinity;
            if (same) return;
            if (!active || alpha <= 0f) shownAt = Time.unscaledTime;
            active = true;
            Rebuild(action, caps);
            bubble.gameObject.SetActive(true);
        }

        void Rebuild(string action, string[] caps)
        {
            for (int i = bubble.childCount - 1; i >= 0; i--) TncA7Ui.DestroyObj(bubble.GetChild(i).gameObject);
            actionText = null; chipRow = null;

            // measure chips first so the bubble can size itself
            int n = caps != null ? caps.Length : 0;
            var widths = new float[n];
            float chipsW = 0f;
            for (int i = 0; i < n; i++)
            {
                widths[i] = Mathf.Max(54f, MeasureWidth(caps[i], 28) + 30f);
                chipsW += widths[i] + (i > 0 ? 12f : 0f);
            }
            float actionW = MeasureWidth(action ?? "", 40);
            float w = Mathf.Max(260f, Mathf.Max(actionW, chipsW) + 48f);
            float h = n > 0 ? 128f : 76f;
            bubble.sizeDelta = new Vector2(w, h);

            // tail (diamond with a yellow rim) under the bubble's right half
            var tailOuter = TncA7Ui.Rect(bubble, "TailRim", new Vector2(1f, 0f), new Vector2(0.5f, 0.5f), new Vector2(-46f, -2f), new Vector2(30f, 30f));
            tailOuter.localEulerAngles = new Vector3(0f, 0f, 45f);
            TncA7Ui.AddImage(tailOuter, TncA7Ui.Yellow);
            var panel = TncA7Ui.Stretch(bubble, "Panel");
            TncA7Ui.AddImage(panel, TncA7Ui.Indigo);
            TncA7Ui.Edges(panel, TncA7Ui.Yellow, 4f);
            var tail = TncA7Ui.Rect(bubble, "Tail", new Vector2(1f, 0f), new Vector2(0.5f, 0.5f), new Vector2(-46f, 5f), new Vector2(22f, 22f));
            tail.localEulerAngles = new Vector3(0f, 0f, 45f);
            TncA7Ui.AddImage(tail, TncA7Ui.Indigo);

            var actRt = TncA7Ui.Anchored(bubble, "Action", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(-40f, 52f));
            actionText = TncA7Ui.Label(actRt, "Text", 40, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            actionText.resizeTextForBestFit = false;
            actionText.text = action ?? "";

            if (n > 0)
            {
                chipRow = TncA7Ui.Anchored(bubble, "Chips", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(20f, 14f), new Vector2(chipsW, 46f));
                float x = 0f;
                for (int i = 0; i < n; i++)
                {
                    var chip = TncA7Ui.Rect(chipRow, "Chip" + i, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(widths[i], 46f));
                    TncA7Ui.AddImage(chip, new Color(0.62f, 0.6f, 0.75f, 1f)); // darker lower rim reads as key depth
                    var face = TncA7Ui.Stretch(chip, "Face", 0f, 5f, 0f, 0f);
                    TncA7Ui.AddImage(face, new Color(0.96f, 0.96f, 0.99f, 1f));
                    var t = TncA7Ui.Label(face, "Cap", 28, FontStyle.Bold, new Color(0.12f, 0.1f, 0.2f), TextAnchor.MiddleCenter);
                    t.resizeTextForBestFit = false;
                    t.GetComponent<Shadow>().enabled = false;
                    t.text = caps[i];
                    x += widths[i] + 12f;
                }
            }
        }

        // measure with a throw-away Text so the width tracks the real font
        float MeasureWidth(string s, int size)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            var go = new GameObject("measure", typeof(RectTransform));
            go.transform.SetParent(bubble, false);
            var t = go.AddComponent<Text>();
            t.font = TncA7Ui.Font; t.fontSize = size; t.fontStyle = FontStyle.Bold;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.text = s;
            float w = t.preferredWidth;
            TncA7Ui.DestroyObj(go);
            return w;
        }

        void Update()
        {
            if (bubble == null) return;
            float now = Time.unscaledTime;
            if (active && now >= expireAt) active = false;
            float target = active ? 1f : 0f;
            alpha = Mathf.MoveTowards(alpha, target, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeSeconds));
            group.alpha = alpha;
            if (!active && alpha <= 0f)
            {
                if (bubble.gameObject.activeSelf) bubble.gameObject.SetActive(false);
                return;
            }
            float age = now - shownAt;
            float pop = age < 0.3f ? 0.92f + 0.08f * TncA7Ui.EaseOutBack(age / 0.3f) : 1f;
            bubble.localScale = new Vector3(pop, pop, 1f);
            bubble.anchoredPosition = offset + new Vector2(0f, Mathf.Sin(now * 2.2f) * 3f);
        }
    }
}
