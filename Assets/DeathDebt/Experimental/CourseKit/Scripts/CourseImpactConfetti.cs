using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// EXPERIMENTAL (TNC F08 confetti candidate, 2026-11-18). Presentation only.
    ///
    ///   course piece -> CourseActor.ApplyImpact -> CourseImpactRules.Decide (authoritative tier + accepted/ignored)
    ///                -> CourseActor.Impacted(impact, decision) -> this component -> one rainbow burst (Light &lt; Medium &lt; Heavy)
    ///
    /// It never changes Health, damage, knockback, ragdoll/recovery timing, immunity, cameras, input or the HUD.
    /// Ignored (blocked) hits show nothing; a re-hit on a body that is already down follows <see cref="rehitMode"/>.
    /// All bursts share ONE pooled world-space ParticleSystem with a hard particle cap, so the cost is bounded.
    /// The only subscriptions are CourseActor.Impacted and (optional) CourseRun.StateChanged, added in OnEnable and removed in OnDisable.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CourseImpactConfetti : MonoBehaviour
    {
        [Header("Sources (read only)")]
        [Tooltip("The contestant's CourseActor (Player). Only its Impacted event is used.")]
        public CourseActor actor;
        [Tooltip("Optional. When a run starts or the course returns to waiting (replay/restart), confetti still in the air is cleared.")]
        public CourseRun run;

        [Header("Switch")]
        [Tooltip("Master switch. Off = no bursts (use it for an effects on/off comparison).")]
        public bool confettiOn = true;
        [Tooltip("Key that toggles confetti on/off in Play Mode. None = no key.")]
        public Key toggleKey = Key.None;

        [Header("Amount: particles per accepted hit (PROVISIONAL 1:2:4; kept strictly Light < Medium < Heavy)")]
        public ConfettiAmounts amounts = ConfettiAmounts.Default;
        [Tooltip("A hit on a body that is already down is a shove without Health loss. LightAmount shows the small burst.")]
        public ConfettiRehitMode rehitMode = ConfettiRehitMode.LightAmount;
        [Tooltip("Same source again within this many seconds at the same or lower tier is not shown twice (safety net).")]
        [Range(0f, 0.5f)] public float duplicateWindow = 0.1f;

        [Header("Budget")]
        [Tooltip("Hard cap on confetti alive at once, across all bursts. Extra particles are simply not emitted.")]
        [Range(16, 512)] public int maxActiveParticles = 160;

        [Header("Look (same rainbow for every tier)")]
        [Tooltip("Each piece takes a random colour from these keys.")]
        public Gradient rainbow = new Gradient();
        [Tooltip("Optional particle material (URP Particles/Unlit, opaque). Empty = one is created at runtime.")]
        public Material material;
        public Vector2 lifetime = new Vector2(0.8f, 1.3f);
        public Vector2 speed = new Vector2(2.0f, 4.0f);
        [Tooltip("Piece width in metres (height is about half).")]
        public Vector2 pieceSize = new Vector2(0.05f, 0.09f);
        [Range(0f, 2f)] public float gravity = 0.8f;
        [Tooltip("Air drag: higher = pieces slow down and flutter sooner.")]
        [Range(0f, 5f)] public float drag = 1.5f;
        [Tooltip("Cone half-angle of the upward pop, degrees.")]
        [Range(0f, 85f)] public float spreadAngle = 50f;
        [Tooltip("0 = straight up, 1 = tilted fully along the push direction.")]
        [Range(0f, 1f)] public float followPush = 0.3f;

        [Header("Placement")]
        [Tooltip("Burst height above the feet while the contestant is standing.")]
        public float standingHeight = 1.1f;
        [Tooltip("The burst leans toward the reported contact point, but never further than this from the body.")]
        [Range(0f, 2f)] public float maxOffsetFromBody = 0.5f;
        [Tooltip("A body that moved more than this since the last frame was teleported (respawn): the burst uses the last frame's place.")]
        public float teleportDistance = 3f;

        // ---- QA counters ---------------------------------------------------------------------------
        readonly int[] burstsByTier = new int[4];
        public int Bursts(CourseImpactTier tier) { return burstsByTier[(int)tier]; }
        public int BurstsTotal { get; private set; }
        public int RehitBursts { get; private set; }
        public int NoBurstIgnored { get; private set; }
        public int NoBurstRehit { get; private set; }
        public int NoBurstOff { get; private set; }
        public int DuplicatesSuppressed { get; private set; }
        public int LastBurstParticles { get; private set; }
        public Vector3 LastBurstPosition { get; private set; }
        public int Clears { get; private set; }
        public int Subscriptions { get; private set; }
        public int ActiveParticles { get { return ps != null ? ps.particleCount : 0; } }
        public ParticleSystem System { get { return ps; } }

        ParticleSystem ps;
        Mesh pieceMesh;
        Material runtimeMaterial;
        bool subscribedActor, subscribedRun;
        Vector3 lastBodyPos;
        bool haveBodyPos;
        string lastSource;
        double lastTime = double.NegativeInfinity;
        CourseImpactTier lastTier;

        void Reset()
        {
            if (actor == null) actor = FindFirstObjectByType<CourseActor>();
            if (run == null) run = FindFirstObjectByType<CourseRun>();
            rainbow = DefaultRainbow();
        }

        void Awake()
        {
            if (IsUnsetGradient(rainbow)) rainbow = DefaultRainbow();
            EnsureSystem();
        }

        /// <summary>A never-edited Gradient field is plain white; treat it as "use the default rainbow".</summary>
        static bool IsUnsetGradient(Gradient g)
        {
            if (g == null) return true;
            var keys = g.colorKeys;
            if (keys.Length > 2) return false;
            foreach (var k in keys) if (k.color != Color.white) return false;
            return true;
        }

        void OnEnable()
        {
            EnsureSystem();
            if (actor != null && !subscribedActor) { actor.Impacted += OnImpacted; subscribedActor = true; Subscriptions++; }
            if (run != null && !subscribedRun) { run.StateChanged += OnRunState; subscribedRun = true; }
            haveBodyPos = false;
            SampleBody();
        }

        void OnDisable()
        {
            if (actor != null && subscribedActor) { actor.Impacted -= OnImpacted; subscribedActor = false; Subscriptions--; }
            if (run != null && subscribedRun) { run.StateChanged -= OnRunState; subscribedRun = false; }
            ClearAll();
        }

        void OnDestroy()
        {
            if (pieceMesh != null) Destroy(pieceMesh);
            if (runtimeMaterial != null) Destroy(runtimeMaterial);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (toggleKey != Key.None && kb != null && kb[toggleKey].wasPressedThisFrame)
            {
                confettiOn = !confettiOn;
                if (!confettiOn) ClearAll();
            }
        }

        void LateUpdate()
        {
            SampleBody();
        }

        /// <summary>Removes every confetti piece now (reset, replay, disable, or switching off).</summary>
        public void ClearAll()
        {
            if (ps != null) ps.Clear(true);
            lastSource = null;
            lastTime = double.NegativeInfinity;
            Clears++;
        }

        void OnRunState(CourseState s)
        {
            if (s == CourseState.Countdown || s == CourseState.Waiting) ClearAll();
        }

        void OnImpacted(CourseImpact impact, ImpactDecision decision)
        {
            if (decision.ignored) { NoBurstIgnored++; return; }
            int n = CourseConfettiRules.BurstCount(decision, amounts, rehitMode);
            if (n <= 0) { if (decision.rehit) NoBurstRehit++; return; }
            if (!confettiOn) { NoBurstOff++; return; }

            double now = Time.timeAsDouble;
            if (CourseConfettiRules.IsDuplicate(lastSource, lastTime, lastTier, impact.source ?? "", now, decision.tier, duplicateWindow))
            {
                DuplicatesSuppressed++;
                return;
            }
            lastSource = impact.source ?? "";
            lastTime = now;
            lastTier = decision.tier;

            Burst(BurstPosition(impact), impact.direction, n);
            burstsByTier[(int)decision.tier]++;
            if (decision.rehit) RehitBursts++;
            BurstsTotal++;
        }

        /// <summary>
        /// Visual preview only (lab captures and Inspector tuning): shows the burst a hit of this tier would show,
        /// at the contestant. It does not touch gameplay and is not counted as an impact burst.
        /// </summary>
        public void PreviewBurst(CourseImpactTier tier)
        {
            int n = amounts.Sanitized().For(tier);
            if (n <= 0 || actor == null) return;
            SampleBody();
            Burst(lastBodyPos, Vector3.zero, n);
        }

        // ---- internals --------------------------------------------------------------------------

        Vector3 BodyPoint()
        {
            if (actor == null) return transform.position;
            return actor.IsDown ? actor.Position + Vector3.up * 0.3f : actor.Position + Vector3.up * standingHeight;
        }

        void SampleBody()
        {
            if (actor == null) return;
            lastBodyPos = BodyPoint();
            haveBodyPos = true;
        }

        Vector3 BurstPosition(CourseImpact impact)
        {
            Vector3 body = BodyPoint();
            // Respawn after a defeating hit happens before the event: use where the body was a frame ago.
            if (haveBodyPos && (body - lastBodyPos).sqrMagnitude > teleportDistance * teleportDistance) body = lastBodyPos;
            Vector3 p = body;
            if (impact.contactPoint != Vector3.zero && maxOffsetFromBody > 0f)
            {
                Vector3 off = impact.contactPoint - body;
                off.y = Mathf.Clamp(off.y, -0.5f, 0.5f);
                p = body + Vector3.ClampMagnitude(off, maxOffsetFromBody);
            }
            return p;
        }

        void Burst(Vector3 position, Vector3 pushDirection, int count)
        {
            EnsureSystem();
            if (ps == null) return;
            ApplySettings();

            var shape = ps.shape;
            Vector3 up = Vector3.up;
            Vector3 flat = new Vector3(pushDirection.x, 0f, pushDirection.z);
            if (followPush > 0f && flat.sqrMagnitude > 1e-6f)
                up = Vector3.Slerp(Vector3.up, flat.normalized, followPush * 0.5f).normalized;
            // The cone's axis is its local +Z: point it along 'up'.
            shape.rotation = Quaternion.LookRotation(up, Mathf.Abs(Vector3.Dot(up, Vector3.forward)) > 0.99f ? Vector3.right : Vector3.forward).eulerAngles;

            var ep = new ParticleSystem.EmitParams { position = position, applyShapeToPosition = true };
            if (!ps.isPlaying) ps.Play(true);
            int room = Mathf.Max(0, ps.main.maxParticles - ps.particleCount);
            int n = Mathf.Min(count, room);
            if (n > 0) ps.Emit(ep, n);
            LastBurstParticles = n;
            LastBurstPosition = position;
        }

        void EnsureSystem()
        {
            if (ps != null) return;
            var go = new GameObject("ImpactConfetti_Particles (runtime, presentation only)");
            go.transform.SetParent(transform, false);
            go.hideFlags = HideFlags.DontSave;
            ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var r = go.GetComponent<ParticleSystemRenderer>();
            pieceMesh = BuildPieceMesh();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = pieceMesh;
            r.alignment = ParticleSystemRenderSpace.World;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.sharedMaterial = material != null ? material : RuntimeMaterial();

            var em = ps.emission; em.enabled = false;           // bursts come only from Emit()
            var shape = ps.shape; shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.radius = 0.15f;
            shape.radiusThickness = 1f;

            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-8f, 8f);
            rot.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rot.z = new ParticleSystem.MinMaxCurve(-8f, 8f);

            // Opaque pieces shrink away at the end instead of fading (no transparency sorting cost).
            var sol = ps.sizeOverLifetime; sol.enabled = true;
            var curve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0f));
            sol.size = new ParticleSystem.MinMaxCurve(1f, curve);

            ApplySettings();
            ps.Play(true);
        }

        void ApplySettings()
        {
            if (ps == null) return;
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;        // stays "playing" with emission off, so emitted pieces always simulate
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Shape;
            main.maxParticles = Mathf.Max(maxActiveParticles, amounts.Sanitized().heavy);
            main.startLifetime = new ParticleSystem.MinMaxCurve(Mathf.Max(0.05f, lifetime.x), Mathf.Max(lifetime.x, lifetime.y));
            main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Max(0f, speed.x), Mathf.Max(speed.x, speed.y));
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(pieceSize.x, Mathf.Max(pieceSize.x, pieceSize.y));
            main.startSizeY = new ParticleSystem.MinMaxCurve(pieceSize.x * 0.45f, Mathf.Max(pieceSize.x, pieceSize.y) * 0.6f);
            main.startSizeZ = new ParticleSystem.MinMaxCurve(1f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = gravity;
            main.startColor = new ParticleSystem.MinMaxGradient(IsUnsetGradient(rainbow) ? DefaultRainbow() : rainbow) { mode = ParticleSystemGradientMode.RandomColor };

            var shape = ps.shape;
            shape.angle = spreadAngle;

            var lv = ps.limitVelocityOverLifetime;
            lv.enabled = drag > 0f;
            lv.limit = new ParticleSystem.MinMaxCurve(100f);
            lv.dampen = 0f;
            lv.drag = new ParticleSystem.MinMaxCurve(drag);
        }

        Material RuntimeMaterial()
        {
            if (runtimeMaterial != null) return runtimeMaterial;
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            if (sh == null) return null;
            runtimeMaterial = new Material(sh) { name = "ImpactConfetti_RuntimeMat (TEMP)" };
            if (runtimeMaterial.HasProperty("_BaseColor")) runtimeMaterial.SetColor("_BaseColor", Color.white);
            return runtimeMaterial;
        }

        /// <summary>A small double-sided quad (so a tumbling piece is never invisible from behind).</summary>
        static Mesh BuildPieceMesh()
        {
            var m = new Mesh { name = "ImpactConfetti_Piece" };
            var v = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f)
            };
            var n = new[]
            {
                Vector3.back, Vector3.back, Vector3.back, Vector3.back,
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward
            };
            m.vertices = v;
            m.normals = n;
            m.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up, Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7 };
            m.RecalculateBounds();
            return m;
        }

        static Gradient DefaultRainbow()
        {
            var g = new Gradient();
            g.mode = GradientMode.Fixed;
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.95f, 0.20f, 0.30f), 0.16f),   // red-pink
                    new GradientColorKey(new Color(1.00f, 0.55f, 0.10f), 0.33f),   // orange
                    new GradientColorKey(new Color(1.00f, 0.88f, 0.15f), 0.50f),   // yellow
                    new GradientColorKey(new Color(0.20f, 0.80f, 0.35f), 0.66f),   // green
                    new GradientColorKey(new Color(0.20f, 0.55f, 1.00f), 0.83f),   // blue
                    new GradientColorKey(new Color(0.65f, 0.35f, 0.95f), 1.00f)    // violet
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }
    }
}
