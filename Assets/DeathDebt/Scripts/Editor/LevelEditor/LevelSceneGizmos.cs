using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>What the Scene View overlay needs from the Level Editor window.</summary>
    public interface ILevelPreviewSource
    {
        LevelDraft Session { get; }
        NodeRef Selected { get; }
        int PreviewWave { get; }
        PreviewResult Preview { get; }
        float PreviewTime { get; }
        DummyPlayer Dummy { get; }
        void SelectNode(NodeRef node);
        /// <summary>A Scene View handle edited the draft or the dummy; rebuild the preview.</summary>
        void PreviewInputsChanged();
    }

    /// <summary>
    /// Scene View overlay for the Level Editor (Gate G3, plan §5): Handles only, no GameObjects, so nothing here can deal
    /// damage, leak or dirty the scene. Bearing handle, aim arrow, sweep arc, warning plates, trajectory polylines
    /// (solid = exact, dashed = indicative), ghost hazards at the scrub time, dummy player, selected spawner highlight.
    /// The Scene View repaints on change events only (the window calls <see cref="Repaint"/>).
    /// </summary>
    public static class LevelSceneGizmos
    {
        /// <summary>Above this many emissions, only the selected spawner's paths (and those flying at t) are drawn.</summary>
        public const int FullPathBudget = 150;

        static ILevelPreviewSource source;

        static readonly Color Ring = new Color(1f, 1f, 1f, 0.18f);
        static readonly Color Selected = new Color(1f, 1f, 1f, 1f);
        static readonly Color PlateColor = new Color(0.95f, 0.78f, 0.25f, 0.85f);
        static readonly Color DummyColor = new Color(0.3f, 0.95f, 0.9f, 1f);

        public static void Attach(ILevelPreviewSource s)
        {
            source = s;
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
            Repaint();
        }

        public static void Detach(ILevelPreviewSource s)
        {
            if (source != s) return;
            source = null;
            SceneView.duringSceneGui -= OnSceneGUI;
            Repaint();
        }

        public static void Repaint() => SceneView.RepaintAll();

        /// <summary>Top-down (north up) or a three-quarter perspective over the arena.</summary>
        public static void FrameArena(bool topDown, float arenaRadius)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return;
            sv.orthographic = topDown;
            sv.LookAt(Vector3.zero, topDown ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.Euler(50f, 0f, 0f), arenaRadius * 1.15f);
        }

        static void OnSceneGUI(SceneView view)
        {
            var src = source;
            var res = src?.Preview;
            var session = src?.Session;
            if (session == null) return;
            if (res?.wave == null)
            {
                // TNC-ENV-01: a level with no previewable wave (e.g. the sandbox objective levels) still shows and edits its
                // objective markers and placed cannons, which live only in the Level Definition. The wave overlays need a preview.
                DrawMarkers(src);
                DrawCannons(src);
                return;
            }

            float y = res.eyeHeight;
            float entryR = SpawnGeometry.EntryRadius(res.arenaRadius, PreviewSimulator.EntryInset);
            float t = src.PreviewTime;
            var sel = src.Selected;
            var wave = res.wave;

            using (new Handles.DrawingScope(Ring))
                Handles.DrawWireDisc(Vector3.up * y, Vector3.up, entryR);

            DrawCompass(res.arenaRadius, y);
            DrawPaths(res, sel, t);
            DrawPlatesAndGhosts(res, t);
            if (wave.mode != WaveMode.Random) DrawSpawners(src, res, entryR, y);
            DrawDummy(src, res, t);
            DrawMarkers(src);
            DrawCannons(src);
            DrawLegend(src, res, t);
        }

        static GUIStyle compassStyle;

        /// <summary>N/E/S/W just outside the arena wall, so the map reads the same as the in-game map and the arena signs (N = +Z, E = +X).</summary>
        static void DrawCompass(float arenaRadius, float y)
        {
            compassStyle ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 18, normal = { textColor = Color.white } };
            string[] letters = { "N", "E", "S", "W" };
            for (int i = 0; i < 4; i++)
                Handles.Label(HazardEntryPicker.DirectionFromBearing(90f * i) * (arenaRadius + 1.2f) + Vector3.up * y, letters[i], compassStyle);
        }

        static readonly Color ItemColor =new Color(0.95f, 0.85f, 0.3f, 1f);
        static readonly Color ZoneColor = new Color(0.4f, 0.75f, 1f, 1f);

        // Objective markers (G1): item = small diamond + ring, zone = filled disc. Drag on the floor; Undo via the SerializedObject.
        static void DrawMarkers(ILevelPreviewSource src)
        {
            var markers = src.Session.draft.markers;
            for (int i = 0; i < markers.Count; i++)
            {
                var m = markers[i];
                if (m == null) continue;
                var pos = new Vector3(m.position.x, 0.02f, m.position.y);
                bool zone = m.kind == ObjectiveMarkerKind.ControlZone;
                var col = zone ? ZoneColor : ItemColor;
                Handles.color = new Color(col.r, col.g, col.b, zone ? 0.15f : 0.3f);
                Handles.DrawSolidDisc(pos, Vector3.up, m.radius);
                Handles.color = col;
                Handles.DrawWireDisc(pos, Vector3.up, m.radius, 2f);
                if (!zone) Handles.CubeHandleCap(0, pos + Vector3.up * 0.4f, Quaternion.Euler(45f, 0f, 45f), 0.3f, EventType.Repaint);
                Handles.Label(pos + Vector3.up * 0.8f, $"{(zone ? "ZONE" : "ITEM")} {m.label}");
                EditorGUI.BeginChangeCheck();
                float hs = HandleUtility.GetHandleSize(pos) * 0.1f;
                var moved = Handles.Slider2D(pos, Vector3.up, Vector3.right, Vector3.forward, hs, Handles.CircleHandleCap, 0f);
                if (EditorGUI.EndChangeCheck())
                {
                    var so = src.Session.so;
                    so.Update();
                    var p = so.FindProperty($"markers.Array.data[{i}].position");
                    if (p != null)
                    {
                        p.vector2Value = new Vector2(moved.x, moved.z);
                        so.ApplyModifiedProperties();
                        src.PreviewInputsChanged();
                    }
                }
            }
        }

        static readonly Color CannonColor = new Color(1f, 0.5f, 0.2f, 1f);

        // Placed cannons (WP2): a body marker, an arrow along the emergence direction (+Y of the mount frame) and, for the
        // selected one, move and rotate handles that write through the SerializedObject (so Undo/Redo and the draft work).
        static void DrawCannons(ILevelPreviewSource src)
        {
            var cannons = src.Session.draft.cannons;
            for (int i = 0; i < cannons.Count; i++)
            {
                var c = cannons[i];
                if (c == null) continue;
                bool sel = src.Selected.kind == NodeKind.Cannon && src.Selected.s == i;
                Handles.color = sel ? Color.white : (c.enabled ? CannonColor : Color.gray);
                var rot = c.Rotation;
                using (new Handles.DrawingScope(Handles.color, Matrix4x4.TRS(c.position, rot, Vector3.one)))
                    Handles.DrawWireCube(Vector3.up * 0.25f, new Vector3(0.6f, 0.5f, 0.6f));
                Handles.ArrowHandleCap(0, c.position, Quaternion.LookRotation(rot * Vector3.up, rot * Vector3.forward), 1.1f, EventType.Repaint);
                Handles.Label(c.position + Vector3.up * 0.9f, $"CANNON {c.label} ({c.family})");
                if (!sel) continue;
                EditorGUI.BeginChangeCheck();
                var moved = Handles.PositionHandle(c.position, rot);
                var turned = Handles.RotationHandle(rot, c.position + rot * (Vector3.up * 1.4f));
                if (!EditorGUI.EndChangeCheck()) continue;
                var so = src.Session.so;
                so.Update();
                var pp = so.FindProperty($"cannons.Array.data[{i}].position");
                var rp = so.FindProperty($"cannons.Array.data[{i}].mountEuler");
                if (pp != null) pp.vector3Value = moved;
                if (rp != null) rp.vector3Value = turned.eulerAngles;
                so.ApplyModifiedProperties();
                src.PreviewInputsChanged();
            }
        }

        static bool IsSelected(NodeRef sel, LevelSpawner s, LevelWave wave)
        {
            if (sel.kind != NodeKind.Spawner || sel.g < 0 || sel.g >= wave.groups.Count) return false;
            var g = wave.groups[sel.g];
            return g != null && sel.s >= 0 && sel.s < g.spawners.Count && g.spawners[sel.s] == s;
        }

        static void DrawPaths(PreviewResult res, NodeRef sel, float t)
        {
            bool budget = res.emissions.Count > FullPathBudget;
            var pts = new List<Vector3>();
            foreach (var pe in res.emissions)
            {
                if (pe.path.Count < 2) continue;
                bool isSel = IsSelected(sel, pe.record.spawner, res.wave);
                bool flying = pe.TryPose(t, res.step, out _, out _);
                if (budget && !isSel && !flying) continue;

                var c = pe.color;
                c.a = isSel ? 1f : flying ? 0.7f : 0.3f;
                pts.Clear();
                for (int i = 0; i < pe.path.Count; i += 5) pts.Add(pe.path[i]); // 0.1 s at the default step
                pts.Add(pe.path[pe.path.Count - 1]);

                Handles.color = c;
                if (pe.exactPath) Handles.DrawAAPolyLine(isSel ? 4f : 2f, pts.ToArray());
                else
                    for (int i = 0; i + 1 < pts.Count; i += 2) Handles.DrawDottedLine(pts[i], pts[i + 1], 3f);
            }
        }

        static void DrawPlatesAndGhosts(PreviewResult res, float t)
        {
            foreach (var pe in res.emissions)
            {
                if (pe.InWarning(t))
                {
                    var b = pe.record.bearing;
                    var center = SpawnGeometry.PlatePosition(b, res.arenaRadius, PreviewSimulator.PlateInset, res.eyeHeight);
                    var rot = SpawnGeometry.PlateRotation(b);
                    float h = 0.45f;
                    var v = new[]
                    {
                        center + rot * new Vector3(-h, -h, 0), center + rot * new Vector3(-h, h, 0),
                        center + rot * new Vector3(h, h, 0), center + rot * new Vector3(h, -h, 0),
                    };
                    Handles.DrawSolidRectangleWithOutline(v, new Color(PlateColor.r, PlateColor.g, PlateColor.b, 0.35f), PlateColor);
                }

                if (!pe.TryPose(t, res.step, out var pos, out var dir)) continue;
                var col = pe.color;
                col.a = 0.75f;
                Handles.color = col;
                var look = dir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dir, Vector3.up) : Quaternion.identity;
                switch (pe.kind)
                {
                    case HazardKind.Cube:
                        Handles.CubeHandleCap(0, pos, look, pe.size, EventType.Repaint);
                        break;
                    case HazardKind.Cone:
                        Handles.ConeHandleCap(0, pos, look, pe.size, EventType.Repaint);
                        break;
                    default: // Half-Moon: crescent read as a half disc facing its travel direction
                        Handles.DrawSolidArc(pos, Vector3.up, Vector3.Cross(Vector3.up, dir), 180f, pe.size * 0.5f);
                        break;
                }
            }
        }

        static void DrawSpawners(ILevelPreviewSource src, PreviewResult res, float entryR, float y)
        {
            var wave = res.wave;
            var sel = src.Selected;
            for (int gi = 0; gi < wave.groups.Count; gi++)
            {
                var g = wave.groups[gi];
                if (g == null || !g.enabled) continue;
                for (int si = 0; si < g.spawners.Count; si++)
                {
                    var s = g.spawners[si];
                    if (s == null || !s.enabled) continue;
                    var node = new NodeRef(NodeKind.Spawner, src.PreviewWave, gi, si);
                    bool isSel = IsSelected(sel, s, wave);
                    var col = s.hazard != null ? s.hazard.color : Color.gray;
                    var entry = HazardEntryPicker.DirectionFromBearing(s.bearingDegrees) * entryR + Vector3.up * y;
                    float hs = HandleUtility.GetHandleSize(entry);

                    // Sweep arc across every emission bearing.
                    int n = LevelTimeline.EmissionCount(s);
                    if (n > 1 && Mathf.Abs(s.angularSweepPerShot) > 1e-3f)
                    {
                        float total = Mathf.Clamp(s.angularSweepPerShot * (n - 1), -360f, 360f);
                        Handles.color = new Color(col.r, col.g, col.b, isSel ? 0.9f : 0.4f);
                        Handles.DrawWireArc(Vector3.up * y, Vector3.up, HazardEntryPicker.DirectionFromBearing(s.bearingDegrees), total, entryR, isSel ? 3f : 1.5f);
                    }

                    // Aim arrow (first emission's launch heading; homing families re-aim at the player).
                    var heading = HazardEntryPicker.DirectionFromBearing(LevelTimeline.HeadingBearing(s, s.bearingDegrees));
                    Handles.color = isSel ? Selected : new Color(col.r, col.g, col.b, 0.7f);
                    Handles.ArrowHandleCap(0, entry, Quaternion.LookRotation(heading, Vector3.up), hs * 1.2f, EventType.Repaint);

                    if (!isSel)
                    {
                        Handles.color = col;
                        if (Handles.Button(entry, Quaternion.identity, hs * 0.12f, hs * 0.16f, Handles.SphereHandleCap))
                            src.SelectNode(node);
                        continue;
                    }

                    // Selected spawner: draggable bearing handle on the entry ring (Undo through the SerializedObject).
                    Handles.color = Selected;
                    Handles.DrawWireDisc(entry, Vector3.up, hs * 0.25f, 2f);
                    Handles.Label(entry + Vector3.up * hs * 0.4f, $"{g.name} / {si + 1}  {s.bearingDegrees:0.#}°");
                    EditorGUI.BeginChangeCheck();
                    var moved = Handles.FreeMoveHandle(entry, hs * 0.14f, Vector3.zero, Handles.SphereHandleCap);
                    if (EditorGUI.EndChangeCheck())
                    {
                        float bearing = Mathf.Repeat(Mathf.Atan2(moved.x, moved.z) * Mathf.Rad2Deg, 360f);
                        if (Event.current.control || Event.current.command) bearing = Mathf.Round(bearing / 5f) * 5f;
                        var so = src.Session.so;
                        so.Update();
                        var p = so.FindProperty($"hazards.waves.Array.data[{src.PreviewWave}].groups.Array.data[{gi}].spawners.Array.data[{si}].bearingDegrees");
                        if (p != null)
                        {
                            p.floatValue = bearing;
                            so.ApplyModifiedProperties();
                            src.PreviewInputsChanged();
                        }
                    }
                }
            }
        }

        static void DrawDummy(ILevelPreviewSource src, PreviewResult res, float t)
        {
            var d = src.Dummy;
            if (d == null) return;
            var start = new Vector3(d.position.x, 0f, d.position.y);
            var now = d.At(t);
            Handles.color = DummyColor;
            if (d.mode == DummyMode.CircleStrafe) Handles.DrawWireDisc(Vector3.zero, Vector3.up, d.position.magnitude, 1f);
            Handles.DrawWireDisc(now, Vector3.up, 0.35f, 2f);
            Handles.DrawLine(now, now + Vector3.up * res.eyeHeight, 2f);
            Handles.color = new Color(DummyColor.r, DummyColor.g, DummyColor.b, 0.35f);
            Handles.DrawWireDisc(now, Vector3.up, PreviewSimulator.MinPlayerDistance, 1f);

            Handles.color = DummyColor;
            float hs = HandleUtility.GetHandleSize(start);
            Handles.Label(start + Vector3.up * hs * 0.35f, "dummy player");
            EditorGUI.BeginChangeCheck();
            var moved = Handles.Slider2D(start, Vector3.up, Vector3.right, Vector3.forward, hs * 0.1f, Handles.CircleHandleCap, Vector2.zero);
            if (EditorGUI.EndChangeCheck())
            {
                var flat = new Vector2(moved.x, moved.z);
                float limit = res.arenaRadius - 0.5f;
                if (flat.magnitude > limit) flat = flat.normalized * limit;
                d.position = flat;
                src.PreviewInputsChanged();
            }
        }

        static GUIStyle legendStyle;

        static void DrawLegend(ILevelPreviewSource src, PreviewResult res, float t)
        {
            legendStyle ??= new GUIStyle(EditorStyles.helpBox) { richText = true, fontSize = 11 };
            string badge = LevelTimelineView.Badge(res, out bool exact);
            string text =
                $"<b>Level preview</b> · Wave {src.PreviewWave + 1} '{res.wave.label}' · t {t:0.00} / {res.wave.activeSeconds:0.#} s\n" +
                $"<color={(exact ? "#7fd67f" : "#e8c050")}>{badge}</color>\n" +
                "solid line = EXACT path · dashed = INDICATIVE · yellow = warning plate\n" +
                $"Indicative assumes {src.Dummy?.Describe()} (drag the cyan handle)";
            var content = new GUIContent(text);
            Handles.BeginGUI();
            var size = legendStyle.CalcSize(content);
            GUI.Label(new Rect(10, 10, size.x + 8, size.y + 4), content, legendStyle);
            Handles.EndGUI();
        }
    }
}
