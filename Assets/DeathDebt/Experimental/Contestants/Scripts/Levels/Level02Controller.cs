using System.Collections;
using System.Collections.Generic;
using DeathDebt.Core.Health;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 — same-scene Level 02 lifecycle (one per experiment scene, next to the <see cref="ContestantDirector"/>).
    /// <para><b>Architecture.</b> Level 02 is minigame index 4 on the director's RUNTIME path copy, so the production run state machine
    /// plays it like any minigame (intro, live, resolve, one victory bank after it). Its geometry is an isolated root
    /// (<see cref="levelRoot"/>, ≈250 m from ART03) that is inactive until Level 02's intro and inactive again after a retry or for the
    /// Finale. This controller only:</para>
    /// <list type="number">
    /// <item>transitions: holds the intro, shows the card, moves the human and the LIVING contestants to the start pad (eliminated ones
    /// stay out), resets every module, switches the hazard world rules for an off-origin arena (no circular cull; geometry blocks shots);</item>
    /// <item>runs the phases from the objective clock: phase k = module k's hazards on and the previous gate open; the previous module
    /// goes quiet, then warns and collapses (DR-01);</item>
    /// <item>applies the pit rule (falling below the floors), keeps per-contestant progress (DR-08) and offers NPC perception data
    /// (observable sweeper arms and tumble cubes) and the cannon targeting region.</item>
    /// </list>
    /// Nothing here moves a contestant during play except the explicit transition/spawn placement and the optional non-lethal reset mode.
    /// </summary>
    [DefaultExecutionOrder(-45)]
    public partial class Level02Controller : MonoBehaviour
    {
        public Level02Config config;
        public ContestantDirector director;
        [Tooltip("TNC-NPC-005: stable course id used by the competition sequence (L02 = opening gauntlet, S2 = the new track).")]
        public string courseId = "L02";
        [Tooltip("Root of the Level 02 geometry (built by Death Debt ▸ TNC-NPC-003 ▸ Rebuild Level 02). Inactive outside Level 02.")]
        public GameObject levelRoot;
        [Tooltip("Generated level data (cannons, phase waves, final zone). The director plays a runtime COPY; the asset is never written at runtime.")]
        public DeathDebtLevelDefinition levelAsset;
        [Tooltip("Objects hidden while Level 02 is active (e.g. the ART03 tactical map, centred on the origin).")]
        public List<GameObject> hideDuringLevel02 = new List<GameObject>();

        /// <summary>Label of the final-area Control Zone marker the builder writes into the level asset (DR-08).</summary>
        public const string FinalMarkerLabel = "L02 Final Area";

        /// <summary>Gizmo settings for route nodes and module bounds (Edit Mode too).</summary>
        public static Level02Config GizmoConfig;

        // ---- runtime sequence ----
        readonly List<L02Module> sequence = new List<L02Module>();   // index 0 = start pad (if any), then the phases
        readonly List<float> phaseSeconds = new List<float>();
        int firstPhaseIndex;                                           // 1 with a start pad, 0 without (single module)
        public IReadOnlyList<L02Module> Sequence => sequence;
        public int PhaseCount => sequence.Count - firstPhaseIndex;
        public DeathDebtLevelDefinition RuntimeLevel { get; set; }
        public string LaunchDescription { get; private set; } = "";

        // ---- state ----
        public bool RootActive => levelRoot != null && levelRoot.activeSelf;
        public bool IsCurrentLevel => RuntimeLevel != null && director != null && director.run != null && director.run.CurrentMinigame == RuntimeLevel && !director.run.InFinale;
        public bool IsLive => IsCurrentLevel && director.run.State == RunState.Wave;
        public int Phase { get; private set; } = -1;                  // 0-based phase index, -1 before live
        public L02Module ActiveModule => Phase >= 0 && firstPhaseIndex + Phase < sequence.Count ? sequence[firstPhaseIndex + Phase] : null;
        public float LevelSeconds { get; private set; }
        public float PhaseRemaining { get; private set; }
        public bool InTransition { get; private set; }
        public int Transitions { get; private set; }
        public int TransitionedNpcs { get; private set; }
        public string LastTransitionReport { get; private set; } = "";
        public float FloorY => config != null ? config.levelOrigin.y : 0f;

        // DR-08 progress
        readonly Dictionary<string, L02Progress> progress = new Dictionary<string, L02Progress>();
        public IEnumerable<L02Progress> Progress => progress.Values;
        public float HumanFinalZoneSeconds { get; private set; }
        public int PitEliminations { get; private set; }
        public int PitResets { get; private set; }
        public int CollapseEliminations { get; private set; }

        // registry world rules (restored when leaving)
        bool savedRules;
        bool savedCull, savedBlocks;

        // collapse schedule
        struct PendingCollapse { public L02Module module; public float warnAt, collapseAt; public bool warned, done; }
        readonly List<PendingCollapse> collapses = new List<PendingCollapse>();

        // ---- NPC perception: observable moving hazards ----
        public struct ArmSegment { public Vector3 pivot, tip; public float centerY, halfHeight, radius; public Vector3 omega; public Object key; }
        public struct CubeThreat { public Vector3 pos, vel; public float halfSize; public Object key; }
        readonly List<ArmSegment> arms = new List<ArmSegment>();
        readonly List<CubeThreat> cubes = new List<CubeThreat>();
        public IReadOnlyList<ArmSegment> Arms => arms;
        public IReadOnlyList<CubeThreat> Cubes => cubes;
        /// <summary>TNC-NPC-006 GD-20/21: observable timed-hazard zones (H09 gates, H10 tiles) in non-Safe states, refreshed per frame.</summary>
        readonly List<DangerZone> zones = new List<DangerZone>();
        public IReadOnlyList<DangerZone> Zones => zones;

        /// <summary>Recovery placement / perception: penalty for standing at <paramref name="p"/> given the zones visible now.</summary>
        public float HazardZonePenalty(Vector3 p)
        {
            float pen = 0f;
            foreach (var z in zones)
            {
                if (!z.Contains(p, 0.6f)) continue;
                pen += z.state == DangerState.Hot ? 60f : z.state == DangerState.Imminent ? 45f : z.state == DangerState.Recovering ? 20f : 10f;
            }
            return pen;
        }
        readonly List<L02RouteNode> allNodes = new List<L02RouteNode>();
        public IReadOnlyList<L02RouteNode> AllNodes => allNodes;

        bool collapseLive = true;
        void OnValidate() { if (config != null) GizmoConfig = config; }
        void Awake() { if (config != null) GizmoConfig = config; }

        // =====================================================================================================
        // Sequence (built once in READY by the director, before the first run)

        /// <summary>Finds the module instances under the root in the configured order. Returns a problem text, or null.</summary>
        public string BuildSequence(L02LaunchMode mode, string singleModuleOverride = null)
        {
            sequence.Clear(); phaseSeconds.Clear(); allNodes.Clear();
            if (levelRoot == null || config == null) return "Level 02 root or config missing (run Death Debt ▸ TNC-NPC-003 ▸ Rebuild Level 02).";
            var instances = new Dictionary<string, L02Module>();
            L02Module pad = null;
            foreach (var m in levelRoot.GetComponentsInChildren<L02Module>(true))
            {
                m.Collect();
                if (m.isStartPad) pad = m;
                else instances[m.moduleId] = m;
            }
            var problems = new List<string>();
            if (mode == L02LaunchMode.SingleModule)
            {
                string want = string.IsNullOrEmpty(singleModuleOverride) ? config.singleModuleId : singleModuleOverride;
                if (!instances.TryGetValue(want, out var only)) return $"Single-module launch: no module '{want}' under the {courseId} root.";
                firstPhaseIndex = 0;
                sequence.Add(only);
                float secs = config.singleModuleSeconds > 0f ? config.singleModuleSeconds : 24f;
                foreach (var e in config.sequence) if (e != null && e.module != null && e.module.moduleId == only.moduleId && config.singleModuleSeconds <= 0f) secs = e.phaseSeconds;
                phaseSeconds.Add(secs);
                LaunchDescription = $"SINGLE MODULE {only.moduleId} {only.displayName} ({secs:0} s)";
            }
            else
            {
                firstPhaseIndex = pad != null ? 1 : 0;
                if (pad != null) sequence.Add(pad);
                foreach (var e in config.sequence)
                {
                    if (e == null || !e.enabled || e.module == null) continue;
                    if (!instances.TryGetValue(e.module.moduleId, out var inst)) { problems.Add($"module {e.module.moduleId} is enabled but not built (Rebuild Level 02)"); continue; }
                    sequence.Add(inst);
                    phaseSeconds.Add(e.phaseSeconds);
                }
                LaunchDescription = mode == L02LaunchMode.Level02Only ? "LEVEL 02 ONLY (development launch)" : "ART03 → LEVEL 02";
            }
            for (int i = 0; i < sequence.Count; i++) sequence[i].SequenceIndex = i;
            // Route order: breadth-first from the first module's nodes, so 'order' grows along the course.
            foreach (var m in sequence) foreach (var n in m.Nodes) if (n != null) { allNodes.Add(n); n.order = int.MaxValue; }
            var q = new Queue<L02RouteNode>();
            foreach (var n in sequence.Count > 0 ? sequence[0].Nodes : (IReadOnlyList<L02RouteNode>)new List<L02RouteNode>())
                if (n != null && (sequence[0].entryNodes.Count == 0 || sequence[0].entryNodes.Contains(n))) { n.order = 0; q.Enqueue(n); }
            while (q.Count > 0)
            {
                var n = q.Dequeue();
                foreach (var s in n.next) if (s != null && s.order > n.order + 1) { s.order = n.order + 1; q.Enqueue(s); }
            }
            foreach (var n in allNodes) if (n.order == int.MaxValue) n.order = 10000 + n.module.SequenceIndex * 100; // unreachable from the start (single module): module order
            return problems.Count > 0 ? string.Join("; ", problems) : null;
        }

        /// <summary>TNC-NPC-005: does this course's root hold a module with this id (single-module launches find their course)?</summary>
        public bool HasModule(string moduleId)
        {
            if (levelRoot == null || string.IsNullOrEmpty(moduleId)) return false;
            foreach (var m in levelRoot.GetComponentsInChildren<L02Module>(true)) if (m.moduleId == moduleId) return true;
            return false;
        }

        public float TotalPhaseSeconds { get { float t = 0f; foreach (var s in phaseSeconds) t += s; return t; } }
        public float PhaseSecondsAt(int phase) => phase >= 0 && phase < phaseSeconds.Count ? phaseSeconds[phase] : 0f;
        public L02Module PhaseModule(int phase) => phase >= 0 && firstPhaseIndex + phase < sequence.Count ? sequence[firstPhaseIndex + phase] : null;
        public L02Module LastModule => sequence.Count > 0 ? sequence[sequence.Count - 1] : null;

        /// <summary>The module a contestant at <paramref name="p"/> is in (null = none / outside).</summary>
        public L02Module ModuleAt(Vector3 p)
        {
            for (int i = sequence.Count - 1; i >= 0; i--) if (sequence[i].Contains(p)) return sequence[i];
            return null;
        }

        /// <summary>Observable: the furthest module a contestant may enter now (its entry gate is open). Start pad = 0.</summary>
        public int FrontierIndex
        {
            get
            {
                int f = 0;
                for (int i = 0; i + 1 < sequence.Count; i++) if (sequence[i].GateOpen) f = i + 1; else break;
                return f;
            }
        }

        // =====================================================================================================
        // Run events (called by the director)

        public void OnRunStateChanged(RunState s)
        {
            if (s == RunState.Intro && IsCurrentLevel) { if (!InTransition) StartCoroutine(Transition()); return; }
            if (s == RunState.Intro && director.run.InFinale && RootActive) { Deactivate("finale"); director.ReturnContestantsToArena("Finale: back to the ART03 arena"); return; }
            // TNC-NPC-005: the run moved on to another minigame while this course is still the world. Another course takes over in
            // its own transition (same frame as its activation, so nobody stands on a vanishing floor); an ART03 minigame means
            // back to the arena behind a stage card.
            if (s == RunState.Intro && RootActive && !IsCurrentLevel && !InTransition)
            {
                if (director.CurrentMinigameIsCourse) return;
                StartCoroutine(ExitToArena());
                return;
            }
            if (s == RunState.Ready && RootActive) Deactivate("ready");
            if (RootActive && s != RunState.Wave && s != RunState.Intro) StopAllHazards(); // resolve / results / defeat: the level goes quiet
            if (RootActive && IsCurrentLevel && (s == RunState.Defeat || s == RunState.Victory || s == RunState.Resolve)) { FinalizeProgress(); EndContinuous(s.ToString()); } // QA-N3-03
        }

        public void OnRestarted()
        {
            if (RootActive) Deactivate("restart");
        }

        IEnumerator Transition()
        {
            InTransition = true;
            var run = director.run;
            // Another presentation (a narrative beat) may hold the intro: wait for it, then hold ourselves.
            float guard = 0f;
            while (run.PresentationHeld && guard < 30f) { guard += Time.unscaledDeltaTime; yield return null; }
            bool held = run.HoldForPresentation();
            int alive = director.LivingNpcCount;
            bool fromArt03 = director.run.MinigameIndex > 0;
            string card = director.StageCardFor(this); // TNC-NPC-005: null = the NPC-004 baseline texts
            director.ShowTransitionCard(card ?? (fromArt03
                ? $"LEVEL 1 COMPLETE — {alive + 1} contestant{(alive == 0 ? "" : "s")} advance to LEVEL 2: MODULAR SURVIVAL"
                : $"LEVEL 2: MODULAR SURVIVAL — {LaunchDescription}"), config.transitionSeconds);
            float half = Mathf.Max(0.3f, config.transitionSeconds * 0.45f);
            float t = 0f;
            while (t < half) { t += Time.unscaledDeltaTime; yield return null; }
            director.DeactivateOtherCourses(this, "stage hand-off"); // TNC-NPC-005: the previous course goes away in the same frame
            Activate();
            TransitionedNpcs = director.TransferLivingTo(SpawnPositions(), FacingYaw());
            Transitions++;
            LastTransitionReport = $"transition #{Transitions}: human + {TransitionedNpcs} living NPCs moved to {sequence[0].moduleId}; eliminated stay out ({director.Roster.Count - TransitionedNpcs})";
            Debug.Log("[NPC003] " + LastTransitionReport);
            while (t < config.transitionSeconds) { t += Time.unscaledDeltaTime; yield return null; }
            if (held) run.ReleasePresentation();
            InTransition = false;
        }

        /// <summary>
        /// TNC-NPC-005: the course is complete and the next minigame is in the ART03 arena. Holds the intro countdown behind the
        /// stage card, switches this course off (hazards, cubes, atmosphere, rules) and returns the living contestants to the arena
        /// (eliminated ones stay out). The run state machine stays the only owner of progression.
        /// </summary>
        IEnumerator ExitToArena()
        {
            InTransition = true;
            var run = director.run;
            float guard = 0f;
            while (run.PresentationHeld && guard < 30f) { guard += Time.unscaledDeltaTime; yield return null; }
            bool held = run.HoldForPresentation();
            float secs = director.StageExitCardSeconds;
            director.ShowTransitionCard(director.StageCardForArena() ?? "BACK TO THE ARENA", secs);
            float half = Mathf.Max(0.3f, secs * 0.45f), t = 0f;
            while (t < half) { t += Time.unscaledDeltaTime; yield return null; }
            if (RootActive) Deactivate("stage complete → arena");
            director.ReturnContestantsToArena("");
            while (t < secs) { t += Time.unscaledDeltaTime; yield return null; }
            if (held) run.ReleasePresentation();
            InTransition = false;
        }

        /// <summary>TNC-NPC-005: the director switches this course off when another course takes over (stage hand-off).</summary>
        public void HandOff(string why) { if (RootActive) Deactivate(why); }

        List<Vector3> SpawnPositions()
        {
            var list = new List<Vector3>();
            var first = sequence.Count > 0 ? sequence[0] : null;
            if (first != null) foreach (var s in first.spawnPoints) if (s != null) list.Add(s.position);
            if (list.Count == 0 && first != null) list.Add(first.transform.TransformPoint(new Vector3(0f, 0.05f, 1.5f)));
            return list;
        }

        float FacingYaw() => sequence.Count > 0 ? sequence[0].transform.eulerAngles.y : 0f;

        void Activate()
        {
            if (levelRoot != null && !levelRoot.activeSelf) levelRoot.SetActive(true);
            foreach (var go in hideDuringLevel02) if (go != null) go.SetActive(false);
            var reg = director.registry;
            if (!savedRules)
            {
                savedCull = reg.cullAtArenaRadius;
                savedBlocks = reg.geometryBlocksHazards;
                savedRules = true;
            }
            ApplyAtmosphere(true);
            reg.cullAtArenaRadius = false;    // the circular-arena cull would end shots ≈13 m from the ORIGIN, i.e. at once here
            reg.geometryBlocksHazards = true; // cover and walls stop shots in the modules
            int seed = director.config.seed * 977 + Transitions * 31 + director.AttemptIndex;
            // QA-N3-04: modules that are not in this launch's sequence (single-module launch) are switched off entirely.
            foreach (var m in levelRoot.GetComponentsInChildren<L02Module>(true))
                if (m.gameObject.activeSelf != sequence.Contains(m)) m.gameObject.SetActive(sequence.Contains(m));
            foreach (var m in sequence) { m.Collect(); m.ResetModule(seed + m.SequenceIndex); ApplyTuning(m); }
            collapses.Clear();
            Phase = -1;
            LevelSeconds = 0f;
            progress.Clear();
            HumanFinalZoneSeconds = 0f;
            PitEliminations = PitResets = CollapseEliminations = LethalPitEliminations = 0;
            lastFallAt.Clear();
            PerimeterFalls = 0;
            ResetContinuous(); // TNC-NPC-006 Addendum 01
        }

        void ApplyTuning(L02Module m)
        {
            foreach (var assist in m.GetComponentsInChildren<L02RampTumbleAssist>(true)) assist.Apply(config); // TNC-NPC-004 GD-06
            foreach (var p in m.Pieces)
            {
                if (p is CourseRotator r) { if (!baseSweep.ContainsKey(r)) baseSweep[r] = r.degreesPerSecond; r.degreesPerSecond = baseSweep[r] * config.sweeperSpeedScale; }
                else if (p is CourseLinearMover mv) { if (!basePeriod.ContainsKey(mv)) basePeriod[mv] = mv.period; mv.period = basePeriod[mv] * config.platformPeriodScale; }
                else if (p is CourseTumblerSpawner sp)
                {
                    if (!baseInterval.ContainsKey(sp)) baseInterval[sp] = sp.interval;
                    sp.interval = baseInterval[sp] * config.dispenserIntervalScale;
                    sp.cubeLifetime = config.cubeLifetimeSeconds; // TNC-NPC-004 GD-07: from release, wherever the cube is
                }
            }
        }
        readonly Dictionary<CourseRotator, float> baseSweep = new Dictionary<CourseRotator, float>();
        readonly Dictionary<CourseLinearMover, float> basePeriod = new Dictionary<CourseLinearMover, float>();
        readonly Dictionary<CourseTumblerSpawner, float> baseInterval = new Dictionary<CourseTumblerSpawner, float>();

        void Deactivate(string why)
        {
            StopAllHazards();
            foreach (var m in sequence) if (m != null) m.ResetModule(0);
            if (levelRoot != null) levelRoot.SetActive(false);
            foreach (var go in hideDuringLevel02) if (go != null) go.SetActive(true);
            if (savedRules && director.registry != null)
            {
                director.registry.cullAtArenaRadius = savedCull;
                director.registry.geometryBlocksHazards = savedBlocks;
                savedRules = false;
            }
            ApplyAtmosphere(false);
            EndContinuous("deactivated: " + why);
            Phase = -1;
            collapses.Clear();
            arms.Clear(); cubes.Clear(); zones.Clear();
            Debug.Log($"[NPC003] Level 02 deactivated ({why}); ART03 world rules restored.");
        }

        // ---- atmosphere (runtime-only RenderSettings / camera changes, restored on leaving) ----
        bool atmoSaved, savedFog;
        Color savedFogColor; float savedFogStart, savedFogEnd;
        Color savedAmbient, savedBg;
        float savedFar;
        CameraClearFlags savedClear;
        Camera atmoCam;

        void ApplyAtmosphere(bool on)
        {
            if (on)
            {
                atmoCam = director.human != null && director.human.cameraRig != null ? director.human.cameraRig.GetComponentInChildren<Camera>() : Camera.main;
                if (!atmoSaved)
                {
                    savedFog = RenderSettings.fog; savedAmbient = RenderSettings.ambientLight;
                    savedFogColor = RenderSettings.fogColor; savedFogStart = RenderSettings.fogStartDistance; savedFogEnd = RenderSettings.fogEndDistance;
                    if (atmoCam != null) { savedBg = atmoCam.backgroundColor; savedFar = atmoCam.farClipPlane; savedClear = atmoCam.clearFlags; }
                    atmoSaved = true;
                }
                if (config.disableFog) RenderSettings.fog = false;
                else if (config.fogEnd > 0f) // TNC-NPC-004 GD-10: Level 02's own dark fog (restored with the rest on leaving)
                {
                    RenderSettings.fog = true; RenderSettings.fogColor = config.fogColor;
                    RenderSettings.fogStartDistance = config.fogStart; RenderSettings.fogEndDistance = config.fogEnd;
                }
                RenderSettings.ambientLight = config.ambientColor;
                if (config.sunIntensity >= 0f && levelRoot != null) // TNC-NPC-004 GD-10 (Level 02's own light lives under its root)
                    foreach (var l in levelRoot.GetComponentsInChildren<Light>(true)) if (l.type == LightType.Directional) l.intensity = config.sunIntensity;
                if (atmoCam != null) { atmoCam.clearFlags = CameraClearFlags.SolidColor; atmoCam.backgroundColor = config.skyColor; atmoCam.farClipPlane = Mathf.Max(atmoCam.farClipPlane, config.cameraFarClip); }
                TncStyleMode.ApplyCourseAtmosphere(atmoCam); // TNC-NPC-007: game-show studio atmosphere (no-op in Gritty mode)
            }
            else if (atmoSaved)
            {
                RenderSettings.fog = savedFog; RenderSettings.ambientLight = savedAmbient;
                RenderSettings.fogColor = savedFogColor; RenderSettings.fogStartDistance = savedFogStart; RenderSettings.fogEndDistance = savedFogEnd;
                if (atmoCam != null) { atmoCam.backgroundColor = savedBg; atmoCam.farClipPlane = savedFar; atmoCam.clearFlags = savedClear; }
                atmoSaved = false;
            }
        }

        void StopAllHazards()
        {
            foreach (var m in sequence) if (m != null) m.SetHazardsActive(false, includeMovers: true);
        }

        // =====================================================================================================
        // Per frame

        void Update()
        {
            if (config != null) GizmoConfig = config;
            if (!RootActive || director == null || !director.IsReady) return;
            var run = director.run;
            RefreshThreats();
            if (IsLive && run.Objective != null)
            {
                if (Free)
                {
                    // TNC-NPC-006 Addendum 01: this controller owns the stage clock (the external objective has none) and the
                    // continuous lifecycle (no synchronized phases).
                    LevelSeconds += Time.deltaTime;
                    TickProgress(Time.deltaTime);
                    TickContinuous(Time.deltaTime);
                }
                else
                {
                    LevelSeconds = (float)run.Objective.Elapsed;
                    TickPhases(LevelSeconds);
                    TickProgress(Time.deltaTime);
                    SampleFlow(Time.deltaTime); // EXP-A comparison metrics (forced gate waiting, clustering)
                }
            }
            bool live = IsLive;
            if (live != collapseLive) { collapseLive = live; foreach (var m in sequence) if (m != null) m.SetCollapsePaused(!live); }
            if (live) TickCollapses();                   // frozen outside live play: nothing collapses after an outcome (QA J-C)
            if (live) TickDoorContacts();                // TNC-NPC-006 Addendum 01: doors see every contestant (config.doorContactAssist)
            TickPit(run);
        }

        void TickPhases(float t)
        {
            int phase = 0;
            float start = 0f;
            for (int i = 0; i < phaseSeconds.Count; i++)
            {
                if (t < start + phaseSeconds[i] || i == phaseSeconds.Count - 1) { phase = i; break; }
                start += phaseSeconds[i];
            }
            PhaseRemaining = Mathf.Max(0f, start + PhaseSecondsAt(phase) - t);
            while (Phase < phase) EnterPhase(Phase + 1);
        }

        void EnterPhase(int phase)
        {
            Phase = phase;
            var mod = PhaseModule(phase);
            int idx = firstPhaseIndex + phase;
            var prev = idx > 0 ? sequence[idx - 1] : null;
            if (prev != null)
            {
                prev.SetHazardsActive(false, false, config.sweepersRunUntilCollapse);
                prev.OpenGate();
                if (config.collapseEnabled && prev.collapses)
                {
                    float now = Time.time;
                    collapses.Add(new PendingCollapse { module = prev, warnAt = now + config.exitGraceSeconds, collapseAt = now + config.exitGraceSeconds + config.warningSeconds + prev.collapseWaveSeconds + 0.1f });
                }
            }
            if (mod != null) mod.SetHazardsActive(true);
            director.Announce(mod != null ? $"MODULE {phase + 1}/{PhaseCount}: {mod.displayName.ToUpperInvariant()} — {(prev != null ? "GATE OPEN, ADVANCE!" : "GO!")}" : "", 3f, PresentationScope.Race); // A04: race-scoped
            Debug.Log($"[NPC003] Phase {phase + 1}/{PhaseCount} {mod?.moduleId} at level t={LevelSeconds:0.0}s");
        }

        void TickCollapses()
        {
            for (int i = 0; i < collapses.Count; i++)
            {
                var c = collapses[i];
                if (c.done || c.module == null) continue;
                if (!c.warned && Time.time >= c.warnAt)
                {
                    c.warned = true;
                    c.module.BeginCollapseWarning(config.warningSeconds);
                    director.Announce($"{c.module.displayName.ToUpperInvariant()} IS COLLAPSING — GET OUT!", config.warningSeconds, PresentationScope.Race); // A04: race-scoped
                }
                if (c.warned && Time.time >= c.collapseAt)
                {
                    c.done = true;
                    c.module.Collapse();
                    c.module.RaiseBarrierBehind();
                }
                collapses[i] = c;
            }
        }

        /// <summary>The pit rule: below the floors = in the pit. Lethal in live play (DR-01 default) or a non-lethal reset; outside live play always a reset.</summary>
        void TickPit(RunStateMachine run)
        {
            float killY = FloorY - config.pitDepth;
            bool live = IsLive;
            bool lethal = live && config.collapseConsequence == CollapseConsequence.Lethal;
            // Human
            var human = director.human;
            if (human != null && director.humanHealth.IsDefeated && human.transform.position.y < killY - 25f)
                human.Teleport(new Vector3(human.transform.position.x, killY - 25f, human.transform.position.z), human.Yaw); // no endless fall under the results
            if (!live && run.State != RunState.Intro) return; // after an outcome nothing is eliminated or moved by the pit rule
            if (human != null && !director.humanHealth.IsDefeated && human.transform.position.y < killY)
            {
                var hp = human.transform.position;
                var rule = RuleFor(hp, live, lethal, out var mod);
                bool qaImmortal = director.config.qaHumanInvulnerable; // QA-only scripted evidence (journey probe runtime copy): never set for players
                if (rule == PerimeterRule.Lethal && qaImmortal)
                {
                    // TNC-A7 QA: the scripted invulnerable human is put back on the first standing module (no elimination), so path /
                    // presentation journeys do not depend on the autopilot's jumping. Logged as a pit reset.
                    PitResets++; var qm = QaStandingModule(mod ?? ModuleBelow(hp)); var to = qm != null && qm.spawnPoints.Count > 0 ? qm.spawnPoints[Random.Range(0, qm.spawnPoints.Count)].position : ResetPoint();
                    director.ResetHumanTo(to, FacingYaw()); RaiseFell(null, hp, PerimeterRule.ResetOnly, qm, false, 0, to);
                }
                else if (rule == PerimeterRule.Lethal)
                {
                    PitEliminations++;
                    director.HumanFell(PitName(hp));
                    RaiseFell(null, hp, rule, ModuleBelow(hp), true, 0, hp);
                }
                else if (rule == PerimeterRule.DamageAndReset)
                {
                    PerimeterFalls++;
                    var cause = "Fell off the edge — " + mod.displayName;
                    int edgeDmg = qaImmortal ? 0 : EdgeDamage(mod);
                    director.humanHealth.ApplyPenaltyDamage(edgeDmg, cause,
                        new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
                    director.AddFeed($"YOU fell off {mod.displayName} (−{edgeDmg} HP)");
                    var to = hp;
                    if (!director.humanHealth.IsDefeated) { to = ResetPoint(mod, hp, null); director.ResetHumanTo(to, FacingYaw()); }
                    RaiseFell(null, hp, rule, mod, director.humanHealth.IsDefeated, edgeDmg, to);
                }
                else { PitResets++; var to = ResetPoint(mod, hp, null); director.ResetHumanTo(to, FacingYaw()); RaiseFell(null, hp, rule, mod, false, 0, to); }
            }
            foreach (var a in director.Roster)
            {
                if (!a.Alive || a.transform.position.y >= killY) continue;
                // A ragdolled body's root stays put; the hips tell where the body is.
                var rule = RuleFor(a.transform.position, live, lethal, out var mod);
                if (rule == PerimeterRule.Lethal)
                {
                    PitEliminations++;
                    var m = PitName(a.transform.position);
                    if (m.Contains("collapsed")) CollapseEliminations++;
                    if (m.StartsWith(L02LethalPit.CausePrefix)) LethalPitEliminations++;
                    a.Eliminate("Fell into the pit" + (m.Length > 0 ? " — " + m : ""), a.transform.position, false);
                    RaiseFell(a, a.transform.position, rule, ModuleBelow(a.transform.position), true, 0, a.transform.position);
                }
                else if (rule == PerimeterRule.DamageAndReset)
                {
                    PerimeterFalls++;
                    int edgeDmg = EdgeDamage(mod);
                    a.ApplyPerimeterFall(edgeDmg, "Fell off the edge — " + mod.displayName,
                        new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false }, out bool died);
                    var ap = a.transform.position; var to = ap;
                    if (!died) { to = ResetPoint(mod, ap, a); if (a.Brain != null) a.Brain.NoteFallReset(); a.TransferTo(to, FacingYaw()); }
                    RaiseFell(a, ap, rule, mod, died, edgeDmg, to);
                }
                else { PitResets++; var ap = a.transform.position; var to = ResetPoint(mod, ap, a); if (a.Brain != null) a.Brain.NoteFallReset(); a.TransferTo(to, FacingYaw()); RaiseFell(a, ap, rule, mod, false, 0, to); }
            }
            // Ragdolled bodies that fell: the reaction moves the root under the body on get-up; a body far below is eliminated by the
            // root test above after the get-up, or by the watchdog reset placing it there. Nothing is teleported up silently.
        }

        /// <summary>TNC-NPC-006 GD-16/19: one fall below the floors (human: agent null), after the rule was applied. Diagnostics only.</summary>
        public struct FallEvent { public ContestantAgent agent; public Vector3 position; public PerimeterRule rule; public L02Module module; public bool died; public int damage; public Vector3 resetTo; }
        public static event System.Action<Level02Controller, FallEvent> Fell;
        void RaiseFell(ContestantAgent a, Vector3 p, PerimeterRule rule, L02Module m, bool died, int dmg, Vector3 resetTo) =>
            Fell?.Invoke(this, new FallEvent { agent = a, position = p, rule = rule, module = m, died = died, damage = dmg, resetTo = resetTo });

        /// <summary>TNC-NPC-006: health lost for an edge fall off <paramref name="m"/> (its own value, or the ordinary-edge value when it inherits).</summary>
        public int EdgeDamage(L02Module m) => m == null ? config.ordinaryEdgeDamage : m.perimeterRule == PerimeterRule.InheritLevel ? config.ordinaryEdgeDamage : m.perimeterDamage;

        /// <summary>TNC-NPC-006: what a lethal fall at <paramref name="p"/> was (a marked lethal pit, else the module / collapsed floor below).</summary>
        string PitName(Vector3 p)
        {
            var pit = L02LethalPit.Find(p, levelRoot);
            if (pit != null) return L02LethalPit.CausePrefix + " " + pit.displayName;
            var below = ModuleBelow(p);
            if (Pursuit && IsLive && below != null && below.Collapsed) { MissedEscapes++; return "MISSED ESCAPE — " + below.displayName + " (collapsed floor)"; }
            return ModuleNameBelow(p);
        }
        public int LethalPitEliminations { get; private set; }

        string ModuleNameBelow(Vector3 p)
        {
            foreach (var m in sequence)
            {
                var l = m.transform.InverseTransformPoint(p);
                if (l.z >= 0f && l.z <= m.length) return m.displayName + (m.Collapsed ? " (collapsed floor)" : "");
            }
            return "";
        }

        /// <summary>
        /// TNC-NPC-005: the rule for a body below the floors at <paramref name="p"/>. A module's own perimeter rule applies to falls
        /// off its (uncollapsed) edge in live play; everything else keeps the level's NPC-003 pit rule.
        /// </summary>
        PerimeterRule RuleFor(Vector3 p, bool live, bool levelLethal, out L02Module mod)
        {
            mod = ModuleBelow(p);
            // TNC-NPC-006 GD-16: a clearly marked lethal pit eliminates; an ordinary edge follows the module's rule, or the level's
            // ordinary-edge rule when the module inherits; collapsed floors keep the level's NPC-003 rule (below).
            if (live && L02LethalPit.Find(p, levelRoot) != null) return PerimeterRule.Lethal;
            // Addendum 01 GD-23 (provisional rule, decision log): in Pursuit a fall into a collapsed / collapsing module is a MISSED ESCAPE
            // — no legitimate recovery point remains (behind = gone, ahead = forward progression), so it eliminates.
            if (live && Pursuit && mod != null && mod.Collapsed) return PerimeterRule.Lethal;
            if (live && mod != null && !mod.Collapsed)
            {
                var r = mod.perimeterRule == PerimeterRule.InheritLevel ? config.ordinaryEdgeRule : mod.perimeterRule;
                if (r != PerimeterRule.InheritLevel) return r;
            }
            mod = null;
            return levelLethal ? PerimeterRule.Lethal : PerimeterRule.ResetOnly;
        }

        /// <summary>The module whose z-range is under <paramref name="p"/>; a body that flew past a module's end while falling
        /// (an edge fall carries on forward) belongs to the nearest module within 4 m (J4: a far-edge fall was judged by the level rule).</summary>
        L02Module ModuleBelow(Vector3 p)
        {
            L02Module best = null; float bestD = 4f;
            foreach (var m in sequence)
            {
                if (m == null) continue;
                var l = m.transform.InverseTransformPoint(p);
                if (l.z >= 0f && l.z <= m.length) return m;
                float d = l.z < 0f ? -l.z : l.z - m.length;
                if (d < bestD) { bestD = d; best = m; }
            }
            return best;
        }

        public int PerimeterFalls { get; private set; }

        readonly Dictionary<Object, float> lastFallAt = new Dictionary<Object, float>();
        public int SafePlacements { get; private set; }
        public int RepeatFallPlacements { get; private set; }

        /// <summary>A re-entry point of <paramref name="m"/> (its spawn points), else the active module's.</summary>
        /// <summary>TNC-A7 QA: the first module at or after <paramref name="m"/> whose floor still stands.</summary>
        L02Module QaStandingModule(L02Module m)
        {
            int i = m != null ? sequence.IndexOf(m) : 0; if (i < 0) i = 0;
            for (; i < sequence.Count; i++) if (sequence[i] != null && !sequence[i].Collapsed) return sequence[i];
            return m;
        }

        Vector3 ResetPoint(L02Module m, Vector3 fallPos, Object who)
        {
            // J6: a fall from a module the competition has already left (its phase is over) resets to the ACTIVE module, never back
            // onto a floor that is about to collapse.
            var act = ActiveModule;
            if (!Free && m != null && act != null && m.SequenceIndex < act.SequenceIndex) m = act; // Timed Gates only (Free: never forward)
            if (Free && (m == null || m.spawnPoints.Count == 0)) m = FreeFallbackModule(fallPos);
            if (m == null || m.spawnPoints.Count == 0) return ResetPoint();
            if (!config.safeRecoveryPlacement)
            {
                var s = m.spawnPoints[Random.Range(0, m.spawnPoints.Count)];
                return s != null ? s.position : ResetPoint();
            }
            // TNC-NPC-006 GD-16/19: a safe re-entry point (valid floor, clear of contestants / sweeper arms / hot hazard zones,
            // never ahead of the fall when a point behind exists, edge clearance weighted up after a repeated fall).
            var key = who != null ? who : (Object)director.human;
            bool repeat = key != null && lastFallAt.TryGetValue(key, out var lf) && Time.time - lf < 10f;
            if (key != null) lastFallAt[key] = Time.time;
            if (repeat) RepeatFallPlacements++;
            float fallZ = m.transform.InverseTransformPoint(fallPos).z;
            bool anyBehind = false;
            foreach (var sp in m.spawnPoints) if (sp != null && m.transform.InverseTransformPoint(sp.position).z <= fallZ + 1f) { anyBehind = true; break; }
            Vector3 best = Vector3.zero; float bestScore = float.NegativeInfinity; bool found = false;
            foreach (var sp in m.spawnPoints)
            {
                if (sp == null) continue;
                var p = sp.position;
                float score = RecoveryScore(p, repeat, who);
                if (anyBehind && m.transform.InverseTransformPoint(p).z > fallZ + 1f) score -= 50f; // no forward progression
                score += Random.value * 0.05f;
                if (score > bestScore) { bestScore = score; best = p; found = true; }
            }
            if (!found) return ResetPoint();
            SafePlacements++;
            return best;
        }

        /// <summary>Higher = safer: floor under the point, room from other contestants, distance from every sweeper arm now and over the
        /// next second (observed angular speed), outside hot / warning hazard zones, and (after a repeated fall) edge clearance.</summary>
        public float RecoveryScore(Vector3 p, bool repeat, Object who)
        {
            float score = 0f;
            if (!director.GroundBelow(p + Vector3.up * 0.6f, 1.6f, out var floor)) score -= 100f;
            else if (floor != null && (floor.IsWarning || floor.IsCollapsed)) score -= 40f;
            float near = 99f;
            var selfPos = who is Component c ? c.transform.position : (director.human != null ? director.human.transform.position : p);
            foreach (var o in director.LivingPositions)
            {
                if ((o - selfPos).sqrMagnitude < 0.01f) continue; // the contestant being placed
                var d = o - p; d.y = 0f; near = Mathf.Min(near, d.magnitude);
            }
            if (near < 1.2f) score -= (1.2f - near) * 20f;
            foreach (var arm in arms)
            {
                var rel = p - arm.pivot; rel.y = 0f;
                float r = rel.magnitude;
                float reach = new Vector2(arm.tip.x - arm.pivot.x, arm.tip.z - arm.pivot.z).magnitude;
                if (r > reach + 0.8f) continue;
                float armB = Mathf.Atan2(arm.tip.x - arm.pivot.x, arm.tip.z - arm.pivot.z) * Mathf.Rad2Deg;
                float selfB = Mathf.Atan2(rel.x, rel.z) * Mathf.Rad2Deg;
                float w = arm.omega.y * Mathf.Rad2Deg;
                float gap = Mathf.Abs(Mathf.DeltaAngle(armB, selfB));
                // seconds until this arm sweeps the point (99 when stopped and clear)
                float ahead = Mathf.Abs(w) > 1f ? Mathf.Repeat(Mathf.Sign(w) * Mathf.DeltaAngle(armB, selfB), 360f) / Mathf.Abs(w) : (gap < 15f ? 0f : 99f);
                if (gap < 20f || ahead < 1.2f) score -= 30f * (1f - Mathf.Clamp01(ahead / 1.2f)) + (gap < 20f ? 20f : 0f);
            }
            score -= HazardZonePenalty(p);
            if (repeat)
            {
                int supported = 0;
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI / 4f;
                    var q = p + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 1.6f;
                    if (director.GroundBelow(q + Vector3.up * 0.6f, 1.6f, out _)) supported++;
                }
                score += supported * 2f;
            }
            return score;
        }

        Vector3 ResetPoint()
        {
            var m = ActiveModule ?? (sequence.Count > 0 ? sequence[0] : null);
            if (m == null) return transform.position;
            if (m.spawnPoints.Count > 0)
            {
                var s = m.spawnPoints[Random.Range(0, m.spawnPoints.Count)];
                if (s != null) return s.position;
            }
            return m.transform.TransformPoint(new Vector3(0f, 0.1f, 1.5f));
        }

        // =====================================================================================================
        // DR-08 progress

        void TickProgress(float dt)
        {
            Track("YOU", director.human.transform.position, !director.humanHealth.IsDefeated, dt, true);
            foreach (var a in director.Roster) if (a.InRoster) Track(a.DisplayName, a.transform.position, a.Alive, dt, false);
        }

        void Track(string who, Vector3 pos, bool alive, float dt, bool isHuman)
        {
            if (!progress.TryGetValue(who, out var p))
            {
                p = new L02Progress { who = who, enteredAt = new float[sequence.Count] };
                for (int i = 0; i < p.enteredAt.Length; i++) p.enteredAt[i] = -1f;
                progress[who] = p;
            }
            if (!alive) { if (string.IsNullOrEmpty(p.endState) || p.endState == "alive") p.endState = $"eliminated at {LevelSeconds:0.0}s"; return; } // QA-N3-03
            var m = ModuleAt(pos);
            if (m != null && m.SequenceIndex >= 0 && m.SequenceIndex < p.enteredAt.Length)
            {
                if (p.enteredAt[m.SequenceIndex] < 0f) p.enteredAt[m.SequenceIndex] = LevelSeconds;
                p.furthestModule = Mathf.Max(p.furthestModule, m.SequenceIndex);
            }
            var last = LastModule;
            if (last != null && last.InFinalZone(pos))
            {
                p.finalZoneSeconds += dt;
                if (isHuman) HumanFinalZoneSeconds += dt;
            }
            p.endState = "alive";
        }

        /// <summary>Records the end state of everyone tracked (the outcome stops live tracking, so the last frame is written here).</summary>
        void FinalizeProgress()
        {
            if (progress.TryGetValue("YOU", out var you) && director.humanHealth.IsDefeated) you.endState = $"defeated at {LevelSeconds:0.0}s";
            foreach (var a in director.Roster)
                if (a.InRoster && !a.Alive && progress.TryGetValue(a.DisplayName, out var p) && (p.endState == "alive" || p.endState == "")) p.endState = $"eliminated at {LevelSeconds:0.0}s";
        }

        /// <summary>One line per contestant: furthest module, entry times, final-area seconds (evidence / metrics).</summary>
        public string ProgressReport()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("who | furthest | entered (s) per module | final-area s | end\n");
            foreach (var p in progress.Values)
            {
                sb.Append(p.who).Append(" | ").Append(p.furthestModule >= 0 && p.furthestModule < sequence.Count ? sequence[p.furthestModule].moduleId : "-").Append(" | ");
                for (int i = 0; i < p.enteredAt.Length; i++) sb.Append(p.enteredAt[i] < 0f ? "-" : p.enteredAt[i].ToString("0.0")).Append(i + 1 < p.enteredAt.Length ? "," : "");
                sb.Append(" | ").Append(p.finalZoneSeconds.ToString("0.0")).Append(" | ").Append(p.endState).Append('\n');
            }
            return sb.ToString();
        }

        // =====================================================================================================
        // Targeting region and NPC perception

        /// <summary>
        /// Cannon target filter while Level 02 is live: contestants inside the active phase module. With 'quiet old modules' anyone still
        /// in an earlier module is not targeted by the new phase (they only have the collapse to beat). Off: anyone in the level.
        /// </summary>
        public bool InTargetRegion(Vector3 p)
        {
            var m = ActiveModule;
            if (m == null) return true;
            if (m.Contains(p)) return true;
            if (!config.quietOldModules) return true;
            var at = ModuleAt(p);
            return at != null && at.SequenceIndex > m.SequenceIndex; // somebody ahead (should not happen: gates) is fair game
        }

        void RefreshThreats()
        {
            arms.Clear();
            cubes.Clear();
            zones.Clear();
            foreach (var m in sequence)
            {
                if (m == null) continue;
                foreach (var p in m.Pieces)
                {
                    if (m.HazardsActive && CourseHazardPerception.IsTimedHazard(p)) { CourseHazardPerception.Collect(p, zones); continue; } // TNC-NPC-006
                    // TNC-NPC-005: a sweeper still turning in a finished module (sweepersRunUntilCollapse) stays a perceived threat.
                    if (!m.HazardsActive && !(p is CourseRotator && p.PieceActive && !m.Collapsed)) continue;
                    if (p is CourseRotator r && r.isActiveAndEnabled)
                    {
                        Vector3 pivot = r.transform.position;
                        Vector3 axis = r.transform.TransformDirection(r.localAxis.sqrMagnitude > 1e-8f ? r.localAxis.normalized : Vector3.up);
                        Vector3 omega = axis * (r.SignedDegreesPerSecond * Mathf.Deg2Rad);
                        foreach (var c in r.GetComponentsInChildren<Collider>())
                        {
                            if (c == null || c.isTrigger || !c.enabled) continue;
                            var b = c.bounds;
                            // The arm collider runs from near the hub to the tip, so its bounds centre is half way out along the arm.
                            var mid = b.center - pivot; mid.y = 0f;
                            if (mid.sqrMagnitude < 0.04f) continue; // a centred collider (hub post)
                            var tip = pivot + mid * 2f;
                            arms.Add(new ArmSegment { pivot = pivot, tip = tip, centerY = b.center.y, halfHeight = b.extents.y, radius = 0.35f, omega = omega, key = c });
                        }
                    }
                    else if (p is CourseTumblerSpawner sp && sp.isActiveAndEnabled)
                    {
                        foreach (var cube in sp.GetComponentsInChildren<CourseTumbleCube>())
                        {
                            if (cube == null || !cube.gameObject.activeInHierarchy) continue;
                            var rb = cube.GetComponent<Rigidbody>();
                            var col = cube.GetComponent<Collider>();
                            float half = col != null ? Mathf.Max(col.bounds.extents.x, col.bounds.extents.z) : 1.5f;
                            cubes.Add(new CubeThreat { pos = cube.transform.position, vel = rb != null ? rb.linearVelocity : Vector3.zero, halfSize = half, key = cube });
                        }
                    }
                }
            }
        }
    }
}
