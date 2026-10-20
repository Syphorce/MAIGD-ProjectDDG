namespace DeathDebt.Editor
{
    /// <summary>
    /// Why a field currently has no effect (Gate G5 UX). The inspector greys such fields and shows the reason, but keeps
    /// them editable so a value can be prepared before switching mode.
    /// </summary>
    public static class LevelFieldHints
    {
        public const string RandomWaveNote =
            "Random wave: every Spawn Interval it fires a Family hazard from a random wall bearing, so there are no placed " +
            "spawners to show in the Scene View or timeline, and any groups below are ignored. Convert to Authored to place " +
            "spawners you can see and edit (Undo-able; nothing is saved until Save).";

        /// <summary>Reason the spawner field is unused, or null when it matters.</summary>
        public static string ForSpawner(LevelSpawner s, string field)
        {
            if (s == null) return null;
            bool once = LevelTimeline.EmissionCount(s) < 2;
            switch (field)
            {
                case nameof(LevelSpawner.aimDegrees):
                    return s.aim == AimMode.TowardCenter ? "Not used while Aim is Toward Center. Pick Heading Angle or Aim Offset Degrees to use it." : null;
                case nameof(LevelSpawner.angularSweepPerShot):
                    return once ? "Not used: this spawner fires once. Sweep turns the bearing after each shot, so it needs Count 2+ (or Count 0 with a Duration)." : null;
                case nameof(LevelSpawner.interval):
                    return once ? "Not used: this spawner fires once (Count 1, or Count 0 with no Duration)." : null;
                default:
                    return null;
            }
        }

        /// <summary>Reason the wave field is unused, or null when it matters.</summary>
        public static string ForWave(LevelWave w, string field)
        {
            if (w == null || w.mode != WaveMode.Authored) return null;
            switch (field)
            {
                case nameof(WaveSchedule.Wave.spawnInterval):
                case nameof(WaveSchedule.Wave.firstSpawnDelay):
                case nameof(WaveSchedule.Wave.families):
                    return "Not used: Authored waves fire only their spawners (Random and Mixed waves use this).";
                default:
                    return null;
            }
        }
    }
}
