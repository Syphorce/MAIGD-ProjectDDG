using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-LEP-003 S03 (QA S03 major 4; design 04 §5 / X5 "tuning rows"): one operator-tunable value of an experiment hazard,
    /// drawn by the lab's EXPERIMENTS tab with its label, unit and safe bounds. The hazard owns the value and decides WHEN a
    /// change applies (e.g. at the next phase boundary or the next Reset) and says so in <see cref="applies"/>.
    /// Values outside [min, max] are never written: the panel clamps, and the hazard re-validates in <see cref="set"/>.
    /// </summary>
    public sealed class LabTuningRow
    {
        public string id;            // stable, e.g. "H09.P12.severity"
        public string label;         // operator text, e.g. "Severity"
        public string unit;          // "s", "m", "m/s", "" for enums
        public float min, max, step; // safe (TEMP) bounds and the +/- step
        public Func<float> get;
        public Action<float> set;    // must clamp/validate itself; may refuse (keep the old value)
        public string[] options;     // non-null → enum row: value is the option index
        public string applies;       // "next phase", "next Reset (R)", "immediately"
        public bool temp = true;     // shows "TEMP" in the panel (no HCD-approved value)
    }

    /// <summary>Optional, per hazard piece (like <see cref="IHazardLabSteppable"/>): exposes operator tuning rows.</summary>
    public interface IHazardLabTunable
    {
        string LabHazardName { get; }
        IReadOnlyList<LabTuningRow> LabTuningRows { get; }
    }
}
