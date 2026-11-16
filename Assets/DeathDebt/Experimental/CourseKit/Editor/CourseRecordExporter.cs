using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeathDebt.Experimental.CourseKit.Editor
{
    /// <summary>Writes the saved course record for the active scene. Approval stays PENDING: only the HCD changes it.</summary>
    public static class CourseRecordExporter
    {
        const string DataFolder = "Assets/DeathDebt/Experimental/CourseKit/Data";
        const string Pending = "PENDING";

        [MenuItem("Death Debt/Course Kit/Save Course Record")]
        static void SaveMenu()
        {
            var asset = Save();
            if (asset != null) EditorGUIUtility.PingObject(asset);
        }

        /// <summary>In-memory record of the active scene. Not saved; the caller owns (and should destroy) it.</summary>
        public static CourseRecord Build()
        {
            var scene = SceneManager.GetActiveScene();
            var report = CourseAuthoringCheck.Run();

            var rec = ScriptableObject.CreateInstance<CourseRecord>();
            rec.name = CourseAuthoringCheck.SceneName() + "_CourseRecord";
            rec.courseName = CourseAuthoringCheck.SceneName();
            rec.scenePath = scene.path;
            rec.sceneGuid = string.IsNullOrEmpty(scene.path) ? "" : AssetDatabase.AssetPathToGUID(scene.path);
            rec.savedUtc = DateTime.UtcNow.ToString("o");
            rec.unityVersion = Application.unityVersion;
            rec.hcdApprovalState = Pending;

            foreach (var r in UnityEngine.Object.FindObjectsByType<CourseRun>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r.gameObject.scene == scene && r.ruleset != null) { rec.ruleset = r.ruleset; break; }

            var modules = new List<CourseModule>();
            foreach (var m in UnityEngine.Object.FindObjectsByType<CourseModule>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (m.gameObject.scene == scene) modules.Add(m);
            modules.Sort((a, b) => a.order.CompareTo(b.order));
            foreach (var m in modules) rec.modules.Add(ToRecord(m));

            foreach (var issue in report.issues) rec.warnings.Add(issue.ToString());
            return rec;
        }

        public static CourseRecord Save()
        {
            var built = Build();
            string name = CourseAuthoringCheck.SafeName(CourseAuthoringCheck.SceneName());
            string path = DataFolder + "/" + name + "_CourseRecord.asset";

            EnsureFolder();
            var asset = AssetDatabase.LoadAssetAtPath<CourseRecord>(path);
            if (asset == null)
            {
                AssetDatabase.CreateAsset(built, path);
                asset = built;
            }
            else
            {
                EditorUtility.CopySerialized(built, asset);
                UnityEngine.Object.DestroyImmediate(built);
            }

            // SaveAssetIfDirty on this one asset only: SaveAssets() would also persist unrelated unsaved edits.
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);

            try
            {
                string json = Path.Combine(CourseAuthoringCheck.ReportFolder(), name + "_CourseRecord.json");
                File.WriteAllText(json, asset.ToJson(), new UTF8Encoding(false));
                Debug.Log("Course record saved to " + path + " (" + asset.modules.Count + " module(s)); JSON copy: " + json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Course record saved to " + path + " but the JSON copy could not be written: " + e.Message);
            }
            return asset;
        }

        static void EnsureFolder()
        {
            if (AssetDatabase.IsValidFolder(DataFolder)) return;
            AssetDatabase.CreateFolder("Assets/DeathDebt/Experimental/CourseKit", "Data");
        }

        static ModuleRecord ToRecord(CourseModule m)
        {
            var t = m.transform;
            var r = new ModuleRecord
            {
                moduleId = m.moduleId,
                displayName = string.IsNullOrEmpty(m.displayName) ? m.name : m.displayName,
                revision = m.revision,
                order = m.order,
                isStart = m.isStart,
                isFinish = m.isFinish,
                position = t.position,
                eulerAngles = t.eulerAngles,
                boundsCenter = m.boundsCenter,
                boundsSize = m.boundsSize,
                requiredAbilities = m.requiredAbilities.ToString(),
                checkpointId = m.checkpoint != null ? m.checkpoint.pieceId : "",
                sphere = m.sphere.ToString(),
                sphereNote = m.sphereNote
            };
            if (m.entry != null) { r.entryPosition = m.entry.position; r.entryYaw = m.entry.eulerAngles.y; }
            if (m.exit != null) { r.exitPosition = m.exit.position; r.exitYaw = m.exit.eulerAngles.y; }

            if (m.pieces != null)
            {
                foreach (var p in m.pieces)
                {
                    if (p == null) continue;
                    r.pieces.Add(new PieceRecord
                    {
                        pieceId = p.pieceId,
                        type = p.GetType().Name,
                        path = CourseAuthoringCheck.HierarchyPath(p.transform),
                        settingsJson = JsonUtility.ToJson(p)
                    });
                }
            }
            return r;
        }
    }
}
