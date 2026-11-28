using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6-R02 WP-03 presenter C - H15 Crumblewalk, "gallows trapdoor stage planks" (spec section 3.C).
    /// <para><b>Reads only:</b> <c>TileCount</c>, <c>GetState(i)</c>, <c>IsColliderOn(i)</c> (CourseCrumblewalk.cs:194, 221, 224),
    /// event <c>CueRaised(tileIndex, state, secondsToNextBoundary)</c> (:189, raised after the collider sync at :663), and the tile specs
    /// (<c>tiles</c>, <c>tileThickness</c>, <c>crackTime</c>, <c>restoreTime</c>: :55-80). Edit Mode: TileCount/GetState return 0/Intact
    /// because EnsureRuntime refuses outside Play Mode (:281-284), so Build() reads the serialized specs. Runtime reads are made only
    /// while the hazard is active and enabled (TileCount would otherwise trigger its runtime init, :194).</para>
    /// <para><b>Shell</b> per tile: <c>TNC_Plank</c> under <c>H15_Tile_&lt;id&gt;/Visual</c> (inherits the crack wobble; Visual's other
    /// children are found by name only, CourseCrumblewalk.Proxy.cs:156-178, so an extra child is untouched): <c>Solid</c> (3-4 worn
    /// stage planks on a dark iron frame, W x T x L from the spec, top flush with the tile top), <c>Trim</c> (4 accent strips, top
    /// +0.012 m), <c>Crack_1..3</c> overlays (hidden by default), <c>Ghost</c> (translucent glowing frame for Restoring).
    /// <c>TNC_Shell_CrumbleStructure</c> under the Crumblewalk: two iron girders along the bridge OUTSIDE the tile footprint (a falling
    /// player never passes through them) and velvet-rope stanchions standing on them. No colliders anywhere.</para>
    /// <para><b>Concealed:</b> proxy <c>Slab</c>, <c>Trim_0..3</c>, <c>Chevron_0..1</c>, <c>Crack_0..2</c> via Renderer.enabled (the proxy
    /// toggles their GameObjects with SetActive, Proxy.cs:254-275, which never re-enables a renderer). Ghost dashes and BlockedMarker stay
    /// visible ("returns here" / "blocked").</para>
    /// <para><b>State table</b>: Intact = planks + yellow trim; Cracking = planks, trim yellow -> red over the crack time, crack overlay
    /// stage 1/2/3 at 0 / 33 / 66 % (no sag); Absent / Blocked = planks, trim, cracks hidden; Restoring = planks hidden, glowing ghost frame
    /// grows in over the restore time (clearly not solid); Intact again = solid planks. <b>Invariant:</b> the solid parts (planks + trim) are
    /// visible iff <c>IsColliderOn(i)</c>, checked every LateUpdate; frames where the state-derived look disagreed with the collider are
    /// counted in <see cref="SolidMismatchFrames"/> and the collider wins.</para>
    /// <para><b>Tunables (manifest fields, valid ranges)</b>: <c>treatment</c> enum {WornStage, BlackLacquer} (Build);
    /// <c>accentIntensity</c> 0.25..3; <c>plankCount</c> 3..4 (Build); <c>trimWidth</c> 0.08..0.25 m (Build, round 2 default 0.14); <c>ghostIntensity</c> 0.25..3;
    /// <c>girdersOn</c> bool (Build); <c>stanchionsOn</c> bool (Build); <c>stanchionOffset</c> 0.2..1.0 m (Build); <c>stanchionSpacing</c>
    /// 1.5..4 m (Build); <c>forceReducedMotion</c> bool.</para>
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [AddComponentMenu("TNC/StyleKit/Crumble Presenter")]
    public sealed class TncCrumblePresenter : MonoBehaviour
    {
        public enum Treatment { WornStage = 0, BlackLacquer = 1 }
        public enum PlankShown { Solid = 0, Cracking = 1, Gone = 2, Restoring = 3 }

        public const string PlankName = "TNC_Plank";
        public const string StructureName = "TNC_Shell_CrumbleStructure";
        const float PlankThickness = 0.08f;

        [Header("References")]
        public TncShellKit kit;
        public CourseCrumblewalk crumble;

        [Header("Tunables (manifest)")]
        public Treatment treatment = Treatment.WornStage;
        [Range(0.25f, 3f)] public float accentIntensity = 1f;
        [Range(3, 4)] public int plankCount = 4;
        [Range(0.08f, 0.25f)] public float trimWidth = 0.14f;
        [Range(0.25f, 3f)] public float ghostIntensity = 1f;
        public bool girdersOn = true;
        public bool stanchionsOn = true;
        [Range(0.2f, 1f)] public float stanchionOffset = 0.3f;
        [Range(1.5f, 4f)] public float stanchionSpacing = 2.5f;
        public bool forceReducedMotion;

        [Header("Built parts (written by Build)")]
        [SerializeField] List<string> tileIds = new List<string>();
        [SerializeField] List<GameObject> plankRoots = new List<GameObject>();
        [SerializeField] List<GameObject> solids = new List<GameObject>();
        [SerializeField] List<Renderer> trims = new List<Renderer>();          // 4 per tile, flattened
        [SerializeField] List<Renderer> cracks = new List<Renderer>();         // 3 per tile, flattened
        [SerializeField] List<Transform> ghosts = new List<Transform>();
        [SerializeField] GameObject structureRoot;
        [SerializeField] List<Renderer> concealed = new List<Renderer>();
        [SerializeField] List<Mesh> generatedMeshes = new List<Mesh>();
        [SerializeField] int missingAssets;
        [SerializeField] int tilesSkippedNoVisual;

        // ---- QA receipts ----------------------------------------------------------------------------------------------
        public bool Bound { get; private set; }
        public int TileCount { get { return tileIds.Count; } }
        /// <summary>Frames x tiles where the state-derived solid look disagreed with IsColliderOn (collider wins). Expected 0.</summary>
        public int SolidMismatchFrames { get; private set; }
        /// <summary>Frames x tiles where, after drawing, the solid planks were visible while the collider was off or vice versa. Must stay 0.</summary>
        public int SolidViolationFrames { get; private set; }
        public int FramesChecked { get; private set; }
        public int CuesSeen { get; private set; }
        public int ReHides { get; private set; }
        public int Subscriptions { get; private set; }
        public int GreyboxHidden { get { return TncPresentCommon.CountHidden(concealed); } }
        public int ConcealedCount { get { return concealed.Count; } }
        public int ShellCount
        {
            get { int n = TncPresentCommon.CountRenderers(structureRoot); foreach (var p in plankRoots) n += TncPresentCommon.CountRenderers(p); return n; }
        }
        public int ShellColliders
        {
            get { int n = TncPresentCommon.CountColliders(structureRoot); foreach (var p in plankRoots) n += TncPresentCommon.CountColliders(p); return n; }
        }
        public int MissingAssets { get { return missingAssets; } }
        public int TilesSkippedNoVisual { get { return tilesSkippedNoVisual; } }
        public bool ReducedShown { get; private set; }
        public PlankShown StateShown(int i) { return shown != null && i >= 0 && i < shown.Length ? shown[i] : PlankShown.Solid; }
        public bool SolidVisible(int i) { return i >= 0 && i < solids.Count && solids[i] != null && solids[i].activeSelf; }
        public string LastBuild { get; private set; } = "";

        MaterialPropertyBlock mpb;
        TncTintGroup[] trimGroups;
        Renderer[] ghostRenderers;
        int[] crackStage;
        PlankShown[] shown;
        float[] cueTime, cueSeconds;
        CrumbleTileState[] cueState;
        CourseCrumblewalk subscribed;

        void OnValidate() { ClampTunables(); }

        public void ClampTunables()
        {
            accentIntensity = Mathf.Clamp(accentIntensity, 0.25f, 3f);
            plankCount = Mathf.Clamp(plankCount, 3, 4);
            trimWidth = Mathf.Clamp(trimWidth, 0.08f, 0.25f);
            ghostIntensity = Mathf.Clamp(ghostIntensity, 0.25f, 3f);
            stanchionOffset = Mathf.Clamp(stanchionOffset, 0.2f, 1f);
            stanchionSpacing = Mathf.Clamp(stanchionSpacing, 1.5f, 4f);
        }

        float Thickness { get { return crumble != null ? Mathf.Clamp(crumble.tileThickness, 0.2f, 1f) : 0.4f; } }   // same clamp as CourseCrumblewalk.cs:243

        // =================================================================================================================
        // Build / Clear
        // =================================================================================================================

        public int Build()
        {
            ClampTunables();
            if (crumble == null) crumble = GetComponentInParent<CourseCrumblewalk>();
            if (kit == null || crumble == null) { LastBuild = "skipped: " + (kit == null ? "kit missing" : "crumblewalk missing"); return 0; }
            Clear();
            missingAssets = 0; tilesSkippedNoVisual = 0;
            var cache = new TncMeshCache();
            float T = Thickness;
            int parts = 0;
            var specs = crumble.tiles ?? new CrumbleTileSpec[0];
            var plankMat = treatment == Treatment.WornStage ? kit.planks : kit.gunmetal;

            for (int i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                if (spec == null) continue;
                var root = crumble.transform.Find(CourseCrumblewalk.TilePrefix + spec.id);
                var visual = root != null ? root.Find("Visual") : null;
                if (visual == null) { tilesSkippedNoVisual++; continue; }   // built at runtime after the hazard creates its tiles
                float W = Mathf.Max(0.5f, spec.size.x), L = Mathf.Max(0.5f, spec.size.y);   // same clamp as Proxy.cs:60
                var pr = TncPresentCommon.Group(visual, PlankName, Vector3.zero, Quaternion.identity);
                var solid = TncPresentCommon.Group(pr, "Solid", Vector3.zero, Quaternion.identity);
                float top = T * 0.5f;
                // planks run across travel (local X), laid along Z with 2 cm gaps
                float gap = 0.02f, depth = (L - gap * (plankCount - 1)) / plankCount;
                for (int k = 0; k < plankCount; k++)
                {
                    float z = -L * 0.5f + depth * 0.5f + k * (depth + gap);
                    parts += Count(TncPresentCommon.BoxPart(solid, "Plank" + k, cache, plankMat, new Vector3(0f, top - PlankThickness * 0.5f, z), new Vector3(W, PlankThickness, depth), Quaternion.identity, ShadowCastingMode.On, kit.uvPerMetre));
                }
                float fh = T - PlankThickness - 0.002f, fy = -T * 0.5f + fh * 0.5f, b = 0.1f;
                var frame = cache.BoxSet(new[]
                {
                    new Bounds(new Vector3(-W * 0.5f + b * 0.5f, fy, 0f), new Vector3(b, fh, L)),
                    new Bounds(new Vector3(W * 0.5f - b * 0.5f, fy, 0f), new Vector3(b, fh, L)),
                    new Bounds(new Vector3(0f, fy, -L * 0.5f + b * 0.5f), new Vector3(W - 2f * b, fh, b)),
                    new Bounds(new Vector3(0f, fy, L * 0.5f - b * 0.5f), new Vector3(W - 2f * b, fh, b)),
                    new Bounds(new Vector3(0f, fy, 0f), new Vector3(W - 2f * b, fh, b)),
                }, 2f, "TNC_H15_Frame_" + spec.id);
                parts += Count(TncPresentCommon.Part(solid, "IronFrame", frame, kit.iron, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.On));
                // trim strips (accent), top +0.012 above the tile top
                float tw = Mathf.Min(trimWidth, 0.3f * Mathf.Min(W, L)), ty = top + 0.006f;
                var trimBoxes = new[]
                {
                    new Bounds(new Vector3(0f, ty, L * 0.5f - tw * 0.5f), new Vector3(W, 0.012f, tw)),
                    new Bounds(new Vector3(0f, ty, -L * 0.5f + tw * 0.5f), new Vector3(W, 0.012f, tw)),
                    new Bounds(new Vector3(W * 0.5f - tw * 0.5f, ty, 0f), new Vector3(tw, 0.012f, L - 2f * tw)),
                    new Bounds(new Vector3(-W * 0.5f + tw * 0.5f, ty, 0f), new Vector3(tw, 0.012f, L - 2f * tw)),
                };
                for (int k = 0; k < 4; k++)
                {
                    var tr = TncPresentCommon.BoxPart(solid, "Trim" + k, cache, kit.accent, trimBoxes[k].center, trimBoxes[k].size, Quaternion.identity, ShadowCastingMode.Off, 1f);
                    trims.Add(tr); parts += Count(tr);
                }
                // crack overlays (hidden by default), just above the planks
                var flat = Quaternion.Euler(90f, 0f, 0f);
                for (int k = 1; k <= 3; k++)
                {
                    var cr = TncPresentCommon.Part(solid, "Crack_" + k, kit.Quad, kit.CrackStage(k), new Vector3(0f, top + 0.004f, 0f), flat, new Vector3(W - 0.1f, L - 0.1f, 1f), ShadowCastingMode.Off, false);
                    if (cr != null) cr.enabled = false;
                    cracks.Add(cr); parts += Count(cr);
                }
                // ghost frame (Restoring): perimeter bars + plank outlines, translucent, scaled in by progress
                var ghost = TncPresentCommon.Group(pr, "Ghost", new Vector3(0f, top - 0.03f, 0f), Quaternion.identity);
                var gm = cache.BoxSet(new[]
                {
                    new Bounds(new Vector3(0f, 0f, L * 0.5f - 0.04f), new Vector3(W, 0.06f, 0.08f)),
                    new Bounds(new Vector3(0f, 0f, -L * 0.5f + 0.04f), new Vector3(W, 0.06f, 0.08f)),
                    new Bounds(new Vector3(W * 0.5f - 0.04f, 0f, 0f), new Vector3(0.08f, 0.06f, L - 0.16f)),
                    new Bounds(new Vector3(-W * 0.5f + 0.04f, 0f, 0f), new Vector3(0.08f, 0.06f, L - 0.16f)),
                    new Bounds(new Vector3(0f, -0.01f, 0f), new Vector3(W - 0.16f, 0.02f, L - 0.16f)),
                }, 1f, "TNC_H15_Ghost_" + spec.id);
                var gr = TncPresentCommon.Part(ghost, "GhostFrame", gm, kit.ghostGlow, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, false);
                parts += Count(gr);
                ghost.gameObject.SetActive(false);

                tileIds.Add(spec.id); plankRoots.Add(pr.gameObject); solids.Add(solid.gameObject); ghosts.Add(ghost);
                TncPresentCommon.StripColliders(pr.gameObject);
            }

            if ((girdersOn || stanchionsOn) && specs.Length > 0) parts += BuildStructure(specs, T, cache);

            ResolveConcealed();
            TncPresentCommon.HideRenderers(concealed);
            generatedMeshes.AddRange(cache.Created);
            Bound = false;
            ApplyRestState();                                    // edit-mode look = runtime Intact (yellow trim)
            LastBuild = "built " + parts + " parts, tiles " + tileIds.Count + " (skipped without Visual " + tilesSkippedNoVisual + "), concealed " + concealed.Count + ", missing " + missingAssets;
            TncPresentCommon.MarkDirty(this);
            TncPresentCommon.MarkDirty(crumble.gameObject);
            return parts;
        }

        int Count(Renderer r) { if (r == null) { missingAssets++; return 0; } return 1; }

        int BuildStructure(CrumbleTileSpec[] specs, float T, TncMeshCache cache)
        {
            int parts = 0;
            CrumbleTileSpec first = null, last = null;
            foreach (var s in specs) if (s != null) { if (first == null) first = s; last = s; }
            if (first == null) return 0;
            Vector3 axis = last != first ? Vector3.ProjectOnPlane(last.localTop - first.localTop, Vector3.up) : Vector3.zero;
            if (axis.sqrMagnitude < 1e-4f) axis = Quaternion.Euler(0f, first.yaw, 0f) * Vector3.forward;
            axis.Normalize();
            var perp = Vector3.Cross(Vector3.up, axis).normalized;
            float minA = float.MaxValue, maxA = float.MinValue, halfW = 0f, topY = float.MinValue;
            foreach (var s in specs)
            {
                if (s == null) continue;
                var rot = Quaternion.Euler(0f, s.yaw, 0f);
                for (int c = 0; c < 4; c++)
                {
                    var corner = s.localTop + rot * new Vector3((c & 1) == 0 ? -0.5f * s.size.x : 0.5f * s.size.x, 0f, (c & 2) == 0 ? -0.5f * s.size.y : 0.5f * s.size.y);
                    float a = Vector3.Dot(corner, axis), p = Mathf.Abs(Vector3.Dot(corner - first.localTop, perp));
                    minA = Mathf.Min(minA, a); maxA = Mathf.Max(maxA, a); halfW = Mathf.Max(halfW, p);
                }
                topY = Mathf.Max(topY, s.localTop.y);
            }
            float bottomY = topY - T;
            var root = TncPresentCommon.NewRoot(crumble.transform, StructureName);
            structureRoot = root.gameObject;
            var look = Quaternion.LookRotation(axis, Vector3.up);
            float lineOff = halfW + stanchionOffset, len = maxA - minA;
            Vector3 baseCentre = Vector3.Project(first.localTop, perp) + axis * ((minA + maxA) * 0.5f);
            baseCentre.y = 0f;
            float gh = 0.3f, gw = 0.14f, gTop = bottomY - 0.02f;
            for (int side = -1; side <= 1; side += 2)
            {
                var line = baseCentre + perp * (side * lineOff);
                if (girdersOn)
                    parts += Count(TncPresentCommon.BoxPart(root, "Girder" + (side < 0 ? "L" : "R"), cache, kit.iron, line + Vector3.up * (gTop - gh * 0.5f), new Vector3(gw, gh, len + 0.4f), look, ShadowCastingMode.On, kit.uvPerMetre));
                if (!stanchionsOn) continue;
                int posts = Mathf.Max(2, Mathf.CeilToInt(len / stanchionSpacing) + 1);
                Vector3 prevTop = Vector3.zero;
                for (int k = 0; k < posts; k++)
                {
                    float a = -len * 0.5f + len * k / (posts - 1);
                    var p = line + axis * a;
                    float postBottom = girdersOn ? gTop : bottomY, postTop = topY + 0.95f;
                    var postMesh = kit.stanchionPostMesh != null ? kit.stanchionPostMesh : kit.Cylinder;
                    parts += Count(TncPresentCommon.FitPart(root, "Post" + (side < 0 ? "L" : "R") + k, postMesh, kit.brass, new Vector3(p.x, (postBottom + postTop) * 0.5f, p.z), new Vector3(0.06f, postTop - postBottom, 0.06f), Quaternion.identity, ShadowCastingMode.On));
                    parts += Count(TncPresentCommon.FitPart(root, "Knob" + (side < 0 ? "L" : "R") + k, kit.Sphere, kit.brass, new Vector3(p.x, postTop + 0.04f, p.z), Vector3.one * 0.1f, Quaternion.identity, ShadowCastingMode.Off));
                    var ropeAt = new Vector3(p.x, topY + 0.85f, p.z);
                    if (k > 0) parts += Count(TncPresentCommon.CylinderBetween(root, "Rope" + (side < 0 ? "L" : "R") + k, kit.Cylinder, kit.velvet, prevTop, ropeAt, 0.05f, ShadowCastingMode.Off));
                    prevTop = ropeAt;
                }
            }
            TncPresentCommon.StripColliders(structureRoot);
            return parts;
        }

        void ResolveConcealed()
        {
            concealed.RemoveAll(r => r == null);
            if (crumble == null) return;
            foreach (var id in tileIds)
            {
                var root = crumble.transform.Find(CourseCrumblewalk.TilePrefix + id);
                var v = root != null ? root.Find("Visual") : null;
                if (v == null) continue;
                foreach (var n in new[] { "Slab", "Trim_0", "Trim_1", "Trim_2", "Trim_3", "Chevron_0", "Chevron_1", "Crack_0", "Crack_1", "Crack_2" })
                    TncPresentCommon.AddRenderer(concealed, v, n);
            }
        }

        public void Clear()
        {
            Unsubscribe();
            TncPresentCommon.ShowRenderers(concealed);
            concealed.Clear();
            foreach (var p in plankRoots) if (p != null) TncPresentCommon.DestroySafe(p);
            if (structureRoot != null) TncPresentCommon.DestroySafe(structureRoot);
            if (crumble != null)
            {
                TncPresentCommon.DestroyChildrenNamed(crumble.transform, StructureName);
                if (crumble.tiles != null)
                    foreach (var s in crumble.tiles)
                    {
                        if (s == null) continue;
                        var root = crumble.transform.Find(CourseCrumblewalk.TilePrefix + s.id);
                        var v = root != null ? root.Find("Visual") : null;
                        TncPresentCommon.DestroyChildrenNamed(v, PlankName);
                    }
            }
            structureRoot = null;
            tileIds.Clear(); plankRoots.Clear(); solids.Clear(); trims.Clear(); cracks.Clear(); ghosts.Clear();
            TncPresentCommon.DestroyGeneratedMeshes(generatedMeshes);
            Bound = false;
            TncPresentCommon.MarkDirty(this);
        }

        // =================================================================================================================
        // Runtime drive
        // =================================================================================================================

        void OnEnable() { Bound = false; if (!Application.isPlaying) ApplyRestState(); }
        void OnDisable() { Unsubscribe(); Bound = false; }

        void Unsubscribe()
        {
            if (subscribed != null) { subscribed.CueRaised -= OnCue; Subscriptions--; }
            subscribed = null;
        }

        void TryBind()
        {
            if (crumble == null) crumble = GetComponentInParent<CourseCrumblewalk>();
            if (crumble == null || !crumble.isActiveAndEnabled) return;
            int n = crumble.TileCount;                                     // runtime ready (EnsureRuntime) once active
            if (n == 0) return;
            if (plankRoots.Count != n || plankRoots.Exists(p => p == null))
            {
                if (kit == null) return;
                Build();                                                   // runtime fallback: tiles appeared after the Edit-Mode build
                if (plankRoots.Count != n) return;
            }
            EnsureDriveGroups(n);
            cueTime = new float[n]; cueSeconds = new float[n]; cueState = new CrumbleTileState[n];
            for (int i = 0; i < n; i++) { cueState[i] = crumble.GetState(i); cueTime[i] = Time.time; cueSeconds[i] = 0f; }
            ResolveConcealed();
            Unsubscribe();
            crumble.CueRaised += OnCue; subscribed = crumble; Subscriptions++;
            Bound = true;
        }

        void OnCue(int i, CrumbleTileState state, float secondsToNext)
        {
            CuesSeen++;
            if (cueTime == null || i < 0 || i >= cueTime.Length) return;
            cueTime[i] = Time.time; cueSeconds[i] = Mathf.Max(0.02f, secondsToNext); cueState[i] = state;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (!Bound) TryBind();
        }

        void LateUpdate()
        {
            if (!Application.isPlaying || !Bound) return;
            if (crumble == null) { Bound = false; return; }
            ReHides += TncPresentCommon.HideRenderers(concealed);
            ReducedShown = forceReducedMotion || TncPresentCommon.ReducedMotion;
            FramesChecked++;
            float now = Time.time;
            for (int i = 0; i < shown.Length; i++)
            {
                var st = crumble.GetState(i);
                bool collider = crumble.IsColliderOn(i);
                bool stateSolid = st == CrumbleTileState.Intact || st == CrumbleTileState.Cracking;
                if (stateSolid != collider) SolidMismatchFrames++;
                bool solid = collider;                                    // the collider is the authority
                float p = st == cueState[i] ? Mathf.Clamp01((now - cueTime[i]) / cueSeconds[i]) : 0f;

                PlankShown look = solid ? (st == CrumbleTileState.Cracking ? PlankShown.Cracking : PlankShown.Solid)
                                        : (st == CrumbleTileState.Restoring ? PlankShown.Restoring : PlankShown.Gone);
                DrawTile(i, look, solid, p);
                // post-draw check of the invariant (must stay 0)
                var sgo = solids[i];
                bool drawnSolid = sgo != null && sgo.activeInHierarchy;
                if (crumble.gameObject.activeInHierarchy && drawnSolid != collider) SolidViolationFrames++;
            }
        }

        void EnsureDriveGroups(int n)
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            trimGroups = new TncTintGroup[n];
            ghostRenderers = new Renderer[n];
            for (int i = 0; i < n; i++)
            {
                var l = new List<Renderer>(4);
                for (int k = 0; k < 4; k++) { int j = i * 4 + k; if (j < trims.Count) l.Add(trims[j]); }
                trimGroups[i] = new TncTintGroup(l);
                ghostRenderers[i] = i < ghosts.Count && ghosts[i] != null ? ghosts[i].GetComponentInChildren<Renderer>(true) : null;
            }
            crackStage = new int[n];
            shown = new PlankShown[n];
            for (int i = 0; i < n; i++) { crackStage[i] = -1; shown[i] = (PlankShown)(-1); }
        }

        /// <summary>At-rest look: every tile Intact (solid planks, yellow trim, no cracks, no ghost) via the same DrawTile as runtime.
        /// End of Build() and Edit-Mode OnEnable ([ExecuteAlways]; property blocks are not serialized).</summary>
        public void ApplyRestState()
        {
            int n = Mathf.Min(solids.Count, ghosts.Count);
            EnsureDriveGroups(n);
            for (int i = 0; i < n; i++) DrawTile(i, PlankShown.Solid, true, 0f);
        }

        void DrawTile(int i, PlankShown look, bool solid, float p)
        {
                var sgo = solids[i];
                if (sgo != null && sgo.activeSelf != solid) sgo.SetActive(solid);
                if (shown[i] != look) shown[i] = look;

                if (solid)
                {
                    Color c = look == PlankShown.Cracking ? Color.Lerp(TncPalette.Yellow, TncPalette.Danger, p) : TncPalette.Yellow;
                    c *= accentIntensity; c.a = 1f;
                    trimGroups[i].Apply(mpb, c, c);
                    int stage = look == PlankShown.Cracking ? (p < 0.33f ? 1 : p < 0.66f ? 2 : 3) : 0;
                    if (stage != crackStage[i])
                    {
                        crackStage[i] = stage;
                        for (int k = 0; k < 3; k++) { int j = i * 3 + k; if (j < cracks.Count && cracks[j] != null) cracks[j].enabled = stage == k + 1; }
                    }
                }
                else crackStage[i] = -1;

                var gh = ghosts[i];
                bool ghostOn = look == PlankShown.Restoring;
                if (gh != null)
                {
                    if (gh.gameObject.activeSelf != ghostOn) gh.gameObject.SetActive(ghostOn);
                    if (ghostOn)
                    {
                        float s = Mathf.Lerp(0.35f, 1f, p);
                        var ls = new Vector3(s, 1f, s);
                        if (gh.localScale != ls) gh.localScale = ls;
                        if (ghostRenderers[i] != null)
                        {
                            var g = TncPalette.GhostWhite * (ghostIntensity * Mathf.Lerp(0.25f, 0.6f, p));
                            g.a = Mathf.Lerp(0.25f, 0.6f, p);
                            TncPresentCommon.SetTint(ghostRenderers[i], mpb, g, g);
                        }
                    }
                }
        }
    }
}
