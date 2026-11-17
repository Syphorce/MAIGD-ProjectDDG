using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DeathDebt.Experimental.HostAudition.Editor
{
    /// <summary>
    /// TNC-F06-006 Increment C/D editor tools. Builds (1) the roster of every inventoried Synty character with per-character
    /// validation, (2) the shared Host performance set and its Animator Controller (separate from the player's locomotion
    /// controller), (3) the companion audition scene. Source prefabs, the shared clip import and every other scene are never
    /// written. Menu: Death Debt ▸ Character Lab ▸ Host Audition.
    /// </summary>
    public static class HostAuditionBuilder
    {
        public const string Root = "Assets/DeathDebt/Experimental/CharacterLab/HostAudition";
        public const string RosterPath = Root + "/Data/HostAudition_Roster.asset";
        public const string SetPath = Root + "/Data/HostAudition_PerformanceSet.asset";
        public const string ControllerPath = Root + "/Animation/HostAudition_Host.controller";
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab_HostAudition.unity";
        public const string ClipSource = "Assets/DeathDebt/Experimental/CharacterLab/ThirdParty/Quaternius/UniversalAnimationLibrary/UAL1_Standard.fbx";
        public const string Token = "BUILD-HOST-AUDITION";

        /// <summary>The six proposed states (audition content, NOT approved personality). Substitutes are labelled.</summary>
        public static readonly (string id, string label, string take, HostClipMode mode, float pose, float speed, string fit)[] States =
        {
            ("S1_NeutralIdle", "Neutral idle", "Idle_Loop", HostClipMode.Loop, 0f, 1f, "Direct match: standing idle loop (UAL1 Idle_Loop)."),
            ("S2_WarmWelcome", "Welcome", "Interact", HostClipMode.Loop, 0f, 1f, "SUBSTITUTE: one-hand forward reach (UAL1 Interact), not an open-hand welcome. Gap: no welcome/greet clip owned."),
            ("S3_ExplainPoint", "Explain", "Idle_Talking_Loop", HostClipMode.Loop, 0f, 1f, "PARTIAL: talking-gesture idle (UAL1 Idle_Talking_Loop). Gap: no pointing-toward-the-course clip."),
            ("S4_Celebrate", "Celebrate", "Dance_Loop", HostClipMode.Loop, 0f, 1f, "SUBSTITUTE (weak): dance loop (UAL1 Dance_Loop). Gap: no applause/acknowledge-audience clip."),
            ("S5_Disappointment", "Disappointed", "Hit_Chest", HostClipMode.StaticPose, 0.35f, 0f, "STATIC POSE SUBSTITUTE: held frame of UAL1 Hit_Chest. Gap: no restrained-disappointment clip."),
            ("S6_ColdPause", "Cold pause", "Sword_Idle", HostClipMode.StaticPose, 0.5f, 0f, "STATIC POSE SUBSTITUTE: held frame of UAL1 Sword_Idle (stiff guarded stance, no sword). Gap: no arms-crossed/closed clip."),
        };

        [MenuItem("Death Debt/Character Lab/Host Audition/Open Host Audition Scene")]
        static void MenuOpen()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!File.Exists(ScenePath)) { Debug.LogWarning("Not built yet: " + ScenePath); return; }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [MenuItem("Death Debt/Character Lab/Host Audition/Validate Roster (read-only)")]
        static void MenuValidate() => Debug.Log(ValidateRoster());

        // ============================================================================================ build all

        /// <summary>rosterTsv columns: name, guid, status, projectPath, sourcePath, pack, human/nonhuman, category, rigType.</summary>
        public static string BuildAll(string token, string rosterTsv)
        {
            var log = new StringBuilder("Host audition: BUILD\n");
            if (token != Token) return log.Append("refused: token").ToString();
            if (EditorApplication.isPlayingOrWillChangePlaymode) return log.Append("refused: Play Mode").ToString();
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) return log.Append("refused: unsaved scene " + SceneManager.GetSceneAt(i).path).ToString();
            EnsureFolder(Root + "/Data");
            EnsureFolder(Root + "/Animation");
            var set = BuildPerformanceSet(log);
            var roster = BuildRoster(rosterTsv, log);
            if (roster == null) return log.ToString();
            BuildScene(roster, set, log);
            log.Append(ValidateRoster());
            return log.ToString();
        }

        // ============================================================================================ performance set

        static HostPerformanceSet BuildPerformanceSet(StringBuilder log)
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(ClipSource).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToList();
            var set = AssetDatabase.LoadAssetAtPath<HostPerformanceSet>(SetPath);
            if (set == null) { set = ScriptableObject.CreateInstance<HostPerformanceSet>(); AssetDatabase.CreateAsset(set, SetPath); }
            set.states.Clear();
            foreach (var s in States)
            {
                var clip = clips.FirstOrDefault(c => c.name == "Armature|" + s.take || c.name == s.take);
                if (clip == null) log.AppendLine("  WARN clip not found: " + s.take);
                set.states.Add(new HostPerformanceState { id = s.id, label = s.label, clip = clip, mode = s.mode, poseTime = s.pose, speed = s.speed, fitNote = s.fit });
            }
            // Controller: one state per performance state; held poses = speed 0 + cycle offset. Rebuilt from the set each time.
            if (File.Exists(ControllerPath)) AssetDatabase.DeleteAsset(ControllerPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var sm = ctrl.layers[0].stateMachine;
            foreach (var s in set.states)
            {
                var st = sm.AddState(s.id);
                st.motion = s.clip;
                st.writeDefaultValues = true;
                st.iKOnFeet = true;   // keeps retargeted feet planted where the clip's foot IK data allows
                if (s.mode == HostClipMode.StaticPose) { st.speed = 0f; st.cycleOffset = s.poseTime; }
                else st.speed = Mathf.Max(0.01f, s.speed);
            }
            sm.defaultState = sm.states[0].state;
            set.controller = ctrl;
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            AssetDatabase.SaveAssetIfDirty(ctrl);
            log.AppendLine("performance set " + SetPath + " (" + set.states.Count + " states), controller " + ControllerPath);
            return set;
        }

        // ============================================================================================ roster

        static HostAuditionRoster BuildRoster(string tsv, StringBuilder log)
        {
            if (!File.Exists(tsv)) { log.AppendLine("refused: roster TSV missing: " + tsv); return null; }
            var roster = AssetDatabase.LoadAssetAtPath<HostAuditionRoster>(RosterPath);
            var keepCorrections = roster != null ? roster.candidates.Where(c => c.prefab != null).ToDictionary(c => c.sourceGuid, c => c.scaleCorrection) : new Dictionary<string, float>();
            if (roster == null) { roster = ScriptableObject.CreateInstance<HostAuditionRoster>(); AssetDatabase.CreateAsset(roster, RosterPath); }
            roster.candidates.Clear();
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var line in File.ReadAllLines(tsv))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var f = line.Split('\t');
                    var c = new HostCandidate
                    {
                        displayName = f[0], sourceGuid = f[1], inventoryStatus = f[2], sourcePath = f[4], sourcePack = f[5].Replace("POLYGON_", "POLYGON ").Trim(),
                        humanlike = f[6] == "human",
                        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(f[3]),
                    };
                    if (keepCorrections.TryGetValue(c.sourceGuid, out var corr)) c.scaleCorrection = corr;
                    Inspect(c, f[3], preview);
                    roster.candidates.Add(c);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
            // stable order: animation-ready humans first, then nonhuman, then limited; alphabetical inside each group
            roster.candidates = roster.candidates.OrderBy(c => c.rigStatus == HostRigStatus.HumanoidReady ? 0 : 1).ThenBy(c => c.humanlike ? 0 : 1)
                .ThenBy(c => c.sourcePack).ThenBy(c => c.displayName).ToList();
            EditorUtility.SetDirty(roster);
            AssetDatabase.SaveAssetIfDirty(roster);
            log.AppendLine("roster " + RosterPath + ": " + roster.candidates.Count + " candidates");
            return roster;
        }

        static void Inspect(HostCandidate c, string path, Scene preview)
        {
            var problems = new List<string>();
            if (c.prefab == null) { c.rigStatus = HostRigStatus.Broken; c.blocker = "prefab not found at " + path; return; }
            int missing = c.prefab.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
            if (missing > 0) problems.Add(missing + " missing script(s)");
            var smrs = c.prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var mrs = c.prefab.GetComponentsInChildren<MeshRenderer>(true);
            c.skinnedRenderers = smrs.Length;
            c.bones = smrs.SelectMany(s => s.bones ?? new Transform[0]).Where(b => b != null).Distinct().Count();
            foreach (var r in smrs.Cast<Renderer>().Concat(mrs))
            {
                var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                if (mesh == null) problems.Add("missing mesh on " + r.name);
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) { problems.Add("missing material on " + r.name); continue; }
                    if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader" || !m.shader.isSupported) problems.Add("unsupported shader (pink) " + m.name + ": " + (m.shader != null ? m.shader.name : "null"));
                }
            }
            var anim = c.prefab.GetComponentInChildren<Animator>(true);
            c.avatar = anim != null ? anim.avatar : null;
            if (c.avatar == null && smrs.Length > 0 && smrs[0].sharedMesh != null)
                c.avatar = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(smrs[0].sharedMesh)).OfType<Avatar>().FirstOrDefault();
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(c.prefab, preview);
            var rends = inst.GetComponentsInChildren<Renderer>(true);
            if (rends.Length > 0)
            {
                var b = rends[0].bounds;
                foreach (var r in rends) b.Encapsulate(r.bounds);
                c.measuredHeight = b.max.y - Mathf.Min(0f, b.min.y);
            }
            Object.DestroyImmediate(inst);
            if (problems.Count > 0) { c.rigStatus = HostRigStatus.Broken; c.blocker = string.Join("; ", problems.Distinct().Take(4)); return; }
            if (smrs.Length == 0) { c.rigStatus = HostRigStatus.Static; c.blocker = "no skinned mesh (static figure)"; return; }
            if (c.avatar == null || !c.avatar.isValid) { c.rigStatus = HostRigStatus.NoAvatar; c.blocker = "skinned, but no valid Avatar found on the prefab or its model"; return; }
            if (!c.avatar.isHuman) { c.rigStatus = HostRigStatus.GenericNoRetarget; c.blocker = "Generic rig: the shared humanoid Host clips cannot retarget; needs its own clips or custom rigging"; return; }
            c.rigStatus = HostRigStatus.HumanoidReady;
            c.blocker = c.inventoryStatus.Contains("Dead") || c.displayName.Contains("_Dead") ? "posed/dressed as a dead variant (still rigged)" : "";
        }

        public static string ValidateRoster()
        {
            var sb = new StringBuilder("Host audition roster: VALIDATE (read-only)\n");
            var roster = AssetDatabase.LoadAssetAtPath<HostAuditionRoster>(RosterPath);
            if (roster == null) return sb.Append("roster missing").ToString();
            foreach (HostRigStatus s in Enum.GetValues(typeof(HostRigStatus)))
                sb.AppendLine("  " + s + ": " + roster.candidates.Count(c => c.rigStatus == s));
            foreach (var c in roster.candidates.Where(c => c.rigStatus != HostRigStatus.HumanoidReady))
                sb.AppendLine("  LIMITED " + c.displayName + " [" + c.rigStatus + "] " + c.blocker);
            var dupNames = roster.candidates.GroupBy(c => c.sourceGuid).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            sb.AppendLine("  candidates " + roster.candidates.Count + ", duplicate source GUIDs " + dupNames.Count + ", null prefabs " + roster.candidates.Count(c => c.prefab == null));
            var set = AssetDatabase.LoadAssetAtPath<HostPerformanceSet>(SetPath);
            if (set != null) foreach (var s in set.states) sb.AppendLine("  state " + s.id + ": " + (s.clip != null ? s.clip.name : "MISSING CLIP") + " " + s.mode + " | " + s.fitNote);
            return sb.ToString();
        }

        // ============================================================================================ scene

        static void BuildScene(HostAuditionRoster roster, HostPerformanceSet set, StringBuilder log)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            roster = AssetDatabase.LoadAssetAtPath<HostAuditionRoster>(RosterPath);
            set = AssetDatabase.LoadAssetAtPath<HostPerformanceSet>(SetPath);

            var note = new GameObject("HOW TO - Host audition (TNC-F06-006): Play. Left/Right = candidate, 1-6 = Host state, Space = pause, F/S/C/G = front/side/close/stage view, right-drag orbit, R = reset, D = details. Proposed audition content only: no Host, personality or script is approved.");

            var key = new GameObject("Key Light").AddComponent<Light>();
            key.type = LightType.Directional; key.intensity = 1.1f; key.shadows = LightShadows.Soft;
            key.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
            var fill = new GameObject("Fill Light").AddComponent<Light>();
            fill.type = LightType.Directional; fill.intensity = 0.45f; fill.shadows = LightShadows.None;
            fill.transform.rotation = Quaternion.Euler(20f, -40f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.42f, 0.42f, 0.46f);

            var stageMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.32f, 0.30f, 0.34f) };
            var backMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.16f, 0.16f, 0.2f) };
            AssetDatabase.CreateAsset(stageMat, Root + "/Data/HostAudition_Stage.mat");
            AssetDatabase.CreateAsset(backMat, Root + "/Data/HostAudition_Backdrop.mat");
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            floor.name = "Stage platform (decor)";
            floor.transform.localScale = new Vector3(5f, 0.05f, 5f);
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.GetComponent<Renderer>().sharedMaterial = stageMat;
            var back = GameObject.CreatePrimitive(PrimitiveType.Cube);
            back.name = "Backdrop (decor)";
            back.transform.localScale = new Vector3(14f, 6f, 0.2f);
            back.transform.position = new Vector3(0f, 3f, -3.5f);
            back.GetComponent<Renderer>().sharedMaterial = backMat;
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground (decor)";
            ground.transform.localScale = new Vector3(4f, 1f, 4f);
            ground.transform.position = new Vector3(0f, -0.1f, 0f);
            ground.GetComponent<Renderer>().sharedMaterial = backMat;

            var mark = new GameObject("Host mark (spawn, faces the audience +Z)");
            mark.transform.position = Vector3.zero;
            mark.transform.rotation = Quaternion.identity;

            var camGo = new GameObject("Audition Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 35f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.1f, 0.1f, 0.12f);
            camGo.tag = "MainCamera";
            camGo.AddComponent<AudioListener>();

            var stageGo = new GameObject("Host Audition Stage");
            var stage = stageGo.AddComponent<HostAuditionStage>();
            stage.roster = roster;
            stage.performance = set;
            stage.spawnPoint = mark.transform;
            stage.viewCamera = cam;

            EditorSceneManager.SaveScene(scene, ScenePath);
            log.AppendLine("scene saved " + ScenePath + " (not in Build Settings)");
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
