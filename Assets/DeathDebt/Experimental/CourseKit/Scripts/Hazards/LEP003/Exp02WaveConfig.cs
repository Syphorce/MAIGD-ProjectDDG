using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S04 EXP-02 (tuning row H09.P10 "Sequence preset"): one switch for the per-gate start delays of the Compression
    /// Run gates — in the Inspector (OnValidate) and in the lab's EXPERIMENTS tab (<see cref="IHazardLabTunable"/> row, QA S04/S05
    /// minor). It only writes <see cref="H09PistonCrusher.initialDelaySeconds"/> on the listed gates; H09 reads that value at its next
    /// reset/arm, so a switch takes effect on the next lab Reset (R) or re-selection. No update loop, no physics, no hit path, not a
    /// CoursePiece, so it cannot change H09 behaviour beyond the delays. All values TEMP (S01 EXP-02 package, H09.P09).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Exp02WaveConfig : MonoBehaviour, IHazardLabTunable
    {
        public enum Preset
        {
            /// <summary>L "green wave": delay = k · 5.0 m / 6.5 m/s, a steady runner meets every gate in the same phase.</summary>
            GreenWaveL = 0,
            /// <summary>E1 "reverse wave": the escalation, a non-stop run never clears all gates; pocket waits are needed.</summary>
            ReverseWaveE1 = 1,
            /// <summary>Leave each gate's own Initial Delay alone (hand tuning in the gate Inspector).</summary>
            Custom = 2
        }

        [Tooltip("H09.P10 Sequence preset. Green Wave L (default, learnable) or Reverse Wave E1 (escalation; HCD: E1 only after L is accepted). " +
                 "Custom leaves the gates' own Initial Delay values alone. Applies at the next lab Reset (R) or selection.")]
        public Preset preset = Preset.GreenWaveL;

        [Tooltip("The H09 gates in travel order (G1, G2, G3, G4 slot, C1, C2).")]
        public H09PistonCrusher[] gates = new H09PistonCrusher[0];

        [Tooltip("Preset L initial delays (s), one per gate, TEMP. Safe 0 – 3.96 (one cycle).")]
        public float[] greenWaveDelays = new float[0];

        [Tooltip("Preset E1 initial delays (s), one per gate, TEMP. Safe 0 – 3.96 (one cycle).")]
        public float[] reverseWaveDelays = new float[0];

        /// <summary>The preset last written to the gates (QA readout).</summary>
        public Preset Applied { get; private set; } = Preset.Custom;

        /// <summary>Writes the selected preset's delays to the gates. Returns how many gates were written. Custom writes nothing.</summary>
        public int Apply()
        {
            if (preset == Preset.Custom || gates == null) { Applied = Preset.Custom; return 0; }
            var delays = preset == Preset.GreenWaveL ? greenWaveDelays : reverseWaveDelays;
            if (delays == null) return 0;
            int n = 0;
            for (int i = 0; i < gates.Length && i < delays.Length; i++)
            {
                if (gates[i] == null) continue;
                gates[i].initialDelaySeconds = Mathf.Clamp(delays[i], 0f, 8f);   // H09 Range(0, 8)
                n++;
            }
            Applied = preset;
            return n;
        }

        /// <summary>Delay this preset would give gate <paramref name="index"/> (−1 when not defined).</summary>
        public float DelayFor(Preset p, int index)
        {
            var d = p == Preset.GreenWaveL ? greenWaveDelays : p == Preset.ReverseWaveE1 ? reverseWaveDelays : null;
            return d != null && index >= 0 && index < d.Length ? d[index] : -1f;
        }

        void OnValidate()
        {
            if (preset != Preset.Custom) Apply();
        }

        // ---- IHazardLabTunable: one enum row in the EXPERIMENTS tab ----------------------------------------------------------

        public string LabHazardName { get { return "EXP-02 gate sequence"; } }

        List<LabTuningRow> rows;

        public IReadOnlyList<LabTuningRow> LabTuningRows
        {
            get
            {
                if (rows == null)
                    rows = new List<LabTuningRow>
                    {
                        new LabTuningRow
                        {
                            id = "H09.P10.preset", label = "Sequence preset", unit = "", min = 0f, max = 2f, step = 1f,
                            options = new[] { "Green wave L", "Reverse wave E1 (escalation)", "Custom (per-gate delays)" },
                            get = () => (float)(int)preset,
                            set = v =>
                            {
                                if (float.IsNaN(v)) return;
                                preset = (Preset)Mathf.RoundToInt(Mathf.Clamp(v, 0f, 2f));
                                Apply();
                            },
                            applies = "next Reset (R)",
                        }
                    };
                return rows;
            }
        }
    }
}
