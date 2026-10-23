using System;
using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// G3 between-run flow (GDD Rev 2 §5.1, §8.5, §9.4; Docs/UX/G3_UX_Spec.md): Title → Run → Run Result → Outer Game Loop
    /// Shop → next Run, plus the save-status banner and the reward-chest prompt / toast.
    /// <para>Pure presentation and requests: purchases go through <see cref="EconomyService"/> (stable shop transaction ids,
    /// so a repeated confirm is a Duplicate) and runs start through <see cref="RunStateMachine.BeginTrial"/>. Screens
    /// switch the input to the Menu map (no gameplay input behind a modal), work with mouse, keyboard and gamepad
    /// (UI Toolkit focus navigation; South/A or Enter = confirm, East/B or Escape = back), ignore confirms for
    /// <see cref="inputArmSeconds"/> after opening, and drop focus when they close.</para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MetaFlowView : MonoBehaviour
    {
        /// <summary>
        /// Tests only: the regression suites play the arena without the Title/Shop layer (G2 behaviour: READY in the
        /// Gameplay map). Chest prompt, toast and save banner still work.
        /// </summary>
        public static bool SuppressFrontEnd;
        /// <summary>True while a front end is running in the scene (the Run Result then offers CONTINUE → shop).</summary>
        public static bool FrontEndActive { get; private set; }

        public RunStateMachine run;
        public ProfileHost profileHost;
        public InputRouter input;
        public RewardChest chest;
        [Tooltip("Confirms are ignored for this long after a screen or dialog opens (GDD §4.2.1 held-confirm hygiene).")]
        [Min(0f)] public float inputArmSeconds = 0.35f;
        [Tooltip("Chest toast display time, seconds.")]
        [Min(0.5f)] public float chestToastSeconds = 4f;

        enum Screen { None, Title, Shop }
        enum Dialog { None, Confirm, Quit }

        sealed class ShopItem
        {
            public bool IsUpgrade;
            public UpgradeType Type;
            public int Tier;            // the tier this purchase would buy (1-based)
            public string ContractId;
            public string Label;
            public long Price;
            public string ButtonName;
        }

        Screen screen;
        Dialog dialog;
        float screenOpenedAt, dialogOpenedAt, toastUntil;
        ShopItem pendingItem;
        string titleMessage = "";

        VisualElement root, titleOverlay, shopOverlay, confirmOverlay, quitOverlay, statsRow, contractsRow;
        Label titleStatus, titleDebt, titleWallet, titleMessageLabel, shopWallet, shopDebt, shopFeedback;
        Label confirmText, confirmWallet, saveBanner, chestPrompt, chestToast, titleComplete, titlePlaytest, shopPlaytest;
        Button titleStart, titleShop, titleQuit, shopStart, shopBack, confirmYes, confirmNo, quitKeep, quitAnyway;

        public bool IsTitleOpen => screen == Screen.Title;
        public bool IsShopOpen => screen == Screen.Shop;
        public bool IsConfirmOpen => dialog == Dialog.Confirm;
        public bool IsQuitConfirmOpen => dialog == Dialog.Quit;
        /// <summary>Last shop / title acknowledgment shown to the player.</summary>
        public string LastFeedback { get; private set; } = "";
        /// <summary>The save problem shown in the banner, or empty.</summary>
        public string SaveBannerText => saveBanner != null && saveBanner.style.display == DisplayStyle.Flex ? saveBanner.text : "";

        void Start()
        {
            root = GetComponent<UIDocument>().rootVisualElement;
            titleOverlay = root.Q("title-overlay");
            shopOverlay = root.Q("shop-overlay");
            confirmOverlay = root.Q("confirm-overlay");
            quitOverlay = root.Q("quit-overlay");
            statsRow = root.Q("shop-stats-row");
            contractsRow = root.Q("shop-contracts-row");
            titleStatus = root.Q<Label>("title-status");
            titleDebt = root.Q<Label>("title-debt");
            titleWallet = root.Q<Label>("title-wallet");
            titleMessageLabel = root.Q<Label>("title-message");
            titleComplete = root.Q<Label>("title-complete");
            titlePlaytest = root.Q<Label>("title-playtest");
            shopPlaytest = root.Q<Label>("shop-playtest");
            shopWallet = root.Q<Label>("shop-wallet");
            shopDebt = root.Q<Label>("shop-debt");
            shopFeedback = root.Q<Label>("shop-feedback");
            confirmText = root.Q<Label>("confirm-text");
            confirmWallet = root.Q<Label>("confirm-wallet");
            saveBanner = root.Q<Label>("save-banner");
            chestPrompt = root.Q<Label>("chest-prompt");
            chestToast = root.Q<Label>("chest-toast");
            titleStart = root.Q<Button>("title-start");
            titleShop = root.Q<Button>("title-shop");
            titleQuit = root.Q<Button>("title-quit");
            shopStart = root.Q<Button>("shop-start");
            shopBack = root.Q<Button>("shop-back");
            confirmYes = root.Q<Button>("confirm-yes");
            confirmNo = root.Q<Button>("confirm-no");
            quitKeep = root.Q<Button>("quit-keep");
            quitAnyway = root.Q<Button>("quit-anyway");

            titleStart.clicked += () => { if (ScreenArmed(Screen.Title)) StartRun(); };
            titleShop.clicked += () => { if (ScreenArmed(Screen.Title)) ShowShop(); };
            titleQuit.clicked += () => { if (ScreenArmed(Screen.Title)) RequestQuit(); };
            shopStart.clicked += () => { if (ScreenArmed(Screen.Shop)) StartRun(); };
            shopBack.clicked += () => { if (ScreenArmed(Screen.Shop)) ShowTitle(); };
            confirmYes.clicked += () => { if (DialogArmed(Dialog.Confirm)) ConfirmPurchase(); };
            confirmNo.clicked += () => { if (DialogArmed(Dialog.Confirm)) CloseDialog(); };
            quitKeep.clicked += () => { if (DialogArmed(Dialog.Quit)) CloseDialog(); };
            quitAnyway.clicked += () => { if (DialogArmed(Dialog.Quit)) QuitNow(); };
            root.RegisterCallback<NavigationCancelEvent>(_ => OnBack());

            run.StateChanged += OnRunState;
            run.RunStartRefused += OnRunStartRefused;
            run.ChestClaimed += OnChestClaimed;

            FrontEndActive = !SuppressFrontEnd;
            if (FrontEndActive) ShowTitle();
            else HideScreens();
        }

        void OnDestroy()
        {
            FrontEndActive = false;
            if (run == null) return;
            run.StateChanged -= OnRunState;
            run.RunStartRefused -= OnRunStartRefused;
            run.ChestClaimed -= OnChestClaimed;
        }

        // ---------------- flow ----------------

        void OnRunState(RunState s)
        {
            if (!FrontEndActive) return;
            // Result CONTINUE (or R) restarts into READY: between runs the player is in the shop, never loose in the arena.
            // After the ending (FinaleWon this run) the game returns to the Title with its Completed mark (G4).
            if (s == RunState.Ready && run.Session != null && run.Session.IsTerminal)
            {
                if (run.Session.Finale == Core.Run.FinaleStage.Won) ShowTitle();
                else ShowShop();
            }
            else if (s != RunState.Ready && screen != Screen.None) HideScreens();
        }

        public void ShowTitle()
        {
            Open(Screen.Title);
            RefreshTitle();
            FocusLater(titleStart);
        }

        public void ShowShop()
        {
            Open(Screen.Shop);
            LastFeedback = "";
            shopFeedback.text = "";
            BuildShop();
            FocusLater(FirstAffordableItem() ?? shopStart);
        }

        void Open(Screen s)
        {
            CloseDialog();
            screen = s;
            screenOpenedAt = Time.unscaledTime;
            Show(titleOverlay, s == Screen.Title);
            Show(shopOverlay, s == Screen.Shop);
            input.SetMode(InputRouter.Mode.Menu);
            if (run.player != null) run.player.InputEnabled = false;
        }

        void HideScreens()
        {
            CloseDialog();
            screen = Screen.None;
            Show(titleOverlay, false);
            Show(shopOverlay, false);
            BlurFocus();
        }

        /// <summary>START RUN / START NEXT RUN: a new run at full upgraded Health and carried cash $0 (+ Contracts).</summary>
        public void StartRun()
        {
            if (profileHost != null && !profileHost.IsAvailable)
            {
                profileHost.Load(); // retry opening the save file
                if (!profileHost.IsAvailable)
                {
                    SetTitleMessage("NO: Your save file can't be opened, so a run can't start. Close other programs using it and try again.");
                    if (screen != Screen.Title) ShowTitle();
                    return;
                }
            }
            if (run.State != RunState.Ready) return;
            HideScreens();
            run.BeginTrial();
            if (run.State == RunState.Ready) ShowTitle(); // refused: OnRunStartRefused set the message
        }

        void OnRunStartRefused(string why)
        {
            SetTitleMessage("NO: " + why);
            if (FrontEndActive && screen != Screen.Title) ShowTitle();
        }

        void SetTitleMessage(string msg)
        {
            titleMessage = msg;
            LastFeedback = msg;
            if (titleMessageLabel != null) titleMessageLabel.text = msg;
        }

        void OnBack()
        {
            if (dialog != Dialog.None) { CloseDialog(); return; }
            if (screen == Screen.Shop) shopBack.Focus(); // never leaves on Back (safer; G3_UX_Spec §9)
        }

        // ---------------- title ----------------

        void RefreshTitle()
        {
            var eco = run.EnsureEconomy();
            titleDebt.text = $"Debt {LoopHudView.Money(eco.Debt)}";
            titleWallet.text = $"Wallet {LoopHudView.Money(eco.Wallet)}";
            titleStatus.text = LoadStatusText();
            titleMessageLabel.text = titleMessage;
            string mark = run.path != null && run.path.ending != null ? run.path.ending.titleCompletedMark : "[COMPLETED] You escaped the show.";
            SetLabel(titleComplete, eco.FinaleWon ? mark : "");
            SetLabel(titlePlaytest, PlaytestTag(true));
        }

        /// <summary>The QA / Classmate Playtest profile is always labeled as a testing convenience (G4, GDD §10.7).</summary>
        string PlaytestTag(bool full) =>
            profileHost == null || !profileHost.IsPlaytestProfile ? ""
            : full ? "[TEST PROFILE] QA / Classmate Playtest profile - testing convenience: debt $0 and Final Gauntlet unlocked. Separate save; your real progress is not changed."
            : "[TEST PROFILE] not your real save";

        static void SetLabel(Label l, string text)
        {
            if (l == null) return;
            l.text = text;
            l.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        string LoadStatusText()
        {
            var r = profileHost != null ? profileHost.LoadResult : null;
            if (r == null) return "[!] Progress is kept for this session only (no save file)";
            switch (r.Outcome)
            {
                case ProfileLoadOutcome.Loaded: return "[OK] Profile loaded";
                case ProfileLoadOutcome.NewProfile: return "[OK] New profile started";
                case ProfileLoadOutcome.RecoveredFromBackup: return "[!] Profile restored from backup";
                case ProfileLoadOutcome.FreshAfterCorruption:
                    string kept = string.IsNullOrEmpty(r.QuarantinedPath) ? "" : $" (old file kept as {System.IO.Path.GetFileName(r.QuarantinedPath)})";
                    string why = r.Message != null && r.Message.Contains("unsupported schemaVersion") ? "is from a newer or unknown version" : "is unreadable";
                    return $"[!] Save file {why} - a new profile was started{kept}";
                default: return "[!] Save file can't be opened - it was left untouched and progress can't be saved until it can";
            }
        }

        void RequestQuit()
        {
            if (HasUnsavedProgress()) OpenDialog(Dialog.Quit);
            else QuitNow();
        }

        bool HasUnsavedProgress() =>
            profileHost != null && (!profileHost.IsAvailable || profileHost.Service?.LastSaveError != null)
            || run.Session != null && run.Session.HasPendingCommit;

        void QuitNow()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ---------------- shop ----------------

        static readonly UpgradeType[] StatOrder = { UpgradeType.MovementSpeed, UpgradeType.MaxHealth, UpgradeType.Luck };
        readonly List<Button> itemButtons = new List<Button>();
        readonly Dictionary<Button, ShopItem> itemData = new Dictionary<Button, ShopItem>();

        void BuildShop()
        {
            var eco = run.EnsureEconomy();
            var profile = run.Profile.Snapshot();
            var upgrades = run.UpgradeCatalogInUse;
            var contracts = run.ContractCatalogInUse;
            shopWallet.text = $"WALLET {LoopHudView.Money(eco.Wallet)}";
            shopDebt.text = $"Debt {LoopHudView.Money(eco.Debt)}";
            SetLabel(shopPlaytest, PlaytestTag(false));
            statsRow.Clear();
            contractsRow.Clear();
            itemButtons.Clear();
            itemData.Clear();

            foreach (var t in StatOrder)
            {
                int tier = profile.GetTier(t), max = upgrades.MaxTier(t);
                var next = upgrades.GetTier(t, tier + 1);
                var item = new ShopItem { IsUpgrade = true, Type = t, Tier = tier + 1, Label = $"{StatName(t)} Lv {tier + 1}", Price = next?.Price ?? 0, ButtonName = "shop-item-" + t };
                var b = ItemButton(item, statsRow);
                b.Add(Line(StatName(t), "item-name"));
                b.Add(Line($"Lv {tier} / {max}", "item-line"));
                b.Add(Line("Now: " + (tier == 0 ? "no bonus" : Benefit(t, upgrades.ValueAt(t, tier))), "item-line"));
                if (next != null)
                {
                    b.Add(Line("Next: " + Benefit(t, next.Value), "item-line"));
                    b.Add(Line(eco.Wallet >= next.Price ? LoopHudView.Money(next.Price) : $"Need {LoopHudView.Money(next.Price - eco.Wallet)} more", "item-price"));
                }
                else b.Add(Line("MAXED", "item-price"));
                b.EnableInClassList("shop-item--unavailable", next == null || eco.Wallet < next.Price);
            }

            foreach (var c in contracts.All)
            {
                bool owned = profile.ownedContracts.Contains(c.Id);
                var item = new ShopItem { IsUpgrade = false, ContractId = c.Id, Label = c.DisplayName, Price = c.Price, ButtonName = "shop-item-" + c.Id };
                var b = ItemButton(item, contractsRow);
                b.Add(Line(c.DisplayName.ToUpperInvariant() + (c.Approved ? "" : "  (TEMP)"), "item-name"));
                b.Add(Line(c.Description, "item-line"));
                b.Add(Line(owned ? "OWNED" : eco.Wallet >= c.Price ? LoopHudView.Money(c.Price) : $"Need {LoopHudView.Money(c.Price - eco.Wallet)} more", "item-price"));
                b.EnableInClassList("shop-item--owned", owned);
                b.EnableInClassList("shop-item--unavailable", owned || eco.Wallet < c.Price);
            }
        }

        Button ItemButton(ShopItem item, VisualElement row)
        {
            var b = new Button { name = item.ButtonName };
            b.AddToClassList("shop-item");
            b.clicked += () => { if (ScreenArmed(Screen.Shop) && dialog == Dialog.None) SelectItem(item); };
            row.Add(b);
            itemButtons.Add(b);
            itemData[b] = item;
            return b;
        }

        Button FirstAffordableItem()
        {
            foreach (var b in itemButtons) if (!b.ClassListContains("shop-item--unavailable")) return b;
            return null;
        }

        /// <summary>Activating an item: unavailable ones explain why; an available one opens the confirm dialog.</summary>
        void SelectItem(ShopItem item)
        {
            var eco = run.EnsureEconomy();
            var profile = run.Profile.Snapshot();
            if (item.IsUpgrade && run.UpgradeCatalogInUse.GetTier(item.Type, item.Tier) == null) { Feedback($"NO: {StatName(item.Type)} is already MAXED."); return; }
            if (!item.IsUpgrade && profile.ownedContracts.Contains(item.ContractId)) { Feedback("NO: Already owned."); return; }
            if (eco.Wallet < item.Price) { Feedback($"NO: Need {LoopHudView.Money(item.Price - eco.Wallet)} more in your wallet for {item.Label}."); return; }
            pendingItem = item;
            confirmText.text = $"Buy {item.Label} for {LoopHudView.Money(item.Price)}?";
            confirmWallet.text = $"Wallet {LoopHudView.Money(eco.Wallet)} -> {LoopHudView.Money(eco.Wallet - item.Price)}";
            OpenDialog(Dialog.Confirm);
        }

        /// <summary>CONFIRM: one purchase request under the item's stable id; the dialog's buttons disable at once.</summary>
        void ConfirmPurchase()
        {
            var item = pendingItem;
            if (item == null) return;
            confirmYes.SetEnabled(false);
            confirmNo.SetEnabled(false);
            var r = Purchase(item);
            CloseDialog();
            BuildShop();
            Feedback(PurchaseText(item, r));
            var again = shopOverlay.Q<Button>(item.ButtonName);
            FocusLater(again ?? shopStart);
        }

        /// <summary>The shop's purchase request (also used by tests): idempotent per item tier / Contract.</summary>
        public TransactionResult Purchase(UpgradeType type, int tier) => run.EnsureEconomy().PurchaseUpgradeTier(type, tier);
        public TransactionResult Purchase(string contractId) => run.EnsureEconomy().PurchaseContract(contractId);

        TransactionResult Purchase(ShopItem item) => item.IsUpgrade ? Purchase(item.Type, item.Tier) : Purchase(item.ContractId);

        string PurchaseText(ShopItem item, TransactionResult r)
        {
            string wallet = LoopHudView.Money(r.WalletAfter);
            if (r.IsApplied)
                return item.IsUpgrade
                    ? $"OK: Bought {item.Label} / {run.UpgradeCatalogInUse.MaxTier(item.Type)} for {LoopHudView.Money(-r.WalletDelta)}. Wallet {wallet}. Applies from your next run."
                    : $"OK: {item.Label} is now yours. It applies from your next run. Wallet {wallet}.";
            if (r.IsDuplicate) return "NO: Already bought - no money spent.";
            switch (r.Reason)
            {
                case RejectReason.SaveFailed: return "NO: Couldn't save - purchase cancelled, no money spent. Try again.";
                case RejectReason.InsufficientFunds: return $"NO: Need {LoopHudView.Money(item.Price - r.WalletAfter)} more in your wallet for {item.Label}.";
                case RejectReason.AlreadyOwned: return "NO: Already owned.";
                case RejectReason.MaxTier: return "NO: Already MAXED.";
                case RejectReason.StaleRequest: return "NO: That purchase was already made - no money spent.";
                default: return $"NO: Not available ({r.Reason}).";
            }
        }

        void Feedback(string msg)
        {
            LastFeedback = msg;
            shopFeedback.text = msg;
        }

        static string StatName(UpgradeType t) =>
            t == UpgradeType.MovementSpeed ? "MOVEMENT SPEED" : t == UpgradeType.MaxHealth ? "MAXIMUM HEALTH" : "LUCK";

        static string Benefit(UpgradeType t, double v)
        {
            switch (t)
            {
                case UpgradeType.MovementSpeed: return $"+{Math.Round(v * 100):0}% move speed";
                case UpgradeType.MaxHealth: return $"+{Math.Round(v):0} max HP";
                default: return $"+{Math.Round(v):0} permanent Luck";
            }
        }

        static Label Line(string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            return l;
        }

        // ---------------- dialogs ----------------

        void OpenDialog(Dialog d)
        {
            dialog = d;
            dialogOpenedAt = Time.unscaledTime;
            // Focus is trapped in the dialog: everything behind it is disabled while it is open.
            titleOverlay.SetEnabled(false);
            shopOverlay.SetEnabled(false);
            confirmYes.SetEnabled(true);
            confirmNo.SetEnabled(true);
            Show(confirmOverlay, d == Dialog.Confirm);
            Show(quitOverlay, d == Dialog.Quit);
            FocusLater(d == Dialog.Confirm ? confirmNo : quitKeep); // the safe option is the default
        }

        void CloseDialog()
        {
            if (dialog == Dialog.None && confirmOverlay != null && confirmOverlay.style.display != DisplayStyle.Flex && quitOverlay.style.display != DisplayStyle.Flex) return;
            var was = dialog;
            dialog = Dialog.None;
            pendingItem = null;
            Show(confirmOverlay, false);
            Show(quitOverlay, false);
            titleOverlay.SetEnabled(true);
            shopOverlay.SetEnabled(true);
            if (was == Dialog.Quit && screen == Screen.Title) FocusLater(titleQuit);
        }

        bool ScreenArmed(Screen s) => screen == s && dialog == Dialog.None && Time.unscaledTime - screenOpenedAt >= inputArmSeconds;
        bool DialogArmed(Dialog d) => dialog == d && Time.unscaledTime - dialogOpenedAt >= inputArmSeconds;

        // ---------------- banner, chest ----------------

        void Update()
        {
            if (root == null) return;
            UpdateSaveBanner();
            Show(chestPrompt, chest != null && chest.PlayerInRange && input.CurrentMode == InputRouter.Mode.Gameplay);
            if (chestToast.style.display == DisplayStyle.Flex && Time.unscaledTime >= toastUntil) Show(chestToast, false);
            if (screen == Screen.Title) { titleDebt.text = $"Debt {LoopHudView.Money(run.EnsureEconomy().Debt)}"; titleWallet.text = $"Wallet {LoopHudView.Money(run.EnsureEconomy().Wallet)}"; }
        }

        void UpdateSaveBanner()
        {
            string text = "";
            bool failed = false;
            bool betweenRuns = screen != Screen.None || run.IsShowingResults;
            if (profileHost != null && !profileHost.IsAvailable)
            {
                text = "[!] Save file can't be opened - progress can't be saved. START RUN tries again.";
                failed = true;
            }
            else if (betweenRuns && profileHost != null && profileHost.Service?.LastSaveError != null)
            {
                text = "[!] PROGRESS NOT SAVED - the last save failed. Nothing was charged. Try again; don't quit.";
                failed = true;
            }
            if (betweenRuns || text.Length > 0 && screen != Screen.None)
            {
                saveBanner.text = text;
                saveBanner.EnableInClassList("save-banner--failed", failed);
                Show(saveBanner, text.Length > 0);
            }
            else Show(saveBanner, false);
        }

        void OnChestClaimed(CardDefinition card, TransactionResult r)
        {
            string msg = card != null
                ? $"CHEST: {card.displayName.ToUpperInvariant()} - {card.effectText} (free, this run only)"
                : r != null && r.Reason == RejectReason.NotEligible ? "Chest: nothing you can hold right now" : "";
            if (msg.Length == 0) return;
            chestToast.text = msg;
            Show(chestToast, true);
            toastUntil = Time.unscaledTime + (card != null ? chestToastSeconds : 3f);
        }

        // ---------------- helpers ----------------

        void FocusLater(VisualElement e)
        {
            if (e == null) return;
            e.schedule.Execute(() => { if (e.enabledInHierarchy) e.Focus(); });
        }

        void BlurFocus()
        {
            var f = root?.panel?.focusController?.focusedElement as VisualElement;
            if (f != null && root.Contains(f)) f.Blur();
        }

        static void Show(VisualElement e, bool on)
        {
            if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
