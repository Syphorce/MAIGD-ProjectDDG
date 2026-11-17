using System;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>Course-only race lifecycle (TNC-MGPS-002 I2). Independent of RunStateMachine.</summary>
    public enum CourseState
    {
        /// <summary>Free roam. Pieces run, no clock. Also the practice/station state.</summary>
        Waiting,
        /// <summary>Player is standing in the start zone; the dwell timer is filling.</summary>
        Dwell,
        /// <summary>Official 5..0 countdown. Movement locked, pieces paused, race clock not running.</summary>
        Countdown,
        /// <summary>Race clock counts down. Pieces run.</summary>
        Running,
        Won,
        TimedOut,
        Defeated
    }

    /// <summary>Timing rules. All values are PROVISIONAL (TEMP) until the HCD approves them.</summary>
    [Serializable]
    public struct CourseRaceRules
    {
        public float dwellSeconds;      // HCD Q3: 3
        public float countdownSeconds;  // HCD Q3: 5 (shown 5,4,3,2,1,0)
        public float raceSeconds;       // HCD Q3: 300

        public static CourseRaceRules Default
        {
            get { return new CourseRaceRules { dwellSeconds = 3f, countdownSeconds = 5f, raceSeconds = 300f }; }
        }
    }

    /// <summary>What changed during one <see cref="CourseRaceMachine.Tick"/>.</summary>
    public struct CourseTick
    {
        public bool dwellStarted;
        public bool dwellReset;
        public bool countdownStarted;
        public bool raceStarted;
        public bool timedOut;
    }

    /// <summary>
    /// Pure state machine: Waiting -> Dwell -> Countdown -> Running -> Won | TimedOut | Defeated.
    /// No Unity types, so it is tested in Edit Mode without a scene.
    /// </summary>
    public sealed class CourseRaceMachine
    {
        CourseRaceRules rules;

        public CourseRaceMachine(CourseRaceRules rules)
        {
            SetRules(rules);
            State = CourseState.Waiting;
        }

        public CourseState State { get; private set; }

        /// <summary>True after a practice action (station teleport). Cleared when an official countdown starts.</summary>
        public bool Practice { get; private set; }

        /// <summary>Number of official runs started (countdown reached). Used for the door seed.</summary>
        public int RunIndex { get; private set; }

        public float DwellElapsed { get; private set; }
        public float CountdownRemaining { get; private set; }
        public float ClockRemaining { get; private set; }
        public CourseRaceRules Rules { get { return rules; } }

        public float DwellRemaining { get { return Math.Max(0f, rules.dwellSeconds - DwellElapsed); } }
        public float ClockElapsed { get { return rules.raceSeconds - ClockRemaining; } }

        /// <summary>The number to draw during the countdown: 5,4,3,2,1 and 0 at the instant the race starts.</summary>
        public int CountdownNumber
        {
            get { return CountdownRemaining <= 0f ? 0 : (int)Math.Ceiling(CountdownRemaining - 1e-4f); }
        }

        /// <summary>Hazards and movers run in free roam and during the race; never in the countdown or on a result.</summary>
        public bool PiecesActive
        {
            get { return State == CourseState.Waiting || State == CourseState.Dwell || State == CourseState.Running; }
        }

        public bool MovementLocked
        {
            get { return State == CourseState.Countdown || IsTerminal; }
        }

        public bool IsTerminal
        {
            get { return State == CourseState.Won || State == CourseState.TimedOut || State == CourseState.Defeated; }
        }

        public bool ClockRunning { get { return State == CourseState.Running; } }

        public void SetRules(CourseRaceRules r)
        {
            if (r.dwellSeconds < 0f) r.dwellSeconds = 0f;
            if (r.countdownSeconds < 0f) r.countdownSeconds = 0f;
            if (r.raceSeconds < 1f) r.raceSeconds = 1f;
            rules = r;
        }

        /// <summary>Advance by <paramref name="dt"/> seconds. <paramref name="playerInStartZone"/> is the live occupancy.</summary>
        public CourseTick Tick(float dt, bool playerInStartZone)
        {
            var tick = new CourseTick();
            if (dt < 0f) dt = 0f;

            switch (State)
            {
                case CourseState.Waiting:
                    if (playerInStartZone)
                    {
                        if (rules.dwellSeconds <= 0f)
                        {
                            // TNC-F06-006 (L-16/L-17): no dwell configured = the countdown starts on the entry tick itself.
                            // The countdown never cancels, so repeated in-zone ticks cannot start a second one.
                            StartCountdown(ref tick);
                            break;
                        }
                        State = CourseState.Dwell;
                        DwellElapsed = 0f;
                        tick.dwellStarted = true;
                    }
                    break;

                case CourseState.Dwell:
                    if (!playerInStartZone)
                    {
                        // HCD Q3: leaving the zone resets the dwell.
                        State = CourseState.Waiting;
                        DwellElapsed = 0f;
                        tick.dwellReset = true;
                        break;
                    }
                    DwellElapsed += dt;
                    if (DwellElapsed >= rules.dwellSeconds) StartCountdown(ref tick);
                    break;

                case CourseState.Countdown:
                    // Occupancy is ignored here on purpose: movement is locked, and a countdown never cancels.
                    CountdownRemaining -= dt;
                    if (CountdownRemaining <= 0f)
                    {
                        CountdownRemaining = 0f;
                        State = CourseState.Running;
                        ClockRemaining = rules.raceSeconds;
                        tick.raceStarted = true;
                    }
                    break;

                case CourseState.Running:
                    ClockRemaining -= dt;
                    if (ClockRemaining <= 0f)
                    {
                        ClockRemaining = 0f;
                        State = CourseState.TimedOut;
                        tick.timedOut = true;
                    }
                    break;
            }
            return tick;
        }

        /// <summary>Valid only while Running. Returns true exactly once per run.</summary>
        void StartCountdown(ref CourseTick tick)
        {
            State = CourseState.Countdown;
            CountdownRemaining = rules.countdownSeconds;
            ClockRemaining = rules.raceSeconds;
            Practice = false;
            RunIndex++;
            tick.countdownStarted = true;
        }

        public bool NotifyFinish()
        {
            if (State != CourseState.Running) return false;
            State = CourseState.Won;
            return true;
        }

        /// <summary>Course-only defeat (Health reached zero). Valid only while Running.</summary>
        public bool NotifyDefeated()
        {
            if (State != CourseState.Running) return false;
            State = CourseState.Defeated;
            return true;
        }

        /// <summary>
        /// A practice action (station teleport) was used. Refused during the countdown.
        /// An official race in progress is abandoned: the result can no longer be posted.
        /// </summary>
        public bool EnterPractice()
        {
            if (State == CourseState.Countdown) return false;
            State = CourseState.Waiting;
            Practice = true;
            DwellElapsed = 0f;
            ClockRemaining = 0f;
            return true;
        }

        /// <summary>Full restart: back to free roam, not practice.</summary>
        public void ResetToWaiting()
        {
            State = CourseState.Waiting;
            Practice = false;
            DwellElapsed = 0f;
            CountdownRemaining = 0f;
            ClockRemaining = 0f;
        }
    }
}
