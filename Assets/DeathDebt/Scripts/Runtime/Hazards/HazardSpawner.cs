using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Turns a spawn request into a telegraphed entry and then a launched hazard (GDD v1.1 §4.3, §5).
    /// Entry: inner perimeter, ≥ min distance from the player, away from wall markers. Activation is held
    /// (never teleported through the player) while the player stands too close to the entry.
    /// </summary>
    public class HazardSpawner : MonoBehaviour
    {
        public enum EyeLevelMode
        {
            /// <summary>GDD §4.3 default: hazard height = player camera height at the moment it activates.</summary>
            LiveEyeAtActivation,
            /// <summary>Experimental comparison: always the standing eye height (1.65 m).</summary>
            StandingEyeHeight,
        }

        public ExperimentTuning tuning;
        public HazardRegistry registry;
        public FirstPersonPlayerMotor player;
        public CameraComfortController eye;

        [Header("Rules")]
        public EyeLevelMode eyeLevelMode = EyeLevelMode.LiveEyeAtActivation;
        [Min(0f)] public float minPlayerDistance = 3.5f;
        [Tooltip("Entry points are skipped within this many degrees of a compass wall marker.")]
        [Min(0f)] public float markerAvoidDegrees = 5f;
        [Tooltip("Hazards enter this far inside the wall.")]
        [Min(0.1f)] public float entryInset = 0.7f;
        [Tooltip("Warning plates sit this far inside the wall (in front of the wall markers).")]
        [Min(0.01f)] public float plateInset = 0.12f;
        [Tooltip("Cubes aim at a random point within this radius of the center, so sweeps cross the arena.")]
        [Min(0f)] public float cubeAimRadius = 6f;
        [Min(0.02f)] public float activationRetrySeconds = 0.2f;
        [Min(1)] public int pickAttempts = 24;
        [Tooltip("Pending warnings stay this many degrees apart (set from the wave schedule while a run is active).")]
        [Range(0f, 90f)] public float entrySeparationDegrees = 30f;

        [Header("Upgrades (Gate D)")]
        [Tooltip("Early Warning card bonus added to future warnings.")]
        [Min(0f)] public float warningBonusSeconds;

        public bool spawningEnabled = true;

        System.Random rng = new System.Random();
        readonly System.Collections.Generic.List<float> pendingBearings = new System.Collections.Generic.List<float>();

        public void SetSeed(int seed) => rng = new System.Random(seed);

        float EntryRadius => tuning.arenaRadius - entryInset;

        /// <summary>Starts a warning for one hazard. Returns false if no valid entry exists right now.</summary>
        public bool RequestSpawn(HazardDefinition def)
        {
            if (!spawningEnabled || def == null) return false;
            pendingBearings.Clear();
            foreach (var w in registry.ActiveWarnings) pendingBearings.Add(w.EntryBearing);
            if (!HazardEntryPicker.TryPick(rng, EntryRadius, player.transform.position, minPlayerDistance,
                                           markerAvoidDegrees, pickAttempts, pendingBearings, entrySeparationDegrees,
                                           out float bearing, out Vector3 entry))
                return false;

            var outward = HazardEntryPicker.DirectionFromBearing(bearing);
            Vector3? cubeHeading = null;
            if (def.steering == HazardSteering.Linear)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Mathf.Sqrt((float)rng.NextDouble()) * cubeAimRadius;
                var aim = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                cubeHeading = aim - entry;
            }

            var platePos = SpawnGeometry.PlatePosition(bearing, tuning.arenaRadius, plateInset, tuning.eyeHeight);
            var warning = registry.TakeWarning(def);
            warning.EntryBearing = bearing;
            warning.Begin(def, platePos, SpawnGeometry.PlateRotation(bearing), def.warningTime + warningBonusSeconds,
                          cubeHeading, () => TryActivate(def, warning, entry, cubeHeading, default, null), registry.ReleaseWarning);
            return true;
        }

        /// <summary>One authored emission (Gate G). Callbacks let the caller track what happened to it.</summary>
        public class AuthoredSpawn
        {
            public HazardDefinition def;
            public float bearing, headingBearing;
            public SpawnOverrides overrides;
            /// <summary>Polled while the activation is held (player too close); true cancels the warning, nothing launches.</summary>
            public System.Func<bool> expired;
            public System.Action<Hazard> onLaunched;
            public System.Action onAbandoned;
        }

        /// <summary>
        /// Starts the warning for an authored emission at a fixed bearing. Uses the same plate, warning, min-distance
        /// activation hold, eye height, registry and pools as <see cref="RequestSpawn"/>; marker avoidance and
        /// separation are deliberately not applied (authored bearings are intentional).
        /// </summary>
        public bool RequestSpawnAt(AuthoredSpawn s)
        {
            if (!spawningEnabled || s == null || s.def == null) return false;
            var def = s.def;
            var entry = SpawnGeometry.EntryPoint(s.bearing, tuning.arenaRadius, entryInset);
            Vector3 heading = HazardEntryPicker.DirectionFromBearing(s.headingBearing);
            Vector3? floorHeading = def.steering == HazardSteering.Linear ? heading : (Vector3?)null;
            float warn = (s.overrides.warningDuration > 0f ? s.overrides.warningDuration : def.warningTime) + warningBonusSeconds;

            var platePos = SpawnGeometry.PlatePosition(s.bearing, tuning.arenaRadius, plateInset, tuning.eyeHeight);
            var warning = registry.TakeWarning(def);
            warning.EntryBearing = s.bearing;
            warning.Begin(def, platePos, SpawnGeometry.PlateRotation(s.bearing), warn, floorHeading,
                          () => TryActivate(def, warning, entry, heading, s.overrides, s), registry.ReleaseWarning);
            return true;
        }

        /// <summary>Warning length an authored emission will show (for records).</summary>
        public float WarningSecondsFor(HazardDefinition def, SpawnOverrides ov) =>
            (ov.warningDuration > 0f ? ov.warningDuration : def.warningTime) + warningBonusSeconds;

        bool TryActivate(HazardDefinition def, HazardWarning warning, Vector3 entry, Vector3? heading, SpawnOverrides ov, AuthoredSpawn authored)
        {
            var p = player.transform.position;
            if (Vector2.Distance(new Vector2(p.x, p.z), new Vector2(entry.x, entry.z)) < minPlayerDistance)
            {
                if (authored != null && authored.expired != null && authored.expired())
                {
                    authored.onAbandoned?.Invoke();
                    return true; // release the warning without launching
                }
                warning.Extend(activationRetrySeconds);
                return false;
            }
            float y = eyeLevelMode == EyeLevelMode.LiveEyeAtActivation ? eye.transform.position.y : tuning.eyeHeight;
            var start = new Vector3(entry.x, y, entry.z);
            var h = registry.Launch(def, def.Launch(start, heading ?? -entry, p, ov), player.transform, tuning.arenaRadius);
            authored?.onLaunched?.Invoke(h);
            return true;
        }
    }
}
