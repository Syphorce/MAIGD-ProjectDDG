using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using DeathDebt.Experimental.CourseKit.Hazards;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 S05 — QA S04/S05 majors M1 and M2 for the EXP-01 Linear Cannon, in the real CharacterLab EXP-01 Composition
    /// (built by the orchestrator with Lep003Hooks.PlaceLinearCannon). Separate fixture so each fixture stays well under 240 s (QA-003).
    /// <list type="bullet">
    /// <item>C6 (M1): H10 (real Medium) and the cannon BOTH live, preset Protected: one Health deduction and one reaction per cannon hit
    /// and per H10 activation, HP reconciles exactly, and the measured gap between cross-source deductions is logged and asserted ≥ 0.5 s.</item>
    /// <item>C7 (M1): the player stands in protected cells (Exp01CannonLane.protectedCells) while the cannon fires real shots: 0 hits,
    /// every shot ends on a cover collider.</item>
    /// <item>C8 (M2): every tuning row clamps; the quiet-window refusal fires for speed, beat offset and lock On.</item>
    /// <item>C9 (M2): tuning changes while waiting for a beat (re-plan), during a Warning and during a Flight: the current shot keeps
    /// its values, the next shot uses the new ones.</item>
    /// </list>
    /// Test-only runtime changes (never saved) are named in each test.
    /// </summary>
    [Category("LEP003_S05_EXP01")]
    public class Lep003LinearCannonCompositionTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";

        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        CourseHazardLabHost pkg;
        Lep003LinearCannon cannon;
        PulseFloorPiece pf;
        Exp01CannonLane lane;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("Editor only.");
