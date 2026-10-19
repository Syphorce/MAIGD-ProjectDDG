using System.Collections.Generic;

namespace DeathDebt
{
    /// <summary>What the runner needs from the scene: current live count and a way to begin one warning.</summary>
    public interface IAuthoredHost
    {
        /// <summary>Live hazards + pending warnings, all sources (the wave cap counts both).</summary>
        int LiveTotal { get; }
        /// <summary>Starts the warning for <paramref name="record"/>. False = could not (nothing started).</summary>
        bool BeginWarning(EmissionRecord record);
    }

    /// <summary>
    /// The Gate G D2 rules for one wave's authored emissions, free of Unity objects so they are testable:
    /// caps hold an event back; a held event expires <see cref="LevelRules.authoredMaxWaitSeconds"/> after its planned
    /// time (covering both the cap block and the min-distance activation hold); deferred events are released at most
    /// one per <see cref="LevelRules.authoredReleaseGapSeconds"/>; at wave end everything unresolved expires.
    /// </summary>
    public class AuthoredWaveRunner
    {
        readonly LevelWave wave;
        readonly LevelRules rules;
        readonly List<EmissionRecord> records;
        float lastDeferredRelease = float.NegativeInfinity;

        public AuthoredWaveRunner(LevelWave wave, LevelRules rules)
        {
            this.wave = wave;
            this.rules = rules;
            records = LevelTimeline.Emissions(wave, rules);
        }

        public IReadOnlyList<EmissionRecord> Records => records;

        /// <summary>True when the event's wait is over (used by the host while holding an activation).</summary>
        public static bool IsExpired(EmissionRecord r, float elapsed) => elapsed >= r.deadline;

        public void Tick(float elapsed, IAuthoredHost host)
        {
            float gap = rules.authoredReleaseGapSeconds;
            foreach (var r in records)
            {
                if (r.plannedTime > elapsed) break; // sorted by planned time
                if (r.status != EmissionStatus.Pending) continue;
                if (IsExpired(r, elapsed)) { r.status = EmissionStatus.ExpiredBlocked; continue; }
                if (r.deferred && elapsed - lastDeferredRelease < gap) continue;

                if (host.LiveTotal >= wave.maxActive || GroupFull(r) || SpawnerFull(r) || !host.BeginWarning(r))
                {
                    r.deferred = true;
                    continue;
                }
                r.status = EmissionStatus.Warning;
                r.warningTime = elapsed;
                r.live = true;
                r.delayed = r.deferred;
                if (r.deferred) lastDeferredRelease = elapsed;
            }
        }

        public void MarkLaunched(EmissionRecord r, float elapsed)
        {
            if (r.status != EmissionStatus.Warning) return;
            r.status = EmissionStatus.Launched;
            r.activationTime = elapsed;
            if (r.warningTime.HasValue && elapsed - r.warningTime.Value > r.expectedWarningSeconds + 0.05f) r.delayed = true;
        }

        /// <summary>The activation hold outlasted the max wait: the warning was cancelled and nothing launched.</summary>
        public void MarkAbandoned(EmissionRecord r)
        {
            if (r.status != EmissionStatus.Warning) return;
            r.status = EmissionStatus.ExpiredBlocked;
            r.delayed = true;
            r.live = false;
        }

        public void MarkFinished(EmissionRecord r) => r.live = false;

        /// <summary>Wave over: nothing pending or in warning may carry into the next wave.</summary>
        public void End()
        {
            foreach (var r in records)
            {
                if (r.status == EmissionStatus.Pending || r.status == EmissionStatus.Warning)
                {
                    r.status = EmissionStatus.ExpiredWaveEnd;
                    r.live = false;
                }
            }
        }

        bool GroupFull(EmissionRecord r) => r.group.maxActive > 0 && CountLive(x => x.group == r.group) >= r.group.maxActive;
        bool SpawnerFull(EmissionRecord r) => r.spawner.maxActive > 0 && CountLive(x => x.spawner == r.spawner) >= r.spawner.maxActive;

        int CountLive(System.Func<EmissionRecord, bool> match)
        {
            int n = 0;
            foreach (var r in records) if (r.live && match(r)) n++;
            return n;
        }
    }
}
