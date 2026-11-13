using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// TEMP / experimental (TNC sandbox HUD map, 2026-11-13). A scene-local map area for <see cref="TacticalMapPresenter"/>:
    /// when a presenter has one, it draws a north-up rectangle of <see cref="worldBounds"/> instead of the circular arena map.
    ///
    /// The background is baked from the scene's own colliders by straight-down raycasts on a grid (one per
    /// <see cref="cellSize"/>), so it always shows the layout that is loaded — there is no stored image to go stale and no
    /// map camera. Each cell is coloured by what the player would stand on there: ground tier, a step up, a raised platform
    /// (by height band), a wall or steep face, or nothing. Edges where the height changes by more than a step are darkened so
    /// barriers read as lines. Colliders decide the picture, not meshes: decoration without colliders does not appear, and
    /// invisible blockers do. A roof hides what is under it (single top-down sample).
    ///
    /// Read-only with respect to gameplay: it only raycasts once (on Awake, or when <see cref="Bake"/> is called).
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class SceneMapDefinition : MonoBehaviour
    {
        [Tooltip("Mapped world area: X = min world X, Y = min world Z, W = size along X, H = size along Z (metres).")]
        public Rect worldBounds = new Rect(-17f, -24f, 68f, 68f);
        [Tooltip("Grid spacing of the bake, metres. Smaller = sharper map, longer bake (cells = (W/cell)·(H/cell)).")]
        [Range(0.1f, 1f)] public float cellSize = 0.25f;
        [Tooltip("World Y of the main ground tier (height bands are measured from here).")]
        public float groundHeight = 0f;
        [Tooltip("Rays start at this world Y and go straight down.")]
        public float bakeTopY = 40f;
        [Tooltip("Rays stop this far below the ground; anything lower shows as 'no floor'.")]
        public float bakeDepth = 12f;
        [Tooltip("A neighbour this much higher or lower is drawn as a barrier edge (the controller's step is 0.3 m).")]
        public float stepHeight = 0.3f;
        [Tooltip("Surfaces steeper than this (degrees) are drawn as walls. TEMP: matches the staging walkable slope (72).")]
        [Range(10f, 89f)] public float walkableSlopeDegrees = 72f;
        [Tooltip("Upper edges of the raised-platform height bands above the ground, metres (TEMP: GDA-001 tier targets 0.75 / 1.5 / 2.25).")]
        public float[] heightBands = { 0.75f, 1.5f, 2.25f };
        [Tooltip("Objects whose colliders are ignored by the bake (the player, objective props).")]
        public List<Transform> ignoreRoots = new List<Transform>();
        public bool bakeOnAwake = true;

        // Palette (legend in the presenter). Ground is a mid grey so yellow/teal markers stay readable on top.
        public static readonly Color VoidColor = new Color(0.03f, 0.03f, 0.04f, 0.85f);
        public static readonly Color GroundColor = new Color(0.36f, 0.37f, 0.40f, 0.92f);
        public static readonly Color WallColor = new Color(0.10f, 0.10f, 0.12f, 0.95f);
        public static readonly Color EdgeColor = new Color(0.05f, 0.05f, 0.06f, 0.95f);
        static readonly Color[] BandColors =
        {
            new Color(0.47f, 0.48f, 0.52f, 0.92f), // up to band[0] (low step-ups, Normal-tier jumps)
            new Color(0.56f, 0.57f, 0.62f, 0.92f), // up to band[1]
            new Color(0.66f, 0.67f, 0.72f, 0.92f), // up to band[2]
            new Color(0.78f, 0.79f, 0.84f, 0.92f), // above the last band
        };
        public static Color BandColor(int i) => BandColors[Mathf.Clamp(i, 0, BandColors.Length - 1)];

        public enum CellKind : byte { Void, Ground, Raised, Wall }

        public Texture2D Texture { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public float LastBakeMilliseconds { get; private set; }
        public int BakeCount { get; private set; }
        float[] heights;
        CellKind[] kinds;

        void Awake() { if (bakeOnAwake) Bake(); }

        void OnDestroy() { if (Texture != null) Destroy(Texture); }

        public bool IsBaked => Texture != null;

        /// <summary>Cell index of a world position, or false outside the bounds.</summary>
        public bool TryCell(Vector3 world, out int x, out int y)
        {
            x = Mathf.FloorToInt((world.x - worldBounds.xMin) / cellSize);
            y = Mathf.FloorToInt((world.z - worldBounds.yMin) / cellSize);
            return heights != null && x >= 0 && y >= 0 && x < Width && y < Height;
        }

        public Vector3 CellCenter(int x, int y) =>
            new Vector3(worldBounds.xMin + (x + 0.5f) * cellSize, HeightAt(x, y), worldBounds.yMin + (y + 0.5f) * cellSize);

        public float HeightAt(int x, int y) => heights[y * Width + x];
        public CellKind KindAt(int x, int y) => kinds[y * Width + x];

        /// <summary>Raycasts the grid and rebuilds <see cref="Texture"/>. Call again after moving geometry at runtime.</summary>
        public void Bake()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Width = Mathf.Max(1, Mathf.CeilToInt(worldBounds.width / cellSize));
            Height = Mathf.Max(1, Mathf.CeilToInt(worldBounds.height / cellSize));
            heights = new float[Width * Height];
            kinds = new CellKind[Width * Height];
            float minNormalY = Mathf.Cos(walkableSlopeDegrees * Mathf.Deg2Rad);
            float dist = bakeTopY - (groundHeight - bakeDepth);
            var hits = new RaycastHit[16];

            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var origin = new Vector3(worldBounds.xMin + (x + 0.5f) * cellSize, bakeTopY, worldBounds.yMin + (y + 0.5f) * cellSize);
                int n = Physics.RaycastNonAlloc(origin, Vector3.down, hits, dist, ~0, QueryTriggerInteraction.Ignore);
                int best = -1;
                for (int i = 0; i < n; i++)
                {
                    if (Ignored(hits[i].collider.transform)) continue;
                    if (best < 0 || hits[i].point.y > hits[best].point.y) best = i;
                }
                int k = y * Width + x;
                if (best < 0) { kinds[k] = CellKind.Void; heights[k] = float.NegativeInfinity; continue; }
                heights[k] = hits[best].point.y;
                float rise = heights[k] - groundHeight;
                if (hits[best].normal.y < minNormalY) kinds[k] = CellKind.Wall;
                else kinds[k] = rise <= stepHeight && rise >= -stepHeight ? CellKind.Ground : CellKind.Raised;
            }

            var px = new Color[Width * Height];
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int k = y * Width + x;
                Color c;
                switch (kinds[k])
                {
                    case CellKind.Void: c = VoidColor; break;
                    case CellKind.Wall: c = WallColor; break;
                    case CellKind.Ground: c = GroundColor; break;
                    default: c = BandColor(BandIndex(heights[k] - groundHeight)); break;
                }
                if (kinds[k] != CellKind.Void && IsEdge(x, y)) c = EdgeColor;
                px[k] = c;
            }
            if (Texture != null) Destroy(Texture);
            // Row 0 = min Z; Texture2D row 0 is the bottom when drawn as a UI background, so world +Z ends up at the top.
            Texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
            {
                name = "SceneMap (baked)",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            Texture.SetPixels(px);
            Texture.Apply(false, false);
            LastBakeMilliseconds = (float)sw.Elapsed.TotalMilliseconds;
            BakeCount++;
        }

        public int BandIndex(float rise)
        {
            for (int i = 0; i < heightBands.Length; i++) if (rise <= heightBands[i]) return i;
            return heightBands.Length;
        }

        bool IsEdge(int x, int y)
        {
            float h = heights[y * Width + x];
            return Differs(h, x + 1, y) || Differs(h, x - 1, y) || Differs(h, x, y + 1) || Differs(h, x, y - 1);
        }

        bool Differs(float h, int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return false;
            float o = heights[y * Width + x];
            if (float.IsNegativeInfinity(o)) return true;
            return Mathf.Abs(o - h) > stepHeight;
        }

        bool Ignored(Transform t)
        {
            foreach (var r in ignoreRoots) if (r != null && t.IsChildOf(r)) return true;
            return false;
        }
    }
}
