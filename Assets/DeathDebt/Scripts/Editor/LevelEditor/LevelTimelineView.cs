using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Bottom panel of the Level Editor (Gate G3): one lane per spawner of the previewed wave (planned ticks, warning
    /// windows, flights, delays, expiries), a Random lane, the scrub slider and play/pause of the preview clock only.
    /// The clock runs a scheduled tick only while playing; otherwise everything repaints on change events.
    /// </summary>
    public class LevelTimelineView : VisualElement
    {
        const float LabelWidth = 150f, LaneHeight = 16f, RulerHeight = 14f;

        static readonly Color Planned = new Color(1f, 1f, 1f, 0.55f);
        static readonly Color Warning = new Color(0.95f, 0.78f, 0.25f, 0.9f);
        static readonly Color Flight = new Color(0.35f, 0.65f, 1f, 0.9f);
        static readonly Color Delay = new Color(1f, 0.55f, 0.15f, 0.9f);
        static readonly Color Expired = new Color(0.95f, 0.3f, 0.3f, 1f);
        static readonly Color Cursor = new Color(1f, 0.25f, 0.25f, 1f);

        public event Action<float> TimeChanged;
        public event Action DummyChanged;
        public event Action<NodeRef> SpawnerClicked;
        public event Action<bool> CameraRequested;

        readonly Label waveLabel, badge, timeLabel, info;
        readonly Slider slider;
        readonly Button play;
        readonly EnumField dummyMode;
        readonly Vector2Field dummyPos;
        readonly FloatField dummyOmega;
        readonly IMGUIContainer lanes;
        IVisualElementScheduledItem clock;
        double lastTick;

        PreviewResult result;
        int waveIndex;
        NodeRef selected;
        DummyPlayer dummy;
        readonly List<(string label, NodeRef node, LevelSpawner spawner)> rows = new List<(string, NodeRef, LevelSpawner)>();

        public float Now { get; private set; }
        public bool Playing => clock != null;

        public LevelTimelineView()
        {
            AddToClassList("dd-timeline");

            var bar = new VisualElement();
            bar.AddToClassList("dd-timeline-bar");
            waveLabel = new Label();
            waveLabel.AddToClassList("dd-timeline-wave");
            bar.Add(waveLabel);
            badge = new Label();
            badge.AddToClassList("dd-badge");
            bar.Add(badge);
            play = new Button(TogglePlay) { text = "▶" };
            bar.Add(play);
            slider = new Slider(0f, 1f) { showInputField = false };
            slider.style.flexGrow = 1;
            slider.RegisterValueChangedCallback(e => SetTime(e.newValue, notify: true));
            bar.Add(slider);
            timeLabel = new Label();
            timeLabel.style.minWidth = 64;
            bar.Add(timeLabel);
            bar.Add(new Button(() => CameraRequested?.Invoke(true)) { text = "Top-down" });
            bar.Add(new Button(() => CameraRequested?.Invoke(false)) { text = "Perspective" });
            Add(bar);

            var dbar = new VisualElement();
            dbar.AddToClassList("dd-timeline-bar");
            dummyMode = new EnumField("Dummy player", DummyMode.Stationary);
            dummyMode.RegisterValueChangedCallback(e => { if (dummy != null) { dummy.mode = (DummyMode)e.newValue; DummyChanged?.Invoke(); } });
            dbar.Add(dummyMode);
            dummyPos = new Vector2Field("x, z");
            dummyPos.RegisterValueChangedCallback(e => { if (dummy != null) { dummy.position = e.newValue; DummyChanged?.Invoke(); } });
            dbar.Add(dummyPos);
            dummyOmega = new FloatField("ω °/s");
            dummyOmega.RegisterValueChangedCallback(e => { if (dummy != null) { dummy.degreesPerSecond = e.newValue; DummyChanged?.Invoke(); } });
            dbar.Add(dummyOmega);
            info = new Label();
            info.AddToClassList("dd-timeline-info");
            dbar.Add(info);
            Add(dbar);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("dd-lanes");
            lanes = new IMGUIContainer(DrawLanes);
            scroll.Add(lanes);
            Add(scroll);

            RegisterCallback<DetachFromPanelEvent>(_ => StopClock());
        }

        /// <summary>Called by the window after any draft, selection or dummy change.</summary>
        public void Show(DeathDebtLevelDefinition level, int waveIndex, NodeRef selected, PreviewResult result, DummyPlayer dummy, float time)
        {
            this.result = result;
            this.waveIndex = waveIndex;
            this.selected = selected;
            this.dummy = dummy;
            BuildRows(level);

            var w = result?.wave;
            waveLabel.text = w == null ? "No wave" : $"Wave {waveIndex + 1} · {w.label} · {w.mode}";
            float end = w != null ? Mathf.Max(0.01f, w.activeSeconds) : 1f;
            slider.highValue = end;

            string mode = Badge(result, out bool exact);
            badge.text = mode;
            badge.EnableInClassList("dd-badge-exact", exact);
            badge.EnableInClassList("dd-badge-indicative", !exact);

            dummyMode.SetValueWithoutNotify(dummy.mode);
            dummyPos.SetValueWithoutNotify(dummy.position);
            dummyOmega.SetValueWithoutNotify(dummy.degreesPerSecond);
            dummyOmega.SetEnabled(dummy.mode == DummyMode.CircleStrafe);

            info.text = result == null ? "" :
                w != null && w.mode == WaveMode.Random ? "Random wave · no placed spawners to preview · select the wave and use Convert to Authored to place them" :
                $"{result.emissions.Count} authored · peak live {result.peakLive}/{w?.maxActive} · sim {result.computeMilliseconds:0.#} ms";
            lanes.style.height = RulerHeight + LaneHeight * Mathf.Max(1, rows.Count) + 4f;
            SetTime(Mathf.Clamp(time, 0f, end), notify: false);
        }

        /// <summary>Badge text: path basis + timing basis (plan §6).</summary>
        public static string Badge(PreviewResult r, out bool exact)
        {
            exact = false;
            if (r?.wave == null) return "";
            if (r.wave.mode == WaveMode.Random) return "INDICATIVE · positions vary per seed/player";
            exact = r.TimingExact;
            if (exact) return "EXACT · paths and timing";
            string path = r.AllPathsExact ? "paths EXACT" : "paths INDICATIVE (dummy)";
            string timing = r.wave.mode == WaveMode.Mixed ? "timing INDICATIVE (random share the cap)" : "timing INDICATIVE (delays/holds depend on the player)";
            return $"{path} · {timing}";
        }

        public void SetTime(float t, bool notify)
        {
            Now = t;
            slider.SetValueWithoutNotify(t);
            timeLabel.text = $"t {t:0.00} s";
            lanes.MarkDirtyRepaint();
            if (notify) TimeChanged?.Invoke(t);
        }

        void TogglePlay()
        {
            if (Playing) { StopClock(); return; }
            if (result?.wave == null) return;
            if (Now >= slider.highValue - 1e-3f) SetTime(0f, notify: true);
            lastTick = EditorApplication.timeSinceStartup;
            clock = schedule.Execute(TickClock).Every(33);
            play.text = "❚❚";
        }

        void TickClock()
        {
            double now = EditorApplication.timeSinceStartup;
            float t = Now + (float)(now - lastTick);
            lastTick = now;
            if (t >= slider.highValue) { t = slider.highValue; StopClock(); }
            SetTime(t, notify: true);
        }

        public void StopClock()
        {
            clock?.Pause();
            clock = null;
            play.text = "▶";
        }

        void BuildRows(DeathDebtLevelDefinition level)
        {
            rows.Clear();
            var w = result?.wave;
            if (w == null) return;
            if (w.mode != WaveMode.Authored) rows.Add(("Random (timing only)", NodeRef.Level, null));
            if (w.mode == WaveMode.Random) return;
            for (int gi = 0; gi < w.groups.Count; gi++)
            {
                var g = w.groups[gi];
                if (g == null) continue;
                for (int si = 0; si < g.spawners.Count; si++)
                {
                    var s = g.spawners[si];
                    if (s == null) continue;
                    string name = $"{g.name} / {si + 1} {(s.hazard != null ? s.hazard.displayName : "?")}";
                    if (!g.enabled || !s.enabled) name += " (off)";
                    rows.Add((name, new NodeRef(NodeKind.Spawner, waveIndex, gi, si), s));
                }
            }
        }

        void DrawLanes()
        {
            var full = lanes.contentRect;
            var w = result?.wave;
            if (w == null || full.width < LabelWidth + 20f) return;
            float x0 = LabelWidth, x1 = full.width - 6f;
            float span = Mathf.Max(0.01f, w.activeSeconds);
            float X(float t) => x0 + Mathf.Clamp01(t / span) * (x1 - x0);

            // Ruler
            EditorGUI.DrawRect(new Rect(x0, 0, x1 - x0, RulerHeight), new Color(0, 0, 0, 0.25f));
            float tickStep = span > 60f ? 10f : span > 20f ? 5f : 1f;
            var small = EditorStyles.miniLabel;
            for (float t = 0; t <= span + 1e-3f; t += tickStep)
            {
                EditorGUI.DrawRect(new Rect(X(t), RulerHeight - 4, 1, 4), Planned);
                GUI.Label(new Rect(X(t) + 2, -2, 40, RulerHeight), $"{t:0}", small);
            }

            var e = Event.current;
            for (int i = 0; i < rows.Count; i++)
            {
                var (label, node, spawner) = rows[i];
                float y = RulerHeight + i * LaneHeight;
                bool sel = spawner != null && node.kind == selected.kind && node.Key == selected.Key;
                EditorGUI.DrawRect(new Rect(0, y, full.width, LaneHeight - 1), sel ? new Color(0.25f, 0.45f, 0.8f, 0.35f) : new Color(0, 0, 0, i % 2 == 0 ? 0.12f : 0.05f));
                var labelRect = new Rect(2, y, LabelWidth - 4, LaneHeight);
                GUI.Label(labelRect, label, small);
                if (spawner != null && e.type == EventType.MouseDown && labelRect.Contains(e.mousePosition))
                {
                    SpawnerClicked?.Invoke(node);
                    e.Use();
                }

                float my = y + 3, mh = LaneHeight - 7;
                if (spawner == null)
                {
                    foreach (float t in result.randomTicks) EditorGUI.DrawRect(new Rect(X(t), y + 2, 1, LaneHeight - 5), Planned);
                    continue;
                }
                foreach (var pe in result.emissions)
                {
                    if (pe.record.spawner != spawner) continue;
                    var r = pe.record;
                    EditorGUI.DrawRect(new Rect(X(r.plannedTime), y + 1, 1, LaneHeight - 3), Planned);
                    if (r.warningTime.HasValue)
                    {
                        if (r.warningTime.Value - r.plannedTime > 0.03f) // ignore sim-step quantization
                            EditorGUI.DrawRect(new Rect(X(r.plannedTime), y + LaneHeight * 0.5f - 1, X(r.warningTime.Value) - X(r.plannedTime), 2), Delay);
                        float we = pe.warningEnd ?? span;
                        EditorGUI.DrawRect(new Rect(X(r.warningTime.Value), my, Mathf.Max(1, X(we) - X(r.warningTime.Value)), mh), Warning);
                    }
                    if (r.activationTime.HasValue)
                    {
                        float fe = pe.endTime ?? span;
                        var rect = new Rect(X(r.activationTime.Value), my, Mathf.Max(1, X(fe) - X(r.activationTime.Value)), mh);
                        if (pe.exactPath) EditorGUI.DrawRect(rect, Flight);
                        else DrawOutline(rect, Flight);
                    }
                    if (r.status == EmissionStatus.ExpiredBlocked || r.status == EmissionStatus.ExpiredWaveEnd)
                    {
                        float tx = r.status == EmissionStatus.ExpiredWaveEnd ? Mathf.Min(r.plannedTime, span) : (pe.warningEnd ?? r.deadline);
                        EditorGUI.DrawRect(new Rect(X(tx) - 2, y + 2, 4, LaneHeight - 5), Expired);
                    }
                }
            }

            // Scrub cursor + click/drag to scrub.
            EditorGUI.DrawRect(new Rect(X(Now) - 1, 0, 2, full.height), Cursor);
            var area = new Rect(x0, 0, x1 - x0, full.height);
            if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && e.button == 0 && area.Contains(e.mousePosition))
            {
                StopClock();
                SetTime(Mathf.Clamp01((e.mousePosition.x - x0) / (x1 - x0)) * span, notify: true);
                e.Use();
            }
        }

        static void DrawOutline(Rect r, Color c)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), c);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), c);
            EditorGUI.DrawRect(new Rect(r.x, r.y, 1, r.height), c);
            EditorGUI.DrawRect(new Rect(r.xMax - 1, r.y, 1, r.height), c);
        }
    }
}
