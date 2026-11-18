using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-FINISH-CELEBRATION (TNC PT-06, HCD playtest change log 2026-11-18): on a real win, the emitter props at the finish line
    /// fire a bounded burst of rainbow confetti and a few fireworks, ONCE per run. Presentation only: no colliders, no gameplay.
    ///
    /// Trigger: <see cref="CourseRun.ResultPosted"/> with a completed result (the course's single authoritative win). Not gated by
    /// the piece clock: the course pauses its pieces at the result, which is exactly when this plays. Any course reset (replay,
    /// full restart, new official run) clears every particle and pending shell and re-arms it. Without a CourseRun, call
    /// <see cref="Fire"/> (preview / lab).
    /// Cost: three shared world-space particle systems for all emitters (confetti, rocket streaks, sparks), each with a hard
    /// Max Particles cap; no lights, no shadows, no transparency (opaque unlit pieces that shrink away), no trails.
    /// </summary>
    public sealed class CourseFinishCelebration : CoursePiece
    {
        [Tooltip("Emitter props at the finish line (simple cylinders are fine). Effects leave from each one's top: its position + up * Nozzle Height.")]
        public Transform[] emitters;
        [Tooltip("Metres above each emitter's pivot where the effects start (the top of the prop).")]
        public float nozzleHeight = 1.25f;
        [Tooltip("Opaque unlit material that shows particle colours (CK_Confetti_Unlit, as the impact confetti). Empty = a runtime unlit material.")]
        public Material material;

        [Header("Confetti - TEMP")]
        [Tooltip("Pieces per emitter, one burst. Safe range 40-200.")]
        public int confettiPerEmitter = 110;
        [Tooltip("Launch speed range (m/s), upward cone.")]
        public Vector2 confettiSpeed = new Vector2(6f, 10f);
        [Tooltip("Cone half-angle (degrees).")]
        public float confettiConeAngle = 22f;
        [Tooltip("Seconds a piece lives.")]
        public Vector2 confettiLifetime = new Vector2(2.4f, 3.4f);

        [Header("Fireworks - TEMP")]
        [Tooltip("Shells per emitter, launched one after another. Safe range 1-5.")]
        public int shellsPerEmitter = 3;
        [Tooltip("Seconds between two shells of the same emitter.")]
        public float shellInterval = 0.45f;
        [Tooltip("Burst height above the nozzle (m). Lowered automatically under a ceiling (see Ceiling Margin).")]
        public float shellHeight = 9f;
        [Tooltip("Indoors: a shell bursts at least this far below the first COLLIDER above the nozzle. Render-only ceilings (the arena " +
                 "roof has no collider) are not seen by this check, so keep Shell Height below them by hand. PT-FINAL: the 9 m default " +
                 "burst above the arena roof, unseen; the candidate uses 3 m.")]
        public float ceilingMargin = 2f;
        [Tooltip("Seconds the rocket climbs before it bursts.")]
        public float rocketSeconds = 0.6f;
        [Tooltip("Sparks per shell. Safe range 30-120.")]
        public int sparksPerShell = 70;
        [Tooltip("Spark speed range (m/s), all directions.")]
        public Vector2 sparkSpeed = new Vector2(4.5f, 7f);
        [Tooltip("Seconds a spark lives.")]
        public Vector2 sparkLifetime = new Vector2(0.9f, 1.4f);

        [Header("Budget")]
        [Tooltip("Hard cap per particle system (confetti, sparks). Bursts beyond it are cut. Safe range 200-2000.")]
        public int maxParticles = 600;

        struct Shell { public float launchAt; public Vector3 from; public float height; public Color color; public bool launched; }

        readonly List<Shell> shells = new List<Shell>();
        ParticleSystem confetti, rockets, sparks;
        Material runtimeMaterial;
        bool subscribed;
        bool firedThisRun;

        // ---- QA ------------------------------------------------------------------------------------
        /// <summary>Celebrations fired since the scene loaded (1 per won run).</summary>
        public int Fired { get; private set; }
        public float LastFireTime { get; private set; } = -1f;
        public int ShellsBurst { get; private set; }
        public int PendingShells { get { int n = 0; for (int i = 0; i < shells.Count; i++) if (!shells[i].launched || shells[i].launchAt + rocketSeconds > Time.time) n++; return n; } }
        public int ParticlesAlive
        {
            get { return (confetti != null ? confetti.particleCount : 0) + (rockets != null ? rockets.particleCount : 0) + (sparks != null ? sparks.particleCount : 0); }
        }
        public int Clears { get; private set; }
        /// <summary>Burst height actually used at the last celebration (m above the nozzle), after the ceiling check.</summary>
        public float LastShellHeight { get; private set; }

        void OnEnable() { Subscribe(); }

        void OnDisable()
        {
            Unsubscribe();
            ClearAll();
        }

        void OnDestroy()
        {
            if (runtimeMaterial != null) Destroy(runtimeMaterial);
        }

        protected override void OnCourseInitialize()
        {
            Subscribe();
            // Built up front (empty, nothing emitted): building them on the win frame cost a 29 ms main-thread spike (PT-FINAL perf run).
            if (Application.isPlaying) EnsureSystems();
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            ClearAll();
            firedThisRun = false;
        }

        void Subscribe()
        {
            if (subscribed || Run == null || !isActiveAndEnabled) return;
            Run.ResultPosted += OnResult;
            subscribed = true;
        }

        void Unsubscribe()
        {
            if (!subscribed) return;
            if (Run != null) Run.ResultPosted -= OnResult;
            subscribed = false;
        }

        void OnResult(CourseResult result, bool rewardGranted)
        {
            if (result.completed) Fire();
        }

        /// <summary>Fires the celebration once (ignored if it already fired since the last reset).</summary>
        public void Fire()
        {
            if (firedThisRun || emitters == null) return;
            firedThisRun = true;
            Fired++;
            LastFireTime = Time.time;
            EnsureSystems();
            float now = Time.time;
            for (int e = 0; e < emitters.Length; e++)
            {
                var em = emitters[e];
                if (em == null) continue;
                Vector3 nozzle = em.position + em.up * nozzleHeight;
                EmitConfetti(nozzle, em.up);
                float height = Mathf.Max(0.5f, shellHeight);
                RaycastHit hit;
                if (Physics.Raycast(nozzle, Vector3.up, out hit, height + ceilingMargin, ~0, QueryTriggerInteraction.Ignore))
                    height = Mathf.Max(0.5f, hit.distance - Mathf.Max(0f, ceilingMargin));
                LastShellHeight = height;
                for (int s = 0; s < Mathf.Max(0, shellsPerEmitter); s++)
                {
                    // the two sides alternate, so the shells read as separate bursts
                    float at = now + s * shellInterval + (e % 2) * shellInterval * 0.5f;
                    shells.Add(new Shell { launchAt = at, from = nozzle, height = height, color = Rainbow((s * 2 + e) / 6f), launched = false });
                }
            }
        }

        void Update()
        {
            if (shells.Count == 0) return;
            float now = Time.time;
            for (int i = shells.Count - 1; i >= 0; i--)
            {
                var s = shells[i];
                if (!s.launched && now >= s.launchAt)
                {
                    s.launched = true;
                    shells[i] = s;
                    var ep = new ParticleSystem.EmitParams
                    {
                        position = s.from,
                        velocity = Vector3.up * (s.height / Mathf.Max(0.05f, rocketSeconds)),
                        startLifetime = rocketSeconds,
                        startColor = Color.Lerp(s.color, Color.white, 0.5f),
                        startSize = 0.22f,
                        applyShapeToPosition = false
                    };
                    rockets.Emit(ep, 1);
                }
                if (s.launched && now >= s.launchAt + rocketSeconds)
                {
                    BurstSparks(s.from + Vector3.up * s.height, s.color);
                    ShellsBurst++;
                    shells.RemoveAt(i);
                }
            }
        }

        void EmitConfetti(Vector3 at, Vector3 up)
        {
            var shape = confetti.shape;
            shape.rotation = Quaternion.LookRotation(up, Mathf.Abs(Vector3.Dot(up, Vector3.forward)) > 0.99f ? Vector3.right : Vector3.forward).eulerAngles;
            int room = Mathf.Max(0, confetti.main.maxParticles - confetti.particleCount);
            int n = Mathf.Min(Mathf.Max(0, confettiPerEmitter), room);
            if (n > 0) confetti.Emit(new ParticleSystem.EmitParams { position = at, applyShapeToPosition = true }, n);
        }

        void BurstSparks(Vector3 at, Color color)
        {
            int room = Mathf.Max(0, sparks.main.maxParticles - sparks.particleCount);
            int n = Mathf.Min(Mathf.Max(0, sparksPerShell), room);
            for (int i = 0; i < n; i++)
            {
                Vector3 dir = Random.onUnitSphere;
                sparks.Emit(new ParticleSystem.EmitParams
                {
                    position = at,
                    velocity = dir * Random.Range(sparkSpeed.x, sparkSpeed.y),
                    startLifetime = Random.Range(sparkLifetime.x, sparkLifetime.y),
                    startColor = Color.Lerp(color, Color.white, Random.value * 0.35f),
                    applyShapeToPosition = false
                }, 1);
            }
        }

        /// <summary>Removes every particle and pending shell (replay, restart, disable).</summary>
        public void ClearAll()
        {
            shells.Clear();
            if (confetti != null) confetti.Clear(true);
            if (rockets != null) rockets.Clear(true);
            if (sparks != null) sparks.Clear(true);
            Clears++;
        }

        // ---- particle systems (built once, at the first celebration) ---------------------------------------------------
        void EnsureSystems()
        {
            if (confetti != null) return;
            var mat = material != null ? material : RuntimeMaterial();
            confetti = Build("FinishConfetti", mat, ParticleSystemRenderMode.Billboard, maxParticles, 0.55f, new Vector2(0.07f, 0.13f));
            var shape = confetti.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = confettiConeAngle; shape.radius = 0.25f;
            var main = confetti.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(confettiSpeed.x, confettiSpeed.y);
            main.startLifetime = new ParticleSystem.MinMaxCurve(confettiLifetime.x, confettiLifetime.y);
            main.startColor = new ParticleSystem.MinMaxGradient(RainbowGradient()) { mode = ParticleSystemGradientMode.RandomColor };
            var drag = confetti.limitVelocityOverLifetime; drag.enabled = true; drag.drag = 1.2f; drag.multiplyDragByParticleSize = false;
            var rot = confetti.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

            rockets = Build("FinishRockets", mat, ParticleSystemRenderMode.Stretch, Mathf.Max(8, (emitters != null ? emitters.Length : 2) * Mathf.Max(1, shellsPerEmitter)), 0f, new Vector2(0.22f, 0.22f));
            rockets.GetComponent<ParticleSystemRenderer>().velocityScale = 0.08f;
            rockets.GetComponent<ParticleSystemRenderer>().lengthScale = 2f;

            sparks = Build("FinishSparks", mat, ParticleSystemRenderMode.Stretch, maxParticles, 0.35f, new Vector2(0.09f, 0.14f));
            sparks.GetComponent<ParticleSystemRenderer>().velocityScale = 0.06f;
            sparks.GetComponent<ParticleSystemRenderer>().lengthScale = 1.5f;
        }

        ParticleSystem Build(string label, Material mat, ParticleSystemRenderMode mode, int max, float gravity, Vector2 size)
        {
            var go = new GameObject(label + " (runtime, presentation only)");
            go.transform.SetParent(transform, false);
            go.hideFlags = HideFlags.DontSave;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(1, max);
            main.gravityModifier = gravity;
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startSpeed = 0f;
            main.duration = 1f;
            var em = ps.emission; em.enabled = false;     // only Emit()
            var shape = ps.shape; shape.enabled = false;
            // opaque pieces shrink away at the end instead of fading (no transparency sorting)
            var sol = ps.sizeOverLifetime; sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.7f, 1f), new Keyframe(1f, 0f)));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = mode;
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            ps.Play(true);
            return ps;
        }

        Material RuntimeMaterial()
        {
            if (runtimeMaterial != null) return runtimeMaterial;
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            runtimeMaterial = new Material(sh) { name = "FinishCelebration (runtime)", hideFlags = HideFlags.DontSave };
            return runtimeMaterial;
        }

        static Gradient RainbowGradient()
        {
            var g = new Gradient();
            g.SetKeys(new[]
            {
                new GradientColorKey(new Color(1f, 0.2f, 0.25f), 0f), new GradientColorKey(new Color(1f, 0.6f, 0.1f), 0.2f),
                new GradientColorKey(new Color(1f, 0.92f, 0.2f), 0.4f), new GradientColorKey(new Color(0.25f, 0.9f, 0.35f), 0.6f),
                new GradientColorKey(new Color(0.2f, 0.55f, 1f), 0.8f), new GradientColorKey(new Color(0.7f, 0.3f, 1f), 1f)
            }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }

        static Color Rainbow(float t) { return RainbowGradient().Evaluate(Mathf.Repeat(t, 1f)); }

        public override string ValidateConfiguration()
        {
            if (emitters == null || emitters.Length == 0) return "finish celebration has no emitters";
            for (int i = 0; i < emitters.Length; i++) if (emitters[i] == null) return "finish celebration emitter " + (i + 1) + " is empty";
            if (maxParticles < 1) return "finish celebration maxParticles must be >= 1";
            return null;
        }
    }
}
