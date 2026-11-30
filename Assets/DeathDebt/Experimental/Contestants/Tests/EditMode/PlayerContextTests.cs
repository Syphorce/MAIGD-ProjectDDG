using NUnit.Framework;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>
    /// TNC-FINAL-001 A04 (L1, pure): the human's presentation context authority, the shared module-introduction state, the title
    /// lifecycle's expiry hooks, the A7 mining capacity rule (A02) and the title text normalisation. Static state is reset per test.
    /// </summary>
    public class PlayerContextTests
    {
        [SetUp] public void SetUp() { TncPlayerContext.ResetForTests(); TncModuleTitleHub.ResetAllForNewRun(); }
        [TearDown] public void TearDown() { TncPlayerContext.ResetForTests(); }

        [Test] public void Derive_HumanQualifiedWhileRaceLive_IsTreasureDig_NotRace()
        {
            Assert.AreEqual(PlayerContext.Race, TncPlayerContext.Derive(RunState.Wave, false, false, false));
            Assert.AreEqual(PlayerContext.TreasureDig, TncPlayerContext.Derive(RunState.Wave, false, true, false), "qualified human digs while NPCs race");
            Assert.AreEqual(PlayerContext.FinalGauntlet, TncPlayerContext.Derive(RunState.Wave, true, false, false));
            Assert.AreEqual(PlayerContext.FinalGauntlet, TncPlayerContext.Derive(RunState.Intro, true, false, false));
            Assert.AreEqual(PlayerContext.Intro, TncPlayerContext.Derive(RunState.Intro, false, true, false), "a stale qualified flag never makes an intro a dig");
            Assert.AreEqual(PlayerContext.Shop, TncPlayerContext.Derive(RunState.Intermission, false, false, false));
            Assert.AreEqual(PlayerContext.RaceComplete, TncPlayerContext.Derive(RunState.Resolve, false, true, false));
            Assert.AreEqual(PlayerContext.Results, TncPlayerContext.Derive(RunState.Resolve, false, false, true));
            Assert.AreEqual(PlayerContext.Victory, TncPlayerContext.Derive(RunState.Victory, false, false, false));
            Assert.AreEqual(PlayerContext.Defeat, TncPlayerContext.Derive(RunState.Defeat, false, false, false));
            Assert.AreEqual(PlayerContext.Results, TncPlayerContext.Derive(RunState.FinaleResult, false, false, true));
            Assert.AreEqual(PlayerContext.Results, TncPlayerContext.Derive(RunState.Ending, false, false, true));
            Assert.AreEqual(PlayerContext.Menu, TncPlayerContext.Derive(RunState.Ready, false, false, false));
        }

        [Test] public void Unknown_IsLegacy_EverythingAllowed()
        {
            Assert.IsFalse(TncPlayerContext.Driven);
            Assert.IsTrue(TncPlayerContext.HumanRacing);
            Assert.IsFalse(TncPlayerContext.RaceConcludedForHuman);
            Assert.IsTrue(TncPlayerContext.Allows(PresentationScope.Race));
            Assert.IsTrue(TncPlayerContext.Allows(PresentationScope.Dig));
            Assert.IsFalse(TncPlayerContext.IsStale(12345), "no authority: nothing is stale");
        }

        [Test] public void Scopes_RaceOnlyWhileRacing_DigOnlyInDig_AnyAlways()
        {
            foreach (PlayerContext c in System.Enum.GetValues(typeof(PlayerContext)))
            {
                if (c == PlayerContext.Unknown) continue;
                Assert.IsTrue(TncPlayerContext.Allows(c, PresentationScope.Any), c + " Any");
                Assert.AreEqual(c == PlayerContext.Race || c == PlayerContext.Intro, TncPlayerContext.Allows(c, PresentationScope.Race), c + " Race");
                Assert.AreEqual(c == PlayerContext.TreasureDig, TncPlayerContext.Allows(c, PresentationScope.Dig), c + " Dig");
            }
        }

        [Test] public void ContextChange_MakesEarlierIdsStale_SameContextStageChangeIsSilent()
        {
            int changes = 0; PlayerContext lastFrom = PlayerContext.Unknown, lastTo = PlayerContext.Unknown;
            TncPlayerContext.Changed += (f, t) => { changes++; lastFrom = f; lastTo = t; };
            Assert.IsTrue(TncPlayerContext.Set(PlayerContext.Race, 0));
            int raceId = TncPlayerContext.ContextId;
            Assert.IsFalse(TncPlayerContext.IsStale(raceId));
            Assert.IsTrue(TncPlayerContext.Set(PlayerContext.TreasureDig, 0));
            Assert.IsTrue(TncPlayerContext.IsStale(raceId), "a race callback captured before qualifying is stale in the dig");
            Assert.IsTrue(TncPlayerContext.RaceConcludedForHuman);
            Assert.IsFalse(TncPlayerContext.HumanRacing);
            Assert.AreEqual(2, changes);
            Assert.AreEqual(PlayerContext.Race, lastFrom); Assert.AreEqual(PlayerContext.TreasureDig, lastTo);
            Assert.IsTrue(TncPlayerContext.Set(PlayerContext.Shop, 0));
            Assert.IsFalse(TncPlayerContext.Set(PlayerContext.Shop, 1), "same context, new stage index: no change event");
            Assert.AreEqual(1, TncPlayerContext.StageIndex);
            Assert.AreEqual(3, changes);
        }

        [Test] public void BeginRun_BumpsEpochAndRaisesFromEqualsTo()
        {
            TncPlayerContext.Set(PlayerContext.Results, 2);
            int id = TncPlayerContext.ContextId, epoch = TncPlayerContext.RunEpoch;
            bool sawNewRun = false;
            TncPlayerContext.Changed += (f, t) => { if (f == t) sawNewRun = true; };
            TncPlayerContext.BeginRun();
            Assert.IsTrue(sawNewRun);
            Assert.AreEqual(epoch + 1, TncPlayerContext.RunEpoch);
            Assert.IsTrue(TncPlayerContext.IsStale(id), "nothing from the previous run survives");
        }

        [Test] public void ModulePresentation_ConsumedIsSticky_ResetOnlyByNewRun_BlockedOutsideRace()
        {
            var a = new UnityEngine.GameObject("module A");
            var b = new UnityEngine.GameObject("module B");
            try
            {
                TncPlayerContext.Set(PlayerContext.Race, 0);
                Assert.AreEqual(TncModulePresentation.Intro.Unvisited, TncModulePresentation.Get(a));
                Assert.IsTrue(TncModulePresentation.MayIntroduce(a));
                TncModulePresentation.MarkIntroducing(a);
                Assert.AreEqual(TncModulePresentation.Intro.Introducing, TncModulePresentation.Get(a));
                TncModulePresentation.MarkConsumed(a);
                TncModulePresentation.MarkIntroducing(a); // a late callback can't revive it
                Assert.AreEqual(TncModulePresentation.Intro.Consumed, TncModulePresentation.Get(a));
                Assert.IsFalse(TncModulePresentation.MayIntroduce(a));
                TncPlayerContext.Set(PlayerContext.TreasureDig, 0);
                Assert.IsFalse(TncModulePresentation.MayIntroduce(b), "no introduction while the human digs");
                TncPlayerContext.Set(PlayerContext.Shop, 0);
                Assert.IsFalse(TncModulePresentation.MayIntroduce(b), "no introduction in the shop");
                TncPlayerContext.BeginRun();
                TncPlayerContext.Set(PlayerContext.Race, 0);
                Assert.AreEqual(TncModulePresentation.Intro.Unvisited, TncModulePresentation.Get(a), "a genuinely new run resets the introductions");
                Assert.IsTrue(TncModulePresentation.MayIntroduce(a));
            }
            finally { UnityEngine.Object.DestroyImmediate(a); UnityEngine.Object.DestroyImmediate(b); }
        }

        [Test] public void Lifecycle_Expire_HidesAtOnce_AndStaysConsumed()
        {
            var l = new ModuleTitleLifecycle { approachDistance = 24f, showSeconds = 4f, fadeSeconds = 1f, consumeDepth = 6f, minVisibleSeconds = 2f };
            Assert.IsTrue(l.ObserveHuman(true, 100f, -10f, 1f));
            Assert.AreEqual(ModuleTitleState.Showing, l.State);
            Assert.IsTrue(l.Expire());
            Assert.AreEqual(ModuleTitleState.Consumed, l.State);
            Assert.AreEqual(0f, l.Alpha);
            Assert.IsFalse(l.Expire());
            Assert.IsFalse(l.ObserveHuman(true, 100f, -10f, 2f), "backtracking never re-shows it");
            Assert.AreEqual(ModuleTitleState.Consumed, l.State);
        }

        [Test] public void Lifecycle_FinishSoon_FadesShowing_ConsumesUnvisited()
        {
            var l = new ModuleTitleLifecycle { approachDistance = 24f, showSeconds = 4f, fadeSeconds = 1f, consumeDepth = 6f, minVisibleSeconds = 2f };
            Assert.IsTrue(l.FinishSoon(0f));
            Assert.AreEqual(ModuleTitleState.Consumed, l.State, "the other renderer already introduced it: never shown");
            var m = new ModuleTitleLifecycle { approachDistance = 24f, showSeconds = 4f, fadeSeconds = 1f, consumeDepth = 6f, minVisibleSeconds = 2f };
            m.ObserveHuman(true, 100f, -10f, 1f);
            Assert.IsTrue(m.FinishSoon(2f));
            Assert.AreEqual(ModuleTitleState.Fading, m.State);
            m.Advance(3.1f);
            Assert.AreEqual(ModuleTitleState.Consumed, m.State);
        }

        [Test] public void NormalizeTitle_DropsLabPrefixOnly()
        {
            Assert.AreEqual("02 · SLIDE GATE RUN", TncModuleTitle.NormalizeTitle("S2·02 · SLIDE GATE RUN"));
            Assert.AreEqual("04 · THREE BRIDGES", TncModuleTitle.NormalizeTitle("S2·04 · THREE BRIDGES"));
            Assert.AreEqual("03 · PLATFORM GAP", TncModuleTitle.NormalizeTitle("03 · PLATFORM GAP"));
            Assert.AreEqual("STAGE 2 · THE OBSTACLE TRACK", TncModuleTitle.NormalizeTitle("STAGE 2 · THE OBSTACLE TRACK"));
            Assert.AreEqual("", TncModuleTitle.NormalizeTitle(""));
            Assert.IsNull(TncModuleTitle.NormalizeTitle(null));
        }

        [Test] public void MiningCapacity_SpeedStopsAtFloor_MultiBlockAtEightNeighbours()
        {
            // base 0.6 s, +50 % per pick: 0.6/(1+p) reaches the 0.05 s floor at p = 1100 %
            Assert.IsTrue(A7CardMath.MiningSpeedHelps(0.6f, 0f, 50f));
            Assert.IsTrue(A7CardMath.MiningSpeedHelps(0.6f, 1050f, 50f), "1050 % -> 1100 % still reaches the floor faster");
            Assert.IsFalse(A7CardMath.MiningSpeedHelps(0.6f, 1100f, 50f), "at the floor one more pick adds nothing");
            Assert.IsFalse(A7CardMath.MiningSpeedHelps(0.6f, 5000f, 50f));
            Assert.AreEqual(0.05f, A7CardMath.DigSeconds(0.6f, 5000f), 1e-6f);
            Assert.IsTrue(A7CardMath.MultiBlockHelps(0));
            Assert.IsTrue(A7CardMath.MultiBlockHelps(6));
            Assert.IsFalse(A7CardMath.MultiBlockHelps(8));
            Assert.AreEqual(8, A7MultiBlock.MaxExtra);
            // the selector itself never returns more than the capacity
            var f = new TreasureDigRules(5, 5, 2);
            int mid = f.Index(2, 2, 0);
            Assert.AreEqual(8, A7MultiBlock.SelectExtra(f, mid, 100).Count);
        }

        [Test] public void BehindPace_HurriesWhenExitTimeEatsTheWarningWindow()
        {
            // RC4 (FINAL-BUG-002): 6 s warning window + 2 s margin
            Assert.IsTrue(ContestantNavigator.IsBehindPace(12f, 5f, 6f), "12 s left, 5 s to exit: 12 < 13, hurry");
            Assert.IsFalse(ContestantNavigator.IsBehindPace(20f, 5f, 6f), "plenty of time: no hurry");
            Assert.IsTrue(ContestantNavigator.IsBehindPace(7.9f, 0f, 6f), "the fixed window alone still applies");
        }

        [Test] public void Derive_ResolveAfterFinalShop_IsVictory_NotRaceComplete()
        {
            // RC5 (D-UI3-01): Race 3's own Resolve is RaceComplete; the banking Resolve after Shop 3 belongs to the victory
            Assert.AreEqual(PlayerContext.RaceComplete, TncPlayerContext.Derive(RunState.Resolve, false, false, false, false));
            Assert.AreEqual(PlayerContext.Victory, TncPlayerContext.Derive(RunState.Resolve, false, false, false, true));
            Assert.AreEqual(PlayerContext.Results, TncPlayerContext.Derive(RunState.Resolve, true, false, false, true), "the finale's own resolve stays Results");
            Assert.AreEqual(PlayerContext.Shop, TncPlayerContext.Derive(RunState.Intermission, false, false, false, true));
            Assert.IsFalse(TncGameShowHud.ShownIn(PlayerContext.Victory), "the game-show HUD is hidden in that moment");
        }

        [Test] public void FinaleCountdownHeader_NamesTheGauntlet_NotARace()
        {
            // RC4 (D-UI-01): the header during the Final Gauntlet countdown is its own, never Race 3's
            StringAssert.Contains("FINAL GAUNTLET", TncGameShowHud.FinaleCountdownTitle);
            StringAssert.DoesNotContain("RACE", TncGameShowHud.FinaleCountdownTitle);
            StringAssert.DoesNotContain("RACE", TncGameShowHud.FinaleCountdownBody);
            Assert.IsFalse(TncGameShowHud.FinaleCountdown(null));
        }
    }
}
