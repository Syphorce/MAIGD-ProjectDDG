using System;
using System.Collections;
using System.Globalization;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.Controls;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// QA-002 Level 2 functional smoke test, profile "MovementLab". One bounded run through the real lab scene, driven
    /// only by Keyboard/Mouse events; checks read the motor's actual position, grounding and the lab's state. Expected
    /// gap outcomes come from the active movement values, never from the test. Run it with
    /// DeathDebt.Editor.SmokeTestRunner.Run("MovementLab") (or Death Debt > Tests > Smoke).
    /// Fault injection (env DD_SMOKE_FAULT, set by the runner; runtime only, reverted on Play Mode exit):
    /// BlockLane = a wall in front of the lane start; NoFloorCollider = the floor collider is disabled before the jump checks.
    /// </summary>
    public class MovementLabSmokeTest : MovementLabFixture
    {
        public const string SmokeCategory = "Smoke.MovementLab";
        public const string FaultEnv = "DD_SMOKE_FAULT";
        const float PosTol = 0.05f;
        /// <summary>Gap outcomes predicted within this margin (m) of the edge are reported as INFO, not asserted.</summary>
        const float GapMargin = 0.25f;

        SmokeLedger ledger;
        Bounds floor;
        string fallThrough;
        bool watching;

        static readonly (string, string, string)[] Plan =
        {
            ("A1", "P0", "Scene loads; player spawns at the lane station, grounded"),
            ("A2", "P0", "Intended movement controller active (motor, CharacterController, Experimental profile)"),
            ("A3", "P0", "W/S/A/D move the player in the yaw-relative direction at the profile speed"),
            ("A4", "P1", "Mouse turns yaw and pitch; W then moves along the new yaw"),
            ("A5", "P0", "Jump on flat floor reaches the profile jump height and lands on the floor"),
            ("A6", "P1", "Staircase walk reaches the 1 m ledge, grounded"),
            ("A7", "P0", "No fall-through: never below the floor surface over the floor; a 3 m drop lands on the floor"),
            ("A8", "P1", "Walking off the ledge lands on the floor"),
            ("A9a", "P1", "2 m gap jump: outcome matches the movement values"),
            ("A9b", "P1", "3 m gap jump: outcome matches the movement values"),
            ("A10", "P1", "F9 switches Experimental <-> Baseline, with the jump-forgiveness behaviour changing"),
            ("A11", "P1", "F10 selects the next station, teleports and sets the restart point"),
            ("A12", "P1", "R restarts at the current station"),
            ("A13", "P0", "Walking off the course triggers automatic recovery at the station"),
            ("A14", "P0", "No logged errors/exceptions; final player state grounded and finite"),
        };

        [UnityTest, Category(SmokeCategory), Timeout(110000)]
        public IEnumerator MovementLab_Smoke()
        {
            string fault = Environment.GetEnvironmentVariable(FaultEnv);
            if (!string.IsNullOrEmpty(fault) && fault != "BlockLane" && fault != "NoFloorCollider")
                throw new ArgumentException($"Unknown smoke fault '{fault}'");
            if (!string.IsNullOrEmpty(fault)) TestContext.WriteLine("SMOKE-FAULT " + fault);
            ledger = new SmokeLedger(Plan);
            yield return Body(fault);
            watching = false;
            ledger.Finish();
        }

        /// <summary>If the run was cut short (exception, timeout), still report every check; unreached ones as NOT-RUN.</summary>
        public override void TearDown()
        {
            watching = false;
            if (ledger != null && !ledger.Finished)
            {
                try { ledger.Finish(); }
                catch (AssertionException) { } // the test has already failed; the lines are what matters here
            }
            ledger = null;
            base.TearDown();
        }

        IEnumerator Body(string fault)
        {
            yield return LoadLab();
            var restart = UnityEngine.Object.FindFirstObjectByType<RestartController>();
            var lane = lab.stations[LaneStation];
            var ledgeStation = lab.stations[LedgeStation];
            floor = BoundsOf("Floor");
            float floorTop = floor.max.y;

            // A1/A2: P0, nothing else is meaningful without them.
            var p = motor.transform.position;
            if (!ledger.Check("A1", Near(p, lane.position) && motor.IsGrounded,
                    $"pos {V(p)} station {V(lane.position)} grounded={motor.IsGrounded}")) yield break;
            var cc = motor.GetComponent<CharacterController>();
            if (!ledger.Check("A2", motor.enabled && cc.enabled && motor.InputEnabled && lab.motor == motor && motor.feel == lab.experimentalProfile,
                    $"motor={motor.enabled} cc={cc.enabled} input={motor.InputEnabled} profile={(motor.feel != null ? motor.feel.name : "none")}")) yield break;

            if (fault == "BlockLane")
            {
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "SMOKE_FAULT_BlockLane";
                wall.transform.position = lane.position + lane.forward * 1.2f + Vector3.up;
                wall.transform.rotation = lane.rotation;
                wall.transform.localScale = new Vector3(4f, 2f, 0.3f);
            }
            watching = true;

            // A3: four directions from the lane start.
            float speed = motor.EffectiveMoveSpeed;
            string a3 = "";
            bool a3ok = true;
            foreach (var (key, dir) in new[] { (keyboard.wKey, "fwd"), (keyboard.sKey, "back"), (keyboard.aKey, "left"), (keyboard.dKey, "right") })
            {
                yield return Settle(lane.position, lane.eulerAngles.y);
                var axis = dir == "fwd" ? motor.transform.forward : dir == "back" ? -motor.transform.forward
                         : dir == "left" ? -motor.transform.right : motor.transform.right;
                var start = motor.transform.position;
                Press(key);
                yield return Step(24);
                Release(key);
                var d = Flat(motor.transform.position - start);
                float along = Vector3.Dot(d, axis), side = (d - axis * along).magnitude;
                bool ok = along >= 0.7f * speed * 24 * Dt && side < 0.1f;
                a3ok &= ok;
                a3 += $"{dir} {along:F2}m/side {side:F2} ; ";
            }
            ledger.Check("A3", a3ok, $"{a3}min {0.7f * speed * 24 * Dt:F2}m at {speed:F2} m/s");

            // A4: look, then walk along the new yaw.
            yield return Settle(lane.position, lane.eulerAngles.y);
            float yaw0 = motor.Yaw, pitch0 = rig.Pitch;
            for (int i = 0; i < 10; i++) { Set(mouse.delta, new Vector2(30f, 0f)); yield return null; }
            Set(mouse.delta, Vector2.zero);
            yield return Step(6);
            for (int i = 0; i < 10; i++) { Set(mouse.delta, new Vector2(0f, 20f)); yield return null; }
            Set(mouse.delta, Vector2.zero);
            yield return Step(6);
            float dYaw = Mathf.DeltaAngle(yaw0, motor.Yaw), dPitch = rig.Pitch - pitch0;
            var from = motor.transform.position;
            Press(keyboard.wKey);
            yield return Step(24);
            Release(keyboard.wKey);
            var walk = Flat(motor.transform.position - from);
            float angle = walk.magnitude > 0.01f ? Vector3.Angle(walk, motor.transform.forward) : 180f;
            ledger.Check("A4", Mathf.Abs(dYaw) > 1f && Mathf.Abs(dPitch) > 0.5f && angle < 5f && walk.magnitude > 1f,
                $"dYaw {dYaw:F1} dPitch {dPitch:F1} walk {walk.magnitude:F2}m at {angle:F1} deg from facing");

            if (fault == "NoFloorCollider")
            {
                var col = GameObject.Find("Floor")?.GetComponent<Collider>();
                if (col != null) col.enabled = false;
            }

            // A5: flat jump.
            yield return Settle(lane.position, lane.eulerAngles.y);
            float floorY = Y, h = JumpHeight;
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            float apex = Y;
            bool left = false;
            for (int i = 0; i < 120; i++)
            {
                yield return Step(1);
                apex = Mathf.Max(apex, Y);
                if (!motor.IsGrounded) left = true;
                else if (left) break;
            }
            float rise = apex - floorY;
            ledger.Check("A5", left && rise >= 0.8f * h && rise <= 1.2f * h && motor.IsGrounded && Mathf.Abs(Y - floorTop) < PosTol,
                $"rise {rise:F3}m (profile {h:F2}m) landed grounded={motor.IsGrounded} y={Y:F3}");

            // A7 (part 1): drop from 3 m onto the floor.
            motor.Teleport(lane.position + Vector3.up * 3f, lane.eulerAngles.y);
            yield return Step(90);
            bool dropOk = motor.IsGrounded && Mathf.Abs(Y - floorTop) < PosTol;
            string drop = $"3 m drop: grounded={motor.IsGrounded} y={Y:F3}";

            // A6: stairs to the ledge.
            var ledge = BoundsOf("Ledge");
            var step1 = BoundsOf("Step_0.25");
            yield return Settle(new Vector3(ledge.center.x, floorTop, step1.min.z - 1.5f), 0f);
            Press(keyboard.wKey);
            for (int i = 0; i < 240 && motor.transform.position.z < ledge.center.z; i++) yield return Step(1);
            Release(keyboard.wKey);
            yield return Step(6);
            ledger.Check("A6", motor.IsGrounded && Mathf.Abs(Y - ledge.max.y) < PosTol && motor.transform.position.z >= ledge.center.z - 0.2f,
                $"y {Y:F3} (ledge {ledge.max.y:F2}) z {motor.transform.position.z:F2} grounded={motor.IsGrounded}");

            // A8: walk off the side of the ledge.
            yield return Settle(ledgeStation.position, ledgeStation.eulerAngles.y);
            Press(keyboard.dKey);
            for (int i = 0; i < 120 && Y > ledge.max.y - 0.5f; i++) yield return Step(1);
            Release(keyboard.dKey);
            for (int i = 0; i < 120 && !motor.IsGrounded; i++) yield return Step(1);
            yield return Step(4);
            ledger.Check("A8", motor.IsGrounded && Mathf.Abs(Y - floorTop) < PosTol, $"after walk-off y {Y:F3} grounded={motor.IsGrounded}");

            // A9: the two gaps, each from a controlled start on the platform before it.
            var plat2 = BoundsOf("Platform_After2mGap");
            var plat3 = BoundsOf("Platform_After3mGap");
            yield return Settle(ledgeStation.position, ledgeStation.eulerAngles.y);
            yield return GapJump("A9a", ledge, plat2, floorTop);
            yield return Settle(new Vector3(plat2.center.x, plat2.max.y, plat2.min.z + 0.5f), 0f);
            yield return GapJump("A9b", plat2, plat3, floorTop);
            watching = false;
            ledger.Check("A7", dropOk && fallThrough == null, $"{drop}; watch: {fallThrough ?? "never below the floor surface over the floor"}");

            // A10: F9, checked by behaviour (a press 3 frames after walking off the ledge, inside the 0.10 s coyote window).
            var jumped = new bool[1];
            yield return LatePress(ledgeStation, 3, jumped);
            bool expJump = jumped[0];
            yield return Tap(keyboard.f9Key);
            bool toBaseline = motor.feel == lab.baselineProfile && !lab.ExperimentalActive;
            yield return LatePress(ledgeStation, 3, jumped);
            bool baseJump = jumped[0];
            yield return Tap(keyboard.f9Key);
            bool back = lab.ExperimentalActive;
            ledger.Check("A10", toBaseline && back && expJump && !baseJump,
                $"F9->Baseline {toBaseline}, F9->Experimental {back}; late press jumped: Experimental {expJump}, Baseline {baseJump}");

            // A11: F10 cycles every station (lane -> ledge -> P06 route stations -> lane).
            yield return Tap(keyboard.f10Key);
            yield return Frames(4);
            bool atLedge = lab.StationIndex == LedgeStation && restart.spawnPoint == ledgeStation && Near(motor.transform.position, ledgeStation.position);
            bool routeOk = true;
            for (int s = 2; s < lab.stations.Length; s++)
            {
                yield return Tap(keyboard.f10Key);
                yield return Frames(4);
                routeOk &= lab.StationIndex == s && Near(motor.transform.position, lab.stations[s].position);
            }
            yield return Tap(keyboard.f10Key);
            yield return Frames(4);
            bool atLane = lab.StationIndex == LaneStation && restart.spawnPoint == lane && Near(motor.transform.position, lane.position);
            ledger.Check("A11", atLedge && routeOk && atLane,
                $"after 1st F10 at ledge station {atLedge}; route stations 2..{lab.stations.Length - 1} reached {routeOk}; wraps back to lane {atLane}");

            // A12: walk away, then R.
            yield return Settle(lane.position, lane.eulerAngles.y);
            Press(keyboard.wKey);
            yield return Frames(30);
            Release(keyboard.wKey);
            yield return null; // one keyboard event per frame: a same-frame R press would re-send W as held
            float away = Flat(motor.transform.position - lane.position).magnitude;
            yield return Tap(keyboard.rKey);
            yield return Frames(4);
            ledger.Check("A12", away > 1f && Near(motor.transform.position, lane.position) && motor.IsGrounded,
                $"walked {away:F2}m away, after R at {V(motor.transform.position)} grounded={motor.IsGrounded}");

            // A13: walk off the floor edge; the lab must bring the player back.
            int resets = lab.FallResets;
            yield return Settle(new Vector3(floor.max.x - 1f, floorTop, lane.position.z), 90f);
            Press(keyboard.wKey);
            for (int i = 0; i < 300 && lab.FallResets == resets; i++) yield return null;
            Release(keyboard.wKey);
            yield return Frames(8);
            ledger.Check("A13", lab.FallResets == resets + 1 && Near(motor.transform.position, lane.position, 0.5f) && motor.IsGrounded,
                $"resets {resets}->{lab.FallResets}, at {V(motor.transform.position)} grounded={motor.IsGrounded}");

            var end = motor.transform.position;
            bool finite = !float.IsNaN(end.x + end.y + end.z) && !float.IsInfinity(end.x + end.y + end.z);
            ledger.Check("A14", ledger.Exceptions == 0 && finite && motor.IsGrounded && motor.InputEnabled,
                $"errors/exceptions {ledger.Exceptions}, final {V(end)} grounded={motor.IsGrounded}");
        }

        /// <summary>
        /// Runs at the gap, presses Jump just before the edge and records where the jump took off. The expected outcome is
        /// the ballistic reach of the active values (speed x airtime, plus the capsule radius) against the distance from
        /// takeoff to the far platform.
        /// </summary>
        IEnumerator GapJump(string id, Bounds from, Bounds to, float floorTop)
        {
            float takeoffZ = float.NaN;
            void OnJump(FirstPersonPlayerMotor.JumpKind k) { if (float.IsNaN(takeoffZ)) takeoffZ = motor.transform.position.z; }
            motor.Jumped += OnJump;
            Press(keyboard.wKey);
            yield return Step(1); // never a second keyboard event in the same frame
            for (int i = 0; i < 240 && motor.transform.position.z < from.max.z - 0.3f; i++) yield return Step(1);
            Press(keyboard.spaceKey);
            yield return Step(1);
            Release(keyboard.spaceKey);
            bool air = false;
            for (int i = 0; i < 150; i++)
            {
                yield return Step(1);
                if (!motor.IsGrounded) air = true;
                else if (air) break;
            }
            Release(keyboard.wKey);
            yield return Step(4);
            motor.Jumped -= OnJump;

            float g = Mathf.Abs(Gravity), h = JumpHeight, speed = motor.EffectiveMoveSpeed, r = motor.tuning.playerRadius;
            float reach = speed * 2f * Mathf.Sqrt(2f * h / g) + r;
            float required = to.min.z - takeoffZ;
            float margin = reach - required;
            var pos = motor.transform.position;
            bool onTarget = motor.IsGrounded && Mathf.Abs(pos.y - to.max.y) < PosTol && pos.z > to.min.z - r && pos.z < to.max.z + r;
            bool onFloor = motor.IsGrounded && Mathf.Abs(pos.y - floorTop) < PosTol;
            string outcome = onTarget ? "landed on the far platform" : onFloor ? "dropped to the floor" : $"other (y {pos.y:F2}, grounded {motor.IsGrounded})";
            string detail = string.Format(CultureInfo.InvariantCulture,
                "takeoff z {0:F2}, needs {1:F2}m, predicted reach {2:F2}m (margin {3:F2}) at {4:F2} m/s / {5:F2} m / g {6:F0}: {7}",
                takeoffZ, required, reach, margin, speed, h, -g, outcome);
            if (float.IsNaN(takeoffZ)) ledger.Check(id, false, "no takeoff: " + detail);
            else if (margin >= GapMargin) ledger.Check(id, onTarget, "expected to cross; " + detail);
            else if (margin <= -GapMargin) ledger.Check(id, onFloor, "expected to fall short; " + detail);
            else ledger.Info(id, "too close to call; " + detail);
        }

        /// <summary>Walks off the ledge's far edge and presses Jump on the given airborne frame; true if it launched.</summary>
        IEnumerator LatePress(Transform station, int airborneFrames, bool[] jumped)
        {
            yield return Settle(station.position, station.eulerAngles.y);
            Press(keyboard.wKey);
            for (int i = 0; i < 120 && motor.IsGrounded; i++) yield return null;
            yield return Frames(airborneFrames - 1);
            float before = Y;
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            float peak = Y;
            for (int i = 0; i < 4; i++) { yield return null; peak = Mathf.Max(peak, Y); }
            jumped[0] = peak > before + 0.02f;
            Release(keyboard.wKey);
            yield return Frames(60);
        }

        IEnumerator Tap(KeyControl key)
        {
            Press(key);
            yield return null;
            Release(key);
            yield return null;
        }

        /// <summary>Controlled spawn: teleports and lets the capsule settle (no assertion, so the run always reports).</summary>
        IEnumerator Settle(Vector3 position, float yaw)
        {
            motor.Teleport(position, yaw);
            yield return Step(6);
        }

        /// <summary>Advances frames while watching for fall-through over the floor.</summary>
        IEnumerator Step(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                yield return null;
                if (!watching || fallThrough != null) continue;
                var p = motor.transform.position;
                if (p.x > floor.min.x && p.x < floor.max.x && p.z > floor.min.z && p.z < floor.max.z && p.y < floor.max.y - 0.1f)
                    fallThrough = $"below the floor at {V(p)}";
            }
        }

        float JumpHeight => motor.feel != null && motor.feel.overrideMovement ? motor.feel.jumpHeight : motor.tuning.jumpHeight;
        float Gravity => motor.feel != null && motor.feel.overrideMovement ? motor.feel.gravity : motor.tuning.gravity;

        static Bounds BoundsOf(string name)
        {
            var go = GameObject.Find(name);
            if (go == null) throw new InvalidOperationException($"Course geometry '{name}' missing (rebuild the Movement Lab scene)");
            return go.GetComponent<Renderer>().bounds;
        }

        static bool Near(Vector3 a, Vector3 b, float tol = PosTol) => Mathf.Abs(a.x - b.x) < tol && Mathf.Abs(a.y - b.y) < tol && Mathf.Abs(a.z - b.z) < tol;
        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
        static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:F2},{1:F2},{2:F2})", v.x, v.y, v.z);
    }
}
