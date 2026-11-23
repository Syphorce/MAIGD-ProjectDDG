using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>TNC-LEP-003 Gate 2: the four Hazard Lab modes. Existing Lab Tests (no selection) is the default and is unchanged.</summary>
    public enum LabMode { ExistingLabTests = 0, HazardSolo = 1, ModuleSolo = 2, Composition = 3 }

    /// <summary>
    /// TNC-LEP-003 Gate 2 (design 04 §2.4 X1): an external hazard that is also an exclusive, versioned experiment selection.
    /// Exactly one selection is active at a time; the lab owns the switch sequence (<see cref="HazardLabController.Select"/>).
    /// An implementation with an empty <see cref="SelectionId"/> is a plain external hazard (PT-04b behaviour) and never selected.
    /// The lab never references CourseKit types: CourseKit's <c>CourseHazardLabHost</c> implements this interface.
    /// </summary>
    public interface IHazardLabSelectable : IHazardLabExternalHazard
    {
        /// <summary>e.g. "EXP-02_CompressionRun_Config". Empty = not a selection.</summary>
        string SelectionId { get; }
        /// <summary>e.g. "0.1.0-draft".</summary>
        string SelectionVersion { get; }
        LabMode Mode { get; }
        /// <summary>Transit anchor on PERMANENT geometry, used while the outgoing package is removed and this one is not yet enabled (S5).</summary>
        Transform SafeAnchor { get; }
        /// <summary>Selection start (S9) and the R / auto-reset return point. Null = stay at <see cref="SafeAnchor"/>.</summary>
        Transform StartAnchor { get; }
        /// <summary>Observer camera fixed anchor while selected. Null = keep the lab's.</summary>
        Transform ObserverAnchor { get; }
        /// <summary>Movement profile applied while selected (HCD B-1: Movement_V2). Null = keep the scene-bound profile.</summary>
        MovementFeelProfile MovementProfile { get; }
        /// <summary>Composition: seconds the defeat is shown before the automatic reset (HCD B-5). ≤ 0 = the lab default.</summary>
        float DefeatAutoResetSeconds { get; }
        bool IsSelected { get; }
        /// <summary>S7: enable exactly this package (roots, its externally owned run). Hazards arm per mode.</summary>
        void OnSelected(string why);
        /// <summary>S1–S6 for this package: disarm, unlock movement before disarming its run, clear counters, remove its roots.</summary>
        void OnDeselected(string why);
        /// <summary>The lab's global hazard policy for this package's course impacts (HCD B-2 target, lab-only Phase 1 scope).</summary>
        void ApplyLabPolicy(bool labImmune);
        /// <summary>S8 package-level isolation proof (I1/I5/I6 for this package). Appends one line per check; false = a leak.</summary>
        bool VerifyIsolation(StringBuilder report);
    }

    /// <summary>
    /// TNC-LEP-003 (design 04 §2.4 X2): optional per-hazard controls for Hazard Solo (TRIGGER / PAUSE / STEP / SEED readout).
    /// Implemented by the S03 hazards (H10, H09, H15); the lab panel shows the controls only when a steppable hazard is selected.
    /// </summary>
    public interface IHazardLabSteppable
    {
        string LabHazardName { get; }
        void LabTrigger();
        bool LabPaused { get; set; }
        void LabStep();
        int LabSeed { get; set; }
        int LabCycleIndex { get; }
        string LabPhase { get; }
        float LabPhaseRemaining { get; }
    }
}
