using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif
using DeathDebt.Experimental.CourseKit.Hazards;
using S = DeathDebt.Experimental.HazardLabReactionController.State;

namespace DeathDebt.Experimental.CourseKit.Tests.Lab
{
    /// <summary>
    /// TNC-LEP-003 S04/S05 — EXP-01 Crossfire Atrium on the packages the orchestrator built into CharacterLab
    /// (Exp01CrossfireAtriumBuilder: HazardSolo / ModuleSolo / Composition, SelectionId starting with "EXP-01").
    /// Nothing is built here and nothing is saved. Movement is teleport-walking at Movement_V2 walk speed (6.5 m/s, one step per
    /// fixed step) plus gravity; hits go through the real H10 piece → CourseActor → ragdoll / Health path.
    /// <para><b>Cannon independence:</b> the Linear Cannon is owned by the parallel S05 lane. Tests that count H10 effects switch the
    /// placed cannon root off for their duration (a projectile hit would add a second, unrelated consequence). The cover test is
    /// pure geometry (rays from the muzzle samples recorded in <see cref="Exp01CannonLane"/>) and needs no cannon.</para>
    /// <para>Budget (QA-003): 7 tests, ≈ 2 min in total (route test ≤ 2 × 22 s waits for an H10 quiet window).</para>
    /// </summary>
    [Category("LEP003_S04_EXP01")]
    public class Exp01CrossfireAtriumTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        const string H10Source = "H10-EXP01";
        const float Walk = 6.5f;            // Movement_V2 walk speed (m/s)
        const float Radius = 0.35f;         // player capsule radius
        const float Height = 2.0f;          // standing capsule

        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        MovementFeelProfile v2;
        int bodies0;
        readonly List<ImpactDecision> effects = new List<ImpactDecision>();
        readonly List<CourseImpact> effectImpacts = new List<CourseImpact>();

        // ------------------------------------------------------------------------------------------------ fixture

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V2Path);
#else
            Assert.Ignore("Editor only.");
