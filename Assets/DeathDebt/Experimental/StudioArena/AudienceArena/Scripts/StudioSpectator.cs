using UnityEngine;

namespace DeathDebt.Experimental.StudioArena.Audience
{
    /// <summary>
    /// EXPERIMENTAL (TNC-F06F07 audience candidate). One seated spectator. It only plays what <see cref="StudioAudience"/> asks for:
    /// a seated rest loop and, on request, one reaction after a short delay, then back to rest.
    /// Reactions live either on the base layer (full seated body, e.g. the seated cheers) or on the upper-body layer
    /// (head and arms only, layered over the seated pose, e.g. a head shake) — the spectator stays seated either way.
    /// It reads nothing from the course or the show and changes nothing outside its own Animator.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioSpectator : MonoBehaviour
    {
        [Tooltip("This spectator's Animator (on the character model).")]
        public Animator animator;
        [Tooltip("Where in its rest loop this spectator starts (0-1), so neighbours do not move in step.")]
        [Range(0f, 1f)] public float restPhase;
        [Tooltip("Plays this spectator's rest loop slightly faster or slower (0.9-1.1 keeps it natural).")]
        [Range(0.8f, 1.2f)] public float restSpeed = 1f;
        [Tooltip("Animator layer for upper-body (head/arms) reactions layered over the seated pose.")]
        public int upperLayer = 1;
        [Tooltip("Empty state on the upper-body layer (layer weight goes to 0 when idle).")]
        public string upperEmptyState = "Empty";

        // ---- read-only state (QA and troubleshooting) ----
        public string CurrentState { get; private set; } = "";
        public string RestState { get; private set; } = "";
        public bool HasPending { get { return _pendingState != null; } }
        public bool Reacting { get { return _returnAt >= 0f; } }
        public int ReactionsStarted { get; private set; }

        string _pendingState;
        float _pendingAt, _pendingSeconds, _blend;
        float _returnAt = -1f;
        bool _reactOnUpper;
        float _upperTarget, _upperWeight;

        bool HasUpperLayer { get { return animator != null && upperLayer > 0 && upperLayer < animator.layerCount; } }

        /// <summary>Cancels any pending or running reaction and snaps to the rest loop at this spectator's own phase (used under a cut / on replay).</summary>
        public void ResetToRest(string restState)
        {
            RestState = restState;
            _pendingState = null;
            _returnAt = -1f;
            _upperTarget = 0f; _upperWeight = 0f;
            if (animator == null || !animator.isActiveAndEnabled) return;
            if (HasUpperLayer)
            {
                animator.SetLayerWeight(upperLayer, 0f);
                if (HasOn(upperLayer, upperEmptyState)) animator.Play(upperEmptyState, upperLayer, 0f);
            }
            if (!HasOn(0, restState)) return;
            animator.speed = restSpeed;
            animator.Play(restState, 0, restPhase);
            CurrentState = restState;
        }

        /// <summary>Plays <paramref name="state"/> after <paramref name="delay"/> s for <paramref name="seconds"/> s, then blends back to rest.
        /// A newer request replaces an older one that has not started yet or is still running.</summary>
        public void Queue(string state, float delay, float seconds, float blend)
        {
            if (!Has(state)) return;
            _pendingState = state;
            _pendingAt = Time.time + Mathf.Max(0f, delay);
            _pendingSeconds = Mathf.Max(0.1f, seconds);
            _blend = Mathf.Max(0.01f, blend);
        }

        public bool Has(string state) { return HasOn(0, state) || (HasUpperLayer && HasOn(upperLayer, state)); }

        bool HasOn(int layer, string state)
        {
            return animator != null && !string.IsNullOrEmpty(state) && animator.HasState(layer, Animator.StringToHash(state));
        }

        void Update()
        {
            if (animator == null || !animator.isActiveAndEnabled) return;
            if (_pendingState != null && Time.time >= _pendingAt)
            {
                // A new reaction replaces a running one: end an upper-body reaction before starting a full-body one.
                if (HasOn(0, _pendingState))
                {
                    _reactOnUpper = false; _upperTarget = 0f;
                    animator.speed = 1f;
                    animator.CrossFadeInFixedTime(_pendingState, _blend, 0, 0f);
                }
                else
                {
                    _reactOnUpper = true; _upperTarget = 1f;
                    animator.CrossFadeInFixedTime(_pendingState, 0f, upperLayer, 0f);
                }
                CurrentState = _pendingState;
                _returnAt = Time.time + _pendingSeconds;
                _pendingState = null;
                ReactionsStarted++;
            }
            else if (_returnAt >= 0f && Time.time >= _returnAt)
            {
                _returnAt = -1f;
                if (_reactOnUpper) _upperTarget = 0f;
                else if (HasOn(0, RestState))
                {
                    animator.speed = restSpeed;
                    animator.CrossFadeInFixedTime(RestState, _blend, 0, restPhase);
                }
                CurrentState = RestState;
            }

            if (HasUpperLayer && !Mathf.Approximately(_upperWeight, _upperTarget))
            {
                _upperWeight = Mathf.MoveTowards(_upperWeight, _upperTarget, Time.deltaTime / Mathf.Max(0.01f, _blend));
                animator.SetLayerWeight(upperLayer, _upperWeight);
            }
        }
    }
}
