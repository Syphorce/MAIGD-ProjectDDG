using System;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S03 H09: the SCHEDULED extension of a piston (metres along its stroke, 0 = retracted rest, + = toward
    /// the lane, − = the small "wind-up" tell away from the lane during Warning). Pure function of (phase, step), so the
    /// pose after any reset is exact. The runtime never applies more than this; it may apply less (halt / early retract).
    /// </summary>
    public static class PistonStroke
    {
        public static double Scheduled(PistonPhase phase, int stepInPhase, int phaseSteps, double stroke, double windUp)
        {
            double t = phaseSteps <= 0 || phaseSteps == PistonCycleMachine.WaitForever
                ? 1.0 : Math.Min(1.0, Math.Max(0.0, (double)stepInPhase / phaseSteps));
            if (stroke < 0) stroke = 0;
            if (windUp < 0) windUp = 0;
            switch (phase)
            {
                case PistonPhase.Warning: return -windUp * t;
                case PistonPhase.Advance: return -windUp + (stroke + windUp) * t;
                case PistonPhase.Dwell: return stroke;
                case PistonPhase.Retract: return stroke * (1.0 - t);
                default: return 0.0;   // Idle, Off
            }
        }

        public static double Scheduled(PistonCycleMachine m, double stroke, double windUp)
        {
            return Scheduled(m.Phase, m.StepInPhase, m.PhaseSteps, stroke, windUp);
        }

        /// <summary>Largest distance a head may travel in one fixed step while advancing (m).</summary>
        public static double MaxAdvanceStep(double stroke, double windUp, int advanceSteps)
        {
            return advanceSteps < 1 ? stroke + windUp : (stroke + windUp) / advanceSteps;
        }
    }

    /// <summary>What the runtime found in the volume a piston was about to sweep.</summary>
    public enum PistonObstruction
    {
        None = 0,
        /// <summary>A CourseActor collider (player capsule or ragdoll part): halt, and in Advance one keyed impact.</summary>
        Actor = 1,
        /// <summary>Any other movable body (rigidbody, test dummy, carryable): halt, no impact.</summary>
        Body = 2,
        /// <summary>An actor is down (ragdoll / get-up, capsule OFF) near the gate: hold open, no impact.</summary>
        ActorDownNearby = 3
    }

    /// <summary>
    /// Per-piston safety state for one cycle (engine-free). Invariant: inside a cycle the extension cap never increases,
    /// so a halted piston can never re-advance into the space it stopped short of. Every INCREASE of the applied extension
    /// must be cleared by the runtime's probe first (<see cref="NeedsProbe"/>); decreases (wind-up, retract, early retract)
    /// move away from the lane and are always allowed.
    /// </summary>
    public sealed class PistonActuator
    {
        public const double Epsilon = 1e-6;

        /// <summary>Applied extension (m).</summary>
        public double Offset { get; private set; }
        /// <summary>Upper bound on the extension for the rest of this cycle (+∞ = none).</summary>
        public double Cap { get; private set; } = double.PositiveInfinity;
        /// <summary>Latched halt in this cycle (an Advance step was refused).</summary>
        public bool Halted { get; private set; }
        public PistonObstruction HaltCause { get; private set; }
        /// <summary>This piston already sent its one impact this cycle.</summary>
        public bool HitIssued { get; set; }
        public bool RetractingEarly { get; private set; }

        double latchedAt;
        double earlyRetractPerStep;

        /// <summary>Warning entry: a fresh cycle, no cap, no halt, no hit.</summary>
        public void BeginCycle()
        {
            Cap = double.PositiveInfinity;
            Halted = false;
            HaltCause = PistonObstruction.None;
            HitIssued = false;
            RetractingEarly = false;
        }

        /// <summary>Reset / disarm: parked retracted (moving AWAY from the lane), cycle state cleared.</summary>
        public void SnapRest()
        {
            Offset = 0.0;
            BeginCycle();
        }

        /// <summary>Shrinks the cap while retracting early (call once per fixed step, before <see cref="Desired"/>).</summary>
        public void TickCap()
        {
            if (!RetractingEarly) return;
            double floor = Math.Min(latchedAt, 0.0);
            Cap = Math.Max(floor, Cap - earlyRetractPerStep);
        }

        public double Desired(double scheduled)
        {
            return Math.Min(scheduled, Cap);
        }

        public bool NeedsProbe(double target)
        {
            return target > Offset + Epsilon;
        }

        /// <summary>Apply a cleared (or non-advancing) target.</summary>
        public void Apply(double target)
        {
            Offset = target;
        }

        /// <summary>
        /// Latch a halt at the CURRENT offset (the refused step is not applied). <paramref name="retractEarlyPerStep"/> &gt; 0:
        /// the cap then shrinks back to the rest pose at that rate (early retract); 0: hold here until the scheduled Retract
        /// passes below. Only the first latch of a cycle sets the cause.
        /// </summary>
        public void Latch(PistonObstruction cause, double retractEarlyPerStep)
        {
            if (!Halted)
            {
                Halted = true;
                HaltCause = cause;
            }
            latchedAt = Offset;
            Cap = Math.Min(Cap, Offset);
            if (retractEarlyPerStep > 0)
            {
                RetractingEarly = true;
                earlyRetractPerStep = retractEarlyPerStep;
            }
        }

        /// <summary>Entrapment guard: force an early retract from wherever the head is.</summary>
        public void ForceRetract(double perStep)
        {
            Latch(Halted ? HaltCause : PistonObstruction.Body, Math.Max(perStep, Epsilon));
        }
    }

    /// <summary>
    /// TNC-LEP-003 S03 H09 hit identity. Key = (piece, lane, activation) via <see cref="CourseHitKey.For"/>. The lane is
    /// the piston's HIT GROUP: PerGate = every piston of the gate shares lane 0 (both jaws of one closing = one effect, the
    /// work-order "no duplicate piston-jaw deduction"); PerPiston = lane = piston index (one effect per piston per cycle).
    /// The activation is the piece's session-monotonic cycle counter (never reset, so a reset never revives an old key).
    /// </summary>
    public static class PistonHitKeys
    {
        public static int Lane(bool perPiston, int pistonIndex)
        {
            return perPiston ? pistonIndex : 0;
        }

        public static CourseHitKey For(int pieceSource, bool perPiston, int pistonIndex, long activation)
        {
            return CourseHitKey.For(pieceSource, Lane(perPiston, pistonIndex), activation);
        }
    }

    /// <summary>
    /// TNC-LEP-003 S03 H09 clearance arithmetic (B-9). All heights are above the floor, in metres, for the
    /// FirstPersonPlayerMotor capsule: the controller's centre is h/2 + skin, so the capsule TOP is h + skin. While the
    /// CharacterController walks into an obstacle its auto-step lifts the capsule by stepOffset during the sideways sweep
    /// (motor comment P05 r5: a 0.92 m slide capsule met a 1.05 m bar), so the EFFECTIVE top when entering under an
    /// overhead edge is h + skin + stepOffset (0.30 standing/crouched, 0.05 while sliding).
    /// </summary>
    public static class PistonClearance
    {
        public const double CharacterSkin = 0.02;

        public static double CapsuleTop(double height, double skin)
        {
            return height + skin;
        }

        public static double SweepTop(double height, double skin, double stepOffset)
        {
            return height + skin + stepOffset;
        }

        public struct CeilingReport
        {
            public double standTop, crouchTop, slideTop;
            public double standSweepTop, crouchSweepTop, slideSweepTop;
            /// <summary>Lowest point the probe ever reaches: dwell underside − probe skin.</summary>
            public double lowestProbe;
            /// <summary>Dwell underside − crouch effective sweep top.</summary>
            public double crouchMargin;
            public double slideMargin;
            /// <summary>Stand top − dwell underside (a standing player cannot walk under a lowered ceiling).</summary>
            public double standBlockMargin;
            /// <summary>Retracted underside − standing EFFECTIVE sweep top 2.32 (a standing runner passes a retracted ceiling without the step lift snagging its edge).</summary>
            public double standPassRetractedMargin;
            /// <summary>Range of the underside when a halt on a standing capsule latches: (min, max].</summary>
            public double haltedUndersideMin, haltedUndersideMax;
            public bool crouchPasses, slidePasses, crouchNeverProbed, standBlocked, standPassesRetracted, haltClearOfStand;
            public bool Ok { get { return crouchPasses && slidePasses && crouchNeverProbed && standBlocked && standPassesRetracted && haltClearOfStand; } }
        }

        /// <param name="dwellUnderside">Lowest underside height of the ceiling head (Dwell).</param>
        /// <param name="retractedUnderside">Underside at rest.</param>
        /// <param name="probeSkin">Extra depth of the halt probe below the next underside.</param>
        /// <param name="maxStep">Largest underside drop in one fixed step (stroke+windUp)/advanceSteps.</param>
        /// <param name="minMargin">Required margin for pass/block decisions.</param>
        public static CeilingReport Ceiling(double dwellUnderside, double retractedUnderside, double probeSkin, double maxStep,
                                            double standH, double crouchH, double slideH,
                                            double stepOffset, double slideStepOffset, double skin, double minMargin)
        {
            var r = new CeilingReport
            {
                standTop = CapsuleTop(standH, skin),
                crouchTop = CapsuleTop(crouchH, skin),
                slideTop = CapsuleTop(slideH, skin),
                standSweepTop = SweepTop(standH, skin, stepOffset),
                crouchSweepTop = SweepTop(crouchH, skin, stepOffset),
                slideSweepTop = SweepTop(slideH, skin, slideStepOffset),
                lowestProbe = dwellUnderside - probeSkin,
            };
            r.crouchMargin = dwellUnderside - r.crouchSweepTop;
            r.slideMargin = dwellUnderside - r.slideSweepTop;
            r.standBlockMargin = r.standTop - dwellUnderside;
            r.standPassRetractedMargin = retractedUnderside - r.standSweepTop;
            r.haltedUndersideMin = r.standTop + probeSkin;
            r.haltedUndersideMax = r.standTop + probeSkin + maxStep;
            r.crouchPasses = r.crouchMargin >= minMargin;
            r.slidePasses = r.slideMargin >= minMargin;
            r.crouchNeverProbed = r.lowestProbe > r.crouchSweepTop;
            r.standBlocked = r.standBlockMargin >= minMargin;
            r.standPassesRetracted = r.standPassRetractedMargin >= minMargin;
            // the halt latches with the underside strictly above stand top + probe skin, i.e. never touching the capsule
            r.haltClearOfStand = r.haltedUndersideMin > r.standTop && retractedUnderside > r.haltedUndersideMin;
            return r;
        }

        /// <summary>Gap between the two jaw faces at full stroke (m).</summary>
        public static double JawFullStrokeGap(double laneWidth, double stroke)
        {
            return laneWidth - 2.0 * stroke;
        }

        /// <summary>Smallest gap two halted jaws can leave around a centred capsule: each face stops &gt; probe skin away.</summary>
        public static double MinHaltedGap(double radius, double probeSkin)
        {
            return 2.0 * radius + 2.0 * probeSkin;
        }

        /// <summary>Seconds any part of a capsule (plus margin) is inside a span of <paramref name="spanLength"/> at speed v.</summary>
        public static double Exposure(double spanLength, double radius, double margin, double speed)
        {
            return speed <= 0 ? double.PositiveInfinity : (spanLength + 2.0 * radius + 2.0 * margin) / speed;
        }
    }
}
