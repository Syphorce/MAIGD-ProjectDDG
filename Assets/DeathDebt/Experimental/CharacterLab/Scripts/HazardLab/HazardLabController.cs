using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-HAZLAB-01 Hazard Lab (Character Lab only; TEMP values; never in production scenes). Fires a real production hazard
    /// (HazardRegistry.Launch) at the worn CV character; Health stays the only damage authority; an accepted hit hands the body
    /// to <see cref="HazardLabReactionController"/>.
    ///
    /// Hit-handler ownership: the lab installs ONE cached delegate on <see cref="HazardRegistry.HitHandler"/>, only if the slot is
    /// empty or holds this scene's <see cref="PlayerHealth.TryHit"/>; it always calls Health directly (never a stored chain), so
    /// it can never wrap itself. Any other owner is reported and left alone. It re-installs after Health re-enables, and on
    /// disable/scene exit gives the slot back exactly as found. Health's QA immunity and damage resolver, the R-key flag, the
    /// gameplay camera, the hazard viewer and the input mode are recorded on enable and restored on disable; presets are
    /// applied on top of the recorded values, never assumed to be false/null/enabled.
    /// </summary>
    [DefaultExecutionOrder(240)]
    public partial class HazardLabController : MonoBehaviour
    {
        /// <summary>Gameplay (appended, ordinals kept): the MOVE-V1 third-person gameplay camera (ThirdPersonCameraRig), same rig and values as TNC_SyntyPrototype_MovementV1.</summary>
        public enum ViewMode { Follow, Orbit, Fixed, FirstPerson, Gameplay }
        static readonly ViewMode[] CycleOrder = { ViewMode.Gameplay, ViewMode.Follow, ViewMode.Orbit, ViewMode.Fixed, ViewMode.FirstPerson };

        [Header("Saved profile (runtime edits go to a copy)")]
        public HazardLabProfile profile;
        [Tooltip("TNC-F06-006: per-family cannon tuning (Linear / Half-Moon / Cone). Optional; empty = the lab behaves as before.")]
        public HazardLabCannonFamilies cannonFamilies;
        [Header("Scene wiring (set by Death Debt ▸ Character Lab ▸ Add or Update Hazard Lab)")]
        public HazardRegistry registry;
        public PlayerHealth health;
        public RestartController restart;
        public InputRouter input;
        public FirstPersonPlayerMotor motor;
        public PlayerCharacterRig characterRig;
        public HazardLabReactionController reaction;
        public HazardLabObserverCamera observer;
        public Camera gameplayCamera;
        public Transform launchMarker;
        [Tooltip("Places to test recovery: Open floor, Wall, Ledge, Low ceiling.")]
        public Transform[] stations;
        public string[] stationNames;
        [Tooltip("Particle-only effect for the VFX preview (no damage, no collider).")]
        public GameObject previewVfx;
        public ViewMode startView = ViewMode.Follow;
        [Tooltip("Start in the Gameplay view (the MovementV1 third-person camera) instead of Start View, when Start View is still Follow. " +
                 "Older scenes keep Follow serialized, so this lets them open in Gameplay without a scene edit. TEMP.")]
        public bool startInGameplayView = true;
        public bool showPanel = true;
        [Tooltip("Also print every trace line to the Console.")]
        public bool traceToConsole = true;

        /// <summary>The runtime copy the panel edits (the asset is untouched until 'Save to profile').</summary>
        public HazardLabProfile Profile { get; private set; }
        public ViewMode View { get; private set; }
        public int Station { get; private set; }
        public bool HandlerInstalled => registry != null && registry.HitHandler == handler;
        /// <summary>Set when another component owns the registry's hit handler (the lab then leaves it alone).</summary>
        public string HandlerConflict { get; private set; }
        public int HandlerInstalls { get; private set; }

        // ---- counters: totals, plus the current cycle (since the last Reset) ----
        public int Fired, Contacts, Accepted, Rejected, Blocked, BlockedRemoved, HealthDeductions, Resets;
        public int CycleFired, CycleAccepted, CycleRejected, CycleBlocked, CycleDeductions;
        // TNC-HAZLAB-UX-01: physical contact vs impulse vs Health damage, counted per DISTINCT projectile (one shot can touch several
        // body parts). Impulses come from the reaction (knockdown, accepted re-hit, interrupt, lab-only push).
        public int PhysicalContacts, IFrameRejected, PushOnlyImpacts;
        public int CyclePhysicalContacts, CycleIFrameRejected, CyclePushOnly;
        int cycleImpulseBase;
        /// <summary>Impulses applied to the body since the last Reset.</summary>
        public int CycleImpulses => reaction != null ? reaction.ImpulsesApplied - cycleImpulseBase : 0;

        /// <summary>TNC-HAZLAB-UX-01: one row per lab projectile fired this cycle (cleared by Reset).</summary>
        public class ShotRecord
        {
            public int serial;
            /// <summary>0 = single shot; 1..N = position in a volley.</summary>
            public int volleyIndex;
            public float launchTime, firstContactTime = -1f;
            public HazardLabReactionController.State stateAtContact;
            /// <summary>Trigger contacts this projectile made with the body (several body parts can count).</summary>
            public int contacts;
            public bool healthAccepted, impulse;
            public int damage;
            public string result = "in flight";
            // TNC-F06-007: measured Health times (Time.timeAsDouble, the clock Health uses) for boundary checks.
            /// <summary>When Health accepted this projectile (−1 = never).</summary>
            public double acceptedAt = -1;
            /// <summary>When Health first rejected it inside the window (−1 = never), and the window time left then (s).</summary>
            public double firstWindowRejectAt = -1;
            public float windowLeftAtReject;
            /// <summary>Accepted under the Distinct hits rule (window skipped).</summary>
            public bool distinctRule;
        }
        public readonly List<ShotRecord> Ledger = new List<ShotRecord>();
        readonly Dictionary<int, ShotRecord> ledgerBySerial = new Dictionary<int, ShotRecord>();
        readonly HashSet<int> touchedSerials = new HashSet<int>(), iframeSerials = new HashSet<int>();
        public HazardLabImpact LastContact { get; private set; }
        public readonly List<string> TraceLines = new List<string>();

        struct Baseline
        {
            public bool valid, invulnerable, restartKey, gameplayCameraEnabled, observerEnabled;
            // TNC-F06-007: Health's window and the character rig's inset camera, given back exactly as found on disable.
            public float iFrameSeconds;
            public bool rigHotkey, rigRectValid;
            public Rect rigRect;
            public PlayerCharacterRig.InspectionView rigView;
            public Func<HazardDefinition, int> resolver;
            public Transform viewer;
            public InputRouter.Mode inputMode;
        }
        Baseline baseline;

        struct Shot { public int serial; public float speed; public Vector3 start, dir; public float time; }
        readonly Dictionary<Hazard, Shot> shots = new Dictionary<Hazard, Shot>();
        readonly HashSet<int> blockedLogged = new HashSet<int>();
        Func<Hazard, bool> handler;
        Func<HazardDefinition, int> lethalResolver;
        Func<Hazard, bool> replaced;
        HitResult? lastResolved;
        int shotSerial;
        bool inOwnReset, panelMode;
        float replayAt = -1f;
        int replayGeneration;
        int clipIndex = -1;
        readonly List<GameObject> vfxPool = new List<GameObject>();
        int vfxNext;
        bool subscribed;

        void Awake()
        {
            handler = OnContact;
            lethalResolver = _ => health != null ? Mathf.Max(1, health.Current) : 9999;
            Profile = profile != null ? Instantiate(profile) : ScriptableObject.CreateInstance<HazardLabProfile>();
            Profile.name = (profile != null ? profile.name : "HazardLab_Profile") + " (runtime copy)";
            Profile.hideFlags = HideFlags.DontSave;
            familyResolver = FamilyDamage;
            if (cannonFamilies != null)
            {
                Families = Instantiate(cannonFamilies);
                Families.name = cannonFamilies.name + " (runtime copy)";
                Families.hideFlags = HideFlags.DontSave;
                Profile.Families = Families;
                originalHazard = Profile.hazard;
                if (Families.enabled) SelectFamily(SelectedFamily);
            }
            if (reaction != null)
            {
                reaction.Profile = Profile;
                reaction.Trace = Trace;
                if (observer != null) reaction.observer = observer.Camera;
            }
        }

        void OnEnable()
        {
            baseline = new Baseline
            {
                valid = true,
                invulnerable = health != null && health.Invulnerable,
                resolver = health != null ? health.DamageResolver : null,
                restartKey = restart == null || restart.GameplayKeyEnabled,
                gameplayCameraEnabled = gameplayCamera != null && gameplayCamera.enabled,
                observerEnabled = observer != null && observer.Camera.enabled,
                viewer = registry != null ? registry.viewer : null,
                inputMode = input != null ? input.CurrentMode : InputRouter.Mode.Gameplay,
                iFrameSeconds = health != null ? health.invulnerabilitySeconds : (float)HealthModel.BaseInvulnerabilitySeconds,
                rigHotkey = characterRig == null || characterRig.inspectionHotkey,
            };
            // TNC-F06-007: in the lab F6 changes the MAIN camera; the rig's inset leaves F6 (Shift+F6 / panel button instead).
            if (characterRig != null) characterRig.inspectionHotkey = false;
            TakeInset();
            if (!subscribed)
            {
                if (health != null) { health.HitResolved += OnHitResolved; health.Damaged += OnDamaged; }
                if (restart != null) restart.Restarted += OnRestarted;
                if (registry != null) { registry.HazardLaunched += OnLaunched; registry.HazardBlocked += OnBlocked; }
                subscribed = true;
            }
            if (restart != null) restart.GameplayKeyEnabled = false; // R is the lab Reset: components are restored BEFORE the teleport
            SelectionOnEnable();   // TNC-LEP-003: record the scene movement profile; Defeated is handled only while an experiment is selected
            EnsureHandler();
            ApplyPreset();
            EnsureGameplayRig();
            SetView(View == default && !viewInitialised ? (startInGameplayView && startView == ViewMode.Follow ? ViewMode.Gameplay : startView) : View);
            viewInitialised = true;
            Trace($"lab enabled; recorded baseline: invulnerable={baseline.invulnerable} resolver={(baseline.resolver != null ? "set" : "none")} " +
                  $"Rkey={baseline.restartKey} gameplayCamera={baseline.gameplayCameraEnabled} input={baseline.inputMode}");
        }
        bool viewInitialised;

        void Start()
        {
            EnsureHandler();
            TakeInset();   // the rig creates its inset camera in its own Start (earlier execution order)
            ReportProgressionWriters();
        }

        void OnDisable()
        {
            SelectionOnDisable();   // TNC-LEP-003: deselect, scene movement profile and observer anchor restored
            replayAt = -1f;
            volleyLeft = 0;
            if (registry != null && registry.HitHandler == handler)
                registry.HitHandler = replaced != null && health != null && health.isActiveAndEnabled ? replaced : null;
            if (subscribed)
            {
                if (health != null) { health.HitResolved -= OnHitResolved; health.Damaged -= OnDamaged; }
                if (restart != null) restart.Restarted -= OnRestarted;
                if (registry != null) { registry.HazardLaunched -= OnLaunched; registry.HazardBlocked -= OnBlocked; }
                subscribed = false;
            }
            if (baseline.valid)
            {
                if (health != null) { health.Invulnerable = baseline.invulnerable; health.DamageResolver = baseline.resolver; }
                if (restart != null) restart.GameplayKeyEnabled = baseline.restartKey;
                if (gameplayRig != null) { gameplayRig.SetThirdPerson(false, true); gameplayRig.enabled = false; }   // scene's own first-person camera again
                if (gameplayCamera != null) gameplayCamera.enabled = baseline.gameplayCameraEnabled;
                if (observer != null) observer.Camera.enabled = baseline.observerEnabled;
                if (registry != null) registry.viewer = baseline.viewer;
                if (input != null && panelMode) input.SetMode(baseline.inputMode);
                if (health != null) health.SetInvulnerabilitySeconds(baseline.iFrameSeconds);
                if (characterRig != null)
                {
                    characterRig.inspectionHotkey = baseline.rigHotkey;
                    if (baseline.rigRectValid && characterRig.InspectionCamera != null) { characterRig.InspectionCamera.rect = baseline.rigRect; characterRig.SetView(baseline.rigView); }
                }
                baseline.valid = false;
            }
            panelMode = false;
            RouteLook(false);
            foreach (var v in vfxPool) if (v != null) v.SetActive(false);
            Trace("lab disabled; hit handler, Health overrides, R key, cameras and input mode restored");
        }

        void OnDestroy()
        {
            foreach (var v in vfxPool) if (v != null) Destroy(v);
            if (Profile != null) Destroy(Profile);
            if (Families != null) Destroy(Families);
            DestroySkin();
        }

        // ======================= hit handler ownership =======================

        bool IsHealthTryHit(Func<Hazard, bool> d) => d != null && health != null && ReferenceEquals(d.Target, health) && d.Method.Name == nameof(PlayerHealth.TryHit);

        void EnsureHandler()
        {
            if (registry == null || health == null) return;
            var cur = registry.HitHandler;
            if (cur == handler) return;
            if (cur == null || IsHealthTryHit(cur))
            {
                replaced = cur;
                registry.HitHandler = handler;
                HandlerInstalls++;
                if (HandlerConflict != null) Trace("hit handler conflict cleared");
                HandlerConflict = null;
                Trace($"hit handler installed (#{HandlerInstalls}; replaced {(cur == null ? "nothing" : "PlayerHealth.TryHit")})");
            }
            else if (HandlerConflict == null)
            {
                HandlerConflict = $"{cur.Method.DeclaringType?.Name}.{cur.Method.Name}";
                Debug.LogWarning($"[HazardLab] HazardRegistry.HitHandler is owned by {HandlerConflict}; the lab will not replace it. Hits will not ragdoll.");
                Trace($"hit handler owned by {HandlerConflict}: left alone");
            }
        }

        void OnHitResolved(HitResult r, HitSource source) { if (source == HitSource.Hazard) lastResolved = r; }
        void OnDamaged(int amount, string cause) { HealthDeductions++; CycleDeductions++; CycleDamageHp += amount; }
        /// <summary>Health removed since the last Reset (HP).</summary>
        public int CycleDamageHp { get; private set; }

        /// <summary>Shots launched by anything other than the lab still get a serial (pooled instances get a new one per launch).</summary>
        void OnLaunched(Hazard h)
        {
            if (firing) return; // Fire() records its own shot with the real speed
            shots[h] = new Shot { serial = ++shotSerial, speed = h.definition != null ? h.definition.speed : 0f, start = h.transform.position, dir = h.Flight.Direction, time = Time.time };
        }
        bool firing;

        /// <summary>The registry's hit handler while the lab owns it. Runs inside the physics trigger callback.</summary>
        bool OnContact(Hazard h)
        {
            Contacts++;
            if (health == null || !health.isActiveAndEnabled) return false;
            var info = Capture(h);
            var st = reaction != null ? reaction.Current : HazardLabReactionController.State.Controlled;
            ledgerBySerial.TryGetValue(info.serial, out var rec);
            if (touchedSerials.Add(info.serial)) { PhysicalContacts++; CyclePhysicalContacts++; }
            if (rec != null)
            {
                rec.contacts++;
                if (rec.firstContactTime < 0f) { rec.firstContactTime = Time.time; rec.stateAtContact = st; }
            }
            // TNC-HAZLAB-02-R1: Recovering is no longer protected. A hit during the get-up goes to Health like a hit in control
            // (Immune still rejects it there) and, if accepted, interrupts the get-up. Ragdolled and Dead keep their policy.
            bool blocked = st == HazardLabReactionController.State.Dead ||
                           (st == HazardLabReactionController.State.Ragdolled && Profile.preset != HazardLabProfile.HitPreset.Unprotected
                                                                               && Profile.preset != HazardLabProfile.HitPreset.DistinctHits);
            // TNC-F06-006: while down, a DISTINCT projectile may damage even inside the post-hit window; one projectile damages once.
            // Not while Controlled: a second hit before the knockdown handoff stays under the production same-step / window rules.
            bool distinct = Profile.preset == HazardLabProfile.HitPreset.DistinctHits &&
                            (st == HazardLabReactionController.State.Ragdolled || st == HazardLabReactionController.State.Recovering);
            int damageKey = info.serial != 0 ? info.serial : -h.GetInstanceID();
            if (!blocked && damagedSerials.Contains(damageKey))
            {
                DuplicateContactsIgnored++;
                Trace($"contact #{info.serial}: this projectile already damaged the body; second touch ignored (one damage per projectile)");
                return true;   // already accepted earlier, so it was already consumed; never a second damage
            }
            if (blocked)
            {
                Blocked++; CycleBlocked++;
                bool remove = Profile.blockedShots == HazardLabProfile.BlockedShotPolicy.Remove;
                if (remove) BlockedRemoved++;
                if (blockedLogged.Add(info.serial))
                    Trace($"contact #{info.serial} BLOCKED by the lab ({st}, preset {Profile.preset}): Health not called; shot {(remove ? "removed" : "flies on")}");
                if (rec != null && !rec.healthAccepted) rec.result = $"blocked by the lab ({StateName(st)}, {Profile.preset}): no Health call";
                return remove;
            }
            lastResolved = null;
            bool accepted = distinct ? health.TryHitDistinct(h) : health.TryHit(h);
            if (accepted)
            {
                damagedSerials.Add(damageKey);
                if (distinct) { DistinctWindowHits++; CycleDistinctHits++; }
                if (h.definition != null) Profile.ImpulseFamily = h.definition.kind;   // the reaction pushes with THIS hit's family
            }
            info.resolved = lastResolved.HasValue;
            if (lastResolved.HasValue)
            {
                info.outcome = lastResolved.Value.outcome;
                info.damage = lastResolved.Value.damageApplied;
            }
            info.healthAfter = health.Current;
            info.lethal = health.IsDefeated;
            LastContact = info;
            if (accepted)
            {
                Accepted++; CycleAccepted++;
                Trace($"contact #{info.serial} ACCEPTED: {info.outcome} -{info.damage} → {info.healthAfter} HP{(info.lethal ? " (LETHAL)" : "")}; " +
                      $"contact ({info.contactPoint.x:F2},{info.contactPoint.y:F2},{info.contactPoint.z:F2}) dir ({info.direction.x:F2},{info.direction.y:F2},{info.direction.z:F2}) {info.speed:F1} m/s");
                if (reaction != null) reaction.RequestRagdoll(info);
                if (rec != null)
                {
                    rec.healthAccepted = true;
                    rec.damage = info.damage;
                    rec.acceptedAt = Time.timeAsDouble;
                    rec.distinctRule = distinct;
                    rec.impulse = reaction != null && reaction.Ready;
                    rec.result = $"Health accepted −{info.damage} HP → " + (st == HazardLabReactionController.State.Controlled ? "knockdown"
                        : st == HazardLabReactionController.State.Recovering ? "get-up interrupted, back to ragdoll" : "re-hit push on the ragdoll") +
                        (info.lethal ? " (LETHAL)" : "") +
                        (iframeSerials.Contains(info.serial) ? " (its first touch fell inside the i-frames; it flew on and hit again)" : "");
                }
            }
            else
            {
                Rejected++; CycleRejected++;
                bool iframes = info.resolved && info.outcome == HitOutcome.IgnoredInvulnerable;
                if (iframes && iframeSerials.Add(info.serial)) { IFrameRejected++; CycleIFrameRejected++; }
                if (iframes && rec != null && rec.firstWindowRejectAt < 0) { rec.firstWindowRejectAt = Time.timeAsDouble; rec.windowLeftAtReject = health.ImmuneRemaining; }
                if (blockedLogged.Add(info.serial))
                    Trace($"contact #{info.serial} rejected by Health ({(info.resolved ? info.outcome.ToString() : health.Invulnerable ? "QA immunity" : "gated")}): shot flies on (production rule)");
                if (rec != null && !rec.healthAccepted)
                    rec.result = iframes ? $"Health rejected: i-frames ({health.ImmuneRemaining:F2}s left), no damage, flies on"
                        : $"Health rejected ({(info.resolved ? info.outcome.ToString() : health.Invulnerable ? "QA immunity" : "gated")}), flies on";
                // TNC-HAZLAB-UX-01 lab-only comparison (off by default): physical re-impact without Health damage.
                if (iframes && Profile.pushOnIFrameRejected && reaction != null && reaction.RequestPhysicalReimpact(info))
                {
                    PushOnlyImpacts++; CyclePushOnly++;
                    if (rec != null) { rec.impulse = true; rec.result = "Health rejected: i-frames, no damage · LAB PUSH applied (push-only option)"; }
                    Trace($"contact #{info.serial}: i-frame rejection, LAB-ONLY push applied ({Profile.EffectiveImpulse:F0} N·s, no damage, Health unchanged); shot removed");
                    return true; // one projectile, one push: it cannot hit again later
                }
            }
            return accepted;
        }

        readonly HashSet<Hazard> recoveringContacts = new HashSet<Hazard>();
        static readonly Collider[] RecoverOverlaps = new Collider[32];
        readonly Vector3[] segA = new Vector3[24], segB = new Vector3[24];
        readonly float[] segR = new float[24];
        /// <summary>Projectile contacts found on the drawn body during recovery (QA hook).</summary>
        public int RecoveryContacts { get; private set; }

        /// <summary>
        /// During any recovery phase the ragdoll colliders and the standing capsule are off (the capsule returns with control: QA
        /// D-QA-01), so hazards cannot detect the actor themselves. The lab stands in for that contact (D-QA-03), and since
        /// TNC-HAZLAB-02-R1 it tests the body AS DRAWN (capsules between key bones, <see cref="HazardLabReactionController.VisibleBodyCapsules"/>),
        /// not the standing capsule at the end spot. Each live shot goes through the normal handler ONCE per recovery: Health resolves
        /// it once; an accepted hit is finished here and interrupts the recovery (the reaction does that in its FixedUpdate, which runs
        /// right after this one, before physics).
        /// </summary>
        void FixedUpdate()
        {
            if (reaction == null || reaction.Current != HazardLabReactionController.State.Recovering) { recoveringContacts.Clear(); return; }
            if (registry == null) return;
            int segs = reaction.VisibleBodyCapsules(segA, segB, segR);
            for (int s = 0; s < segs; s++)
            {
                int n = Physics.OverlapCapsuleNonAlloc(segA[s], segB[s], segR[s], RecoverOverlaps, ~0, QueryTriggerInteraction.Collide);
                for (int i = 0; i < n; i++)
                {
                    var h = RecoverOverlaps[i] != null ? RecoverOverlaps[i].GetComponentInParent<Hazard>() : null;
                    if (h == null || !h.IsActive || !recoveringContacts.Add(h)) continue;
                    RecoveryContacts++;
                    if (OnContact(h)) h.Finish();
                }
            }
        }

        /// <summary>Copies everything the reaction needs now: the shot may be finished and pooled right after this call.</summary>
        HazardLabImpact Capture(Hazard h)
        {
            shots.TryGetValue(h, out var shot);
            var pos = h.transform.position;
            var dir = h.Flight != null ? h.Flight.Direction : shot.dir;
            var info = new HazardLabImpact
            {
                serial = shot.serial,
                hazardInstanceId = h.GetInstanceID(),
                definition = h.definition,
                source = $"{(h.definition != null ? h.definition.displayName : h.name)} #{shot.serial}",
                hazardPosition = pos,
                direction = dir,
                speed = shot.speed > 0f ? shot.speed : (h.definition != null ? h.definition.speed : 0f),
                actorVelocity = motor != null ? motor.Velocity : Vector3.zero,
                contactPoint = ContactOnCapsule(pos),
                time = Time.time,
                frame = Time.frameCount,
            };
            return info;
        }

        Vector3 ContactOnCapsule(Vector3 p)
        {
            var cc = motor != null ? motor.GetComponent<CharacterController>() : null;
            if (cc == null) return p;
            var t = cc.transform;
            var c = t.TransformPoint(cc.center);
            float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
            var a = c - t.up * half; var b = c + t.up * half;
            var ab = b - a;
            float u = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            var axis = a + ab * u;
            var off = p - axis;
            return off.sqrMagnitude < 1e-8f ? axis : axis + off.normalized * cc.radius;
        }

        // ======================= presets =======================

        void ApplyPreset()
        {
            if (health == null || !baseline.valid) return;
            health.Invulnerable = baseline.invulnerable || Profile.preset == HazardLabProfile.HitPreset.Immune;
            health.DamageResolver = Profile.preset == HazardLabProfile.HitPreset.Lethal ? lethalResolver
                : Profile.FamilyActive ? familyResolver : baseline.resolver;
            // TNC-F06-007: the lab's own window on the lab's own PlayerHealth (restored on disable). Applies from the next hit.
            health.SetInvulnerabilitySeconds(Profile.iFrameSeconds);
            SelectionOnPreset();   // TNC-LEP-003: Immune also covers the selected experiment's course impacts (lab only)
        }

        // ======================= TNC-F06-007: lab i-frame window =======================

        /// <summary>The post-hit window Health is using now (s): the lab value while the lab runs.</summary>
        public float IFrameWindow => health != null ? health.invulnerabilitySeconds : Profile != null ? Profile.iFrameSeconds : 0.5f;

        /// <summary>Lab-only window (0–1 s). Applies from the next hit; a window already running keeps its end. Not saved unless 'Save to profile'.</summary>
        public void SetIFrameWindow(float seconds)
        {
            Profile.iFrameSeconds = Mathf.Clamp(seconds, 0f, 1f);
            ApplyPreset();
            Trace($"lab i-frame window {Profile.iFrameSeconds:0.00} s (production 0.5 s unchanged; applies from the next hit)");
        }

        /// <summary>
        /// TNC-F06-007A (D-QA-F07-01): rounding allowance used when a re-hit lands on (or within float rounding of) the window's end.
        /// Health compares <c>now &lt; hitTime + window</c> on a clock that moves in whole physics steps, so a gap that equals the window
        /// on paper can fall either side of it. Far smaller than one physics step.
        /// </summary>
        public const double BoundaryTolerance = 1e-6;

        /// <summary>
        /// TNC-F06-007A: the fewest whole physics steps after an accepted hit at which Health ALWAYS accepts an ordinary re-hit under
        /// <paramref name="window"/> (s), for a fixed step <paramref name="step"/> (s). Pure arithmetic that mirrors HealthModel's
        /// unchanged rule (a hit is rejected while now &lt; hitTime + window) with the float values Unity stores, treating a gap
        /// within <see cref="BoundaryTolerance"/> of the window's end as "may be rejected". 0.10 s at 0.02 s → 6 steps (0.12 s): five
        /// float steps are 0.0999999978 s, just short of the float window 0.1000000015 s. 0.50 s → 26 steps (0.52 s); 0.15 s → 8 (0.16 s).
        /// Returns 0 when there is no window.
        /// </summary>
        public static int FirstSafeRehitSteps(float window, float step)
        {
            if (window <= 0f || step <= 0f) return 0;
            double w = window, dt = step;
            int n = System.Math.Max(1, (int)System.Math.Floor(w / dt) - 1);
            while (n * dt <= w + BoundaryTolerance) n++;
            return n;
        }

        /// <summary>TNC-F06-007A: <see cref="FirstSafeRehitSteps"/> as seconds (the gap the spacing note recommends).</summary>
        public static float FirstSafeRehitGap(float window, float step) => FirstSafeRehitSteps(window, step) * step;

        /// <summary>
        /// The Repeat-hit spacing note for the current preset, or null when none is needed. Ordinary hits arriving closer than the
        /// window are rejected; the Distinct hits rule skips the window for distinct shots at a downed body, so it gets no warning.
        /// TNC-F06-007A (D-QA-F07-01): Unprotected also warns from the window up to the first gap Health always accepts (0.10 s
        /// window: 0.10–0.11 s), because a re-hit landing right on the window's end can still be rejected (physics-step rounding).
        /// Health's own rule is unchanged.
        /// </summary>
        public string SpacingNote(out bool isWarning)
        {
            isWarning = false;
            float w = IFrameWindow, s = Profile.volleySpacing;
            switch (Profile.preset)
            {
                case HazardLabProfile.HitPreset.Unprotected:
                {
                    float dt = Time.fixedDeltaTime;
                    float safe = FirstSafeRehitGap(w, dt);
                    if (s >= safe - 1e-4f) return null;
                    isWarning = true;
                    if (s < w - 1e-4f)
                        return $"Spacing {s:0.00} s is under the {w:0.00} s i-frame window: shots arriving inside it are rejected (no damage). Use {safe:0.00} s or more for repeat hits that always count.";
                    string where = Mathf.Abs(s - w) <= 1e-4f ? "equals" : "is only just above";
                    return $"Spacing {s:0.00} s {where} the {w:0.00} s i-frame window, so repeat hits may still be rejected (no damage). " +
                           $"Physics checks hits only every {dt:0.00} s, and a hit landing right at the window's end can still count as inside it. " +
                           $"Use {safe:0.00} s or more for repeat hits that always count.";
                }
                case HazardLabProfile.HitPreset.DistinctHits:
                    return s < w - 1e-4f ? $"Distinct hits: follow-ups at the downed body skip the {w:0.00} s window (each shot damages once)." : null;
                default:
                    return null;   // Protected blocks, Immune rejects and Lethal ends the volley regardless of spacing (see the preset line)
            }
        }

        // ======================= TNC-F06-006: cannon families =======================

        /// <summary>Runtime copy of the per-family tuning (null when the lab has no families asset).</summary>
        public HazardLabCannonFamilies Families { get; private set; }
        public HazardKind SelectedFamily { get; private set; }
        /// <summary>Accepted hits that used the distinct-projectile rule (body down) since start / since Reset.</summary>
        public int DistinctWindowHits { get; private set; }
        public int CycleDistinctHits { get; private set; }
        /// <summary>Second touches of a projectile that had already damaged the body (ignored).</summary>
        public int DuplicateContactsIgnored { get; private set; }
        readonly HashSet<int> damagedSerials = new HashSet<int>();
        Func<HazardDefinition, int> familyResolver;
        HazardDefinition originalHazard;

        int FamilyDamage(HazardDefinition def)
        {
            if (def == null || Families == null) return baseline.resolver != null ? baseline.resolver(def) : (def != null ? def.damage : 1);
            return Mathf.Max(1, Families.For(def.kind).damage);
        }

        /// <summary>Fire this family from now on (its real cannon definition, 3D muzzle launch) and use per-family damage and push.</summary>
        public void SelectFamily(HazardKind kind)
        {
            if (Families == null) { Trace("family select refused: no cannon families asset"); return; }
            var f = Families.For(kind);
            if (f.definition == null) { Trace($"family {kind}: no definition assigned"); return; }
            Families.enabled = true;
            SelectedFamily = kind;
            Profile.hazard = f.definition;
            Profile.ImpulseFamily = kind;
            ApplyPreset();
            Trace($"family {f.label}: {f.definition.displayName}, damage {f.damage} HP, push {f.impulse:F0} N·s, bias {f.upwardBias:F2}");
        }

        /// <summary>Back to the pre-F06 lab: the profile's own hazard and push; Health's own damage.</summary>
        public void DisableFamilies()
        {
            if (Families == null) return;
            Families.enabled = false;
            if (originalHazard != null) Profile.hazard = originalHazard;
            ApplyPreset();
            Trace("cannon families OFF: profile hazard, Light/Heavy or override push, definition damage");
        }

        /// <summary>Restore the saved asset values (profile + families). The lab state is not reset; use Reset for that.</summary>
        public void ResetTuningToOriginal()
        {
            if (profile != null) { JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(profile), Profile); Profile.name = profile.name + " (runtime copy)"; }
            if (Families != null && cannonFamilies != null) JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(cannonFamilies), Families);
            originalHazard = Profile.hazard;
            if (Families != null && Families.enabled) SelectFamily(SelectedFamily); else ApplyPreset();
            Trace("tuning reset to the saved original (profile + cannon families)");
        }

        public void SetPreset(HazardLabProfile.HitPreset p)
        {
            Profile.preset = p;
            ApplyPreset();
            Trace($"preset {p}: {PresetText}");
        }

        /// <summary>TNC-HAZLAB-02: Light / Heavy impact (push size and leg resistance). Applies from the next hit.</summary>
        public void SetImpact(HazardLabProfile.ImpactStrength s)
        {
            Profile.impact = s;
            var a = Profile.Active;
            Trace($"impact {s}: push {a.contactImpulse:F0}+{a.bodyImpulse:F0} N·s, hip {a.hipSpring:F0} / knee {a.kneeSpring:F0} N·m/rad");
        }

        public void ToggleImpact() => SetImpact(Profile.impact == HazardLabProfile.ImpactStrength.Light ? HazardLabProfile.ImpactStrength.Heavy : HazardLabProfile.ImpactStrength.Light);

        public void SetBlockedShots(HazardLabProfile.BlockedShotPolicy p)
        {
            Profile.blockedShots = p;
            Trace($"blocked shots: {p}");
        }

        public string PresetText
        {
            get
            {
                string fate = Profile.blockedShots == HazardLabProfile.BlockedShotPolicy.Remove
                    ? "blocked shots are removed (they can never hit later)"
                    : "blocked shots fly on (one still touching the actor can hit once protection ends)";
                const string getUp = "a hit during the get-up reaches Health once and knocks the body straight back into ragdoll (Dead if lethal)";
                switch (Profile.preset)
                {
                    case HazardLabProfile.HitPreset.Unprotected:
                        return $"hits while ragdolled reach Health ({IFrameWindow:0.00} s lab i-frames apply; rejected shots fly on and can hit after them) and push the ragdoll again; " + getUp + "; dead: " + fate;
                    case HazardLabProfile.HitPreset.Immune:
                        return "Health QA immunity ON: every hit rejected (also during the get-up), no damage, no ragdoll, the shot flies on (production rule)";
                    case HazardLabProfile.HitPreset.Lethal:
                        return "the next accepted hit (also during the get-up) takes all Health: ragdoll, then Dead until Reset; while ragdolled or dead " + fate;
                    case HazardLabProfile.HitPreset.DistinctHits:
                        return $"while knocked down or getting up, every DISTINCT projectile reaches Health once and damages it, even inside the {IFrameWindow:0.00} s window (one projectile never damages twice); upright hits follow the normal rules; dead: " + fate;
                    default:
                        return "hits while ragdolled or dead never reach Health; " + getUp + "; " + fate;
                }
            }
        }

        // ======================= fire / replay / reset =======================

        /// <summary>Fires the profile's hazard at the actor from its current bearing, distance and height.</summary>
        public Hazard Fire()
        {
            if (!LabFireEnabled) { Trace("fire refused: an experiment selection is active (lab Fire is for Existing Lab Tests)"); return null; }   // TNC-LEP-003 D-LAB-04
            replayVolley = false;
            return FireShot(false, 0);
        }

        /// <summary>One real projectile. <paramref name="atDownedBody"/>: aim at the knocked-down body (volley follow-ups).</summary>
        Hazard FireShot(bool atDownedBody, int volleyIndex)
        {
            var def = Profile.hazard;
            if (def == null || registry == null || motor == null) { Trace("fire refused: no hazard definition / registry / motor"); return null; }
            if (reaction != null) reaction.StopPreview("fire");
            float speed = Profile.projectileSpeed > 0f ? Profile.projectileSpeed : def.speed;
            Vector3 start, dir, target;
            if (atDownedBody) FollowUpPose(speed, out start, out dir, out target);
            else LaunchPose(out start, out dir, out target);
            // TNC-F06-006: with cannon families on, launch like a cannon (full 3D for Half-Moon / Cone) at the body point.
            var flight = Profile.FamilyActive ? def.LaunchFromMuzzle(start, dir, target, new SpawnOverrides(speed, 0f, 0f))
                                              : def.Launch(start, dir, target, new SpawnOverrides(speed, 0f, 0f));
            firing = true;
            // TNC-F06-006: like a cannon (HazardSpawner aimHeight), steering aims at the body point, not the actor's feet; otherwise a
            // homing Cone dives into the floor and the geometry check stops it before it can reach the body.
            var h = Profile.FamilyActive ? registry.Launch(def, flight, motor.transform, 1000f, target - motor.transform.position)
                                         : registry.Launch(def, flight, motor.transform, 1000f);
            firing = false;
            shots[h] = new Shot { serial = ++shotSerial, speed = speed, start = start, dir = dir, time = Time.time };
            var rec = new ShotRecord { serial = shotSerial, volleyIndex = volleyIndex, launchTime = Time.time };
            Ledger.Add(rec);
            ledgerBySerial[shotSerial] = rec;
            if (Ledger.Count > 50) { ledgerBySerial.Remove(Ledger[0].serial); Ledger.RemoveAt(0); }
            Fired++; CycleFired++;
            if (observer != null) observer.LookAcross(dir);
            Trace($"FIRE #{shotSerial}{(volleyIndex > 0 ? $" (volley {volleyIndex}/{volleyTotal}{(atDownedBody ? ", aimed at the downed body" : "")})" : "")}: " +
                  $"{def.displayName} {speed:F1} m/s from ({start.x:F2},{start.y:F2},{start.z:F2}) dir ({dir.x:F2},{dir.y:F2},{dir.z:F2}), " +
                  $"bearing {Profile.fireBearing:F0}°, preset {Profile.preset}, state {reaction?.Current}");
            return h;
        }

        // ======================= TNC-HAZLAB-UX-01: repeat-hit volley =======================

        int volleyLeft, volleyIndex, volleyTotal;
        float volleyNextAt, volleyWaitUntil;
        bool volleyAwaitKnockdown, replayVolley;
        /// <summary>True while follow-up shots of a volley are still to launch.</summary>
        public bool VolleyActive => volleyLeft > 0;
        public int VolleyShotsLeft => volleyLeft;
        public int VolleysStarted { get; private set; }

        /// <summary>
        /// Fire xN (hotkey =): N distinct real projectiles. Shot 1 fires now at the profile's launch pose; when the body is standing,
        /// the follow-ups wait for the knockdown (+ first delay) and then launch every 'spacing' seconds, each aimed at the downed
        /// body. If shot 1 causes no knockdown (Immune, a miss) the follow-ups fire anyway once it should have arrived. Each shot is
        /// an ordinary production hazard: Health resolves it under the current preset and its own i-frame window (in the lab: IFrameWindow, TNC-F06-007).
        /// </summary>
        public Hazard FireVolley()
        {
            if (!LabFireEnabled) { Trace("volley refused: an experiment selection is active (lab Fire is for Existing Lab Tests)"); return null; }   // TNC-LEP-003 D-LAB-04
            CancelVolley(null);
            var st = reaction != null ? reaction.Current : HazardLabReactionController.State.Controlled;
            if (st == HazardLabReactionController.State.Dead) { Trace("volley refused: the body is Dead (R resets)"); return null; }
            int n = Mathf.Clamp(Profile.volleyShots, 1, 5);
            replayVolley = true;
            VolleysStarted++;
            volleyTotal = n;
            volleyIndex = 0;
            bool down = st != HazardLabReactionController.State.Controlled;
            Trace($"VOLLEY x{n} started ({(down ? "body already down: every shot aims at it" : "shot 1 now, follow-ups after the knockdown")}): " +
                  $"spacing {Profile.volleySpacing:F2}s, first follow-up {Profile.volleyFirstDelay:F2}s after the knockdown, lead {(Profile.volleyLead ? "on" : "off")}, " +
                  $"preset {Profile.preset}, impulse {Profile.EffectiveImpulse:F0} N·s, hold {Profile.minRagdollSeconds:F2}s (restart {(Profile.rehitRestartsHold ? "on" : "off")}), " +
                  $"i-frame push {(Profile.pushOnIFrameRejected ? "ON (lab only)" : "off")}");
            var first = FireShot(down, ++volleyIndex);
            volleyLeft = n - 1;
            volleyAwaitKnockdown = volleyLeft > 0 && !down;
            float speed = Profile.projectileSpeed > 0f ? Profile.projectileSpeed : (Profile.hazard != null ? Profile.hazard.speed : 4f);
            volleyWaitUntil = Time.time + Profile.fireDistance / Mathf.Max(0.5f, speed) + 0.6f;
            volleyNextAt = Time.time + Profile.volleySpacing;
            return first;
        }

        public void CancelVolley(string why)
        {
            if (volleyLeft > 0 && why != null) Trace($"volley cancelled ({why}): {volleyLeft} follow-up shot(s) not fired");
            volleyLeft = 0;
            volleyAwaitKnockdown = false;
        }

        void PumpVolley()
        {
            if (volleyLeft <= 0) return;
            var st = reaction != null ? reaction.Current : HazardLabReactionController.State.Controlled;
            if (st == HazardLabReactionController.State.Dead) { CancelVolley("the body is Dead"); return; }
            if (volleyAwaitKnockdown)
            {
                if (st != HazardLabReactionController.State.Controlled)
                {
                    volleyAwaitKnockdown = false;
                    volleyNextAt = Time.time + Profile.volleyFirstDelay;
                    Trace($"volley: knockdown seen ({st}); follow-ups start in {Profile.volleyFirstDelay:F2}s");
                }
                else if (Time.time >= volleyWaitUntil)
                {
                    volleyAwaitKnockdown = false;
                    volleyNextAt = Time.time;
                    Trace("volley: no knockdown from shot 1 (still Controlled): follow-ups fire at the standing body");
                }
                else return;
            }
            if (Time.time < volleyNextAt) return;
            // Aim with the body's real motion: a push that is queued, or applied less than two physics steps ago, has not reached
            // the hips' velocity yet, so the launch waits for it (at most a few frames).
            if (reaction != null && (reaction.HasPendingImpact || Time.time - reaction.LastImpulseTime < 2.5f * Time.fixedDeltaTime)) return;
            FireShot(st != HazardLabReactionController.State.Controlled, ++volleyIndex);
            volleyLeft--;
            volleyNextAt = Time.time + Profile.volleySpacing;
        }

        static readonly RaycastHit[] GroundHits = new RaycastHit[16];

        /// <summary>
        /// Volley follow-up aim. The shot starts 'follow-up distance' from the body's CURRENT hips on the profile's bearing (so it
        /// never spawns among trailing limbs) and flies flat toward the hips' predicted position when it catches up ('lead': velocity
        /// × catch time with the closing speed, gravity for an airborne body, at most 2.5 m), never lower than a box clearing the
        /// ground below the body.
        /// </summary>
        public void FollowUpPose(float speed, out Vector3 start, out Vector3 dir, out Vector3 target)
        {
            var hips = reaction != null && reaction.Current != HazardLabReactionController.State.Controlled && reaction.Ragdoll != null ? reaction.Ragdoll.Hips : null;
            if (hips == null) { LaunchPose(out start, out dir, out target); return; }
            var from = Quaternion.Euler(0f, motor.Yaw + Profile.fireBearing, 0f) * Vector3.forward;
            var now = hips.transform.position;
            var body = now;
            if (Profile.volleyLead && reaction.Current == HazardLabReactionController.State.Ragdolled && !hips.body.isKinematic)
            {
                var v = hips.body.linearVelocity;
                var vh = new Vector3(v.x, 0f, v.z);
                float closing = Mathf.Max(1f, speed - Vector3.Dot(vh, -from)); // the shot chases a body moving away from it
                float t = Mathf.Min(1.5f, Profile.volleyDistance / closing);
                body += Vector3.ClampMagnitude(vh * t, 2.5f);
                body.y += v.y * t + 0.5f * Physics.gravity.y * t * t; // an airborne body falls during the flight (clamped to the floor below)
            }
            float ground = motor.transform.position.y;
            int n = Physics.RaycastNonAlloc(body + Vector3.up * 0.25f, Vector3.down, GroundHits, 3f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var c = GroundHits[i].collider;
                if (c == null || c.transform.IsChildOf(motor.transform) || GroundHits[i].distance >= best) continue;
                best = GroundHits[i].distance;
                ground = GroundHits[i].point.y;
            }
            float clear = registry != null && registry.geometryBlocksHazards && Profile.hazard != null
                ? Profile.hazard.size * 0.5f + Hazard.GeometrySkin + 0.03f : 0.3f;
            target = new Vector3(body.x, Mathf.Max(body.y, ground + clear), body.z);
            start = new Vector3(now.x, target.y, now.z) + from * Profile.volleyDistance;
            dir = target - start;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : -from;
        }

        /// <summary>
        /// One click: Unprotected preset, impulse override ON at 400 N·s, re-hits restart the knockdown hold, shots from Back. On the
        /// Open floor a Front shot pushes the body toward the floor edge 5.5 m behind it, and two or three 400 N·s pushes carry it off
        /// (measured): Back pushes it into 16.5 m of floor.
        /// </summary>
        public void ApplyRepeatHitSetup()
        {
            SetPreset(HazardLabProfile.HitPreset.Unprotected);
            SetImpulseOverride(true, 400f);
            SetRehitRestartsHold(true);
            SetBearing(180f);
            Trace("repeat-hit setup applied: Unprotected, 400 N·s override, hold restarts on re-hits, shots from Back (most floor room); Health i-frames unchanged");
        }

        // ---- floor room in the push direction (TNC-HAZLAB-UX-01) ----
        float nextRoomCheck;
        /// <summary>Metres of floor from the body along the push direction of the current shot origin (capped at 10).</summary>
        public float FloorRoomAhead { get; private set; } = 10f;

        void UpdateFloorRoom()
        {
            if (Time.unscaledTime < nextRoomCheck || motor == null) return;
            nextRoomCheck = Time.unscaledTime + 0.25f;
            var body = reaction != null && reaction.Current != HazardLabReactionController.State.Controlled && reaction.Ragdoll != null ? reaction.Ragdoll.Hips.transform.position : motor.transform.position;
            var push = -(Quaternion.Euler(0f, motor.Yaw + Profile.fireBearing, 0f) * Vector3.forward);
            float room = 10f;
            for (float d = 0.5f; d <= 10f; d += 0.5f)
            {
                var p = body + push * d;
                bool ground = false;
                int n = Physics.RaycastNonAlloc(new Vector3(p.x, body.y + 1f, p.z), Vector3.down, GroundHits, 4f, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n && !ground; i++) ground = GroundHits[i].collider != null && !GroundHits[i].collider.transform.IsChildOf(motor.transform);
                if (!ground) { room = d - 0.5f; break; }
            }
            FloorRoomAhead = room;
        }

        public void SetRehitRestartsHold(bool on)
        {
            Profile.rehitRestartsHold = on;
            Trace($"re-hit restarts the knockdown hold: {(on ? "ON" : "off (hold counts from the first knockdown)")}");
        }

        /// <summary>Lab-only comparison (off by default): i-frame-rejected shots still push the downed body, without damage.</summary>
        public void SetPushOnIFrameRejected(bool on)
        {
            Profile.pushOnIFrameRejected = on;
            Trace(on ? "LAB-ONLY i-frame comparison ON: shots Health rejects inside its i-frames still PUSH the knocked-down body (no damage; Health unchanged)"
                     : "i-frame comparison off: Health's i-frames decide (rejected shots fly on, no push)");
        }

        public void SetBearing(float degrees)
        {
            Profile.fireBearing = Mathf.Repeat(degrees + 180f, 360f) - 180f;
            Trace($"shot origin {Profile.fireBearing:F0}° (0 front, 90 right, 180 back, -90 left)");
        }

        static string StateName(HazardLabReactionController.State s) =>
            s == HazardLabReactionController.State.Ragdolled ? "knocked down" : s == HazardLabReactionController.State.Recovering ? "getting up" : s.ToString();

        /// <summary>Where the next shot starts: around the body (hips while down), at the profile's height above the feet.</summary>
        public void LaunchPose(out Vector3 start, out Vector3 dir, out Vector3 target)
        {
            var root = motor.transform.position;
            var body = reaction != null ? reaction.BodyPoint() : root + Vector3.up;
            target = new Vector3(body.x, root.y + LaunchHeight, body.z);
            var from = Quaternion.Euler(0f, motor.Yaw + Profile.fireBearing, 0f) * Vector3.forward;
            start = target + from * Profile.fireDistance;
            dir = -from;
        }

        /// <summary>
        /// Launch height actually used (m above the feet). With geometry blocking on, a shot whose box touches the floor ends at
        /// launch with no contact, so the profile height is raised to clear the floor by 3 cm (TNC-HAZLAB-01 defect D1).
        /// </summary>
        public float LaunchHeight
        {
            get
            {
                float h = Profile.fireHeight;
                if (registry != null && registry.geometryBlocksHazards && Profile.hazard != null)
                    h = Mathf.Max(h, Profile.hazard.size * 0.5f + Hazard.GeometrySkin + 0.03f);
                return h;
            }
        }

        void OnBlocked(Hazard h)
        {
            shots.TryGetValue(h, out var shot);
            Trace($"shot #{shot.serial} stopped by level geometry ({(h.BlockedBy != null ? h.BlockedBy.name : "?")}{(h.SmotheredAtLaunch ? ", at launch" : "")}): no contact, no damage");
        }

        /// <summary>Reset, then the same shot again (same bearing, distance, height and speed, relative to the station).</summary>
        public void Replay()
        {
            ResetLab("replay");
            replayAt = Time.time + 0.25f;
            replayGeneration = reaction != null ? reaction.Generation : 0;
        }

        /// <summary>
        /// Reset from any state: reaction released first (components restored, bodies kinematic, zero velocity), then the normal
        /// restart (teleport to the spawn, Health refilled, every hazard cleared, body snapped to standing), then the station.
        /// </summary>
        public void ResetLab(string why = "reset")
        {
            replayAt = -1f;
            CancelVolley(null);
            inOwnReset = true;
            try
            {
                if (reaction != null) reaction.ResetState(why);
                ClearVfx();
                if (restart != null && restart.player != null && restart.spawnPoint != null) restart.Restart();
                else if (registry != null) registry.ClearAll();
                if (anchorOverride != null)   // TNC-LEP-003: an experiment selection returns to its own anchor (stations untouched)
                    motor.Teleport(anchorOverride.position, anchorOverride.eulerAngles.y);
                else if (Station > 0 && stations != null && Station < stations.Length && stations[Station] != null)
                    motor.Teleport(stations[Station].position, stations[Station].eulerAngles.y);
                if (characterRig != null && characterRig.Driver != null && characterRig.Driver.isActiveAndEnabled) characterRig.Driver.SnapToStanding();
                ApplyPreset();
                if (observer != null) observer.Snap();
                HazardLabExternalHazards.ResetAll(why);   // PT-04b: e.g. the course box dispenser clears its boxes and restarts
                SelectionOnReset();                        // TNC-LEP-003: pending defeat auto-reset and its input lock cleared
            }
            finally { inOwnReset = false; }
            blockedLogged.Clear();
            Resets++;
            CycleFired = CycleAccepted = CycleRejected = CycleBlocked = CycleDeductions = 0;
            CyclePhysicalContacts = CycleIFrameRejected = CyclePushOnly = 0;
            CycleDamageHp = 0;
            cycleImpulseBase = reaction != null ? reaction.ImpulsesApplied : 0;
            Ledger.Clear(); ledgerBySerial.Clear(); touchedSerials.Clear(); iframeSerials.Clear();
            damagedSerials.Clear(); CycleDistinctHits = 0;
            Trace($"RESET ({why}) #{Resets}: state {reaction?.Current}, Health {health?.Current}/{health?.Max}, live hazards {registry?.ActiveHazards.Count}, station {StationName}");
        }

        void OnRestarted()
        {
            if (inOwnReset) return;
            // Someone else restarted the player (e.g. a menu): release the reaction after the fact.
            if (reaction != null) reaction.ResetState("external restart");
            HazardLabExternalHazards.ResetAll("external restart");
            Trace("external restart observed: reaction released");
        }

        public string StationName => stationNames != null && Station < stationNames.Length ? stationNames[Station] : $"#{Station}";

        public void SetStation(int i)
        {
            if (stations == null || stations.Length == 0) return;
            Station = (i % stations.Length + stations.Length) % stations.Length;
            ResetLab("station " + StationName);
        }

        // ======================= views =======================

        public void SetView(ViewMode v)
        {
            View = v;
            bool obs = v != ViewMode.FirstPerson && v != ViewMode.Gameplay && observer != null;
            // Gameplay = the V1 third-person rig on the gameplay camera (it alone writes the camera; the motor keeps mouse look, as in V1).
            // Every other view hands the camera back to the scene's own first-person comfort controller, exactly as before.
            if (gameplayRig != null)
            {
                if (v == ViewMode.Gameplay) { gameplayRig.enabled = true; gameplayRig.SetThirdPerson(true, true); }
                else { gameplayRig.SetThirdPerson(false, true); gameplayRig.enabled = false; }
            }
            if (observer != null)
            {
                observer.Camera.enabled = obs;
                if (obs) observer.mode = v == ViewMode.Orbit ? HazardLabObserverCamera.Mode.Orbit : v == ViewMode.Fixed ? HazardLabObserverCamera.Mode.Fixed : HazardLabObserverCamera.Mode.Follow;
            }
            if (gameplayCamera != null) gameplayCamera.enabled = obs ? false : baseline.gameplayCameraEnabled || !baseline.valid;
            if (registry != null) registry.viewer = obs ? observer.transform : baseline.viewer;
            RouteLook(isActiveAndEnabled);
        }

        /// <summary>F6 (and 4): the next MAIN (full-screen) camera view: Follow → Orbit → Fixed → First person → Follow.</summary>
        public void CycleView()
        {
            int i = System.Array.IndexOf(CycleOrder, View);
            SetView(CycleOrder[(i + 1) % CycleOrder.Length]);
            Trace($"main camera: {View} ({ViewHelp(View)})");
        }

        ThirdPersonCameraRig gameplayRig;

        /// <summary>
        /// Finds the MOVE-V1 third-person rig on the gameplay camera, or adds one wired exactly as MovementLabBuilder does (same
        /// defaults as TNC_SyntyPrototype_MovementV1: right shoulder 0.55 m, boom 3 m, probe 0.2 m, pull-in at once). Added at
        /// enable, before the character rig first looks for it, so the body presents correctly. Idle (disabled) outside the Gameplay view.
        /// </summary>
        void EnsureGameplayRig()
        {
            if (gameplayRig != null || gameplayCamera == null || motor == null || motor.cameraRig == null) return;
            gameplayRig = gameplayCamera.GetComponent<ThirdPersonCameraRig>();
            if (gameplayRig == null)
            {
                gameplayRig = gameplayCamera.gameObject.AddComponent<ThirdPersonCameraRig>();
                gameplayRig.motor = motor;
                gameplayRig.comfortRig = motor.cameraRig;
                gameplayRig.input = motor.input;
                gameplayRig.comfort = motor.comfort;
                gameplayRig.startInThirdPerson = false;   // the lab picks the view; Start() must not override it
                Trace("Gameplay view: added the MOVE-V1 ThirdPersonCameraRig to " + gameplayCamera.name);
            }
        }

        public static string ViewHelp(ViewMode v)
        {
            switch (v)
            {
                case ViewMode.Follow: return "side-on to the last shot, tracks the body; mouse / right stick orbit, the next shot re-aims it";
                case ViewMode.Orbit: return "your angle only; mouse / right stick orbit, wheel zooms";
                case ViewMode.Fixed: return "wide shot from the fixed anchor, always centred on the body; look input does nothing";
                case ViewMode.Gameplay: return "MovementV1 third-person camera: over the right shoulder, mouse / right stick turn the character, pulls in at walls";
                default: return "the player's own first-person camera; mouse / right stick turn the character";
            }
        }

        // TNC-F06-007: who receives mouse / right-stick look. First person: the player motor (unchanged production behaviour).
        // Camera views: the observer camera; the motor's two look actions are switched off so the character no longer turns.
        // InputRouter.SetMode re-enables the whole gameplay map, so Update re-asserts this every frame.
        bool lookSuppressed;

        /// <summary>True while the lab has taken mouse / right-stick look away from the player motor (a camera view is active).</summary>
        public bool MotorLookSuppressed => lookSuppressed;

        void RouteLook(bool labActive)
        {
            bool suppress = labActive && View != ViewMode.FirstPerson && View != ViewMode.Gameplay && observer != null && input != null;
            if (input != null && input.LookMouse != null && input.LookStick != null)
            {
                if (suppress)
                {
                    if (input.LookMouse.enabled) input.LookMouse.Disable();
                    if (input.LookStick.enabled) input.LookStick.Disable();
                }
                else if (lookSuppressed && input.CurrentMode == InputRouter.Mode.Gameplay)
                {
                    input.LookMouse.Enable();
                    input.LookStick.Enable();
                }
            }
            lookSuppressed = suppress;
            if (observer != null)
            {
                // The mouse orbits only while the cursor is captured for play; with the mouse free (Tab) only a right-drag outside the
                // panel orbits, so dragging a slider or scrolling the panel never moves the camera. The stick works in both.
                bool playing = input == null || input.CurrentMode == InputRouter.Mode.Gameplay;
                observer.lookInput = suppress || (observer.Camera.enabled && input == null);
                observer.MouseLookCaptured = playing;   // InputRouter locks the cursor in Gameplay mode
                observer.StickLookAllowed = playing || panelMode;
                observer.PanelScreenRect = showPanel && LayoutRects.TryGetValue("panel", out var pr) ? pr : Rect.zero;
                // Frame the body in the middle of the free area left of the panel, so the panel never covers it.
                observer.ScreenCenterX = observer.PanelScreenRect.width > 0f && Screen.width > 0 ? 0.5f * observer.PanelScreenRect.xMin / Screen.width : 0.5f;
            }
        }

        // ---- the character rig's inspection inset (its F6 view) ----
        /// <summary>Lower-left corner used by the rig's inset while the lab runs, so it never sits under the panel (right half).</summary>
        public static readonly Rect LabInsetViewport = new Rect(0.015f, 0.03f, 0.30f, 0.40f);

        public PlayerCharacterRig.InspectionView InsetView => characterRig != null ? characterRig.View : PlayerCharacterRig.InspectionView.Off;

        void TakeInset()
        {
            if (characterRig == null || characterRig.InspectionCamera == null || !baseline.valid) return;
            if (!baseline.rigRectValid) { baseline.rigRect = characterRig.InspectionCamera.rect; baseline.rigView = characterRig.View; baseline.rigRectValid = true; }
            characterRig.InspectionCamera.rect = LabInsetViewport;
            if (!insetChosen) characterRig.SetView(PlayerCharacterRig.InspectionView.Off);   // off during lab testing unless asked for
        }
        bool insetChosen;

        /// <summary>Shift+F6 / panel: optional rig inset (off → rear ¾ → side → front), drawn lower-left, clear of the panel.</summary>
        public void CycleInset()
        {
            if (characterRig == null) return;
            TakeInset();
            var values = (PlayerCharacterRig.InspectionView[])Enum.GetValues(typeof(PlayerCharacterRig.InspectionView));
            characterRig.SetView(values[((int)characterRig.View + 1) % values.Length]);
            insetChosen = characterRig.View != PlayerCharacterRig.InspectionView.Off;
            Trace($"inspection inset: {characterRig.View} (lower left; Shift+F6)");
        }

        // ======================= previews =======================

        public void NextClip()
        {
            if (reaction == null) return;
            var states = reaction.PreviewStates;
            if (states.Count == 0) { Trace("clip preview: no states available yet"); return; }
            clipIndex++;
            if (clipIndex >= states.Count) { clipIndex = -1; reaction.StopPreview("preview off"); return; }
            if (!reaction.StartPreview(states[clipIndex])) { clipIndex = -1; Trace("clip preview refused (actor not in control)"); }
        }

        public void PreviewVfx()
        {
            if (previewVfx == null || launchMarker == null) { Trace("VFX preview: no effect assigned"); return; }
            GameObject fx;
            if (vfxPool.Count < 4)
            {
                fx = Instantiate(previewVfx);
                fx.name = "HazardLab_PreviewVFX (particle only, no damage)";
                foreach (var c in fx.GetComponentsInChildren<Collider>(true)) Destroy(c);
                vfxPool.Add(fx);
            }
            else fx = vfxPool[vfxNext++ % vfxPool.Count];
            fx.SetActive(false);
            fx.transform.position = launchMarker.position;
            fx.SetActive(true);
            foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true)) { ps.Clear(true); ps.Play(true); }
            Trace("VFX preview at the launch marker (particle only, no damage)");
        }

        public void ClearVfx()
        {
            foreach (var v in vfxPool) if (v != null) v.SetActive(false);
        }

        // ======================= update / keys =======================

        void Update()
        {
            EnsureHandler();
            SelectionUpdate();   // TNC-LEP-003: Composition defeat auto-reset (B-5)
            if (reaction != null && replayAt > 0f && Time.time >= replayAt)
            {
                replayAt = -1f;
                if (reaction.Generation == replayGeneration) { if (replayVolley) FireVolley(); else Fire(); }
                else Trace("replay shot cancelled (state changed)");
            }
            PumpVolley();
            UpdateFloorRoom();
            if (launchMarker != null && motor != null && Profile.hazard != null)
            {
                LaunchPose(out var start, out _, out _);
                launchMarker.position = start;
            }
            RouteLook(true);
            var kb = Keyboard.current;
            if (kb == null) return;
            // TNC-HAZLAB-UX-01: while a number box on the panel has the keyboard, digits/Backspace/Tab are typing, not lab hotkeys.
            if (TypingInPanel) return;
            // TNC-F06-007: F6 = main camera view (the rig's F6 inset is disabled while the lab runs); Shift+F6 = optional inset.
            if (kb.f6Key.wasPressedThisFrame)
            {
                if (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) CycleInset(); else CycleView();
            }
            bool gameplay = input == null || input.CurrentMode == InputRouter.Mode.Gameplay;
            if ((gameplay && input != null && input.Restart != null && input.Restart.WasPressedThisFrame()) || kb.backspaceKey.wasPressedThisFrame) ResetLab("R");
            if (kb.digit1Key.wasPressedThisFrame) Fire();
            if (kb.digit2Key.wasPressedThisFrame) Replay();
            if (kb.digit3Key.wasPressedThisFrame) SetPreset((HazardLabProfile.HitPreset)(((int)Profile.preset + 1) % 5));   // includes DistinctHits (F06-006)
            if (kb.digit4Key.wasPressedThisFrame) CycleView();   // former View key, kept as an alias of F6
            if (kb.digit5Key.wasPressedThisFrame) NextClip();
            if (kb.digit6Key.wasPressedThisFrame) PreviewVfx();
            if (kb.digit7Key.wasPressedThisFrame) ClearVfx();
            if (kb.digit8Key.wasPressedThisFrame) SetStation(Station + 1);
            if (kb.digit9Key.wasPressedThisFrame) SetBlockedShots(Profile.blockedShots == HazardLabProfile.BlockedShotPolicy.Remove ? HazardLabProfile.BlockedShotPolicy.FlyOn : HazardLabProfile.BlockedShotPolicy.Remove);
            if (kb.digit0Key.wasPressedThisFrame) showPanel = !showPanel;
            if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) ToggleImpact();
            if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) FireVolley(); // TNC-HAZLAB-UX-01: Fire xN
            if (kb.tabKey.wasPressedThisFrame) TogglePanelMode();
        }

        /// <summary>Tab: frees the mouse for the panel (gameplay input paused) and back. The previous input mode is restored.</summary>
        void TogglePanelMode()
        {
            if (input == null) return;
            panelMode = !panelMode;
            input.SetMode(panelMode ? InputRouter.Mode.Menu : baseline.inputMode);
            RouteLook(true);   // SetMode re-enabled the motor's look actions: take them back at once in a camera view
        }

        void ReportProgressionWriters()
        {
            var writers = new List<string>();
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb is RunStateMachine || mb is MinigameContractHost) writers.Add(mb.GetType().Name);
            }
            Trace(writers.Count == 0
                ? "startup check: no RunStateMachine / MinigameContractHost in the scene → a lab death writes no economy or progression data"
                : $"startup check WARNING: progression writers present ({string.Join(", ", writers)})");
        }

        // ======================= trace =======================

        public void Trace(string line)
        {
            var s = $"t={Time.time:F3} f={Time.frameCount} {line}";
            TraceLines.Add(s);
            if (TraceLines.Count > 4000) TraceLines.RemoveRange(0, 1000);
            if (traceToConsole) Debug.Log("[HazardLab] " + s);
        }

        /// <summary>Writes the trace to a file outside the project (evidence). Returns the path.</summary>
        public string WriteTrace(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, TraceLines, Encoding.UTF8);
            return path;
        }

        // ======================= TNC-HAZLAB-02-R1: impact impulse =======================

        /// <summary>Turns the explicit impulse on (with its N·s total and upward bias) or off (the Light/Heavy preset's own push).</summary>
        public void SetImpulseOverride(bool on, float impulseNs = -1f, float upwardBias = -1f)
        {
            Profile.impulseOverride = on;
            if (impulseNs >= 0f) Profile.impactImpulse = impulseNs;
            if (upwardBias >= 0f) Profile.impactUpwardBias = upwardBias;
            Trace($"impulse override {(on ? "ON" : "off")}: next hit {Profile.EffectiveImpulse:F0} N·s, upward bias {Profile.EffectiveUpwardBias:F2} " +
                  $"(damage, projectile speed and leg limits unchanged)");
        }

        public void SetImpulseScalesWithSpeed(bool on)
        {
            Profile.impulseScalesWithSpeed = on;
            Trace($"impulse × projectile speed: {(on ? $"ON (speed / {Profile.referenceSpeed:F0} m/s, clamped 0.5–2)" : "off (impulse is exactly the number set)")}");
        }

        // ======================= TNC-HAZLAB-02: animated get-up controls =======================

        public void SetGetUpTarget(float seconds)
        {
            Profile.getUpTargetSeconds = Mathf.Max(0f, seconds);
            Trace(seconds > 0f ? $"get-up duration target {seconds:F2}s (recovery start → control)" : "get-up duration target off: manual speed");
        }

        /// <summary>Shot from straight ahead (bearing 0): the body usually falls on its back → face-up get-up.</summary>
        public Hazard FireFront() { Profile.fireBearing = 0f; return Fire(); }
        /// <summary>Shot from behind (bearing 180): the body usually falls on its stomach → face-down get-up.</summary>
        public Hazard FireBack() { Profile.fireBearing = 180f; return Fire(); }

        public void ToggleRecoveryMode()
        {
            Profile.recoveryMode = Profile.recoveryMode == HazardLabProfile.RecoveryMode.AnimatedWithFallback
                ? HazardLabProfile.RecoveryMode.PrototypeBlendOnly : HazardLabProfile.RecoveryMode.AnimatedWithFallback;
            Trace($"recovery mode: {Profile.recoveryMode}");
        }

        public void NextGetUpVariant(bool faceUp)
        {
            var list = faceUp ? Profile.faceUpClips : Profile.faceDownClips;
            int n = list != null ? list.Length : 0;
            if (n == 0) { Trace($"no {(faceUp ? "face-up" : "face-down")} clips assigned"); return; }
            if (faceUp) Profile.faceUpVariant = (Profile.faceUpVariant + 1) % n; else Profile.faceDownVariant = (Profile.faceDownVariant + 1) % n;
            var c = Profile.GetUpClip(faceUp);
            Trace($"{(faceUp ? "face-up" : "face-down")} get-up clip → {(c != null ? c.name : "none")}");
        }

#if UNITY_EDITOR
        /// <summary>Editor only: copies the runtime copy into the saved profile asset (only that asset is written).</summary>
        public void SaveToProfile()
        {
            var keepName = profile.name;
            UnityEditor.EditorUtility.CopySerialized(Profile, profile);
            profile.name = keepName;
            profile.hideFlags = HideFlags.None;
            UnityEditor.EditorUtility.SetDirty(profile);
            UnityEditor.AssetDatabase.SaveAssetIfDirty(profile);
            Trace("profile saved to " + UnityEditor.AssetDatabase.GetAssetPath(profile));
        }
#endif

    }
}
