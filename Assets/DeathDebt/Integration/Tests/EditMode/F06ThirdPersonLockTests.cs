using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Integration.Tests
{
    /// <summary>
    /// TNC-F06-006 requirement F06-REQ-A3: in the isolated course the camera starts and stays third person; first-person requests
    /// are refused only when the opt-in lock is set. Default (lock off) behaviour is unchanged for every other scene.
    /// </summary>
    [TestFixture, Category("F06")]
    public class F06ThirdPersonLockTests
    {
        GameObject go;

        [TearDown]
        public void TearDown() { if (go != null) Object.DestroyImmediate(go); }

        ThirdPersonCameraRig Make(bool locked)
        {
            go = new GameObject("F06_rig_test");
            go.AddComponent<Camera>();
            var rig = go.AddComponent<ThirdPersonCameraRig>();
            rig.lockThirdPerson = locked;
            return rig;
        }

        [Test]
        public void F06_A3_01_locked_rig_refuses_first_person()
        {
            var rig = Make(true);
            rig.SetThirdPerson(true, true);
            rig.SetThirdPerson(false, true);
            Assert.IsTrue(rig.IsThirdPerson);
            Assert.AreEqual(1f, rig.Blend, 1e-4f);
            Assert.AreEqual(1, rig.FirstPersonRequestsRefused);
        }

        [Test]
        public void F06_A3_02_unlocked_rig_still_switches_to_first_person()
        {
            var rig = Make(false);
            rig.SetThirdPerson(true, true);
            rig.SetThirdPerson(false, true);
            Assert.IsFalse(rig.IsThirdPerson);
            Assert.AreEqual(0, rig.FirstPersonRequestsRefused);
        }

        [Test]
        public void F06_A3_03_lock_defaults_off()
        {
            go = new GameObject("F06_rig_default");
            go.AddComponent<Camera>();
            Assert.IsFalse(go.AddComponent<ThirdPersonCameraRig>().lockThirdPerson);
        }
    }
}
