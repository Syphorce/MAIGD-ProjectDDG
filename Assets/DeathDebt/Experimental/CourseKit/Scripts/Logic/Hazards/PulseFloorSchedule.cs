using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>Canonical H10 phases (EXP-01 README §6.4). Only Active can impact; Warning + Active = "hot".</summary>
    public enum PulseFloorPhase { Idle = 0, Preview = 1, Warning = 2, Active = 3, Cooldown = 4 }

    /// <summary>How each cycle orders the groups (tuning H10.P15).</summary>
    public enum PulseFloorOrder
    {
        /// <summary>Fisher–Yates permutation per cycle from one <see cref="System.Random"/>(seed) built at reset; no back-to-back repeat across cycles.</summary>
        SeededPermutationPerCycle = 0,
        /// <summary>G1, G2, … every cycle (calibration).</summary>
        FixedOrder = 1
    }

    /// <summary>Phase lengths in whole fixed steps (ticks). Built from seconds with <see cref="FromSeconds"/>.</summary>
    public struct PulseFloorTimings
    {
        public int preview, warning, active, cooldown, stride, rest, firstDelay;

        public int Total { get { return preview + warning + active + cooldown; } }

        public static int Ticks(double seconds, double dt) { return Math.Max(1, (int)Math.Round(seconds / dt)); }

        /// <summary>Rounds every value to whole fixed steps (min 1 tick; rest may be 0).</summary>
        public static PulseFloorTimings FromSeconds(double preview, double warning, double active, double cooldown,
                                                    double stride, double rest, double firstDelay, double dt)
        {
            return new PulseFloorTimings
            {
                preview = Ticks(preview, dt), warning = Ticks(warning, dt), active = Ticks(active, dt), cooldown = Ticks(cooldown, dt),
                stride = Ticks(stride, dt), rest = Math.Max(0, (int)Math.Round(rest / dt)), firstDelay = Math.Max(0, (int)Math.Round(firstDelay / dt))
            };
        }

        public bool SameAs(PulseFloorTimings o)
        {
            return preview == o.preview && warning == o.warning && active == o.active && cooldown == o.cooldown &&
                   stride == o.stride && rest == o.rest && firstDelay == o.firstDelay;
        }
    }

    /// <summary>One group activation (one "step"). Its timings are snapshotted at its start, so a tuning change never alters a running activation.</summary>
    public struct PulseFloorActivation
    {
        public int group;
        /// <summary>Session-wide serial (only increases, never reset) = the hit key's activation number.</summary>
        public long serial;
        public int cycle;
        public int stepInCycle;
        public long start;
        public PulseFloorTimings t;

        public long WarningStart { get { return start + t.preview; } }
        public long ActiveStart { get { return start + t.preview + t.warning; } }
        public long ActiveEnd { get { return ActiveStart + t.active; } }
        public long End { get { return ActiveEnd + t.cooldown; } }

        public PulseFloorPhase PhaseAt(long tick)
        {
            if (tick < start || tick >= End) return PulseFloorPhase.Idle;
            if (tick < WarningStart) return PulseFloorPhase.Preview;
            if (tick < ActiveStart) return PulseFloorPhase.Warning;
            if (tick < ActiveEnd) return PulseFloorPhase.Active;
            return PulseFloorPhase.Cooldown;
        }

        /// <summary>Tick at which the phase that contains <paramref name="tick"/> ends.</summary>
        public long PhaseEndAt(long tick)
        {
            if (tick < WarningStart) return WarningStart;
            if (tick < ActiveStart) return ActiveStart;
            if (tick < ActiveEnd) return ActiveEnd;
            return End;
        }

        public long PhaseStartAt(long tick)
        {
            if (tick < WarningStart) return start;
            if (tick < ActiveStart) return WarningStart;
            if (tick < ActiveEnd) return ActiveStart;
            return ActiveEnd;
        }
    }

    /// <summary>A phase change raised by the schedule (cue sheet 06 §4.1 PulseFloorCue source). Idle = the activation ended.</summary>
    public struct PulseFloorEvent
    {
        public int group;
        public long serial;
        public int cycle;
        public PulseFloorPhase phase;
        public long tick;
    }

    /// <summary>
    /// TNC-LEP-003 S03 H10: the hazard-local deterministic clock. Pure logic; advanced one fixed step per <see cref="Advance"/>.
    /// <para><b>Schedule.</b> After <see cref="Reset"/> the first step starts at <c>firstDelay</c>. Each step = one group runs
    /// Preview → Warning → Active → Cooldown. Steps of a cycle start <c>stride</c> apart; after the last step of a cycle the next
    /// cycle starts <c>stride + rest</c> later. Group order per cycle comes from one <see cref="System.Random"/>(seed) built at
    /// reset (Fisher–Yates, no back-to-back repeat across the cycle boundary).</para>
    /// <para><b>SR-2 runtime guard.</b> A step may start only when its group is Idle and its Warning would begin no earlier than
    /// the end of every live Active (so at most one group is ever hot = Warning ∪ Active). With validated timings the guard never
    /// fires; after a mid-run tuning change or an operator trigger it defers the start (counted in <see cref="DeferredTicks"/>).</para>
    /// <para><b>Activation serial.</b> Increases by one per started step for the whole life of this object (not reset), so a hit
    /// key (piece, group, serial) is never reused.</para>
    /// </summary>
    public sealed class PulseFloorSchedule
    {
        readonly List<PulseFloorActivation> live = new List<PulseFloorActivation>(4);
        readonly List<int[]> orders = new List<int[]>();
        Random rng;
        long serial;
        long nextStepTick;
        int nextCycle, nextStepInCycle;
        long lastStart = -1;
        bool lastWasEndOfCycle;

        public int GroupCount { get; private set; }
        public PulseFloorOrder Order { get; private set; }
        public int Seed { get; private set; }
        /// <summary>Fixed steps since the last reset.</summary>
        public long Tick { get; private set; }
        /// <summary>False = manual mode: a step starts only on <see cref="TryTrigger"/>.</summary>
        public bool AutoRun { get; set; }
        /// <summary>Timings used by activations started from now on.</summary>
        public PulseFloorTimings Timings { get; private set; }
        /// <summary>Serial of the most recently started activation (0 = none yet in this object's life).</summary>
        public long Serial { get { return serial; } }
        /// <summary>Cycle of the most recently started step (0 before the first).</summary>
        public int CycleIndex { get; private set; }
        public int StepsStarted { get; private set; }
        /// <summary>Ticks a due step waited for the SR-2 guard (0 with validated timings and no operator action).</summary>
        public int DeferredTicks { get; private set; }
        public long NextStepTick { get { return nextStepTick; } }
        public IList<PulseFloorActivation> Live { get { return live.AsReadOnly(); } }

        public PulseFloorSchedule(int groupCount, PulseFloorOrder order, long serialStart = 0)
        {
            if (groupCount < 2) throw new ArgumentOutOfRangeException("groupCount", "needs at least 2 groups");
            GroupCount = groupCount;
            Order = order;
            serial = Math.Max(0, serialStart);
            AutoRun = true;
        }

        /// <summary>Phase 0: tick 0, cycle 0, nothing live, same seed ⇒ same order. The activation serial keeps counting.</summary>
        public void Reset(int seed, PulseFloorTimings timings)
        {
            Seed = seed;
            Timings = timings;
            Tick = 0;
            live.Clear();
            orders.Clear();
            rng = new Random(seed);
            nextCycle = 0; nextStepInCycle = 0;
            nextStepTick = timings.firstDelay;
            lastStart = -1; lastWasEndOfCycle = false;
            CycleIndex = 0; StepsStarted = 0; DeferredTicks = 0;
        }

        /// <summary>New timings for activations started from now on; the pending start is re-timed from the last start.</summary>
        public void SetTimings(PulseFloorTimings timings)
        {
            Timings = timings;
            nextStepTick = lastStart < 0 ? timings.firstDelay : lastStart + timings.stride + (lastWasEndOfCycle ? timings.rest : 0);
        }

        // ---- order ------------------------------------------------------------------------------------------------

        /// <summary>Group order of a cycle (generated on demand, in cycle order, from the reset RNG).</summary>
        public int[] OrderForCycle(int cycle)
        {
            if (cycle < 0) throw new ArgumentOutOfRangeException("cycle");
            while (orders.Count <= cycle) orders.Add(Generate(orders.Count > 0 ? orders[orders.Count - 1] : null));
            return (int[])orders[cycle].Clone();
        }

        int[] Generate(int[] previous)
        {
            var o = new int[GroupCount];
            for (int i = 0; i < o.Length; i++) o[i] = i;
            if (Order == PulseFloorOrder.SeededPermutationPerCycle)
            {
                for (int i = o.Length - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    int tmp = o[i]; o[i] = o[j]; o[j] = tmp;
                }
                // no back-to-back repeat: the old second differs from the old first (= previous last)
                if (previous != null && o[0] == previous[previous.Length - 1]) { int tmp = o[0]; o[0] = o[1]; o[1] = tmp; }
            }
            return o;
        }

        public int PeekNextGroup() { return OrderForCycleNoCopy(nextCycle)[nextStepInCycle]; }

        int[] OrderForCycleNoCopy(int cycle)
        {
            while (orders.Count <= cycle) orders.Add(Generate(orders.Count > 0 ? orders[orders.Count - 1] : null));
            return orders[cycle];
        }

        // ---- clock ------------------------------------------------------------------------------------------------

        /// <summary>Advances one fixed step and appends every phase change (and step start) to <paramref name="events"/>.</summary>
        public void Advance(List<PulseFloorEvent> events)
        {
            Tick++;
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var a = live[i];
                var before = a.PhaseAt(Tick - 1);
                var now = a.PhaseAt(Tick);
                if (before != now && events != null)
                    events.Add(new PulseFloorEvent { group = a.group, serial = a.serial, cycle = a.cycle, phase = now, tick = Tick });
                if (Tick >= a.End) live.RemoveAt(i);
            }
            if (AutoRun && Tick >= nextStepTick)
            {
                string why;
                if (!TryStartNext(events, out why)) DeferredTicks++;
            }
        }

        bool CanStart(int group, PulseFloorTimings t, out string why)
        {
            foreach (var a in live)
            {
                if (a.group == group) { why = "G" + (group + 1) + " is still " + a.PhaseAt(Tick); return false; }
                if (Tick + t.preview < a.ActiveEnd)
                {
                    why = "G" + (a.group + 1) + " is " + a.PhaseAt(Tick) + "; starting now would overlap two hot groups for " +
                          (a.ActiveEnd - Tick - t.preview) + " fixed steps (SR-2)";
                    return false;
                }
            }
            why = null;
            return true;
        }

        bool TryStartNext(List<PulseFloorEvent> events, out string why)
        {
            int g = PeekNextGroup();
            var t = Timings;
            if (!CanStart(g, t, out why)) return false;
            serial++;
            var a = new PulseFloorActivation { group = g, serial = serial, cycle = nextCycle, stepInCycle = nextStepInCycle, start = Tick, t = t };
            live.Add(a);
            CycleIndex = nextCycle;
            StepsStarted++;
            lastStart = Tick;
            lastWasEndOfCycle = nextStepInCycle == GroupCount - 1;
            if (lastWasEndOfCycle) { nextCycle++; nextStepInCycle = 0; }
            else nextStepInCycle++;
            nextStepTick = Tick + t.stride + (lastWasEndOfCycle ? t.rest : 0);
            if (events != null) events.Add(new PulseFloorEvent { group = g, serial = a.serial, cycle = a.cycle, phase = PulseFloorPhase.Preview, tick = Tick });
            return true;
        }

        /// <summary>
        /// Lab TRIGGER (design 04 §2.2): the next group in the order starts NOW at Preview, and the automatic schedule continues
        /// from it. Refused (false + reason) when it would break SR-2 or its group is still live.
        /// </summary>
        public bool TryTrigger(List<PulseFloorEvent> events, out string reason)
        {
            return TryStartNext(events, out reason);
        }

        /// <summary>
        /// Lab STEP: advances whole fixed steps until the next phase boundary (any phase change or step start). Returns the ticks
        /// advanced (0 when nothing can happen: manual mode with nothing live). Capped at <paramref name="maxTicks"/>.
        /// </summary>
        public int AdvanceToNextBoundary(List<PulseFloorEvent> events, int maxTicks)
        {
            if (!AutoRun && live.Count == 0) return 0;
            var tmp = events ?? new List<PulseFloorEvent>();
            int before = tmp.Count;
            for (int i = 1; i <= maxTicks; i++)
            {
                Advance(tmp);
                if (tmp.Count > before) return i;
            }
            return maxTicks;
        }

        // ---- queries ----------------------------------------------------------------------------------------------

        public PulseFloorPhase GroupPhase(int group)
        {
            foreach (var a in live) if (a.group == group) return a.PhaseAt(Tick);
            return PulseFloorPhase.Idle;
        }

        public bool TryGetActivation(int group, out PulseFloorActivation activation)
        {
            foreach (var a in live) if (a.group == group) { activation = a; return true; }
            activation = default(PulseFloorActivation);
            return false;
        }

        /// <summary>Fixed steps already spent in the group's current phase (0 when Idle).</summary>
        public long TicksInPhase(int group)
        {
            PulseFloorActivation a;
            return TryGetActivation(group, out a) ? Tick - a.PhaseStartAt(Tick) : 0;
        }

        /// <summary>The group in Warning or Active, or −1. SR-2: never more than one.</summary>
        public int HotGroup()
        {
            foreach (var a in live) { var p = a.PhaseAt(Tick); if (p == PulseFloorPhase.Warning || p == PulseFloorPhase.Active) return a.group; }
            return -1;
        }

        public int HotGroupCount()
        {
            int n = 0;
            foreach (var a in live) { var p = a.PhaseAt(Tick); if (p == PulseFloorPhase.Warning || p == PulseFloorPhase.Active) n++; }
            return n;
        }

        /// <summary>The group whose tiles can impact now, or −1; <paramref name="activation"/> = its activation.</summary>
        public int ActiveGroup(out PulseFloorActivation activation)
        {
            foreach (var a in live) if (a.PhaseAt(Tick) == PulseFloorPhase.Active) { activation = a; return a.group; }
            activation = default(PulseFloorActivation);
            return -1;
        }

        /// <summary>Fixed steps until the next phase boundary (live phase change or due step start); 0 if nothing is pending.</summary>
        public long TicksToNextBoundary()
        {
            long best = long.MaxValue;
            foreach (var a in live) { long e = a.PhaseEndAt(Tick) - Tick; if (e < best) best = e; }
            if (AutoRun) { long s = Math.Max(0, nextStepTick - Tick); if (s < best) best = s; }
            return best == long.MaxValue ? 0 : best;
        }

        // ---- prediction (cannon composition) ------------------------------------------------------------------------

        /// <summary>Independent copy (same seed, same order position, same live activations). The copy keeps its own serial.</summary>
        public PulseFloorSchedule Clone()
        {
            var c = new PulseFloorSchedule(GroupCount, Order, serial);
            c.Seed = Seed; c.Timings = Timings; c.Tick = Tick; c.AutoRun = AutoRun;
            c.rng = new Random(Seed);
            for (int i = 0; i < orders.Count; i++) c.orders.Add(c.Generate(i > 0 ? c.orders[i - 1] : null));
            c.live.AddRange(live);
            c.nextStepTick = nextStepTick; c.nextCycle = nextCycle; c.nextStepInCycle = nextStepInCycle;
            c.lastStart = lastStart; c.lastWasEndOfCycle = lastWasEndOfCycle;
            c.CycleIndex = CycleIndex; c.StepsStarted = StepsStarted; c.DeferredTicks = DeferredTicks;
            return c;
        }

        /// <summary>
        /// For each group: will it be dangerous (Warning or Active; plus Preview when <paramref name="includePreview"/>) at any tick
        /// in [now, now + horizonTicks]? Assumes the clock keeps running with no operator pause/trigger/step and no tuning change.
        /// </summary>
        public void Forecast(int horizonTicks, bool includePreview, bool[] dangerWithin)
        {
            for (int g = 0; g < dangerWithin.Length; g++) dangerWithin[g] = false;
            var sim = Clone();
            for (int i = 0; i <= horizonTicks; i++)
            {
                foreach (var a in sim.live)
                {
                    var p = a.PhaseAt(sim.Tick);
                    if (p == PulseFloorPhase.Warning || p == PulseFloorPhase.Active || (includePreview && p == PulseFloorPhase.Preview))
                        if (a.group < dangerWithin.Length) dangerWithin[a.group] = true;
                }
                if (i < horizonTicks) sim.Advance(null);
            }
        }

        /// <summary>
        /// The first window within the horizon in which no group is hot and that lasts at least <paramref name="minTicks"/>
        /// (e.g. a cannon shot's flight). <paramref name="startOffset"/> = ticks from now (0 = now), <paramref name="length"/> = ticks
        /// until a group becomes hot again (a window still open at the horizon end is counted up to it). False if none.
        /// </summary>
        public bool NextQuietWindow(int horizonTicks, out int startOffset, out int length, int minTicks = 1)
        {
            startOffset = -1; length = 0;
            var sim = Clone();
            int start = -1, len = 0;
            for (int i = 0; i <= horizonTicks; i++)
            {
                bool hot = sim.HotGroupCount() > 0;
                if (!hot) { if (start < 0) { start = i; len = 0; } len++; }
                else if (start >= 0)
                {
                    if (len >= minTicks) { startOffset = start; length = len; return true; }
                    start = -1; len = 0;
                }
                if (i < horizonTicks) sim.Advance(null);
            }
            if (start >= 0 && len >= minTicks) { startOffset = start; length = len; return true; }
            return false;
        }
    }
}
