using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>
    /// TNC-NPC-001 Engineering L1 (PlayMode): the <see cref="IMotorInputSource"/> seam on the real shared motor with the real
    /// tuning and Movement_V1 assets, in a throwaway scene (a floor only — no camera, no InputRouter). Category NPC001.
    /// </summary>
    [Category("NPC001")]
    public class Npc001MotorSeamTests
    {
        const string TuningPath = "Assets/DeathDebt/Settings/Arenas/Claude's Default Arena.asset";
        const string MovementPath = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V1.asset";
        Scene scene;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            scene = SceneManager.CreateScene("NPC001_MotorSeam_" + System.Guid.NewGuid().ToString("N").Substring(0, 6));
            SceneManager.SetActiveScene(scene);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.localScale = new Vector3(60f, 1f, 60f);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return SceneManager.UnloadSceneAsync(scene);
        }

        static FirstPersonPlayerMotor MakeMotor(Vector3 at, float yaw, out AIMotorInput input)
        {
#if UNITY_EDITOR
            var tuning = UnityEditor.AssetDatabase.LoadAssetAtPath<ExperimentTuning>(TuningPath);
            var feel = UnityEditor.AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(MovementPath);
#else
            ExperimentTuning tuning = null; MovementFeelProfile feel = null;
#endif
            Assert.IsNotNull(tuning, "tuning asset");
            Assert.IsNotNull(feel, "Movement_V1 asset");
            var go = new GameObject("NPC_Test");
            go.SetActive(false);
            go.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
            go.AddComponent<CharacterController>();
            var m = go.AddComponent<FirstPersonPlayerMotor>();
            m.tuning = tuning;
            m.feel = feel;
            input = new AIMotorInput(m);
            m.InputSource = input;
            go.SetActive(true);
            return m;
        }

        [UnityTest]
        public IEnumerator AISource_MovesAlongWorldWish_RegardlessOfStartYaw_NoCamera()
        {
            LogAssert.NoUnexpectedReceived();
            var m = MakeMotor(new Vector3(0f, 0.05f, 0f), 180f, out var input);
            Assert.IsNull(m.cameraRig);
            for (int i = 0; i < 10; i++) yield return null; // settle on the floor
            var start = m.transform.position;
            input.SetWish(Vector3.right, 1f);
            float t = 0f;
            while (t < 1.5f) { t += Time.deltaTime; yield return null; }
            var d = m.transform.position - start;
            Assert.Greater(d.x, 3f, "travelled toward world +X");
            Assert.Less(Mathf.Abs(d.z), 1.0f, "little drift off the wished axis");
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(m.Yaw, 90f)), 5f, "body turned to face the travel direction");
        }

        [UnityTest]
        public IEnumerator AISource_JumpRequest_TakesOffExactlyOnce()
        {
            var m = MakeMotor(new Vector3(3f, 0.05f, 0f), 0f, out var input);
            int jumps = 0;
            m.Jumped += _ => jumps++;
            for (int i = 0; i < 15; i++) yield return null;
            Assert.IsTrue(m.IsGrounded, "grounded before the request");
            input.RequestJump(); // between motor frames
            float t = 0f;
            while (t < 1.2f) { t += Time.deltaTime; yield return null; }
            Assert.AreEqual(1, jumps, "one request = one takeoff");
            Assert.AreEqual(1, input.JumpsDelivered);
        }

        [UnityTest]
        public IEnumerator AISource_SprintHold_ReachesSprintState()
        {
            var m = MakeMotor(new Vector3(-6f, 0.05f, -10f), 0f, out var input);
            for (int i = 0; i < 10; i++) yield return null;
            input.SetWish(Vector3.forward, 1f);
            bool sprinted = false;
            float t = 0f;
            while (t < 1.5f) { input.HoldSprint(0.5f); if (m.Motion.sprinting) sprinted = true; t += Time.deltaTime; yield return null; }
            Assert.IsTrue(sprinted, "V1 sprint is reachable from an AI source (same coordinator rules)");
        }

        [UnityTest]
        public IEnumerator Knockdown_BlocksAISteering()
        {
            var m = MakeMotor(new Vector3(6f, 0.05f, 6f), 0f, out var input);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.IsTrue(m.RequestKnockdown(1.0f, 0.5f));
            var start = m.transform.position;
            input.SetWish(Vector3.forward, 1f);
            float t = 0f;
            while (t < 0.6f) { t += Time.deltaTime; yield return null; }
            var d = m.transform.position - start; d.y = 0f;
            Assert.Less(d.magnitude, 0.2f, "no steering while knocked down");
        }
    }
}
