using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

[TestFixture(TestType.MainMenu)]
internal sealed class SoldPriceScribeTests
{
    [Test]
    public static void TheSoldUnitPriceSurvivesSaveLoad()
    {
        var saved = new SoldPrice(null!, 123.25f);
        var loaded = new SoldPrice();

        ScribeRoundTrip.Run(saved, loaded);

        Expect.AreEqual(123.25f, loaded.unitPrice);
    }
}
