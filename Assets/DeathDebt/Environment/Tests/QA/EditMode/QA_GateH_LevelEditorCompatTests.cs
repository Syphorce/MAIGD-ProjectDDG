using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using DeathDebt.Editor;

namespace DeathDebt.Environment.Tests.QA
{
    /// <summary>Gate H independent QA, req 9: the Level Editor scene (ArenaBuilder-only) still opens and every authored level validates.</summary>
    public class QA_GateH_LevelEditorCompatTests
    {
        const string Staging = "Assets/DeathDebt/Scenes/Experimental Scenes/Environment_Staging.unity";

        [Test]
        public void LevelEditorScene_Opens_HasArena_NoEnvironmentRoot()
        {
            string before = SceneManager.GetActiveScene().path;
            try
            {
                Assert.IsTrue(File.Exists(LevelEditorScene.ScenePath), "Level Editor scene missing");
                var scene = EditorSceneManager.OpenScene(LevelEditorScene.ScenePath, OpenSceneMode.Single);
                Assert.IsTrue(scene.isLoaded);
                var roots = scene.GetRootGameObjects().Select(g => g.name).ToList();
                Assert.IsTrue(roots.Contains("Arena"), "Arena root missing; roots: " + string.Join(",", roots));
                Assert.IsFalse(roots.Contains("Environment"), "Level Editor scene must not contain the staging Environment");
            }
            finally
            {
                if (!string.IsNullOrEmpty(before)) EditorSceneManager.OpenScene(before, OpenSceneMode.Single);
            }
        }

        [Test]
        public void AllAuthoredLevels_Validate_WithoutErrors()
        {
            var guids = AssetDatabase.FindAssets("t:DeathDebtLevelDefinition", new[] { "Assets/DeathDebt/Levels" });
            Assert.Greater(guids.Length, 0);
            var bad = new List<string>();
            foreach (var g in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                var level = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(path);
                if (level == null) { bad.Add(path + ": null"); continue; }
                var issues = LevelValidator.Validate(level);
                foreach (var i in issues) if (i.severity == Severity.Error) bad.Add(path + ": " + i.message);
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
            TestContext.Out.WriteLine($"validated {guids.Length} level assets");
        }

        [Test]
        public void StagingScene_AssetExists_AndEnvironmentFolderHasNoColliderComponents()
        {
            Assert.IsTrue(File.Exists(Staging));
            foreach (var f in Directory.GetFiles("Assets/DeathDebt/Environment", "*.cs", SearchOption.AllDirectories))
            {
                if (f.Replace("\\", "/").Contains("/Tests/")) continue;
                var text = File.ReadAllText(f);
                // The builder is allowed to mention colliders only to remove/forbid them.
                if (text.Contains("AddComponent<BoxCollider") || text.Contains("AddComponent<MeshCollider") || text.Contains("AddComponent<SphereCollider") || text.Contains("AddComponent<CapsuleCollider"))
                    Assert.Fail("Collider added in " + f);
            }
        }
        // ---- requirement 4 / 7: derived geometry rules, evaluated on the saved scene (no static batching in Edit Mode) ----
        [Test]
        public void StagingScene_NoLowGeometryInPlayVolume_AndChestZoneClear()
        {
            string before = SceneManager.GetActiveScene().path;
            var report = new System.Text.StringBuilder();
            try
            {
                var scene = EditorSceneManager.OpenScene(Staging, OpenSceneMode.Single);
                var env = scene.GetRootGameObjects().First(g => g.name == "Environment").transform;
                Assert.AreEqual(0, env.GetComponentsInChildren<Collider>(true).Length, "Environment contains colliders");
                var prodCols = Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                    .Where(c => !c.transform.IsChildOf(env) && c.enabled && c.GetComponent<CharacterController>() == null && c.bounds.size.x < 3f && c.bounds.size.z < 3f).ToArray();
                var rsm = Object.FindFirstObjectByType<RunStateMachine>();
                var chest = rsm.path.rewardChest;
                int verts = 0, viol = 0, chestViol = 0; var worst = new List<string>();
                float minLowRadius = 99f;
                foreach (var mf in env.GetComponentsInChildren<MeshFilter>(false))
                {
                    var r = mf.GetComponent<Renderer>();
                    if (r == null || !r.enabled || mf.sharedMesh == null) continue;
                    var m2w = mf.transform.localToWorldMatrix;
                    foreach (var v in mf.sharedMesh.vertices)
                    {
                        var w = m2w.MultiplyPoint3x4(v); verts++;
                        float rad = new Vector2(w.x, w.z).magnitude;
                        if (w.y > 0.15f && w.y < 3.0f)
                        {
                            bool onCol = prodCols.Any(c => { var b = c.bounds; b.Expand(0.3f); return b.Contains(new Vector3(w.x, Mathf.Clamp(w.y, b.min.y, b.max.y), w.z)); });
                            if (!onCol) minLowRadius = Mathf.Min(minLowRadius, rad);
                            if (rad < 12.9f && !onCol) { viol++; if (worst.Count < 12) worst.Add($"{mf.name} ({w.x:F2},{w.y:F2},{w.z:F2}) r={rad:F2}"); }
                            if (Vector2.Distance(new Vector2(w.x, w.z), chest.position) < chest.interactRadius + 1.0f) { chestViol++; if (worst.Count < 12) worst.Add("CHEST " + mf.name + $" ({w.x:F2},{w.y:F2},{w.z:F2})"); }
                        }
                    }
                }
                report.AppendLine($"verts={verts} playVolumeViolations={viol} chestZoneViolations={chestViol} minRadiusOfLowDecoration={minLowRadius:F2} chestXZ={chest.position} reach={chest.interactRadius}");
                worst.ForEach(x => report.AppendLine(x));
                var dir = System.Environment.GetEnvironmentVariable("DD_QA_DIR") ?? @"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\GateH_Env_2026-10-29\qa";
                File.WriteAllText(Path.Combine(dir, "clearance_check_editmode.txt"), report.ToString());
                Assert.AreEqual(0, viol, report.ToString());
                Assert.AreEqual(0, chestViol, report.ToString());
            }
            finally
            {
                if (!string.IsNullOrEmpty(before)) EditorSceneManager.OpenScene(before, OpenSceneMode.Single);
            }
        }
    }
}
