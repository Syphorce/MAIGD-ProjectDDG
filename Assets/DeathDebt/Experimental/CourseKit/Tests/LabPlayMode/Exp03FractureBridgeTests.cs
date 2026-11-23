using System;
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
    /// TNC-LEP-003 S04/S05 — EXP-03 Fracture Bridge (M09 + H15 + nonlethal fall / checkpoints) on the packages the orchestrator
    /// built INTO CharacterLab (Exp03FractureBridgeBuilder via the LEP003 bay menu). Nothing is created or saved: each test finds
    /// its package through <see cref="HazardLabController.Selectables"/> (SelectionId "EXP-03…" + mode), selects it through the
    /// real S0–S9 switch and drives the real player (motor Teleport + gravity + CharacterController; teleport hops stand in for
    /// jumps, as the brief allows). Tile-collapse falls are real gravity falls into the module's CourseFallZone.
    /// Names below mirror Exp03FractureBridgeBuilder / Exp03FractureBridgeLayout (Editor assembly, not referenceable here).
    /// Budget: each test ≈ 6–20 s; fixture well under 240 s (absent time set to its 1.5 s lower bound where a test waits for a restore).
    /// </summary>
    [Category("LEP003_S04_EXP03")]
    public class Exp03FractureBridgeTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        static readonly Vector3 BayOrigin = new Vector3(0f, 0f, 18f);     // Lep003Bay.Origin
        static readonly Vector3 EntryAnchor = new Vector3(0f, 0f, 17f);   // Lep003Bay.EntryAnchor
        static readonly Vector3 SoloOrigin = new Vector3(0f, 0f, 24f);    // Lep003Bay.SoloOrigin
        static readonly Vector3 SoloStand = new Vector3(0f, 0f, 18.5f);   // Lep003Bay.SoloStand
        static readonly string[] CoreIds = { "C1", "C2", "C3", "C4" };
        static readonly string[] FinaleIds = { "F1", "F2" };

        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        MovementFeelProfile v2;

        // ------------------------------------------------------------------------------------------------ plumbing
        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V2Path);
#else
            Assert.Ignore("Editor only.");
