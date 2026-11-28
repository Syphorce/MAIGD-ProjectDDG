using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6-R02 WP-03 presenter B1 - H10 Pulse Floor, "light-up game board" (spec section 3.B1).
    /// <para><b>Reads only:</b> <c>PulseFloorPiece.Grid</c> / <c>GroupAt</c> / <c>GroupPhase</c> / <c>Schedule.TicksInPhase</c> /
    /// <c>reduceFlashing</c> (PulseFloorPiece.cs:206-207, 788, 790, 153; PulseFloorSchedule.cs:305) and the public grid fields
    /// (pattern, columns, rows, tileSize, blockedCells, customRows, tileThickness: PulseFloorPiece.cs:65-75, 148) to build the grid in
    /// Edit Mode with <c>PulseFloorGrid.Create</c> exactly as the piece does (PulseFloorPiece.cs:297). <c>CueRaised</c> is subscribed
    /// (symmetrical) only to count cues; the drive polls <c>GroupPhase</c> every frame.</para>
    /// <para><b>Shell</b> <c>TNC_Shell_PulseFloor</c> under the piece, one <c>TNC_Tile_&lt;cell&gt;</c> per tile at the proxy tile centre
    /// (grid.CellCenter, top of the floor = piece local y 0, PulseFloorProxy.cs:96-104). Parts: Base (iron, the old slab volume),
    /// Frame (one merged bevel mesh), Inset (smoked glass / iron grate), overlays Edge (outline), Fill (solid), Hatch (diagonal),
    /// Grille (merged bars, lifts 0.04 m while Active like the proxy hatch, PulseFloorProxy.cs:32,322). Tops ≤ +0.01 m. No colliders
    /// (H10 has none; the module floor is the walkable surface). One point Light per group at its cell centroid.</para>
    /// <para><b>Concealed</b> (re-hidden every LateUpdate, because PulseFloorProxy.Tint toggles renderer.enabled on Hatch/Rims and
    /// re-enables Slab on every repaint, PulseFloorProxy.cs:331-346, and Bind reassigns materials on reset, :207-239):
    /// <c>PBX05_PulseTiles/H10.T.&lt;cell&gt;/{Slab, Hatch, Rim_N, Rim_S, Rim_E, Rim_W}</c>. Nothing is resized or moved.</para>
    /// <para><b>State table</b> (per tile, from its group's phase): Idle = frame + dark glass only; Preview = thin red outline (60 %);
    /// Warning = red outline + red hatch, pulsing ≤ 2 Hz (steady when reduced motion or <c>reduceFlashing</c>); Active = full red fill,
    /// white-hot outline, grille lifted 0.04 m, light bright; Cooldown = fill fades red -> dark glass over the cooldown time, light fades.</para>
    /// <para><b>Tunables (manifest fields, valid ranges)</b>: <c>treatment</c> enum {GameBoardGlass, IronGrate} (Build);
    /// <c>accentIntensity</c> 0.25..3; <c>lightIntensity</c> 0..8; <c>lightRange</c> 1..12; <c>groupLightsOn</c> bool (Build);
    /// <c>frameWidth</c> 0.06..0.2 m (Build); <c>grilleBars</c> 0..8 (Build); <c>forceReducedMotion</c> bool.</para>
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [AddComponentMenu("TNC/StyleKit/Pulse Floor Presenter")]
    public sealed class TncPulseFloorPresenter : MonoBehaviour
    {
        public enum Treatment { GameBoardGlass = 0, IronGrate = 1 }

        public const string ShellName = "TNC_Shell_PulseFloor";
        const float GrilleRestY = 0.008f, ActiveLift = 0.04f, PulseHz = 2f;

        [Header("References")]
        public TncShellKit kit;
        public PulseFloorPiece floor;

        [Header("Tunables (manifest)")]
        public Treatment treatment = Treatment.GameBoardGlass;
        [Range(0.25f, 3f)] public float accentIntensity = 1f;
        [Range(0f, 8f)] public float lightIntensity = 2f;
        [Range(1f, 12f)] public float lightRange = 5f;
        public bool groupLightsOn = true;
        [Range(0.06f, 0.2f)] public float frameWidth = 0.12f;
        [Range(0, 8)] public int grilleBars = 4;
        public bool forceReducedMotion;

        [Header("Built parts (written by Build)")]
        [SerializeField] GameObject shellRoot;
        [SerializeField] List<string> tileCells = new List<string>();
        [SerializeField] List<int> tileRows = new List<int>();
        [SerializeField] List<int> tileCols = new List<int>();
        [SerializeField] List<int> tileGroups = new List<int>();
        [SerializeField] List<Renderer> edges = new List<Renderer>();
        [SerializeField] List<Renderer> fills = new List<Renderer>();
        [SerializeField] List<Renderer> hatches = new List<Renderer>();
        [SerializeField] List<Transform> grilles = new List<Transform>();
        [SerializeField] List<Light> groupLights = new List<Light>();
        [SerializeField] List<Renderer> concealed = new List<Renderer>();
        [SerializeField] List<Mesh> generatedMeshes = new List<Mesh>();
        [SerializeField] int missingAssets;

        // ---- QA receipts ----------------------------------------------------------------------------------------------
        public bool Bound { get; private set; }
        public int TileCount { get { return tileCells.Count; } }
        public int GroupCount { get { return groupLights.Count; } }
        public int ReHides { get; private set; }
        public int GreyboxHidden { get { return TncPresentCommon.CountHidden(concealed); } }
        public int ConcealedCount { get { return concealed.Count; } }
        public int ShellCount { get { return TncPresentCommon.CountRenderers(shellRoot); } }
        public int ShellColliders { get { return TncPresentCommon.CountColliders(shellRoot); } }
        public int MissingAssets { get { return missingAssets; } }
        public int CuesSeen { get; private set; }
        public int PhaseChangesShown { get; private set; }
        public bool ReducedShown { get; private set; }
        public int Subscriptions { get; private set; }
        /// <summary>Phase shown for group g (Idle when unbound / out of range).</summary>
        public PulseFloorPhase StateShown(int g) { return shown != null && g >= 0 && g < shown.Length ? shown[g] : PulseFloorPhase.Idle; }
        public string LastBuild { get; private set; } = "";

        MaterialPropertyBlock mpb;
        TncTintGroup[] gEdge, gFill, gHatch;
        Transform[][] gGrille;
        PulseFloorPhase[] shown;
        PulseFloorPiece subscribed;
        bool lastReduced;

        void OnValidate() { ClampTunables(); }

        public void ClampTunables()
        {
            accentIntensity = Mathf.Clamp(accentIntensity, 0.25f, 3f);
            lightIntensity = Mathf.Clamp(lightIntensity, 0f, 8f);
            lightRange = Mathf.Clamp(lightRange, 1f, 12f);
            frameWidth = Mathf.Clamp(frameWidth, 0.06f, 0.2f);
            grilleBars = Mathf.Clamp(grilleBars, 0, 8);
        }

        // =================================================================================================================
        // Build / Clear
        // =================================================================================================================

        public int Build()
        {
            ClampTunables();
            if (floor == null) floor = GetComponentInParent<PulseFloorPiece>();
            if (kit == null || floor == null) { LastBuild = "skipped: " + (kit == null ? "kit missing" : "floor missing"); return 0; }
            string err;
            var grid = floor.Grid ?? PulseFloorGrid.Create(floor.pattern, floor.columns, floor.rows, floor.tileSize, floor.blockedCells, floor.customRows, out err);
            if (grid == null) { LastBuild = "skipped: invalid grid"; return 0; }
            Clear();
            missingAssets = 0;
            var cache = new TncMeshCache();
            var root = TncPresentCommon.NewRoot(floor.transform, ShellName);
            shellRoot = root.gameObject;
            float T = (float)grid.TileSize, thick = Mathf.Max(0.05f, floor.tileThickness), fw = frameWidth, inner = T - 2f * fw;
            int parts = 0;

            // shared meshes (one per Build)
            var baseMesh = cache.Box(new Vector3(T, thick, T), kit.uvPerMetre);
            float fh = 0.03f, fy = 0.006f - fh * 0.5f;    // frame top at +0.006
            var frameMesh = cache.BoxSet(new[]
            {
                new Bounds(new Vector3(0f, fy, T * 0.5f - fw * 0.5f), new Vector3(T, fh, fw)),
                new Bounds(new Vector3(0f, fy, -T * 0.5f + fw * 0.5f), new Vector3(T, fh, fw)),
                new Bounds(new Vector3(T * 0.5f - fw * 0.5f, fy, 0f), new Vector3(fw, fh, inner)),
                new Bounds(new Vector3(-T * 0.5f + fw * 0.5f, fy, 0f), new Vector3(fw, fh, inner)),
            }, 2f, "TNC_H10_Frame");
            Mesh grilleMesh = null;
            if (grilleBars > 0)
            {
                var bars = new List<Bounds>();
                for (int b = 0; b < grilleBars; b++)
                {
                    float z = -inner * 0.5f + inner * (b + 0.5f) / grilleBars;
                    bars.Add(new Bounds(new Vector3(0f, 0f, z), new Vector3(inner - 0.04f, 0.012f, 0.035f)));
                }
                grilleMesh = cache.BoxSet(bars, 2f, "TNC_H10_Grille");
            }
            var frameMat = treatment == Treatment.GameBoardGlass ? kit.gunmetal : kit.iron;
            var insetMat = treatment == Treatment.GameBoardGlass ? kit.smokedGlass : kit.iron;
            var flat = Quaternion.Euler(90f, 0f, 0f);

            tileCells.Clear(); tileRows.Clear(); tileCols.Clear(); tileGroups.Clear();
            edges.Clear(); fills.Clear(); hatches.Clear(); grilles.Clear(); groupLights.Clear();
            var sum = new Vector3[grid.GroupCount];
            var cnt = new int[grid.GroupCount];
            for (int r = 0; r < grid.Rows; r++)
                for (int c = 0; c < grid.Columns; c++)
                {
                    int g = grid.GroupOf(r, c);
                    if (g < 0) continue;
                    string cell = PulseFloorGrid.CellName(r, c);
                    double x, z;
                    grid.CellCenter(r, c, out x, out z);
                    var tile = TncPresentCommon.Group(root, "TNC_Tile_" + cell, new Vector3((float)x, 0f, (float)z), Quaternion.identity);
                    sum[g] += tile.localPosition; cnt[g]++;
                    parts += Count(TncPresentCommon.Part(tile, "Base", baseMesh, kit.iron, new Vector3(0f, -thick * 0.5f - 0.001f, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.Off));
                    parts += Count(TncPresentCommon.Part(tile, "Frame", frameMesh, frameMat, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off));
                    parts += Count(TncPresentCommon.Part(tile, "Inset", kit.Quad, insetMat, new Vector3(0f, 0.002f, 0f), flat, new Vector3(inner, inner, 1f), ShadowCastingMode.Off));
                    var fill = TncPresentCommon.Part(tile, "Fill", kit.Quad, kit.accent, new Vector3(0f, 0.003f, 0f), flat, new Vector3(inner, inner, 1f), ShadowCastingMode.Off, false);
                    var edge = TncPresentCommon.Part(tile, "Edge", kit.Quad, kit.outlineOverlay, new Vector3(0f, 0.004f, 0f), flat, new Vector3(T - 0.02f, T - 0.02f, 1f), ShadowCastingMode.Off, false);
                    var hatch = TncPresentCommon.Part(tile, "Hatch", kit.Quad, kit.hatchOverlay, new Vector3(0f, 0.005f, 0f), flat, new Vector3(inner, inner, 1f), ShadowCastingMode.Off, false);
                    Transform grille = null;
                    if (grilleMesh != null)
                    {
                        var gr = TncPresentCommon.Part(tile, "Grille", grilleMesh, frameMat, new Vector3(0f, GrilleRestY, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.Off);
                        if (gr != null) { grille = gr.transform; parts++; } else missingAssets++;
                    }
                    parts += Count(fill) + Count(edge) + Count(hatch);
                    if (fill != null) fill.enabled = false;
                    if (edge != null) edge.enabled = false;
                    if (hatch != null) hatch.enabled = false;
                    tileCells.Add(cell); tileRows.Add(r); tileCols.Add(c); tileGroups.Add(g);
                    edges.Add(edge); fills.Add(fill); hatches.Add(hatch); grilles.Add(grille);
                }

            for (int g = 0; g < grid.GroupCount; g++)
            {
                var p = cnt[g] > 0 ? sum[g] / cnt[g] : Vector3.zero;
                Light l = null;
                if (groupLightsOn)
                {
                    l = TncPresentCommon.AddLight(root, "GroupLight_G" + (g + 1), LightType.Point, p + Vector3.up * 0.6f, Quaternion.identity, TncPalette.DangerLight, 0f, lightRange);
                    if (l != null) l.enabled = false;
                }
                groupLights.Add(l);
            }

            ResolveConcealed();
            TncPresentCommon.HideRenderers(concealed);
            TncPresentCommon.StripColliders(shellRoot);
            generatedMeshes.AddRange(cache.Created);
            Bound = false;
            ApplyRestState();                                    // edit-mode look = runtime Idle (no overlays, lights off)
            LastBuild = "built " + parts + " parts, tiles " + tileCells.Count + ", groups " + grid.GroupCount + ", concealed " + concealed.Count + ", missing " + missingAssets;
            TncPresentCommon.MarkDirty(this);
            TncPresentCommon.MarkDirty(floor.gameObject);
            return parts;
        }

        int Count(Renderer r) { if (r == null) { missingAssets++; return 0; } return 1; }

        /// <summary>Finds the proxy renderers by name (they may only exist after the piece's Awake, PulseFloorPiece.cs:300).</summary>
        void ResolveConcealed()
        {
            concealed.RemoveAll(r => r == null);
            if (floor == null) return;
            var root = floor.transform.Find(PulseFloorProxy.TilesRootName);
            if (root == null) return;
            for (int i = 0; i < tileCells.Count; i++)
            {
                var t = root.Find(PulseFloorProxy.TilePrefix + tileCells[i]);
                if (t == null) continue;
                TncPresentCommon.AddRenderer(concealed, t, "Slab");
                TncPresentCommon.AddRenderer(concealed, t, "Hatch");
                TncPresentCommon.AddRenderer(concealed, t, "Rim_N");
                TncPresentCommon.AddRenderer(concealed, t, "Rim_S");
                TncPresentCommon.AddRenderer(concealed, t, "Rim_E");
                TncPresentCommon.AddRenderer(concealed, t, "Rim_W");
            }
        }

        public void Clear()
        {
            Unsubscribe();
            TncPresentCommon.ShowRenderers(concealed);
            concealed.Clear();
            if (shellRoot != null) TncPresentCommon.DestroySafe(shellRoot);
            if (floor != null) TncPresentCommon.DestroyChildrenNamed(floor.transform, ShellName);
            shellRoot = null;
            tileCells.Clear(); tileRows.Clear(); tileCols.Clear(); tileGroups.Clear();
            edges.Clear(); fills.Clear(); hatches.Clear(); grilles.Clear(); groupLights.Clear();
            TncPresentCommon.DestroyGeneratedMeshes(generatedMeshes);
            Bound = false;
            TncPresentCommon.MarkDirty(this);
        }

        // =================================================================================================================
        // Runtime drive
        // =================================================================================================================

        // [ExecuteAlways]: Edit Mode only re-applies the rest look on enable (property blocks / light states are re-asserted).
        void OnEnable() { Bound = false; if (!Application.isPlaying) ApplyRestState(); }
        void OnDisable() { Unsubscribe(); Bound = false; }

        /// <summary>Per-group tint/grille groups from the stored tile → group map (Edit Mode: the Build-time grid; runtime: the live grid).</summary>
        void EnsureDriveGroups(int groupCount)
        {
            int G = Mathf.Max(groupCount, groupLights.Count);
            var le = new List<Renderer>[G]; var lf = new List<Renderer>[G]; var lh = new List<Renderer>[G]; var lg = new List<Transform>[G];
            for (int g = 0; g < G; g++) { le[g] = new List<Renderer>(); lf[g] = new List<Renderer>(); lh[g] = new List<Renderer>(); lg[g] = new List<Transform>(); }
            for (int i = 0; i < tileGroups.Count; i++)
            {
                int g = tileGroups[i];
                if (g < 0 || g >= G) continue;
                le[g].Add(edges[i]); lf[g].Add(fills[i]); lh[g].Add(hatches[i]); if (grilles[i] != null) lg[g].Add(grilles[i]);
            }
            gEdge = new TncTintGroup[G]; gFill = new TncTintGroup[G]; gHatch = new TncTintGroup[G]; gGrille = new Transform[G][];
            for (int g = 0; g < G; g++) { gEdge[g] = new TncTintGroup(le[g]); gFill[g] = new TncTintGroup(lf[g]); gHatch[g] = new TncTintGroup(lh[g]); gGrille[g] = lg[g].ToArray(); }
            shown = new PulseFloorPhase[G];
            for (int g = 0; g < G; g++) shown[g] = (PulseFloorPhase)(-1);
            if (mpb == null) mpb = new MaterialPropertyBlock();
        }

        /// <summary>At-rest look: every group Idle (no outline/hatch/fill, grille down, every group light disabled), via the same Paint().
        /// End of Build() and Edit-Mode OnEnable.</summary>
        public void ApplyRestState()
        {
            EnsureDriveGroups(groupLights.Count);
            for (int g = 0; g < shown.Length; g++) { Paint(g, PulseFloorPhase.Idle, 0f, 1f, true); shown[g] = PulseFloorPhase.Idle; }
            foreach (var l in groupLights) if (l != null) { l.intensity = 0f; l.enabled = false; }
        }

        void Unsubscribe()
        {
            if (subscribed != null) { subscribed.CueRaised -= OnCue; Subscriptions--; }
            subscribed = null;
        }

        void OnCue(PulseFloorCue c) { CuesSeen++; }

        void TryBind()
        {
            if (floor == null) floor = GetComponentInParent<PulseFloorPiece>();
            if (floor == null || !floor.isActiveAndEnabled || floor.Grid == null) return;   // Grid exists after the piece's Awake
            if (shellRoot == null)
            {
                if (kit == null) return;
                Build();
            }
            var grid = floor.Grid;
            // The live grid is the authority: re-derive each tile's group from its row/col.
            for (int i = 0; i < tileGroups.Count; i++) tileGroups[i] = floor.GroupAt(tileRows[i], tileCols[i]);
            EnsureDriveGroups(grid.GroupCount);
            ResolveConcealed();
            Unsubscribe();
            floor.CueRaised += OnCue; subscribed = floor; Subscriptions++;
            Bound = true;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (!Bound) TryBind();
        }

        void LateUpdate()
        {
            if (!Application.isPlaying || !Bound) return;
            if (floor == null) { Bound = false; return; }
            ReHides += TncPresentCommon.HideRenderers(concealed);   // after PulseFloorPiece.Update repainted (PulseFloorPiece.cs:365-373)
            bool reduced = forceReducedMotion || TncPresentCommon.ReducedMotion;
            ReducedShown = reduced;
            bool steadyPulse = reduced || floor.reduceFlashing;
            var sched = floor.Schedule;
            float dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            float cooldown = sched != null ? Mathf.Max(dt, sched.Timings.cooldown * dt) : Mathf.Max(0.1f, floor.cooldownSeconds);
            for (int g = 0; g < shown.Length; g++)
            {
                var ph = floor.GroupPhase(g);
                float sec = sched != null && g < sched.GroupCount ? sched.TicksInPhase(g) * dt : 0f;
                bool animated = (ph == PulseFloorPhase.Warning && !steadyPulse) || ph == PulseFloorPhase.Cooldown || ph == PulseFloorPhase.Active;
                if (ph == shown[g] && !animated && steadyPulse == lastReduced) continue;
                if (ph != shown[g]) PhaseChangesShown++;
                shown[g] = ph;
                Paint(g, ph, sec, cooldown, steadyPulse);
            }
            lastReduced = steadyPulse;
        }

        void Paint(int g, PulseFloorPhase ph, float sec, float cooldown, bool steady)
        {
            Color red = TncPalette.Danger;
            bool edgeOn = false, hatchOn = false, fillOn = false;
            Color edge = red, hatch = red, fill = red;
            float lift = 0f, li = 0f;
            switch (ph)
            {
                case PulseFloorPhase.Preview:
                    edgeOn = true; edge = red * (0.6f * accentIntensity); break;
                case PulseFloorPhase.Warning:
                {
                    float k = TncPresentCommon.Pulse(Time.time, PulseHz, 0.25f, steady);
                    edgeOn = true; hatchOn = true;
                    edge = red * (0.85f * k * accentIntensity); hatch = red * (0.8f * k * accentIntensity);
                    li = lightIntensity * 0.25f * k; break;
                }
                case PulseFloorPhase.Active:
                    edgeOn = true; fillOn = true; edge = TncPalette.HotRim * accentIntensity; fill = red * accentIntensity;
                    lift = ActiveLift; li = lightIntensity; break;
                case PulseFloorPhase.Cooldown:
                {
                    float k = Mathf.Clamp01(sec / cooldown);
                    fillOn = k < 1f; fill = Color.Lerp(red * accentIntensity, TncPalette.DarkGlass, k);
                    lift = ActiveLift * (1f - Mathf.Clamp01(sec / 0.2f));
                    li = lightIntensity * (1f - k); break;
                }
            }
            edge.a = hatch.a = fill.a = 1f;
            gEdge[g].SetVisible(edgeOn); if (edgeOn) gEdge[g].Apply(mpb, edge, edge);
            gHatch[g].SetVisible(hatchOn); if (hatchOn) gHatch[g].Apply(mpb, hatch, hatch);
            gFill[g].SetVisible(fillOn); if (fillOn) gFill[g].Apply(mpb, fill, fill);
            var gr = gGrille[g];
            for (int i = 0; i < gr.Length; i++)
            {
                var p = gr[i].localPosition;
                float y = GrilleRestY + lift;
                if (!Mathf.Approximately(p.y, y)) { p.y = y; gr[i].localPosition = p; }
            }
            var l = g < groupLights.Count ? groupLights[g] : null;
            if (l != null)
            {
                bool on = li > 0.001f;
                if (l.enabled != on) l.enabled = on;
                l.intensity = li; l.range = lightRange;
            }
        }
    }
}
