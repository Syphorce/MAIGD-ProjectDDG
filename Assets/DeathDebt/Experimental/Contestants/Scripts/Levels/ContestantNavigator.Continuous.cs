using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 — navigation in a continuous course stage (Free Race / Pursuit).
    /// <list type="bullet">
    /// <item>No progression gate exists, so hold nodes are passed at once (no hesitation: that waited for a GATE to open).</item>
    /// <item><see cref="Urgent"/> = the contestant's own module is collapsing / about to (its schedule), never "a gate opened".</item>
    /// <item>The finish node leads into the qualified pen; a qualified contestant waits there and stops racing.</item>
    /// <item>§9 optional cash: a lightweight, personality-weighted risk-versus-reward choice of ONE pickup at a time, only when nothing
    /// threatens the contestant, nothing is collapsing under it and enough time remains to still qualify. The detour is abandoned when
    /// the pickup is taken by someone else or becomes invalid, when the module starts collapsing, when time runs short, when the
    /// contestant is threatened or knocked down, or after a maximum detour time; then a 3 s cooldown prevents oscillation. The brain
    /// still scores every step for hazards (threats stay priority 1), and the NPC only uses what is visible (pickup, arms, zones).</item>
    /// </list>
    /// </summary>
    public partial class ContestantNavigator
    {
        L02CashPickup cashTarget;
        float cashSince = -1f, cashCooldownUntil, nextCashThink;
        int cashHpAtStart, cashKnocksAtStart;
        int Knocks => brain != null && brain.Agent != null ? brain.Agent.RagdollHits : 0;
        public string CashState { get; private set; } = "";
        public int CashDetoursStarted { get; private set; }
        public int CashDetoursAbandoned { get; private set; }

        string Who => brain != null && brain.Agent != null ? brain.Agent.DisplayName : Level02Controller.HumanId;
        bool IsQualified => brain != null && brain.Agent != null ? brain.Agent.Qualified : Level != null && Level.HumanQualified;
        int Hp => brain != null && brain.Agent != null ? brain.Agent.Health : director.humanHealth.Current;
        int MaxHp => brain != null && brain.Agent != null ? brain.Agent.MaxHealth : director.humanHealth.Max;
        long Cash => brain != null && brain.Agent != null ? brain.Agent.Purse.carriedCash : director.run != null ? director.run.EnsureEconomy().CarriedCash : 0;

        /// <summary>Continuous-stage steering before the normal route switch. Returns a goal to use now, or null for the normal route.</summary>
        Vector3? ContinuousGoal(Level02Controller lv, Vector3 pos, Vector3 personalOffset, ref float arriveRadius)
        {
            Urgent = lv.Pursuit && (lv.CollapseUrgentAt(pos) || BehindPace(lv, pos));
            var pen = lv.LastModule != null && lv.config.useQualifiedPen ? lv.LastModule.qualifyNode : null;
            if (IsQualified)
            {
                EndCash(false, "qualified");
                var dg = TreasureDigGoal(lv, pos, ref arriveRadius); // TNC-NPC-007: dig instead of standing in the pen
                if (dg.HasValue) return dg;
                Waiting = true;
                State = "qualified: waiting in the pen";
                arriveRadius = 0.6f;
                if (pen != null) { target = pen; return pen.Position + personalOffset * Mathf.Max(0.6f, pen.radius * 1.2f); }
                return null;
            }
            if (pen != null && target != null && target.kind == L02NodeKind.Finish && target != pen) { from = target; target = pen; targetSince = Time.time; }
            return CashDetour(lv, pos, ref arriveRadius);
        }

        /// <summary>
        /// TNC-FINAL-001 RC4 (FINAL-BUG-002, D-F-01 "traversal fixes first"): pace-aware urgency. The fixed warning window (about 8 s
        /// before a module's deadline) let a slow contestant still far from the module's end dawdle until it was too late (QA-A2 gate:
        /// 14 of 33 R1 losses were contestants 1-3 s short of leaving Slide Gate Run). A contestant whose estimated time to the module's
        /// end, at its own run speed with a slack factor for obstacles, would eat into that window hurries now: sprint, no cash detours,
        /// tighter sweeper gaps. Same rule for every contestant; the schedule itself is unchanged.
        /// </summary>
        public static float PaceSlack = 1.6f;

        bool BehindPace(Level02Controller lv, Vector3 pos)
        {
            var m = lv.ModuleAlong(pos);
            if (m == null || m.isStartPad) return false;
            float remaining = Mathf.Max(0f, m.length - m.transform.InverseTransformPoint(pos).z);
            float eta = remaining / Mathf.Max(2f, motor.EffectiveMoveSpeed) * PaceSlack;
            return IsBehindPace(lv.DeadlineAt(pos) - lv.LevelSeconds, eta, lv.ActiveWarningSeconds);
        }

        /// <summary>Pure rule (tested): hurry when the time left is less than the estimated exit time plus the warning window.</summary>
        public static bool IsBehindPace(float secondsLeft, float etaSeconds, float warningSeconds) => secondsLeft < etaSeconds + warningSeconds + 2f;

        /// <summary>TNC-NPC-007 F4: steer an unqualified finisher to a spread point that is guaranteed INSIDE the module's qualify box
        /// (half-size minus a body margin), never set <see cref="Waiting"/> (stuck detection and the target timeout stay active).</summary>
        Vector3 PenEntryGoal(L02RouteNode pen, Vector3 pos, Vector3 personalOffset, out float arriveRadius)
        {
            var m = pen.module;
            var z = m.qualifyZone;
            const float margin = 0.6f; // body radius + slack
            var l = z.InverseTransformPoint(pen.Position + personalOffset * Mathf.Max(0.5f, pen.radius));
            l.x = Mathf.Clamp(l.x, -m.qualifyZoneHalfSize.x + margin, m.qualifyZoneHalfSize.x - margin);
            l.z = Mathf.Clamp(l.z, -m.qualifyZoneHalfSize.y + margin, m.qualifyZoneHalfSize.y - margin);
            l.y = 0f;
            Waiting = false;
            State = "finish: enter the qualified pen";
            arriveRadius = 0.4f;
            return z.TransformPoint(l);
        }

        Vector3? CashDetour(Level02Controller lv, Vector3 pos, ref float arriveRadius)
        {
            if (!lv.CashEnabled || !lv.IsLive) { cashTarget = null; return null; } // never before GO / after the stage
            var pol = director.config.npcCashPolicy;
            if (cashTarget != null)
            {
                string why = null; bool took = false;
                if (!cashTarget.Available) { if (cashTarget.ClaimedBy == Who) took = true; else why = string.IsNullOrEmpty(cashTarget.ClaimedBy) ? "pickup no longer valid" : "taken by " + cashTarget.ClaimedBy; }
                else if (Knocks != cashKnocksAtStart) why = "knocked down";
                else if (Urgent) why = "module collapsing";
                else if (brain.LastUrgency < 1.0f) why = "threat";
                else if (TimeLeft(lv, pos) < pol.minSlackSeconds) why = "time running out";
                else if (Time.time - cashSince > pol.maxDetourSeconds) why = "taking too long";
                if (took || why != null) { EndCash(!took, took ? "collected" : why); return null; }
                arriveRadius = 0.25f;
                State = $"cash detour → {cashTarget.pickupId}";
                return cashTarget.Position;
            }
            if (Urgent || Time.time < nextCashThink || Time.time < cashCooldownUntil) return null;
            // TNC-FINAL-001 (FINAL-BUG-002): no cash detour while the route is mid stone-hopping (a detour off a jump line walked
            // contestants off the Stepping Stones).
            if (target != null && (target.kind == L02NodeKind.JumpGap || target.kind == L02NodeKind.Bounce)) return null;
            nextCashThink = Time.time + 0.6f + traits.reactionDelay;
            var here = lv.ModuleAlong(pos);
            if (here == null) return null;
            pol.For(traits.archetype, out float greed, out float threshold);
            float timeLeft = TimeLeft(lv, pos);
            float run = Mathf.Max(2.5f, motor.EffectiveMoveSpeed);
            Vector3 routeGoal = target != null ? target.Position : pos + self.forward * 6f;
            L02CashPickup pick = null; float best = threshold;
            foreach (var m in lv.Sequence)
            {
                if (m == null || m.SequenceIndex < here.SequenceIndex || m.SequenceIndex > here.SequenceIndex + 1 || m.Collapsed) continue;
                foreach (var p in m.Pickups)
                {
                    if (p == null || !p.Available) continue;
                    var to = p.Position - pos; to.y = 0f;
                    float d = to.magnitude;
                    if (d > pol.lookRadius || Mathf.Abs(p.Position.y - pos.y) > 2.5f) continue;
                    if (m == here && m.transform.InverseTransformPoint(p.Position).z < m.transform.InverseTransformPoint(pos).z - 2.5f) continue; // behind
                    float detour = Mathf.Max(0f, d + Flat(routeGoal - p.Position).magnitude - Flat(routeGoal - pos).magnitude) / run;
                    bool threatened = brain.LastUrgency < 2.0f; // hysteresis: choose only when ≥ 2 s from any threat, abandon below 1 s
                    if (!ContinuousCompetition.CashAllowed(threatened, Urgent, false, false, timeLeft, detour, pol.minSlackSeconds)) continue;
                    float exposure = p.Exposure01 + (lv.HazardZonePenalty(p.Position) > 0f ? 0.25f : 0f) + (ArmCovers(lv, p.Position) ? 0.3f : 0f);
                    bool contested = Contested(p.Position, d);
                    var f = new ContinuousCompetition.CashFactors
                    {
                        value = p.value, detourSeconds = detour, exposure = Mathf.Clamp01(exposure), health01 = MaxHp > 0 ? (float)Hp / MaxHp : 1f,
                        timeLeftSeconds = timeLeft, riskTolerance = traits.riskTolerance, greed = greed, contested = contested,
                        needsHeal = Hp < MaxHp * 0.6f && (brain == null || brain.Agent == null ? Cash < director.run.Session.HealPrice : Cash - NpcHealParity.Reserve(director.config.npcHealPolicy, brain.Agent.Purse, traits.riskTolerance) < director.run.Session.HealPrice), // TNC-NPC-007 F6: spendable cash vs the real heal price
                    };
                    float s = ContinuousCompetition.CashScore(f);
                    if (contested && traits.archetype == ContestantArchetype.Opportunist) s *= pol.opportunistContestedFactor;
                    if (traits.archetype == ContestantArchetype.Rookie) s += (float)(rng.NextDouble() * 2.0 - 1.0) * pol.rookieNoise;
                    if (s > best) { best = s; pick = p; }
                }
            }
            if (pick == null) return null;
            cashTarget = pick; cashSince = Time.time; cashHpAtStart = Hp; cashKnocksAtStart = Knocks;
            CashDetoursStarted++;
            CashState = $"chose {pick.pickupId} ({pick.tier}, {pick.value}) score {best:0.00}";
            lv.ReportDetour(Who, true, false, 0f, 0, "");
            arriveRadius = 0.25f;
            State = $"cash detour → {pick.pickupId}";
            return pick.Position;
        }

        float TimeLeft(Level02Controller lv, Vector3 pos) => (lv.Pursuit ? lv.DeadlineAt(pos) : lv.StageDeadline) - lv.LevelSeconds;

        bool Contested(Vector3 p, float myDist)
        {
            foreach (var o in director.LivingPositions)
            {
                var d = o - self.position; d.y = 0f;
                if (d.sqrMagnitude < 0.01f) continue; // me
                var od = o - p; od.y = 0f;
                if (od.magnitude + 1f < myDist) return true;
            }
            return false;
        }

        static bool ArmCovers(Level02Controller lv, Vector3 p)
        {
            foreach (var arm in lv.Arms)
            {
                var rel = p - arm.pivot; rel.y = 0f;
                float reach = new Vector2(arm.tip.x - arm.pivot.x, arm.tip.z - arm.pivot.z).magnitude;
                if (rel.magnitude <= reach + 0.6f) return true;
            }
            return false;
        }

        /// <summary>Ends the current detour (reporting it), resumes the route and starts the anti-oscillation cooldown.</summary>
        void EndCash(bool abandoned, string why)
        {
            if (cashTarget == null) return;
            var lv = Level;
            float secs = Time.time - cashSince;
            int dmg = Mathf.Max(0, cashHpAtStart - Hp);
            if (abandoned) CashDetoursAbandoned++;
            CashState = (abandoned ? "abandoned " : "collected ") + cashTarget.pickupId + " (" + why + ")";
            lv?.ReportDetour(Who, false, abandoned, secs, dmg, why);
            cashTarget = null; cashSince = -1f;
            cashCooldownUntil = Time.time + 3f;
            relocalize = true;
        }

        /// <summary>
        /// Continuous stages: a plain waypoint is good enough when the contestant is (a) within radius + 2.5 m and already closer to the
        /// next node than the waypoint itself is (it got past it), or (b) within radius + 1.6 m while another contestant stands on the node
        /// (a crowd holds the spot). Pure route bookkeeping: no movement, no shortcut through obstacles (the next node is the normal one).
        /// </summary>
        bool PassedOrCrowded(L02RouteNode wp, Vector3 pos, float d)
        {
            if (wp.next.Count == 0 || d > wp.radius + 2.5f || Mathf.Abs(wp.Position.y - pos.y) > 1.8f) return false;
            foreach (var n in wp.next)
            {
                if (n == null) continue;
                float wpToNext = Flat(n.Position - wp.Position).magnitude, meToNext = Flat(n.Position - pos).magnitude;
                if (meToNext + 0.3f < wpToNext) return true;
            }
            if (d > wp.radius + 1.6f) return false;
            foreach (var o in director.LivingPositions)
            {
                var od = o - self.position; od.y = 0f;
                if (od.sqrMagnitude < 0.01f) continue; // me
                var on = o - wp.Position; on.y = 0f;
                if (on.magnitude <= wp.radius) return true;
            }
            return false;
        }

        /// <summary>Knocked down / reset: any detour is dropped (re-evaluated after recovery).</summary>
        public void DropCashTarget(string why) => EndCash(true, why);
    }
}
