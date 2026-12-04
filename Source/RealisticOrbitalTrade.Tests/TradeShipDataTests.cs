using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

[TestFixture(TestType.Playing)]
internal sealed class TradeShipDataTests
{
    private static TradeShip NewTradeShip() =>
        new(DefDatabase<TraderKindDef>.GetNamed("Orbital_BulkGoods"));

    [Test]
    public static void SetDataStoresTheData()
    {
        var tradeShip = NewTradeShip();
        var data = new TradeShipData(tradeShip, true);

        tradeShip.SetData(data);

        Expect.ReferencesAreEqual(data, tradeShip.GetData());
    }

    [Test]
    public static void SetDataReplacesExistingData()
    {
        var tradeShip = NewTradeShip();
        var original = tradeShip.GetData();
        var replacement = new TradeShipData(tradeShip, true);

        tradeShip.SetData(replacement);

        Expect.ReferencesAreNotEqual(original, tradeShip.GetData());
        Expect.ReferencesAreEqual(replacement, tradeShip.GetData());
    }

    [Test]
    public static void GetDataReturnsTheSameInstancePerShip()
    {
        var tradeShip = NewTradeShip();
        var otherTradeShip = NewTradeShip();

        var data = tradeShip.GetData();
        var otherData = otherTradeShip.GetData();

        Expect.IsNotNull(data);
        Expect.IsNotNull(otherData);
        Expect.ReferencesAreNotEqual(data, otherData);
        Expect.ReferencesAreEqual(data, tradeShip.GetData());
        Expect.ReferencesAreEqual(otherData, otherTradeShip.GetData());
    }

    // Loading a save constructs a ship that has no def yet, so creating its data that early would
    // throw while formatting the verbose log message.
    [Test]
    public static void DataSurvivesSaveLoadWithVerboseLogging() =>
        _ = LogCapture.Run(
            logVerbose: true,
            devMode: true,
            () =>
            {
                var saved = NewTradeShip();
                saved.GetData().ticksUntilCommsClosed = 1234;
                saved.GetData().minimumTradeThreshold = 5678;
                var loaded = new TradeShip();

                ScribeRoundTrip.Run(saved, loaded);

                Expect.ReferencesAreNotEqual(saved.GetData(), loaded.GetData());
                Expect.AreEqual(1234, loaded.GetData().ticksUntilCommsClosed);
                Expect.AreEqual(5678, loaded.GetData().minimumTradeThreshold);
            }
        );
}
