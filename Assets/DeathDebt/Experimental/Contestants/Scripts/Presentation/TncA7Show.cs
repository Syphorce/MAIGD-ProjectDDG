using System.Collections.Generic;
using System.Linq;
using DeathDebt.Core.MinigameContracts;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 — the Assignment 7 show layer (HCD playtest feedback 2026-11-29), installed by the Director only when the A7 competition
    /// sequence is active. It never changes rules: it reads the run, the courses and the contestants and drives presentation:
    /// <list type="bullet">
    /// <item><b>Opening (slide 2):</b> on Race 1's intro the run is held while a show camera cuts host → threat behind the line → course to
    /// the FINISH; the host plays Show_Welcome / Show_Handoff, the crowd cheers, the lower third reads "Tonight's Competition / {stage}".</item>
    /// <item><b>HUD (slides 2/9):</b> HP + shield as a stack at the lower left; module banners shown to the HUMAN only as they approach a
    /// module's entrance and cleared on entry; tutorial prompts with the actual keyboard + gamepad bindings; a left notification area
    /// for cash, chests and Contract events (≤ 4 lines, ≤ 3 s each).</item>
    /// <item><b>Rank markers (slide 7):</b> crown on the CASH leader, devil horns on the cash last place (one <see cref="CashMarkers"/>).</item>
    /// <item><b>Results → shop (slides 7/8):</b> on every intermission: a held CASH STANDINGS beat (human highlighted), a local game-show
    /// video, then the opaque full-screen shop (gameplay HUD and race notices cleared); a curtain wipe only if the video fails.</item>
    /// <item><b>Contracts (slide 9):</b> rotation across runs (no immediate repeats when alternatives exist), the offer panel collapses
    /// after the decision, progress / completion / failure go to the notification area.</item>
    /// <item><b>Finale (D-A7-01 / R-01):</b> after Race 3 the normal-path Victory bank happens, then the existing Final Gauntlet is entered
    /// automatically through its own lifecycle (result, payout and ending screens unchanged).</item>
    /// </list>
    /// All timings TEMP.
    /// </summary>
    public class TncA7Show : MonoBehaviour
    {
        public static TncA7Show Instance { get; private set; }
        public static bool Active => Instance != null && Instance.isActiveAndEnabled;

        [Header("Timings (TEMP)")]
        public float standingsMinSeconds = 3.5f, standingsMaxSeconds = 14f, holdWatchdogSeconds = 24f, finaleEnterDelay = 3.5f;
        public float moduleBannerDistance = 12f;
        [Tooltip("TNC-FINAL-001 A01 (FINAL-BUG-004): seconds the HUD module banner introduces a module before it is consumed for the run.")]
        public float moduleBannerSeconds = 4.5f;
        // A01: each module's HUD banner is a one-time introduction per run (human only): first approach starts it, it ends after
        // moduleBannerSeconds or when the human enters the module, and never returns this run (resets, look-back, re-approach).
        readonly Dictionary<L02Module, float> bannerStartedAt = new Dictionary<L02Module, float>();
        readonly HashSet<L02Module> bannerConsumed = new HashSet<L02Module>();
        [Tooltip("Player-controlled advance from the standings (Enter / Space / gamepad A) after the minimum time; it also auto-advances at the max.")]
        public bool standingsPlayerAdvance = true;

        ContestantDirector director; RunStateMachine run; MinigameContractHost contracts; InputRouter input;
        readonly CashMarkers markers = new CashMarkers();
        readonly HashSet<TncTutorialMark.Action> taught = new HashSet<TncTutorialMark.Action>();
        readonly List<TncTutorialMark> marks = new List<TncTutorialMark>();
        Level02Controller marksFor; bool introDone; float holdStartedAt = -1f;
        enum Beat { None, Intro, Standings, Video, Shop, FinaleWait }
        Beat beat;
        /// <summary>QA: the current presentation beat (None / Intro / Standings / Video / Shop / FinaleWait).</summary>
        public string BeatName => beat.ToString();
        float shopOpenedAt = -1f;
        // TNC-FINAL-001 (TEMP): the human's movement cards work on a runtime CLONE of the motor's feel profile; the shared asset is never written.
        CardSelectionController cardsCtl;
        MovementFeelProfile feelOriginal, feelClone;
        string shopRaceLine = "RACE";
        /// <summary>QA autopilot gate: the intermission may continue only after standings → video → shop (shop open ≥ 2.5 s).</summary>
        public bool QaMayLeaveIntermission => beat == Beat.Shop && Time.unscaledTime - shopOpenedAt > 2.5f;
        TncStatusStack status; TncCashStandings standings; TncRankMarkers rank;
        VideoPlayer video; RenderTexture videoRt; GameObject videoCanvas;
        readonly List<Canvas> hiddenCanvases = new List<Canvas>();
        Camera showCam; float beatT;
        ContractPhase lastPhase; int lastCount = -1; string lastContract;
        float victoryAt = -1f;
        public string Log { get { return string.Join("\n", log); } }
        readonly List<string> log = new List<string>();
        public int StandingsShown { get; private set; }
        public int VideoPlays { get; private set; }
        public int VideoFailures { get; private set; }
        public int ShopsOpened { get; private set; }
        public string LastStandingsHumanLine { get; private set; } = "";

        public static TncA7Show Install(ContestantDirector d)
        {
            if (Instance != null) return Instance;
            var go = new GameObject("TNC A7 Show (presentation)");
            var s = go.AddComponent<TncA7Show>();
            s.director = d;
            return s;
        }

        void Awake() { Instance = this; }

        void Start()
        {
            run = director != null ? director.run : FindFirstObjectByType<RunStateMachine>();
            contracts = run != null ? run.contractHost : null;
            input = FindFirstObjectByType<InputRouter>();
            status = TncStatusStack.Ensure(); standings = TncCashStandings.Ensure(); rank = TncRankMarkers.Ensure();
            TncNotificationStack.Ensure(); TncControlPrompt.Ensure(); TncModuleBanner.Ensure(); TncLowerThird.Ensure();
            A7DoorBlast.Ensure();
            A7PlasmaPillar.Ensure();   // TNC-FINAL-001: Atrium plasma pillars on confirmed floor damage (listens to ContestantCourseBridge.DamageApplied)
            // TNC-FINAL-001 (HCD: the ticker overlapped the host subtitle): open narrative beats only after the ticker has cleared, and never drop our hold.
            NarrativeDirector.OpenGate = () => !TncLowerThird.Visible;
            NarrativeDirector.ReleaseOnlyOwnHold = true;
            if (run != null) { run.StateChanged += OnState; run.RunStarted += OnRunStarted; run.IntermissionChanged += MarkShopDirty; }
            if (contracts != null) contracts.Changed += OnContract;
            CardSelectionController.ExternalEffectApplied += OnCard;
            cardsCtl = FindFirstObjectByType<CardSelectionController>();
            if (cardsCtl != null) cardsCtl.PicksReset += ResetCards;
            CardSelectionController.ExternalCapacityReason = CapacityReason; // TNC-FINAL-001 A02: mining cards stop at their verified capacity
            TncPlayerContext.Changed += OnPlayerContext;                       // TNC-FINAL-001 A04: this show drives the human's context
            DriveContext();
            MinigameContractHost.CompactAfterDecision = true;
            MinigameContractHost.MultiplierFilter = m => 1m + (m - 1m) * (1m + (decimal)A7Economy.Human.contractPercent / 100m);
            NarrativeDirector.CompetitionName = () => CurrentTitle(true);
            QualificationShow.SuppressCrown = true;
            Note("installed");
        }

        void OnDestroy()
        {
            if (run != null) { run.StateChanged -= OnState; run.RunStarted -= OnRunStarted; run.IntermissionChanged -= MarkShopDirty; }
            if (contracts != null) contracts.Changed -= OnContract;
            CardSelectionController.ExternalEffectApplied -= OnCard;
            if (cardsCtl != null) cardsCtl.PicksReset -= ResetCards;
            if (CardSelectionController.ExternalCapacityReason == (System.Func<CardDefinition, int, string>)CapacityReason) CardSelectionController.ExternalCapacityReason = null;
            TncPlayerContext.Changed -= OnPlayerContext;
            TncPlayerContext.Release();
            RestoreMovement();
            MinigameContractHost.CompactAfterDecision = false; MinigameContractHost.MultiplierFilter = null;
            NarrativeDirector.CompetitionName = null; QualificationShow.SuppressCrown = false;
            NarrativeDirector.OpenGate = null; NarrativeDirector.ReleaseOnlyOwnHold = false;
            if (videoRt != null) videoRt.Release();
            if (Instance == this) Instance = null;
        }

        void Note(string s) { log.Add($"{Time.unscaledTime:0.00} {s}"); Debug.Log("[A7] " + s); }

        string CurrentTitle(bool titleCase)
        {
            var st = director != null ? director.CurrentStage : null;
            string t = st != null ? st.Title : "Tonight's Show";
            if (!titleCase) return t;
            return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant());
        }

        // =========================================================================================== run lifecycle

        void OnRunStarted()
        {
            TncPlayerContext.BeginRun(); // A04: everything shown or queued for the previous run is stale
            if (showCam != null) showCam.enabled = false; // A04: a restart during the opening never leaves the show camera on
            if (beat == Beat.Intro) beat = Beat.None;
            TncLowerThird.Hide();
            A7Economy.ResetForRun();
            RestoreMovement();
            markers.Reset();
            taught.Clear(); introDone = false; victoryAt = -1f;
            bannerStartedAt.Clear(); bannerConsumed.Clear(); // A01: module introductions reset only for a genuinely new run
            TncNotificationStack.ClearAll(); TncControlPrompt.HideAll(); TncModuleBanner.Hide();
            PlanContracts();
            Note("run started: economy boosts reset, contract plan " + (contracts != null ? string.Join(",", contracts.offeredIdsByMinigame.Select(x => x ?? "-")) : "n/a"));
        }

        void OnState(RunState s)
        {
            DriveContext(); // A04: the human's context follows the run state at once (also re-derived every frame)
            if (s == RunState.Intro && director != null && director.CurrentStage != null && director.CurrentStage.number == 1 && !introDone && !run.InFinale) BeginIntro();
            if (s == RunState.Intermission) BeginStandings();
            if (s != RunState.Intermission && (beat == Beat.Shop || beat == Beat.Standings || beat == Beat.Video)) EndShop();
            if (s == RunState.Victory) { victoryAt = Time.unscaledTime; beat = Beat.FinaleWait; Note($"victory: finale offered {run.FinaleOffered}"); }
            if (s == RunState.Wave) { TncLowerThird.Hide(); }
            if (s == RunState.Ending || s == RunState.FinaleResult || s == RunState.Defeat) { TncModuleBanner.Hide(); TncControlPrompt.HideAll(); Note("run ended in " + s); }
        }

        // =========================================================================================== frame

        void Update()
        {
            if (director == null || run == null) return;
            DriveContext();
            TickMirroredText();
            TickHud();
            TickMarkers();
            switch (beat)
            {
                case Beat.Intro: TickIntro(); break;
                case Beat.Standings: case Beat.Video: TickTransition(); break;
                case Beat.FinaleWait: TickFinale(); break;
            }
        }

        // TNC-FINAL-001 FINAL-BUG-001: the shop restyle is event-driven. It runs when the shop opens, after LoopHudView rebuilds the
        // intermission (run.IntermissionChanged), or when the offer row's cards are replaced. It runs in LateUpdate so it follows
        // LoopHudView's own refresh in the same frame. It used to run every frame and re-append the hint suffix (text accumulation).
        void LateUpdate()
        {
            if (beat != Beat.Shop) return;
            if (!shopStyleDirty && ShopRowRebuilt()) shopStyleDirty = true;
            if (!shopStyleDirty) return;
            shopStyleDirty = false;
            StyleShop();
        }

        void MarkShopDirty() { shopStyleDirty = true; }

        bool ShopRowRebuilt()
        {
            var row = shopRow != null && shopRow.panel != null ? shopRow : null;
            if (row == null) return shopRow != null || loopDoc == null;
            VisualElement first = row.childCount > 0 ? row[0] : null;
            return first != shopRowFirst || row.childCount != shopRowCount;
        }

        /// <summary>QA (FINAL-BUG-001 regression): how many times the shop restyle has run since load.</summary>
        public int ShopStylePasses { get; private set; }
        bool shopStyleDirty;
        VisualElement shopRow, shopRowFirst;
        int shopRowCount;
        public const string ThirdCardHintSuffix = " (third card: click / gamepad)";

        /// <summary>The instruction line for three cards, derived from LoopHudView's source text. Idempotent: text that already
        /// carries the suffix comes back unchanged, so re-styling never grows it.</summary>
        public static string ThreeCardHint(string source)
        {
            const string key = "buy a card [1] [2]";
            if (string.IsNullOrEmpty(source) || !source.StartsWith("Choose ONE: " + key) || source.Contains(ThirdCardHintSuffix)) return source;
            if (source.StartsWith("Choose ONE: " + key + " [3]")) return source; // D-A7-07 layout: LoopHudView already names key [3]
            return source.Replace(key, key + ThirdCardHintSuffix);
        }

        // =========================================================================================== A04: the human's presentation context

        /// <summary>
        /// TNC-FINAL-001 A04: derives the HUMAN's context (not the global race) from the run state, the finale and the human's own
        /// qualification on the current course, and publishes it to <see cref="TncPlayerContext"/>. Cheap; runs every frame and on
        /// every state change.
        /// </summary>
        void DriveContext()
        {
            if (run == null || director == null) return;
            var lv = director.Level02;
            bool qualified = lv != null && lv.IsCurrentLevel && lv.HumanQualified && run.State == RunState.Wave && !run.InFinale;
            var s = run.Session;
            bool finaleResolved = s != null && (s.Finale == DeathDebt.Core.Run.FinaleStage.Won || s.Finale == DeathDebt.Core.Run.FinaleStage.Failed);
            bool afterFinalShop = s != null && s.FinalShopDone; // RC5 D-UI3-01: the post-Shop-3 banking Resolve is the victory's
            TncPlayerContext.Set(TncPlayerContext.Derive(run.State, run.InFinale, qualified, finaleResolved, afterFinalShop), run.MinigameIndex);
        }

        // A04 (after-evidence A02_E1 p_00030: "TREASURE DIG", FINISH and door "?" signs read back-to-front from the dig): a TextMesh is
        // double-sided, so a sign seen from BEHIND shows mirrored text. Course signs the human sees from behind are hidden while seen so;
        // module titles keep their own lifecycle (never touched here) and nothing physical changes (renderer only, restored when faced).
        readonly List<MeshRenderer> mirrorHidden = new List<MeshRenderer>();
        readonly List<TextMesh> courseTexts = new List<TextMesh>();
        Level02Controller mirrorFor; float nextMirror, nextMirrorScan;
        /// <summary>QA: course signs currently hidden because the human sees them from behind.</summary>
        public int MirroredTextHidden => mirrorHidden.Count;

        void TickMirroredText()
        {
            if (Time.unscaledTime < nextMirror) return;
            nextMirror = Time.unscaledTime + 0.1f;
            var lv = director.Level02;
            var h = director.human;
            var cam = h != null && h.cameraRig != null ? h.cameraRig.GetComponentInChildren<Camera>() : null;
            if (lv != mirrorFor) { RestoreMirrored(); courseTexts.Clear(); mirrorFor = lv; nextMirrorScan = 0f; }
            // A04 D-UI-03 (RC4): signs built at runtime under the course (the qualification board, the FINISH marquee) appear after
            // the course is first seen, so the list is rescanned every second rather than once per course.
            if (lv != null && lv.levelRoot != null && Time.unscaledTime >= nextMirrorScan)
            {
                nextMirrorScan = Time.unscaledTime + 1f;
                courseTexts.Clear();
                CollectCourseTexts(lv.levelRoot);
            }
            if (cam == null || lv == null || !lv.IsCurrentLevel) { RestoreMirrored(); return; }
            Vector3 eye = cam.transform.position;
            foreach (var tm in courseTexts)
            {
                if (tm == null) continue;
                var r = tm.GetComponent<MeshRenderer>();
                if (r == null) continue;
                bool behind = Vector3.Dot(tm.transform.forward, eye - tm.transform.position) > 0f;
                bool hiddenByUs = mirrorHidden.Contains(r);
                if (behind && r.enabled && !hiddenByUs) { r.enabled = false; mirrorHidden.Add(r); }
                else if (!behind && hiddenByUs) { r.enabled = true; mirrorHidden.Remove(r); }
            }
        }

        void CollectCourseTexts(GameObject root)
        {
            foreach (var tm in root.GetComponentsInChildren<TextMesh>(true))
            {
                var title = tm.GetComponentInParent<TncModuleTitle>(true);
                if (title != null && System.Array.IndexOf(title.titles, tm) >= 0) continue; // module titles: their own lifecycle
                courseTexts.Add(tm);
            }
        }

        void RestoreMirrored()
        {
            foreach (var r in mirrorHidden) if (r != null) r.enabled = true;
            mirrorHidden.Clear();
        }

        /// <summary>QA: context changes this show has published (run lifetime of the scene).</summary>
        public int ContextChanges { get; private set; }

        void OnPlayerContext(PlayerContext from, PlayerContext to)
        {
            ContextChanges++;
            if (to == PlayerContext.Race || to == PlayerContext.Intro) return;
            // The human left the race (dig, results, shop, finale, end screens): its module introductions and race prompts end now.
            TncModuleBanner.HideNow();
            if (to != PlayerContext.TreasureDig) TncControlPrompt.HideAll();
            else { TncControlPrompt.Hide("move"); TncControlPrompt.Hide("sprint"); TncControlPrompt.Hide("jump"); TncControlPrompt.Hide("slide"); }
            Note($"context {from} -> {to}: race presentation cleared");
        }

        /// <summary>
        /// TNC-FINAL-001 A02 (HCD §4 capability limits): a mining card that can no longer add anything says why (and is not sold).
        /// Mining Speed stops at the fastest supported dig (<see cref="A7CardMath.MinDigSeconds"/>); Multi-Block at the 8 neighbours a dig
        /// can reach (<see cref="A7MultiBlock.MaxExtra"/>). Every other A7 card has no capacity limit.
        /// </summary>
        static string CapacityReason(CardDefinition card, int picks)
        {
            if (card == null) return null;
            switch (card.effect)
            {
                case CardEffect.MiningSpeed:
                    return A7CardMath.MiningSpeedHelps(BaseDigSeconds(), A7Economy.Human.miningSpeedPercent, card.amount * 100f)
                        ? null : $"MAX DIG SPEED ({A7CardMath.MinDigSeconds:0.00} s PER BLOCK)";
                case CardEffect.MultiBlockMining:
                    return A7CardMath.MultiBlockHelps(A7Economy.Human.extraBlocks) ? null : $"MAX +{A7MultiBlock.MaxExtra} BLOCKS (ALL NEIGHBOURS)";
                default: return null;
            }
        }

        static float baseDig = -1f;
        /// <summary>The slowest human dig time among the scene's Treasure Digs (so Mining Speed is sold while it still helps anywhere).</summary>
        static float BaseDigSeconds()
        {
            if (baseDig > 0f) return baseDig;
            float b = 0f;
            foreach (var d in FindObjectsByType<TreasureDig>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (d != null) b = Mathf.Max(b, d.digSeconds);
            baseDig = b > 0f ? b : 0.6f;
            return baseDig;
        }

        // ---- HUD: status stack, module banner, tutorial
        void TickHud()
        {
            bool gameplay = run.State == RunState.Wave || run.State == RunState.Intro || run.State == RunState.Resolve;
            if (status != null)
            {
                status.SetVisible(gameplay && beat != Beat.Intro);
                if (director.humanHealth != null)
                {
                    status.SetHealth(director.humanHealth.Current, director.humanHealth.Max);
                    status.SetShield(director.humanHealth.GuardCharges, director.humanHealth.maxGuardCharges);
                }
            }
            HideToolkitHealth();
            var lv = director.Level02;
            var h = director.human;
            if (lv == null || h == null || !lv.IsLive || lv.HumanQualified || run.State != RunState.Wave || !TncPlayerContext.HumanRacing)
            {
                if (TncModuleBanner.Current != null) { if (TncPlayerContext.RaceConcludedForHuman) TncModuleBanner.HideNow(); else TncModuleBanner.Hide(); }
                if (run.State != RunState.Wave) TncControlPrompt.HideAll();
                return;
            }
            var pos = h.transform.position;
            // module banner: the next module whose entrance is within reach AHEAD of the human (never NPC-driven, never distant)
            string show = null, header = null;
            for (int i = 0; i < lv.PhaseCount; i++)
            {
                var m = lv.PhaseModule(i);
                if (m == null) continue;
                var l = m.transform.InverseTransformPoint(pos);
                if (bannerConsumed.Contains(m)) continue;
                // A04: the shared module authority (world sign + this banner agree): consumed by either renderer = consumed for both
                if (TncModulePresentation.Get(m) == TncModulePresentation.Intro.Consumed) { bannerConsumed.Add(m); continue; }
                if (bannerStartedAt.ContainsKey(m) && l.z >= 0f && Mathf.Abs(l.y) < 6f) { Consume(m); continue; } // entered: consumed
                if (l.z < 0f && l.z > -moduleBannerDistance && Mathf.Abs(l.y) < 6f)
                {
                    if (!bannerStartedAt.TryGetValue(m, out float t0)) { t0 = Time.unscaledTime; bannerStartedAt[m] = t0; TncModulePresentation.MarkIntroducing(m); }
                    if (Time.unscaledTime - t0 > moduleBannerSeconds) { Consume(m); continue; }
                    show = m.displayName.ToUpperInvariant(); header = $"MODULE {i + 1} OF {lv.PhaseCount}"; break;
                }
            }
            // A04 (T2): the banner's own hold equals the introduction window, so it never restarts while the window is still open
            if (show != null) TncModuleBanner.Show(header, show, moduleBannerSeconds); else if (TncModuleBanner.Current != null) TncModuleBanner.Hide();
            // tutorial marks of this course (human only, once per run, in course order)
            if (marksFor != lv) { marks.Clear(); if (lv.levelRoot != null) marks.AddRange(lv.levelRoot.GetComponentsInChildren<TncTutorialMark>(true)); marksFor = lv; }
            foreach (var mk in marks)
            {
                if (mk == null || taught.Contains(mk.action)) continue;
                var d = mk.transform.position - pos; d.y = 0f;
                if (d.magnitude > mk.radius) continue;
                taught.Add(mk.action);
                ShowPrompt(mk.action, mk.seconds);
            }
            ClearPromptOnUse();
        }

        void Consume(L02Module m) { bannerConsumed.Add(m); TncModulePresentation.MarkConsumed(m); }

        string promptKey;
        void ShowPrompt(TncTutorialMark.Action a, float seconds)
        {
            switch (a)
            {
                case TncTutorialMark.Action.MoveSprint:
                    TncControlPrompt.Show("move", "Move", Caps(input?.Move, true), seconds);
                    TncControlPrompt.Show("sprint", "Sprint", Caps(input?.SprintHold, false, input?.SprintToggle), seconds + 1f);
                    promptKey = "sprint"; break;
                case TncTutorialMark.Action.Jump: TncControlPrompt.Show("jump", "Jump", Caps(input?.Jump, false), seconds); promptKey = "jump"; break;
                case TncTutorialMark.Action.CrouchSlide: TncControlPrompt.Show("slide", "Crouch / Slide", Caps(input?.Crouch, false), seconds); promptKey = "slide"; break;
                case TncTutorialMark.Action.Interact: TncControlPrompt.Show("interact", "Hold to open the cash box", Caps(input?.Interact, false), seconds + 2f); promptKey = "interact"; break;
            }
            Note($"tutorial prompt {a}: {string.Join(" | ", PromptCaps(a))}");
        }

        string[] PromptCaps(TncTutorialMark.Action a) =>
            a == TncTutorialMark.Action.Jump ? Caps(input?.Jump, false) : a == TncTutorialMark.Action.CrouchSlide ? Caps(input?.Crouch, false)
            : a == TncTutorialMark.Action.Interact ? Caps(input?.Interact, false) : Caps(input?.Move, true);

        void ClearPromptOnUse()
        {
            if (promptKey == null || input == null) return;
            InputAction act = promptKey == "jump" ? input.Jump : promptKey == "slide" ? input.Crouch : promptKey == "interact" ? input.Interact : promptKey == "sprint" ? input.SprintHold : null;
            if (act != null && act.WasPerformedThisFrame()) { TncControlPrompt.Hide(promptKey); if (promptKey == "sprint") TncControlPrompt.Hide("move"); promptKey = null; }
        }

        /// <summary>Key-cap labels read from the ACTIVE bindings: one keyboard/mouse cap and one gamepad cap (Xbox naming).</summary>
        public static string[] Caps(InputAction a, bool composite, InputAction alt = null)
        {
            var list = new List<string>();
            string kb = null, pad = null;
            foreach (var act in new[] { a, alt })
            {
                if (act == null) continue;
                for (int i = 0; i < act.bindings.Count; i++)
                {
                    var b = act.bindings[i];
                    if (b.isPartOfComposite) continue;
                    string path = b.effectivePath ?? "";
                    bool isPad = path.StartsWith("<Gamepad>");
                    bool isKb = path.StartsWith("<Keyboard>") || path.StartsWith("<Mouse>") || b.isComposite;
                    if (isPad && pad == null) pad = PadName(path);
                    else if (isKb && kb == null) kb = b.isComposite ? CompositeText(act, i) : act.GetBindingDisplayString(i);
                }
            }
            if (!string.IsNullOrEmpty(kb)) list.Add(kb);
            if (!string.IsNullOrEmpty(pad)) list.Add(pad);
            return list.ToArray();
        }

        static string CompositeText(InputAction a, int compositeIndex)
        {
            var parts = new List<string>();
            for (int j = compositeIndex + 1; j < a.bindings.Count && a.bindings[j].isPartOfComposite; j++) parts.Add(a.GetBindingDisplayString(j));
            return parts.Count > 0 ? string.Join("", parts.Take(4)) : a.GetBindingDisplayString(compositeIndex);
        }

        static string PadName(string path)
        {
            string c = path.Substring(path.IndexOf('/') + 1);
            switch (c)
            {
                case "buttonSouth": return "A"; case "buttonEast": return "B"; case "buttonWest": return "X"; case "buttonNorth": return "Y";
                case "leftStickPress": return "L3"; case "rightStickPress": return "R3"; case "leftStick": return "Left Stick"; case "rightStick": return "Right Stick";
                case "leftShoulder": return "LB"; case "rightShoulder": return "RB"; case "leftTrigger": return "LT"; case "rightTrigger": return "RT";
                case "start": return "Menu"; case "select": return "View";
                default: return c;
            }
        }

        UIDocument loopDoc;
        void HideToolkitHealth()
        {
            if (loopDoc == null) { var lh = FindFirstObjectByType<LoopHudView>(); if (lh != null) loopDoc = lh.GetComponent<UIDocument>(); }
            var root = loopDoc != null ? loopDoc.rootVisualElement : null;
            if (root == null) return;
            var hp = root.Q("health-panel"); if (hp != null) hp.style.opacity = 0f; // replaced by the lower-left stack (A7 slide 2)
        }

        // ---- rank markers (one cash ranking for crown, horns and standings)
        readonly List<Entry> entries = new List<Entry>();
        List<string> lastOrder = new List<string>();
        void BuildEntries()
        {
            entries.Clear();
            long hc = run.Economy != null ? run.Economy.CarriedCash : 0;
            if (director.humanHealth != null && !director.humanHealth.IsDefeated) entries.Add(new Entry(Level02Controller.HumanId, hc, 0));
            foreach (var a in director.Roster) if (a != null && a.InRoster && a.Alive) entries.Add(new Entry(a.DisplayName, a.Purse.carriedCash, a.Number));
        }

        void TickMarkers()
        {
            if (rank == null) return;
            bool show = run.State == RunState.Wave || run.State == RunState.Intro || run.State == RunState.Resolve;
            if (!show) { rank.SetLeader(null); rank.SetLast(null); return; }
            BuildEntries();
            var (lead, last) = markers.Update(entries);
            rank.SetLeader(TransformOf(lead));
            rank.SetLast(TransformOf(last));
        }

        Transform TransformOf(string id)
        {
            if (id == null) return null;
            if (id == Level02Controller.HumanId) return director.human != null ? director.human.transform : null;
            foreach (var a in director.Roster) if (a != null && a.DisplayName == id) return a.transform;
            return null;
        }

        /// <summary>QA / standings: the current ranking (the same rule the markers use).</summary>
        public List<string> Ranking()
        {
            BuildEntries();
            var order = CashRanking.Rank(entries, lastOrder);
            lastOrder = order;
            return order;
        }

        // =========================================================================================== opening

        void BeginIntro()
        {
            var lv = director.Level02;
            var set = lv != null && lv.levelRoot != null ? lv.levelRoot.GetComponentInChildren<TncHostSet>(true) : null;
            if (set == null || !run.HoldForPresentation()) { introDone = true; return; }
            introDone = true; beat = Beat.Intro; beatT = 0f; holdStartedAt = Time.unscaledTime;
            if (showCam == null)
            {
                var go = new GameObject("A7 Show Camera");
                showCam = go.AddComponent<Camera>();
                showCam.depth = 50; showCam.fieldOfView = 50f; showCam.farClipPlane = 400f;
            }
            showCam.enabled = true;
            hostSet = set;
            narrative = FindFirstObjectByType<NarrativeDirector>();
            set.PlayHost(set.welcomeState);
            set.Cheer(5f);
            TncLowerThird.Show("Tonight's Competition", CurrentTitle(true), 2.7f); // TNC-FINAL-001 (HCD CAND1 feedback, CAND2 WP5): ticker lifetime halved (7.0 s → 3.5 s with fades) so it no longer overlaps the host subtitle
            TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CrowdCheer);
            Note($"opening: host + crowd + lower third '{CurrentTitle(true)}' (run held)");
        }

        TncHostSet hostSet;
        NarrativeDirector narrative;
        static readonly float[] Shots = { 2.6f, 2.0f, 2.6f }; // host, threat, course (s, unscaled)
        void TickIntro()
        {
            beatT += Mathf.Min(Time.unscaledDeltaTime, 0.1f); // a load hitch never skips the shots (seg1: one 13.7 s frame ended the opening)
            float t = beatT; int shot = t < Shots[0] ? 0 : t < Shots[0] + Shots[1] ? 1 : t < Shots[0] + Shots[1] + Shots[2] ? 2 : 3;
            if (hostSet != null && showCam != null && shot < 3)
            {
                var (p, look) = shot == 0 ? (hostSet.shotHost, hostSet.lookHost) : shot == 1 ? (hostSet.shotThreat, hostSet.lookThreat) : (hostSet.shotCourse, hostSet.lookCourse);
                float local = shot == 0 ? t : shot == 1 ? t - Shots[0] : t - Shots[0] - Shots[1];
                var drift = (shot == 2 ? Vector3.forward * 1.2f : Vector3.right * 0.25f) * local;
                showCam.transform.position = p.position + drift;
                showCam.transform.rotation = Quaternion.LookRotation(look.position - showCam.transform.position);
                if (shot == 2 && local < 0.05f) hostSet.PlayHost(hostSet.handoffState);
            }
            // TNC-FINAL-001: the host subtitle is gated behind the ticker; do not hand control back (it would start the countdown) while the
            // RunStart beat is still queued or on screen. The last shot stays; the watchdog still ends the hold.
            bool subtitleBusy = narrative != null && narrative.isActiveAndEnabled && (narrative.IsOpen || narrative.QueuedCount > 0);
            if (shot >= 3 && subtitleBusy && Time.unscaledTime - holdStartedAt <= holdWatchdogSeconds) return;
            if (shot >= 3 || Time.unscaledTime - holdStartedAt > holdWatchdogSeconds)
            {
                if (showCam != null) showCam.enabled = false;
                run.ReleasePresentation();
                beat = Beat.None;
                Note($"opening done after {beatT:0.0} s: hand-off to player control");
            }
        }

        // =========================================================================================== standings → video → shop

        void BeginStandings()
        {
            if (beat == Beat.Standings || beat == Beat.Video || beat == Beat.Shop) return;
            HideGameplayCanvases(true);
            TncNotificationStack.SetHidden(true); TncControlPrompt.HideAll(); TncModuleBanner.Hide(); TncLowerThird.Hide();
            if (!run.HoldForPresentation()) { OpenShop("hold refused"); return; }
            holdStartedAt = Time.unscaledTime;
            beat = Beat.Standings;
            var order = Ranking();
            var rows = new List<TncCashStandings.Row>();
            BuildEntries();
            foreach (var id in order)
            {
                var e = entries.First(x => x.id == id);
                rows.Add(new TncCashStandings.Row { id = id, name = id == Level02Controller.HumanId ? "YOU" : "Contestant " + id, cash = e.cash, color = ColorOf(id), eliminated = false });
            }
            int place = order.IndexOf(Level02Controller.HumanId) + 1;
            LastStandingsHumanLine = place > 0 ? $"place {place} of {order.Count}, ${rows[place - 1].cash:N0}" : "human not ranked";
            var st = director.StageAt(run.MinigameIndex);
            string sub = st != null ? $"AFTER RACE {st.number} · {CurrentTitle(false)}" : "RESULTS";
            shopRaceLine = st != null ? $"RACE {st.number} · {CurrentTitle(false).ToUpperInvariant()}" : "RACE";
            standings.Show(sub, rows, Level02Controller.HumanId, standingsMinSeconds, standingsPlayerAdvance, () => { if (beat == Beat.Standings) BeginVideo(); });
            EnsureVideo(); // BL-04: load the stinger URL during the standings
            StandingsShown++;
            TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CrowdCheer);
            Note($"standings shown ({rows.Count} rows; human {LastStandingsHumanLine})");
        }

        Color ColorOf(string id)
        {
            if (id == Level02Controller.HumanId) return TncUniformTint.HumanTeal;
            foreach (var a in director.Roster) if (a != null && a.DisplayName == id) return TncUniformTint.NpcPalette[Mathf.Abs(a.Number - 2) % TncUniformTint.NpcPalette.Length];
            return Color.gray;
        }

        void BeginVideo()
        {
            standings.Hide();
            beat = Beat.Video;
            // A03 BL-04 / D-03: the WebGL player can't play embedded VideoClips, so the stinger is a StreamingAssets file played by URL
            // on every platform (one path; the error event and the watchdog still fall back to the curtain).
            EnsureVideo();
            videoCanvas.SetActive(true);
            videoStartedAt = Time.unscaledTime;
            video.Play();
            VideoPlays++;
            Note("stinger video playing");
        }

        /// <summary>Creates the stinger player and starts loading the URL (called while the standings show, so playback starts at once).</summary>
        void EnsureVideo()
        {
            if (video == null)
            {
                videoCanvas = new GameObject("A7 Stinger Canvas", typeof(RectTransform));
                var cv = videoCanvas.AddComponent<Canvas>(); cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.sortingOrder = 100;
                var raw = new GameObject("Stinger", typeof(RectTransform), typeof(UnityEngine.UI.RawImage));
                raw.transform.SetParent(videoCanvas.transform, false);
                var rt = (RectTransform)raw.transform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
                videoRt = new RenderTexture(1920, 1080, 0);
                raw.GetComponent<UnityEngine.UI.RawImage>().texture = videoRt;
                videoCanvas.SetActive(false); // shown only for the Video beat; the player lives on its own object so it can load meanwhile
                var player = new GameObject("A7 Stinger Player");
                player.transform.SetParent(videoCanvas.transform.parent, false);
                video = player.AddComponent<VideoPlayer>();
                video.playOnAwake = false; video.isLooping = false; video.renderMode = VideoRenderMode.RenderTexture; video.targetTexture = videoRt;
                video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime; video.audioOutputMode = VideoAudioOutputMode.None;
                video.errorReceived += (vp, msg) => { VideoFailures++; Note("video error: " + msg); if (beat == Beat.Video) OpenShop("video error"); };
                video.loopPointReached += vp => { if (beat == Beat.Video) OpenShop("video complete"); };
            }
            if (video.url != StingerUrl) { video.source = VideoSource.Url; video.url = StingerUrl; }
            if (!video.isPrepared && !video.isPlaying) video.Prepare();
        }

        public const string StingerFile = "TncA7/tnc_shop_stinger.mp4";
        public static string StingerUrl => Application.streamingAssetsPath + "/" + StingerFile;

        float videoStartedAt;
        void TickTransition()
        {
            // watchdogs: a stuck standings / a video that never ends can never lock the shop
            if (beat == Beat.Standings && Time.unscaledTime - holdStartedAt > standingsMaxSeconds) { Note("standings auto-advance (max time)"); BeginVideo(); }
            if (beat == Beat.Video && (Time.unscaledTime - videoStartedAt > 4.5f || video != null && !video.isPlaying && Time.unscaledTime - videoStartedAt > 1.5f && video.frame <= 0))
            { VideoFailures++; Note("video watchdog: curtain fallback"); OpenShop("video watchdog"); }
            if (Time.unscaledTime - holdStartedAt > holdWatchdogSeconds) OpenShop("hold watchdog");
        }

        void OpenShop(string why)
        {
            if (beat == Beat.Shop) return;
            if (video != null && video.isPlaying) video.Stop();
            if (videoCanvas != null) videoCanvas.SetActive(false);
            standings.Hide();
            beat = Beat.Shop;
            run.ReleasePresentation();
            ShopsOpened++; shopOpenedAt = Time.unscaledTime;
            StyleShop(); shopStyleDirty = true; // and once more after this frame's LoopHudView refresh
            Note($"shop opened ({why}); offers {run.Offers.Count}");
        }

        void EndShop()
        {
            if (video != null && video.isPlaying) video.Stop();
            if (videoCanvas != null) videoCanvas.SetActive(false);
            standings.Hide();
            if (run.PresentationHeld) run.ReleasePresentation();
            HideGameplayCanvases(false);
            TncNotificationStack.SetHidden(false);
            beat = Beat.None;
        }

        void HideGameplayCanvases(bool hide)
        {
            if (hide)
            {
                hiddenCanvases.Clear();
                foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                {
                    if (c == null || !c.enabled || !c.isRootCanvas) continue;
                    if (c.GetComponent<TncCashStandings>() != null || (videoCanvas != null && c.gameObject == videoCanvas)) continue;
                    c.enabled = false; hiddenCanvases.Add(c);
                }
            }
            else
            {
                foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
                hiddenCanvases.Clear();
            }
        }

        /// <summary>The inner-loop shop as an opaque full-screen page (A7 slide 8). Style only: LoopHudView keeps its own logic.</summary>
        void StyleShop()
        {
            if (loopDoc == null) { var lh = FindFirstObjectByType<LoopHudView>(); if (lh != null) loopDoc = lh.GetComponent<UIDocument>(); }
            var root = loopDoc != null ? loopDoc.rootVisualElement : null;
            var ov = root != null ? root.Q("intermission-overlay") : null;
            if (ov == null) return;
            ov.style.position = Position.Absolute;
            ov.style.left = 0; ov.style.top = 0; ov.style.right = 0; ov.style.bottom = 0;
            ov.style.backgroundColor = new Color(0.106f, 0.102f, 0.235f, 1f);
            ov.BringToFront();
            // A7 presentation pass (seg4 evidence): the production shop is laid out for TWO offers ([1] [2]; key [3] = repay half).
            // Three cards: shrink them to fit the row; the third is bought by click or gamepad focus (labelled so), never by key 3.
            ShopStylePasses++;
            var row = ov.Q("offer-row");
            shopRow = row; shopRowFirst = row != null && row.childCount > 0 ? row[0] : null; shopRowCount = row != null ? row.childCount : 0;
            if (row != null)
            {
                row.style.flexWrap = Wrap.NoWrap;
                int i = 0;
                foreach (var card in row.Children())
                {
                    if (!card.ClassListContains("offer-card")) continue;
                    card.style.flexGrow = 1; card.style.flexShrink = 1; card.style.flexBasis = new StyleLength(new Length(31f, LengthUnit.Percent));
                    card.style.minWidth = 0; card.style.maxWidth = new StyleLength(new Length(33f, LengthUnit.Percent));
                    if (i == 2 && !RunStateMachine.ThreeOfferKeyLayout) { var key = card.Q<Label>(className: "offer-key"); if (key != null && key.text == "[3]") key.text = "[CLICK / PAD]"; } // D-A7-07: with the layout on, [3] buys the third card
                    i++;
                }
            }
            ApplyShopText(ov, shopRaceLine);
        }

        /// <summary>Stale production text: no "SURVIVAL" in the A7 shop; the instruction line matches the three cards.
        /// Idempotent (FINAL-BUG-001): running it again on its own output changes nothing. It only replaces text and never creates elements.</summary>
        public static void ApplyShopText(VisualElement ov, string raceLine)
        {
            ov.Query<Label>().ForEach(l =>
            {
                if (l.text == null) return;
                if (l.text.StartsWith("MINIGAME ") && l.text.Contains("COMPLETE")) l.text = raceLine + " · COMPLETE";
                else if (l.text.StartsWith("MINIGAME ") && l.text.Contains("FAILED")) l.text = raceLine + " · OUT";
                else { var h = ThreeCardHint(l.text); if (h != l.text) l.text = h; }
            });
        }

        // =========================================================================================== finale

        void TickFinale()
        {
            if (run.State != RunState.Victory) { if (run.InFinale) { beat = Beat.None; Note("finale entered"); } return; }
            if (!run.FinaleOffered) { if (Time.unscaledTime - victoryAt > 1f && victoryAt > 0f) { Note("victory without a finale offer (FinalUnlocked false): no finale"); victoryAt = -1f; } return; }
            if (Time.unscaledTime - victoryAt < finaleEnterDelay) return;
            if (run.EnterFinale()) { Note("Final Gauntlet entered automatically (D-A7-01 / R-01)"); TncLowerThird.Show("The Final Game", "The Final Gauntlet", 4f); beat = Beat.None; }
        }

        // =========================================================================================== economy cards

        void OnCard(CardDefinition card, int picks)
        {
            float pct = card.amount * 100f * picks;
            string what = $"+{pct:0}%";
            switch (card.effect)
            {
                case CardEffect.CashPickupBoost: A7Economy.Human.cashPickupPercent = pct; break;
                case CardEffect.TreasureBoost: A7Economy.Human.treasurePercent = pct; break;
                case CardEffect.ContractBoost: A7Economy.Human.contractPercent = pct; break;
                // TNC-FINAL-001 (TEMP, HCD-approved scope): movement cards (human only; the NPCs' motors are untouched).
                case CardEffect.JumpHeight: A7Economy.Human.jumpPercent = pct; ApplyMovement(); break;
                case CardEffect.SlideSpeed: A7Economy.Human.slidePercent = pct; ApplyMovement(); break;
                case CardEffect.RunSpeed: A7Economy.Human.runPercent = pct; ApplyMovement(); break;
                // mining cards: read by TreasureDig (dig time, extra blocks per dig)
                case CardEffect.MiningSpeed: A7Economy.Human.miningSpeedPercent = pct; break;
                case CardEffect.MultiBlockMining:
                    A7Economy.Human.extraBlocks = A7CardMath.ExtraBlocks(picks, Mathf.RoundToInt(card.amount));
                    what = $"+{A7Economy.Human.extraBlocks} blocks per dig";
                    break;
                default: return;
            }
            Note($"card {card.displayName} ×{picks}: {card.effect} = {what}");
        }

        /// <summary>The cards were reset (retry): economy, mining and movement boosts all return to nothing.</summary>
        void ResetCards() { A7Economy.ResetForRun(); RestoreMovement(); }

        /// <summary>Scales the human's movement from a runtime clone of its feel profile (first call swaps the clone in; later calls only
        /// re-scale it from the ORIGINAL values, so picks never compound). Jump Height: jumpHeight. Run Speed: moveSpeed and sprintSpeed.
        /// Slide Speed: slideBoost and slideMaxSpeed (friction and duration unchanged, so slide distance changes too).</summary>
        void ApplyMovement()
        {
            var m = director != null ? director.human : null;
            if (m == null || m.feel == null) return;
            var eco = A7Economy.Human;
            if (eco.jumpPercent <= 0f && eco.slidePercent <= 0f && eco.runPercent <= 0f) { RestoreMovement(); return; }
            if (feelClone == null || m.feel != feelClone)
            {
                if (feelClone != null) Destroy(feelClone); // someone replaced the profile: start again from what is there now
                feelOriginal = m.feel;
                feelClone = Instantiate(feelOriginal);
                feelClone.name = feelOriginal.name + " (A7 cards runtime)";
                m.feel = feelClone;
            }
            var o = feelOriginal;
            feelClone.jumpHeight = A7CardMath.Scale(o.jumpHeight, eco.jumpPercent);
            feelClone.moveSpeed = A7CardMath.Scale(o.moveSpeed, eco.runPercent);
            feelClone.sprintSpeed = A7CardMath.Scale(o.sprintSpeed, eco.runPercent);
            feelClone.slideBoost = A7CardMath.Scale(o.slideBoost, eco.slidePercent);
            feelClone.slideMaxSpeed = A7CardMath.Scale(o.slideMaxSpeed, eco.slidePercent);
            Note($"movement clone '{feelClone.name}': jump {feelClone.jumpHeight:0.00} m, run {feelClone.moveSpeed:0.00}, sprint {feelClone.sprintSpeed:0.00}, slide x{feelClone.slideBoost:0.00} max {feelClone.slideMaxSpeed:0.0}");
        }

        /// <summary>Puts the original profile back on the human (only if the clone is still the one in use) and drops the clone.</summary>
        void RestoreMovement()
        {
            if (feelClone == null) return;
            var m = director != null ? director.human : null;
            if (m != null && m.feel == feelClone) m.feel = feelOriginal;
            Destroy(feelClone);
            feelClone = null; feelOriginal = null;
        }

        // =========================================================================================== contracts

        static readonly string PlanPref = "TNC.A7.LastContractPlan";
        void PlanContracts()
        {
            if (contracts == null || director == null || run.path == null) return;
            var slots = new List<StageSlot>();
            for (int i = 0; i < run.path.minigames.Count; i++)
            {
                var lvDef = run.path.minigames[i];
                slots.Add(new StageSlot(i, lvDef != null ? lvDef.ToObjectiveSpec().type.ToString() : null, false));
            }
            var catalog = new List<ContractOption>
            {
                new ContractOption("CC-01"), new ContractOption("CC-02"), new ContractOption("CC-04"), new ContractOption("CC-05", "Survival"),
            };
            var prev = (PlayerPrefs.GetString(PlanPref, "") ?? "").Split(',').ToList();
            int seed = System.Environment.TickCount ^ (run.Session != null ? run.Session.RunId.GetHashCode() : 0);
            var plan = ContractRotation.Plan(seed, slots, catalog, prev);
            contracts.offeredIdsByMinigame = plan.ToArray();
            PlayerPrefs.SetString(PlanPref, string.Join(",", plan.Select(x => x ?? "")));
            Note($"contract rotation: slots {string.Join("/", slots.Select(s => s.objectiveType))}, previous [{string.Join(",", prev)}] → [{string.Join(",", plan.Select(x => x ?? "-"))}]");
        }

        void OnContract()
        {
            if (contracts == null) return;
            var phase = contracts.Phase;
            var cur = contracts.Current;
            string title = cur != null ? cur.Title : lastContract;
            if (phase != lastPhase)
            {
                if (phase == ContractPhase.Confirmed) TncNotificationStack.Push("contract", $"CONTRACT ACCEPTED · {title}", TncNotificationStack.Kind.ContractProgress);
                else if (phase == ContractPhase.Declined) TncNotificationStack.Push("contract", "Contract declined · normal payout", TncNotificationStack.Kind.Info);
                else if (phase == ContractPhase.Live && cur != null) TncNotificationStack.Push("contract", $"{title} · {Goal(cur, 0)}", TncNotificationStack.Kind.ContractProgress);
                else if (phase == ContractPhase.Frozen && contracts.LastResult != null)
                {
                    if (contracts.LastResult.Outcome == ContractOutcome.Earned) { TncNotificationStack.Push("contract", $"CONTRACT COMPLETE · {title}", TncNotificationStack.Kind.ContractComplete); TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CrowdCheer); }
                    else if (contracts.LastResult.Outcome == ContractOutcome.Forfeited) TncNotificationStack.Push("contract", $"Contract failed · {title} (bonus lost)", TncNotificationStack.Kind.ContractFailed);
                }
                Note($"contract {title}: {lastPhase} → {phase}{(phase == ContractPhase.Frozen && contracts.LastResult != null ? " outcome " + contracts.LastResult.Outcome : "")}");
                lastPhase = phase; lastCount = contracts.Count;
            }
            else if (phase == ContractPhase.Live && cur != null && contracts.Count != lastCount)
            {
                lastCount = contracts.Count;
                TncNotificationStack.Push("contract", $"{title} · {Goal(cur, contracts.Count)}", TncNotificationStack.Kind.ContractProgress);
                Note($"contract progress {title}: {contracts.Count}");
            }
            if (cur != null) lastContract = cur.Title;
        }

        static string Goal(LoadedContract c, int count)
        {
            var d = c.Definition;
            switch (d.Metric)
            {
                case ContractMetric.HitInstances: return count > d.Target ? $"{count} hits — bonus lost" : $"HITS {count} / {d.Target}";
                case ContractMetric.HealthLossEvents: return count == 0 ? "no damage so far" : "hit taken — bonus lost";
                default: return "finish to earn the bonus";
            }
        }
    }
}
