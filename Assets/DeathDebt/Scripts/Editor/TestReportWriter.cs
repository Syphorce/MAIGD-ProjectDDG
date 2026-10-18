using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Writes a plain-text summary of every Test Runner run to a per-machine folder
    /// (EditorPrefs "DeathDebt.TestReportDir"). Unset = no files written. Re-registers after
    /// domain reloads, so PlayMode runs are reported too. Reports never go into the repo.
    /// </summary>
    [InitializeOnLoad]
    public static class TestReportWriter
    {
        public const string DirPrefKey = "DeathDebt.TestReportDir";
        const string NamePrefKey = "DeathDebt.TestReportName";

        static TestReportWriter()
        {
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            api.RegisterCallbacks(new Callbacks());
        }

        /// <summary>Runs a test mode and names its report; the summary lands in the configured folder.</summary>
        public static void Run(TestMode mode, string assemblyName, string reportName, params string[] testNames)
        {
            EditorPrefs.SetString(NamePrefKey, reportName);
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            var filter = new Filter { testMode = mode, assemblyNames = new[] { assemblyName } };
            if (testNames != null && testNames.Length > 0) filter.testNames = testNames;
            api.Execute(new ExecutionSettings(filter));
            // An unfocused Editor may not tick on its own; nudge it so the run actually starts.
            EditorApplication.QueuePlayerLoopUpdate();
        }

        [MenuItem("Death Debt/Tests/Run EditMode Tests")]
        static void RunEditMode() => Run(TestMode.EditMode, "DeathDebt.Tests.EditMode", "EditMode");

        [MenuItem("Death Debt/Tests/Run PlayMode Tests")]
        static void RunPlayMode() => Run(TestMode.PlayMode, "DeathDebt.Tests.PlayMode", "PlayMode");

        class Callbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                string dir = EditorPrefs.GetString(DirPrefKey, "");
                string name = EditorPrefs.GetString(NamePrefKey, "TestRun");
                var sb = new StringBuilder();
                sb.AppendLine($"Run: {System.DateTime.Now:s} name={name} status={result.TestStatus} pass={result.PassCount} fail={result.FailCount} skip={result.SkipCount} inconclusive={result.InconclusiveCount} duration={result.Duration:F2}s");
                Append(result, sb);
                Debug.Log($"[DeathDebt tests] {name}: {result.TestStatus} pass={result.PassCount} fail={result.FailCount}");
                if (string.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, $"{name}.txt"), sb.ToString());
            }

            static void Append(ITestResultAdaptor r, StringBuilder sb)
            {
                if (!r.HasChildren)
                {
                    string status = r.TestStatus == TestStatus.Passed ? "PASS" : r.TestStatus.ToString().ToUpperInvariant();
                    sb.AppendLine($"{status} {r.FullName} ({r.Duration:F2}s)");
                    if (!string.IsNullOrEmpty(r.Message)) sb.AppendLine("    " + r.Message.Trim().Replace("\n", "\n    "));
                    return;
                }
                foreach (var child in r.Children) Append(child, sb);
            }
        }
    }
}
