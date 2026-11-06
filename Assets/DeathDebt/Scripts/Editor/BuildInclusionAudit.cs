using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// ART-03 closure: build-inclusion/reference validation. Walks every asset the given scenes depend on and checks that each
    /// MonoBehaviour script they reference (a) still resolves to a script asset and (b) lives in an assembly that is actually
    /// compiled into the requested player flavor (asmdef <c>includePlatforms</c> / <c>defineConstraints</c>, evaluated against the
    /// flavor's defines). A scene component whose assembly is excluded from a release player loads as "referenced script is missing"
    /// at runtime (the ART-03 D1 defect); <see cref="ReleaseBuilder"/> refuses a non-development build with findings.
    /// </summary>
    public static class BuildInclusionAudit
    {
        static readonly Regex ScriptRef = new Regex(@"m_Script: \{fileID: 11500000, guid: ([0-9a-f]{32}), type: 3\}", RegexOptions.Compiled);

        /// <summary>Findings for <paramref name="scenes"/> in a release (<paramref name="development"/> false) or development player; empty = OK.</summary>
        public static List<string> Audit(IEnumerable<string> scenes, bool development, StringWriter report = null)
        {
            var findings = new List<string>();
            var defines = new HashSet<string> { "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" };
            if (development) defines.Add("DEVELOPMENT_BUILD");
            var scriptsChecked = new HashSet<string>();
            var asmCache = new Dictionary<string, string>();

            foreach (var dep in AssetDatabase.GetDependencies(new List<string>(scenes).ToArray(), true))
            {
                string ext = Path.GetExtension(dep).ToLowerInvariant();
                if (ext == ".unity" || ext == ".prefab" || ext == ".asset")
                {
                    string text;
                    try { text = File.ReadAllText(dep); } catch { continue; }
                    if (!text.StartsWith("%YAML")) continue; // binary assets carry no text refs
                    foreach (Match m in ScriptRef.Matches(text))
                    {
                        string guid = m.Groups[1].Value;
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        if (string.IsNullOrEmpty(path))
                            findings.Add($"{dep}: MonoBehaviour references script guid {guid} that no longer exists (missing script)");
                        else CheckScript(path, defines, development, scriptsChecked, asmCache, findings, report, dep);
                    }
                }
                else if (ext == ".cs") CheckScript(dep, defines, development, scriptsChecked, asmCache, findings, report, null);
            }
            report?.WriteLine($"Audit ({(development ? "development" : "release")} flavor): {scriptsChecked.Count} scripts checked, {findings.Count} finding(s).");
            return findings;
        }

        static void CheckScript(string path, HashSet<string> defines, bool development, HashSet<string> done, Dictionary<string, string> asmCache,
            List<string> findings, StringWriter report, string referencedBy)
        {
            if (!done.Add(path)) return;
            if (path.StartsWith("Packages/") || path.Contains("/Editor/")) { report?.WriteLine($"  skip (package/editor folder) {path}"); return; }
            string asmdef = CompilationPipeline.GetAssemblyDefinitionFilePathFromScriptPath(path);
            if (string.IsNullOrEmpty(asmdef)) { report?.WriteLine($"  ok   {path} (Assembly-CSharp)"); return; }
            if (!asmCache.TryGetValue(asmdef, out string problem))
            {
                problem = Evaluate(asmdef, defines);
                asmCache[asmdef] = problem;
                report?.WriteLine($"  asm  {asmdef} -> {(problem.Length == 0 ? "included" : "EXCLUDED: " + problem)}");
            }
            if (problem.Length > 0)
                findings.Add($"{path}{(referencedBy != null ? " (referenced by " + referencedBy + ")" : "")}: assembly {Path.GetFileNameWithoutExtension(asmdef)} is not built into this player ({problem})");
        }

        /// <summary>Empty when the asmdef is compiled for a Windows standalone player with <paramref name="defines"/>.</summary>
        static string Evaluate(string asmdefPath, HashSet<string> defines)
        {
            var def = JsonUtility.FromJson<AsmdefJson>(File.ReadAllText(asmdefPath));
            if (def.includePlatforms != null && def.includePlatforms.Length > 0 && Array.IndexOf(def.includePlatforms, "WindowsStandalone64") < 0)
                return "includePlatforms " + string.Join(",", def.includePlatforms);
            if (def.excludePlatforms != null && Array.IndexOf(def.excludePlatforms, "WindowsStandalone64") >= 0)
                return "excludePlatforms WindowsStandalone64";
            if (def.defineConstraints != null)
                foreach (var c in def.defineConstraints)
                    if (!EvalConstraint(c, defines)) return "defineConstraint '" + c + "' is false";
            return "";
        }

        /// <summary>Mini evaluator for asmdef constraints: terms joined by || and &amp;&amp;, '!' negation (no parentheses; unknown symbols are false).</summary>
        public static bool EvalConstraint(string expr, HashSet<string> defines)
        {
            foreach (var orPart in expr.Split(new[] { "||" }, StringSplitOptions.None))
            {
                bool all = true;
                foreach (var t in orPart.Split(new[] { "&&" }, StringSplitOptions.None))
                {
                    string term = t.Trim();
                    bool neg = term.StartsWith("!");
                    if (neg) term = term.Substring(1).Trim();
                    bool v = defines.Contains(term);
                    if (neg) v = !v;
                    if (!v) { all = false; break; }
                }
                if (all) return true;
            }
            return false;
        }

        [Serializable]
        class AsmdefJson
        {
            public string[] includePlatforms;
            public string[] excludePlatforms;
            public string[] defineConstraints;
        }
    }
}
