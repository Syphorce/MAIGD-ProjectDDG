using System.IO;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using NUnit.Framework;

namespace DeathDebt.Tests.Core
{
    public class ProfileStoreTests
    {
        string dir;
        string path;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "dd_store_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "profile.json");
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }

        static ProfileData Data(long debt)
        {
            var d = new ProfileData();
            d.debt = debt;
            return d;
        }

        [Test]
        public void Load_NoFile_ReturnsNewProfile()
        {
            var r = new FileProfileStore(path).Load();
            Assert.AreEqual(ProfileLoadOutcome.NewProfile, r.Outcome);
            Assert.AreEqual(ProfileData.StartingDebt, r.Data.debt);
            Assert.AreEqual(0L, r.Data.wallet);
        }

        [Test]
        public void Save_ThenLoad_RoundTrips()
        {
            var store = new FileProfileStore(path);
            var d = Data(777);
            d.wallet = 42;
            d.finalUnlocked = true;
            d.luckTier = 2;
            d.ownedContracts.Add("a");
            d.appliedTransactionIds.Add("t1");
            d.narrativeSeen.Add("intro");
            store.Save(d);
            var r = store.Load();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, r.Outcome);
            Assert.AreEqual(ProfileJson.Serialize(d), ProfileJson.Serialize(r.Data));
            Assert.AreEqual(ProfileData.CurrentSchemaVersion, r.Data.schemaVersion);
        }

        [Test]
        public void Save_KeepsOneBackupOfThePreviousVersion_AndNoTempLeft()
        {
            var store = new FileProfileStore(path);
            store.Save(Data(900));
            store.Save(Data(800));
            store.Save(Data(700));
            Assert.IsFalse(File.Exists(store.TempPath));
            Assert.IsTrue(File.Exists(store.BackupPath));
            ProfileData bak;
            string err;
            Assert.IsTrue(ProfileJson.TryParse(File.ReadAllText(store.BackupPath), out bak, out err));
            Assert.AreEqual(800L, bak.debt);
            Assert.AreEqual(700L, store.Load().Data.debt);
        }

        [Test]
        public void Load_CorruptFile_QuarantinedAndBackupUsed()
        {
            var store = new FileProfileStore(path);
            store.Save(Data(900));
            store.Save(Data(800)); // bak = 900
            File.WriteAllText(path, "{ this is not json");
            var r = store.Load();
            Assert.AreEqual(ProfileLoadOutcome.RecoveredFromBackup, r.Outcome);
            Assert.AreEqual(900L, r.Data.debt);
            Assert.AreEqual(store.CorruptPath, r.QuarantinedPath);
            Assert.IsTrue(File.Exists(store.CorruptPath));
            Assert.IsFalse(File.Exists(path));
            // the recovered profile can be saved again
            store.Save(r.Data);
            Assert.AreEqual(ProfileLoadOutcome.Loaded, store.Load().Outcome);
        }

        [Test]
        public void Load_CorruptFileAndNoBackup_FreshProfile()
        {
            File.WriteAllText(path, "garbage");
            var r = new FileProfileStore(path).Load();
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, r.Outcome);
            Assert.AreEqual(ProfileData.StartingDebt, r.Data.debt);
            Assert.IsTrue(File.Exists(path + ".corrupt"));
        }

        [Test]
        public void Load_CorruptFileAndCorruptBackup_FreshProfile()
        {
            var store = new FileProfileStore(path);
            File.WriteAllText(path, "garbage");
            File.WriteAllText(store.BackupPath, "also garbage");
            var r = store.Load();
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, r.Outcome);
            Assert.IsTrue(File.Exists(store.CorruptPath));
        }

        [Test]
        public void Load_MissingPrimaryButGoodBackup_Recovers()
        {
            var store = new FileProfileStore(path);
            store.Save(Data(900));
            store.Save(Data(800));
            File.Delete(path);
            var r = store.Load();
            Assert.AreEqual(ProfileLoadOutcome.RecoveredFromBackup, r.Outcome);
            Assert.AreEqual(900L, r.Data.debt);
        }

        [Test]
        public void Load_NewerSchema_TreatedAsUnreadable()
        {
            var store = new FileProfileStore(path);
            store.Save(Data(900));
            File.WriteAllText(path, "{\"schemaVersion\": 99, \"debt\": 1, \"wallet\": 0}");
            var r = store.Load();
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, r.Outcome);
            Assert.IsTrue(File.Exists(store.CorruptPath));
        }

        [Test]
        public void Load_NegativeMoney_TreatedAsUnreadable()
        {
            File.WriteAllText(path, "{\"schemaVersion\": 1, \"debt\": -5, \"wallet\": 0}");
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, new FileProfileStore(path).Load().Outcome);
        }

        [Test]
        public void InterruptedSave_StaleTemp_DoesNotLoseCommittedProfile()
        {
            var store = new FileProfileStore(path);
            store.Save(Data(900));
            File.WriteAllText(store.TempPath, "{\"schemaVersion\": 1, \"debt\": 5"); // half-written temp from a crash
            var r = store.Load();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, r.Outcome);
            Assert.AreEqual(900L, r.Data.debt);
            Assert.IsFalse(File.Exists(store.CorruptPath));
            store.Save(Data(850)); // a later save is unaffected by the stale temp
            Assert.AreEqual(850L, store.Load().Data.debt);
            Assert.IsFalse(File.Exists(store.TempPath));
        }

        [Test]
        public void InterruptedSave_ThroughService_KeepsLastCommit()
        {
            var env = new EconomyTestEnv().StartRun();
            try
            {
                env.Eco.Payout("p1", 1000);
                File.WriteAllText(env.ProfilePath + ".tmp", "partial");
                env.Relaunch();
                Assert.AreEqual(999950L, env.Eco.Debt);
                Assert.IsTrue(env.Eco.Payout("p1", 1000).IsDuplicate);
            }
            finally { env.Cleanup(); }
        }

        [Test]
        public void ProfileService_Load_ReportsPathTaken()
        {
            var s = new ProfileService(new FileProfileStore(path));
            Assert.AreEqual(ProfileLoadOutcome.NewProfile, s.Load().Outcome);
            s.Commit(null, d => d.wallet = 5);
            var s2 = new ProfileService(new FileProfileStore(path));
            Assert.AreEqual(ProfileLoadOutcome.Loaded, s2.Load().Outcome);
            Assert.AreEqual(5L, s2.Wallet);
            Assert.AreEqual(ProfileLoadOutcome.Loaded, s2.LastLoad.Outcome);
        }

        [Test]
        public void ProfileService_NarrativeFlags_Persist()
        {
            var s = new ProfileService(new FileProfileStore(path));
            s.Load();
            s.MarkNarrativeSeen("intro");
            s.MarkNarrativeSeen("intro");
            var s2 = new ProfileService(new FileProfileStore(path));
            s2.Load();
            Assert.IsTrue(s2.HasSeen("intro"));
            Assert.AreEqual(1, s2.Snapshot().narrativeSeen.Count);
        }

        [Test]
        public void ProfileService_FailedSave_LeavesInMemoryProfileUnchanged()
        {
            var s = new ProfileService(new FileProfileStore(path));
            s.Load();
            Directory.CreateDirectory(path + ".tmp"); // a directory squatting on the temp path makes the save throw
            Assert.Throws<System.UnauthorizedAccessException>(() => s.Commit("x", d => d.wallet = 99));
            Assert.AreEqual(0L, s.Wallet);
            Assert.IsFalse(s.HasTransaction("x"));
        }

        // ---- JSON codec ----

        [Test]
        public void Json_RoundTrip_SpecialCharactersInIds()
        {
            var d = new ProfileData();
            d.appliedTransactionIds.Add("a\"b\\c\nd\te\u0001f é");
            ProfileData back;
            string err;
            Assert.IsTrue(ProfileJson.TryParse(ProfileJson.Serialize(d), out back, out err), err);
            Assert.AreEqual(d.appliedTransactionIds[0], back.appliedTransactionIds[0]);
        }

        [TestCase("")]
        [TestCase("[]")]
        [TestCase("{")]
        [TestCase("{\"schemaVersion\": 1}")]
        [TestCase("{\"schemaVersion\": \"1\", \"debt\": 1, \"wallet\": 1}")]
        [TestCase("{\"schemaVersion\": 1, \"debt\": 1, \"wallet\": 1} trailing")]
        public void Json_Malformed_ReturnsFalse(string text)
        {
            ProfileData d;
            string err;
            Assert.IsFalse(ProfileJson.TryParse(text, out d, out err));
            Assert.IsNull(d);
            Assert.IsNotNull(err);
        }

        // ---- TransactionLog ----

        [Test]
        public void TransactionLog_RecordsOnce()
        {
            var log = new TransactionLog();
            Assert.IsFalse(log.Contains("a"));
            Assert.IsTrue(log.TryRecord("a"));
            Assert.IsFalse(log.TryRecord("a"));
            Assert.IsTrue(log.Contains("a"));
            Assert.IsFalse(log.TryRecord(""));
            Assert.AreEqual(1, log.Count);
            CollectionAssert.AreEqual(new[] { "a" }, log.ToList());
        }
    }
}
