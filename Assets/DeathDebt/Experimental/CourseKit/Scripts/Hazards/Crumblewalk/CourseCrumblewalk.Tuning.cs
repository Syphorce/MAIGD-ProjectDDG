using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S03 (QA S03 major 4; design 04 §5): operator tuning rows for the lab's EXPERIMENTS tab.
    /// Each row's bounds are the same as the Inspector <c>[Range]</c> and the runtime clamps (one source of safe bounds per
    /// parameter). <c>set</c> refuses NaN/∞ (keeps the old value), clamps to the bounds, and logs a TUNE line.
    /// <para><b>When a change applies:</b> phase lengths are read when a tile ENTERS that phase. A running phase never changes
    /// length, so one cycle never mixes two lengths (design 04 §5.3). Tiles with a per-tile Cracking override keep the override.
    /// Trigger mode and contact delay apply from the next fixed step. The sequence interval applies from the next scheduled crack.</para>
    /// </summary>
    public sealed partial class CourseCrumblewalk : IHazardLabTunable
    {
        List<LabTuningRow> tuningRows;

        /// <summary>Tuning rows (built once). Values are TEMP; no HCD-approved value exists yet.</summary>
        public IReadOnlyList<LabTuningRow> LabTuningRows
        {
            get
            {
                if (tuningRows != null) return tuningRows;
                tuningRows = new List<LabTuningRow>
                {
                    Row("H15.P03.crackTime", "Cracking (warning)", "s", 0.4f, 1.2f, 0.05f,
                        () => crackTime, v => crackTime = v,
                        "next phase boundary (a tile's next Cracking; per-tile overrides win)"),
                    Row("H15.P04.absentTime", "Absent", "s", 1.5f, 6f, 0.25f,
                        () => absentTime, v => absentTime = v, "next phase boundary (a tile's next Absent)"),
                    Row("H15.P05.restoreTime", "Restoring", "s", 0.3f, 1.5f, 0.05f,
                        () => restoreTime, v => restoreTime = v, "next phase boundary (a tile's next Restoring)"),
                    Row("H15.P08.blockedRecheck", "Blocked re-check", "s", 0.02f, 0.5f, 0.02f,
                        () => blockedRecheck, v => blockedRecheck = v, "next re-check window (Restoring still checks every step)"),
                    EnumRow("H15.P09.triggerMode", "Trigger mode", new[] { "Contact", "ContactDelay", "ManualOnly (lab)" },
                        () => (float)(int)triggerMode, i => triggerMode = (TriggerMode)i, "next fixed step"),
                    Row("H15.P10.contactDelay", "Contact delay (ContactDelay mode)", "s", 0f, 1f, 0.05f,
                        () => contactDelay, v => contactDelay = v, "next fixed step (the contact counter restarts on the next contact)"),
                    Row("H15.P13.sequenceInterval", "Sequence interval (lab Sequence mode)", "s", 0.6f, 10f, 0.1f,
                        () => sequenceInterval, v => sequenceInterval = v, "next scheduled crack"),
                };
                return tuningRows;
            }
        }

        LabTuningRow Row(string id, string label, string unit, float min, float max, float step,
                         System.Func<float> get, System.Action<float> write, string applies)
        {
            var row = new LabTuningRow { id = id, label = label, unit = unit, min = min, max = max, step = step, get = get, applies = applies, temp = true };
            row.set = v =>
            {
                if (float.IsNaN(v) || float.IsInfinity(v))
                {
                    Log("TUNE REFUSED " + id + " " + v + " (not a number)");
                    return;
                }
                float before = get();
                float now = Mathf.Clamp(v, min, max);
                write(now);
                LastLabAction = "TUNE " + id + " " + before.ToString("0.###") + "→" + now.ToString("0.###") + " " + unit +
                                (now != v ? " (clamped to " + min + "–" + max + ")" : "") + " · applies: " + applies;
                Log(LastLabAction);
            };
            return row;
        }

        LabTuningRow EnumRow(string id, string label, string[] options, System.Func<float> get, System.Action<int> write, string applies)
        {
            var row = new LabTuningRow { id = id, label = label, unit = "", min = 0f, max = options.Length - 1, step = 1f, get = get, options = options, applies = applies, temp = true };
            row.set = v =>
            {
                if (float.IsNaN(v) || float.IsInfinity(v))
                {
                    Log("TUNE REFUSED " + id + " " + v + " (not a number)");
                    return;
                }
                int before = Mathf.Clamp(Mathf.RoundToInt(get()), 0, options.Length - 1);
                int now = Mathf.Clamp(Mathf.RoundToInt(v), 0, options.Length - 1);
                write(now);
                LastLabAction = "TUNE " + id + " " + options[before] + "→" + options[now] + " · applies: " + applies +
                                (now == (int)TriggerMode.ManualOnly ? " (lab-only: a Composition must use Contact or ContactDelay)" : "");
                Log(LastLabAction);
            };
            return row;
        }
    }
}
