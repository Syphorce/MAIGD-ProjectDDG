using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-POLISH-005 A1.2 (L-09): gives the HCD working scene its OWN copies of the route, the five stage Level Definitions,
    /// the finale and the race course ruleset, so level/route/race tuning in that scene can never change the protected
    /// candidates (they keep using the canonical assets, which this tool never writes). The run balance (economy) stays SHARED on
    /// purpose: economy is not level authoring, and the QA guard F05 requires the TEMP multi-purchase flag in one balance only.
    /// <list type="bullet">
    /// <item><b>Make</b> (menu, asks for confirmation; scripts pass <see cref="ConfirmToken"/>): refuses unless the HCD working scene is
    /// the open, saved scene in Edit Mode. Byte-backs-up the scene (sha256-verified) before it changes anything, copies each source
    /// once into <see cref="PrivateFolder"/> (an existing registered copy is reused, never overwritten), points the copies at each
    /// other (route → private stages/finale/balance), points every reference in the working scene from a canonical source to its
    /// copy, saves only that scene, then proves the copies equal their sources field by field. Records provenance in
    /// <see cref="RegistryPath"/>. Re-running changes nothing when everything is already private.</item>
    /// <item><b>Verify</b> (read-only): registry resolves, the working scene references no canonical source, the private route's
    /// order maps 1:1 to the canonical order, and lists every field where a copy now differs from its source (= HCD edits).</item>
    /// </list>
    /// Never calls AssetDatabase.SaveAssets (it would persist unrelated unsaved edits); saves only the assets it created.
    /// </summary>
    public static class HcdPrivateAuthoringCopies
    {
        public const string PrivateFolder = "Assets/DeathDebt/Integration/HCD_Private";
        public const string RegistryPath = PrivateFolder + "/HCD_Private_Copies_Provenance.json";
        public const string ConfirmToken = "MAKE-PRIVATE-HCD-COPIES";
        public const string BackupDir = "Library/HCD_PrivateCopies_Backups";
        const string CopyPrefix = "HCD_";

        /// <summary>The only assets this tool copies (explicit; never a folder or a search).</summary>
        public static readonly string[] Sources =
        {
            "Assets/DeathDebt/Integration/Data/INTEG003_Path_FullRoute_TEMP.asset",
            "Assets/DeathDebt/Integration/Data/INTEG003_MG1_Survival_TEMP.asset",
            "Assets/DeathDebt/Experimental/EnvStaging/ENV02/ENV02_M02_LongRun.asset",
            "Assets/DeathDebt/Experimental/EnvStaging/ENV02/ENV02_M03_HighStakes.asset",
            "Assets/DeathDebt/Experimental/EnvStaging/ENV01_CannonAlley.asset",
            "Assets/DeathDebt/Integration/Data/INTEG003_MG5_Race_TEMP.asset",
            "Assets/DeathDebt/Integration/Data/INTEG003_Finale_Gauntlet_TEMP.asset",
            // NOT the run balance: economy is not level authoring, and QA guard F05 requires the TEMP multi-purchase flag to live
            // in exactly one balance asset. The private route keeps the canonical INTEG003_RunBalance_TEMP (shared on purpose).
            "Assets/DeathDebt/Experimental/CourseKit/Data/HCDLevel01_CourseRuleset.asset",
        };

        [Serializable] public class Entry { public string sourcePath, sourceGuid, copyPath, copyGuid, created; }
        [Serializable] public class Registry
        {
            public string tool = "HcdPrivateAuthoringCopies (TNC-POLISH-005)";
            public string scene = Integ004Stabilization.WorkingScene;
            public string lastRun, lastSceneBackup, lastSceneBackupSha256;
            public List<Entry> entries = new List<Entry>();
        }

        // ============================================================================================ menu

        [MenuItem("Death Debt/HCD Authoring/Make Private HCD Authoring Copies (working scene only)")]
        static void MenuMake()
        {
            if (!EditorUtility.DisplayDialog("Make private HCD authoring copies",
                    "This copies the route, stage, finale, balance and race-rules assets into\n" + PrivateFolder +
                    "\nand points ONLY the open HCD working scene at those copies, then saves that scene.\n\n" +
                    "A byte backup of the scene is written to " + BackupDir + " first. Canonical assets and other scenes are not changed. Continue?",
                    "Make private copies", "Cancel")) return;
            Debug.Log(Make(ConfirmToken));
        }

        [MenuItem("Death Debt/HCD Authoring/Verify Private HCD Copies (read-only)")]
        static void MenuVerify() => Debug.Log(Verify());

        [MenuItem("Death Debt/HCD Authoring/Show Private Copy Provenance (read-only)")]
        static void MenuShow()
        {
            var reg = LoadRegistry();
            var sb = new StringBuilder("HCD private copies (source -> private copy -> used by " + reg.scene + ")\n");
            foreach (var e in reg.entries) sb.AppendLine("  " + e.sourcePath + "  ->  " + e.copyPath + "  (created " + e.created + ")");
            if (reg.entries.Count == 0) sb.AppendLine("  none yet (run Make Private HCD Authoring Copies)");
            sb.AppendLine("last scene backup: " + reg.lastSceneBackup + " sha256 " + reg.lastSceneBackupSha256);
            Debug.Log(sb.ToString());
        }

        // ============================================================================================ make

        public static string Make(string confirm)
        {
            var log = new StringBuilder("HCD private copies: MAKE\n");
            if (confirm != ConfirmToken) return Fail(log, "refused: confirmation token missing");
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return Fail(log, "refused: leave Play Mode / wait for compilation first");
            var scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.path, Integ004Stabilization.WorkingScene, StringComparison.OrdinalIgnoreCase))
                return Fail(log, "refused: open the HCD working scene first (" + Integ004Stabilization.WorkingScene + "); open scene is '" + scene.path + "'");
            if (scene.isDirty) return Fail(log, "refused: the working scene has unsaved changes. Save or discard them first, so this tool never saves edits you did not choose to keep.");
            if (SceneManager.sceneCount != 1) return Fail(log, "refused: close other open scenes first (only the working scene may be loaded)");

            // 1) resolve every source
            var srcObjs = new List<Object>();
            foreach (var p in Sources)
            {
                var o = AssetDatabase.LoadMainAssetAtPath(p);
                if (o == null) return Fail(log, "refused: canonical source missing or unresolved: " + p);
                srcObjs.Add(o);
            }

            var reg = LoadRegistry();
            // 2) find or create each copy (an unregistered file at the target path is unexpected: stop)
            var map = new Dictionary<Object, Object>();
            var planned = new List<(string src, string dst, bool exists)>();
            for (int i = 0; i < Sources.Length; i++)
            {
                string srcGuid = AssetDatabase.AssetPathToGUID(Sources[i]);
                var e = reg.entries.FirstOrDefault(x => x.sourceGuid == srcGuid);
                if (e != null)
                {
                    var c = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(e.copyGuid));
                    if (c == null) return Fail(log, "refused: registry names a private copy that no longer resolves: " + e.copyPath + " (" + e.copyGuid + "). Restore it from git/backup or remove its entry deliberately.");
                    if (c.GetType() != srcObjs[i].GetType()) return Fail(log, "refused: private copy type mismatch: " + e.copyPath);
                    map[srcObjs[i]] = c;
                    planned.Add((Sources[i], AssetDatabase.GetAssetPath(c), true));
                    continue;
                }
                string dst = PrivateFolder + "/" + CopyPrefix + Path.GetFileName(Sources[i]);
                if (AssetDatabase.LoadMainAssetAtPath(dst) != null) return Fail(log, "refused: unregistered asset already at " + dst + " (not created by this tool's registry). Move it away first.");
                planned.Add((Sources[i], dst, false));
            }

            // 3) scan the scene before any write: which components reference which source
            var sceneRefs = ScanScene(scene, srcObjs);
            int alreadyPrivate = planned.Count(p => p.exists);
            log.AppendLine("sources " + Sources.Length + ", private copies already registered " + alreadyPrivate + ", scene references to canonical sources " + sceneRefs.Count);
            if (alreadyPrivate == Sources.Length && sceneRefs.Count == 0)
            {
                log.AppendLine("nothing to do: every copy exists and the working scene already uses only private copies (idempotent re-run).");
                log.Append(Verify());
                return log.ToString();
            }

            // 4) scene byte backup, verified, BEFORE any change
            string scenePath = scene.path;
            string full = Path.GetFullPath(scenePath);
            Directory.CreateDirectory(BackupDir);
            string backup = Path.Combine(BackupDir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Path.GetFileName(scenePath));
            File.Copy(full, backup, false);
            string shaScene = Sha(full), shaBackup = Sha(backup);
            if (shaScene != shaBackup) return Fail(log, "refused: backup verification failed (sha mismatch); nothing changed");
            log.AppendLine("scene backup " + backup + " sha256 " + shaBackup + " (verified)");

            // 5) create missing copies
            if (!AssetDatabase.IsValidFolder(PrivateFolder)) AssetDatabase.CreateFolder(Path.GetDirectoryName(PrivateFolder).Replace('\\', '/'), Path.GetFileName(PrivateFolder));
            for (int i = 0; i < Sources.Length; i++)
            {
                if (planned[i].exists) continue;
                if (!AssetDatabase.CopyAsset(Sources[i], planned[i].dst)) return Fail(log, "FAILED: CopyAsset " + Sources[i] + " -> " + planned[i].dst + " (earlier copies stay; re-run resumes)");
                var c = AssetDatabase.LoadMainAssetAtPath(planned[i].dst);
                map[srcObjs[i]] = c;
                reg.entries.Add(new Entry { sourcePath = Sources[i], sourceGuid = AssetDatabase.AssetPathToGUID(Sources[i]), copyPath = planned[i].dst, copyGuid = AssetDatabase.AssetPathToGUID(planned[i].dst), created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") });
                log.AppendLine("  copied " + Sources[i] + " -> " + planned[i].dst);
            }

            // 6) copies point at copies (route -> stages/finale/balance etc.)
            foreach (var kv in map)
            {
                int n = Remap(kv.Value, map, null);
                if (n > 0) { EditorUtility.SetDirty(kv.Value); AssetDatabase.SaveAssetIfDirty(kv.Value); log.AppendLine("  " + kv.Value.name + ": " + n + " internal reference(s) -> private copies"); }
            }

            // 7) working scene -> copies (only this scene), then save only this scene
            int sceneChanges = 0;
            foreach (var go in scene.GetRootGameObjects())
                foreach (var comp in go.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null) continue;
                    int n = Remap(comp, map, null);
                    if (n > 0) { sceneChanges += n; log.AppendLine("  scene: " + PathOf(comp.transform) + " [" + comp.GetType().Name + "] " + n + " reference(s) -> private"); }
                }
            if (sceneChanges > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) return Fail(log, "FAILED: could not save the working scene; restore from " + backup);
            }
            log.AppendLine("scene references rewired: " + sceneChanges + "; scene saved: " + (sceneChanges > 0));

            reg.lastRun = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            reg.lastSceneBackup = backup.Replace('\\', '/');
            reg.lastSceneBackupSha256 = shaBackup;
            SaveRegistry(reg);
            log.Append(Verify());
            return log.ToString();
        }

        // ============================================================================================ verify

        public static string Verify()
        {
            var sb = new StringBuilder("HCD private copies: VERIFY (read-only)\n");
            int fails = 0;
            void C(bool ok, string label) { if (!ok) fails++; sb.AppendLine((ok ? "PASS " : "FAIL ") + label); }
            var reg = LoadRegistry();
            C(reg.entries.Count == Sources.Length, "registry has an entry for each of the " + Sources.Length + " sources (found " + reg.entries.Count + ")");
            var map = new Dictionary<Object, Object>();
            foreach (var e in reg.entries)
            {
                var s = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(e.sourceGuid));
                var c = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(e.copyGuid));
                C(s != null && c != null && s != c, "resolves: " + e.sourcePath + " -> " + AssetDatabase.GUIDToAssetPath(e.copyGuid));
                if (s != null && c != null) map[s] = c;
            }
            // canonical sources never reference a private copy (one-way isolation)
            foreach (var s in map.Keys)
                C(Remap(s, map.ToDictionary(k => k.Key, k => k.Key), map.Values.ToList(), dryRunFindTargets: true) == 0, "canonical " + s.name + " references no private copy");
            // the private route mirrors the canonical order through the map
            var routeSrc = map.Keys.OfType<NormalPathDefinition>().FirstOrDefault();
            if (routeSrc != null && map[routeSrc] is NormalPathDefinition routeCopy)
            {
                bool same = routeCopy.minigames.Count == routeSrc.minigames.Count;
                for (int i = 0; same && i < routeSrc.minigames.Count; i++)
                    same = routeSrc.minigames[i] != null && map.TryGetValue(routeSrc.minigames[i], out var mc) && routeCopy.minigames[i] == mc;
                C(same, "private route order = canonical order through private copies: " + string.Join(", ", routeCopy.minigames.Select(m => m != null ? m.name : "null")));
                C(routeSrc.finale != null && map.TryGetValue(routeSrc.finale, out var fc) && routeCopy.finale == fc, "private route finale = private finale (" + (routeCopy.finale != null ? routeCopy.finale.name : "null") + ")");
                C(routeSrc.balance != null && routeCopy.balance == routeSrc.balance, "private route balance = the SHARED canonical balance (economy is not privately tunable) (" + (routeCopy.balance != null ? routeCopy.balance.name : "null") + ")");
                C(routeCopy.ending == routeSrc.ending, "ending stays the shared canonical ending (" + (routeCopy.ending != null ? routeCopy.ending.name : "null") + ")");
                string problems = routeCopy.Validate();
                C(problems.Length == 0, "private route.Validate() empty" + (problems.Length == 0 ? "" : ": " + problems));
            }
            // the working scene, read from disk only when it is the open scene (never opened by this check)
            var scene = SceneManager.GetActiveScene();
            if (string.Equals(scene.path, Integ004Stabilization.WorkingScene, StringComparison.OrdinalIgnoreCase))
            {
                var refs = ScanScene(scene, map.Keys.ToList());
                C(refs.Count == 0, "working scene references no canonical source (" + refs.Count + ")" + (refs.Count > 0 ? ": " + string.Join("; ", refs.Take(8)) : ""));
                var run = FindFirst<RunStateMachine>(scene);
                C(run != null && routeSrc != null && map.TryGetValue(routeSrc, out var rc) && run.path == rc, "working scene RSM.path = private route (" + (run != null && run.path != null ? run.path.name : "null") + ")");
            }
            else sb.AppendLine("SKIP scene checks: open " + Integ004Stabilization.WorkingScene + " to include them");
            // field-by-field: every difference between copy and source (after mapping references) = an HCD edit
            int diffs = 0;
            foreach (var kv in map)
            {
                var d = Diff(kv.Key, kv.Value, map);
                diffs += d.Count;
                if (d.Count > 0) { sb.AppendLine("EDITED " + kv.Value.name + " differs from " + kv.Key.name + " in " + d.Count + " field(s):"); foreach (var line in d.Take(25)) sb.AppendLine("    " + line); }
            }
            sb.AppendLine("copies identical to their canonical sources (after mapping references): " + (diffs == 0 ? "YES (no HCD edits yet)" : "NO: " + diffs + " field(s) edited (expected after HCD tuning)"));
            sb.AppendLine("RESULT: " + (fails == 0 ? "PASS" : "FAIL") + " (" + fails + " failed)");
            return sb.ToString();
        }

        // ============================================================================================ helpers

        /// <summary>Points every ObjectReference in <paramref name="target"/> that is a key of <paramref name="map"/> to its value.
        /// With dryRunFindTargets, counts references to any object in <paramref name="find"/> instead (no write).</summary>
        static int Remap(Object target, Dictionary<Object, Object> map, List<Object> find, bool dryRunFindTargets = false)
        {
            var so = new SerializedObject(target);
            var it = so.GetIterator();
            int n = 0;
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference || it.propertyPath == "m_Script") continue;
                var v = it.objectReferenceValue;
                if (v == null) continue;
                if (dryRunFindTargets) { if (find != null && find.Contains(v)) n++; continue; }
                if (map.TryGetValue(v, out var to) && to != v) { it.objectReferenceValue = to; n++; }
            }
            if (n > 0 && !dryRunFindTargets) so.ApplyModifiedPropertiesWithoutUndo();
            return n;
        }

        static List<string> ScanScene(Scene scene, List<Object> sources)
        {
            var hits = new List<string>();
            foreach (var go in scene.GetRootGameObjects())
                foreach (var comp in go.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null) continue;
                    var it = new SerializedObject(comp).GetIterator();
                    while (it.Next(true))
                        if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null && sources.Contains(it.objectReferenceValue))
                            hits.Add(PathOf(comp.transform) + " [" + comp.GetType().Name + "]." + it.propertyPath + " = " + it.objectReferenceValue.name);
                }
            return hits;
        }

        /// <summary>Leaf-by-leaf comparison; a reference equal to the source's reference mapped through <paramref name="map"/> is equal.</summary>
        static List<string> Diff(Object src, Object copy, Dictionary<Object, Object> map)
        {
            var a = Leaves(src, map); var b = Leaves(copy, null);
            var outp = new List<string>();
            foreach (var k in a.Keys.Union(b.Keys))
            {
                if (k == "m_Name") continue;
                a.TryGetValue(k, out var va); b.TryGetValue(k, out var vb);
                if (va != vb) outp.Add(k + ": canonical=" + (va ?? "<absent>") + " private=" + (vb ?? "<absent>"));
            }
            return outp;
        }

        static Dictionary<string, string> Leaves(Object o, Dictionary<Object, Object> mapRefs)
        {
            var d = new Dictionary<string, string>();
            var it = new SerializedObject(o).GetIterator();
            bool enter = true;
            while (it.Next(enter))
            {
                // a string is one leaf (not an array of chars); a reference is one leaf (compared by mapped asset, not by its internal file ids)
                enter = it.propertyType != SerializedPropertyType.String && it.propertyType != SerializedPropertyType.ObjectReference;
                if (it.propertyPath == "m_Name" || it.propertyPath.StartsWith("m_Name.")) continue; // copies are renamed on purpose
                string v;
                switch (it.propertyType)
                {
                    case SerializedPropertyType.Integer: v = it.longValue.ToString(); break;
                    case SerializedPropertyType.Boolean: v = it.boolValue.ToString(); break;
                    case SerializedPropertyType.Float: v = it.doubleValue.ToString("R"); break;
                    case SerializedPropertyType.String: v = it.stringValue; break;
                    case SerializedPropertyType.Enum: v = it.enumValueIndex.ToString(); break;
                    case SerializedPropertyType.ArraySize: v = it.intValue.ToString(); break;
                    case SerializedPropertyType.Color: v = it.colorValue.ToString(); break;
                    case SerializedPropertyType.Vector2: v = it.vector2Value.ToString("R"); break;
                    case SerializedPropertyType.Vector3: v = it.vector3Value.ToString("R"); break;
                    case SerializedPropertyType.Vector4: v = it.vector4Value.ToString("R"); break;
                    case SerializedPropertyType.Rect: v = it.rectValue.ToString(); break;
                    case SerializedPropertyType.Bounds: v = it.boundsValue.ToString(); break;
                    case SerializedPropertyType.Quaternion: v = it.quaternionValue.ToString("R"); break;
                    case SerializedPropertyType.LayerMask: v = it.intValue.ToString(); break;
                    case SerializedPropertyType.AnimationCurve: v = CurveString(it.animationCurveValue); break;
                    case SerializedPropertyType.ObjectReference:
                        var r = it.objectReferenceValue;
                        if (r != null && mapRefs != null && mapRefs.TryGetValue(r, out var m)) r = m;
                        v = r == null ? "null" : AssetDatabase.GetAssetPath(r) + "#" + r.name; break;
                    default: continue;
                }
                d[it.propertyPath] = v;
            }
            return d;
        }

        static string CurveString(AnimationCurve c) => c == null ? "null" : string.Join(";", c.keys.Select(k => k.time.ToString("R") + "," + k.value.ToString("R")));

        static Registry LoadRegistry()
        {
            try { return File.Exists(RegistryPath) ? JsonUtility.FromJson<Registry>(File.ReadAllText(RegistryPath)) ?? new Registry() : new Registry(); }
            catch (Exception e) { Debug.LogError("HCD private copies: provenance file unreadable (" + e.Message + "); refusing to guess. Fix or restore " + RegistryPath); throw; }
        }

        static void SaveRegistry(Registry reg)
        {
            File.WriteAllText(RegistryPath, JsonUtility.ToJson(reg, true));
            AssetDatabase.ImportAsset(RegistryPath);
        }

        static string Sha(string file) { using (var s = SHA256.Create()) using (var f = File.OpenRead(file)) return BitConverter.ToString(s.ComputeHash(f)).Replace("-", "").ToLowerInvariant(); }

        static T FindFirst<T>(Scene scene) where T : Component
        {
            foreach (var go in scene.GetRootGameObjects()) { var c = go.GetComponentInChildren<T>(true); if (c != null) return c; }
            return null;
        }

        static string PathOf(Transform t) { string p = t.name; while (t.parent != null) { t = t.parent; p = t.name + "/" + p; } return p; }

        static string Fail(StringBuilder log, string msg) { log.AppendLine(msg); return log.ToString(); }
    }
}
