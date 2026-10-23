using System;
using System.Collections;
using System.IO;
using System.Linq;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Shared in-memory profile for G3 PlayMode tests: the same instance is handed to every scene load (so reloading the
    /// scene = relaunching the game over the same save), with save-fault injection. Never touches the player's files.
    /// </summary>
    internal sealed class QA_G3_PlayStore : IProfileStore
    {
        readonly MemoryProfileStore inner = new MemoryProfileStore();
        public bool AlwaysFail;
        public Func<ProfileData, bool> FailWhen;
        public int Failures;

        public ProfileLoadResult Load() { return inner.Load(); }

        public void Save(ProfileData d)
        {
            if (AlwaysFail || (FailWhen != null && FailWhen(d)))
            {
                Failures++;
                throw new IOException("QA injected save failure #" + Failures);
            }
            inner.Save(d);
        }

        /// <summary>The last durably saved profile (what a relaunch would read).</summary>
        public ProfileData Saved { get { return inner.Load().Data; } }

        public static QA_G3_PlayStore Seeded(long wallet, long debt = ProfileData.StartingDebt)
        {
            var s = new QA_G3_PlayStore();
            s.inner.Save(new ProfileData { wallet = wallet, debt = debt });
            return s;
        }

        public static void Use(QA_G3_PlayStore store) { ProfileHost.StoreFactoryOverride = () => store; }
        public static void Restore() { ProfileHost.StoreFactoryOverride = () => new MemoryProfileStore(); }
    }

    internal static class QA_G3_Play
    {
        /// <summary>Enables the reward chest on the path installed by <see cref="QA_G2_Arena.UsePath"/> (code-made paths default it off).</summary>
        public static RewardChestSettings EnableChest(QA_G2_Arena a, int minigameNumber, params CardDefinition[] pool)
        {
            var cs = a.run.path.rewardChest;
            Assert.IsNotNull(cs);
            cs.enabled = true;
            cs.chestId = "qa_chest";
            cs.minigameNumber = minigameNumber;
            cs.position = new Vector2(4f, 0f);
            cs.interactRadius = 1.75f;
            cs.extraIntroSeconds = 6f;
            cs.cardPool.Clear();
            cs.cardPool.AddRange(pool);
            Assert.IsNotNull(a.run.ChestSettings, "chest active on the path");
            return cs;
        }

        public static IEnumerator Kill(QA_G2_Arena a)
        {
            for (int i = 0; i < 10 && !a.health.IsDefeated; i++)
            {
                a.health.ApplyPenaltyDamage(1000, "QA lethal");
                yield return null;
            }
            Assert.IsTrue(a.health.IsDefeated, "setup: player defeated");
        }

        public static int CountId(ProfileData d, string id) { return d.appliedTransactionIds.Count(x => x == id); }
    }

    /// <summary>
    /// Independent QA (G3) in the real arena: shop effects on the next run (B), held/pending commits in the real sequencer
    /// (A2), relaunch through a scene reload (A1/B), and the reward chest (C). Front end suppressed (assembly default).
    /// </summary>
    public class QA_G3_MetaLoopTests
    {
        QA_G2_Arena a;
        QA_G3_PlayStore store;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            QA_G3_PlayStore.Restore();
            MetaFlowView.SuppressFrontEnd = true;
            a = null;
        }

        IEnumerator Load(QA_G3_PlayStore s)
        {
            store = s;
            QA_G3_PlayStore.Use(s);
            a = new QA_G2_Arena();
            yield return a.Load();
            Assert.IsNotNull(a.run.profileHost, "RunStateMachine must use the scene's ProfileHost (G3 wiring)");
            Assert.IsTrue(a.run.profileHost.IsAvailable);
        }

        EconomyService Eco => a.run.EnsureEconomy();
        RunSession S => a.run.Session;

        // ---------------- B. shop purchases affect the next run ----------------

        [UnityTest]
        public IEnumerator B01_EachUpgradeAndContract_AffectsTheNextRun_WalletNotCarried()
        {
            yield return Load(QA_G3_PlayStore.Seeded(20000));
            Assert.AreEqual(20000, Eco.Wallet, "seeded profile loaded");
            int baseMax = a.health.baseMaxHealth;
            float baseSpeed = a.player.tuning.moveSpeed;
            foreach (var t in new[] { UpgradeType.MovementSpeed, UpgradeType.MaxHealth, UpgradeType.Luck })
                Assert.IsTrue(Eco.PurchaseUpgradeTier(t, 1).IsApplied, t.ToString());
            Assert.IsTrue(Eco.PurchaseContract("contract_reprieve").IsApplied);
            Assert.IsTrue(Eco.PurchaseContract("contract_opening_credit").IsApplied);
            Assert.AreEqual(8000, Eco.Wallet);

            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f));
            a.run.BeginTrial();
            Assert.AreEqual(RunState.Intro, a.run.State);
            yield return null;
            Assert.AreEqual(baseMax + 10, a.health.Max, "Max Health tier 1 = +10 HP");
            Assert.AreEqual(a.health.Max, a.health.Current, "run starts at full upgraded max");
            Assert.AreEqual(1.05f, a.player.permanentSpeedMultiplier, 1e-4f);
            Assert.AreEqual(baseSpeed * 1.05f * a.player.speedMultiplier, a.player.EffectiveMoveSpeed, 1e-3f);
            Assert.Greater(a.player.EffectiveMoveSpeed, baseSpeed * a.player.speedMultiplier, "movement speed increased");
            Assert.AreEqual(1, S.PermanentLuck);
            Assert.AreEqual(1, S.EffectiveLuck);
            Assert.GreaterOrEqual(a.health.GuardCharges, 1, "Contract Reprieve: Guard at Run Start");
            Assert.LessOrEqual(a.health.GuardCharges, a.health.maxGuardCharges);
            Assert.AreEqual(500, S.CarriedCash, "Opening Credit: configured carried cash");
            Assert.AreEqual(8000, Eco.Wallet, "wallet is not carried in");
            Assert.AreEqual(1, a.run.LastRunModifiers.ProtectionCharges);
        }

        [UnityTest]
        public IEnumerator B02_Effects_PersistThroughDeathAndRelaunch()
        {
            var s = QA_G3_PlayStore.Seeded(20000);
            yield return Load(s);
            int baseMax = a.health.baseMaxHealth;
            Assert.IsTrue(Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1).IsApplied);
            Assert.IsTrue(Eco.PurchaseContract("contract_opening_credit").IsApplied);
            Assert.IsTrue(Eco.PurchaseContract("contract_reprieve").IsApplied);

            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f), a.Short(ObjectiveType.Survival, 30f));
            yield return a.BeginRun();
            yield return QA_G3_Play.Kill(a);
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Defeat, 3f, "defeat");
            Assert.AreEqual(RunOutcome.Death, S.Outcome);
            Assert.AreEqual(500, S.Stats.CashForfeited, "starter cash lost on death");
            Assert.AreEqual(10000, Eco.Wallet, "death never touches the wallet");

            yield return QA_G2_Arena.Realtime(0.2f);
            a.restart.Restart();
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Ready, 2f, "ready");
            a.run.BeginTrial();
            yield return null;
            Assert.AreEqual(baseMax + 10, a.health.Max, "after death");
            Assert.AreEqual(500, S.CarriedCash);
            Assert.GreaterOrEqual(a.health.GuardCharges, 1);

            // relaunch: reload the scene over the same save
            yield return Load(s);
            Assert.AreEqual(10000, Eco.Wallet);
            var p = a.run.Profile.Snapshot();
            Assert.AreEqual(1, p.maxHealthTier);
            Assert.AreEqual(2, p.ownedContracts.Count);
            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f));
            a.run.BeginTrial();
            yield return null;
            Assert.AreEqual(baseMax + 10, a.health.Max, "after relaunch");
            Assert.AreEqual(500, S.CarriedCash);
            Assert.GreaterOrEqual(a.health.GuardCharges, 1);
        }

        // ---------------- A2. pending commits in the real sequencer ----------------

        [UnityTest]
        public IEnumerator A01_PayoutSaveFails_RunHeldInResolve_CannotAbandon_AppliedOnceWhenSaved()
        {
            yield return Load(new QA_G3_PlayStore());
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.6f), a.Short(ObjectiveType.Survival, 30f));
            a.run.commitRetrySeconds = 0.2f;
            a.run.commitRetryMaxSeconds = 0.4f;
            long debt0 = Eco.Debt;
            yield return a.BeginRun();
            string runId = S.RunId;
            store.AlwaysFail = true;
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Resolve, 5f, "resolve");
            Assert.AreEqual(PendingCommit.Payout, S.Pending);
            Assert.AreEqual(0, S.CarriedCash, "not credited before saved");
            Assert.AreEqual(debt0, Eco.Debt);
            yield return QA_G2_Arena.Realtime(1.5f);
            Assert.AreEqual(RunState.Resolve, a.run.State, "the run is held while the payout is unsaved");
            Assert.GreaterOrEqual(a.run.CommitRetryCount, 2, "automatic retries with backoff");
            a.restart.Restart();
            yield return null;
            Assert.AreEqual(RunState.Resolve, a.run.State, "restart refused while pending");
            Assert.IsFalse(S.IsTerminal, "not abandoned");

            store.AlwaysFail = false;
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Intermission, 5f, "resolve continues once saved");
            Assert.AreEqual(PendingCommit.None, S.Pending);
            Assert.AreEqual(debt0 - 750, Eco.Debt, "deducted exactly once");
            Assert.AreEqual(14250, S.CarriedCash, "credited exactly once");
            Assert.AreEqual(15000, S.Stats.PayoutsGross);
            Assert.AreEqual(1, QA_G3_Play.CountId(store.Saved, "run:" + runId + ":mg0:payout"));
            Assert.AreEqual(debt0 - 750, store.Saved.debt);
        }

        [UnityTest]
        public IEnumerator A02_VictoryBankSaveFails_RunHeld_NoResult_BanksOnceWhenSaved()
        {
            yield return Load(new QA_G3_PlayStore());
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.6f));
            a.run.commitRetrySeconds = 0.2f;
            a.run.commitRetryMaxSeconds = 0.4f;
            yield return a.BeginRun();
            string runId = S.RunId;
            store.FailWhen = d => d.wallet > 0; // the payout (debt only) saves; the bank (wallet) fails
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Resolve, 5f, "resolve");
            yield return null;
            Assert.AreEqual(PendingCommit.Victory, S.Pending);
            Assert.AreEqual(RunOutcome.None, S.Outcome, "no victory reported before the bank is saved");
            Assert.AreEqual(0, Eco.Wallet);
            yield return QA_G2_Arena.Realtime(1.2f);
            Assert.AreEqual(RunState.Resolve, a.run.State, "no Run Result while the bank is unsaved");
            a.restart.Restart();
            yield return null;
            Assert.AreEqual(RunState.Resolve, a.run.State, "restart refused");

            store.FailWhen = null;
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Victory, 5f, "victory once saved");
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome);
            Assert.AreEqual(14250, Eco.Wallet);
            Assert.AreEqual(14250, store.Saved.wallet);
            Assert.AreEqual(1, QA_G3_Play.CountId(store.Saved, "run:" + runId + ":victory"));
        }

        // ---------------- C. reward chest ----------------

        [UnityTest]
        public IEnumerator C01_ChestClaim_OneFreeEligibleCard_NoCash_SecondClaimRefused_NoPermanentItem()
        {
            yield return Load(QA_G3_PlayStore.Seeded(5000));
            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f));
            QA_G3_Play.EnableChest(a, 1);
            a.run.BeginTrial();
            yield return null;
            Assert.AreEqual(RunState.Intro, a.run.State);
            Assert.IsTrue(a.run.ChestClaimable);
            Assert.Greater(a.run.IntroRemaining, 5f, "extra safe intro while the chest is unclaimed");
            long debt = Eco.Debt, wallet = Eco.Wallet, cash = S.CarriedCash;
            int picks = a.cards.Picked.Count;
            var before = a.run.Profile.Snapshot();

            var r = a.run.ClaimChest(out var card);
            Assert.IsTrue(r.IsApplied, r.Status + "/" + r.Reason);
            Assert.IsNotNull(card);
            CollectionAssert.Contains(a.cards.pool, card, "drawn from the run pool");
            Assert.AreEqual(picks + 1, a.cards.Picked.Count, "exactly one card granted");
            Assert.AreEqual(debt, Eco.Debt);
            Assert.AreEqual(wallet, Eco.Wallet);
            Assert.AreEqual(cash, S.CarriedCash, "free: no cash moved");

            var r2 = a.run.ClaimChest(out var card2);
            Assert.AreEqual(TransactionStatus.Duplicate, r2.Status);
            Assert.AreEqual(RejectReason.AlreadyClaimed, r2.Reason);
            Assert.IsNull(card2);
            Assert.AreEqual(picks + 1, a.cards.Picked.Count);
            Assert.IsFalse(a.run.ChestClaimable);
            var after = a.run.Profile.Snapshot();
            Assert.AreEqual(before.movementSpeedTier + before.maxHealthTier + before.luckTier, after.movementSpeedTier + after.maxHealthTier + after.luckTier);
            CollectionAssert.AreEqual(before.ownedContracts, after.ownedContracts);
        }

        [UnityTest]
        public IEnumerator C02_Chest_NotClaimableOutsideItsMinigameIntroOrLive()
        {
            yield return Load(new QA_G3_PlayStore());
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.6f), a.Short(ObjectiveType.Survival, 30f));
            QA_G3_Play.EnableChest(a, 2);
            Assert.AreEqual(RejectReason.WrongPhase, a.run.ClaimChest(out _).Reason, "READY");
            yield return a.BeginRun();
            Assert.IsFalse(a.run.ChestClaimable, "minigame 1 is not the chest's minigame");
            Assert.AreEqual(RejectReason.WrongPhase, a.run.ClaimChest(out _).Reason);
            yield return a.ToIntermission();
            Assert.AreEqual(RejectReason.WrongPhase, a.run.ClaimChest(out _).Reason, "intermission");
            Assert.IsFalse(S.HasClaimedChest("qa_chest"));
            Assert.IsTrue(a.run.SaveCash().IsApplied);
            Assert.IsTrue(a.run.ContinueRun());
            yield return null;
            Assert.AreEqual(RunState.Intro, a.run.State);
            Assert.IsTrue(a.run.ChestClaimable, "minigame 2 intro");
            Assert.IsTrue(a.run.ClaimChest(out _).IsApplied);
        }

        [UnityTest]
        public IEnumerator C03_Chest_NoEligibleCard_NotEligible_ChestStaysClaimable_StackCapRespected()
        {
            yield return Load(new QA_G3_PlayStore());
            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f));
            var guard = a.PoolCard("C02");
            QA_G3_Play.EnableChest(a, 1, guard);
            a.run.BeginTrial();
            yield return null;
            while (a.health.AddGuardCharge()) { }
            int max = a.health.GuardCharges;
            Assert.AreEqual(a.health.maxGuardCharges, max);
            var r = a.run.ClaimChest(out var card);
            Assert.AreEqual(TransactionStatus.Rejected, r.Status);
            Assert.AreEqual(RejectReason.NotEligible, r.Reason);
            Assert.IsNull(card);
            Assert.AreEqual(max, a.health.GuardCharges, "Guard stack cap respected");
            Assert.IsFalse(S.HasClaimedChest("qa_chest"), "chest stays closed");
            Assert.IsTrue(a.run.ChestClaimable, "still claimable");

            a.health.ApplyDamage(10, "QA: consume a Guard");
            Assert.Less(a.health.GuardCharges, max, "setup: a hit consumed a Guard");
            var ok = a.run.ClaimChest(out card);
            Assert.IsTrue(ok.IsApplied, ok.Reason.ToString());
            Assert.AreSame(guard, card);
            Assert.AreEqual(max, a.health.GuardCharges);
        }

        [UnityTest]
        public IEnumerator C04_ChestCard_ClearedAtRunEnd_ClaimableAgainNextRun()
        {
            yield return Load(new QA_G3_PlayStore());
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.6f));
            var fleet = a.PoolCard("C01");
            QA_G3_Play.EnableChest(a, 1, fleet);
            a.run.BeginTrial();
            yield return null;
            Assert.IsTrue(a.run.ClaimChest(out var card).IsApplied);
            Assert.AreSame(fleet, card);
            Assert.AreEqual(1, a.cards.PickCount(fleet));
            Assert.Greater(a.player.speedMultiplier, 1f, "card effect applied");
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Victory, 12f, "victory");
            Assert.AreEqual(0, a.cards.Picked.Count, "chest card cleared at run end");
            Assert.AreEqual(1f, a.player.speedMultiplier, 1e-5f);
            var p = a.run.Profile.Snapshot();
            Assert.AreEqual(0, p.movementSpeedTier + p.maxHealthTier + p.luckTier, "never a permanent upgrade");
            Assert.AreEqual(0, p.ownedContracts.Count, "never a Contract");

            yield return QA_G2_Arena.Realtime(0.2f);
            a.restart.Restart();
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Ready, 2f, "ready");
            a.run.BeginTrial();
            yield return null;
            Assert.IsTrue(a.run.ChestClaimable, "new run: chest claimable again");
            Assert.IsTrue(a.run.ClaimChest(out _).IsApplied);
        }
    }

    /// <summary>Independent QA (G3): real devices — chest Interact, Title/Shop flow, keyboard and gamepad UI navigation.</summary>
    public class QA_G3_MetaInputTests : InputTestFixture
    {
        Keyboard kb;
        QA_G2_Arena a;
        MetaFlowView meta;
        VisualElement root;

        public override void Setup()
        {
            base.Setup();
            kb = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
        }

        public override void TearDown()
        {
            Time.timeScale = 1f;
            MetaFlowView.SuppressFrontEnd = true;
            QA_G3_PlayStore.Restore();
            base.TearDown();
        }

        IEnumerator Load(bool frontEnd, QA_G3_PlayStore s = null)
        {
            MetaFlowView.SuppressFrontEnd = !frontEnd;
            QA_G3_PlayStore.Use(s ?? new QA_G3_PlayStore());
            a = new QA_G2_Arena();
            yield return a.Load();
            meta = UnityEngine.Object.FindFirstObjectByType<MetaFlowView>();
            Assert.IsNotNull(meta, "MetaFlowView in Exp1B_Arena");
            root = meta.GetComponent<UIDocument>().rootVisualElement;
            yield return null;
        }

        IEnumerator Tap(ButtonControl key)
        {
            Press(key);
            yield return null;
            yield return null;
            Release(key);
            yield return null;
            yield return null;
        }

        string Focused()
        {
            var f = root.panel != null ? root.panel.focusController.focusedElement as VisualElement : null;
            return f != null ? f.name : "<none>";
        }

        /// <summary>A UI Toolkit submit on the named button (what Enter / South / a click does to a focused button).</summary>
        void Submit(string name)
        {
            var b = root.Q<UnityEngine.UIElements.Button>(name);
            Assert.IsNotNull(b, "button " + name);
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
        }

        // ---------------- C. physical chest interaction ----------------

        [UnityTest]
        public IEnumerator C05_Chest_PhysicalInteract_E_InRange_FreshPressRequired()
        {
            yield return Load(false);
            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f));
            QA_G3_Play.EnableChest(a, 1);
            var chest = UnityEngine.Object.FindFirstObjectByType<RewardChest>();
            Assert.IsNotNull(chest, "RewardChest in the scene");
            a.run.BeginTrial();
            yield return null;
            yield return null;
            Assert.IsTrue(chest.IsPresent, "chest stands during its minigame intro");
            float y = a.spawn.position.y;

            a.player.Teleport(new Vector3(-6f, y, 0f), 0f);
            yield return null;
            Press(kb.eKey); // held from out of range
            yield return null;
            a.player.Teleport(new Vector3(4f, y, 1.2f), 180f);
            yield return QA_G2_Arena.Realtime(0.7f);
            Assert.IsTrue(chest.PlayerInRange, "player within the interact radius");
            Assert.IsFalse(a.run.Session.HasClaimedChest("qa_chest"), "a held key never claims");
            Release(kb.eKey);
            yield return null;
            int picks = a.cards.Picked.Count;
            yield return Tap(kb.eKey);
            Assert.IsTrue(a.run.Session.HasClaimedChest("qa_chest"), "a fresh E press in range claims the chest");
            Assert.AreEqual(picks + 1, a.cards.Picked.Count);
            Assert.IsTrue(chest.IsOpen);
            yield return Tap(kb.eKey);
            Assert.AreEqual(picks + 1, a.cards.Picked.Count, "second press: nothing more");
        }

        // ---------------- F. menus ----------------

        [UnityTest]
        public IEnumerator F01_Title_StartRun_Result_Shop_ConfirmPurchase_StartNextRun()
        {
            yield return Load(true);
            Assert.IsTrue(MetaFlowView.FrontEndActive);
            Assert.IsTrue(meta.IsTitleOpen, "title on launch");
            Assert.AreEqual(InputRouter.Mode.Menu, a.input.CurrentMode, "screens use the Menu map");
            Assert.AreEqual(RunState.Ready, a.run.State);

            Vector3 p0 = a.player.transform.position;
            Press(kb.wKey);
            Press(kb.spaceKey);
            for (int i = 0; i < 20; i++) yield return null;
            Release(kb.wKey);
            Release(kb.spaceKey);
            yield return null;
            Vector3 p1 = a.player.transform.position;
            Assert.Less(Vector2.Distance(new Vector2(p0.x, p0.z), new Vector2(p1.x, p1.z)), 0.01f, "no gameplay movement behind the title");
            Assert.AreEqual(RunState.Ready, a.run.State, "gameplay Begin key does nothing behind the title");

            int baseMax = a.health.baseMaxHealth;
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.5f));
            yield return QA_G2_Arena.Realtime(0.4f);
            Submit("title-start");
            yield return null;
            Assert.AreNotEqual(RunState.Ready, a.run.State, "START RUN starts a run");
            Assert.IsFalse(meta.IsTitleOpen);
            yield return QA_G2_Arena.Until(() => a.run.State == RunState.Victory, 8f, "victory");
            long wallet = a.run.Economy.Wallet;
            Assert.AreEqual(14250, wallet);

            yield return QA_G2_Arena.Realtime(0.3f);
            yield return Tap(kb.rKey); // Result CONTINUE (R)
            yield return QA_G2_Arena.Until(() => meta.IsShopOpen, 2f, "result → shop");
            Assert.AreEqual(InputRouter.Mode.Menu, a.input.CurrentMode);
            Assert.IsFalse(a.player.InputEnabled);
            yield return QA_G2_Arena.Realtime(0.4f);

            Submit("shop-item-MaxHealth");
            yield return null;
            yield return null;
            Assert.IsTrue(meta.IsConfirmOpen, "confirm dialog opens");
            Assert.AreEqual("confirm-no", Focused(), "confirm defaults to CANCEL");
            Submit("confirm-yes"); // inside the 0.35 s arm window
            yield return null;
            Assert.AreEqual(0, a.run.Profile.Snapshot().maxHealthTier, "early confirm ignored");
            yield return QA_G2_Arena.Realtime(0.4f);
            Submit("confirm-yes");
            Submit("confirm-yes"); // double confirm in the same frame
            yield return null;
            Assert.AreEqual(1, a.run.Profile.Snapshot().maxHealthTier, "exactly one tier");
            Assert.AreEqual(wallet - 1000, a.run.Economy.Wallet, "charged once");
            Assert.IsFalse(meta.IsConfirmOpen);
            StringAssert.StartsWith("OK", meta.LastFeedback);
            Assert.AreEqual(TransactionStatus.Duplicate, meta.Purchase(UpgradeType.MaxHealth, 1).Status);

            yield return QA_G2_Arena.Realtime(0.4f);
            Submit("shop-start");
            yield return null;
            Assert.AreNotEqual(RunState.Ready, a.run.State, "START NEXT RUN");
            Assert.IsFalse(meta.IsShopOpen);
            Assert.AreEqual(baseMax + 10, a.health.Max, "bought upgrade applies to the next run");
        }

        [UnityTest]
        public IEnumerator F02_Shop_InsufficientFunds_BlockedInUI_NoDialog_NoCharge()
        {
            yield return Load(true, QA_G3_PlayStore.Seeded(500));
            meta.ShowShop();
            yield return QA_G2_Arena.Realtime(0.45f);
            foreach (var item in new[] { "shop-item-Luck", "shop-item-contract_reprieve" })
            {
                var b = root.Q<UnityEngine.UIElements.Button>(item);
                Assert.IsNotNull(b, item);
                Assert.IsTrue(b.ClassListContains("shop-item--unavailable"), item + " shown unavailable");
                Submit(item);
                yield return null;
                Assert.IsFalse(meta.IsConfirmOpen, item + ": no purchase dialog");
                StringAssert.StartsWith("NO:", meta.LastFeedback, item);
            }
            Assert.AreEqual(500, a.run.EnsureEconomy().Wallet);
            Assert.AreEqual(0, a.run.Profile.Snapshot().luckTier);
            Assert.AreEqual(0, a.run.Profile.Snapshot().ownedContracts.Count);
        }

        [UnityTest]
        [Ignore("HARNESS LIMITATION (G3 QA decision 2026-10-23): InputTestFixture devices do not reach UI Toolkit runtime navigation/submit. Real-player evidence: smoke/smoke_final_launch2.log (focused window: D-pad/arrow navigation + South START RUN PASS). Counts as SKIPPED, not PASS.")]
        public IEnumerator F03_Keyboard_ArrowsNavigate_EnterStartsRun()
        {
            yield return Load(true);
            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f));
            yield return QA_G2_Arena.Realtime(0.5f);
            Assert.AreEqual("title-start", Focused(), "initial focus START RUN");
            yield return Tap(kb.downArrowKey);
            Assert.AreEqual("title-shop", Focused(), "Down arrow moves focus (keyboard UI navigation)");
            yield return Tap(kb.upArrowKey);
            Assert.AreEqual("title-start", Focused(), "Up arrow moves focus back");
            if (Focused() != "title-start") yield break; // never press Enter on QUIT (it would stop Play Mode)
            yield return Tap(kb.enterKey);
            yield return QA_G2_Arena.Until(() => a.run.State != RunState.Ready, 1f, "Enter on START RUN starts the run");
        }

        [UnityTest]
        [Ignore("HARNESS LIMITATION (G3 QA decision 2026-10-23): InputTestFixture devices do not reach UI Toolkit runtime navigation/submit. Real-player evidence: smoke/smoke_final_launch2.log (focused window: D-pad/arrow navigation + South START RUN PASS). Counts as SKIPPED, not PASS.")]
        public IEnumerator F04_Gamepad_DpadSouthEast_NavigateConfirmCancel()
        {
            var gp = InputSystem.AddDevice<Gamepad>();
            yield return Load(true, QA_G3_PlayStore.Seeded(5000));
            a.UsePath(null, a.Short(ObjectiveType.Survival, 30f));
            yield return QA_G2_Arena.Realtime(0.5f);
            Assert.AreEqual("title-start", Focused());
            yield return Tap(gp.dpad.down);
            Assert.AreEqual("title-shop", Focused(), "D-pad down moves focus (gamepad UI navigation)");
            if (Focused() != "title-shop") yield break;
            yield return Tap(gp.buttonSouth);
            yield return QA_G2_Arena.Until(() => meta.IsShopOpen, 1f, "South/A activates SHOP");
            yield return QA_G2_Arena.Realtime(0.45f);
            Assert.AreEqual("shop-item-MovementSpeed", Focused(), "shop focus: first affordable item");
            if (!Focused().StartsWith("shop-item")) yield break;
            yield return Tap(gp.buttonSouth);
            yield return null;
            Assert.IsTrue(meta.IsConfirmOpen, "South/A opens the confirm dialog");
            Assert.AreEqual("confirm-no", Focused());
            yield return QA_G2_Arena.Realtime(0.45f);
            yield return Tap(gp.buttonEast);
            Assert.IsFalse(meta.IsConfirmOpen, "East/B cancels the dialog");
            Assert.AreEqual(5000, a.run.Economy.Wallet, "cancel spends nothing");
            Assert.AreEqual(0, a.run.Profile.Snapshot().movementSpeedTier);
            yield return Tap(gp.buttonEast);
            Assert.IsTrue(meta.IsShopOpen, "Back never leaves the shop");
            Assert.AreEqual("shop-back", Focused(), "Back focuses BACK TO TITLE");
            if (Focused() != "shop-back") yield break;
            yield return Tap(gp.buttonSouth);
            yield return QA_G2_Arena.Until(() => meta.IsTitleOpen, 1f, "BACK TO TITLE");
            yield return QA_G2_Arena.Realtime(0.45f);
            if (Focused() != "title-start") Assert.Fail("title focus should be START RUN, was " + Focused());
            yield return Tap(gp.buttonSouth);
            yield return QA_G2_Arena.Until(() => a.run.State != RunState.Ready, 1f, "South/A on START RUN starts the run");
        }

        /// <summary>
        /// Held confirm (replaces the device-driven F05, whose keyboard presses never reach UI Toolkit in the test harness):
        /// CONFIRM is submitted on every frame for 1.5 s, the way a held or auto-repeating key would. Exactly one tier is bought.
        /// </summary>
        [UnityTest]
        public IEnumerator F05_HeldConfirm_RepeatedSubmitEveryFrame_PurchasesOnce()
        {
            yield return Load(true, QA_G3_PlayStore.Seeded(20000));
            meta.ShowShop();
            yield return QA_G2_Arena.Realtime(0.5f);
            Submit("shop-item-MovementSpeed");
            yield return null;
            yield return null;
            Assert.IsTrue(meta.IsConfirmOpen);
            Assert.AreEqual("confirm-no", Focused(), "confirm defaults to CANCEL");
            float t = 0f;
            int submits = 0;
            while (t < 1.5f) // starts inside the 0.35 s arm window and keeps going after the purchase
            {
                Submit("confirm-yes");
                submits++;
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.Greater(submits, 10);
            Assert.AreEqual(1, a.run.Profile.Snapshot().movementSpeedTier, "a held confirm buys exactly one tier");
            Assert.AreEqual(19000, a.run.Economy.Wallet, "charged once");
            Assert.IsFalse(meta.IsConfirmOpen);
        }
    }
}
