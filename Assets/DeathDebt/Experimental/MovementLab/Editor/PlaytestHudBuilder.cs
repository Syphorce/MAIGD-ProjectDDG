using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// Adds the scene-Canvas playtest HUD to the Movement Lab. Creates the hierarchy only when no PlaytestHud exists;
    /// an existing (possibly Inspector-edited) hierarchy is never destroyed, recreated or restyled, only null references are re-wired.
    /// </summary>
    public static class PlaytestHudBuilder
    {
        const string RootName = "PlaytestHUD";

        [MenuItem("Death Debt/Movement R&D/Add Playtest HUD To Movement Lab")]
        public static void Run()
        {
            var lab = Object.FindFirstObjectByType<MovementLabController>();
            if (lab == null) { Debug.LogError("PlaytestHudBuilder: no MovementLabController in the active scene."); return; }
            var hud = EnsureIn(lab);
            Selection.activeGameObject = hud.gameObject;
            EditorSceneManager.MarkSceneDirty(hud.gameObject.scene);
        }

        public static PlaytestHud EnsureIn(MovementLabController lab)
        {
            var hud = EnsureHud(lab);
            // Integrator: one display path. The controller skips its OnGUI text while lab.hud is enabled. P07 R1: the character
            // rig's OnGUI line is suppressed in code while any PlaytestHUD is enabled (PlaytestStatsHost); its Show Overlay checkbox
            // now switches the HUD's Character line, so the builder leaves it as authored.
            lab.hud = hud;
            EditorUtility.SetDirty(lab);
            return hud;
        }

        static PlaytestHud EnsureHud(MovementLabController lab)
        {
            var existing = Object.FindFirstObjectByType<PlaytestHud>(FindObjectsInactive.Include);
            if (existing != null) { Rewire(existing, lab); return existing; }

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var root = new GameObject(RootName, typeof(Canvas), typeof(CanvasScaler), typeof(PlaytestHud));
            Undo.RegisterCreatedObjectUndo(root, "Add Playtest HUD");
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var panel = NewChild("Panel", root.transform, typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            var prt = (RectTransform)panel.transform;
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0f, 1f);
            prt.anchoredPosition = new Vector2(16f, -16f);
            prt.sizeDelta = new Vector2(1100f, 0f); // fixed width; height grows with content
            var img = panel.GetComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.55f);
            img.raycastTarget = false;
            var pv = panel.GetComponent<VerticalLayoutGroup>();
            pv.padding = new RectOffset(12, 12, 8, 8);
            pv.spacing = 6f;
            pv.childControlWidth = pv.childControlHeight = true;
            pv.childForceExpandWidth = true; pv.childForceExpandHeight = false;
            panel.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var essential = Group("Essential", panel.transform);
            var profile = Line("Profile", essential.transform, font, 26, FontStyle.Bold);
            var station = Line("Station", essential.transform, font, 22, FontStyle.Normal);
            var route = Line("Route", essential.transform, font, 22, FontStyle.Normal);
            var controls = Line("Controls", essential.transform, font, 18, FontStyle.Normal);
            controls.color = new Color(0.8f, 0.8f, 0.8f);

            var diag = Group("Diagnostics", panel.transform);
            var tuning = Line("Tuning", diag.transform, font, 18, FontStyle.Normal);
            var motion = Line("Motion", diag.transform, font, 18, FontStyle.Normal);
            var posture = Line("Posture", diag.transform, font, 18, FontStyle.Normal);
            var slide = Line("Slide", diag.transform, font, 18, FontStyle.Normal);
            var view = Line("View", diag.transform, font, 18, FontStyle.Normal);
            var character = Line("Character", diag.transform, font, 18, FontStyle.Normal);
            foreach (var t in new[] { tuning, motion, posture, slide, view, character }) t.color = new Color(0.7f, 0.95f, 1f);

            var hud = root.GetComponent<PlaytestHud>();
            hud.essentialGroup = essential; hud.diagnosticsGroup = diag;
            hud.profileText = profile; hud.stationText = station; hud.routeText = route; hud.controlsText = controls;
            hud.tuningText = tuning; hud.motionText = motion; hud.postureText = posture; hud.slideText = slide;
            hud.viewText = view; hud.characterText = character;
            hud.showStationLabels = lab.route == null || lab.route.showLabels;
            hud.lab = lab;
            return hud;
        }

        static GameObject NewChild(string name, Transform parent, params System.Type[] components)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            foreach (var c in components) go.AddComponent(c);
            return go;
        }

        static GameObject Group(string name, Transform parent)
        {
            var go = NewChild(name, parent, typeof(VerticalLayoutGroup));
            var v = go.GetComponent<VerticalLayoutGroup>();
            v.spacing = 3f;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            return go;
        }

        static Text Line(string name, Transform parent, Font font, int size, FontStyle style)
        {
            var go = NewChild(name, parent, typeof(Text));
            var t = go.GetComponent<Text>();
            t.font = font; t.fontSize = size; t.fontStyle = style; t.color = Color.white;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.alignment = TextAnchor.UpperLeft;
            t.raycastTarget = false;
            return t;
        }

        static void Rewire(PlaytestHud hud, MovementLabController lab)
        {
            if (hud.lab == null) hud.lab = lab;
            var tr = hud.transform;
            T Find<T>(string path) where T : Component { var c = tr.Find(path); return c != null ? c.GetComponent<T>() : null; }
            GameObject FindGo(string path) { var c = tr.Find(path); return c != null ? c.gameObject : null; }
            if (hud.essentialGroup == null) hud.essentialGroup = FindGo("Panel/Essential");
            if (hud.diagnosticsGroup == null) hud.diagnosticsGroup = FindGo("Panel/Diagnostics");
            if (hud.profileText == null) hud.profileText = Find<Text>("Panel/Essential/Profile");
            if (hud.stationText == null) hud.stationText = Find<Text>("Panel/Essential/Station");
            if (hud.routeText == null) hud.routeText = Find<Text>("Panel/Essential/Route");
            if (hud.controlsText == null) hud.controlsText = Find<Text>("Panel/Essential/Controls");
            if (hud.tuningText == null) hud.tuningText = Find<Text>("Panel/Diagnostics/Tuning");
            if (hud.motionText == null) hud.motionText = Find<Text>("Panel/Diagnostics/Motion");
            if (hud.postureText == null) hud.postureText = Find<Text>("Panel/Diagnostics/Posture");
            if (hud.slideText == null) hud.slideText = Find<Text>("Panel/Diagnostics/Slide");
            if (hud.viewText == null) hud.viewText = Find<Text>("Panel/Diagnostics/View");
            if (hud.characterText == null) hud.characterText = Find<Text>("Panel/Diagnostics/Character");
            EditorUtility.SetDirty(hud);
        }
    }
}
