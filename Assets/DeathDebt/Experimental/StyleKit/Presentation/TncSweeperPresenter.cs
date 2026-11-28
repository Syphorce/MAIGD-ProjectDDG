using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeathDebt.Experimental.CourseKit;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6-R02 WP-03 presenter A - Rotating Sweeper, "carnival ride turned weapon" (spec section 3.A).
    /// <para><b>Reads only:</b> <c>CourseSweeperWarning.Level</c> (CourseSweeperWarning.cs:50), its private serialized
    /// <c>rotator</c>/<c>sweepRadius</c>/<c>warningRenderers</c> fields (:17, :25, :31; read-only reflection at Build/bind), and the
    /// <c>CourseRotator</c> transform / <c>localAxis</c> / <c>SignedDegreesPerSecond</c> (CourseRotator.cs:24, :39).</para>
    /// <para><b>Shell</b> <c>TNC_Shell_Sweeper</c> is parented under the rotator root so it spins with it (CourseRotator.cs:85 sets the
    /// root's localRotation every Update). The floor ring <c>TNC_Shell_SweeperRing</c> is a sibling of the rotator (it must not spin).
    /// No colliders. Concealed: hub renderer + the 4 arm renderers (Renderer.enabled = false; their MeshColliders and the
    /// <c>MGPS_ArmImpact</c> triggers are untouched; the warning's property-block tint keeps running on them invisibly).</para>
    /// <para><b>Inventory section 6 constraints honoured:</b> the warning's ShowTint/ClearTint overwrite property blocks only on its own
    /// <c>warningRenderers</c> (CourseSweeperWarning.cs:144-176), never on shell parts; children stay under the rotator. RISK: if a scene
    /// ever serializes an EMPTY <c>warningRenderers</c>, Awake (:59-60) takes ALL rotator child renderers, including this shell.</para>
    /// <para><b>Round 5 state table</b> (every state differs by pattern or value, so it survives ReduceMotion and greyscale):
    /// None = warning BANDS dim neutral (top band + both side bands + tip plate), light top RIMS on, hub light OFF;
    /// Approaching = the same bands solid yellow #FFD23F (visible from any approach direction: top, both vertical faces, tip), rims on,
    /// hub light yellow (inside the hub at arm height: it lights the arms, not the cap);
    /// Imminent = bands OFF and a white edge FRAME outlining every arm (12 box edges) - an outline instead of a fill, value-capped below
    /// the bloom threshold (<see cref="maxAccentValue"/>), soft ≤ 2 Hz pulse only when motion is allowed; rims off; hub light white.
    /// Hub bulbs: moderate warm emission (<see cref="bulbEmission"/>), marquee chase 0.75 steps/s only when motion is allowed; never yellow.
    /// Cap: toned down by property block (<see cref="capTint"/>, low smoothness) so the drum top is not the brightest thing in frame.</para>
    /// <para><b>Treatments</b>: CarnivalPlum = plum drum + prize-wheel cap; SteelShowroom = neutral riveted-steel drum, brass bands and a
    /// brass cap disc (no plum anywhere: purple stays on the show layer).</para>
    /// <para><b>Tunables (manifest fields, valid ranges)</b>:
    /// <c>treatment</c> enum {CarnivalPlum, SteelShowroom} (Build); <c>accentIntensity</c> 0.25..3; <c>maxAccentValue</c> 0.5..1.2;
    /// <c>lightIntensity</c> 0..8; <c>lightRange</c> 1..12; <c>bulbChase</c> bool; <c>bulbEmission</c> 0.5..2.5; <c>bulbCount</c> 8..32 (Build);
    /// <c>imminentPulseHz</c> 0.5..2; <c>capTint</c> 0.3..1; <c>rimOn</c> bool (Build); <c>rimBrightness</c> 0.3..0.8; <c>floorRingOn</c> bool (Build);
    /// <c>ringRadiusOverride</c> 0 (= read warning sweepRadius) or 1..8 (Build); <c>ringWidth</c> 0.1..0.6 (Build);
    /// <c>forceReducedMotion</c> bool. "(Build)" = applied by the next Build().</para>
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [AddComponentMenu("TNC/StyleKit/Sweeper Presenter")]
    public sealed class TncSweeperPresenter : MonoBehaviour
    {
        public enum Treatment { CarnivalPlum = 0, SteelShowroom = 1 }

        public const string ShellName = "TNC_Shell_Sweeper";
        public const string RingName = "TNC_Shell_SweeperRing";
        const float ChaseStepHz = 0.75f;
        const float FrameWidth = 0.06f;                       // Imminent edge frame bar (centred on the arm box edges, ≤ 3 cm proud)
        static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        [Header("References")]
        public TncShellKit kit;
        [Tooltip("The sweeper warning (GP_SweeperWarning). Its rotator / radius / arm renderers are read from it when the fields below are empty.")]
        public CourseSweeperWarning warning;
        [Tooltip("Rotator root ('Rectangular Sweeper'). Empty = the warning's rotator.")]
        public CourseRotator rotator;
        [Tooltip("Hub renderer to conceal. Empty = rotator child 'Cylinder'.")]
        public Renderer hubRenderer;
        [Tooltip("Arm renderers to conceal and to fit arms to. Empty = the warning's warningRenderers.")]
        public List<Renderer> armRenderers = new List<Renderer>();

        [Header("Tunables (manifest)")]
        public Treatment treatment = Treatment.SteelShowroom;
        [Range(0.25f, 3f)] public float accentIntensity = 1f;
        [Tooltip("Round 5: largest colour channel any warning accent may reach (unlit). Keeps white/yellow under the bloom threshold so a state keeps its shape.")]
        [Range(0.5f, 1.2f)] public float maxAccentValue = 0.9f;
        [Range(0f, 8f)] public float lightIntensity = 0.8f;
        [Range(1f, 12f)] public float lightRange = 6f;
        public bool bulbChase = true;
        [Tooltip("Round 5: hub bulb HDR emission at full brightness (kit default 2.5 elsewhere; the hub stays moderate).")]
        [Range(0.5f, 2.5f)] public float bulbEmission = 1.2f;
        [Range(8, 32)] public int bulbCount = 16;
        [Range(0.5f, 2f)] public float imminentPulseHz = 1.5f;
        [Tooltip("Round 5: cap albedo multiplier (property block); lower = darker drum top.")]
        [Range(0.3f, 1f)] public float capTint = 0.55f;
        [Tooltip("Round 5: light top-edge rims on the arms (figure-ground against a dark floor). Never red.")]
        public bool rimOn = true;
        [Range(0.3f, 0.8f)] public float rimBrightness = 0.6f;
        public bool floorRingOn = true;
        [Range(0f, 8f)] public float ringRadiusOverride = 0f;
        [Range(0.1f, 0.6f)] public float ringWidth = 0.3f;
        public bool forceReducedMotion;

        [Header("Built parts (written by Build)")]
        [SerializeField] GameObject shellRoot;
        [SerializeField] GameObject ringRoot;
        [SerializeField] List<Renderer> accentStrips = new List<Renderer>();     // warning bands (top, lead, trail, tip) per arm
        [SerializeField] List<Renderer> imminentExtras = new List<Renderer>();   // round 5: one edge-frame mesh per arm (Imminent)
        [SerializeField] List<Renderer> rims = new List<Renderer>();             // round 5: light top-edge rims (static)
        [SerializeField] List<Renderer> bulbs = new List<Renderer>();
        [SerializeField] List<Renderer> concealed = new List<Renderer>();
        [SerializeField] Renderer capRenderer;
        [SerializeField] Light hubLight;
        [SerializeField] List<Mesh> generatedMeshes = new List<Mesh>();
        [SerializeField] float ringRadiusUsed;
        [SerializeField] int missingAssets;

        // ---- QA receipts ----------------------------------------------------------------------------------------------
        public bool Bound { get; private set; }
        public SweepWarningLevel StateShown { get; private set; }
        public int LevelChanges { get; private set; }
        public int ReHides { get; private set; }
        public int GreyboxHidden { get { return TncPresentCommon.CountHidden(concealed); } }
        public int ConcealedCount { get { return concealed.Count; } }
        public int ShellCount { get { return TncPresentCommon.CountRenderers(shellRoot) + TncPresentCommon.CountRenderers(ringRoot); } }
        public int ShellColliders { get { return TncPresentCommon.CountColliders(shellRoot) + TncPresentCommon.CountColliders(ringRoot); } }
        /// <summary>Warning band parts (4 per arm: top, lead side, trail side, tip).</summary>
        public int AccentCount { get { return accentStrips.Count; } }
        /// <summary>Imminent edge frames (1 per arm) and whether they are lit now.</summary>
        public int ImminentShapeCount { get { return imminentExtras.Count; } }
        public bool ImminentShapeShown { get; private set; }
        public bool BandsShown { get; private set; }
        public int RimCount { get { return rims.Count; } }
        public int BulbCount { get { return bulbs.Count; } }
        public float RingRadiusUsed { get { return ringRadiusUsed; } }
        public int MissingAssets { get { return missingAssets; } }
        public bool ReducedShown { get; private set; }
        public float LightIntensityShown { get { return hubLight != null && hubLight.enabled ? hubLight.intensity : 0f; } }
        public Color AccentShown { get; private set; }
        /// <summary>Largest channel of the accent colour shown now (must stay ≤ maxAccentValue).</summary>
        public float AccentPeakShown { get; private set; }
        public string LastBuild { get; private set; } = "";

        MaterialPropertyBlock mpb;
        TncTintGroup accentGroup, imminentGroup, rimGroup;
        TncTintGroup[] bulbGroups;
        int lastChaseStep = int.MinValue;
        bool lastBulbsSteady;
        float lastBulbEmission = -1f;

        void OnValidate() { ClampTunables(); }

        /// <summary>Clamps every tunable to its documented range (manifest read-back sees the clamped value).</summary>
        public void ClampTunables()
        {
            accentIntensity = Mathf.Clamp(accentIntensity, 0.25f, 3f);
            maxAccentValue = Mathf.Clamp(maxAccentValue, 0.5f, 1.2f);
            lightIntensity = Mathf.Clamp(lightIntensity, 0f, 8f);
            lightRange = Mathf.Clamp(lightRange, 1f, 12f);
            bulbEmission = Mathf.Clamp(bulbEmission, 0.5f, 2.5f);
            bulbCount = Mathf.Clamp(bulbCount, 8, 32);
            imminentPulseHz = Mathf.Clamp(imminentPulseHz, 0.5f, 2f);
            capTint = Mathf.Clamp(capTint, 0.3f, 1f);
            rimBrightness = Mathf.Clamp(rimBrightness, 0.3f, 0.8f);
            ringRadiusOverride = ringRadiusOverride <= 0f ? 0f : Mathf.Clamp(ringRadiusOverride, 1f, 8f);
            ringWidth = Mathf.Clamp(ringWidth, 0.1f, 0.6f);
        }

        void ResolveRefs()
        {
            if (warning == null) warning = GetComponentInParent<CourseSweeperWarning>();
            if (rotator == null && warning != null) rotator = TncPresentCommon.ReadField<CourseRotator>(warning, "rotator", null);
            if (rotator == null) rotator = GetComponentInParent<CourseRotator>();
            if (rotator == null) return;
            if (hubRenderer == null)
            {
                var hub = rotator.transform.Find("Cylinder");
                if (hub != null) hubRenderer = hub.GetComponent<Renderer>();
            }
            armRenderers.RemoveAll(r => r == null);
            if (armRenderers.Count == 0 && warning != null)
            {
                var arr = TncPresentCommon.ReadField<Renderer[]>(warning, "warningRenderers", null);
                if (arr != null) foreach (var r in arr) if (r != null && r != hubRenderer && !armRenderers.Contains(r)) armRenderers.Add(r);
            }
        }

        // =================================================================================================================
        // Build / Clear (Editor-callable, idempotent)
        // =================================================================================================================

        /// <summary>Destroys and recreates only this presenter's TNC_Shell* objects from the sweeper's actual geometry. Returns parts built.</summary>
        public int Build()
        {
            ClampTunables();
            ResolveRefs();
            if (kit == null || rotator == null) { LastBuild = "skipped: " + (kit == null ? "kit missing" : "rotator missing"); return 0; }
            Clear();
            missingAssets = 0;
            var cache = new TncMeshCache();
            var rt = rotator.transform;
            var root = TncPresentCommon.NewRoot(rt, ShellName);
            shellRoot = root.gameObject;
            Vector3 axis = rotator.localAxis.sqrMagnitude > 1e-6f ? rotator.localAxis.normalized : Vector3.up;
            float spinSign = rotator.SignedDegreesPerSecond >= 0f ? 1f : -1f;
            bool steelShow = treatment == Treatment.SteelShowroom;
            int parts = 0;

            // ---- hub drum --------------------------------------------------------------------------------------------
            Bounds hb;
            if (!TncPresentCommon.TryLocalBounds(rt, hubRenderer, out hb)) hb = new Bounds(new Vector3(0f, 0f, 0f), new Vector3(1.2f, 2f, 1.2f));
            float diam = Mathf.Max(hb.size.x, hb.size.z) * 1.02f, hH = hb.size.y;
            Vector3 hc = hb.center;
            var body = steelShow ? kit.steelLacquer : kit.plumLacquer;
            parts += Count(TncPresentCommon.FitPart(root, "Hub_Drum", kit.Octagon, body, hc, new Vector3(diam, hH, diam), Quaternion.identity, ShadowCastingMode.On));
            float band = Mathf.Min(0.1f, hH * 0.08f);
            parts += Count(TncPresentCommon.FitPart(root, "Hub_BrassTop", kit.Cylinder, kit.brass, hc + Vector3.up * (hH * 0.5f - band * 0.5f), new Vector3(diam * 1.04f, band, diam * 1.04f), Quaternion.identity, ShadowCastingMode.Off));
            parts += Count(TncPresentCommon.FitPart(root, "Hub_BrassBottom", kit.Cylinder, kit.brass, hc - Vector3.up * (hH * 0.5f - band * 0.5f), new Vector3(diam * 1.04f, band, diam * 1.04f), Quaternion.identity, ShadowCastingMode.Off));
            // Cap: CarnivalPlum = prize-wheel quad (plum segments, show layer); SteelShowroom = plain brass disc (no plum).
            capRenderer = steelShow
                ? TncPresentCommon.FitPart(root, "Hub_BrassCap", kit.Cylinder, kit.brass, hc + Vector3.up * (hH * 0.5f + 0.01f), new Vector3(diam * 0.9f, 0.02f, diam * 0.9f), Quaternion.identity, ShadowCastingMode.Off)
                : TncPresentCommon.Part(root, "Hub_PrizeWheelCap", kit.Quad, kit.prizeWheel, hc + Vector3.up * (hH * 0.5f + 0.004f), Quaternion.Euler(90f, 0f, 0f), new Vector3(diam * 0.92f, diam * 0.92f, 1f), ShadowCastingMode.Off);
            parts += Count(capRenderer);

            bulbs.Clear();
            float br = diam * 0.5f * 1.04f + 0.05f, by = hc.y + hH * 0.5f - band - 0.1f, bs = TncPresentCommon.BulbSize;
            for (int i = 0; i < bulbCount; i++)
            {
                float a = 2f * Mathf.PI * i / bulbCount;
                var p = new Vector3(hc.x + Mathf.Cos(a) * br, by, hc.z + Mathf.Sin(a) * br);
                var r = TncPresentCommon.Part(root, "Hub_Bulb_" + i, kit.Bulb, kit.bulb, p, Quaternion.identity, Vector3.one * bs, ShadowCastingMode.Off, false);
                if (r != null) bulbs.Add(r); else missingAssets++;
            }
            parts += bulbs.Count;

            // ---- arms ------------------------------------------------------------------------------------------------
            accentStrips.Clear(); imminentExtras.Clear(); rims.Clear();
            float armMidY = 0f; int armsBuilt = 0;
            for (int i = 0; i < armRenderers.Count; i++)
            {
                Bounds ab;
                if (!TncPresentCommon.TryLocalBounds(rt, armRenderers[i], out ab)) continue;
                armMidY += ab.center.y; armsBuilt++;
                var off = Vector3.ProjectOnPlane(ab.center - hc, axis);
                bool alongX = Mathf.Abs(off.x) >= Mathf.Abs(off.z);
                Vector3 along = alongX ? new Vector3(Mathf.Sign(off.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(off.z));
                Vector3 across = alongX ? Vector3.forward : Vector3.right;
                float len = alongX ? ab.size.x : ab.size.z, wid = alongX ? ab.size.z : ab.size.x, h = ab.size.y;
                Vector3 tip = ab.center + along * (len * 0.5f);
                float top = ab.max.y;
                string n = "Arm" + i + "_";
                parts += Count(TncPresentCommon.BoxPart(root, n + "Beam", cache, kit.steelLacquer, ab.center, ab.size - Vector3.one * 0.008f, Quaternion.identity, ShadowCastingMode.On, kit.uvPerMetre));
                Vector3 bandSize = Abs(along * 0.16f + across * (wid + 0.02f) + Vector3.up * (h + 0.02f));
                for (int k = 0; k < 2; k++)
                {
                    float t = k == 0 ? 0.3f : 0.62f;
                    var c = ab.center - along * (len * 0.5f) + along * (len * t);
                    parts += Count(TncPresentCommon.BoxPart(root, n + "Chevron" + k, cache, kit.chevron, c, bandSize, Quaternion.identity, ShadowCastingMode.Off, kit.uvPerMetre));
                }
                parts += Count(TncPresentCommon.BoxPart(root, n + "BrassCap", cache, kit.brass, tip - along * 0.2f, Abs(along * 0.1f + across * (wid + 0.03f) + Vector3.up * (h + 0.03f)), Quaternion.identity, ShadowCastingMode.Off, 2f));
                // Bumper protrudes 0.06 m past the arm tip: still inside the MGPS_ArmImpact trigger (2.377 vs 2.223 m long, inventory 5.1).
                parts += Count(TncPresentCommon.BoxPart(root, n + "Bumper", cache, kit.gunmetal, tip - along * 0.015f, Abs(along * 0.15f + across * (wid * 0.8f) + Vector3.up * (h * 0.8f)), Quaternion.identity, ShadowCastingMode.On, 2f));

                // ---- warning bands (round 5: visible from ANY approach direction) ----------------------------------------
                // Leading side from the spin sign (CourseRotator.cs:38-39); the trailing side gets the same band, plus a top band and a
                // tip plate, so a player approaching from either side, from above-behind (third-person camera) or head-on sees yellow.
                Vector3 lead = Vector3.Cross(axis, along).normalized * spinSign;
                float bandLen = len * 0.82f, sideH = Mathf.Min(0.16f, h * 0.4f);
                var bandMid = ab.center - along * (len * 0.5f) + along * (bandLen * 0.5f + 0.02f);
                AddBand(root, cache, n + "TopBand", new Vector3(bandMid.x, top + 0.006f, bandMid.z), Abs(along * bandLen + across * (wid * 0.34f) + Vector3.up * 0.012f));
                AddBand(root, cache, n + "LeadBand", bandMid + lead * (wid * 0.5f + 0.015f), Abs(along * bandLen + lead * 0.03f + Vector3.up * sideH));
                AddBand(root, cache, n + "TrailBand", bandMid - lead * (wid * 0.5f + 0.015f), Abs(along * bandLen + lead * 0.03f + Vector3.up * sideH));
                AddBand(root, cache, n + "TipPlate", tip + along * 0.062f, Abs(along * 0.008f + across * (wid * 0.7f) + Vector3.up * (h * 0.6f)));

                // ---- Imminent edge frame (round 5): 12 bars centred on the arm box edges = the arm's outline ------------
                var e = ab.extents; float fw = FrameWidth;
                var edges = new List<Bounds>(12);
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        edges.Add(new Bounds(ab.center + new Vector3(0f, sy * e.y, sz * e.z), new Vector3(ab.size.x + fw, fw, fw)));
                        edges.Add(new Bounds(ab.center + new Vector3(sy * e.x, 0f, sz * e.z), new Vector3(fw, ab.size.y + fw, fw)));
                        edges.Add(new Bounds(ab.center + new Vector3(sy * e.x, sz * e.y, 0f), new Vector3(fw, fw, ab.size.z + fw)));
                    }
                // translate the merged mesh into a local frame at the arm centre (BoxSet is authored in parent space)
                for (int k = 0; k < edges.Count; k++) edges[k] = new Bounds(edges[k].center - ab.center, edges[k].size);
                var frameMesh = cache.BoxSet(edges, 1f, "TNC_Sweeper_ArmFrame" + i);
                var frame = TncPresentCommon.Part(root, n + "ImminentFrame", frameMesh, kit.accent, ab.center, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, false);
                if (frame != null) { frame.enabled = false; imminentExtras.Add(frame); parts++; } else missingAssets++;

                // ---- light top-edge rims (round 5, item 5): figure-ground against a dark floor; neutral, never red ------
                if (rimOn)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var rc = new Vector3(bandMid.x, top + 0.004f, bandMid.z) + across * (s * (wid * 0.5f - 0.03f));
                        rc -= along * (bandLen * 0.5f + 0.02f) - along * (len * 0.49f);   // span almost the whole arm length
                        var rim = TncPresentCommon.BoxPart(root, n + "Rim" + (s < 0 ? "A" : "B"), cache, kit.accent, rc, Abs(along * (len * 0.98f) + across * 0.05f + Vector3.up * 0.01f), Quaternion.identity, ShadowCastingMode.Off, 1f);
                        if (rim != null) { rims.Add(rim); parts++; } else missingAssets++;
                    }
            }
            parts += accentStrips.Count;

            // ---- hub light (round 5): inside the hub at arm height, so it lights the arms and floor, not the cap --------
            float lightY = armsBuilt > 0 ? armMidY / armsBuilt : hc.y;
            hubLight = TncPresentCommon.AddLight(root, "Hub_Light", LightType.Point, new Vector3(hc.x, lightY, hc.z), Quaternion.identity, TncPalette.PracticalWarm, 0f, lightRange);
            if (hubLight != null) hubLight.enabled = false;

            // ---- floor ring (sibling of the rotator: must not spin) ------------------------------------------------
            if (floorRingOn && rt.parent != null)
            {
                float radius = ringRadiusOverride > 0f ? ringRadiusOverride : TncPresentCommon.ReadField(warning, "sweepRadius", 3.32f);
                ringRadiusUsed = radius;
                var ring = TncPresentCommon.NewRoot(rt.parent, RingName);
                ringRoot = ring.gameObject;
                Vector3 pivot = rotator.transform.position;
                float floorY = FloorY(pivot, radius);
                ring.position = new Vector3(pivot.x, floorY + 0.006f, pivot.z);
                ring.rotation = Quaternion.identity;
                ring.localScale = Vector3.Scale(ring.localScale, TncPresentCommon.InverseLossy(rt.parent));
                // one texture tile = 0.5 m of ring (2 diagonal band periods -> 4 bands per metre, round 2)
                int reps = Mathf.Max(8, Mathf.RoundToInt(2f * Mathf.PI * radius / 0.5f));
                var mesh = cache.Annulus(radius - ringWidth * 0.5f, radius + ringWidth * 0.5f, 96, reps);
                parts += Count(TncPresentCommon.Part(ring, "SweepRing", mesh, kit.sweepRing, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off));
                TncPresentCommon.StripColliders(ringRoot);
            }

            // ---- concealment -----------------------------------------------------------------------------------------
            concealed.Clear();
            if (hubRenderer != null) concealed.Add(hubRenderer);
            foreach (var r in armRenderers) if (r != null && !concealed.Contains(r)) concealed.Add(r);
            TncPresentCommon.HideRenderers(concealed);

            TncPresentCommon.StripColliders(shellRoot);
            generatedMeshes.AddRange(cache.Created);
            Bound = false;
            ApplyRestState();                                    // edit-mode look = runtime rest state, same drive code
            LastBuild = "built " + parts + " parts, treatment " + treatment + ", arms " + armsBuilt + ", bands " + accentStrips.Count + ", frames " + imminentExtras.Count +
                        ", rims " + rims.Count + ", bulbs " + bulbs.Count + ", ring r=" + ringRadiusUsed.ToString("0.00") + ", missing " + missingAssets;
            TncPresentCommon.MarkDirty(this);
            TncPresentCommon.MarkDirty(rotator.gameObject);
            return parts;
        }

        void AddBand(Transform root, TncMeshCache cache, string name, Vector3 center, Vector3 size)
        {
            var r = TncPresentCommon.BoxPart(root, name, cache, kit.accent, center, size, Quaternion.identity, ShadowCastingMode.Off, 1f);
            if (r != null) accentStrips.Add(r); else missingAssets++;
        }

        int Count(Renderer r) { if (r == null) { missingAssets++; return 0; } return 1; }
        static Vector3 Abs(Vector3 v) { return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z)); }

        /// <summary>Scales a colour down so its largest channel is ≤ max (keeps hue; bloom-safe value cap).</summary>
        static Color Cap(Color c, float max)
        {
            float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            if (m > max && m > 1e-5f) { float k = max / m; c.r *= k; c.g *= k; c.b *= k; }
            c.a = 1f;
            return c;
        }

        /// <summary>Floor height under the swept disc: first non-trigger hit below that is not part of the rotator; else the hub bottom.</summary>
        float FloorY(Vector3 pivot, float radius)
        {
            float best = float.NegativeInfinity;
            var origin = pivot + Vector3.up * 0.5f + new Vector3(radius * 0.7f, 0f, 0f);
            var hits = Physics.RaycastAll(origin, Vector3.down, 20f, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            foreach (var h in hits)
            {
                if (h.collider == null || h.collider.transform.IsChildOf(rotator.transform)) continue;
                if (h.distance < nearest) { nearest = h.distance; best = h.point.y; }
            }
            if (!float.IsNegativeInfinity(best)) return best;
            return hubRenderer != null ? hubRenderer.bounds.min.y : pivot.y - 1f;
        }

        /// <summary>Destroys this presenter's shells and generated meshes and restores the greybox renderers.</summary>
        public void Clear()
        {
            TncPresentCommon.ShowRenderers(concealed);
            concealed.Clear();
            if (shellRoot != null) TncPresentCommon.DestroySafe(shellRoot);
            if (ringRoot != null) TncPresentCommon.DestroySafe(ringRoot);
            if (rotator != null)
            {
                TncPresentCommon.DestroyChildrenNamed(rotator.transform, ShellName);
                TncPresentCommon.DestroyChildrenNamed(rotator.transform.parent, RingName);
            }
            shellRoot = ringRoot = null;
            accentStrips.Clear(); imminentExtras.Clear(); rims.Clear(); bulbs.Clear(); hubLight = null; capRenderer = null;
            TncPresentCommon.DestroyGeneratedMeshes(generatedMeshes);
            Bound = false;
            TncPresentCommon.MarkDirty(this);
        }

        // =================================================================================================================
        // Runtime drive
        // =================================================================================================================

        // [ExecuteAlways]: in Edit Mode only OnEnable runs the rest-state apply (property blocks are not serialized, so the rest look is
        // re-applied after every scene load); Update/LateUpdate return at once outside Play Mode.
        void OnEnable() { Bound = false; if (!Application.isPlaying) ApplyRestState(); }
        void OnDisable() { Bound = false; }

        void TryBind()
        {
            ResolveRefs();
            if (warning == null || rotator == null || !rotator.gameObject.activeInHierarchy) return;
            if (shellRoot == null)
            {
                if (kit == null) return;
                Build();                                         // runtime fallback: only when the shell is missing
            }
            EnsureDriveGroups();
            StateShown = (SweepWarningLevel)(-1);
            Bound = true;
        }

        void EnsureDriveGroups()
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            accentGroup = new TncTintGroup(accentStrips);
            imminentGroup = new TncTintGroup(imminentExtras);
            rimGroup = new TncTintGroup(rims);
            bulbGroups = new TncTintGroup[3];
            var lists = new List<Renderer>[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            for (int i = 0; i < bulbs.Count; i++) lists[i % 3].Add(bulbs[i]);
            for (int g = 0; g < 3; g++) bulbGroups[g] = new TncTintGroup(lists[g]);
            lastChaseStep = int.MinValue; lastBulbEmission = -1f;
            ApplyCap();
        }

        /// <summary>Round 5: tones the drum cap down (albedo x capTint, low smoothness, no emission) so it stops being the hot spot.</summary>
        void ApplyCap()
        {
            if (capRenderer == null || mpb == null) return;
            mpb.Clear();
            var c = new Color(capTint, capTint, capTint, 1f);
            mpb.SetColor(TncPresentCommon.BaseColorId, c);
            mpb.SetColor(TncPresentCommon.ColorId, c);
            mpb.SetColor(TncPresentCommon.EmissionColorId, Color.black);
            mpb.SetFloat(SmoothnessId, 0.15f);
            capRenderer.SetPropertyBlock(mpb);
        }

        /// <summary>
        /// Shows the at-rest state (level None) through the same drive code as runtime. Called at the end of Build() and, because the class
        /// is [ExecuteAlways], on every Edit-Mode OnEnable (property blocks are not serialized, so the rest look is re-applied after a load).
        /// </summary>
        public void ApplyRestState()
        {
            EnsureDriveGroups();
            ApplyLevel(SweepWarningLevel.None, forceReducedMotion || TncPresentCommon.ReducedMotion, 0f);
            StateShown = SweepWarningLevel.None;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (!Bound) TryBind();
        }

        void LateUpdate()
        {
            if (!Application.isPlaying || !Bound) return;
            if (warning == null || rotator == null) { Bound = false; return; }
            ReHides += TncPresentCommon.HideRenderers(concealed);
            bool reduced = forceReducedMotion || TncPresentCommon.ReducedMotion;
            ReducedShown = reduced;
            var lvl = warning.isActiveAndEnabled ? warning.Level : SweepWarningLevel.None;
            if (lvl != StateShown) { LevelChanges++; StateShown = lvl; }
            ApplyLevel(lvl, reduced, Time.time);
        }

        void ApplyLevel(SweepWarningLevel lvl, bool reduced, float now)
        {
            // Round 5 drive: None = dim bands; Approaching = yellow bands (fill); Imminent = white edge frame (outline), bands off.
            bool imminent = lvl == SweepWarningLevel.Imminent;
            Color accent, light; float li;
            switch (lvl)
            {
                case SweepWarningLevel.Approaching:
                    accent = Cap(TncPalette.Yellow * accentIntensity, maxAccentValue); light = TncPalette.Yellow; li = lightIntensity; break;
                case SweepWarningLevel.Imminent:
                {
                    // pulse only when motion is allowed; the 0.8 base keeps the ±25 % peak at the value cap, never blown out
                    float k = TncPresentCommon.Pulse(now, imminentPulseHz, 0.25f, reduced);
                    accent = Cap(TncPalette.White * (0.8f * accentIntensity * k), maxAccentValue); light = TncPalette.White; li = lightIntensity * k; break;
                }
                default:
                    accent = Cap(TncPalette.Neutral * (0.4f * accentIntensity), maxAccentValue); light = TncPalette.PracticalWarm; li = 0f; break;
            }
            AccentShown = accent;
            AccentPeakShown = Mathf.Max(accent.r, Mathf.Max(accent.g, accent.b));
            BandsShown = !imminent;
            ImminentShapeShown = imminent;
            accentGroup.SetVisible(!imminent);
            if (!imminent) accentGroup.Apply(mpb, accent, accent);
            imminentGroup.SetVisible(imminent);
            if (imminent) imminentGroup.Apply(mpb, accent, accent);
            // rims: constant light neutral; hidden in Imminent (the white frame takes those edges)
            rimGroup.SetVisible(!imminent);
            if (!imminent) { var rc = new Color(rimBrightness, rimBrightness, rimBrightness * 1.05f, 1f); rimGroup.Apply(mpb, Cap(rc, maxAccentValue), Color.black); }
            if (hubLight != null)
            {
                if (hubLight.color != light) hubLight.color = light;
                hubLight.intensity = li;
                hubLight.range = lightRange;
                bool on = li > 0.001f;
                if (hubLight.enabled != on) hubLight.enabled = on;
            }

            // Hub bulbs: moderate warm emission; marquee chase (0.75 steps/s) only when motion is allowed; never yellow.
            bool steady = reduced || !bulbChase;
            int step = steady ? 0 : Mathf.FloorToInt(now * ChaseStepHz);
            if (step != lastChaseStep || steady != lastBulbsSteady || !Mathf.Approximately(lastBulbEmission, bulbEmission))
            {
                lastChaseStep = step; lastBulbsSteady = steady; lastBulbEmission = bulbEmission;
                for (int g = 0; g < 3; g++)
                {
                    float b = steady ? 0.8f : ((g + step) % 3 == 0 ? 1f : 0.45f);
                    var c = TncPalette.BulbWarm * (0.85f * b); c.a = 1f;
                    bulbGroups[g].Apply(mpb, c, TncPalette.BulbWarm * (bulbEmission * b));
                }
            }
        }
    }
}
