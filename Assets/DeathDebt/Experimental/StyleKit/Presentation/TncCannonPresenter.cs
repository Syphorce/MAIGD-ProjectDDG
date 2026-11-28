using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6-R02 WP-03 presenter B2 - Linear Cannon, "circus cannon" (spec section 3.B2).
    /// <para><b>Reads only:</b> events <c>CueRaised(Lep003CannonCue)</c> (Lep003LinearCannon.cs:128; Warn :360, Fire :393, Skip :410,
    /// End :400) and <c>ShotLaunched(Hazard, int shot)</c> (:130, raised :394-395 right after the registry launch); <c>Phase</c> (:149),
    /// <c>WarningActive</c> (:148), <c>aimPivot</c>, <c>muzzles</c> (:97, :99), and the private <c>nextMuzzle</c> (read-only, see
    /// <see cref="TncPresentCommon.PredictNextMuzzle"/>). NOTE: the second ShotLaunched argument is the shot serial (:377, :395), not a
    /// muzzle index; the firing barrel is the muzzle nearest the projectile at launch (Hazard.Launch poses it at flight.Position).</para>
    /// <para><b>Shell</b>: <c>TNC_Shell_CannonBase</c> under the cannon root (round turntable plinth fitted to the root BoxCollider
    /// footprint, brass ring, chevron skirt) and <c>TNC_Shell_CannonTurret</c> under <c>aimPivot</c> (round 2 "circus cannon": turntable
    /// disc sitting on the plinth top, yoke cheeks + brass trunnion pin + pedestal rising to the barrel axis, and per muzzle a long tapered
    /// barrel (<see cref="barrelLength"/> ≥ 1.4 m, breech 1.35 x muzzle radius, striped body, 3 brass bands, breech ring + cascabel, flared
    /// brass muzzle lip, breech bulb ring, muzzle lens accent) aligned to that muzzle's forward with its mouth 3 cm ahead of the muzzle).
    /// The muzzle transforms are never moved; barrel recoil moves only our <c>TNC_Barrel_i</c> group. No colliders.</para>
    /// <para><b>Projectile restyle</b> (runtime, presentation only): on ShotLaunched the Hazard instance's own renderers are disabled and
    /// one child <c>TNC_Cannonball</c> (black iron sphere + brass band, no collider) is added once per instance (idempotent by name). Its
    /// collider, rigidbody, scripts and the prefab asset are never touched; nothing is restored. Hazard.SetHidden (Hazard.cs:152-157)
    /// re-enables its cached renderers when the camera leaves the cube, so live restyled instances are re-hidden every LateUpdate and the
    /// cannonball mirrors <c>IsHiddenFromViewer</c>. RISK: the registry pools instances; a pooled cube reused by another launcher keeps
    /// the cannonball look.</para>
    /// <para><b>Concealed:</b> every renderer under <c>Visual (PBX-06 ProBuilder, TEMP)</c> (Plinth, YawRing), <c>AimPivot/Housing</c>,
    /// <c>Barrel_L</c>, <c>Barrel_R</c>.</para>
    /// <para><b>State table</b>: Idle/Cooldown/Flight = muzzle lenses neutral dim, spot off; Warn = the NEXT barrel's lens ramps neutral ->
    /// yellow #FFD23F over secondsToLaunch, warm spot on the lane ramps up; Fire = that barrel recoils <see cref="recoilDistance"/> and
    /// returns over <see cref="recoilReturnSeconds"/> (halved distance under reduced motion), lens flashes white-yellow and decays, one warm
    /// muzzle light flash ≤ 0.12 s (skipped under reduced motion); Skip/End = back to idle.</para>
    /// <para><b>Tunables (manifest fields, valid ranges)</b>: <c>treatment</c> enum {CircusStripes, BrassGunmetal} (Build);
    /// <c>accentIntensity</c> 0.25..3; <c>lightIntensity</c> 0..8 (warn spot); <c>lightRange</c> 1..12; <c>flashIntensity</c> 0..8;
    /// <c>recoilDistance</c> 0..0.3 m; <c>recoilReturnSeconds</c> 0.1..0.6; <c>bulbChase</c> bool; <c>bulbsPerBarrel</c> 0..16 (Build);
    /// <c>warnSpotOn</c> bool (Build); <c>restyleProjectile</c> bool; <c>forceReducedMotion</c> bool; <c>barrelLength</c> 1.4..2.2 m (Build);
    /// <c>barrelRadius</c> 0 (auto) or 0.1..0.25 m (Build).</para>
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [AddComponentMenu("TNC/StyleKit/Cannon Presenter")]
    public sealed class TncCannonPresenter : MonoBehaviour
    {
        public enum Treatment { CircusStripes = 0, BrassGunmetal = 1 }
        public enum CannonShown { Idle = 0, Warn = 1, Fire = 2 }

        public const string BaseName = "TNC_Shell_CannonBase";
        public const string TurretName = "TNC_Shell_CannonTurret";
        public const string BallName = "TNC_Cannonball";
        public const string VisualName = "Visual (PBX-06 ProBuilder, TEMP)";
        public const string LaneName = "TNC_Shell_CannonLane";
        const float FlashSeconds = 0.12f;

        [Header("References")]
        public TncShellKit kit;
        public Lep003LinearCannon cannon;

        [Header("Tunables (manifest)")]
        public Treatment treatment = Treatment.CircusStripes;
        [Range(0.25f, 3f)] public float accentIntensity = 1f;
        [Range(0f, 8f)] public float lightIntensity = 2f;
        [Range(1f, 12f)] public float lightRange = 8f;
        [Range(0f, 8f)] public float flashIntensity = 3f;
        [Range(0f, 0.3f)] public float recoilDistance = 0.15f;
        [Range(0.1f, 0.6f)] public float recoilReturnSeconds = 0.35f;
        public bool bulbChase = true;
        [Range(0, 16)] public int bulbsPerBarrel = 8;
        [Tooltip("Round 2: barrel length from breech to mouth (m), 1.4..2.2. (Build)")]
        [Range(1.4f, 2.2f)] public float barrelLength = 1.5f;
        [Tooltip("Round 2: muzzle radius (m); 0 = auto from the old barrel (clamped 0.12..0.2), else 0.1..0.25; breech = 1.35 x. (Build)")]
        [Range(0f, 0.25f)] public float barrelRadius = 0f;
        public bool warnSpotOn = true;
        public bool restyleProjectile = true;
        public bool forceReducedMotion;
        [Header("Round 6")]
        [Tooltip("Yellow floor lane telegraph along the flight line, Warning only. (Build)")]
        public bool laneTelegraphOn = true;
        [Range(4f, 22f)] public float laneLength = 12f;
        [Range(0.6f, 1.6f)] public float laneWidth = 1.0f;
        [Tooltip("Lane start distance ahead of the muzzle's floor point (m), clears the bay plinth.")]
        [Range(0f, 3f)] public float laneStartOffset = 0.8f;
        [Tooltip("Projectile shell diameter = max(cube size, 0.5 m) x this.")]
        [Range(0.8f, 2f)] public float ballScale = 1.2f;
        [Tooltip("Short trail behind the projectile shell (shortened, not removed, under reduced motion).")]
        public bool trailOn = true;
        [Range(0.05f, 0.4f)] public float trailSeconds = 0.18f;
        [Tooltip("Largest colour channel of any unlit accent (bloom-safe value cap).")]
        [Range(0.5f, 1.2f)] public float maxAccentValue = 0.9f;

        [Header("Built parts (written by Build)")]
        [SerializeField] GameObject baseRoot;
        [SerializeField] GameObject turretRoot;
        [SerializeField] List<Transform> barrelRoots = new List<Transform>();
        [SerializeField] List<Vector3> barrelRest = new List<Vector3>();
        [SerializeField] List<Vector3> barrelBack = new List<Vector3>();
        [SerializeField] List<Renderer> lenses = new List<Renderer>();
        [SerializeField] List<Renderer> bulbs = new List<Renderer>();
        [SerializeField] List<int> bulbBarrel = new List<int>();                 // round 3: barrel index of each breech bulb
        [SerializeField] List<Renderer> glowRings = new List<Renderer>();        // round 6: muzzle glow ring + breech glow band per barrel
        [SerializeField] List<int> glowBarrel = new List<int>();
        [SerializeField] Renderer laneRenderer;                                  // round 6: floor lane telegraph (child of this presenter)
        [SerializeField] List<Renderer> concealed = new List<Renderer>();
        [SerializeField] Light warnSpot;
        [SerializeField] Light flashLight;
        [SerializeField] List<Mesh> generatedMeshes = new List<Mesh>();
        [SerializeField] int missingAssets;

        // ---- QA receipts ----------------------------------------------------------------------------------------------
        public bool Bound { get; private set; }
        public CannonShown StateShown { get; private set; }
        public int WarnBarrel { get; private set; } = -1;
        public int LastFiredBarrel { get; private set; } = -1;
        public int WarnsShown { get; private set; }
        public int FiresShown { get; private set; }
        public int Recoils { get; private set; }
        public int FlashesShown { get; private set; }
        public int FlashesSkippedReduced { get; private set; }
        public int ProjectilesRestyled { get; private set; }
        public int ProjectileRestyleReused { get; private set; }
        public int ProjectileReHides { get; private set; }
        public int LiveRestyled { get { return live.Count; } }
        public int ReHides { get; private set; }
        public int Subscriptions { get; private set; }
        public int GreyboxHidden { get { return TncPresentCommon.CountHidden(concealed); } }
        public int ConcealedCount { get { return concealed.Count; } }
        public int ShellCount { get { return TncPresentCommon.CountRenderers(baseRoot) + TncPresentCommon.CountRenderers(turretRoot); } }
        public int ShellColliders { get { return TncPresentCommon.CountColliders(baseRoot) + TncPresentCommon.CountColliders(turretRoot); } }
        public int BarrelCount { get { return barrelRoots.Count; } }
        /// <summary>Round 3: breech bulb rings currently lit (0 at rest, 1 during Warn = the barrel that fires next).</summary>
        public int LitBulbRings { get; private set; }
        public int MissingAssets { get { return missingAssets; } }
        public bool ReducedShown { get; private set; }
        public string LastBuild { get; private set; } = "";
        /// <summary>Round 6: the floor lane telegraph is showing (Warning only).</summary>
        public bool LaneShown { get; private set; }
        /// <summary>Round 6: projectile shells removed on despawn (originals restored for pool reuse).</summary>
        public int ProjectileShellsRemoved { get; private set; }
        /// <summary>Round 6: launches where the shell could not be built, so the original cube was left visible (expected 0).</summary>
        public int ProjectileShellFallbacks { get; private set; }

        sealed class Restyled { public DeathDebt.Hazard h; public Renderer[] originals; public Renderer[] ball; public GameObject shell; }

        MaterialPropertyBlock mpb;
        TncTintGroup[] lensGroups;
        TncTintGroup[] bulbGroups;
        Lep003LinearCannon subscribed;
        float warnStart, warnSeconds = 0.9f;
        float fireStart = -10f, flashStart = -10f;
        int fallbackNext;
        int lastChaseStep = int.MinValue; bool lastSteady; int lastBulbMask = -1;
        readonly List<Restyled> live = new List<Restyled>(8);
        readonly Dictionary<int, Restyled> known = new Dictionary<int, Restyled>();

        void OnValidate() { ClampTunables(); }

        public void ClampTunables()
        {
            accentIntensity = Mathf.Clamp(accentIntensity, 0.25f, 3f);
            lightIntensity = Mathf.Clamp(lightIntensity, 0f, 8f);
            lightRange = Mathf.Clamp(lightRange, 1f, 12f);
            flashIntensity = Mathf.Clamp(flashIntensity, 0f, 8f);
            recoilDistance = Mathf.Clamp(recoilDistance, 0f, 0.3f);
            recoilReturnSeconds = Mathf.Clamp(recoilReturnSeconds, 0.1f, 0.6f);
            bulbsPerBarrel = Mathf.Clamp(bulbsPerBarrel, 0, 16);
            barrelLength = Mathf.Clamp(barrelLength, 1.4f, 2.2f);
            barrelRadius = barrelRadius <= 0f ? 0f : Mathf.Clamp(barrelRadius, 0.1f, 0.25f);
            laneLength = Mathf.Clamp(laneLength, 4f, 22f);
            laneWidth = Mathf.Clamp(laneWidth, 0.6f, 1.6f);
            laneStartOffset = Mathf.Clamp(laneStartOffset, 0f, 3f);
            ballScale = Mathf.Clamp(ballScale, 0.8f, 2f);
            trailSeconds = Mathf.Clamp(trailSeconds, 0.05f, 0.4f);
            maxAccentValue = Mathf.Clamp(maxAccentValue, 0.5f, 1.2f);
        }

        // =================================================================================================================
        // Build / Clear
        // =================================================================================================================

        public int Build()
        {
            ClampTunables();
            if (cannon == null) cannon = GetComponentInParent<Lep003LinearCannon>();
            if (kit == null || cannon == null) { LastBuild = "skipped: " + (kit == null ? "kit missing" : "cannon missing"); return 0; }
            Clear();
            missingAssets = 0;
            var cache = new TncMeshCache();
            var ct = cannon.transform;
            int parts = 0;

            // ---- static base under the cannon root -------------------------------------------------------------------
            var broot = TncPresentCommon.NewRoot(ct, BaseName);
            baseRoot = broot.gameObject;
            Bounds box;
            if (!TncPresentCommon.TryLocalBounds(ct, ct.GetComponent<BoxCollider>(), out box)) box = new Bounds(new Vector3(0f, 0.55f, 0f), new Vector3(1.9f, 1.1f, 1.8f));
            float bottom = box.min.y, diam = Mathf.Min(box.size.x, box.size.z) * 0.98f;
            float plinthH = box.size.y * 0.35f;
            var visual = ct.Find(VisualName);
            var plinthT = visual != null ? visual.Find("Plinth") : null;
            Bounds pb;
            if (plinthT != null && TncPresentCommon.TryLocalBounds(ct, plinthT.GetComponent<Renderer>(), out pb)) plinthH = Mathf.Clamp(pb.max.y - bottom, 0.15f, box.size.y);
            var c0 = new Vector3(box.center.x, bottom, box.center.z);
            parts += Count(TncPresentCommon.FitPart(broot, "Plinth", kit.Cylinder, kit.gunmetal, c0 + Vector3.up * (plinthH * 0.5f), new Vector3(diam, plinthH, diam), Quaternion.identity, ShadowCastingMode.On));
            // brass band just below the plinth top (round 2: no coplanar caps -> no z-fighting on the turntable top)
            parts += Count(TncPresentCommon.FitPart(broot, "BrassRing", kit.Cylinder, kit.brass, c0 + Vector3.up * (plinthH - 0.06f), new Vector3(diam * 1.03f, 0.06f, diam * 1.03f), Quaternion.identity, ShadowCastingMode.Off));
            var skirtMat = treatment == Treatment.CircusStripes ? kit.chevron : kit.brass;
            parts += Count(TncPresentCommon.FitPart(broot, "ChevronSkirt", kit.Cylinder, skirtMat, c0 + Vector3.up * 0.07f, new Vector3(diam * 1.012f, 0.14f, diam * 1.012f), Quaternion.identity, ShadowCastingMode.Off));

            // ---- turret under aimPivot --------------------------------------------------------------------------------
            var pivot = cannon.aimPivot != null ? cannon.aimPivot : ct;
            var troot = TncPresentCommon.NewRoot(pivot, TurretName);
            turretRoot = troot.gameObject;
            var housing = pivot.Find("Housing");

            // Round 2 "circus cannon": a turntable disc sitting ON the plinth, a yoke (two cheek plates + brass trunnion pin + pedestal)
            // rising from the disc to the barrel axis, and long tapered striped barrels (wide breech, brass bands, flared muzzle lip).
            // Everything turret-side lives under aimPivot, so it yaws with the aim. The muzzle transforms are never moved: each barrel
            // mouth sits MouthAhead in front of its muzzle, so the muzzle stays at the barrel mouth.
            const float MouthAhead = 0.03f;
            var plinthTopW = ct.TransformPoint(new Vector3(c0.x, bottom + plinthH, c0.z));
            var discC = pivot.InverseTransformPoint(plinthTopW);
            float discD = diam * 0.82f, discH = 0.1f;
            parts += Count(TncPresentCommon.FitPart(troot, "TurntableDisc", kit.Cylinder, kit.gunmetal, discC + Vector3.up * (discH * 0.5f + 0.002f), new Vector3(discD, discH, discD), Quaternion.identity, ShadowCastingMode.On));
            parts += Count(TncPresentCommon.FitPart(troot, "TurntableRim", kit.Cylinder, kit.brass, discC + Vector3.up * (discH * 0.5f + 0.002f), new Vector3(discD * 1.04f, discH * 0.5f, discD * 1.04f), Quaternion.identity, ShadowCastingMode.Off));
            float discTop = discC.y + discH + 0.002f;

            barrelRoots.Clear(); barrelRest.Clear(); barrelBack.Clear(); lenses.Clear(); bulbs.Clear(); bulbBarrel.Clear();
            var oldBarrels = new List<Renderer>();
            TncPresentCommon.AddRenderer(oldBarrels, pivot, "Barrel_L");
            TncPresentCommon.AddRenderer(oldBarrels, pivot, "Barrel_R");
            bool stripes = treatment == Treatment.CircusStripes;
            var bodyMat = stripes ? kit.chevron : kit.gunmetal;                 // chevron bands wrap into a barber-pole spiral
            var muzzles = cannon.muzzles ?? new Transform[0];
            float L = barrelLength;
            var axisPts = new List<Vector3>(); var fwds = new List<Vector3>(); float rMax = 0f;
            for (int i = 0; i < muzzles.Length; i++)
            {
                var m = muzzles[i];
                if (m == null) { barrelRoots.Add(null); barrelRest.Add(Vector3.zero); barrelBack.Add(Vector3.zero); lenses.Add(null); continue; }
                Vector3 mz = pivot.InverseTransformPoint(m.position);
                Vector3 fwd = pivot.InverseTransformDirection(m.forward).normalized;
                float rM = barrelRadius;
                if (rM <= 0f)
                {
                    rM = 0.15f;
                    Renderer src = null; float bd = float.MaxValue;
                    foreach (var r in oldBarrels) { float d = (r.bounds.center - m.position).sqrMagnitude; if (d < bd) { bd = d; src = r; } }
                    Bounds sb;
                    if (src != null && TncPresentCommon.TryLocalBounds(pivot, src, out sb))
                    {
                        var af = new Vector3(Mathf.Abs(fwd.x), Mathf.Abs(fwd.y), Mathf.Abs(fwd.z));
                        var cross = sb.size - Vector3.Scale(sb.size, af);
                        rM = Mathf.Clamp(Mathf.Max(cross.x, Mathf.Max(cross.y, cross.z)) * 0.5f, 0.12f, 0.2f);
                    }
                }
                float rB = rM * 1.35f;                                         // wider breech
                rMax = Mathf.Max(rMax, rB);
                var mouth = mz + fwd * MouthAhead;
                var g = TncPresentCommon.Group(troot, "TNC_Barrel_" + i, mouth, Quaternion.FromToRotation(Vector3.up, fwd));   // local +Y = forward, origin = mouth
                barrelRoots.Add(g); barrelRest.Add(mouth); barrelBack.Add(-fwd);
                axisPts.Add(mouth - fwd * (L * 0.55f)); fwds.Add(fwd);
                float bodyLen = L - 0.12f;
                float circ = 2f * Mathf.PI * Mathf.Lerp(rB, rM, 0.5f);
                parts += Count(TncPresentCommon.Part(g, "Body", cache.Frustum(rB, rM, bodyLen, 12, Mathf.Max(1f, Mathf.Round(circ * kit.uvPerMetre)), bodyLen * kit.uvPerMetre, false), bodyMat, new Vector3(0f, -L, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.On));
                // flared muzzle lip (brass), open at the mouth
                parts += Count(TncPresentCommon.Part(g, "MuzzleLip", cache.Frustum(rM * 1.04f, rM * 1.38f, 0.12f, 12, 1f, 1f, false), kit.brass, new Vector3(0f, -0.12f, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.On));
                parts += Count(TncPresentCommon.Part(g, "MuzzleRing", cache.Frustum(rM * 1.12f, rM * 1.12f, 0.05f, 12, 1f, 1f, true), kit.brass, new Vector3(0f, -0.2f, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.Off));
                // brass bands along the taper
                for (int k = 0; k < 3; k++)
                {
                    float t = 0.22f + 0.25f * k;                               // 0 = breech, 1 = muzzle
                    float rr = Mathf.Lerp(rB, rM, t) * 1.09f;
                    parts += Count(TncPresentCommon.Part(g, "Band" + k, cache.Frustum(rr, rr, 0.07f, 12, 1f, 1f, true), kit.brass, new Vector3(0f, -L + bodyLen * t - 0.035f, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.Off));
                }
                // breech: heavy ring + cascabel knob
                parts += Count(TncPresentCommon.Part(g, "BreechRing", cache.Frustum(rB * 1.12f, rB * 1.08f, 0.12f, 12, 1f, 1f, true), kit.brass, new Vector3(0f, -L, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.On));
                parts += Count(TncPresentCommon.FitPart(g, "Cascabel", kit.Sphere, kit.brass, new Vector3(0f, -L - 0.07f, 0f), Vector3.one * (rB * 0.8f), Quaternion.identity, ShadowCastingMode.On));
                // lens: 1.2 cm behind the muzzle point, inside the lip (the projectile spawns at the muzzle and is never covered)
                var lens = TncPresentCommon.FitPart(g, "MuzzleLens", kit.Cylinder, kit.accent, new Vector3(0f, -(MouthAhead + 0.012f), 0f), new Vector3(rM * 1.7f, 0.01f, rM * 1.7f), Quaternion.identity, ShadowCastingMode.Off);
                lenses.Add(lens); parts += Count(lens);
                // Round 6: glow rings that carry Warning from the floor route (the bay bars hide the small lens): a wide ring around
                // the flared lip and a band round the breech, both in this barrel's lens group (yellow in Warn, dark in Idle).
                var mGlow = TncPresentCommon.Part(g, "MuzzleGlowRing", cache.Frustum(rM * 1.42f, rM * 1.5f, 0.07f, 12, 1f, 1f, true), kit.accent, new Vector3(0f, -0.075f, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.Off, false);
                if (mGlow != null) { glowRings.Add(mGlow); glowBarrel.Add(i); parts++; } else missingAssets++;
                var bGlow = TncPresentCommon.Part(g, "BreechGlowBand", cache.Frustum(rB * 1.16f, rB * 1.16f, 0.06f, 12, 1f, 1f, true), kit.accent, new Vector3(0f, -L + 0.13f, 0f), Quaternion.identity, Vector3.one, ShadowCastingMode.Off, false);
                if (bGlow != null) { glowRings.Add(bGlow); glowBarrel.Add(i); parts++; } else missingAssets++;
                for (int b = 0; b < bulbsPerBarrel; b++)
                {
                    float a = 2f * Mathf.PI * b / bulbsPerBarrel;
                    var p = new Vector3(Mathf.Cos(a) * rB * 1.22f, -L + 0.2f, Mathf.Sin(a) * rB * 1.22f);
                    var br = TncPresentCommon.Part(g, "Bulb" + b, kit.Bulb, kit.bulb, p, Quaternion.identity, Vector3.one * Mathf.Clamp(rB * 0.4f, 0.05f, 0.08f), ShadowCastingMode.Off, false);
                    if (br != null) { bulbs.Add(br); bulbBarrel.Add(i); parts++; } else missingAssets++;
                }
            }

            // ---- yoke / trunnion connecting the barrels to the turntable disc ---------------------------------------------
            if (axisPts.Count > 0)
            {
                Vector3 T = Vector3.zero, F = Vector3.zero;
                for (int i = 0; i < axisPts.Count; i++) { T += axisPts[i]; F += fwds[i]; }
                T /= axisPts.Count;
                var flat = Vector3.ProjectOnPlane(F, Vector3.up);
                if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
                flat.Normalize();
                var side = Vector3.Cross(Vector3.up, flat).normalized;
                float half = 0f;
                for (int i = 0; i < axisPts.Count; i++) half = Mathf.Max(half, Mathf.Abs(Vector3.Dot(axisPts[i] - T, side)));
                float cheekOff = half + rMax + 0.07f, cheekT = 0.08f, cheekD = 0.5f;
                var look = Quaternion.LookRotation(flat, Vector3.up);
                float cheekTop = T.y + rMax * 0.6f, cheekH = Mathf.Max(0.1f, cheekTop - discTop);
                var cheekMat = stripes ? kit.steelLacquer : kit.gunmetal;
                for (int s = -1; s <= 1; s += 2)
                {
                    var cc = T + side * (s * cheekOff); cc.y = discTop + cheekH * 0.5f;
                    parts += Count(TncPresentCommon.BoxPart(troot, "YokeCheek" + (s < 0 ? "L" : "R"), cache, cheekMat, cc, new Vector3(cheekT, cheekH, cheekD), look, ShadowCastingMode.On, kit.uvPerMetre));
                    var cap = T + side * (s * cheekOff); cap.y = cheekTop + 0.03f;
                    parts += Count(TncPresentCommon.BoxPart(troot, "YokeCap" + (s < 0 ? "L" : "R"), cache, kit.brass, cap, new Vector3(cheekT + 0.03f, 0.06f, cheekD + 0.03f), look, ShadowCastingMode.Off, 2f));
                }
                parts += Count(TncPresentCommon.CylinderBetween(troot, "TrunnionPin", kit.Cylinder, kit.brass, T - side * (cheekOff + 0.08f), T + side * (cheekOff + 0.08f), 0.13f, ShadowCastingMode.On));
                float pedTop = T.y - rMax * 0.9f;
                if (pedTop - discTop > 0.05f)
                {
                    var pc = T; pc.y = (discTop + pedTop) * 0.5f;
                    parts += Count(TncPresentCommon.BoxPart(troot, "Pedestal", cache, kit.gunmetal, pc, new Vector3(2f * (cheekOff - cheekT * 0.5f), pedTop - discTop, cheekD * 0.9f), look, ShadowCastingMode.On, kit.uvPerMetre));
                    if (stripes)
                    {
                        var bc = T; bc.y = discTop + 0.06f;
                        parts += Count(TncPresentCommon.BoxPart(troot, "PedestalBand", cache, kit.chevron, bc, new Vector3(2f * (cheekOff - cheekT * 0.5f) + 0.01f, 0.12f, cheekD * 0.9f + 0.01f), look, ShadowCastingMode.Off, kit.uvPerMetre));
                    }
                }
            }

            // ---- lights --------------------------------------------------------------------------------------------------
            warnSpot = null;
            if (warnSpotOn)
            {
                var from = new Vector3(0f, 1.6f, 0f);
                var to = new Vector3(0f, -pivot.localPosition.y, 3.5f);
                warnSpot = TncPresentCommon.AddLight(troot, "WarnSpot", LightType.Spot, from, Quaternion.LookRotation(to - from, Vector3.up), TncPalette.PracticalWarm, 0f, lightRange, 38f);
                if (warnSpot != null) warnSpot.enabled = false;
            }
            flashLight = TncPresentCommon.AddLight(troot, "MuzzleFlash", LightType.Point, Vector3.zero, Quaternion.identity, TncPalette.PracticalWarm, 0f, 4f);
            if (flashLight != null) flashLight.enabled = false;

            // ---- round 6: yellow floor lane telegraph along the flight line (Warning only) ------------------------------
            // Collider-free flat mesh (two rails + forward-pointing chevrons), child of THIS presenter object, placed in world space
            // every frame of the Warning from the warned muzzle and its forward (aimPivot turns toward the player during Warning).
            DestroyChildrenNamedSafe(transform, LaneName);
            laneRenderer = null;
            if (laneTelegraphOn)
            {
                var lane = TncPresentCommon.NewRoot(transform, LaneName);
                lane.localScale = TncPresentCommon.InverseLossy(transform);
                var lm = LaneMesh(laneLength, laneWidth);
                generatedMeshes.Add(lm);
                laneRenderer = TncPresentCommon.Part(lane, "LaneChevrons", lm, kit.accent, Vector3.zero, Quaternion.identity, Vector3.one, ShadowCastingMode.Off, false);
                if (laneRenderer != null) { laneRenderer.enabled = false; parts++; } else missingAssets++;
                TncPresentCommon.StripColliders(lane.gameObject);
            }

            // ---- concealment ---------------------------------------------------------------------------------------------
            concealed.Clear();
            // never conceal our own turret (AimPivot may sit under Visual)
            if (visual != null)
                foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
                    if (!r.transform.IsChildOf(troot) && !r.transform.IsChildOf(broot) && !concealed.Contains(r)) concealed.Add(r);
            if (housing != null) TncPresentCommon.AddRenderer(concealed, pivot, "Housing");
            foreach (var r in oldBarrels) if (!concealed.Contains(r)) concealed.Add(r);
            TncPresentCommon.HideRenderers(concealed);

            TncPresentCommon.StripColliders(baseRoot);
            TncPresentCommon.StripColliders(turretRoot);
            generatedMeshes.AddRange(cache.Created);
            Bound = false;
            ApplyRestState();                                    // edit-mode look = runtime rest state (Idle)
            LastBuild = "built " + parts + " parts, barrels " + barrelRoots.Count + ", concealed " + concealed.Count + ", missing " + missingAssets;
            TncPresentCommon.MarkDirty(this);
            TncPresentCommon.MarkDirty(cannon.gameObject);
            return parts;
        }

        int Count(Renderer r) { if (r == null) { missingAssets++; return 0; } return 1; }

        static void DestroyChildrenNamedSafe(Transform parent, string name) { TncPresentCommon.DestroyChildrenNamed(parent, name); }

        /// <summary>Round 6: flat lane telegraph in local XZ (+Y up, +Z = flight direction from z = 0 to z = length): two side rails and
        /// forward-pointing chevrons every 1 m. Winding gives +Y front faces (see TncMeshCache notes).</summary>
        static Mesh LaneMesh(float length, float width)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            System.Action<Vector3, Vector3, Vector3, Vector3> quad = (p0, p1, p2, p3) =>
            {
                int o = v.Count; v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
                t.Add(o); t.Add(o + 1); t.Add(o + 2); t.Add(o); t.Add(o + 2); t.Add(o + 3);
            };
            float hw = width * 0.5f, rail = 0.08f;
            quad(new Vector3(-hw, 0f, 0f), new Vector3(-hw, 0f, length), new Vector3(-hw + rail, 0f, length), new Vector3(-hw + rail, 0f, 0f));
            quad(new Vector3(hw - rail, 0f, 0f), new Vector3(hw - rail, 0f, length), new Vector3(hw, 0f, length), new Vector3(hw, 0f, 0f));
            float d = hw * 0.8f, th = 0.14f, cw = hw - rail - 0.04f;
            for (float z0 = 0.3f; z0 + d + th < length; z0 += 1f)
            {
                // left arm (-cw, z0) -> apex (0, z0 + d); right arm apex -> (cw, z0); thickness th along +Z
                quad(new Vector3(-cw, 0f, z0), new Vector3(-cw, 0f, z0 + th), new Vector3(0f, 0f, z0 + d + th), new Vector3(0f, 0f, z0 + d));
                quad(new Vector3(0f, 0f, z0 + d), new Vector3(0f, 0f, z0 + d + th), new Vector3(cw, 0f, z0 + th), new Vector3(cw, 0f, z0));
            }
            var m = new Mesh { name = "TNC_CannonLaneTelegraph" };
            m.SetVertices(v);
            var n = new List<Vector3>(v.Count); for (int i = 0; i < v.Count; i++) n.Add(Vector3.up);
            m.SetNormals(n); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        public void Clear()
        {
            Unsubscribe();
            TncPresentCommon.ShowRenderers(concealed);
            concealed.Clear();
            if (baseRoot != null) TncPresentCommon.DestroySafe(baseRoot);
            if (turretRoot != null) TncPresentCommon.DestroySafe(turretRoot);
            if (cannon != null)
            {
                TncPresentCommon.DestroyChildrenNamed(cannon.transform, BaseName);
                if (cannon.aimPivot != null) TncPresentCommon.DestroyChildrenNamed(cannon.aimPivot, TurretName);
            }
            baseRoot = turretRoot = null;
            barrelRoots.Clear(); barrelRest.Clear(); barrelBack.Clear(); lenses.Clear(); bulbs.Clear(); bulbBarrel.Clear();
            glowRings.Clear(); glowBarrel.Clear();
            TncPresentCommon.DestroyChildrenNamed(transform, LaneName); laneRenderer = null;
            CleanupProjectiles();
            warnSpot = flashLight = null;
            TncPresentCommon.DestroyGeneratedMeshes(generatedMeshes);
            Bound = false;
            TncPresentCommon.MarkDirty(this);
        }

        // =================================================================================================================
        // Runtime drive
        // =================================================================================================================

        void OnEnable() { Bound = false; if (!Application.isPlaying) ApplyRestState(); }
        void OnDisable() { Unsubscribe(); Bound = false; CleanupProjectiles(); if (laneRenderer != null) laneRenderer.enabled = false; }

        void Unsubscribe()
        {
            if (subscribed != null) { subscribed.CueRaised -= OnCue; subscribed.ShotLaunched -= OnShot; Subscriptions -= 2; }
            subscribed = null;
        }

        void TryBind()
        {
            if (cannon == null) cannon = GetComponentInParent<Lep003LinearCannon>();
            if (cannon == null || !cannon.isActiveAndEnabled) return;
            if (baseRoot == null || turretRoot == null)
            {
                if (kit == null) return;
                Build();
            }
            EnsureDriveGroups();
            Unsubscribe();
            cannon.CueRaised += OnCue; cannon.ShotLaunched += OnShot; subscribed = cannon; Subscriptions += 2;
            StateShown = CannonShown.Idle;
            Bound = true;
        }

        void OnCue(Lep003CannonCue cue)
        {
            if (cue.phase == "Warn")
            {
                WarnBarrel = TncPresentCommon.PredictNextMuzzle(cannon, fallbackNext);
                warnStart = Time.time;
                warnSeconds = Mathf.Max(0.05f, cue.secondsToLaunch);
                StateShown = CannonShown.Warn;
                WarnsShown++;
            }
            else if (cue.phase == "Skip" || cue.phase == "End")
            {
                if (StateShown == CannonShown.Warn) StateShown = CannonShown.Idle;
            }
        }

        void OnShot(DeathDebt.Hazard h, int shot)
        {
            int barrel = h != null ? TncPresentCommon.NearestMuzzle(cannon, h.transform.position) : WarnBarrel;
            if (barrel < 0) barrel = Mathf.Max(0, WarnBarrel);
            LastFiredBarrel = barrel;
            int n = cannon != null && cannon.muzzles != null && cannon.muzzles.Length > 0 ? cannon.muzzles.Length : 1;
            fallbackNext = (barrel + 1) % n;
            fireStart = Time.time;
            StateShown = CannonShown.Fire;
            FiresShown++;
            if (recoilDistance > 0f) Recoils++;
            bool reduced = forceReducedMotion || TncPresentCommon.ReducedMotion;
            if (flashLight != null && flashIntensity > 0f)
            {
                if (reduced) FlashesSkippedReduced++;
                else
                {
                    var m = barrel < cannon.muzzles.Length ? cannon.muzzles[barrel] : null;
                    if (m != null) flashLight.transform.position = m.position + m.forward * 0.25f;
                    flashStart = Time.time;
                    FlashesShown++;
                }
            }
            if (restyleProjectile && h != null) Restyle(h);
        }

        /// <summary>
        /// Round 6: one collider-free visual shell per LIVE projectile, removed again on despawn. The original Hazard_Cube renderers are
        /// hidden only while a shell actually exists; if the shell cannot be built, the cube stays visible (ProjectileShellFallbacks).
        /// ROUND 6 FINDING: up to round 5 the restyle hid the cube and substituted a near-black iron ball (TNC_Cannonball material) that
        /// never left the dark bay/void background - the most likely reason the projectile was invisible in Flight (play_evt_08).
        /// </summary>
        void Restyle(DeathDebt.Hazard h)
        {
            Restyled rs;
            int id = h.GetInstanceID();
            if (known.TryGetValue(id, out rs) && rs.h != null && rs.shell != null)
            {
                ProjectileRestyleReused++;
            }
            else
            {
                rs = new Restyled { h = h };
                TncPresentCommon.DestroyChildrenNamed(h.transform, BallName);            // stale shell from an older build
                var shell = BuildBall(h);
                var all = h.GetComponentsInChildren<Renderer>(true);
                var orig = new List<Renderer>(all.Length);
                foreach (var r in all) if (shell == null || !r.transform.IsChildOf(shell)) orig.Add(r);
                rs.originals = orig.ToArray();
                rs.shell = shell != null ? shell.gameObject : null;
                rs.ball = shell != null ? shell.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                if (shell == null || rs.ball.Length == 0) { ProjectileShellFallbacks++; return; }   // keep the original cube visible
                known[id] = rs;
                ProjectilesRestyled++;
            }
            for (int i = 0; i < rs.originals.Length; i++) if (rs.originals[i] != null) rs.originals[i].enabled = false;
            var trail = rs.shell != null ? rs.shell.GetComponentInChildren<TrailRenderer>(true) : null;
            if (trail != null) { trail.Clear(); trail.time = (forceReducedMotion || TncPresentCommon.ReducedMotion) ? trailSeconds * 0.5f : trailSeconds; }
            if (!live.Contains(rs)) live.Add(rs);
        }

        /// <summary>Removes a projectile's shell and re-enables the cube renderers it hid (despawn / disable / clear: pool-safe).</summary>
        void RemoveShell(Restyled rs)
        {
            if (rs == null) return;
            if (rs.originals != null) for (int k = 0; k < rs.originals.Length; k++) if (rs.originals[k] != null) rs.originals[k].enabled = true;
            if (rs.shell != null) { rs.shell.name = BallName + "_dead"; rs.shell.SetActive(false); TncPresentCommon.DestroySafe(rs.shell); ProjectileShellsRemoved++; }
            rs.shell = null; rs.ball = null;
            if (rs.h != null) known.Remove(rs.h.GetInstanceID());
        }

        void CleanupProjectiles()
        {
            for (int i = live.Count - 1; i >= 0; i--) RemoveShell(live[i]);
            live.Clear();
        }

        /// <summary>Round 6 projectile shell: bright warm unlit core (value-capped, never red) + brass band + short additive trail.
        /// Diameter = max(cube size, 0.5 m) x ballScale so it reads at 8 m.</summary>
        Transform BuildBall(DeathDebt.Hazard h)
        {
            if (kit == null || kit.accent == null) return null;
            // Visible size of the cube in hazard space (MeshFilter bounds, like Hazard.CacheShape, Hazard.cs:108-116).
            float size = 0f;
            foreach (var mf in h.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds b;
                if (TncPresentCommon.TryLocalBounds(h.transform, mf.GetComponent<Renderer>(), out b)) size = Mathf.Max(size, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
            }
            float ls = Mathf.Max(0.01f, h.transform.lossyScale.x);
            size = Mathf.Max(size, 0.5f / ls) * ballScale;
            var g = TncPresentCommon.Group(h.transform, BallName, Vector3.zero, Quaternion.identity);
            var core = TncPresentCommon.FitPart(g, "Core", kit.Sphere, kit.accent, Vector3.zero, Vector3.one * size, Quaternion.identity, ShadowCastingMode.Off);
            if (core == null) { TncPresentCommon.DestroySafe(g.gameObject); return null; }
            if (mpb == null) mpb = new MaterialPropertyBlock();
            var cc = TncPresentCommon.CapValue(TncPalette.BulbWarm, maxAccentValue);
            TncPresentCommon.SetTint(core, mpb, cc, cc);
            TncPresentCommon.FitPart(g, "BrassBand", kit.Cylinder, kit.brass, Vector3.zero, new Vector3(size * 1.04f, size * 0.12f, size * 1.04f), Quaternion.Euler(90f, 0f, 0f), ShadowCastingMode.Off);
            if (trailOn)
            {
                var tr = g.gameObject.AddComponent<TrailRenderer>();
                tr.time = trailSeconds;
                tr.minVertexDistance = 0.1f;
                tr.widthMultiplier = size * ls * 0.9f;
                tr.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
                var grad = new Gradient();
                grad.SetKeys(new[] { new GradientColorKey(TncPalette.BulbWarm, 0f), new GradientColorKey(TncPalette.PracticalWarm, 1f) },
                             new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
                tr.colorGradient = grad;
                tr.sharedMaterial = kit.vfxSpark != null ? kit.vfxSpark : kit.accent;
                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.emitting = true;
            }
            TncPresentCommon.StripColliders(g.gameObject);
            return g;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (!Bound) TryBind();
        }

        void LateUpdate()
        {
            if (!Application.isPlaying || !Bound) return;
            if (cannon == null) { Bound = false; return; }
            ReHides += TncPresentCommon.HideRenderers(concealed);
            bool reduced = forceReducedMotion || TncPresentCommon.ReducedMotion;
            ReducedShown = reduced;
            float now = Time.time;

            // Safety net: a reset/disarm can end a warning without a cue reaching us.
            if (StateShown == CannonShown.Warn && cannon.Phase != Lep003CannonPhase.Warning && now - warnStart > 0.1f) StateShown = CannonShown.Idle;
            if (StateShown == CannonShown.Fire && now - fireStart > recoilReturnSeconds + 0.1f) StateShown = CannonShown.Idle;

            DriveVisuals(now, reduced);

            // ---- restyled projectiles: keep originals hidden, mirror the viewer-clearance hide --------------------------
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var rs = live[i];
                if (rs.h == null || !rs.h.IsActive || !rs.h.gameObject.activeInHierarchy) { RemoveShell(rs); live.RemoveAt(i); continue; }   // despawn
                for (int k = 0; k < rs.originals.Length; k++)
                {
                    var r = rs.originals[k];
                    if (r != null && r.enabled) { r.enabled = false; ProjectileReHides++; }
                }
                bool show = !rs.h.IsHiddenFromViewer;
                for (int k = 0; k < rs.ball.Length; k++) if (rs.ball[k] != null && rs.ball[k].enabled != show) rs.ball[k].enabled = show;
            }
        }

        void EnsureDriveGroups()
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            lensGroups = new TncTintGroup[lenses.Count];
            for (int i = 0; i < lenses.Count; i++)
            {
                var l = new List<Renderer> { lenses[i] };
                for (int k = 0; k < glowRings.Count; k++) if (k < glowBarrel.Count && glowBarrel[k] == i) l.Add(glowRings[k]);   // round 6
                lensGroups[i] = new TncTintGroup(l);
            }
            // one tint group per (barrel, alternate bulb) so a single barrel's breech ring can light
            int nb = Mathf.Max(1, barrelRoots.Count);
            var lists = new List<Renderer>[nb * 2];
            for (int g = 0; g < lists.Length; g++) lists[g] = new List<Renderer>();
            var perBarrel = new int[nb];
            for (int i = 0; i < bulbs.Count; i++)
            {
                int b = i < bulbBarrel.Count ? Mathf.Clamp(bulbBarrel[i], 0, nb - 1) : 0;
                lists[b * 2 + (perBarrel[b]++ % 2)].Add(bulbs[i]);
            }
            bulbGroups = new TncTintGroup[lists.Length];
            for (int g = 0; g < lists.Length; g++) bulbGroups[g] = new TncTintGroup(lists[g]);
            lastChaseStep = int.MinValue; lastBulbMask = -1;
        }

        /// <summary>At-rest look (Idle: neutral lenses, barrels home, spot and flash off, bulbs steady) via the same drive code as runtime.
        /// End of Build() and Edit-Mode OnEnable ([ExecuteAlways]; property blocks are not serialized).</summary>
        public void ApplyRestState()
        {
            EnsureDriveGroups();
            StateShown = CannonShown.Idle; LastFiredBarrel = -1; WarnBarrel = -1;
            fireStart = flashStart = -10f;
            DriveVisuals(0f, forceReducedMotion || TncPresentCommon.ReducedMotion);
        }

        void DriveVisuals(float now, bool reduced)
        {
            // ---- muzzle lenses -----------------------------------------------------------------------------------------
            // Round 6 value ladder (greyscale-safe, no motion needed): Idle = dark neutral (0.25); Warn = the warned barrel's lens + glow
            // rings yellow from 60 % at Warn start to the cap at launch, plus the floor lane; Fire = warm white decaying; all value-capped.
            Color idle = TncPalette.Neutral * 0.25f; idle.a = 1f;
            float warnK = StateShown == CannonShown.Warn ? Mathf.Clamp01((now - warnStart) / warnSeconds) : 0f;
            Color warnC = TncPresentCommon.CapValue(TncPalette.Yellow * (accentIntensity * Mathf.Lerp(0.6f, 1f, warnK)), maxAccentValue);
            for (int i = 0; i < lensGroups.Length; i++)
            {
                Color c = idle;
                if (StateShown == CannonShown.Warn && i == WarnBarrel) c = warnC;
                else if (i == LastFiredBarrel && now - fireStart < recoilReturnSeconds)
                    c = Color.Lerp(TncPresentCommon.CapValue(Color.Lerp(TncPalette.White, TncPalette.Yellow, 0.4f) * accentIntensity, maxAccentValue), idle, (now - fireStart) / recoilReturnSeconds);
                c.a = 1f;
                lensGroups[i].Apply(mpb, c, c);
            }

            // ---- round 6: floor lane telegraph (Warning only), follows the warned muzzle's aim every frame -------------
            bool laneOn = StateShown == CannonShown.Warn && laneRenderer != null && cannon != null && cannon.muzzles != null
                          && WarnBarrel >= 0 && WarnBarrel < cannon.muzzles.Length && cannon.muzzles[WarnBarrel] != null;
            LaneShown = laneOn;
            if (laneRenderer != null)
            {
                if (laneRenderer.enabled != laneOn) laneRenderer.enabled = laneOn;
                if (laneOn)
                {
                    var m = cannon.muzzles[WarnBarrel];
                    var fwd = Vector3.ProjectOnPlane(m.forward, Vector3.up);
                    if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(cannon.transform.forward, Vector3.up);
                    fwd.Normalize();
                    float floorY = (cannon.cuePoint != null ? cannon.cuePoint.position.y : cannon.transform.position.y) + 0.012f;   // above H10 overlays (+8 mm)
                    var start = new Vector3(m.position.x, floorY, m.position.z) + fwd * laneStartOffset;
                    var lt = laneRenderer.transform.parent;
                    lt.SetPositionAndRotation(start, Quaternion.LookRotation(fwd, Vector3.up));
                    laneRenderer.GetPropertyBlock(mpb);
                    TncPresentCommon.SetTint(laneRenderer, mpb, warnC, warnC);
                }
            }

            // ---- recoil (our barrel group only; the muzzle transforms never move) --------------------------------------
            for (int i = 0; i < barrelRoots.Count; i++)
            {
                var g = barrelRoots[i];
                if (g == null) continue;
                float off = 0f;
                if (i == LastFiredBarrel)
                {
                    float t = now - fireStart;
                    if (t >= 0f && t < recoilReturnSeconds)
                    {
                        float k = t / recoilReturnSeconds;
                        off = recoilDistance * (reduced ? 0.5f : 1f) * (1f - k * k * (3f - 2f * k));   // kick at once, smoothstep return
                    }
                }
                var p = barrelRest[i] + barrelBack[i] * off;
                if ((g.localPosition - p).sqrMagnitude > 1e-8f) g.localPosition = p;
            }

            // ---- lights ------------------------------------------------------------------------------------------------
            if (warnSpot != null)
            {
                float li = StateShown == CannonShown.Warn ? lightIntensity * warnK : 0f;
                bool on = li > 0.001f;
                if (warnSpot.enabled != on) warnSpot.enabled = on;
                warnSpot.intensity = li; warnSpot.range = lightRange;
            }
            if (flashLight != null)
            {
                float t = now - flashStart;
                bool on = !reduced && t >= 0f && t < FlashSeconds && flashIntensity > 0f;
                if (flashLight.enabled != on) flashLight.enabled = on;
                if (on) flashLight.intensity = flashIntensity * (1f - t / FlashSeconds);
            }

            // ---- breech bulbs (round 3: PATTERN, not only lens hue): idle = every ring dim; Warn = the ring of the barrel that fires
            // next lights fully (alternating chase ≤ 2 Hz only when motion is allowed); Fire = the fired barrel's ring stays lit through
            // its recoil. Readable under ReduceMotion as "which barrel is armed".
            int mask = 0;
            for (int b = 0; b < barrelRoots.Count && b < 30; b++)
                if ((StateShown == CannonShown.Warn && b == WarnBarrel) || (b == LastFiredBarrel && now - fireStart < recoilReturnSeconds)) mask |= 1 << b;
            bool steady = reduced || !bulbChase || mask == 0;
            int step = steady ? 0 : Mathf.FloorToInt(now * 2f);
            if (step != lastChaseStep || steady != lastSteady || mask != lastBulbMask)
            {
                lastChaseStep = step; lastSteady = steady; lastBulbMask = mask;
                LitBulbRings = 0;
                for (int g = 0; g < bulbGroups.Length; g++)
                {
                    int barrel = g / 2, parity = g % 2;
                    bool lit = barrel < 30 && (mask & (1 << barrel)) != 0;
                    if (lit && parity == 0) LitBulbRings++;
                    float b = !lit ? 0.25f : steady ? 1f : ((parity + step) % 2 == 0 ? 1f : 0.45f);
                    var c = TncPalette.BulbWarm * b; c.a = 1f;
                    bulbGroups[g].Apply(mpb, c, TncPalette.BulbWarm * (TncPresentCommon.BulbEmission * b));
                }
            }
        }
    }
}
