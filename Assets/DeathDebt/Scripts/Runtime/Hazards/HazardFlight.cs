using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Pure flight simulation for one launched hazard (GDD v1.1 §4.3, §5). No MonoBehaviour, so the three
    /// steering strategies are testable without the engine loop. Flight height is frozen at launch and all
    /// steering happens in the horizontal XZ plane, even if the player jumps.
    /// </summary>
    public class HazardFlight
    {
        readonly HazardSteering steering;
        readonly float speed;
        readonly float lifetime;
        readonly float maxTurnRadians;
        readonly float homingSeconds;
        readonly float flightY;
        readonly bool full3D;

        public Vector3 Position { get; private set; }
        /// <summary>Unit heading. y is always 0 unless the flight is Full3D (cannon-launched Half-Moon and Cone).</summary>
        public Vector3 Direction { get; private set; }
        public float Age { get; private set; }
        public bool IsExpired => Age >= lifetime;
        /// <summary>Half-Moon only: the player position captured at launch (XZ, or the full 3D body point when Full3D).</summary>
        public Vector3? SnapshotTarget { get; }

        /// <param name="homingSeconds">Bounded homing only: seconds of steering after launch, then straight flight. 0 = the whole lifetime.</param>
        /// <param name="full3D">Half-Moon snapshots and Cone homes in 3D toward <paramref name="playerPosition"/> (the player-body point). Linear stays flat at its launch height regardless.</param>
        public HazardFlight(HazardSteering steering, Vector3 start, Vector3 launchDirection, Vector3 playerPosition,
                            float speed, float lifetime, float maxTurnRateDegrees, float homingSeconds = 0f, bool full3D = false)
        {
            this.full3D = full3D && steering != HazardSteering.Linear;
            this.steering = steering;
            this.speed = speed;
            this.lifetime = lifetime;
            maxTurnRadians = maxTurnRateDegrees * Mathf.Deg2Rad;
            this.homingSeconds = homingSeconds;
            flightY = start.y;
            Position = start;

            Vector3 toPlayer = this.full3D ? playerPosition - start : Flat(playerPosition - start);
            switch (steering)
            {
                case HazardSteering.TargetSnapshot:
                    SnapshotTarget = this.full3D ? playerPosition : new Vector3(playerPosition.x, flightY, playerPosition.z);
                    Direction = this.full3D ? Safe3D(toPlayer, launchDirection) : SafeNormalize(toPlayer, launchDirection);
                    break;
                case HazardSteering.BoundedHoming:
                    Direction = this.full3D ? Safe3D(toPlayer, launchDirection) : SafeNormalize(toPlayer, launchDirection);
                    break;
                default:
                    Direction = SafeNormalize(Flat(launchDirection), Vector3.forward);
                    break;
            }
        }

        /// <summary>Advances the flight. <paramref name="playerPosition"/> is only read by homing hazards.</summary>
        public void Step(float dt, Vector3 playerPosition)
        {
            if (IsExpired || dt <= 0f) return;
            dt = Mathf.Min(dt, lifetime - Age);

            if (steering == HazardSteering.BoundedHoming && (homingSeconds <= 0f || Age < homingSeconds))
            {
                Vector3 desired = full3D ? playerPosition - Position : Flat(playerPosition - Position);
                if (desired.sqrMagnitude > 1e-8f)
                {
                    var turned = Vector3.RotateTowards(Direction, desired.normalized, maxTurnRadians * dt, 0f);
                    Direction = (full3D ? turned : Flat(turned)).normalized; // unit direction: total speed is preserved
                }
            }

            var next = Position + Direction * (speed * dt);
            if (!full3D) next.y = flightY;
            Position = next;
            Age += dt;
        }

        static Vector3 Safe3D(Vector3 v, Vector3 fallback)
        {
            if (v.sqrMagnitude > 1e-8f) return v.normalized;
            return fallback.sqrMagnitude > 1e-8f ? fallback.normalized : Vector3.forward;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        {
            v = Flat(v);
            if (v.sqrMagnitude > 1e-8f) return v.normalized;
            fallback = Flat(fallback);
            return fallback.sqrMagnitude > 1e-8f ? fallback.normalized : Vector3.forward;
        }
    }
}
