using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

[TestFixture(TestType.MainMenu)]
internal sealed class SoldConditionScribeTests
{
    [Test]
    public static void TheSoldHitPointsSurviveSaveLoad()
    {
        var saved = new SoldCondition(null!, 37);
        var loaded = new SoldCondition();

        ScribeRoundTrip.Run(saved, loaded);

        Expect.AreEqual(37, loaded.hitPoints);
    }
}
