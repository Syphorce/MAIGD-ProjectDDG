using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 GD-25 — one optional, single-use cash pickup on a course module (prototype, all values TEMP).
    /// <para>This component is data + presentation only. The stage owner (<see cref="Level02Controller"/>) decides claims: once per frame
    /// it tests the living, standing, unqualified contestants against every available pickup and gives it to the CLOSEST one inside
    /// <see cref="radius"/> (one claim per pickup per activation through <see cref="ContinuousCompetition.PickupLedger"/>), credits that
    /// contestant only, then hides it. No physics trigger is involved, so simultaneous contact can never pay twice.</para>
    /// <para>Value semantics: <see cref="value"/> is the final cash credited (before the economy's automatic debt deduction); the ×5
    /// earnings multiplier is never applied to pickups. Pickups are reset at every attempt start and invalidated when their module
    /// collapses or the stage ends.</para>
    /// </summary>
    public class L02CashPickup : MonoBehaviour
    {
        public enum RiskTier { Safe = 0, Moderate = 1, High = 2 }

        [Tooltip("Stable id (module id + slot), used by the ledger, the economy transaction id and the reports.")]
        public string pickupId = "L02-M00-C1";
        [Tooltip("Cash credited to the claimant (TEMP; final amount, no ×5).")]
        [Min(1)] public long value = 2500;
        [Tooltip("Authored risk / opportunity tier (placement intent; also the NPC's baseline exposure estimate).")]
        public RiskTier tier = RiskTier.Safe;
        [Tooltip("Claim radius (metres, horizontal) around the pickup's centre.")]
        [Min(0.3f)] public float radius = 0.85f;
        [Tooltip("Visual root (bundle, plinth, label). Hidden once claimed or invalid.")]
        public GameObject visual;
        [Tooltip("Placement note for the catalog (why here, which trade-off).")]
        [TextArea] public string placementNote = "";

        [Header("TNC-A7 interact cash box (TEMP)")]
        [Tooltip("Claimed by HOLDING Interact in range (human) / standing at it for the same time (NPC), not by touch. Teaches Interact (A7 slide 3).")]
        public bool requiresInteract;
        [Min(0.1f)] public float interactHoldSeconds = 0.6f;
        [System.NonSerialized] public float humanHold, npcHold;
        [System.NonSerialized] public ContestantAgent npcHolder;
        /// <summary>The human is in range of this interact box (drives the Interact prompt).</summary>
        public bool HumanInRange { get; set; }

        public bool Available { get; private set; } = true;
        public string ClaimedBy { get; private set; } = "";
        public string State { get; private set; } = "available";
        public Vector3 Position => transform.position;
        public float Exposure01 => tier == RiskTier.High ? 0.85f : tier == RiskTier.Moderate ? 0.45f : 0.1f;

        float spin;
        Vector3 visualHome;
        bool homeCaptured;

        /// <summary>Attempt start: available again (a new activation of the ledger).</summary>
        public void ResetPickup()
        {
            Available = true; ClaimedBy = ""; State = "available";
            if (visual != null) { visual.SetActive(true); if (homeCaptured) visual.transform.localPosition = visualHome; }
        }

        public void MarkClaimed(string who) { Available = false; ClaimedBy = who; State = "claimed by " + who; if (visual != null) visual.SetActive(false); }

        public void Invalidate(string why) { if (!Available) return; Available = false; State = "invalid (" + why + ")"; if (visual != null) visual.SetActive(false); }

        /// <summary>Course modules without the experiment: hidden and never claimable.</summary>
        public void SetEnabledForRun(bool on)
        {
            if (on) ResetPickup();
            else { Available = false; State = "off (pickups disabled for this stage)"; if (visual != null) visual.SetActive(false); }
        }

        void Awake()
        {
            if (visual != null) { visualHome = visual.transform.localPosition; homeCaptured = true; }
        }

        void Update()
        {
            if (!Available || visual == null) return;
            spin += Time.deltaTime;
            visual.transform.localRotation = Quaternion.Euler(0f, spin * 90f, 0f);
            if (homeCaptured) visual.transform.localPosition = visualHome + Vector3.up * (0.08f * Mathf.Sin(spin * 2.4f));
        }

        void OnDrawGizmos()
        {
            Gizmos.color = tier == RiskTier.High ? Color.red : tier == RiskTier.Moderate ? Color.yellow : Color.green;
            Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.6f, radius);
        }
    }
}
