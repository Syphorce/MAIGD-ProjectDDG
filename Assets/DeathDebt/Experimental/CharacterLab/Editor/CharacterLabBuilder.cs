using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeathDebt.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// Generates the Stage 2 Character Lab (never in Build Settings, never touches production scenes or the movement profile):
    /// humanoid import settings, the preview Animator controller, one palette texture and prefab per revision (R01–R10), a lab
    /// copy of the tuning with a 2.0 m capsule, and a scene with a display lineup plus the production player motor/camera
    /// wearing the selected revision. Re-running rebuilds everything it generates. Looks, scale and lighting are TEMP.
    /// </summary>
    public static class CharacterLabBuilder
    {
        public const string Dir = "Assets/DeathDebt/Experimental/CharacterLab";
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        const string CandidateDir = Dir + "/Candidates";
        const string MaterialDir = Dir + "/Materials";
        const string ControllerPath = Dir + "/Animation/CharacterLab_Preview.controller";
        const string UalPath = Dir + "/ThirdParty/Quaternius/UniversalAnimationLibrary/UAL1_Standard.fbx";
        const string HumanDir = Dir + "/ThirdParty/Quaternius/AnimatedHuman";
        const string SourcePalette = HumanDir + "/Textures/ClothedLightSkin.png";
        const string TextureDir = Dir + "/Textures";
        const string LabTuningPath = Dir + "/Settings/CharacterLab_Tuning.asset";
        const string ComfortPath = "Assets/DeathDebt/Settings/ComfortDefaults.asset";
        const string InputPath = "Assets/DeathDebt/Input/DeathDebtControls.inputactions";

        /// <summary>Character height (m), uniform scale. HCD 2026-10-28: 2.0 m with proportions kept; eye height stays 1.65 m.</summary>
        public const float TargetHeight = 2.0f;
        /// <summary>Lab-only capsule height matching the 2.0 m character (production capsule stays 1.8 m until Gate D).</summary>
        public const float LabCapsuleHeight = 2.0f;
        public const float LineupSpacing = 1.6f;
        /// <summary>HCD selection at Stage 2 Gate A (2026-10-28): R02 Debtor Orange, worn by the lab player on Play.</summary>
        public const string SelectedId = "R02";

        // Source palette colours of ClothedLightSkin.png (32×32 flat cells; the UVs sample one cell per region).
        static readonly Color32 SrcSkin = new Color32(0xFF, 0xD1, 0x9F, 255), SrcShirt = new Color32(0x73, 0xA7, 0xC4, 255),
            SrcTrousers = new Color32(0x15, 0x60, 0xBD, 255), SrcHair = new Color32(0x7C, 0x58, 0x23, 255);

        /// <summary>Preview Animator states → UAL clip names (Stage 3 replaces this with the real state machine).</summary>
        static readonly (string state, string clip)[] PreviewClips =
        {
            ("Idle", "Idle_Loop"), ("Walk", "Walk_Loop"), ("Jog", "Jog_Fwd_Loop"),
            ("JumpStart", "Jump_Start"), ("JumpLoop", "Jump_Loop"), ("JumpLand", "Jump_Land"),
        };

        public class Candidate
        {
            public string id, label, model, texture, source, notes;
            public Color tint = Color.white;
            /// <summary>When set, a recoloured copy of <see cref="SourcePalette"/> is generated: skin, shirt, trousers, hair.</summary>
            public Color32[] palette;
        }

        /// <summary>
        /// Art-pass revisions R01–R10 (HCD selected the C09/C10 base, 2026-10-28). All share the Quaternius Animated Human mesh;
        /// each is an original recolour of its flat palette. Hair painted in the skin colour reads as buzzed or shaved. Colours are TEMP.
        /// </summary>
        public static readonly Candidate[] Candidates =
        {
            Rev("R01", "Intake Grey", "one-piece grey coverall, light skin, dark brown hair", "E8C3A0", "86867C", "86867C", "3B2A1E"),
            Rev("R02", "Debtor Orange", "one-piece orange jumpsuit, brown skin, black hair", "8D5A3B", "C8571E", "C8571E", "1E1A18"),
            Rev("R03", "Ward Scrubs", "teal hospital scrubs, pale skin, hair in skin tone (reads buzzed)", "F0CFB0", "5E8C86", "5E8C86", "F0CFB0"),
            Rev("R04", "Paper Gown", "off-white paper gown, very pale skin, hair in skin tone (reads buzzed)", "E9D3C0", "D9D6CC", "D9D6CC", "E9D3C0"),
            Rev("R05", "Night Shift", "navy work shirt, charcoal trousers, dark skin, black hair", "6B4630", "2C3A4F", "2B2B2E", "151515"),
            Rev("R06", "Ledger Clerk", "off-white shirt, charcoal slacks, tan skin, dark hair", "C99A72", "E8E4D8", "3A3A3D", "2A2420"),
            Rev("R07", "Hi-Vis Contestant", "acid-yellow vest top, grey trousers, brown skin, black hair", "A8754E", "C6D62B", "4A4A48", "18120E"),
            Rev("R08", "Stained Labour", "khaki-brown shirt, dark earth trousers, light tan skin, brown hair", "D8A97F", "8C7A5B", "4E4335", "5A3A22"),
            Rev("R09", "Red Number", "maroon game-show top, charcoal trousers, fair skin, blond hair", "F2C9A6", "8E1E24", "2E2E30", "B8862F"),
            Rev("R10", "Blackout", "all-black outfit, deep brown skin, hair in skin tone", "4A2E21", "1C1C1E", "1C1C1E", "4A2E21"),
        };

        static Candidate Rev(string id, string label, string notes, string skin, string shirt, string trousers, string hair) => new Candidate
        {
            id = id, label = label, model = $"{HumanDir}/AnimatedHuman.fbx", texture = $"{TextureDir}/{id}.png", notes = notes,
            palette = new[] { Hex(skin), Hex(shirt), Hex(trousers), Hex(hair) },
            source = "Animated Human / Quaternius (CC0) — shared mesh; original palette recolour",
        };

        static Color32 Hex(string rgb)
        {
            ColorUtility.TryParseHtmlString("#" + rgb, out var c);
            return c;
        }

        // ---------- Menu ----------

        [MenuItem("Death Debt/Character Lab/Build Character Lab Scene")]
        public static void Build()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath);
            var comfortDefaults = AssetDatabase.LoadAssetAtPath<ComfortDefaults>(ComfortPath);
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputPath);
            if (tuning == null || comfortDefaults == null || actions == null)
            {
                Debug.LogError("[CharacterLabBuilder] Missing tuning, comfort defaults or input actions.");
                return;
            }
            ConfigureImports();
            foreach (var c in Candidates.Where(c => c.palette != null)) BuildPaletteTexture(c);
            var labTuning = EnsureLabTuning(tuning);
            var controller = BuildController();
            var prefabs = Candidates.Select(c => BuildCandidatePrefab(c, controller)).ToArray();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildEnvironment();
            var lineup = new GameObject("Lineup").transform;
            for (int i = 0; i < prefabs.Length; i++)
            {
                var display = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i]);
                display.transform.SetParent(lineup, false);
                display.transform.SetPositionAndRotation(LineupPosition(i), Quaternion.Euler(0f, 180f, 0f));
            }

            var spawn = new GameObject("PlayerSpawn").transform;
            spawn.SetPositionAndRotation(new Vector3(0f, 0f, -4f), Quaternion.identity);
            var (motor, _) = MovementLabBuilder.BuildRig(labTuning, comfortDefaults, actions, spawn);
            motor.feel = PlayerRigBuilder.EnsurePlayerMovement(); // approved production profile, read-only here

            var slot = new GameObject("PlayerBody").transform;
            slot.SetParent(motor.transform, false);
            var lab = new GameObject("CharacterLab").AddComponent<CharacterLabController>();
            lab.bodySlot = slot;
            lab.candidates = prefabs;
            lab.candidateIds = Candidates.Select(c => $"{c.id} {c.label}").ToArray();
            lab.startIndex = System.Array.FindIndex(Candidates, c => c.id == SelectedId);
            // TNC-HAZLAB-01: a rebuild recreates the Hazard Lab (its saved profile lives in HazardLab/Settings and is never overwritten).
            Debug.Log("[CharacterLabBuilder] " + HazardLabBuilder.AddOrUpdate(scene));

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[CharacterLabBuilder] Saved {ScenePath} with {prefabs.Length} candidates.");
        }

        public static Vector3 LineupPosition(int i) =>
            new Vector3((i - (Candidates.Length - 1) * 0.5f) * LineupSpacing, 0f, 3f);

        // ---------- Imports ----------

        /// <summary>Humanoid avatars for every third-party model; UAL clips loop where named _Loop and never move the root.</summary>
        public static void ConfigureImports()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { Dir + "/ThirdParty" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                bool dirty = false;
                if (imp.animationType != ModelImporterAnimationType.Human || imp.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
                {
                    imp.animationType = ModelImporterAnimationType.Human;
                    imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    dirty = true;
                }
                if (path == UalPath)
                {
                    if (dirty) imp.SaveAndReimport();
                    var clips = imp.defaultClipAnimations;
                    foreach (var c in clips)
                    {
                        c.loopTime = c.name.Contains("_Loop");
                        c.lockRootRotation = c.lockRootHeightY = c.lockRootPositionXZ = true; // no root motion
                        // Based on body orientation / centre of mass: the UAL file's own root faces away from Unity +Z.
                        c.keepOriginalOrientation = c.keepOriginalPositionXZ = c.keepOriginalPositionY = false;
                        c.heightFromFeet = true; // feet stay on the floor
                    }
                    imp.clipAnimations = clips;
                    dirty = true;
                }
                if (dirty) imp.SaveAndReimport();
            }
        }

        static AnimatorController BuildController()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            AssetDatabase.DeleteAsset(ControllerPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var sm = ctrl.layers[0].stateMachine;
            var clips = AssetDatabase.LoadAllAssetsAtPath(UalPath).OfType<AnimationClip>().ToArray();
            foreach (var (state, clipName) in PreviewClips)
            {
                var clip = UalClip(clips, clipName);
                if (clip == null) { Debug.LogError($"[CharacterLabBuilder] UAL clip {clipName} not found."); continue; }
                var s = sm.AddState(state);
                s.motion = clip;
                s.writeDefaultValues = true;
            }
            sm.defaultState = sm.states.First(s => s.state.name == "Idle").state;
            return ctrl;
        }

        public static AnimationClip IdleClip() =>
            UalClip(AssetDatabase.LoadAllAssetsAtPath(UalPath).OfType<AnimationClip>().ToArray(), "Idle_Loop");

        // Exact match on the take name after "Armature|" (a suffix match would pick Crouch_Idle_Loop for Idle_Loop);
        // __preview__ copies are Unity's raw takes without the loop/root settings above.
        static AnimationClip UalClip(AnimationClip[] clips, string clipName) =>
            clips.FirstOrDefault(c => !c.name.StartsWith("__preview__") && (c.name == clipName || c.name.EndsWith("|" + clipName)));

        // ---------- Candidates ----------

        static GameObject BuildCandidatePrefab(Candidate c, AnimatorController controller)
        {
            Directory.CreateDirectory(CandidateDir);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(c.model);
            var root = new GameObject($"{c.id}_{c.label.Replace(' ', '_')}");
            var presenter = root.AddComponent<PlayerBodyPresenter>();
            presenter.firstPerson = false;
            presenter.headBelowEye = 0f; // fixed 2.0 m height (HCD); no first-person rescale

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            inst.transform.SetParent(root.transform, false);
            float h = MeasureHeight(inst);
            if (h > 0.01f) inst.transform.localScale = Vector3.one * (TargetHeight / h);

            var animator = inst.GetComponent<Animator>() ?? inst.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            presenter.animator = animator;

            var mat = CandidateMaterial(c);
            foreach (var r in inst.GetComponentsInChildren<SkinnedMeshRenderer>())
                r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();

            string path = $"{CandidateDir}/{root.name}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>Writes Textures/&lt;id&gt;.png: the source palette with skin/shirt/trousers/hair cells swapped (point-filtered, uncompressed).</summary>
        static void BuildPaletteTexture(Candidate c)
        {
            var src = new Texture2D(2, 2);
            src.LoadImage(File.ReadAllBytes(SourcePalette));
            var from = new[] { SrcSkin, SrcShirt, SrcTrousers, SrcHair };
            var px = src.GetPixels32();
            for (int i = 0; i < px.Length; i++)
                for (int k = 0; k < from.Length; k++)
                    if (px[i].r == from[k].r && px[i].g == from[k].g && px[i].b == from[k].b) { px[i] = c.palette[k]; break; }
            src.SetPixels32(px);
            Directory.CreateDirectory(TextureDir);
            File.WriteAllBytes(c.texture, src.EncodeToPNG());
            Object.DestroyImmediate(src);
            AssetDatabase.ImportAsset(c.texture, ImportAssetOptions.ForceSynchronousImport);
            var imp = (TextureImporter)AssetImporter.GetAtPath(c.texture);
            imp.filterMode = FilterMode.Point;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
        }

        /// <summary>Lab copy of the production tuning with the 2.0 m capsule; recreated on every build. Production tuning is untouched.</summary>
        static ExperimentTuning EnsureLabTuning(ExperimentTuning production)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LabTuningPath));
            AssetDatabase.DeleteAsset(LabTuningPath);
            var t = Object.Instantiate(production);
            t.playerHeight = LabCapsuleHeight;
            AssetDatabase.CreateAsset(t, LabTuningPath);
            return t;
        }

        public static float MeasureHeight(GameObject go)
        {
            var rs = go.GetComponentsInChildren<SkinnedMeshRenderer>();
            if (rs.Length == 0) return 0f;
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b.size.y;
        }

        static Material CandidateMaterial(Candidate c)
        {
            Directory.CreateDirectory(MaterialDir);
            string path = $"{MaterialDir}/{c.id}.mat";
            AssetDatabase.DeleteAsset(path);
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = c.id };
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(c.texture);
            if (tex != null) m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", c.tint);
            m.SetFloat("_Smoothness", 0.15f);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        // ---------- Environment ----------

        static void BuildEnvironment()
        {
            var key = new GameObject("KeyLight").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.0f;
            key.shadows = LightShadows.Soft;
            key.transform.rotation = Quaternion.Euler(45f, 160f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.36f, 0.37f, 0.40f);

            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Floor";
            floor.isStatic = true;
            floor.transform.position = new Vector3(0f, -0.1f, 1.5f);
            floor.transform.localScale = new Vector3(24f, 0.2f, 22f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = EnvMat("LabFloor", new Color(0.33f, 0.33f, 0.34f));

            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "BackWall";
            wall.isStatic = true;
            wall.transform.position = new Vector3(0f, 2f, 12f); // behind the 4.2 m rear capture camera (lineup z = 3)
            wall.transform.localScale = new Vector3(24f, 4f, 0.2f);
            wall.GetComponent<MeshRenderer>().sharedMaterial = EnvMat("LabWall", new Color(0.22f, 0.24f, 0.26f));
        }

        static Material EnvMat(string name, Color color)
        {
            Directory.CreateDirectory(MaterialDir);
            string path = $"{MaterialDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            m.SetColor("_BaseColor", color);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
