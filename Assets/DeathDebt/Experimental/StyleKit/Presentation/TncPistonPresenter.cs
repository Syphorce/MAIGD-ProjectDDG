using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6-R02 WP-03 presenter D - H09 Piston Crusher, "stage press" (spec section 3.D).
    /// <para><b>Reads only:</b> <c>Phase</c> (H09PistonCrusher.cs:174), events <c>PhaseChanged</c> (:166) and <c>SafetyResolved</c> (:168),
    /// <c>PistonCount</c> (:173), <c>variant</c>, <c>reducedFlashing</c>, <c>retractSeconds</c> (:45, :124, :56), <c>pieceId</c>, and the
    /// named children <c>Static/*</c>, <c>Piston{i}</c>, <c>Piston{i}/Head</c> (+ its BoxCollider) laid out by BuildProxyGeometry
    /// (H09PistonCrusher.Geometry.cs:127-203). Piston root positions are read every frame for the telescoping rods.</para>
    /// <para><b>Shell</b>: <c>TNC_Shell_Press</c> under the H09 root, NEVER under <c>Static</c> (MakeRuntimeMaterials assigns its material to
    /// every renderer under Static, Geometry.cs:320): one riveted-steel replica per concealed static part (same box), chevron bezel plates on
    /// the lane-facing faces around the ram opening (jaws: EndA/EndB/Top/Low; ceiling: outward faces of Lintel_A/B), accent strips replacing
    /// the lamps, brass hydraulic cylinder behind each housing (ceiling: on the roof), gate number plate (glyph atlas) with a bulb frame,
    /// beacon dome + one red point Light; ceiling variant also four vertical guide rails. Per head <c>TNC_Shell_Ram</c> under
    /// <c>Piston{i}</c> (NOT under Head: the code finds Head/FaceStrip/EdgeA/EdgeB by name, Geometry.cs:260-268): gunmetal ram body inside
    /// the head collider box; on the lane face (ceiling: underside) and both ±z edge faces a riveted steel plate, a chevron BORDER and a large
    /// unlit STATE PANEL (≥ 60 % of the face; receipt <c>PanelAreaRatio</c>) that is dark neutral at rest and carries the danger state
    /// (round 2: the red must dominate the ram as the greybox face did). Everything ≤ 1 cm proud of the collider.
    /// Round 2 livery: housings riveted neutral steel in both treatments; chevron only as the opening bezel and gantry/lintel bands.
    /// Telescoping hydraulic rods run from the housing back (jaws) / roof (ceiling) to the head and are rescaled each frame.
    /// No colliders. BuildProxyGeometry re-places only named children (Geometry.cs:235-240) and removes only other-variant names, so the
    /// shell survives a rebuild.</para>
    /// <para><b>Concealed:</b> all renderers under <c>Static</c> except <c>Footprint</c> (the floor telegraph stays), <c>Piston{i}/Head</c>,
    /// <c>FaceStrip</c>, <c>EdgeA/EdgeB</c>, <c>Lamp*</c>.</para>
    /// <para><b>State table</b> (round 3; ram state panels / lamp accents / beacon light): Off, Idle = panel dark / neutral / off;
    /// Warning = panel dark + bold red 45° HATCH (≈ 50 %, pattern carries the state; the hatch also pulses ≤ 2 Hz ±25 % only when motion is
    /// allowed) / red / low; Advance, Dwell = SOLID red panel / red / full; Retract = panel red -> dark over <c>retractSeconds</c> / fades;
    /// safety halt (<c>SafetyResolved</c>, until the next Warning or Off) = panels keep their state, only a thin white frame shows.</para>
    /// <para><b>Tunables (manifest fields, valid ranges)</b>: <c>treatment</c> enum {RivetedSteel, ChevronHeavy} (Build);
    /// <c>accentIntensity</c> 0.25..3; <c>lightIntensity</c> 0..8; <c>lightRange</c> 1..12; <c>bulbChase</c> bool;
    /// <c>hydraulicLength</c> 0..0.6 m (Build, 0 = none); <c>numberPlateOn</c> bool (Build); <c>beaconOn</c> bool (Build);
    /// <c>railsOn</c> bool (Build, ceiling only); <c>forceReducedMotion</c> bool.</para>
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [AddComponentMenu("TNC/StyleKit/Piston Presenter")]
    public sealed class TncPistonPresenter : MonoBehaviour
    {
        public enum Treatment { RivetedSteel = 0, ChevronHeavy = 1 }

        public const string ShellName = "TNC_Shell_Press";
        public const string RamName = "TNC_Shell_Ram";
        const float PulseHz = 2f;

        [Header("References")]
        public TncShellKit kit;
        public H09PistonCrusher piston;

        [Header("Tunables (manifest)")]
        public Treatment treatment = Treatment.RivetedSteel;
        [Range(0.25f, 3f)] public float accentIntensity = 1f;
        [Range(0f, 8f)] public float lightIntensity = 2f;
        [Range(1f, 12f)] public float lightRange = 6f;
        public bool bulbChase = true;
        [Range(0f, 0.6f)] public float hydraulicLength = 0.3f;
        public bool numberPlateOn = true;
        public bool beaconOn = true;
        public bool railsOn = true;
        public bool forceReducedMotion;

        [Header("Built parts (written by Build)")]
        [SerializeField] GameObject shellRoot;
        [SerializeField] List<GameObject> ramRoots = new List<GameObject>();
        [SerializeField] List<Renderer> accents = new List<Renderer>();
        [SerializeField] List<Renderer> panels = new List<Renderer>();          // round 2: large ram state panels
        [SerializeField] List<Renderer> hatches = new List<Renderer>();         // round 3: Warning hatch overlays (one per panel)
        [SerializeField] List<Renderer> haltFrames = new List<Renderer>();      // round 3: thin white halt frames (one per panel)
        [SerializeField] float minPanelRatio = 1f;
        [SerializeField] int approachLenses;                                     // round 4: eye-level beacon lenses on the approach faces
        [SerializeField] List<Renderer> bulbs = new List<Renderer>();
        [SerializeField] List<Renderer> concealed = new List<Renderer>();
        [SerializeField] List<Transform> rods = new List<Transform>();
        [SerializeField] List<Vector3> rodFixed = new List<Vector3>();      // piece-local fixed end (housing back / roof underside)
        [SerializeField] List<Vector3> rodHeadOffset = new List<Vector3>(); // head end relative to the piston root (piece-local axes)
        [SerializeField] List<int> rodPiston = new List<int>();
        [SerializeField] List<Transform> rodPistonRoot = new List<Transform>();  // cached Piston{i} (no per-frame Find / string concat)
        [SerializeField] Light beacon;
        [SerializeField] List<Mesh> generatedMeshes = new List<Mesh>();
        [SerializeField] int missingAssets;
        [SerializeField] string plateText = "";

        // ---- QA receipts ----------------------------------------------------------------------------------------------
        public bool Bound { get; private set; }
        public PistonPhase StateShown { get; private set; }
        public bool HaltShown { get { return haltLatched; } }
        public int PhaseEvents { get; private set; }
        public int HaltEvents { get; private set; }
        public int ReHides { get; private set; }
        public int Subscriptions { get; private set; }
        public int GreyboxHidden { get { return TncPresentCommon.CountHidden(concealed); } }
        public int ConcealedCount { get { return concealed.Count; } }
        public int ShellCount { get { int n = TncPresentCommon.CountRenderers(shellRoot); foreach (var r in ramRoots) n += TncPresentCommon.CountRenderers(r); return n; } }
        public int ShellColliders { get { int n = TncPresentCommon.CountColliders(shellRoot); foreach (var r in ramRoots) n += TncPresentCommon.CountColliders(r); return n; } }
        public int RodCount { get { return rods.Count; } }
        public int StatePanelCount { get { return panels.Count; } }
        /// <summary>Smallest state-panel area / face area over all ram faces built (spec: ≥ 0.60 on the lane face / underside).</summary>
        public float PanelAreaRatio { get { return panels.Count > 0 ? minPanelRatio : 0f; } }
        public Color PanelShown { get; private set; }
        /// <summary>Round 3: the Warning hatch pattern is showing (true only in Warning; independent of motion).</summary>
        public bool HatchShown { get; private set; }
        /// <summary>Round 4: approach-side beacon lenses built (jaws 2, ceiling 2 when the walls exist).</summary>
        public int ApproachBeaconCount { get { return approachLenses; } }
        /// <summary>Round 4: beacon light on and intensity now (on in Warning ×0.35, Advance/Dwell full, fading in Retract).</summary>
        public bool BeaconLit { get { return beacon != null && beacon.enabled && beacon.intensity > 0.001f; } }
        /// <summary>Round 3: the thin white halt frame is showing (SafetyResolved until the next Warning/Off).</summary>
        public bool HaltFrameShown { get { return haltLatched; } }
        public string PlateText { get { return plateText; } }
        public int MissingAssets { get { return missingAssets; } }
        public bool ReducedShown { get; private set; }
        public Color AccentShown { get; private set; }
        public string LastBuild { get; private set; } = "";

        MaterialPropertyBlock mpb;
        TncTintGroup accentGroup, panelGroup, hatchGroup, haltGroup;
        TncTintGroup[] bulbGroups;
        H09PistonCrusher subscribed;
        bool haltLatched;
        float phaseStart;
        int lastChaseStep = int.MinValue; bool lastSteady;

        void OnValidate() { ClampTunables(); }

        public void ClampTunables()
        {
            accentIntensity = Mathf.Clamp(accentIntensity, 0.25f, 3f);
            lightIntensity = Mathf.Clamp(lightIntensity, 0f, 8f);
            lightRange = Mathf.Clamp(lightRange, 1f, 12f);
            hydraulicLength = Mathf.Clamp(hydraulicLength, 0f, 0.6f);
        }

        bool Ceiling { get { return piston != null && piston.variant == H09PistonCrusher.Variant.Ceiling; } }

        // =================================================================================================================
        // Build / Clear
        // =================================================================================================================

        public int Build()
        {
            ClampTunables();
            if (piston == null) piston = GetComponentInParent<H09PistonCrusher>();
            if (kit == null || piston == null) { LastBuild = "skipped: " + (kit == null ? "kit missing" : "piston missing"); return 0; }
            var pt = piston.transform;
            var stat = pt.Find("Static");
            if (stat == null) { LastBuild = "skipped: Static missing (built at runtime by the hazard)"; return 0; }
            Clear();
            missingAssets = 0;
            var cache = new TncMeshCache();
            var root = TncPresentCommon.NewRoot(pt, ShellName);
            shellRoot = root.gameObject;
            int parts = 0;
            bool ceiling = Ceiling;
            // Round 2 livery: housings are riveted neutral steel in BOTH treatments; chevron only as the bezel frame around the ram
            // opening and as a band on the gantry / lintels. ChevronHeavy = wider bands and borders, never whole faces.
            var steel = kit.steelLacquer;
            bool heavy = treatment == Treatment.ChevronHeavy;
            float uv = kit.uvPerMetre;
            float bandH = heavy ? 0.5f : 0.25f;

            // ---- static replicas, bezels, lamp accents -----------------------------------------------------------------
            accents.Clear(); bulbs.Clear(); panels.Clear(); hatches.Clear(); haltFrames.Clear(); minPanelRatio = 1f;
            Bounds gantry = new Bounds(), roof = new Bounds(), lintelB = new Bounds();
            bool hasGantry = false, hasRoof = false, hasLintelB = false;
            var backs = new Dictionary<int, Bounds>();
            var approachFaces = new List<Bounds>();
            Bounds anyAll = new Bounds(); bool any = false;
            for (int c = 0; c < stat.childCount; c++)
            {
                var ch = stat.GetChild(c);
                if (!ch.gameObject.activeSelf || ch.name == "Footprint") continue;
                Bounds b;
                if (!TncPresentCommon.TryLocalBoxOfTransform(pt, ch, out b)) continue;
                if (!any) { anyAll = b; any = true; } else anyAll.Encapsulate(b);
                string n = ch.name;
                if (n.StartsWith("Lamp"))
                {
                    var a = TncPresentCommon.BoxPart(root, "Accent_" + n, cache, kit.accent, b.center, b.size + new Vector3(0.004f, 0.004f, 0.004f), Quaternion.identity, ShadowCastingMode.Off, 1f);
                    if (a != null) { accents.Add(a); parts++; } else missingAssets++;
                    continue;
                }
                parts += Count(TncPresentCommon.BoxPart(root, "Steel_" + n, cache, steel, b.center, b.size, Quaternion.identity, ShadowCastingMode.On, uv));
                if (n == "Gantry") { gantry = b; hasGantry = true; }
                if (n == "Roof") { roof = b; hasRoof = true; }
                if (n == "Lintel_B") { lintelB = b; hasLintelB = true; }
                if ((!ceiling && n.StartsWith("Housing") && n.EndsWith("_EndB")) || (ceiling && (n == "Wall_L" || n == "Wall_R"))) approachFaces.Add(b);
                if (n.EndsWith("_Back") && n.StartsWith("Housing")) backs[n[7] == '0' ? 0 : 1] = b;
                // chevron bezel plates on the face toward the lane / runner
                bool bezel = !ceiling && n.StartsWith("Housing") && (n.EndsWith("_EndA") || n.EndsWith("_EndB") || n.EndsWith("_Top") || n.EndsWith("_Low"));
                if (bezel)
                {
                    float s = Mathf.Sign(b.center.x);
                    float face = b.center.x - s * b.size.x * 0.5f;
                    parts += Count(TncPresentCommon.BoxPart(root, "Bezel_" + n, cache, kit.chevron, new Vector3(face + s * 0.004f, b.center.y, b.center.z), new Vector3(0.016f, b.size.y, b.size.z), Quaternion.identity, ShadowCastingMode.Off, uv));
                }
                if (!ceiling && n == "Gantry")
                {
                    // chevron band on both long faces of the gantry (its full height is only 0.15 m)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        float face = b.center.z + sz * b.size.z * 0.5f;
                        parts += Count(TncPresentCommon.BoxPart(root, "Band_Gantry" + (sz < 0 ? "A" : "B"), cache, kit.chevron, new Vector3(b.center.x, b.center.y, face + sz * 0.004f), new Vector3(b.size.x, b.size.y, 0.016f), Quaternion.identity, ShadowCastingMode.Off, uv));
                    }
                }
                if (ceiling && n.StartsWith("Lintel"))
                {
                    // chevron band along the bottom of the outward face, directly above the ram opening (not the whole face)
                    float s = Mathf.Sign(b.center.z);
                    float face = b.center.z + s * b.size.z * 0.5f;
                    float h = Mathf.Min(bandH, b.size.y);
                    parts += Count(TncPresentCommon.BoxPart(root, "Band_" + n, cache, kit.chevron, new Vector3(b.center.x, b.min.y + h * 0.5f, face + s * 0.004f), new Vector3(b.size.x, h, 0.016f), Quaternion.identity, ShadowCastingMode.Off, uv));
                }
            }

            // ---- hydraulic cylinders (brass) behind the housings / on the roof -----------------------------------------
            if (hydraulicLength > 0.01f)
            {
                if (!ceiling)
                {
                    foreach (var kv in backs)
                    {
                        var b = kv.Value; float s = Mathf.Sign(b.center.x);
                        float x0 = b.center.x + s * b.size.x * 0.5f;
                        var c = new Vector3(x0 + s * hydraulicLength * 0.5f, (piston.jawBottom + piston.jawTop) * 0.5f, b.center.z);
                        if (kit.hydraulicPipeMesh != null)
                            parts += Count(TncPresentCommon.FitPart(root, "Hydraulic" + kv.Key, kit.hydraulicPipeMesh, kit.brass, c, new Vector3(hydraulicLength, 0.34f, 0.34f), Quaternion.identity, ShadowCastingMode.On));
                        else
                            parts += Count(TncPresentCommon.FitPart(root, "Hydraulic" + kv.Key, kit.Cylinder, kit.brass, c, new Vector3(0.34f, hydraulicLength, 0.34f), Quaternion.Euler(0f, 0f, 90f), ShadowCastingMode.On));
                        parts += Count(TncPresentCommon.FitPart(root, "HydraulicCap" + kv.Key, kit.Cylinder, kit.gunmetal, c + new Vector3(s * hydraulicLength * 0.5f, 0f, 0f), new Vector3(0.4f, 0.05f, 0.4f), Quaternion.Euler(0f, 0f, 90f), ShadowCastingMode.Off));
                    }
                }
                else if (hasRoof)
                {
                    var c = new Vector3(roof.center.x, roof.max.y + hydraulicLength * 0.5f, roof.center.z);
                    parts += Count(TncPresentCommon.FitPart(root, "TopCylinder", kit.Cylinder, kit.brass, c, new Vector3(0.5f, hydraulicLength, 0.5f), Quaternion.identity, ShadowCastingMode.On));
                    parts += Count(TncPresentCommon.FitPart(root, "TopCap", kit.Cylinder, kit.gunmetal, c + Vector3.up * (hydraulicLength * 0.5f), new Vector3(0.58f, 0.05f, 0.58f), Quaternion.identity, ShadowCastingMode.Off));
                }
            }

            // ---- ceiling guide rails (half inside the walls, ≤ 1 cm into the lane) -------------------------------------
            if (ceiling && railsOn && any)
            {
                float W = piston.laneWidth, L = piston.gateLength;
                float top = hasRoof ? roof.min.y : anyAll.max.y;
                for (int k = 0; k < 4; k++)
                {
                    float sx = (k & 1) == 0 ? -1f : 1f, sz = (k & 2) == 0 ? -1f : 1f;
                    var c = new Vector3(sx * (W * 0.5f + 0.03f), top * 0.5f, sz * (L * 0.5f - 0.15f));
                    parts += Count(TncPresentCommon.FitPart(root, "Rail" + k, kit.Cylinder, kit.brass, c, new Vector3(0.08f, top, 0.08f), Quaternion.identity, ShadowCastingMode.On));
                }
            }

            // ---- number plate + bulb frame + beacon ----------------------------------------------------------------------
            plateText = TncPresentCommon.ShortId(piston.pieceId, piston.name);
            Vector3 plateCentre; bool plate = false;
            if (!ceiling && hasGantry) { plateCentre = new Vector3(0f, gantry.max.y + 0.3f, gantry.center.z); plate = true; }
            else if (ceiling && hasLintelB) { plateCentre = new Vector3(0f, Mathf.Min(lintelB.max.y - 0.3f, lintelB.min.y + 0.65f), lintelB.min.z - 0.02f); plate = true; }
            else plateCentre = any ? new Vector3(0f, anyAll.max.y + 0.3f, 0f) : Vector3.up * 3.5f;
            if (numberPlateOn && plate && !string.IsNullOrEmpty(plateText)) parts += BuildPlate(root, cache, plateCentre, !ceiling);
            if (beaconOn)
            {
                var bp = ceiling ? (hasRoof ? new Vector3(roof.center.x + piston.laneWidth * 0.35f, roof.max.y + 0.12f, roof.center.z) : plateCentre + Vector3.up * 0.5f)
                                 : (hasGantry ? new Vector3(gantry.max.x - 0.35f, gantry.max.y + 0.12f, gantry.center.z) : plateCentre + Vector3.up * 0.5f);
                var dome = TncPresentCommon.FitPart(root, "BeaconDome", kit.Sphere, kit.accent, bp, new Vector3(0.22f, 0.22f, 0.22f), Quaternion.identity, ShadowCastingMode.Off);
                if (dome != null) { accents.Add(dome); parts++; } else missingAssets++;
                parts += Count(TncPresentCommon.FitPart(root, "BeaconBase", kit.Cylinder, kit.brass, bp - Vector3.up * 0.1f, new Vector3(0.26f, 0.06f, 0.26f), Quaternion.identity, ShadowCastingMode.Off));
                beacon = TncPresentCommon.AddLight(root, "BeaconLight", LightType.Point, bp + Vector3.up * 0.2f, Quaternion.identity, TncPalette.DangerLight, 0f, lightRange);
                if (beacon != null) beacon.enabled = false;
                // Round 4: the top beacon (≈ 3.7 m) can sit above the third-person frame, so each approach-side (-Z) housing face also gets
                // a beacon LENS at ≈ 1.7 m (jaws: Housing{i}_EndB; ceiling: Wall_L/Wall_R). Same accent group = same state colours.
                approachLenses = 0;
                foreach (var b in approachFaces)
                {
                    float y = Mathf.Min(1.7f, b.max.y - 0.2f);
                    var lc = new Vector3(b.center.x, y, b.min.z - 0.03f);
                    var lens = TncPresentCommon.FitPart(root, "ApproachBeacon" + approachLenses, kit.Cylinder, kit.accent, lc, new Vector3(0.2f, 0.05f, 0.2f), Quaternion.Euler(90f, 0f, 0f), ShadowCastingMode.Off);
                    if (lens != null) { accents.Add(lens); parts++; approachLenses++; } else missingAssets++;
                    parts += Count(TncPresentCommon.FitPart(root, "ApproachBeaconBezel" + approachLenses, kit.Cylinder, kit.brass, lc + new Vector3(0f, 0f, 0.015f), new Vector3(0.27f, 0.02f, 0.27f), Quaternion.Euler(90f, 0f, 0f), ShadowCastingMode.Off));
                }
            }

            // ---- rams (under Piston{i}, never under Head) ------------------------------------------------------------
            ramRoots.Clear(); rods.Clear(); rodFixed.Clear(); rodHeadOffset.Clear(); rodPiston.Clear(); rodPistonRoot.Clear();
            for (int i = 0; i < piston.PistonCount; i++)
            {
                var proot = pt.Find("Piston" + i);
                var head = proot != null ? proot.Find("Head") : null;
                var box = head != null ? head.GetComponent<BoxCollider>() : null;
                Bounds hb;
                if (box == null || !TncPresentCommon.TryLocalBounds(proot, box, out hb)) continue;
                var ram = TncPresentCommon.NewRoot(proot, RamName);
                ramRoots.Add(ram.gameObject);
                parts += Count(TncPresentCommon.BoxPart(ram, "RamBody", cache, kit.gunmetal, hb.center, hb.size - Vector3.one * 0.008f, Quaternion.identity, ShadowCastingMode.On, uv));
                // Round 2: every face the runner sees = neutral riveted steel plate + chevron BORDER + one large unlit STATE PANEL
                // (≥ 60 % of the face). The panel carries the danger state so the red dominates the ram as strongly as the greybox face did.
                // Jaws: lane face (x) + both edge faces (±z). Ceiling: underside (-y) + both edge faces (±z, the front edge faces the approach).
                float border = heavy ? 0.16f : 0.1f;
                Vector3 n;
                if (!ceiling)
                {
                    float s = i == 0 ? -1f : 1f;                                   // piston 0 = left (-X), Geometry.cs:43
                    n = new Vector3(-s, 0f, 0f);
                    var fc = new Vector3(hb.center.x - s * hb.size.x * 0.5f, hb.center.y, hb.center.z);
                    parts += RamFace(ram, cache, "Face", fc, n, Vector3.forward, Vector3.up, hb.size.z, hb.size.y, border);
                    for (int sz = -1; sz <= 1; sz += 2)
                        parts += RamFace(ram, cache, sz < 0 ? "EdgeFront" : "EdgeBack", new Vector3(hb.center.x, hb.center.y, hb.center.z + sz * hb.size.z * 0.5f),
                                         new Vector3(0f, 0f, sz), Vector3.right, Vector3.up, hb.size.x, hb.size.y, border);
                    // telescoping rod: from the housing back (inner face) to the head's back face
                    Bounds back;
                    if (backs.TryGetValue(i, out back))
                    {
                        float inner = back.center.x + n.x * back.size.x * 0.5f;     // inner face of the back plate (toward the lane)
                        float headBack = hb.center.x - n.x * hb.size.x * 0.5f;      // back face of the head, piston-root local
                        AddRod(root, i, new Vector3(inner, hb.center.y + proot.localPosition.y, hb.center.z + proot.localPosition.z),
                               new Vector3(headBack, hb.center.y, hb.center.z), 0.12f);
                    }
                }
                else
                {
                    n = Vector3.down;
                    var fc = new Vector3(hb.center.x, hb.center.y - hb.size.y * 0.5f, hb.center.z);
                    parts += RamFace(ram, cache, "Underside", fc, n, Vector3.right, Vector3.forward, hb.size.x, hb.size.z, border);
                    for (int sz = -1; sz <= 1; sz += 2)
                        parts += RamFace(ram, cache, sz < 0 ? "EdgeFront" : "EdgeBack", new Vector3(hb.center.x, hb.center.y, hb.center.z + sz * hb.size.z * 0.5f),
                                         new Vector3(0f, 0f, sz), Vector3.right, Vector3.up, hb.size.x, hb.size.y, border);
                    if (hasRoof)
                    {
                        float headTop = hb.center.y + hb.size.y * 0.5f;
                        AddRod(root, i, new Vector3(hb.center.x + proot.localPosition.x, roof.min.y, hb.center.z + proot.localPosition.z),
                               new Vector3(hb.center.x, headTop, hb.center.z), 0.16f);
                    }
                }
                TncPresentCommon.StripColliders(ram.gameObject);
            }

            ResolveConcealed();
            TncPresentCommon.HideRenderers(concealed);
            TncPresentCommon.StripColliders(shellRoot);
            generatedMeshes.AddRange(cache.Created);
            UpdateRods();
            Bound = false;
            ApplyRestState();                                    // edit-mode look = runtime rest state (Idle, neutral, beacon off)
            LastBuild = "built " + parts + " parts, rams " + ramRoots.Count + ", rods " + rods.Count + ", state panels " + panels.Count +
                        " (min area " + PanelAreaRatio.ToString("0.00") + "), plate '" + plateText + "', concealed " + concealed.Count + ", missing " + missingAssets;
            TncPresentCommon.MarkDirty(this);
            TncPresentCommon.MarkDirty(piston.gameObject);
            return parts;
        }

        int Count(Renderer r) { if (r == null) { missingAssets++; return 0; } return 1; }

        /// <summary>
        /// One ram face: steel plate (−4..+4 mm about the collider face), chevron border bars (0..+8 mm) and an unlit state panel
        /// (+2..+10 mm, inset 2 cm inside the border) — never more than 1 cm proud of the head collider. u/v are the in-plane axes.
        /// </summary>
        int RamFace(Transform ram, TncMeshCache cache, string name, Vector3 fc, Vector3 n, Vector3 u, Vector3 v, float su, float sv, float b)
        {
            int parts = 0;
            Vector3 au = Abs(u), av = Abs(v), an = Abs(n);
            b = Mathf.Min(b, 0.2f * Mathf.Min(su, sv));
            parts += Count(TncPresentCommon.BoxPart(ram, name + "_Plate", cache, kit.steelLacquer, fc, au * su + av * sv + an * 0.008f, Quaternion.identity, ShadowCastingMode.Off, kit.uvPerMetre));
            var bc = fc + n * 0.004f;
            parts += Count(TncPresentCommon.BoxPart(ram, name + "_BorderA", cache, kit.chevron, bc + v * (sv * 0.5f - b * 0.5f), au * su + av * b + an * 0.008f, Quaternion.identity, ShadowCastingMode.Off, kit.uvPerMetre));
            parts += Count(TncPresentCommon.BoxPart(ram, name + "_BorderB", cache, kit.chevron, bc - v * (sv * 0.5f - b * 0.5f), au * su + av * b + an * 0.008f, Quaternion.identity, ShadowCastingMode.Off, kit.uvPerMetre));
            parts += Count(TncPresentCommon.BoxPart(ram, name + "_BorderC", cache, kit.chevron, bc + u * (su * 0.5f - b * 0.5f), au * b + av * (sv - 2f * b) + an * 0.008f, Quaternion.identity, ShadowCastingMode.Off, kit.uvPerMetre));
            parts += Count(TncPresentCommon.BoxPart(ram, name + "_BorderD", cache, kit.chevron, bc - u * (su * 0.5f - b * 0.5f), au * b + av * (sv - 2f * b) + an * 0.008f, Quaternion.identity, ShadowCastingMode.Off, kit.uvPerMetre));
            float pu = Mathf.Max(0.05f, su - 2f * b - 0.04f), pv = Mathf.Max(0.05f, sv - 2f * b - 0.04f);
            // state panel +2..+8 mm (dark at rest, solid red Advance/Dwell, red fading in Retract)
            var panel = TncPresentCommon.BoxPart(ram, name + "_StatePanel", cache, kit.accent, fc + n * 0.005f, au * pu + av * pv + an * 0.006f, Quaternion.identity, ShadowCastingMode.Off, 1f);
            if (panel != null) { panels.Add(panel); parts++; } else missingAssets++;
            // Round 3: Warning hatch overlay +9..+9.6 mm (bold 45° red hatch, 50 % coverage, 0.5 m period): PATTERN, not motion,
            // separates Warning from Advance under ReduceMotion (ENV-13, VFX-15). Hidden except in Warning.
            var hatch = TncPresentCommon.BoxPart(ram, name + "_WarnHatch", cache, kit.hatchOverlay, fc + n * 0.0093f, au * pu + av * pv + an * 0.0006f, Quaternion.identity, ShadowCastingMode.Off, 0.5f);
            if (hatch != null) { hatch.enabled = false; hatches.Add(hatch); parts++; } else missingAssets++;
            // Round 3: thin white halt frame (4 cm) over the border's inner edge, +9..+10 mm. Hidden except after SafetyResolved.
            float fw = 0.04f;
            var frame = cache.BoxSet(new[]
            {
                new Bounds(v * (sv * 0.5f - b), au * (su - 2f * b + fw) + av * fw + an * 0.001f),
                new Bounds(-v * (sv * 0.5f - b), au * (su - 2f * b + fw) + av * fw + an * 0.001f),
                new Bounds(u * (su * 0.5f - b), au * fw + av * (sv - 2f * b + fw) + an * 0.001f),
                new Bounds(-u * (su * 0.5f - b), au * fw + av * (sv - 2f * b + fw) + an * 0.001f),
            }, 1f, "TNC_H09_HaltFrame");
            var hf = TncPresentCommon.Part(ram, name + "_HaltFrame", frame, kit.accent, fc + n * 0.0095f, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, false);
            if (hf != null) { hf.enabled = false; haltFrames.Add(hf); parts++; } else missingAssets++;
            float ratio = (pu * pv) / Mathf.Max(1e-4f, su * sv);
            minPanelRatio = Mathf.Min(minPanelRatio, ratio);
            return parts;
        }

        static Vector3 Abs(Vector3 v) { return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z)); }

        void AddRod(Transform root, int pistonIndex, Vector3 fixedEnd, Vector3 headOffset, float diameter)
        {
            var g = TncPresentCommon.Group(root, "Rod" + pistonIndex, fixedEnd, Quaternion.identity);
            var r = TncPresentCommon.Part(g, "RodMesh", kit.Cylinder, kit.steelLacquer, Vector3.zero, Quaternion.identity, new Vector3(diameter, 0.5f, diameter), ShadowCastingMode.Off);
            if (r == null) { missingAssets++; return; }
            rods.Add(g); rodFixed.Add(fixedEnd); rodHeadOffset.Add(headOffset); rodPiston.Add(pistonIndex);
            rodPistonRoot.Add(piston.transform.Find("Piston" + pistonIndex));
        }

        /// <summary>Gate number plate: brass frame, dark face, glyph quads from the kit atlas, warm bulbs around it.</summary>
        int BuildPlate(Transform root, TncMeshCache cache, Vector3 centre, bool standing)
        {
            int parts = 0;
            string text = plateText.Length > 4 ? plateText.Substring(plateText.Length - 4) : plateText;
            float gw = 0.22f, w = Mathf.Max(0.6f, text.Length * gw + 0.3f), h = 0.42f;
            var g = TncPresentCommon.Group(root, "NumberPlate", centre, Quaternion.identity);
            parts += Count(TncPresentCommon.BoxPart(g, "Frame", cache, kit.brass, Vector3.zero, new Vector3(w, h, 0.05f), Quaternion.identity, ShadowCastingMode.On, 2f));
            parts += Count(TncPresentCommon.BoxPart(g, "Face", cache, kit.gunmetal, new Vector3(0f, 0f, -0.026f), new Vector3(w - 0.08f, h - 0.08f, 0.004f), Quaternion.identity, ShadowCastingMode.Off, 2f));
            if (standing) parts += Count(TncPresentCommon.BoxPart(g, "Stand", cache, kit.gunmetal, new Vector3(0f, -h * 0.5f - 0.13f, 0f), new Vector3(0.08f, 0.26f, 0.08f), Quaternion.identity, ShadowCastingMode.On, 2f));
            string chars = kit.glyphChars ?? "";
            for (int k = 0; k < text.Length; k++)
            {
                int idx = chars.IndexOf(text[k]);
                if (idx < 0 || kit.glyphs == null) continue;
                float x = -(text.Length - 1) * gw * 0.5f + k * gw;
                parts += Count(TncPresentCommon.Part(g, "Glyph" + k, cache.GlyphQuad(idx, kit.glyphColumns, kit.glyphRows), kit.glyphs, new Vector3(x, 0f, -0.03f), Quaternion.identity, new Vector3(gw * 0.95f, h - 0.12f, 1f), ShadowCastingMode.Off, false));
            }
            int nb = Mathf.Clamp(Mathf.RoundToInt((w + h) * 2f / 0.17f), 8, 24);   // round 2: 0.12 m bulbs, ~0.17 m apart
            for (int k = 0; k < nb; k++)
            {
                float t = (float)k / nb, per = 2f * (w + h), d = t * per;
                Vector3 p;
                if (d < w) p = new Vector3(-w * 0.5f + d, h * 0.5f, -0.03f);
                else if (d < w + h) p = new Vector3(w * 0.5f, h * 0.5f - (d - w), -0.03f);
                else if (d < 2f * w + h) p = new Vector3(w * 0.5f - (d - w - h), -h * 0.5f, -0.03f);
                else p = new Vector3(-w * 0.5f, -h * 0.5f + (d - 2f * w - h), -0.03f);
                var b = TncPresentCommon.Part(g, "Bulb" + k, kit.Bulb, kit.bulb, p - new Vector3(0f, 0f, 0.03f), Quaternion.identity, Vector3.one * TncPresentCommon.BulbSize, ShadowCastingMode.Off, false);
                if (b != null) { bulbs.Add(b); parts++; } else missingAssets++;
            }
            return parts;
        }

        void ResolveConcealed()
        {
            concealed.RemoveAll(r => r == null);
            if (piston == null) return;
            var pt = piston.transform;
            var stat = pt.Find("Static");
            if (stat != null)
                foreach (var r in stat.GetComponentsInChildren<Renderer>(true))
                    if (r.gameObject.name != "Footprint" && !concealed.Contains(r)) concealed.Add(r);
            for (int i = 0; i < 2; i++)
            {
                var p = pt.Find("Piston" + i);
                if (p == null) continue;
                TncPresentCommon.AddRenderer(concealed, p, "Head");
                TncPresentCommon.AddRenderer(concealed, p, "FaceStrip");
                TncPresentCommon.AddRenderer(concealed, p, "EdgeA");
                TncPresentCommon.AddRenderer(concealed, p, "EdgeB");
            }
        }

        public void Clear()
        {
            Unsubscribe();
            TncPresentCommon.ShowRenderers(concealed);
            concealed.Clear();
            if (shellRoot != null) TncPresentCommon.DestroySafe(shellRoot);
            foreach (var r in ramRoots) if (r != null) TncPresentCommon.DestroySafe(r);
            if (piston != null)
            {
                TncPresentCommon.DestroyChildrenNamed(piston.transform, ShellName);
                for (int i = 0; i < 2; i++) TncPresentCommon.DestroyChildrenNamed(piston.transform.Find("Piston" + i), RamName);
            }
            shellRoot = null; beacon = null;
            ramRoots.Clear(); accents.Clear(); bulbs.Clear(); panels.Clear(); hatches.Clear(); haltFrames.Clear(); minPanelRatio = 1f;
            rods.Clear(); rodFixed.Clear(); rodHeadOffset.Clear(); rodPiston.Clear(); rodPistonRoot.Clear();
            TncPresentCommon.DestroyGeneratedMeshes(generatedMeshes);
            Bound = false;
            TncPresentCommon.MarkDirty(this);
        }

        /// <summary>Telescoping rods: stretch each rod between its fixed end and the head end (piston root moves every fixed step).</summary>
        void UpdateRods()
        {
            if (piston == null) return;
            for (int k = 0; k < rods.Count; k++)
            {
                var g = rods[k];
                if (g == null) continue;
                var proot = k < rodPistonRoot.Count ? rodPistonRoot[k] : null;
                if (proot == null) continue;
                Vector3 headEnd = proot.localPosition + proot.localRotation * rodHeadOffset[k];
                Vector3 a = rodFixed[k], d = headEnd - a;
                float len = d.magnitude;
                if (len < 0.01f) { if (g.gameObject.activeSelf) g.gameObject.SetActive(false); continue; }
                if (!g.gameObject.activeSelf) g.gameObject.SetActive(true);
                var pos = (a + headEnd) * 0.5f;
                var rot = Quaternion.FromToRotation(Vector3.up, d / len);
                if ((g.localPosition - pos).sqrMagnitude > 1e-8f) g.localPosition = pos;
                if (Quaternion.Angle(g.localRotation, rot) > 0.01f) g.localRotation = rot;
                var mesh = g.childCount > 0 ? g.GetChild(0) : null;
                if (mesh != null)
                {
                    var s = mesh.localScale;
                    float sy = len * 0.5f;                                      // built-in cylinder height 2
                    if (!Mathf.Approximately(s.y, sy)) { s.y = sy; mesh.localScale = s; }
                }
            }
        }

        // =================================================================================================================
        // Runtime drive
        // =================================================================================================================

        // [ExecuteAlways]: Edit Mode only re-applies the rest look on enable (property blocks are not serialized).
        void OnEnable() { Bound = false; if (!Application.isPlaying) ApplyRestState(); }
        void OnDisable() { Unsubscribe(); Bound = false; }

        void EnsureDriveGroups()
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            accentGroup = new TncTintGroup(accents);
            panelGroup = new TncTintGroup(panels);
            hatchGroup = new TncTintGroup(hatches);
            haltGroup = new TncTintGroup(haltFrames);
            var lists = new List<Renderer>[] { new List<Renderer>(), new List<Renderer>() };
            for (int i = 0; i < bulbs.Count; i++) lists[i % 2].Add(bulbs[i]);
            bulbGroups = new[] { new TncTintGroup(lists[0]), new TncTintGroup(lists[1]) };
            lastChaseStep = int.MinValue;
        }

        /// <summary>At-rest look (phase Idle, no halt) through the same drive code as runtime. End of Build() and Edit-Mode OnEnable.</summary>
        public void ApplyRestState()
        {
            EnsureDriveGroups();
            haltLatched = false;
            ApplyPhase(PistonPhase.Idle, forceReducedMotion || TncPresentCommon.ReducedMotion, 0f);
            StateShown = PistonPhase.Idle;
        }

        void Unsubscribe()
        {
            if (subscribed != null) { subscribed.PhaseChanged -= OnPhase; subscribed.SafetyResolved -= OnSafety; Subscriptions -= 2; }
            subscribed = null;
        }

        void TryBind()
        {
            if (piston == null) piston = GetComponentInParent<H09PistonCrusher>();
            if (piston == null || !piston.isActiveAndEnabled) return;
            if (shellRoot == null || ramRoots.Count < piston.PistonCount || ramRoots.Exists(r => r == null))
            {
                if (kit == null) return;
                if (Build() == 0) return;
            }
            EnsureDriveGroups();
            ResolveConcealed();
            Unsubscribe();
            piston.PhaseChanged += OnPhase; piston.SafetyResolved += OnSafety; subscribed = piston; Subscriptions += 2;
            StateShown = piston.Phase; phaseStart = Time.time; haltLatched = false;
            Bound = true;
        }

        void OnPhase(H09PistonCrusher p, int cycle, PistonPhase phase)
        {
            PhaseEvents++;
            phaseStart = Time.time;
            if (phase == PistonPhase.Warning || phase == PistonPhase.Off) haltLatched = false;   // white until the next Warning
        }

        void OnSafety(H09PistonCrusher p, int pistonIndex, int cycle, PistonObstruction cause)
        {
            HaltEvents++;
            haltLatched = true;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (!Bound) TryBind();
        }

        void LateUpdate()
        {
            if (!Application.isPlaying || !Bound) return;
            if (piston == null) { Bound = false; return; }
            ReHides += TncPresentCommon.HideRenderers(concealed);
            bool reduced = forceReducedMotion || TncPresentCommon.ReducedMotion;
            ReducedShown = reduced;
            var ph = piston.Phase;
            if (ph != StateShown) { StateShown = ph; }
            ApplyPhase(ph, reduced, Time.time);
            UpdateRods();
        }

        void ApplyPhase(PistonPhase ph, bool reduced, float now)
        {
            // Round 3 state table — pattern carries the state, motion is only an extra (ENV-13, VFX-15):
            //   Off/Idle  : panel dark, no hatch
            //   Warning   : panel dark + bold red 45° hatch (≈ 50 %); the hatch pulses ≤ 2 Hz ±25 % only when motion is allowed
            //   Advance/Dwell : solid red panel, no hatch
            //   Retract   : solid red fading to dark over retractSeconds, no hatch
            //   Safety halt (SafetyResolved, until the next Warning/Off): panel keeps its state; only the thin frame turns white.
            Color dark = TncPalette.Gunmetal * 1.25f;
            Color c, pc; float li; bool hatchOn = false; float hk = 1f;
            switch (ph)
            {
                case PistonPhase.Off: c = TncPalette.Neutral * 0.55f; pc = dark; li = 0f; break;
                case PistonPhase.Warning:
                {
                    hk = TncPresentCommon.Pulse(now, PulseHz, 0.25f, reduced || piston.reducedFlashing);
                    c = TncPalette.Danger * hk; pc = dark; hatchOn = true; li = lightIntensity * 0.35f * hk; break;
                }
                case PistonPhase.Advance:
                case PistonPhase.Dwell: c = TncPalette.Danger; pc = TncPalette.Danger; li = lightIntensity; break;
                case PistonPhase.Retract:
                {
                    float t = Mathf.Clamp01((now - phaseStart) / Mathf.Max(0.05f, piston.retractSeconds));
                    c = Color.Lerp(TncPalette.Danger, TncPalette.Neutral, t); pc = Color.Lerp(TncPalette.Danger, dark, t); li = lightIntensity * (1f - t); break;
                }
                default: c = TncPalette.Neutral; pc = dark; li = 0f; break;
            }
            c *= accentIntensity; c.a = 1f;
            bool redPanel = ph == PistonPhase.Advance || ph == PistonPhase.Dwell || ph == PistonPhase.Retract;
            if (redPanel) pc *= accentIntensity;
            pc.a = 1f;
            AccentShown = c; PanelShown = pc; HatchShown = hatchOn;
            accentGroup.Apply(mpb, c, c);
            panelGroup.Apply(mpb, pc, pc);
            hatchGroup.SetVisible(hatchOn);
            if (hatchOn) { var hc = TncPalette.Danger * (accentIntensity * hk); hc.a = 1f; hatchGroup.Apply(mpb, hc, hc); }
            haltGroup.SetVisible(haltLatched);
            if (haltLatched) haltGroup.Apply(mpb, TncPalette.White, TncPalette.White);
            Color beaconColor = TncPalette.DangerLight;
            if (beacon != null)
            {
                bool on = li > 0.001f;
                if (beacon.enabled != on) beacon.enabled = on;
                beacon.intensity = li; beacon.range = lightRange;
                if (beacon.color != beaconColor) beacon.color = beaconColor;
            }

            // plate bulbs: slow alternating marquee (1 step/s), steady when reduced; warm white only
            bool steady = reduced || !bulbChase;
            int step = steady ? 0 : Mathf.FloorToInt(now);
            if (step != lastChaseStep || steady != lastSteady)
            {
                lastChaseStep = step; lastSteady = steady;
                for (int g = 0; g < bulbGroups.Length; g++)
                {
                    float b = steady ? 0.8f : ((g + step) % 2 == 0 ? 1f : 0.45f);
                    var bc = TncPalette.BulbWarm * b; bc.a = 1f;
                    bulbGroups[g].Apply(mpb, bc, TncPalette.BulbWarm * (TncPresentCommon.BulbEmission * b));
                }
            }
        }
    }
}
