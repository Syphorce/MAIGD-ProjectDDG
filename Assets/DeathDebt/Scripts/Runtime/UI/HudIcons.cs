using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>Vector-drawn HUD icons (no font glyph dependency). Filled = available, outline = lost.</summary>
    public class HeartIcon : VisualElement
    {
        bool filled = true;
        public Color tint = new Color(0.86f, 0.36f, 0.38f);

        public bool Filled { get => filled; set { if (filled == value) return; filled = value; MarkDirtyRepaint(); } }

        public HeartIcon()
        {
            AddToClassList("hud-icon");
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            float w = r.width, h = r.height;
            var p = ctx.painter2D;
            p.lineWidth = Mathf.Max(1.5f, w * 0.08f);
            p.strokeColor = tint;
            p.fillColor = tint;
            p.BeginPath();
            p.MoveTo(new Vector2(w * 0.5f, h * 0.92f));
            p.BezierCurveTo(new Vector2(w * 0.05f, h * 0.60f), new Vector2(w * 0.0f, h * 0.18f), new Vector2(w * 0.28f, h * 0.12f));
            p.BezierCurveTo(new Vector2(w * 0.42f, h * 0.10f), new Vector2(w * 0.5f, h * 0.22f), new Vector2(w * 0.5f, h * 0.30f));
            p.BezierCurveTo(new Vector2(w * 0.5f, h * 0.22f), new Vector2(w * 0.58f, h * 0.10f), new Vector2(w * 0.72f, h * 0.12f));
            p.BezierCurveTo(new Vector2(w * 1.0f, h * 0.18f), new Vector2(w * 0.95f, h * 0.60f), new Vector2(w * 0.5f, h * 0.92f));
            p.ClosePath();
            if (filled) p.Fill();
            p.Stroke();
        }
    }

    /// <summary>Shield charge: a diamond outline with a filled core.</summary>
    public class ShieldIcon : VisualElement
    {
        public Color tint = new Color(0.62f, 0.78f, 0.90f);

        public ShieldIcon()
        {
            AddToClassList("hud-icon");
            generateVisualContent += ctx =>
            {
                var r = contentRect;
                var p = ctx.painter2D;
                p.fillColor = tint;
                p.strokeColor = tint;
                p.lineWidth = 2f;
                p.BeginPath();
                p.MoveTo(new Vector2(r.width * 0.5f, r.height * 0.05f));
                p.LineTo(new Vector2(r.width * 0.92f, r.height * 0.5f));
                p.LineTo(new Vector2(r.width * 0.5f, r.height * 0.95f));
                p.LineTo(new Vector2(r.width * 0.08f, r.height * 0.5f));
                p.ClosePath();
                p.Fill();
            };
        }
    }

    /// <summary>
    /// Off-screen threat cue: a chevron pointing toward the threat with the threat's silhouette glyph
    /// (square / crescent / triangle) so it reads without relying on color.
    /// </summary>
    public class ThreatArrow : VisualElement
    {
        HazardKind kind;
        Color color = Color.white;

        public ThreatArrow()
        {
            AddToClassList("threat-arrow");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        float bearing;

        /// <param name="bearingDegrees">Rotation applied to the element; the glyph is drawn counter-rotated so it stays upright.</param>
        public void Set(HazardKind newKind, Color newColor, float bearingDegrees)
        {
            if (kind == newKind && color == newColor && Mathf.Abs(bearing - bearingDegrees) < 0.5f) return;
            kind = newKind;
            color = newColor;
            bearing = bearingDegrees;
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            float w = r.width, h = r.height;
            var p = ctx.painter2D;
            // Chevron pointing "up" in local space; the element is rotated to the threat bearing.
            p.strokeColor = color;
            p.lineWidth = 3f;
            p.lineJoin = LineJoin.Round;
            p.lineCap = LineCap.Round;
            p.BeginPath();
            p.MoveTo(new Vector2(w * 0.2f, h * 0.38f));
            p.LineTo(new Vector2(w * 0.5f, h * 0.12f));
            p.LineTo(new Vector2(w * 0.8f, h * 0.38f));
            p.Stroke();

            // Silhouette glyph below the chevron, counter-rotated by the bearing so it always reads upright.
            p.fillColor = color;
            var c = new Vector2(w * 0.5f, h * 0.68f);
            float s = w * 0.2f;
            float rad = -bearing * Mathf.Deg2Rad, cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            Vector2 G(float x, float y) => c + new Vector2(x * cos - y * sin, x * sin + y * cos);
            p.BeginPath();
            switch (kind)
            {
                case HazardKind.Cube:
                    p.MoveTo(G(-s, -s)); p.LineTo(G(s, -s)); p.LineTo(G(s, s)); p.LineTo(G(-s, s)); p.ClosePath();
                    p.Fill();
                    break;
                case HazardKind.HalfMoon:
                    // Screen y points down: 0°→180° clockwise is the lower half-disc; the inner arc cuts the hollow (horns up).
                    p.Arc(c, s * 1.1f, Angle.Degrees(-bearing), Angle.Degrees(180f - bearing));
                    p.Arc(G(0f, -s * 0.45f), s * 0.85f, Angle.Degrees(180f - bearing), Angle.Degrees(-bearing), ArcDirection.CounterClockwise);
                    p.ClosePath();
                    p.Fill();
                    break;
                default:
                    p.MoveTo(G(0f, -s * 1.1f)); p.LineTo(G(s, s)); p.LineTo(G(-s, s)); p.ClosePath();
                    p.Fill();
                    break;
            }
        }
    }
}
