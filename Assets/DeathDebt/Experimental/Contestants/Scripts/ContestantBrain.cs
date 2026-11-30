using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-001: lightweight utility brain with state constraints. At a staggered interval it perceives (only what is visible
    /// now: live hazards' position/heading/speed, and cannon telegraphs whose aim line points at it), scores 12 headings plus
    /// "stand still" and writes the winner to <see cref="AIMotorInput"/>. It never moves the body itself, never reads a hazard
    /// schedule, and never gets health or invulnerability help. Constraints: no output while knocked down, eliminated, or while the
    /// run is not in an interactive phase (READY, results, resolve and intermission are frozen or idle).
    /// </summary>
    public class ContestantBrain : MonoBehaviour
    {
        public enum Action { Idle, Objective, Roam, Evade, Escape, Hold }

        ContestantDirector director;
        FirstPersonPlayerMotor motor;
        AIMotorInput input;
        ContestantAgent agent; // null for the QA human autopilot
        ContestantTraits traits;
        System.Random rng;

        float decisionTimer;
        Vector3 heading;            // current committed heading (world, planar unit or zero)
        Vector3 stuckRef;
        float stuckTimer, escapeUntil;
        int stuckStreak;
        Vector3 escapeDir;

        // Objective / roam memory
        Vector3 roamPoint;
        float roamUntil;
        Vector3 personalOffset;

        // Perception memory: when each threat was first seen, and whether this contestant simply missed it.
        sealed class Seen { public object flightOrWarningKey; public float firstSeen; public bool missed; public Vector3 lastPos; public float lastTime; public bool hasLast; }
        readonly Dictionary<Object, Seen> seen = new Dictionary<Object, Seen>();
        readonly List<Object> stale = new List<Object>();

        struct Threat
        {
            public Vector3 pos, vel;
            public float radius;    // horizontal danger radius around the hazard centre
            public float halfHeight;
            public bool homing, telegraph;
            public HazardKind kind;
            public Vector3 aimFrom, aimTo;
        }
        readonly List<Threat> threats = new List<Threat>(16);

        // ---- debug / metrics ----
        public Action Current { get; private set; }
        public string Reason { get; private set; } = "idle";
        public float LastUrgency { get; private set; } = float.PositiveInfinity;
        public int Decisions, Evasions, EvasiveJumps, EvasiveSlides, StuckEvents, ThreatsNoticed, ThreatsMissed;
        public Vector3 Heading => heading;

        // ---- TNC-NPC-003: Level 02 route following (decisions only; the motor moves the body) ----
        ContestantNavigator nav;
        public ContestantNavigator Navigator => nav;
        /// <summary>TNC-NPC-006 Addendum 01: the contestant this brain drives (null = the QA human autopilot).</summary>
        public ContestantAgent Agent => agent;
        public int LedgeAvoids, SweepJumps, SweepJumpsSkipped;
        /// <summary>TNC-NPC-004: slides started under a HIGH sweeper arm, and high-arm passes met too slowly to slide (V1 needs 5 m/s).</summary>
        public int SweepSlides, SweepSlidesTooSlow;
        /// <summary>TNC-NPC-005: crouches under a HIGH arm when too slow to slide.</summary>
        public int SweepCrouches;
        readonly Dictionary<Object, Vector2> armObs = new Dictionary<Object, Vector2>();    // (bearing, time) last seen
        readonly Dictionary<Object, int> armDecision = new Dictionary<Object, int>();     // 1 jump, -1 not this pass
        float lastSweepJump = -10f, sweepLead;
        bool L02 => director != null && director.Level02Active;

        // ---- TNC-NPC-006 GD-19 traversal safety + GD-20/21 timed-hazard perception ----
        /// <summary>Per-frame edge guard brakes / turns, airborne corrections toward footing, slides refused for an unsafe run-out,
        /// stuck escapes redirected away from an edge, stuck checks skipped while waiting at a gate.</summary>
        public int EdgeGuardBrakes, AirCorrections, SlideRunoutRefusals, EscapeRedirects, ZoneEvasions;
        Vector3 lastGoalDir, lastGroundedPos;
        float lastGroundY;
        bool hasGrounded;
        readonly List<DangerZone> zoneThreats = new List<DangerZone>(16);
        readonly Dictionary<long, Vector2> zoneSeen = new Dictionary<long, Vector2>(); // (first seen, missed 1/0) per zone + state

        static readonly Vector3[] Directions = BuildDirections(12);
        static Vector3[] BuildDirections(int n)
        {
            var d = new Vector3[n];
            for (int i = 0; i < n; i++) { float a = i * Mathf.PI * 2f / n; d[i] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)); }
            return d;
        }

        public void Bind(ContestantDirector owner, FirstPersonPlayerMotor m, AIMotorInput source, ContestantTraits t, ContestantAgent a, int seed)
        {
            director = owner;
            motor = m;
            input = source;
            traits = t;
            agent = a;
            rng = new System.Random(seed);
            float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            personalOffset = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * (float)rng.NextDouble();
            decisionTimer = (float)rng.NextDouble() * traits.decisionInterval; // staggered start
            // Personal sweeper timing: a lead (s before the arm arrives) with skill noise (Rookies / high miss chance are sloppier).
            sweepLead = 0.15f + (float)(rng.NextDouble() * 2.0 - 1.0) * (0.03f + traits.missChance * 0.5f);
            if (nav == null) nav = new ContestantNavigator(this, m, source);
            nav.Bind(owner, t, seed);
        }

        /// <summary>TNC-NPC-003: control is back after a knockdown (the body got up somewhere else): re-find the route.</summary>
        public void OnControlRegained() { nav?.RequestRelocalize(); decisionTimer = 0f; }

        /// <summary>TNC-NPC-003: explicitly placed (level transition / Finale / reset): fresh route state.</summary>
        /// <summary>TNC-FINAL-001: the level reports a fall reset (route lesson for the navigator), before the transfer.</summary>
        public void NoteFallReset() { nav?.NoteRouteFailure(); }
        public void OnTransferred() { nav?.Reset(); heading = Vector3.zero; stuckTimer = 0f; stuckStreak = 0; escapeUntil = 0f; seen.Clear(); decisionTimer = 0f; }

        public void ResetForAttempt()
        {
            seen.Clear();
            heading = Vector3.zero;
            stuckTimer = 0f;
            stuckStreak = 0;
            escapeUntil = 0f;
            roamUntil = 0f;
            stuckRef = transform.position;
            Current = Action.Idle;
            Reason = "idle";
            Decisions = Evasions = EvasiveJumps = EvasiveSlides = StuckEvents = ThreatsNoticed = ThreatsMissed = 0;
            LedgeAvoids = 0;
            SweepSlides = SweepSlidesTooSlow = SweepCrouches = 0;
            EdgeGuardBrakes = AirCorrections = SlideRunoutRefusals = EscapeRedirects = ZoneEvasions = 0;
            zoneSeen.Clear(); hasGrounded = false;
            nav?.Reset();
            nav?.ResetCounters();
        }

        bool SelfAlive => agent != null ? agent.Alive : director != null && !director.humanHealth.IsDefeated;

        void Update()
        {
            if (director == null || input == null) return;
            input.TurnRateDegrees = director.config.turnRateDegrees;
            if (!SelfAlive || !motor.enabled || !motor.InputEnabled || motor.IsKnockedDown || !director.BrainsActive)
            {
                input.Clear();
                heading = Vector3.zero;
                Current = Action.Idle;
                Reason = !SelfAlive ? "eliminated" : motor.IsKnockedDown ? "knocked down" : "waiting (phase)";
                stuckTimer = 0f;
                return;
            }
            float dt = Time.deltaTime;
            if (dt <= 0f) return; // frozen (resolve / intermission / pause)
            UpdateStuck(dt);
            if (L02) { nav.Tick(transform.position, dt); TickSweepJump(transform.position); GuardTraversal(transform.position); RegulateBounceFlight(); }
            decisionTimer -= dt;
            if (decisionTimer <= 0f)
            {
                decisionTimer = traits.decisionInterval * (0.85f + 0.3f * (float)rng.NextDouble());
                Decide();
            }
        }

        // ---------------- perception ----------------

        void Perceive(Vector3 self)
        {
            threats.Clear();
            float now = Time.time;
            float aware2 = traits.awarenessRadius * traits.awarenessRadius;
            var cfg = director.config;
            var registry = director.registry;

            foreach (var h in registry.ActiveHazards)
            {
                if (h == null || !h.IsActive || h.Flight == null) continue;
                var p = h.transform.position;
                var flat = p - self; flat.y = 0f;
                if (flat.sqrMagnitude > aware2) continue;
                var s = Remember(h, h.Flight, now, p);
                if (s.missed || now - s.firstSeen < traits.reactionDelay) continue;
                var def = h.definition;
                Vector3 vel = s.hasLast && now - s.lastTime > 1e-3f ? (p - s.lastPos) / (now - s.lastTime) : h.Flight.Direction * (def != null ? def.speed : 4f);
                s.lastPos = p; s.lastTime = now; s.hasLast = true;
                float size = def != null ? def.size : 0.55f;
                bool homing = def != null && def.steering == HazardSteering.BoundedHoming;
                threats.Add(new Threat
                {
                    pos = p, vel = vel, kind = def != null ? def.kind : HazardKind.Cube, homing = homing,
                    radius = motor.tuning.playerRadius + size * 0.5f + 0.25f + (homing ? cfg.homingUncertaintyMargin : 0f),
                    halfHeight = size * 0.5f,
                });
            }

            // Cannon telegraphs: only a live aim line that visibly points at this contestant (observable, not a schedule).
            foreach (var w in registry.ActiveWarnings)
            {
                if (w == null || !w.IsActive || !w.HasLiveAim) continue;
                var to = w.AimTo;
                var me = self + Vector3.up * 1.0f;
                if ((to - me).sqrMagnitude > 1.4f * 1.4f) continue;
                var from = w.AimFrom;
                var flat = from - self; flat.y = 0f;
                if (flat.sqrMagnitude > aware2 * 1.5f) continue;
                var s = Remember(w, w.Definition, now, from);
                if (s.missed || now - s.firstSeen < traits.reactionDelay) continue;
                var def = w.Definition;
                threats.Add(new Threat
                {
                    telegraph = true, aimFrom = from, aimTo = to, pos = from, kind = def != null ? def.kind : HazardKind.Cube,
                    homing = def != null && def.steering == HazardSteering.BoundedHoming,
                    radius = motor.tuning.playerRadius + (def != null ? def.size * 0.5f : 0.3f) + 0.4f,
                });
            }

            // TNC-NPC-003: observable moving course hazards: sweeper arms (nearest point of the arm, tangential velocity) and tumble cubes.
            var lv = director.Level02;
            if (lv != null && lv.RootActive)
            {
                foreach (var arm in lv.Arms)
                {
                    var p = ClosestOnSegment(self, arm.pivot, arm.tip);
                    p.y = arm.centerY;
                    var flat = p - self; flat.y = 0f;
                    if (flat.sqrMagnitude > aware2) continue;
                    var s = Remember(arm.key, arm.key, now, p);
                    if (s.missed || now - s.firstSeen < traits.reactionDelay) continue;
                    threats.Add(new Threat
                    {
                        pos = p, vel = Vector3.Cross(arm.omega, p - arm.pivot), kind = HazardKind.Cube,
                        radius = motor.tuning.playerRadius + arm.radius + 0.25f, halfHeight = arm.halfHeight,
                    });
                }
                foreach (var cube in lv.Cubes)
                {
                    var flat = cube.pos - self; flat.y = 0f;
                    if (flat.sqrMagnitude > aware2) continue;
                    var s = Remember(cube.key, cube.key, now, cube.pos);
                    if (s.missed || now - s.firstSeen < traits.reactionDelay) continue;
                    threats.Add(new Threat
                    {
                        pos = cube.pos, vel = cube.vel, kind = HazardKind.Cube,
                        radius = motor.tuning.playerRadius + cube.halfSize + 0.3f, halfHeight = cube.halfSize,
                    });
                }
            }

            // TNC-NPC-006 GD-20/21: visible timed-hazard zones (H09 gates, H10 tiles), with the same reaction delay and per-sighting
            // miss chance as every other threat (a new telegraph state is a new sighting).
            zoneThreats.Clear();
            if (lv != null && lv.RootActive)
            {
                foreach (var z in lv.Zones)
                {
                    var flat = z.center - self; flat.y = 0f;
                    float reach = traits.awarenessRadius + Mathf.Max(z.halfExtents.x, z.halfExtents.z);
                    if (flat.sqrMagnitude > reach * reach) continue;
                    long k = ((long)z.piece.GetInstanceID() << 12) ^ ((long)z.zoneId << 4) ^ (long)z.state;
                    if (!zoneSeen.TryGetValue(k, out var zs))
                    {
                        bool missed = rng.NextDouble() < traits.missChance;
                        zs = new Vector2(now, missed ? 1f : 0f);
                        zoneSeen[k] = zs;
                        if (missed) ThreatsMissed++; else ThreatsNoticed++;
                    }
                    if (zs.y > 0.5f || now - zs.x < traits.reactionDelay) continue;
                    zoneThreats.Add(z);
                }
                if (zoneSeen.Count > 512) zoneSeen.Clear();
            }

            // Forget threats that are gone (pooled objects are re-keyed by their flight / definition).
            stale.Clear();
            foreach (var kv in seen)
            {
                if (kv.Key is Hazard hz) { if (hz == null || !hz.IsActive) stale.Add(kv.Key); }
                else if (kv.Key is HazardWarning hw) { if (hw == null || !hw.IsActive) stale.Add(kv.Key); }
                else if (kv.Key == null || (kv.Key is Component comp && !comp.gameObject.activeInHierarchy)) stale.Add(kv.Key);
            }
            foreach (var k in stale) seen.Remove(k);
        }

        Seen Remember(Object key, object identity, float now, Vector3 pos)
        {
            if (!seen.TryGetValue(key, out var s) || !ReferenceEquals(s.flightOrWarningKey, identity))
            {
                s = new Seen { flightOrWarningKey = identity, firstSeen = now, missed = rng.NextDouble() < traits.missChance };
                seen[key] = s;
                if (s.missed) ThreatsMissed++; else ThreatsNoticed++;
            }
            return s;
        }

        // ---------------- decision ----------------

        void Decide()
        {
            Decisions++;
            var cfg = director.config;
            var self = transform.position;
            Perceive(self);

            if (Time.time < escapeUntil)
            {
                SetHeading(escapeDir, 1f);
                Current = Action.Escape;
                Reason = $"stuck → escape (#{stuckStreak})";
                return;
            }

            bool intro = director.IsIntro;
            bool l02 = L02;
            float arriveDist = 2.5f;
            Vector3? goal = l02 ? nav.Goal(self, personalOffset, out arriveDist) : director.ObjectiveTargetFor(this, agent, self, personalOffset);
            Action goalAction = Action.Objective;
            if (!goal.HasValue)
            {
                if (Time.time >= roamUntil || (roamPoint - self).sqrMagnitude < 1f) PickRoamPoint();
                goal = roamPoint;
                goalAction = Action.Roam;
            }

            float runSpeed = Mathf.Max(1f, motor.EffectiveMoveSpeed);
            float sprintSpeed = motor.feel != null && motor.feel.sprintEnabled ? Mathf.Max(runSpeed, motor.feel.sprintSpeed) : runSpeed;
            float risk = traits.riskTolerance;
            float avoidW = traits.hazardAvoidance * (1.3f - risk);

            float bestScore = float.NegativeInfinity, bestDanger = 0f, bestTtc = float.PositiveInfinity;
            Vector3 best = Vector3.zero;
            float baseDanger = Danger(self, Vector3.zero, 0f, out float stayTtc);
            LastUrgency = stayTtc;

            Vector3 toGoal = goal.Value - self; toGoal.y = 0f;
            float goalDist = toGoal.magnitude;
            Vector3 goalDir = goalDist > 1e-3f ? toGoal / goalDist : Vector3.zero;
            float arrive = Mathf.Clamp01(goalDist / Mathf.Max(0.25f, arriveDist)); // near the goal, standing still is fine
            lastGoalDir = goalDir;
            if (l02 && goalDir != Vector3.zero && nav.JumpCommitted(self))
            {
                // TNC-NPC-005: a committed jump line (take-off run-up or the hop itself): straight at the node, same speed rules.
                // TNC-A7: in a bounce flight, stop pushing once over the landing (air control would carry the body past it).
                if (!nav.InBounceFlight) SetHeading(goalDir, 1f); // TNC-A7 CAND2: in a bounce flight RegulateBounceFlight steers every frame
                if (nav.NoSprint) input.ReleaseSprint(); else input.HoldSprint(traits.decisionInterval * 1.6f);
                Current = goalAction;
                Reason = "jump line";
                return;
            }
            float attract = l02 ? 1.7f : 1f;   // TEMP: route following must beat noise and separation on narrow courses
            bool dig = l02 && nav.DigMode;                       // TNC-NPC-007 Treasure Dig: crowded but no lethal ledges
            bool probeLedges = l02 && !nav.EdgeAllowed && !dig;
            float wallW = dig ? 0.6f : 1.5f, sepW = dig ? 0.35f : l02 && nav.OnDeck ? 0.25f : 1f; // P0-B F2: no crowd-push toward a deck's open end
            bool onWarning = l02 && director.GroundBelow(self + Vector3.up * 0.5f, 1.2f, out var underFoot) && underFoot != null && underFoot.IsWarning;

            for (int i = -1; i < Directions.Length; i++)
            {
                Vector3 d = i < 0 ? Vector3.zero : Directions[i];
                float speed = i < 0 ? 0f : (baseDanger > 0.05f ? sprintSpeed : runSpeed);
                float danger, ttc;
                if (i < 0) { danger = baseDanger; ttc = stayTtc; }
                else danger = Danger(self, d, speed, out ttc);
                float score = -danger * avoidW * 4f;
                if (i >= 0)
                {
                    score += traits.objectiveAttraction * attract * Vector3.Dot(d, goalDir) * (goalAction == Action.Objective ? 1f : 0.5f) * arrive;
                    if (probeLedges) score -= LedgePenalty(self, d, onWarning);
                    score += traits.directionPersistence * Mathf.Max(0f, Vector3.Dot(d, heading)) * 0.6f;
                    score -= WallPenalty(self, d) * wallW;
                    score -= Separation(self, d) * traits.separationWeight * sepW;
                }
                else
                {
                    score += 0.15f * (1f - arrive) - 0.05f; // mild preference to keep moving unless arrived
                    if (l02 && (nav.Urgent || onWarning)) score -= 1.5f; // never freeze on a collapsing floor
                }
                score += traits.decisionNoise * (float)(rng.NextDouble() * 2.0 - 1.0);
                if (score > bestScore) { bestScore = score; best = d; bestDanger = danger; bestTtc = ttc; }
            }

            bool threatened = baseDanger > 0.05f;
            float magnitude = best == Vector3.zero ? 0f : (intro && !threatened ? 0.55f : 1f);
            if (l02 && nav.Careful && !threatened) magnitude = Mathf.Min(magnitude, 0.6f);
            SetHeading(best, magnitude);

            // Sprint: to get out of danger, or to cover distance (Daredevils and Opportunists more often).
            if (l02 && nav.NoSprint) input.ReleaseSprint(); // TNC-NPC-005: a stepping-stone hop is taken at run speed
            else if (l02 && nav.Careful && !threatened) input.ReleaseSprint();
            else if (magnitude > 0f && (l02 && nav.WantsSprint || threatened && traits.sprintPreference > 0.25f || !intro && goalDist > 5f && rng.NextDouble() < traits.sprintPreference))
                input.HoldSprint(traits.decisionInterval * 1.6f);
            else input.ReleaseSprint();

            if (threatened)
            {
                Evasions++;
                Current = Action.Evade;
                Reason = $"evade {ThreatName()} ttc {(float.IsInfinity(stayTtc) ? "-" : stayTtc.ToString("0.00"))}s → {(best == Vector3.zero ? "hold" : Compass(best))}";
                TryEvasiveAction(self, bestDanger, bestTtc);
            }
            else
            {
                Current = best == Vector3.zero ? Action.Hold : goalAction;
                string label = l02 ? "route " + nav.State : goalAction == Action.Objective ? director.ObjectiveLabel : "roam";
                Reason = best == Vector3.zero ? $"hold at {(l02 ? nav.State : goalAction == Action.Objective ? director.ObjectiveLabel : "roam point")}"
                       : $"{label} {goalDist:0.0}m → {Compass(best)}";
                // The odd flourish: a sprint slide or a hop (personality, not a scripted quota).
                bool flourishOk = !l02 || !nav.Careful && !nav.Waiting && !nav.EdgeAllowed;
                if (flourishOk && !intro && magnitude > 0f && goalDist > 4f && motor.Motion.sprinting && rng.NextDouble() < traits.slidePreference * 0.08)
                {
                    if (SlideRunoutSafe(self)) { input.PressCrouch(0.5f); EvasiveSlides++; } else SlideRunoutRefusals++;
                }
                else if (flourishOk && !intro && magnitude > 0f && rng.NextDouble() < traits.jumpPreference * 0.02) input.RequestJump("flourish");
            }
        }

        string ThreatName()
        {
            if (threats.Count == 0) return "threat";
            var t = threats[0];
            return (t.telegraph ? "aim:" : "") + t.kind;
        }

        /// <summary>
        /// Danger of moving along <paramref name="dir"/> at <paramref name="speed"/>: straight-line prediction of every noticed
        /// hazard over the horizon (homing ones with a wider margin), plus the aim line of telegraphs pointed at this contestant.
        /// Earlier collisions weigh more. <paramref name="ttc"/> = earliest predicted contact (∞ if none).
        /// </summary>
        float Danger(Vector3 self, Vector3 dir, float speed, out float ttc)
        {
            ttc = float.PositiveInfinity;
            float total = 0f;
            float horizon = director.config.predictionHorizon;
            float bodyMid = motor.tuning.playerHeight * 0.5f;
            float bodyHalf = motor.tuning.playerHeight * 0.5f;
            // TNC-NPC-006: timed-hazard zones (standing in / walking into a hot, warning or telegraphed region).
            foreach (var z in zoneThreats)
            {
                for (int k = 0; k <= 6; k++)
                {
                    float tt = horizon * k / 6f;
                    var mp = self + dir * speed * tt;
                    if (!z.Contains(mp, motor.tuning.playerRadius)) continue;
                    float w;
                    switch (z.state)
                    {
                        case DangerState.Hot: w = z.crouchPasses ? 0.5f : 1.3f; break;
                        case DangerState.Imminent: w = z.crouchPasses ? 0.3f : (tt <= 1.0f ? 1.0f : 0.5f); break;
                        case DangerState.Recovering: w = 0.3f; break;
                        default: w = tt >= 0.4f || speed <= 0.01f ? 0.3f : 0.1f; break; // telegraph: don't linger
                    }
                    total += w * (1f - (tt / Mathf.Max(0.01f, horizon)) * 0.5f);
                    if (z.state >= DangerState.Imminent && z.state != DangerState.Recovering && tt < ttc) ttc = tt;
                    break;
                }
            }
            foreach (var t in threats)
            {
                if (t.telegraph)
                {
                    // The shot will travel the aim line: staying on it (or near the aimed point) is the danger.
                    var me = self + dir * speed * 0.55f;
                    var a = t.aimFrom; a.y = 0f; var b = t.aimTo; b.y = 0f; me.y = 0f;
                    float dLine = DistanceToSegment(me, a, b + (b - a).normalized * 3f);
                    if (dLine < t.radius) total += 0.6f * (1f - dLine / t.radius);
                    continue;
                }
                for (int k = 1; k <= 6; k++)
                {
                    float tt = horizon * k / 6f;
                    var hp = t.pos + t.vel * tt;
                    var mp = self + dir * speed * tt;
                    // vertical overlap with the standing body
                    if (Mathf.Abs(hp.y - (mp.y + bodyMid)) > bodyHalf + t.halfHeight) continue;
                    var dxz = hp - mp; dxz.y = 0f;
                    float d = dxz.magnitude;
                    if (d >= t.radius) continue;
                    float w = 1f - (tt / horizon) * 0.6f;
                    total += (1f - d / t.radius) * w;
                    if (tt < ttc) ttc = tt;
                    break;
                }
            }
            return total;
        }

        static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            float l2 = ab.sqrMagnitude;
            if (l2 < 1e-6f) return (p - a).magnitude;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / l2);
            return (p - (a + ab * t)).magnitude;
        }

        float WallPenalty(Vector3 self, Vector3 d)
        {
            if (L02)
            {
                var door = nav.Target != null && nav.Target.kind == L02NodeKind.Door && nav.Target.door != null ? nav.Target.door.transform : null;
                return director.ObstacleAhead(self, d, 1.4f, motor, door) ? 1.2f : 0f; // Level 02: real walls only; the chosen door is to be touched
            }
            float R = director.ArenaRadius - director.config.wallMargin;
            var end = self + d * 1.8f; end.y = 0f;
            var c = director.ArenaCenter; c.y = 0f;
            float over = (end - c).magnitude - R;
            float pen = over > 0f ? 1f + over : 0f;
            // Solid obstacles (cannon housings, props): a short knee-height probe that ignores contestants and triggers.
            if (director.ObstacleAhead(self, d, 1.4f, motor)) pen += 1.2f;
            return pen;
        }

        /// <summary>
        /// TNC-NPC-003 DR-05: timing a jump over a low sweeper arm. Each frame (decisions are too coarse for a 0.2 s window) the
        /// contestant measures each nearby arm's bearing and angular speed from what it sees (two observations), predicts when the arm
        /// reaches it, and jumps at its personal lead time. Once per arm pass it decides whether it will jump at all (Rookies and
        /// distracted contestants sometimes don't). The V1 jump (0.65 m) clears the 0.59 m arm only if timed.
        /// </summary>
        void TickSweepJump(Vector3 self)
        {
            var lv = director.Level02;
            if (lv == null || !motor.IsGrounded || Time.time - lastSweepJump < 0.55f) return;
            float now = Time.time;
            foreach (var arm in lv.Arms)
            {
                var rel = self - arm.pivot; rel.y = 0f;
                float r = rel.magnitude;
                float reach = Vector3.Distance(new Vector3(arm.tip.x, 0f, arm.tip.z), new Vector3(arm.pivot.x, 0f, arm.pivot.z));
                if (r > reach + 0.5f || r < 0.9f) continue;
                var armDir = arm.tip - arm.pivot;
                float armB = Mathf.Atan2(armDir.x, armDir.z) * Mathf.Rad2Deg;
                float selfB = Mathf.Atan2(rel.x, rel.z) * Mathf.Rad2Deg;
                if (!armObs.TryGetValue(arm.key, out var o)) { armObs[arm.key] = new Vector2(armB, now); continue; }
                armObs[arm.key] = new Vector2(armB, now);
                float odt = now - o.y;
                if (odt < 1e-4f || odt > 0.5f) continue;
                float w = Mathf.DeltaAngle(o.x, armB) / odt;     // measured deg/s
                if (Mathf.Abs(w) < 5f) continue;
                float diff = Mathf.DeltaAngle(armB, selfB);
                float t = diff / w;                               // seconds until the arm's centreline reaches us
                float bodyT = (motor.tuning.playerRadius + 0.3f) / Mathf.Max(0.5f, r) * Mathf.Rad2Deg / Mathf.Abs(w);
                float tEdge = t - bodyT;
                if (t < -bodyT || tEdge > 0.8f) { armDecision.Remove(arm.key); continue; } // passed or far: next pass decides again
                if (!armDecision.TryGetValue(arm.key, out var dec))
                {
                    // TNC-FINAL-001 (FINAL-BUG-002): miss weight 3.0 → 1.5. With 3.0 a Rookie (missChance 0.12–0.25) ducked/jumped a clearly
                    // visible sweeper arm on only 6–30 % of passes; now ~45–55 % (still error-prone, no longer near-certain to fail).
                    double p = 0.62 + traits.jumpPreference * 0.35 - traits.missChance * 1.5;
                    dec = rng.NextDouble() < p ? 1 : -1;
                    armDecision[arm.key] = dec;
                    if (dec < 0) SweepJumpsSkipped++;
                }
                // TNC-NPC-004: a HIGH arm (its bottom above the slide capsule) is slid under, not jumped (a jump lifts the body into it).
                float slideTop = motor.feel != null ? motor.feel.slideHeight : 0.9f;
                bool highArm = arm.centerY - arm.halfHeight - self.y > slideTop + 0.05f;
                if (highArm)
                {
                    var v0 = motor.Velocity; v0.y = 0f;
                    float minSlide0 = motor.feel != null ? motor.feel.slideEntryMinSpeed : 5f;
                    // TNC-NPC-005: a crouch (too slow to slide) needs the capsule to come down first: start it earlier than a slide.
                    float lead = v0.magnitude >= minSlide0 ? sweepLead + 0.25f : sweepLead + 0.5f;
                    if (dec > 0 && tEdge <= lead)
                    {
                        var v = motor.Velocity; v.y = 0f;
                        float minSlide = motor.feel != null ? motor.feel.slideEntryMinSpeed : 5f;
                        if (v.magnitude >= minSlide && !SlideRunoutSafe(self))
                        {
                            // TNC-NPC-006 GD-19: a slide here would carry over the rim: brake toward the hub, then duck (the motor
                            // still decides slide vs crouch from the speed at the press, the same rule as the human's C key).
                            SlideRunoutRefusals++;
                            var inward = arm.pivot - self; inward.y = 0f;
                            if (inward.sqrMagnitude > 1e-4f) input.SetWish(inward.normalized, 0.4f);
                            input.ReleaseSprint();
                            input.PressCrouch(Mathf.Clamp(2f * bodyT + 0.8f, 0.9f, 2.0f));
                            SweepCrouches++;
                        }
                        else if (v.magnitude >= minSlide) { input.PressCrouch(0.8f); EvasiveSlides++; SweepSlides++; }
                        else
                        {
                            // TNC-NPC-005: too slow to slide: crouch under it instead (crouch capsule 1.2 m < high-arm bottom 1.3 m),
                            // held until the arm has passed. Same rule as the human's C key.
                            SweepSlidesTooSlow++;
                            input.PressCrouch(Mathf.Clamp(2f * bodyT + 0.8f, 0.9f, 2.0f));
                            SweepCrouches++;
                        }
                        lastSweepJump = now;
                        armDecision[arm.key] = -1;
                        break;
                    }
                    continue;
                }
                if (dec > 0 && tEdge <= sweepLead)
                {
                    // TNC-NPC-006 GD-19: the jump is needed (the arm is coming); if the current momentum would land past the rim,
                    // steer the jump back toward the hub and drop the sprint (air control, as a player does).
                    var cfg6 = director.Level02Cfg;
                    if (cfg6 != null && cfg6.airGuard)
                    {
                        var v6 = motor.Velocity; v6.y = 0f;
                        var land = self + v6 * cfg6.jumpAirSeconds;
                        if (!director.FloorBelow(new Vector3(land.x, self.y + 1.6f, land.z), 3.4f, out _))
                        {
                            var inward = arm.pivot - self; inward.y = 0f;
                            if (inward.sqrMagnitude > 1e-4f) { input.SetWish(inward.normalized, 1f); heading = inward.normalized; }
                            input.ReleaseSprint();
                            AirCorrections++;
                        }
                    }
                    input.RequestJump("sweep");
                    EvasiveJumps++;
                    SweepJumps++;
                    lastSweepJump = now;
                    armDecision[arm.key] = -1;
                    break;
                }
            }
        }

        /// <summary>TNC-NPC-003: a heading that walks off an edge (pit, gap, collapsed or collapsing floor) is penalised.</summary>
        float LedgePenalty(Vector3 self, Vector3 d, bool standingOnWarning)
        {
            var cfg = director.Level02Cfg;
            if (cfg == null) return 0f;
            // Speed-aware: moving fast toward an edge needs more room to stop (V1 momentum).
            var vel = motor.Velocity; vel.y = 0f;
            float reach = cfg.ledgeProbeDistance + Mathf.Max(0f, Vector3.Dot(vel, d)) * 0.22f;
            // TNC-NPC-006 GD-19: seam-tolerant probe from 1.6 m (the 0.6 m ray fell through the 3 cm tile seam under every Door
            // Gauntlet door row and missed rising ramps: a heading through a door scored as a ledge, so nobody opened a real door).
            // TNC-A7: + reach in height and depth so a 45° ramp ahead still reads as floor (see Supported).
            var probe = self + d * reach + Vector3.up * (1.6f + reach);
            if (!director.FloorBelow(probe, 3.4f + reach, out var floor))
            {
                LedgeAvoids++;
                return cfg.ledgePenalty;
            }
            return floor != null && floor.IsWarning && !standingOnWarning ? cfg.ledgePenalty * 0.25f : 0f;
        }

        // ---------------- TNC-NPC-006 GD-19 traversal safety ----------------

        /// <summary>Floor at <paramref name="dist"/> along <paramref name="dir"/>: a ray from 1.6 m above the feet down to 1.8 m below them,
        /// so a step or a rising ramp counts as floor (a 0.6 m origin starts below an uphill surface and misses it: the guard then braked
        /// on every ramp — found in S101, Tumble Ramp → raised Door Gauntlet).</summary>
        // TNC-A7: the origin also rises with the probe distance (1.6 m + dist), so a 45° ramp (surface +dist ahead) still reads as floor:
        // with a fixed 1.6 m origin the ray started INSIDE the A7 R1 45° ramp from 2 m out and the guard braked every uphill step
        // (82 brakes, 0/10 finishers in the R1 journeys). Depth grows by the same amount (still 1.8 m below the feet).
        bool Supported(Vector3 self, Vector3 dir, float dist) =>
            director.FloorBelow(self + dir * dist + Vector3.up * (1.6f + dist), 3.4f + dist, out var f) && (f == null || !f.IsCollapsed);

        /// <summary>A slide needs floor along its run-out (≈ 0.55 s of the current speed, 2–5 m).</summary>
        bool SlideRunoutSafe(Vector3 self)
        {
            var cfg = director.Level02Cfg;
            if (!L02 || cfg == null || !cfg.slideRunoutCheck) return true;
            var v = motor.Velocity; v.y = 0f;
            float sp = v.magnitude;
            if (sp < 0.5f) return true;
            var d = v / sp;
            float run = Mathf.Clamp(sp * 0.55f, 2f, 5f);
            for (float x = 1f; x <= run + 0.01f; x += 1f) if (!Supported(self, d, x)) return false;
            return true;
        }

        /// <summary>The supported heading closest to <paramref name="want"/> (12 directions, floor at <paramref name="dist"/>), or zero.</summary>
        Vector3 SupportedHeading(Vector3 self, Vector3 want, float dist)
        {
            Vector3 best = Vector3.zero; float bestDot = -2f;
            foreach (var d in Directions)
            {
                float dot = want.sqrMagnitude > 1e-4f ? Vector3.Dot(d, want) : 0f;
                if (dot <= bestDot) continue;
                if (!Supported(self, d, dist)) continue;
                bestDot = dot; best = d;
            }
            return best;
        }

        Vector3 SupportedEscape(Vector3 self, Vector3 dir)
        {
            if (Supported(self, dir, 2f)) return dir;
            var alt = SupportedHeading(self, dir, 2f);
            EscapeRedirects++;
            return alt.sqrMagnitude > 1e-4f ? alt : -dir;
        }

        /// <summary>
        /// Every frame on a course (decisions are 0.1–0.3 s apart; at 6–9 m/s a contestant covers 2–3 m between them):
        /// <list type="bullet">
        /// <item>grounded: if the predicted stopping point (margin + speed × look-ahead) has no floor, brake or turn to the supported
        /// heading closest to the route (what a player does on seeing the edge). Exempt: platform legs and jumps (EdgeAllowed);
        /// on a committed jump run-up only a short side check (the take-off itself validates the landing).</item>
        /// <item>airborne (not a committed route jump, not a platform leg): if the predicted landing has no floor, steer back toward the
        /// last footing (air control) and drop the sprint.</item>
        /// <item>ceiling press zones (H09 Ceiling variant): crouch while inside a warning / hot press.</item>
        /// </list>
        /// The body is never moved, and knock-backs are untouched (a knocked-down contestant has no input at all).
        /// </summary>
        void GuardTraversal(Vector3 self)
        {
            var cfg = director.Level02Cfg;
            if (cfg == null) return;
            var v = motor.Velocity; v.y = 0f;
            float sp = v.magnitude;
            if (motor.IsGrounded)
            {
                lastGroundedPos = self; lastGroundY = self.y; hasGrounded = true;
                foreach (var z in zoneThreats)
                    if (z.crouchPasses && z.state >= DangerState.Imminent && z.state != DangerState.Recovering && z.Contains(self + v * 0.35f, motor.tuning.playerRadius)) { input.PressCrouch(0.5f); break; }
                if (!cfg.edgeGuard || nav.EdgeAllowed) return;
                var tk = nav.Target != null ? nav.Target.kind : L02NodeKind.Waypoint;
                // TNC-NPC-007 P0-B F1: the guard stays ON while standing on a deck (motor velocity is deck-relative and the probe sees the
                // deck's collider), so a rider can no longer walk off the open end; it is skipped only in the boarding transit itself.
                if (tk == L02NodeKind.PlatformRide && !nav.OnDeck || tk == L02NodeKind.PlatformBoard && nav.Waiting) return;
                bool runUp = nav.JumpCommitted(self);
                if (sp < 1.2f) return; // nearly stationary (a crowd at a door, a hold): nobody runs off an edge at walking-pace zero
                Vector3 dir = v / sp;
                float reach = runUp ? 0.55f : cfg.edgeGuardMargin + sp * cfg.edgeGuardLookahead;
                if (Supported(self, dir, reach)) return;
                EdgeGuardBrakes++;
                var safe = SupportedHeading(self, lastGoalDir.sqrMagnitude > 1e-4f ? lastGoalDir : -dir, Mathf.Max(0.8f, reach * 0.7f));
                input.ReleaseSprint();
                if (safe.sqrMagnitude > 1e-4f) { input.SetWish(safe, 0.6f); heading = safe; }
                else { input.SetWish(-dir, 0.5f); heading = -dir; }
                return;
            }
            if (!cfg.airGuard || !hasGrounded || nav.EdgeAllowed && !(input.LastJumpWhy == "sweep" || input.LastJumpWhy == "evade" || input.LastJumpWhy == "flourish") || nav.JumpCommitted(self)) return;
            float vy = motor.Velocity.y, g = 20f;
            float h = Mathf.Max(0f, self.y - lastGroundY);
            float t = (vy + Mathf.Sqrt(Mathf.Max(0f, vy * vy + 2f * g * h))) / g;
            var land = self + v * t;
            if (director.FloorBelow(new Vector3(land.x, self.y + 1.5f, land.z), h + 3.5f, out _)) return;
            var back = lastGroundedPos - self; back.y = 0f;
            if (back.sqrMagnitude < 1e-4f) return;
            AirCorrections++;
            input.SetWish(back.normalized, 1f);
            heading = back.normalized;
            input.ReleaseSprint();
        }

        static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a; ab.y = 0f;
            var ap = p - a; ap.y = 0f;
            float l2 = ab.sqrMagnitude;
            float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / l2);
            return a + ab * t;
        }

        float Separation(Vector3 self, Vector3 d)
        {
            float pen = 0f;
            float sep = director.config.separationDistance;
            var list = director.LivingPositions;
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i] - self; o.y = 0f;
                float dist = o.magnitude;
                if (dist < 1e-3f || dist > sep * 1.5f) continue; // self, or far
                float toward = Vector3.Dot(d, o / dist);
                if (toward <= 0f) continue;
                pen += toward * (1f - dist / (sep * 1.5f));
            }
            return pen;
        }

        void TryEvasiveAction(Vector3 self, float danger, float ttc)
        {
            if (danger < 0.15f || ttc > 0.55f) return;
            // TNC-NPC-003: a slide or a running jump carries momentum; never toward an edge (pit, gap, collapsed floor). Ducking stays allowed.
            bool edgeAhead = false;
            if (L02)
            {
                var v = motor.Velocity; v.y = 0f;
                var along = v.sqrMagnitude > 0.25f ? v.normalized : heading;
                edgeAhead = along.sqrMagnitude > 1e-4f && !director.FloorBelow(self + along * 2f + Vector3.up * 1.6f, 3.4f, out _);
            }
            // Pick the most urgent non-telegraph threat and compare its height to the body.
            Threat? urgent = null;
            foreach (var t in threats) if (!t.telegraph && (urgent == null || (t.pos - self).sqrMagnitude < (urgent.Value.pos - self).sqrMagnitude)) urgent = t;
            if (urgent == null) return;
            float above = urgent.Value.pos.y - self.y;
            float bottom = above - urgent.Value.halfHeight;
            float top = above + urgent.Value.halfHeight;
            float slideTop = motor.feel != null ? motor.feel.slideHeight : 0.9f;
            if (!edgeAhead && bottom > slideTop + 0.05f && motor.Motion.sprinting && rng.NextDouble() < 0.35 + traits.slidePreference && SlideRunoutSafe(self))
            {
                input.PressCrouch(0.55f); // sprint + crouch = slide under it (V1 rules decide if it is legal)
                EvasiveSlides++;
                Reason += " +slide";
            }
            else if (!edgeAhead && top < 1.0f && rng.NextDouble() < 0.3 + traits.jumpPreference)
            {
                input.RequestJump("evade");
                EvasiveJumps++;
                Reason += " +jump";
            }
            else if (bottom > (motor.feel != null ? motor.feel.crouchHeight : 1.2f) + 0.05f && rng.NextDouble() < 0.25 + traits.slidePreference * 0.5)
            {
                input.PressCrouch(0.45f); // crouch under (or slide if already sprinting)
                Reason += " +duck";
            }
        }

        /// <summary>TNC-A7 CAND2: a pad throws straight up, so the horizontal hop to the next landing is the contestant's own air control.
        /// Every frame of a bounce flight, aim the planar speed at (distance ÷ time left until the body is back at the landing's height):
        /// steer toward the landing, and steer AGAINST the motion to brake when faster than that (air steering never removes speed on its
        /// own). A human does the same by holding or releasing the stick. Observable inputs only (own velocity, the landing node).</summary>
        void RegulateBounceFlight()
        {
            if (!nav.InBounceFlight) return;
            var tn = nav.Target;
            if (tn == null) return;
            Vector3 self = transform.position, v = motor.Velocity;
            Vector3 to = tn.Position - self; float dy = to.y; to.y = 0f;
            float dist = to.magnitude;
            Vector3 planar = new Vector3(v.x, 0f, v.z);
            float g = Mathf.Max(1f, Mathf.Abs(motor.feel != null ? motor.feel.gravity : 20f));
            // time until y(t) = landing height on the way down: dy = vy t − g t²/2 → t = (vy + sqrt(vy² − 2 g dy)) / g
            float disc = v.y * v.y - 2f * g * dy;
            if (disc < 0f) { SetHeading(dist > 0.05f ? to / dist : Vector3.zero, dist > 0.3f ? 1f : 0f); return; } // apex below the landing: best effort
            float tLeft = Mathf.Max(0.05f, (v.y + Mathf.Sqrt(disc)) / g);
            float want = dist / tLeft;
            Vector3 dir = dist > 0.05f ? to / dist : Vector3.zero;
            float along = Vector3.Dot(planar, dir);
            Vector3 side = planar - dir * along;
            if (along > want + 0.4f || side.magnitude > 0.8f)
            {
                // too fast (or drifting sideways): push against the excess
                Vector3 excess = planar - dir * Mathf.Min(along, want);
                SetHeading(excess.sqrMagnitude > 1e-4f ? -excess.normalized : Vector3.zero, 1f);
            }
            else
            {
                float cap = Mathf.Max(1f, motor.EffectiveMoveSpeed);
                SetHeading(dir, Mathf.Clamp01(want / cap));
            }
            input.ReleaseSprint();
            BounceRegulations++;
        }

        /// <summary>QA: frames of regulated bounce flight (TNC-A7 CAND2).</summary>
        public int BounceRegulations { get; private set; }

        void SetHeading(Vector3 d, float magnitude)
        {
            heading = d;
            input.SetWish(d, magnitude);
        }

        void PickRoamPoint()
        {
            // TNC-NPC-007 Workstream E (purposeful Stage 3, not jitter): with no objective to pursue (Survival, or already
            // qualified) a contestant picks the most open, safest reachable spot among 8 candidates: away from predicted hazard
            // paths (the same Danger() the step scoring uses), away from other contestants (no clustering), not too far to walk.
            // Personality: cautious contestants weigh danger more, daring ones accept closer action (decision noise per contestant).
            float R = Mathf.Max(2f, director.ArenaRadius - director.config.wallMargin - 1.5f);
            var self = transform.position;
            Vector3 best = self; float bestScore = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Mathf.Sqrt((float)rng.NextDouble()) * R;
                var p = director.ArenaCenter + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r;
                p.y = self.y;
                float danger = Danger(p, Vector3.zero, 0f, out _);
                float crowd = 0f;
                foreach (var o in director.LivingPositions) { float d = (new Vector3(o.x, p.y, o.z) - p).magnitude; if (d > 0.3f && d < 4f) crowd += (4f - d) / 4f; }
                float walk = (p - self).magnitude / Mathf.Max(4f, R);
                float score = danger * (3f + 4f * traits.hazardAvoidance * (1f - traits.riskTolerance)) + crowd * (0.8f + traits.separationWeight) + walk * 0.6f
                              + traits.decisionNoise * (float)rng.NextDouble();
                if (score < bestScore) { bestScore = score; best = p; }
            }
            roamPoint = best;
            roamUntil = Time.time + 2.5f + (float)rng.NextDouble() * 3.5f;
        }

        void UpdateStuck(float dt)
        {
            if (input.WishMagnitude < 0.5f || motor.IsKnockedDown || L02 && nav.Waiting) { stuckTimer = 0f; stuckRef = transform.position; return; } // TNC-NPC-006: waiting at a gate is not being stuck
            stuckTimer += dt;
            if (stuckTimer < director.config.stuckWindow) return;
            var moved = transform.position - stuckRef; moved.y = 0f;
            if (moved.magnitude < director.config.stuckDistance && Time.time >= escapeUntil)
            {
                StuckEvents++;
                stuckStreak++;
                // Away from what blocked us: mostly back toward the open middle, with some randomness.
                var toCenter = director.ArenaCenter - transform.position; toCenter.y = 0f;
                if (L02)
                {
                    // Level 02: back toward the route, not the ART03 origin; a repeated stall re-finds the route.
                    toCenter = nav.Target != null ? nav.Target.Position - transform.position : Vector3.zero; toCenter.y = 0f;
                    if (stuckStreak >= 2) nav.RequestRelocalize();
                }
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                var rnd = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                escapeDir = (rnd + (toCenter.sqrMagnitude > 1e-3f ? toCenter.normalized * 0.8f : Vector3.zero) - heading * 0.8f).normalized;
                if (escapeDir.sqrMagnitude < 1e-3f) escapeDir = rnd;
                if (L02) escapeDir = SupportedEscape(transform.position, escapeDir); // TNC-NPC-006 GD-19: never escape off an edge
                escapeUntil = Time.time + director.config.escapeSeconds;
                if (stuckStreak >= 2) input.RequestJump("stuck");
                SetHeading(escapeDir, 1f);
            }
            else if (moved.magnitude >= director.config.stuckDistance) stuckStreak = 0;
            stuckTimer = 0f;
            stuckRef = transform.position;
        }

        static string Compass(Vector3 d)
        {
            float a = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
            string[] n = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            return n[Mathf.RoundToInt(a / 45f) % 8];
        }

        void OnDrawGizmos()
        {
            if (director == null || !director.config.showDebugGizmos) return;
            var p = transform.position + Vector3.up * 0.1f;
            Gizmos.color = Current == Action.Evade ? Color.red : Current == Action.Escape ? Color.magenta : Color.green;
            Gizmos.DrawLine(p, p + heading * 1.5f);
            Gizmos.color = new Color(1f, 0.6f, 0f, 0.5f);
            foreach (var t in threats) Gizmos.DrawWireSphere(t.telegraph ? t.aimTo : t.pos, t.radius * 0.5f);
        }
    }
}
