using System;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-FINAL-001 A01 (FINAL-BUG-004): where one module title is in its one-time introduction.</summary>
    public enum ModuleTitleState { NotIntroduced = 0, Showing = 1, Fading = 2, Consumed = 3 }

    /// <summary>
    /// The pure (no scene objects, only Mathf) state machine of one module title: NotIntroduced -> Showing -> Fading -> Consumed.
    /// Only the HUMAN advances it (<see cref="ObserveActor"/> ignores everyone else); <see cref="Consumed"/> is sticky until
    /// <see cref="Reset"/> (a genuinely new run or a race restart). Time is passed in, so tests are deterministic. Values TEMP.
    /// </summary>
    public sealed class ModuleTitleLifecycle
    {
        /// <summary>Metres from the module entrance at which the title first appears.</summary>
        public float approachDistance = 24f;
        /// <summary>Seconds the title stays fully visible once introduced.</summary>
        public float showSeconds = 4.5f;
        /// <summary>Seconds of the fade-out (0 = disappears at once).</summary>
        public float fadeSeconds = 0.6f;
        /// <summary>Local z (metres past the entrance) beyond which the human has progressed into the module: the title fades early.</summary>
        public float consumeDepth = 6f;
        /// <summary>The title is never faded by progress before it has been fully visible this long (readability floor).</summary>
        public float minVisibleSeconds = 2f;

        public ModuleTitleState State { get; private set; }
        /// <summary>0 = hidden, 1 = fully visible.</summary>
        public float Alpha { get; private set; }

        float shownAt, fadeAt;

        public bool IsConsumed => State == ModuleTitleState.Consumed;

        /// <summary>A genuinely new run / race restart: the introduction is available again.</summary>
        public void Reset() { State = ModuleTitleState.NotIntroduced; Alpha = 0f; shownAt = fadeAt = 0f; }

        /// <summary>Feeds one proximity sample of ANY actor; only the human counts. Returns true when State or Alpha changed.</summary>
        public bool ObserveActor(bool isHuman, bool inCorridor, float sqrDistanceToEntrance, float localZ, float now)
        {
            if (!isHuman) return false;
            return ObserveHuman(inCorridor, sqrDistanceToEntrance, localZ, now);
        }

        /// <summary>One sample of the human relative to the module: inCorridor = within the module's lane (lateral/vertical bounds),
        /// sqrDistanceToEntrance = squared metres to the entrance, localZ = metres past the entrance along the module (negative = before it).</summary>
        public bool ObserveHuman(bool inCorridor, float sqrDistanceToEntrance, float localZ, float now)
        {
            if (State == ModuleTitleState.Consumed || !inCorridor) return false;
            bool deep = localZ > consumeDepth;
            switch (State)
            {
                case ModuleTitleState.NotIntroduced:
                    if (deep) { Consume(); return true; }                              // arrived past it (respawn, shortcut): never shown
                    if (sqrDistanceToEntrance <= approachDistance * approachDistance)
                    { State = ModuleTitleState.Showing; Alpha = 1f; shownAt = now; return true; }
                    return false;
                case ModuleTitleState.Showing:
                    if (deep && now - shownAt >= minVisibleSeconds) { BeginFade(now); return true; }
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>Advances the timers (show timeout, fade). Returns true when State or Alpha changed.</summary>
        public bool Advance(float now)
        {
            switch (State)
            {
                case ModuleTitleState.Showing:
                    if (now - shownAt >= showSeconds) { BeginFade(now); return true; }
                    return false;
                case ModuleTitleState.Fading:
                    float t = fadeSeconds > 0f ? (now - fadeAt) / fadeSeconds : 1f;
                    if (t >= 1f) { Consume(); return true; }
                    float a = 1f - Mathf.Clamp01(t);
                    if (Mathf.Abs(a - Alpha) < 1e-4f) return false;
                    Alpha = a; return true;
                default:
                    return false;
            }
        }

        void BeginFade(float now)
        {
            if (fadeSeconds <= 0f) { Consume(); return; }
            State = ModuleTitleState.Fading; fadeAt = now; Alpha = 1f;
        }

        void Consume() { State = ModuleTitleState.Consumed; Alpha = 0f; }

        /// <summary>
        /// TNC-FINAL-001 A04: the introduction is over for this run whatever its state (the human's race concluded, or the shared
        /// module authority consumed it). Hidden at once and sticky. Returns true when State or Alpha changed.
        /// </summary>
        public bool Expire()
        {
            if (State == ModuleTitleState.Consumed) return false;
            Consume();
            return true;
        }

        /// <summary>A04: begin the normal fade now (the other renderer finished this module's introduction). True when changed.</summary>
        public bool FinishSoon(float now)
        {
            if (State == ModuleTitleState.NotIntroduced) { Consume(); return true; }
            if (State != ModuleTitleState.Showing) return false;
            BeginFade(now);
            return true;
        }
    }

    /// <summary>
    /// TNC-FINAL-001 A01 (FINAL-BUG-004): one-time, human-only introduction of a module's title sign. Add it to a module root (or call
    /// <see cref="Install"/>); it owns the module's title <see cref="TextMesh"/> renderers ONLY. The sign is hidden until the human first
    /// comes within <see cref="approachDistance"/> of the module entrance, stays readable for <see cref="showSeconds"/>, fades over
    /// <see cref="fadeSeconds"/>, and then stays hidden for the rest of the run: looking back, returning, re-entering, NPCs, knockdown and
    /// respawn never bring it back. It resets only when a new run starts (RunStateMachine.RunStarted) or the race is restarted
    /// (RestartController.Restarted), via <see cref="TncModuleTitleHub"/>. No geometry, hazard, nav node or trigger is ever disabled:
    /// only the title <c>MeshRenderer.enabled</c> and the TextMesh colour alpha change. Cost: one throttled squared-distance check per
    /// <see cref="checkInterval"/> seconds, plus a colour write per frame only while a fade is running; no allocations. Values TEMP.
    /// </summary>
    [DisallowMultipleComponent]
    public class TncModuleTitle : MonoBehaviour
    {
        [Header("Wiring (set by TncModuleTitle.Install / the course builders)")]
        [Tooltip("The module this title introduces (defaults to the L02Module on this object). The entrance is this object's origin; +z runs into the module.")]
        public L02Module module;
        [Tooltip("The module title TextMeshes this component shows/hides. Nothing else is touched.")]
        public TextMesh[] titles = new TextMesh[0];
        [Tooltip("Optional extra renderers that belong to the title (a backing board); hidden/shown with the text, not faded.")]
        public Renderer[] extraRenderers = new Renderer[0];

        [Header("Introduction (HCD-tunable, TEMP)")]
        [Tooltip("Metres from the module entrance at which the title first appears.")]
        public float approachDistance = 24f;
        [Tooltip("Seconds the title is fully visible once introduced.")]
        public float showSeconds = 4.5f;
        [Tooltip("Seconds of the fade-out. 0 = disappears at once.")]
        public float fadeSeconds = 0.6f;
        [Tooltip("Metres past the entrance after which the title fades early (the human has progressed into the module). Start pads use their whole length.")]
        public float consumeDepth = 6f;
        [Tooltip("Readability floor: progress never fades the title before it was fully visible this many seconds.")]
        public float minVisibleSeconds = 2f;

        [Header("Detection")]
        [Tooltip("Half-width (m) of the lane around the module in which the human counts (keeps other courses and the arena from consuming it).")]
        public float corridorHalfWidth = 24f;
        [Tooltip("Half-height (m) of that lane.")]
        public float corridorHalfHeight = 12f;
        [Tooltip("Seconds between proximity checks (throttle).")]
        public float checkInterval = 0.15f;

        readonly ModuleTitleLifecycle life = new ModuleTitleLifecycle();
        Color[] baseColors = new Color[0];
        MeshRenderer[] titleRenderers = new MeshRenderer[0];
        int epochSeen = -1;
        float nextCheck;
        float lastAppliedAlpha = -1f;
        bool lastVisible = true;
        bool cached;

        /// <summary>The state of this title (read-only view for tests / diagnostics).</summary>
        public ModuleTitleState State => life.State;
        public float Alpha => life.Alpha;

        /// <summary>True when this text looks like a module title sign ("03 · PLATFORM GAP", "S2·02 · SLIDE GATE RUN", "STAGE 2 · ...", "LEVEL 2 · ...").
        /// Cash, FINISH, CROUCH / SLIDE, TREASURE DIG and similar signs are NOT module titles.</summary>
        public static bool IsModuleTitleText(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            const string dot = " · ";
            if (s.Contains(dot) && (char.IsDigit(s[0]) || s.StartsWith("S2", StringComparison.Ordinal))) return true;
            return s.StartsWith("STAGE ", StringComparison.Ordinal) || s.StartsWith("LEVEL ", StringComparison.Ordinal);
        }

        /// <summary>
        /// Attaches (or updates) the component on a module root and wires every module-title sign under it. The signs are re-activated
        /// (earlier builders hid them with SetActive(false)); the component then owns their visibility. Existing tuning values are kept.
        /// Returns null (and changes nothing) when the root has no module-title sign. <paramref name="changed"/> reports whether the
        /// wiring differed from what was already there (so callers can skip a prefab save).
        /// </summary>
        public static TncModuleTitle Install(GameObject moduleRoot, out bool changed)
        {
            changed = false;
            if (moduleRoot == null) return null;
            var found = new System.Collections.Generic.List<TextMesh>();
            foreach (var tm in moduleRoot.GetComponentsInChildren<TextMesh>(true))
                if (tm.gameObject.name.StartsWith("Sign: ", StringComparison.Ordinal) && IsModuleTitleText(tm.text)) found.Add(tm);
            if (found.Count == 0) return null;
            var c = moduleRoot.GetComponent<TncModuleTitle>();
            if (c == null)
            {
                c = moduleRoot.AddComponent<TncModuleTitle>();
                var m0 = moduleRoot.GetComponent<L02Module>();
                if (m0 != null && m0.isStartPad) c.consumeDepth = Mathf.Max(c.consumeDepth, m0.length); // the human spawns inside a start pad
                changed = true;
            }
            var m = moduleRoot.GetComponent<L02Module>();
            if (c.module != m) { c.module = m; changed = true; }
            if (!SameSet(c.titles, found)) { c.titles = found.ToArray(); changed = true; }
            foreach (var tm in found)
                if (!tm.gameObject.activeSelf) { tm.gameObject.SetActive(true); changed = true; }
            return c;
        }

        static bool SameSet(TextMesh[] a, System.Collections.Generic.List<TextMesh> b)
        {
            if (a == null || a.Length != b.Count) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        void Awake()
        {
            if (module == null) module = GetComponent<L02Module>();
            CacheRenderers();
            epochSeen = TncModuleTitleHub.Epoch;
            SyncSettings();
            life.Reset();
            Apply(true);
            nextCheck = Time.time + Mathf.Abs(GetInstanceID() % 100) * 0.001f; // spread the checks of many titles over a few ms
        }

        void OnEnable()
        {
            if (!cached) CacheRenderers();
            TncModuleTitleHub.EnsureBound();
            if (epochSeen != TncModuleTitleHub.Epoch) { life.Reset(); epochSeen = TncModuleTitleHub.Epoch; }
            SyncSettings();
            Apply(true); // a (re)activated module shows exactly its current state: consumed stays hidden
        }

        /// <summary>
        /// TNC-FINAL-001 A04: module signs copied from the Stage 2 lab still read "S2·02 · SLIDE GATE RUN"; in the A7 races the number
        /// is already the module's own position, so the lab prefix is dropped ("02 · SLIDE GATE RUN"). Pure text; other titles unchanged.
        /// </summary>
        public static string NormalizeTitle(string s)
        {
            if (string.IsNullOrEmpty(s) || !s.StartsWith("S2·", StringComparison.Ordinal) || s.Length < 4 || !char.IsDigit(s[3])) return s;
            return s.Substring(3);
        }

        void CacheRenderers()
        {
            titles = titles ?? new TextMesh[0];
            foreach (var tm in titles) if (tm != null) { var n = NormalizeTitle(tm.text); if (n != tm.text) tm.text = n; }
            baseColors = new Color[titles.Length];
            titleRenderers = new MeshRenderer[titles.Length];
            for (int i = 0; i < titles.Length; i++)
            {
                if (titles[i] == null) continue;
                baseColors[i] = titles[i].color;
                titleRenderers[i] = titles[i].GetComponent<MeshRenderer>();
            }
            cached = true;
        }

        void SyncSettings()
        {
            life.approachDistance = Mathf.Max(0f, approachDistance);
            life.showSeconds = Mathf.Max(0f, showSeconds);
            life.fadeSeconds = Mathf.Max(0f, fadeSeconds);
            life.consumeDepth = consumeDepth;
            life.minVisibleSeconds = Mathf.Max(0f, minVisibleSeconds);
        }

        void Update()
        {
            float now = Time.time;
            // TNC-FINAL-001 A04: the human's own context decides first, every frame (not throttled): once the human's race is over
            // (qualified / digging, results, shop, Final Gauntlet, end screens) no title of it may be visible or start again.
            // An introduction still running ends at once (consumed); one never started stays available but blocked, so a course that
            // is (re)activated for a later race is unaffected. Only the human's return to Race (a new race / new run) unblocks it.
            if (TncPlayerContext.RaceConcludedForHuman)
            {
                var cur = life.State;
                if ((cur == ModuleTitleState.Showing || cur == ModuleTitleState.Fading) && life.Expire()) { Apply(true); TncModulePresentation.MarkConsumed(module); }
                else if (lastVisible) Apply(true);
                return;
            }
            var st = life.State;
            if (st == ModuleTitleState.Showing || st == ModuleTitleState.Fading)
            {
                if (life.Advance(now)) Apply(false);
                // the HUD banner (or anything else) finished this module's introduction: fade with it
                if (life.State == ModuleTitleState.Showing && TncModulePresentation.Get(module) == TncModulePresentation.Intro.Consumed && life.FinishSoon(now)) Apply(false);
                if (life.State == ModuleTitleState.Consumed) TncModulePresentation.MarkConsumed(module);
            }
            if (now < nextCheck) return;
            nextCheck = now + Mathf.Max(0.02f, checkInterval);
            if (epochSeen != TncModuleTitleHub.Epoch) { life.Reset(); epochSeen = TncModuleTitleHub.Epoch; Apply(true); }
            TncModuleTitleHub.EnsureBound();
            if (life.State == ModuleTitleState.Consumed) return;
            if (life.State == ModuleTitleState.NotIntroduced)
            {
                if (TncModulePresentation.Get(module) == TncModulePresentation.Intro.Consumed) { life.Expire(); Apply(true); return; }
                if (!TncPlayerContext.HumanRacing) return; // menu / race intro: never introduce yet (and never consume)
            }
            var human = TncModuleTitleHub.Human();
            if (human == null) return;
            Vector3 p = transform.InverseTransformPoint(human.position);
            bool inLane = Mathf.Abs(p.x) <= corridorHalfWidth && Mathf.Abs(p.y) <= corridorHalfHeight;
            if (life.ObserveActor(true, inLane, p.sqrMagnitude, p.z, now))
            {
                Apply(false);
                if (life.State == ModuleTitleState.Showing) TncModulePresentation.MarkIntroducing(module);
                else if (life.State == ModuleTitleState.Consumed) TncModulePresentation.MarkConsumed(module);
            }
        }

        /// <summary>Test/diagnostic hook: reset this title now (the hub does this for every title on a new run).</summary>
        public void ResetIntroduction() { life.Reset(); epochSeen = TncModuleTitleHub.Epoch; Apply(true); }

        void Apply(bool force)
        {
            float a = life.Alpha;
            bool visible = life.State == ModuleTitleState.Showing || life.State == ModuleTitleState.Fading;
            if (!force && visible == lastVisible && Mathf.Abs(a - lastAppliedAlpha) < 1e-3f) return;
            lastVisible = visible; lastAppliedAlpha = a;
            for (int i = 0; i < titles.Length; i++)
            {
                var tm = titles[i];
                if (tm == null) continue;
                if (i < titleRenderers.Length && titleRenderers[i] != null) titleRenderers[i].enabled = visible;
                if (visible) { var c = baseColors[i]; tm.color = new Color(c.r, c.g, c.b, c.a * a); }
            }
            if (extraRenderers != null)
                for (int i = 0; i < extraRenderers.Length; i++) if (extraRenderers[i] != null) extraRenderers[i].enabled = visible;
        }
    }

    /// <summary>
    /// The run-lifecycle side of <see cref="TncModuleTitle"/>: one static epoch that is bumped when a new run starts
    /// (<c>RunStateMachine.RunStarted</c>) or the race is restarted from its beginning (<c>RestartController.Restarted</c>). Every title
    /// compares its epoch on (re)activation and on each throttled check, so a title that was inactive when the event fired still resets.
    /// Also caches the human transform (from the ContestantDirector) once per second at most.
    /// </summary>
    public static class TncModuleTitleHub
    {
        /// <summary>Bumped on every new run / race restart.</summary>
        public static int Epoch { get; private set; }
        /// <summary>Optional override of the human lookup (tests, alternative rigs).</summary>
        public static Func<Transform> HumanProvider;

        static RunStateMachine boundRun;
        static RestartController boundRestart;
        static Transform human;
        static float nextBind, nextFind;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Epoch = 0; HumanProvider = null; boundRun = null; boundRestart = null; human = null; nextBind = nextFind = 0f; }

        /// <summary>Makes every module title available again (what a new run or a race restart does).</summary>
        public static void ResetAllForNewRun() { Epoch++; }

        /// <summary>Subscribes (once per live object) to the authoritative lifecycle events; cheap when already bound.</summary>
        public static void EnsureBound()
        {
            if (boundRun != null && boundRestart != null) return;
            float t = Time.unscaledTime;
            if (t < nextBind) return;
            nextBind = t + 2f;
            if (boundRun == null)
            {
                boundRun = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>(FindObjectsInactive.Include);
                if (boundRun != null) boundRun.RunStarted += OnNewRun;
            }
            if (boundRestart == null)
            {
                boundRestart = UnityEngine.Object.FindFirstObjectByType<RestartController>(FindObjectsInactive.Include);
                if (boundRestart != null) boundRestart.Restarted += OnNewRun;
            }
        }

        static void OnNewRun() { Epoch++; }

        /// <summary>The human's transform, or null while there is none (never an NPC).</summary>
        public static Transform Human()
        {
            if (HumanProvider != null) return HumanProvider();
            if (human != null) return human;
            float t = Time.unscaledTime;
            if (t < nextFind) return null;
            nextFind = t + 1f;
            var d = UnityEngine.Object.FindFirstObjectByType<ContestantDirector>(FindObjectsInactive.Include);
            human = d != null && d.human != null ? d.human.transform : null;
            return human;
        }
    }
}
