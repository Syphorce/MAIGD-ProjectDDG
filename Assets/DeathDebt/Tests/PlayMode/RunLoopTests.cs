using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>Runtime proxies for GDD v1.1 §6.2–6.4: U12, U13, U20 (cards and comfort), U22 (repeated runs), state rules.</summary>
    public class RunLoopTests
    {
        RunStateMachine run;
        CardSelectionController cards;
        MapUpgradeState map;
        HazardRegistry registry;
        HazardSpawner spawner;
        PlayerHealth health;
        PauseController pause;
        InputRouter input;
        FirstPersonPlayerMotor player;
        ComfortSettingsService comfort;

        IEnumerator LoadArena(float waveScale = 0.1f)
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            cards = UnityEngine.Object.FindFirstObjectByType<CardSelectionController>();
            map = UnityEngine.Object.FindFirstObjectByType<MapUpgradeState>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>();
            pause = UnityEngine.Object.FindFirstObjectByType<PauseController>();
            input = UnityEngine.Object.FindFirstObjectByType<InputRouter>();
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>().enabled = false;
            health.Invulnerable = true; // loop tests: hazards fly, nothing ends the attempt early
            run.waveDurationScale = waveScale;
            for (int i = 0; i < 5; i++) yield return null;
        }

        [TearDown]
        public void TearDown() => Time.timeScale = 1f;

        static IEnumerator WaitUntil(Func<bool> condition, float timeoutRealtime)
        {
            float t = 0f;
            while (!condition() && t < timeoutRealtime) { t += Time.unscaledDeltaTime; yield return null; }
            Assert.IsTrue(condition(), "Timed out");
        }

        int IndexOf(CardEffect effect)
        {
            for (int i = 0; i < cards.CurrentOffer.Count; i++) if (cards.CurrentOffer[i].effect == effect) return i;
            return -1;
        }

        [UnityTest]
        public IEnumerator Ready_IsIdle_UntilBegin()
        {
            yield return LoadArena();
            Assert.AreEqual(RunState.Ready, run.State);
            yield return new WaitForSeconds(1.5f);
            Assert.AreEqual(RunState.Ready, run.State, "Waves start only on the player's input");
            Assert.AreEqual(0, registry.CountLive(), "No spawns in READY");
            Assert.AreEqual(InputRouter.Mode.Gameplay, input.CurrentMode, "Player can move in READY");
            run.BeginTrial();
            Assert.AreEqual(RunState.Wave, run.State);
            Assert.AreEqual(0, run.WaveIndex);
            run.BeginTrial();
            Assert.AreEqual(0, run.WaveIndex, "BeginTrial is idempotent");
        }

        [UnityTest]
        public IEnumerator U12_ThreeCardMenus_FreezeTime_AndApplyChoices()
        {
            yield return LoadArena(0.1f); // 2 s waves
            float fovBefore = comfort.FieldOfView;
            run.BeginTrial();

            // Wave 1 → card 1: hazards cleared, time frozen, menu input, C05 guaranteed.
            yield return WaitUntil(() => run.State == RunState.Cards, 6f);
            Assert.AreEqual(1, run.WavesCompleted);
            Assert.AreEqual(0, registry.CountLive(), "Wave-end hazards cleared");
            Assert.AreEqual(0f, Time.timeScale, "Gameplay time frozen during card choice");
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode);
            Assert.AreEqual(3, cards.CurrentOffer.Count);
            int heading = IndexOf(CardEffect.HeadingTriangle);
            Assert.GreaterOrEqual(heading, 0, "C05 offered after Wave 1");
            float frozenAt = run.WaveElapsed;
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.AreEqual(frozenAt, run.WaveElapsed, "Wave clock must not advance in the card menu");

            Assert.IsTrue(cards.Choose(heading));
            Assert.IsFalse(cards.Choose(0), "A menu applies at most one card");
            Assert.IsTrue(map.HeadingTriangle);
            Assert.AreEqual(RunState.Wave, run.State);
            Assert.AreEqual(1, run.WaveIndex);
            Assert.AreEqual(1f, Time.timeScale);
            Assert.AreEqual(InputRouter.Mode.Gameplay, input.CurrentMode);

            // Wave 2 → card 2: C05 no longer eligible; take Fleet Feet.
            yield return WaitUntil(() => run.State == RunState.Cards, 6f);
            Assert.AreEqual(-1, IndexOf(CardEffect.HeadingTriangle), "C05 not offered after its cap");
            int fleet = IndexOf(CardEffect.FleetFeet);
            Assert.GreaterOrEqual(fleet, 0, "With C05 taken, the three remaining cards are all offered");
            cards.Choose(fleet);
            Assert.AreEqual(1.15f, player.speedMultiplier, 1e-4f);

            // Wave 3 → card 3: take whatever is first; still three distinct cards.
            yield return WaitUntil(() => run.State == RunState.Cards, 6f);
            Assert.AreEqual(3, cards.CurrentOffer.Count);
            cards.Choose(0);
            Assert.AreEqual(3, cards.Picked.Count);
            Assert.AreEqual(fovBefore, comfort.FieldOfView, "Cards never change comfort settings");
        }

        [UnityTest]
        public IEnumerator U13_Wave4_EndsInVictoryOnce_NoFourthCard_ThenCleanReplay()
        {
            yield return LoadArena(0.1f);
            comfort.SetFieldOfView(78f);
            int victories = 0;
            run.StateChanged += s => { if (s == RunState.Victory) victories++; };
            run.BeginTrial();
            for (int menu = 0; menu < 3; menu++)
            {
                yield return WaitUntil(() => run.State == RunState.Cards, 6f);
                int early = IndexOf(CardEffect.EarlyWarning);
                cards.Choose(early >= 0 ? early : 0);
            }
            yield return WaitUntil(() => run.State == RunState.Victory, 8f);
            Assert.AreEqual(4, run.WavesCompleted);
            Assert.IsFalse(cards.IsOffering, "No card after Wave 4");
            Assert.AreEqual(0, registry.CountLive());
            Assert.IsFalse(spawner.spawningEnabled);
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode, "Pointer freed for Replay");
            run.CompleteWave();
            yield return null;
            Assert.AreEqual(1, victories, "Victory fires exactly once");

            // Death can't follow victory.
            health.Invulnerable = false;
            for (int i = 0; i < 3; i++) health.TryHit(null);
            Assert.AreEqual(RunState.Victory, run.State);

            run.Retry();
            yield return null;
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(0, cards.Picked.Count, "Cards reset");
            Assert.AreEqual(1f, player.speedMultiplier);
            Assert.AreEqual(0f, spawner.warningBonusSeconds);
            Assert.IsFalse(map.HeadingTriangle, "C05 resets on retry (U20)");
            Assert.AreEqual(health.UpgradedMaxHealth, health.Current, "A new run starts at full Health");
            Assert.AreEqual(0f, run.AttemptSeconds);
            Assert.AreEqual(78f, comfort.FieldOfView, "Comfort settings survive retry (U20)");
            Assert.IsTrue(spawner.spawningEnabled);
            Assert.AreEqual(InputRouter.Mode.Gameplay, input.CurrentMode);
        }

        [UnityTest]
        public IEnumerator DeathAndVictory_AreExclusive_DeathFirst()
        {
            yield return LoadArena(0.1f);
            run.BeginTrial();
            for (int menu = 0; menu < 3; menu++)
            {
                yield return WaitUntil(() => run.State == RunState.Cards, 6f);
                cards.Choose(0);
            }
            Assert.AreEqual(3, run.WaveIndex);
            run.waveDurationScale = 1f; // full 25 s Wave 4: room for several hits with 0.5 s invulnerability between them
            health.Invulnerable = false;
            // Live Wave 4 hazards may land hits too (and trigger immunity), so hit until defeated.
            float t = 0f;
            while (!health.IsDefeated && t < 8f) { health.TryHit(null); t += Time.deltaTime; yield return null; }
            Assert.AreEqual(RunState.Defeat, run.State);
            run.CompleteWave(); // the final wave's timer firing in the same frame
            Assert.AreEqual(RunState.Defeat, run.State, "Victory can't follow death");
            Assert.AreEqual(4, run.WaveIndex + 1, "Results report the wave reached");
        }

        [UnityTest]
        public IEnumerator Pause_FreezesWaveClock_AndPauseOverCardsKeepsMenu()
        {
            yield return LoadArena(0.5f); // 10 s waves
            run.BeginTrial();
            yield return new WaitForSeconds(0.5f);
            pause.SetPaused(true);
            float at = run.WaveElapsed;
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.AreEqual(at, run.WaveElapsed, "Wave clock runs only in active play");
            pause.SetPaused(false);

            run.CompleteWave();
            Assert.AreEqual(RunState.Cards, run.State);
            pause.SetPaused(true);
            pause.SetPaused(false);
            Assert.AreEqual(0f, Time.timeScale, "Closing pause over the card menu keeps time frozen");
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode);
            Assert.IsTrue(cards.IsOffering);
        }

        [UnityTest]
        public IEnumerator Waves_NeverExceedTotalOrFamilyCaps()
        {
            yield return LoadArena(1f);
            run.BeginTrial();
            for (int menu = 0; menu < 3; menu++)
            {
                run.CompleteWave();
                cards.Choose(0);
            }
            Assert.AreEqual(3, run.WaveIndex, "Testing the densest wave");
            var wave = run.CurrentWave;
            HazardDefinition cone = null;
            int coneCap = 0;
            foreach (var f in wave.families) if (f.hazard.kind == HazardKind.Cone) { cone = f.hazard; coneCap = f.maxActive; }
            int peak = 0;
            float t = 0f;
            while (t < 12f)
            {
                int live = registry.CountLive();
                peak = Mathf.Max(peak, live);
                Assert.LessOrEqual(live, wave.maxActive, "Total cap exceeded");
                Assert.LessOrEqual(registry.CountLiveOf(cone), coneCap, "Cone cap exceeded");
                t += Time.deltaTime;
                yield return null;
            }
            Assert.GreaterOrEqual(peak, wave.maxActive - 2, $"Wave 4 should get close to its cap (peak {peak})");
        }

        [UnityTest]
        public IEnumerator U22_FiveFullRetries_LeaveNothingBehind()
        {
            yield return LoadArena(0.1f);
            int instancesAfterFirst = -1;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                run.BeginTrial();
                for (int menu = 0; menu < 3; menu++)
                {
                    yield return WaitUntil(() => run.State == RunState.Cards, 6f);
                    cards.Choose(0);
                }
                yield return WaitUntil(() => run.State == RunState.Victory, 8f);
                run.Retry();
                yield return null;
                Assert.AreEqual(RunState.Ready, run.State);
                Assert.AreEqual(0, registry.CountLive(), $"Attempt {attempt + 1}: hazards or warnings leaked");
                Assert.AreEqual(1f, Time.timeScale);
                Assert.AreEqual(0, cards.Picked.Count);
                if (attempt == 0) instancesAfterFirst = registry.InstantiatedCount;
            }
            Assert.LessOrEqual(registry.InstantiatedCount, instancesAfterFirst + 12, "Pools should be reused across attempts");
        }
    }
}
