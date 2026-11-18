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

        [Header("Standing celebration (PT-10) - controller state names, TEMP timings")]
        [Tooltip("Base layer: sit-to-stand (UAL1 Sitting_Exit).")]
        public string standUpState = "Stand_Up";
        [Tooltip("Base layer: standing loop under the cheer (UAL1 Idle_Loop).")]
        public string standIdleState = "Stand_Idle";
        [Tooltip("Upper-body layer: the arms/head cheer layered over the standing legs (Mixamo cheer, Audience_UpperBody mask).")]
        public string standUpperState = "Cheer_Upper";
        [Tooltip("Base layer: stand-to-sit (UAL1 Sitting_Enter).")]
        public string sitDownState = "Sit_Down";
        [Tooltip("Length of the sit-to-stand clip (s).")]
        public float standUpSeconds = 1.03f;
        [Tooltip("Length of the stand-to-sit clip (s).")]
        public float sitDownSeconds = 1.3f;
        [Tooltip("Metres the spectator steps forward (towards the stage) while standing, so the feet clear the bench's front edge. " +
                 "PT-10 measurement: without it the standing feet end about 0.15 m inside the bench. Restored exactly when seated. TEMP.")]
        public float standForwardOffset = 0.3f;

        // ---- read-only state (QA and troubleshooting) ----
        public string CurrentState { get; private set; } = "";
        public string RestState { get; private set; } = "";
        public bool HasPending { get { return _pendingState != null; } }
        public bool Reacting { get { return _returnAt >= 0f; } }
        public int ReactionsStarted { get; private set; }
        /// <summary>PT-10: standing up, standing or sitting back down.</summary>
        public bool Standing { get { return _stand != StandPhase.None; } }
        public string StandPhaseName { get { return _stand.ToString(); } }
        public int StandsStarted { get; private set; }
        /// <summary>PT-10: every state the standing celebration needs exists on this spectator's controller.</summary>
        public bool CanStand { get { return HasOn(0, standUpState) && HasOn(0, standIdleState) && HasOn(0, sitDownState) && HasUpperLayer && HasOn(upperLayer, standUpperState); } }

        enum StandPhase { None, Pending, Rising, Up, Sitting }
        StandPhase _stand;
        float _standNext, _standEnd, _phaseStart;
        Vector3 _seatLocalPos;
        bool _offsetApplied;
        /// <summary>PT-10: metres the spectator is currently stepped forward from its seat (QA).</summary>
        public float StandOffsetNow { get; private set; }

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
            _stand = StandPhase.None;
            RestoreSeatPosition();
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
            if (!Has(state) || _stand != StandPhase.None) return;   // a standing celebration finishes first
            _pendingState = state;
            _pendingAt = Time.time + Mathf.Max(0f, delay);
            _pendingSeconds = Mathf.Max(0.1f, seconds);
            _blend = Mathf.Max(0.01f, blend);
        }

        /// <summary>PT-10: after <paramref name="delay"/> s stand up, cheer standing, then sit back down so that the spectator is
        /// seated again <paramref name="seconds"/> s after it started (at least stand + 0.5 s + sit). Returns false if it cannot.</summary>
        public bool QueueStanding(float delay, float seconds, float blend)
        {
            if (!CanStand || _stand != StandPhase.None) return false;
            _pendingState = null; _returnAt = -1f;
            _stand = StandPhase.Pending;
            _standNext = Time.time + Mathf.Max(0f, delay);
            _standEnd = _standNext + Mathf.Max(standUpSeconds + 0.5f + sitDownSeconds, seconds);
            _blend = Mathf.Max(0.01f, blend);
            return true;
        }

        void UpdateStanding()
        {
            float now = Time.time;
            if (now < _standNext) return;
            switch (_stand)
            {
                case StandPhase.Pending:
                    _seatLocalPos = transform.localPosition; _offsetApplied = true; _phaseStart = now;
                    animator.speed = 1f;
                    animator.CrossFadeInFixedTime(standUpState, Mathf.Min(_blend, 0.25f), 0, 0f);
                    CurrentState = standUpState; StandsStarted++; ReactionsStarted++;
                    _stand = StandPhase.Rising; _standNext = now + standUpSeconds;
                    break;
                case StandPhase.Rising:
                    animator.CrossFadeInFixedTime(standIdleState, 0.15f, 0, 0f);
                    animator.CrossFadeInFixedTime(standUpperState, 0f, upperLayer, 0f);
                    _reactOnUpper = true; _upperTarget = 1f;
                    CurrentState = standIdleState + "+" + standUpperState;
                    _stand = StandPhase.Up; _standNext = Mathf.Max(now + 0.5f, _standEnd - sitDownSeconds);
                    break;
                case StandPhase.Up:
                    _upperTarget = 0f;
                    animator.CrossFadeInFixedTime(sitDownState, 0.2f, 0, 0f);
                    CurrentState = sitDownState;
                    _stand = StandPhase.Sitting; _standNext = now + sitDownSeconds; _phaseStart = now;
                    break;
                case StandPhase.Sitting:
                    _stand = StandPhase.None;
                    RestoreSeatPosition();
                    if (HasOn(0, RestState))
                    {
                        animator.speed = restSpeed;
                        animator.CrossFadeInFixedTime(RestState, _blend, 0, restPhase);
                    }
                    CurrentState = RestState;
                    break;
            }
        }

        /// <summary>Steps forward while rising, stays forward while standing, steps back while sitting down.</summary>
        void ApplyStandOffset()
        {
            if (!_offsetApplied) return;
            float k;
            switch (_stand)
            {
                case StandPhase.Rising: k = Mathf.SmoothStep(0f, 1f, (Time.time - _phaseStart) / Mathf.Max(0.05f, standUpSeconds)); break;
                case StandPhase.Up: k = 1f; break;
                case StandPhase.Sitting: k = 1f - Mathf.SmoothStep(0f, 1f, (Time.time - _phaseStart) / Mathf.Max(0.05f, sitDownSeconds)); break;
                default: k = 0f; break;
            }
            Vector3 fwd = transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) return;
            fwd.Normalize();
            Vector3 localFwd = transform.parent != null ? transform.parent.InverseTransformDirection(fwd) : fwd;
            StandOffsetNow = standForwardOffset * k;
            transform.localPosition = _seatLocalPos + localFwd * StandOffsetNow;
        }

        void OnDisable()
        {
            // Switched off mid-celebration (crowd size or the O toggle): back on the seat, no stand pending.
            _stand = StandPhase.None;
            RestoreSeatPosition();
        }

        void RestoreSeatPosition()
        {
            if (!_offsetApplied) return;
            transform.localPosition = _seatLocalPos;
            _offsetApplied = false;
            StandOffsetNow = 0f;
        }

        public bool Has(string state) { return HasOn(0, state) || (HasUpperLayer && HasOn(upperLayer, state)); }

        bool HasOn(int layer, string state)
        {
            return animator != null && !string.IsNullOrEmpty(state) && animator.HasState(layer, Animator.StringToHash(state));
        }

        void Update()
        {
            if (animator == null || !animator.isActiveAndEnabled) return;
            if (_stand != StandPhase.None) { UpdateStanding(); ApplyStandOffset(); }
            else if (_pendingState != null && Time.time >= _pendingAt)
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
