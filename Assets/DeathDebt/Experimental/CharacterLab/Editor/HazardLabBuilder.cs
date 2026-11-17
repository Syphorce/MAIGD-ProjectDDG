using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// TNC-HAZLAB-01: adds the Hazard Lab to the saved Character Lab scene, or re-wires it. Additive and idempotent: it never
    /// calls NewScene, never duplicates an object it finds by name/component, and never overwrites the saved profile asset
    /// (it is only created when missing). The lineup, lights, floor and candidate prefabs are untouched. Changes to the scene:
    /// the HazardLab root (registry, Health, character rig, controllers, observer camera, launch marker, test bay, stations),
    /// CharacterLabController.wearOnPlayer = false, and the lab motor's feel = the TNC staging V1 profile (same as the slice player).
    /// </summary>
    public static class HazardLabBuilder
    {
        public const string Dir = CharacterLabBuilder.Dir + "/HazardLab";
        public const string ProfilePath = Dir + "/Settings/HazardLab_Profile.asset";
        const string MarkerMaterialPath = Dir + "/Materials/HazardLab_Marker.mat";
        const string CubePath = "Assets/DeathDebt/Settings/Hazards/CubeHazard.asset";
        const string FeelPath = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V1_SyntyStaging.asset";
        const string LibraryPath = "Assets/DeathDebt/Experimental/CharacterVariations/CharacterVariationLibrary.asset";
        const string VfxPath = "Assets/DeathDebt/Synty - Prototype/PolygonPrototype/Prefabs/FX/FX_Explosion_Small_01.prefab";
        const string BayMaterialPath = CharacterLabBuilder.Dir + "/Materials/LabWall.mat";

        public static readonly string[] StationNames = { "Open floor", "Wall", "Ledge", "Low ceiling" };

        [MenuItem("Death Debt/Character Lab/Add or Update Hazard Lab In Active Scene")]
        public static void Menu()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != CharacterLabBuilder.ScenePath)
            {
                Debug.LogError($"[HazardLabBuilder] Open {CharacterLabBuilder.ScenePath} first (active: {scene.path}).");
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[HazardLabBuilder] Exit Play Mode first.");
                return;
            }
            var report = AddOrUpdate(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[HazardLabBuilder] " + report);
        }

        /// <summary>Adds or re-wires the lab in <paramref name="scene"/> (the caller saves the scene). Returns a one-line report.</summary>
        public static string AddOrUpdate(Scene scene)
        {
            var log = new StringBuilder();
            int created = 0;
            T Find<T>() where T : Component => scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).FirstOrDefault();

            var motor = Find<FirstPersonPlayerMotor>();
            var restart = Find<RestartController>();
            var input = Find<InputRouter>();
            var labCtrl = Find<CharacterLabController>();
            if (motor == null || restart == null || input == null)
                return "FAILED: the scene has no player motor / RestartController / InputRouter (run Build Character Lab Scene first).";
            var gameplayCam = motor.cameraRig != null ? motor.cameraRig.GetComponent<Camera>() : null;

            var profile = EnsureProfile(ref created, log);
            var feel = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(FeelPath);
            if (feel != null && motor.feel != feel) { motor.feel = feel; EditorUtility.SetDirty(motor); log.Append("motor feel → Movement_V1_SyntyStaging; "); }
            if (labCtrl != null && labCtrl.wearOnPlayer) { labCtrl.wearOnPlayer = false; EditorUtility.SetDirty(labCtrl); log.Append("CharacterLabController.wearOnPlayer → false; "); }

            var roots = scene.GetRootGameObjects().Where(g => g.GetComponent<HazardLabController>() != null || g.name == "HazardLab").ToArray();
            if (roots.Length > 1) return $"FAILED: {roots.Length} HazardLab roots found; remove the extras by hand (the builder never deletes).";
            GameObject root;
            if (roots.Length == 1) root = roots[0];
            else
            {
                root = new GameObject("HazardLab");
                SceneManager.MoveGameObjectToScene(root, scene);
                created++;
            }

            var registry = GetOrAdd<HazardRegistry>(Child(root.transform, "HazardRegistry", ref created));
            registry.restart = restart;
            registry.viewer = gameplayCam != null ? gameplayCam.transform : null;
            registry.geometryBlocksHazards = true;
            registry.blockingLayers = 1;
            registry.cullAtArenaRadius = false;

            var health = GetOrAdd<PlayerHealth>(Child(root.transform, "PlayerHealth", ref created));
            health.registry = registry;
            health.restart = restart;

            var rig = Find<PlayerCharacterRig>();
            if (rig == null) rig = GetOrAdd<PlayerCharacterRig>(Child(root.transform, "PlayerCharacterRig", ref created));
            rig.motor = motor;
            rig.restart = restart;
            rig.library = AssetDatabase.LoadAssetAtPath<CharacterVariationLibrary>(LibraryPath);
            rig.startView = PlayerCharacterRig.InspectionView.Off; // F06-007: in the lab F6 = main camera; Shift+F6 cycles this inset

            var lab = GetOrAdd<HazardLabController>(root);
            var reaction = GetOrAdd<HazardLabReactionController>(root);

            var camGo = Child(root.transform, "ObserverCamera", ref created);
            var cam = GetOrAdd<Camera>(camGo);
            cam.enabled = false; // the lab turns it on in Play (the Editor's Game view keeps the player camera until then)
            cam.depth = 5f;
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.05f;
            cam.GetUniversalAdditionalCameraData();
            var observer = GetOrAdd<HazardLabObserverCamera>(camGo);
            var anchor = Child(root.transform, "ObserverFixedAnchor", ref created).transform;
            anchor.position = new Vector3(5f, 2.6f, 0.5f);
            observer.reaction = reaction;
            observer.fixedAnchor = anchor;
            camGo.transform.SetPositionAndRotation(new Vector3(4f, 1.8f, -4f), Quaternion.Euler(14f, -90f, 0f));

            var marker = root.transform.Find("LaunchMarker");
            if (marker == null)
            {
                var m = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(m.GetComponent<Collider>());
                m.name = "LaunchMarker";
                m.transform.SetParent(root.transform, false);
                m.transform.localScale = Vector3.one * 0.18f;
                m.GetComponent<MeshRenderer>().sharedMaterial = MarkerMaterial(ref created);
                marker = m.transform;
                created++;
            }

            BuildBay(root.transform, ref created);
            var stations = BuildStations(root.transform, restart, ref created);

            lab.profile = profile;
            lab.registry = registry;
            lab.health = health;
            lab.restart = restart;
            lab.input = input;
            lab.motor = motor;
            lab.characterRig = rig;
            lab.reaction = reaction;
            lab.observer = observer;
            lab.gameplayCamera = gameplayCam;
            lab.launchMarker = marker;
            lab.stations = stations;
            lab.stationNames = StationNames;
            lab.previewVfx = AssetDatabase.LoadAssetAtPath<GameObject>(VfxPath);
            reaction.motor = motor;
            reaction.characterRig = rig;
            reaction.observer = cam;

            foreach (var c in new Object[] { registry, health, rig, lab, reaction, cam, observer }) EditorUtility.SetDirty(c);
            int labs = scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<HazardLabController>(true).Length);
            int rigs = scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<PlayerCharacterRig>(true).Length);
            int healths = scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<PlayerHealth>(true).Length);
            int registries = scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<HazardRegistry>(true).Length);
            return $"Hazard Lab ready in {scene.path}: {created} object(s)/asset(s) created; {log}" +
                   $"counts lab={labs} rig={rigs} health={healths} registry={registries}; profile {ProfilePath}.";
        }

        // ---------- TNC-HAZLAB-02: get-up clips ----------
        public const string GetUpDir = Dir + "/Animation/GetUp";
        public const string GetUpImportMarker = "HAZLAB02-import-v1";

        /// <summary>
        /// Humanoid import for the Mixamo get-up clips (once per file: a marker in userData means "already configured", so later
        /// frame-range edits by the HCD are never overwritten). Root rotation/height/XZ are baked into the pose based on the
        /// original, so the clip carries its real displacement and planted hands and feet stay planted. No materials.
        /// Returns the (face-up, face-down) clip lists by file name; orientation is verified on the worn body at runtime.
        /// </summary>
        public static (AnimationClip[] up, AnimationClip[] down) EnsureGetUpClips(StringBuilder log)
        {
            var up = new List<AnimationClip>(); var down = new List<AnimationClip>();
            if (!AssetDatabase.IsValidFolder(GetUpDir)) return (up.ToArray(), down.ToArray());
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { GetUpDir }).OrderBy(g => AssetDatabase.GUIDToAssetPath(g)))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                if (imp.userData != GetUpImportMarker)
                {
                    imp.animationType = ModelImporterAnimationType.Human;
                    imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    imp.materialImportMode = ModelImporterMaterialImportMode.None;
                    imp.importCameras = false;
                    imp.importLights = false;
                    imp.importAnimation = true;
                    var clips = imp.defaultClipAnimations;
                    foreach (var c in clips)
                    {
                        c.loopTime = false;
                        c.lockRootRotation = c.lockRootHeightY = c.lockRootPositionXZ = true;
                        c.keepOriginalOrientation = c.keepOriginalPositionY = c.keepOriginalPositionXZ = true;
                        c.heightFromFeet = false;
                        c.name = Path.GetFileNameWithoutExtension(path);
                    }
                    imp.clipAnimations = clips;
                    imp.userData = GetUpImportMarker;
                    imp.SaveAndReimport();
                    log.Append($"configured {Path.GetFileName(path)}; ");
                }
                var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
                if (clip == null) continue;
                if (path.Contains("Back to Standing")) up.Add(clip);
                else if (path.Contains("Stomach to Standing")) down.Add(clip);
            }
            return (up.ToArray(), down.ToArray());
        }

        static HazardLabProfile EnsureProfile(ref int created, StringBuilder log)
        {
            var p = AssetDatabase.LoadAssetAtPath<HazardLabProfile>(ProfilePath);
            if (p != null)
            {
                // Clip lists are only FILLED when empty (TNC-HAZLAB-02); every other saved value is never touched.
                var (up, down) = EnsureGetUpClips(log);
                bool fill = (p.faceUpClips == null || p.faceUpClips.Length == 0) && up.Length > 0 || (p.faceDownClips == null || p.faceDownClips.Length == 0) && down.Length > 0;
                if (fill)
                {
                    if (p.faceUpClips == null || p.faceUpClips.Length == 0) p.faceUpClips = up;
                    if (p.faceDownClips == null || p.faceDownClips.Length == 0) p.faceDownClips = down;
                    EditorUtility.SetDirty(p);
                    AssetDatabase.SaveAssetIfDirty(p);
                    log.Append($"profile get-up clips filled ({up.Length} face-up, {down.Length} face-down); ");
                }
                return p; // never overwritten: HCD tuning saved from the panel survives every rebuild
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            p = ScriptableObject.CreateInstance<HazardLabProfile>();
            p.hazard = AssetDatabase.LoadAssetAtPath<HazardDefinition>(CubePath);
            var (upClips, downClips) = EnsureGetUpClips(log);
            p.faceUpClips = upClips;
            p.faceDownClips = downClips;
            AssetDatabase.CreateAsset(p, ProfilePath);
            AssetDatabase.SaveAssetIfDirty(p);
            created++;
            log.Append("profile created; ");
            return p;
        }

        static Material MarkerMaterial(ref int created)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MarkerMaterialPath);
            if (m != null) return m;
            Directory.CreateDirectory(Path.GetDirectoryName(MarkerMaterialPath));
            m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "HazardLab_Marker" };
            m.SetColor("_BaseColor", new Color(2.2f, 0.9f, 0.15f)); // Unlit HDR (self-lit without the emission keyword)
            AssetDatabase.CreateAsset(m, MarkerMaterialPath);
            AssetDatabase.SaveAssetIfDirty(m);
            created++;
            return m;
        }

        /// <summary>Recovery test bay, away from the spawn and the lineup: a wall, a 0.8 m ledge and a 1.2 m low-ceiling alcove.</summary>
        static void BuildBay(Transform root, ref int created)
        {
            var bay = Child(root, "TestBay", ref created).transform;
            var mat = AssetDatabase.LoadAssetAtPath<Material>(BayMaterialPath);
            Box(bay, "Bay_Wall", new Vector3(-8f, 1.2f, -6.45f), new Vector3(5f, 2.4f, 0.3f), mat, ref created);
            Box(bay, "Bay_Ledge", new Vector3(8f, 0.4f, -6f), new Vector3(4f, 0.8f, 4f), mat, ref created);
            Box(bay, "Bay_LowCeiling_Slab", new Vector3(3.5f, 1.3f, -7.6f), new Vector3(3.4f, 0.2f, 2.4f), mat, ref created);
            Box(bay, "Bay_LowCeiling_SideL", new Vector3(1.9f, 0.6f, -7.6f), new Vector3(0.2f, 1.2f, 2.4f), mat, ref created);
            Box(bay, "Bay_LowCeiling_SideR", new Vector3(5.1f, 0.6f, -7.6f), new Vector3(0.2f, 1.2f, 2.4f), mat, ref created);
            Box(bay, "Bay_LowCeiling_Back", new Vector3(3.5f, 0.7f, -8.9f), new Vector3(3.4f, 1.4f, 0.2f), mat, ref created);
        }

        static Transform[] BuildStations(Transform root, RestartController restart, ref int created)
        {
            var parent = Child(root, "Stations", ref created).transform;
            var spawn = restart.spawnPoint != null ? restart.spawnPoint : null;
            var poses = new[]
            {
                (spawn != null ? spawn.position : new Vector3(0f, 0f, -4f), spawn != null ? spawn.eulerAngles.y : 0f),
                (new Vector3(-8f, 0f, -5.1f), 0f),     // wall 1.2 m behind
                (new Vector3(8f, 0.8f, -4.6f), 180f),  // on the ledge, facing away from the edge: a front shot pushes it off
                (new Vector3(3.5f, 0f, -5.4f), 0f),    // the alcove 1 m behind
            };
            var result = new Transform[poses.Length];
            for (int i = 0; i < poses.Length; i++)
            {
                var t = Child(parent, "Station_" + StationNames[i].Replace(" ", ""), ref created).transform;
                t.SetPositionAndRotation(poses[i].Item1, Quaternion.Euler(0f, poses[i].Item2, 0f));
                result[i] = t;
            }
            return result;
        }

        static void Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, ref int created)
        {
            var t = parent.Find(name);
            if (t == null)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = name;
                g.transform.SetParent(parent, false);
                g.isStatic = true;
                t = g.transform;
                created++;
            }
            t.SetPositionAndRotation(pos, Quaternion.identity);
            t.localScale = size;
            if (mat != null) t.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        static GameObject Child(Transform parent, string name, ref int created)
        {
            var t = parent.Find(name);
            if (t != null) return t.gameObject;
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            created++;
            return g;
        }

        // TryGetComponent: in the Editor a missing GetComponent returns a fake-null object that `??` would not replace.
        static T GetOrAdd<T>(GameObject g) where T : Component => g.TryGetComponent<T>(out var c) ? c : g.AddComponent<T>();
    }
}
