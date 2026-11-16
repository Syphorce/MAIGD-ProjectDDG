using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>Lifecycle phase of one cannon shot, as the real simulation reports it (TNC-INTEG-003 F03).</summary>
    public enum CannonCuePhase
    {
        /// <summary>The warning started (<see cref="HazardSpawner"/> StartCannonShot): plate + live aim line are up, the cannon is (being) deployed.</summary>
        Warn,
        /// <summary>The projectile was launched (raised from <see cref="HazardRegistry.HazardLaunched"/>).</summary>
        Fire,
        /// <summary>TargetSnapshot (Half-Moon) only: the aim was captured at the launch instant; the flight never retargets after this.</summary>
        Lock,
        /// <summary>BoundedHoming (Cone) only: the projectile steers toward the player (turn rate capped) for <see cref="CannonCue.Seconds"/>.</summary>
        Homing,
        /// <summary>The shot is over: projectile finished/blocked, warning released without a launch, homing stopped, or a reset.</summary>
        End,
    }

    /// <summary>Why a shot's cue ended (only meaningful on <see cref="CannonCuePhase.End"/>).</summary>
    public enum CannonCueEndReason
    {
        None,
        /// <summary>The projectile finished (hit accepted, lifetime, arena edge).</summary>
        Finished,
        /// <summary>The projectile ended on level geometry (<see cref="HazardRegistry.HazardBlocked"/>).</summary>
        Blocked,
        /// <summary>The warning was released without a launch (ClearAll on wave end/defeat/restart, cannon destroyed, abandoned).</summary>
        Cancelled,
        /// <summary>BoundedHoming with a finite homingSeconds: steering stopped, the projectile now flies straight.</summary>
        HomingStopped,
        /// <summary>The cue source was disabled/reset; every open shot is closed.</summary>
        Reset,
    }

    /// <summary>
    /// One cue event for one cannon shot, raised by <see cref="HazardSpawner.CannonCueRaised"/> from the real simulation
    /// (never from a separate decorative timer). <see cref="ShotId"/> correlates the phases of one shot.
    /// </summary>
    public readonly struct CannonCue
    {
        public readonly int ShotId;
        public readonly CannonCuePhase Phase;
        /// <summary>The family, as the existing steering enum: Linear (Cube), TargetSnapshot (Half-Moon), BoundedHoming (Cone).</summary>
        public readonly HazardSteering Family;
        public readonly HazardKind Kind;
        public readonly string CannonId;
        /// <summary>Warn: the mount cue (plate) position. Fire/Homing: the muzzle. Lock: the captured snapshot aim point. End: last projectile position (or the plate).</summary>
        public readonly Vector3 Position;
        /// <summary>
        /// Warn only: real seconds from now until the launch, INCLUDING the cannon's deploy lead and the 0.2 s re-check
        /// extensions while it is not yet armed (e.g. Cube/Cone first shot from a hidden cannon ≈ 1.1 s, not the 0.9 s in data).
        /// Predicted from the cannon's actual state; accurate to about one frame per re-check.
        /// </summary>
        public readonly float WarnSeconds;
        /// <summary>Warn: the warning length in data (definition/override + Early Warning bonus). Homing: steering seconds. Otherwise 0.</summary>
        public readonly float Seconds;
        public readonly CannonCueEndReason EndReason;
        /// <summary>The hazard fired (may be null in pure tests).</summary>
        public readonly HazardDefinition Definition;

        public CannonCue(int shotId, CannonCuePhase phase, HazardSteering family, HazardKind kind, string cannonId, Vector3 position,
                         float warnSeconds, float seconds, CannonCueEndReason endReason, HazardDefinition definition)
        {
            ShotId = shotId;
            Phase = phase;
            Family = family;
            Kind = kind;
            CannonId = cannonId ?? "";
            Position = position;
            WarnSeconds = warnSeconds;
            Seconds = seconds;
            EndReason = endReason;
            Definition = definition;
        }

        public override string ToString() =>
            $"Shot {ShotId} {Phase} {Family} '{CannonId}'" + (Phase == CannonCuePhase.End ? $" ({EndReason})" : "") +
            (Phase == CannonCuePhase.Warn ? $" in {WarnSeconds:0.00}s (data {Seconds:0.00}s)" : "");
    }

    /// <summary>
    /// Pure arithmetic of when a cannon shot really launches. Mirrors HazardSpawner/HazardWarning/CannonMount: the
    /// warning completes at <c>warn</c> seconds if the cannon is Armed by then; otherwise the warning is extended by
    /// <c>retry</c> seconds until a check finds it Armed. A Retracting cannon must first become Hidden; the next check
    /// then schedules an immediate deploy.
    /// </summary>
    public static class CannonCueTiming
    {
        /// <param name="warn">Warning length (data + bonus).</param>
        /// <param name="retry">HazardSpawner.activationRetrySeconds.</param>
        /// <param name="state">The cannon's state right after StartCannonShot scheduled its deploy.</param>
        /// <param name="stateRemaining">Deploying/Retracting: seconds left in that motion.</param>
        /// <param name="deployLeadRemaining">Hidden: seconds until the scheduled deploy starts; +Infinity = none scheduled.</param>
        /// <param name="deploySeconds">CannonProfile.deploySeconds.</param>
        public static float PredictLaunchSeconds(float warn, float retry, CannonMount.MountState state, float stateRemaining,
                                                 float deployLeadRemaining, float deploySeconds)
        {
            warn = Mathf.Max(0f, warn);
            retry = Mathf.Max(0.0001f, retry);
            float armedAt;
            switch (state)
            {
                case CannonMount.MountState.Armed:
                    armedAt = 0f;
                    break;
                case CannonMount.MountState.Deploying:
                    armedAt = Mathf.Max(0f, stateRemaining);
                    break;
                case CannonMount.MountState.Retracting:
                    // Hidden after the retract; the first check at/after that schedules deploy(0).
                    armedAt = FirstCheckAtOrAfter(warn, retry, Mathf.Max(0f, stateRemaining)) + deploySeconds;
                    break;
                default: // Hidden
                    armedAt = float.IsPositiveInfinity(deployLeadRemaining)
                        ? warn + deploySeconds // the first check (at warn) schedules deploy(0)
                        : Mathf.Max(0f, deployLeadRemaining) + deploySeconds;
                    break;
            }
            return FirstCheckAtOrAfter(warn, retry, armedAt);
        }

        /// <summary>The first warning check time (warn, warn+retry, warn+2·retry, …) that is at or after <paramref name="t"/>.</summary>
        public static float FirstCheckAtOrAfter(float warn, float retry, float t)
        {
            if (t <= warn) return warn;
            int k = Mathf.CeilToInt((t - warn) / retry - 1e-4f);
            return warn + Mathf.Max(0, k) * retry;
        }
    }

    /// <summary>
    /// Pure bookkeeping behind <see cref="HazardSpawner.CannonCueRaised"/>: correlates a warning with its projectile and
    /// guarantees per shot the order Warn → Fire (→ Lock | Homing) → End, at most one Fire and exactly one End.
    /// No clock of its own: every phase is driven by a simulation callback.
    /// </summary>
    public sealed class CannonCueTracker
    {
        sealed class Shot
        {
            public int id;
            public HazardSteering family;
            public HazardKind kind;
            public string cannonId;
            public HazardDefinition def;
            public Vector3 cuePosition;
            public bool fired;
            public object projectile;
            public float homingLimit; // >0: End(HomingStopped) once the flight age reaches it
        }

        readonly Action<CannonCue> sink;
        readonly Dictionary<int, Shot> shots = new Dictionary<int, Shot>();
        readonly Dictionary<object, Shot> byProjectile = new Dictionary<object, Shot>();
        readonly List<Shot> scratch = new List<Shot>();
        int nextId;
        int timedHoming;

        public CannonCueTracker(Action<CannonCue> sink) { this.sink = sink; }

        /// <summary>Shots with a cue that has not ended.</summary>
        public int OpenShots => shots.Count;
        /// <summary>True while a fired homing shot has a finite steering time (the owner must call <see cref="TickHoming"/>).</summary>
        public bool HasTimedHoming => timedHoming > 0;

        /// <summary>Raises Warn and returns the new shot id (always &gt; 0).</summary>
        public int BeginShot(HazardSteering family, HazardKind kind, string cannonId, HazardDefinition def, Vector3 cuePosition,
                             float predictedLaunchSeconds, float dataWarnSeconds)
        {
            var s = new Shot { id = ++nextId, family = family, kind = kind, cannonId = cannonId ?? "", def = def, cuePosition = cuePosition };
            shots[s.id] = s;
            Emit(s, CannonCuePhase.Warn, cuePosition, predictedLaunchSeconds, dataWarnSeconds, CannonCueEndReason.None);
            return s.id;
        }

        public bool HasFired(int shotId) => shots.TryGetValue(shotId, out var s) && s.fired;

        /// <summary>
        /// The projectile of <paramref name="shotId"/> launched: raises Fire, then Lock (TargetSnapshot, at <paramref name="lockPoint"/>)
        /// or Homing (BoundedHoming, for <paramref name="homingSeconds"/>). Returns false (and raises nothing) for an
        /// unknown, ended or already fired shot: one Fire per launch.
        /// </summary>
        /// <param name="homingSeconds">How long the projectile steers (its lifetime when homingSeconds is 0 in data).</param>
        /// <param name="homingIsTimed">True when steering stops before the flight ends (data homingSeconds &gt; 0 and &lt; lifetime).</param>
        public bool Launched(int shotId, object projectile, Vector3 muzzle, Vector3? lockPoint, float homingSeconds, bool homingIsTimed)
        {
            if (projectile == null || !shots.TryGetValue(shotId, out var s) || s.fired) return false;
            s.fired = true;
            s.projectile = projectile;
            byProjectile[projectile] = s;
            Emit(s, CannonCuePhase.Fire, muzzle, 0f, 0f, CannonCueEndReason.None);
            if (s.family == HazardSteering.TargetSnapshot)
                Emit(s, CannonCuePhase.Lock, lockPoint ?? muzzle, 0f, 0f, CannonCueEndReason.None);
            else if (s.family == HazardSteering.BoundedHoming)
            {
                if (homingIsTimed) { s.homingLimit = Mathf.Max(0.0001f, homingSeconds); timedHoming++; }
                Emit(s, CannonCuePhase.Homing, muzzle, 0f, homingSeconds, CannonCueEndReason.None);
            }
            return true;
        }

        /// <summary>The shot's warning was released. Before a launch this is a cancellation (End/Cancelled); after it, a no-op.</summary>
        public void WarningReleased(int shotId)
        {
            if (!shots.TryGetValue(shotId, out var s) || s.fired) return;
            Close(s, s.cuePosition, CannonCueEndReason.Cancelled);
        }

        /// <summary>A tracked projectile finished (raises End once); untracked projectiles are ignored.</summary>
        public void ProjectileFinished(object projectile, Vector3 position, bool blocked)
        {
            if (projectile == null || !byProjectile.TryGetValue(projectile, out var s)) return;
            Close(s, position, blocked ? CannonCueEndReason.Blocked : CannonCueEndReason.Finished);
        }

        /// <summary>Ends timed homing shots whose flight age reached their steering time. <paramref name="ageOf"/> returns null for a gone projectile.</summary>
        public void TickHoming(Func<object, float?> ageOf, Func<object, Vector3> positionOf = null)
        {
            if (timedHoming <= 0 || ageOf == null) return;
            scratch.Clear();
            foreach (var s in byProjectile.Values)
            {
                if (s.homingLimit <= 0f) continue;
                var age = ageOf(s.projectile);
                if (age.HasValue && age.Value >= s.homingLimit) scratch.Add(s);
            }
            foreach (var s in scratch) Close(s, positionOf != null ? positionOf(s.projectile) : s.cuePosition, CannonCueEndReason.HomingStopped);
            scratch.Clear();
        }

        /// <summary>Closes every open shot (End with <paramref name="reason"/>), e.g. when the cue source is disabled.</summary>
        public void EndAll(CannonCueEndReason reason)
        {
            scratch.Clear();
            scratch.AddRange(shots.Values);
            foreach (var s in scratch) Close(s, s.cuePosition, reason);
            scratch.Clear();
        }

        void Close(Shot s, Vector3 position, CannonCueEndReason reason)
        {
            if (!shots.Remove(s.id)) return;
            if (s.projectile != null) byProjectile.Remove(s.projectile);
            if (s.homingLimit > 0f) { s.homingLimit = 0f; timedHoming--; }
            Emit(s, CannonCuePhase.End, position, 0f, 0f, reason);
        }

        void Emit(Shot s, CannonCuePhase phase, Vector3 position, float warnSeconds, float seconds, CannonCueEndReason reason) =>
            sink?.Invoke(new CannonCue(s.id, phase, s.family, s.kind, s.cannonId, position, warnSeconds, seconds, reason, s.def));
    }
}
