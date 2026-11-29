using System;
using System.IO;
using System.Text;
using DeathDebt.Core.Profile;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Owns the saved player profile for the scene (GDD Rev 2 §10.6): resolves the save file under
    /// <see cref="Application.persistentDataPath"/> (identity DeathDebtCapstone/DeathDebt), loads it once on Awake, and
    /// hands the <see cref="ProfileService"/> to the run's <see cref="Core.Economy.EconomyService"/>.
    /// <para>Save slots: the default slot is "profile". A disposable QA profile is selected with the command-line argument
    /// <c>-ddProfile &lt;name&gt;</c> (standalone) or the Editor menu Death Debt ▸ Profile (EditorPrefs
    /// <see cref="EditorSlotPrefKey"/>). Slot names are limited to letters, digits, '-' and '_'.</para>
    /// <para>Commit/recovery contract: see <see cref="ProfileService"/> and Docs/Engineering/G3_Persistence_Contract.md.</para>
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public class ProfileHost : MonoBehaviour
    {
        public const string DefaultSlot = "profile";
        public const string EditorSlotPrefKey = "DeathDebt.ProfileSlot";
        public const string CommandLineArg = "-ddProfile";
        /// <summary>
        /// G4 QA / Classmate Playtest profile (GDD §5.7, §10.7): a separate save slot that is created with debt $0,
        /// FinalUnlocked = true, wallet $0 and nothing bought, so a tester reaches the finale after one normal path. It is a
        /// labeled testing convenience: it is only used when asked for (<see cref="PlaytestArg"/>, <c>-ddProfile playtest</c>
        /// or the Editor menu) and never seeds or touches any other slot.
        /// </summary>
        public const string PlaytestSlot = "playtest";
        public const string PlaytestArg = "-ddPlaytest";
        /// <summary>With the playtest slot: re-seed it to the predictable starting state at launch.</summary>
        public const string PlaytestResetArg = "-ddPlaytestReset";
        /// <summary>Set to "1" by QA tooling: a launch without <c>-ddProfile</c>/<c>-ddPlaytest</c> then uses <see cref="QaNoArgSlot"/> instead of the real slot.</summary>
        public const string QaEnvVar = "DEATHDEBT_QA";
        public const string QaNoArgSlot = "qa_noarg_isolated";

        /// <summary>
        /// Tests only: when set, every ProfileHost uses this store instead of a file (PlayMode suites use an in-memory
        /// profile so they never touch a player's save).
        /// </summary>
        public static Func<IProfileStore> StoreFactoryOverride;

        [Tooltip("Save attempts per profile commit before it is reported as failed (bounded retry).")]
        [Min(1)] public int saveAttempts = 3;
        [Tooltip("Debt of a NEW profile (APPROVED D14: $1,000,000). Existing profiles keep their saved debt.")]
        [Min(0)] public long newProfileStartingDebt = ProfileData.StartingDebt;

        [Tooltip("TNC-NPC-001 (experiment scenes only): save slot this scene always uses, overriding -ddProfile and the Editor profile menu. " +
                 "Empty (default) = the normal slot resolution. Letters, digits, '-' and '_'.")]
        public string sceneSlotOverride = "";

        public ProfileService Service { get; private set; }
        public ProfileLoadResult LoadResult => Service?.LastLoad;
        /// <summary>The save file, or empty when an override store is in use.</summary>
        public string ProfilePath { get; private set; } = "";
        public string Slot { get; private set; } = DefaultSlot;
        /// <summary>True once the profile is on disk (or in the override store) after the last load.</summary>
        public bool InitialSaveOk { get; private set; }
        public bool IsAvailable => Service != null && Service.IsAvailable;
        /// <summary>The labeled QA / Classmate Playtest profile is in use (Title shows the label).</summary>
        public bool IsPlaytestProfile => Slot == PlaytestSlot;
        static bool playtestResetDone;

        /// <summary>Raised after every (re)load.</summary>
        public event Action Loaded;

        void Awake() => Load();

        /// <summary>(Re)loads the profile — also the "Retry" after an unavailable file.</summary>
        public void Load()
        {
            IProfileStore store;
            if (StoreFactoryOverride != null)
            {
                store = StoreFactoryOverride();
                ProfilePath = "";
                Slot = "(test override)";
            }
            else
            {
                // TNC-NPC-001 (opt-in): an experiment scene names its own isolated slot, so it can never write the player's
                // real profile (or a QA slot chosen in the Editor menu). Empty (every production scene) = the usual resolution.
                Slot = !string.IsNullOrWhiteSpace(sceneSlotOverride) ? SanitizeSlot(sceneSlotOverride) : ResolveSlot();
                ProfilePath = PathForSlot(Slot);
                store = new FileProfileStore(ProfilePath);
            }
            Service = new ProfileService(store) { SaveAttempts = saveAttempts };
            var r = Service.Load();
            InitialSaveOk = false;
            if (r.Outcome == ProfileLoadOutcome.Loaded) InitialSaveOk = true;
            else if (r.Outcome != ProfileLoadOutcome.Unavailable)
            {
                bool fresh = r.Outcome == ProfileLoadOutcome.NewProfile || r.Outcome == ProfileLoadOutcome.FreshAfterCorruption;
                long startDebt = IsPlaytestProfile ? 0 : newProfileStartingDebt;
                try
                {
                    if (fresh && Service.Debt != startDebt)
                    {
                        long debt = startDebt;
                        Service.Commit(null, d => { d.debt = debt; d.finalUnlocked = debt == 0; });
                    }
                    else Service.Save();
                    InitialSaveOk = true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Debug.LogError($"[ProfileHost] Could not create the profile at '{ProfilePath}': {e.Message}");
                }
            }
            if (IsPlaytestProfile && !playtestResetDone && HasArg(PlaytestResetArg) && Service.IsAvailable)
            {
                playtestResetDone = true; // once per launch, so a later reload never wipes the session's progress
                ResetPlaytestProfile();
            }
            if (r.Outcome == ProfileLoadOutcome.Loaded || r.Outcome == ProfileLoadOutcome.NewProfile)
                Debug.Log($"[ProfileHost] Profile '{Slot}' {r.Outcome}: {ProfilePath}{(IsPlaytestProfile ? " [QA / CLASSMATE PLAYTEST PROFILE]" : "")}");
            else
                Debug.LogWarning($"[ProfileHost] Profile '{Slot}' {r.Outcome}: {r.Message} ({ProfilePath})");
            Loaded?.Invoke();
        }

        public static string PathForSlot(string slot) =>
            Path.Combine(Application.persistentDataPath, "profiles", SanitizeSlot(slot) + ".json");

        public static string SanitizeSlot(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return DefaultSlot;
            var sb = new StringBuilder();
            foreach (char c in slot)
                // Lower case: Windows file names ignore case, so "PROFILE" / "Playtest" must resolve to the same slot
                // (and the same playtest seeding/label) as the file they open (G5 QA D01).
                if (char.IsLetterOrDigit(c) && c < 128 || c == '-' || c == '_') sb.Append(char.ToLowerInvariant(c));
            return sb.Length == 0 ? DefaultSlot : sb.ToString();
        }

        /// <summary>
        /// Playtest slot only: back to the predictable starting state (debt $0, FinalUnlocked, wallet $0, no upgrades,
        /// Contracts or finale win, empty transaction log). False (nothing changed) in any other slot or when it can't save.
        /// </summary>
        public bool ResetPlaytestProfile()
        {
            if (!IsPlaytestProfile || Service == null) return false;
            try
            {
                Service.Commit(null, d =>
                {
                    var fresh = new ProfileData { debt = 0, finalUnlocked = true };
                    d.debt = fresh.debt; d.wallet = fresh.wallet; d.finalUnlocked = fresh.finalUnlocked; d.finaleWon = fresh.finaleWon;
                    d.movementSpeedTier = 0; d.maxHealthTier = 0; d.luckTier = 0;
                    d.ownedContracts.Clear(); d.appliedTransactionIds.Clear(); d.narrativeSeen.Clear();
                });
                Service.Load(); // rebuild the in-memory transaction index from the reset file (G4-QA E08)
                Debug.Log($"[ProfileHost] Playtest profile reset to debt $0 / final unlocked: {ProfilePath}");
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogError($"[ProfileHost] Could not reset the playtest profile: {e.Message}");
                return false;
            }
        }

        static bool HasArg(string flag) =>
            Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        static string ResolveSlot()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], CommandLineArg, StringComparison.OrdinalIgnoreCase)) return SanitizeSlot(args[i + 1]);
            if (HasArg(PlaytestArg)) return PlaytestSlot;
            // ART-03 closure: an automated/QA launch (environment DEATHDEBT_QA=1) that names no slot must never fall through to
            // the player's real "profile" slot. A normal player launch (variable absent) is unchanged.
            if (Environment.GetEnvironmentVariable(QaEnvVar) == "1") return QaNoArgSlot;
#if UNITY_EDITOR
            return SanitizeSlot(UnityEditor.EditorPrefs.GetString(EditorSlotPrefKey, DefaultSlot));
#else
            return DefaultSlot;
#endif
        }
    }
}
