using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>One glyph on the map, in map-local pixels (+y down).</summary>
    public struct MapGlyph
    {
        public Vector2 position;
        public HazardKind kind;
        public Color color;
        /// <summary>True for a live hazard (filled); false for a pending warning (outlined).</summary>
        public bool live;
    }

    /// <summary>
    /// The north-up circular tactical map (GDD v1.1 §7): perimeter, landmarks (wall-marker ticks with N/E/S/W letters, pillars), pending
    /// warnings (outlined) and live hazards (filled), and the player icon on top — a position-only dot (§7.2) or, with
    /// C05, the Heading Triangle whose tip follows the camera's yaw (§7.3). Reads authoritative transforms once per
    /// frame after all movement; adds no simulation and never affects gameplay. M shows/hides it.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class TacticalMapPresenter : MonoBehaviour
    {
        public ExperimentTuning tuning;
        public HazardRegistry registry;
        public Transform player;
        public Transform viewer;
        public MapUpgradeState mapUpgrades;
        public ComfortSettingsService comfort;
        public InputRouter input;
        public RunStateMachine run;
        public PauseController pause;

        [Header("Layout (GDD §7.1, §7.3)")]
        [Tooltip("Diameter at the 1920×1080 reference, before the player's Map scale setting.")]
        [Min(50f)] public float baseDiameter = 300f;
        [Tooltip("Base player dot diameter (GDD: 10–12 px).")]
        [Range(10f, 12f)] public float dotDiameter = 11f;
        [Tooltip("Heading Triangle height (GDD: 16–20 px).")]
        [Range(16f, 20f)] public float triangleHeight = 18f;
        [Min(3f)] public float glyphHalfSize = 5f;

        TacticalMapView view;
        readonly List<MapGlyph> glyphs = new List<MapGlyph>();

        /// <summary>The player's M choice; a view preference kept across retries.</summary>
        public bool MapShown { get; set; } = true;
        /// <summary>Drawn this frame (shown, and not hidden behind a menu).</summary>
        public bool IsVisible { get; private set; }
        public bool PlayerIconIsTriangle { get; private set; }
        /// <summary>Clockwise from map-up, degrees. Only meaningful while the triangle is shown.</summary>
        public float PlayerIconHeading { get; private set; }
        public Vector2 PlayerIconPosition { get; private set; }
        public float Diameter { get; private set; }
        public float MapRadius => Diameter * 0.5f - 4f;
        public Vector2 MapCenter => new Vector2(Diameter * 0.5f, Diameter * 0.5f);
        public IReadOnlyList<MapGlyph> Glyphs => glyphs;

        public Vector2 Project(Vector3 world) =>
            WorldToMapProjector.ToMap(world, Vector2.zero, tuning.arenaRadius, MapCenter, MapRadius);

        void Start()
        {
            var host = GetComponent<UIDocument>().rootVisualElement.Q("map-root");
            view = new TacticalMapView(this) { pickingMode = PickingMode.Ignore };
            host.Add(view);
            Refresh();
        }

        void Update()
        {
            if (input.CurrentMode == InputRouter.Mode.Gameplay && input.ToggleMap.WasPressedThisFrame()) MapShown = !MapShown;
        }

        // After the motor/camera (Update) and hazards (Update/LateUpdate order-independent: positions only).
        void LateUpdate() => Refresh();

        void Refresh()
        {
            bool inPlay = run == null || run.IsInPlay;
            IsVisible = MapShown && inPlay && !(pause != null && pause.IsPaused);
            if (view == null) return;
            view.style.display = IsVisible ? DisplayStyle.Flex : DisplayStyle.None;

            Diameter = baseDiameter * comfort.MinimapScale;
            view.style.width = Diameter;
            view.style.height = Diameter;
            view.style.opacity = comfort.MapOpacity;

            glyphs.Clear();
            foreach (var w in registry.ActiveWarnings)
                glyphs.Add(new MapGlyph { position = Project(w.transform.position), kind = w.Definition.kind, color = w.Definition.color, live = false });
            foreach (var h in registry.ActiveHazards)
                glyphs.Add(new MapGlyph { position = Project(h.transform.position), kind = h.definition.kind, color = h.definition.color, live = true });

            PlayerIconPosition = Project(player.position);
            PlayerIconIsTriangle = mapUpgrades.HeadingTriangle;
            PlayerIconHeading = WorldToMapProjector.HeadingDegrees(viewer.forward);
            if (IsVisible) view.MarkDirtyRepaint();
        }

        /// <summary>Vector-drawn map body. Draw order: disc, ring, landmarks, warnings, hazards, player on top.</summary>
        class TacticalMapView : VisualElement
        {
            static readonly Color Disc = new Color(0.07f, 0.07f, 0.09f, 0.72f);
            static readonly Color Ring = new Color(0.73f, 0.73f, 0.77f, 0.9f);
            static readonly Color Landmark = new Color(0.78f, 0.78f, 0.82f, 0.45f);
            static readonly Color CompassLetter = new Color(0.92f, 0.92f, 0.96f, 0.85f);
            static readonly Color PlayerFill = new Color(0.95f, 0.95f, 0.95f, 1f);
            static readonly Color PlayerEdge = new Color(0f, 0f, 0f, 0.85f);

            readonly TacticalMapPresenter map;

            public TacticalMapView(TacticalMapPresenter owner)
            {
                map = owner;
                AddToClassList("tactical-map");
                generateVisualContent += Draw;
            }

            void Draw(MeshGenerationContext ctx)
            {
                var p = ctx.painter2D;
                var c = map.MapCenter;
                float r = map.MapRadius;
                var t = map.tuning;

                p.fillColor = Disc;
                p.BeginPath();
                p.Arc(c, r, Angle.Degrees(0f), Angle.Degrees(360f));
                p.Fill();
                p.strokeColor = Ring;
                p.lineWidth = 2f;
                p.BeginPath();
                p.Arc(c, r, Angle.Degrees(0f), Angle.Degrees(360f));
                p.Stroke();

                // Wall-marker ticks at N/E/S/W (north longer, like the taller north marker) and the pillars (DV-02).
                p.strokeColor = Landmark;
                p.lineWidth = 2f;
                for (int i = 0; i < 4; i++)
                {
                    var d = WorldToMapProjector.HeadingToMapDirection(90f * i);
                    float len = i == 0 ? 12f : 7f;
                    p.BeginPath();
                    p.MoveTo(c + d * r);
                    p.LineTo(c + d * (r - len));
                    p.Stroke();
                }
                // Compass letters just inside the ticks, so the player can tell which way the map is oriented (HCD, Gate H review).
                p.strokeColor = CompassLetter;
                p.lineWidth = 1.6f;
                p.lineJoin = LineJoin.Round;
                float letterH = Mathf.Max(5f, r * 0.045f);
                for (int i = 0; i < 4; i++)
                    DrawLetter(p, "NESW"[i], c + WorldToMapProjector.HeadingToMapDirection(90f * i) * (r - 14f - letterH), letterH);
                p.fillColor = Landmark;
                float pillarPx = Mathf.Max(2.5f, t.pillarRadius / t.arenaRadius * r);
                for (int i = 0; i < t.pillarCount; i++)
                {
                    var world = HazardEntryPicker.DirectionFromBearing(t.pillarAngleOffset + 360f * i / t.pillarCount) * t.pillarRingRadius;
                    p.BeginPath();
                    p.Arc(map.Project(world), pillarPx, Angle.Degrees(0f), Angle.Degrees(360f));
                    p.Fill();
                }

                foreach (var g in map.glyphs)
                    if (!g.live) HazardGlyphs.Draw(p, g.kind, g.position, map.glyphHalfSize, 0f, g.color, filled: false);
                foreach (var g in map.glyphs)
                    if (g.live) HazardGlyphs.Draw(p, g.kind, g.position, map.glyphHalfSize, 0f, g.color, filled: true);

                DrawPlayer(p);
            }

            /// <summary>One vector-drawn capital letter (N, E, S or W) centred on <paramref name="at"/>; strokes only, so it needs no font.</summary>
            static void DrawLetter(Painter2D p, char letter, Vector2 at, float halfHeight)
            {
                float w = halfHeight * 0.75f, h = halfHeight;
                Vector2[] pts;
                switch (letter)
                {
                    case 'N': pts = new[] { new Vector2(-w, h), new Vector2(-w, -h), new Vector2(w, h), new Vector2(w, -h) }; break;
                    case 'E': pts = new[] { new Vector2(w, -h), new Vector2(-w, -h), new Vector2(-w, 0f), new Vector2(w * 0.6f, 0f), new Vector2(-w, 0f), new Vector2(-w, h), new Vector2(w, h) }; break;
                    case 'S': pts = new[] { new Vector2(w, -h), new Vector2(-w, -h), new Vector2(-w, 0f), new Vector2(w, 0f), new Vector2(w, h), new Vector2(-w, h) }; break;
                    default: pts = new[] { new Vector2(-w, -h), new Vector2(-w * 0.5f, h), new Vector2(0f, -h * 0.2f), new Vector2(w * 0.5f, h), new Vector2(w, -h) }; break; // W
                }
                p.BeginPath();
                p.MoveTo(at + pts[0]);
                for (int i = 1; i < pts.Length; i++) p.LineTo(at + pts[i]);
                p.Stroke();
            }

            void DrawPlayer(Painter2D p)
            {
                var pos = map.PlayerIconPosition;
                p.fillColor = PlayerFill;
                p.strokeColor = PlayerEdge;
                p.lineWidth = 1.5f;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                if (!map.PlayerIconIsTriangle)
                {
                    // §7.2: position only — a plain dot, no facing cue of any kind.
                    p.Arc(pos, map.dotDiameter * 0.5f, Angle.Degrees(0f), Angle.Degrees(360f));
                }
                else
                {
                    var dir = WorldToMapProjector.HeadingToMapDirection(map.PlayerIconHeading);
                    var side = new Vector2(-dir.y, dir.x);
                    float h = map.triangleHeight, halfBase = h * 0.36f;
                    p.MoveTo(pos + dir * (h * 0.6f));
                    p.LineTo(pos - dir * (h * 0.4f) + side * halfBase);
                    p.LineTo(pos - dir * (h * 0.4f) - side * halfBase);
                    p.ClosePath();
                }
                p.Fill();
                p.Stroke();
            }
        }
    }
}
