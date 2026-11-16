using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Run;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-INTEG-003 (E7) Engineering Play Mode probes for the integration candidate scene
    /// (<see cref="ProbeScene"/>). Launch from Edit Mode with <see cref="Start(string, string)"/> (e.g. from Unity_RunCommand):
    /// the request is stored in SessionState, the probe's own profile slot (prefix <see cref="SlotPrefix"/>) is selected through
    /// the Editor profile preference, and Play Mode starts on the CURRENT open scene. After the domain reload an
    /// [InitializeOnLoad] hook starts the probe as a coroutine on the scene's RunStateMachine. The probe writes timestamped
    /// progress lines, PASS/FAIL checks and a final "RESULT: PASS|FAIL|TIMEOUT" line to its output file, then leaves Play Mode;
    /// the previous profile slot preference is restored on the way back to Edit Mode.
    /// <para>QA-003: every probe has a hard watchdog (default <see cref="DefaultWatchdogSeconds"/>, never above
    /// <see cref="MaxWatchdogSeconds"/>) measured from the request in real Editor time, driven by EditorApplication.update. A
    /// watchdog stop always writes TIMEOUT, never PASS.</para>
    /// <para>This is Engineering evidence, not a playtest and not independent QA. Scripted placement, API calls and test
    /// fixtures are labelled in the output: [SCRIPTED] (teleport or a public API call standing in for a player action),
    /// [INPUT-SIM] (a queued Input System keyboard event), [FIXTURE] (seeded profile), [TIMESCALE-FIXTURE] (Time.timeScale 4
    /// during Survival/AreaControl/finale Live clocks only) and [INVULN-FIXTURE] (QA invulnerable flag on transit stages).</para>
    /// Probes: smoke, route, finale, defeat (= defeat_stage then defeat_race), defeat_stage, defeat_race, reload, cannons,
    /// cannons_finale, captures (E9: F04/F05 HUD screenshots at 1920x1080 and 1280x720 plus UI Toolkit layout-overlap asserts).
    /// Option suffixes: "+noinput" (Contract decisions through the host API only), "+invuln" (finale Live invulnerable),
    /// "+noshots" (no screenshots), "+stage1" (defeat_stage kills in stage 1 instead of stage 2).
    /// </summary>
    [InitializeOnLoad]
    public static partial class Integ003Probes // partial: TNC-INTEG-004 probes live in Integ004Probes.cs
    {
        public const string ProbeScene = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_INTEG003_FullPath_Candidate.unity";
        public const string EvidenceRoot = @"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-INTEG-003_2026-11-15";
        /// <summary>Optional EditorPrefs override of <see cref="ResultsDir"/> (per machine).</summary>
        public const string ResultsDirPrefKey = "DeathDebt.Integ003Probes.ResultsDir";
        /// <summary>Every probe slot starts with this; no other slot is ever selected, deleted or written by the harness.</summary>
        public const string SlotPrefix = "integ003_";
        public const float DefaultWatchdogSeconds = 240f;
        public const float MaxWatchdogSeconds = 290f;
        /// <summary>Play Mode must have started within this many real seconds of the request.</summary>
        public const float PlayModeEntrySeconds = 45f;
        public static readonly string[] ProbeNames = { "smoke", "route", "finale", "defeat", "defeat_stage", "defeat_race", "reload", "cannons", "cannons_finale", "captures" };
        /// <summary>TEMP Contract rotation by stage index from the TNC-INTEG-003 order (stage 5 / index 4 = race: no offer).</summary>
        static readonly string[] RouteContractRotation = { "CC-01", "CC-02", "CC-04", "CC-05" };

        /// <summary>Folder for probe output files and the probe ledger (outside the repo).</summary>
        public static string ResultsDir
        {
            get
            {
                string o = EditorPrefs.GetString(ResultsDirPrefKey, "");
                return !string.IsNullOrEmpty(o) ? o : Path.Combine(EvidenceRoot, "probes");
            }
        }

        /// <summary>Screenshots from the cannons probe.</summary>
        public static string VisualEvidenceDir => Path.Combine(EvidenceRoot, "visual_evidence");
        /// <summary>E9: HUD screenshots from the 'captures' probe (&lt;name&gt;_&lt;w&gt;x&lt;h&gt;.png).</summary>
        public static string CapturesDir => Path.Combine(VisualEvidenceDir, "captures");
        public static string LedgerPath => Path.Combine(ResultsDir, "Integ003Probes_Ledger.tsv");
        /// <summary>The route probe's final profile values (read by the reload probe).</summary>
        public static string RouteSidecarPath => Path.Combine(ResultsDir, "integ003_fresh_after_route.txt");

        const string K = "DeathDebt.Integ003Probes.E7.";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static Ctx ctx;          // play-mode domain only
        static bool launched;    // per domain
        static double playSeenAt = -1;

        static Integ003Probes()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += OnEditorUpdate;
        }

        // =============================================================================================
        // Public entry points
        // =============================================================================================

        public static string Start(string probeName) => Start(probeName, null);

        /// <summary>
        /// Requests a probe and enters Play Mode on the current open scene. Returns a one-line status ("started: ..." or
        /// "refused: ..."). <paramref name="outFile"/> null/empty = a timestamped file in <see cref="ResultsDir"/>.
        /// </summary>
        public static string Start(string probeName, string outFile)
        {
            var spec = Spec.Parse(probeName);
            if (spec == null) return "refused: unknown probe '" + probeName + "'. Known: " + string.Join(", ", ProbeNames) + " (options: +noinput +invuln +noshots +stage1)";
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "refused: already in (or entering) Play Mode; stop Play Mode first";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "refused: the Editor is compiling or importing";
            string st = SessionState.GetString(K + "state", "");
            if (st == "requested" || st == "running")
            {
                double age = EditorApplication.timeSinceStartup - ParseD(SessionState.GetString(K + "t0", "0"));
                if (age < SessionState.GetFloat(K + "budget", DefaultWatchdogSeconds) + 30f)
                    return "refused: probe '" + SessionState.GetString(K + "probe", "") + "' is still pending/running (" + age.ToString("F0", Inv) + " s); see Status()";
                Cleanup(); // stale request from an earlier session
            }
            var scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.path, ProbeScene, StringComparison.OrdinalIgnoreCase) && !string.Equals(scene.path, Integ004Stabilization.WorkingScene, StringComparison.OrdinalIgnoreCase))
                return "refused: the open scene is '" + scene.path + "', expected '" + ProbeScene + "' or '" + Integ004Stabilization.WorkingScene + "' (open it first; the harness never opens or saves scenes)";
            if (!spec.slot.StartsWith(SlotPrefix, StringComparison.Ordinal)) return "refused: internal slot guard";
            if (Environment.GetEnvironmentVariable(ProfileHost.QaEnvVar) == "1")
                return "refused: environment " + ProfileHost.QaEnvVar + "=1 would override the probe slot";
            foreach (var a in Environment.GetCommandLineArgs())
                if (string.Equals(a, ProfileHost.CommandLineArg, StringComparison.OrdinalIgnoreCase) || string.Equals(a, ProfileHost.PlaytestArg, StringComparison.OrdinalIgnoreCase))
                    return "refused: the Editor command line selects a profile (" + a + "), which would override the probe slot";

            try
            {
                if (string.IsNullOrEmpty(outFile))
                    outFile = Path.Combine(ResultsDir, "probe_" + spec.name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv) + ".txt");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
                File.WriteAllText(outFile, "");
            }
            catch (Exception e) { return "refused: cannot write the output file: " + e.Message; }

            W(outFile, "PROBE " + spec.raw + "  (TNC-INTEG-003 E7 harness; Engineering evidence, not a playtest)");
            W(outFile, "requested " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv) + "  scene=" + scene.path + "  slot=" + spec.slot + "  fresh=" + spec.fresh + "  watchdog=" + spec.budget.ToString("F0", Inv) + " s");
            W(outFile, "labels: [SCRIPTED] teleport/API stand-in for a player action; [INPUT-SIM] queued Input System event; [FIXTURE] seeded profile; [TIMESCALE-FIXTURE] timeScale 4 in Survival/AreaControl/finale Live only; [INVULN-FIXTURE] QA invulnerable on transit stages");

            // ---- Edit-mode pre-steps (only this probe's own integ003_ slot is touched) ----
            string profilePath = ProfileHost.PathForSlot(spec.slot);
            W(outFile, "profile file: " + profilePath);
            try
            {
                if (spec.fresh)
                {
                    foreach (string ext in new[] { "", ".bak", ".tmp" })
                    {
                        string p = profilePath + ext;
                        if (File.Exists(p)) { File.Delete(p); W(outFile, "fresh: deleted " + p); }
                    }
                }
                if (spec.name == "finale" || spec.name == "cannons_finale")
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(profilePath));
                    var svc = new ProfileService(new FileProfileStore(profilePath));
                    svc.Load();
                    svc.Commit(null, d =>
                    {
                        d.debt = 0; d.wallet = 0; d.finalUnlocked = true; d.finaleWon = false;
                        d.movementSpeedTier = 0; d.maxHealthTier = 0; d.luckTier = 0;
                        d.ownedContracts.Clear(); d.appliedTransactionIds.Clear();
                    });
                    W(outFile, "[FIXTURE] eligible-profile fixture written through ProfileService.Commit (debt 0, finalUnlocked true, wallet 0, no upgrades, empty tx log). No economy value was changed.");
                }
                if (spec.name == "reload")
                {
                    if (!File.Exists(profilePath))
                    {
                        W(outFile, "FAIL no saved profile for slot " + spec.slot + " (run the 'route' probe first)");
                        W(outFile, "RESULT: FAIL");
                        AppendLedger(spec.raw, spec.slot, spec.budget, 0, "FAIL", 0, 1, outFile);
                        return "refused: no saved profile for " + spec.slot + " (run 'route' first); RESULT: FAIL written to " + outFile;
                    }
                    var svc = new ProfileService(new FileProfileStore(profilePath));
                    var lr = svc.Load();
                    var snap = svc.Snapshot();
                    SessionState.SetString(K + "disk.debt", svc.Debt.ToString(Inv));
                    SessionState.SetString(K + "disk.wallet", svc.Wallet.ToString(Inv));
                    SessionState.SetInt(K + "disk.tx", snap.appliedTransactionIds.Count);
                    SessionState.SetBool(K + "disk.finaleWon", svc.FinaleWon);
                    W(outFile, "disk before Play Mode (read-only): load=" + lr.Outcome + " debt=" + svc.Debt + " wallet=" + svc.Wallet + " txIds=" + snap.appliedTransactionIds.Count + " finalUnlocked=" + svc.FinalUnlocked);
                }
            }
            catch (Exception e)
            {
                W(outFile, "FAIL edit-mode pre-step: " + e.GetType().Name + ": " + e.Message);
                W(outFile, "RESULT: FAIL");
                AppendLedger(spec.raw, spec.slot, spec.budget, 0, "FAIL", 0, 1, outFile);
                return "refused: pre-step failed (" + e.Message + "); RESULT: FAIL written to " + outFile;
            }

            // ---- Request + slot + Play Mode ----
            SessionState.SetString(K + "probe", spec.raw);
            SessionState.SetString(K + "out", outFile);
            SessionState.SetString(K + "t0", EditorApplication.timeSinceStartup.ToString("R", Inv));
            SessionState.SetFloat(K + "budget", spec.budget);
            SessionState.SetBool(K + "prevSet", EditorPrefs.HasKey(ProfileHost.EditorSlotPrefKey));
            SessionState.SetString(K + "prev", EditorPrefs.GetString(ProfileHost.EditorSlotPrefKey, ""));
            SessionState.SetBool(K + "slotApplied", true);
            EditorPrefs.SetString(ProfileHost.EditorSlotPrefKey, spec.slot);
            SessionState.SetString(K + "state", "requested");
            W(outFile, "profile slot preference set to '" + spec.slot + "' (previous '" + SessionState.GetString(K + "prev", "") + "' restored afterwards); entering Play Mode");
            launched = false;
            EditorApplication.isPlaying = true;
            return "started: " + spec.raw + " -> " + outFile + " (watchdog " + spec.budget.ToString("F0", Inv) + " s; expect RESULT line, then Edit Mode)";
        }

        /// <summary>One-line status of the current / last probe request.</summary>
        public static string Status()
        {
            string st = SessionState.GetString(K + "state", "");
            double age = EditorApplication.timeSinceStartup - ParseD(SessionState.GetString(K + "t0", "0"));
            return "state=" + (st.Length == 0 ? "idle" : st) + " probe=" + SessionState.GetString(K + "probe", "") +
                   " age=" + (st.Length == 0 ? "-" : age.ToString("F0", Inv) + " s") + " out=" + SessionState.GetString(K + "out", "") +
                   " last=" + SessionState.GetString(K + "last", "") + " slotPref=" + EditorPrefs.GetString(ProfileHost.EditorSlotPrefKey, "(unset)");
        }

        /// <summary>Clears a stuck request and restores the slot preference (Edit Mode only).</summary>
        public static string ResetState()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "refused: stop Play Mode first";
            Cleanup();
            return "reset: " + Status();
        }

        // =============================================================================================
        // Request lifecycle (Edit <-> Play)
        // =============================================================================================

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            string st = SessionState.GetString(K + "state", "");
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                if (st == "requested") Launch();
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                if (st == "requested" || st == "running")
                {
                    string file = SessionState.GetString(K + "out", "");
                    if (file.Length > 0)
                    {
                        W(file, "FAIL Play Mode ended before the probe finished (stopped by hand, script reload or crash)");
                        W(file, "RESULT: FAIL");
                        AppendLedger(SessionState.GetString(K + "probe", ""), "", SessionState.GetFloat(K + "budget", 0), Age(), "FAIL", 0, 1, file);
                    }
                    SessionState.SetString(K + "last", "FAIL " + file);
                }
                if (st.Length > 0) Cleanup();
            }
        }

        static double Age() => EditorApplication.timeSinceStartup - ParseD(SessionState.GetString(K + "t0", "0"));

        static void OnEditorUpdate()
        {
            string st = SessionState.GetString(K + "state", "");
            if (st != "requested" && st != "running") return;
            double age = Age();
            float budget = Mathf.Min(SessionState.GetFloat(K + "budget", DefaultWatchdogSeconds), MaxWatchdogSeconds);
            string file = SessionState.GetString(K + "out", "");

            // Fallback: Play Mode has been on for 3 s (scene loaded) but the EnteredPlayMode hook was missed.
            if (EditorApplication.isPlaying) { if (playSeenAt < 0) playSeenAt = EditorApplication.timeSinceStartup; }
            else playSeenAt = -1;
            if (st == "requested" && EditorApplication.isPlaying && !launched && playSeenAt > 0 && EditorApplication.timeSinceStartup - playSeenAt > 3.0) Launch();

            if (st == "requested" && !EditorApplication.isPlayingOrWillChangePlaymode && age > PlayModeEntrySeconds)
            {
                W(file, "FAIL Play Mode was not entered within " + PlayModeEntrySeconds + " s (compile errors or a blocked Editor?)");
                W(file, "RESULT: FAIL");
                AppendLedger(SessionState.GetString(K + "probe", ""), "", budget, age, "FAIL", 0, 1, file);
                SessionState.SetString(K + "last", "FAIL " + file);
                Cleanup();
                return;
            }
            if (age <= budget) return;

            // Hard watchdog: TIMEOUT, never PASS.
            if (ctx != null && !ctx.finished)
            {
                ctx.aborted = true;
                L(ctx, "WATCHDOG: " + budget.ToString("F0", Inv) + " s elapsed since the request (real Editor time); stopping");
                Finish(ctx, "TIMEOUT");
                return;
            }
            W(file, "WATCHDOG: " + budget.ToString("F0", Inv) + " s elapsed since the request without a result");
            W(file, "RESULT: TIMEOUT");
            AppendLedger(SessionState.GetString(K + "probe", ""), "", budget, age, "TIMEOUT", 0, 0, file);
            SessionState.SetString(K + "last", "TIMEOUT " + file);
            SessionState.SetString(K + "state", "done");
            Time.timeScale = 1f;
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            else Cleanup();
        }

        static void Cleanup()
        {
            RestoreResolution(); // E9: no-op unless the 'captures' probe changed the Game view size and did not restore it
            if (SessionState.GetBool(K + "slotApplied", false))
            {
                if (SessionState.GetBool(K + "prevSet", false))
                    EditorPrefs.SetString(ProfileHost.EditorSlotPrefKey, SessionState.GetString(K + "prev", ""));
                else EditorPrefs.DeleteKey(ProfileHost.EditorSlotPrefKey);
            }
            foreach (string k in new[] { "probe", "out", "t0", "state", "prev", "disk.debt", "disk.wallet" }) SessionState.EraseString(K + k);
            SessionState.EraseFloat(K + "budget");
            SessionState.EraseBool(K + "prevSet");
            SessionState.EraseBool(K + "slotApplied");
            SessionState.EraseBool(K + "disk.finaleWon");
            SessionState.EraseInt(K + "disk.tx");
        }

        static void Launch()
        {
            if (launched) return;
            launched = true;
            try { LaunchCore(); }
            catch (Exception e)
            {
                // E7 review: an exception here (e.g. in Bind/Subscribe) used to leave the probe "running" until the watchdog;
                // report it as FAIL at once and leave Play Mode.
                if (ctx != null && !ctx.finished)
                {
                    Check(ctx, false, "probe launched without exceptions", e.GetType().Name + ": " + e.Message);
                    Finish(ctx, "FAIL");
                }
                else Debug.LogException(e);
            }
        }

        static void LaunchCore()
        {
            var spec = Spec.Parse(SessionState.GetString(K + "probe", ""));
            string file = SessionState.GetString(K + "out", "");
            SessionState.SetString(K + "state", "running");
            var x = new Ctx { spec = spec, file = file, t0Real = Time.realtimeSinceStartup };
            ctx = x;
            L(x, "PLAY MODE entered " + Age().ToString("F1", Inv) + " s after the request; scene=" + SceneManager.GetActiveScene().path);
            if (spec == null) { L(x, "FAIL could not read the probe request"); Finish(x, "FAIL"); return; }
            x.run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            if (x.run == null || !x.run.isActiveAndEnabled) { Check(x, false, "an active RunStateMachine is in the scene", ""); Finish(x, "FAIL"); return; }
            x.Bind();
            IEnumerator root;
            switch (spec.name)
            {
                case "smoke": root = Smoke(x); break;
                case "route": root = Route(x); break;
                case "finale": root = Finale(x); break;
                case "defeat": root = Defeat(x, true, true); break;
                case "defeat_stage": root = Defeat(x, true, false); break;
                case "defeat_race": root = Defeat(x, false, true); break;
                case "reload": root = Reload(x); break;
                case "cannons": root = Cannons(x); break;
                case "cannons_finale": root = CannonsFinale(x); break;
                case "captures": root = Captures(x); break;
                default:
                    root = Integ004Root(x); // TNC-INTEG-004 probes
                    if (root == null) { L(x, "FAIL unknown probe"); Finish(x, "FAIL"); return; }
                    break;
            }
            x.Subscribe();
            x.run.StartCoroutine(Runner(x, root));
            x.run.StartCoroutine(Monitor(x));
        }

        // =============================================================================================
        // Context, logging, checks
        // =============================================================================================

        sealed class Spec
        {
            public string raw, name, slot;
            public bool fresh;
            public float budget;
            public HashSet<string> flags = new HashSet<string>();
            public bool Has(string f) => flags.Contains(f);

            public static Spec Parse(string probe)
            {
                if (string.IsNullOrWhiteSpace(probe)) return null;
                var parts = probe.Trim().ToLowerInvariant().Split('+');
                var s = new Spec { raw = probe.Trim().ToLowerInvariant(), name = parts[0] };
                for (int i = 1; i < parts.Length; i++) if (parts[i].Length > 0) s.flags.Add(parts[i]);
                switch (s.name)
                {
                    case "smoke": s.slot = SlotPrefix + "smoke"; s.fresh = true; s.budget = 60f; break;
                    case "route": s.slot = SlotPrefix + "fresh"; s.fresh = true; s.budget = DefaultWatchdogSeconds; break;
                    case "finale": s.slot = SlotPrefix + "finale"; s.fresh = true; s.budget = DefaultWatchdogSeconds; break;
                    case "defeat":
                    case "defeat_stage":
                    case "defeat_race": s.slot = SlotPrefix + "defeat"; s.fresh = true; s.budget = DefaultWatchdogSeconds; break;
                    case "reload": s.slot = SlotPrefix + "fresh"; s.fresh = false; s.budget = 90f; break;
                    case "cannons": s.slot = SlotPrefix + "cannons"; s.fresh = true; s.budget = DefaultWatchdogSeconds; break;
                    case "cannons_finale": s.slot = SlotPrefix + "cannonsf"; s.fresh = true; s.budget = DefaultWatchdogSeconds; break; // integrator addition 17:37
                    case "captures": s.slot = SlotPrefix + "captures"; s.fresh = true; s.budget = DefaultWatchdogSeconds; break; // E9
                    default: if (!Integ004Spec(s)) return null; break; // TNC-INTEG-004 probes (Integ004Probes.cs)
                }
                s.budget = Mathf.Min(s.budget, MaxWatchdogSeconds);
                return s;
            }
        }

        struct Ledger
        {
            public long carried, wallet, debt;
            public int tx;
            public bool valid;
            public override string ToString() => valid ? "carried=" + carried + " wallet=" + wallet + " debt=" + debt + " txIds=" + tx : "(no ledger)";
        }

        enum Decide { None, Confirm, Decline }

        sealed class StageOpts
        {
            public Decide decide = Decide.Decline;
            public bool holdCheck;       // 3 s no-input wait with asserts
            public bool expectOffer;     // FAIL when no offer opens
            public string expectContractId; // E7 review: FAIL when the offer is not this id (null = not asserted)
            public bool requireSpawn;    // E7 review: FAIL when no StageSpawnRouter / spawn entry exists (instead of skipping)
            public bool timescale;       // TIMESCALE-FIXTURE allowed (Survival/AreaControl/finale only)
            public bool invuln;          // INVULN-FIXTURE during this stage's Live
            public bool raceSphere = true;
            public bool expectDefeat;
            public float liveLimitReal = 90f;
            public Func<Ctx, IEnumerator> live; // replaces the default Live driver
            public Func<Ctx, IEnumerator> intro; // E9: runs at Intro after placement, before the offer decision (null = none)
        }

        sealed class StageReport
        {
            public int index; public bool finale, external, offered; public string name = "", type = "", contractId = "", decision = "";
            public DeathDebtLevelDefinition level; // captured at Intro (E7 review: do not re-read CurrentMinigame after the stage)
            public float tIntro, tLive, tLiveEnd;
            public RunState endState;
            public ObjectiveResolution res;
            public bool sphereCarried, bonusEarned;
            public float spawnDistance = -1f;
        }

        sealed class ShotRec
        {
            public int id; public HazardSteering family; public string cannon = "";
            public readonly List<CannonCuePhase> phases = new List<CannonCuePhase>();
            public readonly List<float> times = new List<float>();
            public float predictedWarn = -1f; public CannonCueEndReason end;
        }

        sealed class Ctx
        {
            public Spec spec; public string file; public float t0Real;
            public RunStateMachine run; public MetaFlowView meta; public ProfileHost host; public MinigameContractHost contracts;
            public CourseRun course; public RaceStageDriver driver; public StageSpawnRouter router; public NarrativeDirector narrative;
            public EndingView ending; public CannonCuePresenter cues; public CourseHud courseHud; public LoopHudView loopHud;
            public CourseCarrier carrier; public CourseCarryable sphere;
            public int pass, fail, teleports; public bool aborted, finished, completed, ok;
            public readonly List<string> failures = new List<string>();
            public readonly HashSet<string> labelsUsed = new HashSet<string>();
            public readonly Dictionary<string, float> dwell = new Dictionary<string, float>();
            public readonly List<int> introIndices = new List<int>();
            public readonly List<StageReport> stages = new List<StageReport>();
            public StageReport stage;
            public bool stageAborted, timescaleAllowed, logCues, inPauseWindow;
            /// <summary>TNC-POLISH-005: true = the monitor does NOT auto-advance narrative beats (the probe presses confirm itself).</summary>
            public bool manualNarrative;
            public Ledger lastLive, runStart;
            public long deductions, repaid;
            public int framesSinceChange, armedOutsideRace, unarmedDuringRace, cueEvents, cuesDuringPause;
            public readonly Dictionary<int, ShotRec> shots = new Dictionary<int, ShotRec>();
            public readonly Dictionary<HazardSteering, int> launchedByFamily = new Dictionary<HazardSteering, int>();
            public string lastNarrativeCard = "";
            /// <summary>TNC-INTEG-004: undo actions run once in Finish (restore hit handler, remove virtual devices, frame rate).</summary>
            public readonly List<Action> cleanup = new List<Action>();
            public readonly List<string> captures = new List<string>();          // E9: screenshot paths written
            public readonly HashSet<string> layoutAsserted = new HashSet<string>(); // E9: "<element>@<w>x<h>" with >= 1 overlap assert
            Action<RunState> onState; Action onContract; Action<CourseState> onCourse; Action<CourseResult, bool> onResult;
            Action<CannonCue> onCue; Action<Hazard> onLaunch; Action<HazardDefinition> onDefeated;
            ContractPhase lastPhase = ContractPhase.None;

            public void Bind()
            {
                meta = UnityEngine.Object.FindFirstObjectByType<MetaFlowView>();
                host = run.profileHost != null ? run.profileHost : UnityEngine.Object.FindFirstObjectByType<ProfileHost>();
                contracts = run.contractHost != null ? run.contractHost : run.GetComponent<MinigameContractHost>();
                course = UnityEngine.Object.FindFirstObjectByType<CourseRun>();
                driver = UnityEngine.Object.FindFirstObjectByType<RaceStageDriver>();
                router = UnityEngine.Object.FindFirstObjectByType<StageSpawnRouter>();
                narrative = UnityEngine.Object.FindFirstObjectByType<NarrativeDirector>();
                ending = UnityEngine.Object.FindFirstObjectByType<EndingView>();
                cues = UnityEngine.Object.FindFirstObjectByType<CannonCuePresenter>();
                courseHud = UnityEngine.Object.FindFirstObjectByType<CourseHud>();
                loopHud = UnityEngine.Object.FindFirstObjectByType<LoopHudView>();
                sphere = UnityEngine.Object.FindFirstObjectByType<CourseCarryable>();
                carrier = run.player != null ? run.player.GetComponentInChildren<CourseCarrier>() : null;
                if (carrier == null) carrier = UnityEngine.Object.FindFirstObjectByType<CourseCarrier>();
            }

            public void Subscribe()
            {
                var x = this;
                onState = s =>
                {
                    x.framesSinceChange = 0;
                    L(x, "STATE -> " + s + " (minigame index " + run.MinigameIndex + ", inFinale=" + run.InFinale + ", timeScale=" + Time.timeScale.ToString("0.##", Inv) + ")");
                    if (s == RunState.Intro) x.introIndices.Add(run.InFinale ? -1 : run.MinigameIndex);
                };
                run.StateChanged += onState;
                if (contracts != null)
                {
                    onContract = () =>
                    {
                        if (contracts.Phase == x.lastPhase) return;
                        x.lastPhase = contracts.Phase;
                        L(x, "CONTRACT phase -> " + contracts.Phase + (contracts.Current != null ? " (" + contracts.Current.Definition.Id + ")" : ""));
                    };
                    contracts.Changed += onContract;
                }
                if (course != null)
                {
                    onCourse = cs => L(x, "COURSE state -> " + cs + " (armed=" + course.Armed + ", clock=" + course.ClockRemaining.ToString("F2", Inv) + ")");
                    course.StateChanged += onCourse;
                    onResult = (r, g) => L(x, "COURSE ResultPosted completed=" + r.completed + " timedOut=" + r.timedOut + " defeated=" + r.defeated + " official=" + r.official + " bonusEarned=" + r.bonusEarned + " elapsed=" + r.timeElapsed.ToString("F2", Inv) + " granted=" + g);
                    course.ResultPosted += onResult;
                }
                if (run.spawner != null)
                {
                    onCue = c => OnCue(x, c);
                    run.spawner.CannonCueRaised += onCue;
                }
                if (run.registry != null)
                {
                    onLaunch = h =>
                    {
                        if (!x.logCues || h == null || h.definition == null) return;
                        x.launchedByFamily.TryGetValue(h.definition.steering, out int n);
                        x.launchedByFamily[h.definition.steering] = n + 1;
                        L(x, "HAZARD launched " + h.definition.steering + "/" + h.definition.kind);
                    };
                    run.registry.HazardLaunched += onLaunch;
                }
                if (run.health != null)
                {
                    onDefeated = def => L(x, "HEALTH Defeated cause='" + run.health.LastDamageCause + "'");
                    run.health.Defeated += onDefeated;
                }
            }

            public void Unsubscribe()
            {
                if (run == null) return;
                if (onState != null) run.StateChanged -= onState;
                if (contracts != null && onContract != null) contracts.Changed -= onContract;
                if (course != null) { if (onCourse != null) course.StateChanged -= onCourse; if (onResult != null) course.ResultPosted -= onResult; }
                if (run.spawner != null && onCue != null) run.spawner.CannonCueRaised -= onCue;
                if (run.registry != null && onLaunch != null) run.registry.HazardLaunched -= onLaunch;
                if (run.health != null && onDefeated != null) run.health.Defeated -= onDefeated;
            }
        }

        static float Now(Ctx x) => Time.realtimeSinceStartup - x.t0Real;

        static void L(Ctx x, string s)
        {
            if (x == null || string.IsNullOrEmpty(x.file)) return;
            try { File.AppendAllText(x.file, Now(x).ToString("F2", Inv).PadLeft(8) + "s  " + s + Environment.NewLine); }
            catch (Exception) { /* evidence write failure must never break the run */ }
        }

        static void W(string file, string s)
        {
            if (string.IsNullOrEmpty(file)) return;
            try { File.AppendAllText(file, "  [edit]  " + s + Environment.NewLine); } catch (Exception) { }
        }

        static void Note(Ctx x, string label, string text)
        {
            x.labelsUsed.Add(label);
            L(x, "[" + label + "] " + text);
        }

        static bool Check(Ctx x, bool cond, string label, string detail)
        {
            if (cond) x.pass++;
            else { x.fail++; x.failures.Add(label); }
            L(x, (cond ? "PASS " : "FAIL ") + label + (string.IsNullOrEmpty(detail) ? "" : "  | " + detail));
            return cond;
        }

        static string P(Vector3 v) => "(" + v.x.ToString("F2", Inv) + ", " + v.y.ToString("F2", Inv) + ", " + v.z.ToString("F2", Inv) + ")";
        static double ParseD(string s) => double.TryParse(s, NumberStyles.Float, Inv, out double d) ? d : 0;

        static Ledger Snap(Ctx x)
        {
            var l = new Ledger();
            try
            {
                var prof = x.run.Profile;
                l.debt = prof.Debt; l.wallet = prof.Wallet; l.tx = prof.Snapshot().appliedTransactionIds.Count;
                l.carried = x.run.Session != null ? x.run.Session.CarriedCash : 0;
                l.valid = true;
            }
            catch (Exception e) { L(x, "ledger read failed: " + e.Message); }
            return l;
        }

        static string Delta(Ledger a, Ledger b) =>
            "dCarried=" + (b.carried - a.carried) + " dWallet=" + (b.wallet - a.wallet) + " dDebt=" + (b.debt - a.debt) + " dTx=" + (b.tx - a.tx);

        static void Money(Ctx x, string evt, Ledger a, Ledger b) => L(x, "MONEY " + evt + ": before " + a + " | after " + b + " | " + Delta(a, b));

        // =============================================================================================
        // Coroutine plumbing
        // =============================================================================================

        /// <summary>Runs nested IEnumerators itself (so any exception is caught and reported), checks the abort flag each step.</summary>
        static IEnumerator Runner(Ctx x, IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            for (int i = 0; i < 4; i++) yield return null; // let every scene Start run
            while (stack.Count > 0)
            {
                if (x.aborted || x.finished) yield break;
                var top = stack.Peek();
                bool more;
                object cur = null;
                try
                {
                    more = top.MoveNext();
                    if (more) cur = top.Current;
                }
                catch (Exception e)
                {
                    Check(x, false, "probe ran without exceptions", e.GetType().Name + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault());
                    Finish(x, "FAIL");
                    yield break;
                }
                if (!more) { stack.Pop(); continue; }
                if (cur is IEnumerator nested) { stack.Push(nested); continue; }
                yield return cur;
            }
            if (!x.finished) Finish(x, null);
        }

        /// <summary>Per-frame sampling: dwell buckets, narrative pump, timescale fixture, last Live ledger, course arming.</summary>
        static IEnumerator Monitor(Ctx x)
        {
            while (!x.finished)
            {
                try { Tick(x); }
                catch (Exception e) { L(x, "monitor exception (ignored): " + e.Message); }
                yield return null;
            }
        }

        static void Tick(Ctx x)
        {
            var run = x.run;
            if (run == null) return;
            var s = run.State;
            string bucket = s.ToString();
            if (x.narrative != null && x.narrative.IsOpen) bucket = "NarrativeBeat";
            else if (s == RunState.Intro && run.ContractOfferHolding) bucket = "Intro.ContractOfferHold";
            else if (s == RunState.Ready && x.meta != null) bucket = x.meta.IsShopOpen ? "Ready.Shop" : x.meta.IsTitleOpen ? "Ready.Title" : "Ready";
            else if (s == RunState.Wave && run.pause != null && run.pause.IsPaused) bucket = "Wave.Paused";
            x.dwell.TryGetValue(bucket, out float d);
            x.dwell[bucket] = d + Time.unscaledDeltaTime;

            // Narrative beats hold the run (PresentationHeld): advance them once armed, like a confirm press.
            if (!x.manualNarrative && x.narrative != null && x.narrative.IsOpen && x.narrative.IsArmed)
            {
                string id = x.narrative.CurrentBeatId + "#" + x.narrative.Card;
                if (x.narrative.Advance() && id != x.lastNarrativeCard)
                {
                    x.lastNarrativeCard = id;
                    Note(x, "SCRIPTED", "NarrativeDirector.Advance() (the confirm handler) on beat card " + id);
                }
            }

            if (x.timescaleAllowed && s == RunState.Wave && (run.pause == null || !run.pause.IsPaused) && !Mathf.Approximately(Time.timeScale, 4f))
                Time.timeScale = 4f;

            if (s == RunState.Wave && run.Session != null) x.lastLive = Snap(x);

            x.framesSinceChange++;
            if (x.course != null)
            {
                bool raceLive = run.IsExternalStage && s == RunState.Wave;
                if (x.course.Armed && !raceLive && x.framesSinceChange > 3)
                {
                    if (x.armedOutsideRace == 0) L(x, "OBSERVED CourseRun Armed outside race Live (state " + s + ", stage " + run.MinigameIndex + ")");
                    x.armedOutsideRace++;
                }
                if (raceLive && !x.course.Armed && x.framesSinceChange > 3 && x.stage != null && x.stage.endState != RunState.Defeat)
                    x.unarmedDuringRace++;
            }
        }

        static IEnumerator WaitReal(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        /// <summary>Waits (real time) for <paramref name="cond"/>; result in x.ok.</summary>
        static IEnumerator Until(Ctx x, Func<bool> cond, float timeoutReal)
        {
            float end = Time.realtimeSinceStartup + timeoutReal;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
            x.ok = cond();
        }

        static void Finish(Ctx x, string forced)
        {
            if (x.finished) return;
            string result = forced ?? (x.fail == 0 && x.completed ? "PASS" : "FAIL");
            if (forced == null && x.fail == 0 && !x.completed) L(x, "FAIL the probe did not reach its end");
            try
            {
                if (x.dwell.Count > 0)
                    L(x, "DWELL (real seconds, raw measurement, no pacing target): " + string.Join("  ", x.dwell.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value.ToString("F1", Inv))));
                L(x, "SUMMARY checks pass=" + x.pass + " fail=" + x.fail + (x.failures.Count > 0 ? " failed=[" + string.Join("; ", x.failures) + "]" : "") +
                     " teleports=" + x.teleports + " labels=[" + string.Join(", ", x.labelsUsed.OrderBy(s => s)) + "] duration=" + Now(x).ToString("F1", Inv) + " s real");
            }
            catch (Exception) { }
            x.finished = true;
            x.aborted = true;
            foreach (var undo in x.cleanup) { try { undo(); } catch (Exception e) { L(x, "cleanup exception (ignored): " + e.Message); } } // INTEG-004
            x.cleanup.Clear();
            x.Unsubscribe();
            x.timescaleAllowed = false;
            Time.timeScale = 1f;
            if (x.run != null && x.run.health != null) x.run.health.Invulnerable = false;
            string restored = RestoreResolution(); // E9: null unless the 'captures' probe changed the Game view size
            if (restored != null) L(x, "Game view rendering resolution restore: " + restored);
            L(x, "RESULT: " + result);
            AppendLedger(x.spec != null ? x.spec.raw : "?", x.spec != null ? x.spec.slot : "", SessionState.GetFloat(K + "budget", 0), Age(), result, x.pass, x.fail, x.file);
            SessionState.SetString(K + "last", result + " " + x.file);
            SessionState.SetString(K + "state", "done");
            EditorApplication.isPlaying = false;
        }

        static void AppendLedger(string probe, string slot, float budget, double seconds, string result, int pass, int fail, string file)
        {
            try
            {
                Directory.CreateDirectory(ResultsDir);
                bool header = !File.Exists(LedgerPath);
                using (var w = new StreamWriter(LedgerPath, true))
                {
                    if (header) w.WriteLine("when\tprobe\tslot\tscene\twatchdog_s\tduration_s\tresult\tpass\tfail\tevidence");
                    w.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv) + "\t" + probe + "\t" + slot + "\t" + ProbeScene + "\t" +
                                budget.ToString("F0", Inv) + "\t" + seconds.ToString("F1", Inv) + "\t" + result + "\t" + pass + "\t" + fail + "\t" + file);
                }
            }
            catch (Exception) { }
        }

        // =============================================================================================
        // Shared steps
        // =============================================================================================

        /// <summary>Scene ready, slot guard (aborts on a wrong slot so no other profile is ever written), Title visible.</summary>
        static IEnumerator Boot(Ctx x)
        {
            x.ok = false;
            var run = x.run;
            yield return Until(x, () => run.State == RunState.Ready, 15f);
            if (!Check(x, x.ok, "RunStateMachine reached Ready", "state=" + run.State)) yield break;
            if (!Check(x, x.host != null, "ProfileHost present", "")) yield break;
            if (!Check(x, x.host.Slot == x.spec.slot, "profile slot is the probe slot (safety guard)", "loaded '" + x.host.Slot + "' expected '" + x.spec.slot + "' path=" + x.host.ProfilePath))
            {
                x.aborted = true;
                Finish(x, "FAIL");
                yield break;
            }
            Check(x, x.host.IsAvailable, "profile available", "load=" + (x.host.LoadResult != null ? x.host.LoadResult.Outcome.ToString() : "?"));
            L(x, "profile loaded: " + Snap(x) + " finalUnlocked=" + run.Profile.FinalUnlocked + " finaleWon=" + run.Profile.FinaleWon + " path=" + x.host.ProfilePath);
            L(x, "scene wiring: meta=" + (x.meta != null) + " contracts=" + (x.contracts != null) + " waitForDecision=" + (x.contracts != null && x.contracts.waitForDecision) +
                 " course=" + (x.course != null) + " driver=" + (x.driver != null) + " router=" + (x.router != null) + " narrative=" + (x.narrative != null) +
                 " ending=" + (x.ending != null) + " cuePresenter=" + (x.cues != null) + " courseHud=" + (x.courseHud != null) + " sphere=" + (x.sphere != null) +
                 " carrier=" + (x.carrier != null) + " path=" + (run.path != null ? run.path.name : "null") + " minigames=" + run.MinigameCount +
                 " multiPurchaseAsset=" + (run.BalanceSettings != null && run.BalanceSettings.intermissionMultiPurchase));
            if (!Check(x, x.meta != null, "MetaFlowView (Title/Shop) present", "")) yield break;
            yield return Until(x, () => x.meta.IsTitleOpen, 15f);
            if (!Check(x, x.ok, "Title visible", "title=" + x.meta.IsTitleOpen + " shop=" + x.meta.IsShopOpen)) yield break;
            x.ok = true;
        }

        /// <summary>START RUN from the Title (or the Shop's START NEXT RUN) through MetaFlowView.StartRun, the buttons' handler.</summary>
        static IEnumerator StartRunFromFrontEnd(Ctx x)
        {
            x.ok = false;
            yield return WaitReal(0.5f); // the screens' input arm time
            string screen = x.meta.IsTitleOpen ? "Title START RUN" : x.meta.IsShopOpen ? "Shop START NEXT RUN" : "front end";
            Note(x, "SCRIPTED", "MetaFlowView.StartRun() (the " + screen + " button handler)");
            x.meta.StartRun();
            yield return null;
            x.runStart = Snap(x);
            x.deductions = 0; x.repaid = 0;
            L(x, "LEDGER run start: " + x.runStart);
            x.ok = Check(x, x.run.Session != null && x.run.State == RunState.Intro, "run started into the first Intro", "state=" + x.run.State + " session=" + (x.run.Session != null));
        }

        static IEnumerator DecideOffer(Ctx x, bool confirm)
        {
            var host = x.contracts;
            string how = null;
            if (!x.spec.Has("noinput") && UnityEngine.InputSystem.Keyboard.current != null)
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                var key = confirm ? UnityEngine.InputSystem.Key.F : UnityEngine.InputSystem.Key.G;
                bool queued = QueueKey(x, kb, key, true);
                yield return null; yield return null;
                QueueKey(x, kb, key, false); // always release
                yield return null; yield return null;
                if (queued && host.Phase != ContractPhase.Offered)
                {
                    how = "queued keyboard '" + key + "' press/release (the host's real InputAction path)";
                    Note(x, "INPUT-SIM", "Contract " + (confirm ? "ACCEPT" : "DECLINE") + " via " + how);
                }
                else L(x, "input simulation did not decide the offer (Game view focus / background input policy); using the host API");
            }
            if (how == null)
            {
                bool done = confirm ? host.Confirm() : host.Decline();
                how = "MinigameContractHost." + (confirm ? "Confirm()" : "Decline()") + " ok=" + done;
                Note(x, "SCRIPTED", "Contract " + (confirm ? "ACCEPT" : "DECLINE") + " via " + how);
            }
            x.stage.decision = (confirm ? "Confirm" : "Decline") + " (" + how + ")";
            var want = confirm ? ContractPhase.Confirmed : ContractPhase.Declined;
            Check(x, host.Phase == want, "offer " + (confirm ? "accepted" : "declined") + " exactly as asked", "phase=" + host.Phase + " decision=" + host.LastDecision);
        }

        static bool QueueKey(Ctx x, UnityEngine.InputSystem.Keyboard kb, UnityEngine.InputSystem.Key key, bool down)
        {
            try
            {
                var state = down ? new UnityEngine.InputSystem.LowLevel.KeyboardState(key) : new UnityEngine.InputSystem.LowLevel.KeyboardState();
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, state);
                return true;
            }
            catch (Exception e)
            {
                L(x, "input simulation unavailable: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        /// <summary>One stage (minigame or finale) from its Intro to the state after Resolve (Intermission / Victory / Ending / ...).</summary>
        static IEnumerator PlayStage(Ctx x, StageOpts o)
        {
            var run = x.run;
            var r = new StageReport();
            x.stage = r; x.stageAborted = false;
            yield return Until(x, () => run.State == RunState.Intro, 20f);
            if (!Check(x, x.ok, "stage Intro reached", "state=" + run.State)) { x.stageAborted = true; yield break; }
            x.stages.Add(r);
            r.index = run.MinigameIndex; r.finale = run.InFinale; r.tIntro = Now(x);
            var level = run.CurrentMinigame;
            r.level = level;
            r.name = level != null ? level.displayName : "?";
            var spec = level != null ? level.ToObjectiveSpec() : null;
            r.type = spec != null ? spec.type.ToString() : "?";
            r.external = run.IsExternalStage;
            L(x, "STAGE " + (r.finale ? "FINALE" : (r.index + 1).ToString(Inv)) + " '" + r.name + "' type=" + r.type +
                 (r.external ? " external=" + run.ExternalObjective.RulesetId : "") + " introRemaining=" + run.IntroRemaining.ToString("F2", Inv) +
                 " hp=" + run.health.Current + "/" + run.health.Max + " ledger " + Snap(x));

            // Stage placement (StageSpawnRouter, at Intro)
            yield return null; yield return null;
            if (x.router != null && level != null)
            {
                var e = StageSpawnRouter.Find(x.router.entries, level);
                if (e != null)
                {
                    r.spawnDistance = Vector3.Distance(run.player.transform.position, e.spawn.position);
                    Check(x, r.spawnDistance < 1.5f, "StageSpawnRouter placed the player at the stage spawn at Intro",
                        "distance=" + r.spawnDistance.ToString("F2", Inv) + " m spawn=" + P(e.spawn.position) + " routerTeleports=" + x.router.Teleports);
                }
                else Check(x, false, "StageSpawnRouter has a spawn for this stage", r.name);
            }
            else if (o.requireSpawn) Check(x, false, "StageSpawnRouter present to place the player at Intro", "router=" + (x.router != null) + " level=" + (level != null));

            if (o.intro != null) yield return o.intro(x); // E9 captures at Intro (before any offer decision)

            // Contract offer
            var host = x.contracts;
            if (host != null && host.Phase == ContractPhase.Offered)
            {
                r.offered = true;
                r.contractId = host.Current != null ? host.Current.Definition.Id : "?";
                L(x, "OFFER open: " + r.contractId + " multiplier=" + host.Multiplier + " waitForDecision=" + host.waitForDecision + " tracker=" + host.TrackerState);
                if (o.expectContractId != null)
                    Check(x, r.contractId == o.expectContractId, "offered Contract is the rotation's " + o.expectContractId, "offered=" + r.contractId);
                if (o.holdCheck)
                {
                    // A narrative beat also holds the Intro (PresentationHeld) and suspends the offer-hold bookkeeping: let it close first.
                    yield return Until(x, () => x.narrative == null || !x.narrative.IsOpen, 25f);
                    yield return null; yield return null;
                    float intro0 = run.IntroRemaining;
                    yield return WaitReal(3f);
                    Check(x, host.Phase == ContractPhase.Offered, "offer still Offered after a 3 s no-input wait", "phase=" + host.Phase);
                    Check(x, run.IntroRemaining >= intro0 - 0.0001f, "Intro countdown did not decrease while the offer waits", intro0.ToString("F3", Inv) + " -> " + run.IntroRemaining.ToString("F3", Inv));
                    Check(x, !run.player.InputEnabled, "player input disabled while the offer waits", "InputEnabled=" + run.player.InputEnabled);
                    Check(x, run.ContractOfferHolding, "run reports ContractOfferHolding", "");
                    Check(x, run.State == RunState.Intro, "still in Intro (no Live behind the offer)", "state=" + run.State);
                }
                else yield return WaitReal(0.45f); // decision arm delay
                if (o.decide != Decide.None) yield return DecideOffer(x, o.decide == Decide.Confirm);
            }
            else
            {
                L(x, "no Contract offer at this Intro (phase=" + (host != null ? host.Phase.ToString() : "no host") + ")");
                if (o.expectOffer) Check(x, false, "a Contract offer opens at this Intro", "expected " + (o.expectContractId ?? "an offer"));
                else if (o.decide != Decide.None && o.expectContractId != null)
                    L(x, "NOT COVERED: no " + o.expectContractId + " offer at this Intro, so its " + o.decide + " path was not exercised (eligibility may suppress it)");
            }

            // Live
            yield return Until(x, () => run.State != RunState.Intro, 40f);
            if (!Check(x, run.State == RunState.Wave, "Live began", "state=" + run.State + " introRemaining=" + run.IntroRemaining.ToString("F2", Inv))) { x.stageAborted = true; yield break; }
            r.tLive = Now(x);
            L(x, "LIVE " + r.name + " (intro took " + (r.tLive - r.tIntro).ToString("F1", Inv) + " s real; contract phase=" + (host != null ? host.Phase.ToString() : "-") + ")");
            bool setInvuln = false;
            if (o.invuln && !run.health.Invulnerable)
            {
                run.health.Invulnerable = true; setInvuln = true;
                Note(x, "INVULN-FIXTURE", "PlayerHealth.Invulnerable = true for this transit Live (QA flag; penalties still apply)");
            }
            x.timescaleAllowed = o.timescale && !r.external && (r.finale || spec != null && (spec.type == ObjectiveType.Survival || spec.type == ObjectiveType.AreaControl));
            if (x.timescaleAllowed) Note(x, "TIMESCALE-FIXTURE", "Time.timeScale = 4 during this " + (r.finale ? "finale" : r.type) + " Live clock only");

            if (o.live != null) yield return o.live(x);
            else if (r.external) yield return RaceLive(x, o, r);
            else yield return DriveObjective(x, o.liveLimitReal);

            yield return Until(x, () => run.State != RunState.Wave, Mathf.Max(5f, o.liveLimitReal));
            x.timescaleAllowed = false;
            if (setInvuln) run.health.Invulnerable = false;
            r.tLiveEnd = Now(x);
            r.endState = run.State;
            L(x, "LIVE ended after " + (r.tLiveEnd - r.tLive).ToString("F1", Inv) + " s real -> " + run.State + " hp=" + run.health.Current);
            if (run.State == RunState.Wave) { Check(x, false, "Live ended within its limit", r.name); x.stageAborted = true; yield break; }
            if (run.State == RunState.Defeat)
            {
                L(x, "DEFEAT cause='" + run.FinalCause + "'");
                if (!o.expectDefeat) { Check(x, false, "survived " + r.name, "cause='" + run.FinalCause + "'"); x.stageAborted = true; }
                yield break;
            }
            if (run.State == RunState.Resolve)
            {
                var res = run.Session.LastResolution;
                r.res = res;
                var pre = x.lastLive; var post = Snap(x);
                if (r.finale)
                {
                    L(x, "FINALE resolve: finale=" + run.Session.Finale + " tx=" + (run.Session.FinaleTransaction != null ? run.Session.FinaleTransaction.Status.ToString() : "null") + " cause='" + run.Session.FinaleCause + "'");
                    Money(x, "finale outcome commit", pre, post);
                }
                else if (res != null)
                {
                    L(x, "RESOLUTION index=" + res.MinigameIndex + " success=" + res.Success + " payout=" + res.Payout + " base=" + res.BasePayout + " contractBonus=" + res.ContractBonus +
                         " contract=" + res.ContractOutcome + " deduction=" + res.Deduction + " toCarried=" + res.CashToCarried + " penalty=" + res.PenaltyKind + " cashTaken=" + res.CashTaken +
                         " pending=" + res.Pending + " raceBonusResolution=" + run.IsRaceBonusResolution(res));
                    bool victory = run.Session.Outcome == RunOutcome.NormalPathVictory;
                    Money(x, victory ? "payout + victory bank" : "payout", pre, post);
                    if (res.Success && !res.Pending)
                    {
                        x.deductions += res.Deduction;
                        Check(x, res.Payout == res.Deduction + res.CashToCarried, "payout = deduction + cash to carried", "");
                        Check(x, pre.debt - post.debt == res.Deduction, "debt reduced by exactly the automatic deduction", "dDebt=" + (post.debt - pre.debt) + " deduction=" + res.Deduction);
                        if (victory)
                        {
                            long banked = pre.carried + res.CashToCarried;
                            Check(x, post.wallet - pre.wallet == banked, "victory bank: wallet increased by the carried cash exactly once", "dWallet=" + (post.wallet - pre.wallet) + " expected=" + banked + " stats.CashBanked=" + run.Session.Stats.CashBanked);
                            Check(x, post.carried == 0, "carried cash is 0 after the bank", "carried=" + post.carried);
                        }
                        else Check(x, post.carried - pre.carried == res.CashToCarried, "carried cash increased by the payout's cash to carried", "dCarried=" + (post.carried - pre.carried));
                    }
                    else if (!res.Success)
                        Check(x, pre.carried - post.carried == res.CashTaken, "failure penalty took exactly CashTaken from carried cash", "dCarried=" + (post.carried - pre.carried) + " cashTaken=" + res.CashTaken);
                }
                yield return Until(x, () => run.State != RunState.Resolve, 20f);
                if (!Check(x, x.ok, "Resolve finished", "state=" + run.State)) { x.stageAborted = true; yield break; }
            }
            r.endState = run.State;
            L(x, "STAGE end -> " + run.State + " ledger " + Snap(x));
        }

        /// <summary>Completes the current objective by scripted placement (teleport into zones / onto items), API fallback for items.</summary>
        static IEnumerator DriveObjective(Ctx x, float limitReal)
        {
            var run = x.run;
            var world = run.objectiveWorld;
            float end = Time.realtimeSinceStartup + limitReal;
            var tried = new HashSet<string>();
            var apiDone = new HashSet<string>();
            var markers = new List<ObjectiveWorld.MarkerView>();
            string lastZone = null;
            while (run.State == RunState.Wave && run.Objective != null && run.Objective.Status == ObjectiveStatus.Running && Time.realtimeSinceStartup < end)
            {
                var leaf = FindLeaf(world != null ? world.Spec : null, run.Objective.Progress);
                if (leaf == null || world == null) { yield return null; continue; } // Survival: just stay alive
                world.GetMarkers(markers);
                Vector3 me = run.player.transform.position;
                if (leaf.type == ObjectiveType.Collection)
                {
                    int best = -1; float bd = float.MaxValue;
                    for (int i = 0; i < markers.Count; i++)
                    {
                        var m = markers[i];
                        if (m.isZone || m.taken || tried.Contains(m.id) || leaf.itemIds.Count > 0 && !leaf.itemIds.Contains(m.id)) continue;
                        float dd = (m.position - new Vector2(me.x, me.z)).sqrMagnitude;
                        if (dd < bd) { bd = dd; best = i; }
                    }
                    if (best >= 0)
                    {
                        var m = markers[best];
                        TeleportXZ(x, m.position, "collection item " + m.id);
                        yield return WaitReal(0.35f);
                        world.GetMarkers(markers);
                        bool taken = markers.Any(k => k.id == m.id && k.taken);
                        if (!taken) { tried.Add(m.id); L(x, "item " + m.id + " was not collected by contact"); }
                        continue;
                    }
                    // Contact did not work for the remaining items: the RSM collect path the world calls (RSM.TryCollectItem).
                    string id = markers.Where(k => !k.isZone && !k.taken && !apiDone.Contains(k.id) && (leaf.itemIds.Count == 0 || leaf.itemIds.Contains(k.id))).Select(k => k.id).FirstOrDefault();
                    if (id == null) id = leaf.itemIds.FirstOrDefault(i => !apiDone.Contains(i));
                    if (id != null && world.TryCollect != null)
                    {
                        apiDone.Add(id);
                        bool ok = world.TryCollect(id);
                        Note(x, "SCRIPTED", "ObjectiveWorld.TryCollect('" + id + "') -> RunStateMachine.TryCollectItem = " + ok);
                    }
                    yield return WaitReal(0.25f);
                }
                else if (leaf.type == ObjectiveType.AreaControl)
                {
                    int zi = -1;
                    for (int i = 0; i < markers.Count; i++)
                        if (markers[i].isZone && (leaf.zoneIds.Count == 0 || leaf.zoneIds.Contains(markers[i].id))) { zi = i; break; }
                    if (zi < 0) { L(x, "no zone marker was built for the AreaControl objective"); yield return WaitReal(0.5f); continue; }
                    var z = markers[zi];
                    if ((z.position - new Vector2(me.x, me.z)).magnitude > z.radius * 0.6f)
                    {
                        if (lastZone != z.id) lastZone = z.id;
                        TeleportXZ(x, z.position, "control zone " + z.id + " (radius " + z.radius.ToString("F1", Inv) + ")");
                    }
                    yield return WaitReal(0.25f);
                }
                else yield return null;
            }
            if (run.State == RunState.Wave && run.Objective != null)
                L(x, "objective driver stopped: status=" + run.Objective.Status + " progress=" + run.Objective.Progress01.ToString("F2", Inv));
        }

        static ObjectiveSpec FindLeaf(ObjectiveSpec s, ObjectiveProgress p)
        {
            if (s == null || p == null || p.Status != ObjectiveStatus.Running) return null;
            if (s.type == ObjectiveType.Combination)
            {
                int n = Math.Min(s.children.Count, p.Children.Count);
                for (int i = 0; i < n; i++)
                {
                    var l = FindLeaf(s.children[i], p.Children[i]);
                    if (l != null) return l;
                }
                return null;
            }
            return s.type == ObjectiveType.Collection || s.type == ObjectiveType.AreaControl ? s : null;
        }

        static float GroundY(Ctx x, Vector3 at, float fallback)
        {
            var root = x.run.player.transform.root;
            var hits = Physics.RaycastAll(new Vector3(at.x, at.y + 40f, at.z), Vector3.down, 120f, ~0, QueryTriggerInteraction.Ignore);
            float bestD = float.MaxValue, y = fallback;
            bool found = false;
            foreach (var h in hits)
            {
                if (h.collider == null || h.collider.transform.root == root || h.collider.GetComponentInParent<CourseCarryable>() != null) continue;
                if (h.distance < bestD) { bestD = h.distance; y = h.point.y; found = true; }
            }
            return found ? y + 0.05f : fallback;
        }

        static void TeleportXZ(Ctx x, Vector2 xz, string what)
        {
            Vector3 me = x.run.player.transform.position;
            var target = new Vector3(xz.x, me.y, xz.y);
            target.y = GroundY(x, target, me.y);
            Teleport(x, target, what);
        }

        static void Teleport(Ctx x, Vector3 pos, string what)
        {
            x.teleports++;
            var actor = x.course != null ? x.course.actor : null;
            if (actor != null && actor.IsDown) actor.Respawn(pos, x.run.player.Yaw);
            else x.run.player.Teleport(pos, x.run.player.Yaw);
            Note(x, "SCRIPTED", "teleport to " + what + " at " + P(pos));
        }

        // ---- Race (stage 5) ----------------------------------------------------------------------------

        static IEnumerator RaceLive(Ctx x, StageOpts o, StageReport r)
        {
            var run = x.run; var c = x.course; var d = x.driver;
            if (!Check(x, c != null && d != null, "race CourseRun and RaceStageDriver present", "")) yield break;
            yield return null; yield return null;
            int resultsBefore = c.ResultsPosted;
            Check(x, c.Armed, "CourseRun Armed at race Live", "armed=" + c.Armed + " arms=" + d.Arms + " state=" + c.State);
            if (d.courseSpawn != null)
                Check(x, Vector3.Distance(run.player.transform.position, d.courseSpawn.position) < 1.5f, "driver placed the player at the course spawn",
                    "distance=" + Vector3.Distance(run.player.transform.position, d.courseSpawn.position).ToString("F2", Inv));

            if (o.raceSphere) yield return PickUpSphere(x);
            r.sphereCarried = x.sphere != null && x.sphere.IsCarried;

            yield return EnterStartZoneAndRace(x);
            if (!x.ok) yield break;

            // Finish
            int mapped0 = d.ResultsMapped;
            var fz = c.finishZone;
            if (!Check(x, fz != null, "finish zone present", "")) yield break;
            Teleport(x, fz.transform.position + Vector3.up * 0.05f, "finish zone");
            yield return Until(x, () => run.State != RunState.Wave || c.ResultsPosted > resultsBefore, 3f);
            if (c.ResultsPosted == resultsBefore)
            {
                Note(x, "SCRIPTED", "finish trigger not reached by teleport; CourseRun.NotifyFinish(actor) (the finish zone's call)");
                c.NotifyFinish(c.actor);
                yield return Until(x, () => c.ResultsPosted > resultsBefore, 2f);
            }
            yield return Until(x, () => run.State != RunState.Wave, 3f);
            r.bonusEarned = c.HasResult && c.LastResult.bonusEarned;
            Check(x, c.ResultsPosted == resultsBefore + 1, "exactly one course result posted", "posted " + resultsBefore + " -> " + c.ResultsPosted);
            Check(x, d.ResultsMapped == mapped0 + 1, "driver mapped the result to the run once", "mapped " + mapped0 + " -> " + d.ResultsMapped + " ignored=" + d.ResultsIgnored);
            L(x, "RACE result completed=" + c.LastResult.completed + " bonusEarned=" + c.LastResult.bonusEarned + " sphereCarried=" + r.sphereCarried + " elapsed=" + c.LastResult.timeElapsed.ToString("F2", Inv));
        }

        static IEnumerator PickUpSphere(Ctx x)
        {
            var sp = x.sphere; var carrier = x.carrier;
            if (sp == null || carrier == null) { L(x, "sphere/carrier not found: race bonus not attempted"); yield break; }
            var offs = new[] { new Vector3(1.2f, 0, 0), new Vector3(-1.2f, 0, 0), new Vector3(0, 0, 1.2f), new Vector3(0, 0, -1.2f) };
            foreach (var off in offs)
            {
                var target = sp.Position + off;
                target.y = GroundY(x, target, sp.Position.y - 0.45f);
                Teleport(x, target, "beside the sphere");
                yield return WaitReal(0.3f);
                bool ok = carrier.Interact();
                yield return null;
                if (ok && sp.IsCarried)
                {
                    Note(x, "SCRIPTED", "CourseCarrier.Interact() (the interact key's handler) picked up the sphere; prompt was '" + carrier.InteractPrompt + "'");
                    break;
                }
            }
            L(x, "sphere carried=" + sp.IsCarried + " bonusState=" + x.course.Bonus.State + (sp.IsCarried ? "" : " (pickup not feasible by script; race continues without the bonus)"));
        }

        /// <summary>Into the start zone; asserts RSM stays Live and the stage evaluator Running through dwell + countdown. x.ok = race Running.</summary>
        static IEnumerator EnterStartZoneAndRace(Ctx x)
        {
            x.ok = false;
            var run = x.run; var c = x.course;
            var sz = c.startZone;
            if (!Check(x, sz != null, "start zone present", "")) yield break;
            Teleport(x, sz.transform.position + Vector3.up * 0.05f, "start zone");
            float t0 = Now(x), tCountdown = -1f;
            int rsmNotLive = 0, extNotRunning = 0, reTeleports = 0;
            var ext = run.ExternalObjective;
            float end = Time.realtimeSinceStartup + 20f;
            while (c.State != CourseState.Running && Time.realtimeSinceStartup < end && run.State == RunState.Wave)
            {
                if (run.State != RunState.Wave) rsmNotLive++;
                if (ext == null || ext.Status != ObjectiveStatus.Running) extNotRunning++;
                if (c.State == CourseState.Countdown && tCountdown < 0f) tCountdown = Now(x);
                if ((c.State == CourseState.Waiting || c.State == CourseState.Dwell) && c.actor != null && !sz.Contains(c.actor.Position) && reTeleports < 3)
                {
                    reTeleports++;
                    Teleport(x, sz.transform.position + Vector3.up * 0.05f, "start zone (again: not inside)");
                }
                yield return null;
            }
            float tRun = Now(x);
            L(x, "RACE dwell " + ((tCountdown > 0 ? tCountdown : tRun) - t0).ToString("F2", Inv) + " s, countdown " + (tCountdown > 0 ? (tRun - tCountdown).ToString("F2", Inv) : "?") + " s (real)");
            Check(x, run.State == RunState.Wave && rsmNotLive == 0, "RSM stayed Live through dwell and countdown", "state=" + run.State + " notLiveFrames=" + rsmNotLive);
            Check(x, extNotRunning == 0, "stage evaluator stayed Running (no resolve) through dwell and countdown", "badFrames=" + extNotRunning);
            if (!Check(x, c.State == CourseState.Running, "race Running after dwell + countdown", "course=" + c.State)) yield break;
            float clk0 = c.ClockRemaining;
            yield return WaitReal(1f);
            Check(x, c.ClockRemaining < clk0, "race clock runs", clk0.ToString("F2", Inv) + " -> " + c.ClockRemaining.ToString("F2", Inv));
            x.ok = true;
        }

        // ---- Intermission -------------------------------------------------------------------------------

        static IEnumerator IntermissionFull(Ctx x)
        {
            var run = x.run; var s = run.Session;
            yield return Until(x, () => run.State == RunState.Intermission && run.ModalInputArmed, 20f);
            if (!Check(x, x.ok, "Intermission open and armed", "state=" + run.State)) { x.stageAborted = true; yield break; }
            L(x, "INTERMISSION after stage " + (s.Index + 1) + ": multiPurchase=" + s.MultiPurchase + " carried=" + s.CarriedCash + " heal=" + s.HealPrice);
            // E7 review: the multi-purchase assertions below (buy, buy again, second buy, repay after a buy) only mean something
            // with the scene's TEMP opt-in on; fail loudly instead of silently testing the one-choice rule.
            Check(x, s.MultiPurchase, "intermission multi-purchase (TEMP opt-in) is on for this run", "multiPurchase=" + s.MultiPurchase);
            for (int i = 0; i < run.Offers.Count; i++)
            {
                var card = run.Offers[i];
                L(x, "  offer[" + i + "] " + card.id + " '" + card.displayName + "' price=" + card.price + " affordable=" + (s.CarriedCash >= card.price) + " canBuy=" + s.CanBuy(card.id, card.price));
            }
            if (run.Offers.Count > 0)
            {
                var card0 = run.Offers[0];
                var a = Snap(x);
                Note(x, "SCRIPTED", "RunStateMachine.BuyOffer(0) (the BUY 1 key/button handler)");
                var r1 = run.BuyOffer(0);
                var b = Snap(x);
                Money(x, "BuyOffer(0) " + card0.id + " -> " + (r1 != null ? r1.Status + "/" + r1.Reason : "null"), a, b);
                if (Check(x, r1 != null, "BuyOffer(0) reached the session", ""))
                {
                    if (r1.IsApplied) Check(x, a.carried - b.carried == card0.price && a.wallet == b.wallet && a.debt == b.debt, "applied buy charged the card price once from carried cash only", Delta(a, b));
                    else Check(x, a.carried == b.carried && a.wallet == b.wallet && a.debt == b.debt, "refused buy charged nothing", Delta(a, b));
                }
                Note(x, "SCRIPTED", "RunStateMachine.BuyOffer(0) again (repeat press)");
                var r2 = run.BuyOffer(0);
                var c2 = Snap(x);
                Money(x, "repeat BuyOffer(0) -> " + (r2 != null ? r2.Status + "/" + r2.Reason : "null"), b, c2);
                Check(x, (r2 == null || !r2.IsApplied) && c2.carried == b.carried && c2.wallet == b.wallet && c2.debt == b.debt, "a repeated BuyOffer(0) never charges twice", Delta(b, c2));
                if (run.Offers.Count > 1)
                {
                    var card1 = run.Offers[1];
                    if (s.CanBuy(card1.id, card1.price) && s.CarriedCash >= card1.price)
                    {
                        var e0 = Snap(x);
                        Note(x, "SCRIPTED", "RunStateMachine.BuyOffer(1) (the BUY 2 key/button handler)");
                        var r3 = run.BuyOffer(1);
                        var e1 = Snap(x);
                        Money(x, "BuyOffer(1) " + card1.id + " -> " + (r3 != null ? r3.Status + "/" + r3.Reason : "null"), e0, e1);
                        if (r3 != null && r3.IsApplied) Check(x, e0.carried - e1.carried == card1.price && e0.wallet == e1.wallet && e0.debt == e1.debt, "second distinct buy charged its price once", Delta(e0, e1));
                        else Check(x, e0.carried == e1.carried && e0.debt == e1.debt, "refused second buy charged nothing", Delta(e0, e1));
                    }
                    else L(x, "BuyOffer(1) skipped: not affordable or not buyable (carried=" + s.CarriedCash + " price=" + card1.price + ")");
                }
            }
            var f0 = Snap(x);
            long half = f0.carried / 2;
            Note(x, "SCRIPTED", "RunStateMachine.Repay(RepayHalf) (the REPAY HALF key/button handler)");
            var rr = run.Repay(IntermissionAction.RepayHalf);
            var f1 = Snap(x);
            Money(x, "Repay(half of " + f0.carried + ") -> " + (rr != null ? rr.Status + "/" + rr.Reason : "null"), f0, f1);
            if (rr != null && rr.IsApplied)
            {
                x.repaid += f0.debt - f1.debt;
                long moved = Math.Min(half, f0.debt); // repay is capped by the debt (E7 review: carried and debt both move by the capped amount)
                Check(x, f0.carried - f1.carried == moved && f0.debt - f1.debt == moved && f0.wallet == f1.wallet, "repay moved half the carried cash (capped by debt) to debt once", "half=" + half + " " + Delta(f0, f1));
            }
            else Check(x, half == 0 && f0.carried == f1.carried && f0.debt == f1.debt, "repay refused only when there is nothing to repay, and charged nothing", "half=" + half + " " + Delta(f0, f1));
            yield return null;
            Note(x, "SCRIPTED", "RunStateMachine.ContinueRun() (the CONTINUE key/button handler)");
            bool cont = run.ContinueRun();
            yield return null;
            Check(x, cont && run.State == RunState.Intro, "Continue left the intermission for the next Intro", "ok=" + cont + " state=" + run.State);
            if (run.State != RunState.Intro) x.stageAborted = true;
        }

        static IEnumerator IntermissionQuick(Ctx x)
        {
            var run = x.run;
            yield return Until(x, () => run.State == RunState.Intermission && run.ModalInputArmed, 20f);
            if (!Check(x, x.ok, "Intermission open and armed", "state=" + run.State)) { x.stageAborted = true; yield break; }
            Note(x, "SCRIPTED", "RunStateMachine.ContinueRun() (transit: no purchase)");
            bool ok = run.ContinueRun();
            if (!ok) { Note(x, "SCRIPTED", "RunStateMachine.SaveCash() then ContinueRun()"); run.SaveCash(); ok = run.ContinueRun(); }
            yield return null;
            if (!Check(x, ok && run.State == RunState.Intro, "transit intermission continued", "state=" + run.State)) x.stageAborted = true;
        }

        /// <summary>Plays stages from the current Intro up to (not including) <paramref name="stopBeforeIndex"/>, transit style.</summary>
        static IEnumerator Transit(Ctx x, int stopBeforeIndex)
        {
            var run = x.run;
            while (!x.stageAborted && run.State == RunState.Intro && !run.InFinale && run.MinigameIndex < stopBeforeIndex)
            {
                yield return PlayStage(x, new StageOpts { decide = Decide.Decline, timescale = true, invuln = true, raceSphere = false, liveLimitReal = 60f });
                if (x.stageAborted) yield break;
                if (run.State == RunState.Intermission) yield return IntermissionQuick(x);
                else break;
            }
        }

        static IEnumerator RetryToFrontEnd(Ctx x)
        {
            var run = x.run;
            yield return Until(x, () => run.ResultDismissable, 20f);
            Note(x, "SCRIPTED", "RunStateMachine.Retry() (the result screen's CONTINUE / R handler)");
            run.Retry();
            yield return Frames(3);
            Check(x, run.State == RunState.Ready, "Retry returned the run to Ready", "state=" + run.State);
            Check(x, x.meta != null && (x.meta.IsShopOpen || x.meta.IsTitleOpen), "front end (Shop/Title) shown after the run", "shop=" + (x.meta != null && x.meta.IsShopOpen) + " title=" + (x.meta != null && x.meta.IsTitleOpen));
        }

        static bool Visible(VisualElement e) =>
            e != null && e.resolvedStyle.display == DisplayStyle.Flex && e.resolvedStyle.visibility == Visibility.Visible && e.resolvedStyle.opacity > 0.01f;

        static IEnumerator HudOrphanChecks(Ctx x, string when)
        {
            yield return Frames(3);
            var run = x.run;
            var doc = x.loopHud != null ? x.loopHud.GetComponent<UIDocument>() : null;
            if (doc != null && doc.rootVisualElement != null)
            {
                var root = doc.rootVisualElement;
                string all = string.Join(" ", new[] { "intro-panel", "resolve-panel", "intermission-overlay", "objective-panel", "contract-tracker", "money-panel" }
                    .Select(nm => nm + "=" + (root.Q(nm) == null ? "absent" : Visible(root.Q(nm)) ? "shown" : "hidden")));
                L(x, "HUD " + when + ": " + all);
                foreach (var n in new[] { "intro-panel", "resolve-panel", "intermission-overlay", "contract-tracker" })
                    if (root.Q(n) != null) Check(x, !Visible(root.Q(n)), "no orphaned '" + n + "' " + when, "");
            }
            else L(x, "HUD document not found on LoopHudView: panel checks skipped");
            if (x.contracts != null) Check(x, x.contracts.Phase == ContractPhase.None && x.contracts.TrackerState == ContractTrackerState.Hidden, "Contract tracker cleared " + when, "phase=" + x.contracts.Phase + " tracker=" + x.contracts.TrackerState);
            if (x.cues != null) Check(x, x.cues.Board.IsEmpty, "no live cannon cue chips " + when, "liveShots=" + x.cues.Board.LiveShots);
            if (run.registry != null) Check(x, run.registry.CountLive() == 0, "no live hazards/warnings " + when, "live=" + run.registry.CountLive());
            if (run.objectiveWorld != null) Check(x, run.objectiveWorld.ItemCount == 0 && run.objectiveWorld.ZoneCount == 0, "objective world cleared " + when, "items=" + run.objectiveWorld.ItemCount + " zones=" + run.objectiveWorld.ZoneCount);
            if (x.course != null) Check(x, !x.course.Armed, "course dormant " + when, "armed=" + x.course.Armed);
            if (x.courseHud != null)
            {
                x.courseHud.Refresh();
                Check(x, !x.courseHud.TimerVisible && !x.courseHud.ResultVisible, "no course HUD layer " + when, "timer=" + x.courseHud.TimerVisible + " result=" + x.courseHud.ResultVisible + " title='" + x.courseHud.ResultTitle + "'");
            }
        }

        // =============================================================================================
        // Probes
        // =============================================================================================

        static IEnumerator Smoke(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            var run = x.run; var host = x.contracts;
            x.stage = new StageReport();
            yield return Frames(2);
            if (!Check(x, host != null && host.Phase == ContractPhase.Offered, "first Intro shows a Contract offer", "phase=" + (host != null ? host.Phase.ToString() : "no host"))) yield break;
            yield return Until(x, () => x.narrative == null || !x.narrative.IsOpen, 20f);
            yield return null; yield return null;
            float intro0 = run.IntroRemaining;
            yield return WaitReal(3f);
            Check(x, host.Phase == ContractPhase.Offered && run.State == RunState.Intro, "offer still waiting after 3 s", "phase=" + host.Phase + " state=" + run.State);
            Check(x, run.IntroRemaining >= intro0 - 0.0001f, "Intro countdown held while the offer waits", intro0.ToString("F3", Inv) + " -> " + run.IntroRemaining.ToString("F3", Inv));
            Check(x, !run.player.InputEnabled, "player input disabled while the offer waits", "");
            yield return DecideOffer(x, false);
            yield return Until(x, () => run.State == RunState.Wave, 15f);
            Check(x, x.ok, "Live began after the decline", "state=" + run.State);
            x.completed = true;
        }

        static IEnumerator Route(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            var profileStart = Snap(x);
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            int n = run.MinigameCount;
            Check(x, n == 5, "route has 5 minigames", "count=" + n);
            // E7 review: wiring the route depends on must be asserted, not just logged (a missing router or host used to skip
            // the spawn / offer checks silently and still allow PASS).
            Check(x, x.router != null, "StageSpawnRouter present", "");
            Check(x, x.contracts != null && x.contracts.waitForDecision, "MinigameContractHost present with waitForDecision on", "host=" + (x.contracts != null));
            for (int i = 0; i < n; i++)
            {
                // Order rotation by stage index 0-3 (TEMP): CC-01, CC-02, CC-04, CC-05; index 4 (race) no offer.
                // CC-01/02/04 have no excluded objective types, so their offers are required; CC-05 may be suppressed by its
                // time-scale eligibility, so a missing CC-05 offer is logged as NOT COVERED instead of failed.
                string want = i < RouteContractRotation.Length ? RouteContractRotation[i] : null;
                var o = new StageOpts
                {
                    decide = i == 0 || i == 2 ? Decide.Confirm : Decide.Decline, holdCheck = true, raceSphere = true, liveLimitReal = 75f,
                    expectContractId = want, expectOffer = i <= 2, requireSpawn = true,
                };
                yield return PlayStage(x, o);
                if (x.stageAborted) yield break;
                var r = x.stage;
                // E7 review: route is the happy path; a failed or unresolved stage used to be logged only and the route could still PASS.
                if (Check(x, r.res != null, "stage " + (i + 1) + " passed through Resolve with a resolution", "endState=" + r.endState))
                    Check(x, r.res.Success, "stage " + (i + 1) + " '" + r.name + "' objective succeeded", "success=" + r.res.Success + " penalty=" + r.res.PenaltyKind);
                if (r.res != null && r.external)
                {
                    var lvl = r.level;
                    // E7 review: the R2 sphere bonus is part of the route's claimed coverage; record explicitly when it was not exercised.
                    if (!r.bonusEarned) L(x, "NOT COVERED: race sphere bonus not earned (sphereCarried=" + r.sphereCarried + "); only the no-bonus payout was verified");
                    // Integrator correction (INTEG-003, 17:28): by the locked design (ADR/02a, HCD R2) the race sphere bonus is folded
                    // into the single payout AS ContractOutcome.Earned x ruleset multiplier. So "no Contract offer" means: nothing was
                    // offered, and the outcome is NotOffered, or Earned only when the sphere bonus was earned (race bonus resolution).
                    Check(x, !r.offered && (r.res.ContractOutcome == ContractOutcome.NotOffered || (r.bonusEarned && r.res.ContractOutcome == ContractOutcome.Earned)),
                        "race stage has no Contract offer (stage index 4); any Earned outcome is the folded sphere bonus", "offered=" + r.offered + " outcome=" + r.res.ContractOutcome + " bonusEarned=" + r.bonusEarned);
                    if (r.bonusEarned)
                    {
                        decimal mult = x.course.ruleset != null ? x.course.ruleset.BonusMultiplierDecimal : RaceStageDriver.FallbackBonusMultiplier;
                        long expect = (long)Math.Floor(r.res.BasePayout * mult);
                        Check(x, r.res.Payout == expect && run.IsRaceBonusResolution(r.res), "race bonus paid once as base x multiplier inside the single payout", "payout=" + r.res.Payout + " expected=" + expect + " base=" + r.res.BasePayout);
                    }
                    else Check(x, r.res.Payout == r.res.BasePayout, "race without the bonus pays the base only", "payout=" + r.res.Payout + " base=" + r.res.BasePayout);
                    Check(x, lvl != null && r.res.BasePayout == lvl.ToMinigameTerms().Payout, "race base payout is the level's payout", "base=" + r.res.BasePayout + " level=" + (lvl != null ? lvl.ToMinigameTerms().Payout.ToString(Inv) : "null"));
                }
                if (run.State == RunState.Intermission) { yield return IntermissionFull(x); if (x.stageAborted) yield break; }
                else if (run.State == RunState.Victory) break;
                else { Check(x, false, "expected Intermission or Victory after stage " + (i + 1), "state=" + run.State); yield break; }
            }
            if (!Check(x, run.State == RunState.Victory, "run reached the Run Result (Victory)", "state=" + run.State)) yield break;
            var v0 = Snap(x);
            Check(x, run.Session.Outcome == RunOutcome.NormalPathVictory, "session outcome NormalPathVictory", "");
            Check(x, !run.FinaleOffered && v0.debt > 0, "finale NOT offered for a fresh profile with debt > 0", "finaleOffered=" + run.FinaleOffered + " debt=" + v0.debt + " finalUnlocked=" + run.Profile.FinalUnlocked);
            yield return WaitReal(2f);
            var v1 = Snap(x);
            Check(x, v0.wallet == v1.wallet && v0.debt == v1.debt && v0.tx == v1.tx, "no further money movement after the bank (exactly once)", Delta(v0, v1));
            Check(x, v1.debt == profileStart.debt - x.deductions - x.repaid, "debt reduced only by deductions and repayments", "start=" + profileStart.debt + " deductions=" + x.deductions + " repaid=" + x.repaid + " end=" + v1.debt);
            var st = run.Session.Stats;
            L(x, "RUN STATS payoutsGross=" + st.PayoutsGross + " deductions=" + st.AutomaticDeductions + " repaid=" + st.Repaid + " cards=" + st.CardsBought + " cardSpend=" + st.CardSpend + " banked=" + st.CashBanked + " forfeited=" + st.CashForfeited);
            Check(x, st.CashBanked == v1.wallet - profileStart.wallet, "wallet grew by the banked cash only", "banked=" + st.CashBanked + " dWallet=" + (v1.wallet - profileStart.wallet));

            // Route-wide assertions
            string seq = string.Join(",", x.introIndices);
            Check(x, seq == "0,1,2,3,4", "RSM path index sequence 0..4", "intros=" + seq);
            Check(x, x.armedOutsideRace == 0, "CourseRun dormant (not Armed) outside the race Live", "frames armed outside race=" + x.armedOutsideRace);
            Check(x, x.unarmedDuringRace == 0, "CourseRun Armed throughout the race Live", "frames unarmed=" + x.unarmedDuringRace);
            if (x.course != null) Check(x, x.course.ResultsPosted == 1, "no second CourseRun result", "resultsPosted=" + x.course.ResultsPosted);
            if (x.driver != null) Check(x, x.driver.ResultsMapped == 1 && x.driver.ResultsIgnored == 0, "driver mapped exactly one result, ignored none", "mapped=" + x.driver.ResultsMapped + " ignored=" + x.driver.ResultsIgnored);

            yield return RetryToFrontEnd(x);
            var end = Snap(x);
            try
            {
                File.WriteAllText(RouteSidecarPath, "debt=" + end.debt + "\nwallet=" + end.wallet + "\ntx=" + end.tx + "\nwritten=" + DateTime.Now.ToString("s", Inv) + "\nprobe=" + x.file + "\n");
                L(x, "route sidecar for the reload probe: " + RouteSidecarPath);
            }
            catch (Exception e) { L(x, "sidecar write failed: " + e.Message); }

            float live = x.stages.Sum(s => s.tLiveEnd - s.tLive);
            L(x, "TIMES per stage (real s): " + string.Join("  ", x.stages.Select(s => (s.finale ? "F" : (s.index + 1).ToString(Inv)) + ":intro=" + (s.tLive - s.tIntro).ToString("F1", Inv) + "/live=" + (s.tLiveEnd - s.tLive).ToString("F1", Inv))));
            L(x, "TIMES total active Live=" + live.ToString("F1", Inv) + " s; see DWELL for Intro / offer-hold / Resolve / Intermission(shop) / Title / beats");
            x.completed = true;
        }

        static IEnumerator Finale(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            Note(x, "FIXTURE", "eligible profile: debt=" + run.Profile.Debt + " finalUnlocked=" + run.Profile.FinalUnlocked);
            if (!Check(x, run.Profile.Debt == 0 && run.Profile.FinalUnlocked, "fixture profile loaded (debt 0, final unlocked)", "")) yield break;
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            yield return Transit(x, int.MaxValue);
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Victory, "normal path completed (Run Result)", "state=" + run.State)) yield break;
            var bank = Snap(x);
            Check(x, run.FinaleOffered, "finale offered to the eligible profile", "finaleStage=" + run.Session.Finale);
            yield return Until(x, () => run.ResultDismissable, 20f);
            Note(x, "SCRIPTED", "RunStateMachine.EnterFinale() (the ENTER NOW button handler)");
            bool entered = run.EnterFinale();
            if (!Check(x, entered && run.InFinale, "finale entered", "ok=" + entered + " state=" + run.State)) yield break;
            bool invuln = x.spec.Has("invuln");
            yield return PlayStage(x, new StageOpts { decide = Decide.None, timescale = true, invuln = invuln, liveLimitReal = 60f, expectDefeat = true });
            if (x.stageAborted) yield break;
            Check(x, x.contracts == null || !x.stage.offered, "no Contract offer in the finale", "");
            var after = Snap(x);
            Money(x, "after finale (recorded, not asserted)", bank, after);
            if (run.State == RunState.Ending)
            {
                L(x, "FINALE WON -> Ending (survived " + (x.stage.tLiveEnd - x.stage.tLive).ToString("F1", Inv) + " s real at timeScale 4" + (invuln ? ", INVULN-FIXTURE" : "") + ")");
                Check(x, run.Profile.FinaleWon, "finaleWon set in the live profile", "");
                float end = Time.realtimeSinceStartup + 60f;
                int pages = 0;
                while (run.State == RunState.Ending && Time.realtimeSinceStartup < end)
                {
                    if (x.ending != null && x.ending.IsOpen && x.ending.IsArmed && x.ending.Advance()) pages++;
                    yield return null;
                }
                Note(x, "SCRIPTED", "EndingView.Advance() x" + pages + " (the confirm handler)");
                yield return Frames(3);
                Check(x, run.State == RunState.Ready && x.meta.IsTitleOpen, "ending completed back to the Title", "state=" + run.State + " title=" + x.meta.IsTitleOpen);
                Check(x, run.CompleteEndingCount == 1, "ending completed exactly once", "count=" + run.CompleteEndingCount);
                var svc = new ProfileService(new FileProfileStore(ProfileHost.PathForSlot(x.spec.slot)));
                var lr = svc.Load();
                Check(x, svc.FinaleWon && svc.FinalUnlocked, "finaleWon persisted on disk", "load=" + lr.Outcome + " finaleWon=" + svc.FinaleWon + " debt=" + svc.Debt + " wallet=" + svc.Wallet);
                Check(x, svc.Wallet == after.wallet, "disk wallet equals the session wallet", "disk=" + svc.Wallet + " live=" + after.wallet);
                x.completed = true;
            }
            else
            {
                L(x, "OUTCOME finale NOT won: state=" + run.State + " finale=" + run.Session.Finale + " cause='" + run.Session.FinaleCause + "' (Ending/finaleWon not verifiable; rerun 'finale+invuln' for the win path)");
                var svc = new ProfileService(new FileProfileStore(ProfileHost.PathForSlot(x.spec.slot)));
                svc.Load();
                L(x, "disk after failed finale: finaleWon=" + svc.FinaleWon + " finalUnlocked=" + svc.FinalUnlocked + " wallet=" + svc.Wallet);
                Check(x, false, "finale won and Ending reached", "state=" + run.State);
            }
        }

        static IEnumerator Defeat(Ctx x, bool stagePart, bool racePart)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            if (stagePart)
            {
                L(x, "---- (a) lethal damage in a normal stage ----");
                yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
                int killAt = x.spec.Has("stage1") ? 0 : 1;
                if (killAt > 0) L(x, "kill in stage 2 so the forfeit has carried cash > 0 (use +stage1 for stage 1)");
                yield return Transit(x, killAt);
                if (x.stageAborted) yield break;
                yield return PlayStage(x, new StageOpts { decide = Decide.Decline, expectDefeat = true, live = LethalInLive });
                if (!Check(x, run.State == RunState.Defeat, "run ended in Defeat", "state=" + run.State)) yield break;
                yield return RetryToFrontEnd(x);
                yield return HudOrphanChecks(x, "after Defeat -> Retry");
            }
            if (racePart)
            {
                L(x, "---- (b) race: fall to checkpoint (clock continues), then lethal course damage ----");
                yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
                yield return Transit(x, 4);
                if (x.stageAborted) yield break;
                if (!Check(x, run.State == RunState.Intro && run.MinigameIndex == 4, "reached the race Intro", "state=" + run.State + " index=" + run.MinigameIndex)) yield break;
                yield return PlayStage(x, new StageOpts { decide = Decide.None, expectDefeat = true, live = RaceFallThenLethal });
                if (!Check(x, run.State == RunState.Defeat, "race lethal damage ended the run (R1)", "state=" + run.State)) yield break;
                yield return RetryToFrontEnd(x);
                yield return HudOrphanChecks(x, "after race Defeat -> Retry");
            }
            x.completed = true;
        }

        static IEnumerator LethalInLive(Ctx x)
        {
            var run = x.run;
            yield return WaitReal(0.5f);
            var pre = Snap(x);
            run.health.Invulnerable = false;
            Note(x, "SCRIPTED", "PlayerHealth.ApplyPenaltyDamage(" + (run.health.Current + 50) + ", canKill) - lethal damage");
            var hr = run.health.ApplyPenaltyDamage(run.health.Current + 50, "PROBE lethal damage (SCRIPTED)",
                new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
            L(x, "hit outcome=" + hr.outcome + " healthAfter=" + hr.healthAfter);
            yield return Until(x, () => run.State == RunState.Defeat, 3f);
            var post = Snap(x);
            Money(x, "death forfeit", pre, post);
            // E7 review: with 0 carried cash the forfeit check below is 0 == 0 and proves nothing (the default kills in stage 2 for this).
            if (!x.spec.Has("stage1"))
                Check(x, pre.carried > 0, "carried cash > 0 before the lethal hit (forfeit check is meaningful)", "carried=" + pre.carried);
            Check(x, run.State == RunState.Defeat && run.Session.Outcome == RunOutcome.Death, "zero Health -> RSM Defeat (run death)", "state=" + run.State + " outcome=" + run.Session.Outcome);
            Check(x, post.carried == 0 && run.Session.Stats.CashForfeited == pre.carried, "carried cash forfeited", "carriedBefore=" + pre.carried + " forfeited=" + run.Session.Stats.CashForfeited);
            Check(x, post.wallet == pre.wallet && post.debt == pre.debt, "death moved no wallet/debt", Delta(pre, post));
        }

        static IEnumerator RaceFallThenLethal(Ctx x)
        {
            var run = x.run; var c = x.course; var d = x.driver;
            if (!Check(x, c != null && d != null && c.Armed, "race armed at Live", "")) yield break;
            yield return EnterStartZoneAndRace(x);
            if (!x.ok) yield break;

            // (i) checkpoint, then a fall
            CourseCheckpoint cp = null;
            if (c.checkpoints != null)
                foreach (var k in c.checkpoints.Where(q => q != null).OrderBy(q => q.order))
                    if (c.ActiveCheckpoint == null || k.order > c.ActiveCheckpoint.order) { cp = k; break; }
            if (cp != null)
            {
                var col = cp.GetComponent<Collider>();
                Teleport(x, col != null ? col.bounds.center : cp.transform.position, "checkpoint gate '" + cp.DisplayName + "'");
                yield return WaitReal(0.5f);
                if (c.ActiveCheckpoint != cp)
                {
                    Note(x, "SCRIPTED", "checkpoint trigger not reached by teleport; CourseRun.ActivateCheckpoint (the gate's call)");
                    c.ActivateCheckpoint(cp);
                }
            }
            var active = c.ActiveCheckpoint;
            Check(x, active != null, "an active checkpoint exists", active != null ? active.DisplayName : "none");
            int falls0 = c.FallCount;
            float clk0 = c.ClockRemaining, t0 = Time.realtimeSinceStartup;
            var fz = UnityEngine.Object.FindObjectsByType<CourseFallZone>(FindObjectsSortMode.None).FirstOrDefault(z => z.GetComponent<Collider>() != null);
            if (fz != null)
            {
                Teleport(x, fz.GetComponent<Collider>().bounds.center, "fall zone '" + fz.name + "'");
                yield return Until(x, () => c.FallCount > falls0, 2.5f);
            }
            if (c.FallCount == falls0)
            {
                float kill = c.ruleset != null ? c.ruleset.killPlaneY : -12f;
                Vector3 p = run.player.transform.position;
                Teleport(x, new Vector3(p.x, kill - 3f, p.z), "below the course kill plane (fall-zone fallback)");
                yield return Until(x, () => c.FallCount > falls0, 2.5f);
            }
            yield return Frames(3);
            float clk1 = c.ClockRemaining, realDt = Time.realtimeSinceStartup - t0;
            Check(x, c.FallCount == falls0 + 1, "one fall counted", "falls " + falls0 + " -> " + c.FallCount + " toast='" + c.LastAnnouncement + "'");
            if (active != null)
                Check(x, Vector3.Distance(run.player.transform.position, active.RespawnPosition) < 1.5f, "fall returned the player to the latest checkpoint (R1)",
                    "distance=" + Vector3.Distance(run.player.transform.position, active.RespawnPosition).ToString("F2", Inv) + " cp=" + active.DisplayName);
            // E7 review: "clk1 < clk0" passed even when the clock froze for most of the fall/respawn. R1 says the clock continues,
            // so the drop must track elapsed game time (>= 50% of real time x timeScale, generous for frame jitter and respawn).
            float drop = clk0 - clk1, expectDrop = realDt * Time.timeScale;
            Check(x, c.State == CourseState.Running && clk1 < clk0 && drop >= 0.5f * expectDrop - 0.05f, "race clock continued through the fall (R1)",
                "clock " + clk0.ToString("F2", Inv) + " -> " + clk1.ToString("F2", Inv) + " (drop " + drop.ToString("F2", Inv) + " s vs " + expectDrop.ToString("F2", Inv) + " s game time elapsed, timeScale " + Time.timeScale.ToString("0.##", Inv) + "); course=" + c.State);
            Check(x, run.State == RunState.Wave && c.Armed, "a fall is not a run event (RSM Live, course armed)", "state=" + run.State);

            // (ii) lethal course damage
            var actor = c.actor;
            yield return Until(x, () => actor == null || !actor.IsDown && !actor.IsImmune, 6f);
            int results0 = c.ResultsPosted;
            var pre = Snap(x);
            if (run.health.Current > 1)
            {
                Note(x, "SCRIPTED", "PlayerHealth.ApplyPenaltyDamage(" + (run.health.Current - 1) + ", canKill=false) - set Health to 1 before the course hit");
                run.health.ApplyPenaltyDamage(run.health.Current - 1, "PROBE pre-lethal setup (SCRIPTED)", new PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = false });
            }
            bool viaCourse = false;
            if (actor != null)
            {
                Vector3 p = actor.Position;
                Note(x, "SCRIPTED", "CourseActor.ApplyImpact(Heavy) - lethal course damage");
                var dec = actor.ApplyImpact(new CourseImpact { tier = CourseImpactTier.Heavy, source = "PROBE-lethal", sourcePosition = p + Vector3.right, contactPoint = p + Vector3.up, direction = Vector3.left, speed = 9f });
                L(x, "impact decision ignored=" + dec.ignored + " damage=" + dec.damage + " reason=" + dec.reason + " hp=" + run.health.Current);
                viaCourse = !dec.ignored && dec.damage > 0;
            }
            if (!viaCourse && run.State == RunState.Wave)
            {
                Note(x, "SCRIPTED", "course impact dealt no damage; PlayerHealth.ApplyPenaltyDamage lethal instead");
                run.health.ApplyPenaltyDamage(run.health.Current + 50, "PROBE lethal (fallback)", new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
            }
            yield return Until(x, () => run.State == RunState.Defeat, 3f);
            yield return Frames(3); // driver disarms in LateUpdate
            var post = Snap(x);
            Money(x, "race death forfeit", pre, post);
            Check(x, run.State == RunState.Defeat && run.Session.Outcome == RunOutcome.Death, "lethal race damage ends the run via RSM (R1)", "state=" + run.State + " viaCourseImpact=" + viaCourse + " cause='" + run.FinalCause + "'");
            // E7 review: the ApplyPenaltyDamage fallback used to make the R1 check PASS even when course damage itself could not kill.
            Check(x, viaCourse, "the lethal damage came from the course impact (CourseActor.ApplyImpact), not the probe fallback", "viaCourseImpact=" + viaCourse);
            Check(x, pre.carried > 0, "carried cash > 0 before the race death (forfeit check is meaningful)", "carried=" + pre.carried);
            Check(x, !c.Armed, "CourseRun not Armed after the run death", "armed=" + c.Armed + " disarms=" + d.Disarms);
            Check(x, c.ResultsPosted == results0, "no course DEFEATED result posted", "results " + results0 + " -> " + c.ResultsPosted);
            if (x.courseHud != null)
            {
                x.courseHud.Refresh();
                Check(x, !x.courseHud.ResultVisible && (x.courseHud.ResultTitle ?? "").IndexOf("DEFEAT", StringComparison.OrdinalIgnoreCase) < 0, "no course DEFEATED panel", "resultVisible=" + x.courseHud.ResultVisible + " title='" + x.courseHud.ResultTitle + "'");
            }
            Check(x, post.carried == 0 && run.Session.Stats.CashForfeited == pre.carried, "carried cash forfeited on the race death", "carriedBefore=" + pre.carried + " forfeited=" + run.Session.Stats.CashForfeited);
        }

        static IEnumerator Reload(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            long dDebt = (long)ParseD(SessionState.GetString(K + "disk.debt", "-1"));
            long dWallet = (long)ParseD(SessionState.GetString(K + "disk.wallet", "-1"));
            int dTx = SessionState.GetInt(K + "disk.tx", -1);
            var a = Snap(x);
            Check(x, x.host.LoadResult != null && x.host.LoadResult.Outcome == ProfileLoadOutcome.Loaded, "existing profile loaded (not new, not recovered)", "load=" + (x.host.LoadResult != null ? x.host.LoadResult.Outcome.ToString() : "?"));
            Check(x, a.debt == dDebt && a.wallet == dWallet && a.tx == dTx, "ProfileHost loaded the same debt / wallet / applied-transaction count as on disk", "disk debt=" + dDebt + " wallet=" + dWallet + " tx=" + dTx + " | live " + a);
            if (File.Exists(RouteSidecarPath))
            {
                var kv = File.ReadAllLines(RouteSidecarPath).Select(l => l.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
                string sd = kv.TryGetValue("debt", out var s1) ? s1 : "?", sw = kv.TryGetValue("wallet", out var s2) ? s2 : "?", st = kv.TryGetValue("tx", out var s3) ? s3 : "?";
                Check(x, sd == a.debt.ToString(Inv) && sw == a.wallet.ToString(Inv) && st == a.tx.ToString(Inv), "values equal the route probe's final values (no double banking on reload)", "route debt=" + sd + " wallet=" + sw + " tx=" + st);
            }
            else L(x, "route sidecar not found (" + RouteSidecarPath + "): compared with disk only");
            yield return WaitReal(3f);
            var b = Snap(x);
            Check(x, a.debt == b.debt && a.wallet == b.wallet && a.tx == b.tx, "nothing banked or re-applied while idling after reload", Delta(a, b));
            Check(x, run.Session == null, "no run started by a reload", "");
            x.completed = true;
        }

        static IEnumerator Cannons(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            yield return Transit(x, 3);
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Intro && run.MinigameIndex == 3, "reached stage 4 (ENV01 Cannon Alley) Intro", "state=" + run.State + " index=" + run.MinigameIndex)) yield break;
            if (!Check(x, x.cues != null && run.spawner != null, "CannonCuePresenter and HazardSpawner present", "")) yield break;
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = true, expectDefeat = false, live = ObserveCannons, liveLimitReal = 10f });
            // PlayStage returns after the restart in ObserveCannons (state Ready) - analyse shots
            AnalyseShots(x);
            x.completed = true;
        }

        /// <summary>
        /// Integrator addition (17:37): Cannon Alley's source asset has its Cone cannon disabled, so in this route the Cone
        /// family exists only in the finale. Same observation as 'cannons', but in the finale reached with the eligible-profile
        /// FIXTURE (transit stages INVULN/TIMESCALE fixtures as in 'finale').
        /// </summary>
        static IEnumerator CannonsFinale(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            Note(x, "FIXTURE", "eligible profile: debt=" + run.Profile.Debt + " finalUnlocked=" + run.Profile.FinalUnlocked);
            if (!Check(x, run.Profile.Debt == 0 && run.Profile.FinalUnlocked, "fixture profile loaded (debt 0, final unlocked)", "")) yield break;
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            yield return Transit(x, int.MaxValue);
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Victory && run.FinaleOffered, "normal path completed and finale offered", "state=" + run.State)) yield break;
            yield return Until(x, () => run.ResultDismissable, 20f);
            Note(x, "SCRIPTED", "RunStateMachine.EnterFinale() (the ENTER NOW button handler)");
            if (!Check(x, run.EnterFinale() && run.InFinale, "finale entered", "state=" + run.State)) yield break;
            if (!Check(x, x.cues != null && run.spawner != null, "CannonCuePresenter and HazardSpawner present", "")) yield break;
            yield return PlayStage(x, new StageOpts { decide = Decide.None, invuln = true, expectDefeat = false, live = ObserveCannons, liveLimitReal = 10f });
            AnalyseShots(x);
            x.completed = true;
        }

        static IEnumerator ObserveCannons(Ctx x)
        {
            var run = x.run;
            x.logCues = true;
            int eventsStart = x.cueEvents;
            var families = CannonCueBoard.Families;
            var shot = new HashSet<HazardSteering>();
            bool shots = !x.spec.Has("noshots");
            if (shots) Directory.CreateDirectory(VisualEvidenceDir);
            float phaseA = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < phaseA && run.State == RunState.Wave)
            {
                if (shots) yield return CaptureChips(x, families, shot);
                yield return null;
            }
            // Pause: no cue phase may advance while paused.
            // E7 review: pausing with no shot in flight made the check below pass trivially; wait (max 5 s) for a live shot first.
            float waitShot = Time.realtimeSinceStartup + 5f;
            while (run.State == RunState.Wave && x.cues.Board.LiveShots == 0 && Time.realtimeSinceStartup < waitShot) yield return null;
            if (run.State == RunState.Wave)
            {
                int openBefore = run.registry.ActiveWarnings.Count + run.registry.ActiveHazards.Count;
                Check(x, x.cues.Board.LiveShots > 0, "a cannon shot was in flight when the pause began (pause check is meaningful)", "liveShots=" + x.cues.Board.LiveShots + " openWarnings+hazards=" + openBefore);
                int ev0 = x.cueEvents, ver0 = x.cues.Board.Version;
                Note(x, "SCRIPTED", "PauseController.SetPaused(true) (the Escape handler) for 2 s");
                run.pause.SetPaused(true);
                x.inPauseWindow = true;
                yield return WaitReal(2f);
                x.inPauseWindow = false;
                int during = x.cueEvents - ev0;
                Check(x, during == 0 && x.cues.Board.Version == ver0, "no cannon cue phase advanced during the 2 s pause", "cueEvents=" + during + " boardVersion " + ver0 + " -> " + x.cues.Board.Version + " openShots=" + openBefore + " timeScale=" + Time.timeScale);
                run.pause.SetPaused(false);
                Note(x, "SCRIPTED", "PauseController.SetPaused(false)");
            }
            float phaseB = Time.realtimeSinceStartup + 5f;
            // Integrator addition (17:40): the finale waves pick Cone at weight 20 (vs 40/40), so a fixed 10 s window can miss it
            // by chance. Keep observing (max +40 s real) until every family has at least one FIRED shot. Never fakes a shot.
            float phaseBMax = phaseB + 40f;
            System.Func<bool> allFired = () => families.All(f => x.shots.Values.Any(s => s.family == f && s.phases.Contains(CannonCuePhase.Fire)));
            while (run.State == RunState.Wave && (Time.realtimeSinceStartup < phaseB || (!allFired() && Time.realtimeSinceStartup < phaseBMax)))
            {
                if (shots) yield return CaptureChips(x, families, shot);
                yield return null;
            }
            L(x, "observed " + (x.cueEvents - eventsStart) + " cue events; chips now: " + string.Join(" | ", families.Select(f => f + "='" + x.cues.ChipTextFor(f) + "'")));
            // Restart clears every chip at once.
            int live0 = x.cues.Board.LiveShots;
            Note(x, "SCRIPTED", "RestartController.Restart() (the pause menu Restart handler) with " + live0 + " live chip shot(s)");
            run.restart.Restart();
            yield return null;
            Check(x, x.cues.Board.IsEmpty && families.All(f => x.cues.ChipTextFor(f).Length == 0), "CannonCuePresenter has no live chips after Restart", "liveShots=" + x.cues.Board.LiveShots);
            yield return WaitReal(0.5f);
            Check(x, x.cues.Board.IsEmpty && run.registry.CountLive() == 0, "still no chips / live hazards 0.5 s after Restart", "liveShots=" + x.cues.Board.LiveShots + " live=" + run.registry.CountLive() + " state=" + run.State);
            x.logCues = false;
        }

        static IEnumerator CaptureChips(Ctx x, HazardSteering[] families, HashSet<HazardSteering> done)
        {
            foreach (var f in families)
            {
                if (done.Contains(f) || x.cues.ChipTextFor(f).Length == 0) continue;
                done.Add(f);
                yield return new WaitForEndOfFrame();
                string path = Path.Combine(VisualEvidenceDir, "cannon_" + f + ".png");
                ScreenCapture.CaptureScreenshot(path);
                L(x, "SCREENSHOT " + path + " (chip '" + x.cues.ChipTextFor(f) + "')");
                yield return null;
            }
        }

        static void OnCue(Ctx x, CannonCue c)
        {
            x.cueEvents++;
            if (x.inPauseWindow) x.cuesDuringPause++;
            if (!x.logCues) return;
            if (!x.shots.TryGetValue(c.ShotId, out var rec))
            {
                rec = new ShotRec { id = c.ShotId, family = c.Family, cannon = c.CannonId };
                x.shots[c.ShotId] = rec;
            }
            rec.phases.Add(c.Phase);
            rec.times.Add(Now(x));
            if (c.Phase == CannonCuePhase.Warn) rec.predictedWarn = c.WarnSeconds;
            if (c.Phase == CannonCuePhase.End) rec.end = c.EndReason;
            L(x, "CUE " + c);
        }

        static void AnalyseShots(Ctx x)
        {
            int bad = 0;
            var seen = new Dictionary<HazardSteering, int>();
            var warnFire = new Dictionary<HazardSteering, List<float>>();
            foreach (var s in x.shots.Values.OrderBy(q => q.id))
            {
                seen.TryGetValue(s.family, out int n); seen[s.family] = n + 1;
                var ph = s.phases;
                string order = string.Join(">", ph);
                bool ok = ph.Count > 0 && ph[0] == CannonCuePhase.Warn && ph.Count(p => p == CannonCuePhase.End) <= 1 && (ph.Last() == CannonCuePhase.End || !ph.Contains(CannonCuePhase.End));
                int fire = ph.IndexOf(CannonCuePhase.Fire);
                if (fire >= 0)
                {
                    var next = fire + 1 < ph.Count ? ph[fire + 1] : CannonCuePhase.End;
                    if (s.family == HazardSteering.TargetSnapshot) ok &= next == CannonCuePhase.Lock;
                    else if (s.family == HazardSteering.BoundedHoming) ok &= next == CannonCuePhase.Homing;
                    else ok &= !ph.Contains(CannonCuePhase.Lock) && !ph.Contains(CannonCuePhase.Homing);
                    float wf = s.times[fire] - s.times[0];
                    if (!warnFire.TryGetValue(s.family, out var list)) warnFire[s.family] = list = new List<float>();
                    list.Add(wf);
                    L(x, "SHOT " + s.id + " " + s.family + " '" + s.cannon + "' " + order + " warn->fire " + wf.ToString("F2", Inv) + " s real (predicted " + s.predictedWarn.ToString("F2", Inv) + " s)" + (ph.Contains(CannonCuePhase.End) ? " end=" + s.end : ""));
                }
                else L(x, "SHOT " + s.id + " " + s.family + " '" + s.cannon + "' " + order + " (not fired" + (ph.Contains(CannonCuePhase.End) ? ", end=" + s.end : "") + ")");
                if (!ok) bad++;
            }
            Check(x, x.shots.Count > 0 && bad == 0, "every shot's cue order is Warn -> Fire -> Lock(Half-Moon)/Homing(Cone) -> End", "shots=" + x.shots.Count + " badOrder=" + bad);
            foreach (var f in CannonCueBoard.Families)
            {
                seen.TryGetValue(f, out int n);
                string wf = warnFire.TryGetValue(f, out var l) && l.Count > 0 ? " warn->fire real min/avg/max=" + l.Min().ToString("F2", Inv) + "/" + l.Average().ToString("F2", Inv) + "/" + l.Max().ToString("F2", Inv) + " s" : "";
                x.launchedByFamily.TryGetValue(f, out int launched);
                Check(x, n > 0, "family " + f + " (" + CannonCueBoard.FamilyLabel(f) + ") observed in the stage", "shots=" + n + " launches=" + launched + wf);
            }
        }

        // =============================================================================================
        // E9: 'captures' - F04/F05 HUD screenshots at 1920x1080 and 1280x720 + pixel-free layout asserts
        // =============================================================================================

        /// <summary>Capture sizes, in order. The first one is usually already set when a short-lived state is captured.</summary>
        static readonly int[][] CaptureSizes = { new[] { 1920, 1080 }, new[] { 1280, 720 } };
        const string CaptureSizeName = "INTEG003 captures";
        const string RestoreSizeName = "INTEG003 restore";
        /// <summary>Captures the HCD acceptance needs at both sizes (a missing one FAILs); the others are logged when missing.</summary>
        static readonly string[] RequiredCaptures = { "a_stage1_intro_offer", "b_stage1_live_tracker", "d_intermission1_receipt", "d_intermission3_receipt_bonus", "e_stage4_intro_briefing", "g_race_running" };
        static readonly string[] OptionalCaptures = { "c_stage1_tracker_failed", "f_stage4_live_review", "h_cannon_chip", "g_race_countdown" };

        /// <summary>
        /// Fresh profile (slot integ003_captures). Stage 1: offer (a), CONFIRM CC-01, Live tracker (b), SCRIPTED small damage ->
        /// FAILED expansion (c); intermission 1 receipt after one BuyOffer (d, base only / bonus forfeited); stage 2 transit;
        /// stage 3 CONFIRM (CC-04) -> intermission 3 receipt with base + Contract bonus lines after one BuyOffer (d);
        /// stage 4 Cannon Alley Intro briefing (e), Live review overlay via LoopHudView.PressObjectiveReview (f), a cannon chip (h);
        /// race countdown + running with the course HUD timer (g). Each shot at 1920x1080 then 1280x720
        /// (PlayModeWindow.SetCustomRenderingResolution; the previous size is restored in Finish/Cleanup).
        /// </summary>
        static IEnumerator Captures(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            bool dirOk = true;
            try { Directory.CreateDirectory(CapturesDir); }
            catch (Exception e) { dirOk = false; L(x, "captures folder error: " + e.Message); }
            if (!Check(x, dirOk, "captures folder writable", CapturesDir)) yield break;
            if (!Check(x, x.loopHud != null && HudRoot(x) != null, "LoopHudView with its UIDocument present", "")) yield break;
            Check(x, x.loopHud.contractTrackerEnabled, "Contract tracker (F04 TEMP opt-in) enabled in the scene", "contractTrackerEnabled=" + x.loopHud.contractTrackerEnabled);
            SaveResolutionOnce(x);
            L(x, "captures -> " + CapturesDir + " at " + string.Join(", ", CaptureSizes.Select(s => s[0] + "x" + s[1])) + " (PlayModeWindow.SetCustomRenderingResolution; previous size restored at the end)");

            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;

            // Stage 1: offer (a), CONFIRM CC-01, tracker at Live (b), FAILED expansion (c).
            yield return PlayStage(x, new StageOpts { decide = Decide.Confirm, expectOffer = true, expectContractId = "CC-01", requireSpawn = true, intro = CapStage1Intro, live = CapStage1Live, liveLimitReal = 75f });
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Intermission, "stage 1 ended in the Intermission", "state=" + run.State)) yield break;
            yield return CapIntermission(x, "d_intermission1_receipt", false);
            if (x.stageAborted) yield break;

            // Stage 2: transit.
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, timescale = true, invuln = true, raceSphere = false, liveLimitReal = 60f });
            if (x.stageAborted) yield break;
            yield return IntermissionQuick(x);
            if (x.stageAborted) yield break;

            // Stage 3: CONFIRM (rotation CC-04) for a receipt with base + Contract bonus lines.
            yield return PlayStage(x, new StageOpts { decide = Decide.Confirm, expectOffer = true, expectContractId = "CC-04", timescale = true, invuln = true, raceSphere = false, liveLimitReal = 60f });
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Intermission, "stage 3 ended in the Intermission", "state=" + run.State)) yield break;
            yield return CapIntermission(x, "d_intermission3_receipt_bonus", true);
            if (x.stageAborted) yield break;

            // Stage 4: Cannon Alley briefing (e), review overlay (f), cannon chip (h).
            if (!Check(x, run.State == RunState.Intro && run.MinigameIndex == 3, "reached stage 4 (Cannon Alley) Intro", "state=" + run.State + " index=" + run.MinigameIndex)) yield break;
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = true, raceSphere = false, intro = CapStage4Intro, live = CapStage4Live, liveLimitReal = 60f });
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Intermission, "stage 4 ended in the Intermission", "state=" + run.State)) yield break;
            yield return IntermissionQuick(x);
            if (x.stageAborted) yield break;

            // Stage 5: race countdown + running (g).
            if (!Check(x, run.State == RunState.Intro && run.MinigameIndex == 4, "reached the race Intro", "state=" + run.State + " index=" + run.MinigameIndex)) yield break;
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = true, raceSphere = false, live = CapRaceLive, liveLimitReal = 60f });
            if (x.stageAborted) yield break;

            // Files on disk + coverage.
            yield return WaitReal(0.5f);
            foreach (string p in x.captures)
            {
                long len = 0;
                try { if (File.Exists(p)) len = new FileInfo(p).Length; } catch (Exception) { }
                Check(x, len > 0, "screenshot written: " + Path.GetFileName(p), "bytes=" + len);
            }
            foreach (string name in RequiredCaptures.Concat(OptionalCaptures))
                foreach (var s in CaptureSizes)
                {
                    string file = name + "_" + s[0] + "x" + s[1] + ".png";
                    bool taken = x.captures.Any(p => string.Equals(Path.GetFileName(p), file, StringComparison.OrdinalIgnoreCase));
                    if (RequiredCaptures.Contains(name)) Check(x, taken, "required capture taken: " + file, "");
                    else if (!taken) L(x, "NOT CAPTURED (optional): " + file);
                }
            foreach (var s in CaptureSizes)
            {
                string size = s[0] + "x" + s[1];
                Check(x, x.layoutAsserted.Contains("contract-tracker@" + size), "tracker layout overlap asserted at " + size, "asserted=[" + string.Join(", ", x.layoutAsserted.OrderBy(q => q)) + "]");
                if (x.captures.Any(p => Path.GetFileName(p).StartsWith("h_cannon_chip_" + size, StringComparison.OrdinalIgnoreCase)))
                    Check(x, x.layoutAsserted.Contains("cannon-cue-layer@" + size), "cannon cue layer overlap asserted at " + size, "");
                else L(x, "NOT COVERED: cannon cue layer layout at " + size + " (no chip captured at this size)");
            }
            L(x, "CAPTURES " + x.captures.Count + " file(s): " + string.Join(" ; ", x.captures.Select(p => Path.GetFileName(p))));
            x.completed = true;
        }

        // ---- capture steps ----------------------------------------------------------------------------

        /// <summary>(a) stage 1 Intro with the Contract offer open (the offer holds the Intro: waitForDecision).</summary>
        static IEnumerator CapStage1Intro(Ctx x)
        {
            var run = x.run; var host = x.contracts;
            yield return Until(x, () => x.narrative == null || !x.narrative.IsOpen, 25f);
            yield return Until(x, () => host != null && host.Phase == ContractPhase.Offered, 5f);
            if (!Check(x, x.ok, "stage 1 Intro shows a Contract offer to capture", "phase=" + (host != null ? host.Phase.ToString() : "no host"))) yield break;
            yield return Frames(2);
            yield return Shot(x, "a_stage1_intro_offer", true, () => "state=" + run.State + " phase=" + host.Phase + " offer=" + (host.Current != null ? host.Current.Definition.Id : "?") +
                                                                   " intro-panel: " + PanelText(x, "intro-panel"));
            Check(x, host.Phase == ContractPhase.Offered && run.State == RunState.Intro, "offer still open after the captures (Intro held by the offer)", "phase=" + host.Phase + " state=" + run.State);
        }

        /// <summary>(b) tracker at Live just after Confirm; (c) SCRIPTED small damage -> CC-01 FAILED expansion; then fixtures to finish.</summary>
        static IEnumerator CapStage1Live(Ctx x)
        {
            var run = x.run; var host = x.contracts;
            yield return Frames(2);
            bool live = host != null && host.Phase == ContractPhase.Live;
            Check(x, live, "CC-01 Contract Live after Confirm", "phase=" + (host != null ? host.Phase.ToString() : "no host"));
            Check(x, live && (host.TrackerState == ContractTrackerState.OnTarget || host.TrackerState == ContractTrackerState.Active), "tracker ACTIVE / ON TARGET at Live", "tracker=" + (host != null ? host.TrackerState.ToString() : "-"));
            var root = HudRoot(x);
            Check(x, root != null && ShownDeep(root.Q("contract-tracker")), "upper-left Contract tracker element shown at Live", PanelText(x, "contract-tracker"));
            yield return Shot(x, "b_stage1_live_tracker", true, () => TrackerDesc(x) + " || objective: " + PanelText(x, "objective-panel") + " || map shown=" + (root != null && ShownDeep(root.Q("map-root"))));

            if (live && run.State == RunState.Wave)
            {
                // Pre-set the first size so the first FAILED capture is taken inside the 2.5 s expansion window.
                yield return SetGameViewSize(x, CaptureSizes[0][0], CaptureSizes[0][1]);
                Note(x, "SCRIPTED", "PlayerHealth.ApplyDamage(10) - small non-lethal damage standing in for a hazard hit, to force the CC-01 Clean Take FAILED state");
                var hr = run.health.ApplyDamage(10, "PROBE capture: small damage (SCRIPTED)");
                L(x, "damage outcome=" + hr.outcome + " healthAfter=" + hr.healthAfter + " contractCount=" + host.Count);
                yield return Until(x, () => host.TrackerState == ContractTrackerState.Failed, 2f);
                if (Check(x, x.ok, "CC-01 tracker FAILED after one Health loss", "tracker=" + host.TrackerState + " count=" + host.Count))
                    yield return Shot(x, "c_stage1_tracker_failed", true, () => TrackerDesc(x));
            }
            else L(x, "NOT CAPTURED c_stage1_tracker_failed: Contract not Live (phase=" + (host != null ? host.Phase.ToString() : "-") + ") or state " + run.State);

            // Finish the stage quickly: fixtures only after the captures.
            if (run.State == RunState.Wave)
            {
                run.health.Invulnerable = true;
                Note(x, "INVULN-FIXTURE", "PlayerHealth.Invulnerable = true for the rest of stage 1 after the captures (QA flag; penalties still apply)");
                if (x.stage != null && (x.stage.type == ObjectiveType.Survival.ToString() || x.stage.type == ObjectiveType.AreaControl.ToString()))
                {
                    x.timescaleAllowed = true;
                    Note(x, "TIMESCALE-FIXTURE", "Time.timeScale = 4 for the rest of this " + x.stage.type + " Live clock after the captures");
                }
                yield return DriveObjective(x, 60f);
                yield return Until(x, () => run.State != RunState.Wave, 45f);
                x.timescaleAllowed = false;
                run.health.Invulnerable = false;
            }
        }

        /// <summary>(d) intermission with the multi-purchase shop and the receipt after one BuyOffer.</summary>
        static IEnumerator CapIntermission(Ctx x, string name, bool expectBonus)
        {
            var run = x.run; var s = run.Session;
            yield return Until(x, () => run.State == RunState.Intermission && run.ModalInputArmed && (x.narrative == null || !x.narrative.IsOpen), 25f);
            if (!Check(x, x.ok, "Intermission open and armed (" + name + ")", "state=" + run.State)) { x.stageAborted = true; yield break; }
            var res = s.LastResolution;
            L(x, "INTERMISSION after stage " + (s.Index + 1) + ": multiPurchase=" + s.MultiPurchase + " carried=" + s.CarriedCash +
                 (res != null ? " last payout=" + res.Payout + " base=" + res.BasePayout + " contractBonus=" + res.ContractBonus + " outcome=" + res.ContractOutcome : " (no resolution)"));
            if (run.Offers.Count > 0)
            {
                var card = run.Offers[0];
                var a = Snap(x);
                Note(x, "SCRIPTED", "RunStateMachine.BuyOffer(0) (the BUY 1 key/button handler)");
                var r = run.BuyOffer(0);
                Money(x, "BuyOffer(0) " + card.id + " -> " + (r != null ? r.Status + "/" + r.Reason : "null"), a, Snap(x));
            }
            else L(x, "no shop offers: BuyOffer not exercised");
            yield return Frames(3);
            yield return Shot(x, name, false, () => "overlay: " + PanelText(x, "intermission-overlay"));

            var root = HudRoot(x);
            var payoutLabel = root != null ? root.Q<Label>("receipt-payout") : null;
            string payoutText = payoutLabel != null ? payoutLabel.text ?? "" : "";
            string want = res == null ? null : res.ContractBonus > 0 ? "Contract bonus +" : res.ContractOutcome == ContractOutcome.Forfeited ? "Contract bonus forfeited" : null;
            if (want != null) Check(x, payoutText.IndexOf(want, StringComparison.Ordinal) >= 0, "receipt payout line shows '" + want + "' (" + name + ")", "receipt-payout='" + Flat(payoutText) + "'");
            else L(x, "receipt payout line (no Contract bonus wording expected): '" + Flat(payoutText) + "'");
            if (expectBonus)
                Check(x, res != null && res.ContractOutcome == ContractOutcome.Earned && res.ContractBonus > 0 && payoutText.IndexOf("Base ", StringComparison.Ordinal) >= 0,
                    "receipt shows base + Contract bonus lines for an earned Contract", res != null ? "outcome=" + res.ContractOutcome + " base=" + res.BasePayout + " bonus=" + res.ContractBonus : "no resolution");

            Note(x, "SCRIPTED", "RunStateMachine.ContinueRun() (the CONTINUE key/button handler)");
            bool ok = run.ContinueRun();
            if (!ok) { Note(x, "SCRIPTED", "RunStateMachine.SaveCash() then ContinueRun()"); run.SaveCash(); ok = run.ContinueRun(); }
            yield return null;
            if (!Check(x, ok && run.State == RunState.Intro, "intermission continued to the next Intro (" + name + ")", "state=" + run.State)) x.stageAborted = true;
        }

        /// <summary>(e) stage 4 Intro with the generated Combination briefing.</summary>
        static IEnumerator CapStage4Intro(Ctx x)
        {
            var run = x.run;
            yield return Until(x, () => x.narrative == null || !x.narrative.IsOpen, 25f);
            yield return Frames(2);
            var level = run.CurrentMinigame;
            var spec = level != null ? level.ToObjectiveSpec() : null;
            string authored = level != null && level.economy != null ? level.economy.briefing : "";
            bool generated = spec != null && spec.type == ObjectiveType.Combination && string.IsNullOrWhiteSpace(authored);
            string expected = generated ? ObjectiveBriefing.FullInstruction(spec) : null;
            string seen = "";
            yield return Shot(x, "e_stage4_intro_briefing", true, () =>
            {
                if (seen.Length == 0) seen = IntroText(x);
                return "state=" + run.State + " introRemaining=" + run.IntroRemaining.ToString("F2", Inv) + " intro-panel: " + PanelText(x, "intro-panel");
            });
            if (generated)
                Check(x, seen.IndexOf(expected, StringComparison.Ordinal) >= 0, "stage 4 Intro text is the generated Combination briefing (ObjectiveBriefing.FullInstruction)",
                    "expected='" + Flat(expected) + "' seen='" + Flat(seen) + "'");
            else L(x, "stage 4 generated-briefing check not applicable: type=" + (spec != null ? spec.type.ToString() : "?") + " authoredBriefing=" + !string.IsNullOrWhiteSpace(authored));
        }

        /// <summary>(f) review overlay through its public API; (h) a cannon chip at each size; then finish the stage.</summary>
        static IEnumerator CapStage4Live(Ctx x)
        {
            var run = x.run; var hud = x.loopHud;
            yield return Frames(3);
            if (hud != null)
            {
                Note(x, "SCRIPTED", "LoopHudView.PressObjectiveReview() (the review key [Tab]/[LB] handler) - open");
                bool open = hud.PressObjectiveReview();
                if (Check(x, open && hud.ObjectiveReviewOpen, "objective detail review opened in stage 4 Live", "open=" + open + " text='" + Flat(hud.ObjectiveReviewText) + "'"))
                {
                    yield return Frames(2);
                    yield return Shot(x, "f_stage4_live_review", true, () => "reviewOpen=" + hud.ObjectiveReviewOpen + " state=" + run.State + " review: " + PanelText(x, "objective-review"));
                    Note(x, "SCRIPTED", "LoopHudView.PressObjectiveReview() - close");
                    bool still = hud.PressObjectiveReview();
                    Check(x, !still && !hud.ObjectiveReviewOpen, "objective detail review closed on the second press", "open=" + hud.ObjectiveReviewOpen);
                }
            }
            if (x.cues != null)
            {
                L(x, "cannon cue layer topPercent=" + x.cues.topPercent.ToString("0.#", Inv) + " rightInset=" + x.cues.rightInset.ToString("0.#", Inv));
                Func<bool> anyChip = () => CannonCueBoard.Families.Any(f => x.cues.ChipTextFor(f).Length > 0);
                yield return Shot(x, "h_cannon_chip", true, () => "chips: " + ChipDesc(x) + " || map shown=" + ShownDeep(HudRoot(x)?.Q("map-root")), anyChip, 8f);
            }
            else L(x, "NOT CAPTURED h_cannon_chip: no CannonCuePresenter in the scene");
            yield return DriveObjective(x, 45f);
        }

        /// <summary>(g) race countdown and running with the course HUD timer, then the finish (as RaceLive).</summary>
        static IEnumerator CapRaceLive(Ctx x)
        {
            var run = x.run; var c = x.course; var d = x.driver;
            if (!Check(x, c != null && d != null && c.Armed, "race CourseRun present and Armed at Live", "course=" + (c != null) + " driver=" + (d != null))) yield break;
            var sz = c.startZone;
            if (!Check(x, sz != null, "start zone present", "")) yield break;
            Teleport(x, sz.transform.position + Vector3.up * 0.05f, "start zone");
            float end = Time.realtimeSinceStartup + 15f;
            int again = 0;
            while (c.State != CourseState.Countdown && c.State != CourseState.Running && run.State == RunState.Wave && Time.realtimeSinceStartup < end)
            {
                if ((c.State == CourseState.Waiting || c.State == CourseState.Dwell) && c.actor != null && !sz.Contains(c.actor.Position) && again < 3)
                {
                    again++;
                    Teleport(x, sz.transform.position + Vector3.up * 0.05f, "start zone (again: not inside)");
                }
                yield return null;
            }
            Func<string> desc = () => "course=" + c.State + " clock=" + c.ClockRemaining.ToString("F2", Inv) + " " + CourseHudDesc(x) + " || objective: " + PanelText(x, "objective-panel");
            if (c.State == CourseState.Countdown) yield return Shot(x, "g_race_countdown", true, desc);
            else L(x, "NOT CAPTURED g_race_countdown: course=" + c.State + " state=" + run.State);
            yield return Until(x, () => c.State == CourseState.Running || run.State != RunState.Wave, 12f);
            if (!Check(x, c.State == CourseState.Running, "race Running after dwell + countdown", "course=" + c.State + " state=" + run.State)) yield break;
            yield return WaitReal(1f);
            yield return Shot(x, "g_race_running", true, desc);
            if (x.courseHud != null)
            {
                x.courseHud.Refresh();
                Check(x, x.courseHud.TimerVisible, "course HUD timer visible while the race runs", "timer='" + x.courseHud.TimerText + "'");
            }
            int before = c.ResultsPosted;
            var fz = c.finishZone;
            if (fz != null)
            {
                Teleport(x, fz.transform.position + Vector3.up * 0.05f, "finish zone");
                yield return Until(x, () => run.State != RunState.Wave || c.ResultsPosted > before, 3f);
            }
            if (c.ResultsPosted == before && run.State == RunState.Wave)
            {
                Note(x, "SCRIPTED", "finish trigger not reached by teleport; CourseRun.NotifyFinish(actor) (the finish zone's call)");
                c.NotifyFinish(c.actor);
            }
        }

        // ---- capture helpers --------------------------------------------------------------------------

        /// <summary>
        /// For each <see cref="CaptureSizes"/>: set the Game view size, optionally wait for <paramref name="ready"/>, run the
        /// layout asserts, capture to <see cref="CapturesDir"/>/&lt;name&gt;_&lt;w&gt;x&lt;h&gt;.png (actual Screen size), wait 2 frames, log.
        /// </summary>
        static IEnumerator Shot(Ctx x, string name, bool layout, Func<string> describe, Func<bool> ready = null, float readyTimeout = 6f)
        {
            foreach (var size in CaptureSizes)
            {
                if (x.aborted || x.finished) yield break;
                int w = size[0], h = size[1];
                yield return SetGameViewSize(x, w, h);
                bool sized = x.ok;
                Check(x, sized, "Game view at " + w + "x" + h + " for capture '" + name + "'", "Screen=" + Screen.width + "x" + Screen.height + (sized ? "" : " (capturing at the current size instead)"));
                if (ready != null)
                {
                    yield return Until(x, ready, readyTimeout);
                    if (!x.ok)
                    {
                        L(x, "NOT CAPTURED " + name + " at " + w + "x" + h + ": the state to capture did not appear within " + readyTimeout.ToString("0.#", Inv) + " s (" + SafeDescribe(describe) + ")");
                        continue;
                    }
                    yield return Frames(2);
                }
                if (layout) LayoutCheck(x, name);
                string path = Path.Combine(CapturesDir, name + "_" + Screen.width + "x" + Screen.height + ".png");
                try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(path);
                string state = SafeDescribe(describe);
                yield return Frames(2);
                x.captures.Add(path);
                L(x, "SCREENSHOT " + path + " | " + state);
            }
        }

        static IEnumerator SetGameViewSize(Ctx x, int w, int h)
        {
            SaveResolutionOnce(x);
            if (Screen.width != w || Screen.height != h)
            {
                try { PlayModeWindow.SetCustomRenderingResolution((uint)w, (uint)h, CaptureSizeName); }
                catch (Exception e) { L(x, "PlayModeWindow.SetCustomRenderingResolution(" + w + ", " + h + ") failed: " + e.GetType().Name + ": " + e.Message); }
                float end = Time.realtimeSinceStartup + 3f;
                while ((Screen.width != w || Screen.height != h) && Time.realtimeSinceStartup < end) yield return null;
            }
            yield return Frames(3); // UI Toolkit re-layout at the new size
            x.ok = Screen.width == w && Screen.height == h;
        }

        /// <summary>Remembers the Game view rendering size once per request (SessionState, survives the domain reload).</summary>
        static void SaveResolutionOnce(Ctx x)
        {
            if (SessionState.GetBool(K + "res.saved", false)) return;
            try
            {
                PlayModeWindow.GetRenderingResolution(out uint w, out uint h);
                SessionState.SetInt(K + "res.w", (int)w);
                SessionState.SetInt(K + "res.h", (int)h);
                SessionState.SetBool(K + "res.saved", true);
                L(x, "Game view rendering size before captures: " + w + "x" + h + " (re-applied at the end)");
            }
            catch (Exception e) { L(x, "PlayModeWindow.GetRenderingResolution failed (" + e.GetType().Name + ": " + e.Message + "); the size cannot be restored automatically"); }
        }

        /// <summary>Re-applies the saved size (as a custom size entry: no public API re-selects a preset such as Free Aspect).
        /// Returns null when nothing was saved.</summary>
        static string RestoreResolution()
        {
            if (!SessionState.GetBool(K + "res.saved", false)) return null;
            int w = SessionState.GetInt(K + "res.w", 0), h = SessionState.GetInt(K + "res.h", 0);
            SessionState.EraseBool(K + "res.saved");
            SessionState.EraseInt(K + "res.w");
            SessionState.EraseInt(K + "res.h");
            if (w <= 0 || h <= 0) return "nothing to restore (saved " + w + "x" + h + ")";
            try
            {
                PlayModeWindow.SetCustomRenderingResolution((uint)w, (uint)h, RestoreSizeName);
                return "re-applied " + w + "x" + h + " as custom size '" + RestoreSizeName + "'";
            }
            catch (Exception e) { return "FAILED to re-apply " + w + "x" + h + ": " + e.GetType().Name + ": " + e.Message; }
        }

        static readonly string[] LayoutElements = { "contract-tracker", "money-panel", "objective-panel", "map-root", "map-info", "cannon-cue-layer" };
        static readonly string[][] LayoutPairs =
        {
            new[] { "contract-tracker", "map-root" }, new[] { "contract-tracker", "objective-panel" }, new[] { "contract-tracker", "money-panel" },
            new[] { "cannon-cue-layer", "map-root" }, new[] { "cannon-cue-layer", "map-info" }, new[] { "cannon-cue-layer", "objective-panel" },
        };

        /// <summary>Pixel-free layout: logs worldBound rects and asserts no overlap for each pair whose two elements are shown.</summary>
        static void LayoutCheck(Ctx x, string shot)
        {
            var root = HudRoot(x);
            string size = Screen.width + "x" + Screen.height;
            if (root == null || root.panel == null) { L(x, "LAYOUT " + shot + " " + size + ": HUD document not found; layout not asserted"); return; }
            var els = new Dictionary<string, VisualElement>();
            foreach (var n in LayoutElements) els[n] = root.Q(n);
            if (els["cannon-cue-layer"] == null && x.cues != null && x.cues.hud != null && x.cues.hud.rootVisualElement != null)
                els["cannon-cue-layer"] = x.cues.hud.rootVisualElement.Q("cannon-cue-layer");
            L(x, "LAYOUT " + shot + " " + size + " panel=" + R(root.panel.visualTree.worldBound) + "  " +
                 string.Join("  ", LayoutElements.Select(n => n + "=" + (els[n] == null ? "absent" : (ShownDeep(els[n]) ? "shown" : "hidden") + R(els[n].worldBound)))));
            foreach (var pair in LayoutPairs)
            {
                var a = els[pair[0]]; var b = els[pair[1]];
                bool sa = ShownDeep(a), sb = ShownDeep(b);
                if (sa && sb && a.panel == b.panel)
                {
                    Check(x, !a.worldBound.Overlaps(b.worldBound), "layout " + shot + " " + size + ": " + pair[0] + " does not overlap " + pair[1], R(a.worldBound) + " vs " + R(b.worldBound));
                    x.layoutAsserted.Add(pair[0] + "@" + size);
                }
                else L(x, "  layout pair " + pair[0] + " / " + pair[1] + " not asserted (" + pair[0] + " shown=" + sa + ", " + pair[1] + " shown=" + sb + (sa && sb ? ", different panels" : "") + ")");
            }
        }

        static VisualElement HudRoot(Ctx x)
        {
            var doc = x.loopHud != null ? x.loopHud.GetComponent<UIDocument>() : null;
            return doc != null ? doc.rootVisualElement : null;
        }

        /// <summary>Shown on screen: this element and every ancestor displayed, visible and not transparent, with a real rect.</summary>
        static bool ShownDeep(VisualElement e)
        {
            if (e == null || e.panel == null) return false;
            for (var p = e; p != null; p = p.parent)
            {
                var rs = p.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.visibility == Visibility.Hidden || rs.opacity <= 0.01f) return false;
            }
            var r = e.worldBound;
            return !float.IsNaN(r.width) && !float.IsNaN(r.height) && r.width > 0.5f && r.height > 0.5f;
        }

        static string R(Rect r) =>
            "[x" + r.x.ToString("F0", Inv) + " y" + r.y.ToString("F0", Inv) + " w" + r.width.ToString("F0", Inv) + " h" + r.height.ToString("F0", Inv) + "]";

        static string Flat(string s) => (s ?? "").Replace("\r", "").Replace("\n", " \\n ");

        /// <summary>Text of the shown labels under a named HUD element (or why there is none).</summary>
        static string PanelText(Ctx x, string name)
        {
            var root = HudRoot(x);
            var e = root != null ? root.Q(name) : null;
            if (e == null) return "(" + name + " absent)";
            if (!ShownDeep(e)) return "(" + name + " hidden)";
            return string.Join(" | ", e.Query<Label>().ToList().Where(l => ShownDeep(l) && !string.IsNullOrEmpty(l.text)).Select(l => Flat(l.text)));
        }

        static string IntroText(Ctx x)
        {
            var root = HudRoot(x);
            var l = root != null ? root.Q<Label>("intro-text") : null;
            return l != null ? l.text ?? "" : "";
        }

        static string TrackerDesc(Ctx x)
        {
            var h = x.contracts;
            if (h == null) return "no contract host";
            return "tracker=" + h.TrackerState + " phase=" + h.Phase + " count=" + h.Count + " ui: " + PanelText(x, "contract-tracker");
        }

        static string ChipDesc(Ctx x) =>
            x.cues == null ? "no presenter" : string.Join(" | ", CannonCueBoard.Families.Select(f => CannonCueBoard.FamilyLabel(f) + "='" + x.cues.ChipTextFor(f) + "'"));

        static string CourseHudDesc(Ctx x)
        {
            if (x.courseHud == null) return "courseHud=none";
            x.courseHud.Refresh();
            return "hudTimer visible=" + x.courseHud.TimerVisible + " '" + x.courseHud.TimerText + "'";
        }

        static string SafeDescribe(Func<string> d)
        {
            if (d == null) return "";
            try { return d(); }
            catch (Exception e) { return "describe failed: " + e.GetType().Name + ": " + e.Message; }
        }
    }
}
