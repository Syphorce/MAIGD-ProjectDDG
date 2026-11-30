using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>TNC-A7 WP1 L1: chest table, cash ranking/markers, contract rotation, cannon schedule, race timing, notifications, economy boosts.</summary>
    public class Npc008Tests
    {
        // ---- ChestValueTable ----
        [Test] public void Chest_Boundaries()
        {
            var t = new ChestValueTable();
            Assert.AreEqual(100, t.Values.Count);
            Assert.AreEqual(500, t.Values[0]);
            Assert.AreEqual(50000, t.Values[99]);
            for (int i = 1; i < 100; i++) Assert.AreEqual(500, t.Values[i] - t.Values[i - 1]);
        }

        [Test] public void Chest_Probabilities_SumToOne_Monotone_InvalidIsZero()
        {
            var t = new ChestValueTable();
            double sum = 0, prev = double.MaxValue;
            foreach (var v in t.Values) { double p = t.Probability(v); sum += p; Assert.Less(p, prev); prev = p; }
            Assert.AreEqual(1.0, sum, 1e-9);
            Assert.Greater(t.Probability(50000), 0.0);
            Assert.AreEqual(0.0, t.Probability(0));
            Assert.AreEqual(0.0, t.Probability(250));
            Assert.AreEqual(0.0, t.Probability(50500));
            Assert.AreEqual(0.0, t.Probability(-500));
        }

        [Test] public void Chest_DrawMany_DeterministicPerSeed_AllValid()
        {
            var t = new ChestValueTable();
            var a = t.DrawMany(42, 500); var b = t.DrawMany(42, 500); var c = t.DrawMany(43, 500);
            CollectionAssert.AreEqual(a, b);
            CollectionAssert.AreNotEqual(a, c);
            foreach (var v in a) Assert.Greater(t.Probability(v), 0.0, "invalid draw " + v);
        }

        [Test] public void Chest_Empirical500_MatchesTheory()
        {
            var t = new ChestValueTable();
            int n = 200000;
            int hits = t.DrawMany(7, n).Count(v => v == 500);
            double expected = t.Probability(500);
            Assert.AreEqual(expected, hits / (double)n, expected * 0.10);
        }

        [Test] public void Chest_ProbabilityAtLeastOnce_MatchesFormula()
        {
            var t = new ChestValueTable();
            double p = t.Probability(50000);
            Assert.AreEqual(1.0 - Math.Pow(1.0 - p, 10), t.ProbabilityAtLeastOnce(50000, 10), 1e-12);
            Assert.AreEqual(0.0, t.ProbabilityAtLeastOnce(50000, 0));
        }

        // ---- CashRanking / CashMarkers ----
        static List<Entry> E(params (string id, long cash)[] xs)
        {
            var l = new List<Entry>();
            for (int i = 0; i < xs.Length; i++) l.Add(new Entry(xs[i].id, xs[i].cash, i));
            return l;
        }

        [Test] public void Ranking_CashDesc_TiesByPreviousThenStable()
        {
            var e = E(("A", 100), ("B", 200), ("C", 100), ("D", 100));
            CollectionAssert.AreEqual(new[] { "B", "C", "A", "D" }, CashRanking.Rank(e, new[] { "C", "A" }));
            // ids absent from previous come after present ones; then stable order
            CollectionAssert.AreEqual(new[] { "B", "D", "A", "C" }, CashRanking.Rank(e, new[] { "D" }));
            CollectionAssert.AreEqual(new[] { "B", "A", "C", "D" }, CashRanking.Rank(e, null));
        }

        [Test] public void Markers_AllTiedStart_None()
        {
            var m = new CashMarkers();
            var r = m.Update(E(("A", 0), ("B", 0), ("C", 0)));
            Assert.IsNull(r.leaderId); Assert.IsNull(r.lastId);
        }

        [Test] public void Markers_LoneContestant_None()
        {
            var m = new CashMarkers();
            var r = m.Update(E(("A", 500)));
            Assert.IsNull(r.leaderId); Assert.IsNull(r.lastId);
        }

        [Test] public void Markers_UniqueMaxMin_Assigned_LeaderNotLast()
        {
            var m = new CashMarkers();
            var r = m.Update(E(("A", 300), ("B", 100), ("C", 200)));
            Assert.AreEqual("A", r.leaderId); Assert.AreEqual("B", r.lastId);
            Assert.AreNotEqual(r.leaderId, r.lastId);
        }

        [Test] public void Markers_TiedIncumbentKeepsCrown_StrictOvertakeTransfers()
        {
            var m = new CashMarkers();
            m.Update(E(("A", 300), ("B", 100), ("C", 200)));
            var r = m.Update(E(("A", 300), ("B", 100), ("C", 300)));
            Assert.AreEqual("A", r.leaderId, "tie keeps incumbent");
            r = m.Update(E(("A", 300), ("B", 100), ("C", 400)));
            Assert.AreEqual("C", r.leaderId, "strict overtake");
        }

        [Test] public void Markers_LoseLeadToTie_KeepsIncumbent_NoFlickerWithoutIncumbent()
        {
            var m = new CashMarkers();
            m.Update(E(("A", 300), ("B", 100), ("C", 200)));
            var r = m.Update(E(("A", 300), ("B", 100), ("C", 300)));
            Assert.AreEqual("A", r.leaderId);
            // fresh tracker: tied max, no incumbent -> null
            var f = new CashMarkers();
            r = f.Update(E(("A", 300), ("B", 100), ("C", 300)));
            Assert.IsNull(r.leaderId);
            Assert.AreEqual("B", r.lastId);
        }

        [Test] public void Markers_EstablishedIncumbents_SurviveAllTiedField()
        {
            var m = new CashMarkers();
            m.Update(E(("A", 300), ("B", 100), ("C", 200)));
            var r = m.Update(E(("A", 300), ("B", 300), ("C", 300)));
            Assert.AreEqual("A", r.leaderId, "crown kept through an all-tied field");
            Assert.AreEqual("B", r.lastId, "horns kept through an all-tied field");
            r = m.Update(E(("A", 300), ("B", 400), ("C", 300)));
            Assert.AreEqual("B", r.leaderId, "strict overtake by the former last");
            Assert.IsNull(r.lastId, "A and C tied for last with no incumbent -> no horns (no flicker)");
        }

        [Test] public void Markers_HornsMirrored()
        {
            var m = new CashMarkers();
            m.Update(E(("A", 300), ("B", 100), ("C", 200)));
            var r = m.Update(E(("A", 300), ("B", 100), ("C", 100)));
            Assert.AreEqual("B", r.lastId, "tie for last keeps incumbent horns");
            r = m.Update(E(("A", 300), ("B", 100), ("C", 50)));
            Assert.AreEqual("C", r.lastId, "strictly lower takes horns");
            var f = new CashMarkers();
            r = f.Update(E(("A", 300), ("B", 100), ("C", 100)));
            Assert.IsNull(r.lastId);
            Assert.AreEqual("A", r.leaderId);
        }

        // ---- ContractRotation ----
        static List<ContractOption> Catalog() => new List<ContractOption>
        {
            new ContractOption("CC-01"), new ContractOption("CC-02"), new ContractOption("CC-03"),
            new ContractOption("CC-04"), new ContractOption("CC-05", "Survival")
        };

        static List<StageSlot> Slots() => new List<StageSlot>
        {
            new StageSlot(0, "Race"), new StageSlot(1, "Survival"), new StageSlot(2, "Dig"),
            new StageSlot(3, "Race"), new StageSlot(4, "Survival"), new StageSlot(5, "Finale", true)
        };

        [Test] public void Rotation_Eligibility_FinaleNull()
        {
            for (int seed = 0; seed < 30; seed++)
            {
                var plan = ContractRotation.Plan(seed, Slots(), Catalog(), null);
                Assert.AreEqual(6, plan.Count);
                Assert.IsNull(plan[5]);
                Assert.AreNotEqual("CC-05", plan[1]);
                Assert.AreNotEqual("CC-05", plan[4]);
                for (int i = 0; i < 5; i++) Assert.IsNotNull(plan[i]);
            }
        }

        [Test] public void Rotation_NoAdjacentRepeat_AndDiffersFromPreviousRun()
        {
            var prev = new List<string> { "CC-01", "CC-02", "CC-03", "CC-04", "CC-01", null };
            for (int seed = 0; seed < 50; seed++)
            {
                var plan = ContractRotation.Plan(seed, Slots(), Catalog(), prev);
                for (int i = 1; i < 5; i++) Assert.AreNotEqual(plan[i - 1], plan[i], "adjacent seed " + seed);
                for (int i = 0; i < 5; i++) Assert.AreNotEqual(prev[i], plan[i], "prev-run seed " + seed + " slot " + i);
            }
        }

        [Test] public void Rotation_SingleEligible_Repeats()
        {
            var cat = new List<ContractOption> { new ContractOption("CC-01") };
            var slots = new List<StageSlot> { new StageSlot(0, "Race"), new StageSlot(1, "Race") };
            var plan = ContractRotation.Plan(1, slots, cat, new List<string> { "CC-01", "CC-01" });
            CollectionAssert.AreEqual(new[] { "CC-01", "CC-01" }, plan);
        }

        [Test] public void Rotation_NothingEligible_Null()
        {
            var cat = new List<ContractOption> { new ContractOption("CC-05", "Survival") };
            var plan = ContractRotation.Plan(1, new List<StageSlot> { new StageSlot(0, "Survival") }, cat, null);
            Assert.IsNull(plan[0]);
        }

        [Test] public void Rotation_DeterministicPerSeed_SeedsVary()
        {
            var a = ContractRotation.Plan(5, Slots(), Catalog(), null);
            var b = ContractRotation.Plan(5, Slots(), Catalog(), null);
            CollectionAssert.AreEqual(a, b);
            var distinct = new HashSet<string>();
            for (int seed = 1; seed <= 8; seed++) distinct.Add(string.Join(",", ContractRotation.Plan(seed, Slots(), Catalog(), null).Select(x => x ?? "-")));
            Assert.GreaterOrEqual(distinct.Count, 5);
        }

        // ---- CannonPhaseSchedule ----
        [Test] public void Cannon_FireTimes_Staggered_AndLowHigh()
        {
            var s = CannonPhaseSchedule.A7PlatformGap();
            float[] off = { 0f, 0.5f, 1.0f, 1.5f };
            for (int c = 0; c < 4; c++)
            {
                Assert.AreEqual(1f + off[c], s.FirstShotDelay(c, 1f), 1e-5);
                var times = s.FireTimes(c, 0f, 5.9f).ToArray();
                Assert.AreEqual(3, times.Length);
                for (int n = 0; n < 3; n++) Assert.AreEqual(off[c] + 2f * n, times[n], 1e-5);
            }
            Assert.IsTrue(s.IsLowShot(0)); Assert.IsFalse(s.IsLowShot(1));
            Assert.IsTrue(s.IsLowShot(2)); Assert.IsFalse(s.IsLowShot(3));
        }

        [Test] public void Cannon_FiringAt()
        {
            var s = CannonPhaseSchedule.A7PlatformGap();
            Assert.AreEqual(0, s.CannonFiringAt(0f, 0f, 0.05f));
            Assert.AreEqual(1, s.CannonFiringAt(0.5f, 0f, 0.05f));
            Assert.AreEqual(2, s.CannonFiringAt(1.0f, 0f, 0.05f));
            Assert.AreEqual(3, s.CannonFiringAt(1.5f, 0f, 0.05f));
            Assert.AreEqual(0, s.CannonFiringAt(4.0f, 0f, 0.05f));
            Assert.AreEqual(1, s.CannonFiringAt(4.5f, 0f, 0.05f));
            Assert.AreEqual(-1, s.CannonFiringAt(0.25f, 0f, 0.05f));
            Assert.AreEqual(-1, s.CannonFiringAt(0.5f, 2f, 0.05f), "before first shots");
        }

        // ---- RaceTiming ----
        static readonly float[] P = { 18, 18, 18, 18, 18 };
        static readonly float[] D = { 18, 36, 54, 72, 90 };

        [Test] public void Race_Validate_Ok()
        {
            Assert.IsNull(RaceTiming.Validate(P, 90f, D, 6f));
        }

        [Test] public void Race_Validate_Failures()
        {
            Assert.IsNotNull(RaceTiming.Validate(P, 100f, D, 6f), "sum != total");
            Assert.IsNotNull(RaceTiming.Validate(P, 90f, new float[] { 18, 36, 54, 72 }, 6f), "count");
            Assert.IsNotNull(RaceTiming.Validate(P, 90f, new float[] { 18, 36, 36, 72, 90 }, 6f), "not increasing");
            Assert.IsNotNull(RaceTiming.Validate(P, 90f, new float[] { 18, 36, 54, 72, 80 }, 6f), "last != total");
            Assert.IsNotNull(RaceTiming.Validate(P, 90f, D, 18f), "deadline - warning < 1");
        }

        [Test] public void Race_ScaledDeadlines_AndPhases()
        {
            var s = RaceTiming.ScaledDeadlines(new float[] { 18, 36, 54, 72, 120 }, 120f, 90f);
            CollectionAssert.AreEqual(new[] { 13.5f, 27f, 40.5f, 54f, 90f }, s);
            CollectionAssert.AreEqual(new float[] { 18, 18, 18, 18, 18 }, RaceTiming.PhasesFromDeadlines(D));
        }

        // ---- NotificationQueue ----
        [Test] public void Notify_MaxLines_EvictsOldest()
        {
            var q = new NotificationQueue();
            for (int i = 0; i < 6; i++) q.Push("k" + i, "t" + i, 0.1f * i, "info");
            var v = q.Visible(0.6f);
            Assert.AreEqual(4, v.Count);
            Assert.AreEqual("k2", v[0].Key);
            Assert.AreEqual("k5", v[3].Key);
        }

        [Test] public void Notify_Coalesce_RestartsLifetime()
        {
            var q = new NotificationQueue();
            q.Push("c", "1/5", 0f, "contract");
            q.Push("c", "2/5", 2f, "contract");
            var v = q.Visible(3.5f);
            Assert.AreEqual(1, v.Count);
            Assert.AreEqual("2/5", v[0].Text);
            Assert.AreEqual(0, q.Visible(5.0f).Count);
        }

        [Test] public void Notify_ExpiresAt3s_LifetimeClamped_AlphaFades()
        {
            var q = new NotificationQueue(4, 10f, 0.6f);
            Assert.LessOrEqual(q.Lifetime, 3f);
            q.Push("a", "x", 0f, "info");
            Assert.AreEqual(1f, q.Visible(1f)[0].Alpha, 1e-5);
            Assert.AreEqual(1f, q.Visible(2.4f)[0].Alpha, 1e-5);
            float mid = q.Visible(2.7f)[0].Alpha;
            Assert.Greater(mid, 0f); Assert.Less(mid, 1f);
            Assert.AreEqual(0.5f, mid, 1e-4);
            Assert.AreEqual(0, q.Visible(3.0f).Count);
            Assert.AreEqual(0, q.Visible(4.0f).Count);
        }

        // ---- EconomyBoosts ----
        [Test] public void Economy_RoundsToNearest100()
        {
            Assert.AreEqual(1100L, EconomyBoosts.Apply(1000, 10f));
            Assert.AreEqual(1000L, EconomyBoosts.Apply(1000, 0f));
            Assert.AreEqual(1000L, EconomyBoosts.Apply(1000, 4f));  // 1040 -> 1000
            Assert.AreEqual(1100L, EconomyBoosts.Apply(1000, 5f));  // 1050 -> 1100
            Assert.AreEqual(1000L, EconomyBoosts.Apply(1000, -20f)); // negative treated as 0
            Assert.AreEqual(7500L, EconomyBoosts.Apply(5000, 50f));
            var m = new CardEconomyModifiers { cashPickupPercent = 10f, treasurePercent = 5f, contractPercent = 2f };
            m.Reset();
            Assert.AreEqual(0f, m.cashPickupPercent + m.treasurePercent + m.contractPercent);
        }
    }
}
