using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 presentation helpers shared by the A7 widgets (code-built uGUI: canvas, rects, images, shadowed text, easing).
    /// Internal plumbing only. All colours and sizes are TEMP / provisional (not HCD-approved).
    /// </summary>
    internal static class TncA7Ui
    {
        public static readonly Color Panel = new Color(0.071f, 0.071f, 0.125f, 0.88f); // #121220 @ 88 %
        public static readonly Color Indigo = new Color(0.16f, 0.11f, 0.34f, 0.95f);
        public static readonly Color Purple = new Color(0.42f, 0.2f, 0.72f, 1f);
        public static readonly Color Yellow = new Color(1f, 0.82f, 0.23f);
        public static readonly Color Cyan = new Color(0f, 0.835f, 0.96f);
        public static readonly Color Red = new Color(0.92f, 0.2f, 0.27f);
        public static readonly Color Teal = new Color(0f, 0.6f, 0.55f);
        public static readonly Color Green = new Color(0.3f, 0.85f, 0.4f);
        public static readonly Color DarkText = new Color(0.12f, 0.08f, 0.22f);

        static Font font;
        public static Font Font
        {
            get
            {
                if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return font;
            }
        }

        public static Canvas SetupCanvas(GameObject go, int sortingOrder)
        {
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var sc = go.AddComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920f, 1080f);
            sc.matchWidthOrHeight = 0.5f;
            return canvas;
        }

        /// <summary>Child RectTransform with explicit anchors / pivot / position / size.</summary>
        public static RectTransform Anchored(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
            return rt;
        }

        /// <summary>Child RectTransform with a single anchor point (min == max).</summary>
        public static RectTransform Rect(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            return Anchored(parent, name, anchor, anchor, pivot, pos, size);
        }

        /// <summary>Child RectTransform stretched over its parent (offsets are inset from each edge).</summary>
        public static RectTransform Stretch(Transform parent, string name, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            var rt = Anchored(parent, name, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static Image AddImage(RectTransform rt, Color c)
        {
            var i = rt.gameObject.AddComponent<Image>();
            i.color = c; i.raycastTarget = false;
            return i;
        }

        public static Image Box(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, Color c)
        {
            return AddImage(Rect(parent, name, anchor, pivot, pos, size), c);
        }

        /// <summary>Four coloured edge strips (the TncGameShowHud frame look).</summary>
        public static Image[] Edges(Transform parent, Color c, float thickness = 3f)
        {
            var e = new Image[4];
            e[0] = EdgeStrip(parent, "Edge T", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -thickness), Vector2.zero, c);
            e[1] = EdgeStrip(parent, "Edge B", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, thickness), c);
            e[2] = EdgeStrip(parent, "Edge L", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(thickness, 0f), c);
            e[3] = EdgeStrip(parent, "Edge R", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-thickness, 0f), Vector2.zero, c);
            return e;
        }

        static Image EdgeStrip(Transform parent, string n, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color c)
        {
            var rt = Anchored(parent, n, aMin, aMax, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            rt.offsetMin = oMin; rt.offsetMax = oMax;
            return AddImage(rt, c);
        }

        /// <summary>Shadowed legacy Text that fills its parent. Best-fit shrinks long strings instead of clipping.</summary>
        public static Text Label(Transform parent, string name, int size, FontStyle style, Color c, TextAnchor anchor)
        {
            var rt = Stretch(parent, name);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font; t.fontSize = size; t.fontStyle = style; t.color = c; t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            t.resizeTextForBestFit = true; t.resizeTextMinSize = 12; t.resizeTextMaxSize = size;
            var sh = rt.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.7f);
            return t;
        }

        public static void Inset(RectTransform rt, float left, float right, float bottom = 0f, float top = 0f)
        {
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static float EaseOut(float t)
        {
            t = Mathf.Clamp01(t);
            float u = 1f - t;
            return 1f - u * u * u;
        }

        public static float EaseOutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        public static string Money(long v)
        {
            return "$" + v.ToString("N0", CultureInfo.InvariantCulture);
        }

        public static string Ordinal(int n)
        {
            int m100 = n % 100;
            if (m100 >= 11 && m100 <= 13) return n + "th";
            switch (n % 10)
            {
                case 1: return n + "st";
                case 2: return n + "nd";
                case 3: return n + "rd";
                default: return n + "th";
            }
        }

        public static void DestroyObj(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }
    }

    /// <summary>
    /// TNC-A7 UI mesh effect that shears a graphic horizontally (top moves right by skew x height) to fake the slanted game-show
    /// strips. Works on Image and Text. skew is TEMP.
    /// </summary>
    public class TncA7SlantEffect : BaseMeshEffect
    {
        [Tooltip("Horizontal shear: x shift per unit of height above the rect centre (0.25 = about 14 degrees).")]
        public float skew = 0.25f;

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0) return;
            float cy = graphic.rectTransform.rect.center.y;
            UIVertex v = new UIVertex();
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref v, i);
                Vector3 p = v.position;
                p.x += (p.y - cy) * skew;
                v.position = p;
                vh.SetUIVertex(v, i);
            }
        }
    }
}
