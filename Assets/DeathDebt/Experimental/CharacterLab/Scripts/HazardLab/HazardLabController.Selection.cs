using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-LEP-003 Gate 2 (design 04 §2–§3, HCD B-1/B-4/B-5): experiment selection inside the ONE CharacterLab scene.
    /// <para>Owned by the controller that already owns Reset, teleport, cameras, Health presets and the trace, so no second manager
    /// competes with it. With no registered <see cref="IHazardLabSelectable"/> (or none selected) the lab behaves exactly as before:
    /// <see cref="anchorOverride"/> is null, the EXPERIMENTS tab is hidden, Fire is enabled, Defeated is ignored.</para>
    /// <para>Switch sequence S0–S9 (one trace line each, "SELECT[Sn]"): guard → disarm every external hazard → void impacts and clear
    /// projectiles → outgoing package removed (movement unlocked BEFORE its run is disarmed, leak L1) → movement profile + transit
    /// anchor + ResetLab (Health refill, hazard resets) + settle → target enabled → teleport to its start → isolation checks (on
    /// failure: one automatic fallback to Existing Lab Tests).</para>
    /// <para>Death (B-5): only while a selection is active. Solo modes: the lethal course hit ends in the reaction's Dead state
    /// (the package switches its ragdoll bridge to deliver lethal course hits) and stays there until a manual Reset. Composition:
    /// the defeat stays visible for the package's delay, then the lab resets to the selection start automatically.</para>
    /// </summary>
    public partial class HazardLabController
    {
        [Header("TNC-LEP-003 experiment selection")]
        [Tooltip("Composition mode: seconds a defeat stays visible before the automatic reset, when the selected package does not set its own (HCD B-5). TEMP.")]
        [Min(0.5f)] public float defaultDefeatAutoResetSeconds = 3f;

        /// <summary>The selected experiment package, or null for Existing Lab Tests.</summary>
        public IHazardLabSelectable ActiveSelection { get; private set; }
        public LabMode ActiveMode => ActiveSelection != null ? ActiveSelection.Mode : LabMode.ExistingLabTests;
        /// <summary>True while a switch sequence runs (a few fixed steps).</summary>
        public bool SelectionBusy { get; private set; }
        /// <summary>Lab Fire / volley only in Existing Lab Tests (design D-LAB-04): no lab shots into an experiment.</summary>
        public bool LabFireEnabled => ActiveSelection == null && !SelectionBusy;
        public string LastSelectionResult { get; private set; } = "";
        public string LastIsolationReport { get; private set; } = "";
        public bool LastIsolationPassed { get; private set; } = true;
        public int Selections { get; private set; }
        public int SelectionFailures { get; private set; }
        public int DefeatsInSelection { get; private set; }
        public int AutoResets { get; private set; }
        public bool AutoResetPending => autoResetAt >= 0f;
        public float AutoResetRemaining => autoResetAt >= 0f ? Mathf.Max(0f, autoResetAt - Time.time) : 0f;
        /// <summary>The scene-bound movement profile recorded at lab enable; Existing Lab Tests always runs on it.</summary>
        public MovementFeelProfile BaselineFeel => baselineFeel;
        /// <summary>Rigidbodies under the player at the first selection (the built ragdoll), for the stale-component check.</summary>
        public int BaselineBodyCount { get; private set; } = -1;
        public bool ExperimentsTabDisabled { get; private set; }

        MovementFeelProfile baselineFeel;
        bool baselineFeelRecorded;
        Transform anchorOverride;
        float autoResetAt = -1f;
        bool inputLockedByDefeat;
        bool selectionSubscribed;
        bool staleSelectionReported;

        /// <summary>Registered external hazards that are selections (non-empty id), in registration order.</summary>
        public static List<IHazardLabSelectable> Selectables()
        {
            var list = new List<IHazardLabSelectable>();
            foreach (var h in HazardLabExternalHazards.All)
            {
                var s = h as IHazardLabSelectable;
                if (s != null && (s as Object) != null && !string.IsNullOrEmpty(s.SelectionId)) list.Add(s);
            }
            return list;
        }

        static string IdOf(IHazardLabSelectable s) => s == null ? "Existing Lab Tests" : s.SelectionId + "@" + s.SelectionVersion + " (" + s.Mode + ")";

        // ---- lifecycle hooks (called from OnEnable / OnDisable / Update / ResetLab / ApplyPreset) ----

        void SelectionOnEnable()
        {
            if (motor != null && !baselineFeelRecorded) { baselineFeel = motor.feel; baselineFeelRecorded = true; }
            if (observer != null && !observerAnchorRecorded) { observerAnchorBaseline = observer.fixedAnchor; observerAnchorRecorded = true; }
            if (health != null && !selectionSubscribed) { health.Defeated += OnDefeatedInSelection; selectionSubscribed = true; }
            ExperimentsTabDisabled = false;   // two failed selections hide the tab only until the lab is enabled again
            SelectionFailures = 0;
        }

        void SelectionOnDisable()
        {
            if (selectionSubscribed && health != null) health.Defeated -= OnDefeatedInSelection;
            selectionSubscribed = false;
            var s = ActiveSelection;
            ActiveSelection = null;
            if (s != null && (s as Object) != null) s.OnDeselected("lab disabled");
            if (motor != null && baselineFeelRecorded) motor.feel = baselineFeel;   // leaving the lab: the scene-bound profile again
            baselineFeelRecorded = false;
            if (observer != null && observerAnchorRecorded) observer.fixedAnchor = observerAnchorBaseline;
            observerAnchorRecorded = false;
            anchorOverride = null;
            autoResetAt = -1f;
            ReleaseDefeatInputLock();
            SelectionBusy = false;
        }

        void SelectionUpdate()
        {
            // QA G2 D3: the selected package was disabled or destroyed on its own (not through Select) — return to
            // Existing Lab Tests instead of keeping a stale selection that blocks Fire and hides the way back.
            if (ActiveSelection != null && !SelectionBusy && ((ActiveSelection as Object) == null || !ActiveSelection.IsSelected))
            {
                if (!staleSelectionReported) { Trace("SELECT selected package disappeared → Existing Lab Tests"); staleSelectionReported = true; }
                if (!Select(null, "selected package disabled or destroyed")) return;   // retried next frame (e.g. while paused)
                staleSelectionReported = false;
                ActiveSelection = null;
                return;
            }
            if (autoResetAt >= 0f && Time.time >= autoResetAt && ActiveSelection != null && !SelectionBusy)
            {
                autoResetAt = -1f;
                AutoResets++;
                ResetLab("auto-reset after defeat (B-5 Composition)");
            }
            ExperimentHotkeys();
        }

        // ---- S03: hazard-local controls for the selected package (design 04 §2.2; X2 IHazardLabSteppable) ----

        IHazardLabSelectable steppablesFor;
        readonly List<IHazardLabSteppable> steppables = new List<IHazardLabSteppable>();

        /// <summary>The hazard pieces of the selected package that offer TRIGGER / PAUSE / STEP / SEED (cached per selection).</summary>
        public IReadOnlyList<IHazardLabSteppable> SelectedSteppables
        {
            get
            {
                if (!ReferenceEquals(steppablesFor, ActiveSelection))
                {
                    steppablesFor = ActiveSelection;
                    steppables.Clear();
                    var c = ActiveSelection as Component;
                    if (c != null) steppables.AddRange(c.GetComponentsInChildren<IHazardLabSteppable>(true));
                }
                return steppables;
            }
        }

        IHazardLabSelectable tunablesFor;
        readonly List<IHazardLabTunable> tunables = new List<IHazardLabTunable>();

        /// <summary>The hazard pieces of the selected package that expose operator tuning rows (QA S03 major 4; design 04 §5).</summary>
        public IReadOnlyList<IHazardLabTunable> SelectedTunables
        {
            get
            {
                if (!ReferenceEquals(tunablesFor, ActiveSelection))
                {
                    tunablesFor = ActiveSelection;
                    tunables.Clear();
                    var c = ActiveSelection as Component;
                    if (c != null) tunables.AddRange(c.GetComponentsInChildren<IHazardLabTunable>(true));
                }
                return tunables;
            }
        }

        /// <summary>Panel action: change one tuning row by <paramref name="steps"/> steps (clamped to the row's bounds; the hazard re-validates).</summary>
        public bool ExperimentTune(LabTuningRow row, int steps)
        {
            if (row == null || row.get == null || row.set == null || ActiveSelection == null || SelectionBusy) return false;
            float before = row.get();
            float v = Mathf.Clamp(before + steps * (row.step > 0f ? row.step : 1f), row.min, row.max);
            if (row.options != null) v = Mathf.Clamp(Mathf.Round(v), 0f, row.options.Length - 1);
            row.set(v);
            float after = row.get();
            Trace($"EXPERIMENT TUNE {row.id} {FormatRow(row, before)} → {FormatRow(row, after)}{(Mathf.Approximately(after, v) ? "" : " (hazard kept/adjusted the value)")} · applies: {row.applies}");
            return !Mathf.Approximately(before, after);
        }

        static string FormatRow(LabTuningRow row, float v)
        {
            if (row.options != null) { int i = Mathf.Clamp(Mathf.RoundToInt(v), 0, row.options.Length - 1); return row.options[i]; }
            return v.ToString(row.step < 0.1f ? "0.00" : "0.0") + (string.IsNullOrEmpty(row.unit) ? "" : " " + row.unit);
        }

        /// <summary>Panel / hotkey action on every steppable hazard of the selected package. Returns how many received it.</summary>
        public int ExperimentHazardAction(string action)
        {
            if (ActiveSelection == null || SelectionBusy) return 0;
            int n = 0;
            foreach (var s in SelectedSteppables)
            {
                if (s == null || (s as Object) == null) continue;
                switch (action)
                {
                    case "trigger": s.LabTrigger(); break;
                    case "pause": s.LabPaused = !s.LabPaused; break;
                    case "step": s.LabStep(); break;
                    case "seed+": s.LabSeed = s.LabSeed + 1; break;
                    case "seed-": s.LabSeed = s.LabSeed - 1; break;
                    default: return 0;
                }
                n++;
            }
            Trace($"EXPERIMENT {action} → {n} hazard(s) in {IdOf(ActiveSelection)}");
            return n;
        }

        // Hotkeys exist only while an experiment is selected, so Existing Lab Tests keeps its exact key map.
        // , = TRIGGER   P = PAUSE/RESUME   . = STEP   Home = back to Existing Lab Tests   (design 04 §2.2/§2.3, §5.7)
        void ExperimentHotkeys()
        {
            // QA S03: not while the game is globally paused (Esc, timeScale 0) — hazard state must not change behind the pause.
            if (ActiveSelection == null || SelectionBusy || TypingInPanel || Time.timeScale == 0f) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.commaKey.wasPressedThisFrame) ExperimentHazardAction("trigger");
            if (kb.periodKey.wasPressedThisFrame) ExperimentHazardAction("step");
            if (kb.pKey.wasPressedThisFrame) ExperimentHazardAction("pause");
            if (kb.homeKey.wasPressedThisFrame) Select(null, "Home key");
        }

        /// <summary>Inside ResetLab, after the restart and the external-hazard resets.</summary>
        void SelectionOnReset()
        {
            autoResetAt = -1f;
            ReleaseDefeatInputLock();
            if (ActiveSelection != null) ActiveSelection.ApplyLabPolicy(Profile.preset == HazardLabProfile.HitPreset.Immune);
        }

        /// <summary>From ApplyPreset: keep the selected package's course-impact policy truthful to the lab preset.</summary>
        void SelectionOnPreset()
        {
            if (ActiveSelection != null) ActiveSelection.ApplyLabPolicy(Profile.preset == HazardLabProfile.HitPreset.Immune);
        }

        // ---- B-5 death ----

        void OnDefeatedInSelection(HazardDefinition by)
        {
            if (ActiveSelection == null) return;   // Existing Lab Tests: unchanged (nothing listened before LEP-003)
            DefeatsInSelection++;
            // The Dead reaction holds the body; this lock also covers a defeat without a ragdoll (labelled fallback path).
            if (motor != null && motor.InputEnabled) { motor.InputEnabled = false; inputLockedByDefeat = true; }
            if (ActiveMode == LabMode.Composition)
            {
                float d = ActiveSelection.DefeatAutoResetSeconds > 0f ? ActiveSelection.DefeatAutoResetSeconds : defaultDefeatAutoResetSeconds;
                d = Mathf.Max(0.5f, d);
                autoResetAt = Time.time + d;
                Trace($"DEFEAT in {IdOf(ActiveSelection)} ({health?.LastDamageCause}): automatic reset in {d:F1} s (B-5 Composition)");
            }
            else Trace($"DEFEAT in {IdOf(ActiveSelection)} ({health?.LastDamageCause}): Dead until a manual Reset (R) (B-5 Solo)");
        }

        void ReleaseDefeatInputLock()
        {
            if (inputLockedByDefeat && motor != null) motor.InputEnabled = true;
            inputLockedByDefeat = false;
        }

        // ---- selection ----

        /// <summary>Switch to <paramref name="target"/> (null = Existing Lab Tests). Returns false when refused at S0.</summary>
        public bool Select(IHazardLabSelectable target, string why = "panel")
        {
            if (SelectionBusy) { Trace("SELECT[S0] refused: a switch is already running"); LastSelectionResult = "refused: busy"; return false; }
            if (Time.timeScale == 0f) { Trace("SELECT[S0] refused: paused (Esc to unpause first)"); LastSelectionResult = "refused: paused"; return false; }
            if (TypingInPanel) { Trace("SELECT[S0] refused: a panel number box has focus"); LastSelectionResult = "refused: typing"; return false; }
            if (target != null && string.IsNullOrEmpty(target.SelectionId)) { LastSelectionResult = "refused: not a selection"; return false; }
            if (!isActiveAndEnabled) return false;
            SelectionBusy = true;
            StartCoroutine(SelectRoutine(target, why, true));
            return true;
        }

        IEnumerator SelectRoutine(IHazardLabSelectable target, string why, bool allowFallback)
        {
            // QA G2 D1: whatever happens inside the sequence (an exception in a package's teardown, a destroyed target),
            // the busy flag is released, so Select and lab Fire can never stay blocked. (A lab disable stops the coroutine
            // without running this; SelectionOnDisable clears the flag on that path.)
            SelectionBusy = true;
            try
            {
                var steps = SelectSteps(target, why, allowFallback);
                while (true)
                {
                    object current;
                    try
                    {
                        if (!steps.MoveNext()) break;
                        current = steps.Current;
                    }
                    catch (System.Exception e)
                    {
                        SelectionFailures++;
                        LastIsolationPassed = false;
                        LastSelectionResult = "FAILED · " + IdOf(target) + " (exception: " + e.Message + ")";
                        Trace("SELECT FAILED with an exception for " + IdOf(target) + ": " + e);
                        Debug.LogException(e, this);
                        break;
                    }
                    yield return current;
                }
            }
            finally { SelectionBusy = false; }
        }

        IEnumerator SelectSteps(IHazardLabSelectable target, string why, bool allowFallback)
        {
            var from = ActiveSelection;
            string toId = IdOf(target);
            if (BaselineBodyCount < 0 && reaction != null && reaction.Ready && reaction.Current == HazardLabReactionController.State.Controlled && motor != null)
                BaselineBodyCount = motor.GetComponentsInChildren<Rigidbody>(true).Length;
            Trace($"SELECT[S0] from={IdOf(from)} to={toId} why={why} state={reaction?.Current} feel={(motor != null && motor.feel != null ? motor.feel.name : "-")} hp={health?.Current}");

            // S1 + S2: every external hazard disarmed (each stops its own clock/emitters), lab shots cancelled.
            CancelVolley("selection change");
            replayAt = -1f;
            var all = new List<IHazardLabExternalHazard>(HazardLabExternalHazards.All);
            foreach (var h in all) if (h != null && (h as Object) != null) h.SetLabArmed(false);
            Trace("SELECT[S1/S2] all external hazards disarmed; volley and replay cancelled");

            // S3: pending impacts voided, ragdoll kinematic, live projectiles cleared.
            if (reaction != null) reaction.ResetState("select");
            if (registry != null) registry.ClearAll();
            Trace("SELECT[S3] reaction reset, live hazards cleared");

            // S4 + S6: outgoing package (movement unlocked before its run is disarmed; roots removed).
            ActiveSelection = null;
            autoResetAt = -1f;
            ReleaseDefeatInputLock();
            if (from != null && (from as Object) != null) from.OnDeselected("select " + toId);
            Physics.SyncTransforms();
            Trace("SELECT[S4/S6] outgoing package removed");

            // S5: movement profile, transit anchor, ResetLab (Health refill, hazards cleared, external resets, body standing).
            if (motor != null && baselineFeelRecorded) motor.feel = target != null && target.MovementProfile != null ? target.MovementProfile : baselineFeel;
            if (target == null) Station = 0;
            anchorOverride = target != null ? target.SafeAnchor : null;
            if (observer != null) observer.fixedAnchor = target != null && target.ObserverAnchor != null ? target.ObserverAnchor : ObserverFixedAnchorBaseline();
            ResetLab("select " + toId);
            // S03 finding (EXP-02 E02_11): when the profile changed, the motor's next update re-enters its V1 state and seeds the
            // planar velocity from the pre-teleport CharacterController velocity (FirstPersonPlayerMotor.EnterV1), so a player
            // switched while moving drifts ~0.1–0.3 m after the teleport. Let that one update happen, then teleport to the same
            // pose again: Teleport now zeroes the V1 state (ResetV1State). Lab code only; the motor is unchanged (B-9 scope).
            if (motor != null)
            {
                Vector3 p = motor.transform.position; float yaw = motor.transform.eulerAngles.y;
                yield return null;
                motor.Teleport(p, yaw);   // always: also covers a velocity carried by any other first-update path
                Trace("SELECT[S5] post-reset re-teleport (zeroes revived V1 velocity)");
            }
            int s5 = 0; yield return Settle(r => s5 = r);
            Trace($"SELECT[S5] profile={(motor != null && motor.feel != null ? motor.feel.name : "-")} anchor={(anchorOverride != null ? anchorOverride.name : "PlayerSpawn/station 0")} settled in {s5} fixed steps");

            // S7: exactly the target enabled.
            if (target != null && (target as Object) != null)
            {
                ActiveSelection = target;
                target.OnSelected("select");
                target.ApplyLabPolicy(Profile.preset == HazardLabProfile.HitPreset.Immune);
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                Trace("SELECT[S7] " + toId + " enabled");
                // S9 (before the checks, which include the placement): from the transit anchor to the selection's own start.
                if (target.StartAnchor != null && motor != null)
                {
                    anchorOverride = target.StartAnchor;
                    motor.Teleport(target.StartAnchor.position, target.StartAnchor.eulerAngles.y);
                    if (observer != null) observer.Snap();
                    int s9 = 0; yield return Settle(r => s9 = r);
                    Trace($"SELECT[S9] at start {target.StartAnchor.name}, settled in {s9} fixed steps");
                }
            }
            else Trace("SELECT[S7] Existing Lab Tests (no package enabled)");

            // S8: isolation checks.
            var rep = new StringBuilder();
            bool ok = VerifyIsolation(target, rep);
            LastIsolationReport = rep.ToString();
            LastIsolationPassed = ok;
            Selections++;
            if (ok)
            {
                // QA G2 D8: a Composition's hazards start only now — player at the start, every check passed.
                if (target != null && target.Mode == LabMode.Composition)
                {
                    target.SetLabArmed(true);
                    Trace("SELECT[S8] Composition hazards armed");
                }
                LastSelectionResult = "READY · " + toId;
                Trace("SELECT[S8] isolation PASS · READY · " + toId);
            }
            else
            {
                SelectionFailures++;
                string failed = LastIsolationReport;
                Trace("SELECT FAILED isolation for " + toId + ":\n" + failed);
                if (allowFallback && target != null)
                {
                    LastSelectionResult = "FAILED · " + toId + " → falling back to Existing Lab Tests";
                    var fallback = SelectSteps(null, "automatic fallback after a failed isolation check", false);
                    while (fallback.MoveNext()) yield return fallback.Current;   // inline, so the D1 guard also covers it
                    if (SelectionFailures >= 2) ExperimentsTabDisabled = true;   // until the lab is disabled and enabled again
                    // QA G2 D4: the panel keeps the FAILING report (the fallback's own result is appended, not substituted).
                    LastIsolationReport = "FAILED selection " + toId + ":\n" + failed +
                                          "\nFallback to Existing Lab Tests (" + (LastIsolationPassed ? "PASS" : "FAIL") + "):\n" + LastIsolationReport;
                    LastIsolationPassed = false;
                    LastSelectionResult = "FAILED · " + toId + " (fell back to Existing Lab Tests; failing checks below)";
                }
                else LastSelectionResult = "FAILED · " + toId;
            }
        }

        IEnumerator Settle(System.Action<int> steps)
        {
            var cc = motor != null ? motor.GetComponent<CharacterController>() : null;
            int grounded = 0, n = 0;
            while (grounded < 2 && n < 30)
            {
                yield return new WaitForFixedUpdate();
                n++;
                if (cc == null || !cc.enabled || cc.isGrounded) grounded++;
            }
            steps(n);
        }

        Transform observerAnchorBaseline;
        bool observerAnchorRecorded;
        Transform ObserverFixedAnchorBaseline()
        {
            return observerAnchorRecorded ? observerAnchorBaseline : observer != null ? observer.fixedAnchor : null;
        }

        /// <summary>S8: I2 hazards, I3 input, I4 Health/reaction (+ stale ragdoll), I7 placement, I9 lab ledger, I10 profile, plus the package's own checks.</summary>
        public bool VerifyIsolation(IHazardLabSelectable target, StringBuilder r)
        {
            bool ok = true;
            void Line(bool pass, string what) { ok &= pass; r.AppendLine((pass ? "PASS " : "FAIL ") + what); }

            // I2 residual hazards
            Line(registry == null || registry.ActiveHazards.Count == 0, $"I2 live lab/production hazards = {(registry != null ? registry.ActiveHazards.Count : 0)}");
            int armedOthers = 0;
            foreach (var h in HazardLabExternalHazards.All)
                if (h != null && (h as Object) != null && h.LabArmed && !ReferenceEquals(h, target)) armedOthers++;
            Line(armedOthers == 0, $"I2 other external hazards armed = {armedOthers}");
            int selectedOthers = 0;
            foreach (var s in Selectables()) if (!ReferenceEquals(s, target) && s.IsSelected) selectedOthers++;
            Line(selectedOthers == 0, $"I1/I2 other packages still enabled = {selectedOthers}");

            // I3 input
            Line(motor == null || motor.InputEnabled, $"I3 motor input enabled = {motor == null || motor.InputEnabled}");
            Line(Mathf.Approximately(Time.timeScale, 1f), $"I3 timeScale = {Time.timeScale:0.##}");

            // I4 Health / reaction / stale ragdoll
            if (health != null) Line(health.Current == health.Max && !health.IsDefeated, $"I4 Health {health.Current}/{health.Max}, defeated={health.IsDefeated}");
            if (reaction != null)
            {
                Line(reaction.Current == HazardLabReactionController.State.Controlled && !reaction.HasPendingImpact,
                     $"I4 reaction {reaction.Current}, pending impact={reaction.HasPendingImpact}");
                if (reaction.Ragdoll != null)
                {
                    int dyn = 0; var parts = reaction.Ragdoll.Parts;
                    for (int i = 0; i < parts.Count; i++) if (parts[i].body != null && !parts[i].body.isKinematic) dyn++;
                    Line(dyn == 0, $"I4 ragdoll bodies still simulated = {dyn}");
                }
            }
            if (motor != null)
            {
                Line(!motor.IsKnockedDown, $"I4 motor knockdown = {motor.IsKnockedDown}");
                int bodies = motor.GetComponentsInChildren<Rigidbody>(true).Length;
                Line(BaselineBodyCount < 0 || bodies == BaselineBodyCount, $"I4 ragdoll rigidbodies under the player = {bodies} (baseline {BaselineBodyCount})");
            }

            // I7 placement
            if (motor != null)
            {
                Vector3 want = target != null ? (target.StartAnchor != null ? target.StartAnchor.position : target.SafeAnchor != null ? target.SafeAnchor.position : motor.transform.position)
                                              : (restart != null && restart.spawnPoint != null ? restart.spawnPoint.position : motor.transform.position);
                Vector3 d = motor.transform.position - want; d.y = 0f;
                Line(d.magnitude <= 0.05f, $"I7 feet {d.magnitude:0.000} m from the anchor (≤ 0.05)");
                var cc = motor.GetComponent<CharacterController>();
                Line(cc == null || cc.isGrounded, $"I7 grounded = {(cc == null || cc.isGrounded)}");
            }

            // I9 lab ledger
            Line(CycleFired == 0 && Ledger.Count == 0, $"I9 lab cycle shots {CycleFired}, ledger {Ledger.Count}");
            Line(HandlerInstalled || HandlerConflict != null, $"I9 lab hit handler installed = {HandlerInstalled}");

            // I10 movement profile
            if (motor != null && baselineFeelRecorded)
            {
                var want = target != null && target.MovementProfile != null ? target.MovementProfile : baselineFeel;
                Line(motor.feel == want, $"I10 movement profile {(motor.feel != null ? motor.feel.name : "-")} (expected {(want != null ? want.name : "-")})");
            }

            // package-level (I1/I5/I6) for every registered selection: only the target enabled, run states consistent
            foreach (var s in Selectables())
            {
                var sb = new StringBuilder();
                bool pass = s.VerifyIsolation(sb);
                ok &= pass;
                r.Append(sb);
            }
            return ok;
        }

        // ---- panel: EXPERIMENTS tab (shown only when at least one selection is registered) ----

        public bool ExperimentsTabVisible => !ExperimentsTabDisabled && AnySelectable();

        /// <summary>Allocation-free "is at least one selection registered" (called several times per OnGUI; QA G2 D6).</summary>
        static bool AnySelectable()
        {
            foreach (var h in HazardLabExternalHazards.All)
            {
                var s = h as IHazardLabSelectable;
                if (s != null && (s as Object) != null && !string.IsNullOrEmpty(s.SelectionId)) return true;
            }
            return false;
        }

        void ExperimentsTab(HazardLabProfile p)
        {
            GUILayout.Label("EXPERIMENTS · one CharacterLab · one selection at a time", sk.h);
            GUILayout.Label($"Mode: {ActiveMode}   ·   Selection: {IdOf(ActiveSelection)}", sk.body);
            GUILayout.Label($"Movement profile: {(motor != null && motor.feel != null ? motor.feel.name : "-")} (experiments use Movement_V2; Existing Lab Tests uses {(baselineFeel != null ? baselineFeel.name : "the scene profile")})", sk.small);
            if (SelectionBusy) GUILayout.Label("Switching…", sk.accent);
            else if (!string.IsNullOrEmpty(LastSelectionResult)) GUILayout.Label(LastSelectionResult, LastIsolationPassed ? sk.accent : sk.warn);
            if (AutoResetPending) GUILayout.Label($"DEFEATED · automatic reset in {AutoResetRemaining:F1} s", sk.warn);
            GUILayout.Space(S(6f));
            GUI.enabled = !SelectionBusy;
            if (GUILayout.Button(new GUIContent("Existing Lab Tests", "Back to the original lab: stations, Fire, the box dispenser panel, the scene movement profile"), ActiveSelection == null ? sk.tabOn : sk.tab))
                Select(null, "panel");
            foreach (var s in Selectables())
            {
                string label = $"{s.SelectionId}  ·  {s.Mode}  ·  {s.SelectionVersion}";
                if (GUILayout.Button(new GUIContent(label, "Select this experiment package (switch sequence S0–S9 with isolation checks)"), ReferenceEquals(s, ActiveSelection) ? sk.tabOn : sk.tab))
                    Select(s, "panel");
            }
            GUI.enabled = true;
            if (ActiveSelection != null)
            {
                GUILayout.Space(S(6f));
                bool armed = ActiveSelection.LabArmed;
                if (GUILayout.Button(new GUIContent(armed ? "Hazards: ON  (click to stop)" : "Hazards: off  (click to start)", "Arm or disarm this package's hazards; Reset (R) restarts them"), armed ? sk.tabOn : sk.tab))
                    ActiveSelection.SetLabArmed(!armed);
                GUILayout.Label(ActiveSelection.LabStatus, sk.small);
                var hz = SelectedSteppables;
                if (hz.Count > 0)
                {
                    GUILayout.Space(S(4f));
                    GUILayout.Label("Hazard controls  ( , TRIGGER   P PAUSE   . STEP   Home = Existing Lab Tests )", sk.h);
                    foreach (var s in hz)
                    {
                        if (s == null || (s as Object) == null) continue;
                        GUILayout.Label($"{s.LabHazardName} · {s.LabPhase} · {s.LabPhaseRemaining:F2} s left · cycle {s.LabCycleIndex} · seed {s.LabSeed}{(s.LabPaused ? " · PAUSED" : "")}", sk.small);
                    }
                    GUI.enabled = !SelectionBusy;
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(new GUIContent("TRIGGER", "Start the next cycle / group / tile now (from its warning)"), sk.tab)) ExperimentHazardAction("trigger");
                    if (GUILayout.Button(new GUIContent("PAUSE / RESUME", "Freeze or resume the hazards' own clocks; the player still moves"), sk.tab)) ExperimentHazardAction("pause");
                    if (GUILayout.Button(new GUIContent("STEP", "Advance to the next phase boundary (pauses first)"), sk.tab)) ExperimentHazardAction("step");
                    if (GUILayout.Button(new GUIContent("Seed −", "Seed takes effect at the next Reset (R)"), sk.tab)) ExperimentHazardAction("seed-");
                    if (GUILayout.Button(new GUIContent("Seed +", "Seed takes effect at the next Reset (R)"), sk.tab)) ExperimentHazardAction("seed+");
                    GUILayout.EndHorizontal();
                    GUI.enabled = true;
                }
                // Tuning rows (design 04 §5.1–5.3): label · value · unit · TEMP · when it applies; − / + stay inside the safe bounds.
                var tu = SelectedTunables;
                foreach (var t in tu)
                {
                    if (t == null || (t as Object) == null || t.LabTuningRows == null) continue;
                    GUILayout.Space(S(4f));
                    GUILayout.Label("Tuning · " + t.LabHazardName + "  (TEMP values; bounds = safe range)", sk.h);
                    foreach (var row in t.LabTuningRows)
                    {
                        if (row == null || row.get == null) continue;
                        GUILayout.BeginHorizontal();
                        GUI.enabled = !SelectionBusy && row.set != null;
                        if (GUILayout.Button(new GUIContent("−", $"{row.label}: −{row.step} (min {row.min})"), sk.tab, GUILayout.Width(S(26f)))) ExperimentTune(row, -1);
                        if (GUILayout.Button(new GUIContent("+", $"{row.label}: +{row.step} (max {row.max})"), sk.tab, GUILayout.Width(S(26f)))) ExperimentTune(row, +1);
                        GUI.enabled = true;
                        string range = row.options != null ? "" : $" [{row.min:0.##}–{row.max:0.##}]";
                        GUILayout.Label($"{row.label}: {FormatRow(row, row.get())}{range}{(row.temp ? " TEMP" : "")} · {row.applies}", sk.small);
                        GUILayout.EndHorizontal();
                    }
                }
            }
            if (!string.IsNullOrEmpty(LastIsolationReport))
            {
                GUILayout.Space(S(6f));
                GUILayout.Label("Last isolation report", sk.h);
                GUILayout.Label(LastIsolationReport, sk.smallLine);
            }
        }
    }
}
