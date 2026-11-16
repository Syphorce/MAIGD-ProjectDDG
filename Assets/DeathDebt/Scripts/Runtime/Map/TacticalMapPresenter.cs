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

        [Header("Scene map mode (TEMP, TNC sandbox 2026-11-13; leave empty for the arena map)")]
        [Tooltip("When set, the map is a north-up rectangle of this scene area with a baked floor plan, instead of the arena circle.")]
        public SceneMapDefinition sceneMap;
        [Tooltip("When set, current objective markers (tokens, zones) are drawn, plus the active-task line and a legend.")]
        public ObjectiveWorld objectives;
        [Tooltip("Always draw the Heading Triangle (facing) instead of the position-only dot, without the C05 card.")]
        public bool alwaysShowHeading;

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

        /// <summary>One current objective marker on the scene map, in map-local pixels.</summary>
        public struct ObjectiveGlyph
        {
            public string id;
            public bool isZone;
            public Vector2 position;
            public float radiusPx;
            public bool occupied;
        }

        public bool IsSceneMap => sceneMap != null;
        /// <summary>Drawn map size in pixels (scene map: rectangle; arena map: Diameter × Diameter).</summary>
        public Vector2 MapSize { get; private set; }
        public IReadOnlyList<ObjectiveGlyph> ObjectiveGlyphs => objectiveGlyphs;
        /// <summary>Current markers that fall outside the scene map bounds this frame (not drawn; should stay 0).</summary>
        public int OffMapMarkers { get; private set; }
        public string ActiveTaskText { get; private set; } = "";

        readonly List<ObjectiveGlyph> objectiveGlyphs = new List<ObjectiveGlyph>();
        readonly List<ObjectiveWorld.MarkerView> markerBuffer = new List<ObjectiveWorld.MarkerView>();
        readonly HashSet<string> currentItems = new HashSet<string>();
        readonly HashSet<string> currentZones = new HashSet<string>();
        VisualElement info;
        Label taskLabel;
        VisualElement legend;
        Texture2D shownTexture;

        public Vector2 Project(Vector3 world) =>
            sceneMap != null
                ? WorldToMapProjector.ToMapRect(world, sceneMap.worldBounds, MapSize)
                : WorldToMapProjector.ToMap(world, Vector2.zero, tuning.arenaRadius, MapCenter, MapRadius);

        void Start()
        {
            var host = GetComponent<UIDocument>().rootVisualElement.Q("map-root");
            view = new TacticalMapView(this) { pickingMode = PickingMode.Ignore };
            host.Add(view);
            if (objectives != null) BuildInfo(host);
            Refresh();
        }

        /// <summary>Active-task line and legend under the map (scene-map mode with objectives only).</summary>
        void BuildInfo(VisualElement host)
        {
            info = new VisualElement { name = "map-info", pickingMode = PickingMode.Ignore };
            info.style.marginTop = 4;
            info.style.paddingLeft = 6; info.style.paddingRight = 6; info.style.paddingTop = 3; info.style.paddingBottom = 4;
            info.style.backgroundColor = new Color(0.07f, 0.07f, 0.09f, 0.72f);
            taskLabel = new Label { name = "map-task", pickingMode = PickingMode.Ignore };
            taskLabel.style.fontSize = 14;
            taskLabel.style.color = new Color(1f, 0.86f, 0.35f);
            taskLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            taskLabel.style.whiteSpace = WhiteSpace.Normal;
            info.Add(taskLabel);
            legend = new VisualElement { name = "map-legend", pickingMode = PickingMode.Ignore };
            legend.style.flexDirection = FlexDirection.Row;
            legend.style.flexWrap = Wrap.Wrap;
            legend.style.marginTop = 2;
            AddLegend(LegendShape.Item, "TOKEN");
            AddLegend(LegendShape.Zone, "ZONE");
            AddLegend(LegendShape.Player, "YOU");
            AddLegend(LegendShape.Raised, "RAISED");
            AddLegend(LegendShape.Wall, "WALL / EDGE");
            info.Add(legend);
            host.Add(info);
        }

        void AddLegend(LegendShape shape, string text)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginRight = 8;
            var swatch = new LegendSwatch(shape) { pickingMode = PickingMode.Ignore };
            row.Add(swatch);
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = 11;
            l.style.color = new Color(0.88f, 0.88f, 0.92f);
            l.style.marginLeft = 2;
            l.style.paddingLeft = 0; l.style.paddingRight = 0;
            row.Add(l);
            legend.Add(row);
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
            if (info != null) info.style.display = IsVisible ? DisplayStyle.Flex : DisplayStyle.None;

            Diameter = baseDiameter * comfort.MinimapScale;
            if (sceneMap != null)
            {
                var b = sceneMap.worldBounds;
                MapSize = new Vector2(Diameter, Diameter * b.height / Mathf.Max(0.01f, b.width));
                if (shownTexture != sceneMap.Texture)
                {
                    shownTexture = sceneMap.Texture;
                    view.style.backgroundImage = shownTexture != null ? new StyleBackground(shownTexture) : new StyleBackground(StyleKeyword.None);
                }
            }
            else MapSize = new Vector2(Diameter, Diameter);
            view.style.width = MapSize.x;
            view.style.height = MapSize.y;
            view.style.opacity = comfort.MapOpacity;
            if (info != null) { info.style.width = MapSize.x; info.style.opacity = comfort.MapOpacity; }

            RefreshObjectives();

            glyphs.Clear();
            foreach (var w in registry.ActiveWarnings)
                glyphs.Add(new MapGlyph { position = Project(w.transform.position), kind = w.Definition.kind, color = w.Definition.color, live = false });
            foreach (var h in registry.ActiveHazards)
                glyphs.Add(new MapGlyph { position = Project(h.transform.position), kind = h.definition.kind, color = h.definition.color, live = true });

            PlayerIconPosition = Project(player.position);
            if (sceneMap != null) PlayerIconPosition = new Vector2(Mathf.Clamp(PlayerIconPosition.x, 0f, MapSize.x), Mathf.Clamp(PlayerIconPosition.y, 0f, MapSize.y));
            PlayerIconIsTriangle = alwaysShowHeading || (mapUpgrades != null && mapUpgrades.HeadingTriangle);
            PlayerIconHeading = WorldToMapProjector.HeadingDegrees(viewer.forward);
            if (IsVisible) view.MarkDirtyRepaint();
        }

        /// <summary>
        /// Rebuilds the objective layer from the live objective state every frame: only markers of the step that is running
        /// (or about to run, during the intro) are drawn, taken tokens are dropped, and an empty objective world yields an
        /// empty layer — so retries and objective changes can't leave stale or duplicate markers.
        /// </summary>
        void RefreshObjectives()
        {
            objectiveGlyphs.Clear();
            OffMapMarkers = 0;
            ActiveTaskText = "";
            if (objectives == null) return;
            var progress = run != null && run.Objective != null ? run.Objective.Progress : null;
            ObjectiveMapState.CollectCurrent(objectives.Spec, progress, currentItems, currentZones);
            ActiveTaskText = ObjectiveMapState.ActiveTaskText(objectives.Spec, progress);
            if (run != null && run.ExternalObjective != null) ActiveTaskText = ObjectiveMapState.ExternalTaskText(run.ExternalObjective); // TNC-INTEG-003: never "SURVIVE" for a race
            objectives.GetMarkers(markerBuffer);
            float pxPerMetre = sceneMap != null ? MapSize.x / sceneMap.worldBounds.width : MapRadius / tuning.arenaRadius;
            foreach (var m in markerBuffer)
            {
                if (m.isZone ? !currentZones.Contains(m.id) : (m.taken || !currentItems.Contains(m.id))) continue;
                var pos = Project(new Vector3(m.position.x, 0f, m.position.y));
                if (sceneMap != null && (pos.x < 0f || pos.y < 0f || pos.x > MapSize.x || pos.y > MapSize.y)) { OffMapMarkers++; continue; }
                objectiveGlyphs.Add(new ObjectiveGlyph
                {
                    id = m.id,
                    isZone = m.isZone,
                    position = pos,
                    radiusPx = m.isZone ? Mathf.Max(6f, m.radius * pxPerMetre) : 5.5f,
                    occupied = m.occupied,
                });
            }
            if (taskLabel != null)
            {
                taskLabel.text = ActiveTaskText;
                taskLabel.style.display = string.IsNullOrEmpty(ActiveTaskText) ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        internal static readonly Color ItemColor = new Color(1f, 0.82f, 0.18f, 1f);
        internal static readonly Color ZoneColor = new Color(0.25f, 0.85f, 0.80f, 1f);
        internal static readonly Color MarkerEdge = new Color(0f, 0f, 0f, 0.9f);

        internal static void DrawItem(Painter2D p, Vector2 at, float r)
        {
            p.fillColor = ItemColor;
            p.strokeColor = MarkerEdge;
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.Arc(at, r, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();
            p.Stroke();
        }

        internal static void DrawZone(Painter2D p, Vector2 at, float r, bool occupied)
        {
            var fill = ZoneColor; fill.a = occupied ? 0.75f : 0.28f;
            p.fillColor = fill;
            p.BeginPath();
            p.Arc(at, r, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();
            p.strokeColor = ZoneColor;
            p.lineWidth = 2f;
            p.BeginPath();
            p.Arc(at, r, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Stroke();
        }

        internal static void DrawTriangle(Painter2D p, Vector2 pos, float heading, float h)
        {
            var dir = WorldToMapProjector.HeadingToMapDirection(heading);
            var side = new Vector2(-dir.y, dir.x);
            float halfBase = h * 0.36f;
            p.fillColor = new Color(0.95f, 0.95f, 0.95f, 1f);
            p.strokeColor = new Color(0f, 0f, 0f, 0.85f);
            p.lineWidth = 1.5f;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            p.MoveTo(pos + dir * (h * 0.6f));
            p.LineTo(pos - dir * (h * 0.4f) + side * halfBase);
            p.LineTo(pos - dir * (h * 0.4f) - side * halfBase);
            p.ClosePath();
            p.Fill();
            p.Stroke();
        }

        enum LegendShape { Item, Zone, Player, Raised, Wall }

        /// <summary>A 14 px legend swatch drawn with the same routines as the map.</summary>
        class LegendSwatch : VisualElement
        {
            readonly LegendShape shape;
            public LegendSwatch(LegendShape s)
            {
                shape = s;
                style.width = 14; style.height = 14;
                generateVisualContent += ctx =>
                {
                    var p = ctx.painter2D;
                    var c = new Vector2(7f, 7f);
                    switch (shape)
                    {
                        case LegendShape.Item: DrawItem(p, c, 5f); break;
                        case LegendShape.Zone: DrawZone(p, c, 5.5f, false); break;
                        case LegendShape.Player: DrawTriangle(p, c, 0f, 13f); break;
                        default:
                            p.fillColor = shape == LegendShape.Raised ? SceneMapDefinition.BandColor(1) : SceneMapDefinition.WallColor;
                            p.strokeColor = SceneMapDefinition.EdgeColor;
                            p.lineWidth = 1f;
                            p.BeginPath();
                            p.MoveTo(new Vector2(1, 1)); p.LineTo(new Vector2(13, 1)); p.LineTo(new Vector2(13, 13)); p.LineTo(new Vector2(1, 13));
                            p.ClosePath();
                            p.Fill();
                            p.Stroke();
                            break;
                    }
                };
            }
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

            /// <summary>
            /// Scene-map body (the baked floor plan is the element's background image): frame and north arrow, current
            /// zones, current tokens, hazards (if any), then the player on top.
            /// </summary>
            void DrawSceneMap(Painter2D p)
            {
                var s = map.MapSize;
                p.strokeColor = Ring;
                p.lineWidth = 2f;
                p.BeginPath();
                p.MoveTo(new Vector2(1, 1)); p.LineTo(new Vector2(s.x - 1, 1)); p.LineTo(new Vector2(s.x - 1, s.y - 1)); p.LineTo(new Vector2(1, s.y - 1));
                p.ClosePath();
                p.Stroke();
                // North cue: a small arrow and N at the top-centre (map up = world +Z).
                var top = new Vector2(s.x * 0.5f, 4f);
                p.fillColor = CompassLetter;
                p.BeginPath();
                p.MoveTo(top); p.LineTo(top + new Vector2(5f, 8f)); p.LineTo(top + new Vector2(-5f, 8f));
                p.ClosePath();
                p.Fill();
                p.strokeColor = CompassLetter;
                p.lineWidth = 1.6f;
                p.lineJoin = LineJoin.Round;
                DrawLetter(p, 'N', top + new Vector2(0f, 19f), 5f);

                foreach (var g in map.objectiveGlyphs) if (g.isZone) DrawZone(p, g.position, g.radiusPx, g.occupied);
                foreach (var g in map.objectiveGlyphs) if (!g.isZone) DrawItem(p, g.position, g.radiusPx);
                foreach (var g in map.glyphs)
                    if (!g.live) HazardGlyphs.Draw(p, g.kind, g.position, map.glyphHalfSize, 0f, g.color, filled: false);
                foreach (var g in map.glyphs)
                    if (g.live) HazardGlyphs.Draw(p, g.kind, g.position, map.glyphHalfSize, 0f, g.color, filled: true);
                DrawPlayer(p);
            }

            void Draw(MeshGenerationContext ctx)
            {
                var p = ctx.painter2D;
                if (map.IsSceneMap) { DrawSceneMap(p); return; }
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
