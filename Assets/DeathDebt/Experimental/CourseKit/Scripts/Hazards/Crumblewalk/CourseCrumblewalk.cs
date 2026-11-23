using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>One H15 tile, authored in the module prefab / Inspector (spatial data never comes from the lab panel).</summary>
    [Serializable]
    public sealed class CrumbleTileSpec
    {
        [Tooltip("Stable tile ID for logs and the state/cause log, e.g. B2.")]
        public string id = "T0";
        [Tooltip("Tile TOP centre in the Crumblewalk object's local space (m).")]
        public Vector3 localTop = Vector3.zero;
        [Tooltip("Footprint W (local X, across travel) × L (local Z, along travel), m. TEMP. W ≥ 1.0, L ≥ 1.0.")]
        public Vector2 size = new Vector2(2f, 3f);
        [Tooltip("Tile yaw about local Y (°). 0 = travel along the object's +Z.")]
        public float yaw = 0f;
        [Tooltip("Cracking time for THIS tile (s); ≤ 0 = the group's Cracking time. TEMP. Example: setup tiles 0.9 s (EXP-03 README §4).")]
        public float crackTimeOverride = 0f;
    }

    /// <summary>
    /// TNC-LEP-003 S03 — <b>H15 Crumblewalk Tiles</b> (EXP-03 Fracture Bridge). A group of crumbling floor tiles; one component
    /// owns every tile under it (a module can use several groups, e.g. "setup" and "escalation").
    /// <para><b>Lifecycle per tile</b> (pure logic: <see cref="CrumbleTileMachine"/>): Intact → Cracking (solid, readable warning,
    /// never shortened) → Absent (collider AND solid visual off — no ghost collider) → Restoring (visible, still not solid) → Intact.
    /// A restore that is due while anything (the player capsule, a ragdoll part, a dynamic rigidbody) overlaps the tile's restore
    /// volume goes to Blocked and re-checks; Restoring aborts to Blocked when something enters; the collider is switched on only in
    /// the same fixed step as a clear occupancy query. The tile is never restored into the player.</para>
    /// <para><b>Triggering:</b> Contact (default: crack on the first fixed step a <see cref="CourseActor"/> collider is in the tile's
    /// top slab), ContactDelay, or ManualOnly (lab). Optional lab/QA Sequence mode cracks tiles on a seeded schedule. Lab TRIGGER
    /// cracks the tile under the player, else the next tile of the seeded sequence; Lab STEP advances to the next phase boundary.</para>
    /// <para><b>Clock:</b> hazard-local, whole fixed steps, only while armed (<see cref="CoursePiece.PieceActive"/>) and not
    /// <see cref="LabPaused"/>. <b>Reset</b> (<c>CourseReset</c>): phase 0, cycle 0, same seed; every tile Intact at once except a
    /// non-solid tile whose volume is occupied, which is DEFERRED (reported) and returns the first step it is clear — this runs even
    /// while disarmed or paused. <b>Disarm</b> (<c>CourseSetActive(false)</c>): inert (no contact, no clock) and every tile back to
    /// Intact by the same rule — no tile is ever left Absent.</para>
    /// <para><b>Damage:</b> none. H15 is a traversal hazard (H15.P19): it never emits a <see cref="CourseImpact"/> and never touches
    /// Health. Falling is the module's nonlethal fall zone + checkpoint (HCD B-4). Hence no severity choice and no hit key.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class CourseCrumblewalk : CoursePiece, IHazardLabSteppable
    {
        public const string PackageVersion = "H15_Crumblewalk@0.1.0-draft";
        public const string TilePrefix = "H15_Tile_";

        /// <summary>H15.P09.</summary>
        public enum TriggerMode { Contact = 0, ContactDelay = 1, ManualOnly = 2 }

        // ------------------------------------------------------------------ authoring
        [Header("Tiles (spatial authoring — module prefab / Inspector)")]
        [Tooltip("The tiles of this group: id, TOP centre (local m), footprint W × L (m), yaw (°), optional Cracking override (s). " +
                 "Empty: Build Proxy Geometry first generates a straight row from the Layout fields below.")]
        public CrumbleTileSpec[] tiles = new CrumbleTileSpec[0];
        [Tooltip("Tile slab thickness (m). TEMP 0.4 (EXP-03 README §3). Collider, proxy and restore volume use it. Range 0.2–1.0.")]
        [Range(0.2f, 1.0f)] public float tileThickness = 0.4f;

        [Header("Layout generator (only when Tiles is empty) — Movement_V2 standard core, TEMP")]
        [Tooltip("Tiles in the generated straight row (along local +Z). TEMP 4: with 3.0 m tiles and 3.0 m gaps, 4 tiles is the " +
                 "smallest row where even the theoretical worst-case slide-jump (coyote + both edge catches) must touch ≥ 2 tiles.")]
        [Range(1, 12)] public int layoutCount = 4;
        [Tooltip("H15.P20 Standard tile footprint W (across) × L (along) (m). TEMP 2.0 × 3.0. W ≥ 1.0 (capsule 0.70 m + 0.30 slack); " +
                 "L 3.0 holds the whole V2 walk landing window (1.06–1.86 m past the near edge after a 3.0 m gap).")]
        public Vector2 layoutTileSize = new Vector2(2f, 3f);
        [Tooltip("Edge-to-edge gap between generated tiles (m). TEMP 3.0: V2 walk reach 4.86 m → 1.86 m margin (rule ≥ 1.0); " +
                 "tile i → i+2 is 2·3.0 + 3.0 = 9.0 m > V2 sprint 6.73 m and nominal slide-jump 8.76 m. Range 0.5–3.8.")]
        [Range(0.5f, 3.8f)] public float layoutGap = 3f;

        // ------------------------------------------------------------------ lifecycle timing
        [Header("Lifecycle timing — hazard-local fixed-step clock (all TEMP)")]
        [Tooltip("H15.P03 Cracking (warning) time, s. TEMP 0.6 (canonical). The tile stays solid the whole time and it is never " +
                 "shortened. Range 0.4–1.2: 0.4 > the longest V2 walk dwell (0.30 s on a 3.0 m tile after a 3.0 m gap).")]
        [Range(0.4f, 1.2f)] public float crackTime = 0.6f;
        [Tooltip("H15.P04 Absent time, s. TEMP 3.0. Collider OFF. Range 1.5–6.0: absence must read and force a re-route; the " +
                 "post-fall wait (Absent + Restoring + blocked − fall/respawn time) must stay short (no perceived softlock).")]
        [Range(1.5f, 6.0f)] public float absentTime = 3.0f;
        [Tooltip("H15.P05 Restoring time, s. TEMP 0.5. Visible return, collider still OFF; ON only at the end after a same-step " +
                 "unoccupied check. Range 0.3–1.5.")]
        [Range(0.3f, 1.5f)] public float restoreTime = 0.5f;
        [Tooltip("H15.P08 Blocked re-check interval, s. TEMP 0.1. A Blocked tile re-tests its volume this often; Restoring tests " +
                 "every fixed step regardless. Range one fixed step (0.02)–0.5.")]
        [Range(0.02f, 0.5f)] public float blockedRecheck = 0.1f;

        // ------------------------------------------------------------------ triggering
        [Header("Triggering")]
        [Tooltip("H15.P09 Contact (crack on the first contact step) / ContactDelay (after Contact Delay of continuous contact) / " +
                 "ManualOnly (lab: only TRIGGER / STEP / Sequence). Composition must use Contact or ContactDelay.")]
        public TriggerMode triggerMode = TriggerMode.Contact;
        [Tooltip("H15.P10 Contact delay, s (ContactDelay mode only). TEMP 0. Range 0–1.0: above 1.0 a running player never cracks anything.")]
        [Range(0f, 1f)] public float contactDelay = 0f;
        [Tooltip("H15.P11 Ignore contacts from an actor rising faster than this, m/s. TEMP 0 = OFF (deviation from S01's 0.5: with " +
                 "the slab only over the tile top a side brush cannot reach it, and a rising filter would let a same-frame " +
                 "land-and-rejump hop across tiles without cracking them). Range 0–2.")]
        [Range(0f, 2f)] public float contactRiseFilter = 0f;
        [Tooltip("H15.P12 Inset of the contact slab from the tile edges, m. TEMP 0 (deviation from S01's 0.10: a capsule supported " +
                 "by the rim — centre up to 0.35 m outside — must still crack the tile, otherwise rim-standing is an exploit). Range 0–0.30.")]
        [Range(0f, 0.3f)] public float contactInset = 0f;
        [Tooltip("Contact slab height above the tile top, m. TEMP 0.30. Must exceed the rise of a re-jumping capsule within one " +
                 "fixed step (7.48 m/s × 0.02 s = 0.15 m) so a land-and-rejump between two physics steps is still seen. Range 0.2–0.5.")]
        [Range(0.2f, 0.5f)] public float contactSlabHeight = 0.3f;

        [Header("Sequence (lab / QA mode, never a Composition default)")]
        [Tooltip("H15.P13 Lab/QA Sequence mode: crack the next Intact tile of the seeded order every Sequence Interval. Contacts " +
                 "still crack tiles. Off by default (no unprompted removal under a player who has not touched the tile).")]
        public bool sequenceMode = false;
        [Tooltip("Sequence mode: seconds between scheduled cracks. TEMP 1.5. Range 0.6–10.")]
        [Range(0.6f, 10f)] public float sequenceInterval = 1.5f;
        [Tooltip("Seed of the TRIGGER / Sequence order (used at the next reset). Same seed = same order.")]
        public int seed = 1;
        [Tooltip("Off: the order is the tile list order (along the route). On: a System.Random(seed) shuffle built at reset.")]
        public bool shuffleSequence = false;

        // ------------------------------------------------------------------ restore safety
        [Header("Restore safety (hard rule: never restore into an occupant)")]
        [Tooltip("H15.P06 Restore volume margin around the footprint (X/Z), m. TEMP 0.10. Range 0.05–0.30.")]
        [Range(0.05f, 0.3f)] public float occupancyMargin = 0.1f;
        [Tooltip("H15.P07 Restore volume height above the tile top, m. TEMP 2.2 (> 2.0 m standing capsule + 0.1; also covers a " +
                 "player at the V2 1.4 m jump apex above the hole). Range 2.1–3.5.")]
        [Range(2.1f, 3.5f)] public float occupancyHeight = 2.2f;
        [Tooltip("Restore volume depth below the tile underside, m. TEMP 1.0: a capsule standing on a catch floor ≤ 1.0 m below " +
                 "the tile (Solo fixture pit) or falling just below it keeps the tile from closing over it. Range 0.4–3.0.")]
        [Range(0.4f, 3f)] public float occupancyBelow = 1.0f;
        [Tooltip("H15.P18 Restore on player respawn (HCD decision, default Off): when the player is returned to a checkpoint, " +
                 "every unoccupied Absent/Blocked tile of this group becomes Intact at once.")]
        public bool restoreOnPlayerRespawn = false;
        [Tooltip("Optional: the player's CourseActor (Lab TRIGGER 'tile under the player', contact broadphase, P18). Found if empty.")]
        public CourseActor actor;

        // ------------------------------------------------------------------ telegraph
        [Header("Telegraph (cue sheet 06 §2.3) — visual only, the collider never moves")]
        [Tooltip("Cracking wobble of the tile visual (not its collider). Suppressed when the player's Reduce Motion is on.")]
        public bool crackWobble = true;
        [Tooltip("Wobble amplitude, degrees. TEMP 1.5 (cue sheet ±1.5°). Range 0–3.")]
        [Range(0f, 3f)] public float wobbleDegrees = 1.5f;
        [Tooltip("Wobble rate, Hz. TEMP 2 (cue sheet: ≤ 2 Hz, no strobe). Range 0.5–2.")]
        [Range(0.5f, 2f)] public float wobbleHz = 2f;

        [Header("Lab")]
        [Tooltip("H15.P16 Log every tile transition (tile, from→to, hazard step, cause, occupant) to the Console and RecentLog.")]
        public bool logTransitions = true;
        [Tooltip("H15.P15 Scene gizmos: collider ON green / OFF red, contact slab yellow, restore volume cyan.")]
        public bool drawGizmos = true;

        // ------------------------------------------------------------------ runtime
        sealed class TileRt
        {
            public int index;
            public CrumbleTileSpec spec;
            public Transform root;
            public BoxCollider body;
            public Transform visual;
            public Renderer slab;
            public Renderer[] trim = new Renderer[0];
            public Renderer[] chevrons = new Renderer[0];
            public Renderer[] cracks = new Renderer[0];
            public GameObject ghost;
            public GameObject blockedMarker;
            public readonly CrumbleTileMachine m = new CrumbleTileMachine();
            public bool visualSolid;
            public string occupant = "";
            /// <summary>Who caused the last contact crack: "&lt;actor&gt; (capsule)" or "&lt;actor&gt; (query: &lt;collider&gt;)".</summary>
            public string contactBy = "";
        }

        // ISSUE-LEP003-03: known actors + their CharacterControllers for the analytic capsule test
        readonly List<CourseActor> knownActors = new List<CourseActor>();
        readonly List<CharacterController> knownControllers = new List<CharacterController>();
        bool actorsScanned;
        bool queryMissWarned;

        static readonly Collider[] Hits = new Collider[64];

        TileRt[] rt = new TileRt[0];
        bool runtimeReady;
        CrumbleSequence sequence;
        bool paused;
        bool actorSearched;
        int cyclesSinceReset;
        long activations;
        int hazardStep;
        int sequenceSteps;
        int lastRespawns = -1;
        readonly Queue<string> recent = new Queue<string>();
        const int RecentMax = 64;

        // ------------------------------------------------------------------ QA / lab read-outs
        /// <summary>Raised on every tile transition: (tile index, new phase, seconds to the next boundary; 0 = none).</summary>
        public event Action<int, CrumbleTileState, float> CueRaised;
        /// <summary>Raised when a restore is deferred because the volume is occupied: (tile index, occupant name).</summary>
        public event Action<int, string> RestoreBlocked;

        public string Id { get { return string.IsNullOrEmpty(pieceId) ? "H15" : pieceId; } }
        public int TileCount { get { return EnsureRuntime() ? rt.Length : 0; } }
        /// <summary>Fixed steps the hazard clock has advanced since the last reset (only while armed and not paused).</summary>
        public int HazardStep { get { return hazardStep; } }
        /// <summary>Cracks started since the last reset (= <see cref="LabCycleIndex"/>).</summary>
        public int CracksSinceReset { get { return cyclesSinceReset; } }
        /// <summary>Cracks started in this play session. Only increases (never reset) — the activation serial a hit key would use.</summary>
        public long TotalActivations { get { return activations; } }
        /// <summary>Fixed steps on which a tile's collider, solid visual and logical state disagreed (must stay 0).</summary>
        public int GhostViolations { get; private set; }
        /// <summary>Solid tiles that (re)appeared around an occupant and were switched off instead (safety net).</summary>
        public int EmbedsPrevented { get; private set; }
        /// <summary>Contact / occupancy / embed detections made by the analytic CharacterController capsule test (ISSUE-LEP003-03).</summary>
        public int CapsuleDetections { get; private set; }
        /// <summary>Detections made only by the physics query (ragdoll parts, dynamic rigidbodies, actors without a controller).</summary>
        public int QueryDetections { get; private set; }
        /// <summary>Capsule detections where the same physics query did NOT report that CharacterController (the runtime gap; diagnostic only).</summary>
        public int QueryMissedController { get; private set; }
        /// <summary>Tiles a reset/disarm could not restore because their volume was occupied (deferred).</summary>
        public int ResetDeferrals { get; private set; }
        /// <summary>Deferred tiles at the most recent reset/disarm.</summary>
        public int LastResetDeferred { get; private set; }
        public int BlockedEvents { get; private set; }
        public int IgnoredTriggers { get; private set; }
        public int Transitions { get; private set; }
        public string LastLabAction { get; private set; } = "";
        public IEnumerable<string> RecentLog { get { return recent; } }

        public CrumbleTileState GetState(int i) { return Valid(i) ? rt[i].m.State : CrumbleTileState.Intact; }
        public CrumbleCause GetLastCause(int i) { return Valid(i) ? rt[i].m.LastCause : CrumbleCause.None; }
        public bool IsResetDeferred(int i) { return Valid(i) && rt[i].m.ResetDeferred; }
        public bool IsColliderOn(int i) { return Valid(i) && rt[i].body != null && rt[i].body.enabled; }
        public bool IsVisualSolid(int i) { return Valid(i) && rt[i].visualSolid; }
        public BoxCollider GetTileCollider(int i) { return Valid(i) ? rt[i].body : null; }
        public string GetTileId(int i) { return Valid(i) ? rt[i].spec.id : ""; }
        /// <summary>Last occupant seen in the tile's restore volume: "&lt;actor&gt; (capsule)", "&lt;actor&gt; (query: &lt;collider&gt;)" or "&lt;body&gt; (body)".</summary>
        public string GetOccupant(int i) { return Valid(i) ? rt[i].occupant : ""; }
        /// <summary>Who caused the tile's last contact crack (same format as <see cref="GetOccupant"/>).</summary>
        public string GetLastContactBy(int i) { return Valid(i) ? rt[i].contactBy : ""; }
        public int GetCrackSteps(int i) { return Valid(i) ? CrackSteps(rt[i], Time.fixedDeltaTime) : 0; }
        /// <summary>World position of the tile's top centre.</summary>
        public Vector3 GetTileTop(int i)
        {
            if (!Valid(i)) return transform.position;
            return rt[i].root.TransformPoint(new Vector3(0f, Thickness * 0.5f, 0f));
        }

        bool Valid(int i) { return EnsureRuntime() && i >= 0 && i < rt.Length; }

        // clamped parameters (the panel may write fields directly; the Inspector ranges are the soft range)
        float Thickness { get { return Mathf.Clamp(tileThickness, 0.2f, 1f); } }
        float CrackTime(TileRt t) { return Mathf.Clamp(t.spec.crackTimeOverride > 0f ? t.spec.crackTimeOverride : crackTime, 0.4f, 1.2f); }
        int CrackSteps(TileRt t, float dt) { return CrumbleTimings.Steps(CrackTime(t), dt); }
        CrumbleTimings TimingsFor(TileRt t, float dt)
        {
            return CrumbleTimings.From(CrackTime(t), Mathf.Clamp(absentTime, 1.5f, 6f), Mathf.Clamp(restoreTime, 0.3f, 1.5f),
                                       Mathf.Clamp(blockedRecheck, dt, 0.5f), dt);
        }

        // ------------------------------------------------------------------ Unity lifecycle
        void Awake()
        {
            EnsureRuntime();
        }

        void OnEnable()
        {
            if (!EnsureRuntime()) return;
            // Safety net: the tile geometry just (re)appeared with its GameObject. If anything stands inside a solid slab,
            // switch that tile off and defer it (never depenetrate the player out of a tile).
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                if (!t.m.Solid || !Embedded(t)) continue;
                CrumbleTransition tr;
                if (t.m.DeferEmbedded(out tr))
                {
                    EmbedsPrevented++;
                    Apply(t, tr);
                }
            }
        }

        void OnDestroy()
        {
            DestroyRuntimeMaterials();
        }

        bool EnsureRuntime()
        {
            if (runtimeReady) return true;
            if (!Application.isPlaying) return false;
            if (tiles == null || tiles.Length == 0) GenerateStraightLayout();
            BuildProxyGeometry();
            CacheRuntime();
            CreateRuntimeMaterials();
            sequence = new CrumbleSequence(rt.Length, seed, shuffleSequence);
            runtimeReady = true;
            for (int i = 0; i < rt.Length; i++) ApplyVisual(rt[i]);
            return true;
        }

        void FixedUpdate()
        {
            if (!runtimeReady) return;
            float dt = Time.fixedDeltaTime;
            bool synced = false;
            CrumbleTransition tr;

            // 1) reset-deferred restores: always (also disarmed / paused) — this is reset completion, not hazard progress
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                if (!t.m.ResetDeferred) continue;
                bool occ = Occupied(t, ref synced);
                if (t.m.TickDeferred(occ, out tr)) Apply(t, tr);
            }

            // 2) optional H15.P18
            if (PieceActive && restoreOnPlayerRespawn) PollRespawn(ref synced);

            if (PieceActive && !paused)
            {
                hazardStep++;
                // 3) phase clock first, so a tile cracked in step s gets exactly crackSteps ticks (Absent at s + crackSteps)
                for (int i = 0; i < rt.Length; i++)
                {
                    var t = rt[i];
                    if (t.m.ResetDeferred || t.m.State == CrumbleTileState.Intact) continue;
                    bool occ = t.m.NeedsOccupancy && Occupied(t, ref synced);
                    if (t.m.Tick(occ, TimingsFor(t, dt), out tr)) Apply(t, tr);
                }

                // 4) contacts
                if (triggerMode != TriggerMode.ManualOnly)
                {
                    int delay = triggerMode == TriggerMode.ContactDelay ? CrumbleTimings.StepsOrZero(Mathf.Clamp(contactDelay, 0f, 1f), dt) : 0;
                    for (int i = 0; i < rt.Length; i++)
                    {
                        var t = rt[i];
                        if (!t.m.CanTrigger) continue;
                        if (t.m.Contact(Touching(t), delay, CrackSteps(t, dt), out tr)) Apply(t, tr);
                    }
                }

                // 5) lab/QA sequence
                if (sequenceMode)
                {
                    sequenceSteps++;
                    if (sequenceSteps >= CrumbleTimings.Steps(Mathf.Clamp(sequenceInterval, 0.6f, 10f), dt))
                    {
                        sequenceSteps = 0;
                        CrackNext(CrumbleCause.Sequence);
                    }
                }
            }

            CheckInvariants();
        }

        void Update()
        {
            if (!runtimeReady) return;
            AnimateVisuals();
        }

        // ------------------------------------------------------------------ CoursePiece hooks
        protected override void OnCourseReset(CourseResetScope scope)
        {
            if (!EnsureRuntime()) return;
            sequence = new CrumbleSequence(rt.Length, seed, shuffleSequence);
            cyclesSinceReset = 0;
            hazardStep = 0;
            sequenceSteps = 0;
            var a = ResolveActor();
            lastRespawns = a != null ? a.Respawns : -1;
            RestoreAll(CrumbleCause.Reset);
            LastLabAction = "reset (" + scope + ")" + (LastResetDeferred > 0 ? ": " + LastResetDeferred + " tile(s) deferred, occupied" : "");
        }

        protected override void OnCourseActiveChanged(bool active)
        {
            if (!EnsureRuntime()) return;
            if (!active)
            {
                // Disarm: inert, and no tile left Absent / Cracking (occupied non-solid tiles deferred, never restored into the player).
                RestoreAll(CrumbleCause.Disarm);
                sequenceSteps = 0;
            }
        }

        public override string ValidateConfiguration()
        {
            if (tiles == null || tiles.Length == 0) return "H15: no tiles (Build Proxy Geometry generates the standard row)";
            for (int i = 0; i < tiles.Length; i++)
            {
                var s = tiles[i];
                if (s == null) return "H15: tile " + i + " is empty";
                if (s.size.x < 1f || s.size.y < 1f) return "H15: tile " + s.id + " smaller than 1.0 × 1.0 m (capsule 0.70 m + slack)";
                for (int j = i + 1; j < tiles.Length; j++)
                {
                    var o = tiles[j];
                    if (o == null) continue;
                    if (s.id == o.id) return "H15: duplicate tile id " + s.id;
                    float r1 = 0.5f * s.size.magnitude, r2 = 0.5f * o.size.magnitude;
                    bool axisAligned = Mathf.Approximately(s.yaw, 0f) && Mathf.Approximately(o.yaw, 0f);
                    Vector3 d = s.localTop - o.localTop;
                    bool overlap = axisAligned
                        ? Mathf.Abs(d.x) < 0.5f * (s.size.x + o.size.x) - 1e-3f && Mathf.Abs(d.z) < 0.5f * (s.size.y + o.size.y) - 1e-3f && Mathf.Abs(d.y) < tileThickness
                        : new Vector2(d.x, d.z).magnitude < Mathf.Min(r1, r2);
                    if (overlap) return "H15: tiles " + s.id + " and " + o.id + " overlap";
                }
            }
            var ls = transform.lossyScale;
            if (Mathf.Abs(ls.x - 1f) > 1e-3f || Mathf.Abs(ls.y - 1f) > 1e-3f || Mathf.Abs(ls.z - 1f) > 1e-3f)
                return "H15: non-unit scale " + ls + " (collider and restore-volume math assume scale 1)";
            if (sequenceMode) return "H15: Sequence mode is a lab/QA mode, never a Composition default";
            if (triggerMode == TriggerMode.ManualOnly) return "H15: ManualOnly is lab-only (Composition needs Contact or ContactDelay)";
            return null;
        }

        // ------------------------------------------------------------------ IHazardLabSteppable
        public string LabHazardName { get { return "H15 Crumblewalk · " + Id; } }

        /// <summary>Cracks the Intact tile under the player, else the next Intact tile of the seeded sequence. Needs the hazard armed.</summary>
        public void LabTrigger()
        {
            if (!EnsureRuntime()) return;
            if (!PieceActive)
            {
                IgnoredTriggers++;
                LastLabAction = "TRIGGER ignored: H15 is disarmed (arm it first)";
                return;
            }
            int under = TileIndexUnderPlayer();
            if (under >= 0 && rt[under].m.CanTrigger) { TriggerTile(under, CrumbleCause.Manual); return; }
            CrackNext(CrumbleCause.Manual);
        }

        /// <summary>Pause freezes the hazard clock and contact processing (the player still moves). Reset-deferred restores continue.</summary>
        public bool LabPaused
        {
            get { return paused; }
            set
            {
                if (paused == value) return;
                paused = value;
                LastLabAction = paused ? "paused" : "resumed";
            }
        }

        /// <summary>
        /// Advances every running tile by the number of fixed steps to the NEXT phase boundary of any tile (relative timing kept),
        /// respecting the occupancy rule (a step into Intact while occupied goes to Blocked). With every tile Intact it cracks the
        /// next tile (as TRIGGER). Pauses the hazard first if it was running (design 04: STEP is a paused-mode control).
        /// </summary>
        public void LabStep()
        {
            if (!EnsureRuntime()) return;
            if (!PieceActive) { LastLabAction = "STEP ignored: H15 is disarmed"; return; }
            paused = true;
            int k = int.MaxValue;
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                if (t.m.ResetDeferred || t.m.State == CrumbleTileState.Intact) continue;
                k = Mathf.Min(k, Mathf.Max(1, t.m.StepsToBoundary));
            }
            if (k == int.MaxValue) { CrackNext(CrumbleCause.Step); return; }
            float dt = Time.fixedDeltaTime;
            bool synced = false;
            CrumbleTransition tr;
            for (int s = 0; s < k; s++)
            {
                hazardStep++;
                for (int i = 0; i < rt.Length; i++)
                {
                    var t = rt[i];
                    if (t.m.ResetDeferred || t.m.State == CrumbleTileState.Intact) continue;
                    bool occ = t.m.NeedsOccupancy && Occupied(t, ref synced);
                    if (t.m.Tick(occ, TimingsFor(t, dt), out tr)) Apply(t, tr);
                }
            }
            LastLabAction = "STEP +" + k + " fixed steps";
            CheckInvariants();
        }

        /// <summary>Seed for the TRIGGER / Sequence order; applied at the next reset (design 04 §5.6).</summary>
        public int LabSeed { get { return seed; } set { seed = value; } }
        /// <summary>Cracks started since the last reset.</summary>
        public int LabCycleIndex { get { return cyclesSinceReset; } }

        public string LabPhase
        {
            get
            {
                if (!runtimeReady) return "—";
                int deferred = 0, running = 0;
                for (int i = 0; i < rt.Length; i++)
                {
                    if (rt[i].m.ResetDeferred) deferred++;
                    else if (rt[i].m.State != CrumbleTileState.Intact) running++;
                }
                string pre = paused ? "[paused] " : "";
                if (!PieceActive) return deferred > 0 ? "disarmed · " + deferred + " restore(s) waiting (occupied)" : "disarmed · all Intact";
                int f = FocusTile();
                if (f < 0) return pre + "all Intact (" + rt.Length + ")";
                var t = rt[f];
                string s = pre + t.spec.id + " " + (t.m.ResetDeferred ? "Blocked (reset deferred)" : t.m.State.ToString());
                if (t.m.State == CrumbleTileState.Blocked && !string.IsNullOrEmpty(t.occupant)) s += " · occupied by " + t.occupant;
                if (running + deferred > 1) s += " · +" + (running + deferred - 1) + " more";
                return s;
            }
        }

        public float LabPhaseRemaining
        {
            get
            {
                int f = runtimeReady ? FocusTile() : -1;
                return f < 0 ? 0f : rt[f].m.StepsToBoundary * Time.fixedDeltaTime;
            }
        }

        // ------------------------------------------------------------------ public lab / test API
        /// <summary>Cracks tile <paramref name="i"/> now (only if Intact). Returns false when ignored.</summary>
        public bool TriggerTile(int i, CrumbleCause cause = CrumbleCause.Manual)
        {
            if (!Valid(i)) return false;
            var t = rt[i];
            CrumbleTransition tr;
            if (t.m.Trigger(CrackSteps(t, Time.fixedDeltaTime), cause, out tr))
            {
                Apply(t, tr);
                LastLabAction = cause + ": " + t.spec.id + " cracking";
                return true;
            }
            IgnoredTriggers++;
            LastLabAction = cause + " ignored: " + t.spec.id + " is " + t.m.State;
            Log(t.spec.id + " trigger ignored (" + cause + ", state " + t.m.State + ")");
            return false;
        }

        /// <summary>Index of the tile whose footprint (+ capsule radius) contains <paramref name="feet"/> and whose top is at or just below it; −1 = none.</summary>
        public int TileIndexAt(Vector3 feet)
        {
            if (!EnsureRuntime()) return -1;
            int best = -1;
            float bestTop = float.NegativeInfinity;
            float T = Thickness;
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                var p = t.root.InverseTransformPoint(feet);
                float hx = 0.5f * t.spec.size.x + 0.35f, hz = 0.5f * t.spec.size.y + 0.35f;
                if (Mathf.Abs(p.x) > hx || Mathf.Abs(p.z) > hz) continue;
                if (p.y < 0.5f * T - 0.15f || p.y > 0.5f * T + 2.5f) continue;
                float top = GetTileTop(i).y;
                if (top > bestTop) { bestTop = top; best = i; }
            }
            return best;
        }

        public int TileIndexUnderPlayer()
        {
            var a = ResolveActor();
            return a != null ? TileIndexAt(a.Position) : -1;
        }

        /// <summary>World restore (occupancy) volume of tile <paramref name="i"/>.</summary>
        public bool GetRestoreVolume(int i, out Vector3 center, out Vector3 halfExtents, out Quaternion rotation)
        {
            center = Vector3.zero; halfExtents = Vector3.zero; rotation = Quaternion.identity;
            if (!Valid(i)) return false;
            RestoreVolume(rt[i], out center, out halfExtents, out rotation);
            return true;
        }

        // ------------------------------------------------------------------ internals
        CourseActor ResolveActor()
        {
            if (actor == null && !actorSearched)
            {
                actorSearched = true;
                actor = FindAnyObjectByType<CourseActor>();
            }
            return actor;
        }

        bool CrackNext(CrumbleCause cause)
        {
            if (sequence == null || sequence.Count != rt.Length) sequence = new CrumbleSequence(rt.Length, seed, shuffleSequence);
            int i = sequence.Next(k => k >= 0 && k < rt.Length && rt[k].m.CanTrigger);
            if (i < 0)
            {
                IgnoredTriggers++;
                LastLabAction = cause + " ignored: no Intact tile";
                Log("trigger ignored (" + cause + "): no Intact tile");
                return false;
            }
            return TriggerTile(i, cause);
        }

        int FocusTile()
        {
            int f = -1, best = int.MaxValue;
            for (int i = 0; i < rt.Length; i++)
            {
                var m = rt[i].m;
                if (m.State == CrumbleTileState.Intact) continue;
                int s = m.ResetDeferred ? 0 : m.StepsToBoundary;
                if (s < best) { best = s; f = i; }
            }
            return f;
        }

        void RestoreAll(CrumbleCause cause)
        {
            bool synced = false;
            int deferredNow = 0;
            CrumbleTransition tr;
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                int before = t.m.Deferrals;
                bool occ = !t.m.Solid && Occupied(t, ref synced);
                if (t.m.Reset(occ, cause, out tr)) Apply(t, tr);
                else SyncColliderAndVisual(t);
                if (t.m.Deferrals != before)
                {
                    deferredNow++;
                    ResetDeferrals++;
                    Log(t.spec.id + " restore DEFERRED by " + cause + ": volume occupied by " + (string.IsNullOrEmpty(t.occupant) ? "?" : t.occupant));
                    if (RestoreBlocked != null) RestoreBlocked(t.index, t.occupant);
                }
            }
            LastResetDeferred = deferredNow;
        }

        void PollRespawn(ref bool synced)
        {
            var a = ResolveActor();
            if (a == null) return;
            if (lastRespawns < 0) { lastRespawns = a.Respawns; return; }
            if (a.Respawns == lastRespawns) return;
            lastRespawns = a.Respawns;
            CrumbleTransition tr;
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                if (t.m.Solid || t.m.ResetDeferred) continue;
                bool occ = Occupied(t, ref synced);
                if (t.m.RestoreNowIfClear(occ, CrumbleCause.Respawn, out tr)) Apply(t, tr);
            }
        }

        void Apply(TileRt t, CrumbleTransition tr)
        {
            SyncColliderAndVisual(t);
            Transitions++;
            if (tr.to == CrumbleTileState.Cracking) { cyclesSinceReset++; activations++; }
            if (tr.to == CrumbleTileState.Blocked)
            {
                BlockedEvents++;
                if (RestoreBlocked != null) RestoreBlocked(t.index, t.occupant);
            }
            Log(t.spec.id + " " + tr.from + "->" + tr.to + " cause=" + tr.cause +
                (tr.to == CrumbleTileState.Blocked && !string.IsNullOrEmpty(t.occupant) ? " by=" + t.occupant : "") +
                (tr.to == CrumbleTileState.Cracking ? " activation=" + activations : "") +
                (tr.to == CrumbleTileState.Cracking && tr.cause == CrumbleCause.Contact ? " by=" + t.contactBy : ""));
            if (CueRaised != null) CueRaised(t.index, tr.to, t.m.StepsToBoundary * Time.fixedDeltaTime);
        }

        void SyncColliderAndVisual(TileRt t)
        {
            if (t.body != null && t.body.enabled != t.m.Solid) t.body.enabled = t.m.Solid;
            ApplyVisual(t);
        }

        void CheckInvariants()
        {
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                bool solid = t.m.Solid;
                bool col = t.body != null && t.body.enabled;
                if (col == solid && t.visualSolid == solid) continue;
                GhostViolations++;
                Debug.LogError("[H15] " + Id + " " + t.spec.id + " ghost-collider invariant broken (state " + t.m.State + ", collider " + col +
                               ", solid visual " + t.visualSolid + ") — repaired", this);
                SyncColliderAndVisual(t);
            }
        }

        void Log(string what)
        {
            string line = "[H15] " + Id + " " + what + " step=" + hazardStep + " t=" + Time.time.ToString("0.000");
            recent.Enqueue(line);
            while (recent.Count > RecentMax) recent.Dequeue();
            if (logTransitions) Debug.Log(line, this);
        }

        // ---- physics queries (layer Default only in CharacterLab; triggers ignored: only physical bodies can be embedded) ----

        void RestoreVolume(TileRt t, out Vector3 center, out Vector3 half, out Quaternion rot)
        {
            float T = Thickness;
            float below = Mathf.Clamp(occupancyBelow, 0.4f, 3f), above = Mathf.Clamp(occupancyHeight, 2.1f, 3.5f);
            float margin = Mathf.Clamp(occupancyMargin, 0.05f, 0.3f);
            float bottom = -0.5f * T - below, top = 0.5f * T + above;
            center = t.root.TransformPoint(new Vector3(0f, 0.5f * (bottom + top), 0f));
            half = new Vector3(0.5f * t.spec.size.x + margin, 0.5f * (top - bottom), 0.5f * t.spec.size.y + margin);
            rot = t.root.rotation;
        }

        bool Occupied(TileRt t, ref bool synced)
        {
            if (!synced) { Physics.SyncTransforms(); synced = true; }   // ragdoll bones moved by animation since the last step
            Vector3 c, h; Quaternion r;
            RestoreVolume(t, out c, out h, out r);
            string who;
            bool occ = AnyOccupant(c, h, r, out who);
            t.occupant = occ ? who : "";
            return occ;
        }

        bool Embedded(TileRt t)
        {
            float T = Thickness;
            var c = t.root.TransformPoint(Vector3.zero);
            // shrunk 0.05 m: a capsule RESTING on the top (lower sphere centre ~0.37 m above it, radius 0.35) is not "embedded"
            var h = new Vector3(Mathf.Max(0.01f, 0.5f * t.spec.size.x - 0.05f), Mathf.Max(0.01f, 0.5f * T - 0.05f), Mathf.Max(0.01f, 0.5f * t.spec.size.y - 0.05f));
            string who;
            bool occ = AnyOccupant(c, h, t.root.rotation, out who);
            if (occ) t.occupant = who;
            return occ;
        }

        // ---- ISSUE-LEP003-03: analytic CharacterController capsule test ----
        // At runtime (autoSyncTransforms off, after a motor Teleport) Physics.OverlapBox was seen NOT to report the player's
        // CharacterController, only ragdoll bone colliders inside it. The capsule is therefore tested analytically from the
        // controller's TRANSFORM + centre/height/radius (what Teleport and CharacterController.Move write), BEFORE the physics query.
        // The query stays for everything else: ragdoll parts (a downed body), dynamic rigidbodies, actors without a controller.

        void ScanActors()
        {
            if (actorsScanned) return;
            actorsScanned = true;
            AddActor(ResolveActor());
            foreach (var a in FindObjectsByType<CourseActor>(FindObjectsSortMode.None)) AddActor(a);
        }

        void AddActor(CourseActor a)
        {
            if (a == null || knownActors.Contains(a)) return;
            var cc = a.GetComponent<CharacterController>();
            if (cc == null && a.motor != null) cc = a.motor.GetComponent<CharacterController>();
            knownActors.Add(a);
            knownControllers.Add(cc);
        }

        /// <summary>
        /// Index of the first known actor whose CharacterController capsule intersects the oriented box, or −1.
        /// <para><b>Contact</b> (<paramref name="includeDown"/> false): only actors in control with an enabled controller. A downed
        /// body's contacts come from its ragdoll parts through the physics query.</para>
        /// <para><b>Occupancy</b> (<paramref name="includeDown"/> true): also a DOWN actor's controller even though it is DISABLED.
        /// S06 finding (H15_09): the lab reaction turns the controller off for the whole knockdown and get-up
        /// (<c>HazardLabReactionController</c> :492-493, :768-769, :878/888, :930), and from <c>BeginRecovery</c> (:702
        /// <c>Ragdoll.SetPhysical(false)</c> → <c>RuntimeRagdollRig</c> :404) the bone colliders are off too. During Recovering the
        /// player therefore has NO enabled collider. Meanwhile the gameplay root already waits at the planned stand spot
        /// (<c>motor.Teleport(p.endFeet)</c> :767 / <c>r.position</c> :925). At the end of the blend the controller is switched back on
        /// there (:1026) with no new clearance check; the spot was validated only at planning (:643, <c>RecoveryPlacement.CapsuleClear</c>),
        /// when the tile was still Absent. Counting this parked, disabled capsule (from the transform) keeps the tile from becoming
        /// solid where the controller will come back.</para>
        /// </summary>
        int CapsuleIn(Vector3 boxCentre, Vector3 boxHalf, Quaternion boxRot, bool includeDown, out bool parked)
        {
            ScanActors();
            parked = false;
            for (int k = 0; k < knownActors.Count; k++)
            {
                var a = knownActors[k];
                var cc = knownControllers[k];
                if (a == null || cc == null || !cc.gameObject.activeInHierarchy) continue;
                bool down = a.IsDown;
                if (down && !includeDown) continue;
                if (!down && !cc.enabled) continue;      // in control but no capsule (e.g. mid-teleport): nothing physical there
                if (cc.transform.IsChildOf(transform)) continue;
                Vector3 p0, p1; float r;
                CrumbleCapsuleMath.CapsuleOf(cc, out p0, out p1, out r);
                if (CrumbleCapsuleMath.SegmentBoxDistance(p0, p1, boxCentre, boxHalf, boxRot) <= r) { parked = !cc.enabled; return k; }
            }
            return -1;
        }

        /// <summary>
        /// Occupancy only: a DOWN actor's body point (<see cref="CourseActor.Position"/> = the ragdoll hips while down) within one
        /// capsule radius of the box. While the lab plays the get-up its bone colliders are disabled, so neither the query nor the
        /// capsule sees the visible body lying in the hole. This keeps the tile open until the body has left, not just the stand spot.
        /// </summary>
        int DownBodyIn(Vector3 boxCentre, Vector3 boxHalf, Quaternion boxRot)
        {
            for (int k = 0; k < knownActors.Count; k++)
            {
                var a = knownActors[k];
                if (a == null || !a.isActiveAndEnabled || !a.IsDown) continue;
                var local = Quaternion.Inverse(boxRot) * (a.Position - boxCentre);
                if (CrumbleCapsuleMath.PointBoxDistance(local, boxHalf) <= DownBodyRadius) return k;
            }
            return -1;
        }

        /// <summary>Radius around a down actor's hips counted as occupied (m). TEMP 0.35 = the capsule radius.</summary>
        const float DownBodyRadius = 0.35f;
        /// <summary>Occupancy detections by a down actor's parked (disabled) controller capsule or its hips point (S06 finding).</summary>
        public int DownActorDetections { get; private set; }

        /// <summary>Diagnostic: the capsule test hit but the same physics query did not list that controller (counted; warned once).</summary>
        void NoteQueryMiss(CharacterController cc, int n)
        {
            for (int i = 0; i < n; i++) if (Hits[i] == cc) return;
            QueryMissedController++;
            if (queryMissWarned) return;
            queryMissWarned = true;
            Debug.LogWarning("[H15] " + Id + " DIAG (ISSUE-LEP003-03): OverlapBox did not report " + cc.name + " (CharacterController enabled=" + cc.enabled +
                             ", transform=" + cc.transform.position.ToString("F3") + ", bounds.center=" + cc.bounds.center.ToString("F3") +
                             ", height=" + cc.height.ToString("F2") + " radius=" + cc.radius.ToString("F2") + ", query results=" + n +
                             "). Using the analytic capsule.", this);
        }

        bool AnyOccupant(Vector3 c, Vector3 h, Quaternion r, out string who)
        {
            who = "";
            int n = Physics.OverlapBoxNonAlloc(c, h, Hits, r, ~0, QueryTriggerInteraction.Ignore);
            // 1) every known actor's controller capsule, analytically (the anti-embedding guarantee must not rely on bones),
            //    including a DOWN actor's parked, disabled controller: where control will come back (S06 / H15_09)
            bool parked;
            int k = CapsuleIn(c, h, r, true, out parked);
            if (k >= 0)
            {
                if (!parked) NoteQueryMiss(knownControllers[k], n);
                ClearHits(0, n);
                CapsuleDetections++;
                if (parked) DownActorDetections++;
                who = knownActors[k].name + (parked ? " (parked capsule, down)" : " (capsule)");
                return true;
            }
            // 1b) a down actor's body (hips) while its bone colliders may be off (get-up)
            int kb = DownBodyIn(c, h, r);
            if (kb >= 0)
            {
                ClearHits(0, n);
                DownActorDetections++;
                who = knownActors[kb].name + " (down body)";
                return true;
            }
            // 2) whatever the physics query reports: ragdoll parts, other actors, dynamic rigidbodies
            for (int i = 0; i < n; i++)
            {
                var col = Hits[i];
                Hits[i] = null;
                if (col == null || col.transform.IsChildOf(transform)) continue;
                var a = CourseActor.Find(col);
                if (a != null) { AddActor(a); QueryDetections++; who = a.name + " (query: " + col.name + ")"; ClearHits(i + 1, n); return true; }
                var rb = col.attachedRigidbody;
                if (rb != null && !rb.isKinematic) { QueryDetections++; who = rb.name + " (body)"; ClearHits(i + 1, n); return true; }
            }
            return false;
        }

        static void ClearHits(int from, int n) { for (int i = from; i < n; i++) Hits[i] = null; }

        bool Touching(TileRt t)
        {
            if (t.body == null || !t.body.enabled) return false;
            float T = Thickness, W = t.spec.size.x, L = t.spec.size.y;
            ScanActors();
            // cheap broadphase, only when the single known actor is in control (a ragdolled body can spread out: no broadphase then)
            if (knownActors.Count == 1 && knownActors[0] != null && !knownActors[0].IsDown)
            {
                var p = t.root.InverseTransformPoint(knownActors[0].Position);
                if (Mathf.Abs(p.x) > 0.5f * W + 1f || Mathf.Abs(p.z) > 0.5f * L + 1f || p.y > 0.5f * T + 3f || p.y < -0.5f * T - 3f) return false;
            }
            float inset = Mathf.Clamp(contactInset, 0f, 0.3f), slab = Mathf.Clamp(contactSlabHeight, 0.2f, 0.5f);
            float y0 = 0.5f * T - 0.05f, y1 = 0.5f * T + slab;
            var c = t.root.TransformPoint(new Vector3(0f, 0.5f * (y0 + y1), 0f));
            var h = new Vector3(Mathf.Max(0.05f, 0.5f * W - inset), 0.5f * (y1 - y0), Mathf.Max(0.05f, 0.5f * L - inset));
            var rot = t.root.rotation;
            float rise = Mathf.Clamp(contactRiseFilter, 0f, 2f);
            int n = Physics.OverlapBoxNonAlloc(c, h, Hits, rot, ~0, QueryTriggerInteraction.Ignore);

            // 1) controlled actors' capsules, analytically (ISSUE-LEP003-03)
            bool parked;
            int k = CapsuleIn(c, h, rot, false, out parked);   // parked is always false here: down actors are excluded
            if (k >= 0 && !(rise > 0f && knownActors[k].Velocity.y > rise))
            {
                NoteQueryMiss(knownControllers[k], n);
                ClearHits(0, n);
                CapsuleDetections++;
                t.contactBy = knownActors[k].name + " (capsule)";
                return true;
            }
            // 2) the physics query: ragdoll parts of a downed body, actors without a controller
            bool hit = false;
            for (int i = 0; i < n; i++)
            {
                var col = Hits[i];
                Hits[i] = null;
                if (hit || col == null) continue;
                var who = CourseActor.Find(col);
                if (who == null) continue;
                if (rise > 0f && who.Velocity.y > rise) continue;
                AddActor(who);
                QueryDetections++;
                t.contactBy = who.name + " (query: " + col.name + ")";
                hit = true;
            }
            return hit;
        }
    }

    /// <summary>
    /// ISSUE-LEP003-03 helper (self-contained copy of the H09 approach): a CharacterController's capsule as a segment + radius from
    /// its transform, and the distance from a segment to an oriented box. Capsule ∩ box ⇔ SegmentBoxDistance ≤ radius.
    /// </summary>
    public static class CrumbleCapsuleMath
    {
        /// <summary>Capsule axis end points (sphere centres) and radius, from the controller's transform, centre, height, radius and scale.</summary>
        public static void CapsuleOf(CharacterController cc, out Vector3 p0, out Vector3 p1, out float r)
        {
            Transform t = cc.transform;
            Vector3 s = t.lossyScale;
            r = cc.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
            float half = Mathf.Max(0f, cc.height * Mathf.Abs(s.y) * 0.5f - r);
            Vector3 c = t.TransformPoint(cc.center);
            Vector3 up = t.up;
            p0 = c - up * half;
            p1 = c + up * half;
        }

        /// <summary>Distance from segment ab to an oriented box (centre, half extents, rotation). The distance along the segment is
        /// convex, so a ternary search (40 iterations) plus both end points is exact to well under a millimetre.</summary>
        public static float SegmentBoxDistance(Vector3 a, Vector3 b, Vector3 centre, Vector3 half, Quaternion rot)
        {
            Quaternion inv = Quaternion.Inverse(rot);
            Vector3 la = inv * (a - centre), lb = inv * (b - centre);
            float lo = 0f, hi = 1f;
            for (int it = 0; it < 40; it++)
            {
                float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                if (PointBoxDistance(Vector3.Lerp(la, lb, m1), half) <= PointBoxDistance(Vector3.Lerp(la, lb, m2), half)) hi = m2;
                else lo = m1;
            }
            float best = PointBoxDistance(Vector3.Lerp(la, lb, (lo + hi) * 0.5f), half);
            return Mathf.Min(best, Mathf.Min(PointBoxDistance(la, half), PointBoxDistance(lb, half)));
        }

        /// <summary>Distance from a box-local point to a box of half extents h centred at the origin (0 inside).</summary>
        public static float PointBoxDistance(Vector3 p, Vector3 h)
        {
            var d = new Vector3(Mathf.Max(0f, Mathf.Abs(p.x) - h.x), Mathf.Max(0f, Mathf.Abs(p.y) - h.y), Mathf.Max(0f, Mathf.Abs(p.z) - h.z));
            return d.magnitude;
        }
    }
}
