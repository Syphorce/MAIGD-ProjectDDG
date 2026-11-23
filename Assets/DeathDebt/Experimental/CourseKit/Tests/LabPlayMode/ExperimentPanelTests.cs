using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 S03 integrator: the EXPERIMENTS-tab hazard controls (TRIGGER / PAUSE / STEP / SEED) and tuning rows
    /// (QA S03 major 4) on the REAL packages built into CharacterLab. Existing Lab Tests exposes none of them.
    /// </summary>
    [Category("LEP003_S03_PANEL")]
    public class ExperimentPanelTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        HazardLabController lab;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("Editor only.");
#endif
            lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab);
            float t = Time.realtimeSinceStartup;
            while (!lab.reaction.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            lab.traceToConsole = false;
            for (int i = 0; i < 3; i++) yield return null;
        }

        IHazardLabSelectable Find(string id)
        {
            var s = HazardLabController.Selectables().FirstOrDefault(x => x.SelectionId == id);
            Assert.IsNotNull(s, "package " + id + " built into CharacterLab");
            return s;
        }

        IEnumerator Select(IHazardLabSelectable s)
        {
            Assert.IsTrue(lab.Select(s, "panel test"), lab.LastSelectionResult);
            float t = Time.realtimeSinceStartup;
            while (lab.SelectionBusy && Time.realtimeSinceStartup - t < 10f) yield return null;
            Assert.IsFalse(lab.SelectionBusy);
            Assert.IsTrue(lab.LastIsolationPassed, lab.LastIsolationReport);
        }

        [UnityTest]
        public IEnumerator PANEL_01_NineSelections_ControlsOnlyInsideAnExperiment()
        {
            yield return Load();
            var all = HazardLabController.Selectables();
            Assert.AreEqual(9, all.Count, "3 experiments × (Hazard Solo, Module Solo, Composition): " + string.Join(", ", all.Select(s => s.SelectionId)));
            Assert.IsTrue(lab.ExperimentsTabVisible);
            Assert.AreEqual(0, lab.SelectedSteppables.Count, "Existing Lab Tests: no hazard controls");
            Assert.AreEqual(0, lab.SelectedTunables.Count, "Existing Lab Tests: no tuning rows");
            Assert.AreEqual(0, lab.ExperimentHazardAction("trigger"), "hazard actions do nothing outside an experiment");
        }

        [UnityTest]
        public IEnumerator PANEL_02_HazardSolo_TriggerPauseStep_SeverityRowClampsAndApplies()
        {
            yield return Load();
            yield return Select(Find("EXP-02_CompressionRun_HazardSolo"));
            var st = lab.SelectedSteppables;
            var tu = lab.SelectedTunables;
            Assert.AreEqual(2, st.Count, "two H09 gates (jaws + ceiling) in the EXP-02 Hazard Solo");
            Assert.AreEqual(2, tu.Count, "both gates expose tuning rows");
            foreach (var t in tu)
                foreach (var row in t.LabTuningRows)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(row.label) || string.IsNullOrEmpty(row.applies), row.id + " label/applies");
                    Assert.Less(row.min, row.max, row.id + " bounds");
                    Assert.Greater(row.step, 0f, row.id + " step");
                    float v = row.get();
                    Assert.That(v, Is.InRange(row.min, row.max), row.id + " current value inside its bounds");
                }

            // severity: Medium (0) → Light (1) → clamped at Light
            var sev = tu[0].LabTuningRows.First(r => r.options != null && r.id.ToLowerInvariant().Contains("sever"));
            float s0 = sev.get();
            lab.ExperimentTune(sev, +1);
            Assert.AreEqual(Mathf.Min(s0 + 1f, sev.max), sev.get(), "severity steps up");
            lab.ExperimentTune(sev, +5);
            Assert.AreEqual(sev.max, sev.get(), "clamped at the last option");
            lab.ExperimentTune(sev, -5);
            Assert.AreEqual(sev.min, sev.get(), "clamped at the first option");

            // a time row is clamped to its safe range by the panel
            var timeRow = tu[0].LabTuningRows.First(r => r.options == null && r.unit == "s");
            lab.ExperimentTune(timeRow, +1000);
            Assert.AreEqual(timeRow.max, timeRow.get(), 1e-4f, timeRow.id + " clamped at max");
            lab.ExperimentTune(timeRow, -1000);
            Assert.AreEqual(timeRow.min, timeRow.get(), 1e-4f, timeRow.id + " clamped at min");

            // PAUSE toggles every steppable; STEP and TRIGGER reach all of them
            Assert.AreEqual(2, lab.ExperimentHazardAction("pause"));
            Assert.IsTrue(st.All(x => x.LabPaused), "all paused");
            Assert.AreEqual(2, lab.ExperimentHazardAction("pause"));
            Assert.IsTrue(st.All(x => !x.LabPaused), "all resumed");
            Assert.AreEqual(2, lab.ExperimentHazardAction("trigger"));
            Assert.AreEqual(2, lab.ExperimentHazardAction("step"));
            Assert.IsTrue(st.All(x => x.LabPaused), "STEP pauses first (QA S03 minor 8)");

            yield return Select(null);
            Assert.AreEqual(0, lab.SelectedSteppables.Count);
            Assert.AreEqual(0, lab.SelectedTunables.Count);
        }

        [UnityTest]
        public IEnumerator PANEL_04_TuneMidWarning_RunningCycleKeepsItsLength_ThenDeselectMidRagdoll_NoLeaks()
        {
            // QA S04/S05 M2 (Gate 6 "changing configs mid-warning / mid-ragdoll"): a panel tuning change while a gate is in its
            // Warning never alters the running phase; a switch away during a knockdown leaves nothing behind.
            yield return Load();
            var comp = HazardLabController.Selectables().First(s => s.SelectionId.StartsWith("EXP-02") && s.Mode == LabMode.Composition);
            yield return Select(comp);
            var gates = lab.SelectedSteppables;
            Assert.Greater(gates.Count, 0);
            IHazardLabSteppable g = null;
            float t = Time.realtimeSinceStartup;
            while (g == null && Time.realtimeSinceStartup - t < 12f)
            {
                g = gates.FirstOrDefault(x => x.LabPhase.Contains("Warning"));
                yield return null;
            }
            Assert.IsNotNull(g, "a gate reached its Warning: " + string.Join(" | ", gates.Select(x => x.LabPhase)));
            int cycle = g.LabCycleIndex;
            float left0 = g.LabPhaseRemaining;
            var tun = (IHazardLabTunable)g;
            var warn = tun.LabTuningRows.First(r => r.options == null && r.label.Contains("Warning"));
            float w0 = warn.get();
            lab.ExperimentTune(warn, +10);
            Assert.Greater(warn.get(), w0, "Warning value changed by the panel");
            yield return null;
            Assert.AreEqual(cycle, g.LabCycleIndex, "the running cycle continues (no restart on tune)");
            Assert.LessOrEqual(g.LabPhaseRemaining, left0 + 0.021f, "the running Warning keeps its length (change applies at the next boundary)");
            // knock the player down, then switch away mid-ragdoll
            var actor = lab.motor.GetComponent<CourseActor>();
            var fwd = lab.motor.transform.forward;
            actor.ApplyImpact(new CourseImpact
            {
                tier = CourseImpactTier.Medium, source = "LEP003 panel test",
                sourcePosition = lab.motor.transform.position + fwd * 1.5f + Vector3.up,
                contactPoint = lab.motor.transform.position + Vector3.up, direction = -fwd, speed = 6f
            });
            t = Time.realtimeSinceStartup;
            while (lab.reaction.Current != HazardLabReactionController.State.Ragdolled && Time.realtimeSinceStartup - t < 3f) yield return null;
            Assert.AreEqual(HazardLabReactionController.State.Ragdolled, lab.reaction.Current, "ragdolled before the switch");
            yield return Select(null);   // asserts isolation PASS
            Assert.AreEqual(HazardLabReactionController.State.Controlled, lab.reaction.Current);
            Assert.AreEqual(lab.health.Max, lab.health.Current);
            Assert.IsFalse(comp.LabArmed, "Composition disarmed on deselect");
            warn.set(w0);
        }

        [UnityTest]
        public IEnumerator PANEL_03_Exp01Composition_FloorAndCannonExposeRows()
        {
            yield return Load();
            var comp = HazardLabController.Selectables().First(s => s.SelectionId.StartsWith("EXP-01") && s.Mode == LabMode.Composition);
            yield return Select(comp);
            var names = string.Join(", ", lab.SelectedTunables.Select(t => t.LabHazardName));
            Assert.AreEqual(2, lab.SelectedTunables.Count, "H10 floor + Linear Cannon: " + names);
            Assert.IsTrue(comp.LabArmed, "Composition armed after S8");
            yield return Select(null);
        }
    }
}
