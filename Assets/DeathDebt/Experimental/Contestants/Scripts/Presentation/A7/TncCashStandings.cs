using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 full-screen CASH STANDINGS board (canvas sort 60), shown between stages / in the shop flow. Rows arrive already in
    /// rank order; at most 8 rows are drawn, and when the human is outside the top 8 the board shows ranks 1-5, a "..." separator and
    /// the human's row with its neighbours so the human's place is always visible. Works with Time.timeScale == 0 (unscaled time).
    /// API: <c>static Ensure()</c>, <c>Show(subtitle, rows, humanId, minSeconds, playerAdvance, onDone)</c>, <c>Hide()</c>,
    /// <c>IsShowing</c>. After minSeconds: with playerAdvance the prompt appears and Enter / Space / gamepad South calls onDone;
    /// otherwise onDone is called automatically. The board stays up until Hide() (the caller hides it). All values TEMP.
    /// </summary>
    public class TncCashStandings : MonoBehaviour
    {
        public struct Row
        {
            public string id;
            public string name;
            public long cash;
            public Color color;
            public bool eliminated;
        }

        static TncCashStandings inst;

        [Tooltip("Max real contestant rows shown (TEMP 8).")] [SerializeField] int maxRows = 8;
        [Tooltip("Row entrance stagger in seconds (unscaled).")] [SerializeField] float stagger = 0.05f;
        [Tooltip("Distance between row tops, canvas px.")] [SerializeField] float rowPitch = 68f;

        const int SlotCount = 9; // 8 rows, or 5 + separator + 3 for a mid-field human

        sealed class Slot
        {
            public RectTransform rt;
            public CanvasGroup cg;
            public Image bg, badge, swatch;
            public Image[] edges;
            public Text rank, name, cash, outLabel, sep;
            public bool human, eliminated;
        }

        Canvas canvas;
        GameObject board;
        Text subtitle, footer, prompt;
        readonly Slot[] slots = new Slot[SlotCount];
        int shown;
        float startAt, minSeconds;
        bool advance, done;
        Action onDone;

        public bool IsShowing { get; private set; }

        public static TncCashStandings Ensure()
        {
            if (inst != null) return inst;
            inst = FindFirstObjectByType<TncCashStandings>();
            if (inst != null) return inst;
            var go = new GameObject("TNC Cash Standings (A7)", typeof(RectTransform));
            inst = go.AddComponent<TncCashStandings>();
            return inst;
        }

        void OnDestroy() { if (inst == this) inst = null; }

        void Awake()
        {
            if (inst == null) inst = this;
            canvas = TncA7Ui.SetupCanvas(gameObject, 60);
            var boardRt = TncA7Ui.Stretch(transform, "Board");
            board = boardRt.gameObject;
            // vertical gradient out of stacked opaque strips (no sprite assets)
            const int strips = 16;
            for (int k = 0; k < strips; k++)
            {
                var s = TncA7Ui.Anchored(boardRt, "Bg" + k, new Vector2(0f, k / (float)strips), new Vector2(1f, (k + 1) / (float)strips), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                s.offsetMin = Vector2.zero; s.offsetMax = Vector2.zero;
                float t = k / (strips - 1f);
                TncA7Ui.AddImage(s, Color.Lerp(new Color(0.06f, 0.04f, 0.16f, 1f), new Color(0.22f, 0.13f, 0.44f, 1f), t));
            }

            var banner = TncA7Ui.Rect(boardRt, "Banner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(920f, 96f));
            TncA7Ui.AddImage(banner, TncA7Ui.Yellow);
            TncA7Ui.Edges(banner, TncA7Ui.Purple, 5f);
            var title = TncA7Ui.Label(banner, "Title", 64, FontStyle.Bold, TncA7Ui.DarkText, TextAnchor.MiddleCenter);
            title.text = "CASH STANDINGS";
            title.GetComponent<Shadow>().effectColor = new Color(1f, 1f, 1f, 0.35f);

            var subRt = TncA7Ui.Rect(boardRt, "Subtitle", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -144f), new Vector2(900f, 50f));
            subtitle = TncA7Ui.Label(subRt, "Text", 34, FontStyle.Bold, new Color(0.8f, 0.76f, 1f), TextAnchor.MiddleCenter);

            for (int i = 0; i < SlotCount; i++) slots[i] = BuildSlot(boardRt, i);

            var footRt = TncA7Ui.Rect(boardRt, "Footer", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -(210f + SlotCount * rowPitch + 14f)), new Vector2(1100f, 56f));
            footer = TncA7Ui.Label(footRt, "Text", 38, FontStyle.Bold, TncA7Ui.Yellow, TextAnchor.MiddleCenter);

            var promptRt = TncA7Ui.Rect(boardRt, "Prompt", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 36f), new Vector2(900f, 56f));
            prompt = TncA7Ui.Label(promptRt, "Text", 36, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            prompt.text = "[Enter] / (A) CONTINUE";
            prompt.gameObject.SetActive(false);

            board.SetActive(false);
        }

        Slot BuildSlot(RectTransform parent, int i)
        {
            var s = new Slot();
            s.rt = TncA7Ui.Rect(parent, "Slot" + i, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -(210f + i * rowPitch)), new Vector2(980f, rowPitch - 6f));
            s.cg = s.rt.gameObject.AddComponent<CanvasGroup>();
            s.bg = TncA7Ui.AddImage(s.rt, new Color(0.1f, 0.08f, 0.22f, 1f));
            s.edges = TncA7Ui.Edges(s.rt, new Color(1f, 1f, 1f, 0f), 4f);
            var badge = TncA7Ui.Anchored(s.rt, "Badge", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(52f, 48f));
            s.badge = TncA7Ui.AddImage(badge, TncA7Ui.Purple);
            s.rank = TncA7Ui.Label(badge, "Rank", 32, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            var sw = TncA7Ui.Anchored(s.rt, "Swatch", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(78f, 0f), new Vector2(34f, 34f));
            s.swatch = TncA7Ui.AddImage(sw, Color.white);
            var nameParent = TncA7Ui.Stretch(s.rt, "NameBox");
            TncA7Ui.Inset(nameParent, 126f, 360f);
            s.name = TncA7Ui.Label(nameParent, "Name", 34, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            var cashParent = TncA7Ui.Stretch(s.rt, "CashBox");
            TncA7Ui.Inset(cashParent, 640f, 20f);
            s.cash = TncA7Ui.Label(cashParent, "Cash", 38, FontStyle.Bold, TncA7Ui.Yellow, TextAnchor.MiddleRight);
            var outParent = TncA7Ui.Stretch(s.rt, "OutBox");
            TncA7Ui.Inset(outParent, 560f, 340f);
            s.outLabel = TncA7Ui.Label(outParent, "Out", 30, FontStyle.Bold, TncA7Ui.Red, TextAnchor.MiddleCenter);
            s.outLabel.text = "OUT";
            var sepParent = TncA7Ui.Stretch(s.rt, "SepBox");
            s.sep = TncA7Ui.Label(sepParent, "Sep", 44, FontStyle.Bold, new Color(0.8f, 0.76f, 1f), TextAnchor.MiddleCenter);
            s.sep.text = "...";
            s.rt.gameObject.SetActive(false);
            return s;
        }

        /// <summary>Open the board. See the class summary for the layout and advance rules.</summary>
        public void Show(string subtitleText, IList<Row> rows, string humanId, float minSeconds, bool playerAdvance, Action onDone)
        {
            this.minSeconds = Mathf.Max(0f, minSeconds);
            advance = playerAdvance;
            this.onDone = onDone;
            done = false;
            startAt = Time.unscaledTime;
            subtitle.text = subtitleText ?? "";
            prompt.gameObject.SetActive(false);

            int n = rows != null ? rows.Count : 0;
            int hi = -1;
            for (int i = 0; i < n; i++) if (rows[i].id == humanId) { hi = i; break; }

            var picks = new List<int>(SlotCount); // row index, or -1 = separator
            int cap = Mathf.Clamp(maxRows, 1, 8);
            if (hi < 0 || hi < cap || n <= cap)
            {
                for (int i = 0; i < n && i < cap; i++) picks.Add(i);
            }
            else
            {
                for (int i = 0; i < 5; i++) picks.Add(i);
                picks.Add(-1);
                for (int i = hi - 1; i <= hi + 1; i++) if (i >= 5 && i < n) picks.Add(i);
            }

            shown = picks.Count;
            for (int k = 0; k < SlotCount; k++)
            {
                var s = slots[k];
                if (k >= picks.Count) { s.rt.gameObject.SetActive(false); continue; }
                s.rt.gameObject.SetActive(true);
                int ri = picks[k];
                bool sep = ri < 0;
                s.sep.gameObject.SetActive(sep);
                s.badge.gameObject.SetActive(!sep);
                s.swatch.gameObject.SetActive(!sep);
                s.name.gameObject.SetActive(!sep);
                s.cash.gameObject.SetActive(!sep);
                s.outLabel.gameObject.SetActive(false);
                s.human = false; s.eliminated = false;
                s.bg.color = sep ? new Color(0f, 0f, 0f, 0f) : new Color(0.1f, 0.08f, 0.22f, 1f);
                for (int e = 0; e < s.edges.Length; e++) s.edges[e].color = new Color(1f, 1f, 1f, 0f);
                s.rt.localScale = Vector3.one;
                if (sep) continue;

                var r = rows[ri];
                bool isHuman = ri == hi;
                s.human = isHuman; s.eliminated = r.eliminated;
                s.rank.text = (ri + 1).ToString();
                Color badgeCol = ri == 0 ? TncA7Ui.Yellow : ri == 1 ? new Color(0.78f, 0.8f, 0.88f) : ri == 2 ? new Color(0.85f, 0.55f, 0.28f) : TncA7Ui.Purple;
                s.badge.color = badgeCol;
                s.rank.color = ri <= 2 ? TncA7Ui.DarkText : Color.white;
                s.swatch.color = r.color;
                s.name.text = isHuman ? "YOU" : (r.name ?? r.id ?? "");
                s.name.fontSize = isHuman ? 40 : 34;
                s.name.resizeTextMaxSize = s.name.fontSize;
                s.name.fontStyle = FontStyle.Bold;
                s.cash.text = TncA7Ui.Money(r.cash);
                s.outLabel.gameObject.SetActive(r.eliminated);
                if (isHuman)
                {
                    s.bg.color = new Color(0f, 0.6f, 0.55f, 0.92f);
                    s.rt.localScale = new Vector3(1.04f, 1.06f, 1f);
                }
            }

            if (hi >= 0)
                footer.text = "YOUR PLACE: " + TncA7Ui.Ordinal(hi + 1) + " of " + n + " · " + TncA7Ui.Money(rows[hi].cash);
            else
                footer.text = "";

            board.SetActive(true);
            canvas.enabled = true;
            IsShowing = true;
            ApplyAnim(Time.unscaledTime);
        }

        /// <summary>Close the board without calling onDone.</summary>
        public void Hide()
        {
            IsShowing = false;
            onDone = null;
            if (board != null) board.SetActive(false);
        }

        void ApplyAnim(float now)
        {
            for (int k = 0; k < shown; k++)
            {
                var s = slots[k];
                float a = Mathf.Clamp01((now - startAt - k * stagger) / 0.22f);
                float e = TncA7Ui.EaseOut(a);
                s.cg.alpha = e * (s.eliminated ? 0.5f : 1f);
                var p = s.rt.anchoredPosition;
                s.rt.anchoredPosition = new Vector2(Mathf.Lerp(180f, 0f, e), p.y);
                if (s.human)
                {
                    float pulse = 0.55f + 0.45f * Mathf.Sin(now * 5f);
                    var c = new Color(0.45f, 1f, 0.92f, pulse * e);
                    for (int i = 0; i < s.edges.Length; i++) s.edges[i].color = c;
                }
            }
        }

        static bool AdvancePressed()
        {
            var kb = Keyboard.current;
            if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) return true;
            var gp = Gamepad.current;
            return gp != null && gp.buttonSouth.wasPressedThisFrame;
        }

        void Update()
        {
            if (!IsShowing) return;
            float now = Time.unscaledTime;
            ApplyAnim(now);
            if (done) return;
            if (now - startAt < minSeconds) return;
            if (!advance) { Finish(); return; }
            if (!prompt.gameObject.activeSelf) prompt.gameObject.SetActive(true);
            var c = prompt.color; c.a = 0.6f + 0.4f * Mathf.Sin(now * 4f); prompt.color = c;
            if (AdvancePressed()) Finish();
        }

        void Finish()
        {
            done = true;
            var cb = onDone;
            onDone = null;
            if (cb != null) cb();
        }
    }
}
