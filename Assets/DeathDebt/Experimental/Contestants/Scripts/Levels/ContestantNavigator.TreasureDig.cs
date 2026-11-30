using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 Workstream A — a qualified NPC's Treasure Dig behaviour (no hive mind: each contestant picks its own column with
    /// personal noise and contention avoidance; it only reacts to what anyone can see — uncovered chests and open columns).
    /// <list type="bullet">
    /// <item>Non-participants (deterministic per contestant and attempt) stay resting in the pen: still qualified.</item>
    /// <item>Route: pen → arena entrance → ramp top → the field. No NPC needs another contestant's path: every column starts at the surface.</item>
    /// <item>An uncovered, unclaimed chest within notice range pre-empts digging (it may be contested; the first completed hold wins).</item>
    /// <item>Otherwise dig the chosen column down; re-plan when the target disappears (shared terrain), after 12 s, or on a stall.</item>
    /// <item>Climbing out of a hole is ordinary movement: a jump when the goal is higher and the body is blocked (never a teleport).</item>
    /// </list>
    /// </summary>
    public partial class ContestantNavigator
    {
        public struct DigPlanInfo { public bool active; public int cell; public TreasureDigRules.Chest chest; public Vector3 stand; public string why; }
        public DigPlanInfo DigPlan { get; private set; }
        /// <summary>True while the goal comes from the Treasure Dig (the brain then softens crowd/wall penalties and skips ledge probing:
        /// the arena has no lethal ledge, and qualified contestants packed at the 4 m gateway otherwise all chose to hold).</summary>
        public bool DigMode { get; private set; }
        float digPlanSince, digStallT, digNextThink, digLastT;
        Vector3 digLastPos;

        /// <summary>Qualified-contestant goal while the course's Treasure Dig is open. Null = stay in the pen (resting).</summary>
        Vector3? TreasureDigGoal(Level02Controller lv, Vector3 pos, ref float arriveRadius)
        {
            var dig = lv.Dig;
            var agent = brain != null ? brain.Agent : null;
            if (dig == null || !dig.IsOpen || agent != null && !dig.Participates(agent)) { DigPlan = default; return null; } // agent == null: the QA autopilot human (always digs)
            Waiting = false;
            DigMode = true;
            // 1) route into the arena
            if (!dig.InArena(pos))
            {
                DigPlan = new DigPlanInfo { active = true, cell = -1, why = "to the dig" };
                arriveRadius = 0.6f;
                if (dig.entrancePoint != null && dig.rampTop != null)
                {
                    var ent = dig.entrancePoint.position; var top = dig.rampTop.position;
                    // a waypoint is "passed" once within 1.2 m of it or beyond it (the first build waited 0.2 m short of the opening forever)
                    bool pastEntrance = Vector3.Dot(pos - ent, dig.entrancePoint.forward) > -1.2f;
                    State = pastEntrance ? "dig: up the ramp" : "dig: to the arena entrance";
                    return pastEntrance ? top : ent;
                }
                State = "dig: to the arena";
                return dig.ColumnTop(dig.cols / 2, 0);
            }
            // 2) contested treasure first
            var plan = DigPlan;
            var seen = dig.NoticedChest(pos);
            int maxAhead = traits.riskTolerance + traits.objectiveAttraction > 1.1f ? 2 : 1; // greedier contestants contest more
            if (seen != null && traits.riskTolerance + traits.objectiveAttraction > 0.35f && dig.PursuersAhead(seen, agent, pos) < maxAhead)
            {
                var top = dig.ChestTop(seen);
                plan = new DigPlanInfo { active = true, cell = -1, chest = seen, stand = dig.StandPointFor(pos, top, 0.7f), why = "race to chest " + seen.id };
                DigPlan = plan;
                State = "dig: " + plan.why;
                arriveRadius = 0.3f;
                TickDigClimb(pos, plan.stand);
                return plan.stand;
            }
            // 3) dig a column
            bool valid = plan.active && plan.chest == null && plan.cell >= 0 && dig.Rules.CanDig(plan.cell);
            if (!valid && plan.active && plan.chest == null && plan.cell >= 0)
            {
                // the column moved on (someone dug our block): keep the same column if it still has a diggable block
                dig.Rules.Coords(plan.cell, out var c, out var r, out _);
                int next = dig.Rules.TopDiggable(c, r);
                if (next >= 0) { plan.cell = next; valid = true; }
            }
            if (!valid || Time.time - digPlanSince > 12f || digStallT > 3f)
            {
                if (Time.time < digNextThink && valid) { }
                else
                {
                    int cell = dig.PickColumn(agent, pos, rng, digStallT > 3f ? plan.cell : -1);
                    digPlanSince = Time.time; digStallT = 0f; digNextThink = Time.time + 0.5f;
                    if (cell < 0) { DigPlan = default; State = "dig: field dug out — resting"; return null; }
                    plan = new DigPlanInfo { active = true, cell = cell, why = "dig" };
                }
            }
            var target = dig.CellCenter(plan.cell);
            plan.stand = dig.StandPointFor(pos, target, 0.85f);
            DigPlan = plan;
            State = "dig: column";
            arriveRadius = 0.35f;
            TickDigClimb(pos, plan.stand);
            return plan.stand;
        }

        /// <summary>Climb out of a dug hole: when the goal is higher and the body has not moved for 0.5 s, jump (ordinary movement).</summary>
        void TickDigClimb(Vector3 pos, Vector3 goal)
        {
            float dt = Mathf.Clamp(Time.time - digLastT, 0f, 1f); // Goal() runs once per decision (0.15–0.45 s), not per frame
            digLastT = Time.time;
            float moved = Flat(pos - digLastPos).magnitude;
            digLastPos = pos;
            bool far = Flat(goal - pos).magnitude > 0.6f;
            if (far && moved < 0.15f * Mathf.Max(0.05f, dt)) digStallT += dt; else digStallT = Mathf.Max(0f, digStallT - dt);
            if (far && motor.IsGrounded && digStallT > 0.5f && digStallT < 3f && goal.y > pos.y + 0.25f && Time.time - lastJumpAt > 0.8f)
            {
                lastJumpAt = Time.time;
                input.RequestJump("dig:climb");
            }
        }
    }
}
