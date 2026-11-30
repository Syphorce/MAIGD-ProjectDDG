using System;
using DeathDebt.Core.Health;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003: lets the existing CourseKit hazards (sweeper arms, tumble cubes, fake doors) hit every contestant WITHOUT changing
    /// CourseKit. Each contestant (NPCs and the human) gets a <see cref="CourseActor"/> (no Health of its own: <c>health = null</c>) whose
    /// ragdoll is this adapter. The actor decides the tier rules exactly as on the course; this adapter then:
    /// <list type="bullet">
    /// <item>applies the tier's damage through the contestant's normal health path (NPC: its <see cref="Core.Health.HealthModel"/> via
    /// <see cref="ContestantAgent.ApplyCourseDamage"/>; human: <see cref="PlayerHealth.ApplyImpactDamage"/> — same gates, QA invulnerability,
    /// i-frames and Live-only rule as a cannon impact);</item>
    /// <item>requests the ONE Hazard Lab ragdoll the contestant already has (lethal → Dead), with the same shared impulse profile as projectiles.</item>
    /// </list>
    /// Outside Level 02 live play the actor is lab-immune (<see cref="CourseActor.LabImmune"/>), so CourseKit can never hurt anyone.
    /// </summary>
    public class ContestantCourseBridge : MonoBehaviour, ICourseRagdoll
    {
        public ContestantDirector director;
        public ContestantAgent agent;               // null = the human
        public HazardLabReactionController reaction;
        public CourseActor Actor { get; private set; }

        bool pendingKnock;
        CourseImpact pendingImpact;
        bool wasDown;
        int serial;

        /// <summary>
        /// TNC-FINAL-001 (opt-in, no subscriber = no effect): raised exactly where course damage was CONFIRMED applied to this contestant's HP
        /// (applied &gt; 0, after the health model's i-frames / invulnerability / qualified / Live-only rules), i.e. never for an ignored,
        /// duplicate, immune, i-frame-blocked or zero-damage impact. (bridge, the impact, HP actually applied, lethal).
        /// </summary>
        public static event Action<ContestantCourseBridge, CourseImpact, int, bool> DamageApplied;

        public int CourseHits { get; private set; }
        public int CourseRagdolls { get; private set; }
        public int CourseDamage { get; private set; }
        public string LastSource { get; private set; } = "";
        /// <summary>The last CourseKit object that touched this contestant (a fake door's bump, an arm, a cube) and when.</summary>
        public float LastImpactTime { get; private set; } = -99f;

        public void Bind(ContestantDirector d, ContestantAgent a, HazardLabReactionController r, FirstPersonPlayerMotor motor)
        {
            director = d; agent = a; reaction = r;
            Actor = GetComponent<CourseActor>();
            if (Actor == null) Actor = gameObject.AddComponent<CourseActor>();
            Actor.motor = motor;
            Actor.health = null;           // damage goes through the contestant's own rules below
            Actor.ruleset = null;          // ImpactTierRules.Default (TEMP course values)
            Actor.Ragdoll = this;
            Actor.LabImmune = true;        // off until Level 02 is live
            Actor.Impacted -= OnImpacted;
            Actor.Impacted += OnImpacted;
        }

        void OnDestroy() { if (Actor != null) Actor.Impacted -= OnImpacted; }

        // ---- ICourseRagdoll ----
        public bool Ready => reaction != null && reaction.Ready && (agent == null || agent.Alive);
        public bool IsDown => reaction != null && reaction.Current != HazardLabReactionController.State.Controlled;
        public Vector3 BodyPosition => IsDown ? reaction.BodyPoint() : transform.position;
        public int KnockCount => CourseRagdolls;
        public event Action Recovered;

        public bool Knock(in CourseImpact impact, bool heavy, float holdSeconds)
        {
            // The actor calls this before raising Impacted; the damage is only known there, so the request is completed in OnImpacted.
            if (!Ready) return false;
            pendingKnock = true;
            pendingImpact = impact;
            return true;
        }

        public void AddVelocity(Vector3 velocityChange)
        {
            var rig = reaction != null ? reaction.Ragdoll : null;
            if (rig != null && rig.IsPhysical && rig.Hips != null)
            {
                var rb = rig.Hips.body;
                if (rb != null && !rb.isKinematic) rb.AddForce(velocityChange, ForceMode.VelocityChange);
            }
        }

        public void ResetNow(string why) { if (reaction != null) reaction.ResetState(why); }

        void OnImpacted(CourseImpact impact, ImpactDecision d)
        {
            bool knock = pendingKnock;
            pendingKnock = false;
            if (d.ignored) return;
            // TNC-NPC-006 Addendum 01 GD-26: a qualified contestant is out of the course (no damage, no knock-down).
            if (agent != null ? agent.Qualified : director.HumanQualifiedNow) return;
            CourseHits++;
            LastSource = impact.source ?? "course";
            LastImpactTime = Time.time;
            int applied = 0; bool died = false;
            if (d.damage > 0)
            {
                if (agent != null) agent.ApplyCourseDamage(d.damage, impact.source, impact.sourcePosition, out applied, out died);
                else
                {
                    var h = director.humanHealth;
                    var r = h.ApplyImpactDamage(d.damage, "Course: " + (impact.source ?? "impact"), impact.sourcePosition);
                    applied = r.damageApplied;
                    died = h.IsDefeated;
                }
                CourseDamage += applied;
            }
            if ((knock && !d.rehit) || died)
            {
                if (reaction == null || !reaction.Ready) { RaiseDamageApplied(impact, applied, died); return; }
                // The same shared Hazard Lab profile as projectiles (NPC-002: 600 N·s, bias 0.8): one ragdoll rule for every hazard.
                reaction.RequestRagdoll(new HazardLabImpact
                {
                    serial = ++serial,
                    source = impact.source ?? "course",
                    hazardPosition = impact.sourcePosition,
                    contactPoint = impact.contactPoint,
                    direction = impact.direction.sqrMagnitude > 1e-6f ? impact.direction : transform.position - impact.sourcePosition,
                    speed = impact.speed,
                    outcome = HitOutcome.Applied,
                    resolved = true,
                    damage = applied,
                    healthAfter = agent != null ? agent.Health : director.humanHealth.Current,
                    lethal = died,
                    actorVelocity = Vector3.zero,
                    time = Time.time,
                    frame = Time.frameCount,
                });
                CourseRagdolls++;
            }
            RaiseDamageApplied(impact, applied, died);   // after the ragdoll request, so a listener can add its own ragdoll velocity
            if (died && agent != null) agent.Eliminate("Course: " + (impact.source ?? "impact"), impact.sourcePosition, true);
        }

        void RaiseDamageApplied(in CourseImpact impact, int applied, bool died)
        {
            if (applied > 0) DamageApplied?.Invoke(this, impact, applied, died);
        }

        void Update()
        {
            bool down = IsDown;
            if (wasDown && !down) Recovered?.Invoke();
            wasDown = down;
        }
    }
}
