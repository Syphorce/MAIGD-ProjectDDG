using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S03 H10: PBX-05 pulse-tile proxy geometry (Unity primitives built in code) and the per-phase telegraph look.
    /// <para><b>Hierarchy</b> under the piece: <c>PBX05_PulseTiles/H10.T.&lt;cell&gt;/{Slab, Hatch, Rim_N, Rim_S, Rim_E, Rim_W}</c> and
    /// optionally <c>PBX05_Landings/{H10.Landing.Entry, H10.Landing.Exit}</c>, all visual only, plus <c>PBX05_FloorCollider</c>: ONE solid
    /// BoxCollider under the whole grid (and landings), flush at local y = 0, so there is no internal edge at any tile seam for the
    /// CharacterController to catch on. The hit volume is NOT a collider either: the piece queries it with
    /// Physics.OverlapBox, so no trigger is added that other raycasts could hit.</para>
    /// <para><b>Materials</b> are created at runtime only (URP Unlit / Lit found with Shader.Find, procedural dash and hatch
    /// textures, HideFlags.DontSave). In Edit Mode the built children keep Unity's default material, so a baked prefab never
    /// references a non-asset material. Per-tile colour goes through MaterialPropertyBlocks.</para>
    /// <para><b>Cue colours</b> (cue sheet 06 §1.1/§2.1; chosen to avoid every existing cannon cue colour, see REPORT):
    /// neutral #8A86A8 (Idle, no pattern = safe), danger red #E5484D (Preview dashed rim 60 %, Warning dashed rim pulsing 2 Hz
    /// ±25 % + static red/black hatch), Active = red slab + bright hatch lifted 4 cm + white rim, Cooldown = red fades to neutral
    /// over 0.4 s. No yellow/amber (Linear cannon plate), teal (Half Moon) or magenta (Cone); purple stays branding only.</para>
    /// </summary>
    public sealed class PulseFloorProxy
    {
        public const string TilesRootName = "PBX05_PulseTiles";
        public const string LandingsRootName = "PBX05_Landings";
        public const string TilePrefix = "H10.T.";

        public static readonly Color Neutral = new Color(0x8A / 255f, 0x86 / 255f, 0xA8 / 255f, 1f);     // #8A86A8
        public static readonly Color DangerRed = new Color(0xE5 / 255f, 0x48 / 255f, 0x4D / 255f, 1f);   // #E5484D
        public static readonly Color HotRim = new Color(1f, 0.96f, 0.96f, 1f);
        public static readonly Color NearBlack = new Color(0x1A / 255f, 0x14 / 255f, 0x16 / 255f, 1f);

        const float RimWidth = 0.12f, RimHeight = 0.02f, HatchY = 0.006f, ActiveLift = 0.04f, CooldownFade = 0.4f;
        const float PreviewBrightness = 0.6f, WarningHatchTint = 0.75f, PulseHz = 2f, PulseDepth = 0.25f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        sealed class Tile
        {
            public Renderer slab, hatch;
            public Renderer[] rims = new Renderer[4];
            public Transform hatchT;
        }

        sealed class GroupState
        {
            public PulseFloorPhase phase = (PulseFloorPhase)(-1);
            public float lastKey = -1f;
        }

        readonly Transform owner;
        readonly List<Tile> tiles = new List<Tile>();
        readonly List<List<Tile>> groupTiles = new List<List<Tile>>();
        readonly List<GroupState> groupStates = new List<GroupState>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        Material slabMat, rimMat, hatchMat;
        Texture2D dashTex, hatchTex;

        public int TileCount { get { return tiles.Count; } }

        public PulseFloorProxy(Transform owner) { this.owner = owner; }

        // ---- building (Edit Mode or Play Mode; idempotent) --------------------------------------------------------

        /// <summary>
        /// Creates every missing child for the grid. Existing children are reused (positions/scales are re-applied so they always
        /// match the parameters). Tiles that are no longer in the grid (e.g. after a size change) are deactivated, not deleted.
        /// Returns the number of objects created.
        /// </summary>
        public static int Build(Transform owner, PulseFloorGrid grid, float thickness, bool landings, float landingDepth)
        {
            return Build(owner, grid, thickness, landings, landingDepth, true);
        }

        /// <summary>
        /// <paramref name="singleFloorCollider"/> true (default): ONE BoxCollider (<see cref="FloorColliderName"/>) spans the whole
        /// grid, plus the landings when they are built, and the tile and landing primitives are visual only. A separate box per 2 m
        /// tile leaves an internal edge at every seam, and the player's CharacterController can catch on it. In the S03 H10_02 run on
        /// 2026-11-19, a Light push toward +x stopped at x = 1.92 (0.08 m before the B4|B5 seam at x = 2.0) while its +z part completed.
        /// False: H10 adds no floor collision; the module must provide one continuous floor under the grid.
        /// </summary>
        public static int Build(Transform owner, PulseFloorGrid grid, float thickness, bool landings, float landingDepth, bool singleFloorCollider)
        {
            int created = 0;
            var root = Child(owner, TilesRootName, ref created);
            float T = (float)grid.TileSize;
            var wanted = new HashSet<string>();
            for (int r = 0; r < grid.Rows; r++)
                for (int c = 0; c < grid.Columns; c++)
                {
                    if (!grid.IsTile(r, c)) continue;
                    string name = TilePrefix + PulseFloorGrid.CellName(r, c);
                    wanted.Add(name);
                    var tile = Child(root, name, ref created);
                    double x, z;
                    grid.CellCenter(r, c, out x, out z);
                    tile.localPosition = new Vector3((float)x, 0f, (float)z);
                    tile.localRotation = Quaternion.identity;
                    tile.localScale = Vector3.one;
                    if (!tile.gameObject.activeSelf) tile.gameObject.SetActive(true);

                    var slab = Primitive(tile, "Slab", PrimitiveType.Cube, false, ref created);   // visual only: collision = FloorColliderName
                    slab.localPosition = new Vector3(0f, -thickness * 0.5f, 0f);
                    slab.localScale = new Vector3(T, thickness, T);

                    var hatch = Primitive(tile, "Hatch", PrimitiveType.Quad, false, ref created);
                    hatch.localPosition = new Vector3(0f, HatchY, 0f);
                    hatch.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    hatch.localScale = new Vector3(T - 2f * RimWidth, T - 2f * RimWidth, 1f);

                    float o = T * 0.5f - RimWidth * 0.5f;
                    Rim(tile, "Rim_N", new Vector3(0f, RimHeight * 0.5f, o), 0f, T, ref created);
                    Rim(tile, "Rim_S", new Vector3(0f, RimHeight * 0.5f, -o), 0f, T, ref created);
                    Rim(tile, "Rim_E", new Vector3(o, RimHeight * 0.5f, 0f), 90f, T, ref created);
                    Rim(tile, "Rim_W", new Vector3(-o, RimHeight * 0.5f, 0f), 90f, T, ref created);
                }
            for (int i = 0; i < root.childCount; i++)
            {
                var ch = root.GetChild(i);
                if (ch.name.StartsWith(TilePrefix) && !wanted.Contains(ch.name) && ch.gameObject.activeSelf)
                {
                    ch.gameObject.SetActive(false);
                    Debug.LogWarning("[H10] " + owner.name + ": tile " + ch.name + " is not in the current grid; deactivated (not deleted).", owner);
                }
            }

            var lroot = owner.Find(LandingsRootName);
            if (landings)
            {
                if (lroot == null) lroot = Child(owner, LandingsRootName, ref created);
                if (!lroot.gameObject.activeSelf) lroot.gameObject.SetActive(true);
                float W = (float)grid.Width, D = (float)grid.Depth;
                var e = Primitive(lroot, "H10.Landing.Entry", PrimitiveType.Cube, false, ref created);
                e.localPosition = new Vector3(0f, -thickness * 0.5f, -landingDepth * 0.5f);
                e.localScale = new Vector3(W, thickness, landingDepth);
                var x2 = Primitive(lroot, "H10.Landing.Exit", PrimitiveType.Cube, false, ref created);
                x2.localPosition = new Vector3(0f, -thickness * 0.5f, D + landingDepth * 0.5f);
                x2.localScale = new Vector3(W, thickness, landingDepth);
            }
            else if (lroot != null && lroot.gameObject.activeSelf) lroot.gameObject.SetActive(false);

            // The walkable collision: one seamless box (no renderer), top flush at local y = 0.
            var floor = owner.Find(FloorColliderName);
            if (singleFloorCollider)
            {
                if (floor == null) floor = Child(owner, FloorColliderName, ref created);
                if (!floor.gameObject.activeSelf) floor.gameObject.SetActive(true);
                floor.localPosition = Vector3.zero; floor.localRotation = Quaternion.identity; floor.localScale = Vector3.one;
                var box = floor.GetComponent<BoxCollider>();
                if (box == null) box = floor.gameObject.AddComponent<BoxCollider>();
                box.isTrigger = false;
                float W = (float)grid.Width, D = (float)grid.Depth, L = landings ? landingDepth : 0f;
                box.size = new Vector3(W, thickness, D + 2f * L);
                box.center = new Vector3(0f, -thickness * 0.5f, D * 0.5f);
            }
            else if (floor != null && floor.gameObject.activeSelf) floor.gameObject.SetActive(false);
            return created;
        }

        /// <summary>Child holding the single walkable BoxCollider (grid + landings).</summary>
        public const string FloorColliderName = "PBX05_FloorCollider";

        static Transform Child(Transform parent, string name, ref int created)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            created++;
            return go.transform;
        }

        static Transform Primitive(Transform parent, string name, PrimitiveType type, bool keepCollider, ref int created)
        {
            var t = parent.Find(name);
            if (t == null)
            {
                var go = GameObject.CreatePrimitive(type);
                go.name = name;
                go.transform.SetParent(parent, false);
                t = go.transform;
                created++;
            }
            var col = t.GetComponent<Collider>();
            // Immediate even in Play Mode: a decorative collider must not exist for even one physics step (motor ground rays).
            if (!keepCollider && col != null) Object.DestroyImmediate(col);
            if (keepCollider && col != null) col.isTrigger = false;
            return t;
        }

        static void Rim(Transform tile, string name, Vector3 pos, float yaw, float T, ref int created)
        {
            var r = Primitive(tile, name, PrimitiveType.Cube, false, ref created);
            r.localPosition = pos;
            r.localRotation = Quaternion.Euler(0f, yaw, 0f);
            r.localScale = new Vector3(T, RimHeight, RimWidth);
        }

        static void DestroyProper(Object o)
        {
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }

        // ---- runtime binding and presentation ---------------------------------------------------------------------

        /// <summary>Finds the tile renderers for the grid (call after <see cref="Build"/>). Play Mode: applies runtime materials.</summary>
        public void Bind(PulseFloorGrid grid)
        {
            tiles.Clear(); groupTiles.Clear(); groupStates.Clear();
            for (int g = 0; g < grid.GroupCount; g++) { groupTiles.Add(new List<Tile>()); groupStates.Add(new GroupState()); }
            if (Application.isPlaying) EnsureMaterials();
            var root = owner.Find(TilesRootName);
            if (root == null) return;
            for (int r = 0; r < grid.Rows; r++)
                for (int c = 0; c < grid.Columns; c++)
                {
                    int g = grid.GroupOf(r, c);
                    if (g < 0) continue;
                    var tt = root.Find(TilePrefix + PulseFloorGrid.CellName(r, c));
                    if (tt == null) continue;
                    var tile = new Tile();
                    tile.slab = R(tt, "Slab");
                    var h = tt.Find("Hatch");
                    tile.hatchT = h;
                    tile.hatch = h != null ? h.GetComponent<Renderer>() : null;
                    tile.rims[0] = R(tt, "Rim_N"); tile.rims[1] = R(tt, "Rim_S"); tile.rims[2] = R(tt, "Rim_E"); tile.rims[3] = R(tt, "Rim_W");
                    if (slabMat != null && tile.slab != null) tile.slab.sharedMaterial = slabMat;
                    if (hatchMat != null && tile.hatch != null) tile.hatch.sharedMaterial = hatchMat;
                    if (rimMat != null) foreach (var rr in tile.rims) if (rr != null) rr.sharedMaterial = rimMat;
                    tiles.Add(tile);
                    groupTiles[g].Add(tile);
                }
            if (Application.isPlaying && slabMat != null)
            {
                var lroot = owner.Find(LandingsRootName);
                if (lroot != null) foreach (var lr in lroot.GetComponentsInChildren<Renderer>(true)) lr.sharedMaterial = slabMat;
            }
            AllIdle();
        }

        static Renderer R(Transform t, string name) { var c = t.Find(name); return c != null ? c.GetComponent<Renderer>() : null; }

        void EnsureMaterials()
        {
            if (slabMat != null) return;
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (lit != null) slabMat = new Material(lit) { name = "H10_Slab_Runtime", hideFlags = HideFlags.DontSave };
            if (unlit != null)
            {
                dashTex = MakeDash();
                hatchTex = MakeHatch();
                rimMat = new Material(unlit) { name = "H10_RimDash_Runtime", hideFlags = HideFlags.DontSave };
                rimMat.SetTexture("_BaseMap", dashTex);
                rimMat.SetTextureScale("_BaseMap", new Vector2(5f, 1f));
                hatchMat = new Material(unlit) { name = "H10_Hatch_Runtime", hideFlags = HideFlags.DontSave };
                hatchMat.SetTexture("_BaseMap", hatchTex);
                hatchMat.SetTextureScale("_BaseMap", new Vector2(3f, 3f));
            }
        }

        static Texture2D MakeDash()
        {
            var t = new Texture2D(32, 4, TextureFormat.RGBA32, false) { name = "H10_Dash", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            for (int x = 0; x < 32; x++) for (int y = 0; y < 4; y++) t.SetPixel(x, y, x < 20 ? Color.white : new Color(0.12f, 0.12f, 0.12f, 1f));
            t.Apply(false, false);
            return t;
        }

        static Texture2D MakeHatch()
        {
            var t = new Texture2D(64, 64, TextureFormat.RGBA32, false) { name = "H10_Hatch", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            for (int x = 0; x < 64; x++) for (int y = 0; y < 64; y++) t.SetPixel(x, y, ((x + y) % 32) < 16 ? DangerRed : NearBlack);   // 45° stripes
            t.Apply(false, false);
            return t;
        }

        public void Dispose()
        {
            Kill(slabMat); Kill(rimMat); Kill(hatchMat); Kill(dashTex); Kill(hatchTex);
            slabMat = rimMat = hatchMat = null; dashTex = hatchTex = null;
        }

        static void Kill(Object o) { if (o != null) DestroyProper(o); }

        /// <summary>Every tile neutral, hatch and rims hidden (reset, disarm, invalid configuration).</summary>
        public void AllIdle()
        {
            foreach (var t in tiles) Paint(t, PulseFloorPhase.Idle, 0f, false);
            foreach (var s in groupStates) { s.phase = PulseFloorPhase.Idle; s.lastKey = -1f; }
        }

        /// <summary>Applies one group's look. Animated phases (Warning pulse, Cooldown fade) repaint each call; others only on change.</summary>
        public void SetGroup(int group, PulseFloorPhase phase, float secondsInPhase, bool reduceFlashing)
        {
            if (group < 0 || group >= groupTiles.Count) return;
            var s = groupStates[group];
            bool animated = (phase == PulseFloorPhase.Warning && !reduceFlashing) || (phase == PulseFloorPhase.Cooldown && secondsInPhase <= CooldownFade + 0.05f);
            float key = animated ? secondsInPhase : 0f;
            if (s.phase == phase && !animated && s.lastKey == key) return;
            s.phase = phase; s.lastKey = key;
            foreach (var t in groupTiles[group]) Paint(t, phase, secondsInPhase, reduceFlashing);
        }

        void Paint(Tile t, PulseFloorPhase phase, float sec, bool reduceFlashing)
        {
            Color slab = Neutral, rim = DangerRed, hatchTint = Color.white;
            bool rimOn = false, hatchOn = false;
            float hatchY = HatchY;
            switch (phase)
            {
                case PulseFloorPhase.Preview:
                    rimOn = true; rim = Scale(DangerRed, PreviewBrightness);
                    break;
                case PulseFloorPhase.Warning:
                    rimOn = true; hatchOn = true;
                    float pulse = reduceFlashing ? 1f : 1f + PulseDepth * Mathf.Sin(2f * Mathf.PI * PulseHz * sec);   // smooth sine, ≤ 2 Hz (06 §1.3)
                    rim = Scale(DangerRed, Mathf.Clamp01(pulse * 0.8f));
                    hatchTint = Scale(Color.white, WarningHatchTint);
                    break;
                case PulseFloorPhase.Active:
                    rimOn = true; hatchOn = true; rim = HotRim; slab = DangerRed; hatchY = HatchY + ActiveLift;
                    break;
                case PulseFloorPhase.Cooldown:
                    float k = Mathf.Clamp01(sec / CooldownFade);
                    slab = Color.Lerp(DangerRed, Neutral, k);
                    hatchOn = k < 1f;
                    hatchTint = Scale(Color.white, Mathf.Lerp(WarningHatchTint, 0.3f, k));
                    break;
            }
            Tint(t.slab, slab, true);
            foreach (var r in t.rims) Tint(r, rim, rimOn);
            Tint(t.hatch, hatchTint, hatchOn);
            if (t.hatchT != null) { var p = t.hatchT.localPosition; if (!Mathf.Approximately(p.y, hatchY)) { p.y = hatchY; t.hatchT.localPosition = p; } }
        }

        void Tint(Renderer r, Color c, bool on)
        {
            if (r == null) return;
            if (r.enabled != on) r.enabled = on;
            if (!on) return;
            r.GetPropertyBlock(block);
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            r.SetPropertyBlock(block);
        }

        static Color Scale(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, 1f); }
    }
}