#endif
            Assert.IsNotNull(v2, "Movement_V2 asset (Gate 1)");
            lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "CharacterLab Hazard Lab");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            Assert.IsTrue(r.Ready, "ragdoll built");
            lab.traceToConsole = false;
            actor = lab.motor.GetComponent<CourseActor>();
            Assert.IsNotNull(actor, "player CourseActor");
            effects.Clear(); effectImpacts.Clear();
            actor.Impacted += OnImpacted;
            yield return Frames(3);
            bodies0 = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
        }

        void OnImpacted(CourseImpact i, ImpactDecision d)
        {
            if (!d.ignored && i.source == H10Source) { effects.Add(d); effectImpacts.Add(i); }
        }

        [TearDown]
        public void Unhook()
        {
            if (actor != null) actor.Impacted -= OnImpacted;
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Fixed(int n) { for (int i = 0; i < n; i++) yield return new WaitForFixedUpdate(); }
        static IEnumerator Seconds(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        IEnumerator Until(System.Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        static CourseHazardLabHost Find(LabMode mode)
        {
            foreach (var s in HazardLabController.Selectables())
            {
                var h = s as CourseHazardLabHost;
                if (h != null && s.Mode == mode && s.SelectionId != null && s.SelectionId.StartsWith("EXP-01")) return h;
            }
            return null;
        }

        CourseHazardLabHost Require(LabMode mode)
        {
            var h = Find(mode);
            Assert.IsNotNull(h, "EXP-01 " + mode + " package built into CharacterLab by the orchestrator (Exp01CrossfireAtriumBuilder)");
            return h;
        }

        IEnumerator Select(IHazardLabSelectable s)
        {
            Assert.IsTrue(lab.Select(s, "EXP-01 test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
        }

        IEnumerator SelectArmed(CourseHazardLabHost pkg)
        {
            yield return Select(pkg);
            Assert.IsTrue(lab.LastIsolationPassed, "isolation report\n" + lab.LastIsolationReport);
            yield return Until(() => pkg.LabArmed, 5f, "Composition hazards armed by the lab after the S8 checks");
        }

        IEnumerator AssertClean(string ctx, IHazardLabSelectable expected)
        {
            Assert.IsTrue(lab.LastIsolationPassed, ctx + ": isolation report\n" + lab.LastIsolationReport);
            Assert.AreSame(expected, lab.ActiveSelection, ctx + ": active selection");
            Assert.AreEqual(S.Controlled, r.Current, ctx + ": reaction");
            Assert.IsFalse(r.HasPendingImpact, ctx + ": pending impact");
            Assert.AreEqual(lab.health.Max, lab.health.Current, ctx + ": Health refilled");
            Assert.IsFalse(lab.health.IsDefeated, ctx + ": not defeated");
            Assert.AreEqual(0, lab.registry.ActiveHazards.Count, ctx + ": live hazards");
            Assert.IsTrue(lab.motor.InputEnabled, ctx + ": input");
            Assert.IsFalse(actor.MovementLocked, ctx + ": course movement lock");
            Assert.IsFalse(actor.LabImmune, ctx + ": lab immune flag");
            Assert.AreSame(expected != null ? v2 : lab.BaselineFeel, lab.motor.feel, ctx + ": movement profile");
            int bodies = -1;
            float t = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t < 3f)
            {
                bodies = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
                if (bodies == bodies0) break;
                yield return null;
            }
            Assert.AreEqual(bodies0, bodies, ctx + ": ragdoll rigidbodies back at baseline");
            int dynamic = 0;
            foreach (var p in r.Ragdoll.Parts) if (p.body != null && !p.body.isKinematic) dynamic++;
            Assert.AreEqual(0, dynamic, ctx + ": ragdoll bodies still simulated");
        }

        void SetHealth(int hp)
        {
            int cut = lab.health.Current - hp;
            if (cut > 0) lab.health.ApplyPenaltyDamage(cut, "EXP-01 test setup",
                new DeathDebt.Core.Health.PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = false });
        }

        float DistanceXZ(Vector3 p) { var d = lab.motor.transform.position - p; d.y = 0f; return d.magnitude; }

        /// <summary>The Linear Cannon belongs to the S05 lane; switched off while H10 consequences are counted.</summary>
        static GameObject CannonOff(Exp01CannonLane lane)
        {
            if (lane == null || lane.cannonRoot == null || lane.cannonIsPlaceholder || !lane.cannonRoot.activeSelf) return null;
            lane.cannonRoot.SetActive(false);
            return lane.cannonRoot;
        }

        bool IsPlayer(Collider c)
        {
            return c != null && (c.GetComponentInParent<FirstPersonPlayerMotor>() != null || CourseActor.Find(c) == actor);
        }

        bool GroundAt(Vector3 feet, out float y)
        {
            y = float.NaN;
            var hits = Physics.RaycastAll(feet + Vector3.up * 0.5f, Vector3.down, 1.2f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (var h in hits)
            {
                if (IsPlayer(h.collider) || h.distance >= best) continue;
                best = h.distance; y = h.point.y;
            }
            return !float.IsNaN(y);
        }

        /// <summary>Teleport-walk (one step per fixed step) to a world feet position. Stops early when <paramref name="stop"/> is true.</summary>
        IEnumerator WalkTo(Vector3 target, System.Func<bool> stop = null, float speed = Walk)
        {
            Vector3 p = lab.motor.transform.position;
            p.y = target.y;
            for (int guard = 0; guard < 2000; guard++)
            {
                if (stop != null && stop()) yield break;
                Vector3 d = target - p; d.y = 0f;
                float dist = d.magnitude, step = speed * Time.fixedDeltaTime;
                float yaw = dist > 1e-4f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : lab.motor.transform.eulerAngles.y;
                p = dist <= step ? target : p + d / dist * step;
                lab.motor.Teleport(p, yaw);
                yield return new WaitForFixedUpdate();
                if (dist <= step) yield break;
            }
        }

        // ---- H10 helpers (grid-local geometry identical to PulseFloorPiece's hit slabs) ----

        static void CellsTouched(PulseFloorPiece pf, Vector3 worldFeet, float radius, List<Vector2Int> into)
        {
            var g = pf.Grid;
            Vector3 l = pf.transform.InverseTransformPoint(worldFeet);
            for (int row = 0; row < g.Rows; row++)
                for (int col = 0; col < g.Columns; col++)
                {
                    if (!g.IsTile(row, col)) continue;
                    double cx, cz;
                    g.CellCenter(row, col, out cx, out cz);
                    float h = (float)g.TileSize * 0.5f - pf.seamInset;
                    float dx = Mathf.Max(0f, Mathf.Abs(l.x - (float)cx) - h), dz = Mathf.Max(0f, Mathf.Abs(l.z - (float)cz) - h);
                    if (Mathf.Sqrt(dx * dx + dz * dz) < radius) into.Add(new Vector2Int(col, row));
                }
        }

        static int SlabsOfGroupTouched(PulseFloorPiece pf, int group, Vector3 worldFeet)
        {
            var cells = new List<Vector2Int>();
            CellsTouched(pf, worldFeet, Radius, cells);
            int n = 0;
            foreach (var c in cells) if (pf.GroupAt(c.y, c.x) == group) n++;
            return n;
        }

        static bool PortionSafe(PulseFloorPiece pf, List<Vector3> pts, float seconds)
        {
            var cells = new List<Vector2Int>();
            foreach (var p in pts) CellsTouched(pf, p, Radius + 0.05f, cells);
            foreach (var c in cells) if (!pf.IsCellSafeFor(c.y, c.x, seconds, false)) return false;
            return true;
        }

        /// <summary>Seconds until <paramref name="group"/>'s Active starts (negative once it has started or when unknown).</summary>
        static float SecondsToActive(PulseFloorPiece pf, int group)
        {
            PulseFloorActivation a;
            if (pf.Schedule == null || !pf.Schedule.TryGetActivation(group, out a)) return -1f;
            return (a.ActiveStart - pf.Schedule.Tick) * Time.fixedDeltaTime;
        }

        static int WarningGroup(PulseFloorPiece pf)
        {
            for (int g = 0; g < pf.Grid.GroupCount; g++) if (pf.GroupPhase(g) == PulseFloorPhase.Warning) return g;
            return -1;
        }

        /// <summary>Two tiles of <paramref name="group"/> that share an edge or a corner, with every cell of their 2×2 block a tile
        /// (no pylon at the shared corner), preferring rows A–C (far from the bay window).</summary>
        static bool FindPair(PulseFloorPiece pf, int group, out Vector2Int a, out Vector2Int b)
        {
            var g = pf.Grid;
            int[,] dirs = { { 1, 0 }, { 0, 1 }, { 1, 1 }, { 1, -1 } };
            for (int row = 0; row < g.Rows - 1; row++)
                for (int col = 0; col < g.Columns; col++)
                {
                    if (g.GroupOf(row, col) != group) continue;
                    for (int k = 0; k < 4; k++)
                    {
                        int r2 = row + dirs[k, 0], c2 = col + dirs[k, 1];
                        if (!g.InGrid(r2, c2) || g.GroupOf(r2, c2) != group) continue;
                        int r0 = Mathf.Min(row, r2), r1 = Mathf.Max(row, r2), c0 = Mathf.Min(col, c2), c1 = Mathf.Max(col, c2);
                        bool allTiles = true;
                        for (int rr = r0; rr <= r1; rr++) for (int cc = c0; cc <= c1; cc++) allTiles &= g.IsTile(rr, cc);
                        if (!allTiles) continue;
                        a = new Vector2Int(col, row); b = new Vector2Int(c2, r2);
                        return true;
                    }
                }
            a = b = default(Vector2Int);
            return false;
        }

        static Vector3 CellWorld(PulseFloorPiece pf, Vector2Int c) { return pf.CellCenterWorld(c.y, c.x); }

        /// <summary>First tile of a group in row-major order from row A (x = column, y = row).</summary>
        static Vector2Int FirstCellOf(PulseFloorPiece pf, int group)
        {
            for (int row = 0; row < pf.Grid.Rows; row++)
                for (int col = 0; col < pf.Grid.Columns; col++)
                    if (pf.GroupAt(row, col) == group) return new Vector2Int(col, row);
            Assert.Fail("group G" + (group + 1) + " has no tile");
            return default(Vector2Int);
        }

        static List<Vector3> RoutePoints(Exp01CannonLane lane, Vector3[] route, float step, int from = 0, int to = -1)
        {
            var pts = new List<Vector3>();
            lane.SampleRoute(route, step, pts, from, to);
            return pts;
        }

        static int FirstExitIndex(Vector3[] route, int after)
        {
            for (int i = after + 1; i < route.Length; i++) if (route[i].z >= 13f) return i;
            return route.Length - 1;
        }

        // ------------------------------------------------------------------------------------------------ tests

        [UnityTest]
        public IEnumerator EXP01_01_ModuleSolo_RoutesClear_V2CannotPerch_EntryExit_CheckpointAndFallRespawn()
        {
            yield return Load();
            var pkg = Require(LabMode.ModuleSolo);
            yield return Select(pkg);
            yield return AssertClean("into M07 Module Solo", pkg);
            Assert.Less(DistanceXZ(pkg.startAnchor.position), 0.06f, "at the start anchor (LAB.ANCHOR.BayEntry)");

            var lane = pkg.GetComponentInChildren<Exp01CannonLane>(true);
            Assert.IsNotNull(lane, "M07 carries its lane data");
            Assert.IsNull(pkg.GetComponentInChildren<PulseFloorPiece>(true), "Module Solo has no H10");
            Assert.IsNull(lane.cannonRoot, "Module Solo has no cannon (README C-6)");
            Assert.IsNotNull(pkg.run, "Module Solo has an externally owned CourseRun");
            // D-LAB-06 (QA S04/S05 minor 1): no start zone, so no dwell / countdown movement lock anywhere in M07
            Assert.IsNull(pkg.GetComponentInChildren<CourseStartZone>(true), "M07 has no CourseStartZone");
            Assert.IsNull(pkg.run.startZone, "the run has no start zone");
            // QA S04/S05 minor 2: the CP.01 gate is >= 2.0 m deep along travel, and gate + capsule exceeds the worst frame step
            var cp = pkg.GetComponentInChildren<CourseCheckpoint>(true);
            Assert.IsNotNull(cp, "M07.CP.01");
            var gate = cp.GetComponent<BoxCollider>();
            Assert.IsTrue(gate != null && gate.isTrigger, "CP.01 gate is a trigger box");
            float depth = gate.size.z * Mathf.Abs(gate.transform.lossyScale.z);
            Assert.GreaterOrEqual(depth, 2.0f - 1e-4f, "CP.01 gate depth along travel");
            Assert.Greater(depth + 2f * Radius, 6.5f * 0.333f, "gate + capsule span > 6.5 m/s x 0.333 s frame step");
            Physics.SyncTransforms();
            foreach (float x in new[] { -1.2f, 0f, 1.2f })
                Assert.IsTrue(gate.bounds.Contains(lane.LocalToWorld(new Vector3(x, 1f, 0.5f))), "the gate covers the entry doorway at x " + x);

            // 1) route clearance for the 2.0 m standing capsule + floor under every route point (both routes)
            foreach (var route in new[] { lane.standardRouteLocal, lane.coverRouteLocal })
                foreach (var p in RoutePoints(lane, route, 0.25f))
                {
                    Assert.IsTrue(RecoveryPlacement.CapsuleClear(p, Height, Radius, IsPlayer), "capsule 2.0/0.35 clear at " + p);
                    float y;
                    Assert.IsTrue(GroundAt(p, out y) && Mathf.Abs(y - p.y) <= 0.06f, "floor under " + p + " (hit y " + y + ")");
                }

            // 2) Movement_V2 cannot perch on cover or climb out: reach = jump height + step offset
            float reach = v2.jumpHeight + lab.motor.GetComponent<CharacterController>().stepOffset;
            float baffleTop = 0f;
            foreach (var c in lane.cover)
            {
                Assert.IsNotNull(c, "cover collider");
                if (c.name.StartsWith("M07.COV.BAF")) { baffleTop = c.bounds.max.y; continue; }
                Assert.GreaterOrEqual(c.bounds.max.y, reach + 0.25f, c.name + " top out of reach (reach " + reach + " m)");
            }
            Assert.Greater(baffleTop, 1.2f, "entry baffle found (blocks the shot band)");
            // Rev B: P1 (cell C1) is 5.15 m from the baffle top, inside a sprint jump from it, so the pylons must also beat that reach
            foreach (var c in lane.cover)
                if (!c.name.StartsWith("M07.COV.BAF"))
                    Assert.GreaterOrEqual(c.bounds.max.y, baffleTop + reach + 0.25f, c.name + ": not reachable from the baffle top");
            foreach (var c in lane.GetComponentsInChildren<Collider>(true))
            {
                bool wall = c.name.StartsWith("M07.W.") || c.name.StartsWith("M07.BAY.W") || c.name.StartsWith("M07.BAY.Grille");
                if (wall) Assert.GreaterOrEqual(c.bounds.max.y, baffleTop + reach + 0.25f, c.name + ": not reachable from the baffle top");
            }
            // no single jump clears the floor: last safe landing centre z 2.75 → first safe exit centre z 13.25 (module-local)
            float air = 2f * Mathf.Sqrt(2f * v2.jumpHeight / Mathf.Abs(v2.gravity));
            float longest = Mathf.Max(v2.sprintSpeed, v2.slideMaxSpeed) * air;
            Assert.Less(longest, 13.25f - 2.75f, "a Movement_V2 jump (" + longest + " m) cannot clear the whole pulse floor");

            // 3) entry → exit along the standard route: checkpoint gate, finish zone, corridor onto the exit apron
            var finish = pkg.GetComponentInChildren<CourseFinishZone>(true);
            Assert.IsNotNull(finish, "finish zone");
            int entries0 = finish.PlayerEntries;
            foreach (var w in lane.standardRouteLocal) yield return WalkTo(lane.LocalToWorld(w));
            yield return Fixed(3);
            Assert.Greater(finish.PlayerEntries, entries0, "finish zone reached");
            Assert.IsNotNull(pkg.run.ActiveCheckpoint, "checkpoint active");
            Assert.AreEqual("M07.CP.01", pkg.run.ActiveCheckpoint.pieceId);
            yield return WalkTo(lane.LocalToWorld(new Vector3(0f, 0f, 39.5f)));
            float apronY;
            Assert.IsTrue(GroundAt(lane.LocalToWorld(new Vector3(0f, 0f, 41f)), out apronY) && Mathf.Abs(apronY) < 0.06f,
                          "the exit corridor lands on the permanent exit apron (world z 59; shell owned by the orchestrator)");

            // 4) fall respawn: drop beside the module (void over the catch deck) → module fall zone → back at M07.CP.01
            int falls0 = pkg.run.FallCount;
            lab.motor.Teleport(lane.LocalToWorld(new Vector3(-13.5f, 1f, 4f)), 0f);
            yield return Until(() => pkg.run.FallCount > falls0, 4f, "fall zone M07.FZ.SAFETY caught the fall");
            yield return Fixed(3);
            var respawn = pkg.run.ActiveCheckpoint.RespawnPosition;
            Assert.Less(DistanceXZ(respawn), 0.3f, "respawned at M07.CP.01");
            Assert.Less(Mathf.Abs(lab.motor.transform.position.y - respawn.y), 0.3f, "respawn on the floor");
            // the respawn is free: standing there longer than the 3 s dwell starts no countdown and no movement lock
            Assert.IsTrue(RecoveryPlacement.CapsuleClear(respawn, Height, Radius, IsPlayer), "respawn point capsule-clear");
            yield return Seconds(3.5f);
            Assert.AreEqual(CourseState.Waiting, pkg.run.State, "no race / countdown started at the respawn");
            Assert.IsFalse(actor.MovementLocked, "no course movement lock at the respawn");
            Assert.IsTrue(lab.motor.InputEnabled, "player control at the respawn");

            yield return Select(null);
            yield return AssertClean("Module Solo → Existing Lab Tests", null);
        }

        [UnityTest]
        public IEnumerator EXP01_02_Composition_StandardAndCoverRoutes_ZeroFloorContact_WithFloorRunning()
        {
            yield return Load();
            var pkg = Require(LabMode.Composition);
            yield return SelectArmed(pkg);
            var pf = pkg.GetComponentInChildren<PulseFloorPiece>(true);
            var lane = pkg.GetComponentInChildren<Exp01CannonLane>(true);
            Assert.IsNotNull(pf, "H10 piece");
            Assert.IsNotNull(lane, "lane data");
            Assert.IsTrue(pf.IsValid, "H10 configuration valid: " + pf.InvalidReason);
            Assert.IsTrue(pf.PieceActive, "H10 armed in Composition");
            Assert.AreEqual(-1, pf.GroupAt(2, 0), "pylon P1 = blocked cell C1 (Rev B)");
            Assert.AreEqual(-1, pf.GroupAt(4, 2), "pylon P2 = blocked cell E3");
            for (int g = 0; g < pf.Grid.GroupCount; g++)
                Assert.IsTrue(PulseFloorRoutes.Analyse(pf.Grid, g).Valid, "SR-1a/b for G" + (g + 1));
            var cannon = CannonOff(lane);
            var finish = pkg.GetComponentInChildren<CourseFinishZone>(true);

            int contacts = 0;
            System.Action<PulseFloorHitRecord> rec = h => contacts++;
            pf.HitDecided += rec;
            try
            {
                foreach (var route in new[] { lane.standardRouteLocal, lane.coverRouteLocal })
                {
                    string name = route == lane.coverRouteLocal ? "cover route" : "standard route";
                    lab.motor.Teleport(lane.LocalToWorld(route[0]), 0f);
                    yield return Fixed(2);
                    for (int i = 1; i <= lane.stagingIndex; i++) yield return WalkTo(lane.LocalToWorld(route[i]));
                    int exitIdx = FirstExitIndex(route, lane.stagingIndex);
                    var grid = RoutePoints(lane, route, 0.1f, lane.stagingIndex, exitIdx);
                    float len = 0f;
                    for (int i = lane.stagingIndex; i < exitIdx; i++) len += Vector3.Distance(route[i], route[i + 1]);
                    float need = len / Walk + 0.6f;
                    float t0 = Time.time;
                    while (!PortionSafe(pf, grid, need))
                    {
                        Assert.Less(Time.time - t0, 22f, name + ": no forecast-safe crossing window within 22 s");
                        yield return new WaitForFixedUpdate();
                    }
                    int entries0 = finish.PlayerEntries;
                    for (int i = lane.stagingIndex + 1; i < route.Length; i++) yield return WalkTo(lane.LocalToWorld(route[i]));
                    yield return Fixed(3);
                    Assert.AreEqual(0, contacts, name + ": no H10 contact at all while crossing with the floor running");
                    Assert.Greater(finish.PlayerEntries, entries0, name + ": reached the finish zone");
                }
            }
            finally { pf.HitDecided -= rec; if (cannon != null) cannon.SetActive(true); }
            Assert.AreEqual(0, effects.Count, "no H10 effect on the player");
            Assert.AreEqual(0, pf.Sr2Violations);
        }

        [UnityTest]
        public IEnumerator EXP01_03_Composition_RealCrossingOverTwoTilesOfOneGroup_OneHitPerActivation()
        {
            yield return Load();
            var pkg = Require(LabMode.Composition);
            yield return SelectArmed(pkg);
            var pf = pkg.GetComponentInChildren<PulseFloorPiece>(true);
            var cannon = CannonOff(pkg.GetComponentInChildren<Exp01CannonLane>(true));
            try
            {
                int g = -1;
                Vector2Int a = default(Vector2Int), b = default(Vector2Int);
                yield return Until(() => { g = WarningGroup(pf); return g >= 0 && FindPair(pf, g, out a, out b); }, 15f,
                                   "a group in Warning with two touching tiles");
                Vector3 pa = CellWorld(pf, a), pb = CellWorld(pf, b);
                Assert.GreaterOrEqual(SlabsOfGroupTouched(pf, g, (pa + pb) * 0.5f), 2,
                                      "the crossing passes a seam/corner where the capsule overlaps two slabs of G" + (g + 1));
                lab.motor.Teleport(pa, 0f);   // during Warning: no impact yet
                int e0 = effects.Count, hp0 = lab.health.Current;
                // Start walking so the capsule reaches the shared seam / corner as the Active begins, then carry on to tile b.
                float lead = Vector3.Distance(pa, pb) * 0.5f / Walk;
                yield return Until(() => SecondsToActive(pf, g) <= lead, 3f, "walk start (Active in " + lead.ToString("0.00") + " s)");
                yield return WalkTo(pb, () => effects.Count > e0);   // real crossing; a Medium hit knocks the player down
                yield return Until(() => pf.GroupPhase(g) == PulseFloorPhase.Active || effects.Count > e0, 2f, "G" + (g + 1) + " Active");
                yield return Until(() => pf.GroupPhase(g) != PulseFloorPhase.Active, 3f, "G" + (g + 1) + " Active over");
                yield return Fixed(2);
                Assert.AreEqual(1, effects.Count - e0, "exactly one accepted H10 effect for the activation");
                var key = effectImpacts[e0].hitKey;
                Assert.IsTrue(key.IsValid, "keyed impact (ADR 05 Phase 1)");
                Assert.AreEqual(pf.SourceId, key.source, "key source = this H10 piece");
                Assert.AreEqual(g, key.lane, "key lane = the hot group");
                Assert.Greater(effects[e0].damage, 0, "Medium (TEMP 10 HP) deals damage");
                Assert.AreEqual(hp0 - effects[e0].damage, lab.health.Current, "one Health deduction only");
                Assert.AreEqual(0, pf.Sr2Violations, "never two hot groups");
            }
            finally { if (cannon != null) cannon.SetActive(true); }
        }

        [UnityTest]
        public IEnumerator EXP01_04_Composition_DeselectDuringAnH10Knockdown_NoLeaks_ReselectFresh()
        {
            yield return Load();
            var pkg = Require(LabMode.Composition);
            yield return SelectArmed(pkg);
            var pf = pkg.GetComponentInChildren<PulseFloorPiece>(true);
            CannonOff(pkg.GetComponentInChildren<Exp01CannonLane>(true));
            int g = -1;
            yield return Until(() => (g = WarningGroup(pf)) >= 0, 15f, "a group in Warning");
            lab.motor.Teleport(CellWorld(pf, FirstCellOf(pf, g)), 0f);   // during Warning: the hit comes at Active
            int e0 = effects.Count;
            yield return Until(() => effects.Count > e0, 4f, "H10 hit on the player");
            yield return Until(() => r.Current == S.Ragdolled || r.Current == S.Recovering, 2f, "knocked down by H10 (Medium)");

            yield return Select(null);   // mid-knockdown, H10 possibly still Active
            yield return AssertClean("deselect EXP-01 during an H10 knockdown", null);
            Assert.IsFalse(pkg.IsSelected, "package deselected");
            foreach (var root in pkg.packageRoots) if (root != null) Assert.IsFalse(root.activeInHierarchy, root.name + " inactive");
            Assert.IsFalse(pkg.LabArmed, "hazards disarmed");
            Assert.IsFalse(pf.PieceActive, "H10 disarmed");
            Assert.AreEqual(-1, pf.HotGroup, "no hot group");
            if (pkg.run != null) Assert.IsFalse(pkg.run.Armed || pkg.run.isActiveAndEnabled, "run disarmed and inactive");
            int sent = pf.ImpactsSent;
            yield return Seconds(1.5f);
            Assert.AreEqual(sent, pf.ImpactsSent, "no H10 impact after deselect");

            yield return Select(pkg);
            yield return AssertClean("re-select EXP-01 Composition", pkg);
            yield return Until(() => pkg.LabArmed, 5f, "re-armed");
            Assert.AreEqual(0, pf.LabCycleIndex, "fresh H10 sequence (cycle 0)");
            Assert.AreEqual(-1, pf.HotGroup, "first-cycle delay: nothing hot right after the selection");
            yield return Select(null);
            yield return AssertClean("leave again", null);
        }

        [UnityTest]
        public IEnumerator EXP01_05_Composition_LethalH10Hit_DefeatShown_ThenAutoReset()
        {
            yield return Load();
            var pkg = Require(LabMode.Composition);
            yield return SelectArmed(pkg);
            var pf = pkg.GetComponentInChildren<PulseFloorPiece>(true);
            var cannon = CannonOff(pkg.GetComponentInChildren<Exp01CannonLane>(true));
            try
            {
                SetHealth(5);   // below one Medium hit (TEMP 10 HP)
                int g = -1;
                yield return Until(() => (g = WarningGroup(pf)) >= 0, 15f, "a group in Warning");
                lab.motor.Teleport(CellWorld(pf, FirstCellOf(pf, g)), 0f);
                int resets = lab.AutoResets, defeats = lab.DefeatsInSelection;
                yield return Until(() => r.Current == S.Dead, 5f, "Dead (defeat visible) after a lethal H10 hit");
                Assert.IsTrue(lab.health.IsDefeated);
                Assert.AreEqual(defeats + 1, lab.DefeatsInSelection);
                Assert.IsTrue(lab.AutoResetPending, "Composition schedules the auto-reset (B-5)");
                yield return Until(() => r.Current == S.Controlled && lab.health.Current == lab.health.Max, pkg.defeatAutoResetSeconds + 4f,
                                   "automatic reset (B-5 Composition)");
                Assert.AreEqual(resets + 1, lab.AutoResets);
                Assert.AreSame(pkg, lab.ActiveSelection, "still in EXP-01");
                Assert.Less(DistanceXZ(pkg.startAnchor.position), 0.06f, "back at the start anchor");
                Assert.IsTrue(lab.motor.InputEnabled, "control back");
                Assert.IsTrue(pkg.LabArmed && pf.PieceActive, "H10 still armed after the reset");
                Assert.AreEqual(0, pf.LabCycleIndex, "H10 restarted from cycle 0");
                Assert.AreEqual(-1, pf.HotGroup, "first-cycle delay after the reset: nothing hot");
            }
            finally { if (cannon != null) cannon.SetActive(true); }
        }

        [UnityTest]
        public IEnumerator EXP01_06_Cover_BlocksEveryRayFromTheMuzzleToProtectedCells_NoShotLeavesTheModule()
        {
            yield return Load();
            var pkg = Require(LabMode.Composition);
            yield return Select(pkg);
            var lane = pkg.GetComponentInChildren<Exp01CannonLane>(true);
            Assert.IsNotNull(lane, "lane data");
            Assert.IsNotNull(lane.mount, "mount M07.MNT.C1");
            Assert.IsTrue(lane.protectedCells != null && lane.protectedCells.Length > 0, "protected cells listed");
            // Precondition of every cover claim (QA recheck D3): the lab registry really lets geometry stop shots, and the mirror
            // uses the registry's own layer mask (CharacterLab: Default only), never ~0 (which would flatter the cover).
            Assert.IsNotNull(lab.registry, "lab HazardRegistry");
            Assert.IsTrue(lab.registry.geometryBlocksHazards, "HazardRegistry.geometryBlocksHazards is ON (otherwise no cover exists)");
            Assert.AreNotEqual(0, lab.registry.blockingLayers.value, "registry blocking layers not empty");
            Assert.IsTrue((lab.registry.blockingLayers.value & 1) != 0, "Default layer (all M07 geometry) is a blocking layer");
            Assert.IsTrue(lane.SyncFromRegistry(lab.registry), "lane mask synced from the registry");
            Assert.AreEqual(lab.registry.blockingLayers.value, lane.blockingLayers.value);
            TestContext.WriteLine("[EXP-01 cover] registry geometryBlocksHazards=ON blockingLayers=0x" + lab.registry.blockingLayers.value.ToString("X"));
            Physics.SyncTransforms();

            var heights = new List<float>();
            foreach (float m in new[] { lane.muzzleHeightMin, lane.muzzleHeight, lane.muzzleHeightMax })
                foreach (float o in new[] { -lane.projectileHalfSize, 0f, lane.projectileHalfSize }) heights.Add(m + o);

            // 1) every capsule-centre position of every protected cell, from every muzzle sample, at every band height
            int rays = 0;
            Collider blocker;
            foreach (var cell in lane.protectedCells)
            {
                Vector3 c;
                Assert.IsTrue(lane.TryCellCenterLocal(cell, out c), cell);
                for (float dx = -1f; dx <= 1.001f; dx += 0.25f)
                    for (float dz = -1f; dz <= 1.001f; dz += 0.25f)
                    {
                        Vector3 feet = lane.LocalToWorld(c + new Vector3(dx, 0f, dz));
                        if (!RecoveryPlacement.CapsuleClear(feet, Height, Radius, IsPlayer)) continue;   // a capsule cannot stand there
                        foreach (float h in heights)
                            for (int s = 0; s <= 8; s++)
                            {
                                Vector3 m = lane.MuzzleSampleWorld(s, h);
                                rays++;
                                Assert.IsTrue(lane.IsBlocked(m, new Vector3(feet.x, m.y, feet.z), out blocker),
                                              "protected cell " + cell + ": the ray from muzzle sample " + s + " at " + h.ToString("0.00") +
                                              " m reaches " + feet);
                            }
                        // the real projectile (swept 0.59 m box, Hazard.Blocks rules) from either barrel never reaches the capsule
                        Assert.AreEqual(0, lane.BarrelsReaching(feet), "protected cell " + cell + ": the swept projectile box reaches " + feet);
                    }
            }
            Assert.Greater(rays, 1000, "ray coverage");

            // 2) the cover route is shadowed except its one declared hop; the start pad is shadowed (baffle)
            var route = lane.coverRouteLocal;
            for (int i = 0; i + 1 < route.Length; i++)
            {
                if (i == lane.coverRouteExposedSegment) continue;
                foreach (var p in RoutePoints(lane, route, 0.25f, i, i + 1))
                    Assert.IsTrue(lane.IsShadowed(p, lane.muzzleHeight), "cover route segment " + i + " exposed at " + p);
            }
            for (float x = -3.5f; x <= 3.51f; x += 0.5f)
                for (float z = -3.5f; z <= -0.49f; z += 0.5f)
                    foreach (float h in heights)
                        Assert.IsTrue(lane.IsShadowed(lane.LocalToWorld(new Vector3(x, 0f, z)), h), "entry pad exposed at local (" + x + ", " + z + ") h " + h);

            // 3) THREAT, measured with the real projectile (S05 finding): the geometry box (half 0.295 m, oriented along the flight) is
            //    BoxCast from each real barrel tip (±0.323 m, 0.689 m ahead, 0.775 m high) until it touches a standing capsule, and
            //    anything Hazard.Blocks would stop counts as blocked. The grille must let it through (HazardPassThrough).
            Vector3 ctl;
            Assert.IsTrue(lane.TryCellCenterLocal("C4", out ctl));
            Assert.AreEqual(2, lane.BarrelsReaching(lane.LocalToWorld(ctl)), "control: both barrels reach the centre of C4 through the bay window");
            int total = 0, both = 0, anyBarrel = 0;
            for (float x = -6f; x <= 6.001f; x += 0.5f)
                for (float z = 3f; z <= 13.001f; z += 0.5f)
                {
                    Vector3 feet = lane.LocalToWorld(new Vector3(x, 0f, z));
                    if (!RecoveryPlacement.CapsuleClear(feet, Height, Radius, IsPlayer)) continue;
                    total++;
                    int k = lane.BarrelsReaching(feet);
                    if (k == 2) both++;
                    if (k > 0) anyBarrel++;
                }
            float frac = both / (float)Mathf.Max(1, total);
            TestContext.WriteLine("[EXP-01 threat] swept-box reach over " + total + " standable grid points: both barrels " + both + " (" +
                                  (100f * frac).ToString("0.0") + " %), any barrel " + anyBarrel + " (offline Rev B: 32.7 % / 43.4 %)");
            Assert.That(frac, Is.InRange(0.25f, 0.42f), "the cannon threatens a real share of the floor (Rev B target 25-40 %)");
            var grille = lane.transform.Find("Geometry/M07.BAY.Grille");
            Assert.IsNotNull(grille, "bay grille");
            Assert.IsNotNull(grille.GetComponent<HazardPassThrough>(), "grille never stops a shot");

            // 4) AC-EXP-04: every direction from the muzzle ends on module geometry within 60 m (nothing leaves the module)
            for (int yaw = 0; yaw < 360; yaw += 2)
            {
                Vector3 m = lane.MuzzleSampleWorld(0, lane.muzzleHeight);
                Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                float dist;
                Assert.IsTrue(lane.IsBlocked(m, m + dir * 60f, out blocker, out dist), "a shot at yaw " + yaw + " leaves the module");
                Assert.IsTrue(blocker.transform.IsChildOf(lane.transform), "yaw " + yaw + " stops on " + blocker.name + ", not on M07");
                Assert.LessOrEqual(dist, lane.maxFlightMetres, "flight at yaw " + yaw + " (" + dist.ToString("0.00") + " m) within the documented maximum");
            }
            yield return Select(null);
        }

        [UnityTest]
        public IEnumerator EXP01_07_HazardSolo_DeckUnderTheGrid_StartOutsideHitVolumes_DeselectClean()
        {
            yield return Load();
            var pkg = Require(LabMode.HazardSolo);
            yield return Select(pkg);
            yield return AssertClean("into H10 Hazard Solo", pkg);
            var pf = pkg.GetComponentInChildren<PulseFloorPiece>(true);
            Assert.IsNotNull(pf, "H10 piece");
            Assert.IsNull(pkg.GetComponentInChildren<Exp01CannonLane>(true), "no module in Hazard Solo");
            Assert.IsTrue(pf.IsValid, "H10 configuration valid: " + pf.InvalidReason);
            Assert.AreEqual(PulseFloorPattern.L1_Stripes, pf.pattern, "learnable setup in Hazard Solo");
            Assert.AreEqual(PulseFloorSeverity.Medium, pf.severity, "HCD B-6 baseline (TEMP)");
            Assert.IsFalse(pkg.LabArmed, "Solo waits for the panel");

            float y;
            foreach (var l in new[] { new Vector3(-5.9f, 0f, -0.9f), new Vector3(5.9f, 0f, -0.9f), new Vector3(-5.9f, 0f, 10.9f),
                                      new Vector3(5.9f, 0f, 10.9f), new Vector3(0f, 0f, 5f), new Vector3(1.99f, 0f, 4.01f) })
            {
                var w = pf.transform.TransformPoint(l);
                Assert.IsTrue(GroundAt(w, out y) && Mathf.Abs(y) <= 0.03f, "deck floor (top y 0) under grid-local " + l);
            }
            for (int g = 0; g < pf.Grid.GroupCount; g++)
                Assert.AreEqual(0, SlabsOfGroupTouched(pf, g, lab.motor.transform.position), "start anchor outside every G" + (g + 1) + " hit slab");
            Assert.IsFalse(RecoveryPlacement.CapsuleClear(pf.transform.TransformPoint(new Vector3(6.3f, 0f, 5f)), Height, Radius, IsPlayer),
                           "the side rail closes the deck edge");

            pkg.SetLabArmed(true);
            Assert.IsTrue(pf.PieceActive, "armed from the panel");
            yield return Fixed(5);
            pkg.SetLabArmed(false);
            yield return Select(null);
            yield return AssertClean("Hazard Solo → Existing Lab Tests", null);
            Assert.IsFalse(pf.PieceActive);
        }
    }
}
