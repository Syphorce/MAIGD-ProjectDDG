using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DeathDebt.Core.Profile;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>Same isolation as the production PlayMode suite: in-memory profile, no Title/Shop front end.</summary>
    [SetUpFixture]
    public class MovementLabTestEnvironment
    {
        [OneTimeSetUp]
        public void Setup()
        {
            ProfileHost.StoreFactoryOverride = () => new MemoryProfileStore();
            MetaFlowView.SuppressFrontEnd = true;
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            ProfileHost.StoreFactoryOverride = null;
            MetaFlowView.SuppressFrontEnd = false;
        }
    }

    /// <summary>
    /// Shared harness for the Movement R&D tests. Every frame is exactly 1/60 s (Time.captureDeltaTime), so motor
    /// traces are deterministic and timing windows can be measured in whole frames.
    /// Input timing: a key pressed after frame N's yield is seen by the motor in frame N+1.
    /// </summary>
    public abstract class MovementLabFixture : InputTestFixture
    {
        public const string LabScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/MovementLab.unity";
        public const string ArenaSceneName = "Exp1B_Arena";
        public const float Dt = 1f / 60f;
        public const int LaneStation = 0, LedgeStation = 1;

        protected Keyboard keyboard;
        protected Mouse mouse;
        protected FirstPersonPlayerMotor motor;
        protected CameraComfortController rig;
        protected MovementLabController lab;

        /// <summary>Evidence folder for traces (outside the repo): env DD_MOVEMENT_LOG_DIR, else the temp cache.</summary>
        public static string EvidenceDir
        {
            get
            {
                var dir = Environment.GetEnvironmentVariable("DD_MOVEMENT_LOG_DIR");
                return string.IsNullOrEmpty(dir) ? Application.temporaryCachePath : dir;
            }
        }

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            Time.captureDeltaTime = Dt;
        }

        public override void TearDown()
        {
            Time.captureDeltaTime = 0f;
            base.TearDown();
        }

        protected IEnumerator LoadLab()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("The Movement Lab tests run in the Editor only.");
