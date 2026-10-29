using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Records every smoke check of one run, so a single run reports all of them instead of stopping at the first
    /// failure. Statuses: PASS, FAIL, INFO (observed, no expectation), NA (not applicable, with a reason) and NOT-RUN
    /// (planned but never reached, e.g. after a P0 failure). Anything other than PASS/INFO/NA fails the test.
    /// Output lines ("SMOKE id STATUS severity detail") are read by DeathDebt.Editor.SmokeTestRunner.
    /// </summary>
    public sealed class SmokeLedger : IDisposable
    {
        readonly List<(string id, string severity, string what)> planned = new List<(string, string, string)>();
        readonly Dictionary<string, (string status, string detail)> results = new Dictionary<string, (string, string)>();
        readonly List<string> errors = new List<string>();

        public int Exceptions => errors.Count;

        public SmokeLedger(params (string id, string severity, string what)[] checks)
        {
            planned.AddRange(checks);
            Application.logMessageReceived += OnLog;
        }

        public void Dispose() => Application.logMessageReceived -= OnLog;

        void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors.Add(message);
        }

        public bool Check(string id, bool ok, string detail)
        {
            Record(id, ok ? "PASS" : "FAIL", detail);
            return ok;
        }

        public void Info(string id, string detail) => Record(id, "INFO", detail);

        public void NotApplicable(string id, string reason) => Record(id, "NA", reason);

        void Record(string id, string status, string detail)
        {
            if (planned.All(p => p.id != id)) throw new ArgumentException($"Smoke check {id} is not in the plan");
            // A check that runs more than once keeps its first failure.
            if (results.TryGetValue(id, out var prior) && prior.status == "FAIL") return;
            results[id] = (status, detail);
        }

        public bool Failed(string id) => results.TryGetValue(id, out var r) && r.status == "FAIL";

        /// <summary>Writes one line per planned check plus a summary, then fails the test if any check failed or never ran.</summary>
        public bool Finished { get; private set; }

        public void Finish()
        {
            if (Finished) return;
            Finished = true;
            Dispose();
            var bad = new List<string>();
            foreach (var (id, severity, what) in planned)
            {
                var (status, detail) = results.TryGetValue(id, out var r) ? r : ("NOT-RUN", "not reached");
                TestContext.WriteLine($"SMOKE {id} {status} {severity} {what} | {detail}");
                if (status == "FAIL" || status == "NOT-RUN") bad.Add($"{id} {status} ({severity}): {what} | {detail}");
            }
            foreach (var e in errors) TestContext.WriteLine("SMOKE-EXCEPTION " + e.Split('\n')[0]);
            int Count(string s) => planned.Count(p => (results.TryGetValue(p.id, out var r) ? r.status : "NOT-RUN") == s);
            TestContext.WriteLine($"SMOKE-SUMMARY pass={Count("PASS")} fail={Count("FAIL")} info={Count("INFO")} na={Count("NA")} notrun={Count("NOT-RUN")} exceptions={errors.Count}");
            if (bad.Count > 0) Assert.Fail("Smoke checks failed:\n" + string.Join("\n", bad));
        }
    }
}
