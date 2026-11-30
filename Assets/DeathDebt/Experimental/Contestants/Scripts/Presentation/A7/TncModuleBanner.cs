using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 lower-third module banner (canvas sort 43): small header ("MODULE 2 OF 5") over a big title ("SLIDE GATE RUN") with
    /// a gold slash accent, bottom-centre at y = 220 px so it clears the bottom-left HP / shield stack. Fades 0.25 s in, holds
    /// (default 3 s, TEMP) then fades 0.3 s out; unscaled time.
    /// API: <c>static Show(header, title)</c> (same title while visible = no-op), <c>static Hide()</c>,
    /// <c>static Current</c> (title or null), <c>static Ensure()</c>.
    /// </summary>
    public class TncModuleBanner : MonoBehaviour
    {
        static TncModuleBanner inst;

        [Tooltip("Seconds the banner stays before fading out (TEMP).")] [SerializeField] float holdSeconds = 3f;
        [Tooltip("Distance from the bottom edge, canvas px.")] [SerializeField] float bottomY = 220f;

        RectTransform root;
        CanvasGroup group;
        Text header, title;
        string current;
        float shownAt, alpha;
        bool hiding;

        public static string Current { get { return inst != null ? inst.current : null; } }

        public static TncModuleBanner Ensure()
        {
            if (inst != null) return inst;
            inst = FindFirstObjectByType<TncModuleBanner>();
            if (inst != null) return inst;
            var go = new GameObject("TNC Module Banner (A7)", typeof(RectTransform));
            inst = go.AddComponent<TncModuleBanner>();
            return inst;
        }

        public static void Show(string headerText, string titleText) => Show(headerText, titleText, -1f);

        /// <summary>
        /// Shows the banner for <paramref name="hold"/> seconds (&lt; 0 = the component default). TNC-FINAL-001 A04 (T2): the same
        /// title asked for again while it is already fading out is NOT re-armed (it used to restart whenever the caller's own
        /// introduction window was longer than this hold).
        /// </summary>
        public static void Show(string headerText, string titleText, float hold)
        {
            var b = Ensure();
            if (b.current != null && b.current == titleText) return; // visible or fading: never re-armed
            b.current = titleText ?? "";
            b.header.text = headerText ?? "";
            b.title.text = titleText ?? "";
            b.shownAt = Time.unscaledTime;
            b.holdNow = hold >= 0f ? hold : b.holdSeconds;
            b.hiding = false;
            b.root.gameObject.SetActive(true);
        }

        public static void Hide()
        {
            if (inst != null && inst.current != null) inst.hiding = true;
        }

        /// <summary>A04: gone this frame (context change: the banner belongs to a race the human has left).</summary>
        public static void HideNow()
        {
            if (inst == null) return;
            inst.current = null; inst.hiding = false; inst.alpha = 0f;
            if (inst.group != null) inst.group.alpha = 0f;
            if (inst.root != null) inst.root.gameObject.SetActive(false);
        }

        /// <summary>QA: the banner is on screen (alpha &gt; 0).</summary>
        public static bool Visible => inst != null && inst.current != null && inst.alpha > 0.01f;
        float holdNow = -1f;

        void OnDestroy() { if (inst == this) inst = null; }

        void Awake()
        {
            if (inst == null) inst = this;
            TncA7Ui.SetupCanvas(gameObject, 43);
            root = TncA7Ui.Rect(transform, "Banner", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, bottomY), new Vector2(760f, 112f));
            group = root.gameObject.AddComponent<CanvasGroup>();
            TncA7Ui.AddImage(root, new Color(0.16f, 0.11f, 0.34f, 0.92f));
            TncA7Ui.Edges(root, TncA7Ui.Purple, 3f);
            var slashA = TncA7Ui.Rect(root, "SlashA", new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(34f, 0f), new Vector2(14f, 124f));
            slashA.localEulerAngles = new Vector3(0f, 0f, -20f);
            TncA7Ui.AddImage(slashA, TncA7Ui.Yellow);
            var slashB = TncA7Ui.Rect(root, "SlashB", new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(54f, 0f), new Vector2(5f, 124f));
            slashB.localEulerAngles = new Vector3(0f, 0f, -20f);
            TncA7Ui.AddImage(slashB, new Color(1f, 0.82f, 0.23f, 0.6f));

            var hRt = TncA7Ui.Anchored(root, "Header", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(84f, -10f), new Vector2(-104f, 32f));
            header = TncA7Ui.Label(hRt, "Text", 26, FontStyle.Bold, TncA7Ui.Cyan, TextAnchor.MiddleLeft);
            var tRt = TncA7Ui.Anchored(root, "Title", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(84f, 10f), new Vector2(-104f, 66f));
            title = TncA7Ui.Label(tRt, "Text", 56, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            group.alpha = 0f;
            root.gameObject.SetActive(false);
        }

        void Update()
        {
            if (current == null) return;
            float now = Time.unscaledTime;
            if (!hiding && now - shownAt >= (holdNow >= 0f ? holdNow : holdSeconds)) hiding = true;
            float dt = Time.unscaledDeltaTime;
            alpha = hiding ? Mathf.MoveTowards(alpha, 0f, dt / 0.3f) : Mathf.MoveTowards(alpha, 1f, dt / 0.25f);
            group.alpha = alpha;
            root.anchoredPosition = new Vector2(0f, bottomY - 18f * (1f - alpha));
            if (hiding && alpha <= 0f)
            {
                current = null; hiding = false;
                root.gameObject.SetActive(false);
            }
        }
    }
}
