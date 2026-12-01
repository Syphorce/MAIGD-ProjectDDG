using System;
using System.Collections;
using System.Collections.Generic;
using DeathDebt.Core.Health;
using DeathDebt.Core.Objectives;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-001 — Autonomous Contestant Survival Experiment controller (one per experiment scene; never in production scenes).
    /// Everything it changes in shared systems goes through opt-in seams that are null/off elsewhere:
    /// <list type="bullet">
    /// <item><see cref="HazardRegistry.ContactRouter"/>: a hazard contact goes to the contestant it touched (the human's path is the
    /// original <see cref="HazardRegistry.HitHandler"/> = <see cref="PlayerHealth.TryHit"/>).</item>
    /// <item><see cref="HazardSpawner.TargetSelector"/>: each shot picks ONE living target at warning start (human weight 3, NPC 1,
    /// TEMP); the telegraph, the launch and any homing all use it. A target eliminated before or during the shot is NOT replaced:
    /// the shot flies at that contestant's last living position (bounded, truthful to the warning).</item>
    /// <item><see cref="ObjectiveWorld.ExtraParticipants"/>: living NPCs take part in Collection and Area Control (attributed once).</item>
    /// <item><see cref="Core.Run.RunSession.VictoryShareResolver"/>: the victory bank pays the human an equal survivor share.</item>
    /// </list>
    /// The human-only systems (shop, cards, chest, Contracts, wallet, profile) are untouched; NPCs have their own motor instances.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public partial class ContestantDirector : MonoBehaviour
    {
        [Header("Experiment (TNC-NPC-001)")]
        public ContestantExperimentConfig config;
        [Tooltip("Movement profile NPCs share (read-only). The experiment uses Movement_V1, the same profile as the human here.")]
        public MovementFeelProfile npcMovement;
        public CharacterVariationLibrary library;
        [Tooltip("Visible body height (m) of NPC characters; the human rig uses 2.0.")]
        public float characterHeight = 2.0f;

        [Header("Scene wiring")]
        public RunStateMachine run;
        public HazardRegistry registry;
        public HazardSpawner spawner;
        public PlayerHealth humanHealth;
        public FirstPersonPlayerMotor human;
        public ObjectiveWorld objectives;
        public RestartController restart;
        public PlayerCharacterRig humanRig;
        public Transform npcRoot;
        [Header("TNC-NPC-003 Level 02 (same scene)")]
        [Tooltip("The Level 02 controller (same object). Null or its config's Enable Level 02 off = the CP3 experiment unchanged.")]
        public Level02Controller level02;
        [Header("TNC-NPC-005 competition sequence (same scene)")]
        [Tooltip("Every modular course in the scene (the opening gauntlet = level02 is included automatically). Found by courseId.")]
        public List<Level02Controller> courses = new List<Level02Controller>();
        [Tooltip("Stage order + launch. Null, or launch = NPC-004 Baseline: the unchanged NPC-003/004 path (ART03 then Level 02).")]
        public CompetitionSequenceConfig sequenceConfig;
        [Header("TNC-NPC-004 individual competition (same object)")]
        [Tooltip("Individual Collection / relocating Area Control + the x5 earnings. Null = the NPC-003 shared objectives and economy.")]
        public CompetitiveObjectives competition;

        // ---- roster ----
        readonly List<ContestantAgent> pool = new List<ContestantAgent>();
        readonly List<ContestantAgent> roster = new List<ContestantAgent>();
        readonly List<Transform> livingNpcTransforms = new List<Transform>();
        readonly List<Vector3> livingPositions = new List<Vector3>();
        readonly HashSet<Collider> contestantColliders = new HashSet<Collider>();
        readonly Dictionary<FirstPersonPlayerMotor, ContestantAgent> byMotor = new Dictionary<FirstPersonPlayerMotor, ContestantAgent>();
        int builtSeed = int.MinValue;
        int rosterPopulation;
        bool pendingFullReset;
        bool ready;
        System.Random targetRng;
        int attemptIndex;

        public IReadOnlyList<ContestantAgent> Pool => pool;
        public IReadOnlyList<ContestantAgent> Roster => roster;
        public int LivingNpcCount { get { int n = 0; foreach (var a in roster) if (a.Alive) n++; return n; } }
        public int LivingContestants => LivingNpcCount + (humanHealth != null && !humanHealth.IsDefeated ? 1 : 0);
        /// <summary>Contestants at the start of the current attempt, human included.</summary>
        public int AttemptPopulation { get; private set; } = 1;
        public int ConfiguredPopulation => rosterPopulation;
        public bool IsReady => ready;
        public CharacterLook HumanLook { get; private set; }

        // ---- brain services ----
        public bool BrainsActive => ready && run != null && (run.State == RunState.Intro && !LabLaunch || run.State == RunState.Wave) && !run.PresentationHeld && Time.timeScale > 0f;
        /// <summary>TNC-NPC-006: a single-module launch of a dev-only lab course. Everybody waits for the module to go LIVE (its timed
        /// hazards are armed only then), so no lab crossing can happen during the intro countdown while a hazard is still switched off.</summary>
        public bool LabLaunch { get; private set; }
        public bool IsIntro => run != null && run.State == RunState.Intro;
        public float ArenaRadius => human != null && human.tuning != null ? human.tuning.arenaRadius : 13f;
        // ---- TNC-NPC-003 ----
        /// <summary>TNC-NPC-005: the course contestants are in (the current minigame's course, else the one whose root is active),
        /// else the opening gauntlet. Every NPC-003/004 consumer (navigator, brain, targeting, probes) reads this.</summary>
        public Level02Controller Level02
        {
            get
            {
                foreach (var c in AllCourses) if (c.RuntimeLevel != null && c.IsCurrentLevel) return c;
                foreach (var c in AllCourses) if (c.RootActive) return c;
                return level02;
            }
        }
        public Level02Config Level02Cfg { get { var c = Level02; return c != null ? c.config : null; } }
        /// <summary>Contestants are on a course (its root is active and it is the current minigame): route navigation applies.</summary>
        public bool Level02Active { get { foreach (var c in AllCourses) if (c.RootActive && c.IsCurrentLevel) return true; return false; } }
        /// <summary>TNC-NPC-005: level02 + courses, distinct, non-null.</summary>
        public IEnumerable<Level02Controller> AllCourses
        {
            get
            {
                if (level02 != null) yield return level02;
                foreach (var c in courses) if (c != null && c != level02) yield return c;
            }
        }
        public int AttemptIndex => attemptIndex;
        public string Level02Report { get; private set; } = "Level 02 OFF";
        readonly List<ContestantCourseBridge> courseBridges = new List<ContestantCourseBridge>();
        public IReadOnlyList<ContestantCourseBridge> CourseBridges => courseBridges;
        ContestantCourseBridge humanBridge;
        public Vector3 ArenaCenter => Vector3.zero;
        public IReadOnlyList<Vector3> LivingPositions => livingPositions;
        [Tooltip("TNC-NPC-002: the Hazard Lab profile (HazardLab_Profile.asset) used as the TEMPLATE for every contestant's ragdoll, " +
                 "knockdown hold and animated get-up clips. A runtime copy is used; the asset is never written.")]
        public HazardLabProfile ragdollProfileTemplate;
        HazardLabProfile ragdollProfile;
        /// <summary>The one runtime copy of the Hazard Lab profile shared by every contestant (human included); impact values follow the config live.</summary>
        public HazardLabProfile RagdollProfile
        {
            get
            {
                if (ragdollProfile == null)
                {
                    ragdollProfile = ragdollProfileTemplate != null ? Instantiate(ragdollProfileTemplate) : ScriptableObject.CreateInstance<HazardLabProfile>();
                    ragdollProfile.name = "NPC002 runtime Hazard Lab profile";
                    ApplyImpactConfig();
                }
                return ragdollProfile;
            }
        }

        /// <summary>Copies the config's impact values onto the runtime profile (LIVE: read every frame by the reaction controllers).</summary>
        void ApplyImpactConfig()
        {
            var p = ragdollProfile;
            if (p == null || config == null) return;
            p.Families = null;                     // lab-only per-family tuning never applies here
            p.impulseOverride = true;              // the impulse below, exactly (Hazard Lab R1 semantics)
            p.impactImpulse = config.impactImpulse;
            p.impactUpwardBias = config.impactUpwardBias;
            p.impulseScalesWithSpeed = false;
            p.minRagdollSeconds = config.knockdownMinSeconds;
            p.maxRagdollSeconds = Mathf.Max(config.knockdownMinSeconds, config.knockdownMaxSeconds);
            p.getUpTargetSeconds = config.getUpSeconds;
            p.rehitRestartsHold = false;
        }

        /// <summary>NPC-002 activation rule: a lethal hit ragdolls when enabled; otherwise only real damage at/above the threshold (a Guard-absorbed hit never does).</summary>
        public bool ShouldRagdoll(int damageApplied, bool died) =>
            died ? config.ragdollOnElimination : damageApplied > 0 && damageApplied >= config.ragdollMinDamage && config.impactImpulse >= 0f;

        // ---- human ragdoll (NPC-002 parity) ----
        HazardLabReactionController humanReaction;
        CourseKit.CourseKnockdownCamera knockdownCamera;
        public HazardLabReactionController HumanReaction => humanReaction;
        public int HumanRagdolls { get; private set; }
        public int HumanDownHitsIgnored { get; private set; }

        // ---- turret doubling (NPC-002) ----
        public readonly List<string> TurretReport = new List<string>();

        // ---- HUD feed ----
        /// <summary>A feed line. TNC-FINAL-001 A04: <see cref="scope"/> says which human contexts it belongs to, <see cref="context"/>
        /// the context id it was created in (race-scoped lines from a context the human has left are dropped).</summary>
        public struct FeedEntry { public string text; public float time; public PresentationScope scope; public int context; }
        readonly List<FeedEntry> feed = new List<FeedEntry>();
        public IReadOnlyList<FeedEntry> Feed => feed;
        public string Banner { get; private set; } = "";
        public float BannerUntil { get; private set; }
        /// <summary>A04: the scope of the current centre banner.</summary>
        public PresentationScope BannerScope { get; private set; }
        int bannerContext;
        /// <summary>A04 QA: race-scoped feed lines / banners refused or dropped because the human was no longer racing.</summary>
        public int StalePresentationSuppressed { get; private set; }
        /// <summary>TNC-NPC-004: a line in the event feed (qualifications, buzzer results).</summary>
        public void AddFeed(string text) => AddFeed(text, PresentationScope.Any);

        /// <summary>TNC-FINAL-001 A04: a scoped feed line; refused (counted) when its scope is not relevant to the human now.</summary>
        public void AddFeed(string text, PresentationScope scope)
        {
            if (!TncPlayerContext.Allows(scope)) { StalePresentationSuppressed++; return; }
            feed.Add(new FeedEntry { text = text, time = Time.unscaledTime, scope = scope, context = TncPlayerContext.ContextId });
        }

        /// <summary>A04: is this feed line still relevant to what the human is doing?</summary>
        public static bool FeedLineVisible(FeedEntry f) =>
            TncPlayerContext.Allows(f.scope) && !(f.scope != PresentationScope.Any && TncPlayerContext.IsStale(f.context));

        /// <summary>A04: is the centre banner relevant now (its scope allowed and not from an earlier context)?</summary>
        public bool BannerRelevant => TncPlayerContext.Allows(BannerScope) && !(BannerScope != PresentationScope.Any && TncPlayerContext.IsStale(bannerContext));

        /// <summary>A04: the human's context changed: race- and dig-scoped lines of the old context go, the banner too.</summary>
        void OnPlayerContextChanged(PlayerContext from, PlayerContext to)
        {
            if (from == to) { feed.Clear(); Banner = ""; BannerUntil = 0f; return; } // TncPlayerContext.BeginRun: nothing outlives the previous run
            int before = feed.Count;
            feed.RemoveAll(f => !FeedLineVisible(f));
            StalePresentationSuppressed += before - feed.Count;
            if (!string.IsNullOrEmpty(Banner) && !BannerRelevant) { Banner = ""; BannerUntil = 0f; StalePresentationSuppressed++; }
        }

        /// <summary>TNC-NPC-004: the roster contestant whose root is <paramref name="t"/>; null for the human or anything else.</summary>
        public ContestantAgent AgentFor(Transform t)
        {
            if (t == null) return null;
            foreach (var a in roster) if (a.transform == t) return a;
            return null;
        }

        /// <summary>TNC-NPC-004: the roster contestant with roster index <paramref name="index"/>.</summary>
        public ContestantAgent AgentByIndex(int index)
        {
            foreach (var a in roster) if (a.Index == index) return a;
            return null;
        }

        public void Announce(string text, float seconds = 4f) => Announce(text, seconds, PresentationScope.Any);

        /// <summary>TNC-FINAL-001 A04: a scoped centre banner; refused (counted) when its scope is not relevant to the human now.</summary>
        public void Announce(string text, float seconds, PresentationScope scope)
        {
            if (!TncPlayerContext.Allows(scope)) { StalePresentationSuppressed++; Debug.Log("[NPC001] (not shown: " + scope + " banner while " + TncPlayerContext.Current + ") " + text); return; }
            Banner = text;
            BannerUntil = Time.unscaledTime + seconds;
            BannerScope = scope;
            bannerContext = TncPlayerContext.ContextId;
            Debug.Log("[NPC001] " + text);
        }

        // ---- payout ----
        public ContestantMetrics.VictoryRecord LastVictory { get; private set; }
        readonly Dictionary<string, SurvivorSplit> splitByRun = new Dictionary<string, SurvivorSplit>();
        readonly HashSet<string> creditedRuns = new HashSet<string>();
        long walletAtRunStart, debtAtRunStart;

        // ---- metrics ----
        public ContestantMetrics Metrics { get; } = new ContestantMetrics();
        float extraShotCredits;
        HazardDefinition lastScheduledDef;
        bool issuingExtraShot;
        public int ExtraShotsThisAttempt { get; private set; }

        // ---- QA autopilot (scripted evidence only) ----
        ContestantBrain humanBrain;
        AIMotorInput humanInput;
        public bool HumanAutopilotActive => humanBrain != null;

        // =====================================================================================================

        IEnumerator Start()
        {
            if (config == null) { Debug.LogError("[NPC001] No ContestantExperimentConfig assigned; experiment disabled.", this); yield break; }
            if (npcRoot == null) npcRoot = new GameObject("NPC_Contestants").transform;
            yield return null; // the human rig has worn its outfit (its Start ran), so the human look can be excluded
            DoubleTurrets();
            BuildCompetitionPath(); // TNC-NPC-005 (falls back to BuildLevel02Path for the NPC-004 baseline)
            if (CompetitionActive)
            {
                Stats = GetComponent<CompetitionStats>();
                if (Stats == null) Stats = gameObject.AddComponent<CompetitionStats>();
                Stats.Bind(this);
            }
            if (competition != null) Level02Report += " · " + competition.ApplyLaunch(this); // NPC-004 development launches
            HookShared();
            SetupHumanRagdoll();
            if (TncStyleMode.Current == TncStyleMode.Mode.GameShow && human != null) // TNC-NPC-007: the human wears teal (REF-04/06)
            {
                var hr = humanRig != null ? humanRig.gameObject : null;
                if (hr != null) TncUniformTint.Apply(hr, TncUniformTint.HumanTeal);
                TncUniformTint.Apply(human.gameObject, TncUniformTint.HumanTeal);
            }
            RebuildPool();
            SetupCourseBridges();
            ApplyFullReset(false, "Experiment ready");
            ready = true;
        }

        void HookShared()
        {
            registry.ContactRouter = RouteContact;
            spawner.TargetSelector = SelectTarget;
            spawner.ShotTargeted += OnShotTargeted;
            objectives.ExtraParticipants = () => Level02Active || (competition != null && competition.NpcsSitOut(objectives.Spec)) ? noParticipants : livingNpcTransforms; // DR-08 + NPC-004: Level 02's final area and Combination are the human's own task
            objectives.ItemCollectedBy += OnItemCollected;
            run.StateChanged += OnStateChanged;
            run.RunStarted += OnRunStarted;
            restart.Restarted += OnRestarted;
            TncPlayerContext.Changed += OnPlayerContextChanged; // TNC-FINAL-001 A04: stale race lines leave with the human's context
            humanHealth.Damaged += OnHumanDamaged;
            humanHealth.Defeated += OnHumanDefeated;
            if (spawner.cannons != null)
            {
                spawner.cannons.ExtraImpactBodies = () => livingNpcColliders;
                spawner.cannons.ExtraImpactHandler = OnCannonImpact;
            }
            if (config.qaHumanAutopilot) EnableHumanAutopilot();
            LoopHudView.HeaderOverride = HudHeader;
            if (competition != null) competition.Hook(this);
            HookContinuous(); // TNC-NPC-006 Addendum 01
        }

        readonly List<Collider> livingNpcColliders = new List<Collider>();
        static readonly List<Transform> noParticipants = new List<Transform>();

        void OnCannonImpact(Collider c, ImpactRequest r)
        {
            var cc = c as CharacterController;
            if (cc != null && byMotor.TryGetValue(cc.GetComponent<FirstPersonPlayerMotor>(), out var a)) a.ReceiveImpact(r, humanHealth);
        }

        void OnDisable()
        {
            if (a7KeysSet) { RunStateMachine.ThreeOfferKeyLayout = false; a7KeysSet = false; } // TNC-FINAL-001: production keys again
            if (a7ShopSet) { CardSelectionController.IgnoreMaxPicks = false; a7ShopSet = false; } // TNC-FINAL-001 D-F-06: production cap again
            if (!ready) return;
            if (registry != null && registry.ContactRouter == (Func<Hazard, FirstPersonPlayerMotor, bool>)RouteContact) registry.ContactRouter = null;
            if (spawner != null)
            {
                if (spawner.TargetSelector == (Func<HazardDefinition, Transform>)SelectTarget) spawner.TargetSelector = null;
                spawner.ShotTargeted -= OnShotTargeted;
            }
            if (objectives != null) { objectives.ExtraParticipants = null; objectives.ItemCollectedBy -= OnItemCollected; }
            if (competition != null) competition.Unhook();
            UnhookContinuous();
            if (spawner != null && spawner.cannons != null && spawner.cannons.ExtraImpactHandler == (Action<Collider, ImpactRequest>)OnCannonImpact)
            {
                spawner.cannons.ExtraImpactBodies = null;
                spawner.cannons.ExtraImpactHandler = null;
            }
            TncPlayerContext.Changed -= OnPlayerContextChanged;
            if (run != null) { run.StateChanged -= OnStateChanged; run.RunStarted -= OnRunStarted; }
            if (restart != null) restart.Restarted -= OnRestarted;
            if (humanHealth != null) { humanHealth.Damaged -= OnHumanDamaged; humanHealth.Defeated -= OnHumanDefeated; }
            if (human != null && humanInput != null && human.InputSource == humanInput) human.InputSource = null;
            if (LoopHudView.HeaderOverride == (Func<RunStateMachine, string>)HudHeader) LoopHudView.HeaderOverride = null;
            if (memoryProfileSet) { ProfileHost.StoreFactoryOverride = null; memoryProfileSet = false; }
            ready = false;
        }

        // ---------------- NPC-002: doubled turrets (runtime copies of the path and its levels; assets never written) ----------------

        static readonly float[] TwinOffsets = { -22.5f, 22.5f, 90f, -90f, 45f, -45f, 67.5f, -67.5f, 11.25f, -11.25f };
        const float TwinMinGap = 20f, MarkerMinGap = 15f;

        /// <summary>
        /// Every placed turret of every minigame (and the finale) gets a twin of the same hazard: same height, same radius from the arena
        /// centre, same mount tilt, rotated round the wall to the first free slot (≥ 20° from every turret, ≥ 15° from the compass
        /// markers at 0/90/180/270). With <see cref="ContestantExperimentConfig.scaleWavesWithTurrets"/>, each cloned wave fires twice as
        /// often and its live caps double, so each turret keeps its original fire rate. Runs once, in READY, before the first run.
        /// </summary>
        void DoubleTurrets()
        {
            TurretReport.Clear();
            if (!config.doubleTurrets || run.path == null || run.State != RunState.Ready) { TurretReport.Add("turret doubling OFF"); return; }
            var src = run.path;
            var p = Instantiate(src);
            p.name = src.name + " [NPC002 turrets x2]";
            p.minigames = new List<DeathDebtLevelDefinition>();
            foreach (var mg in src.minigames) p.minigames.Add(mg != null ? CloneWithTwins(mg) : null);
            if (src.finale != null) p.finale = CloneWithTwins(src.finale);
            BuildTwinHousings();
            run.path = p;
            run.ApplySource();
            Debug.Log("[NPC002] Turret doubling:\n" + string.Join("\n", TurretReport));
        }

        DeathDebtLevelDefinition CloneWithTwins(DeathDebtLevelDefinition lv)
        {
            var c = Instantiate(lv);
            c.name = lv.name;
            int before = lv.cannons.Count, enabledBefore = 0;
            var bearings = new List<float>();
            foreach (var rec in lv.cannons) if (rec != null) { bearings.Add(Bearing(rec.position)); if (rec.enabled) enabledBefore++; }
            var twins = new List<PlacedCannon>();
            foreach (var rec in lv.cannons)
            {
                if (rec == null) continue;
                float b0 = Bearing(rec.position);
                float r = new Vector2(rec.position.x, rec.position.z).magnitude;
                float pick = ContestantLogic.PickTwinBearing(b0, bearings, TwinOffsets, TwinMinGap, MarkerMinGap);
                if (float.IsNaN(pick)) { TurretReport.Add($"  {lv.name}: no free slot for a twin of '{rec.label}' (skipped)"); continue; }
                bearings.Add(pick);
                twinMounts[Mathf.RoundToInt(pick * 100f)] = (pick, r, rec.position.y, rec.mountEuler.x);
                float a = pick * Mathf.Deg2Rad;
                twins.Add(new PlacedCannon
                {
                    cannonId = Guid.NewGuid().ToString("N"),
                    enabled = rec.enabled,
                    label = rec.label + " · twin " + pick.ToString("0.#") + "°",
                    hazard = rec.hazard,
                    family = rec.family,
                    position = new Vector3(Mathf.Sin(a) * r, rec.position.y, Mathf.Cos(a) * r),
                    mountEuler = new Vector3(rec.mountEuler.x, rec.mountEuler.y + Mathf.DeltaAngle(b0, pick), rec.mountEuler.z),
                });
            }
            c.cannons.AddRange(twins);
            string waves = "";
            if (config.scaleWavesWithTurrets && twins.Count > 0)
            {
                foreach (var w in c.EnabledWaves())
                {
                    w.spawnInterval = Mathf.Max(0.1f, w.spawnInterval * before / (float)(before + twins.Count));
                    w.maxActive = Mathf.CeilToInt(w.maxActive * (before + twins.Count) / (float)before);
                    foreach (var f in w.families) if (f != null && f.maxActive > 0) f.maxActive = Mathf.CeilToInt(f.maxActive * (before + twins.Count) / (float)before);
                    waves += $" [{w.label}: interval {w.spawnInterval:0.##}s cap {w.maxActive}]";
                }
            }
            var kinds = new Dictionary<HazardKind, int>();
            foreach (var rec in c.cannons) if (rec != null) { kinds.TryGetValue(rec.Kind, out int k); kinds[rec.Kind] = k + 1; }
            string mix = ""; foreach (var kv in kinds) mix += $"{kv.Key} {kv.Value} ";
            TurretReport.Add($"  {lv.name}: turrets {before} → {c.cannons.Count} ({mix.Trim()}); twins at {string.Join(", ", twins.ConvertAll(t => Bearing(t.position).ToString("0.#") + "°"))}{waves}");
            return c;
        }

        static float Bearing(Vector3 p) => Mathf.Repeat(Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg, 360f);

        readonly Dictionary<int, (float bearing, float radius, float y, float tilt)> twinMounts = new Dictionary<int, (float, float, float, float)>();

        /// <summary>
        /// The ART-03 walls are thinner than a wall cannon's buried body; the originals hide it in scene housings (art only,
        /// <see cref="CannonBacking"/>). Each twin slot gets the same housing, built fresh (primitive cube, no collider, the original's
        /// size and material; copying a statically batched original is unsafe), so the twin's hidden body is concealed too.
        /// </summary>
        void BuildTwinHousings()
        {
            CannonBacking template = null;
            foreach (var b in FindObjectsByType<CannonBacking>(FindObjectsSortMode.None)) { template = b; break; }
            if (template == null || twinMounts.Count == 0) return;
            var tr = template.GetComponentInChildren<MeshRenderer>();
            var root = new GameObject("NPC002_TwinHousings").transform;
            foreach (var m in twinMounts.Values)
            {
                float a = m.bearing * Mathf.Deg2Rad;
                var go = new GameObject($"Housing_twin_{m.bearing:0.#}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(new Vector3(Mathf.Sin(a) * m.radius, m.y, Mathf.Cos(a) * m.radius), Quaternion.Euler(template.transform.eulerAngles.x, m.bearing, 0f));
                var backing = go.AddComponent<CannonBacking>();
                backing.localCenter = template.localCenter;
                backing.localSize = template.localSize;
                if (tr == null) continue;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(cube.GetComponent<Collider>());
                cube.name = "Housing";
                cube.transform.SetParent(go.transform, false);
                cube.transform.localPosition = tr.transform.localPosition;
                cube.transform.localRotation = tr.transform.localRotation;
                cube.transform.localScale = tr.transform.localScale;
                cube.GetComponent<MeshRenderer>().sharedMaterial = tr.sharedMaterial;
            }
            TurretReport.Add($"  twin housings built: {twinMounts.Count} (one per twin slot)");
        }

        // ---------------- TNC-NPC-005: data-driven competition sequence ----------------

        /// <summary>One played stage of this run (its minigame range on the runtime path).</summary>
        public class StageRuntime
        {
            public int number;                 // 1-based among the config's ENABLED stages
            public CompetitionStage stage;
            public Level02Controller course;   // null = ART03 minigames
            public int first, count;           // minigame indices on the runtime path
            public string Title => stage != null && !string.IsNullOrEmpty(stage.title) ? stage.title : (course != null ? course.courseId : "ART03");
        }
        readonly List<StageRuntime> stagesRuntime = new List<StageRuntime>();
        public IReadOnlyList<StageRuntime> Stages => stagesRuntime;
        /// <summary>True when this run follows the NPC-005 sequence (false = NPC-004 baseline or no config).</summary>
        public bool CompetitionActive { get; private set; }
        public int StageTotal { get; private set; }
        public string CompetitionReport { get; private set; } = "NPC-005 sequence OFF";
        public string ChestReport { get; private set; } = "";
        /// <summary>TNC-NPC-005: per-stage survival statistics of the current attempt (null outside the sequence).</summary>
        public CompetitionStats Stats { get; private set; }
        bool memoryProfileSet;

        /// <summary>
        /// READY, before the first run: builds the runtime path COPY from <see cref="sequenceConfig"/>: every enabled stage in order
        /// (a course = one minigame from its runtime level copy; ART03 = its minigames), the reward chest re-anchored by the levelId of
        /// its intended minigame (no fixed index), the finale/ending untouched. Null config or the NPC-004 Baseline launch = the
        /// unchanged NPC-003/004 path code.
        /// </summary>
        void BuildCompetitionPath()
        {
            var sc = sequenceConfig;
            stagesRuntime.Clear();
            CompetitionActive = false;
            StageTotal = 0;
            if (sc == null || sc.launch == CompetitionLaunch.Npc004Baseline)
            {
                // The preserved NPC-004 course "B4" (byte-identical copies of the NPC-004 module prefabs) stands in for Level 02 in
                // this launch only (runtime reference swap; nothing saved), so Stage 1's redesign never changes the baseline replay.
                var b4 = sc != null ? CourseById("B4") : null;
                if (b4 != null && b4 != level02) level02 = b4;
                if (sc != null && config.npcHealParity) { config = Instantiate(config); config.name += " (NPC-004 baseline)"; config.npcHealParity = false; } // TNC-NPC-006: the replay keeps NPC-004 rules
                CompetitionReport = sc == null ? "NPC-005 sequence OFF (no config): NPC-004 path" :
                    $"NPC-004 BASELINE launch (preserved ART03 then Level 02 path; course {(b4 != null ? "B4 = NPC-004 prefab copies" : "L02 (B4 not built: NPC-005 geometry!)")})";
                BuildLevel02Path();
                Debug.Log("[NPC005] " + CompetitionReport);
                return;
            }
            string bad = sc.Validate();
            if (bad != null || run.path == null || run.State != RunState.Ready)
            {
                CompetitionReport = "NPC-005 sequence INVALID, NPC-004 path used: " + (bad ?? "run not in READY / no path");
                Debug.LogError("[NPC005] " + CompetitionReport, sc);
                BuildLevel02Path();
                return;
            }
            foreach (var c in AllCourses) c.RuntimeLevel = null;
            var src = run.path;
            var srcMinigames = new List<DeathDebtLevelDefinition>();
            foreach (var m in src.minigames) if (m != null) srcMinigames.Add(m);

            // Chest anchor = identity of the minigame the source path's chest pointed at (or the config's override).
            string anchor = sc.rewardChestAnchorLevelId;
            if (string.IsNullOrEmpty(anchor) && src.rewardChest != null && src.rewardChest.enabled
                && src.rewardChest.minigameNumber >= 1 && src.rewardChest.minigameNumber <= src.minigames.Count && src.minigames[src.rewardChest.minigameNumber - 1] != null)
                anchor = src.minigames[src.rewardChest.minigameNumber - 1].levelId;

            var enabled = sc.EnabledStages();
            StageTotal = enabled.Count;
            var plan = sc.Plan((courseId, moduleId) => { var hc = CourseById(courseId); return hc != null && hc.HasModule(moduleId); });
            if (plan.Count == 0)
            {
                CompetitionReport = $"NPC-005 launch {sc.launch} has no playable stage (module '{sc.launchModuleId}' / stage {sc.launchStageNumber}), NPC-004 path used";
                Debug.LogError("[NPC005] " + CompetitionReport, sc);
                BuildLevel02Path();
                return;
            }

            LabLaunch = plan.Count == 1 && sc.devOnlyCourses != null && sc.devOnlyCourses.Contains(plan[0].stage.courseId);
            if (LabLaunch) StageTotal = 1; // TNC-NPC-006 lab
            PresetReport = ApplyTuningPreset(sc.tuningPreset);
            ExperimentReport = "";

            var mgs = new List<DeathDebtLevelDefinition>();
            var problems = new List<string>();
            foreach (var ps in plan)
            {
                int number = ps.number; var st = ps.stage; string module = ps.module;
                if (st.kind == CompetitionStageKind.Course)
                {
                    var ctl = CourseById(st.courseId);
                    if (ctl == null || ctl.config == null || ctl.levelAsset == null) { problems.Add($"stage {number}: course '{st.courseId}' not built in this scene (skipped)"); continue; }
                    string pr = ctl.BuildSequence(module != null ? L02LaunchMode.SingleModule : L02LaunchMode.FullPath, module);
                    if (pr != null) problems.Add($"stage {number} ({st.courseId}): {pr}");
                    if (ctl.PhaseCount <= 0) { problems.Add($"stage {number}: course '{st.courseId}' has no playable modules (skipped)"); continue; }
                    if (module == null && ctl.PhaseCount != 5) problems.Add($"stage {number} ({st.courseId}): {ctl.PhaseCount} playable modules (HCD 07-08: five per modular section)");
                    if (module == null) ApplyExperiment(ctl, sc.experiment); // TNC-NPC-006 Addendum 01 §13 (runtime copy; single-module launches keep Timed Gates)
                    var lv = BuildRuntimeLevel(ctl, ctl.config);
                    ctl.RuntimeLevel = lv;
                    stagesRuntime.Add(new StageRuntime { number = number, stage = st, course = ctl, first = mgs.Count, count = 1 });
                    mgs.Add(lv);
                }
                else
                {
                    int first = mgs.Count;
                    if (st.art03LevelIds == null || st.art03LevelIds.Count == 0) mgs.AddRange(srcMinigames);
                    else foreach (var id in st.art03LevelIds)
                    {
                        var m = srcMinigames.Find(x => x.levelId == id);
                        if (m != null) mgs.Add(m); else problems.Add($"stage {number}: ART03 minigame levelId '{id}' not on the source path");
                    }
                    stagesRuntime.Add(new StageRuntime { number = number, stage = st, course = null, first = first, count = mgs.Count - first });
                }
            }
            if (mgs.Count == 0)
            {
                CompetitionReport = "NPC-005 sequence produced no minigame, NPC-004 path used: " + string.Join("; ", problems);
                Debug.LogError("[NPC005] " + CompetitionReport, sc);
                stagesRuntime.Clear();
                BuildLevel02Path();
                return;
            }

            var p = src.name.Contains("[NPC") ? src : Instantiate(src);
            if (!p.name.Contains("[NPC")) p.name = src.name + " [NPC005]";
            p.name += " +SEQ";
            p.minigames = mgs;
            if (IsA7Sequence) ApplyA7Path(p);
            if (p.rewardChest != null)
            {
                int idx = CompetitionSequenceConfig.ChestIndex(mgs.ConvertAll(m => m != null ? m.levelId : ""), anchor);
                if (idx >= 0) { p.rewardChest.minigameNumber = idx + 1; ChestReport = $"chest at minigame {idx + 1} ({mgs[idx].displayName}, anchored by levelId)"; }
                else { p.rewardChest = null; ChestReport = "chest OFF (its anchor minigame is not in this run)"; }
            }
            run.path = p;
            run.ApplySource();
            CompetitionActive = true;
            if (IsA7Sequence) TncA7Show.Install(this); // TNC-A7 presentation layer (only for the A7 sequence)
            if (sc.IsDevLaunch && sc.devLaunchesUseMemoryProfile) UseMemoryProfile();

            var sb = new System.Text.StringBuilder();
            sb.Append($"{sc.presetName} | launch {sc.launch}{(sc.launch == CompetitionLaunch.SingleStage ? " " + sc.launchStageNumber : sc.launch == CompetitionLaunch.SingleModule ? " " + sc.launchModuleId : "")} | ");
            foreach (var st in stagesRuntime) sb.Append($"[S{st.number} {st.Title}: mg {st.first + 1}{(st.count > 1 ? "-" + (st.first + st.count) : "")}] ");
            sb.Append($"| {mgs.Count} minigames | {ChestReport} | finale {(p.finale != null ? "after the last minigame (unchanged)" : "none")}");
            sb.Append($" | preset {sc.tuningPreset}{(string.IsNullOrEmpty(PresetReport) ? "" : " (" + PresetReport + ")")}");
            sb.Append($" | experiment {sc.experiment}{(string.IsNullOrEmpty(ExperimentReport) ? "" : " (" + ExperimentReport + ")")}");
            if (memoryProfileSet) sb.Append(" | DEV LAUNCH: in-memory profile (nothing saved)");
            if (problems.Count > 0) sb.Append(" | PROBLEMS: " + string.Join("; ", problems));
            CompetitionReport = sb.ToString();
            Level02Report = CompetitionReport;
            if (problems.Count > 0) Debug.LogWarning("[NPC005] " + CompetitionReport, sc); else Debug.Log("[NPC005] " + CompetitionReport);
        }

        /// <summary>TNC-A7: the Assignment 7 sequence (R1 → R2 → R3, then the mandatory Final Gauntlet) is active.</summary>
        public bool IsA7Sequence => sequenceConfig != null && sequenceConfig.presetName != null && sequenceConfig.presetName.StartsWith("A7");

        /// <summary>
        /// TNC-A7 (slides 7/8; runtime copies only, assets never written): three shop offers per intermission (a copy of the path's
        /// balance), and the economy cards (Resources/TncA7/Cards: Cash, Treasure and Contract boosts) joined to the card pool in rotation
        /// with the accepted existing cards. The finale stays the path's own Final Gauntlet (entered automatically by TncA7Show).
        /// </summary>
        void ApplyA7Path(NormalPathDefinition p)
        {
            RunStateMachine.ThreeOfferKeyLayout = true; a7KeysSet = true; // TNC-FINAL-001 D-A7-07: [1][2][3] cards, [4] half, [5] all, [6] save (A7 only)
            if (p.balance != null && !p.balance.name.Contains("(A7"))
            {
                p.balance = Instantiate(p.balance);
                p.balance.name += " (A7 runtime: 3 offers)";
                p.balance.offersPerIntermission = 3;
            }
            // TNC-FINAL-001 (HCD D-F-06): unlimited shop: any number of cards per visit, repeat buys, no per-card pick cap.
            if (p.balance != null) p.balance.intermissionMultiPurchase = true;
            CardSelectionController.IgnoreMaxPicks = true; a7ShopSet = true;
            var cards = FindFirstObjectByType<CardSelectionController>();
            int added = 0;
            if (cards != null)
                foreach (var c in Resources.LoadAll<CardDefinition>("TncA7/Cards"))
                    if (c != null && !cards.pool.Contains(c)) { cards.pool.Add(c); added++; }
            A7Report = $"A7: offers/intermission {(p.balance != null ? p.balance.offersPerIntermission : 0)}, +{added} economy cards (pool {(cards != null ? cards.pool.Count : 0)}), finale {(p.finale != null ? p.finale.displayName : "NONE")}";
            Debug.Log("[A7] " + A7Report);
        }
        public string A7Report { get; private set; } = "";
        bool a7KeysSet, a7ShopSet;

        /// <summary>TNC-NPC-006 §11: what the active tuning preset changed (empty for Standard).</summary>
        public string PresetReport { get; private set; } = "";

        /// <summary>
        /// TNC-NPC-006 §11: applies a tuning preset to RUNTIME COPIES of every course config and of the experiment config (the assets are
        /// never written; leaving Play Mode drops the copies). Standard changes nothing. Returns the list of changed parameters.
        /// </summary>
        string ApplyTuningPreset(Npc006Preset preset)
        {
            if (preset == Npc006Preset.Standard) return "";
            var changes = new List<string>();
            foreach (var c in AllCourses)
            {
                if (c == null || c.config == null) continue;
                if (!c.config.name.Contains("(preset")) { c.config = Instantiate(c.config); c.config.name += $" (preset {preset})"; }
                var k = c.config;
                switch (preset)
                {
                    case Npc006Preset.TraversalDiagnostic:
                        k.cannonsEnabled = false; k.collapseConsequence = CollapseConsequence.ResetToActiveModule; k.ordinaryEdgeRule = PerimeterRule.ResetOnly;
                        break;
                    case Npc006Preset.LowerDifficulty:
                        k.cannonIntervalScale = Mathf.Clamp(k.cannonIntervalScale * 1.5f, 0.25f, 3f); k.sweeperSpeedScale = Mathf.Clamp(k.sweeperSpeedScale * 0.8f, 0.25f, 2.5f);
                        k.dispenserIntervalScale = Mathf.Clamp(k.dispenserIntervalScale * 1.4f, 0.5f, 3f); k.exitGraceSeconds += 3f; k.warningSeconds += 1f;
                        k.ordinaryEdgeDamage = Mathf.Max(1, k.ordinaryEdgeDamage / 2);
                        break;
                    case Npc006Preset.HighChaos:
                        k.cannonIntervalScale = Mathf.Clamp(k.cannonIntervalScale * 0.7f, 0.25f, 3f); k.sweeperSpeedScale = Mathf.Clamp(k.sweeperSpeedScale * 1.25f, 0.25f, 2.5f);
                        k.dispenserIntervalScale = Mathf.Clamp(k.dispenserIntervalScale * 0.75f, 0.5f, 3f); k.exitGraceSeconds = Mathf.Max(3f, k.exitGraceSeconds - 2f); k.quietOldModules = false;
                        break;
                    case Npc006Preset.PhysicalComedy:
                        k.sweeperSpeedScale = Mathf.Clamp(k.sweeperSpeedScale * 1.15f, 0.25f, 2.5f); k.dispenserIntervalScale = Mathf.Clamp(k.dispenserIntervalScale * 0.8f, 0.5f, 3f);
                        k.collapseConsequence = CollapseConsequence.ResetToActiveModule; k.ordinaryEdgeRule = PerimeterRule.ResetOnly;
                        break;
                    case Npc006Preset.Npc005Rules:
                        k.ordinaryEdgeRule = PerimeterRule.InheritLevel; k.edgeGuard = false; k.airGuard = false; k.jumpLandingCheck = false;
                        k.slideRunoutCheck = false; k.safeRecoveryPlacement = false; k.postResetJumpLock = 0f;
                        break;
                }
            }
            switch (preset)
            {
                case Npc006Preset.TraversalDiagnostic: changes.Add("courses: cannons off, collapse → reset, ordinary edges → reset (no damage)"); break;
                case Npc006Preset.LowerDifficulty: changes.Add("courses: cannon interval ×1.5, sweeper speed ×0.8, dispenser interval ×1.4, grace +3 s, warning +1 s, ordinary-edge damage ×0.5"); break;
                case Npc006Preset.HighChaos: changes.Add("courses: cannon interval ×0.7, sweeper speed ×1.25, dispenser interval ×0.75, grace −2 s (≥ 3), old modules keep firing"); break;
                case Npc006Preset.PhysicalComedy: changes.Add("courses: sweeper speed ×1.15, dispenser interval ×0.8, collapse → reset, ordinary edges → reset"); break;
                case Npc006Preset.Npc005Rules: changes.Add("courses: NPC-005 edge rule (inherit = lethal), NPC-006 traversal safety off; NPC healing off"); break;
            }
            if (preset == Npc006Preset.Npc005Rules)
            {
                if (!config.name.Contains("(preset")) { config = Instantiate(config); config.name += $" (preset {preset})"; }
                config.npcHealParity = false;
            }
            Debug.Log($"[NPC006] tuning preset {preset}: {string.Join("; ", changes)} (runtime copies only; assets unchanged)");
            return string.Join("; ", changes);
        }

        public Level02Controller CourseById(string id)
        {
            foreach (var c in AllCourses) if (c.courseId == id) return c;
            return null;
        }

        /// <summary>Development launches can never bank persistent rewards: an in-memory profile replaces the experiment slot for this Play session.</summary>
        void UseMemoryProfile()
        {
            var host = run != null ? run.profileHost : null;
            if (host == null) return;
            ProfileHost.StoreFactoryOverride = () => new Core.Profile.MemoryProfileStore();
            memoryProfileSet = true;
            host.Load();
        }

        /// <summary>The stage holding minigame <paramref name="index"/> of this run (null outside the NPC-005 sequence).</summary>
        public StageRuntime StageAt(int index)
        {
            if (!CompetitionActive) return null;
            foreach (var st in stagesRuntime) if (index >= st.first && index < st.first + st.count) return st;
            return null;
        }
        public StageRuntime CurrentStage => run != null && !run.InFinale ? StageAt(run.MinigameIndex) : null;
        StageRuntime StageOf(Level02Controller c) { foreach (var st in stagesRuntime) if (st.course == c) return st; return null; }

        public bool CurrentMinigameIsCourse
        {
            get
            {
                if (run == null || run.CurrentMinigame == null || run.InFinale) return false;
                foreach (var c in AllCourses) if (c.RuntimeLevel != null && run.CurrentMinigame == c.RuntimeLevel) return true;
                return false;
            }
        }

        public float StageExitCardSeconds => sequenceConfig != null ? sequenceConfig.stageExitCardSeconds : 3.5f;

        /// <summary>Every other course is switched off (stage hand-off: called in the same frame the incoming course activates).</summary>
        public void DeactivateOtherCourses(Level02Controller keep, string why)
        {
            foreach (var c in AllCourses) if (c != keep) c.HandOff(why);
        }

        static string Plural(int n) => n == 1 ? "" : "s";

        /// <summary>Transition card when a course becomes the world (null = NPC-004 baseline texts).</summary>
        public string StageCardFor(Level02Controller c)
        {
            var st = StageOf(c);
            if (!CompetitionActive || st == null) return null;
            int alive = LivingContestants;
            string what = c.PhaseCount == 1 && sequenceConfig.launch == CompetitionLaunch.SingleModule
                ? $"MODULE TEST: {c.PhaseModule(0)?.displayName}" : $"{c.PhaseCount} MODULES, {c.TotalPhaseSeconds:0} s";
            if (IsA7Sequence) // TNC-A7 slide 2: the real counts and time, and what the race is about
                return st.first == 0
                    ? $"RACE {st.number} OF {StageTotal}: {st.Title} — {alive} contestant{Plural(alive)} · {c.PhaseCount} modules · {c.TotalPhaseSeconds:0} s · {(c.config != null && c.config.progression == L02Progression.Pursuit ? "race to the FINISH before the floor collapses" : "race to the FINISH")}"
                    : $"RACE {StageAt(st.first - 1)?.number ?? st.number - 1} COMPLETE — {alive} contestant{Plural(alive)} advance to RACE {st.number}: {st.Title}";
            if (st.first == 0) return $"STAGE {st.number} / {StageTotal}: {st.Title} — {alive} contestant{Plural(alive)} · {what}";
            var prev = StageAt(st.first - 1);
            return $"STAGE {(prev != null ? prev.number : st.number - 1)} COMPLETE — {alive} contestant{Plural(alive)} advance to STAGE {st.number}: {st.Title}";
        }

        /// <summary>Card when a course hands the contestants back to the ART03 arena.</summary>
        public string StageCardForArena()
        {
            var st = CurrentStage;
            if (st == null) return null;
            int alive = LivingContestants;
            var prev = StageAt(st.first - 1);
            return $"STAGE {(prev != null ? prev.number : st.number - 1)} COMPLETE — {alive} contestant{Plural(alive)} advance to STAGE {st.number}: {st.Title}";
        }

        public int Eliminations => Mathf.Max(0, AttemptPopulation - LivingContestants);

        string CompetitionHeader(RunStateMachine r)
        {
            var st = StageAt(r.MinigameIndex);
            if (st == null) return null;
            bool dev = sequenceConfig != null && sequenceConfig.IsDevLaunch;
            if (st.course != null)
                return IsA7Sequence ? $"RACE {st.number} OF {StageTotal} · {st.Title}{(dev ? " · DEV LAUNCH" : "")}" : $"STAGE {st.number} / {StageTotal} · {st.Title}{(dev ? " · DEV LAUNCH" : "")}";
            int k = r.MinigameIndex - st.first + 1;
            return $"STAGE {st.number} / {StageTotal} · {st.Title} · MINIGAME {k} / {st.count} · {r.CurrentMinigame.displayName}{(dev ? " · DEV LAUNCH" : "")}";
        }

        string CompetitionLine()
        {
            var st = CurrentStage;
            if (st == null) return null;
            string field = $"{LivingContestants} alive · {Eliminations} out";
            if (st.course != null)
            {
                var c = st.course;
                if (!c.IsCurrentLevel) return $"STAGE {st.number} · {st.Title} · {field}";
                var m = c.ActiveModule;
                if (run.State == RunState.Intro) return $"STAGE {st.number} · {c.PhaseCount} MODULES · {c.TotalPhaseSeconds:0} s · {field} · GET READY";
                if (run.State != RunState.Wave) return $"STAGE {st.number} COMPLETE · {field}";
                if (c.Free) return ContinuousLine(new CompetitionStageRuntimeView { number = st.number }, c, field); // TNC-NPC-006 Addendum 01
                if (m == null) return $"STAGE {st.number} · MODULE 1/{c.PhaseCount} · GO! · {field}"; // first live frame, before the phase ticks
                var cfg = c.config;
                string obj = cfg.completionRule == L02CompletionRule.RequireFinalArea && c.LastModule != null && c.LastModule.finalZone != null
                    ? $" · FINAL AREA {c.HumanFinalZoneSeconds:0.0}/{cfg.finalZoneSeconds:0} s" : " · SURVIVE";
                float left = Mathf.Max(0f, c.TotalPhaseSeconds - c.LevelSeconds);
                return $"STAGE {st.number} · MODULE {c.Phase + 1}/{c.PhaseCount} {m.displayName.ToUpperInvariant()} · next gate {c.PhaseRemaining:0} s · {Mathf.FloorToInt(left / 60f)}:{Mathf.FloorToInt(left % 60f):00} left · {field}{obj}";
            }
            int k = run.MinigameIndex - st.first + 1;
            return $"STAGE {st.number} · {st.Title} · MINIGAME {k}/{st.count} · {field}";
        }

        // ---------------- TNC-NPC-003: Level 02 on the runtime path ----------------

        /// <summary>
        /// Appends Level 02 (a runtime COPY of the generated level asset, configured from <see cref="Level02Config"/>) to the runtime path,
        /// in READY before the first run. Full path: ART03's minigames + Level 02 (index 4), so the run's single victory bank follows Level 02.
        /// Development launches replace the minigames with Level 02 (or one module). No asset is written.
        /// </summary>
        void BuildLevel02Path()
        {
            var cfg = Level02Cfg;
            if (level02 == null || cfg == null || !cfg.enableLevel02) { Level02Report = "Level 02 OFF (CP3 path)"; if (level02 != null) level02.RuntimeLevel = null; return; }
            if (level02.levelAsset == null || run.path == null || run.State != RunState.Ready) { Level02Report = "Level 02 not built (no level asset); CP3 path"; Debug.LogError("[NPC003] " + Level02Report, this); return; }
            string problem = level02.BuildSequence(cfg.launchMode);
            if (problem != null) Debug.LogError("[NPC003] " + problem, this);
            if (level02.PhaseCount <= 0) { Level02Report = "Level 02 has no playable modules; CP3 path"; return; }
            string pace = cfg.launchMode == L02LaunchMode.FullPath || cfg.launchMode == L02LaunchMode.Level02Only ? cfg.ValidatePacing() : null;
            if (pace != null) Debug.LogWarning("[NPC003] " + pace, cfg);
            var lv = BuildRuntimeLevel(cfg);
            var p = run.path.name.Contains("[NPC") ? run.path : Instantiate(run.path);
            if (!p.name.Contains("[NPC")) p.name = run.path.name + " [NPC003]";
            p.name += " +L02";
            if (cfg.launchMode == L02LaunchMode.FullPath) p.minigames.Add(lv);
            else
            {
                p.minigames = new List<DeathDebtLevelDefinition> { lv };
                p.rewardChest = null; // development launches: the chest belongs to ART03's minigame 3
            }
            level02.RuntimeLevel = lv;
            run.path = p;
            run.ApplySource();
            Level02Report = $"{level02.LaunchDescription}: {level02.PhaseCount} phases, {level02.TotalPhaseSeconds:0} s, completion {cfg.completionRule}, collapse {(cfg.collapseEnabled ? cfg.collapseConsequence.ToString() : "off")}";
            Debug.Log("[NPC003] " + Level02Report);
        }

        DeathDebtLevelDefinition BuildRuntimeLevel(Level02Config cfg) => BuildRuntimeLevel(level02, cfg);

        DeathDebtLevelDefinition BuildRuntimeLevel(Level02Controller level02, Level02Config cfg)
        {
            var src = level02.levelAsset;
            var c = Instantiate(src);
            c.name = src.name;
            var waves = new List<LevelWave>();
            for (int i = 0; i < level02.PhaseCount; i++)
            {
                var mod = level02.PhaseModule(i);
                float secs = level02.PhaseSecondsAt(i);
                LevelWave w = null;
                foreach (var sw in c.hazards.waves) if (sw != null && sw.waveId == mod.moduleId) { w = sw; break; }
                if (w == null) w = new LevelWave { waveId = mod.moduleId, label = mod.displayName, mode = WaveMode.Authored };
                w.enabled = true;
                w.label = mod.displayName;
                w.activeSeconds = Mathf.Max(1f, secs);
                if (!cfg.cannonsEnabled) w.groups.Clear();
                foreach (var g in w.groups)
                    foreach (var sp in g.spawners)
                    {
                        sp.interval = Mathf.Max(0.3f, sp.interval * cfg.cannonIntervalScale);
                        sp.count = 0;
                        sp.duration = Mathf.Max(0.5f, secs - sp.delay);
                    }
                waves.Add(w);
            }
            float total = level02.TotalPhaseSeconds;
            bool continuous = cfg.progression != L02Progression.TimedGates;
            if (continuous && waves.Count > 0)
            {
                // TNC-NPC-006 Addendum 01 (alternative A): one wave holds every module's cannon groups for the whole stage; each emission
                // stays bound to its own module's cannon, fires at its own interval, and only while someone races in that module.
                var merged = new LevelWave { waveId = level02.courseId + "-ALL", label = "All modules (continuous)", mode = waves[0].mode, enabled = true, activeSeconds = Mathf.Max(1f, total) };
                foreach (var w in waves)
                    foreach (var g in w.groups)
                    {
                        foreach (var sp in g.spawners) sp.duration = Mathf.Max(0.5f, total - sp.delay);
                        merged.groups.Add(g);
                    }
                waves = new List<LevelWave> { merged };
            }
            c.hazards.waves = waves;
            var last = level02.LastModule;
            c.externalRulesetId = continuous ? QualifyRulesetId : "";
            if (continuous)
            {
                // GD-26: the stage is decided by individual qualification (the course controller reports it); no Area Control timer.
                c.objective = new LevelObjective { type = Core.Objectives.ObjectiveType.Survival, timeLimitSeconds = total };
                c.markers.RemoveAll(m => m != null && m.label == Level02Controller.FinalMarkerLabel);
                c.economy.briefing = cfg.progression == L02Progression.Pursuit
                    ? $"Reach the finish within {total:0} s. Modules COLLAPSE behind you on a schedule — keep moving. {(cfg.cashPickups ? "Optional cash on the course: worth the risk?" : "")}"
                    : $"Race to the finish within {total:0} s. Everyone who finishes in time qualifies.";
                c.economy.penalty = Core.Run.PenaltyKind.None;
                return c;
            }
            bool finalArea = cfg.completionRule == L02CompletionRule.RequireFinalArea && last != null && last.finalZone != null && HasFinalMarker(c);
            c.objective = new LevelObjective { timeLimitSeconds = total };
            if (finalArea)
            {
                c.objective.type = Core.Objectives.ObjectiveType.Combination;
                c.objective.order = Core.Objectives.CombinationOrder.Simultaneous;
                c.objective.components = new List<ObjectiveComponent>
                {
                    new ObjectiveComponent { type = Core.Objectives.ObjectiveType.Survival, timeLimitSeconds = total },
                    new ObjectiveComponent { type = Core.Objectives.ObjectiveType.AreaControl, timeLimitSeconds = total, requiredSeconds = cfg.finalZoneSeconds,
                                             areaMode = Core.Objectives.AreaControlMode.Cumulative, markerLabels = new List<string> { Level02Controller.FinalMarkerLabel } },
                };
                c.economy.briefing = $"Survive {total:0} s across {level02.PhaseCount} modules. Gates open as the clock runs; old floors COLLAPSE. Reach the FINAL AREA and spend {cfg.finalZoneSeconds:0} s there.";
            }
            else
            {
                c.objective.type = Core.Objectives.ObjectiveType.Survival;
                c.markers.RemoveAll(m => m != null && m.label == Level02Controller.FinalMarkerLabel);
                c.economy.briefing = $"Survive {total:0} s across {level02.PhaseCount} module{(level02.PhaseCount == 1 ? "" : "s")}. Gates open as the clock runs; old floors COLLAPSE.";
            }
            c.economy.penalty = cfg.outsideFinalAreaPenalty;
            // TNC-NPC-006 GD-22: the final-area marker always follows the live module's FinalZone (one source for the human's Area
            // Control and the NPCs' final-area seconds; a stale generated marker can never sit inside a sweep).
            if (finalArea)
                foreach (var mk in c.markers)
                    if (mk != null && mk.label == Level02Controller.FinalMarkerLabel)
                    { var fz = last.finalZone.position; mk.position = new Vector2(fz.x, fz.z); mk.radius = last.finalZoneRadius; }
            return c;
        }

        static bool HasFinalMarker(DeathDebtLevelDefinition lv)
        {
            foreach (var m in lv.markers) if (m != null && m.label == Level02Controller.FinalMarkerLabel && m.kind == ObjectiveMarkerKind.ControlZone) return true;
            return false;
        }

        void SetupCourseBridges()
        {
            courseBridges.Clear();
            foreach (var a in pool) courseBridges.Add(AddCourseParts(a.gameObject, a, a.Reaction, a.Motor));
            humanBridge = AddCourseParts(human.gameObject, null, humanReaction, human);
            courseBridges.Add(humanBridge);
        }

        ContestantCourseBridge AddCourseParts(GameObject go, ContestantAgent a, HazardLabReactionController r, FirstPersonPlayerMotor m)
        {
            var b = go.GetComponent<ContestantCourseBridge>();
            if (b == null) b = go.AddComponent<ContestantCourseBridge>();
            b.Bind(this, a, r, m);
            var rider = go.GetComponent<CourseKit.CourseGroundRider>();
            if (rider == null) rider = go.AddComponent<CourseKit.CourseGroundRider>();
            rider.motor = m;
            rider.controller = m.GetComponent<CharacterController>();
            return b;
        }

        /// <summary>Level 02 transition: the human and every LIVING NPC go to the start grid (eliminated ones stay out). Returns NPCs moved.</summary>
        public int TransferLivingTo(List<Vector3> spawns, float yaw)
        {
            if (spawns.Count == 0) return 0;
            var order = new List<Vector3>(spawns);
            var rng = new System.Random(config.seed * 13 + attemptIndex);
            for (int i = order.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (order[i], order[j]) = (order[j], order[i]); }
            int k = 0;
            if (!humanHealth.IsDefeated) ResetHumanTo(order[k++ % order.Count], yaw);
            int moved = 0;
            foreach (var a in roster)
            {
                if (!a.Alive) continue;
                var pos = order[k % order.Count];
                if (k >= order.Count) pos += new Vector3(((k / order.Count) % 2 == 0 ? 0.6f : -0.6f), 0f, 0.6f); // more contestants than slots
                k++;
                a.TransferTo(pos, yaw);
                moved++;
            }
            if (humanBrain != null) humanBrain.OnTransferred();
            return moved;
        }

        public void ResetHumanTo(Vector3 pos, float yaw)
        {
            if (knockdownCamera != null) knockdownCamera.End();
            if (humanReaction != null && humanReaction.Current != HazardLabReactionController.State.Controlled) humanReaction.ResetState("level transfer");
            human.Teleport(pos, yaw);
            if (humanInput != null) humanInput.SnapYaw(yaw);
            if (humanBrain != null) humanBrain.OnTransferred();
        }

        /// <summary>Finale accepted after Level 02 / NPC-005 course → ART03 stage: the human goes to the ART03 spawn, living NPCs to free spots round the ART03 arena (no reset of health).</summary>
        public void ReturnContestantsToArena(string why)
        {
            var spawnPos = restart != null && restart.spawnPoint != null ? restart.spawnPoint.position : Vector3.zero;
            float spawnYaw = restart != null && restart.spawnPoint != null ? restart.spawnPoint.eulerAngles.y : 0f;
            if (!humanHealth.IsDefeated) ResetHumanTo(spawnPos, spawnYaw);
            var rng = new System.Random(config.seed * 17 + attemptIndex);
            var used = new List<Vector3> { spawnPos };
            float R = ArenaRadius - Mathf.Max(1.5f, config.wallMargin);
            foreach (var a in roster)
            {
                if (!a.Alive) continue;
                var pos = FreeRingPoint(rng, used, spawnPos, R);
                used.Add(pos);
                var toCenter = ArenaCenter - pos;
                a.TransferTo(pos, Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg);
            }
            if (!string.IsNullOrEmpty(why)) Announce(why, 3f);
        }

        Vector3 FreeRingPoint(System.Random rng, List<Vector3> used, Vector3 spawnPos, float R)
        {
            float r = human.tuning.playerRadius, h = human.tuning.playerHeight;
            Vector3 pos = Vector3.zero;
            for (int tries = 0; tries < 300; tries++)
            {
                float ang = (float)(rng.NextDouble() * Math.PI * 2.0);
                float rad = Mathf.Lerp(3f, R, Mathf.Sqrt((float)rng.NextDouble()));
                pos = ArenaCenter + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * rad;
                pos.y = spawnPos.y;
                bool ok = (pos - spawnPos).sqrMagnitude >= 2.5f * 2.5f;
                foreach (var u in used) if (ok && (pos - u).sqrMagnitude < 1.5f * 1.5f) ok = false;
                if (ok && Physics.CheckCapsule(pos + Vector3.up * (r + 0.05f), pos + Vector3.up * (h - r), r, ~0, QueryTriggerInteraction.Ignore))
                {
                    var hits = Physics.OverlapCapsule(pos + Vector3.up * (r + 0.05f), pos + Vector3.up * (h - r), r, ~0, QueryTriggerInteraction.Ignore);
                    foreach (var c in hits) if (!contestantColliders.Contains(c)) { ok = false; break; }
                }
                if (ok) return pos;
            }
            return pos;
        }

        /// <summary>The pit rule for the human (Level 02 live, lethal mode): a real death through the existing penalty path.</summary>
        public void HumanFell(string where)
        {
            feed.Add(new FeedEntry { text = "YOU fell into the pit" + (where.Length > 0 ? " — " + where : ""), time = Time.unscaledTime });
            humanHealth.ApplyPenaltyDamage(Mathf.Max(1, humanHealth.Current), "Fell into the pit" + (where.Length > 0 ? " — " + where : ""),
                new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
        }

        public string TransitionCard { get; private set; } = "";
        public float TransitionCardUntil { get; private set; }
        public float TransitionCardStart { get; private set; }
        public void ShowTransitionCard(string text, float seconds)
        {
            TransitionCard = text;
            TransitionCardStart = Time.unscaledTime;
            TransitionCardUntil = Time.unscaledTime + seconds;
            Debug.Log("[NPC003] " + text);
        }

        readonly RaycastHit[] groundHits = new RaycastHit[6];
        /// <summary>Is there walkable ground below <paramref name="from"/> within <paramref name="depth"/> (contestants, triggers and loose bodies ignored)?</summary>
        public bool GroundBelow(Vector3 from, float depth, out L02CollapseFloor floor)
        {
            floor = null;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, groundHits, depth, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; bool found = false;
            for (int i = 0; i < n; i++)
            {
                var c = groundHits[i].collider;
                if (c == null || contestantColliders.Contains(c)) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                if (groundHits[i].distance < best) { best = groundHits[i].distance; floor = c.GetComponentInParent<L02CollapseFloor>(); found = true; }
            }
            return found;
        }

        readonly RaycastHit[] floorHits = new RaycastHit[8];
        /// <summary>
        /// TNC-NPC-006 GD-19: like <see cref="GroundBelow"/> but with a thin sphere (radius 0.12 m), so the 3 cm seams between floor tiles
        /// (and door thresholds on them) read as floor. A plain ray through a seam reported "no floor" and made the edge guard brake
        /// at the Door Gauntlet's first door row (it sits on a tile seam). Contestants, triggers and loose bodies are ignored.
        /// </summary>
        public bool FloorBelow(Vector3 from, float depth, out L02CollapseFloor floor)
        {
            floor = null;
            const float r = 0.12f;
            int n = Physics.SphereCastNonAlloc(from + Vector3.up * r, r, Vector3.down, floorHits, depth, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; bool found = false;
            for (int i = 0; i < n; i++)
            {
                var c = floorHits[i].collider;
                if (c == null || contestantColliders.Contains(c)) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                if (floorHits[i].distance <= 0f && floorHits[i].point == Vector3.zero) continue; // started inside (a wall / door slab): not a floor
                if (floorHits[i].distance < best) { best = floorHits[i].distance; floor = c.GetComponentInParent<L02CollapseFloor>(); found = true; }
            }
            return found;
        }

        /// <summary>Production HUD header (LoopHudView seam): level-aware titles in this scene only.</summary>
        string HudHeader(RunStateMachine r)
        {
            if (r == null || r.CurrentMinigame == null) return null;
            if (r.InFinale) return null;
            if (CompetitionActive) return CompetitionHeader(r); // TNC-NPC-005
            bool l02On = level02 != null && level02.RuntimeLevel != null;
            if (l02On && r.CurrentMinigame == level02.RuntimeLevel)
                return level02.PhaseCount == 1 && Level02Cfg.launchMode == L02LaunchMode.SingleModule
                    ? $"LEVEL 2 · MODULE TEST · {level02.PhaseModule(0).displayName}"
                    : $"LEVEL 2 / 2 · MODULAR SURVIVAL";
            if (l02On && Level02Cfg.launchMode == L02LaunchMode.FullPath)
                return $"LEVEL 1 / 2 · MINIGAME {r.MinigameIndex + 1} / {r.MinigameCount - 1} · {r.CurrentMinigame.displayName}";
            return null;
        }

        /// <summary>One HUD line: level, module, time, objective (TNC-NPC-003 §9).</summary>
        public string LevelLine
        {
            get
            {
                if (run == null || run.Session == null) return "";
                if (run.InFinale) return "FINALE · THE GAUNTLET";   // QA-N3-05: before the terminal check (the Finale follows the bank)
                if (run.Session.IsTerminal && run.State != RunState.Victory && run.State != RunState.Defeat) return "";
                if (CompetitionActive) return CompetitionLine() ?? ""; // TNC-NPC-005
                bool l02On = level02 != null && level02.RuntimeLevel != null;
                if (l02On && level02.IsCurrentLevel)
                {
                    var m = level02.ActiveModule;
                    if (run.State == RunState.Intro) return $"LEVEL 2 · {level02.PhaseCount} MODULES · {level02.TotalPhaseSeconds:0} s · GET READY";
                    if (m == null) return "LEVEL 2";
                    string obj = Level02Cfg.completionRule == L02CompletionRule.RequireFinalArea && level02.LastModule != null && level02.LastModule.finalZone != null
                        ? $"  ·  FINAL AREA {level02.HumanFinalZoneSeconds:0.0}/{Level02Cfg.finalZoneSeconds:0} s" : "";
                    float left = Mathf.Max(0f, level02.TotalPhaseSeconds - level02.LevelSeconds);
                    return $"LEVEL 2 · MODULE {level02.Phase + 1}/{level02.PhaseCount} {m.displayName.ToUpperInvariant()} · next gate {level02.PhaseRemaining:0} s · {Mathf.FloorToInt(left / 60f)}:{Mathf.FloorToInt(left % 60f):00} left{obj}";
                }
                if (l02On && Level02Cfg.launchMode == L02LaunchMode.FullPath)
                    return $"LEVEL 1 / 2 · ART03 · MINIGAME {run.MinigameIndex + 1}/{run.MinigameCount - 1}";
                return "";
            }
        }

        // ---------------- NPC-002: human ragdoll parity ----------------

        void SetupHumanRagdoll()
        {
            if (!config.humanRagdoll || humanRig == null) return;
            humanReaction = human.GetComponent<HazardLabReactionController>();
            if (humanReaction == null) humanReaction = human.gameObject.AddComponent<HazardLabReactionController>();
            humanReaction.motor = human;
            humanReaction.characterRig = humanRig;
            humanReaction.observer = null;
            humanReaction.Profile = RagdollProfile;
            if (config.humanKnockdownCamera)
            {
                var gameplayCam = human.cameraRig != null ? human.cameraRig.GetComponentInChildren<Camera>() : Camera.main;
                var go = new GameObject("NPC002_KnockdownCamera");
                go.SetActive(false); // configure before its Awake (it checks the gameplay camera there)
                var cam = go.AddComponent<Camera>();
                cam.enabled = false;
                knockdownCamera = go.AddComponent<CourseKit.CourseKnockdownCamera>();
                knockdownCamera.gameplayCamera = gameplayCam;
                go.SetActive(true);
            }
        }

        void TickHumanKnockdown()
        {
            if (humanReaction == null) return;
            bool down = humanReaction.Current != HazardLabReactionController.State.Controlled;
            if (knockdownCamera != null)
            {
                if (down && !knockdownCamera.Active) knockdownCamera.Begin(() => humanReaction.BodyPoint(), humanReaction.LastImpact.direction);
                else if (!down && knockdownCamera.Active) knockdownCamera.End();
            }
            if (down && humanReaction.Current != HazardLabReactionController.State.Dead && humanReaction.UncontrolledElapsed > config.knockdownWatchdogSeconds)
            {
                Debug.LogWarning($"[NPC002] Human down for {humanReaction.UncontrolledElapsed:F1}s; watchdog reset to standing.");
                humanReaction.ResetState("NPC002 watchdog");
            }
        }

        /// <summary>The human's hit: the original handler decides (Health, Guard, i-frames, Live gate); then the same ragdoll rule as NPCs.</summary>
        bool RouteHumanContact(Hazard h)
        {
            if (humanReaction != null && (humanReaction.Current == HazardLabReactionController.State.Ragdolled || humanReaction.Current == HazardLabReactionController.State.Dead))
            {
                HumanDownHitsIgnored++;
                return false; // down: contacts never reach Health (Hazard Lab default); the shot flies on
            }
            int before = humanHealth.Current;
            bool counted = registry.HitHandler != null && registry.HitHandler(h);
            if (!counted || humanReaction == null || !humanReaction.Ready) return counted;
            bool died = humanHealth.IsDefeated;
            int dmg = Mathf.Max(0, before - humanHealth.Current);
            if (!ShouldRagdoll(dmg, died)) return counted;
            var def = h != null ? h.definition : null;
            var at = h != null ? h.transform.position : human.transform.position + Vector3.up;
            humanReaction.RequestRagdoll(new HazardLabImpact
            {
                serial = ++humanImpactSerial,
                source = def != null ? def.name : "hazard",
                hazardInstanceId = h != null ? h.GetInstanceID() : 0,
                definition = def,
                hazardPosition = at,
                contactPoint = at,
                direction = h != null && h.Flight != null ? h.Flight.Direction : human.transform.forward,
                speed = def != null ? def.speed : 0f,
                outcome = HitOutcome.Applied,
                resolved = true,
                damage = dmg,
                healthAfter = humanHealth.Current,
                lethal = died,
                actorVelocity = human.Velocity,
                time = Time.time,
                frame = Time.frameCount,
            });
            HumanRagdolls++;
            return counted;
        }
        int humanImpactSerial;

        // ---------------- pool, looks, traits ----------------

        /// <summary>Creates the 19 contestant identities for <see cref="ContestantExperimentConfig.seed"/> (looks are unique, human's look excluded).</summary>
        void RebuildPool()
        {
            foreach (var a in pool) if (a != null) Destroy(a.gameObject);
            pool.Clear();
            byMotor.Clear();
            contestantColliders.Clear();
            builtSeed = config.seed;
            var looks = PickUniqueLooks(19, new System.Random(config.seed));
            var placeholderTraits = ContestantTraits.Sample(config.Profile(ContestantArchetype.Veteran), new System.Random(config.seed));
            for (int i = 0; i < 19; i++)
            {
                var go = new GameObject($"NPC_{i + 2:00}");
                go.SetActive(false);
                go.transform.SetParent(npcRoot, false);
                go.AddComponent<CharacterController>();
                go.AddComponent<FirstPersonPlayerMotor>();
                go.AddComponent<ContestantBrain>();
                var rigC = go.AddComponent<PlayerCharacterRig>();
                rigC.enabled = false; // never started for an NPC (no inspection camera, review keys or first-person sync)
                go.AddComponent<HazardLabReactionController>();
                var agent = go.AddComponent<ContestantAgent>();
                agent.Setup(this, i, placeholderTraits, looks[i], npcMovement);
                FirstPersonPlayerMotor.ConfigureController(agent.Controller, human.tuning);
                agent.Eliminated += OnNpcEliminated;
                go.SetActive(true); // Awake runs now, with tuning set
                agent.BuildBody(characterHeight);
                if (TncStyleMode.Current == TncStyleMode.Mode.GameShow) TncUniformTint.Apply(go, TncUniformTint.NpcPalette[i % TncUniformTint.NpcPalette.Length]); // TNC-NPC-007 uniforms
                agent.SetInRoster(false);
                pool.Add(agent);
                byMotor[agent.Motor] = agent;
                contestantColliders.Add(agent.Controller);
            }
            var hc = human.GetComponent<CharacterController>();
            if (hc != null) contestantColliders.Add(hc);
            // TNC-NPC-006 Addendum 01 (E6-18): a rebuild after READY (QaSetPopulation with a new seed) created NPCs WITHOUT their
            // CourseKit parts (bridge, CourseActor, ground rider), so doors, course impacts and moving platforms never saw them.
            if (ready) SetupCourseBridges();
        }

        List<CharacterLook> PickUniqueLooks(int count, System.Random rng)
        {
            int[] outfits = library != null && library.approvedIds != null && library.approvedIds.Length > 0 ? library.approvedIds : new[] { 4 };
            var all = new List<CharacterLook>();
            var skins = (SkinTone[])Enum.GetValues(typeof(SkinTone));
            var hairs = (HairStyle[])Enum.GetValues(typeof(HairStyle));
            var colours = (HairColor[])Enum.GetValues(typeof(HairColor));
            HumanLook = humanRig != null
                ? new CharacterLook { outfitId = humanRig.OutfitId != 0 ? humanRig.OutfitId : humanRig.startOutfitId, skin = humanRig.Skin, hair = humanRig.Hair, hairColor = humanRig.HairColour }
                : new CharacterLook { outfitId = -1 };
            foreach (var o in outfits) foreach (var s in skins) foreach (var h in hairs) foreach (var c in colours)
            {
                var look = new CharacterLook { outfitId = o, skin = s, hair = h, hairColor = c };
                if (!look.Equals(HumanLook)) all.Add(look);
            }
            for (int i = all.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (all[i], all[j]) = (all[j], all[i]); }
            // Spread outfits evenly (≤ ceil(19/7) each), then the head varies inside each outfit.
            var uses = new Dictionary<int, int>();
            foreach (var o in outfits) uses[o] = 0;
            var picked = new List<CharacterLook>();
            while (picked.Count < count && all.Count > 0)
            {
                int min = int.MaxValue;
                foreach (var kv in uses) min = Mathf.Min(min, kv.Value);
                int idx = all.FindIndex(l => uses.TryGetValue(l.outfitId, out var u) && u == min);
                if (idx < 0) idx = 0;
                picked.Add(all[idx]);
                if (uses.ContainsKey(all[idx].outfitId)) uses[all[idx].outfitId]++;
                all.RemoveAt(idx);
            }
            return picked;
        }

        // ---------------- roster: full reset / retry ----------------

        /// <summary>F8 / context menu: the full configured roster returns, session balances clear. In READY it applies now; otherwise at the next attempt.</summary>
        [ContextMenu("Full Roster Reset (F8)")]
        public void RequestFullReset()
        {
            if (!ready) return;
            if (run.State == RunState.Ready) ApplyFullReset(false, "Full roster reset");
            else
            {
                pendingFullReset = true;
                Announce($"Full roster reset queued: {config.npcCount} NPCs return at the next attempt");
            }
        }

        /// <summary>F9 / context menu: population 0 → 1 → 4 → 9 → 19 (applied as a full roster reset).</summary>
        [ContextMenu("Cycle Population (F9)")]
        public void CyclePopulation()
        {
            int[] steps = { 0, 1, 4, 9, 19 };
            int i = Array.IndexOf(steps, config.npcCount);
            config.npcCount = steps[(i + 1 + steps.Length) % steps.Length];
            RequestFullReset();
        }

        void ApplyFullReset(bool auto, string why)
        {
            pendingFullReset = false;
            if (config.seed != builtSeed) RebuildPool();
            rosterPopulation = Mathf.Clamp(config.npcCount, 0, pool.Count);
            var traitRng = new System.Random(config.seed ^ (rosterPopulation * 7349));
            var slots = config.ArchetypeSlots(rosterPopulation, traitRng);
            roster.Clear();
            for (int i = 0; i < pool.Count; i++)
            {
                var a = pool[i];
                a.SessionBalance = 0;
                if (i < rosterPopulation)
                {
                    a.ApplyTraits(ContestantTraits.Sample(config.Profile(slots[i]), traitRng), config.seed);
                    roster.Add(a);
                }
                else a.SetInRoster(false);
            }
            creditedRuns.Clear();
            splitByRun.Clear();
            targetRng = new System.Random(config.seed + 17);
            PlaceRoster();
            Announce(auto ? $"All NPC contestants were eliminated: the full roster of {rosterPopulation} returns (automatic reset)"
                          : $"{why}: {rosterPopulation} NPC contestant{(rosterPopulation == 1 ? "" : "s")} (seed {config.seed})", auto ? 6f : 4f);
        }

        /// <summary>Retry (any restart): only NPCs alive when the attempt ended come back; the rest stay out until a full reset.</summary>
        void OnRestarted()
        {
            if (!ready) return;
            foreach (var c in AllCourses) c.OnRestarted(); // every course root off and ART03 world rules back before anyone is placed
            FinishAttemptRecord("restart");
            if (knockdownCamera != null) knockdownCamera.End();
            if (humanReaction != null) humanReaction.ResetState("restart"); // the player was teleported to spawn; the body stands there
            if (pendingFullReset) { ApplyFullReset(false, "Full roster reset"); return; }
            var full = new List<int>();
            var alive = new List<int>();
            foreach (var a in roster) { full.Add(a.Index); if (a.Alive) alive.Add(a.Index); }
            var next = ContestantLogic.NextRoster(full, alive, config.autoResetWhenNoNpcs && rosterPopulation > 0, out bool auto);
            if (auto) { ApplyFullReset(true, ""); return; }
            var keep = new HashSet<int>(next);
            for (int i = roster.Count - 1; i >= 0; i--)
                if (!keep.Contains(roster[i].Index)) { roster[i].SetInRoster(false); roster.RemoveAt(i); }
            PlaceRoster();
        }

        /// <summary>Spawn placement (attempt start only): seeded points in a ring, spaced, clear of the human spawn and of solid props.</summary>
        void PlaceRoster()
        {
            attemptIndex++;
            var rng = new System.Random(config.seed * 31 + attemptIndex);
            var spawnPos = restart != null && restart.spawnPoint != null ? restart.spawnPoint.position : human.transform.position;
            var used = new List<Vector3> { spawnPos };
            float R = ArenaRadius - Mathf.Max(1.5f, config.wallMargin);
            float r = human.tuning.playerRadius, h = human.tuning.playerHeight;
            foreach (var a in roster)
            {
                Vector3 pos = Vector3.zero;
                bool ok = false;
                for (int tries = 0; tries < 300 && !ok; tries++)
                {
                    float ang = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float rad = Mathf.Lerp(3f, R, Mathf.Sqrt((float)rng.NextDouble()));
                    pos = ArenaCenter + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * rad;
                    pos.y = spawnPos.y;
                    ok = (pos - spawnPos).sqrMagnitude >= 2.5f * 2.5f;
                    foreach (var u in used) if (ok && (pos - u).sqrMagnitude < 1.5f * 1.5f) ok = false;
                    if (ok && Physics.CheckCapsule(pos + Vector3.up * (r + 0.05f), pos + Vector3.up * (h - r), r, ~0, QueryTriggerInteraction.Ignore))
                    {
                        // occupied by a prop? (ignore other contestants' controllers: they are being moved too)
                        var hits = Physics.OverlapCapsule(pos + Vector3.up * (r + 0.05f), pos + Vector3.up * (h - r), r, ~0, QueryTriggerInteraction.Ignore);
                        foreach (var c in hits) if (!contestantColliders.Contains(c)) { ok = false; break; }
                    }
                }
                used.Add(pos);
                var toCenter = ArenaCenter - pos;
                float yaw = Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg;
                a.PrepareForAttempt(pos, yaw);
            }
            AttemptPopulation = roster.Count + 1;
            extraShotCredits = 0f;
            ExtraShotsThisAttempt = 0;
            Metrics.BeginAttempt(this, attemptIndex);
            if (humanBrain != null) humanBrain.ResetForAttempt();
        }

        // ---------------- per frame ----------------

        void Update()
        {
            if (!ready) return;
            HandleHotkeys();
            ApplyImpactConfig();
            TickHumanKnockdown();
            livingNpcTransforms.Clear();
            livingPositions.Clear();
            livingNpcColliders.Clear();
            if (humanHealth != null && !humanHealth.IsDefeated) livingPositions.Add(human.transform.position);
            foreach (var a in roster)
            {
                if (!a.Alive) continue;
                livingNpcTransforms.Add(a.transform);
                livingPositions.Add(a.transform.position);
                livingNpcColliders.Add(a.Controller);
            }
            if (config.qaHumanInvulnerable) humanHealth.Invulnerable = true;
            else if (qaInvulnerableApplied) humanHealth.Invulnerable = false;
            qaInvulnerableApplied = config.qaHumanInvulnerable;

            bool live = run.State == RunState.Wave;
            if (live) { TickExtraShots(); TickZonePresence(Time.deltaTime); }
            // TNC-NPC-003: CourseKit hazards can only hurt anyone while Level 02 is live.
            var lc = Level02;
            bool courseLive = lc != null && lc.IsLive;
            foreach (var b in courseBridges) if (b != null && b.Actor != null) b.Actor.LabImmune = !courseLive;
            Metrics.Tick(this, live);
            // Feed expiry
            for (int i = feed.Count - 1; i >= 0; i--) if (Time.unscaledTime - feed[i].time > config.feedSeconds) feed.RemoveAt(i);
            if (humanBrain != null) TickQaDriver();
            // QA only: hold an accelerated clock (the run freezes with timeScale 0 and resumes with 1; this re-applies the QA scale).
            if (QaTimeScale > 1f && Time.timeScale > 0f && !Mathf.Approximately(Time.timeScale, QaTimeScale)) Time.timeScale = QaTimeScale;
        }

        // ---------------- TNC-NPC-004 GD-14: first / third person body presentation ----------------

        ThirdPersonCameraRig humanViewRig;
        bool humanViewRigLooked;

        /// <summary>
        /// The human's <see cref="PlayerCharacterRig"/> is disabled at run time in this scene (so its Character Lab inspection camera
        /// and F-key review hotkeys never run), which also stops its view sync. This mirrors exactly the two presentation lines of
        /// <c>PlayerCharacterRig.SyncPresentation</c>: full body while the camera is in (or blending to) third person, first-person
        /// body otherwise; in third person the body faces its travel direction. Skipped while the rig itself is enabled or the body
        /// is down (the ragdoll owns the body then).
        /// </summary>
        void LateUpdate()
        {
            if (!ready || humanRig == null || humanRig.enabled || humanRig.Presenter == null) return;
            if (!humanViewRigLooked) { humanViewRig = human.cameraRig != null ? human.cameraRig.GetComponent<ThirdPersonCameraRig>() : null; humanViewRigLooked = true; }
            if (humanViewRig == null) return;
            if (humanReaction != null && humanReaction.Current != HazardLabReactionController.State.Controlled) return;
            bool tp = humanViewRig.IsThirdPerson || humanViewRig.Blend > 0f;
            humanRig.Presenter.SetThirdPerson(tp);
            if (humanRig.Driver != null) humanRig.Driver.faceMovement = tp;
        }

        /// <summary>QA only (scripted journeys inside the QA-003 300 s limit): game-clock multiplier while unfrozen. 1 = off. Never in a playtest.</summary>
        [NonSerialized] public float QaTimeScale = 1f;
        bool qaInvulnerableApplied;

        void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.f8Key.wasPressedThisFrame) RequestFullReset();
            if (kb.f9Key.wasPressedThisFrame) CyclePopulation();
            if (kb.f11Key.wasPressedThisFrame) config.showDebugLabels = !config.showDebugLabels;
        }

        // ---------------- hits ----------------

        bool RouteContact(Hazard h, FirstPersonPlayerMotor m)
        {
            if (m == human) return RouteHumanContact(h); // the original handler decides; NPC-002 adds the ragdoll after an accepted hit
            return byMotor.TryGetValue(m, out var a) && a.TryHit(h, humanHealth);
        }

        public void ReportNpcDamage(ContestantAgent a, int damage, HazardDefinition def) => Metrics.NpcDamage(a, damage, def);

        void OnNpcEliminated(ContestantAgent a)
        {
            AddFeed($"{a.DisplayName} {a.Archetype} eliminated — {a.EliminationCause}", PresentationScope.Race); // A04: race news (names modules)
            Metrics.Elimination(this, a);
        }

        void OnHumanDamaged(int amount, string cause) => Metrics.HumanDamage(amount);
        void OnHumanDefeated(HazardDefinition def)
        {
            feed.Add(new FeedEntry { text = "YOU were eliminated — the attempt ends for everyone", time = Time.unscaledTime });
        }

        public IEnumerable<Collider> AllControllers()
        {
            foreach (var c in contestantColliders) yield return c;
        }

        // ---------------- targeting & pressure ----------------

        readonly List<Transform> targetCandidates = new List<Transform>();
        readonly List<double> targetWeights = new List<double>();

        Transform SelectTarget(HazardDefinition def)
        {
            if (!ready) return null;
            targetCandidates.Clear();
            targetWeights.Clear();
            var rc = Level02;
            bool region = rc != null && rc.IsLive;
            if (region && rc.Free) return SelectTargetContinuous(rc); // TNC-NPC-006 Addendum 01
            for (int pass = 0; pass < 2; pass++)
            {
                if (!humanHealth.IsDefeated && (!region || rc.InTargetRegion(human.transform.position))) { targetCandidates.Add(human.transform); targetWeights.Add(config.humanTargetWeight); }
                foreach (var a in roster)
                {
                    if (!a.Alive) continue;
                    if (region && !rc.InTargetRegion(a.transform.position)) continue;
                    targetCandidates.Add(a.transform);
                    targetWeights.Add(config.npcTargetWeight);
                }
                if (targetCandidates.Count > 0 || !region) break;
                region = false; // nobody in the active module: anyone living (never a dead target)
            }
            int i = ContestantLogic.PickWeighted(targetWeights, targetRng ??= new System.Random(config.seed + 17));
            return i >= 0 ? targetCandidates[i] : null; // null = the human (spawner default)
        }

        void OnShotTargeted(HazardDefinition def, Transform target, bool fromCannon)
        {
            bool isHuman = target == human.transform;
            ContestantAgent agent = null;
            if (!isHuman) foreach (var a in roster) if (a.transform == target) { agent = a; break; }
            if (agent != null) agent.ShotsTargeted++;
            Metrics.Shot(this, isHuman, issuingExtraShot);
            if (issuingExtraShot) return;
            lastScheduledDef = def;
            if (run.State == RunState.Wave)
            {
                double m = ContestantLogic.PopulationMultiplier(LivingNpcCount, config.populationMultiplierPerNpc, config.populationMultiplierMax);
                extraShotCredits = Mathf.Min(3f, extraShotCredits + (float)(m - 1.0));
            }
        }

        /// <summary>Supplemental shots (population pressure): issued on later frames, through the normal spawner, under a live cap.</summary>
        void TickExtraShots()
        {
            if (extraShotCredits < 1f || lastScheduledDef == null) return;
            if (registry.CountLive() >= config.extraShotLiveCap) return;
            issuingExtraShot = true;
            bool ok;
            try { ok = spawner.RequestSpawn(lastScheduledDef); }
            finally { issuingExtraShot = false; }
            if (!ok) return;
            extraShotCredits -= 1f;
            ExtraShotsThisAttempt++;
        }

        // ---------------- objectives ----------------

        readonly List<ObjectiveWorld.MarkerView> markers = new List<ObjectiveWorld.MarkerView>();
        int markersFrame = -1;
        readonly Dictionary<ContestantBrain, string> itemClaims = new Dictionary<ContestantBrain, string>();
        readonly Dictionary<string, int> claimCounts = new Dictionary<string, int>();

        void RefreshMarkers()
        {
            if (markersFrame == Time.frameCount) return;
            markersFrame = Time.frameCount;
            objectives.GetMarkers(markers);
            claimCounts.Clear();
            foreach (var kv in itemClaims) { claimCounts.TryGetValue(kv.Value, out int n); claimCounts[kv.Value] = n + 1; }
        }

        public string ObjectiveLabel
        {
            get
            {
                var spec = objectives != null ? objectives.Spec : null;
                return spec == null ? "roam" : spec.type == ObjectiveType.Collection ? "collect" : spec.type == ObjectiveType.AreaControl ? "zone" : spec.type == ObjectiveType.Combination ? "objective" : "survive";
            }
        }

        /// <summary>
        /// Where this contestant's objective is now: an untaken item (spread by claims, so a crowd doesn't chase one item) or a point
        /// inside a control zone (with a personal offset, so contestants spread over the zone). Null = Survival / nothing to do (roam).
        /// </summary>
        public Vector3? ObjectiveTargetFor(ContestantBrain brain, ContestantAgent agent, Vector3 self, Vector3 personalOffset)
        {
            var spec = objectives != null ? objectives.Spec : null;
            if (spec == null || spec.type == ObjectiveType.Survival) { itemClaims.Remove(brain); return null; }
            if (competition != null && !competition.ShouldPursue(agent, spec)) { itemClaims.Remove(brain); return null; } // NPC-004: qualified → roam / dodge
            RefreshMarkers();
            bool hasItems = false;
            foreach (var m in markers) if (!m.isZone && !m.taken) { hasItems = true; break; }
            if (hasItems)
            {
                itemClaims.TryGetValue(brain, out var mine);
                float best = float.MaxValue; ObjectiveWorld.MarkerView pick = default; bool found = false;
                foreach (var m in markers)
                {
                    if (m.isZone || m.taken) continue;
                    var p = new Vector3(m.position.x, self.y, m.position.y);
                    claimCounts.TryGetValue(m.id, out int claims);
                    if (m.id == mine) claims--;
                    float cost = (p - self).magnitude + Mathf.Max(0, claims) * 3f + (m.id == mine ? -1f : 0f);
                    if (cost < best) { best = cost; pick = m; found = true; }
                }
                if (found)
                {
                    itemClaims[brain] = pick.id;
                    return new Vector3(pick.position.x, self.y, pick.position.y);
                }
            }
            itemClaims.Remove(brain);
            float bestZ = float.MaxValue; Vector3? zone = null;
            foreach (var m in markers)
            {
                if (!m.isZone) continue;
                var p = new Vector3(m.position.x, self.y, m.position.y) + personalOffset * (m.radius * 0.85f); // TNC-NPC-007 E: spread over the whole zone (was 0.6)
                float d = (p - self).sqrMagnitude;
                if (d < bestZ) { bestZ = d; zone = p; }
            }
            return zone;
        }

        void OnItemCollected(string id, Transform by)
        {
            if (by == human.transform) Metrics.HumanItem();
            else foreach (var a in roster) if (a.transform == by) { a.ItemsCollected++; Metrics.NpcItem(); break; }
        }

        void TickZonePresence(float dt)
        {
            RefreshMarkers();
            foreach (var m in markers)
            {
                if (!m.isZone) continue;
                float r2 = m.radius * m.radius;
                foreach (var a in roster)
                {
                    if (!a.Alive) continue;
                    var p = a.transform.position;
                    if ((new Vector2(p.x, p.z) - m.position).sqrMagnitude <= r2) a.ZoneSeconds += dt;
                }
                var hp = human.transform.position;
                if (!humanHealth.IsDefeated && (new Vector2(hp.x, hp.z) - m.position).sqrMagnitude <= r2) Metrics.HumanZone(dt);
            }
        }

        readonly RaycastHit[] probeHits = new RaycastHit[8];

        /// <summary>Knee-height probe for solid props ahead (ignores contestants, ragdoll parts and triggers).</summary>
        public bool ObstacleAhead(Vector3 self, Vector3 dir, float distance, FirstPersonPlayerMotor selfMotor) => ObstacleAhead(self, dir, distance, selfMotor, null);

        /// <param name="ignore">TNC-NPC-006 GD-19: colliders under this transform are not obstacles (the door a contestant is going
        /// through: a closed real door opens only when touched, a fake one bumps; scoring it as a wall stopped everybody 1.4 m short).</param>
        public bool ObstacleAhead(Vector3 self, Vector3 dir, float distance, FirstPersonPlayerMotor selfMotor, Transform ignore)
        {
            if (dir.sqrMagnitude < 1e-6f) return false;
            int n = Physics.SphereCastNonAlloc(self + Vector3.up * 0.55f, 0.25f, dir, probeHits, distance, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = probeHits[i].collider;
                if (c == null || contestantColliders.Contains(c)) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue; // a limp body: never an obstacle
                if (probeHits[i].distance <= 0f) continue; // starting overlap (floor seam)
                // TNC-A7: a walkable slope ahead (normal within 60° of up) is floor, not a wall: the knee-height probe hit the A7 R1 45°
                // ramp 0.55 m ahead, every uphill heading scored as a wall and contestants held at the foot (0 finishers).
                if (probeHits[i].normal.y > 0.5f) continue;
                if (ignore != null && c.transform.IsChildOf(ignore)) continue;
                return true;
            }
            return false;
        }

        // ---------------- run events & payout ----------------

        void OnRunStarted()
        {
            var s = run.Session;
            if (s != null) s.VictoryShareResolver = ResolveVictoryShare;
            if (s != null && IsA7Sequence) s.OfferFinaleWithoutUnlock = true; // TNC-A7 D-A7-01 / R-01: the Final Gauntlet follows Race 3 in every run
            if (s != null && IsA7Sequence) { s.IntermissionBeforeVictory = true; s.RepeatBuysPerVisit = true; } // TNC-FINAL-001 D-F-05/06: 3rd shop + no limits
            run.KeepRunCardsThroughFinale = IsA7Sequence; // TNC-FINAL-001 A02 (mandatory gate): shop power-ups stay active through the Final Gauntlet
            npcCreditedMinigames.Clear();
            qaBuysThisVisit = 0;
            qaStressDone = false;
            if (s != null && competition != null && competition.config != null) s.EarningsMultiplier = (decimal)competition.config.earningsMultiplier; // NPC-004 GD-08
            LastVictory = null; // QA D-02: a previous run's payout record never outlives the next run's start
            if (config.hazardScheduleSeed != 0)
            {
                run.scheduler.SetSeed(config.hazardScheduleSeed);
                spawner.SetSeed(config.hazardScheduleSeed + 1);
            }
            targetRng = new System.Random(config.seed + 17 + attemptIndex * 1009);
            foreach (var a in pool) a.Purse.ResetForRun(); // TNC-NPC-006: every run starts with $0 carried, as the human's does
            HealLedger.Clear();
            walletAtRunStart = run.Economy != null ? run.Economy.Wallet : 0;
            debtAtRunStart = run.Economy != null ? run.Economy.Debt : 0;
            Metrics.RunStarted(this);
        }

        /// <summary>
        /// The victory bank asks for the human's share of the shared pot. Survivors = the human (alive by definition at a victory)
        /// + living NPCs. Cached per run id, so a save-failure retry gets the same answer under the same transaction id.
        /// </summary>
        long ResolveVictoryShare(long pot)
        {
            string runId = run.Session != null ? run.Session.RunId : "";
            if (!splitByRun.TryGetValue(runId, out var split))
            {
                split = ContestantLogic.SplitPot(pot, 1 + LivingNpcCount);
                splitByRun[runId] = split;
            }
            return split.sharePerSurvivor;
        }

        void OnStateChanged(RunState s)
        {
            if (s == RunState.Intermission) { qaVisitSerial++; qaBuysThisVisit = 0; }
            if (s == RunState.Wave && !string.IsNullOrEmpty(QaStressGrants) && !qaStressDone) QaGrantStress();
            // TNC-NPC-005: courses that are NOT current hear the change first (an outgoing course leaves before the incoming one).
            foreach (var c in AllCourses) if (c.RuntimeLevel != null && !c.IsCurrentLevel) c.OnRunStateChanged(s);
            foreach (var c in AllCourses) if (c.RuntimeLevel != null && c.IsCurrentLevel) c.OnRunStateChanged(s);
            if (s == RunState.Victory) CreditVictoryOnce();
            if (s == RunState.Resolve) CreditNpcEarnings();       // TNC-NPC-006 GD-17
            if (s == RunState.Intermission) OfferNpcHeals();      // TNC-NPC-006 GD-17 (the same moment the human's shop opens)
            if (s == RunState.Defeat || s == RunState.Victory || s == RunState.FinaleResult || s == RunState.Ending)
                Metrics.Outcome(this, s.ToString());
        }

        // ---------------- TNC-NPC-006 GD-17: NPC healing parity ----------------

        /// <summary>One NPC healing opportunity (every living NPC at every Intermission) and what it decided / paid (evidence).</summary>
        public struct HealRecord
        {
            public int minigame; public string who; public string archetype; public float risk;
            public int healthBefore, healthAfter, maxHealth; public long cashBefore, cashAfter, price, reserve; public int amount, healed;
            public NpcHealParity.Outcome outcome; public string why;
            public override string ToString() =>
                $"mg {minigame + 1} | {who} {archetype} risk {risk:0.00} | HP {healthBefore}→{healthAfter}/{maxHealth} | cash {cashBefore}→{cashAfter} (price {price}, reserve {reserve}, heal {amount}, healed {healed}) | {outcome} | {why}";
        }
        public readonly List<HealRecord> HealLedger = new List<HealRecord>();
        /// <summary>Earnings credited to NPC purses: (minigame, who, amount, rule).</summary>
        public readonly List<string> EarningLedger = new List<string>();

        /// <summary>
        /// At each minigame's Resolve: every LIVING NPC that met the minigame's own success rule earns exactly what the human's payout
        /// rule gives for it (scaled base − automatic deduction), into its own purse, once per minigame. Rules: a course stage = alive and
        /// (Timer Only, or the final-area seconds the human also needs); an individual ART03 objective (Collection / Area Control) = its
        /// own ledger qualification; any other ART03 minigame (Survival) = alive at the buzzer.
        /// </summary>
        // TNC-FINAL-001 A02 (F6): with the final shop, Race 3 passes through Resolve twice (minigame resolve, then the victory bank after
        // the shop). NPC earnings are credited once per minigame; the purse already refused a second credit, this also keeps the ledger clean.
        readonly HashSet<int> npcCreditedMinigames = new HashSet<int>();

        void CreditNpcEarnings()
        {
            if (!config.npcHealParity || run.CurrentMinigame == null || run.Session == null) return;
            if (!npcCreditedMinigames.Add(run.MinigameIndex)) return;
            var terms = run.CurrentMinigame.ToMinigameTerms();
            var econ = run.BalanceSettings != null ? run.BalanceSettings.ToEconomyConfig() : new Core.Economy.EconomyConfig();
            long earn = NpcHealParity.StageEarning(terms != null ? terms.Payout : 0, run.Session.EarningsMultiplier, econ.DeductionRate);
            int mg = run.MinigameIndex;
            Level02Controller course = null;
            foreach (var c in AllCourses) if (c.RuntimeLevel != null && c.IsCurrentLevel) course = c;
            bool individual = competition != null && competition.Current != null;
            foreach (var a in roster)
            {
                if (!a.Alive) continue;
                bool ok; string rule;
                if (course != null && course.Free)
                {
                    ok = course.IsQualified(a.DisplayName);
                    rule = ok && course.Qualification.TryGet(a.DisplayName, out var qe) ? $"qualified #{qe.position} at {qe.time:0.0} s" : "did not qualify";
                }
                else if (course != null)
                {
                    float need = course.config.completionRule == L02CompletionRule.RequireFinalArea ? course.config.finalZoneSeconds : 0f;
                    float had = 0f;
                    foreach (var pr in course.Progress) if (pr.who == a.DisplayName) had = pr.finalZoneSeconds;
                    ok = had >= need; rule = $"course final area {had:0.0}/{need:0} s";
                }
                else if (individual) { ok = competition.Ledger.IsQualified(a.Index); rule = "individual objective " + (ok ? "qualified" : "not qualified"); }
                else { ok = true; rule = "survived"; }
                if (ok && a.Purse.Credit(mg, earn)) EarningLedger.Add($"mg {mg + 1} | {a.DisplayName} | +{earn} → {a.Purse.carriedCash} | {rule}");
                else if (!ok) EarningLedger.Add($"mg {mg + 1} | {a.DisplayName} | +0 | {rule}");
            }
        }

        /// <summary>
        /// The Intermission (the human's shop is open now): every living NPC gets the same Heal opportunity — same price
        /// (<c>Session.HealPrice</c>), same amount (<c>RunBalance.HealAmount</c> at the NPC's Luck 0), same max-health clamp, once per
        /// intermission, paid from its own purse. The decision is the threshold policy (<see cref="NpcHealParity.Wants"/>).
        /// Eliminated NPCs are never offered anything (they stay eliminated).
        /// </summary>
        void OfferNpcHeals()
        {
            if (!config.npcHealParity || run.Session == null) return;
            long price = run.Session.HealPrice;
            int amount = run.BalanceSettings != null ? run.BalanceSettings.ToRunBalance().HealAmount(0) : 25;
            foreach (var a in roster)
            {
                a.Purse.healBoughtThisIntermission = false; // a new intermission (the human's flag resets the same way in CompleteResolve)
                if (!a.Alive) continue;
                var rec = new HealRecord
                {
                    minigame = run.MinigameIndex, who = a.DisplayName, archetype = a.Archetype.ToString(), risk = a.Traits.riskTolerance,
                    healthBefore = a.Health, maxHealth = a.MaxHealth, cashBefore = a.Purse.carriedCash, price = price, amount = amount,
                };
                // TNC-NPC-007 F6: an NPC spends only cash above its personal savings reserve (a share of its stage payouts), so
                // windfalls (pickups, treasure, first-place bonus) decide marginal heals. Reserve 0 = the NPC-006 behaviour.
                long spendable = a.Purse.carriedCash - NpcHealParity.Reserve(config.npcHealPolicy, a.Purse, a.Traits.riskTolerance);
                rec.reserve = a.Purse.carriedCash - spendable;
                if (!NpcHealParity.Wants(config.npcHealPolicy, a.Health, a.MaxHealth, spendable, price, a.Traits.riskTolerance, out var why))
                {
                    rec.outcome = a.Health >= a.MaxHealth ? NpcHealParity.Outcome.HealthFull : spendable < price ? NpcHealParity.Outcome.InsufficientFunds : NpcHealParity.Outcome.Declined;
                }
                else
                {
                    int hp = a.Health;
                    rec.outcome = NpcHealParity.TryBuyHeal(a.Purse, true, a.Alive, ref hp, a.MaxHealth, price, amount, out _);
                    if (rec.outcome == NpcHealParity.Outcome.Applied) rec.healed = a.Heal(hp - a.Health);
                }
                rec.why = why;
                rec.healthAfter = a.Health;
                rec.cashAfter = a.Purse.carriedCash;
                HealLedger.Add(rec);
                if (rec.outcome == NpcHealParity.Outcome.Applied) AddFeed($"{a.DisplayName} bought a Heal (+{rec.healed} HP, −${price:N0})");
            }
        }

        /// <summary>Credits each surviving NPC's session ledger exactly once per run (duplicate Victory callbacks are ignored).</summary>
        public bool CreditVictoryOnce()
        {
            var s = run.Session;
            if (s == null || s.Outcome != Core.Run.RunOutcome.NormalPathVictory) return false;
            if (!creditedRuns.Add(s.RunId)) return false;
            if (!splitByRun.TryGetValue(s.RunId, out var split)) split = ContestantLogic.SplitPot(Math.Max(0, s.VictoryPot), 1 + LivingNpcCount);
            var survivorsNpc = new List<string>();
            foreach (var a in roster) if (a.Alive) { a.SessionBalance += split.sharePerSurvivor; survivorsNpc.Add(a.DisplayName); }
            var tx = s.TerminalTransaction;
            LastVictory = new ContestantMetrics.VictoryRecord
            {
                runId = s.RunId, pot = split.pot, survivors = split.survivors, sharePerSurvivor = split.sharePerSurvivor,
                houseRemainder = split.houseRemainder, humanBanked = tx != null ? tx.WalletDelta : 0,
                walletBefore = walletAtRunStart, walletAfter = tx != null ? tx.WalletAfter : 0,
                debtAtRunStart = debtAtRunStart, debtAfter = tx != null ? tx.DebtAfter : 0,
                debtDeductionsThisRun = s.Stats.AutomaticDeductions, npcSurvivors = survivorsNpc.ToArray(),
            };
            Metrics.Victory(LastVictory);
            Debug.Log($"[NPC001] Victory split {split} — human banked {LastVictory.humanBanked}, NPC shares credited to {survivorsNpc.Count} session ledgers.");
            return true;
        }

        void FinishAttemptRecord(string why) => Metrics.EndAttempt(this, why);

        // ---------------- QA autopilot (scripted evidence; never in an HCD playtest) ----------------

        /// <summary>QA probes: work on a runtime copy so a probe never writes the HCD's config asset. Returns the copy.</summary>
        public ContestantExperimentConfig UseRuntimeConfigCopy()
        {
            if (config != null && !config.name.EndsWith("(QA copy)"))
            {
                config = Instantiate(config);
                config.name += " (QA copy)";
            }
            return config;
        }

        /// <summary>QA probes: turns the scripted human autopilot on (never used in an HCD playtest).</summary>
        public void EnableQaAutopilot() { if (humanBrain == null) EnableHumanAutopilot(); }

        /// <summary>QA probes: applies a population now (as a full reset), on the runtime config copy.</summary>
        public void QaSetPopulation(int npcs, int seed)
        {
            UseRuntimeConfigCopy();
            config.npcCount = Mathf.Clamp(npcs, 0, 19);
            config.seed = seed;
            ApplyFullReset(false, "QA population");
        }

        void EnableHumanAutopilot()
        {
            humanInput = new AIMotorInput(human);
            human.InputSource = humanInput;
            humanBrain = human.gameObject.AddComponent<ContestantBrain>();
            var vet = ContestantTraits.Sample(config.Profile(ContestantArchetype.Veteran), new System.Random(config.seed + 99));
            humanBrain.Bind(this, human, humanInput, vet, null, config.seed + 99);
            humanBrainRisk = vet.riskTolerance;
            Announce("QA AUTOPILOT: the human is driven by a Veteran brain (scripted evidence, not a playtest)", 6f);
        }

        float humanBrainRisk = 0.5f;
        int qaHealRetries;
        float qaNextAction;
        NarrativeDirector qaNarrative;

        /// <summary>Advances menus the human would press (Begin, Save + Continue, decline the finale, retry) at a fixed pace.</summary>
        void TickQaDriver()
        {
            if (Time.unscaledTime < qaNextAction) return;
            qaNextAction = Time.unscaledTime + 0.5f;
            if (qaNarrative == null) qaNarrative = FindFirstObjectByType<NarrativeDirector>();
            if (qaNarrative != null && qaNarrative.IsOpen)
            {
                // One confirm per armed card, as a player would (cards arm after a short delay).
                if (qaNarrative.IsArmed) { if (qaNarrative.CanSkip) qaNarrative.Skip(); else qaNarrative.Advance(); }
                return;
            }
            switch (run.State)
            {
                case RunState.Ready: run.BeginTrial(); break;
                case RunState.Intermission:
                    if (TncA7Show.Active && !TncA7Show.Instance.QaMayLeaveIntermission) break; // TNC-A7: standings → video → shop first
                    // TNC-NPC-006: the scripted human uses the shop's Heal like a player would (same threshold policy as the NPCs,
                    // Veteran risk), through the human's own production transaction (RunStateMachine.BuyHeal).
                    if (config.npcHealParity && run.Session != null && !run.Session.HealBoughtThisIntermission && run.Economy != null && qaHealDecidedVisit != qaVisitSerial)
                    {
                        qaHealDecidedVisit = qaVisitSerial;
                        int hb = humanHealth.Current; long cb = run.Economy.CarriedCash;
                        bool want = NpcHealParity.Wants(config.npcHealPolicy, hb, humanHealth.Max, cb, run.Session.HealPrice, humanBrainRisk, out var why);
                        // RC4 QA DRIVER ONLY (QA-A2 D-A2-05): with the A02 buy policy on, the scripted human tops up whenever it is hurt and
                        // can pay, as a player preparing for the Final Gauntlet would (the parity policy declined at 70 % HP).
                        if (!want && QaShopBuyCards && hb < humanHealth.Max && cb >= run.Session.HealPrice) { want = true; why = "QA driver: top up before the next race"; }
                        var rec = new HealRecord { minigame = run.MinigameIndex, who = "YOU", archetype = "Human (autopilot)", risk = humanBrainRisk, healthBefore = hb, maxHealth = humanHealth.Max, cashBefore = cb, price = run.Session.HealPrice, amount = run.Session.HealAmount, why = why };
                        if (want)
                        {
                            var r = run.BuyHeal();
                            if ((r == null || !r.IsApplied) && ++qaHealRetries <= 3) break; // the shop is not open yet: retried next tick (at most 3 times)
                            qaHealRetries = 0;
                            if (r == null || !r.IsApplied) { rec.outcome = NpcHealParity.Outcome.Declined; rec.why = "shop refused: " + (r != null ? r.Reason.ToString() : "no result"); HealLedger.Add(rec); run.SaveCash(); run.ContinueRun(); break; }
                            rec.outcome = NpcHealParity.Outcome.Applied; rec.healed = run.LastHealed;
                        }
                        else rec.outcome = hb >= humanHealth.Max ? NpcHealParity.Outcome.HealthFull : cb < run.Session.HealPrice ? NpcHealParity.Outcome.InsufficientFunds : NpcHealParity.Outcome.Declined;
                        rec.healthAfter = humanHealth.Current; rec.cashAfter = run.Economy.CarriedCash;
                        HealLedger.Add(rec);
                    }
                    if (QaShopBuyCards && QaBuyOneCard()) break; // TNC-FINAL-001 A02 QA: one legitimate purchase per tick, then Continue
                    run.SaveCash(); run.ContinueRun();
                    break;
                case RunState.Victory: if (run.FinaleOffered && !TncA7Show.Active) run.DeclineFinale(); break; // TNC-A7: the Final Gauntlet is mandatory (entered by TncA7Show)
            }
        }

        /// <summary>
        /// TNC-FINAL-001 A02 QA ONLY (dev builds / Editor journeys; off by default; never in a release build's normal flow): the scripted
        /// human also spends its legitimately earned cash on cards, the way a player would, through the production shop request
        /// (<see cref="RunStateMachine.BuyOffer"/>): one purchase per QA tick, preferring Guard, then a little movement
        /// (<see cref="QaMovementOwnedCap"/>), then mining and money cards, up to
        /// <see cref="QaShopMaxBuysPerVisit"/> per visit, keeping <see cref="QaShopReserve"/> cash. No cash is injected.
        /// </summary>
        public static bool QaShopBuyCards;

        /// <summary>
        /// TNC-FINAL-001 A02 STACKING STRESS — ENGINEERING / QA ONLY, LABELLED (Editor or development builds; never in a qualifying run):
        /// "C11:40,C09:20" grants those card picks (no cash involved) at the run's first live race, through the production
        /// <see cref="CardSelectionController.Grant"/> path, so stacked effects can be stress-tested. Logged as [QA-STRESS].
        /// </summary>
        public static string QaStressGrants = "";
        bool qaStressDone;
        public readonly List<string> QaStressLedger = new List<string>();

        void QaGrantStress()
        {
            qaStressDone = true;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            foreach (var part in QaStressGrants.Split(','))
            {
                var kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[1], out int n)) continue;
                CardDefinition card = null;
                foreach (var c in run.cards.pool) if (c != null && c.id == kv[0].Trim()) card = c;
                if (card == null) { QaStressLedger.Add($"{kv[0]}: not in pool"); continue; }
                int ok = 0;
                for (int i = 0; i < n; i++) if (run.cards.Grant(card)) ok++;
                QaStressLedger.Add($"{card.id} {card.displayName}: granted {ok}/{n} (picks now {run.cards.PickCount(card)})");
            }
            var f = human != null ? human.feel : null;
            QaStressLedger.Add(f != null ? $"feel {f.name}: jump {f.jumpHeight:0.00} m, run {f.moveSpeed:0.0}, sprint {f.sprintSpeed:0.0}, slide x{f.slideBoost:0.00} max {f.slideMaxSpeed:0.0}" : "no feel");
            foreach (var l in QaStressLedger) Debug.Log("[QA-STRESS] " + l);
#endif
        }
        public static int QaShopMaxBuysPerVisit = 30;
        public static long QaShopReserve = 0;
        /// <summary>QA ledger of the autopilot's purchases ("visit | card | price | result | cash after").</summary>
        public readonly List<string> QaBuyLedger = new List<string>();
        int qaVisitSerial, qaHealDecidedVisit = -1, qaBuysThisVisit;
        string qaLastOffersLogged;

        /// <summary>
        /// QA DRIVER ONLY (RC4, QA-B2 D-B2-06): the scripted driver steers by fixed waypoints and loses control above about ×1.7
        /// horizontal speed (A02 stacking stress), so its buy policy stops buying a movement card once it owns this many of it and
        /// spends the rest on Guard, mining and money cards. A player chooses freely; the game itself has no such limit. -1 = off.
        /// </summary>
        public static int QaMovementOwnedCap = 2;

        static bool QaIsEconomy(CardEffect e) =>
            e == CardEffect.TreasureBoost || e == CardEffect.CashPickupBoost || e == CardEffect.ContractBoost;

        static bool QaIsMovement(CardEffect e) =>
            e == CardEffect.RunSpeed || e == CardEffect.JumpHeight || e == CardEffect.FleetFeet || e == CardEffect.SlideSpeed;

        static readonly CardEffect[] QaBuyPreference =
        {
            CardEffect.SpareLife, CardEffect.JumpHeight, CardEffect.RunSpeed, CardEffect.MiningSpeed, CardEffect.MultiBlockMining,
            CardEffect.TreasureBoost, CardEffect.CashPickupBoost, CardEffect.FleetFeet, CardEffect.SlideSpeed,
            CardEffect.EarlyWarning, CardEffect.ContractBoost, CardEffect.HeadingTriangle,
        };

        bool QaBuyOneCard()
        {
            if (run.Session == null || run.Economy == null || qaBuysThisVisit >= QaShopMaxBuysPerVisit) return false;
            var cardsCtl = run.cards;
            int best = -1, bestRank = int.MaxValue;
            var why = new List<string>(); // A03 D-A3-03: every offer and why the driver took or skipped it
            for (int i = 0; i < run.Offers.Count; i++)
            {
                var c = run.Offers[i];
                if (c == null) { why.Add("(empty)"); continue; }
                string tag = $"{c.id} ${c.price:N0}";
                if (run.Economy.CarriedCash - c.price < QaShopReserve) { why.Add(tag + " skip:cash"); continue; }
                if (!run.Session.CanBuy(c.id, c.price)) { why.Add(tag + " skip:session"); continue; }
                if (cardsCtl != null && !cardsCtl.IsEligible(c)) { why.Add(tag + " skip:ineligible"); continue; }
                if (QaMovementOwnedCap >= 0 && QaIsMovement(c.effect) && cardsCtl != null && cardsCtl.PickCount(c) >= QaMovementOwnedCap) { why.Add(tag + " skip:movement cap"); continue; }
                int rank = Array.IndexOf(QaBuyPreference, c.effect); if (rank < 0) rank = 99;
                // RC4 QA DRIVER ONLY: after the last race, money cards earn nothing more; the driver keeps the cash instead.
                if (run.Session.IsLastMinigame && QaIsEconomy(c.effect)) { why.Add(tag + " skip:economy after last race"); continue; }
                why.Add(tag + " rank " + rank);
                if (rank < bestRank) { bestRank = rank; best = i; }
            }
            string offers = string.Join("; ", why);
            if (offers != qaLastOffersLogged)
            {
                qaLastOffersLogged = offers;
                Debug.Log($"[QA-BUY] visit {qaVisitSerial} offers (cash ${run.Economy.CarriedCash:N0}, guards {(humanHealth != null ? humanHealth.GuardCharges : -1)}): {offers}");
            }
            if (best < 0) return false;
            var card = run.Offers[best];
            var r = run.BuyOffer(best);
            qaBuysThisVisit++;
            QaBuyLedger.Add($"visit {qaVisitSerial} (mg {run.MinigameIndex + 1}{(run.Session.IsLastMinigame ? ", final shop" : "")}) | {card.id} {card.displayName} | ${card.price:N0} | {(r != null ? r.Status.ToString() : "null")} | cash ${run.Economy.CarriedCash:N0} | owned {(cardsCtl != null ? cardsCtl.PickCount(card) : -1)}");
            Debug.Log("[QA-BUY] " + QaBuyLedger[QaBuyLedger.Count - 1]);
            return r != null && r.IsApplied;
        }

        // ---------------- debug labels ----------------

        void OnGUI()
        {
            if (!ready || !config.showDebugLabels) return;
            var cam = Camera.main;
            if (cam == null) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 11 };
            foreach (var a in roster)
            {
                if (!a.gameObject.activeInHierarchy) continue;
                var sp = cam.WorldToScreenPoint(a.transform.position + Vector3.up * 2.3f);
                if (sp.z <= 0f) continue;
                var rect = new Rect(sp.x - 150f, Screen.height - sp.y - 18f, 300f, 36f);
                GUI.color = a.Alive ? Color.white : new Color(1f, 0.5f, 0.5f);
                GUI.Label(rect, a.DebugLine, style);
            }
            GUI.color = Color.white;
        }
    }
}
