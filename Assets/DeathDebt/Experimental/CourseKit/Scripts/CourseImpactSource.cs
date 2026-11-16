using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-IMPACT-SOURCE: declares how hard a surface hits the player. Put it on a trigger collider that is
    /// slightly larger than the solid surface, so the hit is decided before the solid contact stops anything.
    /// The four-tier contract itself lives in <see cref="CourseImpactRules"/> and is applied by
    /// <see cref="CourseActor.ApplyImpact"/>; this piece only measures the contact and builds the request.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class CourseImpactSource : CoursePiece
    {
        public enum DirectionMode { AwayFromSource, SourceVelocity, LocalForward }

        [Header("Tier")]
        [Tooltip("Tier of every hit when Speed Rated is off. Weak = no reaction.")]
        public CourseImpactTier tier = CourseImpactTier.Medium;
        [Tooltip("True: the tier comes from the closing speed and the ruleset's speed thresholds (tumbling cubes). A Weak result does nothing and starts no cooldown.")]
        public bool speedRated = false;
        [Tooltip("Speed-rated hits are never stronger than this tier.")]
        public CourseImpactTier maxTier = CourseImpactTier.Heavy;

        [Header("Direction")]
        [Tooltip("AwayFromSource: from this object's centre towards the player. SourceVelocity: the way the surface is moving (falls back to AwayFromSource when it is slower than 0.1 m/s). LocalForward: this object's blue (+Z) axis.")]
        public DirectionMode direction = DirectionMode.AwayFromSource;

        [Header("Light-tier push overrides - TEMP (0 = ruleset default)")]
        [Tooltip("Horizontal push speed in m/s for a Light hit. 0 = ruleset default. Safe range 0-12.")]
        public float pushSpeed = 0f;
        [Tooltip("Upward push speed in m/s for a Light hit. 0 = no lift. Safe range 0-6.")]
        public float pushUpSpeed = 0f;
        [Tooltip("How fast a Light push fades (1/s). 0 = ruleset default. Higher = shorter shove. Safe range 0-20.")]
        public float pushDamping = 0f;

        [Header("Timing - TEMP")]
        [Tooltip("Seconds before the same player can be hit by this source again. Safe range 0.2-3.")]
        public float cooldownSeconds = 1f;

        [Header("Velocity of the surface (optional)")]
        [Tooltip("Body whose velocity is the surface velocity. Empty: this trigger's own dynamic Rigidbody, else a moving platform/rotator in the parents, else zero.")]
        public Rigidbody velocityBody;

        const float MinDirectionSpeed = 0.1f;
        const float ActorChestHeight = 0.9f;

        readonly Dictionary<CourseActor, float> cooldownUntil = new Dictionary<CourseActor, float>();
        Collider trigger;
        ICourseMovingSupport movingSupport;
        bool supportSearched;

        // ---- QA ------------------------------------------------------------------------------------
        /// <summary>Impacts sent to a CourseActor (including ones the actor decided to ignore).</summary>
        public int Hits { get; private set; }
        public CourseImpactTier LastTier { get; private set; }
        public float LastClosingSpeed { get; private set; }
        public ImpactDecision LastDecision { get; private set; }

        void Awake()
        {
            trigger = GetComponent<Collider>();
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            cooldownUntil.Clear();
            if (scope == CourseResetScope.FullRestart)
            {
                Hits = 0;
                LastTier = CourseImpactTier.Weak;
                LastClosingSpeed = 0f;
                LastDecision = default;
            }
        }

        void OnTriggerEnter(Collider other) { Consider(other); }
        void OnTriggerStay(Collider other) { Consider(other); }

        void Consider(Collider other)
        {
            // Trigger messages also reach disabled scripts, so check enabled explicitly.
            if (!enabled || !PieceActive) return;
            var actor = CourseActor.Find(other);
            if (actor == null) return;

            float now = Time.time;
            float until;
            if (cooldownUntil.TryGetValue(actor, out until) && now < until) return;

            Vector3 contact = ClosestPointOn(other, transform.position);
            Vector3 sourceVel = SourceVelocityAt(contact);

            Vector3 toActor = Flat(actor.Position + Vector3.up * ActorChestHeight - transform.position);
            if (toActor.sqrMagnitude < 1e-6f) toActor = Flat(contact - transform.position);
            if (toActor.sqrMagnitude < 1e-6f) toActor = Flat(transform.forward);
            toActor.Normalize();

            // While the body is down the motor and its CharacterController are disabled, so actor.Velocity is the
            // stale last-move velocity of the root, not the body's. Treat the body as still instead.
            Vector3 actorVel = actor.IsDown ? Vector3.zero : actor.Velocity;
            // A free physics body (tumbling cube) is rated by its centre-of-mass velocity along the true 3D line to
            // the player: the surface point nearest the ground of a rolling body barely moves, and on a slope the
            // approach is diagonal, so the flattened point velocity under-rated every cube hit (Play Mode probe).
            Vector3 closingVel = sourceVel;
            Vector3 closingDir = toActor;
            var free = FreeBody();
            if (free != null)
            {
                closingVel = free.linearVelocity;
                Vector3 line = actor.Position + Vector3.up * ActorChestHeight - free.worldCenterOfMass;
                if (line.sqrMagnitude > 1e-6f) closingDir = line.normalized;
                sourceVel = closingVel;   // the push direction also follows the body, not one surface point
            }
            float closing = Mathf.Max(0f, Vector3.Dot(closingVel - actorVel, closingDir));

            var rules = RulesFor(actor);
            CourseImpactTier t = tier;
            if (speedRated)
            {
                t = CourseImpactRules.TierForSpeed(closing, rules);
                if (t > maxTier) t = maxTier;
            }
            // A Weak contact (a resting or slow surface) must not use up the cooldown, or a later real hit would be missed.
            if (t == CourseImpactTier.Weak) return;

            var impact = new CourseImpact
            {
                tier = t,
                source = string.IsNullOrEmpty(pieceId) ? name : pieceId,
                sourcePosition = transform.position,
                contactPoint = contact,
                direction = DirectionFor(sourceVel, toActor),
                speed = closing,
                pushSpeed = pushSpeed,
                pushUpSpeed = pushUpSpeed,
                pushDamping = pushDamping
            };

            var decision = actor.ApplyImpact(impact);
            Hits++;
            LastTier = t;
            LastClosingSpeed = closing;
            LastDecision = decision;
            if (decision.reason != "weak") cooldownUntil[actor] = now + Mathf.Max(0f, cooldownSeconds);
        }

        ImpactTierRules RulesFor(CourseActor actor)
        {
            if (Run != null && Run.ruleset != null) return Run.ruleset.impact;
            if (actor.ruleset != null) return actor.ruleset.impact;
            return ImpactTierRules.Default;
        }

        Vector3 DirectionFor(Vector3 sourceVel, Vector3 toActor)
        {
            switch (direction)
            {
                case DirectionMode.SourceVelocity:
                {
                    Vector3 v = Flat(sourceVel);
                    return v.magnitude < MinDirectionSpeed ? toActor : v.normalized;
                }
                case DirectionMode.LocalForward:
                {
                    Vector3 f = Flat(transform.forward);
                    return f.sqrMagnitude < 1e-6f ? toActor : f.normalized;
                }
                default:
                    return toActor;
            }
        }

        /// <summary>The non-kinematic Rigidbody this source rides on, or null for fixed and script-moved sources.</summary>
        Rigidbody FreeBody()
        {
            if (velocityBody != null) return velocityBody.isKinematic ? null : velocityBody;
            var own = trigger != null ? trigger.attachedRigidbody : null;
            return own != null && !own.isKinematic ? own : null;
        }

        Vector3 SourceVelocityAt(Vector3 point)
        {
            if (velocityBody != null) return velocityBody.GetPointVelocity(point);
            var own = trigger != null ? trigger.attachedRigidbody : null;
            if (own != null && !own.isKinematic) return own.GetPointVelocity(point);
            if (!supportSearched)
            {
                // Moving platforms are kinematic and moved by transform, so their Rigidbody reports no velocity.
                movingSupport = GetComponentInParent<ICourseMovingSupport>();
                supportSearched = true;
            }
            return movingSupport != null ? movingSupport.SupportPointVelocity(point) : Vector3.zero;
        }

        /// <summary>Collider.ClosestPoint only supports primitive and convex colliders (not CharacterController); use the bounds otherwise.</summary>
        static Vector3 ClosestPointOn(Collider c, Vector3 point)
        {
            var mesh = c as MeshCollider;
            bool supported = c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (mesh != null && mesh.convex);
            return supported ? c.ClosestPoint(point) : c.bounds.ClosestPoint(point);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        public override string ValidateConfiguration()
        {
            bool hasTrigger = false;
            foreach (var c in GetComponents<Collider>()) if (c != null && c.isTrigger) { hasTrigger = true; break; }
            if (!hasTrigger) return "impact source needs a trigger collider on the same object";
            if (cooldownSeconds < 0f) return "impact source cooldownSeconds must be >= 0";
            return null;
        }
    }
}
