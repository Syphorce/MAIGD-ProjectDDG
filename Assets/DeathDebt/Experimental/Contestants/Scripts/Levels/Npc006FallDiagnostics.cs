using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 GD-19 — QA / diagnostics only (added at runtime by the journey probe; never in a playtest, never changes play).
    /// For every contestant (and the autopilot human) it keeps the last GROUNDED sample and, when the body leaves the ground, a
    /// TAKE-OFF snapshot: position, speed, module, brain action/reason, navigator state and target, the last requested jump and
    /// why, time since the last knockdown / course impact / cannon impact / reset, nearby contestants and the nearest sweeper arm.
    /// When <see cref="Level02Controller.Fell"/> reports a fall below the floors it classifies the fall from that snapshot into the
    /// GD-19 cause list (hazard knockback, arm push, jump execution, evasive jump, avoidance steering, stuck escape, congestion,
    /// moving platform, invalid route geometry, risky route feature, recovery position, route steering). Report = <see cref="Report"/>.
    /// </summary>
    public class Npc006FallDiagnostics : MonoBehaviour
    {
        public ContestantDirector director;

        public static class Cause
        {
            public const string Recovery = "Recovery-position defect (fell again < 2.5 s after a reset)";
            public const string Knockdown = "Hazard knockback (ragdoll)";
            public const string ArmPush = "Hazard push without knockdown (arm / cube / cannon contact)";
            public const string Platform = "Moving-platform timing";
            public const string JumpExec = "Jump execution (take-off timing / landing)";
            public const string SweepJump = "Sweeper evasive jump carried over the rim";
            public const string EvadeJump = "Evasive jump (avoidance) carried over an edge";
            public const string Flourish = "Flourish jump near an edge (personality)";
            public const string Avoid = "Avoidance steering toward an edge";
            public const string Escape = "Stuck-escape heading off an edge";
            public const string Congestion = "Contestant congestion (pushed off)";
            public const string Geometry = "Invalid route geometry (target node has no floor)";
            public const string Risky = "Risky route feature (beam / gap walk-off)";
            public const string Steering = "Route steering walked off an edge (navigation defect)";
            public const string Slide = "Slide momentum carried over an edge";
        }

        sealed class Track
        {
            public string who; public bool human; public ContestantAgent agent; public FirstPersonPlayerMotor motor; public ContestantBrain brain;
            public AIMotorInput input; public ContestantCourseBridge bridge;
            public bool wasGrounded = true, wasDown;
            public float lastDownAt = -99f, lastResetAt = -99f, lastCannonAt = -99f;
            public int lastTransfers, lastCannon;
            public Snap grounded, takeoff;
        }

        public struct Snap
        {
            public float t; public Vector3 pos; public float speed; public string module;
            public string action, reason, nav, target; public L02NodeKind? targetKind; public bool targetHasFloor;
            public string jumpWhy; public float jumpAge; public float downAge, courseHitAge, cannonAge, resetAge;
            public int neighbours; public float armDist; public bool sliding, edgeAllowed;
        }

        public struct Record { public string who; public bool human; public string cause; public string rule; public bool died; public string module; public float t; public Snap s; public Vector3 fallPos, resetTo; }

        readonly List<Track> tracks = new List<Track>();
        public readonly List<Record> Records = new List<Record>();
        public int Takeoffs { get; private set; }

        void OnEnable() => Level02Controller.Fell += OnFell;
        void OnDisable() => Level02Controller.Fell -= OnFell;

        void Bind()
        {
            tracks.Clear();
            if (director == null) director = FindFirstObjectByType<ContestantDirector>();
            if (director == null) return;
            foreach (var a in director.Pool)
                tracks.Add(new Track { who = a.DisplayName, agent = a, motor = a.Motor, brain = a.Brain, input = a.Input, bridge = BridgeFor(a), lastTransfers = a.Transfers, lastCannon = a.CannonImpacts });
            if (director.human != null)
                tracks.Add(new Track { who = "YOU", human = true, motor = director.human, brain = director.human.GetComponent<ContestantBrain>(), input = director.human.InputSource as AIMotorInput, bridge = BridgeFor(null) });
        }

        ContestantCourseBridge BridgeFor(ContestantAgent a)
        {
            foreach (var b in director.CourseBridges) if (b != null && b.agent == a) return b;
            return null;
        }

        void Update()
        {
            if (director == null || !director.IsReady) return;
            if (tracks.Count == 0 || tracks.Count != director.Pool.Count + 1) Bind();
            var lv = director.Level02;
            if (lv == null || !lv.RootActive) return;
            float now = Time.time;
            foreach (var k in tracks)
            {
                if (k.motor == null) continue;
                if (k.human && k.brain == null) { k.brain = k.motor.GetComponent<ContestantBrain>(); k.input = k.motor.InputSource as AIMotorInput; }
                bool alive = k.human ? !director.humanHealth.IsDefeated : k.agent.Alive && k.agent.InRoster;
                if (!alive) continue;
                bool down = k.human ? director.HumanReaction != null && director.HumanReaction.Current != HazardLabReactionController.State.Controlled : k.agent.IsDown;
                if (down) k.lastDownAt = now;
                if (!k.human)
                {
                    if (k.agent.Transfers != k.lastTransfers) { k.lastTransfers = k.agent.Transfers; k.lastResetAt = now; }
                    if (k.agent.CannonImpacts != k.lastCannon) { k.lastCannon = k.agent.CannonImpacts; k.lastCannonAt = now; }
                }
                bool g = k.motor.IsGrounded && !down;
                if (g) k.grounded = Sample(k, lv, now);
                else if (k.wasGrounded && !down) { k.takeoff = k.grounded; k.takeoff.t = now; Takeoffs++; }
                k.wasGrounded = g;
            }
        }

        Snap Sample(Track k, Level02Controller lv, float now)
        {
            var p = k.motor.transform.position;
            var s = new Snap { t = now, pos = p, speed = new Vector2(k.motor.Velocity.x, k.motor.Velocity.z).magnitude };
            var m = lv.ModuleAt(p); s.module = m != null ? m.moduleId : "-";
            if (k.brain != null)
            {
                s.action = k.brain.Current.ToString(); s.reason = k.brain.Reason;
                var n = k.brain.Navigator;
                if (n != null)
                {
                    s.nav = n.State; s.edgeAllowed = n.EdgeAllowed;
                    if (n.Target != null)
                    {
                        s.target = n.Target.nodeId; s.targetKind = n.Target.kind;
                        s.targetHasFloor = director.GroundBelow(n.Target.Position + Vector3.up * 0.6f, 1.8f, out _);
                    }
                }
            }
            if (k.input != null) { s.jumpWhy = k.input.LastJumpWhy; s.jumpAge = now - k.input.LastJumpTime; } else s.jumpAge = 99f;
            s.downAge = now - k.lastDownAt;
            s.courseHitAge = k.bridge != null ? now - k.bridge.LastImpactTime : 99f;
            s.cannonAge = now - k.lastCannonAt;
            s.resetAge = now - k.lastResetAt;
            s.sliding = k.motor.Motion.sliding;
            foreach (var o in director.LivingPositions) { var d = o - p; d.y = 0f; float dm = d.magnitude; if (dm > 0.05f && dm < 1.1f) s.neighbours++; }
            s.armDist = 99f;
            foreach (var arm in lv.Arms)
            {
                var c = Closest(p, arm.pivot, arm.tip); c.y = 0f; var q = p; q.y = 0f;
                s.armDist = Mathf.Min(s.armDist, (c - q).magnitude);
            }
            return s;
        }

        static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a; ab.y = 0f; var ap = p - a; ap.y = 0f; float l2 = ab.sqrMagnitude;
            return a + ab * (l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / l2));
        }

        void OnFell(Level02Controller lv, Level02Controller.FallEvent e)
        {
            Track k = null;
            foreach (var t in tracks) if (e.agent != null ? t.agent == e.agent : t.human) { k = t; break; }
            var s = k != null ? k.takeoff : default;
            var r = new Record
            {
                who = k != null ? k.who : (e.agent != null ? e.agent.DisplayName : "YOU"), human = e.agent == null, rule = e.rule.ToString(), died = e.died,
                module = e.module != null ? e.module.moduleId : s.module ?? "-", t = lv.LevelSeconds, s = s, fallPos = e.position, resetTo = e.resetTo,
            };
            r.cause = Classify(s, k);
            Records.Add(r);
            if (k != null && !e.died) k.lastResetAt = Time.time; // the reset placement (human resets are not counted by Transfers)
        }

        public static string Classify(Snap s, object track)
        {
            float since = Time.time - s.t;   // seconds airborne before the fall was ruled
            if (s.resetAge < 2.5f + since) return Cause.Recovery;
            if (s.downAge < 2.0f + since) return Cause.Knockdown;
            if (s.courseHitAge < 1.0f || s.cannonAge < 1.0f) return Cause.ArmPush;
            if (s.targetKind == L02NodeKind.PlatformBoard || s.targetKind == L02NodeKind.PlatformRide) return Cause.Platform;
            if (s.jumpAge < 0.4f)
            {
                var w = s.jumpWhy ?? "";
                if (w.StartsWith("nav:")) return Cause.JumpExec;
                if (w == "sweep") return Cause.SweepJump;
                if (w == "evade") return Cause.EvadeJump;
                if (w == "flourish") return Cause.Flourish;
                if (w == "stuck") return Cause.Escape;
            }
            if (s.sliding) return Cause.Slide;
            if (s.action == "Escape") return Cause.Escape;
            if (s.action == "Evade") return Cause.Avoid;
            if (s.neighbours >= 2) return Cause.Congestion;
            if (s.targetKind != null && !s.targetHasFloor) return Cause.Geometry;
            if (s.targetKind == L02NodeKind.JumpGap || s.targetKind == L02NodeKind.Narrow) return Cause.Risky;
            return Cause.Steering;
        }

        public string Report()
        {
            var sb = new StringBuilder();
            sb.Append($"falls {Records.Count}; take-offs observed {Takeoffs}; timeScale {Time.timeScale:0.##}\n");
            var byCause = new SortedDictionary<string, int>();
            var byModule = new SortedDictionary<string, int>();
            foreach (var r in Records)
            {
                byCause[r.cause] = byCause.TryGetValue(r.cause, out var n) ? n + 1 : 1;
                byModule[r.module] = byModule.TryGetValue(r.module, out var m) ? m + 1 : 1;
            }
            sb.Append("\ncause | falls\n"); foreach (var kv in byCause) sb.Append($"{kv.Key} | {kv.Value}\n");
            sb.Append("\nmodule | falls\n"); foreach (var kv in byModule) sb.Append($"{kv.Key} | {kv.Value}\n");
            sb.Append("\nwho | module | level t | rule | died | cause | take-off: speed, action, reason, nav, target(kind,floor), jump(why,age), down/hit/cannon/reset age, neighbours, arm dist, slide | fall pos → reset\n");
            foreach (var r in Records)
            {
                var s = r.s;
                sb.Append($"{r.who} | {r.module} | {r.t:0.0} | {r.rule} | {(r.died ? "DIED" : "-")} | {r.cause} | v{s.speed:0.0} {s.action} '{Trim(s.reason)}' nav[{s.nav}] tgt {s.target}({s.targetKind},{(s.targetHasFloor ? "floor" : "NO FLOOR")}) jump({s.jumpWhy},{s.jumpAge:0.00}) " +
                          $"down {Age(s.downAge)} hit {Age(s.courseHitAge)} cannon {Age(s.cannonAge)} reset {Age(s.resetAge)} nb {s.neighbours} arm {(s.armDist > 50f ? "-" : s.armDist.ToString("0.0"))} {(s.sliding ? "SLIDE" : "")} | ({r.fallPos.x:0.0},{r.fallPos.y:0.0},{r.fallPos.z:0.0}) → ({r.resetTo.x:0.0},{r.resetTo.y:0.0},{r.resetTo.z:0.0})\n");
            }
            return sb.ToString();
        }

        static string Age(float a) => a > 30f ? "-" : a.ToString("0.0");
        static string Trim(string s) => string.IsNullOrEmpty(s) ? "" : (s.Length > 48 ? s.Substring(0, 48) : s);
    }
}
