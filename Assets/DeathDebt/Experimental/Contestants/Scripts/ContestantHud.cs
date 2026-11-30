using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-001 NPC-R05: the minimum contestant HUD, a small overlay next to the production HUD (which is not modified):
    /// living contestants / attempt population, a bounded elimination feed, the shared carried cash split estimate, announcements
    /// (auto reset, queued reset) and, on a victory, the payout breakdown. Built at runtime (uGUI legacy Text), no assets.
    /// </summary>
    public class ContestantHud : MonoBehaviour
    {
        public ContestantDirector director;
        [Tooltip("Top-left of the contestant panel, in reference pixels (1920x1080) from the top-centre.")]
        public Vector2 panelOffset = new Vector2(0f, -8f);

        Canvas canvas;
        Text countText, potText, feedText, bannerText, payoutText, levelText, cardText;
        GameObject payoutPanel, mainPanel, cardPanel;
        Image cardImage;
        readonly StringBuilder sb = new StringBuilder(512);
        readonly System.Collections.Generic.List<ContestantDirector.FeedEntry> visibleFeed = new System.Collections.Generic.List<ContestantDirector.FeedEntry>();

        public string CountLine => countText != null ? countText.text : "";
        public string FeedLines => feedText != null ? feedText.text : "";
        public string PayoutLines => payoutText != null && payoutPanel.activeSelf ? payoutText.text : "";
        public string BannerLine => bannerText != null && bannerText.gameObject.activeSelf ? bannerText.text : "";
        public bool PayoutVisible => payoutPanel != null && payoutPanel.activeSelf;
        public string LevelLine => levelText != null ? levelText.text : "";
        public bool TransitionCardVisible => cardPanel != null && cardPanel.activeSelf;

        void Start() => Build();

        void Build()
        {
            var go = new GameObject("NPC001_ContestantHUD", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            mainPanel = Panel(go.transform, "Contestants", new Vector2(0.5f, 1f), panelOffset, new Vector2(460f, 74f), new Color(0f, 0f, 0f, 0.45f));
            countText = Label(mainPanel.transform, "Count", 30, TextAnchor.UpperCenter, new Vector2(0f, -4f), new Vector2(460f, 40f), FontStyle.Bold);
            potText = Label(mainPanel.transform, "Pot", 18, TextAnchor.UpperCenter, new Vector2(0f, -42f), new Vector2(460f, 28f), FontStyle.Normal);

            // TNC-NPC-003: level / module / time / objective strip under the contestant count.
            var levelPanel = Panel(go.transform, "Level", new Vector2(0.5f, 1f), panelOffset + new Vector2(0f, -78f), new Vector2(980f, 34f), new Color(0.15f, 0f, 0.25f, 0.55f));
            levelText = Label(levelPanel.transform, "LevelText", 20, TextAnchor.MiddleCenter, new Vector2(0f, -3f), new Vector2(980f, 30f), FontStyle.Bold);
            levelText.color = new Color(1f, 0.92f, 0.45f);

            var feedGo = new GameObject("Feed", typeof(RectTransform));
            feedGo.transform.SetParent(go.transform, false);
            var fr = (RectTransform)feedGo.transform;
            fr.anchorMin = fr.anchorMax = fr.pivot = new Vector2(0.5f, 1f);
            fr.anchoredPosition = panelOffset + new Vector2(0f, -118f);
            fr.sizeDelta = new Vector2(640f, 140f);
            feedText = Label(feedGo.transform, "FeedText", 19, TextAnchor.UpperCenter, Vector2.zero, new Vector2(640f, 140f), FontStyle.Normal);
            feedText.color = new Color(1f, 0.82f, 0.6f);
            var outline = feedText.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.8f);

            var bannerGo = Panel(go.transform, "Banner", new Vector2(0.5f, 0.72f), Vector2.zero, new Vector2(1100f, 48f), new Color(0.1f, 0.05f, 0f, 0.7f));
            bannerText = Label(bannerGo.transform, "BannerText", 22, TextAnchor.MiddleCenter, Vector2.zero, new Vector2(1100f, 48f), FontStyle.Bold);
            bannerText.color = new Color(1f, 0.9f, 0.5f);
            bannerGo.SetActive(false);

            payoutPanel = Panel(go.transform, "Payout", new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(520f, 330f), new Color(0f, 0f, 0f, 0.7f));
            ((RectTransform)payoutPanel.transform).pivot = new Vector2(1f, 0.5f);
            payoutText = Label(payoutPanel.transform, "PayoutText", 20, TextAnchor.UpperLeft, new Vector2(0f, -12f), new Vector2(480f, 310f), FontStyle.Normal);
            payoutPanel.SetActive(false);

            // TNC-NPC-003: level transition card (fades the screen, big title) while the contestants are moved.
            cardPanel = new GameObject("TransitionCard", typeof(RectTransform), typeof(Image));
            cardPanel.transform.SetParent(go.transform, false);
            var cr = (RectTransform)cardPanel.transform;
            cr.anchorMin = Vector2.zero; cr.anchorMax = Vector2.one; cr.offsetMin = cr.offsetMax = Vector2.zero;
            cardImage = cardPanel.GetComponent<Image>();
            cardImage.raycastTarget = false;
            cardText = Label(cardPanel.transform, "CardText", 46, TextAnchor.MiddleCenter, Vector2.zero, new Vector2(1500f, 300f), FontStyle.Bold);
            var ct = (RectTransform)cardText.transform;
            ct.anchorMin = ct.anchorMax = ct.pivot = new Vector2(0.5f, 0.5f);
            cardText.color = new Color(1f, 0.85f, 0.2f);
            var co = cardText.gameObject.AddComponent<Outline>();
            co.effectColor = new Color(0.35f, 0f, 0.45f, 1f);
            co.effectDistance = new Vector2(3f, -3f);
            cardPanel.SetActive(false);
        }

        static GameObject Panel(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y >= 1f ? 1f : 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return go;
        }

        static Text Label(Transform parent, string name, int size, TextAnchor anchor, Vector2 pos, Vector2 box, FontStyle style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = box;
            var t = go.GetComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = anchor;
            t.color = Color.white;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        void LateUpdate()
        {
            if (director == null || canvas == null) return;
            var cfg = director.config;
            // TNC-FINAL-001 A04: the contestant HUD (feed, centre banner, transition card, payout) is gameplay presentation: not on the
            // title, in the standings / shop, or on the defeat / results screens (it re-enabled itself every frame over them before).
            var ctx = TncPlayerContext.Current;
            bool ctxOk = ctx != PlayerContext.Menu && ctx != PlayerContext.Shop && ctx != PlayerContext.Defeat && ctx != PlayerContext.Results;
            bool show = director.IsReady && cfg != null && cfg.showContestantHud && ctxOk;
            canvas.enabled = show;
            if (!show) return;
            var run = director.run;

            countText.text = $"CONTESTANTS  {director.LivingContestants} / {director.AttemptPopulation}";
            string line = director.LevelLine;
            levelText.text = line;
            // TNC-NPC-007 (QA P07 F01): the game-show HUD owns the timer/count — its duplicates stay hidden every frame
            bool gsHud = TncGameShowHud.Active;
            if (mainPanel.activeSelf == gsHud) mainPanel.SetActive(!gsHud);
            levelText.transform.parent.gameObject.SetActive(line.Length > 0 && !gsHud);
            float now = Time.unscaledTime;
            bool card = now < director.TransitionCardUntil && director.TransitionCard.Length > 0;
            if (cardPanel.activeSelf != card) cardPanel.SetActive(card);
            if (card)
            {
                float dur = Mathf.Max(0.1f, director.TransitionCardUntil - director.TransitionCardStart);
                float t = (now - director.TransitionCardStart) / dur;
                float a = t < 0.3f ? t / 0.3f : t > 0.8f ? (1f - t) / 0.2f : 1f;   // fade in, hold black while moving, fade out
                cardImage.color = new Color(0.12f, 0.02f, 0.2f, Mathf.Clamp01(a) * 0.96f);
                // A04: in the A7 show the next race's briefing is on screen during the intro; the card keeps its dark cover but not its
                // "RACE n COMPLETE …" text, which used to sit on top of the briefing (before-evidence f_00443).
                cardText.text = TncA7Show.Active && run.State == RunState.Intro ? "" : director.TransitionCard;
                cardText.color = new Color(1f, 0.85f, 0.2f, Mathf.Clamp01(a * 1.4f));
            }
            var s = run.Session;
            if (s != null && !s.IsTerminal && (run.State == RunState.Intro || run.State == RunState.Wave || run.State == RunState.Resolve || run.State == RunState.Intermission))
            {
                long pot = s.CarriedCash;
                int alive = Mathf.Max(1, director.LivingContestants);
                potText.text = $"Shared pot ${pot:N0}  ·  split {alive} way{(alive == 1 ? "" : "s")} ≈ ${pot / alive:N0} each";
            }
            else potText.text = run.State == RunState.Ready ? $"{director.ConfiguredPopulation} NPC contestants this session  ·  F8 full reset  ·  F9 population" : "";

            // Elimination feed: newest last, at most maxFeedLines; anything beyond merges into one line.
            // TNC-FINAL-001 A04: only lines relevant to what the HUMAN is doing now (a digging human sees no race warnings).
            visibleFeed.Clear();
            foreach (var f in director.Feed) if (ContestantDirector.FeedLineVisible(f)) visibleFeed.Add(f);
            var feed = visibleFeed;
            int max = Mathf.Max(1, cfg.maxFeedLines);
            sb.Clear();
            if (feed.Count > max)
            {
                sb.Append($"+{feed.Count - (max - 1)} more eliminated\n");
                for (int i = feed.Count - (max - 1); i < feed.Count; i++) sb.Append(feed[i].text).Append('\n');
            }
            else foreach (var f in feed) sb.Append(f.text).Append('\n');
            feedText.text = sb.ToString();

            var bannerPanel = bannerText.transform.parent.gameObject;
            bool banner = Time.unscaledTime < director.BannerUntil && !string.IsNullOrEmpty(director.Banner) && director.BannerRelevant // A04
                          && !(TncA7Show.Active && director.run != null && director.run.State == RunState.Intro); // TNC-A7: the stage card + lower third carry the intro (no duplicate centre banner)
            if (bannerPanel.activeSelf != banner) bannerPanel.SetActive(banner);
            if (banner) bannerText.text = director.Banner;

            var v = director.LastVictory;
            bool payout = v != null && s != null && v.runId == s.RunId && (run.State == RunState.Victory || run.State == RunState.Resolve)
                          && !run.InFinale && ctx != PlayerContext.Results; // A04: never over the Final Gauntlet or its results
            if (payoutPanel.activeSelf != payout) payoutPanel.SetActive(payout);
            if (payout)
            {
                sb.Clear();
                sb.Append("<b>SURVIVOR PAYOUT</b>\n");
                sb.Append($"Distributable carried cash   ${v.pot:N0}\n");
                sb.Append($"Surviving contestants          {v.survivors}\n");
                sb.Append($"Gross share per survivor      ${v.sharePerSurvivor:N0}\n");
                sb.Append($"Kept by the house (rounding)  ${v.houseRemainder:N0}\n\n");
                sb.Append($"<b>You</b>: +${v.humanBanked:N0} to wallet (${v.walletBefore:N0} → ${v.walletAfter:N0})\n");
                sb.Append($"Debt ${v.debtAtRunStart:N0} → ${v.debtAfter:N0}  (5% rule took ${v.debtDeductionsThisRun:N0} from payouts this run)\n");
                sb.Append($"NPC shares credited: {v.npcSurvivors.Length} × ${v.sharePerSurvivor:N0}");
                payoutText.supportRichText = true;
                payoutText.text = sb.ToString();
            }
        }
    }
}