#endif
            Assert.IsNotNull(v2, "Movement_V2 asset (Gate 1)");
            lab = UnityEngine.Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "CharacterLab Hazard Lab");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            Assert.IsTrue(r.Ready, "ragdoll built");
            lab.traceToConsole = false;
            actor = lab.motor.GetComponent<CourseActor>();
            Assert.IsNotNull(actor, "player CourseActor");
            yield return Frames(3);
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Fixed(int n) { for (int i = 0; i < n; i++) yield return new WaitForFixedUpdate(); }

        static IEnumerator Until(Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        static IEnumerator UntilFixed(Func<bool> cond, int maxSteps, string what)
        {
            int i = 0;
            while (!cond() && i < maxSteps) { yield return new WaitForFixedUpdate(); i++; }
            Assert.IsTrue(cond(), "not within " + maxSteps + " fixed steps: " + what);
        }

        static CourseHazardLabHost Find(LabMode mode)
        {
            foreach (var s in HazardLabController.Selectables())
                if (s != null && s.SelectionId.StartsWith("EXP-03") && s.Mode == mode) return s as CourseHazardLabHost;
            Assert.Fail("EXP-03 " + mode + " package not found in CharacterLab — build the LEP003 packages first (orchestrator menu)");
            return null;
        }

        IEnumerator Select(CourseHazardLabHost host)
        {
            Assert.IsTrue(lab.Select(host, "test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation\n" + lab.LastIsolationReport);
            Assert.AreSame(host, lab.ActiveSelection);
            Assert.AreSame(v2, lab.motor.feel, "Movement_V2 while selected (B-1)");
        }

        IEnumerator Deselect(CourseHazardLabHost host)
        {
            Assert.IsTrue(lab.Select(null, "test"), "deselect accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "back to Existing Lab Tests");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation after deselect\n" + lab.LastIsolationReport);
            Assert.IsNull(lab.ActiveSelection);
            foreach (var root in host.packageRoots) Assert.IsFalse(root != null && root.activeInHierarchy, "package roots off");
            Assert.IsFalse(host.LabArmed, "hazards disarmed");
            if (host.run != null) Assert.IsFalse(host.run.Armed || host.run.isActiveAndEnabled, "run disarmed and inactive");
            Assert.AreSame(lab.BaselineFeel, lab.motor.feel, "baseline movement profile restored");
            Assert.IsFalse(actor.MovementLocked, "no course movement lock left");
            Assert.AreEqual(lab.health.Max, lab.health.Current, "Health full");
        }

        static CourseCrumblewalk Group(CourseHazardLabHost host, string name)
        {
            foreach (var c in host.GetComponentsInChildren<CourseCrumblewalk>(true)) if (c.name == name) return c;
            Assert.Fail("H15 group " + name + " not found");
            return null;
        }

        static CourseCheckpoint Cp(CourseHazardLabHost host, string id)
        {
            foreach (var c in host.GetComponentsInChildren<CourseCheckpoint>(true)) if (c.pieceId == id) return c;
            Assert.Fail("checkpoint " + id + " not found");
            return null;
        }

        static T One<T>(CourseHazardLabHost host) where T : Component
        {
            var c = host.GetComponentInChildren<T>(true);
            Assert.IsNotNull(c, typeof(T).Name + " in the package");
            return c;
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        Vector3 Feet { get { return lab.motor.transform.position; } }
        static float XZ(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return (a - b).magnitude; }

        int TotalImpacts()
        {
            int n = 0;
            foreach (CourseImpactTier tier in Enum.GetValues(typeof(CourseImpactTier))) n += actor.ImpactCount(tier);
            return n;
        }

        /// <summary>Hop onto a surface top (feet 2 cm above it), facing <paramref name="yaw"/>.</summary>
        IEnumerator Hop(Vector3 top, float yaw)
        {
            lab.motor.Teleport(top + Vector3.up * 0.02f, yaw);
            yield return new WaitForFixedUpdate();
        }

        /// <summary>Hop onto tile i of the group and wait until contact cracks it (the hop then continues before it drops).</summary>
        IEnumerator HopCrack(CourseCrumblewalk g, int i, float yaw)
        {
            yield return Hop(g.GetTileTop(i), yaw);
            yield return UntilFixed(() => g.GetState(i) == CrumbleTileState.Cracking, 10, g.name + " tile " + g.GetTileId(i) + " cracks on contact");
            Assert.AreEqual(CrumbleCause.Contact, g.GetLastCause(i));
            Assert.IsTrue(g.IsColliderOn(i), "Cracking is still solid");
        }

        /// <summary>Drop into a trigger volume from 1 m above its floor (real CharacterController motion inside the trigger).</summary>
        IEnumerator DropInto(Collider trigger, float yaw)
        {
            var c = trigger.bounds.center;
            float floor = trigger.bounds.min.y;
            lab.motor.Teleport(new Vector3(c.x, floor + 1f, c.z), yaw);
            yield return new WaitForFixedUpdate();
        }

        IEnumerator AtStandingPlace(Transform p, string what)
        {
            lab.motor.Teleport(p.position, p.eulerAngles.y);
            yield return UntilFixed(() => lab.motor.IsGrounded, 25, what + ": grounded");
        }

        void AssertNoDamage(string ctx, int hp0, int impacts0)
        {
            Assert.AreEqual(hp0, lab.health.Current, ctx + ": no Health change");
            Assert.AreEqual(impacts0, TotalImpacts(), ctx + ": H15 / falls emit no course impact");
            Assert.IsFalse(lab.health.IsDefeated, ctx + ": not defeated");
        }

        // ------------------------------------------------------------------------------------------------ tests

        /// <summary>Package wiring as built (no selection): ids, anchors, profile, K10, fall-zone depth, tiles on their mounts.</summary>
        [UnityTest]
        public IEnumerator EXP03_00_Packages_Wired_K10_TilesOnMounts_FallZoneDepth()
        {
            yield return Load();
            var solo = Find(LabMode.HazardSolo);
            var ms = Find(LabMode.ModuleSolo);
            var comp = Find(LabMode.Composition);
            foreach (var h in new[] { solo, ms, comp })
            {
                Assert.AreSame(v2, h.movementProfile, h.selectionId + ": Movement_V2 (B-1)");
                Assert.IsNotNull(h.startAnchor, h.selectionId + ": start anchor");
                Assert.IsNotNull(h.observerAnchor, h.selectionId + ": observer anchor");
                foreach (var root in h.packageRoots) Assert.IsFalse(root.activeInHierarchy, h.selectionId + ": package inactive until selected");
            }
            Assert.Less((solo.startAnchor.position - SoloStand).magnitude, 0.01f, "Hazard Solo start = SoloStand");
            Assert.IsNull(solo.run, "Hazard Solo has no CourseRun");
            foreach (var h in new[] { ms, comp })
            {
                Assert.Less((h.startAnchor.position - EntryAnchor).magnitude, 0.01f, h.selectionId + ": start = BayEntry");
                Assert.IsNotNull(h.run, h.selectionId + ": externally owned CourseRun (B-4)");
                var module = One<CourseModule>(h);
                Assert.AreEqual("M09_FractureBridge", module.moduleId);
                Assert.AreEqual("PENDING", module.hcdApproval);
                Assert.AreEqual(CourseAbility.Walk | CourseAbility.Jump, module.requiredAbilities, "minimum route: walk + jump");
                Assert.Less((module.entry.position - BayOrigin).magnitude, 0.01f, "entry socket at the bay origin");
                bool underRun = false;
                foreach (var pr in h.run.pieceRoots) if (pr != null && module.transform.IsChildOf(pr)) underRun = true;
                Assert.IsTrue(underRun, "module (fall zone, checkpoints) under the run's piece roots");
                Assert.AreEqual(3, h.run.checkpoints.Length, "CP.01–CP.03 in the run");
                for (int i = 0; i < 3; i++) Assert.AreEqual("M09.CP.0" + (i + 1), h.run.checkpoints[i].pieceId, "checkpoint order");
                var fz = One<CourseFallZone>(h);
                Assert.IsFalse(fz.carryablesAreLost, "player-only fall zone");
                var box = fz.GetComponent<BoxCollider>();
                Assert.IsTrue(box.isTrigger);
                float fzTop = fz.transform.TransformPoint(box.center + 0.5f * box.size.y * Vector3.up).y;
                Assert.LessOrEqual(fzTop, -0.4f - 1.0f + 1e-3f, "K6: fall-zone top ≥ 1.0 m below the tile undersides");
                Assert.Greater(fzTop - box.size.y, -6f, "fall zone above the catch deck");
            }
            Assert.AreEqual(0, ms.GetComponentsInChildren<CourseCrumblewalk>(true).Length, "Module Solo is hazard-free");
            var standIns = Find(ms.transform, "M09_StandIns");
            Assert.IsNotNull(standIns, "Module Solo static stand-ins");
            Assert.AreEqual(6, standIns.childCount);

            // K10: tiles under hazardRoots, never under run.pieceRoots; each tile top on its module mount marker
            var module2 = One<CourseModule>(comp);
            foreach (var name in new[] { "H15_Core", "H15_Finale" })
            {
                var g = Group(comp, name);
                bool inHazards = false, inRun = false;
                foreach (var hr in comp.hazardRoots) if (hr != null && g.transform.IsChildOf(hr)) inHazards = true;
                foreach (var pr in comp.run.pieceRoots) if (pr != null && g.transform.IsChildOf(pr)) inRun = true;
                Assert.IsTrue(inHazards, name + " under hazardRoots (K10)");
                Assert.IsFalse(inRun, name + " NOT under run.pieceRoots (K10)");
                Assert.IsNull(g.ValidateConfiguration(), name + " configured");
                foreach (var spec in g.tiles)
                {
                    var mount = Find(module2.transform, "MNT_H15_" + spec.id);
                    Assert.IsNotNull(mount, "mount for " + spec.id);
                    Assert.Less((g.transform.TransformPoint(spec.localTop) - mount.position).magnitude, 0.01f, spec.id + " on its mount");
                    var si = Find(standIns, "SI_" + spec.id);
                    Assert.IsNotNull(si, "stand-in for " + spec.id);
                }
            }
            Assert.AreEqual(4, Group(comp, "H15_Core").tiles.Length);
            Assert.AreEqual(2, Group(comp, "H15_Finale").tiles.Length);
        }

        /// <summary>Module Solo: route capsule-clear (2.0 m), entry/exit, stand-in traverse to the exit zone, fall → active checkpoint.</summary>
        [UnityTest]
        public IEnumerator EXP03_01_ModuleSolo_RouteClear_Traverse_FallRespawn_NoLeaks()
        {
            yield return Load();
            var host = Find(LabMode.ModuleSolo);
            yield return Select(host);
            Assert.Less(XZ(Feet, EntryAnchor), 0.06f, "S9 at LAB.ANCHOR.BayEntry");
            var module = One<CourseModule>(host);
            var run = host.run;
            int hp0 = lab.health.Current, impacts0 = TotalImpacts();

            // capsule sweep along the authored route polyline every 0.25 m (standing 2.0 m capsule; no crouch/slide on this route)
            var route = Find(module.transform, "Route");
            Assert.IsNotNull(route);
            var wps = new List<Transform>();
            for (int i = 0; i < route.childCount; i++) wps.Add(route.GetChild(i));
            wps.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            Assert.GreaterOrEqual(wps.Count, 2);
            var ignore = RecoveryPlacement.IgnoreActor(lab.motor.transform);
            int samples = 0;
            for (int i = 0; i + 1 < wps.Count; i++)
            {
                Vector3 a = wps[i].position, b = wps[i + 1].position;
                int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / 0.25f));
                for (int k = 0; k <= n; k++, samples++)
                {
                    var p = Vector3.Lerp(a, b, k / (float)n);
                    Assert.IsTrue(RecoveryPlacement.CapsuleClear(p, 2.0f, 0.35f, ignore), "2.0 m capsule blocked at " + p + " (" + wps[i].name + "→" + wps[i + 1].name + ")");
                }
            }
            TestContext.WriteLine("[EXP-03] route capsule samples: " + samples);

            // exit socket stands on solid ground inside the exit zone
            RaycastHit hit;
            Assert.IsTrue(Physics.Raycast(module.exit.position + Vector3.up, Vector3.down, out hit, 1.2f, ~0, QueryTriggerInteraction.Ignore), "ground under the exit socket");
            var exitZone = One<CourseFinishZone>(host);
            Assert.IsTrue(exitZone.Contains(module.exit.position + Vector3.up * 0.5f), "exit socket inside the exit zone");

            // traverse on the static stand-ins
            var cp1 = Cp(host, "M09.CP.01"); var cp2 = Cp(host, "M09.CP.02"); var cp3 = Cp(host, "M09.CP.03");
            Assert.AreSame(cp1, run.ActiveCheckpoint, "CP.01 active at start");
            yield return AtStandingPlace(cp1.RespawnTransform, "RP.01");
            var standIns = Find(host.transform, "M09_StandIns");
            foreach (var id in CoreIds)
            {
                var si = Find(standIns, "SI_" + id).GetComponent<Collider>();
                yield return Hop(new Vector3(si.bounds.center.x, si.bounds.max.y, si.bounds.center.z), 0f);
                yield return UntilFixed(() => lab.motor.IsGrounded, 25, "standing on stand-in " + id);
            }
            yield return DropInto(cp2.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => run.ActiveCheckpoint == cp2, 50, "CP.02 activated on P1");

            // deliberate fall from P1 into the gap toward F1 → back to RP.02, HP unchanged
            int falls0 = run.FallCount, respawns0 = actor.Respawns;
            var p1Edge = Find(module.transform, "M09.P1").GetComponent<Collider>().bounds;
            lab.motor.Teleport(new Vector3(p1Edge.max.x + 1.5f, 0.3f, cp2.RespawnPosition.z), 90f);
            yield return Until(() => run.FallCount > falls0, 4f, "fall zone caught the player");
            Assert.AreEqual(falls0 + 1, run.FallCount, "exactly one fall");
            Assert.AreEqual(respawns0 + 1, actor.Respawns);
            yield return Fixed(3);
            Assert.Less(XZ(Feet, cp2.RespawnPosition), 0.1f, "respawned at the ACTIVE checkpoint (RP.02)");
            AssertNoDamage("Module Solo fall", hp0, impacts0);

            foreach (var id in FinaleIds)
            {
                var si = Find(standIns, "SI_" + id).GetComponent<Collider>();
                yield return Hop(new Vector3(si.bounds.center.x, si.bounds.max.y, si.bounds.center.z), 90f);
                yield return UntilFixed(() => lab.motor.IsGrounded, 25, "standing on stand-in " + id);
            }
            yield return DropInto(cp3.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => run.ActiveCheckpoint == cp3, 50, "CP.03 activated on P2");
            int entries0 = exitZone.PlayerEntries;
            yield return DropInto(exitZone.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => exitZone.PlayerEntries > entries0, 50, "exit zone reached");
            AssertNoDamage("Module Solo traverse", hp0, impacts0);
            yield return Deselect(host);
        }

        /// <summary>Composition: crossing the core with each tile cracking under the player and collapsing behind; CP.02 reached.</summary>
        [UnityTest]
        public IEnumerator EXP03_02_Composition_CoreCrossing_TilesCollapseBehind_PlayerSafe()
        {
            yield return Load();
            var host = Find(LabMode.Composition);
            yield return Select(host);
            var core = Group(host, "H15_Core");
            Assert.IsTrue(core.PieceActive, "Composition: H15 armed by the lab after the S8 checks");
            core.absentTime = 1.5f;                      // lower bound, keeps the test short (runtime only)
            var run = host.run;
            int hp0 = lab.health.Current, impacts0 = TotalImpacts();
            Assert.AreEqual(Mathf.RoundToInt(0.9f / Time.fixedDeltaTime), core.GetCrackSteps(0), "C1 learning tile 0.9 s (TEMP)");
            for (int i = 1; i < 4; i++) Assert.AreEqual(Mathf.RoundToInt(0.6f / Time.fixedDeltaTime), core.GetCrackSteps(i), "0.6 s (TEMP)");

            var seenAbsent = new bool[core.TileCount];
            Action<int, CrumbleTileState, float> cue = (i, s, _) => { if (s == CrumbleTileState.Absent) seenAbsent[i] = true; };
            core.CueRaised += cue;
            try
            {
                yield return AtStandingPlace(Cp(host, "M09.CP.01").RespawnTransform, "RP.01");
                for (int i = 0; i < 4; i++)
                {
                    yield return HopCrack(core, i, 0f);
                    if (i > 0) Assert.AreNotEqual(CrumbleTileState.Intact, core.GetState(i - 1), "the tile behind keeps crumbling");
                }
                var cp2 = Cp(host, "M09.CP.02");
                yield return DropInto(cp2.GetComponent<Collider>(), 90f);
                yield return UntilFixed(() => run.ActiveCheckpoint == cp2, 50, "CP.02 activated");
                yield return UntilFixed(() => Array.TrueForAll(seenAbsent, b => b), 120, "every core tile went Absent behind the player");
                Assert.IsTrue(lab.motor.IsGrounded && Feet.y > -0.1f, "player safe on P1");
                yield return UntilFixed(() => AllIntact(core), 200, "core restored (player outside every restore volume)");
                Assert.AreEqual(0, run.FallCount, "no fall");
                Assert.AreEqual(0, core.GhostViolations, "collider / visual / state always agreed");
                AssertNoDamage("core crossing", hp0, impacts0);
            }
            finally { core.CueRaised -= cue; }
            yield return Deselect(host);
        }

        /// <summary>Composition: standing on a finale tile drops the player through it; the fall zone returns them to the ACTIVE
        /// checkpoint (CP.02), Health untouched, no lab reset, no softlock: the tile restores and the route is completed.</summary>
        [UnityTest]
        public IEnumerator EXP03_03_Composition_FallThroughTile_RespawnAtActiveCheckpoint_NoHealthChange_NoSoftlock()
        {
            yield return Load();
            var host = Find(LabMode.Composition);
            yield return Select(host);
            var fin = Group(host, "H15_Finale");
            fin.absentTime = 1.5f;
            var run = host.run;
            var cp2 = Cp(host, "M09.CP.02");
            int hp0 = lab.health.Current, impacts0 = TotalImpacts(), labResets0 = lab.Resets;

            yield return DropInto(cp2.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => run.ActiveCheckpoint == cp2, 50, "CP.02 activated");
            int falls0 = run.FallCount, respawns0 = actor.Respawns;

            yield return HopCrack(fin, 0, 90f);
            yield return UntilFixed(() => fin.GetState(0) == CrumbleTileState.Absent, 60, "F1 Absent after its warning");
            Assert.IsFalse(fin.IsColliderOn(0), "no ghost collider");
            yield return Until(() => actor.Respawns > respawns0, 4f, "fell through F1 into the fall zone and was returned");
            Assert.AreEqual(falls0 + 1, run.FallCount, "exactly one fall (debounced)");
            yield return Fixed(3);
            Assert.Less(XZ(Feet, cp2.RespawnPosition), 0.1f, "respawned at the ACTIVE checkpoint RP.02, not the start");
            Assert.AreSame(cp2, run.ActiveCheckpoint, "checkpoint progress kept");
            Assert.AreEqual(labResets0, lab.Resets, "a fall is not a lab reset");
            Assert.IsTrue(run.Armed, "run still armed");
            AssertNoDamage("fall", hp0, impacts0);
            Assert.AreEqual(S.Controlled, r.Current, "no knockdown");
            Assert.IsTrue(lab.motor.InputEnabled, "input enabled");
            Assert.IsFalse(actor.MovementLocked, "no movement lock");
            yield return UntilFixed(() => lab.motor.IsGrounded, 25, "standing on P1 after the respawn");

            // no softlock: the tile comes back (nobody in its volume) and the route can be finished
            yield return UntilFixed(() => fin.GetState(0) == CrumbleTileState.Intact && fin.IsColliderOn(0), 150, "F1 restored after the fall");
            yield return HopCrack(fin, 0, 90f);
            yield return HopCrack(fin, 1, 90f);
            var exitZone = One<CourseFinishZone>(host);
            int entries0 = exitZone.PlayerEntries;
            yield return DropInto(Cp(host, "M09.CP.03").GetComponent<Collider>(), 90f);
            yield return DropInto(exitZone.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => exitZone.PlayerEntries > entries0, 50, "exit reached after the fall");
            AssertNoDamage("after the fall", hp0, impacts0);
            yield return Deselect(host);
        }

        /// <summary>
        /// Composition (QA M4): lab Reset with CP.03 active and a core tile Absent → every tile Intact, the run re-armed fresh with
        /// CP.01 active (proved again by a fall that returns to RP.01, not RP.03), player at the start. Then deselect with CP.03 active,
        /// one tile Absent and one Cracking → isolation PASS, no leak; reselect starts at CP.01 (again proved by a fall).
        /// </summary>
        [UnityTest]
        public IEnumerator EXP03_04_Composition_ResetAndDeselect_FromCP03_WithTileAbsent_NoLeaks()
        {
            yield return Load();
            var host = Find(LabMode.Composition);
            yield return Select(host);
            var core = Group(host, "H15_Core");
            var fin = Group(host, "H15_Finale");
            var run = host.run;
            var cp1 = Cp(host, "M09.CP.01"); var cp2 = Cp(host, "M09.CP.02"); var cp3 = Cp(host, "M09.CP.03");
            var rp1 = cp1.RespawnTransform;

            // (a) C2 cracked, back on P0, C2 Absent (default 3.0 s absent), then progress to CP.03, then lab R
            yield return HopCrack(core, 1, 0f);
            yield return AtStandingPlace(rp1, "back on P0");
            yield return UntilFixed(() => core.GetState(1) == CrumbleTileState.Absent, 40, "C2 Absent");
            yield return ReachCheckpoint(run, cp2);
            yield return ReachCheckpoint(run, cp3);
            Assert.AreSame(cp3, run.ActiveCheckpoint, "precondition: CP.03 active before R");
            Assert.AreNotEqual(CrumbleTileState.Intact, core.GetState(1), "precondition: C2 still down before R");
            int hostResets0 = host.Resets;
            lab.ResetLab("R");
            yield return Fixed(2);
            Assert.AreEqual(hostResets0 + 1, host.Resets, "the package received the lab reset");
            Assert.IsTrue(AllIntact(core) && AllIntact(fin), "reset: every tile Intact, collider on");
            Assert.AreEqual(0, core.CracksSinceReset, "reset: phase 0");
            Assert.AreEqual(0, core.LastResetDeferred, "nothing deferred (player at the start anchor)");
            Assert.IsTrue(run.Armed && run.FallCount == 0 && !run.HasResult, "run re-armed fresh");
            Assert.AreSame(cp1, run.ActiveCheckpoint, "checkpoint back to CP.01 from CP.03");
            Assert.Less(XZ(Feet, EntryAnchor), 0.06f, "R returns to the package start");
            Assert.AreEqual(lab.health.Max, lab.health.Current);
            yield return FallBesideP0(rp1, "after R");                      // functional proof: CP.03 progress really cleared

            // (b) progress to CP.03 again with C1 Absent and F2 Cracking, then switch away
            yield return HopCrack(core, 0, 0f);
            yield return AtStandingPlace(rp1, "back on P0");
            yield return UntilFixed(() => core.GetState(0) == CrumbleTileState.Absent, 60, "C1 Absent");
            yield return ReachCheckpoint(run, cp2);
            yield return ReachCheckpoint(run, cp3);
            Assert.AreSame(cp3, run.ActiveCheckpoint, "precondition: CP.03 active at the switch");
            Assert.AreNotEqual(CrumbleTileState.Intact, core.GetState(0), "precondition: C1 still down at the switch");
            Assert.IsTrue(fin.TriggerTile(1), "F2 cracking (lab trigger)");
            long serial = core.TotalActivations;
            yield return Deselect(host);
            Assert.IsTrue(AllIntact(core) && AllIntact(fin), "deselect: no tile left Absent / Cracking");
            Assert.IsFalse(core.PieceActive || fin.PieceActive, "disarmed");
            Assert.AreEqual(0, core.LastResetDeferred + fin.LastResetDeferred, "nothing deferred");
            Assert.AreEqual(0, core.GhostViolations + fin.GhostViolations);
            Assert.AreEqual(serial, core.TotalActivations, "activation serial never resets (B-3 ledger rule)");
            Assert.AreSame(cp1, run.ActiveCheckpoint, "disarmed run holds CP.01, not CP.03");
            Assert.AreEqual(0, run.FallCount);

            yield return Select(host);
            Assert.IsTrue(core.PieceActive && fin.PieceActive, "re-armed after S8");
            Assert.IsTrue(AllIntact(core) && AllIntact(fin));
            Assert.AreEqual(0, core.LabCycleIndex + fin.LabCycleIndex, "phase 0");
            Assert.IsTrue(run.Armed && run.FallCount == 0, "run fresh");
            Assert.AreSame(cp1, run.ActiveCheckpoint, "reselect starts at CP.01");
            Assert.Less(XZ(Feet, EntryAnchor), 0.06f, "reselect starts at the package start");
            yield return FallBesideP0(rp1, "after reselect");               // functional proof: a fall returns to RP.01
            yield return Deselect(host);
        }

        /// <summary>Drop into a checkpoint gate and wait until it is the run's active checkpoint, then until grounded.</summary>
        IEnumerator ReachCheckpoint(CourseRun run, CourseCheckpoint cp)
        {
            yield return DropInto(cp.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => run.ActiveCheckpoint == cp, 50, cp.pieceId + " activated");
            yield return UntilFixed(() => lab.motor.IsGrounded, 50, cp.pieceId + ": grounded");
        }

        /// <summary>Step off P0's west edge into the fall zone and assert the return to <paramref name="expected"/>, Health unchanged.</summary>
        IEnumerator FallBesideP0(Transform expected, string ctx)
        {
            int respawns0 = actor.Respawns, hp = lab.health.Current;
            lab.motor.Teleport(BayOrigin + new Vector3(-10.5f, 0.3f, 2.5f), 0f);   // module (-10.5, 0.3, 2.5): void west of P0, over FZ.01
            yield return Until(() => actor.Respawns > respawns0, 4f, ctx + ": fall caught by FZ.01");
            yield return Fixed(3);
            Assert.Less(XZ(Feet, expected.position), 0.1f, ctx + ": returned to " + expected.parent.name);
            Assert.AreEqual(hp, lab.health.Current, ctx + ": a fall costs no Health");
            yield return UntilFixed(() => lab.motor.IsGrounded, 50, ctx + ": grounded after the respawn");
        }

        /// <summary>Composition: one run from the start anchor to the exit zone over all six tiles, every checkpoint in order.</summary>
        [UnityTest]
        public IEnumerator EXP03_05_Composition_StartToExit()
        {
            yield return Load();
            var host = Find(LabMode.Composition);
            yield return Select(host);
            Assert.Less(XZ(Feet, EntryAnchor), 0.06f, "start at LAB.ANCHOR.BayEntry");
            var core = Group(host, "H15_Core");
            var fin = Group(host, "H15_Finale");
            core.absentTime = fin.absentTime = 1.5f;
            var run = host.run;
            int hp0 = lab.health.Current, impacts0 = TotalImpacts();
            var cp1 = Cp(host, "M09.CP.01"); var cp2 = Cp(host, "M09.CP.02"); var cp3 = Cp(host, "M09.CP.03");
            var exitZone = One<CourseFinishZone>(host);
            int entries0 = exitZone.PlayerEntries, ignored0 = run.FinishEventsIgnored;

            yield return DropInto(cp1.GetComponent<Collider>(), 0f);                     // entry pad → P0
            yield return AtStandingPlace(cp1.RespawnTransform, "P0 take-off");
            for (int i = 0; i < 4; i++) yield return HopCrack(core, i, 0f);
            yield return DropInto(cp2.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => run.ActiveCheckpoint == cp2, 50, "CP.02");
            yield return AtStandingPlace(cp2.RespawnTransform, "P1 take-off");
            for (int i = 0; i < 2; i++) yield return HopCrack(fin, i, 90f);
            yield return DropInto(cp3.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => run.ActiveCheckpoint == cp3, 50, "CP.03");
            yield return DropInto(exitZone.GetComponent<Collider>(), 90f);
            yield return UntilFixed(() => exitZone.PlayerEntries > entries0, 50, "exit zone reached");
            Assert.Greater(run.FinishEventsIgnored, ignored0, "practice finish reported to the run (no race in the lab)");
            Assert.AreEqual(4, core.CracksSinceReset, "all four core tiles touched");
            Assert.AreEqual(2, fin.CracksSinceReset, "both finale tiles touched");
            Assert.AreEqual(0, run.FallCount, "clean run");
            yield return UntilFixed(() => AllIntact(core) && AllIntact(fin), 200, "all tiles restored behind the player");
            AssertNoDamage("start to exit", hp0, impacts0);
            yield return Deselect(host);
        }

        /// <summary>Hazard Solo: the H15 package's solo fixture at SoloOrigin, waits for the panel, cracks on contact, shallow pit.</summary>
        [UnityTest]
        public IEnumerator EXP03_06_HazardSolo_FixtureAtSoloOrigin_ArmsFromPanel_ContactCrack_NoLeaks()
        {
            yield return Load();
            var host = Find(LabMode.HazardSolo);
            yield return Select(host);
            Assert.Less(XZ(Feet, SoloStand), 0.06f, "S9 at SoloStand");
            var fx = One<CourseCrumblewalkSoloFixture>(host);
            Assert.Less((fx.transform.position - SoloOrigin).magnitude, 0.01f, "fixture at LAB.SOLO.Origin");
            var crumble = fx.Crumblewalk;
            Assert.IsNotNull(crumble);
            bool inHazards = false;
            foreach (var hr in host.hazardRoots) if (hr != null && crumble.transform.IsChildOf(hr)) inHazards = true;
            Assert.IsTrue(inHazards, "Crumblewalk under hazardRoots");
            Assert.IsFalse(crumble.PieceActive, "Hazard Solo waits for the panel");
            int hp0 = lab.health.Current, impacts0 = TotalImpacts();
            host.SetLabArmed(true);
            yield return Fixed(2);
            Assert.IsTrue(crumble.PieceActive);
            yield return HopCrack(crumble, 0, 0f);
            yield return UntilFixed(() => crumble.GetState(0) == CrumbleTileState.Absent, 40, "Absent");
            yield return Until(() => Feet.y < -0.9f && lab.motor.IsGrounded, 3f, "dropped onto the 1.0 m catch deck");
            AssertNoDamage("solo drop", hp0, impacts0);
            // leave the hole first (a capsule in the restore volume would correctly defer the tile, H15_06 covers that case)
            yield return AtStandingPlace(host.startAnchor, "back at SoloStand");
            yield return Deselect(host);
            Assert.AreEqual(CrumbleTileState.Intact, crumble.GetState(0), "left Intact (disarm restored it, not deferred)");
            Assert.IsFalse(crumble.IsResetDeferred(0));
        }

        static bool AllIntact(CourseCrumblewalk g)
        {
            for (int i = 0; i < g.TileCount; i++)
                if (g.GetState(i) != CrumbleTileState.Intact || !g.IsColliderOn(i) || g.IsResetDeferred(i)) return false;
            return true;
        }
    }
}
