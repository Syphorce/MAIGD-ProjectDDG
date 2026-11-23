using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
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
    /// TNC-LEP-003 S04 EXP-03 (QA S04/S05 M5) — the built Composition crossed with SIMULATED keyboard input against the real
    /// FirstPersonPlayerMotor with Movement_V2: real run-ups, real jumps (Space), real flights and landings, real H15 contacts and the
    /// real CP.02 trigger. Bindings (Input/DeathDebtControls.inputactions): W = forward, Left Shift = sprint (hold), Space = jump.
    /// <para>Input harness rules (as the S03 H09 / S04 EXP-02 input fixtures):</para>
    /// <list type="bullet">
    /// <item>One key change per frame (two Press/Release calls in one frame overwrite each other).</item>
    /// <item>Never call InputSystem.Update(): the queued event must be processed by the player loop's own input update in the frame the
    /// motor reads <c>Jump.WasPressedThisFrame()</c>.</item>
    /// <item>Focus relaxed after base.Setup (IgnoreFocus, all device input to the Game view) and restored in TearDown; in memory only.</item>
    /// <item>The player is at rest before every deselect.</item>
    /// </list>
    /// <para>The jump is pressed when the feet are within <c>lead</c> of the take-off edge (walk 0.45 m, sprint 0.6 m); the press is
    /// read one frame later, and Movement_V2's coyote time (0.1 s) and jump buffer (0.12 s) cover a slow frame. Take-off positions
    /// come from <c>FirstPersonPlayerMotor.Jumped</c>; landings are the first grounded frame after being airborne. Every take-off,
    /// flight and landing is written to the test log against the CrumbleReach arithmetic (walk centre flight 4.86 m, landing window
    /// 1.06–1.86 m into a 3.0 m tile; sprint centre flight 6.73 m, i.e. past a 3.0 m tile).</para>
    /// </summary>
    [Category("LEP003_S04_EXP03")]
    public class Exp03FractureBridgeInputTests : InputTestFixture
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        const float BayOriginZ = 18f;
        const float R = 0.35f;

        Keyboard kb;
        InputSettings.BackgroundBehavior savedBackground;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode savedEditorBehavior;
#endif
        HazardLabController lab;
        HazardLabReactionController r;
        CourseActor actor;
        MovementFeelProfile v2;

        public override void Setup()
        {
            base.Setup();
            var st = InputSystem.settings;
            savedBackground = st.backgroundBehavior;
            st.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            savedEditorBehavior = st.editorInputBehaviorInPlayMode;
            st.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            kb = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
        }

        public override void TearDown()
        {
            var st = InputSystem.settings;
            if (st != null)
            {
                st.backgroundBehavior = savedBackground;
#if UNITY_EDITOR
                st.editorInputBehaviorInPlayMode = savedEditorBehavior;
#endif
            }
            base.TearDown();
        }

        // ------------------------------------------------------------------------------------------------ plumbing
        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V2Path);
#else
            Assert.Ignore("Editor only.");