#endif
            lab = UnityEngine.Object.FindFirstObjectByType<MovementLabController>();
            Assert.IsNotNull(lab, "MovementLab scene not built (Death Debt > Movement R&D > Build Movement Lab Scene)");
            // MOVE-V1 (HCD D8): the lab now starts in third person. Every test written before V1 assumes the first-person
            // camera, so tests start in first person; third-person tests switch with SetThirdPerson(true, instant: true).
            var view = UnityEngine.Object.FindFirstObjectByType<ThirdPersonCameraRig>();
            if (view != null) view.SetThirdPerson(false, instant: true);
            yield return BindPlayer();
        }

        /// <summary>The production arena with spawning off, so the scripted sequence can't be cut short by hits.</summary>
        protected IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync(ArenaSceneName, LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop();
            UnityEngine.Object.FindFirstObjectByType<HazardSpawner>().spawningEnabled = false;
            yield return BindPlayer();
        }

        /// <summary>The lab starts on the Experimental profile; tests of the production jump rule switch to Baseline first.</summary>
        protected void ForceBaseline() => motor.feel = lab.baselineProfile;

        IEnumerator BindPlayer()
        {
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            rig = UnityEngine.Object.FindFirstObjectByType<CameraComfortController>();
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            Assert.IsNotNull(motor, "Player motor missing from scene");
            comfort.persist = false;
            comfort.Load();
            yield return Frames(10);
        }

        protected static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        protected IEnumerator SettleAt(int station)
        {
            var t = lab.stations[station];
            motor.Teleport(t.position, t.eulerAngles.y);
            yield return Frames(6);
            Assert.IsTrue(motor.IsGrounded, $"Not grounded after settling at {t.name}");
        }

        protected float Y => motor.transform.position.y;

        // ---------- Scripted sequence and trace ----------

        public const int SequenceFrames = 360;

        /// <summary>
        /// 6 s of mixed input: walk, jump while moving, diagonal, yaw + pitch, back-pedal with two jumps (the second
        /// pressed around landing), walk again, idle. Never two keyboard events in one frame (fixture events carry
        /// the whole device state).
        /// </summary>
        protected void ApplySequenceInput(int f)
        {
            switch (f)
            {
                case 30: Press(keyboard.wKey); break;
                case 60: Press(keyboard.spaceKey); break;
                case 61: Release(keyboard.spaceKey); break;
                case 90: Press(keyboard.dKey); break;
                case 120: Release(keyboard.wKey); break;
                case 150: Release(keyboard.dKey); break;
                case 151: Press(keyboard.sKey); break;
                case 170: Press(keyboard.spaceKey); break;
                case 171: Release(keyboard.spaceKey); break;
                case 200: Press(keyboard.spaceKey); break;
                case 201: Release(keyboard.spaceKey); break;
                case 210: Release(keyboard.sKey); break;
                case 211: Press(keyboard.wKey); break;
                case 300: Release(keyboard.wKey); break;
            }
            if (f >= 120 && f < 130) Set(mouse.delta, new Vector2(30f, 20f));
            else if (f == 130) Set(mouse.delta, Vector2.zero);
        }

        protected IEnumerator RecordSequence(List<string> rows)
        {
            rows.Add("frame,x,y,z,yaw,pitch,eyeY,grounded");
            for (int f = 0; f < SequenceFrames; f++)
            {
                ApplySequenceInput(f);
                yield return null;
                var p = motor.transform.position;
                rows.Add(string.Format(CultureInfo.InvariantCulture, "{0},{1:F5},{2:F5},{3:F5},{4:F4},{5:F4},{6:F5},{7}",
                    f, p.x, p.y, p.z, motor.Yaw, rig.Pitch, rig.transform.position.y, motor.IsGrounded ? 1 : 0));
            }
        }

        protected static string GoldenPath(string name) =>
            Path.Combine(Application.dataPath, "DeathDebt/Experimental/MovementLab/Tests/Fixtures", $"golden_{name}.csv");

        /// <summary>Writes the trace to the evidence folder, then compares it with the committed golden (recorded on 28f442b).</summary>
        protected static void CompareWithGolden(string name, List<string> rows) => CompareWithGolden(name, rows, 1e-4);

        /// <summary>
        /// Compares with a per-call tolerance in metres (parsed as double, so float parsing never adds error). The MOVE-V1
        /// isolation goldens use 1e-5 m, the approved P03 §10 R-ISO-01 tolerance; the traces are written with 5 decimals, so
        /// 1e-5 is one stored quantum (a tiny epsilon absorbs decimal representation only).
        /// </summary>
        protected static void CompareWithGolden(string name, List<string> rows, double tolerance)
        {
            Directory.CreateDirectory(EvidenceDir);
            string outPath = Path.Combine(EvidenceDir, $"trace_{name}.csv");
            File.WriteAllLines(outPath, rows);
            string golden = GoldenPath(name);
            if (!File.Exists(golden)) Assert.Inconclusive($"No golden trace yet; this run's trace is at {outPath}");
            var expected = File.ReadAllLines(golden);
            Assert.AreEqual(expected.Length, rows.Count, "Trace length");
            for (int i = 1; i < expected.Length; i++)
            {
                var a = expected[i].Split(',');
                var b = rows[i].Split(',');
                for (int c = 1; c < a.Length; c++)
                {
                    double x = double.Parse(a[c], CultureInfo.InvariantCulture), y = double.Parse(b[c], CultureInfo.InvariantCulture);
                    if (System.Math.Abs(x - y) > tolerance + 1e-9)
                        Assert.Fail($"Trace diverges from the golden at frame {a[0]} column {expected[0].Split(',')[c]}: golden {a[c]} vs now {b[c]} (trace {outPath})");
                }
            }
        }

        // ---------- Jump timing probes ----------

        /// <summary>
        /// Walks off the ledge and presses Jump so the motor sees the press <paramref name="airborneFrames"/> frames
        /// after its last grounded frame (1 = the first airborne frame). True if that press launched a jump.
        /// </summary>
        protected IEnumerator LatePressTrial(int airborneFrames, bool[] jumped)
        {
            yield return SettleAt(LedgeStation);
            Press(keyboard.wKey);
            int guard = 0;
            while (motor.IsGrounded && guard++ < 120) yield return null; // this frame's Move left the ground
            Assert.Less(guard, 120, "Never walked off the ledge");
            yield return Frames(airborneFrames - 1);
            float before = Y;
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            float peak = Y;
            for (int i = 0; i < 4; i++) { yield return null; peak = Mathf.Max(peak, Y); }
            jumped[0] = peak > before + 0.02f;
            Release(keyboard.wKey);
            yield return null;
        }

        /// <summary>Frames from a jump press (seen by the motor) to the motor's first grounded frame after landing, on flat floor.</summary>
        protected IEnumerator MeasureAirborneFrames(int[] result)
        {
            yield return SettleAt(LaneStation);
            Press(keyboard.spaceKey);
            yield return null; // motor frame 0: takeoff
            Release(keyboard.spaceKey);
            int frames = 0;
            do { yield return null; frames++; } while (!motor.IsGrounded && frames < 300);
            // The motor reads the landing one frame later.
            result[0] = frames + 1;
            yield return Frames(3);
        }

        /// <summary>
        /// Jumps on flat floor, then presses Jump again so the motor sees it <paramref name="framesEarly"/> frames
        /// before the frame it first reads as grounded. True if a second takeoff happens on landing.
        /// </summary>
        protected IEnumerator EarlyPressTrial(int airborneFrames, int framesEarly, bool[] jumped)
        {
            yield return SettleAt(LaneStation);
            float floor = Y;
            Press(keyboard.spaceKey);
            yield return null; // motor frame 0: takeoff
            Release(keyboard.spaceKey);
            int pressFrame = airborneFrames - framesEarly; // motor frame index that sees the second press
            for (int f = 1; f < pressFrame; f++) yield return null;
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            // Run until well past the landing, then look for a second rise. A buffered takeoff happens on the frame
            // after the landing move, so the landing itself may be the frame the press was seen.
            bool landed = motor.IsGrounded;
            float peakAfterLanding = floor;
            for (int i = 0; i < framesEarly + 30; i++)
            {
                yield return null;
                if (motor.IsGrounded) landed = true;
                else if (landed) peakAfterLanding = Mathf.Max(peakAfterLanding, Y);
            }
            jumped[0] = landed && peakAfterLanding > floor + 0.05f;
            yield return Frames(40);
        }

        protected static void Metric(string line) => TestContext.WriteLine("METRIC " + line);

        protected static string S(float seconds) => seconds.ToString("F3", CultureInfo.InvariantCulture);
    }
}
