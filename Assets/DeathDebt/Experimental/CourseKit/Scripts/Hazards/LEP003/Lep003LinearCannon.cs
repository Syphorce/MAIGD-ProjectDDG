using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>Schedule phase of <see cref="Lep003LinearCannon"/>.</summary>
    public enum Lep003CannonPhase { Off = 0, Idle = 1, WaitBeat = 2, Warning = 3, Flight = 4, Cooldown = 5 }

    /// <summary>One cannon cue (mirrors the production CannonCue phases Warn → Fire → End; Linear has no Lock/Homing).</summary>
    public struct Lep003CannonCue
    {
        /// <summary>"Warn", "Fire", "Skip" (beat cancelled before launch) or "End".</summary>
        public string phase;
        /// <summary>Per-instance shot serial, never reset (the telemetry identity: count hits per shot, never per event).</summary>
        public int shot;
        public float secondsToLaunch;
        /// <summary>End: "blocked", "expired", "ended" (hit accepted by the lab handler, or a lab clear), "cleared" (this cannon's reset/disarm).
        /// Skip: the reason.</summary>
        public string reason;
    }

    /// <summary>
    /// TNC-LEP-003 S05 — the EXP-01 <b>Linear Cannon</b> (HCD B-7: a real, functioning cannon in CharacterLab).
    /// <para><b>What is real (production, unchanged):</b> the projectile is the production <c>CannonCubeHazard</c> definition launched through
    /// the scene's production <see cref="HazardRegistry"/> exactly as <c>HazardSpawner.TryFireCannon</c> does
    /// (<c>HazardDefinition.LaunchFromMuzzle</c> + <c>HazardRegistry.Launch(def, flight, player, radius, aimOffset, launcher)</c>), and the
    /// telegraph is the production amber warning plate + live aim line (<c>HazardRegistry.TakeWarning</c> / <c>HazardWarning.SetLiveAim</c>).
    /// Collision, consumption, geometry blocking and pooling are the production <see cref="Hazard"/>'s own.</para>
    /// <para><b>Hit routing (ONE policy path):</b> this component never calls Health, <c>CourseActor</c> or any reaction. A projectile contact
    /// reaches Health only through <c>Hazard.OnTriggerEnter → HazardRegistry.OnHit → HazardRegistry.HitHandler</c> (a single delegate slot),
    /// which in CharacterLab is <c>HazardLabController.OnContact → PlayerHealth.TryHit</c> (+ the lab ragdoll on an accepted hit). The cannon
    /// refuses to launch unless that lab handler owns the slot (<see cref="HazardLabController.HandlerInstalled"/>), so the path is always the
    /// documented one. No <c>CannonMount</c> is created, so the production deploy-body impact path (<c>CannonMount.SweepForPlayer →
    /// PlayerImpactReceiver</c>) does not exist here.</para>
    /// <para><b>Schedule:</b> a hazard-local deterministic clock in whole fixed steps (only while armed and not lab-paused):
    /// Idle (first delay) → [WaitBeat: phase lock to H10] → Warning (plate + aim line, <see cref="WarningSeconds"/>) → launch →
    /// Flight (a fixed budget = max flight distance / speed + margin; the projectile lifetime is capped below it) → Cooldown → next beat.</para>
    /// <para><b>Lab contract:</b> pieces are driven by <c>CourseHazardLabHost</c> (arm/disarm/reset = <see cref="CoursePiece.CourseSetActive"/> /
    /// <see cref="CoursePiece.CourseReset"/>); every disarm or reset releases the warning and finishes every live projectile of this cannon.
    /// The lab's own S3 <c>registry.ClearAll()</c> covers the same objects (they live in that registry). Lab-only: without a
    /// <see cref="HazardLabController"/> in the scene the cannon never fires.</para>
    /// All numeric defaults are TEMP (not HCD-approved).
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(20)]   // after PulseFloorPiece (order 0): a phase-lock query sees this fixed step's H10 state
    public sealed class Lep003LinearCannon : CoursePiece, IHazardLabSteppable, IHazardLabTunable
    {
        // ---------------------------------------------------------------------------------------------------------------
        [Header("Production projectile (assets are only read, never edited)")]
        [Tooltip("The production Linear cannon hazard: Assets/DeathDebt/Settings/CannonHazards/CannonCubeHazard.asset (damage 20, 0.55 m cube, " +
                 "amber plate). Its cannonPrefab (third-party Canon_lvl_3) is NOT instantiated: this cannon has its own housing.")]
        public HazardDefinition hazard;
        [Tooltip("EXP01.C04 projectile speed (m/s) passed as the production SpawnOverrides.speed. Definition 4, ENV01 override 9, lab 8. " +
                 "Default 9 (existing ENV01 value). Safe range 8–12 with the H10 quiet window (C-4). TEMP.")]
        [Range(4f, 12f)] public float projectileSpeed = 9f;
        [Tooltip("Aim point height above the player's feet (m). CannonProfile_Default.aimHeight = 0.9. Linear flight stays at muzzle height. TEMP.")]
        [Range(0.3f, 1.6f)] public float aimHeight = 0.9f;
        [Tooltip("Farthest wall a shot can travel to (m); EXP-01 README d_wall_max 21.9. Caps the projectile lifetime (distance / speed) and " +
                 "sizes the Flight budget. Safe range 5–30. TEMP.")]
        [Range(5f, 30f)] public float maxFlightDistance = 22f;
        [Tooltip("Extra Flight time after the longest flight (s). C-4 margin 0.4. Safe range 0.2–1.0. TEMP.")]
        [Range(0.2f, 1f)] public float flightMarginSeconds = 0.4f;

        [Header("Schedule — TEMP (s), applied at the next reset")]
        [Tooltip("Telegraph before launch (s). 0 = inherit the definition's warningTime (0.9, EXP01.C03). Safe range 0.9–2.0. TEMP.")]
        [Range(0f, 2f)] public float warningSecondsOverride = 0f;
        [Tooltip("Delay after arm / reset before the first beat (s). Matches H10.P10 2.0. Safe range 1–5. TEMP.")]
        [Range(1f, 5f)] public float firstDelaySeconds = 2f;
        [Tooltip("Quiet time after a Flight before the next beat may start (s). Safe range 0.5–5. TEMP.")]
        [Range(0.5f, 5f)] public float cooldownSeconds = 1f;

        [Header("Phase lock to H10 (EXP-01 §7.4 C-1..C-4)")]
        [Tooltip("On: each shot launches inside an H10 quiet window (no group in Warning/Active) and its whole flight budget ends before the " +
                 "next Warning. One shot per quiet window. Off: free-running Warning → Flight → Cooldown.")]
        public bool phaseLock = true;
        [Tooltip("The H10 floor to lock to. Empty: the first PulseFloorPiece under this cannon's parent (the package's Hazards root).")]
        public PulseFloorPiece pulseFloor;
        [Tooltip("EXP01.C06 beat offset δ (s): launch this long after the quiet window starts. Safe range 0.1–0.5. TEMP.")]
        [Range(0.1f, 0.5f)] public float beatOffsetSeconds = 0.2f;
        [Tooltip("How far ahead a beat is searched for (s). Must exceed one H10 cycle (L1 10.8 s). TEMP.")]
        [Range(5f, 60f)] public float phaseLockHorizonSeconds = 30f;

        [Header("Gating (EXP01.C08)")]
        [Tooltip("Skip the beat unless the player's feet are inside the zone (XZ only). No zone frame = no zone gating.")]
        public bool zoneGate = true;
        [Tooltip("Frame the zone is expressed in (normally the module root). EXP-01: X −6..6, Z 3..13 → centre (0,0,8), size (12,2.5,10).")]
        public Transform zoneFrame;
        public Vector3 zoneCenter = new Vector3(0f, 1.25f, 8f);
        public Vector3 zoneSize = new Vector3(12f, 2.5f, 10f);
        [Tooltip("Skip the beat while the lab body is knocked down, getting up or dead (C-5).")]
        public bool skipWhilePlayerDown = true;

        [Header("Presentation (built by Lep003CannonBuilder)")]
        [Tooltip("Turns (yaw only) toward the player during the Warning. Optional.")]
        public Transform aimPivot;
        [Tooltip("Barrel tips; shots alternate between them like the production twin-barrel cannon.")]
        public Transform[] muzzles = new Transform[0];
        [Tooltip("Where the production warning plate lies (floor at the mount). Empty = this transform.")]
        public Transform cuePoint;

        // ---------------------------------------------------------------------------------------------------------------
        float dt = 0.02f;
        long tick;                 // hazard-local clock (fixed steps), restarts at 0 on every reset/arm
        long phaseEndTick;         // Idle/Warning/Flight/Cooldown end; WaitBeat: the committed warning start (−1 = not planned)
        long nextPlanTick;
        Lep003CannonPhase phase = Lep003CannonPhase.Off;
        bool labPaused;
        int seed = 1;
        int beatsThisReset;
        int nextMuzzle;
        string lastAction = "";
        string blockReason = "";

        HazardLabController lab;
        HazardRegistry registry;
        bool subscribed;
        HazardWarning warning;
        bool warningLost;
        bool clearing;
        readonly List<Hazard> live = new List<Hazard>(4);
        readonly Dictionary<Hazard, int> shotOf = new Dictionary<Hazard, int>(4);
        readonly List<Hazard> scratch = new List<Hazard>(4);
        bool quietViolatedThisShot;

        /// <summary>Warn / Fire / Skip / End cues from the real simulation (no decorative timer).</summary>
        public event Action<Lep003CannonCue> CueRaised;
        /// <summary>Raised right after the production registry launched a shot (the projectile is live).</summary>
        public event Action<Hazard, int> ShotLaunched;

        // ---- QA readouts --------------------------------------------------------------------------------------------
        /// <summary>Shot serial (never reset).</summary>
        public int ShotSerial { get; private set; }
        public int ShotsLaunched { get; private set; }
        public int ShotsCleared { get; private set; }
        public int ShotsBlockedByGeometry { get; private set; }
        public int ShotsExpired { get; private set; }
        /// <summary>Shots that ended inside the registry's hit handler or a lab ClearAll (indistinguishable here; the lab ledger tells which).</summary>
        public int ShotsEnded { get; private set; }
        public int BeatsSkipped { get; private set; }
        /// <summary>Launches refused because the lab hit handler did not own HazardRegistry.HitHandler (must stay 0).</summary>
        public int BlockedLaunches { get; private set; }
        /// <summary>Shots during whose flight an H10 group was hot (must stay 0 with the phase lock on and no operator TRIGGER on H10).</summary>
        public int QuietViolations { get; private set; }
        public int Resets { get; private set; }
        public int LiveShots { get { return live.Count; } }
        public bool WarningActive { get { return warning != null && warning.IsActive; } }
        public Lep003CannonPhase Phase { get { return phase; } }
        public long Tick { get { return tick; } }
        public long LastLaunchTick { get; private set; } = -1;
        /// <summary>Ticks between the Warning start and the launch of the last shot.</summary>
        public long LastWarningTicks { get; private set; }
        public string LastSkipReason { get; private set; } = "";
        public string LastLabAction { get { return lastAction; } }
        public string BlockReason { get { return blockReason; } }
        public int SourceId { get { return GetInstanceID(); } }
        public string SourceName { get { return string.IsNullOrEmpty(pieceId) ? name : pieceId; } }
        public float WarningSeconds { get { return warningSecondsOverride > 0f ? warningSecondsOverride : (hazard != null ? Mathf.Max(0.1f, hazard.warningTime) : 0.9f); } }
        /// <summary>Projectile lifetime cap (s) = max flight distance / speed.</summary>
        public float LifetimeCapSeconds { get { return maxFlightDistance / Mathf.Max(0.1f, projectileSpeed); } }
        /// <summary>Flight phase length (s) = lifetime cap + margin (C-4).</summary>
        public float FlightBudgetSeconds { get { return LifetimeCapSeconds + flightMarginSeconds; } }
        public PulseFloorPiece LockedFloor { get { return ResolveFloor(); } }

        // ---- lifecycle ----------------------------------------------------------------------------------------------

        protected override void OnCourseInitialize() { dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f; }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            Resets++;
            ClearEmitted("reset " + scope);
            Restart();
        }

        protected override void OnCourseActiveChanged(bool active)
        {
            // Disarm: safe now (no warning, no projectile of this cannon). Arm: from tick 0 with the first delay.
            ClearEmitted(active ? "arm" : "disarm");
            Restart();
        }

        void Restart()
        {
            dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            tick = 0;
            beatsThisReset = 0;
            nextMuzzle = 0;
            nextPlanTick = 0;
            if (PieceActive) { phase = Lep003CannonPhase.Idle; phaseEndTick = Ticks(firstDelaySeconds); }
            else { phase = Lep003CannonPhase.Off; phaseEndTick = 0; }
        }

        void OnDisable()
        {
            // Package roots deactivate on deselect AFTER the host disarmed us; this also covers a lab disable or scene unload.
            ClearEmitted("disabled");
            Restart();
        }

        void OnDestroy()
        {
            ClearEmitted("destroyed");
            Unsubscribe();
        }

        long Ticks(float seconds) { return Math.Max(1L, (long)Math.Ceiling(seconds / dt - 1e-4)); }

        // ---- wiring ---------------------------------------------------------------------------------------------------

        bool EnsureWiring()
        {
            if (lab == null) lab = FindAnyObjectByType<HazardLabController>();
            if (lab == null) { blockReason = "no Hazard Lab in the scene (lab-only component)"; return false; }
            if (registry != lab.registry)
            {
                Unsubscribe();
                registry = lab.registry;
            }
            if (registry == null || lab.motor == null || lab.health == null) { blockReason = "Hazard Lab has no registry / motor / health"; return false; }
            if (!subscribed) { registry.HazardFinished += OnHazardFinished; subscribed = true; }
            if (hazard == null || hazard.hazardPrefab == null || hazard.warningPrefab == null)
            { blockReason = "no production hazard definition (CannonCubeHazard) with hazard + warning prefabs"; return false; }
            if (hazard.steering != HazardSteering.Linear) { blockReason = "definition is not Linear"; return false; }
            if (muzzles == null || muzzles.Length == 0) { blockReason = "no muzzle transforms"; return false; }
            blockReason = "";
            return true;
        }

        void Unsubscribe()
        {
            if (subscribed && registry != null) registry.HazardFinished -= OnHazardFinished;
            subscribed = false;
        }

        PulseFloorPiece ResolveFloor()
        {
            if (pulseFloor == null && transform.parent != null) pulseFloor = transform.parent.GetComponentInChildren<PulseFloorPiece>(true);
            return pulseFloor;
        }

        Transform Player { get { return lab != null && lab.motor != null ? lab.motor.transform : null; } }

        // ---- clock ----------------------------------------------------------------------------------------------------

        void FixedUpdate()
        {
            if (!PieceActive || labPaused) return;
            tick++;
            if (phase == Lep003CannonPhase.Flight) WatchQuiet();
            Advance(false);
        }

        /// <summary>Runs every boundary reached at the current tick. <paramref name="step"/>: called by STEP (one boundary only).</summary>
        void Advance(bool step)
        {
            for (int guard = 0; guard < 4; guard++)
            {
                switch (phase)
                {
                    case Lep003CannonPhase.Idle:
                    case Lep003CannonPhase.Cooldown:
                        if (tick < phaseEndTick) return;
                        EnterReady();
                        if (step) return;
                        continue;
                    case Lep003CannonPhase.WaitBeat:
                        if (phaseEndTick < 0)
                        {
                            if (tick < nextPlanTick) return;
                            Plan();
                            if (phaseEndTick < 0) return;
                        }
                        if (tick < phaseEndTick) return;
                        BeginWarning("beat");
                        return;
                    case Lep003CannonPhase.Warning:
                        if (tick < phaseEndTick) return;
                        Fire();
                        return;
                    case Lep003CannonPhase.Flight:
                        if (tick < phaseEndTick) return;
                        EnterCooldown();
                        return;
                    default:
                        return;
                }
            }
        }

        /// <summary>Idle / Cooldown finished: wait for the H10 beat, or begin the Warning now (free-running).</summary>
        void EnterReady()
        {
            if (phaseLock && ResolveFloor() != null)
            {
                phase = Lep003CannonPhase.WaitBeat;
                phaseEndTick = -1;
                nextPlanTick = tick;
                Plan();
            }
            else BeginWarning(phaseLock ? "free-run (no H10 floor found)" : "free-run");
        }

        /// <summary>
        /// C-1..C-4: find the next H10 quiet window that holds the beat offset + the whole Flight budget, and commit the Warning start so the
        /// launch lands at max(window start + δ, now + Warning). The Warning itself may overlap H10's last Active (C-2 allowed).
        /// </summary>
        void Plan()
        {
            var floor = ResolveFloor();
            float W = WarningSeconds, F = FlightBudgetSeconds, d = beatOffsetSeconds;
            float s, L;
            if (floor == null || !floor.TryGetNextQuietWindow(phaseLockHorizonSeconds, out s, out L, F + d))
            {
                nextPlanTick = tick + Ticks(0.5f);   // nothing within the horizon (e.g. an invalid floor): look again shortly
                lastAction = "BEAT: no quiet window ≥ " + (F + d).ToString("0.00", CultureInfo.InvariantCulture) + " s within the horizon";
                return;
            }
            // A window already open (s = 0) started in the past: the Warning must start now and the whole flight still fit.
            float launchIn = s <= 0f ? W : Mathf.Max(s + d, W);
            if (launchIn + F > s + L + 1e-4f)
            {
                nextPlanTick = tick + Math.Max(1L, (long)Math.Floor((s + L) / dt) + 1);   // wait for this window to close, then search again
                return;
            }
            phaseEndTick = tick + (long)Math.Round((launchIn - W) / dt);
            lastAction = "BEAT planned: warning in " + (launchIn - W).ToString("0.00", CultureInfo.InvariantCulture) +
                         " s, launch in " + launchIn.ToString("0.00", CultureInfo.InvariantCulture) + " s, quiet window " +
                         s.ToString("0.00", CultureInfo.InvariantCulture) + "+" + L.ToString("0.00", CultureInfo.InvariantCulture) + " s";
        }

        void BeginWarning(string why)
        {
            beatsThisReset++;
            string skip = GateReason(true);
            if (skip != null) { Skip(skip, false); return; }
            int shot = ShotSerial + 1;   // the serial is taken at launch; the cue names the shot it announces
            float W = WarningSeconds;
            warning = registry.TakeWarning(hazard);
            var cue = cuePoint != null ? cuePoint : transform;
            var up = transform.up;
            var rot = Quaternion.LookRotation(up, Mathf.Abs(Vector3.Dot(up, Vector3.forward)) > 0.99f ? Vector3.right : Vector3.forward);
            var reg = registry;
            var w = warning;
            warningLost = false;
            // The plate never completes on its own clock: this cannon launches (and releases it) on its fixed-step schedule.
            w.Begin(hazard, cue.position + up * 0.03f, rot, W, null, () => this == null || !isActiveAndEnabled, released =>
            {
                if (reg != null) reg.ReleaseWarning(released);
                // Still referenced = released by someone else (e.g. the lab's registry.ClearAll), not by ReleaseWarning(): no un-telegraphed launch.
                if (ReferenceEquals(warning, released)) { warning = null; warningLost = true; }
            });
            w.SetLiveAim(() => PredictedMuzzle(), () => HazardSpawner.AimEnd(PredictedMuzzle(), AimPoint(), true));
            phase = Lep003CannonPhase.Warning;
            phaseEndTick = tick + Ticks(W);
            LastWarningTicks = 0;
            warnStartTick = tick;
            lastAction = "WARN (" + why + "): launch in " + W.ToString("0.00", CultureInfo.InvariantCulture) + " s";
            Raise(new Lep003CannonCue { phase = "Warn", shot = shot, secondsToLaunch = W });
        }
        long warnStartTick;

        void Fire()
        {
            string skip = warningLost ? "telegraph removed by a registry clear before launch" : GateReason(false);
            if (skip == null && phaseLock && ResolveFloor() != null && ResolveFloor().HotGroup >= 0) skip = "H10 group hot at launch (operator TRIGGER/PAUSE on H10?)";
            if (skip != null) { Skip(skip, true); return; }

            var player = Player;
            Vector3 aimPoint = AimPoint();
            var muzzle = muzzles[nextMuzzle % muzzles.Length];
            nextMuzzle++;
            AimPivotAt(aimPoint);
            Vector3 dir = aimPoint - muzzle.position;
            var flight = hazard.LaunchFromMuzzle(muzzle.position, dir, aimPoint, new SpawnOverrides(projectileSpeed, 0f, LifetimeCapSeconds));
            int shot = ++ShotSerial;
            // Same call shape as HazardSpawner.TryFireCannon: body aim offset, and this cannon as the launcher (its own colliders never stop it).
            var h = registry.Launch(hazard, flight, player, 1000f, Vector3.up * aimHeight, transform);
            ReleaseWarning();
            ShotsLaunched++;
            LastLaunchTick = tick;
            LastWarningTicks = tick - warnStartTick;
            quietViolatedThisShot = false;
            phase = Lep003CannonPhase.Flight;
            phaseEndTick = tick + Ticks(FlightBudgetSeconds);
            if (h != null && h.IsActive)
            {
                live.Add(h);
                shotOf[h] = shot;
            }
            lastAction = "FIRE shot " + shot + (h != null && !h.IsActive ? " (ended at launch: muzzle inside cover)" : "");
            Raise(new Lep003CannonCue { phase = "Fire", shot = shot });
            var e = ShotLaunched;
            if (e != null && h != null) e(h, shot);
            if (h != null && !h.IsActive)
            {
                // HazardRegistry.Launch finished it at once (muzzle inside solid cover): never active in physics, no contact.
                ShotsBlockedByGeometry++;
                Raise(new Lep003CannonCue { phase = "End", shot = shot, reason = "blocked at launch" });
            }
        }

        void Skip(string reason, bool hadWarning)
        {
            BeatsSkipped++;
            LastSkipReason = reason;
            if (hadWarning) ReleaseWarning();
            lastAction = "SKIP: " + reason;
            Raise(new Lep003CannonCue { phase = "Skip", shot = ShotSerial + 1, reason = reason });
            EnterCooldown();
        }

        void EnterCooldown()
        {
            phase = Lep003CannonPhase.Cooldown;
            phaseEndTick = tick + Ticks(cooldownSeconds);
        }

        /// <summary>Null = may proceed; else why this beat is skipped.</summary>
        string GateReason(bool atWarningStart)
        {
            if (!EnsureWiring()) return "BLOCKED: " + blockReason;
            if (!lab.HandlerInstalled)
            {
                // ONE policy path: only the lab's handler (→ PlayerHealth.TryHit + lab reaction) may receive this cannon's contacts.
                BlockedLaunches++;
                return "BLOCKED: the Hazard Lab hit handler does not own HazardRegistry.HitHandler" +
                       (string.IsNullOrEmpty(lab.HandlerConflict) ? "" : " (owner " + lab.HandlerConflict + ")");
            }
            if (lab.SelectionBusy) return "lab selection switch running";
            if (skipWhilePlayerDown && lab.reaction != null && lab.reaction.Current != HazardLabReactionController.State.Controlled)
                return "player down (" + lab.reaction.Current + ")";
            if (!PlayerInZone()) return "player outside the zone";
            return null;
        }

        bool PlayerInZone()
        {
            var p = Player;
            if (p == null) return !ZoneGateEffective;
            return InZone(p.position);
        }

        /// <summary>True when the zone gate is on and has a usable frame and size.</summary>
        public bool ZoneGateEffective { get { return zoneGate && zoneFrame != null && zoneSize.x > 0f && zoneSize.z > 0f; } }

        /// <summary>The zone gate's own test for a world feet position (XZ only, height ignored). True when the gate is not effective.
        /// Public so tests check exactly what the gate checks (QA S04/S05 C7).</summary>
        public bool InZone(Vector3 worldFeet)
        {
            if (!ZoneGateEffective) return true;
            var l = zoneFrame.InverseTransformPoint(worldFeet);
            return Mathf.Abs(l.x - zoneCenter.x) <= zoneSize.x * 0.5f && Mathf.Abs(l.z - zoneCenter.z) <= zoneSize.z * 0.5f;
        }

        void WatchQuiet()
        {
            if (!phaseLock || live.Count == 0 || quietViolatedThisShot) return;
            var floor = ResolveFloor();
            if (floor != null && floor.HotGroup >= 0) { quietViolatedThisShot = true; QuietViolations++; }
        }

        // ---- aim ------------------------------------------------------------------------------------------------------

        Vector3 AimPoint()
        {
            var p = Player;
            return p != null ? p.position + Vector3.up * aimHeight : transform.position + transform.forward * 5f + Vector3.up * aimHeight;
        }

        Vector3 PredictedMuzzle()
        {
            if (muzzles == null || muzzles.Length == 0) return transform.position;
            var m = muzzles[nextMuzzle % muzzles.Length];
            return m != null ? m.position : transform.position;
        }

        void AimPivotAt(Vector3 target)
        {
            if (aimPivot == null) return;
            var d = target - aimPivot.position;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-6f) return;
            aimPivot.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        }

        void Update()
        {
            if (phase == Lep003CannonPhase.Warning && Player != null) AimPivotAt(AimPoint());
        }

        // ---- emitted objects --------------------------------------------------------------------------------------------

        void OnHazardFinished(Hazard h)
        {
            int shot;
            if (h == null || !shotOf.TryGetValue(h, out shot)) return;
            shotOf.Remove(h);
            live.Remove(h);
            string reason;
            if (clearing) { reason = "cleared"; ShotsCleared++; }
            else if (h.BlockedBy != null) { reason = "blocked"; ShotsBlockedByGeometry++; }
            else if (h.Flight != null && h.Flight.IsExpired) { reason = "expired"; ShotsExpired++; }
            else { reason = "ended"; ShotsEnded++; }
            Raise(new Lep003CannonCue { phase = "End", shot = shot, reason = reason });
        }

        void ReleaseWarning()
        {
            var w = warning;
            warning = null;
            if (w != null && w.IsActive) w.Release();   // its callback returns it to the registry pool
        }

        /// <summary>Releases this cannon's warning and finishes every live projectile it launched (no contact, no damage). Idempotent.</summary>
        public void ClearEmitted(string why)
        {
            bool had = warning != null || live.Count > 0;
            ReleaseWarning();
            if (live.Count > 0)
            {
                scratch.Clear();
                scratch.AddRange(live);
                clearing = true;
                try { foreach (var h in scratch) if (h != null && h.IsActive) h.Finish(); }
                finally { clearing = false; }
                foreach (var h in scratch) { if (h != null) shotOf.Remove(h); }
                live.Clear();
            }
            if (had) lastAction = "CLEAR (" + why + ")";
        }

        void Raise(Lep003CannonCue c)
        {
            var h = CueRaised;
            if (h == null) return;
            try { h(c); } catch (Exception e) { Debug.LogException(e, this); }
        }

        // ---- IHazardLabSteppable (design 04 §2.2) ------------------------------------------------------------------------

        public string LabHazardName { get { return "Linear Cannon " + SourceName; } }

        /// <summary>TRIGGER: begin a Warning now (bypasses the H10 beat wait; the launch-time H10 check still applies while the lock is on).</summary>
        public void LabTrigger()
        {
            if (!PieceActive) { lastAction = "TRIGGER refused: cannon disarmed"; return; }
            if (phase == Lep003CannonPhase.Warning || phase == Lep003CannonPhase.Flight) { lastAction = "TRIGGER refused: a shot is in progress"; return; }
            if (!EnsureWiring()) { lastAction = "TRIGGER refused: " + blockReason; return; }
            BeginWarning("TRIGGER");
        }

        /// <summary>PAUSE: freezes this cannon's clock (no new Warning, no launch). A shot already in the air is a production projectile on
        /// scaled time and keeps flying; Reset or disarm removes it.</summary>
        public bool LabPaused
        {
            get { return labPaused; }
            set { if (labPaused != value) { labPaused = value; lastAction = value ? "PAUSE" : "RESUME"; } }
        }

        /// <summary>STEP: (pauses, then) jumps the clock to the next phase boundary and runs it (Idle/Cooldown → beat or Warning,
        /// WaitBeat → Warning, Warning → launch, Flight → Cooldown).</summary>
        public void LabStep()
        {
            if (!PieceActive) { lastAction = "STEP refused: cannon disarmed"; return; }
            labPaused = true;
            var before = phase;
            if (phase == Lep003CannonPhase.WaitBeat && phaseEndTick < 0) { nextPlanTick = tick; Plan(); }
            if (phase == Lep003CannonPhase.WaitBeat && phaseEndTick < 0) { BeginWarning("STEP (no beat planned)"); }
            else
            {
                if (phaseEndTick > tick) tick = phaseEndTick;
                Advance(true);
            }
            lastAction = "STEP " + before + " → " + phase + (lastAction.Length > 0 ? " · " + lastAction : "");
        }

        /// <summary>The cannon has no random element; the seed is stored for the panel only.</summary>
        public int LabSeed { get { return seed; } set { seed = value; lastAction = "SEED " + value + " (no random element)"; } }

        /// <summary>Beats (warnings attempted) since the last reset.</summary>
        public int LabCycleIndex { get { return beatsThisReset; } }

        public string LabPhase
        {
            get
            {
                if (!PieceActive) return "Off";
                if (blockReason.Length > 0 && phase != Lep003CannonPhase.Flight) return phase + " (BLOCKED: " + blockReason + ")";
                switch (phase)
                {
                    case Lep003CannonPhase.WaitBeat: return phaseEndTick < 0 ? "WaitBeat (searching H10 quiet window)" : "WaitBeat (beat planned)";
                    case Lep003CannonPhase.Warning: return "Warning (shot " + (ShotSerial + 1) + ")";
                    case Lep003CannonPhase.Flight: return "Flight (shot " + ShotSerial + ", live " + live.Count + ")";
                    default: return phase.ToString();
                }
            }
        }

        public float LabPhaseRemaining { get { return phaseEndTick > tick ? (phaseEndTick - tick) * dt : 0f; } }

        public string LabStatusLine
        {
            get
            {
                return LabPhase + " · " + LabPhaseRemaining.ToString("0.00", CultureInfo.InvariantCulture) + " s · shots " + ShotsLaunched +
                       " · skipped " + BeatsSkipped + (labPaused ? " · PAUSED" : "") + (phaseLock ? " · H10 lock" : " · free-run") +
                       (QuietViolations > 0 ? " · QUIET VIOLATIONS " + QuietViolations : "");
            }
        }

        // ---- IHazardLabTunable (QA S03 major 4; design 04 §5 X5) ---------------------------------------------------------

        // Safe (TEMP) bounds = S05 report §4. The panel clamps; every setter clamps again and validates, and may refuse (old value kept).
        public const float SpeedMin = 8f, SpeedMax = 12f, SpeedStep = 0.5f;
        public const float WarningMin = 0.9f, WarningMax = 2f, WarningStep = 0.1f;   // override; 0 = inherit the definition (0.9 s)
        public const float FirstDelayMin = 1f, FirstDelayMax = 5f, FirstDelayStep = 0.5f;
        public const float CooldownMin = 0.5f, CooldownMax = 5f, CooldownStep = 0.25f;
        public const float BeatOffsetMin = 0.1f, BeatOffsetMax = 0.5f, BeatOffsetStep = 0.05f;
        static readonly string[] OffOn = { "Off", "On" };

        List<LabTuningRow> tuningRows;

        /// <summary>Operator rows for the EXPERIMENTS tab: speed, warning, first delay, cooldown, beat offset, phase lock, zone gate.</summary>
        public IReadOnlyList<LabTuningRow> LabTuningRows
        {
            get
            {
                if (tuningRows != null) return tuningRows;
                tuningRows = new List<LabTuningRow>
                {
                    new LabTuningRow
                    {
                        id = "EXP01.C04.projectileSpeed", label = "Projectile speed", unit = "m/s",
                        min = SpeedMin, max = SpeedMax, step = SpeedStep,
                        get = () => projectileSpeed, set = SetProjectileSpeed,
                        applies = "next shot (a beat already planned is re-planned now)"
                    },
                    new LabTuningRow
                    {
                        id = "EXP01.C03.warningOverride", label = "Warning (0 = definition 0.9 s)", unit = "s",
                        min = 0f, max = WarningMax, step = WarningStep,
                        get = () => warningSecondsOverride, set = SetWarningOverride,
                        applies = "next Warning (a Warning already showing keeps its length)"
                    },
                    new LabTuningRow
                    {
                        id = "EXP01.S05.firstDelay", label = "First delay after arm / Reset", unit = "s",
                        min = FirstDelayMin, max = FirstDelayMax, step = FirstDelayStep,
                        get = () => firstDelaySeconds,
                        set = v => { firstDelaySeconds = Snap(v, FirstDelayMin, FirstDelayMax, FirstDelayStep); Tuned("first delay", firstDelaySeconds, "s"); },
                        applies = "next Reset (R) or arm"
                    },
                    new LabTuningRow
                    {
                        id = "EXP01.S05.cooldown", label = "Cooldown after a flight", unit = "s",
                        min = CooldownMin, max = CooldownMax, step = CooldownStep,
                        get = () => cooldownSeconds,
                        set = v => { cooldownSeconds = Snap(v, CooldownMin, CooldownMax, CooldownStep); Tuned("cooldown", cooldownSeconds, "s"); },
                        applies = "next Cooldown"
                    },
                    new LabTuningRow
                    {
                        id = "EXP01.C06.beatOffset", label = "Beat offset after H10 quiet start", unit = "s",
                        min = BeatOffsetMin, max = BeatOffsetMax, step = BeatOffsetStep,
                        get = () => beatOffsetSeconds, set = SetBeatOffset,
                        applies = "next beat (a beat already planned is re-planned now)"
                    },
                    new LabTuningRow
                    {
                        id = "EXP01.C01.phaseLock", label = "Phase lock to H10 quiet windows", unit = "", options = OffOn,
                        min = 0f, max = 1f, step = 1f,
                        get = () => phaseLock ? 1f : 0f, set = SetPhaseLock,
                        applies = "next beat (Off while waiting: the Warning starts at the next fixed step)"
                    },
                    new LabTuningRow
                    {
                        id = "EXP01.C08.zoneGate", label = "Zone gate (skip beat outside the grid zone)", unit = "", options = OffOn,
                        min = 0f, max = 1f, step = 1f,
                        get = () => zoneGate ? 1f : 0f, set = SetZoneGate,
                        applies = "next Warning start and next launch check"
                    },
                };
                return tuningRows;
            }
        }

        static float Snap(float v, float min, float max, float step)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) v = min;
            v = Mathf.Clamp(v, min, max);
            if (step > 0f) v = Mathf.Clamp(min + Mathf.Round((v - min) / step) * step, min, max);
            return (float)Math.Round(v, 3);
        }

        static bool OnFlag(float v) { return !float.IsNaN(v) && Mathf.RoundToInt(Mathf.Clamp01(v)) == 1; }

        void Tuned(string what, float v, string unit)
        {
            lastAction = "TUNE " + what + " " + v.ToString("0.###", CultureInfo.InvariantCulture) + (unit.Length > 0 ? " " + unit : "");
        }

        /// <summary>With the lock on: refuses a combination whose beat offset + flight budget cannot fit the H10 quiet window
        /// (the cannon would never fire, C-4). Null = acceptable.</summary>
        string QuietWindowRefusal(float speed, float offset)
        {
            if (!phaseLock) return null;
            var floor = ResolveFloor();
            if (floor == null || !floor.IsValid) return null;
            float need = offset + maxFlightDistance / Mathf.Max(0.1f, speed) + flightMarginSeconds;
            float quiet = floor.CycleQuietSeconds;
            if (need <= quiet + 1e-4f) return null;
            return "needs offset + flight " + need.ToString("0.00", CultureInfo.InvariantCulture) + " s > H10 quiet window " +
                   quiet.ToString("0.00", CultureInfo.InvariantCulture) + " s";
        }

        /// <summary>A beat planned with the old timing is dropped and searched again (never a launch that overruns the window).</summary>
        void ReplanIfWaiting()
        {
            if (phase == Lep003CannonPhase.WaitBeat) { phaseEndTick = -1; nextPlanTick = tick; }
        }

        void SetProjectileSpeed(float v)
        {
            float s = Snap(v, SpeedMin, SpeedMax, SpeedStep);
            string refuse = QuietWindowRefusal(s, beatOffsetSeconds);
            if (refuse != null) { lastAction = "TUNE REFUSED speed " + s.ToString("0.0", CultureInfo.InvariantCulture) + " m/s: " + refuse; return; }
            projectileSpeed = s;
            ReplanIfWaiting();
            Tuned("projectile speed", s, "m/s");
        }

        void SetWarningOverride(float v)
        {
            float w;
            if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0.05f) w = 0f;              // inherit the definition
            else if (v < WarningMin) w = warningSecondsOverride > 0f ? 0f : WarningMin;    // step down from 0.9 → inherit; up from 0 → 0.9
            else w = Snap(v, WarningMin, WarningMax, WarningStep);
            warningSecondsOverride = w;
            ReplanIfWaiting();
            lastAction = "TUNE warning " + (w > 0f ? w.ToString("0.0", CultureInfo.InvariantCulture) + " s"
                                                    : "= definition (" + WarningSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s)");
        }

        void SetBeatOffset(float v)
        {
            float d = Snap(v, BeatOffsetMin, BeatOffsetMax, BeatOffsetStep);
            string refuse = QuietWindowRefusal(projectileSpeed, d);
            if (refuse != null) { lastAction = "TUNE REFUSED beat offset " + d.ToString("0.00", CultureInfo.InvariantCulture) + " s: " + refuse; return; }
            beatOffsetSeconds = d;
            ReplanIfWaiting();
            Tuned("beat offset", d, "s");
        }

        void SetPhaseLock(float v)
        {
            bool on = OnFlag(v);
            if (on == phaseLock) return;
            if (on)
            {
                phaseLock = true;
                string refuse = QuietWindowRefusal(projectileSpeed, beatOffsetSeconds);
                if (refuse != null) { phaseLock = false; lastAction = "TUNE REFUSED phase lock On: " + refuse; return; }
            }
            else
            {
                phaseLock = false;
                // Waiting for an H10 beat that no longer applies: end the wait; the free-running Warning starts at the next fixed step.
                if (phase == Lep003CannonPhase.WaitBeat) { phase = Lep003CannonPhase.Cooldown; phaseEndTick = tick; }
            }
            lastAction = "TUNE phase lock " + (phaseLock ? "On" : "Off");
        }

        void SetZoneGate(float v)
        {
            zoneGate = OnFlag(v);
            lastAction = "TUNE zone gate " + (zoneGate ? "On" : "Off") + (zoneGate && zoneFrame == null ? " (no zone frame: no effect)" : "");
        }

        public override string ValidateConfiguration()
        {
            if (hazard == null) return "Linear Cannon: no hazard definition (CannonCubeHazard)";
            if (hazard.steering != HazardSteering.Linear) return "Linear Cannon: definition is not Linear";
            if (hazard.hazardPrefab == null || hazard.warningPrefab == null) return "Linear Cannon: definition lacks hazard/warning prefab";
            if (muzzles == null || muzzles.Length == 0) return "Linear Cannon: no muzzles";
            return null;
        }

        void OnDrawGizmosSelected()
        {
            if (muzzles == null) return;
            Gizmos.color = new Color(1f, 0.85f, 0.15f, 0.9f);
            foreach (var m in muzzles)
            {
                if (m == null) continue;
                Gizmos.DrawWireCube(m.position, Vector3.one * 0.55f);
                Gizmos.DrawLine(m.position, m.position + m.forward * maxFlightDistance);
            }
        }
    }
}
