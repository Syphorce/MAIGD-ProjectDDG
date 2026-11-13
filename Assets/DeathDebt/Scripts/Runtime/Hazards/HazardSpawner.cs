using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Turns a spawn request into a telegraphed entry and then a launched hazard (GDD v1.1 §4.3, §5).
    /// Placed cannons (WP2): the shot is warned at the cannon's mount cue, the cannon deploys, and the projectile
    /// launches from its muzzle. Nothing about the player's position delays or suppresses it. Legacy wall emitters
    /// (levels without placed cannons) keep the plate/entry path, also without a proximity hold (WP2 supersedes the old hold).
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
        [Tooltip("Placed cannons of the active level. Empty/unset = legacy wall emitters.")]
        public CannonRegistry cannons;

        [Header("Rules")]
        public EyeLevelMode eyeLevelMode = EyeLevelMode.LiveEyeAtActivation;
        [Tooltip("OBSOLETE (WP2): no longer used. Cannons and wall emitters fire regardless of where the player is. Kept so saved scenes still load.")]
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
            if (def.IsCannon || (cannons != null && cannons.HasAny))
            {
                // A cannon hazard never falls back to a wall emitter: no cannon placed = a configuration failure, not a wall shot.
                var cannon = cannons != null ? cannons.PickRandom(def, rng) : null;
                if (cannons == null && def.IsCannon)
                    Debug.LogError($"[HazardSpawner] '{def.name}' is a cannon hazard but the scene has no CannonRegistry.", this);
                return cannon != null && StartCannonShot(cannon, def, default, null);
            }
            pendingBearings.Clear();
            foreach (var w in registry.ActiveWarnings) pendingBearings.Add(w.EntryBearing);
            if (!HazardEntryPicker.TryPick(rng, EntryRadius, player.transform.position, 0f,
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
            /// <summary>Bound placed cannon ID. Empty = legacy wall emitter at <see cref="bearing"/>.</summary>
            public string cannonId;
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
            if (string.IsNullOrEmpty(s.cannonId) && def.IsCannon)
            {
                // The designer picked a cannon hazard and bound nothing: fire from a placed cannon of that hazard.
                var picked = cannons != null ? cannons.PickRandom(def, rng) : null;
                if (picked == null)
                {
                    if (cannons == null) Debug.LogError($"[HazardSpawner] '{def.name}' is a cannon hazard but the scene has no CannonRegistry.", this);
                    return false;
                }
                return StartCannonShot(picked, def, s.overrides, s);
            }
            if (!string.IsNullOrEmpty(s.cannonId))
            {
                var bound = cannons != null ? cannons.Find(s.cannonId) : null;
                if (bound == null)
                {
                    Debug.LogError($"[HazardSpawner] Authored emission is bound to cannon '{s.cannonId}', which is not in the scene; nothing is launched.", this);
                    return false;
                }
                return StartCannonShot(bound, def, s.overrides, s);
            }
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
            // WP2: no player-proximity hold. The warning always completes into a launch.
            var p = player.transform.position;
            float y = eyeLevelMode == EyeLevelMode.LiveEyeAtActivation ? eye.transform.position.y : tuning.eyeHeight;
            var start = new Vector3(entry.x, y, entry.z);
            var h = registry.Launch(def, def.Launch(start, heading ?? -entry, p, ov), player.transform, tuning.arenaRadius);
            authored?.onLaunched?.Invoke(h);
            return true;
        }

        // ---- placed cannons ----

        bool StartCannonShot(CannonMount cannon, HazardDefinition def, SpawnOverrides ov, AuthoredSpawn authored)
        {
            float warn = (ov.warningDuration > 0f ? ov.warningDuration : def.warningTime) + warningBonusSeconds;
            cannon.ScheduleDeploy(Mathf.Min(cannon.profile.cueLeadSeconds, warn)); // no-op when already out
            var warning = registry.TakeWarning(def);
            var pos = cannon.transform.position;
            warning.EntryBearing = Mathf.Repeat(Mathf.Atan2(pos.x, pos.z) * Mathf.Rad2Deg, 360f);
            warning.Begin(def, cannon.CuePosition, cannon.CueRotation, warn, null,
                          () => TryFireCannon(def, warning, cannon, ov, authored), registry.ReleaseWarning);

            // Truthful 3D warning: the line and the barrel follow exactly what TryFireCannon will launch at, until launch.
            bool flat = def.steering == HazardSteering.Linear;
            float aimHeight = cannon.profile.aimHeight;
            System.Func<Vector3> target = () => player.transform.position + Vector3.up * aimHeight;
            cannon.TrackAim(target, flat);
            warning.SetLiveAim(() => cannon != null ? cannon.PredictedMuzzle : warning.transform.position,
                               () => AimEnd(cannon != null ? cannon.PredictedMuzzle : warning.transform.position, target(), flat));
            return true;
        }

        /// <summary>Where a shot from <paramref name="muzzle"/> is headed: Linear stays level at the muzzle height.</summary>
        public static Vector3 AimEnd(Vector3 muzzle, Vector3 target, bool flat) =>
            flat ? new Vector3(target.x, muzzle.y, target.z) : target;

        bool TryFireCannon(HazardDefinition def, HazardWarning warning, CannonMount cannon, SpawnOverrides ov, AuthoredSpawn authored)
        {
            if (cannon == null) return true; // the level was rebuilt under this warning: drop it
            if (!cannon.IsArmed)
            {
                // Waiting for the cannon's own deployment (bounded by its deploy time), never for the player.
                if (cannon.State == CannonMount.MountState.Hidden && !cannon.IsDeployScheduled) cannon.ScheduleDeploy(0f);
                warning.Extend(activationRetrySeconds);
                return false;
            }
            var profile = cannon.profile;
            Vector3 aimPoint = player.transform.position + Vector3.up * profile.aimHeight;
            Vector3 rough = aimPoint - cannon.Body.position;
            var muzzle = cannon.TakeMuzzle(rough);
            Vector3 dir = aimPoint - muzzle.position;
            var h = registry.Launch(def, def.LaunchFromMuzzle(muzzle.position, dir, aimPoint, ov), player.transform, tuning.arenaRadius,
                                    Vector3.up * profile.aimHeight, cannon.transform);
            authored?.onLaunched?.Invoke(h);
            return true;
        }
    }
}
