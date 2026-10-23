using System.Collections.Generic;
using System.IO;
using DeathDebt.Core.Progression;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt.Editor
{
    /// <summary>
    /// G3 persistent meta loop content: the Outer Game Loop Shop catalog (<see cref="ProgressionSettings"/>), the reward
    /// chest material, and wiring of the saved profile, shop catalog, chest and Title/Shop screens into the arena scene.
    /// Assets are created only when missing (existing ones are never overwritten, so tuning survives). Every price and
    /// effect is TEMP (not HCD-approved).
    /// </summary>
    public static class G3ContentBuilder
    {
        public const string ProgressionPath = "Assets/DeathDebt/Settings/Progression.asset";
        const string MetaUxmlPath = "Assets/DeathDebt/UI/MetaScreens.uxml";
        const string PanelSettingsPath = "Assets/DeathDebt/UI/HudPanelSettings.asset";
        const string ChestMaterialPath = "Assets/DeathDebt/Materials/RewardChest.mat";
        public const string MetaUiName = "MetaUI";
        public const string ChestName = "RewardChest";

        [MenuItem("Death Debt/G3/Create Missing Meta Loop Content")]
        static void Menu()
        {
            var p = EnsureProgression();
            Selection.activeObject = p;
            EditorGUIUtility.PingObject(p);
        }

        [MenuItem("Death Debt/G3/Wire Meta Loop Into Active Scene")]
        static void WireMenu()
        {
            var systems = GameObject.Find(PlayerRigBuilder.SystemsName);
            if (systems == null) { Debug.LogError("[G3ContentBuilder] No ExperimentSystems in the active scene (Create Player Rig first)."); return; }
            G2ContentBuilder.Wire(systems);
            Wire(systems);
            EditorSceneManager.MarkSceneDirty(systems.scene);
        }

        /// <summary>
        /// TEMP G3 shop catalog: the G1 placeholder upgrade tiers and the two TEMP Contract definitions named by the HCD's
        /// G3 authorization (Contract Reprieve: +1 Guard at Run Start; Opening Credit: +$500 carried cash at Run Start).
        /// </summary>
        public static ProgressionSettings EnsureProgression()
        {
            var existing = AssetDatabase.LoadAssetAtPath<ProgressionSettings>(ProgressionPath);
            if (existing != null) return existing;
            var p = ScriptableObject.CreateInstance<ProgressionSettings>();
            var temp = UpgradeCatalog.CreateTemp(); // single source of the G1 TEMP numbers
            foreach (UpgradeType t in System.Enum.GetValues(typeof(UpgradeType)))
            {
                var list = p.TiersFor(t);
                for (int tier = 1; tier <= temp.MaxTier(t); tier++)
                {
                    var src = temp.GetTier(t, tier);
                    list.Add(new UpgradeTierSetting { price = src.Price, value = (float)src.Value });
                }
            }
            p.contracts = new List<ContractSetting>
            {
                new ContractSetting
                {
                    id = "contract_reprieve", displayName = "Contract Reprieve", price = 6000,
                    effect = ContractEffectType.ProtectionCharge, magnitude = 1, approved = false,
                    description = "Every run starts with +1 Guard charge. It absorbs the damage of your next damaging hit.",
                },
                new ContractSetting
                {
                    id = "contract_opening_credit", displayName = "Opening Credit", price = 3000,
                    effect = ContractEffectType.StarterCash, magnitude = 500, approved = false,
                    description = "Every run starts with $500 carried cash. Bought effect only: your wallet is not carried in automatically.",
                },
            };
            AssetDatabase.CreateAsset(p, ProgressionPath);
            AssetDatabase.SaveAssets();
            return p;
        }

        /// <summary>Adds the profile host, shop catalog, reward chest and meta screens to an existing rig (idempotent).</summary>
        public static void Wire(GameObject systems)
        {
            var progression = EnsureProgression();
            var run = systems.GetComponentInChildren<RunStateMachine>(true);
            var motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            if (run == null || motor == null || run.input == null)
            {
                Debug.LogError("[G3ContentBuilder] Rig is missing RunStateMachine, its InputRouter or the player.");
                return;
            }

            var host = systems.GetComponent<ProfileHost>();
            if (host == null) host = Undo.AddComponent<ProfileHost>(systems);

            Undo.RecordObject(run, "Wire G3");
            run.profileHost = host;
            run.progression = progression;
            EditorUtility.SetDirty(run);

            var chestGo = FindChild(systems, ChestName) ?? CreateChild(systems, ChestName);
            var chest = chestGo.GetComponent<RewardChest>();
            if (chest == null) chest = Undo.AddComponent<RewardChest>(chestGo);
            Undo.RecordObject(chest, "Wire G3");
            chest.run = run;
            chest.input = run.input;
            chest.player = motor.transform;
            chest.chestMaterial = EnsureChestMaterial();
            EditorUtility.SetDirty(chest);

            var uiGo = FindChild(systems, MetaUiName) ?? CreateChild(systems, MetaUiName);
            var doc = uiGo.GetComponent<UIDocument>();
            if (doc == null) doc = Undo.AddComponent<UIDocument>(uiGo);
            Undo.RecordObject(doc, "Wire G3");
            doc.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(MetaUxmlPath);
            doc.sortingOrder = 10; // above the HUD document on the same panel
            var view = uiGo.GetComponent<MetaFlowView>();
            if (view == null) view = Undo.AddComponent<MetaFlowView>(uiGo);
            Undo.RecordObject(view, "Wire G3");
            view.run = run;
            view.profileHost = host;
            view.input = run.input;
            view.chest = chest;
            EditorUtility.SetDirty(doc);
            EditorUtility.SetDirty(view);
        }

        static GameObject FindChild(GameObject parent, string name)
        {
            var t = parent.transform.Find(name);
            return t != null ? t.gameObject : null;
        }

        static GameObject CreateChild(GameObject parent, string name)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Wire G3");
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        static Material EnsureChestMaterial()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(ChestMaterialPath);
            if (existing != null) return existing;
            var color = new Color(0.62f, 0.45f, 0.2f);
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "RewardChest" };
            m.SetColor("_BaseColor", color);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * 0.5f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            AssetDatabase.CreateAsset(m, ChestMaterialPath);
            return m;
        }

        // ---------------- profile slots (DEV/QA, GDD §10.7) ----------------

        [MenuItem("Death Debt/Profile/Play With Default Profile")]
        static void UseDefault() => SetSlot(ProfileHost.DefaultSlot);

        [MenuItem("Death Debt/Profile/Play With Disposable QA Profile")]
        static void UseQa() => SetSlot("qa");

        [MenuItem("Death Debt/Profile/Delete Disposable QA Profile")]
        static void DeleteQa()
        {
            string path = ProfileHost.PathForSlot("qa");
            int n = 0;
            foreach (var f in new[] { path, path + ".bak", path + ".tmp", path + ".corrupt", path + ".bak.corrupt" })
                if (File.Exists(f)) { File.Delete(f); n++; }
            Debug.Log($"[Profile] Deleted {n} QA profile file(s) at {path}");
        }

        [MenuItem("Death Debt/Profile/Reveal Profile Folder")]
        static void Reveal()
        {
            string dir = Path.GetDirectoryName(ProfileHost.PathForSlot(ProfileHost.DefaultSlot));
            Directory.CreateDirectory(dir);
            EditorUtility.RevealInFinder(dir);
        }

        static void SetSlot(string slot)
        {
            EditorPrefs.SetString(ProfileHost.EditorSlotPrefKey, slot);
            Debug.Log($"[Profile] Play Mode now uses profile slot '{slot}': {ProfileHost.PathForSlot(slot)}");
        }
    }
}
