using NUnit.Framework;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>TNC-FINAL-001 A01 (FINAL-BUG-004): the pure one-time module-title lifecycle (TITLE-01..09 logic). Deterministic: time is passed in.</summary>
    public class ModuleTitleLifecycleTests
    {
        const float Near = 10f * 10f, Far = 60f * 60f;

        static ModuleTitleLifecycle Make() => new ModuleTitleLifecycle
        { approachDistance = 24f, showSeconds = 4f, fadeSeconds = 1f, consumeDepth = 6f, minVisibleSeconds = 2f };

        [Test] public void Starts_NotIntroduced_AndDistantModuleStaysHidden()
        {
            var l = Make();
            Assert.AreEqual(ModuleTitleState.NotIntroduced, l.State);
            Assert.AreEqual(0f, l.Alpha);
            Assert.False(l.ObserveActor(true, true, Far, -60f, 1f));
            Assert.AreEqual(ModuleTitleState.NotIntroduced, l.State);
            Assert.AreEqual(0f, l.Alpha);
        }

        [Test] public void HumanApproach_Shows_ThenFadesAndIsConsumed()
        {
            var l = Make();
            Assert.True(l.ObserveActor(true, true, Near, -10f, 10f));
            Assert.AreEqual(ModuleTitleState.Showing, l.State);
            Assert.AreEqual(1f, l.Alpha);
            Assert.False(l.Advance(13.9f));                                  // 3.9 s: still fully visible
            Assert.AreEqual(1f, l.Alpha);
            Assert.True(l.Advance(14f));                                     // 4 s: fade begins
            Assert.AreEqual(ModuleTitleState.Fading, l.State);
            l.Advance(14.5f);
            Assert.AreEqual(0.5f, l.Alpha, 1e-3f);
            Assert.True(l.Advance(15f));
            Assert.AreEqual(ModuleTitleState.Consumed, l.State);
            Assert.AreEqual(0f, l.Alpha);
        }

        [Test] public void Consumed_NeverReappears_LookingBack_Returning_Reentering()
        {
            var l = Make();
            l.ObserveActor(true, true, Near, -10f, 0f); l.Advance(4f); l.Advance(5f);
            Assert.True(l.IsConsumed);
            // walked on, looked back, came back, re-entered the proximity: nothing re-shows it
            Assert.False(l.ObserveActor(true, true, 30f * 30f, 20f, 6f));
            Assert.False(l.ObserveActor(true, true, Near, -10f, 7f));
            Assert.False(l.ObserveActor(true, true, 1f, 0f, 8f));
            l.Advance(100f);
            Assert.AreEqual(ModuleTitleState.Consumed, l.State);
            Assert.AreEqual(0f, l.Alpha);
        }

        [Test] public void Npc_NeverShowsNorConsumes_HumanIntroductionStaysAvailable()
        {
            var l = Make();
            Assert.False(l.ObserveActor(false, true, 1f, 3f, 1f));          // an NPC standing in the entrance
            Assert.False(l.ObserveActor(false, true, 1f, 50f, 2f));         // an NPC far past it
            l.Advance(10f);
            Assert.AreEqual(ModuleTitleState.NotIntroduced, l.State);
            Assert.True(l.ObserveActor(true, true, Near, -10f, 11f));       // the human still gets it
            Assert.AreEqual(ModuleTitleState.Showing, l.State);
        }

        [Test] public void HumanFirstSeenPastTheEntrance_IsConsumedSilently()
        {
            var l = Make();                                                 // respawn / shortcut: arrives deep inside
            Assert.True(l.ObserveActor(true, true, 12f * 12f, 12f, 1f));
            Assert.AreEqual(ModuleTitleState.Consumed, l.State);
            Assert.AreEqual(0f, l.Alpha);
            Assert.False(l.ObserveActor(true, true, Near, -10f, 2f));
        }

        [Test] public void OutsideTheLane_IsIgnored()
        {
            var l = Make();
            Assert.False(l.ObserveActor(true, false, 1f, 3f, 1f));          // another course / the arena
            Assert.False(l.ObserveActor(true, false, 1f, 50f, 1f));
            Assert.AreEqual(ModuleTitleState.NotIntroduced, l.State);
        }

        [Test] public void Progress_FadesEarly_ButNeverBeforeTheReadabilityFloor()
        {
            var l = Make();
            l.ObserveActor(true, true, Near, -10f, 0f);
            Assert.False(l.ObserveActor(true, true, 4f, 8f, 1f));           // deep after 1 s: floor is 2 s
            Assert.AreEqual(ModuleTitleState.Showing, l.State);
            Assert.True(l.ObserveActor(true, true, 4f, 8f, 2f));
            Assert.AreEqual(ModuleTitleState.Fading, l.State);
        }

        [Test] public void ZeroFade_DisappearsAtOnce()
        {
            var l = Make(); l.fadeSeconds = 0f;
            l.ObserveActor(true, true, Near, -10f, 0f);
            Assert.True(l.Advance(4f));
            Assert.AreEqual(ModuleTitleState.Consumed, l.State);
        }

        [Test] public void Reset_NewRunMakesTheIntroductionAvailableAgain()
        {
            var l = Make();
            l.ObserveActor(true, true, Near, -10f, 0f); l.Advance(4f); l.Advance(6f);
            Assert.True(l.IsConsumed);
            l.Reset();
            Assert.AreEqual(ModuleTitleState.NotIntroduced, l.State);
            Assert.AreEqual(0f, l.Alpha);
            Assert.True(l.ObserveActor(true, true, Near, -10f, 20f));
            Assert.AreEqual(ModuleTitleState.Showing, l.State);
        }

        [Test] public void Hub_ResetAllForNewRun_BumpsTheEpoch()
        {
            int e = TncModuleTitleHub.Epoch;
            TncModuleTitleHub.ResetAllForNewRun();
            Assert.AreEqual(e + 1, TncModuleTitleHub.Epoch);
        }

        [TestCase("03 · PLATFORM GAP", true)]
        [TestCase("S2·02 · SLIDE GATE RUN", true)]
        [TestCase("STAGE 2 · THE OBSTACLE TRACK", true)]
        [TestCase("LEVEL 2 · MODULAR SURVIVAL", true)]
        [TestCase("$2,500", false)]
        [TestCase("FINISH", false)]
        [TestCase("CROUCH / SLIDE", false)]
        [TestCase("TREASURE DIG", false)]
        [TestCase("SAFE ZONE · WAIT HERE", false)]
        [TestCase("", false)]
        public void TitleTextHeuristic(string text, bool expected) => Assert.AreEqual(expected, TncModuleTitle.IsModuleTitleText(text));
    }
}
