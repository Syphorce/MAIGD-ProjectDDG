using UnityEngine;

namespace DeathDebt
{
    /// <summary>Pure impact math for a moving cannon body against the player (no scene objects, testable).</summary>
    public static class CannonImpact
    {
        public struct Result
        {
            public bool counts;
            public bool requestsKnockdown;
            public float closingSpeed;
            /// <summary>Horizontal launch velocity for the knockback (m/s).</summary>
            public Vector3 knockHorizontal;
        }

        /// <summary>How fast the body and player approach each other along the line between them (m/s, positive = closing).</summary>
        public static float ClosingSpeed(Vector3 bodyVelocity, Vector3 playerVelocity, Vector3 bodyToPlayer)
        {
            if (bodyToPlayer.sqrMagnitude < 1e-8f) return (bodyVelocity - playerVelocity).magnitude; // already centered: any motion hits
            return Vector3.Dot(bodyVelocity - playerVelocity, bodyToPlayer.normalized);
        }

        public static Result Evaluate(CannonProfile p, Vector3 bodyVelocity, Vector3 playerVelocity, Vector3 bodyToPlayer, Vector3 fallbackFlat)
        {
            var r = new Result { closingSpeed = ClosingSpeed(bodyVelocity, playerVelocity, bodyToPlayer) };
            r.counts = r.closingSpeed >= p.minClosingSpeed && bodyVelocity.sqrMagnitude > 1e-6f;
            r.requestsKnockdown = r.counts && r.closingSpeed >= p.knockdownClosingSpeed;
            r.knockHorizontal = KnockDirection(bodyVelocity, bodyToPlayer, fallbackFlat) * p.knockbackSpeed;
            return r;
        }

        /// <summary>Flat unit direction: the body's motion blended with "away from the body"; falls back when both are vertical.</summary>
        public static Vector3 KnockDirection(Vector3 bodyVelocity, Vector3 bodyToPlayer, Vector3 fallbackFlat)
        {
            Vector3 motion = Flat(bodyVelocity), away = Flat(bodyToPlayer);
            Vector3 d = (motion.sqrMagnitude > 1e-6f ? motion.normalized * 0.7f : Vector3.zero) + (away.sqrMagnitude > 1e-6f ? away.normalized * 0.3f : Vector3.zero);
            if (d.sqrMagnitude > 1e-6f) return d.normalized;
            var f = Flat(fallbackFlat);
            return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
