using DeathDebt;
using DeathDebt.Core.Profile;
using NUnit.Framework;

/// <summary>
/// Assembly-wide PlayMode setup (G3). Tests never touch a player's save: every scene load gets a fresh in-memory profile
/// (exactly the G2 behaviour), and the regression suites play the arena without the Title/Shop front end (READY in the
/// Gameplay map, as in G1/G2). G3 tests that need the front end or a file profile set these switches themselves and
/// restore them afterwards.
/// </summary>
[SetUpFixture]
public class PlayModeTestEnvironment
{
    [OneTimeSetUp]
    public void Setup()
    {
        ProfileHost.StoreFactoryOverride = () => new MemoryProfileStore();
        MetaFlowView.SuppressFrontEnd = true;
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        ProfileHost.StoreFactoryOverride = null;
        MetaFlowView.SuppressFrontEnd = false;
    }
}
