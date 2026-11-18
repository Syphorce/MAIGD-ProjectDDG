using System.Collections.Generic;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC PT-04b: a hazard that is not a lab cannon but should be tested in the Hazard Lab (for example the course's box
    /// dispenser). The lab knows nothing about its type: it only arms/disarms it from the panel and tells it about every lab Reset
    /// (R, panel RESET, Replay, station change, external restart). Damage and knockdown still go through the scene's normal
    /// player components; the lab does not count these hits in its cannon ledger.
    /// </summary>
    public interface IHazardLabExternalHazard
    {
        /// <summary>Short panel name, e.g. "Box dispenser".</summary>
        string LabLabel { get; }
        bool LabArmed { get; }
        /// <summary>Panel toggle. Disarming must stop the hazard and remove anything it emitted.</summary>
        void SetLabArmed(bool armed);
        /// <summary>The lab was reset: remove emitted objects and restart the hazard's schedule.</summary>
        void OnLabReset(string why);
        /// <summary>One line of live status for the panel (may be empty).</summary>
        string LabStatus { get; }
    }

    /// <summary>Registry the external hazards join while enabled (OnEnable/OnDisable). Main thread only.</summary>
    public static class HazardLabExternalHazards
    {
        static readonly List<IHazardLabExternalHazard> all = new List<IHazardLabExternalHazard>();

        public static IReadOnlyList<IHazardLabExternalHazard> All { get { return all; } }

        public static void Register(IHazardLabExternalHazard hazard)
        {
            if (hazard != null && !all.Contains(hazard)) all.Add(hazard);
        }

        public static void Unregister(IHazardLabExternalHazard hazard)
        {
            all.Remove(hazard);
        }

        internal static void ResetAll(string why)
        {
            // Copy: a hazard may unregister itself while resetting.
            var copy = all.ToArray();
            for (int i = 0; i < copy.Length; i++) if (copy[i] != null) copy[i].OnLabReset(why);
        }
    }
}
