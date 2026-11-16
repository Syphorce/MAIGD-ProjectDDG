using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DeathDebt.Core.Economy;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Tests.Integ003
{
    /// <summary>
    /// TNC-INTEG-003 E8 — HCD ruling R3 (2026-11-15): proves, in pure logic and WITHOUT changing the economy, whether
    /// persistent progression across several ORDINARY runs of the integration route can reach finale eligibility
    /// (debt 0 → FinalUnlocked → the finale is offered after the victory bank).
    /// <para>Real Core rules: one <see cref="MemoryProfileStore"/> persists across runs; every run reloads it through a new
    /// <see cref="ProfileService"/>, a new <see cref="EconomyService"/> and a new <see cref="RunSession"/> (as a relaunch would).
    /// Every value is read from the route's assets the integration scene uses (payouts, penalties, balance asset incl. the
    /// multi-purchase flag, the scene's card pool prices, the scene's Contract rotation + the Contract JSON records, the scene's
    /// race ruleset multiplier). Nothing is written: the economy-constant check hashes every source file before and after.</para>
    /// Strategies (every stage succeeds; no deaths, no failures, no heals, no shop):
    /// S1 bank everything, never repay; S2 repay all carried cash at every intermission (race payout banked);
    /// S3 = S2 + every offered Contract accepted and earned + the race sphere bonus earned (HCD R2: exclusive, never stacked);
    /// S4 buy the most expensive pool card at every intermission, then repay the rest (when the rules allow).
    /// METRIC lines go to the test output (TestReportWriter copies them to the summary).
    /// </summary>
    public class FinaleProgressionTests
    {
        const string RoutePath = "Assets/DeathDebt/Integration/Data/INTEG003_Path_FullRoute_TEMP.asset";
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_INTEG003_FullPath_Candidate.unity";
        const string ContractJsonFolder = "Assets/DeathDebt/Resources/MinigameContracts";
        const int RunCap = 200;                 // runs simulated per strategy before giving up
        const double WatchdogSeconds = 30;      // QA-003 internal watchdog per test (expected total < 5 s)
        const int TimeoutMs = 60000;

        public enum Strategy { S1, S2, S3, S4 }

        static readonly Strategy[] All = { Strategy.S1, Strategy.S2, Strategy.S3, Strategy.S4 };

        // ---------------- route data (read-only) ----------------

        sealed class Stage
        {
            public string Name = "";
            public string AssetPath = "";
            public ObjectiveType Type;
            public bool External;
            public MinigameTerms Terms;
            /// <summary>Contract the scene's host would offer here ("" = none), and its reward multiplier.</summary>
            public string ContractId = "";
            public decimal ContractMultiplier = 1m;
            public string ContractNote = "";
        }

        sealed class Route
        {
            public NormalPathDefinition Path;
            public readonly List<Stage> Stages = new List<Stage>();
            public EconomyConfig Config;
            public RunBalance Balance;
            public bool HasFinale;
            public string CardId = "";
            public long CardPrice;
            public long MinCardPrice;
            public decimal RaceBonusMultiplier = 1m;
            public string RaceRulesetPath = "";
            public readonly List<string> SourceFiles = new List<string>();
            public readonly List<UnityEngine.Object> Assets = new List<UnityEngine.Object>();
            public List<MinigameTerms> Terms() { return Stages.Select(s => s.Terms).ToList(); }
        }

        sealed class Result
        {
            public Strategy Strategy;
            public int RunsToEligibility = -1;
            public int RunsSimulated;
            public long FirstRunReduction;
            public long WalletAtEligibility;
            public long LuckGained;
            public int CardsBought;
            public bool Reached { get { return RunsToEligibility > 0; } }
            public string Runs { get { return Reached ? RunsToEligibility.ToString() : "unreached(>" + RunCap + ")"; } }
        }

        sealed class Watchdog
        {
            readonly Stopwatch sw = Stopwatch.StartNew();
            readonly string test;
            public Watchdog(string test) { this.test = test; }
            public double Seconds { get { return sw.Elapsed.TotalSeconds; } }
            public void Check(string where)
            {
                if (sw.Elapsed.TotalSeconds <= WatchdogSeconds) return;
                TestContext.WriteLine($"TIMEOUT {test} after {sw.Elapsed.TotalSeconds:0.0} s at {where} (watchdog {WatchdogSeconds} s)");
                Assert.Fail($"TIMEOUT {test} at {where}");
            }
        }

        static Route route;
        static string snapshotBefore;

        [OneTimeSetUp]
        public void LoadRoute()
        {
            route = LoadRouteFromAssets();
            snapshotBefore = Snapshot(route);
        }

        // ---------------- tests ----------------

        [Test, Timeout(TimeoutMs)]
        public void R3_RouteValues_AreReadFromTheIntegrationAssets()
        {
            Assert.AreEqual(5, route.Stages.Count, "the INTEG-003 route has five ordinary stages");
            Assert.IsTrue(route.HasFinale, "the route has a finale (finale eligibility is meaningless without one)");
            Assert.IsTrue(route.Stages.All(s => s.Terms.Payout > 0), "every stage pays something on success");
            Assert.IsTrue(route.Stages[route.Stages.Count - 1].External, "the last stage is the external race stage");
            Assert.AreEqual((decimal)route.Path.balance.deductionRate, route.Config.DeductionRate, "deduction rate comes from the balance asset");
            Assert.AreEqual(route.Path.balance.intermissionMultiPurchase, route.Balance.IntermissionMultiPurchase, "multi-purchase flag comes from the balance asset");
            var sb = new StringBuilder("METRIC r3_route");
            for (int i = 0; i < route.Stages.Count; i++)
            {
                var s = route.Stages[i];
                sb.Append($" | {i + 1}:{s.Name} {s.Type}{(s.External ? " external" : "")} payout={s.Terms.Payout} penalty={s.Terms.Penalty}/{s.Terms.FinancialPenalty}" +
                          $" contract={(s.ContractId.Length > 0 ? s.ContractId + " x" + s.ContractMultiplier : "none")}{(s.ContractNote.Length > 0 ? " (" + s.ContractNote + ")" : "")}");
            }
            TestContext.WriteLine(sb.ToString());
            TestContext.WriteLine($"METRIC r3_balance startDebt={ProfileData.StartingDebt} deductionRate={route.Config.DeductionRate} luckPerDollar={route.Config.LuckPerDollarRepaid} " +
                                  $"multiPurchase={route.Balance.IntermissionMultiPurchase} healPrice={route.Balance.HealPrice} card={route.CardId}@{route.CardPrice} (min {route.MinCardPrice}) " +
                                  $"raceBonus=x{route.RaceBonusMultiplier} ({route.RaceRulesetPath}) finale={(route.Path.finale != null ? route.Path.finale.name : "none")}");
        }

        [Test, Timeout(TimeoutMs)] public void R3_S1_BankEverything_NeverRepay() { RunStrategy(Strategy.S1); }
        [Test, Timeout(TimeoutMs)] public void R3_S2_RepayAllCarriedCash_EveryIntermission() { RunStrategy(Strategy.S2); }
        [Test, Timeout(TimeoutMs)] public void R3_S3_RepayAll_PlusContractAndRaceBonus() { RunStrategy(Strategy.S3); }
        [Test, Timeout(TimeoutMs)] public void R3_S4_OneCardPerIntermission_ThenRepay() { RunStrategy(Strategy.S4); }

        /// <summary>(a) eligibility is reachable in finite ordinary runs for at least S2; if no strategy reaches it, this FAILS (HCD finding).</summary>
        [Test, Timeout(TimeoutMs)]
        public void R3_FinaleEligibility_IsReachable_ByPersistentProgression()
        {
            var wd = new Watchdog(nameof(R3_FinaleEligibility_IsReachable_ByPersistentProgression));
            var results = All.Select(s => Simulate(route, s, wd)).ToList();
            TestContext.WriteLine("METRIC runs_to_finale " + string.Join(" ", results.Select(r => r.Strategy + "=" + r.Runs)) + $" cap={RunCap}");
            TestContext.WriteLine("METRIC per_run_debt_reduction " + string.Join(" ", results.Select(r => r.Strategy + "=" + r.FirstRunReduction)) +
                                  $" startDebt={ProfileData.StartingDebt}");
            TestContext.WriteLine($"METRIC r3_elapsed_seconds {wd.Seconds:0.000}");
            TestContext.WriteLine(ScriptedBasis);
            if (results.All(r => !r.Reached))
                Assert.Fail($"HCD FINDING (R3): finale eligibility (debt 0 -> FinalUnlocked) is NOT reachable within {RunCap} ordinary successful runs " +
                            "under ANY modelled strategy with the route's current economy values.");
            var s2 = results.First(r => r.Strategy == Strategy.S2);
            Assert.IsTrue(s2.Reached, $"HCD FINDING (R3): strategy S2 (repay all carried cash every intermission) does not reach finale eligibility within {RunCap} runs " +
                                      $"(per-run debt reduction {s2.FirstRunReduction}).");
        }

        /// <summary>(d) the proof reads economy values only: every source file and every asset's dirty flag is unchanged after all simulations.</summary>
        [Test, Timeout(TimeoutMs)]
        public void R3_NoEconomyValueIsChanged_ByTheProof()
        {
            var wd = new Watchdog(nameof(R3_NoEconomyValueIsChanged_ByTheProof));
            foreach (var s in All) Simulate(route, s, wd);
            string after = Snapshot(route);
            Assert.AreEqual(snapshotBefore, after, "an economy source value, asset file or dirty flag changed during the proof");
            Assert.AreEqual(1000000L, ProfileData.StartingDebt, "starting debt is the APPROVED GDD 8.4 value");
            TestContext.WriteLine($"METRIC r3_sources_unchanged files={route.SourceFiles.Count} assets={route.Assets.Count}");
        }

        // ---------------- strategy run ----------------

        static void RunStrategy(Strategy s)
        {
            var wd = new Watchdog("R3_" + s);
            var r = Simulate(route, s, wd);
            long predicted = PredictedPerRunReduction(route, s);
            // The run that clears the debt is capped at the remaining debt; the comparison applies when run 1 does not clear it.
            if (predicted < ProfileData.StartingDebt)
                Assert.AreEqual(predicted, r.FirstRunReduction, $"{s}: simulated per-run debt reduction must match the closed-form allocation");
            int predictedRuns = predicted > 0 ? (int)Math.Min(int.MaxValue, (ProfileData.StartingDebt + predicted - 1) / predicted) : -1;
            if (predictedRuns > 0 && predictedRuns <= RunCap)
                Assert.AreEqual(predictedRuns, r.RunsToEligibility, $"{s}: runs to eligibility must equal ceil(startDebt / per-run reduction)");
            else
                Assert.IsFalse(r.Reached, $"{s}: the closed form says unreachable within {RunCap} runs");
            if (r.Reached)
                Assert.AreEqual(r.RunsToEligibility + 1, r.RunsSimulated, $"{s}: one persistence run after eligibility must have been simulated");
            TestContext.WriteLine($"METRIC runs_to_finale {s}={r.Runs} per_run_reduction={r.FirstRunReduction} predicted_runs={(predictedRuns > 0 ? predictedRuns.ToString() : "inf")} " +
                                  $"wallet_at_eligibility={r.WalletAtEligibility} luck_gained={r.LuckGained} cards_bought={r.CardsBought} elapsed_s={wd.Seconds:0.000} basis=scripted-model");
            TestContext.WriteLine(ScriptedBasis);
        }

        /// <summary>Review E8: the summary keeps only METRIC lines, so the scripted (modelled, not played) basis is stated in one.</summary>
        const string ScriptedBasis = "METRIC r3_basis SCRIPTED MODEL (not played): Core RunSession/EconomyService only, no Play Mode; every stage scripted as success; " +
                                     "no deaths, failures, heals, shop or chests; S3 scripts every offered Contract and the race sphere bonus as earned; S4 scripts the priciest pool card every intermission";

        /// <summary>
        /// N consecutive successful normal runs over one persisted profile. Checks (b) debt never increases (per transaction
        /// and per run), (c) FinalUnlocked == (debt == 0) after every money change, persists across reload, and the finale is
        /// offered after the bank exactly when unlocked. After eligibility one more run proves persistence, then it stops.
        /// </summary>
        static Result Simulate(Route d, Strategy s, Watchdog wd)
        {
            var store = new MemoryProfileStore();
            var res = new Result { Strategy = s };
            bool everUnlocked = false;
            for (int run = 1; run <= RunCap + 1; run++)
            {
                if (run == RunCap + 1 && !everUnlocked) break;
                wd.Check($"{s} run {run}");
                var profile = new ProfileService(store) { RetryDelay = null };
                var load = profile.Load();
                if (run == 1)
                {
                    Assert.AreEqual(ProfileLoadOutcome.NewProfile, load.Outcome, $"{s}: run 1 starts from a fresh profile");
                    Assert.AreEqual(ProfileData.StartingDebt, profile.Debt, $"{s}: fresh profile starts at the approved debt");
                }
                else Assert.AreEqual(ProfileLoadOutcome.Loaded, load.Outcome, $"{s} run {run}: the profile is reloaded from the store");
                Assert.AreEqual(everUnlocked, profile.FinalUnlocked, $"{s} run {run}: (c) FinalUnlocked must persist across the reload and never appear early");

                var eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), d.Config);
                var mods = eco.GetRunStartModifiers();
                Assert.AreEqual(0L, mods.StarterCash,$"{s}: no shop purchases are modelled, so no starter cash");
                var session = new RunSession(eco, d.Config, d.Balance, d.Terms(), $"r3-{s}-{run:D3}", mods.PermanentLuck, d.HasFinale);
                long debtAtStart = eco.Debt;
                Assert.IsTrue(session.Start().IsApplied, $"{s} run {run}: start");
                Assert.AreEqual(d.Balance.IntermissionMultiPurchase, session.MultiPurchase, $"{s}: the route's multi-purchase flag is in force");

                for (int i = 0; i < d.Stages.Count; i++)
                {
                    var st = d.Stages[i];
                    Assert.IsTrue(session.BeginLive(), $"{s} run {run} stage {i + 1}: BeginLive");
                    ContractOutcome outcome;
                    decimal mult;
                    Bonus(d, st, s, out outcome, out mult);
                    long debtPre = eco.Debt;
                    var r = session.ResolveObjective(true, 100, 100, outcome, mult);
                    Assert.IsNotNull(r, $"{s} run {run} stage {i + 1}: resolve");
                    Assert.IsFalse(r.Pending, "memory store never fails a save");
                    Assert.AreEqual(Gross(d, st, s), r.Payout, $"{s} stage {i + 1}: gross payout");
                    CheckLedger(eco, debtPre, $"{s} run {run} stage {i + 1} payout");
                    session.CompleteResolve(100);
                    if (session.Phase == RunPhase.Intermission)
                    {
                        Intermission(session, eco, d, s, res, $"{s} run {run} intermission {i + 1}");
                        Assert.IsTrue(session.ContinueToNext(), $"{s} run {run} intermission {i + 1}: continue");
                    }
                }

                Assert.AreEqual(RunOutcome.NormalPathVictory, session.Outcome, $"{s} run {run}: the run ends in the victory bank");
                Assert.LessOrEqual(eco.Debt, debtAtStart, $"{s} run {run}: (b) debt never increases on a successful run");
                bool unlocked = eco.FinalUnlocked;
                Assert.AreEqual(eco.Debt == 0, unlocked, $"{s} run {run}: (c) FinalUnlocked exactly when debt is 0");
                Assert.AreEqual(d.HasFinale && unlocked, session.FinaleOffered, $"{s} run {run}: the finale is offered after the bank exactly when FinalUnlocked");
                if (session.FinaleOffered) Assert.IsTrue(session.DeclineFinale(), "declining the finale moves nothing");

                if (run == 1) res.FirstRunReduction = debtAtStart - eco.Debt;
                res.RunsSimulated = run;
                if (everUnlocked)
                {
                    Assert.AreEqual(0L, eco.Debt,$"{s}: after eligibility debt stays 0");
                    Assert.IsTrue(unlocked, $"{s}: after eligibility FinalUnlocked stays set");
                    break; // persistence run done
                }
                if (unlocked)
                {
                    res.RunsToEligibility = run;
                    res.WalletAtEligibility = eco.Wallet;
                    everUnlocked = true;
                }
            }
            return res;
        }

        static void Intermission(RunSession session, EconomyService eco, Route d, Strategy s, Result res, string where)
        {
            switch (s)
            {
                case Strategy.S1:
                    break;
                case Strategy.S2:
                case Strategy.S3:
                    RepayAll(session, eco, res, where);
                    break;
                case Strategy.S4:
                    if (session.CanBuy(d.CardId, d.CardPrice))
                    {
                        long debtPre = eco.Debt;
                        Assert.IsTrue(session.Buy(d.CardId, d.CardPrice).IsApplied, where + ": buy card");
                        CheckLedger(eco, debtPre, where + " buy");
                        res.CardsBought++;
                    }
                    RepayAll(session, eco, res, where);
                    break;
            }
            // Approved one-choice rule (flag OFF): Continue needs a primary choice; SAVE moves nothing.
            if (!session.CanContinue) Assert.IsTrue(session.Save().IsApplied, where + ": save");
        }

        static void RepayAll(RunSession session, EconomyService eco, Result res, string where)
        {
            if (!session.CanRepay) return;
            long debtPre = eco.Debt;
            var r = session.Repay(session.CarriedCash);
            Assert.IsTrue(r.IsApplied, where + ": repay");
            res.LuckGained += r.LuckGained;
            CheckLedger(eco, debtPre, where + " repay");
            Assert.IsTrue(eco.CarriedCash == 0 || eco.Debt == 0, where + ": repay-all leaves no cash unless the debt is cleared");
        }

        static void CheckLedger(EconomyService eco, long debtBefore, string where)
        {
            Assert.LessOrEqual(eco.Debt, debtBefore, where + ": (b) debt never increases");
            Assert.GreaterOrEqual(eco.Debt, 0L, where + ": debt never negative");
            Assert.AreEqual(eco.Debt == 0, eco.FinalUnlocked, where + ": (c) FinalUnlocked flips exactly when debt reaches 0");
        }

        /// <summary>The frozen Contract/race-bonus terms the resolve would use (S3 only; others never earn a bonus).</summary>
        static void Bonus(Route d, Stage st, Strategy s, out ContractOutcome outcome, out decimal mult)
        {
            outcome = ContractOutcome.NotOffered;
            mult = 1m;
            if (s != Strategy.S3) return;
            if (st.ContractId.Length > 0) { outcome = ContractOutcome.Earned; mult = st.ContractMultiplier; }
            if (st.External)
            {
                // HCD R2: the race bonus and a confirmed Contract are mutually exclusive (default approved policy).
                var t = ExternalObjectiveEvaluator.DecidePayout(RaceBonusContractPolicies.Default, true, outcome, mult, true, d.RaceBonusMultiplier);
                outcome = t.Outcome;
                mult = t.Multiplier;
            }
        }

        static long Gross(Route d, Stage st, Strategy s)
        {
            ContractOutcome o;
            decimal m;
            Bonus(d, st, s, out o, out m);
            return MinigameContractReward.Total(st.Terms.Payout, o, m);
        }

        /// <summary>
        /// Closed form of one successful run's debt reduction (independent of RunSession): for each stage gross G, the
        /// automatic deduction floor(G x rate) goes to debt and the rest to carried cash; at each intermission (after every
        /// stage but the last) the strategy repays carried cash; whatever is carried after the last stage is banked.
        /// </summary>
        static long PredictedPerRunReduction(Route d, Strategy s)
        {
            decimal rate = d.Config.DeductionRate;
            long carried = 0, reduction = 0;
            int n = d.Stages.Count;
            for (int i = 0; i < n; i++)
            {
                long g = Gross(d, d.Stages[i], s);
                long ded = (long)decimal.Floor(g * rate);
                reduction += ded;
                carried += g - ded;
                if (i == n - 1) break; // last stage: victory bank, no intermission
                switch (s)
                {
                    case Strategy.S1: break;
                    case Strategy.S2:
                    case Strategy.S3: reduction += carried; carried = 0; break;
                    case Strategy.S4:
                        if (d.CardPrice > 0 && carried >= d.CardPrice)
                        {
                            carried -= d.CardPrice;
                            if (d.Balance.IntermissionMultiPurchase) { reduction += carried; carried = 0; } // one-choice rule: the buy was the choice
                        }
                        else { reduction += carried; carried = 0; }
                        break;
                }
            }
            return reduction;
        }

        // ---------------- loading (read-only) ----------------

        static string ProjectRoot { get { return Directory.GetParent(Application.dataPath).FullName; } }

        static Route LoadRouteFromAssets()
        {
            var d = new Route();
            d.Path = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(RoutePath);
            Assert.IsNotNull(d.Path, "route asset " + RoutePath);
            Assert.IsNotNull(d.Path.balance, "route balance asset");
            d.Config = d.Path.balance.ToEconomyConfig(); // exactly what RunStateMachine.ApplySource uses
            d.Balance = d.Path.balance.ToRunBalance();
            d.HasFinale = d.Path.finale != null;
            AddSource(d, d.Path);
            AddSource(d, d.Path.balance);
            if (d.Path.finale != null) AddSource(d, d.Path.finale);

            string scene = File.ReadAllText(Path.Combine(ProjectRoot, ScenePath)).Replace("\r\n", "\n");
            d.SourceFiles.Add(ScenePath);

            // The scene's RunStateMachine plays this route.
            string rsm = ComponentBlock(scene, "RunStateMachine");
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(RoutePath), RefGuid(rsm, "path"), "the integration scene's RunStateMachine.path is the route asset");

            // Contracts: the scene host's rotation + the packaged JSON records (MinigameContractHost.Pick / OnIntro rules).
            string host = ComponentBlock(scene, "MinigameContractHost");
            var rotation = ListField(host, "offeredIdsByMinigame");
            bool offersEnabled = Scalar(host, "offersEnabled") == "1";
            bool hostHasPlayer = RefFileId(host, "player") != "0";
            var report = MinigameContractCatalog.LoadFromResources();
            var catalog = report.Loaded.ToDictionary(c => c.Definition.Id, c => c);
            foreach (var f in Directory.GetFiles(Path.Combine(ProjectRoot, ContractJsonFolder), "*.json").OrderBy(x => x, StringComparer.Ordinal))
                d.SourceFiles.Add(ContractJsonFolder + "/" + Path.GetFileName(f));

            for (int i = 0; i < d.Path.minigames.Count; i++)
            {
                var level = d.Path.minigames[i];
                if (level == null) continue; // RunStateMachine skips null entries too
                AddSource(d, level);
                var spec = level.ToObjectiveSpec();
                int index = d.Stages.Count;
                var st = new Stage
                {
                    Name = level.displayName,
                    AssetPath = AssetDatabase.GetAssetPath(level),
                    Type = spec.type,
                    External = !string.IsNullOrEmpty(level.externalRulesetId),
                    Terms = level.ToMinigameTerms(),
                };
                string id = offersEnabled && index < rotation.Count ? rotation[index] : "";
                LoadedContract c;
                if (string.IsNullOrEmpty(id)) st.ContractNote = "";
                else if (!catalog.TryGetValue(id, out c)) st.ContractNote = id + " not in catalog";
                else if (c.HasModifier && !hostHasPlayer) st.ContractNote = id + " needs the host player reference";
                else if (!new MinigameContractTracker(c.Definition).Offer(spec.type.ToString(), false)) st.ContractNote = id + " excluded for " + spec.type;
                else if (c.HasTimeScale && !ContractTimeScaler.Plan(spec, c.TimeFactor).Eligible) st.ContractNote = id + " time-scale ineligible: " + ContractTimeScaler.Plan(spec, c.TimeFactor).Reason;
                else { st.ContractId = id; st.ContractMultiplier = c.Definition.RewardMultiplier; }
                d.Stages.Add(st);
            }

            // Cards: the scene's CardSelectionController pool (the intermission offers are drawn from it).
            string cards = ComponentBlock(scene, "CardSelectionController");
            var prices = new List<CardDefinition>();
            foreach (var item in ListField(cards, "pool"))
            {
                var g = Regex.Match(item, "guid: ([0-9a-f]{32})");
                if (!g.Success) continue;
                var card = AssetDatabase.LoadAssetAtPath<CardDefinition>(AssetDatabase.GUIDToAssetPath(g.Groups[1].Value));
                if (card == null) continue;
                AddSource(d, card);
                prices.Add(card);
            }
            Assert.IsNotEmpty(prices, "the scene's card pool has priced cards");
            var priciest = prices.OrderByDescending(c => c.price).ThenBy(c => c.id, StringComparer.Ordinal).First();
            d.CardId = priciest.id;
            d.CardPrice = priciest.price;
            d.MinCardPrice = prices.Min(c => c.price);

            // Race sphere bonus: the scene's CourseRun ruleset (CourseRuleset.BonusMultiplierDecimal: values below 1 count as 1).
            string course = ComponentBlock(scene, "CourseRun");
            string rulesetGuid = RefGuid(course, "ruleset");
            Assert.IsFalse(string.IsNullOrEmpty(rulesetGuid), "the scene's CourseRun has a ruleset");
            d.RaceRulesetPath = AssetDatabase.GUIDToAssetPath(rulesetGuid);
            var ruleset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(d.RaceRulesetPath);
            Assert.IsNotNull(ruleset, "race ruleset asset " + d.RaceRulesetPath);
            AddSource(d, ruleset);
            using (var so = new SerializedObject(ruleset))
            {
                var prop = so.FindProperty("bonusMultiplier");
                Assert.IsNotNull(prop, "CourseRuleset.bonusMultiplier");
                d.RaceBonusMultiplier = prop.floatValue < 1f ? 1m : (decimal)prop.floatValue;
            }
            return d;
        }

        static void AddSource(Route d, UnityEngine.Object o)
        {
            if (o == null || d.Assets.Contains(o)) return;
            d.Assets.Add(o);
            d.SourceFiles.Add(AssetDatabase.GetAssetPath(o));
        }

        static string ScriptGuid(string className)
        {
            var hits = AssetDatabase.FindAssets(className + " t:MonoScript")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => Path.GetFileName(p) == className + ".cs")
                .Distinct().ToList();
            Assert.AreEqual(1, hits.Count, "exactly one script file " + className + ".cs");
            return AssetDatabase.AssetPathToGUID(hits[0]);
        }

        /// <summary>The YAML block of the single scene component whose script is <paramref name="className"/>.</summary>
        static string ComponentBlock(string scene, string className)
        {
            string key = "m_Script: {fileID: 11500000, guid: " + ScriptGuid(className) + ", type: 3}";
            int at = scene.IndexOf(key, StringComparison.Ordinal);
            Assert.GreaterOrEqual(at, 0, "the integration scene has a " + className);
            Assert.AreEqual(-1, scene.IndexOf(key, at + 1, StringComparison.Ordinal), "the integration scene has exactly one " + className);
            int start = scene.LastIndexOf("\n--- !u!", at, StringComparison.Ordinal);
            int end = scene.IndexOf("\n--- !u!", at, StringComparison.Ordinal);
            if (start < 0) start = 0;
            if (end < 0) end = scene.Length;
            return scene.Substring(start, end - start) + "\n";
        }

        static List<string> ListField(string block, string field)
        {
            if (Regex.IsMatch(block, "\n  " + Regex.Escape(field) + ": \\[\\]\n")) return new List<string>();
            var m = Regex.Match(block, "\n  " + Regex.Escape(field) + ":[ ]*\n((?:  - [^\n]*\n)*)");
            Assert.IsTrue(m.Success, "serialized list field " + field);
            return m.Groups[1].Value.Split('\n').Where(l => l.StartsWith("  - ", StringComparison.Ordinal)).Select(l => l.Substring(4).Trim()).ToList();
        }

        static string Scalar(string block, string field)
        {
            var m = Regex.Match(block, "\n  " + Regex.Escape(field) + ": ([^\n]*)\n");
            Assert.IsTrue(m.Success, "serialized field " + field);
            return m.Groups[1].Value.Trim();
        }

        static string RefFileId(string block, string field)
        {
            var m = Regex.Match(Scalar(block, field), "fileID: (-?\\d+)");
            return m.Success ? m.Groups[1].Value : "0";
        }

        static string RefGuid(string block, string field)
        {
            var m = Regex.Match(Scalar(block, field), "guid: ([0-9a-f]{32})");
            return m.Success ? m.Groups[1].Value : "";
        }

        /// <summary>Every economy value the proof reads, every source file's SHA-256 and every asset's dirty flag.</summary>
        static string Snapshot(Route d)
        {
            var sb = new StringBuilder();
            sb.Append("startDebt=").Append(ProfileData.StartingDebt).Append('\n');
            sb.Append("config=").Append(d.Path.balance.ToEconomyConfig().DeductionRate).Append('/').Append(d.Path.balance.ToEconomyConfig().LuckPerDollarRepaid).Append('\n');
            sb.Append("balance=").Append(JsonUtility.ToJson(d.Path.balance)).Append('\n');
            foreach (var level in d.Path.minigames.Where(l => l != null))
            {
                var t = level.ToMinigameTerms();
                sb.Append("stage ").Append(AssetDatabase.GetAssetPath(level)).Append(' ').Append(t.Payout).Append(' ').Append(t.Penalty)
                  .Append(' ').Append(t.FinancialPenalty).Append(' ').Append(t.HealthPenalty).Append('\n');
            }
            using (var sha = SHA256.Create())
            {
                foreach (var p in d.SourceFiles.Distinct().OrderBy(x => x, StringComparer.Ordinal))
                {
                    string full = Path.Combine(ProjectRoot, p);
                    string hash = File.Exists(full) ? BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(full))).Replace("-", "") : "MISSING";
                    sb.Append("file ").Append(p).Append(' ').Append(hash).Append('\n');
                }
            }
            foreach (var o in d.Assets) sb.Append("dirty ").Append(AssetDatabase.GetAssetPath(o)).Append(' ').Append(EditorUtility.IsDirty(o)).Append('\n');
            return sb.ToString();
        }
    }
}
