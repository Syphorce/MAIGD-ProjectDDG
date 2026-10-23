using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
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
            HazardGlyphs.Draw(p, kind, new Vector2(w * 0.5f, h * 0.68f), w * 0.2f, -bearing, color, filled: true);
        }
    }

    /// <summary>
    /// The one set of hazard silhouettes used on the HUD (edge arrows) and the tactical map, so a family reads
    /// the same everywhere and without color: square = Cube, crescent (horns up) = Half-Moon, triangle = Cone.
    /// </summary>
    public static class HazardGlyphs
    {
        /// <param name="halfSize">Roughly half the glyph's width, in pixels.</param>
        /// <param name="rotationDegrees">Clockwise screen rotation (used to keep glyphs upright inside a rotated element).</param>
        /// <param name="filled">Filled for live hazards; outlined for pending warnings.</param>
        public static void Draw(Painter2D p, HazardKind kind, Vector2 c, float halfSize, float rotationDegrees, Color color,
                                bool filled, float lineWidth = 1.5f)
        {
            float s = halfSize;
            float rad = rotationDegrees * Mathf.Deg2Rad, cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            Vector2 G(float x, float y) => c + new Vector2(x * cos - y * sin, x * sin + y * cos);
            p.fillColor = color;
            p.strokeColor = color;
            p.lineWidth = lineWidth;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            switch (kind)
            {
                case HazardKind.Cube:
                    p.MoveTo(G(-s, -s)); p.LineTo(G(s, -s)); p.LineTo(G(s, s)); p.LineTo(G(-s, s)); p.ClosePath();
                    break;
                case HazardKind.HalfMoon:
                    // Screen y points down: 0°→180° clockwise is the lower half-disc; the inner arc cuts the hollow (horns up).
                    p.Arc(c, s * 1.1f, Angle.Degrees(rotationDegrees), Angle.Degrees(180f + rotationDegrees));
                    p.Arc(G(0f, -s * 0.45f), s * 0.85f, Angle.Degrees(180f + rotationDegrees), Angle.Degrees(rotationDegrees), ArcDirection.CounterClockwise);
                    p.ClosePath();
                    break;
                default:
                    p.MoveTo(G(0f, -s * 1.1f)); p.LineTo(G(s, s)); p.LineTo(G(-s, s)); p.ClosePath();
                    break;
            }
            if (filled) p.Fill();
            else p.Stroke();
        }
    }
}