#endif
            lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "CharacterLab Hazard Lab");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            Assert.IsTrue(r.Ready, "ragdoll built");
            lab.traceToConsole = false;
            actor = lab.motor.GetComponent<CourseActor>();
            Assert.IsNotNull(actor, "player CourseActor");
            yield return null;
            pkg = null;
            foreach (var s in HazardLabController.Selectables())
            {
                var h = s as CourseHazardLabHost;
                if (h != null && s.Mode == LabMode.Composition && h.GetComponentInChildren<Lep003LinearCannon>(true) != null) { pkg = h; break; }
            }
            Assert.IsNotNull(pkg, "EXP-01 Composition with a Lep003LinearCannon built into CharacterLab");
            cannon = pkg.GetComponentInChildren<Lep003LinearCannon>(true);
            pf = pkg.GetComponentInChildren<PulseFloorPiece>(true);
            lane = pkg.GetComponentInChildren<Exp01CannonLane>(true);
            Assert.IsNotNull(pf, "H10 PulseFloorPiece in EXP-01 Composition");
            Assert.IsNotNull(lane, "Exp01CannonLane data on the M07 module");
        }

        [TearDown]
        public void Restore() { Time.timeScale = 1f; }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Fixed(int n) { for (int i = 0; i < n; i++) yield return new WaitForFixedUpdate(); }
        static IEnumerator Seconds(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        IEnumerator Until(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        /// <summary>Select EXP-01 Composition, freeze both hazards, set the cannon's lock / zone gate and the lab preset.</summary>
        IEnumerator SelectFrozen(bool phaseLock, bool zoneGate, HazardLabProfile.HitPreset preset)
        {
            Assert.IsTrue(lab.Select(pkg, "S05 M1/M2 test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation\n" + lab.LastIsolationReport);
            yield return Until(() => pkg.LabArmed, 5f, "Composition armed at S8");
            cannon.LabPaused = true;
            pf.LabPaused = true;
            cannon.phaseLock = phaseLock;   // TEST-ONLY runtime change
            cannon.zoneGate = zoneGate;     // TEST-ONLY runtime change
            lab.SetPreset(preset);
            yield return Frames(2);
            Assert.IsTrue(lab.HandlerInstalled, "lab hit handler owns the registry slot");
        }

        /// <summary>Both clocks running from the same instant (host re-arm = CourseReset + CourseSetActive on both pieces).</summary>
        IEnumerator RunBoth()
        {
            cannon.LabPaused = false;
            pf.LabPaused = false;
            pkg.SetLabArmed(true);
            yield return Fixed(1);
            Assert.IsTrue(pf.IsValid, "H10 valid: " + pf.InvalidReason);
        }

        // ---- geometry helpers --------------------------------------------------------------------------------------------

        const float CapsuleRadius = 0.35f;

        /// <summary>
        /// Mirror of the production flight up to the moment of contact: from EACH muzzle (as it will be turned toward the target), a box
        /// of the projectile's own geometry half extents (definition size / 2 + Hazard.GeometrySkin = 0.295 m), oriented along the flight,
        /// swept against the registry's blocking layers with Hazard.Blocks' exclusions (triggers, the firing cannon, the player,
        /// HazardPassThrough, other hazards) until it would touch a 0.35 m capsule at the target. A thin centre ray is NOT enough: the
        /// 0.59 m box is what Hazard.Update sweeps (QA S04/S05 C6 root cause, see the S05 handoff).
        /// </summary>
        bool LineClear(Vector3 feet)
        {
            var root = cannon.transform;
            var pivot = cannon.aimPivot != null ? cannon.aimPivot : root;
            var flat = feet - pivot.position; flat.y = 0f;
            if (flat.sqrMagnitude < 1e-4f) return false;
            var look = Quaternion.LookRotation(flat.normalized, Vector3.up);
            float half = cannon.hazard.size * 0.5f + Hazard.GeometrySkin;
            int mask = lab.registry.geometryBlocksHazards ? lab.registry.blockingLayers.value : 0;
            if (mask == 0) return true;   // legacy pass-through registry: geometry never stops a shot
            foreach (var m in cannon.muzzles)
            {
                var from = pivot.position + look * Vector3.Scale(pivot.InverseTransformPoint(m.position), pivot.lossyScale);
                var to = new Vector3(feet.x, from.y, feet.z);
                var dir = to - from;
                float dist = dir.magnitude - (half + CapsuleRadius);   // contact: box face meets the capsule side
                if (dist <= 0f) continue;
                foreach (var h in Physics.BoxCastAll(from, Vector3.one * half, dir.normalized, Quaternion.LookRotation(dir), dist, mask, QueryTriggerInteraction.Ignore))
                {
                    var c = h.collider;
                    if (c == null || c.isTrigger) continue;
                    var t = c.transform;
                    if (t.IsChildOf(root) || t.IsChildOf(lab.motor.transform) || c.GetComponentInParent<HazardPassThrough>() != null ||
                        c.GetComponentInParent<Hazard>() != null) continue;
                    return false;
                }
            }
            return true;
        }

        struct Exposed { public Vector3 feet; public int row, col; }

        /// <summary>
        /// Standing points on H10 tiles (not protected cells) that a real shot from BOTH barrels can reach: sampled every 0.25 m within
        /// ±0.5 m of each tile centre (the capsule stays inside its own tile), capsule clear of solid geometry.
        /// </summary>
        List<Exposed> ExposedPoints()
        {
            var prot = new HashSet<string>(lane.protectedCells);
            var list = new List<Exposed>();
            var overlap = new Collider[32];
            for (int row = 0; row < pf.Grid.Rows; row++)
                for (int col = 0; col < pf.Grid.Columns; col++)
                {
                    if (pf.GroupAt(row, col) < 0 || prot.Contains(PulseFloorGrid.CellName(row, col))) continue;
                    var centre = pf.CellCenterWorld(row, col);
                    for (float dx = -0.5f; dx <= 0.501f; dx += 0.25f)
                        for (float dz = -0.5f; dz <= 0.501f; dz += 0.25f)
                        {
                            var p = centre + pf.transform.rotation * new Vector3(dx, 0f, dz);
                            int n = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * (CapsuleRadius + 0.05f), p + Vector3.up * (2f - CapsuleRadius),
                                                                   CapsuleRadius, overlap, ~0, QueryTriggerInteraction.Ignore);
                            bool blocked = false;
                            for (int i = 0; i < n && !blocked; i++) blocked = !overlap[i].transform.IsChildOf(lab.motor.transform);
                            if (blocked || !cannon.InZone(p) || !LineClear(p)) continue;
                            list.Add(new Exposed { feet = p, row = row, col = col });
                        }
                }
            return list;
        }

        bool StandingOn(Exposed e, Vector3 feet) { return new Vector2(feet.x - e.feet.x, feet.z - e.feet.z).magnitude <= 0.3f; }

        void TeleportTo(Vector3 feet)
        {
            var toCannon = cannon.transform.position - feet; toCannon.y = 0f;
            lab.motor.Teleport(feet, toCannon.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toCannon.normalized).eulerAngles.y : 0f);
        }

        float FlightSpeed(Hazard h, Vector3 start)
        {
            if (h == null || h.Flight == null || h.Flight.Age < 0.03f) return float.NaN;
            var d = h.Flight.Position - start; d.y = 0f;
            return d.magnitude / h.Flight.Age;
        }

        // =====================================================================================================================
        // M1-a: H10 (real Medium) + cannon both live
        // =====================================================================================================================

        struct Deduction { public double t; public int amount; public bool fromCannon; public int hot; public int startsBefore; }

        [UnityTest, Timeout(150000)]
        public IEnumerator C6_H10MediumAndCannonLive_OneEffectPerEvent_HpReconciles_GapMeasured()
        {
            yield return Load();
            yield return SelectFrozen(true, true, HazardLabProfile.HitPreset.Protected);   // lock + zone gate ON (shipping config), not Immune
            var exposed = ExposedPoints();
            {
                var cells = new HashSet<string>();
                Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
                foreach (var e in exposed) { cells.Add(PulseFloorGrid.CellName(e.row, e.col)); lo = Vector3.Min(lo, e.feet); hi = Vector3.Max(hi, e.feet); }
                string reach = "[S05 M1 reach] standing points a real 0.59 m shot reaches from both barrels: " + exposed.Count +
                               (exposed.Count > 0 ? " in cells " + string.Join(",", new List<string>(cells).ToArray()) + ", world x " +
                                lo.x.ToString("0.00", CultureInfo.InvariantCulture) + ".." + hi.x.ToString("0.00", CultureInfo.InvariantCulture) + " z " +
                                lo.z.ToString("0.00", CultureInfo.InvariantCulture) + ".." + hi.z.ToString("0.00", CultureInfo.InvariantCulture) : "");
                TestContext.WriteLine(reach);
                Debug.Log(reach);
            }
            // If this fails it is an EXP-01 LAYOUT finding (not a cannon or test fault): with the real projectile box, no standing point on
            // the H10 grid can be hit from both barrels, i.e. the cannon cannot threaten the atrium (escalate to S04 / HCD, B-7).
            Assert.Greater(exposed.Count, 0, "EXP-01 layout: at least one standing point on the H10 grid is reachable by a real shot from both barrels");

            string cannonCause = cannon.hazard.displayName;
            int cannonDamage = lab.health.DamageFor(cannon.hazard);
            string h10Source = pf.SourceName;
            int hp0 = lab.health.Current, acc0 = lab.Accepted, starts0 = r.RagdollStarts, dmgCourse0 = actor.DamageDealt;
            var deductions = new List<Deduction>();
            var h10Damaging = new List<ImpactDecision>();
            var h10Keys = new HashSet<string>();
            int h10Rehits = 0, otherDamaged = 0;
            var reactionFailures = new List<string>();
            var pending = new List<KeyValuePair<Deduction, float>>();   // per-event reaction check after 0.4 s
            // Hot/quiet transitions, to place each cannon contact inside its quiet window (measured; replaces the derived 0.76 s).
            double lastQuietStart = -1, pendingNextHotFor = -1;
            var contactNotes = new List<string>();
            bool wasHot = false;

            System.Action<int, string> onDamaged = (amount, cause) =>
            {
                bool c = cause == cannonCause, h = cause != null && cause.StartsWith("Course: " + h10Source);
                if (!c && !h) { otherDamaged++; return; }
                var d = new Deduction { t = Time.timeAsDouble, amount = amount, fromCannon = c, hot = pf.HotGroup, startsBefore = r.RagdollStarts };
                deductions.Add(d);
                pending.Add(new KeyValuePair<Deduction, float>(d, Time.time + 0.4f));
                if (c)
                {
                    contactNotes.Add("cannon contact " + (lastQuietStart >= 0 ? (d.t - lastQuietStart).ToString("0.00", CultureInfo.InvariantCulture) : "?") +
                                     " s after the H10 quiet window opened (hot group at contact " + d.hot + ")");
                    pendingNextHotFor = d.t;
                }
            };
            System.Action<CourseImpact, ImpactDecision> onImpacted = (i, d) =>
            {
                if (d.ignored || i.source != h10Source) return;
                if (d.damage > 0) { h10Damaging.Add(d); h10Keys.Add(i.hitKey.ToString()); }
                else h10Rehits++;
            };
            lab.health.Damaged += onDamaged;
            actor.Impacted += onImpacted;
            try
            {
                yield return RunBoth();
                // Phase 1: stand on an exposed point until H10 hits once. Phase 2: wait for a cannon hit on an exposed point; while
                // its tile is about to heat up, park on any tile that stays safe and come back when the exposed tile is safe again
                // (the cannon launches only in quiet windows, when every tile is safe). Stop when both happened (HP ≥ 40 of 100).
                var spot = exposed[0];
                TeleportTo(spot.feet);
                int cooldownTicks = 0;
                float t0 = Time.time;
                while (Time.time - t0 < 45f)
                {
                    yield return new WaitForFixedUpdate();
                    bool hot = pf.HotGroup >= 0;
                    if (wasHot && !hot) lastQuietStart = Time.timeAsDouble;
                    if (!wasHot && hot && pendingNextHotFor >= 0)
                    {
                        contactNotes.Add("next H10 Warning " + (Time.timeAsDouble - pendingNextHotFor).ToString("0.00", CultureInfo.InvariantCulture) + " s after contact");
                        pendingNextHotFor = -1;
                    }
                    wasHot = hot;

                    // per-event reaction checks
                    for (int i = pending.Count - 1; i >= 0; i--)
                    {
                        if (Time.time < pending[i].Value) continue;
                        var d = pending[i].Key;
                        bool overlapped = false;
                        foreach (var o in deductions) if (o.t > d.t && o.t <= d.t + 0.4) overlapped = true;
                        int got = r.RagdollStarts - d.startsBefore;
                        if (!overlapped && got != 1)
                            reactionFailures.Add((d.fromCannon ? "cannon" : "H10") + " deduction at t=" + d.t.ToString("0.00", CultureInfo.InvariantCulture) + " gave " + got + " reactions");
                        pending.RemoveAt(i);
                    }

                    bool gotH10 = h10Damaging.Count > 0, gotCannon = CountCannon(deductions) > 0;
                    if (gotH10 && gotCannon && pending.Count == 0) break;
                    if (cooldownTicks > 0) { cooldownTicks--; continue; }
                    if (r.Current != S.Controlled || cannon.LiveShots > 0) continue;

                    Vector3 feet = lab.motor.transform.position;
                    int row, col;
                    bool onTile = pf.TryCellAtWorld(feet, out row, out col) && pf.GroupAt(row, col) >= 0;
                    if (!gotH10)
                    {
                        // phase 1: keep standing on the chosen exposed point (its tile's group Active will hit once)
                        if (!StandingOn(spot, feet)) { TeleportTo(spot.feet); cooldownTicks = 5; }
                    }
                    else
                    {
                        bool onExposedSafe = false;
                        foreach (var e in exposed) if (StandingOn(e, feet) && pf.IsCellSafeFor(e.row, e.col, 1.2f)) { onExposedSafe = true; break; }
                        if (onExposedSafe) continue;
                        bool moved = false;
                        foreach (var e in exposed)
                            if (pf.IsCellSafeFor(e.row, e.col, 3f)) { TeleportTo(e.feet); cooldownTicks = 5; moved = true; break; }
                        if (moved) continue;
                        // no exposed point is safe right now: park on the nearest tile centre that stays safe (or stay if already safe)
                        if (onTile && pf.IsCellSafeFor(row, col, 1.2f)) continue;
                        float best = float.MaxValue; Vector3 park = feet; bool found = false;
                        for (int rr = 0; rr < pf.Grid.Rows; rr++)
                            for (int cc = 0; cc < pf.Grid.Columns; cc++)
                            {
                                if (pf.GroupAt(rr, cc) < 0 || !pf.IsCellSafeFor(rr, cc, 3f)) continue;
                                var p = pf.CellCenterWorld(rr, cc);
                                float dd = (p - feet).sqrMagnitude;
                                if (dd < best) { best = dd; park = p; found = true; }
                            }
                        if (found) { TeleportTo(park); cooldownTicks = 5; }
                    }
                }
                yield return Seconds(0.5f);
            }
            finally
            {
                lab.health.Damaged -= onDamaged;
                actor.Impacted -= onImpacted;
            }

            int cannonHits = CountCannon(deductions), h10Hits = deductions.Count - cannonHits;
            int h10Hp = 0; foreach (var d in h10Damaging) h10Hp += d.damage;
            double minGap = double.PositiveInfinity;
            foreach (var a in deductions) foreach (var b in deductions)
                if (a.fromCannon && !b.fromCannon) minGap = System.Math.Min(minGap, System.Math.Abs(a.t - b.t));
            string log = "[S05 M1] cannon hits " + cannonHits + " (" + cannonDamage + " HP each), H10 Medium hits " + h10Hits + " (" + h10Hp +
                         " HP), H10 rehits (push only) " + h10Rehits + ", measured nearest cross-source deduction gap " +
                         (double.IsInfinity(minGap) ? "n/a" : minGap.ToString("0.000", CultureInfo.InvariantCulture) + " s") + "; " + string.Join("; ", contactNotes);
            TestContext.WriteLine(log);
            Debug.Log(log);

            Assert.GreaterOrEqual(cannonHits, 1, "a cannon shot hit the live player (" + cannon.LastLabAction + ", skipped " + cannon.BeatsSkipped + ": " + cannon.LastSkipReason + ")");
            Assert.GreaterOrEqual(h10Hits, 1, "an H10 Medium activation hit the player");
            Assert.AreEqual(0, otherDamaged, "no Health deduction from any other source");
            // per projectile: one deduction, one lab acceptance, the production damage
            Assert.AreEqual(cannonHits, lab.Accepted - acc0, "one lab acceptance per cannon deduction (no double-count)");
            foreach (var d in deductions) if (d.fromCannon) Assert.AreEqual(cannonDamage, d.amount, "cannon deduction = production damage");
            Assert.LessOrEqual(cannonHits, cannon.ShotsEnded, "never more cannon deductions than shots that ended on the handler");
            // per H10 activation: one deduction, unique keys
            Assert.AreEqual(h10Damaging.Count, h10Hits, "one Health deduction per H10 damaging effect");
            Assert.AreEqual(h10Damaging.Count, h10Keys.Count, "each H10 activation key took effect once");
            Assert.AreEqual(h10Hp, actor.DamageDealt - dmgCourse0, "CourseActor damage = H10 only (the cannon never enters the course path)");
            // reactions: exactly one per deduction (checked per event, 0.4 s after it)
            Assert.IsEmpty(reactionFailures, string.Join("; ", reactionFailures));
            // HP reconciles exactly
            Assert.IsFalse(lab.health.IsDefeated, "not defeated");
            Assert.AreEqual(cannonHits * cannonDamage + h10Hp, hp0 - lab.health.Current, "total HP lost = cannon hits × cannon damage + H10 Medium damage");
            // timing: cannon contacts inside a quiet window; cross-source deductions never within the 0.5 s protection window
            foreach (var d in deductions) if (d.fromCannon) Assert.AreEqual(-1, d.hot, "cannon contact while no H10 group was hot");
            Assert.GreaterOrEqual(minGap, 0.5, "measured gap between an H10 deduction and a cannon deduction ≥ 0.5 s (AC-EXP-03)");
            Assert.AreEqual(0, cannon.QuietViolations, "cannon's own quiet-window monitor");
            Assert.AreEqual(0, pf.Sr2Violations, "never two hot H10 groups");
        }

        static int CountCannon(List<Deduction> list) { int n = 0; foreach (var d in list) if (d.fromCannon) n++; return n; }

        // =====================================================================================================================
        // M1-b: cover against real shots
        // =====================================================================================================================

        [UnityTest, Timeout(120000)]
        public IEnumerator C7_PlayerInProtectedCells_RealShots_ZeroHits_BlockedByCover()
        {
            yield return Load();
            // H10 paused (no floor hits on the protected tile); cannon TRIGGER/STEP driven (phase lock off: TEST-ONLY); zone gate ON.
            yield return SelectFrozen(false, true, HazardLabProfile.HitPreset.Protected);
            Assert.IsTrue(lane.protectedCells.Length > 0, "protected cells listed by EXP-01");
            var cover = new HashSet<Collider>(lane.cover);
            var blockers = new List<string>();
            // Protection is cover pylons/baffle AND the module's own walls (e.g. M07.W.Left.N "keeps the exit landing out of the cannon's
            // reach"): both are M07 geometry. Anything else (the player, a lab prop, nothing) fails.
            System.Action<Hazard> onBlocked = h =>
            {
                var b = h.BlockedBy;
                if (b == null) { blockers.Add("(none) [OTHER]"); return; }
                bool isCover = cover.Contains(b);
                bool isModule = !isCover && b.transform.IsChildOf(lane.transform) && b.name.StartsWith("M07.");
                blockers.Add(b.name + (isCover ? " [cover]" : isModule ? " [module wall]" : " [OTHER]"));
            };
            lab.registry.HazardBlocked += onBlocked;
            int hp0 = lab.health.Current, ded0 = lab.HealthDeductions, acc0 = lab.Accepted;
            int blocked0 = cannon.ShotsBlockedByGeometry, ended0 = cannon.ShotsEnded, launched0 = cannon.ShotsLaunched;
            int shots = 0;
            var cells = new List<string>();
            try
            {
                foreach (var cell in lane.protectedCells)
                {
                    if (cells.Count == 2) break;
                    Vector3 local;
                    if (!lane.TryCellCenterLocal(cell, out local)) continue;
                    cells.Add(cell);
                    for (int k = 0; k < 2; k++)
                    {
                        TeleportTo(lane.LocalToWorld(local));
                        yield return Frames(5);
                        yield return Until(() => r.Current == S.Controlled, 3f, "player standing in " + cell);
                        // The gate itself decides whether a beat is skipped: XZ only, in the cannon's zone frame. (The previous check,
                        // lane.InGridZone, is a 3D Bounds with y ∈ [0, 2.5] and rejects feet resting a few mm below the floor top.)
                        var feetNow = lab.motor.transform.position;
                        var laneLocal = lane.transform.InverseTransformPoint(feetNow);
                        Assert.IsTrue(Mathf.Abs(laneLocal.x - lane.gridZoneCenterLocal.x) <= lane.gridZoneSizeLocal.x * 0.5f &&
                                      Mathf.Abs(laneLocal.z - lane.gridZoneCenterLocal.z) <= lane.gridZoneSizeLocal.z * 0.5f,
                                      cell + " inside the lane's grid zone (XZ), local " + laneLocal);
                        Assert.IsTrue(cannon.ZoneGateEffective, "zone gate ON with a frame (shipping config)");
                        Assert.IsTrue(cannon.InZone(feetNow), cell + " inside the cannon's own zone gate (the shot is not skipped), feet " + feetNow);
                        if (cannon.Phase == Lep003CannonPhase.Flight) cannon.LabStep();   // Flight budget frozen by the pause → Cooldown
                        int before = cannon.ShotsLaunched;
                        cannon.LabTrigger();
                        Assert.AreEqual(Lep003CannonPhase.Warning, cannon.Phase, "TRIGGER: " + cannon.LastLabAction);
                        cannon.LabPaused = false;
                        yield return Until(() => cannon.ShotsLaunched == before + 1, cannon.WarningSeconds + 2f, "launch at " + cell);
                        cannon.LabPaused = true;
                        shots++;
                        yield return Until(() => cannon.LiveShots == 0, 5f, "shot ended");
                        yield return Seconds(0.2f);
                    }
                }
            }
            finally { lab.registry.HazardBlocked -= onBlocked; }

            TestContext.WriteLine("[S05 M1 cover] cells " + string.Join(",", cells) + " · blockers: " + string.Join(", ", blockers));
            Assert.GreaterOrEqual(shots, 3, "several real shots fired");
            Assert.AreEqual(shots, cannon.ShotsLaunched - launched0, "every TRIGGER launched (none skipped)");
            Assert.AreEqual(shots, cannon.ShotsBlockedByGeometry - blocked0, "every shot ended on geometry: " + string.Join(", ", blockers));
            Assert.AreEqual(0, cannon.ShotsEnded - ended0, "no shot ended on the player");
            foreach (var b in blockers) StringAssert.DoesNotEndWith("[OTHER]", b, "the blocker is EXP-01 cover or M07 module geometry");
            int coverStops = 0; foreach (var b in blockers) if (b.EndsWith("[cover]")) coverStops++;
            Assert.Greater(coverStops, 0, "the protected cells are shielded by the cover pieces themselves (at least one stop on cover)");
            Assert.AreEqual(0, lab.Accepted - acc0, "no accepted contact");
            Assert.AreEqual(0, lab.HealthDeductions - ded0, "no Health deduction");
            Assert.AreEqual(hp0, lab.health.Current, "HP unchanged");
        }

        // =====================================================================================================================
        // M2-a: tuning rows clamp; quiet-window refusal
        // =====================================================================================================================

        LabTuningRow Row(string id)
        {
            foreach (var row in cannon.LabTuningRows) if (row.id == id) return row;
            Assert.Fail("tuning row " + id);
            return null;
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator C8_TuningRows_ClampEveryRow_RefuseImpossibleQuietWindow()
        {
            yield return Load();
            yield return SelectFrozen(true, true, HazardLabProfile.HitPreset.Immune);
            Assert.AreEqual(7, cannon.LabTuningRows.Count, "seven operator rows");

            foreach (var row in cannon.LabTuningRows)
            {
                float keep = row.get();
                Assert.LessOrEqual(row.min, row.max, row.id + " bounds");
                row.set(row.max + 100f);
                Assert.That(row.get(), Is.InRange(row.min, row.max), row.id + " clamps above");
                Assert.AreEqual(row.max, row.get(), 1e-4f, row.id + " clamps to max");
                row.set(row.min - 100f);
                Assert.That(row.get(), Is.InRange(row.min, row.max), row.id + " clamps below");
                Assert.AreEqual(row.min, row.get(), 1e-4f, row.id + " clamps to min");
                row.set(float.NaN);
                Assert.That(row.get(), Is.InRange(row.min, row.max), row.id + " NaN rejected");
                if (row.options != null)
                {
                    row.set(0.7f);
                    Assert.AreEqual(1f, row.get(), row.id + " enum rounds to an option index");
                }
                else if (row.id != "EXP01.C03.warningOverride")
                {
                    row.set(row.min + row.step * 1.4f);
                    float k = (row.get() - row.min) / row.step;
                    Assert.AreEqual(Mathf.Round(k), k, 1e-3f, row.id + " snaps to its step");
                }
                else
                {
                    row.set(0.5f);   // between 0 (inherit) and 0.9 from 0 → 0.9
                    Assert.AreEqual(0.9f, row.get(), 1e-4f, "warning: from inherit, a value below 0.9 snaps up to 0.9");
                    row.set(0.8f);   // from 0.9 → inherit
                    Assert.AreEqual(0f, row.get(), 1e-4f, "warning: below 0.9 from 0.9 returns to inherit (0)");
                }
                row.set(keep);
                Assert.AreEqual(keep, row.get(), 1e-4f, row.id + " restored");
            }

            // Refusal: make speed 9 fit the H10 quiet window and speed 8 not (TEST-ONLY maxFlightDistance), lock ON.
            var speed = Row("EXP01.C04.projectileSpeed");
            var offset = Row("EXP01.C06.beatOffset");
            var lockRow = Row("EXP01.C01.phaseLock");
            speed.set(9f); offset.set(0.2f); lockRow.set(1f);
            Assert.AreEqual(9f, speed.get(), 1e-4f);
            float Q = pf.CycleQuietSeconds;
            Assume.That(Q > 1.5f && Q < 6f, "H10 quiet window in the range this check is built for: " + Q);
            float keepDist = cannon.maxFlightDistance;
            try
            {
                cannon.maxFlightDistance = 8.5f * (Q - 0.2f - cannon.flightMarginSeconds);   // D/9 + 0.6 ≤ Q < D/8 + 0.6
                speed.set(8f);
                Assert.AreEqual(9f, speed.get(), 1e-4f, "speed 8 refused (offset + flight > quiet window)");
                StringAssert.Contains("REFUSED", cannon.LastLabAction, "refusal reported");
                speed.set(10f);
                Assert.AreEqual(10f, speed.get(), 1e-4f, "speed 10 accepted (shorter flight)");
                speed.set(9f);
                offset.set(0.5f);
                Assert.AreEqual(0.2f, offset.get(), 1e-4f, "beat offset 0.5 refused at speed 9");
                StringAssert.Contains("REFUSED", cannon.LastLabAction, "refusal reported");
                lockRow.set(0f);
                speed.set(8f);
                Assert.AreEqual(8f, speed.get(), 1e-4f, "with the lock Off, speed 8 is allowed");
                lockRow.set(1f);
                Assert.AreEqual(0f, lockRow.get(), "lock On refused while speed 8 cannot fit the window");
                StringAssert.Contains("REFUSED phase lock On", cannon.LastLabAction);
            }
            finally
            {
                cannon.maxFlightDistance = keepDist;
                lockRow.set(0f); speed.set(9f); offset.set(0.2f); lockRow.set(1f);
            }
            Assert.AreEqual(1f, lockRow.get(), "restored: lock On");
        }

        // =====================================================================================================================
        // M2-b: tuning changes mid-state
        // =====================================================================================================================

        [UnityTest, Timeout(150000)]
        public IEnumerator C9_TuningChange_WhileWaitingForBeat_DuringWarning_DuringFlight()
        {
            yield return Load();
            // Lock ON with both hazards live; Immune (no Health interplay); zone gate OFF (TEST-ONLY: the player waits at the start anchor).
            yield return SelectFrozen(true, false, HazardLabProfile.HitPreset.Immune);
            var speed = Row("EXP01.C04.projectileSpeed");
            var warn = Row("EXP01.C03.warningOverride");
            var lockRow = Row("EXP01.C01.phaseLock");
            Hazard lastShot = null; Vector3 lastStart = default(Vector3); int lastHot = -2;
            System.Action<Hazard, int> onShot = (h, n) => { lastShot = h; lastStart = h.Flight.Position; lastHot = pf.HotGroup; };
            cannon.ShotLaunched += onShot;
            try
            {
                yield return RunBoth();

                // (1) re-plan while waiting for a beat
                yield return Until(() => cannon.LabPhase.Contains("beat planned"), 15f, "a beat planned (" + cannon.LabPhase + ")");
                speed.set(10f);
                Assert.AreEqual(10f, speed.get(), 1e-4f, "speed 10 accepted");
                StringAssert.Contains("searching", cannon.LabPhase, "the planned beat was dropped for a re-plan");
                yield return Until(() => cannon.LabPhase.Contains("beat planned") || cannon.Phase == Lep003CannonPhase.Warning, 2f, "re-planned");
                int launched = cannon.ShotsLaunched;
                yield return Until(() => cannon.ShotsLaunched == launched + 1, 20f, "phase-locked launch after the re-plan");
                Assert.AreEqual(-1, lastHot, "re-planned shot launched in an H10 quiet window");
                yield return Frames(3);
                Assert.AreEqual(10f, FlightSpeed(lastShot, lastStart), 0.1f, "the re-planned shot flies at the NEW speed");

                // (2) during a Warning: switch to TRIGGER-driven shots (lock OFF via its row) and change the warning mid-Warning
                cannon.LabPaused = true;
                yield return Until(() => cannon.LiveShots == 0, 5f, "shot over");
                if (cannon.Phase == Lep003CannonPhase.Flight) cannon.LabStep();
                lockRow.set(0f);
                Assert.AreEqual(0f, lockRow.get(), "lock Off");
                pf.LabPaused = true;   // H10 out of the way for the TRIGGER part
                cannon.LabTrigger();
                Assert.AreEqual(Lep003CannonPhase.Warning, cannon.Phase, "TRIGGER: " + cannon.LastLabAction);
                cannon.LabPaused = false;
                yield return Seconds(0.3f);
                Assert.AreEqual(Lep003CannonPhase.Warning, cannon.Phase, "still in the Warning");
                warn.set(1.5f);
                Assert.AreEqual(1.5f, cannon.WarningSeconds, 1e-4f, "new warning value stored");
                launched = cannon.ShotsLaunched;
                yield return Until(() => cannon.ShotsLaunched == launched + 1, 3f, "launch");
                Assert.AreEqual(0.9f, cannon.LastWarningTicks * Time.fixedDeltaTime, 0.021f, "the CURRENT Warning kept its 0.9 s");

                // (3) during the Flight: change speed; the current shot and its Flight budget are unaffected
                float remaining = cannon.LabPhaseRemaining;
                speed.set(11.5f);
                Assert.AreEqual(11.5f, speed.get(), 1e-4f, "speed 11.5 accepted (lock Off)");
                Assert.AreEqual(remaining, cannon.LabPhaseRemaining, 0.021f, "current Flight budget unchanged by the edit");
                var shot = lastShot; var start = lastStart;
                yield return Frames(3);
                Assert.AreEqual(10f, FlightSpeed(shot, start), 0.1f, "the CURRENT shot keeps its launch speed");

                // next shot: new warning (1.5 s) and new speed (11.5 m/s)
                cannon.LabPaused = true;
                yield return Until(() => cannon.LiveShots == 0, 5f, "shot over");
                cannon.LabStep();   // Flight → Cooldown
                Assert.AreEqual(Lep003CannonPhase.Cooldown, cannon.Phase, cannon.LastLabAction);
                cannon.LabTrigger();
                cannon.LabPaused = false;
                launched = cannon.ShotsLaunched;
                yield return Until(() => cannon.ShotsLaunched == launched + 1, 4f, "next launch");
                Assert.AreEqual(1.5f, cannon.LastWarningTicks * Time.fixedDeltaTime, 0.021f, "the NEXT Warning uses 1.5 s");
                yield return Frames(3);
                Assert.AreEqual(11.5f, FlightSpeed(lastShot, lastStart), 0.1f, "the NEXT shot uses 11.5 m/s");
                cannon.LabPaused = true;
            }
            finally
            {
                cannon.ShotLaunched -= onShot;
                warn.set(0f); speed.set(9f); lockRow.set(1f);
            }
        }
    }
}
