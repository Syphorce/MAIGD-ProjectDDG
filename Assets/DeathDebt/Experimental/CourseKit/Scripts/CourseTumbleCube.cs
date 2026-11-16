using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// One pooled tumbling cube (prefab root). Ordinary dynamic Rigidbody; a child trigger with a speed-rated
    /// <see cref="CourseImpactSource"/> decides how hard it hits. Owned and recycled by a
    /// <see cref="CourseTumblerSpawner"/>: inactive = in the pool, active = <see cref="Alive"/>.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class CourseTumbleCube : MonoBehaviour
    {
        [Tooltip("Seconds before the cube is recycled if it is still rolling. The spawner overrides this on launch. TEMP.")]
        public float lifetime = 14f;

        // Unity's own default for Rigidbody.maxLinearVelocity (effectively no cap); infinity is avoided on purpose.
        const float UncappedSpeed = 1e16f;

        Rigidbody body;
        CoursePiece[] childPieces;

        public bool Alive { get; private set; }
        /// <summary>Seconds of physics time since launch (stops while paused).</summary>
        public float Age { get; private set; }
        public CourseTumblerSpawner Owner { get; private set; }
        public Rigidbody Body { get { if (body == null) body = GetComponent<Rigidbody>(); return body; } }
        public int Launches { get; private set; }

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            childPieces = GetComponentsInChildren<CoursePiece>(true);
        }

        /// <summary>Activates the cube at the release pose and sets it moving.</summary>
        public void Launch(CourseTumblerSpawner owner, Vector3 position, Quaternion rotation, Vector3 velocity,
            Vector3 angularVelocity, float mass, float maxSpeed, float lifetime)
        {
            Owner = owner;
            this.lifetime = lifetime;
            Age = 0f;

            // Pose first while inactive, so the physics body is created at the release point (no one-step pop).
            transform.SetPositionAndRotation(position, rotation);
            if (!gameObject.activeSelf) gameObject.SetActive(true);

            var rb = Body;
            rb.isKinematic = false;
            rb.position = position;
            rb.rotation = rotation;
            rb.mass = Mathf.Max(0.01f, mass);
            rb.maxLinearVelocity = maxSpeed > 0f ? maxSpeed : UncappedSpeed;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.linearVelocity = velocity;
            rb.angularVelocity = angularVelocity;

            // A recycled cube must not carry its impact cooldowns from a previous life.
            if (childPieces == null) childPieces = GetComponentsInChildren<CoursePiece>(true);
            for (int i = 0; i < childPieces.Length; i++)
                if (childPieces[i] != null) childPieces[i].CourseReset(CourseResetScope.RunStart);

            Alive = true;
            Launches++;
        }

        /// <summary>Stops the cube and returns it to the pool (inactive).</summary>
        public void Despawn()
        {
            if (!Alive)
            {
                // Not alive but still active (a parent was disabled and re-enabled after OnDisable cleared Alive):
                // put it back in the pool without notifying the owner twice.
                if (gameObject.activeSelf) gameObject.SetActive(false);
                return;
            }
            Alive = false;
            var rb = Body;
            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            gameObject.SetActive(false);
            if (Owner != null) Owner.NotifyDespawned(this);
        }

        void OnDisable()
        {
            // Deactivated by something else (scene unload, parent disabled): keep the pool count honest.
            if (!Alive) return;
            Alive = false;
            if (Owner != null) Owner.NotifyDespawned(this);
        }

        void FixedUpdate()
        {
            if (!Alive)
            {
                // Pooled cubes are inactive and never get here. An active cube that is not Alive was re-enabled by its
                // parent after OnDisable (SetActive cannot be called inside OnEnable/OnDisable): return it to the pool,
                // otherwise it would roll forever with a live impact trigger, invisible to the spawner's checks.
                gameObject.SetActive(false);
                return;
            }
            Age += Time.fixedDeltaTime;
            if (Age > lifetime || (Owner != null && Owner.IsOutsideVolume(Body.position)))
                Despawn();
        }
    }
}
