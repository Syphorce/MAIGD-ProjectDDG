using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// Pure state behind <see cref="CannonCuePresenter"/> (TNC-INTEG-003 F03): which cannon families currently have a live
    /// shot and in which phase. Driven ONLY by <see cref="CannonCue"/> events: it has no clock, so pause (timeScale 0)
    /// cannot advance it, and nothing expires on its own. One chip per family (Linear, Half-Moon, Cone).
    /// Labels are a NEUTRAL BASELINE (TEMP, not HCD-approved creative).
    /// </summary>
    public sealed class CannonCueBoard
    {
        public struct Chip
        {
            public HazardSteering Family;
            public HazardKind Kind;
            public CannonCuePhase Phase;
            /// <summary>Live shots of this family.</summary>
            public int Count;
            public string Text;
            /// <summary>The fired hazard's plate color (the existing warning plate's color), or a neutral fallback.</summary>
            public Color Color;
        }

        struct Entry
        {
            public HazardSteering family;
            public HazardKind kind;
            public CannonCuePhase phase;
            public Color color;
        }

        /// <summary>Families in fixed display order.</summary>
        public static readonly HazardSteering[] Families = { HazardSteering.Linear, HazardSteering.TargetSnapshot, HazardSteering.BoundedHoming };

        static readonly Color Neutral = new Color(0.85f, 0.85f, 0.85f);
        readonly Dictionary<int, Entry> live = new Dictionary<int, Entry>();

        /// <summary>Increments on every visible change (the view refreshes only then).</summary>
        public int Version { get; private set; }
        public int LiveShots => live.Count;
        public bool IsEmpty => live.Count == 0;

        /// <summary>TEMP neutral family names, derived from the steering (never from asset names).</summary>
        public static string FamilyLabel(HazardSteering family) =>
            family == HazardSteering.Linear ? "LINEAR" : family == HazardSteering.TargetSnapshot ? "HALF-MOON" : "CONE";

        /// <summary>TEMP neutral phase words.</summary>
        public static string PhaseWord(CannonCuePhase phase)
        {
            switch (phase)
            {
                case CannonCuePhase.Warn: return "WARNING";
                case CannonCuePhase.Fire: return "FIRING";
                case CannonCuePhase.Lock: return "LOCKED";
                case CannonCuePhase.Homing: return "HOMING";
                default: return "";
            }
        }

        public static string ChipText(HazardSteering family, CannonCuePhase phase, int count) =>
            FamilyLabel(family) + " — " + PhaseWord(phase) + (count > 1 ? $"  ×{count}" : "");

        public void Apply(in CannonCue cue)
        {
            if (cue.Phase == CannonCuePhase.End)
            {
                if (live.Remove(cue.ShotId)) Version++;
                return;
            }
            var color = cue.Definition != null ? cue.Definition.color : Neutral;
            color.a = 1f;
            if (live.TryGetValue(cue.ShotId, out var e))
            {
                // Lock/Homing refine Fire; nothing moves a shot back to Warn.
                if (cue.Phase == CannonCuePhase.Warn || e.phase == cue.Phase) return;
                if (e.phase == CannonCuePhase.Lock || e.phase == CannonCuePhase.Homing) { if (cue.Phase == CannonCuePhase.Fire) return; }
                e.phase = cue.Phase;
                live[cue.ShotId] = e;
            }
            else live[cue.ShotId] = new Entry { family = cue.Family, kind = cue.Kind, phase = cue.Phase, color = color };
            Version++;
        }

        /// <summary>Restart / ClearAll / disable: forget every shot.</summary>
        public void Clear()
        {
            if (live.Count == 0) return;
            live.Clear();
            Version++;
        }

        /// <summary>
        /// The chip for a family, if it has a live shot. A pending warning takes precedence over a shot in flight
        /// (it is the next thing to react to); otherwise Locked / Homing / Firing.
        /// </summary>
        public bool TryGetChip(HazardSteering family, out Chip chip)
        {
            chip = default;
            int count = 0, best = -1;
            Entry shown = default;
            foreach (var e in live.Values)
            {
                if (e.family != family) continue;
                count++;
                int rank = Rank(e.phase);
                if (rank > best) { best = rank; shown = e; }
            }
            if (count == 0) return false;
            chip = new Chip { Family = family, Kind = shown.kind, Phase = shown.phase, Count = count, Color = shown.color,
                              Text = ChipText(family, shown.phase, count) };
            return true;
        }

        static int Rank(CannonCuePhase p) =>
            p == CannonCuePhase.Warn ? 3 : p == CannonCuePhase.Lock || p == CannonCuePhase.Homing ? 2 : p == CannonCuePhase.Fire ? 1 : 0;
    }

    /// <summary>
    /// Neutral per-family cannon cue chips (TNC-INTEG-003 F03; TEMP baseline, not HCD-approved creative). A small column
    /// near the right screen edge shows e.g. "LINEAR — FIRING", "HALF-MOON — LOCKED", "CONE — HOMING" with the family's
    /// existing silhouette glyph (outlined while warning, filled once fired) in the hazard's plate color. It complements,
    /// and does not replace, the existing 3D warning plates, aim lines and off-screen arrows; no radar, no audio (works muted).
    /// Driven only by <see cref="HazardSpawner.CannonCueRaised"/>; cleared on restart, disable and every End
    /// (ClearAll releases warnings and finishes projectiles, which raise End). Attaches a layer to the existing HUD UIDocument.
    /// </summary>
    public class CannonCuePresenter : MonoBehaviour
    {
        [Tooltip("The cue source. Empty: the first HazardSpawner in the scene.")]
        public HazardSpawner spawner;
        [Tooltip("Clears every chip on restart. Empty: the first RestartController in the scene.")]
        public RestartController restart;
        [Tooltip("The existing HUD UIDocument the chip layer attaches to. Empty: a UIDocument on this object.")]
        public UIDocument hud;
        [Tooltip("Show the chips (TEMP presentation switch for HCD review).")]
        public bool showChips = true;

        [Header("Layout (TEMP)")]
        [Tooltip("Distance from the right screen edge, pixels.")]
        [Min(0f)] public float rightInset = 28f;
        [Tooltip("Top of the chip column, percent of screen height. TEMP 72: below the upper-right map + legend even at the map's 2x upgrade scale (~69%), above the lower narrative captions (bottom 10%). INTEG-003 integrator, from a capture where 34 covered the map legend.")]
        [Range(0f, 90f)] public float topPercent = 72f;
        [Min(8)] public int fontSize = 22;

        readonly CannonCueBoard board = new CannonCueBoard();
        HazardSpawner subscribedSpawner;
        RestartController subscribedRestart;
        VisualElement layer;
        readonly VisualElement[] rows = new VisualElement[3];
        readonly Label[] labels = new Label[3];
        readonly CannonCueGlyph[] glyphs = new CannonCueGlyph[3];
        int shownVersion = -1;
        bool shownChips;

        /// <summary>The presenter's state (tests/QA).</summary>
        public CannonCueBoard Board => board;

        /// <summary>Text currently shown for a family ("" when hidden).</summary>
        public string ChipTextFor(HazardSteering family) => board.TryGetChip(family, out var c) && showChips ? c.Text : "";

        void Awake()
        {
            if (hud == null) hud = GetComponent<UIDocument>();
            if (spawner == null) spawner = FindFirstObjectByType<HazardSpawner>();
            if (restart == null) restart = FindFirstObjectByType<RestartController>();
        }

        void OnEnable()
        {
            board.Clear();
            layer = null;
            shownVersion = -1;
            EnsureSubscriptions();
        }

        /// <summary>Subscribes once to the wired spawner/restart (also late, if they are wired after OnEnable). Symmetric with OnDisable.</summary>
        void EnsureSubscriptions()
        {
            if (subscribedSpawner == null && spawner != null)
            {
                subscribedSpawner = spawner;
                subscribedSpawner.CannonCueRaised += OnCue;
            }
            if (subscribedRestart == null && restart != null)
            {
                subscribedRestart = restart;
                subscribedRestart.Restarted += ResetCues;
            }
        }

        void OnDisable()
        {
            if (subscribedSpawner != null) subscribedSpawner.CannonCueRaised -= OnCue;
            if (subscribedRestart != null) subscribedRestart.Restarted -= ResetCues;
            subscribedSpawner = null;
            subscribedRestart = null;
            board.Clear();
            if (layer != null && layer.parent != null) layer.RemoveFromHierarchy();
            layer = null;
        }

        void OnCue(CannonCue cue) => board.Apply(cue);

        /// <summary>Restart: drop every chip at once (End events from ClearAll follow and are harmless).</summary>
        public void ResetCues() => board.Clear();

        void LateUpdate()
        {
            EnsureSubscriptions();
            if (!EnsureLayer()) return;
            if (shownVersion == board.Version && shownChips == showChips) return;
            shownVersion = board.Version;
            shownChips = showChips;
            layer.style.display = showChips ? DisplayStyle.Flex : DisplayStyle.None;
            for (int i = 0; i < CannonCueBoard.Families.Length; i++)
            {
                if (board.TryGetChip(CannonCueBoard.Families[i], out var chip))
                {
                    labels[i].text = chip.Text;
                    rows[i].style.borderLeftColor = chip.Color;
                    glyphs[i].Set(chip.Kind, chip.Color, chip.Phase != CannonCuePhase.Warn);
                    rows[i].style.display = DisplayStyle.Flex;
                }
                else rows[i].style.display = DisplayStyle.None;
            }
        }

        bool EnsureLayer()
        {
            if (layer != null && layer.panel != null) return true;
            if (hud == null || hud.rootVisualElement == null || hud.rootVisualElement.panel == null) return false;
            if (layer != null && layer.parent != null) layer.RemoveFromHierarchy();

            layer = new VisualElement { name = "cannon-cue-layer", pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.right = rightInset;
            layer.style.top = new Length(topPercent, LengthUnit.Percent);
            layer.style.flexDirection = FlexDirection.Column;
            layer.style.alignItems = Align.FlexEnd;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = new VisualElement { name = "cannon-cue-" + CannonCueBoard.FamilyLabel(CannonCueBoard.Families[i]).ToLowerInvariant(), pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginBottom = 6;
                row.style.paddingLeft = 10; row.style.paddingRight = 14; row.style.paddingTop = 4; row.style.paddingBottom = 4;
                row.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
                row.style.borderLeftWidth = 4;
                row.style.borderTopLeftRadius = 6; row.style.borderBottomLeftRadius = 6;
                row.style.borderTopRightRadius = 6; row.style.borderBottomRightRadius = 6;
                row.style.display = DisplayStyle.None;
                var glyph = new CannonCueGlyph();
                glyph.style.width = fontSize; glyph.style.height = fontSize;
                glyph.style.marginRight = 8;
                var label = new Label { pickingMode = PickingMode.Ignore };
                label.style.fontSize = fontSize;
                label.style.unityFontStyleAndWeight = FontStyle.Bold;
                label.style.color = Color.white;
                row.Add(glyph);
                row.Add(label);
                layer.Add(row);
                rows[i] = row; labels[i] = label; glyphs[i] = glyph;
            }
            hud.rootVisualElement.Add(layer);
            shownVersion = -1;
            return true;
        }
    }

    /// <summary>The family silhouette (existing <see cref="HazardGlyphs"/>) for a cue chip: outlined = warning, filled = fired.</summary>
    public class CannonCueGlyph : VisualElement
    {
        HazardKind kind;
        Color color = Color.white;
        bool filled;

        public CannonCueGlyph()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Set(HazardKind newKind, Color newColor, bool newFilled)
        {
            if (kind == newKind && color == newColor && filled == newFilled) return;
            kind = newKind; color = newColor; filled = newFilled;
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width <= 0f || r.height <= 0f) return;
            HazardGlyphs.Draw(ctx.painter2D, kind, r.center, Mathf.Min(r.width, r.height) * 0.38f, 0f, color, filled, 2f);
        }
    }
}
