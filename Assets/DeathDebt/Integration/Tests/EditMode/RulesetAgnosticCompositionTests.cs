using System;
using System.Collections.Generic;
using System.Reflection;
using DeathDebt.Experimental.CourseKit;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DeathDebt.Integration.Tests
{
    /// <summary>
    /// TNC-INTEG-003, HCD ruling 1 (E6): the modular course pieces must be ruleset-agnostic, i.e. usable by a Survival /
    /// Collection / Area Control / Combination composition, not only by the timed race. These tests build pieces with NO
    /// <see cref="CourseRun"/> and drive them only through the public piece lifecycle a non-race host would use
    /// (<see cref="CoursePiece.CourseInitialize"/>(null), <see cref="CoursePiece.CourseReset"/>, <see cref="CoursePiece.CourseSetActive"/>),
    /// proving each initialises, advances on its own standalone clock, pauses, and resets.
    ///
    /// Honest inventory (from the code, CourseKit as of 2026-11-15):
    /// <list type="bullet">
    /// <item>Ruleset-agnostic (tested here): CourseLinearMover, CourseRotator, CourseBouncePad, CourseImpactSource (needs a
    /// CourseActor on the player, not a CourseRun), CourseBumperDoor, CourseTumblerSpawner/CourseTumbleCube (run seed 0 + offset
    /// without a CourseRun).</item>
    /// <item>Mostly agnostic, not tested here: CourseDoorMaze (fixedSeed without a CourseRun), CourseCarryable (null-guarded run calls).</item>
    /// <item>Still depend on CourseRun (race meaning; inert without one, see the last test): CourseCheckpoint, CourseFallZone,
    /// CourseFinishZone (counts entries only), CourseStartZone (geometry works; glow reads the run), CourseRewardChest
    /// (subscribes CourseRun.ResultPosted).</item>
    /// </list>
    /// Time: Edit Mode does not advance Time.time inside a test and does not call Update, so a test sets the piece's standalone
    /// clock start (private <c>CoursePiece.standaloneStart</c>) and invokes the private Update / trigger callbacks by reflection,
    /// exactly the calls Unity would make in Play Mode. Each test is synchronous and well under 1 s.
    /// </summary>
    public class RulesetAgnosticCompositionTests
    {
        const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const float Tol = 1e-3f;

        readonly List<GameObject> created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in created) if (go != null) Object.DestroyImmediate(go);
            created.Clear();
        }

        // ------------------------------------------------------------------------------------------ helpers

        GameObject Make(string name, Vector3 position)
        {
            var go = new GameObject("INTEG003_Test_" + name) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.position = position;
            created.Add(go);
            return go;
        }

        static void Call(object target, string method, params object[] args)
        {
            for (var t = target.GetType(); t != null; t = t.BaseType)
            {
                var m = t.GetMethod(method, AnyInstance | BindingFlags.DeclaredOnly);
                if (m == null) continue;
                m.Invoke(target, args);
                return;
            }
            Assert.Fail($"{target.GetType().Name} has no method {method}");
        }

        /// <summary>
        /// Puts the piece's standalone clock (no CourseRun: PieceTime = Time.time - standaloneStart) at about
        /// <paramref name="seconds"/> and returns the exact PieceTime (float rounding grows with a long-running Editor's Time.time,
        /// so expectations are computed from the returned value and schedule thresholds keep a 0.1 s margin).
        /// </summary>
        static float SetStandaloneElapsed(CoursePiece piece, float seconds)
        {
            var f = typeof(CoursePiece).GetField("standaloneStart", AnyInstance);
            Assert.IsNotNull(f, "CoursePiece.standaloneStart not found (standalone clock changed?)");
            f.SetValue(piece, Time.time - seconds);
            float t = piece.PieceTime;
            Assert.AreEqual(seconds, t, 0.05f, "standalone PieceTime");
            return t;
        }

        /// <summary>The lifecycle any non-race host (Survival, Collection, Area Control) can call: no CourseRun anywhere.</summary>
        static void HostInitialize(CoursePiece piece)
        {
            piece.CourseInitialize(null);
            piece.CourseReset(CourseResetScope.FullRestart);
            piece.CourseSetActive(true);
            Assert.IsNull(piece.Run, "piece must not need a CourseRun");
            Assert.AreEqual(0f, piece.PieceTime, Tol, "standalone clock restarts at 0 on reset");
        }

        CourseActor MakeActor(Vector3 position, out Collider capsule)
        {
            var go = Make("Actor", position);
            capsule = go.AddComponent<CapsuleCollider>();
            return go.AddComponent<CourseActor>(); // no motor, health, pause or ruleset: no production run wiring at all
        }

        // ------------------------------------------------------------------------------------------ movers

        [Test]
        public void LinearMover_AdvancesPausesAndResets_WithoutCourseRun()
        {
            var go = Make("Mover", new Vector3(500f, 10f, 500f));
            go.AddComponent<Rigidbody>();
            go.AddComponent<BoxCollider>();
            var mover = go.AddComponent<CourseLinearMover>();
            mover.axis = CourseLinearMover.MoveAxis.Y;
            mover.space = CourseLinearMover.AxisSpace.World;
            mover.amplitude = 2f;
            mover.period = 4f;
            mover.phase01 = 0f;
            mover.bias = 0f;
            Vector3 home = go.transform.position;

            HostInitialize(mover);
            Assert.AreEqual(home.y, go.transform.position.y, Tol, "reset pose = offset at clock 0");

            float t = SetStandaloneElapsed(mover, 1f); // about a quarter cycle: sin(pi/2) = 1 -> +amplitude
            Call(mover, "Update");
            float expected = home.y + CourseMotion.LinearOffset(t, 2f, 4f, 0f, 0f, false);
            Assert.AreEqual(expected, go.transform.position.y, Tol, "moves on its own clock");
            Assert.Greater(go.transform.position.y, home.y + 1.9f, "near +amplitude");
            float held = go.transform.position.y;

            mover.CourseSetActive(false);
            SetStandaloneElapsed(mover, 3f);
            Call(mover, "Update");
            Assert.AreEqual(held, go.transform.position.y, Tol, "paused piece holds its pose");
            Assert.AreEqual(Vector3.zero, mover.FrameDelta, "paused piece reports no motion to riders");

            mover.CourseSetActive(true);
            mover.CourseReset(CourseResetScope.RunStart);
            Assert.AreEqual(home.y, go.transform.position.y, Tol, "reset returns to the clock-0 pose");
            Assert.AreEqual(0f, mover.PieceTime, Tol);
        }

        [Test]
        public void Rotator_AdvancesPausesAndResets_WithoutCourseRun()
        {
            var go = Make("Rotator", new Vector3(520f, 10f, 500f));
            go.AddComponent<Rigidbody>();
            go.AddComponent<BoxCollider>();
            var rot = go.AddComponent<CourseRotator>();
            rot.degreesPerSecond = 90f;
            rot.clockwise = true;
            rot.phaseDegrees = 0f;
            rot.localAxis = Vector3.up;
            Quaternion home = go.transform.localRotation;

            HostInitialize(rot);
            Assert.AreEqual(0f, rot.CurrentAngle, Tol);

            float t = SetStandaloneElapsed(rot, 1f);
            Call(rot, "Update");
            float angle = CourseMotion.RotatorAngle(t, 90f, 0f, true);
            Assert.AreEqual(angle, rot.CurrentAngle, Tol, "spins on its own clock");
            Assert.AreEqual(90f, rot.CurrentAngle, 5f, "about 90 deg after about 1 s");
            Assert.Less(Quaternion.Angle(home * Quaternion.AngleAxis(angle, Vector3.up), go.transform.localRotation), 0.05f);

            rot.CourseSetActive(false);
            SetStandaloneElapsed(rot, 2f);
            Call(rot, "Update");
            Assert.AreEqual(angle, rot.CurrentAngle, Tol, "paused rotator holds its angle");

            rot.CourseSetActive(true);
            rot.CourseReset(CourseResetScope.RunStart);
            Assert.AreEqual(0f, rot.CurrentAngle, Tol, "reset returns to the phase angle");
            Assert.Less(Quaternion.Angle(home, go.transform.localRotation), 0.01f);
        }

        // ------------------------------------------------------------------------------------------ contact pieces

        [Test]
        public void BouncePad_LaunchesLooseBody_HoldsWhilePaused_WithoutCourseRun()
        {
            var padGo = Make("Pad", new Vector3(540f, 10f, 500f));
            padGo.AddComponent<BoxCollider>().isTrigger = true;
            var pad = padGo.AddComponent<CourseBouncePad>();
            var bodyGo = Make("LooseBody", new Vector3(540f, 10.5f, 500f));
            var bodyCol = bodyGo.AddComponent<SphereCollider>();
            var rb = bodyGo.AddComponent<Rigidbody>();
            rb.useGravity = false;

            HostInitialize(pad);
            pad.CourseSetActive(false); // e.g. a Survival intro: hazards inactive
            Call(pad, "OnTriggerEnter", bodyCol);
            Assert.AreEqual(0, pad.RigidbodyLaunches, "no launch while the host keeps the piece paused");

            pad.CourseSetActive(true); // the host's Live starts
            Call(pad, "OnTriggerStay", bodyCol);
            Assert.AreEqual(1, pad.RigidbodyLaunches, "a body already on the pad is launched when the host activates it");

            Call(pad, "OnTriggerStay", bodyCol);
            Assert.AreEqual(1, pad.RigidbodyLaunches, "one launch per contact");

            pad.CourseReset(CourseResetScope.FullRestart);
            Assert.AreEqual(0f, pad.PieceTime, Tol);
        }

        [Test]
        public void ImpactSource_HitsCourseActor_CooldownAndResetWork_WithoutCourseRun()
        {
            var srcGo = Make("ImpactSource", new Vector3(560f, 10f, 500f));
            srcGo.AddComponent<BoxCollider>().isTrigger = true;
            var src = srcGo.AddComponent<CourseImpactSource>();
            src.tier = CourseImpactTier.Light;
            src.speedRated = false;
            src.cooldownSeconds = 1f;
            var actor = MakeActor(new Vector3(560f, 10f, 501.5f), out var capsule);

            HostInitialize(src);
            Call(src, "OnTriggerEnter", capsule);
            Assert.AreEqual(1, src.Hits, "hit delivered without a CourseRun (rules from the actor / defaults)");
            Assert.AreEqual(CourseImpactTier.Light, src.LastTier);
            Assert.AreEqual(1, actor.ImpactCount(CourseImpactTier.Light), "the actor received exactly one impact");

            Call(src, "OnTriggerStay", capsule);
            Assert.AreEqual(1, src.Hits, "cooldown holds");

            src.CourseReset(CourseResetScope.RunStart);
            Call(src, "OnTriggerStay", capsule);
            Assert.AreEqual(2, src.Hits, "reset clears the cooldown");

            src.CourseSetActive(false);
            src.CourseReset(CourseResetScope.RunStart);
            Call(src, "OnTriggerStay", capsule);
            Assert.AreEqual(2, src.Hits, "paused source never hits");

            src.CourseReset(CourseResetScope.FullRestart);
            Assert.AreEqual(0, src.Hits, "full restart clears counters");
        }

        [Test]
        public void BumperDoor_RealOpensFakeBumps_ResetCloses_WithoutCourseRun()
        {
            var doorGo = Make("Door", new Vector3(580f, 10f, 500f));
            doorGo.AddComponent<BoxCollider>().isTrigger = true;
            var panelGo = new GameObject("Panel") { hideFlags = HideFlags.HideAndDontSave };
            panelGo.transform.SetParent(doorGo.transform, false);
            panelGo.transform.localPosition = new Vector3(0.5f, 0f, 0f);
            var solid = panelGo.AddComponent<BoxCollider>();
            var door = doorGo.AddComponent<CourseBumperDoor>();
            door.panel = panelGo.transform;
            door.solid = solid;
            door.hingeLocalPoint = Vector3.zero;
            var actor = MakeActor(new Vector3(580f, 10f, 498.5f), out var capsule);

            HostInitialize(door);
            door.Configure(false);
            Call(door, "OnTriggerEnter", capsule);
            Assert.IsTrue(door.IsOpen, "a real door opens for the player with no CourseRun");
            Assert.AreEqual(1, door.Opens);
            Assert.IsFalse(solid.enabled, "an open real door is passable");

            door.CourseReset(CourseResetScope.RunStart);
            Assert.IsFalse(door.IsOpen, "reset closes it");
            Assert.IsTrue(solid.enabled);

            door.Configure(true);
            Call(door, "OnTriggerEnter", capsule);
            Assert.IsFalse(door.IsOpen, "a fake door stays shut");
            Assert.AreEqual(1, door.Bumps, "and bumps the player (Light tier)");
            Assert.AreEqual(1, actor.ImpactCount(CourseImpactTier.Light));
        }

        [Test]
        public void TumblerSpawner_WarnsReleasesAndResets_WithoutCourseRun()
        {
            var template = Make("CubeTemplate", new Vector3(0f, -500f, 0f));
            template.AddComponent<Rigidbody>();
            template.AddComponent<BoxCollider>();
            var cubePrefab = template.AddComponent<CourseTumbleCube>();
            template.SetActive(false); // like a prefab asset: not in the physics scene

            var spawnerGo = Make("Tumbler", new Vector3(600f, 1000f, 500f));
            var spawner = spawnerGo.AddComponent<CourseTumblerSpawner>();
            spawner.cubePrefab = cubePrefab;
            spawner.firstSpawnDelay = 1f;
            spawner.warningSeconds = 0.5f;
            spawner.interval = 5f;
            spawner.maxAlive = 1;
            spawner.poolSize = 1;
            spawner.playerClearance = 0f;

            HostInitialize(spawner);
            Call(spawner, "Update"); // t = 0: schedules the first warning at firstSpawnDelay
            Assert.IsFalse(spawner.WarningActive);

            SetStandaloneElapsed(spawner, 1.1f);
            Call(spawner, "Update");
            Assert.IsTrue(spawner.WarningActive, "warning starts on the standalone clock");

            SetStandaloneElapsed(spawner, 1.8f); // warning began at ~1.1 + 0.5 s warning
            Call(spawner, "Update");
            Assert.AreEqual(1, spawner.Spawned, "a cube is released after the warning");
            Assert.AreEqual(1, spawner.Alive);

            spawner.CourseSetActive(false);
            Assert.AreEqual(0, spawner.Alive, "pausing the piece recycles its cubes");

            spawner.CourseSetActive(true);
            spawner.CourseReset(CourseResetScope.FullRestart);
            Assert.AreEqual(0, spawner.Spawned, "full restart clears the counters");
            Assert.IsFalse(spawner.WarningActive);
        }

        // ------------------------------------------------------------------------------------------ composition

        /// <summary>
        /// A non-race composition: a moving platform carrying a hazard trigger plus a sweeper, owned by a host that is not a
        /// CourseRun (as a Survival / Area Control stage would own them). The host pauses them for an intro, runs them for Live and
        /// resets them for a retry, through the public piece lifecycle only.
        /// </summary>
        [Test]
        public void MixedComposition_HostOwnsLifecycle_WithoutCourseRun()
        {
            var root = Make("Composition", new Vector3(700f, 10f, 500f));
            var platform = new GameObject("Platform") { hideFlags = HideFlags.HideAndDontSave };
            platform.transform.SetParent(root.transform, false);
            platform.AddComponent<Rigidbody>();
            platform.AddComponent<BoxCollider>();
            var mover = platform.AddComponent<CourseLinearMover>();
            mover.axis = CourseLinearMover.MoveAxis.X;
            mover.space = CourseLinearMover.AxisSpace.World;
            mover.amplitude = 1f;
            mover.period = 2f;
            var hazard = new GameObject("HazardTrigger") { hideFlags = HideFlags.HideAndDontSave };
            hazard.transform.SetParent(platform.transform, false);
            hazard.AddComponent<BoxCollider>().isTrigger = true;
            var src = hazard.AddComponent<CourseImpactSource>();
            src.tier = CourseImpactTier.Light;
            var sweeper = new GameObject("Sweeper") { hideFlags = HideFlags.HideAndDontSave };
            sweeper.transform.SetParent(root.transform, false);
            sweeper.AddComponent<Rigidbody>();
            sweeper.AddComponent<BoxCollider>();
            var rot = sweeper.AddComponent<CourseRotator>();
            rot.degreesPerSecond = 45f;

            var pieces = root.GetComponentsInChildren<CoursePiece>(true);
            Assert.AreEqual(3, pieces.Length);
            Vector3 platformHome = platform.transform.position;

            // Intro: initialise and hold.
            foreach (var p in pieces) { p.CourseInitialize(null); p.CourseReset(CourseResetScope.FullRestart); p.CourseSetActive(false); }
            foreach (var p in pieces) Assert.IsNull(p.Run);
            // Live: activate and advance 0.5 s on the standalone clock.
            foreach (var p in pieces) p.CourseSetActive(true);
            float tm = SetStandaloneElapsed(mover, 0.5f);
            float tr = SetStandaloneElapsed(rot, 0.5f);
            SetStandaloneElapsed(src, 0.5f);
            Call(mover, "Update");
            Call(rot, "Update");
            Assert.AreEqual(platformHome.x + CourseMotion.LinearOffset(tm, 1f, 2f, 0f, 0f, false), platform.transform.position.x, Tol, "platform moved on the host's clock");
            Assert.Greater(platform.transform.position.x, platformHome.x + 0.9f, "about +amplitude after a quarter cycle");
            Assert.AreEqual(CourseMotion.RotatorAngle(tr, 45f, 0f, true), rot.CurrentAngle, Tol, "sweeper advanced about 45 deg/s x 0.5 s");

            var actor = MakeActor(platform.transform.position + new Vector3(0f, 0f, 1f), out var capsule);
            Call(src, "OnTriggerEnter", capsule);
            Assert.AreEqual(1, src.Hits, "the carried hazard hits without a CourseRun");
            Assert.AreEqual(1, actor.ImpactCount(CourseImpactTier.Light));

            // Retry: reset everything to the authored state.
            foreach (var p in pieces) p.CourseReset(CourseResetScope.FullRestart);
            Assert.AreEqual(platformHome.x, platform.transform.position.x, Tol);
            Assert.AreEqual(0f, rot.CurrentAngle, Tol);
            Assert.AreEqual(0, src.Hits);
        }

        // ------------------------------------------------------------------------------------------ still race-bound

        /// <summary>
        /// Documents the pieces that still carry race meaning: without a CourseRun they are inert (no exception, no effect).
        /// They are NOT usable as Survival/Collection/AreaControl objectives without a host interface; that is a known gap.
        /// </summary>
        [Test]
        public void RaceMeaningPieces_AreInertWithoutCourseRun()
        {
            MakeActor(new Vector3(800f, 10f, 500f), out var capsule);

            var cpGo = Make("Checkpoint", new Vector3(800f, 10f, 500f));
            cpGo.AddComponent<BoxCollider>().isTrigger = true;
            var cp = cpGo.AddComponent<CourseCheckpoint>();
            cp.CourseInitialize(null);
            Call(cp, "OnTriggerEnter", capsule);
            Assert.AreEqual(0, cp.Activations, "checkpoint activation needs CourseRun.ActivateCheckpoint");

            var fallGo = Make("FallZone", new Vector3(800f, 10f, 500f));
            fallGo.AddComponent<BoxCollider>().isTrigger = true;
            var fall = fallGo.AddComponent<CourseFallZone>();
            fall.CourseInitialize(null);
            Call(fall, "OnTriggerEnter", capsule);
            Assert.AreEqual(0, fall.PlayerFalls, "falls are handled only by CourseRun.NotifyFall");

            var finGo = Make("FinishZone", new Vector3(800f, 10f, 500f));
            finGo.AddComponent<BoxCollider>().isTrigger = true;
            var fin = finGo.AddComponent<CourseFinishZone>();
            fin.CourseInitialize(null);
            Assert.DoesNotThrow(() => Call(fin, "OnTriggerEnter", capsule));
            Assert.AreEqual(1, fin.PlayerEntries, "the zone only counts entries; finishing is CourseRun.NotifyFinish");
        }
    }
}
