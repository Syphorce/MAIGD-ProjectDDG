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
        /// Tests only: when set, every ProfileHost uses this store instead of a file (PlayMode suites use an in-memory
        /// profile so they never touch a player's save).
        /// </summary>
        public static Func<IProfileStore> StoreFactoryOverride;

        [Tooltip("Save attempts per profile commit before it is reported as failed (bounded retry).")]
        [Min(1)] public int saveAttempts = 3;
        [Tooltip("Debt of a NEW profile (APPROVED D14: $1,000,000). Existing profiles keep their saved debt.")]
        [Min(0)] public long newProfileStartingDebt = ProfileData.StartingDebt;

        public ProfileService Service { get; private set; }
        public ProfileLoadResult LoadResult => Service?.LastLoad;
        /// <summary>The save file, or empty when an override store is in use.</summary>
        public string ProfilePath { get; private set; } = "";
        public string Slot { get; private set; } = DefaultSlot;
        /// <summary>True once the profile is on disk (or in the override store) after the last load.</summary>
        public bool InitialSaveOk { get; private set; }
        public bool IsAvailable => Service != null && Service.IsAvailable;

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
                Slot = ResolveSlot();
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
                try
                {
                    if (fresh && Service.Debt != newProfileStartingDebt)
                    {
                        long debt = newProfileStartingDebt;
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
            if (r.Outcome == ProfileLoadOutcome.Loaded || r.Outcome == ProfileLoadOutcome.NewProfile)
                Debug.Log($"[ProfileHost] Profile '{Slot}' {r.Outcome}: {ProfilePath}");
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
                if (char.IsLetterOrDigit(c) && c < 128 || c == '-' || c == '_') sb.Append(c);
            return sb.Length == 0 ? DefaultSlot : sb.ToString();
        }

        static string ResolveSlot()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], CommandLineArg, StringComparison.OrdinalIgnoreCase)) return SanitizeSlot(args[i + 1]);
#if UNITY_EDITOR
            return SanitizeSlot(UnityEditor.EditorPrefs.GetString(EditorSlotPrefKey, DefaultSlot));
#else
            return DefaultSlot;
#endif
        }
    }
}
