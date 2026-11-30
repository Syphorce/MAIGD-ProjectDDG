using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 DR-05: per-contestant route following for Level 02. It turns the editable <see cref="L02RouteNode"/> annotations into
    /// (a) a GOAL point for <see cref="ContestantBrain"/>'s utility scoring (which still avoids hazards, walls, ledges and other
    /// contestants) and (b) button requests (jump, sprint) on the same <see cref="AIMotorInput"/>. It never moves the body.
    /// <para>Everything it decides from is observable now: which gates are open, which floors are flashing, where a platform is and how
    /// fast it moves (measured, not its schedule), where the sweeper arms are and how fast they turn (measured), which doors are open,
    /// and which doors it saw bump somebody. It never reads the phase or collapse schedule.</para>
    /// Personality: route choice (risk), hesitation before advancing, waiting margins and jump timing noise come from the
    /// contestant's sampled traits, so two contestants at the same obstacle decide differently.
    /// </summary>
    public partial class ContestantNavigator
    {
        readonly ContestantBrain brain;
        readonly Transform self;
        readonly FirstPersonPlayerMotor motor;
        readonly AIMotorInput input;
        ContestantTraits traits;
        System.Random rng;
        ContestantDirector director;

        L02RouteNode target, from;
        float waitStart = -1f;
        float targetSince;
        float gateSeenOpenAt = -1f;
        int gateSeenModule = -1;
        bool relocalize = true;
        float edgeAllowedUntil;
        float lastJumpAt = -10f;
        /// <summary>TNC-A7: until this time the contestant is in a bounce-pad flight (steer exactly at the landing node).</summary>
        float bounceFlightUntil = -10f;
        /// <summary>TNC-A7 QA: bounce-pad launches taken by this navigator (route Bounce nodes only).</summary>
        public int BounceLaunches { get; private set; }
        /// <summary>TNC-A7: airborne after a bounce-pad launch (the brain stops pushing once over the landing).</summary>
        public bool InBounceFlight => Time.time < bounceFlightUntil && !motor.IsGrounded;
        readonly HashSet<CourseBumperDoor> knownFake = new HashSet<CourseBumperDoor>();
        readonly Dictionary<CourseBumperDoor, int> seenBumps = new Dictionary<CourseBumperDoor, int>();
        readonly Dictionary<CourseRotator, float> armAngle = new Dictionary<CourseRotator, float>();
        readonly Dictionary<CourseRotator, float> armOmega = new Dictionary<CourseRotator, float>();
        readonly Dictionary<CourseRotator, float> armSeenAt = new Dictionary<CourseRotator, float>();
        readonly Dictionary<CourseLinearMover, Vector3> moverLast = new Dictionary<CourseLinearMover, Vector3>();
        readonly Dictionary<CourseLinearMover, Vector3> moverVel = new Dictionary<CourseLinearMover, Vector3>();
        readonly Dictionary<CourseLinearMover, float> moverSeenAt = new Dictionary<CourseLinearMover, float>();
        float jumpNoise;
        // TNC-NPC-006 GD-19 / GD-20/21
        float jumpLockUntil;
        bool realign; float realignUntil;
        readonly HazardWatch watch = new HazardWatch();
        readonly List<DangerZone> zoneTmp = new List<DangerZone>(8);
        bool crouchThrough;

        // ---- outputs for the brain ----
        public string State { get; private set; } = "idle";
        public L02RouteNode Target => target;
        public bool WantsSprint { get; private set; }
        public bool Careful { get; private set; }
        public bool Waiting { get; private set; }
        public bool EdgeAllowed => Time.time < edgeAllowedUntil;
        public bool Urgent { get; private set; }

        // ---- metrics (DR-05 evidence) ----
        public int Jumps, PlatformBoards, PlatformAlights, SweeperWaits, SweeperCrossings, DoorTries, DoorFakesLearned, Relocalizations, RouteChoices;
        /// <summary>TNC-NPC-006: route jumps refused at take-off (not lined up / no floor at the predicted landing / post-reset lock), re-approaches,
        /// timed-hazard waits and crossings (H09 / H10), and hazard crossings started inside an observed window vs forced by the 15 s stall rule.</summary>
        public int TakeoffAborts, Realigns, HazardWaits, HazardCrossings, HazardForced;
        public string LastAbort { get; private set; } = "";
        public L02RouteNode From => from;
        /// <summary>Attempt start only (the TNC-NPC-006 counters survive transfers and resets, so a journey report sees them all).</summary>
        public void ResetCounters() { TakeoffAborts = Realigns = HazardWaits = HazardCrossings = HazardForced = 0; }
        public HazardWatch Watch => watch;
        public float WaitSeconds;
        public readonly List<string> ChoiceLog = new List<string>();

        public ContestantNavigator(ContestantBrain b, FirstPersonPlayerMotor m, AIMotorInput i)
        {
            brain = b; motor = m; input = i; self = m.transform;
        }

        public void Bind(ContestantDirector d, ContestantTraits t, int seed)
        {
            director = d; traits = t; rng = new System.Random(seed ^ 0x5eed);
            jumpNoise = (float)(rng.NextDouble() * 2.0 - 1.0);
        }

        public void Reset()
        {
            // TNC-FINAL-001: a fall reset keeps this course's route lessons; any other placement (run start, transfer) forgets them.
            if (!fallResetPending) { failedRoute.Clear(); lastBranch = null; }
            fallResetPending = false;
            target = from = null;
            relocalize = true;
            waitStart = -1f;
            gateSeenModule = -1;
            knownFake.Clear(); seenBumps.Clear(); armAngle.Clear(); armOmega.Clear(); armSeenAt.Clear(); moverLast.Clear(); moverVel.Clear(); moverSeenAt.Clear();
            Jumps = PlatformBoards = PlatformAlights = SweeperWaits = SweeperCrossings = DoorTries = DoorFakesLearned = Relocalizations = RouteChoices = 0;
            WaitSeconds = 0f;
            ChoiceLog.Clear();
            State = "idle";
            ResetForPlacement();
        }

        /// <summary>TNC-NPC-006: an explicit placement (transfer, reset, attempt start): no route jump for a moment, nothing half-learned.</summary>
        public void ResetForPlacement()
        {
            var cfg = director != null ? director.Level02Cfg : null;
            jumpLockUntil = Time.time + (cfg != null ? cfg.postResetJumpLock : 0.6f);
            realign = false;
            watch.Clear();
            if (cashTarget != null) DropCashTarget("placed / reset"); // Addendum 01: a reset never carries a cash detour along
        }

        /// <summary>TNC-NPC-005: a new course (stage): route, gate and hazard observations of the last one are dropped; per-attempt counters stay.</summary>
        void ForgetCourse()
        {
            target = from = null;
            relocalize = true;
            waitStart = -1f;
            gateSeenModule = -1;
            knownFake.Clear(); seenBumps.Clear(); armAngle.Clear(); armOmega.Clear(); armSeenAt.Clear(); moverLast.Clear(); moverVel.Clear(); moverSeenAt.Clear();
            watch.Clear(); realign = false;
            cashTarget = null; cashSince = -1f;
            failedRoute.Clear(); lastBranch = null; fallResetPending = false;
            State = "new course";
        }

        /// <summary>After a get-up, a fall, a transfer or a long stall: pick the route back up from where the body actually is.</summary>
        public void RequestRelocalize() => relocalize = true;

        Level02Controller Level => director != null ? director.Level02 : null;
        Level02Controller lastLevel;
        /// <summary>TNC-NPC-005: the current target is a run-speed hop (no sprint, whatever the brain prefers).</summary>
        public bool NoSprint => target != null && (target.kind == L02NodeKind.JumpGap && target.hop || target.kind == L02NodeKind.Bounce) // TNC-A7: bounce lanes at run speed
                                || Time.time < bounceFlightUntil;
        /// <summary>TNC-NPC-005: on a jump line (approaching a take-off node, or airborne just after one): steer exactly at the target,
        /// no avoidance / separation / noise (with the V2 air control, mid-air steering pushed contestants off the stones' sides).</summary>
        public bool JumpCommitted(Vector3 self) =>
            target != null && (!realign && target.kind == L02NodeKind.JumpGap && Flat(target.Position - self).magnitude < 3f
                               || !motor.IsGrounded && Time.time - lastJumpAt < 1.0f && from != null && from.kind == L02NodeKind.JumpGap
                               || target.kind == L02NodeKind.Bounce && Flat(target.Position - self).magnitude < 2.5f        // TNC-A7: onto the pad centre
                               || !motor.IsGrounded && Time.time < bounceFlightUntil);                                    // TNC-A7: pad flight

        // =====================================================================================================

        /// <summary>The goal for the brain's scoring this decision (null = no route here). <paramref name="arriveRadius"/> = stop distance.</summary>
        public Vector3? Goal(Vector3 pos, Vector3 personalOffset, out float arriveRadius)
        {
            arriveRadius = 1.5f;
            var lv = Level;
            if (lv == null || lv.AllNodes.Count == 0) return null;
            if (lv != lastLevel) { ForgetCourse(); lastLevel = lv; } // TNC-NPC-005: a new course (stage) - nothing learned on the last one applies
            Observe(pos);
            if (relocalize || target == null || target.module == null || NodeGone(target) && !target.module.Contains(pos)) Relocalize(pos);
            if (target == null) return null;
            if (Time.time - targetSince > 9f && !Waiting) { Relocalize(pos); targetSince = Time.time; }

            OnDeck = false;
            DigMode = false; // TNC-NPC-007: set again by TreasureDigGoal while a qualified contestant works the Treasure Dig
            Careful = target.kind == L02NodeKind.Narrow || from != null && from.kind == L02NodeKind.Narrow && target.kind != L02NodeKind.Hold;
            WantsSprint = false;
            Waiting = false;
            var mod = lv.ModuleAt(pos);
            Urgent = mod != null && (mod.CollapseWarning || mod.GateOpen && mod.collapses && mod.SequenceIndex < lv.FrontierIndex && SecondsSinceGate(mod) > HesitationSeconds() + 4f);

            if (lv.Free) // TNC-NPC-006 Addendum 01: continuous stage (no gates; collapse urgency; qualified pen; optional cash)
            {
                var cg = ContinuousGoal(lv, pos, personalOffset, ref arriveRadius);
                if (cg.HasValue) return cg;
                if (target == null) return null;
            }

            Vector3 tp = target.Position;
            float d = Flat(tp - pos).magnitude;
            bool reached = d <= target.radius && Mathf.Abs(tp.y - pos.y) < 1.8f;

            switch (target.kind)
            {
                case L02NodeKind.Hold:
                case L02NodeKind.Finish:
                    // TNC-NPC-007 F4 root cause: in a continuous stage an UNQUALIFIED contestant heading for the pen fell into the generic
                    // "final area" wait below: Waiting = true switched off the 9 s target timeout and the brain's stuck detection, and the
                    // spread goal (node + personal offset × 1.3 × radius) could lie OUTSIDE the qualify box (or in the wall/rail pocket beside
                    // it), so the contestant stood still forever without qualifying. Now it keeps moving to a point clamped INSIDE the box.
                    if (lv.Free && !IsQualified && target.kind == L02NodeKind.Finish && target.module != null && target.module.qualifyZone != null)
                        return PenEntryGoal(target, pos, personalOffset, out arriveRadius);
                    if (reached || d < target.radius * 2.5f)
                    {
                        if (CanAdvanceFrom(target, pos)) { Advance(pos); break; }
                        Waiting = true;
                        State = target.kind == L02NodeKind.Finish ? "final area" : "hold: wait for the gate";
                        arriveRadius = 0.6f;
                        return tp + personalOffset * Mathf.Max(0.5f, target.radius * 1.3f); // spread over the hold area (less packing)
                    }
                    break;
                case L02NodeKind.PlatformBoard:
                    // Once waiting has started the contestant waits a step BACK from the node: keep waiting while near it
                    // (QA diagnosis: re-approaching the edge node at speed between decisions carried contestants over the edge).
                    if (reached || waitStart >= 0f && d < 2.5f) return WaitForPlatform(pos, out arriveRadius);
                    if (d < 3f) Careful = true; // approach the edge at a walk
                    break;
                case L02NodeKind.PlatformRide:
                    if (reached || motor.IsGrounded && OnMover(target.mover, pos)) return RidePlatform(pos, out arriveRadius);
                    break; // TNC-NPC-007 F4: no edge-guard exemption while chasing a deck; Tick() aborts a missed boarding
                case L02NodeKind.SweeperCross:
                    if (reached || waitStart >= 0f && d < 2.5f) return WaitForSweeper(pos, out arriveRadius);
                    break;
                case L02NodeKind.JumpGap:
                    WantsSprint = !target.hop && d < 7f; // TNC-NPC-005: hops are taken at run speed
                    // TNC-NPC-006 GD-19: line up behind the take-off node first (a diagonal run-up carried contestants off the stones' sides).
                    // TNC-FINAL-001 (FINAL-BUG-002): the line-up is for jumps across a real gap; a hurdle on solid floor is jumped from any
                    // reasonable angle (R1 Slide Gate losers spent their time re-lining up at the hurdles until the floor dropped).
                    if (!realign && !Urgent && d < 4f && d > 0.6f && GapJump(target) && Misaligned(pos)) BeginRealign("approach not lined up");
                    if (realign)
                    {
                        var ap = ApproachPoint();
                        if (Flat(ap - pos).magnitude < 0.6f || Time.time > realignUntil) realign = false;
                        else { State = "line up: " + target.nodeId; arriveRadius = 0.35f; WantsSprint = false; return ap; }
                    }
                    if (d <= director.Level02Cfg.jumpTakeoffDistance * (1f + 0.35f * jumpNoise * (0.4f + traits.missChance * 6f)) && motor.IsGrounded)
                    {
                        if (TakeoffOk(pos)) { Jump(target.hop ? "hop" : "gap", !target.hop); Advance(pos); }
                    }
                    break;
                case L02NodeKind.HazardGate:
                    if (reached || waitStart >= 0f && d < 2.5f) return WaitForHazard(pos, out arriveRadius);
                    break;
                case L02NodeKind.Bounce:
                    // TNC-A7: walk (never jump) onto the pad's centre; the pad launches; Tick() hands over to the landing node in the air.
                    // A7 R1 journey fix: never brake in the air (a hop from the ledge onto the first pad was slowed to a walk mid-flight
                    // by air control and fell short of the stone): walk only on the ground, on the pad's own stone.
                    WantsSprint = false;
                    Careful = false; // run onto the pad: the near-vertical launch keeps the runner's own speed (that carries to the next stone)
                    {
                        var bnx = target.next.Count > 0 ? target.next[0] : null;
                        if (motor.IsGrounded && bnx != null && Vector3.Dot(Flat(pos - tp), Flat(bnx.Position - tp)) > 0.5f) { Advance(pos); break; } // already past this pad
                    }
                    if (reached) { State = "on the bounce pad " + target.nodeId; arriveRadius = 0.15f; return tp; }
                    // A7 R1 journey fix: a pad across a gap is reached by its take-off node's hop, never by walking (after a reset or a
                    // relocalize the target could be the pad itself, and the contestant walked off the ledge into the water).
                    if (motor.IsGrounded && Time.time >= bounceFlightUntil && GapBetween(pos, tp))
                    {
                        var pre = TakeoffFor(target, pos);
                        if (pre != null && pre.kind != L02NodeKind.Bounce) { target = pre; from = null; targetSince = Time.time; State = "back to the take-off " + pre.nodeId; arriveRadius = 0.3f; return pre.Position; }
                    }
                    break;
                case L02NodeKind.Crouch:
                    // TNC-NPC-005: hold crouch from a couple of metres out until past the bar (a sprinting contestant slides instead:
                    // the shared motor turns a crouch press at speed into a slide). Careful contestants slow down first.
                    if (d < 2.6f + traits.riskTolerance * 0.8f) { input.PressCrouch(0.45f); State = "crouch under the bar"; }
                    if (reached) { input.PressCrouch(0.9f); Advance(pos); }
                    break;
                case L02NodeKind.Door:
                    if (target.door != null)
                    {
                        if (target.door.IsOpen && reached) { Advance(pos); break; }
                        if (Bumped(target.door, pos)) { LearnFake(target.door, "bumped me"); Retreat(); break; }
                    }
                    if (reached) Advance(pos);
                    break;
                default:
                    // Addendum 01 (continuous stages only; Timed Gates keeps the NPC-005 rule): a plain waypoint also counts as reached
                    // when the contestant is already past it toward the next node, or when a crowd stands on it (A3 diagnosis: five
                    // contestants jammed around M05-SIDE-L, none within 1.1 m, nobody advanced until something shoved them).
                    if (reached || target.kind == L02NodeKind.Waypoint && lv.Free && PassedOrCrowded(target, pos, d)) Advance(pos);
                    break;
            }
            if (target == null) return null;
            // TNC-A7: a bounce lane is taken at run speed even when urgent (a sprinting bounce flies ~8 m and over-shoots the 2.6 m stone).
            // TNC-FINAL-001 (FINAL-BUG-002): hops are taken at run speed even when urgent (NPC-005 rule); an urgent sprint made the hop
            // overshoot the 4 m blue Stepping Stones.
            if (Urgent && target.kind != L02NodeKind.Bounce && !(target.kind == L02NodeKind.JumpGap && target.hop) && Time.time >= bounceFlightUntil) WantsSprint = true;
            if (State.StartsWith("hold") || State.StartsWith("final")) State = "route";
            State = (Urgent ? "URGENT " : "") + target.kind + " " + target.nodeId;
            arriveRadius = 0.3f;
            return target.Position;
        }

        /// <summary>Called every frame (jump timing needs frame precision, decisions are staggered).</summary>
        public void Tick(Vector3 pos, float dt)
        {
            if (Waiting) WaitSeconds += dt;
            // TNC-NPC-005: take-off is checked EVERY FRAME (decisions are 0.1–0.3 s apart: at 6–9 m/s a contestant crossed the
            // 0.9 m window between two decisions and ran off the stone). Jump in the window, or at once if the node is already passed.
            if (target != null && target.kind == L02NodeKind.JumpGap && motor.IsGrounded && Time.time - lastJumpAt > 0.35f && director.Level02Cfg != null)
            {
                Vector3 tp = target.Position;
                float d = Flat(tp - pos).magnitude;
                var nxt = target.next.Count > 0 ? target.next[0] : null;
                bool passed = nxt != null && Vector3.Dot(Flat(pos - tp), Flat(nxt.Position - tp)) > 0f && d < 2.5f;
                if (!realign && Mathf.Abs(tp.y - pos.y) < 1.2f && (d <= director.Level02Cfg.jumpTakeoffDistance * (1f + 0.35f * jumpNoise * (0.4f + traits.missChance * 6f)) || passed))
                {
                    // TNC-NPC-006 GD-19: only a lined-up take-off whose predicted landing has floor (else brake and line up again).
                    if (TakeoffOk(pos)) { Jump(target.hop ? "hop" : "gap", !target.hop); Advance(pos); }
                }
            }
            // TNC-NPC-007 P0-B: platform legs are watched every frame (F5 velocity; F4 missed boarding; F6 alight abort).
            if (target != null && target.mover != null && (target.kind == L02NodeKind.PlatformRide || target.kind == L02NodeKind.PlatformBoard)) ObserveMover(target.mover);
            if (target != null && target.kind == L02NodeKind.PlatformBoard) { var rn = target.next.Count > 0 ? target.next[0] : null; if (rn != null && rn.mover != null) ObserveMover(rn.mover); }
            if (target != null && target.kind == L02NodeKind.PlatformRide && from != null && from.kind == L02NodeKind.PlatformBoard && boardAt >= 0f
                && motor.IsGrounded && !OnMover(target.mover, pos) && Time.time - boardAt > 1.4f)
            {
                // F4: the deck was missed (still on the ledge, or it left): go back to waiting at the board node, never chase it
                MissedBoardings++; target = from; from = null; targetSince = Time.time; waitStart = -1f; boardAt = -1f; edgeAllowedUntil = 0f;
            }
            if (target != null && target.kind == L02NodeKind.PlatformRide && motor.IsGrounded && OnMover(target.mover, pos)) boardAt = -1f;
            if (alightFrom != null && motor.IsGrounded)
            {
                if (!OnMover(alightFrom.mover, pos)) alightFrom = null;     // stepped onto static floor: done
                else if (!AlightWindow(alightFrom, target, out _))          // F6: the deck turned away before we stepped off: stay on it
                { AlightAborts++; target = alightFrom; alightFrom = null; targetSince = Time.time; edgeAllowedUntil = 0f; }
            }
            // TNC-A7: launched by the pad we were walking onto: the landing node becomes the target (steered exactly, no jump input).
            if (target != null && target.kind == L02NodeKind.Bounce && !motor.IsGrounded && motor.Velocity.y > 2.5f && Flat(target.Position - pos).magnitude < 3.2f)
            {
                // TNC-A7 CAND2: the flight lasts as long as the actual launch (R2 pads now throw 19.4 m/s straight up: ~1.6–1.9 s), not a fixed 1.8 s.
                float g = Mathf.Max(1f, Mathf.Abs(motor.feel != null ? motor.feel.gravity : 20f));
                BounceLaunches++; bounceFlightUntil = Time.time + 2f * motor.Velocity.y / g + 0.4f; Advance(pos); State = "bounce flight";
            }
            // Missed the platform / fell off a beam: when the ground under us is far, look for the route again once landed.
            // TNC-FINAL-001 (FINAL-BUG-002): only when the target is ABOVE us, not up a slope ahead. On the R1 45° Tumble Ramp every
            // lane node is 4–6 m above the contestant walking up to it, so this fired every frame: ~100 re-localisations per climber,
            // each re-pointing it at the node behind/below (it oscillated on the ramp until the 90 s deadline).
            if (motor.IsGrounded && target != null && pos.y < target.Position.y - 2.5f
                && Flat(target.Position - pos).magnitude < (target.Position.y - pos.y) * 0.6f) relocalize = true;
        }

        // =====================================================================================================
        // TNC-NPC-006 GD-19: take-off validation (observable: own velocity, the landing node, the floor under the predicted landing)

        readonly Dictionary<L02RouteNode, bool> gapJumpCache = new Dictionary<L02RouteNode, bool>();
        /// <summary>TNC-FINAL-001: true when the jump from <paramref name="n"/> to its landing crosses real empty space (cached per node).</summary>
        bool GapJump(L02RouteNode n)
        {
            if (n == null || n.next.Count == 0 || n.next[0] == null) return true;
            if (!gapJumpCache.TryGetValue(n, out bool v)) { v = GapBetween(n.Position, n.next[0].Position); gapJumpCache[n] = v; }
            return v;
        }

        bool FloorDropsSoon(Vector3 pos) =>
            !director.GroundBelow(pos + Vector3.up * 0.5f, 1.2f, out var f) || f != null && f.SecondsToDrop < 1.5f;

        L02RouteNode LandingNode => target != null && target.next.Count > 0 ? target.next[0] : null;

        bool Misaligned(Vector3 pos)
        {
            var nxt = LandingNode;
            if (nxt == null) return false;
            var run = Flat(target.Position - pos);
            var jump = Flat(nxt.Position - target.Position);
            if (run.sqrMagnitude < 1e-4f || jump.sqrMagnitude < 1e-4f) return false;
            return Vector3.Angle(run, jump) > 35f;
        }

        Vector3 ApproachPoint()
        {
            var nxt = LandingNode;
            var dir = nxt != null ? Flat(nxt.Position - target.Position) : Vector3.zero;
            if (dir.sqrMagnitude < 1e-4f) return target.Position;
            // The run-up point must be on the floor (a small stone has no room 2.2 m back): the longest supported one, else the node.
            foreach (float back in new[] { 2.2f, 1.6f, 1.0f, 0.5f })
            {
                var ap = target.Position - dir.normalized * back;
                if (director.FloorBelow(ap + Vector3.up * 1.6f, 3.4f, out _)) return ap;
            }
            return target.Position;
        }

        L02RouteNode abortNode; int abortsAtNode; float abortNodeSince;

        void BeginRealign(string why)
        {
            realign = true; realignUntil = Time.time + 3f; Realigns++;
            LastAbort = why;
            if (ChoiceLog.Count < 24) ChoiceLog.Add($"realign {target.nodeId} ({why})");
        }

        /// <summary>A route jump is pressed only when the run-up points at the landing node and the floor exists where the current
        /// velocity would land (the shared V2 jump: ≈ <see cref="Level02Config.jumpAirSeconds"/> s of air time).</summary>
        bool TakeoffOk(Vector3 pos)
        {
            var cfg = director.Level02Cfg;
            if (cfg == null || !cfg.jumpLandingCheck) return true;
            string why = null;
            var nxt = LandingNode;
            var v = Flat(motor.Velocity);
            if (Time.time < jumpLockUntil) why = "post-reset lock";
            else if (nxt != null)
            {
                var toLand = Flat(nxt.Position - pos);
                if (v.magnitude < 1.0f) why = "too slow";
                else if (GapJump(target) && toLand.sqrMagnitude > 1e-4f && Vector3.Angle(v, toLand) > cfg.jumpAlignDegrees) why = "not lined up"; // TNC-FINAL-001: gaps only
                else
                {
                    // Floor at the predicted landing, or within a body radius beyond it (the capsule lands on the lip).
                    var land = pos + v * cfg.jumpAirSeconds;
                    var lip = land + v.normalized * (motor.tuning.playerRadius + 0.05f);
                    if (!director.FloorBelow(new Vector3(land.x, pos.y + 1.6f, land.z), 3.4f, out _)
                        && !director.FloorBelow(new Vector3(lip.x, pos.y + 1.6f, lip.z), 3.4f, out _)) why = "no floor at the landing";
                }
            }
            if (why == null) return true;
            // A contestant that keeps failing the landing check here (or whose floor is collapsing) commits to the jump, lined up:
            // a gamble a player would also take rather than wait for the collapse (a believable mistake, never a forced survival).
            if (why != "post-reset lock")
            {
                if (abortNode != target || Time.time - abortNodeSince > 12f) { abortNode = target; abortsAtNode = 0; abortNodeSince = Time.time; }
                abortsAtNode++;
                // Lined up but the landing looks short: gamble after 2 refusals; any other reason: after 4 (or at once when the floor is
                // collapsing). The jump is still the shared motor's jump from where the contestant is.
                // TNC-FINAL-001 (FINAL-BUG-002): under collapse urgency a contestant still takes ONE quick run-up when the landing is out
                // of reach (red-lane NPCs jumped from a standstill at 3.9 m/s and fell); it gambles at once only when its own floor drops
                // within 1.5 s.
                if (abortsAtNode > (why == "no floor at the landing" ? 2 : 4) || Urgent && why != "not lined up" && (why != "no floor at the landing" || abortsAtNode > 1 || FloorDropsSoon(pos)))
                { LastAbort = $"committed ({why})"; abortsAtNode = 0; return true; }
            }
            TakeoffAborts++;
            if (why != "post-reset lock") BeginRealign(why);
            else LastAbort = why;
            return false;
        }

        // =====================================================================================================
        // TNC-NPC-006 GD-20/21: timed hazards (H09 Piston Crusher gates, H10 Pulse Floor lanes). Only the visible telegraph state is
        // read; how long a state lasts is learned by WATCHING it (HazardWatch). A contestant that has not watched a full open period
        // waits and watches (a daredevil may gamble). Margins come from personality: risk tolerance, reaction delay, skill noise.

        public bool CrouchThrough => crouchThrough;

        float HazardMargin() => 0.1f + (1f - traits.riskTolerance) * 0.35f + traits.reactionDelay * 0.5f
                                + (float)(rng.NextDouble() * 2.0 - 1.0) * traits.missChance * 2.5f; // Rookies misjudge

        /// <summary>Seconds until the zone will be Hot, from what was watched (∞ = no danger expected while crossing, −1 = unknown).</summary>
        float ObservedTimeToHot(in DangerZone z, float now)
        {
            float since = watch.Observe(z.piece, z.zoneId, z.state, now);
            float safeLen = watch.Learned(z.piece, z.zoneId, DangerState.Safe);
            float warnLen = watch.Learned(z.piece, z.zoneId, DangerState.Imminent);
            float teleLen = watch.Learned(z.piece, z.zoneId, DangerState.Telegraph);
            switch (z.state)
            {
                case DangerState.Hot: return 0f;
                case DangerState.Imminent: return warnLen < 0f ? -1f : Mathf.Max(0f, warnLen - since);
                case DangerState.Telegraph: return warnLen < 0f || teleLen < 0f ? -1f : Mathf.Max(0f, teleLen - since) + warnLen;
                case DangerState.Recovering: return float.PositiveInfinity; // never hits while winding down; openness decides
                default:
                    if (z.piece is DeathDebt.Experimental.CourseKit.Hazards.PulseFloorPiece) return float.PositiveInfinity; // an idle tile: its telegraph gives 2 s
                    if (safeLen < 0f || warnLen < 0f) return -1f;
                    return Mathf.Max(0f, safeLen - since) + warnLen;
            }
        }

        /// <summary>Can this contestant start crossing <paramref name="a"/>→<paramref name="b"/> now? <paramref name="why"/> = the reason.</summary>
        bool HazardPassable(CoursePiece hazard, Vector3 a, Vector3 b, out bool crouch, out string why)
        {
            crouch = false; why = "clear";
            zoneTmp.Clear();
            CourseHazardPerception.Collect(hazard, zoneTmp, includeSafe: true);
            float now = Time.time;
            float speed = Mathf.Max(2f, motor.EffectiveMoveSpeed);
            float cross = (Flat(b - a).magnitude + 0.8f) / speed;
            float margin = HazardMargin();
            bool ok = true;
            foreach (var z in zoneTmp)
            {
                if (!z.Crosses(a, b, motor.tuning.playerRadius + 0.15f)) { watch.Observe(z.piece, z.zoneId, z.state, now); continue; }
                if (z.crouchPasses) { crouch = true; continue; } // ceiling press: a crouched / sliding body fits under it at any time
                if (z.state == DangerState.Recovering)
                {
                    watch.Observe(z.piece, z.zoneId, z.state, now);
                    if (z.openness < 0.85f || traits.riskTolerance < 0.55f) { ok = false; why = "jaws still closing back"; }
                    continue;
                }
                float tHot = ObservedTimeToHot(z, now);
                if (z.state == DangerState.Hot) { ok = false; why = "hot"; continue; }
                if (z.state == DangerState.Imminent && traits.riskTolerance < 0.6f) { ok = false; why = "warning"; continue; }
                if (tHot < 0f)
                {
                    if (traits.riskTolerance < 0.7f) { ok = false; why = "watching a cycle"; }
                    continue;
                }
                if (tHot < cross + margin) { ok = false; why = $"window {tHot:0.0}s < {cross + margin:0.0}s"; }
            }
            return ok;
        }

        Vector3 WaitForHazard(Vector3 pos, out float arrive)
        {
            arrive = 0.3f;
            Waiting = true;
            crouchThrough = false;
            if (waitStart < 0f) { waitStart = Time.time; HazardWaits++; }
            if (target.hazard == null || target.next.Count == 0) { Advance(pos); return target != null ? target.Position : pos; }
            // Several exits (H10 lanes): take the first open one in this contestant's route preference; one exit (H09 gate): wait for it.
            L02RouteNode go = null; bool crouch = false; string why = "";
            var options = new List<L02RouteNode>(target.next);
            options.Sort((x, y) => Mathf.Abs(x.routeRisk - traits.riskTolerance).CompareTo(Mathf.Abs(y.routeRisk - traits.riskTolerance)));
            foreach (var n in options)
            {
                if (n == null || n.module == null || NodeGone(n)) continue;
                // The crossing is this leg plus, for a lane entry (one onward node), the lane itself (H10: down one tile column).
                var b = n.Position;
                if (n.kind == L02NodeKind.Waypoint && n.next.Count == 1 && n.next[0] != null) b = n.next[0].Position;
                if (HazardPassable(target.hazard, target.Position, b, out crouch, out why)) { go = n; break; }
            }
            bool forced = go == null && Time.time - waitStart > 15f;
            if (go != null || forced)
            {
                if (go == null) { go = options.Count > 0 ? options[0] : null; HazardForced++; }
                HazardCrossings++;
                from = target; target = go; targetSince = Time.time; waitStart = -1f;
                crouchThrough = crouch;
                if (crouch) input.PressCrouch(1.4f);
                WantsSprint = !crouch;
                if (ChoiceLog.Count < 24) ChoiceLog.Add($"{from.nodeId}→{go?.nodeId}{(forced ? " (forced)" : "")}");
                State = forced ? "hazard: forced go" : "hazard gap: go";
                return go != null ? go.Position : pos;
            }
            State = "wait hazard: " + why;
            return target.Position;
        }

        // =====================================================================================================
        // Advancing

        float HesitationSeconds()
        {
            var cfg = director.Level02Cfg;
            float baseSec = cfg != null ? cfg.advanceHesitationSeconds : 2.5f;
            // Daredevils go at once, Cautious and Rookies watch first; per-contestant traits refine it.
            return baseSec * Mathf.Clamp01(1.15f - traits.riskTolerance) + traits.reactionDelay;
        }

        float SecondsSinceGate(L02Module m)
        {
            if (!m.GateOpen) { if (gateSeenModule == m.SequenceIndex) gateSeenModule = -1; return -1f; }
            if (gateSeenModule != m.SequenceIndex) { gateSeenModule = m.SequenceIndex; gateSeenOpenAt = Time.time; }
            return Time.time - gateSeenOpenAt;
        }

        bool CanAdvanceFrom(L02RouteNode hold, Vector3 pos)
        {
            if (hold.kind == L02NodeKind.Finish || hold.next.Count == 0) return false;
            var m = hold.module;
            if (m == null || !m.GateOpen) return false;
            if (Level != null && Level.Free) return true; // Addendum 01: no progression gate to hesitate at
            float since = SecondsSinceGate(m);
            return since >= HesitationSeconds() || m.CollapseWarning;
        }

        /// <summary>TNC-FINAL-001 (FINAL-BUG-002, CAND2 WP1 #1): a route node is unusable only when ITS floor has dropped. A module's
        /// floors crumble entry-end first over its drop window, and the old module-wide test (`module.Collapsed` = any tile down)
        /// threw away every node of the module at the first dropped tile: contestants still on the far stones were re-pointed at
        /// the next module's entry straight across the water (21 lethal falls at 24–27 s in the CAND1 logs).</summary>
        bool NodeGone(L02RouteNode n)
        {
            if (n == null || n.module == null) return true;
            if (!n.module.Collapsed) return false;
            if (!director.FloorBelow(n.Position + Vector3.up * 1.2f, 2.6f, out var f)) return true;
            return f != null && f.IsCollapsed;
        }

        // ---- TNC-FINAL-001 (FINAL-BUG-002): route lessons. A contestant that falls off a route branch (a Stepping Stones lane,
        // a bridge, a door row) prefers another branch on its next attempt at that module, as a player would. Only its own falls
        // count, nothing is shared, and the lesson lasts for this course in this run. Noise and risk taste still apply.
        const double RouteLessonPenalty = 1.2;
        readonly Dictionary<L02RouteNode, int> failedRoute = new Dictionary<L02RouteNode, int>();
        L02RouteNode lastBranch;
        bool fallResetPending;
        public int RouteLessons { get; private set; }

        /// <summary>Called by the level just before a fall reset (DamageAndReset): the branch this contestant last chose, and the
        /// single-path nodes after it, count as failed once more.</summary>
        public void NoteRouteFailure()
        {
            fallResetPending = true;
            var n = lastBranch;
            if (n == null) return;
            RouteLessons++;
            for (int i = 0; i < 16 && n != null; i++)
            {
                failedRoute[n] = failedRoute.TryGetValue(n, out int c) ? c + 1 : 1;
                n = n.next.Count == 1 ? n.next[0] : null;
            }
        }

        void Advance(Vector3 pos)
        {
            from = target;
            target = ChooseNext(from, pos);
            targetSince = Time.time;
            waitStart = -1f;
        }

        void Retreat()
        {
            // Back to the choice node in front of the doors and pick again.
            if (from != null && from.kind == L02NodeKind.DoorChoice) { target = from; targetSince = Time.time; return; }
            // TNC-NPC-006: reached this door without its choice node (re-localised): find the choice node that leads to it.
            var lv = Level;
            if (lv == null || target == null) return;
            foreach (var n in lv.AllNodes)
                if (n != null && n.kind == L02NodeKind.DoorChoice && n.module == target.module && n.next.Contains(target)) { from = null; target = n; targetSince = Time.time; return; }
        }

        L02RouteNode ChooseNext(L02RouteNode n, Vector3 pos)
        {
            if (n == null) return null;
            L02RouteNode best = null;
            double bestScore = double.NegativeInfinity;
            int options = 0;
            foreach (var s in n.next)
            {
                if (s == null || s.module == null || NodeGone(s)) continue;
                options++;
                double score;
                if (s.kind == L02NodeKind.Door && s.door != null)
                {
                    score = knownFake.Contains(s.door) ? -5.0 : s.door.IsOpen ? 2.0 : 0.0;
                    score += -0.15 * Flat(s.Position - pos).magnitude;
                    // TNC-NPC-006 GD-19: observable crowding — a door with a crowd in front of it is less attractive (C3–C7: all 20
                    // queued at the middle door of row 1 for ~20 s while the real doors beside it stayed untouched).
                    int crowd = 0;
                    foreach (var lp in director.LivingPositions) if (Flat(lp - s.door.transform.position).magnitude < 2.2f) crowd++;
                    score -= 0.35 * crowd;
                }
                else
                {
                    // Personality: a contestant prefers routes whose risk matches its tolerance.
                    score = 1.0 - Mathf.Abs(s.routeRisk - traits.riskTolerance) * 1.6;
                }
                if (failedRoute.TryGetValue(s, out int fails)) score -= RouteLessonPenalty * fails; // TNC-FINAL-001: learned from its own falls
                score += (rng.NextDouble() - 0.5) * (0.4 + traits.decisionNoise * 4.0);
                if (score > bestScore) { bestScore = score; best = s; }
            }
            if (options > 1 && best != null)
            {
                lastBranch = best;
                RouteChoices++;
                if (best.kind == L02NodeKind.Door) DoorTries++;
                if (ChoiceLog.Count < 24) ChoiceLog.Add($"{n.nodeId}→{best.nodeId}");
            }
            return best;
        }

        /// <summary>TNC-A7: true when the floor is missing somewhere on the straight line from <paramref name="a"/> to the pad at
        /// <paramref name="b"/> (sampled every 0.6 m; the pad's own stone is the last 1.2 m).</summary>
        bool GapBetween(Vector3 a, Vector3 b)
        {
            var flat = Flat(b - a); float len = flat.magnitude;
            if (len < 1.4f) return false;
            var dir = flat / len;
            for (float s = 0.6f; s < len - 1.2f; s += 0.6f)
            {
                var p = a + dir * s;
                if (!director.FloorBelow(new Vector3(p.x, a.y + 1.2f, p.z), 2.6f, out _)) return true;
            }
            return false;
        }

        /// <summary>TNC-A7: the nearest route node that leads to <paramref name="pad"/> (its take-off), or null.</summary>
        L02RouteNode TakeoffFor(L02RouteNode pad, Vector3 pos)
        {
            L02RouteNode best = null; float bd = float.MaxValue;
            foreach (var n in Level.AllNodes)
            {
                if (n == null || n == pad || !n.next.Contains(pad)) continue;
                float dd = Flat(n.Position - pos).magnitude + Mathf.Abs(n.Position.y - pos.y) * 3f;
                if (dd < bd) { bd = dd; best = n; }
            }
            return best;
        }

        void Relocalize(Vector3 pos)
        {
            relocalize = false;
            Relocalizations++;
            var lv = Level;
            int frontier = lv.FrontierIndex;
            var here = lv.ModuleAt(pos);
            L02RouteNode best = null;
            float bestCost = float.MaxValue;
            foreach (var n in lv.AllNodes)
            {
                if (n == null || n.module == null || !n.isActiveAndEnabled) continue;
                if (NodeGone(n) || n.module.SequenceIndex > frontier) continue;
                if (n.kind == L02NodeKind.PlatformRide && !OnMover(n.mover, pos)) continue;
                // TNC-NPC-006 GD-19: never re-localise onto a door this contestant already knows is fake (C6: 22 bumps at one fake door
                // after 9 s timeouts / escapes re-targeted it; with no choice node behind, nothing sent the contestant back).
                if (n.kind == L02NodeKind.Door && n.door != null && knownFake.Contains(n.door)) continue;
                var v = n.Position - pos;
                float cost = Flat(v).magnitude + Mathf.Abs(v.y) * 3f;
                if (here != null && n.module != here) cost += 6f;
                if (Mathf.Abs(v.y) > 2.2f) cost += 30f;
                if (Blocked(pos, n.Position)) cost += 25f;
                if (failedRoute.TryGetValue(n, out int nf)) cost += 8f * nf; // TNC-FINAL-001: route lesson (see NoteRouteFailure)
                if (cost < bestCost) { bestCost = cost; best = n; }
            }
            target = best;
            from = null;
            targetSince = Time.time;
            if (best != null && Flat(best.Position - pos).magnitude <= best.radius && best.kind != L02NodeKind.Hold && best.kind != L02NodeKind.Finish
                && best.kind != L02NodeKind.PlatformBoard && best.kind != L02NodeKind.SweeperCross && best.kind != L02NodeKind.Bounce)
                Advance(pos);
        }

        bool Blocked(Vector3 a, Vector3 b)
        {
            var from3 = a + Vector3.up * 1.1f;
            var to3 = b + Vector3.up * 1.1f;
            var dir = to3 - from3;
            float len = dir.magnitude;
            if (len < 0.3f) return false;
            return Physics.Raycast(from3, dir / len, len, director.registry.blockingLayers, QueryTriggerInteraction.Ignore) && !OnlyContestants(from3, dir / len, len);
        }

        readonly RaycastHit[] hits = new RaycastHit[8];
        bool OnlyContestants(Vector3 o, Vector3 d, float len)
        {
            int n = Physics.RaycastNonAlloc(o, d, hits, len, director.registry.blockingLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c == null) continue;
                if (c is CharacterController) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                return false;
            }
            return true;
        }

        // =====================================================================================================
        // Moving platforms (observed position + measured velocity, never the mover's schedule)

        void ObserveMover(CourseLinearMover m)
        {
            if (m == null) return;
            // TNC-NPC-007 P0-B F5: velocity = displacement / REAL elapsed time since the last sample (the old code divided a whole
            // decision's displacement by one frame's dt: 10-25x too fast, and stale samples could flip the sign). Samples older than
            // 0.5 s re-seed the estimate. Called every frame while a platform node is the target.
            var p = m.transform.position;
            float now = Time.time;
            if (moverLast.TryGetValue(m, out var last) && moverSeenAt.TryGetValue(m, out var t0))
            {
                float el = now - t0;
                if (el > 0.5f) moverVel[m] = Vector3.zero;
                else if (el > 1e-4f) moverVel[m] = Vector3.Lerp(moverVel.TryGetValue(m, out var v) ? v : Vector3.zero, (p - last) / el, 0.5f);
                else return;
            }
            moverLast[m] = p; moverSeenAt[m] = now;
        }

        bool OnMover(CourseLinearMover m, Vector3 pos)
        {
            if (m == null) return false;
            var ray = new Ray(pos + Vector3.up * 0.3f, Vector3.down);
            if (Physics.Raycast(ray, out var hit, 0.8f, ~0, QueryTriggerInteraction.Ignore))
                return hit.collider != null && hit.collider.GetComponentInParent<CourseLinearMover>() == m;
            return false;
        }

        Vector3 WaitForPlatform(Vector3 pos, out float arrive)
        {
            arrive = 0.25f;
            Waiting = true;
            if (waitStart < 0f) waitStart = Time.time;
            var ride = ChooseNext(target, pos);
            if (ride == null || ride.mover == null) { Advance(pos); return target != null ? target.Position : pos; }
            ObserveMover(ride.mover);
            // Already carried by the platform (a crowd spills on): this is boarding, never walk back off a moving deck.
            if (OnMover(ride.mover, pos)) { PlatformBoards++; from = target; target = ride; targetSince = Time.time; waitStart = -1f; return ride.Position; }
            moverVel.TryGetValue(ride.mover, out var vel);
            var gapVec = ride.Position - target.Position; gapVec.y = 0f;
            float gap = gapVec.magnitude - ride.radius;
            float threshold = director.Level02Cfg.platformBoardGap * (1f + traits.riskTolerance * 0.8f);
            bool approaching = Vector3.Dot(vel, -gapVec.normalized) > -0.2f;  // coming toward us or slow
            State = $"wait platform gap {gap:0.0}m";
            var back = Flat(target.Position - ride.Position); back = back.sqrMagnitude > 1e-4f ? back.normalized : Vector3.zero;
            // Observable crowding: board only when the deck has room (TEMP capacity).
            int onDeck = 0;
            foreach (var lp in director.LivingPositions) if (Flat(lp - ride.Position).magnitude < ride.radius && lp.y > ride.Position.y - 0.6f) onDeck++;
            bool room = onDeck < director.Level02Cfg.platformCapacity;
            var dock = L02DockGate.Near(target.Position, 1.2f);
            if (dock != null && !dock.Open) { room = false; State = "wait platform (dock gate closed)"; } // observable: the gate is up
            if (!room) State = $"wait platform (full {onDeck})";
            // TNC-NPC-007 P0-B F3: board only into a deck that is docked (slow) or still closing, never into one moving away; the
            // 14 s patience relaxes only "approaching", never the gap. Walk on (no jump) when the gap is steppable; a needed jump is
            // taken at run speed, never sprint.
            float speedAway = Vector3.Dot(Flat(vel), gapVec.sqrMagnitude > 1e-4f ? gapVec.normalized : Vector3.zero);
            bool docked = Flat(vel).magnitude < 0.25f;
            bool steady = docked || approaching && speedAway < 0.2f;
            if (gap <= threshold && steady && room || Time.time - waitStart > 14f && room && gap <= threshold * 1.15f && speedAway < 0.2f)
            {
                PlatformBoards++;
                edgeAllowedUntil = Time.time + 1.0f;
                if (gap > 0.6f) Jump("board", false);
                from = target;
                target = ride;
                targetSince = Time.time;
                boardAt = Time.time;
                waitStart = -1f;
                return ride.Position;
            }
            // Wait close to the board node so the step-on is short; step up when the platform comes.
            arrive = 0.4f;
            return target.Position + back * (dock != null ? 0.4f : 0.9f);
        }

        float boardAt = -1f;
        L02RouteNode alightFrom;
        public int MissedBoardings { get; private set; }
        public int AlightAborts { get; private set; }
        /// <summary>TNC-NPC-007 P0-B: true while standing on a moving deck (the brain then lowers separation and keeps a walk).</summary>
        public bool OnDeck { get; private set; }

        /// <summary>A point on the deck 0.7 m inside its end nearest the exit node (follows the deck: ride.Position moves with it).</summary>
        Vector3 StagingPoint(L02RouteNode ride, L02RouteNode off, Vector3 pos)
        {
            // The deck's REAL extent along the exit direction (its colliders, measured live), not the node radius: the first P0-B
            // build used radius 2.25 on a ≈ 3.5 m deck and parked riders 0.2 m from the open end (more falls, runs P0B_*).
            var d = Flat(off.Position - ride.Position);
            var dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.zero;
            var center = ride.Position; float half = 1f;
            if (ride.mover != null)
            {
                bool any = false; var b = new Bounds();
                foreach (var c in ride.mover.GetComponentsInChildren<Collider>())
                {
                    if (c.isTrigger || !c.enabled) continue;
                    if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
                }
                if (any) { center = new Vector3(b.center.x, ride.Position.y, b.center.z); half = Mathf.Abs(b.extents.x * dir.x) + Mathf.Abs(b.extents.z * dir.z); }
            }
            return center + dir * Mathf.Max(0f, half - 1.0f); // 1.0 m inside the exit end (body radius 0.35 + margin)
        }

        /// <summary>F6: may a rider step off now? Exit dock gate open (if any) and the deck docked or closing on the exit, gap within reach.</summary>
        bool AlightWindow(L02RouteNode ride, L02RouteNode off, out bool steppable)
        {
            steppable = false;
            if (ride == null || off == null || ride.mover == null) return false;
            var gapVec = Flat(off.Position - ride.Position);
            float gap = gapVec.magnitude - ride.radius;
            float threshold = director.Level02Cfg.platformBoardGap * (1f + traits.riskTolerance * 0.5f);
            moverVel.TryGetValue(ride.mover, out var rvel);
            float towardExit = Vector3.Dot(Flat(rvel), gapVec.sqrMagnitude > 1e-4f ? gapVec.normalized : Vector3.zero);
            bool docked = Flat(rvel).magnitude < 0.25f;
            var offDock = L02DockGate.Near(off.Position, 1.2f);
            if (offDock != null && !offDock.Open) return false;
            steppable = gap <= 0.6f;
            return gap <= threshold && (docked || towardExit > -0.1f);
        }

        Vector3 RidePlatform(Vector3 pos, out float arrive)
        {
            arrive = 0.25f;
            Waiting = true;
            var ride = target;
            var off = ChooseNext(ride, pos);
            if (off == null) return ride.Position;
            ObserveMover(ride.mover);
            var gapVec = off.Position - ride.Position; gapVec.y = 0f;
            float gap = gapVec.magnitude - ride.radius;
            float threshold = director.Level02Cfg.platformBoardGap * (1f + traits.riskTolerance * 0.8f);
            State = $"riding, exit gap {gap:0.0}m";
            // TNC-NPC-007 P0-B F2: station-keeping. Stand at a staging point on the deck 0.7 m inside its EXIT end, at a walk,
            // instead of steering at full speed toward the deck centre (22 of 34 riding falls left the deck at full run speed).
            Careful = true; WantsSprint = false; OnDeck = true;
            var stage = StagingPoint(ride, off, pos);
            if (AlightWindow(ride, off, out bool small) && Flat(stage - pos).magnitude < 1.2f)
            {
                // F6: step off only into a confirmed dock (exit gate open; deck slow or closing; gap within reach), at walk speed;
                // Tick() cancels back onto the deck if the window closes before the feet are on static floor.
                PlatformAlights++;
                edgeAllowedUntil = Time.time + 0.6f;
                if (!small) Jump("alight", false);
                alightFrom = ride;
                from = ride;
                target = off;
                targetSince = Time.time;
                return off.Position;
            }
            arrive = 0.6f;
            return stage;
        }

        // =====================================================================================================
        // Sweepers (observed arm angles + measured angular speed)

        void ObserveRotator(CourseRotator r)
        {
            if (r == null) return;
            float now = Time.time;
            float a = r.CurrentAngle;
            if (armAngle.TryGetValue(r, out var last) && armSeenAt.TryGetValue(r, out var t0) && now - t0 > 1e-3f)
                armOmega[r] = Mathf.DeltaAngle(last, a) / (now - t0);
            armAngle[r] = a;
            armSeenAt[r] = now;
        }

        Vector3 WaitForSweeper(Vector3 pos, out float arrive)
        {
            arrive = 0.25f;
            Waiting = true;
            if (waitStart < 0f) { waitStart = Time.time; SweeperWaits++; }
            var r = target.rotator;
            var next = ChooseNext(target, pos);
            if (r == null || next == null) { Advance(pos); return target != null ? target.Position : pos; }
            ObserveRotator(r);
            if (!armOmega.TryGetValue(r, out var omega)) { State = "watch sweeper"; return target.Position; }
            float speed = Mathf.Max(2f, motor.EffectiveMoveSpeed);
            float cross = Flat(next.Position - pos).magnitude / speed;
            float margin = director.Level02Cfg.sweeperGapSeconds * Mathf.Clamp(1.2f - traits.riskTolerance, 0.25f, 1.2f) + traits.reactionDelay;
            // TNC-FINAL-001 (FINAL-BUG-002): with this module's floor collapsing (Urgent), a contestant takes a tighter gap and waits at
            // most 3 s, as a hurried player would; cautious Rookies otherwise waited the full 10 s for a wide gap at the R1 Slide Gate
            // sweeper and dropped with the floor. The arm still hits whoever misjudges it.
            if (Urgent) margin *= 0.35f;
            float maxWait = Urgent ? 3f : 10f;
            // Only the step-in bearing is checked: the arms sweep the whole disc, so inside it the brain jumps them (evasion).
            bool safe = SweeperClear(r, pos, pos, omega, Mathf.Min(cross, 2.4f) * 0.5f + margin);
            State = safe ? "sweeper gap: go" : $"wait sweeper ({omega:0}°/s)";
            if (safe || Time.time - waitStart > maxWait)
            {
                SweeperCrossings++;
                Advance(pos);
                WantsSprint = true;
                return target != null ? target.Position : pos;
            }
            return target.Position;
        }

        /// <summary>No observed arm sweeps across the bearings between here and the next node within <paramref name="window"/> seconds.</summary>
        bool SweeperClear(CourseRotator r, Vector3 a, Vector3 b, float omegaDeg, float window)
        {
            var pivot = r.transform.position;
            float ba = Bearing(a - pivot), bb = Bearing(b - pivot);
            float lo = ba, span = Mathf.DeltaAngle(ba, bb);
            if (span < 0f) { lo = bb; span = -span; }
            span += 18f; lo -= 9f;  // body width
            foreach (var arm in director.Level02.Arms)
            {
                if (Vector3.Distance(arm.pivot, pivot) > 0.5f) continue;
                float armB = Bearing(arm.tip - arm.pivot);
                for (float t = 0f; t <= window; t += 0.05f)
                {
                    float ang = armB + omegaDeg * t;
                    if (Mathf.Repeat(ang - lo, 360f) <= span) return false;
                }
            }
            return true;
        }

        static float Bearing(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        // =====================================================================================================
        // Doors (opened doors are visible; a bump is visible to anyone nearby)

        bool Bumped(CourseBumperDoor door, Vector3 pos)
        {
            int b = door.Bumps;
            seenBumps.TryGetValue(door, out var seen);
            if (b > seen && Flat(door.transform.position - pos).magnitude < 2.2f) { seenBumps[door] = b; return true; }
            return false;
        }

        void LearnFake(CourseBumperDoor door, string how)
        {
            if (knownFake.Add(door)) { DoorFakesLearned++; if (ChoiceLog.Count < 24) ChoiceLog.Add($"fake {door.pieceId} ({how})"); }
        }

        void Observe(Vector3 pos)
        {
            var lv = Level;
            var mod = lv.ModuleAt(pos);
            if (mod == null) return;
            // Doors in view that bumped somebody (their flash) are remembered as fake; open doors are seen as open by ChooseNext.
            foreach (var n in mod.Nodes)
            {
                if (n == null || n.door == null) continue;
                var door = n.door;
                int b = door.Bumps;
                seenBumps.TryGetValue(door, out var seen);
                if (b > seen)
                {
                    seenBumps[door] = b;
                    if (Flat(door.transform.position - pos).magnitude < traits.awarenessRadius) LearnFake(door, "saw a bump");
                }
            }
        }

        // =====================================================================================================

        void Jump(string why, bool sprint = true)
        {
            if (Time.time - lastJumpAt < 0.35f) return;
            lastJumpAt = Time.time;
            input.RequestJump("nav:" + why);
            if (sprint) input.HoldSprint(0.6f); else input.ReleaseSprint(); // TNC-NPC-005: a hop must not accelerate to sprint speed in the air
            Jumps++;
            edgeAllowedUntil = Mathf.Max(edgeAllowedUntil, Time.time + 1.0f);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
