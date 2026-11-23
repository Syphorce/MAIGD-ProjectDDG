using System;
using DeathDebt.Core.Health;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Course-side facade for the player (lives on the Player object next to FirstPersonPlayerMotor).
    /// It is the ONLY place where course pieces touch the player: impacts, launches, respawns, movement lock.
    /// The motor itself is not modified; only its public API is used (AddImpulse, Teleport, RequestKnockdown, InputEnabled).
    /// </summary>
    [DefaultExecutionOrder(-65)]
    [DisallowMultipleComponent]
    public sealed class CourseActor : MonoBehaviour
    {
        [Header("Scene references")]
        public FirstPersonPlayerMotor motor;
        public PlayerHealth health;
        public PauseController pause;
        [Tooltip("Impact tiers and push defaults.")]
        public CourseRuleset ruleset;

        [Header("Fallback when no gameplay ragdoll is bound (Medium/Heavy) - TEMP")]
        public float fallbackKnockbackSpeed = 7f;
        public float fallbackKnockdownImmunity = 1f;

        ICourseRagdoll ragdoll;
        float immuneUntil = float.NegativeInfinity;
        float lastSeenDown = float.NegativeInfinity;
        bool locked;
        readonly int[] impactsByTier = new int[4];

        /// <summary>Set by the ragdoll bridge when it starts. Null = Medium/Heavy use the labelled fallback.</summary>
        public ICourseRagdoll Ragdoll
        {
            get { return ragdoll; }
            set
            {
                if (ragdoll != null) ragdoll.Recovered -= OnRecovered;
                ragdoll = value;
                if (ragdoll != null) ragdoll.Recovered += OnRecovered;
            }
        }

        /// <summary>Set by CourseCarrier when it starts.</summary>
        public ICourseCarrier Carrier { get; set; }

        public bool IsDown { get { return ragdoll != null && ragdoll.IsDown; } }
        /// <summary>
        /// Inside the post-recovery window. Also true for the first moments after the body was last seen down, which
        /// closes a one-frame gap between the ragdoll handing control back and its Recovered event (Play Mode probe).
        /// </summary>
        public bool IsImmune
        {
            get { return Time.time < immuneUntil || Time.time - lastSeenDown < Rules.Sanitized().postRecoveryImmunitySeconds; }
        }
        public bool MovementLocked { get { return locked; } }
        /// <summary>Velocity of the controlled player. Zero while down: the capsule is parked and its last velocity is stale.</summary>
        public Vector3 Velocity { get { return motor != null && !IsDown ? motor.Velocity : Vector3.zero; } }

        /// <summary>Feet position while in control; the body (hips) position while down.</summary>
        public Vector3 Position
        {
            get { return IsDown ? ragdoll.BodyPosition : transform.position; }
        }

        // ---- QA counters -------------------------------------------------------------------------
        public int ImpactCount(CourseImpactTier tier) { return impactsByTier[(int)tier]; }
        public int IgnoredImpacts { get; private set; }
        public int DamageDealt { get; private set; }
        public int RagdollsStarted { get; private set; }
        public int Rehits { get; private set; }
        public int FallbackKnockdowns { get; private set; }
        public int Launches { get; private set; }
        public int Respawns { get; private set; }
        public ImpactDecision LastDecision { get; private set; }
        public CourseImpact LastImpact { get; private set; }

        // ---- TNC-LEP-003 Gate 2 (ADR 05 Phase 1, HCD B-3): course-local hit identity + lab policy. Runtime only, not serialized;
        // defaults (no keys, LabImmune false) keep every existing scene and caller exactly as before. -----------------------------
        readonly CourseHitLedger hitLedger = new CourseHitLedger();
        /// <summary>Once-per-activation filter for keyed impacts (see <see cref="CourseImpact.hitKey"/>).</summary>
        public CourseHitLedger HitLedger { get { return hitLedger; } }
        /// <summary>Keyed impacts ignored because their activation was already used.</summary>
        public int DuplicateHitsIgnored { get; private set; }
        /// <summary>Impacts ignored because the Hazard Lab's Immune preset applies to the selected experiment (lab only).</summary>
        public int LabImmuneIgnored { get; private set; }
        /// <summary>
        /// Set only by the Hazard Lab while an experiment selection is active and its preset is Immune (HCD B-2 target, lab-only
        /// Phase 1 scope). True: every course impact is ignored (no Health, no push, no ragdoll). Never set by production code.
        /// </summary>
        public bool LabImmune { get; set; }

        /// <summary>Raised for every impact, including ignored ones.</summary>
        public event Action<CourseImpact, ImpactDecision> Impacted;

        /// <summary>Finds the actor that owns a collider: the player capsule or any ragdoll body part.</summary>
        public static CourseActor Find(Collider c)
        {
            return c == null ? null : c.GetComponentInParent<CourseActor>();
        }

        void Reset()
        {
            motor = GetComponent<FirstPersonPlayerMotor>();
        }

        void OnDestroy()
        {
            Ragdoll = null;
        }

        void Update()
        {
            if (IsDown) lastSeenDown = Time.time;
            // Re-assert the lock every frame: PauseController restores InputEnabled when a pause ends.
            if (locked && motor != null && (pause == null || !pause.IsPaused) && motor.InputEnabled)
                motor.InputEnabled = false;
        }

        ImpactTierRules Rules
        {
            get { return ruleset != null ? ruleset.impact : ImpactTierRules.Default; }
        }

        /// <summary>
        /// Apply one course impact. Weak: nothing. Light: push only. Medium/Heavy: Health once, drop the carried
        /// item, ragdoll (Heavy stays down longer). A hit on a body that is already down only shoves it.
        /// </summary>
        public ImpactDecision ApplyImpact(in CourseImpact impact)
        {
            // TNC-LEP-003 Gate 2: lab Immune (experiments only) and keyed duplicates are ignored before any rule runs.
            bool labImmune = LabImmune;
            if (labImmune || !hitLedger.Admit(impact.hitKey))
            {
                if (labImmune) LabImmuneIgnored++; else DuplicateHitsIgnored++;
                var skip = new ImpactDecision { tier = impact.tier, ignored = true, reason = labImmune ? "lab immune" : "duplicate hit (" + impact.hitKey + ")" };
                impactsByTier[(int)impact.tier]++;
                IgnoredImpacts++;
                LastImpact = impact;
                LastDecision = skip;
                Impacted?.Invoke(impact, skip);
                return skip;
            }

            var rules = Rules;
            bool ragdollReady = ragdoll != null && ragdoll.Ready;
            var d = CourseImpactRules.Decide(impact.tier, rules, IsDown, IsImmune, ragdollReady);
            impactsByTier[(int)impact.tier]++;
            LastImpact = impact;
            LastDecision = d;

            if (d.ignored)
            {
                IgnoredImpacts++;
                Impacted?.Invoke(impact, d);
                return d;
            }
            hitLedger.Record(impact.hitKey);   // TNC-LEP-003: the activation is used only by an impact that had an effect

            bool heavy = impact.tier == CourseImpactTier.Heavy;

            if (d.rehit)
            {
                Rehits++;
                if (ragdoll != null) ragdoll.Knock(impact, heavy, 0f);
                Impacted?.Invoke(impact, d);
                return d;
            }

            // Drop BEFORE the body goes physical, so the sphere is released from a controlled pose.
            if (d.dropCarried && Carrier != null && Carrier.IsCarrying)
                Carrier.ForceDrop(Flat(impact.direction) * 2f, impact.tier + " impact");

            if (d.damage > 0 && health != null)
            {
                // Penalty path: subtracts Health without the hazard i-frame window, and is not gated by AcceptHazardHits.
                int respawnsBefore = Respawns;
                var result = health.ApplyPenaltyDamage(d.damage, "Course: " + (impact.source ?? "impact"),
                    new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
                DamageDealt += result.damageApplied;
                if (Respawns != respawnsBefore)
                {
                    // Health reached zero in practice: CourseRun already healed and respawned the player
                    // (the Defeated event is synchronous). Do not ragdoll them at the checkpoint.
                    Impacted?.Invoke(impact, d);
                    return d;
                }
            }

            if (d.ragdoll)
            {
                if (ragdoll.Knock(impact, heavy, d.holdSeconds)) RagdollsStarted++;
            }
            else if (d.push)
            {
                Vector3 dir = Flat(impact.direction);
                if (dir.sqrMagnitude < 1e-6f) dir = Flat(transform.position - impact.sourcePosition);
                if (dir.sqrMagnitude < 1e-6f) dir = -transform.forward;
                dir.Normalize();
                bool light = impact.tier == CourseImpactTier.Light;
                float speed = light
                    ? (impact.pushSpeed > 0f ? impact.pushSpeed : (ruleset != null ? ruleset.lightPushSpeed : 5f))
                    : fallbackKnockbackSpeed;
                float damping = impact.pushDamping > 0f ? impact.pushDamping : (ruleset != null ? ruleset.lightPushDamping : 6f);
                if (motor != null)
                {
                    motor.AddImpulse(dir * speed, light ? impact.pushUpSpeed : 2f, damping);
                    if (!light)
                    {
                        // Medium/Heavy without a ragdoll: steering lock stands in, and is counted separately.
                        motor.RequestKnockdown(Mathf.Max(0.3f, d.holdSeconds), fallbackKnockdownImmunity);
                        FallbackKnockdowns++;
                    }
                }
            }

            Impacted?.Invoke(impact, d);
            return d;
        }

        /// <summary>Bounce-pad style launch. Works for the controlled player and for a ragdolled body.</summary>
        public void Launch(Vector3 velocity, float horizontalDamping)
        {
            Launches++;
            if (IsDown)
            {
                ragdoll.AddVelocity(velocity);
                return;
            }
            if (motor == null) return;
            Vector3 h = velocity; h.y = 0f;
            motor.AddImpulse(h, velocity.y, Mathf.Max(0.1f, horizontalDamping));
        }

        /// <summary>Teleport to a checkpoint. Ends a ragdoll first and clears all stale velocity.</summary>
        public void Respawn(Vector3 feetPosition, float yawDegrees)
        {
            Respawns++;
            if (ragdoll != null && ragdoll.IsDown) ragdoll.ResetNow("respawn");
            if (motor != null) motor.Teleport(feetPosition, yawDegrees);
            immuneUntil = Mathf.Max(immuneUntil, Time.time + 0.5f);
        }

        /// <summary>Countdown and result screens lock movement and look; gravity still applies.</summary>
        public void SetMovementLocked(bool value)
        {
            if (locked == value) return;
            locked = value;
            if (motor != null && (pause == null || !pause.IsPaused)) motor.InputEnabled = !value;
        }

        /// <summary>
        /// TNC-INTEG-003: clears the course movement lock WITHOUT writing <c>motor.InputEnabled</c>. Used when an externally
        /// owned course is disarmed: the production run machine owns player input then (it may be frozen for a menu), so the
        /// course must neither unlock it nor keep re-asserting its own lock every frame.
        /// </summary>
        public void ReleaseMovementLock()
        {
            locked = false;
        }

        public void ResetCounters()
        {
            for (int i = 0; i < impactsByTier.Length; i++) impactsByTier[i] = 0;
            IgnoredImpacts = DamageDealt = RagdollsStarted = Rehits = FallbackKnockdowns = Launches = Respawns = 0;
            DuplicateHitsIgnored = LabImmuneIgnored = 0;   // TNC-LEP-003
            hitLedger.Clear();
        }

        void OnRecovered()
        {
            immuneUntil = Time.time + Rules.Sanitized().postRecoveryImmunitySeconds;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
