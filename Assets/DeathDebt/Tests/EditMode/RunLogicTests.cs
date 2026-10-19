using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Tests
{
    /// <summary>Pure Gate D logic: wave schedule data (GDD v1.1 §6.2), spawn caps and weights, entry separation, card offers (§6.3).</summary>
    public class RunLogicTests
    {
        readonly List<Object> created = new List<Object>();

        T Make<T>() where T : ScriptableObject
        {
            var o = ScriptableObject.CreateInstance<T>();
            created.Add(o);
            return o;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
        }

        // ---------- Schedule asset ----------

        [Test]
        public void ScheduleAsset_MatchesGddWaveTable()
        {
            var s = AssetDatabase.LoadAssetAtPath<WaveSchedule>("Assets/DeathDebt/Settings/WaveSchedule.asset");
            Assert.IsNotNull(s, "WaveSchedule.asset missing");
            Assert.AreEqual("", s.Validate());
            Assert.AreEqual(4, s.Count);
            float[] seconds = { 20f, 20f, 20f, 25f };
            int[] caps = { 3, 5, 6, 8 };
            HazardKind[][] families =
            {
                new[] { HazardKind.Cube },
                new[] { HazardKind.Cube, HazardKind.HalfMoon },
                new[] { HazardKind.Cube, HazardKind.HalfMoon, HazardKind.Cone },
                new[] { HazardKind.Cube, HazardKind.HalfMoon, HazardKind.Cone },
            };
            float total = 0f;
            for (int i = 0; i < 4; i++)
            {
                var w = s.waves[i];
                Assert.AreEqual(seconds[i], w.activeSeconds, 1e-4f, $"Wave {i + 1} duration");
                Assert.AreEqual(caps[i], w.maxActive, $"Wave {i + 1} cap");
                CollectionAssert.AreEquivalent(families[i], w.families.ConvertAll(f => f.hazard.kind), $"Wave {i + 1} families");
                total += w.activeSeconds;
            }
            Assert.AreEqual(85f, total, 1e-4f, "85 s active play");
        }

        // ---------- Spawn planner ----------

        WaveSchedule.Wave TwoFamilyWave(HazardDefinition a, HazardDefinition b, int cap, int capB = 0) => new WaveSchedule.Wave
        {
            maxActive = cap,
            families = new List<WaveSchedule.Family>
            {
                new WaveSchedule.Family { hazard = a, weight = 60f },
                new WaveSchedule.Family { hazard = b, weight = 40f, maxActive = capB },
            },
        };

        [Test]
        public void Planner_RespectsTotalCap()
        {
            var a = Make<HazardDefinition>();
            var b = Make<HazardDefinition>();
            var wave = TwoFamilyWave(a, b, 5);
            var rng = new System.Random(1);
            Assert.IsNull(WaveSpawnPlanner.PickFamily(wave, 5, _ => 0, rng));
            Assert.IsNull(WaveSpawnPlanner.PickFamily(wave, 9, _ => 0, rng));
            Assert.IsNotNull(WaveSpawnPlanner.PickFamily(wave, 4, _ => 0, rng));
        }

        [Test]
        public void Planner_SkipsFamilyAtItsCap_AndReturnsNullWhenAllCapped()
        {
            var a = Make<HazardDefinition>();
            var b = Make<HazardDefinition>();
            var wave = TwoFamilyWave(a, b, 8, capB: 2);
            var rng = new System.Random(2);
            for (int i = 0; i < 200; i++)
                Assert.AreSame(a, WaveSpawnPlanner.PickFamily(wave, 2, d => d == b ? 2 : 0, rng), "Capped family picked");

            wave.families[0].maxActive = 1;
            Assert.IsNull(WaveSpawnPlanner.PickFamily(wave, 3, d => d == b ? 2 : 1, rng));
        }

        [Test]
        public void Planner_FollowsWeights()
        {
            var a = Make<HazardDefinition>();
            var b = Make<HazardDefinition>();
            var wave = TwoFamilyWave(a, b, 8);
            var rng = new System.Random(3);
            int na = 0;
            const int n = 20000;
            for (int i = 0; i < n; i++) if (WaveSpawnPlanner.PickFamily(wave, 0, _ => 0, rng) == a) na++;
            Assert.AreEqual(0.6, na / (double)n, 0.02, "60/40 weighting");
        }

        // ---------- Entry separation ----------

        [Test]
        public void EntryPicker_KeepsPendingEntriesApart()
        {
            var rng = new System.Random(4);
            var blocked = new List<float> { 10f, 100f, 350f };
            int picked = 0;
            for (int i = 0; i < 500; i++)
            {
                if (!HazardEntryPicker.TryPick(rng, 12.3f, Vector3.zero, 3.5f, 5f, 24, blocked, 30f, out float bearing, out _)) continue;
                picked++;
                foreach (float o in blocked)
                    Assert.GreaterOrEqual(Mathf.Abs(Mathf.DeltaAngle(bearing, o)), 30f, $"Bearing {bearing} within 30° of {o}");
            }
            Assert.Greater(picked, 450);
        }

        [TestCase(359f, 5f, true)] [TestCase(20f, 49f, true)] [TestCase(20f, 51f, false)] [TestCase(180f, 0f, false)]
        public void EntrySeparation_WrapsAroundNorth(float a, float b, bool near) =>
            Assert.AreEqual(near, HazardEntryPicker.IsNearAny(a, new List<float> { b }, 30f));

        // ---------- Card offers ----------

        List<CardDefinition> Pool(out CardDefinition fleet, out CardDefinition spare, out CardDefinition warn, out CardDefinition heading)
        {
            fleet = Make<CardDefinition>(); fleet.id = "C01";
            spare = Make<CardDefinition>(); spare.id = "C02";
            warn = Make<CardDefinition>(); warn.id = "C04";
            heading = Make<CardDefinition>(); heading.id = "C05"; heading.alwaysOffer = true;
            return new List<CardDefinition> { fleet, spare, warn, heading };
        }

        [Test]
        public void Offer_HasThreeDistinctCards_AndAlwaysIncludesHeadingTriangleWhileEligible()
        {
            var pool = Pool(out _, out _, out _, out var heading);
            var rng = new System.Random(5);
            for (int i = 0; i < 300; i++)
            {
                var offer = CardOfferer.Offer(pool, _ => true, rng);
                Assert.AreEqual(3, offer.Count);
                CollectionAssert.AllItemsAreUnique(offer);
                CollectionAssert.Contains(offer, heading, "C05 guaranteed / re-offered while not picked");
            }
        }

        [Test]
        public void Offer_NeverIncludesIneligibleCards()
        {
            var pool = Pool(out var fleet, out _, out _, out var heading);
            var rng = new System.Random(6);
            for (int i = 0; i < 300; i++)
            {
                var offer = CardOfferer.Offer(pool, c => c != heading && c != fleet, rng);
                CollectionAssert.DoesNotContain(offer, heading);
                CollectionAssert.DoesNotContain(offer, fleet);
                Assert.AreEqual(2, offer.Count, "Only two eligible cards remain");
            }
        }

        [Test]
        public void Offer_GuaranteedCard_NotAlwaysInFirstSlot()
        {
            var pool = Pool(out _, out _, out _, out var heading);
            var rng = new System.Random(7);
            var slots = new HashSet<int>();
            for (int i = 0; i < 100; i++) slots.Add(CardOfferer.Offer(pool, _ => true, rng).IndexOf(heading));
            Assert.AreEqual(3, slots.Count, "C05 should appear in every slot position over many menus");
        }

        [Test]
        public void CardAssets_MatchGddCardTable()
        {
            var cards = new Dictionary<string, CardDefinition>();
            foreach (var guid in AssetDatabase.FindAssets("t:CardDefinition", new[] { "Assets/DeathDebt/Settings/Cards" }))
            {
                var c = AssetDatabase.LoadAssetAtPath<CardDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                cards[c.id] = c;
            }
            CollectionAssert.AreEquivalent(new[] { "C01", "C02", "C04", "C05" }, cards.Keys, "C03 is reserved for Stack Reveal");
            Assert.AreEqual(CardEffect.FleetFeet, cards["C01"].effect);
            Assert.AreEqual(0.30f, cards["C01"].amount * cards["C01"].maxPicks, 1e-4f, "Fleet Feet total capped at +30%");
            Assert.AreEqual(CardEffect.SpareLife, cards["C02"].effect);
            Assert.AreEqual(0.70f, cards["C04"].amount * cards["C04"].maxPicks, 1e-4f, "Early Warning total capped at +0.70 s");
            Assert.AreEqual(CardEffect.HeadingTriangle, cards["C05"].effect);
            Assert.AreEqual(1, cards["C05"].maxPicks);
            Assert.IsTrue(cards["C05"].alwaysOffer);
            StringAssert.Contains("See which way you face on the tactical map", cards["C05"].effectText);
        }
    }
}
