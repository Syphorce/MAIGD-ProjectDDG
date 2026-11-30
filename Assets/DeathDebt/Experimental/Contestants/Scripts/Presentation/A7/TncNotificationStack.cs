using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 left-side pickup / contract notification stack (canvas sort 45). Uses the pure <see cref="NotificationQueue"/> for
    /// lifetime (max 3 s total, 0.6 s fade), coalescing by key and the 4-line cap; this class only draws it. Newest line is at the
    /// bottom. All animation uses unscaled time so it also plays while the shop sets Time.timeScale = 0.
    /// API: <c>static Push(key, text, Kind)</c>, <c>static ClearAll()</c>, <c>static Visible</c> (get/set), <c>static SetHidden(bool)</c>,
    /// <c>static Ensure()</c>. Sizes, colours and timings are TEMP (not HCD-approved).
    /// </summary>
    public class TncNotificationStack : MonoBehaviour
    {
        public enum Kind { Info, Chest, Cash, ContractProgress, ContractComplete, ContractFailed }

        static TncNotificationStack inst;
        static bool hidden;

        [Tooltip("Max simultaneous lines (TEMP 4).")] [SerializeField] int maxLines = 4;
        [Tooltip("Seconds a line stays (queue clamps to 3 s).")] [SerializeField] float lifetime = 3f;
        [Tooltip("Fade-out seconds at the end of the lifetime.")] [SerializeField] float fadeSeconds = 0.6f;
        [Tooltip("Row size in canvas pixels.")] [SerializeField] Vector2 rowSize = new Vector2(430f, 52f);
        [Tooltip("Vertical distance between row centres.")] [SerializeField] float rowPitch = 58f;
        [Tooltip("Left margin from the screen edge.")] [SerializeField] float leftMargin = 24f;
        [Tooltip("Sparks per ContractComplete burst (10-16).")] [SerializeField] int sparkCount = 13;

        sealed class Row
        {
            public RectTransform rt;
            public CanvasGroup cg;
            public Image bg, strip;
            public Text icon, label;
            public float born = float.NaN, spawn, y;
            public bool placed;
        }

        sealed class Spark
        {
            public RectTransform rt;
            public Image img;
            public Vector2 vel;
            public float t0, spin;
            public Color color;
        }

        NotificationQueue queue;
        Canvas canvas;
        RectTransform band;
        readonly Dictionary<NotificationQueue.Item, Row> rows = new Dictionary<NotificationQueue.Item, Row>();
        readonly List<Row> pool = new List<Row>();
        readonly List<NotificationQueue.Item> stale = new List<NotificationQueue.Item>();
        readonly List<Spark> sparks = new List<Spark>();

        public static TncNotificationStack Ensure()
        {
            if (inst != null) return inst;
            inst = FindFirstObjectByType<TncNotificationStack>();
            if (inst != null) return inst;
            var go = new GameObject("TNC Notification Stack (A7)", typeof(RectTransform));
            inst = go.AddComponent<TncNotificationStack>();
            return inst;
        }

        /// <summary>Show / hide the whole stack (the shop hides it). Hidden stacks keep their queue but draw nothing.</summary>
        public static bool Visible
        {
            get { return !hidden; }
            set { SetHidden(!value); }
        }

        public static void SetHidden(bool h)
        {
            hidden = h;
            if (inst != null && inst.canvas != null) inst.canvas.enabled = !h;
        }

        /// <summary>Add or update (same key) a line. Restarts its 3 s lifetime.</summary>
        public static void Push(string key, string text, Kind kind)
        {
            var s = Ensure();
            s.queue.Push(key, text, Time.unscaledTime, kind.ToString());
        }

        public static void ClearAll()
        {
            if (inst == null) return;
            inst.ResetAll();
        }

        void Awake()
        {
            if (inst == null) inst = this;
            queue = new NotificationQueue(maxLines, lifetime, fadeSeconds);
            canvas = TncA7Ui.SetupCanvas(gameObject, 45);
            canvas.enabled = !hidden;
            band = TncA7Ui.Rect(transform, "Band", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(leftMargin, 0f), new Vector2(rowSize.x + 100f, rowPitch * 4f));
        }

        void OnDestroy() { if (inst == this) inst = null; }

        void ResetAll()
        {
            queue = new NotificationQueue(maxLines, lifetime, fadeSeconds);
            foreach (var kv in rows) Recycle(kv.Value);
            rows.Clear();
            for (int i = 0; i < sparks.Count; i++) if (sparks[i].rt != null) TncA7Ui.DestroyObj(sparks[i].rt.gameObject);
            sparks.Clear();
        }

        void Recycle(Row r)
        {
            r.rt.gameObject.SetActive(false);
            r.born = float.NaN; r.placed = false;
            pool.Add(r);
        }

        Row NewRow()
        {
            if (pool.Count > 0)
            {
                var p = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
                p.rt.gameObject.SetActive(true);
                return p;
            }
            var rt = TncA7Ui.Rect(band, "Row", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, rowSize);
            var r = new Row { rt = rt };
            r.cg = rt.gameObject.AddComponent<CanvasGroup>();
            r.bg = TncA7Ui.AddImage(rt, TncA7Ui.Panel);
            var stripRt = TncA7Ui.Anchored(rt, "Strip", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(8f, 0f));
            r.strip = TncA7Ui.AddImage(stripRt, TncA7Ui.Yellow);
            r.icon = TncA7Ui.Label(rt, "Icon", 30, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            r.icon.rectTransform.anchorMax = new Vector2(0f, 1f);
            r.icon.rectTransform.offsetMin = new Vector2(12f, 0f);
            r.icon.rectTransform.offsetMax = new Vector2(52f, 0f);
            r.label = TncA7Ui.Label(rt, "Text", 26, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            TncA7Ui.Inset(r.label.rectTransform, 60f, 10f);
            return r;
        }

        static void Style(Kind k, out Color c, out string glyph)
        {
            switch (k)
            {
                case Kind.Chest: c = TncA7Ui.Yellow; glyph = "#"; break;
                case Kind.Cash: c = TncA7Ui.Green; glyph = "$"; break;
                case Kind.ContractProgress: c = TncA7Ui.Cyan; glyph = ">"; break;
                case Kind.ContractComplete: c = TncA7Ui.Yellow; glyph = "*"; break;
                case Kind.ContractFailed: c = TncA7Ui.Red; glyph = "X"; break;
                default: c = new Color(0.75f, 0.7f, 0.95f); glyph = "i"; break;
            }
        }

        static bool Contains(IReadOnlyList<NotificationQueue.Item> list, NotificationQueue.Item it)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == it) return true;
            return false;
        }

        void Update()
        {
            if (queue == null) return;
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
            var vis = queue.Visible(now);

            stale.Clear();
            foreach (var kv in rows) if (!Contains(vis, kv.Key)) stale.Add(kv.Key);
            for (int i = 0; i < stale.Count; i++) { Recycle(rows[stale[i]]); rows.Remove(stale[i]); }

            int n = vis.Count;
            for (int i = 0; i < n; i++)
            {
                var it = vis[i];
                Row row;
                if (!rows.TryGetValue(it, out row)) { row = NewRow(); rows[it] = row; }
                Kind kind;
                if (!System.Enum.TryParse(it.Kind, out kind)) kind = Kind.Info;

                if (row.born != it.Born)
                {
                    bool fresh = float.IsNaN(row.born);
                    row.born = it.Born; row.spawn = now;
                    Color c; string g; Style(kind, out c, out g);
                    row.strip.color = c; row.icon.color = c; row.icon.text = g;
                    row.label.color = kind == Kind.ContractFailed ? new Color(1f, 0.75f, 0.78f) : Color.white;
                    row.bg.color = kind == Kind.ContractComplete ? new Color(0.25f, 0.18f, 0.04f, 0.92f) : TncA7Ui.Panel;
                    if (kind == Kind.ContractComplete) SpawnBurst(row, c, now);
                    if (fresh) row.placed = false;
                }
                row.label.text = it.Text;

                float target = ((n - 1) * 0.5f - i) * rowPitch;
                if (!row.placed) { row.y = target; row.placed = true; }
                else row.y = Mathf.Lerp(row.y, target, 1f - Mathf.Exp(-14f * dt));

                float age = now - row.spawn;
                float e = TncA7Ui.EaseOut(age / 0.25f);
                float pop = age < 0.22f ? 1f + (kind == Kind.ContractComplete ? 0.18f : 0.08f) * Mathf.Sin(age / 0.22f * Mathf.PI) : 1f;
                row.rt.anchoredPosition = new Vector2(Mathf.Lerp(-90f, 0f, e), row.y);
                row.rt.localScale = new Vector3(pop, pop, 1f);
                row.cg.alpha = it.Alpha * e;
            }

            for (int i = sparks.Count - 1; i >= 0; i--)
            {
                var s = sparks[i];
                if (s.rt == null) { sparks.RemoveAt(i); continue; }
                float t = (now - s.t0) / 0.8f;
                if (t >= 1f) { TncA7Ui.DestroyObj(s.rt.gameObject); sparks.RemoveAt(i); continue; }
                s.rt.anchoredPosition += s.vel * dt;
                s.vel *= Mathf.Exp(-2.2f * dt);
                s.rt.localEulerAngles = new Vector3(0f, 0f, 45f + s.spin * (now - s.t0));
                float sc = 1f - 0.5f * t;
                s.rt.localScale = new Vector3(sc, sc, 1f);
                var col = s.color; col.a = 1f - t;
                s.img.color = col;
            }
        }

        void SpawnBurst(Row row, Color c, float now)
        {
            int count = Mathf.Clamp(sparkCount, 10, 16);
            for (int i = 0; i < count; i++)
            {
                float ang = (i + Random.value * 0.6f) / count * Mathf.PI * 2f;
                float speed = Random.Range(160f, 330f);
                float size = Random.Range(8f, 15f);
                var rt = TncA7Ui.Rect(row.rt, "Spark", new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(32f, 0f), new Vector2(size, size));
                var col = Random.value < 0.35f ? Color.white : c;
                var img = TncA7Ui.AddImage(rt, col);
                sparks.Add(new Spark
                {
                    rt = rt, img = img, color = col, t0 = now,
                    vel = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * speed,
                    spin = Random.Range(-240f, 240f)
                });
            }
        }
    }
}
