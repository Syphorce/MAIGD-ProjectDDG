using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// A launched hazard in the world. Moves by its <see cref="HazardFlight"/> in scaled time (so pause freezes it),
    /// faces only its heading (no decorative spin), and finishes on expiry, at the wall, or when a hit is accepted.
    /// A rejected hit (e.g. during immunity) lets it fly on; it damages at most once.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Hazard : MonoBehaviour
    {
        public HazardDefinition definition;

        HazardFlight flight;
        Transform target;
        float arenaRadius;
        Func<Hazard, bool> hitHandler;
        Action<Hazard> finished;

        public HazardFlight Flight => flight;
        public bool IsActive { get; private set; }

        public void Launch(HazardFlight newFlight, Transform playerTarget, float radius, Func<Hazard, bool> onHit, Action<Hazard> onFinished)
        {
            flight = newFlight;
            target = playerTarget;
            arenaRadius = radius;
            hitHandler = onHit;
            finished = onFinished;
            transform.SetPositionAndRotation(flight.Position, Quaternion.LookRotation(flight.Direction, Vector3.up));
            IsActive = true;
            gameObject.SetActive(true);
        }

        void Update()
        {
            if (!IsActive) return;
            flight.Step(Time.deltaTime, target.position);
            transform.SetPositionAndRotation(flight.Position, Quaternion.LookRotation(flight.Direction, Vector3.up));
            if (flight.IsExpired || ReachedWall()) Finish();
        }

        bool ReachedWall()
        {
            var flat = new Vector3(flight.Position.x, 0f, flight.Position.z);
            return flat.magnitude > arenaRadius - definition.size * 0.5f && Vector3.Dot(flat, flight.Direction) > 0f;
        }

        void OnTriggerEnter(Collider other)
        {
            if (!IsActive || other.GetComponentInParent<FirstPersonPlayerMotor>() == null) return;
            if (hitHandler != null && hitHandler(this)) Finish();
        }

        /// <summary>Removes the hazard from play and returns it to its pool. Idempotent.</summary>
        public void Finish()
        {
            if (!IsActive) return;
            IsActive = false;
            gameObject.SetActive(false);
            var callback = finished;
            finished = null;
            hitHandler = null;
            callback?.Invoke(this);
        }
    }
}