#endif
            Assert.IsNotNull(v2, "Movement_V2 asset");
            lab = UnityEngine.Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab, "CharacterLab Hazard Lab");
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 15f) yield return null;   // LEP-003 integrator: setup wait 5→15 s (slow Editor; ragdoll build timing), assertion unchanged
            Assert.IsTrue(r.Ready, "ragdoll built");
            lab.traceToConsole = false;
            actor = lab.motor.GetComponent<CourseActor>();
            Assert.IsNotNull(actor);
            for (int i = 0; i < 3; i++) yield return null;
        }

        static IEnumerator Until(Func<bool> cond, float max, string what)
        {
            float t = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t < max) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for: " + what);
        }

        static CourseHazardLabHost FindComposition()
        {
            foreach (var s in HazardLabController.Selectables())
                if (s != null && s.SelectionId.StartsWith("EXP-03") && s.Mode == LabMode.Composition) return s as CourseHazardLabHost;
            Assert.Fail("EXP-03 Composition package not found in CharacterLab");
            return null;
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

        static Collider Named(CourseHazardLabHost host, string name)
        {
            foreach (var t in host.GetComponentsInChildren<Transform>(true))
                if (t.name == name) { var c = t.GetComponent<Collider>(); if (c != null) return c; }
            Assert.Fail(name + " collider not found");
            return null;
        }

        IEnumerator Select(CourseHazardLabHost host)
        {
            Assert.IsTrue(lab.Select(host, "test"), "select accepted: " + lab.LastSelectionResult);
            yield return Until(() => !lab.SelectionBusy, 10f, "switch finished");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation\n" + lab.LastIsolationReport);
            Assert.AreSame(v2, lab.motor.feel, "Movement_V2 while selected");
        }

        IEnumerator DeselectAtRest()
        {
            yield return StopAndRest();
            Assert.IsTrue(lab.Select(null, "test"), "deselect accepted");
            yield return Until(() => !lab.SelectionBusy, 10f, "back to Existing Lab Tests");
            Assert.IsTrue(lab.LastIsolationPassed, "isolation after deselect\n" + lab.LastIsolationReport);
        }

        float Zm { get { return lab.motor.transform.position.z - BayOriginZ; } }
        float PlanarSpeed { get { var v = lab.motor.GetComponent<CharacterController>().velocity; v.y = 0f; return v.magnitude; } }

        /// <summary>One key per frame, asserting it is held afterwards (S03 H09 PressHeld pattern).</summary>
        IEnumerator Hold(KeyControl k)
        {
            Press(k);
            yield return null;
            Assert.IsTrue(k.isPressed, k.name + " is held on the test keyboard" + Diag());
        }

        IEnumerator Let(KeyControl k)
        {
            Release(k);
            yield return null;
            Assert.IsFalse(k.isPressed, k.name + " released" + Diag());
        }

        IEnumerator StopAndRest()
        {
            foreach (var k in new[] { kb.spaceKey, kb.leftShiftKey, kb.wKey }) if (k.isPressed) { Release(k); yield return null; }
            int still = 0;
            float t = Time.realtimeSinceStartup;
            while (still < 5 && Time.realtimeSinceStartup - t < 3f)
            {
                still = PlanarSpeed < 0.05f ? still + 1 : 0;
                yield return null;
            }
            Assert.GreaterOrEqual(still, 5, "player at rest" + Diag());
        }

        string Diag()
        {
            var inp = lab.input;
            var m = lab.motor;
            return " [diag kb.w=" + kb.wKey.isPressed + " kb.shift=" + kb.leftShiftKey.isPressed + " kb.space=" + kb.spaceKey.isPressed +
                   " move=" + (inp != null && inp.Move != null ? inp.Move.ReadValue<Vector2>().ToString("F2") : "n/a") +
                   " motor.input=" + m.InputEnabled + " grounded=" + m.IsGrounded + " planar=" + PlanarSpeed.ToString("F2") +
                   " zModule=" + Zm.ToString("F2") + " x=" + m.transform.position.x.ToString("F2") +
                   " appFocused=" + Application.isFocused + " bg=" + InputSystem.settings.backgroundBehavior + "]";
        }

        // ------------------------------------------------------------------------------------------------ crossing driver
        struct Surf { public string name; public float z0, z1; public bool tile; }
        struct Take { public float z, speed; public string kind; }
        struct Land { public float z; public int surface; }

        sealed class Crossing
        {
            public readonly List<Surf> surfaces = new List<Surf>();
            public readonly List<Take> takeoffs = new List<Take>();
            public readonly List<Land> landings = new List<Land>();
            public readonly List<float> presses = new List<float>();
            public bool reachedP1, fell;
            public Vector3 feetAtRespawn;
            public float maxFrameDt;

            public int SurfaceAt(float z)
            {
                for (int i = 0; i < surfaces.Count; i++) if (z >= surfaces[i].z0 - R && z <= surfaces[i].z1 + R) return i;
                return -1;
            }

            public string Report(float centreFlight, float nearWin, float farWin)
            {
                var sb = new StringBuilder();
                sb.AppendLine("  presses at module z: " + string.Join(", ", presses.ConvertAll(p => p.ToString("F2")).ToArray()));
                for (int k = 0; k < takeoffs.Count; k++)
                {
                    var t = takeoffs[k];
                    int from = SurfaceAt(t.z);
                    string edge = from >= 0 ? (surfaces[from].z1 - t.z).ToString("F2") + " m before " + surfaces[from].name + "'s edge" : "off-surface (coyote)";
                    string landing = "no landing (fell)";
                    if (k < landings.Count)
                    {
                        var l = landings[k];
                        float flight = l.z - t.z;
                        string into = l.surface >= 0 ? (l.z - surfaces[l.surface].z0).ToString("F2") + " m into " + surfaces[l.surface].name : "in a gap";
                        landing = "landed z " + l.z.ToString("F2") + " (" + into + "), flight " + flight.ToString("F2") +
                                  " m vs centre-flight arithmetic " + centreFlight.ToString("F2") + " (Δ " + (flight - centreFlight).ToString("+0.00;-0.00") + ")";
                    }
                    sb.AppendLine("  jump " + (k + 1) + " [" + t.kind + "]: take-off z " + t.z.ToString("F2") + " (" + edge + "), speed " +
                                  t.speed.ToString("F2") + " m/s → " + landing);
                }
                sb.AppendLine("  arithmetic: walk landing window " + nearWin.ToString("F2") + "–" + farWin.ToString("F2") +
                              " m into a 3.0 m tile for take-off 0.8–0 m before the edge; max frame dt " + maxFrameDt.ToString("F3") + " s");
                sb.AppendLine("  outcome: " + (reachedP1 ? "reached P1" : fell ? "fell (fall zone → respawn)" : "neither"));
                return sb.ToString();
            }
        }

        /// <summary>
        /// Real-input crossing of the core: from RP.01 facing +Z, hold W (and Shift when <paramref name="sprint"/>), press Space once per
        /// take-off surface when the feet are within <paramref name="lead"/> of its far edge. Ends on P1, on a respawn, or after 8 s.
        /// </summary>
        IEnumerator Cross(CourseHazardLabHost host, CourseCrumblewalk core, bool sprint, float lead, Crossing c)
        {
            var p0 = Named(host, "M09.P0").bounds;
            var p1 = Named(host, "M09.P1").bounds;
            c.surfaces.Add(new Surf { name = "P0", z0 = p0.min.z - BayOriginZ, z1 = p0.max.z - BayOriginZ });
            for (int i = 0; i < core.TileCount; i++)
            {
                var b = core.GetTileCollider(i).bounds;
                c.surfaces.Add(new Surf { name = core.GetTileId(i), z0 = b.min.z - BayOriginZ, z1 = b.max.z - BayOriginZ, tile = true });
            }
            c.surfaces.Add(new Surf { name = "P1", z0 = p1.min.z - BayOriginZ, z1 = p1.max.z - BayOriginZ });
            int last = c.surfaces.Count - 1;

            Action<FirstPersonPlayerMotor.JumpKind> onJump = k => c.takeoffs.Add(new Take { z = Zm, speed = PlanarSpeed, kind = k.ToString() });
            lab.motor.Jumped += onJump;
            bool spaceDown = false;
            try
            {
                int respawns0 = actor.Respawns;
                yield return Hold(kb.wKey);
                if (sprint) yield return Hold(kb.leftShiftKey);
                bool wasGrounded = lab.motor.IsGrounded;
                var pressedOn = new HashSet<int>();
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 8f)
                {
                    yield return null;
                    c.maxFrameDt = Mathf.Max(c.maxFrameDt, Time.deltaTime);
                    if (actor.Respawns > respawns0) { c.fell = true; c.feetAtRespawn = lab.motor.transform.position; break; }
                    float z = Zm;
                    bool g = lab.motor.IsGrounded;
                    int s = c.SurfaceAt(z);
                    // a landing = first grounded frame after a take-off (landing k belongs to jump k; mid-walk ground flicker ignored)
                    if (!wasGrounded && g && c.takeoffs.Count > c.landings.Count) c.landings.Add(new Land { z = z, surface = s });
                    wasGrounded = g;
                    if (g && s == last && z >= c.surfaces[last].z0 + 0.5f) { c.reachedP1 = true; break; }
                    if (spaceDown) { Release(kb.spaceKey); spaceDown = false; continue; }   // one key change per frame
                    if (g && s >= 0 && s < last && !pressedOn.Contains(s) && c.surfaces[s].z1 - z <= lead)
                    {
                        Press(kb.spaceKey);
                        spaceDown = true;
                        pressedOn.Add(s);
                        c.presses.Add(z);
                    }
                }
            }
            finally { lab.motor.Jumped -= onJump; }
            if (spaceDown) { Release(kb.spaceKey); yield return null; }
            if (sprint) yield return Let(kb.leftShiftKey);
            yield return Let(kb.wKey);
        }

        static void AssertNoSkip(Crossing c, string ctx)
        {
            int prev = 0;   // starts on P0
            foreach (var l in c.landings)
            {
                if (l.surface < 0) continue;   // grazing contact in a gap: not a landing surface
                Assert.LessOrEqual(l.surface - prev, 1, ctx + ": landed on " + c.surfaces[l.surface].name + " after " + c.surfaces[prev].name + " — a tile was skipped");
                prev = Math.Max(prev, l.surface);
            }
        }

        // ------------------------------------------------------------------------------------------------ tests

        /// <summary>
        /// M5: WALK + JUMP across the 4-tile core with real input. Every jump lands on the next surface (no skip, no fall), all four
        /// tiles crack (CracksSinceReset == 4), the real CP.02 trigger activates on arrival, no Health change. Take-offs, flights and
        /// landings are logged against the CrumbleReach arithmetic; flights are asserted within a frame-rate tolerance of it.
        /// </summary>
        [UnityTest]
        public IEnumerator EXP03_I01_Composition_RealInputWalkJumps_TouchAllFourCoreTiles()
        {
            yield return Load();
            var host = FindComposition();
            yield return Select(host);
            var core = Group(host, "H15_Core");
            Assert.IsTrue(core.PieceActive, "Composition armed after S8");
            var run = host.run;
            var cp1 = Cp(host, "M09.CP.01"); var cp2 = Cp(host, "M09.CP.02");
            int hp0 = lab.health.Current;
            var m = CrumbleMotorModel.MovementV2;
            float centre = (float)CrumbleReach.CentreFlight(m.walkSpeed, m.jumpHeight, m.gravity);
            double nearW, farW;
            CrumbleReach.WalkLandingWindow(3.0, m, out nearW, out farW);

            lab.motor.Teleport(cp1.RespawnPosition, 0f);                    // RP.01, facing +Z, at rest
            yield return Until(() => lab.motor.IsGrounded, 2f, "grounded at RP.01");
            var c = new Crossing();
            yield return Cross(host, core, false, 0.45f, c);
            string rep = c.Report(centre, (float)nearW, (float)farW);
            TestContext.WriteLine("[LEP003 EXP-03 I01 walk crossing]\n" + rep);
            Debug.Log("[LEP003 EXP-03 I01 walk crossing]\n" + rep);

            Assert.IsTrue(c.reachedP1 && !c.fell, "walked and jumped onto P1 without falling\n" + rep + Diag());
            Assert.AreEqual(4, core.CracksSinceReset, "all four core tiles touched and cracked\n" + rep);
            Assert.AreEqual(5, c.takeoffs.Count, "five jumps: P0→C1→C2→C3→C4→P1\n" + rep);
            Assert.GreaterOrEqual(c.landings.Count, 5, rep);
            AssertNoSkip(c, "walk");
            for (int k = 0; k < 5; k++)
            {
                var l = c.landings[k];
                Assert.AreEqual(k + 1, l.surface, "jump " + (k + 1) + " lands on " + c.surfaces[k + 1].name + "\n" + rep);
                float flight = l.z - c.takeoffs[k].z;
                // centre flight 4.86 m; the discrete motor (Update dt) and the one-frame landing detection add ≈ ±0.3 m
                Assert.That(flight, Is.InRange(centre - 0.6f, centre + 0.6f), "jump " + (k + 1) + " flight vs arithmetic\n" + rep);
            }
            Assert.AreSame(cp2, run.ActiveCheckpoint, "the real CP.02 trigger fired on arrival (CharacterController motion)\n" + rep);
            Assert.AreEqual(0, run.FallCount);
            Assert.AreEqual(hp0, lab.health.Current, "no Health change");
            Assert.AreEqual(S.Controlled, r.Current);
            yield return DeselectAtRest();
        }

        /// <summary>
        /// M5: SPRINT attempt to skip. Sprint centre flight 6.73 m is shorter than the 9.0 m needed to reach a non-consecutive tile, so the
        /// sprinter either touches every tile (reaches P1 with 4 cracks) or overshoots a 3.0 m tile and falls into FZ.01 — both acceptable.
        /// Asserted either way: no landing ever skips a surface; a fall costs no Health and returns to the active checkpoint (CP.01).
        /// </summary>
        [UnityTest]
        public IEnumerator EXP03_I02_Composition_RealInputSprintSkipAttempt_TouchesEveryTileOrFalls()
        {
            yield return Load();
            var host = FindComposition();
            yield return Select(host);
            var core = Group(host, "H15_Core");
            var run = host.run;
            var cp1 = Cp(host, "M09.CP.01");
            int hp0 = lab.health.Current;
            var m = CrumbleMotorModel.MovementV2;
            float centre = (float)CrumbleReach.CentreFlight(m.sprintSpeed, m.jumpHeight, m.gravity);
            double nearW, farW;
            CrumbleReach.WalkLandingWindow(3.0, m, out nearW, out farW);

            lab.motor.Teleport(cp1.RespawnPosition, 0f);
            yield return Until(() => lab.motor.IsGrounded, 2f, "grounded at RP.01");
            var c = new Crossing();
            yield return Cross(host, core, true, 0.6f, c);
            string rep = c.Report(centre, (float)nearW, (float)farW);
            TestContext.WriteLine("[LEP003 EXP-03 I02 sprint skip attempt] (sprint centre flight " + centre.ToString("F2") + " m)\n" + rep);
            Debug.Log("[LEP003 EXP-03 I02 sprint skip attempt]\n" + rep);

            Assert.IsTrue(c.reachedP1 || c.fell, "the attempt ended on P1 or in the fall zone\n" + rep + Diag());
            Assert.GreaterOrEqual(c.takeoffs.Count, 1, "at least one sprint jump was made\n" + rep);
            Assert.Greater(c.takeoffs[0].speed, 7.5f, "sprint engaged at the first take-off (walk is 6.5 m/s)\n" + rep);
            AssertNoSkip(c, "sprint");
            if (c.reachedP1)
                Assert.AreEqual(4, core.CracksSinceReset, "a sprinter who reaches P1 touched every core tile\n" + rep);
            else
            {
                Assert.GreaterOrEqual(run.FallCount, 1, "the fall zone caught the sprinter\n" + rep);
                Assert.AreSame(cp1, run.ActiveCheckpoint, "active checkpoint still CP.01");
                Vector3 d = c.feetAtRespawn - cp1.RespawnPosition; d.y = 0f;
                Assert.Less(d.magnitude, 0.2f, "returned to RP.01\n" + rep);
            }
            Assert.AreEqual(hp0, lab.health.Current, "no Health change");
            Assert.AreEqual(S.Controlled, r.Current, "no knockdown");
            yield return DeselectAtRest();
        }
    }
}
