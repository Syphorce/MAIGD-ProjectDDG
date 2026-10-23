using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G1): PlayerHealth inside Exp1B_Arena against GDD Rev 2 4.3.1 / 5.1 / 5.5.
    /// Own design: real-clock measurement of the invulnerability window, same-frame multi-contact resolution in both
    /// orders, level override through the RunStateMachine wiring, defeat idempotency, resets, menu/results safety.
    /// </summary>
    public class QA_G1_ArenaHealthTests
    {
        FirstPersonPlayerMotor player;
        CameraComfortController eye;
        HazardRegistry registry;
        HazardSpawner spawner;
        HazardQASpawner qa;
        PlayerHealth health;
        RunStateMachine run;
        CardSelectionController cards;
        PauseController pause;

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            eye = UnityEngine.Object.FindFirstObjectByType<CameraComfortController>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            qa = UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>();
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            cards = UnityEngine.Object.FindFirstObjectByType<CardSelectionController>();
            pause = UnityEngine.Object.FindFirstObjectByType<PauseController>();
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            qa.enabled = false;
            for (int i = 0; i < 10; i++) yield return null;
        }

        static IEnumerator WaitUntil(Func<bool> condition, float timeoutRealSeconds)
        {
            var sw = Stopwatch.StartNew();
            while (!condition() && sw.Elapsed.TotalSeconds < timeoutRealSeconds) yield return null;
        }

        /// <summary>Aims <paramref name="def"/> at the standing player from <paramref name="distance"/> m on the given Z side.</summary>
        Hazard Aim(HazardDefinition def, float distance, float side = 1f)
        {
            float y = eye.transform.position.y;
            var start = player.transform.position + new Vector3(0f, 0f, distance * side);
            start.y = y;
            return registry.Launch(def, def.Launch(start, new Vector3(0f, 0f, -side), player.transform.position), player.transform, 13f);
        }

        /// <summary>A hazard parked far from the player (flying away) for calling TryHit directly in one frame.</summary>
        Hazard Parked(HazardDefinition def)
        {
            float y = eye.transform.position.y;
            var start = player.transform.position + new Vector3(0f, 0f, 11f);
            start.y = y;
            return registry.Launch(def, def.Launch(start, new Vector3(0f, 0f, 1f), player.transform.position), player.transform, 13f);
        }

        IEnumerator WaitNotImmune() { yield return WaitUntil(() => !health.IsImmune, 2f); }

        // ---- 1. variable damage per hazard family, real contact ----

        [UnityTest]
        public IEnumerator AH01_EachHazardFamily_RemovesItsOwnDamage_OnRealContact()
        {
            yield return LoadArena();
            Assert.AreEqual(3, new HashSet<int> { qa.cube.damage, qa.halfMoon.damage, qa.cone.damage }.Count, "families must differ");
            foreach (var def in new[] { qa.cube, qa.halfMoon, qa.cone })
            {
                registry.ClearAll();
                yield return WaitNotImmune();
                int before = health.Current;
                int hits = 0;
                Action<HazardDefinition> onHit = d => hits++;
                health.Hit += onHit;
                Aim(def, 3f);
                yield return WaitUntil(() => health.Current < before, 4f);
                yield return null;
                health.Hit -= onHit;
                Assert.AreEqual(def.damage, before - health.Current, def.displayName + " damage");
                Assert.AreEqual(1, hits, def.displayName + " must register exactly one hit (no double damage)");
                Assert.AreEqual(def.displayName, health.LastDamageCause);
            }
            Assert.AreEqual(health.Max - qa.cube.damage - qa.halfMoon.damage - qa.cone.damage, health.Current);
        }

        [UnityTest]
        public IEnumerator AH02_RealContact_StaysSingleHit_WhileHazardOverlapsPlayer()
        {
            yield return LoadArena();
            int before = health.Current;
            var h = Aim(qa.cone, 2f);
            yield return WaitUntil(() => health.Current < before, 4f);
            // hazard is consumed on an accepted hit; keep running well past the window to prove no later re-hit
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.AreEqual(before - qa.cone.damage, health.Current, "one hazard, one hit");
            Assert.IsFalse(h.IsActive, "accepted hit consumes the hazard");
        }

        // ---- level override through the RunStateMachine wiring ----

        [UnityTest]
        public IEnumerator AH03_LevelOverride_AppliedViaRunStateMachine_OnlyForListedFamily()
        {
            yield return LoadArena();
            Assert.IsNotNull(run.level, "scene level expected");
            var lv = UnityEngine.Object.Instantiate(run.level);
            lv.damageOverrides.Clear();
            lv.damageOverrides.Add(new HazardDamageOverride { hazard = qa.cone, damage = 7 });
            run.levelOverride = lv;
            run.ApplySource();
            Assert.AreEqual(7, health.DamageFor(qa.cone));
            Assert.AreEqual(qa.cube.damage, health.DamageFor(qa.cube), "unlisted family keeps its own damage");

            int before = health.Current;
            Aim(qa.cone, 3f);
            yield return WaitUntil(() => health.Current < before, 4f);
            yield return null;
            Assert.AreEqual(7, before - health.Current, "override damage on real contact");

            yield return WaitNotImmune();
            registry.ClearAll();
            before = health.Current;
            Aim(qa.cube, 3f);
            yield return WaitUntil(() => health.Current < before, 4f);
            Assert.AreEqual(qa.cube.damage, before - health.Current);

            // zero override: a family a level declares harmless
            run.levelOverride = null;
            lv.damageOverrides[0] = new HazardDamageOverride { hazard = qa.cone, damage = 0 };
            run.levelOverride = lv;
            run.ApplySource();
            Assert.AreEqual(0, health.DamageFor(qa.cone));
            UnityEngine.Object.Destroy(lv);
        }

        // ---- invulnerability, measured ----

        [UnityTest]
        public IEnumerator AH04_Invulnerability_MeasuredOnRealClock_FromContact()
        {
            yield return LoadArena();
            var sw = Stopwatch.StartNew();
            double hitAtReal = -1;
            health.Damaged += (a, c) => { if (hitAtReal < 0) hitAtReal = sw.Elapsed.TotalSeconds; };
            int before = health.Current;
            Aim(qa.cube, 3f);
            yield return WaitUntil(() => hitAtReal >= 0, 4f);
            Assert.GreaterOrEqual(hitAtReal, 0, "cube must hit");
            int afterFirst = health.Current;
            Assert.AreEqual(before - qa.cube.damage, afterFirst);

            // Probe every frame with a 1-damage hit; the first one that lands marks the window's end.
            int probes = 0;
            double acceptedAtReal = -1;
            while (acceptedAtReal < 0 && sw.Elapsed.TotalSeconds - hitAtReal < 2.0)
            {
                int c = health.Current;
                health.ApplyDamage(1, "qa-probe");
                probes++;
                if (health.Current < c) acceptedAtReal = sw.Elapsed.TotalSeconds;
                else yield return null;
            }
            Assert.GreaterOrEqual(acceptedAtReal, 0, "window must end");
            double window = acceptedAtReal - hitAtReal;
            Debug.Log($"[QA_G1 AH04] measured invulnerability window = {window:0.0000} s over {probes} probes (fixedDelta {Time.fixedDeltaTime}, maxDelta {Time.maximumDeltaTime})");
            Assert.GreaterOrEqual(window, 0.5 - Time.fixedDeltaTime - 0.005, "window shorter than 0.5 s (beyond one physics step of slack)");
            Assert.LessOrEqual(window, 0.5 + Time.maximumDeltaTime + 0.05, "window longer than 0.5 s");
            Assert.AreEqual(afterFirst - 1, health.Current, "exactly the probe counted, once");
            Assert.Greater(probes, 3, "probing spanned several frames");
        }

        [UnityTest]
        public IEnumerator AH05_SecondHazardArrivingInsideWindow_IsIgnoredAndFliesOn_ThenCountsAfter()
        {
            yield return LoadArena();
            int before = health.Current;
            Aim(qa.cube, 3f);
            yield return WaitUntil(() => health.Current < before, 4f);
            int afterFirst = health.Current;
            var second = Aim(qa.cube, 0.7f, -1f); // arrives well inside the window
            double t0 = Time.timeAsDouble;
            yield return new WaitForSeconds(0.25f);
            Assert.IsTrue(health.IsImmune, "still inside the window at +0.25 s");
            Assert.AreEqual(afterFirst, health.Current, "contact inside the window must not damage");
            yield return WaitNotImmune();
            registry.ClearAll();
            yield return null;
            Aim(qa.cube, 3f);
            yield return WaitUntil(() => health.Current < afterFirst, 4f);
            Assert.AreEqual(afterFirst - qa.cube.damage, health.Current, "after the window the next hazard counts");
        }

        // ---- simultaneous contacts ----

        [UnityTest]
        public IEnumerator AH06_SameFrameContacts_LowThenHigh_HighestOnce_BothAcceptedAndCounted()
        {
            yield return LoadArena();
            var lo = Parked(qa.cube);   // 20
            var mid = Parked(qa.halfMoon); // 25
            var hi = Parked(qa.cone);   // 30
            int before = health.Current;
            int dmgEvents = 0, total = 0;
            health.Damaged += (a, c) => { dmgEvents++; total += a; };
            Assert.IsTrue(health.TryHit(lo));
            Assert.IsTrue(health.TryHit(mid), "stronger same-step contact is accepted (upgrade)");
            Assert.IsTrue(health.TryHit(hi));
            Assert.IsFalse(health.TryHit(lo), "weaker same-step contact after the max is rejected");
            Assert.AreEqual(qa.cone.damage, before - health.Current, "exactly the highest damage, not the sum");
            Assert.AreEqual(qa.cone.damage, total, "event stream sums to one hit");
            Assert.AreEqual(1, health.IgnoredSameStepContacts);
            Assert.AreEqual(qa.cone.displayName, health.LastDamageCause);
            registry.ClearAll();
            yield return null;
        }

        [UnityTest]
        public IEnumerator AH07_SameFrameContacts_HighThenLow_LowIgnored()
        {
            yield return LoadArena();
            var lo = Parked(qa.cube);
            var hi = Parked(qa.cone);
            int before = health.Current;
            Assert.IsTrue(health.TryHit(hi));
            Assert.IsFalse(health.TryHit(lo), "lower damage after higher in the same step is ignored");
            Assert.IsFalse(health.TryHit(hi), "an equal second contact is ignored too");
            Assert.AreEqual(qa.cone.damage, before - health.Current);
            Assert.AreEqual(2, health.IgnoredSameStepContacts);
            yield return null;
            registry.ClearAll();
        }

        [UnityTest]
        public IEnumerator AH08_PhysicalOppositeContacts_SameFamily_CostOneHit()
        {
            yield return LoadArena();
            int before = health.Current;
            // equal speed, equal distance, opposite sides: arrive together
            Aim(qa.cube, 3f, 1f);
            Aim(qa.cube, 3f, -1f);
            yield return WaitUntil(() => health.Current < before, 4f);
            yield return new WaitForSecondsRealtime(1.2f);
            Assert.AreEqual(before - qa.cube.damage, health.Current, "two simultaneous cubes: one hit");
        }

        // ---- defeat ----

        [UnityTest]
        public IEnumerator AH09_ZeroHealth_ExactlyOneDefeat_RunDefeat_CauseNamed_NoFurtherEffects()
        {
            yield return LoadArena();
            int defeats = 0, revived = 0;
            health.Defeated += d => defeats++;
            health.Revived += () => revived++;
            run.BeginTrial();
            yield return null;
            health.ApplyDamage(health.Current - 1, "setup");
            yield return WaitNotImmune();
            var lo = Parked(qa.cube);
            var hi = Parked(qa.cone);
            // lethal low hit, then a stronger same-step contact: still one death
            Assert.IsTrue(health.TryHit(lo));
            Assert.AreEqual(0, health.Current);
            Assert.IsTrue(health.IsDefeated);
            health.TryHit(hi);
            health.ApplyDamage(50, "again");
            health.ApplyPenaltyDamage(50, "penalty-after");
            yield return null;
            yield return null;
            Assert.AreEqual(1, defeats, "Defeated must fire once");
            Assert.AreEqual(0, revived);
            Assert.AreEqual(0, health.Current);
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual(qa.cube.displayName, run.FinalCause, "cause = the killing hazard");
            Assert.AreEqual(0, registry.ActiveHazards.Count);
            Assert.AreEqual(0, health.Heal(100), "no heal after death");
            Assert.IsFalse(health.TryHit(null));
            // results screen must not be damaged further and can be left by Retry
            run.Retry();
            yield return null;
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(health.Max, health.Current);
            Assert.IsFalse(health.IsDefeated);
        }

        [UnityTest]
        public IEnumerator AH10_LethalPenalty_NamesPenaltyCause_Defeat()
        {
            yield return LoadArena();
            run.BeginTrial();
            yield return null;
            var r = health.ApplyPenaltyDamage(health.Current, "Failed objective: debt penalty");
            Assert.IsTrue(r.died);
            yield return null;
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual("Failed objective: debt penalty", run.FinalCause);
        }

        [UnityTest]
        public IEnumerator AH11_Defeat_InReady_EndsRun()
        {
            yield return LoadArena();
            Assert.AreEqual(RunState.Ready, run.State);
            var h = Parked(qa.cone);
            health.ApplyDamage(health.Current - 1, "setup");
            yield return WaitNotImmune();
            Assert.IsTrue(health.TryHit(h));
            yield return null;
            Assert.AreEqual(RunState.Defeat, run.State);
        }

        [UnityTest]
        public IEnumerator AH12_SecondLifeHook_RevivesOnce_ThenDefeatOnce()
        {
            yield return LoadArena();
            int defeats = 0, revives = 0;
            health.Defeated += d => defeats++;
            health.Revived += () => revives++;
            run.BeginTrial();
            yield return null;
            health.GrantSecondLife();
            health.ApplyDamage(health.Max * 3, "lethal-1");
            yield return null;
            Assert.AreEqual(1, revives);
            Assert.AreEqual(0, defeats);
            Assert.IsFalse(health.IsDefeated);
            Assert.AreEqual(RunState.Wave, run.State, "run continues after the revive");
            Assert.Greater(health.Current, 0);
            Assert.AreEqual(0, health.SecondLifeCharges);
            yield return new WaitForSeconds(0.6f); // revive invulnerability (TEMP) over
            health.ApplyDamage(health.Max * 3, "lethal-2");
            yield return null;
            Assert.AreEqual(1, defeats);
            Assert.AreEqual(RunState.Defeat, run.State);
        }

        // ---- carry / reset ----

        [UnityTest]
        public IEnumerator AH13_Health_CarriesThroughEveryWaveBoundary_ToVictory_NoFreeReset()
        {
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            health.ApplyDamage(30, "setup");
            int expected = health.Current;
            int boundaries = 0;
            for (int guard = 0; guard < 8 && run.State != RunState.Victory; guard++)
            {
                run.CompleteWave();
                yield return null;
                if (run.State == RunState.Cards)
                {
                    boundaries++;
                    Assert.AreEqual(expected, health.Current, "at card boundary " + boundaries);
                    cards.Choose(0);
                    yield return null;
                    Assert.AreEqual(expected, health.Current, "after card pick " + boundaries);
                    Assert.AreEqual(RunState.Wave, run.State);
                }
            }
            Assert.AreEqual(RunState.Victory, run.State);
            Assert.GreaterOrEqual(boundaries, 2, "level has several wave boundaries");
            Assert.AreEqual(expected, health.Current, "victory does not heal");
            Assert.IsFalse(health.IsDefeated);
        }

        [UnityTest]
        public IEnumerator AH14_NewRun_RestoresUpgradedMax_ClearsGuardWindowCauseCounters()
        {
            yield return LoadArena();
            run.BeginTrial();
            yield return null;
            health.AddGuardCharge();
            Parked(qa.cube);
            var a = Parked(qa.cube);
            var b = Parked(qa.cone);
            health.TryHit(a);   // guard absorbs
            health.TryHit(b);   // same step: ignored
            Assert.AreEqual(1, health.IgnoredSameStepContacts);
            health.ApplyDamage(5, "x"); // window (guard hit started it) -> ignored
            Assert.IsTrue(health.IsImmune);
            registry.ClearAll();

            health.MaxHealthBonus = 40;
            health.ApplyDamage(1, "pre");
            run.Retry();
            yield return null;
            Assert.AreEqual(health.baseMaxHealth + 40, health.Max);
            Assert.AreEqual(health.Max, health.Current);
            Assert.AreEqual(0, health.GuardCharges);
            Assert.IsFalse(health.IsImmune, "window must not leak into the new run");
            Assert.AreEqual("", health.LastDamageCause);
            Assert.AreEqual(0, health.IgnoredSameStepContacts);
            Assert.IsNull(health.LastHitBy);
            // the very first contact of the new run lands immediately, even in the same frame as the reset
            Assert.AreEqual(5, health.ApplyDamage(5, "first-of-new-run").damageApplied);
            Assert.AreEqual(health.Max - 5, health.Current);

            health.MaxHealthBonus = 0;
            run.Retry();
            yield return null;
            Assert.AreEqual(health.baseMaxHealth, health.Max, "bonus removed -> base max next run");
        }

        [UnityTest]
        public IEnumerator AH15_MaxHealthBonus_DoesNotChangeCurrentRunUntilNewRun()
        {
            yield return LoadArena();
            int max = health.Max;
            health.MaxHealthBonus = 25;
            Assert.AreEqual(max, health.Max, "mid-run bonus changes nothing until the next run starts");
            Assert.AreEqual(max, health.Current);
            run.Retry();
            yield return null;
            Assert.AreEqual(max + 25, health.Current);
            health.MaxHealthBonus = 0;
        }

        [UnityTest]
        public IEnumerator AH16_Heal_ClampsToMax_AndEventsReportActualAmount()
        {
            yield return LoadArena();
            int healedEvents = 0;
            health.Healed += a => healedEvents += a;
            Assert.AreEqual(0, health.Heal(50), "full health: nothing healed");
            Assert.AreEqual(0, healedEvents);
            health.ApplyDamage(30, "setup");
            Assert.AreEqual(10, health.Heal(10));
            Assert.AreEqual(20, health.Heal(10_000));
            Assert.AreEqual(health.Max, health.Current);
            Assert.AreEqual(30, healedEvents);
            Assert.AreEqual(0, health.Heal(-5));
            yield return null;
        }

        // ---- menus / results ----

        [UnityTest]
        public IEnumerator AH17_NoDamage_WhileCardMenuOpen_EvenWithHazardLaunchedIn()
        {
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            run.CompleteWave();
            yield return null;
            Assert.AreEqual(RunState.Cards, run.State);
            Assert.AreEqual(0f, Time.timeScale, "world frozen in the card menu");
            int before = health.Current;
            Aim(qa.cone, 2f);
            Aim(qa.cube, 2f, -1f);
            yield return new WaitForSecondsRealtime(1.0f);
            Assert.AreEqual(before, health.Current, "no damage while the card menu is open");
            Assert.AreEqual(RunState.Cards, run.State);
            registry.ClearAll();
            cards.Choose(0);
            yield return null;
            Assert.AreEqual(before, health.Current);
        }

        [UnityTest]
        public IEnumerator AH18_NoDamage_OnResultsScreens_FromGameSpawnPath()
        {
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            for (int g = 0; g < 8 && run.State != RunState.Victory; g++)
            {
                run.CompleteWave();
                yield return null;
                if (run.State == RunState.Cards) { cards.Choose(0); yield return null; }
            }
            Assert.AreEqual(RunState.Victory, run.State);
            int before = health.Current;
            Assert.IsFalse(spawner.spawningEnabled, "spawning stops on the results screen");
            bool spawned = spawner.RequestSpawn(qa.cone);
            Assert.IsFalse(spawned, "game spawn path refuses on results");
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.AreEqual(before, health.Current);
            Assert.AreEqual(0, registry.ActiveHazards.Count);
        }

        [UnityTest]
        public IEnumerator AH19_Invulnerability_DoesNotElapseWhilePaused_OrInCardMenu()
        {
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            health.ApplyDamage(5, "setup");
            float remaining = health.ImmuneRemaining;
            Assert.Greater(remaining, 0.3f);
            run.CompleteWave(); // frozen menu (timeScale 0) with the window open
            yield return null;
            Assert.AreEqual(RunState.Cards, run.State);
            yield return new WaitForSecondsRealtime(1.0f);
            Assert.IsTrue(health.IsImmune, "window frozen with the world in the card menu");
            Assert.AreEqual(remaining, health.ImmuneRemaining, 0.05f);
            cards.Choose(0);
            yield return null;
        }

        // ---- probe: kill outside a live wave ----

        [UnityTest]
        public IEnumerator AH20_LethalPenaltyDuringCardMenu_RunMustEnd()
        {
            // GDD 4.3.1: zero Health ends the run. A penalty can be committed when a minigame resolves, i.e. possibly
            // while the card menu is the active state.
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            run.CompleteWave();
            yield return null;
            Assert.AreEqual(RunState.Cards, run.State);
            var r = health.ApplyPenaltyDamage(health.Current, "penalty-in-cards");
            yield return null;
            Assert.IsTrue(r.died);
            Assert.IsTrue(health.IsDefeated);
            Assert.AreEqual(RunState.Defeat, run.State, "Health is 0 but the run did not end (state " + run.State + ")");
        }

        [UnityTest]
        public IEnumerator AH21_LethalPenaltyOnVictoryScreen_StateStaysVictory_Observed()
        {
            // Mutual exclusion probe: victory first, then a lethal penalty. Whichever happens first wins.
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            for (int g = 0; g < 8 && run.State != RunState.Victory; g++)
            {
                run.CompleteWave();
                yield return null;
                if (run.State == RunState.Cards) { cards.Choose(0); yield return null; }
            }
            Assert.AreEqual(RunState.Victory, run.State);
            health.ApplyPenaltyDamage(health.Current, "late-penalty");
            yield return null;
            Debug.Log($"[QA_G1 AH21] after lethal penalty on Victory screen: state={run.State} defeated={health.IsDefeated} health={health.Current}");
            Assert.AreEqual(RunState.Victory, run.State, "victory first stays victory");
        }
    }
}
