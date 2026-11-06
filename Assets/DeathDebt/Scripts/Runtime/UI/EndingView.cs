using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// G4 ending presentation (Docs/UX/G4_UX_Spec.md §7–§10): a full-screen authored still (original placeholder art drawn
    /// with Painter2D), player-advanced text cards from the path's <see cref="EndingSequence"/>, original procedural audio,
    /// then a completion card with credits; its last confirm hands back to <see cref="RunStateMachine.CompleteEnding"/>.
    /// <para>Advance with any confirm on either device: Enter / Space / click (the focused button) or gamepad South/A.
    /// Each card ignores confirms for <see cref="EndingSequence.cardArmSeconds"/>. Not skippable (first-view rule, GDD §3.4).</para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class EndingView : MonoBehaviour
    {
        public RunStateMachine run;
        public InputRouter input;

        VisualElement overlay, textBox;
        StillView still;
        Label speaker, body, hint;
        Button next;
        AudioSource audioSource;
        static AudioClip proceduralScore;
        float pageShownAt;

        public bool IsOpen { get; private set; }
        /// <summary>0-based page: the text cards, then one completion / credits page.</summary>
        public int Page { get; private set; }
        public int PageCount => Cards + 1;
        public bool OnCompletionPage => IsOpen && Page == Cards;
        public string CurrentText => body != null ? body.text : "";
        int Cards => Ending != null ? Ending.cards.Count : 0;
        EndingSequence Ending => run != null && run.path != null ? run.path.ending : null;
        bool Armed => Time.unscaledTime - pageShownAt >= (Ending != null ? Ending.cardArmSeconds : 0.35f);
        /// <summary>Diagnostics/QA: the current page accepts a confirm, and how long it has been shown (unscaled seconds).</summary>
        public bool IsArmed => IsOpen && Armed;
        public float PageAge => Time.unscaledTime - pageShownAt;
        /// <summary>The profile's narrative-seen flag for the finale-won beat (GDD §3.4 "Finale won").</summary>
        public const string SeenFlag = "TNC.VICTORY.001";
        /// <summary>§3.4: not skippable on first view; once this profile has seen it to the end, Escape / East-B skips to the last page.</summary>
        public bool CanSkip { get; private set; }

        void Start()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            overlay = new VisualElement { name = "ending-overlay" };
            overlay.style.position = Position.Absolute;
            overlay.style.left = overlay.style.top = overlay.style.right = overlay.style.bottom = 0;
            overlay.style.backgroundColor = new Color(0.043f, 0.039f, 0.063f);
            still = new StillView { name = "ending-still", pickingMode = PickingMode.Ignore };
            still.style.position = Position.Absolute;
            still.style.left = still.style.top = still.style.right = still.style.bottom = 0;
            overlay.Add(still);

            textBox = new VisualElement { name = "ending-text-box", pickingMode = PickingMode.Ignore };
            textBox.style.position = Position.Absolute;
            textBox.style.left = Length.Percent(8);
            textBox.style.right = Length.Percent(8);
            textBox.style.bottom = Length.Percent(4);
            textBox.style.minHeight = Length.Percent(18);
            textBox.style.paddingLeft = textBox.style.paddingRight = 28;
            textBox.style.paddingTop = textBox.style.paddingBottom = 18;
            textBox.style.backgroundColor = new Color(0.043f, 0.039f, 0.063f, 0.85f);
            textBox.style.borderTopWidth = 2;
            textBox.style.borderTopColor = new Color(0.79f, 0.64f, 0.29f, 0.6f);
            speaker = Text("ending-speaker", 20, FontStyle.Bold);
            body = Text("ending-text", 26, FontStyle.Normal);
            body.style.whiteSpace = WhiteSpace.Normal;
            var footer = new VisualElement { pickingMode = PickingMode.Ignore };
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.justifyContent = Justify.FlexEnd;
            footer.style.alignItems = Align.Center;
            footer.style.marginTop = 12;
            hint = Text("ending-hint", 18, FontStyle.Normal);
            hint.style.marginRight = 16;
            next = new Button(OnNext) { name = "ending-next", text = "CONTINUE" };
            next.AddToClassList("dd-button");
            next.style.fontSize = 20;
            footer.Add(hint);
            footer.Add(next);
            textBox.Add(speaker);
            textBox.Add(body);
            textBox.Add(footer);
            overlay.Add(textBox);
            overlay.style.display = DisplayStyle.None;
            overlay.RegisterCallback<NavigationCancelEvent>(e => { Skip(); e.StopPropagation(); });
            root.Add(overlay);

            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.ignoreListenerPause = true;
            audioSource.spatialBlend = 0f;
            // Synthesizing the 30 s score takes ~0.2 s: do it at scene load, not as a frame hitch when the ending opens (C-15).
            if (Ending == null || Ending.music == null) ProceduralScore();

            if (run != null)
            {
                run.StateChanged += OnRunState;
                OnRunState(run.State);
            }
        }

        void OnDestroy()
        {
            if (run != null) run.StateChanged -= OnRunState;
        }

        void OnRunState(RunState s)
        {
            if (s == RunState.Ending) Open();
            else if (IsOpen) Close();
        }

        void Open()
        {
            IsOpen = true;
            Page = 0;
            var profile = run != null ? run.Profile : null;
            CanSkip = profile != null && profile.HasSeen(SeenFlag);
            overlay.BringToFront();
            overlay.style.display = DisplayStyle.Flex;
            if (input != null) input.SetMode(InputRouter.Mode.Menu);
            var e = Ending;
            var clip = e != null && e.music != null ? e.music : ProceduralScore();
            audioSource.clip = clip;
            audioSource.volume = e != null ? e.musicVolume : 0.5f;
            audioSource.Play();
            ShowPage();
        }

        void Close()
        {
            IsOpen = false;
            overlay.style.display = DisplayStyle.None;
            audioSource.Stop();
            if (next.focusController?.focusedElement == next) next.Blur();
        }

        /// <summary>The confirm action (button, Enter / Space / South, or tests). False while the page is not armed.</summary>
        public bool Advance()
        {
            if (!IsOpen || !Armed) return false;
            if (Page < Cards)
            {
                Page++;
                ShowPage();
                return true;
            }
            try { run.Profile?.MarkNarrativeSeen(SeenFlag); }
            catch (System.Exception e) { Debug.LogWarning($"[EndingView] seen flag not saved: {e.Message}"); }
            return run.CompleteEnding();
        }

        /// <summary>Escape / East-B: jumps to the completion page, only when this profile has seen the ending before.</summary>
        public bool Skip()
        {
            if (!IsOpen || !Armed || !CanSkip || Page >= Cards) return false;
            Page = Cards;
            ShowPage();
            return true;
        }

        void OnNext() => Advance();

        void ShowPage()
        {
            pageShownAt = Time.unscaledTime;
            var e = Ending;
            if (Page < Cards)
            {
                var c = e.cards[Page];
                speaker.text = c.speaker ?? "";
                speaker.style.display = string.IsNullOrEmpty(c.speaker) ? DisplayStyle.None : DisplayStyle.Flex;
                body.text = c.text;
                body.style.unityTextAlign = TextAnchor.UpperLeft;
                still.Cold = c.cold;
                next.text = "CONTINUE";
            }
            else
            {
                speaker.style.display = DisplayStyle.Flex;
                speaker.text = e != null ? e.completionTitle : "YOU ARE FREE";
                body.text = e != null ? $"{e.completionSubtitle}\n\n{e.credits}" : "";
                still.Cold = false;
                next.text = "TO TITLE";
            }
            hint.text = CanSkip && Page < Cards ? "[Enter / Space / Click] or [A] Continue   [Esc] or [B] Skip" : "[Enter / Space / Click] or [A] Continue";
            next.schedule.Execute(() => { if (IsOpen) next.Focus(); });
        }

        static Label Text(string name, int size, FontStyle style)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.unityFontStyleAndWeight = style;
            l.style.color = new Color(0.957f, 0.851f, 0.659f);
            return l;
        }

        // ---------------- procedural score (original; UX spec §10) ----------------

        /// <summary>~30 s: low tense drone and a cold tone, a "door" noise swell, then a warm open C chord, faded out.</summary>
        public static AudioClip ProceduralScore()
        {
            if (proceduralScore != null) return proceduralScore;
            const int rate = 22050;
            const float length = 30f;
            int n = (int)(rate * length);
            var data = new float[n];
            var rng = new System.Random(7);
            float lp = 0f;
            float[] chord = { 130.8f, 196.0f, 329.6f, 523.3f };
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float droneAmp = 0.35f * Mathf.Clamp01(t / 3f) * (t < 12f ? 1f : Mathf.Lerp(0.57f, 0f, Mathf.Clamp01((t - 12f) / 8f)));
                float trem = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * 0.25f * t);
                float drone = droneAmp * trem * 0.5f * (Mathf.Sin(2f * Mathf.PI * 55f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 56.5f * t)
                                                       + 0.7f * Mathf.Sin(2f * Mathf.PI * 82.4f * t));
                float cold = t >= 4f && t < 12f ? 0.08f * Mathf.Clamp01((t - 4f) / 2f) * Mathf.Clamp01((12f - t) / 2f)
                    * Triangle(233f * t + 0.003f * Mathf.Sin(2f * Mathf.PI * 4f * t)) : 0f;
                float door = 0f;
                if (t >= 12f && t < 18f)
                {
                    float cutoff = Mathf.Lerp(400f, 3000f, Mathf.Clamp01((t - 12f) / 4f));
                    float a = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / rate);
                    lp += a * ((float)rng.NextDouble() * 2f - 1f - lp);
                    door = lp * 0.18f * Mathf.Clamp01((t - 12f) / 2f) * Mathf.Clamp01((18f - t) / 2f) * 2.5f;
                }
                float warm = 0f;
                for (int k = 0; k < chord.Length; k++)
                {
                    float start = 14f + 0.6f * k;
                    if (t < start) continue;
                    float env = Mathf.Clamp01((t - start) / 3f) * (t > 24f ? Mathf.Clamp01((30f - t) / 6f) : 1f);
                    warm += env * (Mathf.Sin(2f * Mathf.PI * chord[k] * t) + 0.15f * Mathf.Sin(4f * Mathf.PI * chord[k] * t));
                }
                warm *= 0.3f / chord.Length * 1.6f;
                float master = t > 24f ? Mathf.Clamp01((30f - t) / 6f) : 1f;
                data[i] = Mathf.Clamp((drone + cold + door + warm) * master, -1f, 1f);
            }
            proceduralScore = AudioClip.Create("EndingScore_Procedural", n, 1, rate, false);
            proceduralScore.SetData(data, 0);
            return proceduralScore;
        }

        static float Triangle(float phase)
        {
            float f = phase - Mathf.Floor(phase);
            return 4f * Mathf.Abs(f - 0.5f) - 1f;
        }

        // ---------------- the still (UX spec §9: 8 shape groups, 16:9 percentages) ----------------

        sealed class StillView : VisualElement
        {
            static readonly Color NightStone = Hex(0x0B0A10), Shadow = Hex(0x2A2630), Highlight = Hex(0x4B4452),
                Gold = Hex(0xC9A24A), Dawn = Hex(0xF4D9A8), Curtain = Hex(0x8A2B3A);

            bool cold;
            public bool Cold { get => cold; set { cold = value; MarkDirtyRepaint(); } }

            public StillView() { generateVisualContent += Draw; }

            void Draw(MeshGenerationContext mgc)
            {
                var p = mgc.painter2D;
                var r = contentRect;
                if (r.width < 1f || r.height < 1f) return;
                // Fit a 16:9 frame (letterboxed) so the composition keeps its proportions.
                float w = Mathf.Min(r.width, r.height * 16f / 9f), h = w * 9f / 16f;
                var o = new Vector2(r.x + (r.width - w) * 0.5f, r.y + (r.height - h) * 0.5f);
                Vector2 P(float x, float y) => o + new Vector2(x * w / 100f, y * h / 100f);

                // 1 back wall, darkening toward the top
                Rect(p, P(0, 0), P(100, 100), Shadow);
                for (int i = 0; i < 6; i++) Rect(p, P(0, i * 5f), P(100, i * 5f + 5f), Color.Lerp(NightStone, Shadow, i / 6f));
                // 2 stone courses
                foreach (float y in new[] { 10f, 28f, 46f, 64f, 82f }) Rect(p, P(0, y), P(100, y + 0.6f), A(Highlight, 0.15f));
                for (int i = 0; i < 12; i++) { float x = 4f + i * 8.3f + (i % 2) * 4f; Rect(p, P(x, 28.6f), P(x + 0.3f, 46f), A(Highlight, 0.1f)); }
                // 3 curtains
                Poly(p, A(Curtain, 0.55f), P(0, 0), P(18, 0), P(12, 100), P(0, 100));
                Poly(p, A(Curtain, 0.55f), P(100, 0), P(82, 0), P(88, 100), P(100, 100));
                Poly(p, A(NightStone, 0.35f), P(0, 0), P(5, 0), P(3, 100), P(0, 100));
                Poly(p, A(NightStone, 0.35f), P(100, 0), P(95, 0), P(97, 100), P(100, 100));
                // 4 marquee (dimmed; one bulb still lit)
                Rect(p, P(30, 6), P(70, 13), NightStone);
                Frame(p, P(30, 6), P(70, 13), A(Gold, 0.35f), w * 0.004f);
                for (int i = 0; i < 9; i++) Circle(p, P(33f + i * 4.25f, 9.5f), w * 0.004f, A(Gold, i == 6 ? 0.7f : 0.25f));
                // 5 luxury box with faceless Investors
                Rect(p, P(38, 16), P(62, 23), NightStone);
                Rect(p, P(38.5f, 19.2f), P(61.5f, 19.8f), A(Dawn, cold ? 0.5f : 0.2f));
                for (int i = 0; i < 3; i++)
                {
                    float x = 43f + i * 7f;
                    Circle(p, P(x, 18.6f), w * 0.008f, Shadow);
                    Rect(p, P(x - 1.6f, 19.9f), P(x + 1.6f, 23f), Shadow);
                }
                // 6 exit door of dawn light, with its beam
                float door = cold ? 0.6f : 1f;
                Poly(p, A(Dawn, 0.35f * door), P(40, 90), P(60, 90), P(85, 100), P(15, 100));
                for (int i = 0; i < 6; i++)
                {
                    float inset = i * 1.1f;
                    var c = A(Color.Lerp(Gold, Dawn, i / 5f), door);
                    Arch(p, P(43f + inset, 34f + inset * 1.6f), P(57f - inset, 90f), c);
                }
                // 7 floor and light spill
                Poly(p, NightStone, P(0, 90), P(100, 90), P(100, 100), P(0, 100));
                Ellipse(p, P(50, 93), w * 0.12f, h * 0.025f, A(Dawn, 0.3f * door));
                Poly(p, A(Dawn, 0.2f * door), P(43, 90), P(57, 90), P(70, 100), P(30, 100));
                // 8 the contestant, tiny against the door, the ledger under one arm
                Circle(p, P(48f, 71.5f), h * 0.018f, NightStone);
                Rect(p, P(46.9f, 73.6f), P(49.1f, 82.5f), NightStone);
                Rect(p, P(47.0f, 82.5f), P(47.8f, 87.5f), NightStone);
                Rect(p, P(48.2f, 82.5f), P(49.0f, 87.5f), NightStone);
                Rect(p, P(49.0f, 76.5f), P(50.6f, 79.5f), NightStone);
            }

            static void Rect(Painter2D p, Vector2 a, Vector2 b, Color c) => Poly(p, c, a, new Vector2(b.x, a.y), b, new Vector2(a.x, b.y));

            static void Frame(Painter2D p, Vector2 a, Vector2 b, Color c, float width)
            {
                p.strokeColor = c;
                p.lineWidth = width;
                p.BeginPath();
                p.MoveTo(a); p.LineTo(new Vector2(b.x, a.y)); p.LineTo(b); p.LineTo(new Vector2(a.x, b.y)); p.ClosePath();
                p.Stroke();
            }

            static void Poly(Painter2D p, Color c, params Vector2[] pts)
            {
                p.fillColor = c;
                p.BeginPath();
                p.MoveTo(pts[0]);
                for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
                p.ClosePath();
                p.Fill();
            }

            static void Circle(Painter2D p, Vector2 center, float radius, Color c) => Ellipse(p, center, radius, radius, c);

            static void Ellipse(Painter2D p, Vector2 center, float rx, float ry, Color c)
            {
                const int segments = 28;
                var pts = new Vector2[segments];
                for (int i = 0; i < segments; i++)
                {
                    float a = i * Mathf.PI * 2f / segments;
                    pts[i] = center + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
                }
                Poly(p, c, pts);
            }

            /// <summary>A door shape: a rectangle with a half-ellipse top. <paramref name="topLeft"/> is the top of the arch.</summary>
            static void Arch(Painter2D p, Vector2 topLeft, Vector2 bottomRight, Color c)
            {
                float cx = (topLeft.x + bottomRight.x) * 0.5f, rx = (bottomRight.x - topLeft.x) * 0.5f, ry = rx * 0.9f;
                float spring = topLeft.y + ry;
                const int segments = 20;
                var pts = new Vector2[segments + 3];
                pts[0] = new Vector2(topLeft.x, bottomRight.y);
                for (int i = 0; i <= segments; i++)
                {
                    float a = Mathf.PI - i * Mathf.PI / segments;
                    pts[i + 1] = new Vector2(cx + Mathf.Cos(a) * rx, spring - Mathf.Sin(a) * ry);
                }
                pts[segments + 2] = bottomRight;
                Poly(p, c, pts);
            }

            static Color A(Color c, float a) { c.a *= a; return c; }
            static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        }
    }
}
