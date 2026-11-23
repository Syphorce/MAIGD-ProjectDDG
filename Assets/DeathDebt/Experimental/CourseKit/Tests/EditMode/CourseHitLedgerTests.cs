using NUnit.Framework;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>TNC-LEP-003 Gate 2 (ADR 05 Phase 1, N9/N10 logic level): once-per-activation hit identity.</summary>
    public class CourseHitLedgerTests
    {
        [Test]
        public void Unkeyed_IsNeverADuplicate_AndRecordIsANoOp()
        {
            var l = new CourseHitLedger();
            var k = default(CourseHitKey);
            Assert.IsFalse(k.IsValid);
            for (int i = 0; i < 3; i++) { Assert.IsTrue(l.Admit(k)); l.Record(k); }
            Assert.AreEqual(0, l.Duplicates);
            Assert.AreEqual(0, l.Recorded);
            Assert.AreEqual(0, l.Count);
        }

        [Test]
        public void SameActivation_IsAcceptedOnce_TheRestAreDuplicates()
        {
            var l = new CourseHitLedger();
            var k = CourseHitKey.For(7, 2, 5);
            Assert.IsTrue(l.Admit(k)); l.Record(k);
            Assert.IsFalse(l.Admit(k), "Stay contact of the same activation");
            Assert.IsFalse(l.Admit(CourseHitKey.For(7, 2, 5)), "another collider, same activation");
            Assert.AreEqual(2, l.Duplicates);
            Assert.AreEqual(1, l.Recorded);
        }

        [Test]
        public void NextActivation_IsAcceptedAgain_OlderIsADuplicate()
        {
            var l = new CourseHitLedger();
            l.Record(CourseHitKey.For(1, 0, 3));
            Assert.IsTrue(l.Admit(CourseHitKey.For(1, 0, 4)), "next cycle");
            l.Record(CourseHitKey.For(1, 0, 4));
            Assert.IsFalse(l.Admit(CourseHitKey.For(1, 0, 3)), "a stale contact from an older activation");
        }

        [Test]
        public void LanesAndSources_AreIndependent()
        {
            var l = new CourseHitLedger();
            l.Record(CourseHitKey.For(1, 0, 9));
            Assert.IsTrue(l.Admit(CourseHitKey.For(1, 1, 1)), "other lane (tile group / piston) of the same piece");
            Assert.IsTrue(l.Admit(CourseHitKey.For(2, 0, 1)), "other piece");
            l.Record(CourseHitKey.For(1, 1, 1)); l.Record(CourseHitKey.For(2, 0, 1));
            Assert.AreEqual(3, l.Count);
        }

        [Test]
        public void IgnoredContact_DoesNotUseUpTheActivation()
        {
            // The actor only records after an effect: a contact during post-recovery immunity is admitted but not recorded,
            // so a later contact in the same activation (immunity over) can still count once.
            var l = new CourseHitLedger();
            var k = CourseHitKey.For(4, 0, 1);
            Assert.IsTrue(l.Admit(k));            // ignored by the actor -> no Record
            Assert.IsTrue(l.Admit(k));            // still admissible
            l.Record(k);
            Assert.IsFalse(l.Admit(k));
        }

        [Test]
        public void Clear_ResetsCountersAndSlots()
        {
            var l = new CourseHitLedger();
            l.Record(CourseHitKey.For(1, 0, 1)); l.Admit(CourseHitKey.For(1, 0, 1));
            l.Clear();
            Assert.AreEqual(0, l.Count); Assert.AreEqual(0, l.Duplicates); Assert.AreEqual(0, l.Recorded);
        }

        [Test]
        public void NegativeAndLargeIds_DoNotCollide()
        {
            var l = new CourseHitLedger();
            l.Record(CourseHitKey.For(-12345, 3, 1));
            Assert.IsTrue(l.Admit(CourseHitKey.For(-12345, 4, 1)));
            Assert.IsTrue(l.Admit(CourseHitKey.For(12345, 3, 1)));
            Assert.IsTrue(l.Admit(CourseHitKey.For(int.MaxValue, int.MaxValue, 1)));
        }
    }
}
