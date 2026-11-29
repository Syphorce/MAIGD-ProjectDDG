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

        // ---- TNC-NPC-001: target selection (opt-in; null = the player, exactly as before) ----

        /// <summary>
        /// TNC-NPC-001 (opt-in): picks the body a new shot is aimed at, ONCE, when its warning starts. The warning line, the
        /// cannon's tracking aim, the launch and any homing all use that one pick, so the telegraph stays truthful (a shot is
        /// never silently re-targeted). Returning null, or leaving this unset (production), aims at <see cref="player"/>.
        /// </summary>
        public System.Func<HazardDefinition, Transform> TargetSelector { get; set; }

        /// <summary>
        /// TNC-NPC-006 (opt-in; null = production behaviour): may this placed cannon start a shot now? False = no warning, nothing
        /// launched (the emission is skipped exactly like a disabled binding). Used by continuous course stages so a cannon only fires
        /// while a contestant is inside its own module.
        /// </summary>
        public System.Func<CannonMount, bool> CannonFilter { get; set; }

        /// <summary>TNC-NPC-006: world position of the cannon whose target is being picked (set only during <see cref="TargetSelector"/>).</summary>
        public Vector3? PickOrigin { get; private set; }

        /// <summary>TNC-NPC-001 telemetry: a shot's warning started aimed at this target (def, target, fromCannon).</summary>
        public event System.Action<HazardDefinition, Transform, bool> ShotTargeted;

        Transform PickTarget(HazardDefinition def, bool cannon)
        {
            Transform t = TargetSelector != null ? TargetSelector(def) : null;
            if (t == null) t = player.transform;
            ShotTargeted?.Invoke(def, t, cannon);
            return t;
        }

        float EntryRadius => tuning.arenaRadius - entryInset;

        // ---- TNC-INTEG-003 F03: truthful cannon cues (raised from the real simulation, never from a separate timer) ----

        /// <summary>
        /// One event per cannon-shot phase: Warn (StartCannonShot), Fire (+Lock for TargetSnapshot / +Homing for BoundedHoming)
        /// from <see cref="HazardRegistry.HazardLaunched"/>, End on HazardFinished/Blocked, on a warning released without a launch
        /// (ClearAll, restart, abandoned) or on disable. Raised only while this spawner is enabled. Listener exceptions are
        /// logged and never interrupt the simulation.
        /// </summary>
        public event System.Action<CannonCue> CannonCueRaised;

        CannonCueTracker cueTracker;
        HazardRegistry cueRegistry;          // the registry whose events we are subscribed to (symmetric unsubscribe)
        CannonLaunchContext pendingLaunch;   // set only for the duration of registry.Launch in TryFireCannon
        System.Func<object, float?> homingAgeOf;
        System.Func<object, Vector3> homingPositionOf;

        sealed class CannonLaunchContext
        {
            public int shotId;
            public HazardSteering steering;
            public float homingSeconds;
            public bool homingIsTimed;
        }

        CannonCueTracker Cues => cueTracker ??= new CannonCueTracker(RaiseCue);

        /// <summary>Cannon shots whose cue has not ended (QA/diagnostics).</summary>
        public int OpenCannonCues => cueTracker != null ? cueTracker.OpenShots : 0;

        void OnEnable() => EnsureCueSubscription();

        void OnDisable()
        {
            if (cueRegistry != null)
            {
                cueRegistry.HazardLaunched -= OnCueHazardLaunched;
                cueRegistry.HazardFinished -= OnCueHazardFinished;
                cueRegistry = null;
            }
            pendingLaunch = null;
            cueTracker?.EndAll(CannonCueEndReason.Reset); // no listener keeps a stale marker
        }

        /// <summary>Subscribes once to the current registry (also lazily, for spawners whose registry is wired after OnEnable).</summary>
        void EnsureCueSubscription()
        {
            if (cueRegistry != null || registry == null || !isActiveAndEnabled) return;
            cueRegistry = registry;
            cueRegistry.HazardLaunched += OnCueHazardLaunched;
            cueRegistry.HazardFinished += OnCueHazardFinished;
        }

        void Update()
        {
            if (cueTracker == null || !cueTracker.HasTimedHoming) return;
            homingAgeOf ??= p => p is Hazard h && h != null && h.IsActive && h.Flight != null ? h.Flight.Age : (float?)null;
            homingPositionOf ??= p => p is Hazard h && h != null ? h.transform.position : Vector3.zero;
            cueTracker.TickHoming(homingAgeOf, homingPositionOf);
        }

        void OnCueHazardLaunched(Hazard h)
        {
            var ctx = pendingLaunch;
            if (ctx == null || h == null || h.Flight == null) return; // not a cannon shot of ours (wall shot, Hazard Lab, ...)
            pendingLaunch = null; // exactly one Fire per launch
            var f = h.Flight;
            Cues.Launched(ctx.shotId, h, f.Position, ctx.steering == HazardSteering.TargetSnapshot ? f.SnapshotTarget : null,
                          ctx.homingSeconds, ctx.homingIsTimed);
        }

        void OnCueHazardFinished(Hazard h)
        {
            if (cueTracker == null || h == null) return;
            cueTracker.ProjectileFinished(h, h.BlockedBy != null ? h.BlockPoint : h.transform.position, h.BlockedBy != null);
        }

        void RaiseCue(CannonCue cue)
        {
            var handler = CannonCueRaised;
            if (handler == null) return;
            try { handler(cue); }
            catch (System.Exception e) { Debug.LogException(e, this); } // presentation must never break the simulation
        }

        /// <summary>D2: a cannon that is inactive in the hierarchy never runs Update, so it can never deploy: its pending shot is abandoned.</summary>
        public static bool CanEverFire(CannonMount cannon) => cannon != null && cannon.gameObject.activeInHierarchy;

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
            var wallTarget = PickTarget(def, false);
            var warning = registry.TakeWarning(def);
            warning.EntryBearing = bearing;
            warning.Begin(def, platePos, SpawnGeometry.PlateRotation(bearing), def.warningTime + warningBonusSeconds,
                          cubeHeading, () => TryActivate(def, warning, entry, cubeHeading, default, null, wallTarget), registry.ReleaseWarning);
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
                if (bound == null && cannons != null && cannons.IsDisabled(s.cannonId))
                {
                    // D2: bound to a cannon that is placed but disabled: nothing is launched (no endless warning).
                    cannons.ReportDisabledBindingOnce(s.cannonId);
                    return false;
                }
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
            var wallTarget = PickTarget(def, false);
            var warning = registry.TakeWarning(def);
            warning.EntryBearing = s.bearing;
            warning.Begin(def, platePos, SpawnGeometry.PlateRotation(s.bearing), warn, floorHeading,
                          () => TryActivate(def, warning, entry, heading, s.overrides, s, wallTarget), registry.ReleaseWarning);
            return true;
        }

        /// <summary>Warning length an authored emission will show (for records).</summary>
        public float WarningSecondsFor(HazardDefinition def, SpawnOverrides ov) =>
            (ov.warningDuration > 0f ? ov.warningDuration : def.warningTime) + warningBonusSeconds;

        bool TryActivate(HazardDefinition def, HazardWarning warning, Vector3 entry, Vector3? heading, SpawnOverrides ov, AuthoredSpawn authored,
                         Transform shotTarget)
        {
            // WP2: no player-proximity hold. The warning always completes into a launch.
            var targetT = shotTarget != null ? shotTarget : player.transform; // TNC-NPC-001: the target picked at warning start
            var p = targetT.position;
            float y = eyeLevelMode == EyeLevelMode.LiveEyeAtActivation ? eye.transform.position.y : tuning.eyeHeight;
            var start = new Vector3(entry.x, y, entry.z);
            var h = registry.Launch(def, def.Launch(start, heading ?? -entry, p, ov), targetT, tuning.arenaRadius);
            authored?.onLaunched?.Invoke(h);
            return true;
        }

        // ---- placed cannons ----

        bool StartCannonShot(CannonMount cannon, HazardDefinition def, SpawnOverrides ov, AuthoredSpawn authored)
        {
            if (CannonFilter != null && !CannonFilter(cannon)) return false; // TNC-NPC-006 opt-in (null in production)
            float warn = (ov.warningDuration > 0f ? ov.warningDuration : def.warningTime) + warningBonusSeconds;
            cannon.ScheduleDeploy(Mathf.Min(cannon.profile.cueLeadSeconds, warn)); // no-op when already out
            var warning = registry.TakeWarning(def);
            var pos = cannon.transform.position;
            warning.EntryBearing = Mathf.Repeat(Mathf.Atan2(pos.x, pos.z) * Mathf.Rad2Deg, 360f);
            var releaseTo = registry;
            int shotId = 0; // cue id, assigned below once the warning is set up; the closures read it when they run
            PickOrigin = cannon.transform.position;
            Transform shotTarget;
            try { shotTarget = PickTarget(def, true); } // TNC-NPC-001: chosen once; the player unless a selector is installed
            finally { PickOrigin = null; }
            warning.Begin(def, cannon.CuePosition, cannon.CueRotation, warn, null,
                          () => TryFireCannon(def, warning, cannon, ov, authored, shotId, shotTarget),
                          w => { releaseTo.ReleaseWarning(w); if (shotId != 0) cueTracker?.WarningReleased(shotId); });

            // Truthful 3D warning: the line and the barrel follow exactly what TryFireCannon will launch at, until launch.
            bool flat = def.steering == HazardSteering.Linear;
            float aimHeight = cannon.profile.aimHeight;
            System.Func<Vector3> target = () => shotTarget.position + Vector3.up * aimHeight;
            cannon.TrackAim(target, flat);
            warning.SetLiveAim(() => cannon != null ? cannon.PredictedMuzzle : warning.transform.position,
                               () => AimEnd(cannon != null ? cannon.PredictedMuzzle : warning.transform.position, target(), flat));

            // F03 Warn cue: the real warning just started; WarnSeconds is the true time to launch incl. the deploy lead.
            EnsureCueSubscription();
            if (cueRegistry != null)
            {
                float launchIn = CannonCueTiming.PredictLaunchSeconds(warn, activationRetrySeconds, cannon.State, cannon.StateSecondsRemaining,
                                                                      cannon.DeployLeadRemaining, cannon.profile.deploySeconds);
                shotId = Cues.BeginShot(def.steering, def.kind, cannon.Record != null ? cannon.Record.cannonId : cannon.name, def,
                                        cannon.CuePosition, launchIn, warn);
            }
            return true;
        }

        /// <summary>Where a shot from <paramref name="muzzle"/> is headed: Linear stays level at the muzzle height.</summary>
        public static Vector3 AimEnd(Vector3 muzzle, Vector3 target, bool flat) =>
            flat ? new Vector3(target.x, muzzle.y, target.z) : target;

        bool TryFireCannon(HazardDefinition def, HazardWarning warning, CannonMount cannon, SpawnOverrides ov, AuthoredSpawn authored, int shotId,
                           Transform shotTarget)
        {
            var targetT = shotTarget != null ? shotTarget : player.transform;
            if (cannon == null) return true; // the level was rebuilt under this warning: drop it
            if (!CanEverFire(cannon))
            {
                // D2: an inactive cannon never deploys; abandon instead of extending the warning forever.
                Debug.LogWarning($"[HazardSpawner] Cannon '{(cannon.Record != null ? cannon.Record.label : cannon.name)}' is inactive; its pending shot is abandoned.", this);
                authored?.onAbandoned?.Invoke();
                return true; // releases the warning (cue: End/Cancelled)
            }
            if (!cannon.IsArmed)
            {
                // Waiting for the cannon's own deployment (bounded by its deploy time), never for the player.
                if (cannon.State == CannonMount.MountState.Hidden && !cannon.IsDeployScheduled) cannon.ScheduleDeploy(0f);
                warning.Extend(activationRetrySeconds);
                return false;
            }
            var profile = cannon.profile;
            Vector3 aimPoint = targetT.position + Vector3.up * profile.aimHeight;
            Vector3 rough = aimPoint - cannon.Body.position;
            var muzzle = cannon.TakeMuzzle(rough);
            Vector3 dir = aimPoint - muzzle.position;
            // F03: the Fire (+Lock/Homing) cue is raised from HazardRegistry.HazardLaunched inside this call (same instant).
            if (shotId != 0 && cueRegistry != null && cueRegistry == registry)
            {
                float life = ov.lifetime > 0f ? ov.lifetime : def.lifetime;
                bool timed = def.homingSeconds > 0f && def.homingSeconds < life;
                pendingLaunch = new CannonLaunchContext
                {
                    shotId = shotId,
                    steering = def.steering,
                    homingSeconds = timed ? def.homingSeconds : life,
                    homingIsTimed = timed,
                };
            }
            Hazard h;
            try
            {
                h = registry.Launch(def, def.LaunchFromMuzzle(muzzle.position, dir, aimPoint, ov), targetT, tuning.arenaRadius,
                                    Vector3.up * profile.aimHeight, cannon.transform);
            }
            finally { pendingLaunch = null; }
            authored?.onLaunched?.Invoke(h);
            return true;
        }
    }
}
