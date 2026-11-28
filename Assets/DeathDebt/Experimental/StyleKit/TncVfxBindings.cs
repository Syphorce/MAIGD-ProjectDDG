using System;
using System.Collections.Generic;
using UnityEngine;
using DeathDebt.Experimental.CourseKit;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6 presentation-only VFX bindings. Listens to EXISTING gameplay events and plays pooled Shuriken effects.
    /// It never calls damage, health, collision or hazard-timing APIs and never changes an event payload.
    ///
    /// Event sources (all verified in code, see TNC_VFX_Event_Catalog.json):
    ///  - CourseActor.Impacted(impact, decision): raised for every impact; ignored decisions play nothing.
    ///    Accepted generic hits play VFX_HIT_*; the accepted F08 rainbow confetti (CourseImpactConfetti) stays the primary hit read.
    ///  - H09PistonCrusher.HitApplied(piece, piston, key, decision): raised AFTER the actor's Impacted for the same CourseHitKey.
    ///    An accepted H09 hit plays VFX_CRUSH once per key (key correlation, no time window); the generic hit for that key is skipped.
    ///  - H09PistonCrusher.PhaseChanged: Advance -> VFX_PISTON_DRIVE (mechanical drive), Dwell -> VFX_PISTON_STOP (environmental stop).
    ///    Neither implies a hit.
    ///  - PulseFloorPiece.CueRaised: Active -> VFX_FLOOR_ACTIVE motes over that group's tiles until the group leaves Active.
    ///  - PulseFloorPiece.HitDecided: accepted -> VFX_FLOOR_CONTACT once per key.
    ///  - ICourseRagdoll.Recovered -> VFX_RECOVER; knockdown is confirmed from actor.IsDown after an accepted ragdoll decision.
    ///  - PlayerHealth.Defeated -> VFX_KO.
    /// TNC-A6-R02 WP-03 additions (each from an existing event or readable state):
    ///  - Lep003LinearCannon.ShotLaunched(Hazard, shot) (Lep003LinearCannon.cs:130, raised :394-395) -> VFX_CANNON_MUZZLE at the firing
    ///    muzzle (the muzzle nearest the fresh projectile), in the muzzle's frame.
    ///  - Lep003LinearCannon.CueRaised phase "Warn" (Lep003LinearCannon.cs:128, raised :360) -> VFX_CANNON_WARN at the muzzle that fires
    ///    next (private nextMuzzle, read-only: :112, :372-373).
    ///  - CourseCrumblewalk.CueRaised(tile, state, seconds) (CourseCrumblewalk.cs:189, raised :663 after the collider sync) ->
    ///    Cracking: VFX_CRUMBLE_CRACK, Absent: VFX_CRUMBLE_DROP, Restoring: VFX_CRUMBLE_RESTORE, at GetTileTop(i) (:234).
    ///  - CourseSweeperWarning.Level (CourseSweeperWarning.cs:50; no events exist) polled each Update: None -> Approaching plays
    ///    VFX_SWEEP_WARN at the tip of the arm that reaches the player next (skipped when reduced).
    ///  - VFX_FALL: NOT bound. CourseRun.NotifyFall (CourseRun.cs:397-420) and CourseFallZone.Handle (CourseFallZone.cs:35-50) raise no
    ///    event; the player is teleported to the checkpoint synchronously (CourseRun.cs:419 -> :467-472), so the fall position is gone
    ///    by the time a FallCount poll (CourseRun.cs:92) could notice it. See <see cref="FallStatus"/>.
    /// Subscriptions are added in OnEnable and removed in OnDisable (symmetrical); OnDisable clears all particles and flash lights.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TncVfxBindings : MonoBehaviour
    {
        [Tooltip("Player actor. Found automatically when empty.")]
        public CourseActor actor;
        [Tooltip("Opaque URP Particles/Unlit material (CK_Confetti_Unlit is reused). Created at runtime when empty.")]
        public Material material;
        [Header("Round 3: particle looks (preset.look)")]
        [Tooltip("Shell kit holding TNC_VFX_Dust / TNC_VFX_Debris / TNC_VFX_Spark (used when the fields below are empty).")]
        public TncShellKit kit;
        [Tooltip("Dust look: URP Particles/Unlit, alpha blended, soft round puff texture. Empty = kit.vfxDust, else the confetti material.")]
        public Material dustMaterial;
        [Tooltip("Debris look: URP Particles/Unlit, alpha clip, shard texture. Empty = kit.vfxDebris, else the confetti material.")]
        public Material debrisMaterial;
        [Tooltip("Spark look: URP Particles/Unlit, additive glint. Empty = kit.vfxSpark, else the confetti material.")]
        public Material sparkMaterial;
        [Tooltip("Find every H09 piston, H10 pulse floor, Linear Cannon, H15 Crumblewalk and Sweeper warning in the loaded scenes (including inactive packages).")]
        public bool autoFindHazards = true;
        public bool vfxOn = true;
        [Tooltip("Treat reduced effects as on regardless of the Comfort setting (QA / accessibility preview).")]
        public bool forceReducedEffects;
        [Tooltip("Also honour ComfortSettingsService.ReduceMotion when present.")]
        public bool respectComfortReduceMotion = true;
        [Range(0f, 40f)] public float floorMotesPerSecond = 10f;
        [Range(32, 512)] public int maxParticlesPerLayer = 96;
        [Tooltip("Pooled point lights for preset lightFlash (0 disables every flash).")]
        [Range(0, 4)] public int flashLightPool = 2;
        public List<TncVfxPreset> presets = new List<TncVfxPreset>();

        /// <summary>SFX / analytics hook: (effectId, worldPosition). Presentation only.</summary>
        public static event Action<string, Vector3> EffectPlayed;

        /// <summary>Every effect id this component can play (existing + WP-03).</summary>
        public static readonly string[] AllEffectIds =
        {
            "VFX_HIT_LIGHT", "VFX_HIT_WEIGHT_MEDIUM", "VFX_HIT_WEIGHT_HEAVY", "VFX_CRUSH", "VFX_PISTON_WARN", "VFX_PISTON_DRIVE", "VFX_PISTON_STOP",
            "VFX_KNOCKDOWN", "VFX_RECOVER", "VFX_KO", "VFX_FLOOR_ACTIVE", "VFX_FLOOR_CONTACT",
            "VFX_CANNON_MUZZLE", "VFX_CANNON_WARN", "VFX_CRUMBLE_CRACK", "VFX_CRUMBLE_DROP", "VFX_CRUMBLE_RESTORE", "VFX_SWEEP_WARN",
        };

        public const string FallStatus = "VFX_FALL omitted: no fall/respawn event exists (CourseRun.NotifyFall CourseRun.cs:397-420 and " +
                                         "CourseFallZone.Handle CourseFallZone.cs:35-50 raise none; FallCount is a counter and the respawn is synchronous).";

        // ---- QA receipt ----------------------------------------------------------------------------------------------
        public int AcceptedImpacts { get; private set; }
        public int IgnoredImpacts { get; private set; }
        public int GenericSkippedForHazardKey { get; private set; }
        public int CrushPlayed { get; private set; }
        public int CrushDuplicateSuppressed { get; private set; }
        public int HitAppliedIgnored { get; private set; }
        public int FloorContactPlayed { get; private set; }
        public int FloorContactIgnored { get; private set; }
        public int KnockdownsShown { get; private set; }
        public int Subscriptions { get; private set; }
        public int H09Bound { get { return h09.Count; } }
        public int FloorsBound { get { return floors.Count; } }
        public int ActiveFloorGroups { get { return activeFloor.Count; } }
        // WP-03
        public int CannonsBound { get { return cannonCue.Count; } }
        public int CrumblesBound { get { return crumbles.Count; } }
        public int SweepersBound { get { return sweepers.Count; } }
        public int CannonMuzzlePlayed { get; private set; }
        public int CannonWarnPlayed { get; private set; }
        /// <summary>Round 4: gates whose Warning vent puffs played (H09PistonCrusher.PhaseChanged -> Warning, H09PistonCrusher.cs:166).</summary>
        public int PistonWarnPlayed { get; private set; }
        public int CrumbleCrackPlayed { get; private set; }
        public int CrumbleDropPlayed { get; private set; }
        public int CrumbleRestorePlayed { get; private set; }
        public int SweepWarnPlayed { get; private set; }
        public int SweepWarnSkippedReduced { get; private set; }
        public int SweepTransitionsSeen { get; private set; }
        public int LightFlashes { get; private set; }
        public int LightFlashesSkippedReduced { get; private set; }
        /// <summary>Round 3: layer emissions moved to the floor (preset.groundSnap).</summary>
        public int GroundSnapped { get; private set; }
        /// <summary>Round 3: layers whose look material was missing and fell back to the confetti material (expected 0 with the kit assigned).</summary>
        public int LookMaterialFallbacks { get; private set; }
        public int ActiveFlashLights { get { int n = 0; foreach (var f in flashes) if (f.light != null && f.light.enabled) n++; return n; } }
        public bool ReducedEffects { get { return forceReducedEffects || (respectComfortReduceMotion && comfort != null && comfort.ReduceMotion); } }
        public int ActiveParticles
        {
            get { int n = 0; foreach (var l in layers) if (l.ps != null) n += l.ps.particleCount; return n; }
        }
        public int Played(string id) { int n; return playCounts.TryGetValue(id, out n) ? n : 0; }
        public readonly List<string> Log = new List<string>();

        sealed class Layer { public TncVfxPreset preset; public ParticleSystem ps; }
        sealed class SweepBind { public CourseSweeperWarning w; public CourseRotator rotator; public Renderer[] arms; public float radius; public SweepWarningLevel last; public Transform target; }
        sealed class Flash { public Light light; public float t0; public float peak; }

        const float FlashSeconds = 0.12f;   // single flash, ≤ 0.15 s (spec section 4)

        readonly List<Layer> layers = new List<Layer>();
        readonly Dictionary<string, int> playCounts = new Dictionary<string, int>();
        readonly List<H09PistonCrusher> h09 = new List<H09PistonCrusher>();
        readonly HashSet<int> h09Sources = new HashSet<int>();
        readonly Dictionary<PulseFloorPiece, Action<PulseFloorCue>> floors = new Dictionary<PulseFloorPiece, Action<PulseFloorCue>>();
        readonly HashSet<int> floorSources = new HashSet<int>();
        readonly Dictionary<string, Vector3> contactByKey = new Dictionary<string, Vector3>();
        readonly HashSet<string> crushKeys = new HashSet<string>();
        readonly HashSet<string> floorKeys = new HashSet<string>();
        readonly Dictionary<long, List<Vector3>> activeFloor = new Dictionary<long, List<Vector3>>();
        readonly Dictionary<long, float> floorCarry = new Dictionary<long, float>();
        readonly Dictionary<Lep003LinearCannon, Action<Lep003CannonCue>> cannonCue = new Dictionary<Lep003LinearCannon, Action<Lep003CannonCue>>();
        readonly Dictionary<Lep003LinearCannon, Action<Hazard, int>> cannonShot = new Dictionary<Lep003LinearCannon, Action<Hazard, int>>();
        readonly Dictionary<CourseCrumblewalk, Action<int, CrumbleTileState, float>> crumbles = new Dictionary<CourseCrumblewalk, Action<int, CrumbleTileState, float>>();
        readonly List<SweepBind> sweepers = new List<SweepBind>();
        readonly List<Flash> flashes = new List<Flash>();
        ICourseRagdoll boundRagdoll;
        PlayerHealth boundHealth;
        ComfortSettingsService comfort;
        bool subscribedActor, checkKnockdown;
        Material runtimeMaterial;

        void Reset() { presets = DefaultPresets(); }

        void OnEnable()
        {
            if (presets == null || presets.Count == 0) presets = DefaultPresets();
            if (actor == null) actor = FindAnyObjectByType<CourseActor>();
            comfort = FindAnyObjectByType<ComfortSettingsService>();
            BuildLayers();
            if (actor != null && !subscribedActor) { actor.Impacted += OnImpacted; subscribedActor = true; Subscriptions++; }
            if (actor != null)
            {
                boundHealth = actor.GetComponentInParent<PlayerHealth>();
                if (boundHealth == null) boundHealth = actor.GetComponentInChildren<PlayerHealth>();
                if (boundHealth == null) boundHealth = FindAnyObjectByType<PlayerHealth>();   // QA D1: the lab/course keep PlayerHealth on a sibling object
                if (boundHealth != null) { boundHealth.Defeated += OnDefeated; Subscriptions++; }
            }
            if (autoFindHazards)
            {
                foreach (var p in FindObjectsByType<H09PistonCrusher>(FindObjectsInactive.Include, FindObjectsSortMode.None)) BindPiston(p);
                foreach (var f in FindObjectsByType<PulseFloorPiece>(FindObjectsInactive.Include, FindObjectsSortMode.None)) BindFloor(f);
                foreach (var c in FindObjectsByType<Lep003LinearCannon>(FindObjectsInactive.Include, FindObjectsSortMode.None)) BindCannon(c);
                foreach (var w in FindObjectsByType<CourseCrumblewalk>(FindObjectsInactive.Include, FindObjectsSortMode.None)) BindCrumble(w);
                foreach (var s in FindObjectsByType<CourseSweeperWarning>(FindObjectsInactive.Include, FindObjectsSortMode.None)) BindSweeper(s);
            }
        }

        void OnDisable()
        {
            if (actor != null && subscribedActor) { actor.Impacted -= OnImpacted; subscribedActor = false; Subscriptions--; }
            if (boundHealth != null) { boundHealth.Defeated -= OnDefeated; boundHealth = null; Subscriptions--; }
            if (boundRagdoll != null) { boundRagdoll.Recovered -= OnRecovered; boundRagdoll = null; Subscriptions--; }
            foreach (var p in h09) if (p != null) { p.PhaseChanged -= OnPhase; p.HitApplied -= OnHitApplied; Subscriptions -= 2; }
            h09.Clear(); h09Sources.Clear();
            foreach (var kv in floors) if (kv.Key != null) { kv.Key.CueRaised -= kv.Value; kv.Key.HitDecided -= OnFloorHit; Subscriptions -= 2; }
            floors.Clear(); floorSources.Clear();
            foreach (var kv in cannonCue) if (kv.Key != null) { kv.Key.CueRaised -= kv.Value; Subscriptions--; }
            foreach (var kv in cannonShot) if (kv.Key != null) { kv.Key.ShotLaunched -= kv.Value; Subscriptions--; }
            cannonCue.Clear(); cannonShot.Clear();
            foreach (var kv in crumbles) if (kv.Key != null) { kv.Key.CueRaised -= kv.Value; Subscriptions--; }
            crumbles.Clear();
            sweepers.Clear();   // polled, no subscription
            ClearAll();
        }

        void OnDestroy()
        {
            if (runtimeMaterial != null) Destroy(runtimeMaterial);
        }

        public void BindPiston(H09PistonCrusher p)
        {
            if (p == null || h09.Contains(p)) return;
            p.PhaseChanged += OnPhase; p.HitApplied += OnHitApplied; Subscriptions += 2;
            h09.Add(p); h09Sources.Add(p.GetInstanceID());
        }

        public void BindFloor(PulseFloorPiece f)
        {
            if (f == null || floors.ContainsKey(f)) return;
            Action<PulseFloorCue> h = c => OnFloorCue(f, c);
            f.CueRaised += h; f.HitDecided += OnFloorHit; Subscriptions += 2;
            floors.Add(f, h); floorSources.Add(f.SourceId);
        }

        public void BindCannon(Lep003LinearCannon c)
        {
            if (c == null || cannonCue.ContainsKey(c)) return;
            Action<Lep003CannonCue> cue = q => OnCannonCue(c, q);
            Action<Hazard, int> shot = (h, n) => OnCannonShot(c, h, n);
            c.CueRaised += cue; c.ShotLaunched += shot; Subscriptions += 2;
            cannonCue.Add(c, cue); cannonShot.Add(c, shot);
        }

        public void BindCrumble(CourseCrumblewalk w)
        {
            if (w == null || crumbles.ContainsKey(w)) return;
            Action<int, CrumbleTileState, float> h = (i, s, t) => OnCrumbleCue(w, i, s, t);
            w.CueRaised += h; Subscriptions++;
            crumbles.Add(w, h);
        }

        /// <summary>Polled (CourseSweeperWarning has no events). Rotator, radius, arms and target are read once from its private serialized fields.</summary>
        public void BindSweeper(CourseSweeperWarning w)
        {
            if (w == null) return;
            foreach (var s in sweepers) if (s.w == w) return;
            sweepers.Add(new SweepBind
            {
                w = w,
                rotator = TncPresentCommon.ReadField<CourseRotator>(w, "rotator", null),
                arms = TncPresentCommon.ReadField<Renderer[]>(w, "warningRenderers", null),
                radius = TncPresentCommon.ReadField(w, "sweepRadius", 3.32f),
                last = SweepWarningLevel.None,
            });
        }

        /// <summary>Removes every live particle and every continuous effect (reset / disable / scene change).</summary>
        public void ClearAll()
        {
            foreach (var l in layers) if (l.ps != null) l.ps.Clear(true);
            foreach (var f in flashes) if (f.light != null) f.light.enabled = false;
            activeFloor.Clear(); floorCarry.Clear(); contactByKey.Clear(); checkKnockdown = false;
        }

        void Update()
        {
            // The ragdoll bridge may be assigned after OnEnable; bind lazily and keep the binding symmetrical.
            if (actor != null && boundRagdoll == null && actor.Ragdoll != null)
            { boundRagdoll = actor.Ragdoll; boundRagdoll.Recovered += OnRecovered; Subscriptions++; }

            UpdateFlashes();
            PollSweepers();

            if (!vfxOn || floorMotesPerSecond <= 0f || activeFloor.Count == 0) return;
            foreach (var kv in activeFloor)
            {
                float carry; floorCarry.TryGetValue(kv.Key, out carry);
                carry += floorMotesPerSecond * (ReducedEffects ? 0.5f : 1f) * Time.deltaTime;
                var cells = kv.Value;
                while (carry >= 1f && cells.Count > 0)
                {
                    carry -= 1f;
                    var c = cells[UnityEngine.Random.Range(0, cells.Count)];
                    EmitLayer("VFX_FLOOR_ACTIVE", c + new Vector3(UnityEngine.Random.Range(-0.45f, 0.45f), 0.03f, UnityEngine.Random.Range(-0.45f, 0.45f)), 1, false);
                }
                tmpCarry.Add(new KeyValuePair<long, float>(kv.Key, carry));
            }
            foreach (var c in tmpCarry) floorCarry[c.Key] = c.Value;
            tmpCarry.Clear();
        }
        readonly List<KeyValuePair<long, float>> tmpCarry = new List<KeyValuePair<long, float>>();

        void LateUpdate()
        {
            if (!checkKnockdown) return;
            checkKnockdown = false;
            if (actor != null && actor.IsDown) { KnockdownsShown++; Play("VFX_KNOCKDOWN", actor.Position, "CourseActor.Impacted+IsDown"); }
        }

        // ---- event handlers -------------------------------------------------------------------------------------------
        void OnImpacted(CourseImpact impact, ImpactDecision d)
        {
            if (d.ignored) { IgnoredImpacts++; return; }          // blocked / duplicate / immune: no damage feedback
            AcceptedImpacts++;
            if (d.ragdoll && !d.rehit) checkKnockdown = true;      // shown only if the body actually went down

            if (impact.hitKey.IsValid && (h09Sources.Contains(impact.hitKey.source) || floorSources.Contains(impact.hitKey.source)))
            {
                // A hazard-specific effect for this exact key follows (HitApplied / HitDecided); remember the contact point.
                contactByKey[impact.hitKey.ToString()] = impact.contactPoint;
                GenericSkippedForHazardKey++;
                return;
            }
            string id = impact.tier == CourseImpactTier.Heavy ? "VFX_HIT_WEIGHT_HEAVY"
                      : impact.tier == CourseImpactTier.Medium ? "VFX_HIT_WEIGHT_MEDIUM"
                      : impact.tier == CourseImpactTier.Light ? "VFX_HIT_LIGHT" : null;
            if (id != null) Play(id, impact.contactPoint, "CourseActor.Impacted " + impact.tier + " " + impact.source);
        }

        void OnHitApplied(H09PistonCrusher piece, int piston, CourseHitKey key, ImpactDecision d)
        {
            if (d.ignored) { HitAppliedIgnored++; return; }
            string k = key.ToString();
            if (!crushKeys.Add(k)) { CrushDuplicateSuppressed++; return; }
            if (crushKeys.Count > 1024) crushKeys.Clear();
            Vector3 pos;
            if (!contactByKey.TryGetValue(k, out pos))
            {
                var head = piece != null ? piece.HeadCollider(piston) : null;
                pos = head != null ? head.bounds.center : (actor != null ? actor.Position + Vector3.up : transform.position);
            }
            contactByKey.Remove(k);
            CrushPlayed++;
            Play("VFX_CRUSH", pos, "H09.HitApplied " + (piece != null ? piece.name : "?") + " P" + piston + " " + k);
        }

        void OnPhase(H09PistonCrusher piece, int cycle, PistonPhase phase)
        {
            if (piece == null) return;
            if (phase == PistonPhase.Warning)
            {
                // Round 4: anticipation vent puffs at the housing vent beside each ram, on the approach (-Z) side of the gate opening
                // (piece-local +Z = travel, H09PistonCrusher.Geometry.cs:8). A non-critical extra: the state-panel hatch stays the cue.
                Vector3 mid = piece.transform.position + Vector3.up * 1.1f;
                Vector3 back = -piece.transform.forward * (piece.gateLength * 0.5f + 0.12f);
                bool any = false;
                for (int i = 0; i < piece.PistonCount; i++)
                {
                    var head = piece.HeadCollider(i);
                    if (head == null) continue;
                    any |= PlayAt("VFX_PISTON_WARN", head.bounds.ClosestPoint(mid) + back, piece.transform.rotation, "H09.PhaseChanged " + piece.name + " Warning");
                }
                if (any) PistonWarnPlayed++;
                return;
            }
            string id = phase == PistonPhase.Advance ? "VFX_PISTON_DRIVE" : phase == PistonPhase.Dwell ? "VFX_PISTON_STOP" : null;
            if (id == null) return;
            // Emit at the head's LANE-FACING surface: at rest the head centre sits inside the wall bay / ceiling housing, where the
            // puff is occluded (A6 post-loop fix for evaluator finding VFX-10; presentation only).
            Vector3 laneMid = piece.transform.position + Vector3.up * 1.1f;
            for (int i = 0; i < piece.PistonCount; i++)
            {
                var head = piece.HeadCollider(i);
                if (head == null) continue;
                Play(id, head.bounds.ClosestPoint(laneMid), "H09.PhaseChanged " + piece.name + " " + phase);
            }
        }

        void OnFloorCue(PulseFloorPiece f, PulseFloorCue cue)
        {
            long gk = ((long)f.GetInstanceID() << 8) ^ (uint)cue.group;
            if (cue.phase == PulseFloorPhase.Active)
            {
                var cells = new List<Vector3>();
                var g = f.Grid;
                if (g != null)
                    for (int r = 0; r < g.Rows; r++) for (int c = 0; c < g.Columns; c++)
                        if (f.GroupAt(r, c) == cue.group) cells.Add(f.CellCenterWorld(r, c));
                activeFloor[gk] = cells;
                Count("VFX_FLOOR_ACTIVE.start", "PulseFloor.CueRaised Active G" + (cue.group + 1));
            }
            else if (activeFloor.Remove(gk))
            {
                floorCarry.Remove(gk);
                Count("VFX_FLOOR_ACTIVE.stop", "PulseFloor.CueRaised " + cue.phase + " G" + (cue.group + 1));
            }
        }

        void OnFloorHit(PulseFloorHitRecord rec)
        {
            if (rec.decision.ignored) { FloorContactIgnored++; return; }
            string k = rec.key.ToString();
            if (!floorKeys.Add(k)) return;
            if (floorKeys.Count > 1024) floorKeys.Clear();
            Vector3 pos;
            if (!contactByKey.TryGetValue(k, out pos)) pos = actor != null ? actor.Position : transform.position;
            contactByKey.Remove(k);
            FloorContactPlayed++;
            Play("VFX_FLOOR_CONTACT", pos, "PulseFloor.HitDecided " + rec.cell + " " + k);
        }

        void OnRecovered() { if (actor != null) Play("VFX_RECOVER", actor.Position, "ICourseRagdoll.Recovered"); }
        void OnDefeated(HazardDefinition h) { if (actor != null) Play("VFX_KO", actor.Position + Vector3.up * 0.9f, "PlayerHealth.Defeated"); }

        // ---- WP-03 handlers ------------------------------------------------------------------------------------------
        void OnCannonCue(Lep003LinearCannon c, Lep003CannonCue cue)
        {
            if (c == null || cue.phase != "Warn" || c.muzzles == null || c.muzzles.Length == 0) return;
            var m = c.muzzles[TncPresentCommon.PredictNextMuzzle(c, 0)];
            if (m == null) return;
            if (PlayAt("VFX_CANNON_WARN", m.position, m.rotation, "Lep003LinearCannon.CueRaised Warn shot " + cue.shot)) CannonWarnPlayed++;
        }

        void OnCannonShot(Lep003LinearCannon c, Hazard h, int shot)
        {
            if (c == null) return;
            int i = h != null ? TncPresentCommon.NearestMuzzle(c, h.transform.position) : -1;
            var m = i >= 0 ? c.muzzles[i] : null;
            Vector3 pos = m != null ? m.position : (h != null ? h.transform.position : c.transform.position);
            Quaternion rot = m != null ? m.rotation : (h != null ? h.transform.rotation : c.transform.rotation);
            if (PlayAt("VFX_CANNON_MUZZLE", pos, rot, "Lep003LinearCannon.ShotLaunched shot " + shot + " muzzle " + i)) CannonMuzzlePlayed++;
        }

        void OnCrumbleCue(CourseCrumblewalk w, int tile, CrumbleTileState state, float seconds)
        {
            if (w == null) return;
            string id = state == CrumbleTileState.Cracking ? "VFX_CRUMBLE_CRACK"
                      : state == CrumbleTileState.Absent ? "VFX_CRUMBLE_DROP"
                      : state == CrumbleTileState.Restoring ? "VFX_CRUMBLE_RESTORE" : null;
            if (id == null) return;
            var col = w.GetTileCollider(tile);
            Quaternion rot = col != null ? col.transform.rotation : w.transform.rotation;
            if (!PlayAt(id, w.GetTileTop(tile), rot, "H15.CueRaised " + w.Id + " " + w.GetTileId(tile) + " " + state)) return;
            if (state == CrumbleTileState.Cracking) CrumbleCrackPlayed++;
            else if (state == CrumbleTileState.Absent) CrumbleDropPlayed++;
            else CrumbleRestorePlayed++;
        }

        void PollSweepers()
        {
            for (int k = 0; k < sweepers.Count; k++)
            {
                var s = sweepers[k];
                if (s.w == null) continue;
                var lvl = s.w.isActiveAndEnabled ? s.w.Level : SweepWarningLevel.None;
                if (s.last == SweepWarningLevel.None && lvl == SweepWarningLevel.Approaching)
                {
                    SweepTransitionsSeen++;
                    Vector3 tip;
                    if (TryArmTip(s, out tip))
                    {
                        if (ReducedEffects) SweepWarnSkippedReduced++;
                        if (PlayAt("VFX_SWEEP_WARN", tip, Quaternion.identity, "CourseSweeperWarning.Level None->Approaching " + s.w.name)) SweepWarnPlayed++;
                    }
                }
                s.last = lvl;
            }
        }

        /// <summary>Tip of the arm that reaches the player next: the arm with the smallest remaining sweep angle to the player.</summary>
        bool TryArmTip(SweepBind s, out Vector3 tip)
        {
            tip = Vector3.zero;
            if (s.rotator == null || s.arms == null || s.arms.Length == 0) return false;
            if (s.target == null) s.target = TncPresentCommon.ReadField<Transform>(s.w, "target", null);
            Vector3 player = actor != null ? actor.Position : (s.target != null ? s.target.position : Vector3.zero);
            if (actor == null && s.target == null) return false;
            var rt = s.rotator.transform;
            Vector3 axis = rt.TransformDirection(s.rotator.localAxis);
            if (axis.sqrMagnitude < 1e-8f) axis = Vector3.up;
            axis.Normalize();
            Vector3 pivot = rt.position;
            Vector3 toP = Vector3.ProjectOnPlane(player - pivot, axis);
            if (toP.sqrMagnitude < 1e-6f) return false;
            float sign = s.rotator.SignedDegreesPerSecond >= 0f ? 1f : -1f;
            float best = float.MaxValue; Renderer bestArm = null; Vector3 bestDir = Vector3.zero;
            for (int i = 0; i < s.arms.Length; i++)
            {
                var a = s.arms[i];
                if (a == null) continue;
                Vector3 d = Vector3.ProjectOnPlane(a.bounds.center - pivot, axis);
                if (d.sqrMagnitude < 1e-6f) continue;
                float ang = Vector3.SignedAngle(d, toP, axis) * sign;
                if (ang < 0f) ang += 360f;
                if (ang < best) { best = ang; bestArm = a; bestDir = d.normalized; }
            }
            if (bestArm == null) return false;
            tip = pivot + bestDir * s.radius;
            tip.y = bestArm.bounds.min.y;
            return true;
        }

        // ---- playback -------------------------------------------------------------------------------------------------
        /// <summary>Plays every enabled layer of an effect id at a world position (public for previews and tests).</summary>
        public void Play(string id, Vector3 pos, string why)
        {
            PlayAt(id, pos, Quaternion.identity, why);
        }

        /// <summary>
        /// Plays every enabled layer of an effect id; each layer's <c>offset</c> is applied in <paramref name="frame"/> (the event's local
        /// frame), <c>sizeScale</c> in Emit, and the largest <c>lightFlash</c> as ONE short light flash (skipped when reduced).
        /// Returns true when at least one layer emitted.
        /// </summary>
        public bool PlayAt(string id, Vector3 pos, Quaternion frame, string why)
        {
            if (!vfxOn) return false;
            bool any = false;
            float flash = 0f; Vector3 flashAt = pos; float flashScale = 1f;
            foreach (var l in layers)
            {
                var p = l.preset;
                if (!p.enabled || l.ps == null) continue;
                if (p.id != id && !p.id.StartsWith(id + ".", StringComparison.Ordinal)) continue;
                if (ReducedEffects && p.skipWhenReduced) continue;
                int n = ReducedEffects ? Mathf.Max(1, Mathf.RoundToInt(p.count * p.reducedScale)) : p.count;
                var at = pos + frame * p.offset;
                if (p.groundSnap) { at.y = GroundY(at); GroundSnapped++; }
                Emit(l, at, n);
                if (p.lightFlash > flash) { flash = p.lightFlash; flashAt = at; flashScale = p.sizeScale; }
                any = true;
            }
            if (!any) return false;
            if (flash > 0f) FlashAt(flashAt, flash, 2f + 2f * Mathf.Clamp(flashScale, 0.25f, 4f));
            Count(id, why);
            EffectPlayed?.Invoke(id, pos);
            return true;
        }

        /// <summary>Floor height under a point: the player's feet when the event is at the player (≤ 1.5 m away horizontally), else a
        /// downward ray (3 m, triggers ignored); +5 cm. Keeps impact dust at the contact line on the floor, below the torso.</summary>
        float GroundY(Vector3 p)
        {
            if (actor != null)
            {
                var f = actor.Position;
                float dx = f.x - p.x, dz = f.z - p.z;
                if (dx * dx + dz * dz < 2.25f) return f.y + 0.05f;
            }
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 0.1f, Vector3.down, out hit, 3f, ~0, QueryTriggerInteraction.Ignore)) return hit.point.y + 0.05f;
            return p.y;
        }

        void Count(string id, string why)
        {
            int n; playCounts.TryGetValue(id, out n); playCounts[id] = n + 1;
            if (Log.Count < 400) Log.Add(Time.time.ToString("0.000") + " " + id + " <- " + why);
        }

        void EmitLayer(string exactId, Vector3 pos, int n, bool count)
        {
            foreach (var l in layers)
                if (l.preset.enabled && l.ps != null && l.preset.id == exactId) Emit(l, pos + l.preset.offset, n);
            if (count) Count(exactId, "continuous");
        }

        void Emit(Layer l, Vector3 pos, int n)
        {
            var p = l.preset;
            float sc = Mathf.Clamp(p.sizeScale, 0.25f, 4f);
            var ep = new ParticleSystem.EmitParams();
            for (int i = 0; i < n; i++)
            {
                Vector3 dir;
                Vector3 at = pos;
                if (p.ring)
                {
                    float a = (i + UnityEngine.Random.value * 0.5f) / Mathf.Max(1, n) * Mathf.PI * 2f;
                    dir = new Vector3(Mathf.Cos(a), 0.15f, Mathf.Sin(a)).normalized;
                    at = pos + new Vector3(dir.x, 0f, dir.z) * (p.ringRadius * sc);
                }
                else
                {
                    dir = Vector3.Lerp(UnityEngine.Random.onUnitSphere, Vector3.up, p.upBias).normalized;
                    at = pos + UnityEngine.Random.insideUnitSphere * (p.jitter * sc);
                }
                ep.position = at;
                ep.velocity = dir * UnityEngine.Random.Range(p.speed.x, p.speed.y);
                ep.startSize = UnityEngine.Random.Range(p.size.x, p.size.y) * sc;
                ep.startLifetime = UnityEngine.Random.Range(p.lifetime.x, p.lifetime.y);
                ep.startColor = Color.Lerp(p.colorA, p.colorB, UnityEngine.Random.value);
                ep.rotation = UnityEngine.Random.Range(0f, 360f);
                l.ps.Emit(ep, 1);
            }
        }

        // ---- light flashes (single, ≤ 0.15 s, never under reduced effects) ---------------------------------------------
        void FlashAt(Vector3 pos, float intensity, float range)
        {
            if (ReducedEffects) { LightFlashesSkippedReduced++; return; }
            if (flashLightPool <= 0) return;
            Flash f = null;
            foreach (var x in flashes) if (x.light != null && !x.light.enabled) { f = x; break; }
            if (f == null && flashes.Count < flashLightPool)
            {
                var go = new GameObject("VFX FlashLight " + flashes.Count) { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(transform, false);
                var li = go.AddComponent<Light>();
                li.type = LightType.Point; li.shadows = LightShadows.None; li.color = TncPalette.PracticalWarm; li.enabled = false;
                f = new Flash { light = li };
                flashes.Add(f);
            }
            if (f == null)
            {
                float oldest = float.MaxValue;
                foreach (var x in flashes) if (x.light != null && x.t0 < oldest) { oldest = x.t0; f = x; }
            }
            if (f == null || f.light == null) return;
            f.light.transform.position = pos;
            f.light.range = range;
            f.light.intensity = intensity;
            f.light.enabled = true;
            f.t0 = Time.time; f.peak = intensity;
            LightFlashes++;
        }

        void UpdateFlashes()
        {
            for (int i = 0; i < flashes.Count; i++)
            {
                var f = flashes[i];
                if (f.light == null || !f.light.enabled) continue;
                float k = (Time.time - f.t0) / FlashSeconds;
                if (k >= 1f || ReducedEffects) f.light.enabled = false;
                else f.light.intensity = f.peak * (1f - k);
            }
        }

        void BuildLayers()
        {
            foreach (var l in layers) if (l.ps != null) { if (Application.isPlaying) Destroy(l.ps.gameObject); else DestroyImmediate(l.ps.gameObject); }
            layers.Clear();
            LookMaterialFallbacks = 0;
            var mat = material;
            if (mat == null)
            {
                var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (sh != null) { runtimeMaterial = new Material(sh) { name = "A6_VFX_Unlit (runtime)" }; mat = runtimeMaterial; }
            }
            foreach (var p in presets)
            {
                if (p == null || string.IsNullOrEmpty(p.id)) continue;
                p.Clamp();
                var go = new GameObject("VFX " + p.id);
                go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(transform, false);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.playOnAwake = false; main.loop = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = maxParticlesPerLayer;
                main.gravityModifier = p.gravity;
                main.startSpeed = 0f;
                var em = ps.emission; em.enabled = false;
                var sh2 = ps.shape; sh2.enabled = false;
                // Round 3: per-look behaviour. Dust = alpha fades out and the puff grows; Debris = shards shrink a little, no fade
                // (alpha clip); Spark = fast shrink; Confetti = the original A6 behaviour.
                var col = ps.colorOverLifetime;
                var sol = ps.sizeOverLifetime; sol.enabled = true;
                var lookMat = LookMaterial(p.look, mat);
                switch (p.look)
                {
                    case TncVfxLook.Dust:
                    {
                        col.enabled = true;
                        var gr = new Gradient();
                        gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                                   new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.6f, 0.45f), new GradientAlphaKey(0f, 1f) });
                        col.color = new ParticleSystem.MinMaxGradient(gr);
                        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.7f, 1f, 1.25f));
                        break;
                    }
                    case TncVfxLook.Debris:
                        col.enabled = false;
                        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.6f));
                        break;
                    case TncVfxLook.Spark:
                        col.enabled = false;
                        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.1f));
                        break;
                    default:
                        col.enabled = false;
                        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
                        break;
                }
                var r = go.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Billboard;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (lookMat != null) r.sharedMaterial = lookMat;
                ps.Play();
                layers.Add(new Layer { preset = p, ps = ps });
            }
        }

        /// <summary>Material for a preset look; falls back to the confetti material (counted in <see cref="LookMaterialFallbacks"/>).</summary>
        Material LookMaterial(TncVfxLook look, Material confetti)
        {
            Material m = null;
            switch (look)
            {
                case TncVfxLook.Dust: m = dustMaterial != null ? dustMaterial : (kit != null ? kit.vfxDust : null); break;
                case TncVfxLook.Debris: m = debrisMaterial != null ? debrisMaterial : (kit != null ? kit.vfxDebris : null); break;
                case TncVfxLook.Spark: m = sparkMaterial != null ? sparkMaterial : (kit != null ? kit.vfxSpark : null); break;
                default: return confetti;
            }
            if (m == null) { LookMaterialFallbacks++; return confetti; }
            return m;
        }

        /// <summary>Edit-mode preview (evaluation stills): builds the layers without subscribing to anything.</summary>
        public void PreviewBuild() { if (presets == null || presets.Count == 0) presets = DefaultPresets(); BuildLayersPreview(); }
        /// <summary>Edit-mode preview: advances every layer by t seconds without restarting (keeps emitted particles).</summary>
        public void PreviewSimulate(float t) { foreach (var l in layers) if (l.ps != null) l.ps.Simulate(t, true, false, false); }
        /// <summary>Edit-mode preview: destroys preview layers.</summary>
        public void PreviewClear() { foreach (var l in layers) if (l.ps != null) DestroyImmediate(l.ps.gameObject); layers.Clear(); }
        void BuildLayersPreview() { PreviewClear(); BuildLayers(); foreach (var l in layers) l.ps.gameObject.hideFlags = HideFlags.HideAndDontSave; }

        static Color Hex(string h) { Color c; ColorUtility.TryParseHtmlString(h, out c); return c; }

        /// <summary>
        /// Source-grounded starting values (TNC_VFX_Style_Guide.md) for EVERY effect id in <see cref="AllEffectIds"/> (existing + WP-03),
        /// so a worker can seed a scene's preset list. WP-03 (spec section 4): sizes raised so dust reads at 6-8 m from the third-person
        /// camera (puffs 0.6-1.2 m across, lifetime 0.6-1.2 s, neutral grey/brown, never red except VFX_FLOOR_ACTIVE).
        /// </summary>
        public static List<TncVfxPreset> DefaultPresets()
        {
            // Round 3: neutral grey/brown dust (no near-white "paper" flakes, no red except VFX_FLOOR_ACTIVE, VFX-03/04); textured looks;
            // impact dust emitted at the floor (groundSnap) and kept low (small upBias, positive gravity, alpha fade), so a puff is
            // 0.3-0.9 m across and leaves the torso within ~0.3 s. The rainbow confetti (CourseImpactConfetti) stays the primary hit read.
            Color grit = Hex("#8A8378"), grime = Hex("#5E5A64"), danger = Hex("#E5484D");
            Color brown = Hex("#7A6A58"), sand = Hex("#9C8F80"), smoke = Hex("#8C8A94"), plank = Hex("#5A4632"), stone = Hex("#3A3530");
            Color warm = Hex("#FFE2B0"), practical = Hex("#FFD6A0");
            TncVfxLook D = TncVfxLook.Dust, B = TncVfxLook.Debris, S = TncVfxLook.Spark;
            return new List<TncVfxPreset>
            {
                new TncVfxPreset { id = "VFX_HIT_LIGHT", look = D, groundSnap = true, colorA = sand, colorB = grit, count = 6, size = new Vector2(0.12f, 0.22f), speed = new Vector2(0.5f, 1.1f), lifetime = new Vector2(0.45f, 0.7f), gravity = 0.3f, upBias = 0.1f, jitter = 0.15f },
                new TncVfxPreset { id = "VFX_HIT_WEIGHT_MEDIUM", look = D, groundSnap = true, colorA = sand, colorB = grime, count = 10, size = new Vector2(0.14f, 0.26f), speed = new Vector2(0.6f, 1.3f), lifetime = new Vector2(0.5f, 0.8f), gravity = 0.4f, upBias = 0.1f, jitter = 0.2f },
                new TncVfxPreset { id = "VFX_HIT_WEIGHT_HEAVY", look = D, groundSnap = true, colorA = sand, colorB = grime, count = 14, size = new Vector2(0.16f, 0.3f), speed = new Vector2(0.7f, 1.5f), lifetime = new Vector2(0.55f, 0.9f), gravity = 0.4f, upBias = 0.1f, jitter = 0.25f },
                new TncVfxPreset { id = "VFX_HIT_WEIGHT_HEAVY.debris", look = B, groundSnap = true, colorA = stone, colorB = grime, count = 6, size = new Vector2(0.05f, 0.09f), speed = new Vector2(1.2f, 2.2f), lifetime = new Vector2(0.4f, 0.7f), gravity = 1.6f, upBias = 0.4f, jitter = 0.1f },
                new TncVfxPreset { id = "VFX_CRUSH", look = D, groundSnap = true, colorA = grit, colorB = grime, count = 14, size = new Vector2(0.16f, 0.3f), speed = new Vector2(0.7f, 1.5f), lifetime = new Vector2(0.55f, 0.9f), gravity = 0.4f, upBias = 0.1f, jitter = 0.25f },
                new TncVfxPreset { id = "VFX_CRUSH.debris", look = B, groundSnap = true, colorA = stone, colorB = grime, count = 8, size = new Vector2(0.05f, 0.1f), speed = new Vector2(1.5f, 2.6f), lifetime = new Vector2(0.4f, 0.7f), gravity = 1.8f, upBias = 0.45f, jitter = 0.1f },
                new TncVfxPreset { id = "VFX_CRUSH.ring", look = D, groundSnap = true, colorA = sand, colorB = grit, count = 12, size = new Vector2(0.1f, 0.18f), speed = new Vector2(1.6f, 2.4f), lifetime = new Vector2(0.3f, 0.45f), gravity = 0f, ring = true, ringRadius = 0.35f, skipWhenReduced = true },
                new TncVfxPreset { id = "VFX_PISTON_DRIVE", look = D, colorA = grit, colorB = smoke, count = 6, size = new Vector2(0.14f, 0.26f), speed = new Vector2(0.3f, 0.7f), lifetime = new Vector2(0.5f, 0.8f), gravity = -0.05f, upBias = 0.6f, jitter = 0.2f },
                // Round 4: Warning anticipation vent puffs (2-4 small grey dust puffs, 0.6-0.9 s; halved under reduced effects)
                new TncVfxPreset { id = "VFX_PISTON_WARN", look = D, colorA = grit, colorB = smoke, count = 3, size = new Vector2(0.14f, 0.24f), speed = new Vector2(0.3f, 0.6f), lifetime = new Vector2(0.6f, 0.9f), gravity = -0.05f, upBias = 0.5f, jitter = 0.12f, reducedScale = 0.5f },
                new TncVfxPreset { id = "VFX_PISTON_STOP", look = D, groundSnap = true, colorA = grit, colorB = grime, count = 8, size = new Vector2(0.14f, 0.26f), speed = new Vector2(0.5f, 1.0f), lifetime = new Vector2(0.5f, 0.8f), gravity = 0.3f, upBias = 0.1f, jitter = 0.25f },
                new TncVfxPreset { id = "VFX_KNOCKDOWN", look = D, groundSnap = true, colorA = sand, colorB = grit, count = 12, size = new Vector2(0.12f, 0.2f), speed = new Vector2(1.2f, 1.8f), lifetime = new Vector2(0.35f, 0.5f), gravity = 0f, ring = true, ringRadius = 0.5f, skipWhenReduced = true },
                new TncVfxPreset { id = "VFX_KNOCKDOWN.dust", look = D, groundSnap = true, colorA = grit, colorB = grime, count = 8, size = new Vector2(0.16f, 0.28f), speed = new Vector2(0.4f, 1.0f), lifetime = new Vector2(0.5f, 0.8f), gravity = 0.3f, upBias = 0.15f, jitter = 0.3f },
                new TncVfxPreset { id = "VFX_RECOVER", look = S, groundSnap = true, colorA = warm, colorB = practical, count = 8, size = new Vector2(0.06f, 0.1f), speed = new Vector2(0.4f, 0.9f), lifetime = new Vector2(0.4f, 0.7f), gravity = -0.3f, upBias = 1f, jitter = 0.35f },
                new TncVfxPreset { id = "VFX_KO", look = D, groundSnap = true, colorA = grit, colorB = grime, count = 16, size = new Vector2(0.16f, 0.3f), speed = new Vector2(0.7f, 1.5f), lifetime = new Vector2(0.6f, 0.9f), gravity = 0.4f, upBias = 0.1f, jitter = 0.25f },
                new TncVfxPreset { id = "VFX_KO.ring", look = D, groundSnap = true, colorA = sand, colorB = grit, count = 14, size = new Vector2(0.1f, 0.18f), speed = new Vector2(1.6f, 2.4f), lifetime = new Vector2(0.3f, 0.45f), gravity = 0f, ring = true, ringRadius = 0.6f, skipWhenReduced = true },
                new TncVfxPreset { id = "VFX_FLOOR_ACTIVE", look = S, colorA = danger, colorB = Hex("#F08A8D"), count = 1, size = new Vector2(0.08f, 0.14f), speed = new Vector2(0.3f, 0.7f), lifetime = new Vector2(0.6f, 1.0f), gravity = -0.3f, upBias = 1f, jitter = 0f },
                new TncVfxPreset { id = "VFX_FLOOR_CONTACT", look = D, groundSnap = true, colorA = sand, colorB = grit, count = 10, size = new Vector2(0.12f, 0.24f), speed = new Vector2(0.6f, 1.2f), lifetime = new Vector2(0.45f, 0.7f), gravity = 0.3f, upBias = 0.1f, jitter = 0.2f },
                // ---- WP-03 ----
                new TncVfxPreset { id = "VFX_CANNON_MUZZLE", look = D, colorA = smoke, colorB = grime, count = 12, size = new Vector2(0.2f, 0.36f), speed = new Vector2(1.2f, 2.2f), lifetime = new Vector2(0.6f, 1.0f), gravity = -0.1f, upBias = 0.2f, jitter = 0.12f, offset = new Vector3(0f, 0f, 0.3f), lightFlash = 0f },
                new TncVfxPreset { id = "VFX_CANNON_MUZZLE.sparks", look = S, colorA = practical, colorB = warm, count = 8, size = new Vector2(0.05f, 0.09f), speed = new Vector2(3f, 5f), lifetime = new Vector2(0.2f, 0.35f), gravity = 0.5f, upBias = 0.1f, jitter = 0.05f, offset = new Vector3(0f, 0f, 0.15f), skipWhenReduced = true },
                new TncVfxPreset { id = "VFX_CANNON_WARN", look = S, colorA = warm, colorB = practical, count = 6, size = new Vector2(0.05f, 0.09f), speed = new Vector2(0.8f, 1.6f), lifetime = new Vector2(0.3f, 0.5f), gravity = 0.8f, upBias = 0.5f, jitter = 0.08f, offset = new Vector3(0f, 0f, 0.1f), reducedScale = 0.5f },
                new TncVfxPreset { id = "VFX_CRUMBLE_CRACK", look = D, colorA = brown, colorB = sand, count = 10, size = new Vector2(0.16f, 0.3f), speed = new Vector2(0.3f, 0.7f), lifetime = new Vector2(0.5f, 0.9f), gravity = 0.2f, upBias = 0.3f, jitter = 0.35f, offset = new Vector3(0f, 0.05f, 0f) },
                new TncVfxPreset { id = "VFX_CRUMBLE_DROP", look = B, colorA = plank, colorB = stone, count = 14, size = new Vector2(0.1f, 0.22f), speed = new Vector2(0.5f, 1.5f), lifetime = new Vector2(0.8f, 1.2f), gravity = 1.5f, upBias = 0.1f, jitter = 0.6f, offset = new Vector3(0f, -0.2f, 0f) },
                new TncVfxPreset { id = "VFX_CRUMBLE_DROP.dust", look = D, colorA = sand, colorB = grit, count = 8, size = new Vector2(0.2f, 0.36f), speed = new Vector2(0.2f, 0.6f), lifetime = new Vector2(0.6f, 1.0f), gravity = 0.1f, upBias = 0.4f, jitter = 0.45f },
                new TncVfxPreset { id = "VFX_CRUMBLE_RESTORE", look = S, colorA = warm, colorB = practical, count = 10, size = new Vector2(0.08f, 0.14f), speed = new Vector2(0.3f, 0.6f), lifetime = new Vector2(0.6f, 1.0f), gravity = -0.3f, upBias = 1f, jitter = 0.6f, reducedScale = 0.5f },
                new TncVfxPreset { id = "VFX_SWEEP_WARN", look = D, colorA = sand, colorB = grit, count = 12, size = new Vector2(0.16f, 0.28f), speed = new Vector2(0.8f, 1.4f), lifetime = new Vector2(0.5f, 0.8f), gravity = 0f, ring = true, ringRadius = 0.4f, skipWhenReduced = true },
            };
        }
    }
}
