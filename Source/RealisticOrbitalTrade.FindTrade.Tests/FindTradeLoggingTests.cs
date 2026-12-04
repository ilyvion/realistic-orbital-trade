using DevTools.Testing;
using RealisticOrbitalTrade.Tests;

namespace RealisticOrbitalTrade.FindTrade.Tests;

// Why an auto barter pass skipped trade ships is only logged with RimWorld's verbose logging on, so
// it stays out of the logs of players who use development mode.
[TestFixture(TestType.Playing)]
[LoadIfModsActive("memegoddess.findandtrade")]
internal sealed class FindTradeLoggingTests
{
    private const int SteelToSell = 100;
    private const int ThresholdAboveTheJunk = 100_000;

    private static readonly string[] skipTraces =
    [
        "Skipping Find / Trade barter with trade ships: a trade is being renegotiated",
        "Skipping Find / Trade barter with trade ships: a trade window is open",
        "is below the minimum trade threshold",
    ];

    // Barters during a renegotiation, with a trade window open, and with junk worth too little.
    private static List<string> LogOfSkippedBarters(bool logVerbose, bool devMode)
    {
        var steel = RimWorld.ThingDefOf.Steel;
        // A remembered manual trade would make Find / Trade skip the ship for its own reasons.
        using var findTrade = new FindTradeScene(
            Find.CurrentMap,
            settings: TradeScene.SettingsSnapshot.Defaults with
            {
                UseMinimumTradeThreshold = true,
            },
            findTradeSettings: FindTradeScene.FindTradeSettings.Defaults with
            {
                RememberManualTrade = false,
            }
        );
        var scene = findTrade.Scene;
        scene.TradeShip.GetData().minimumTradeThreshold = ThresholdAboveTheJunk;
        scene.PlaceOnMap(steel, SteelToSell);
        findTrade.MarkJunk(steel);

        return LogCapture.Run(
            logVerbose,
            devMode,
            () =>
            {
                BarterWhileRenegotiating(findTrade);
                BarterWithTradeWindowOpen(findTrade);
                findTrade.Barter();
            }
        );
    }

    private static void BarterWhileRenegotiating(FindTradeScene findTrade)
    {
        var scene = findTrade.Scene;
        Utils.BeginRenegotiation(
            new TradeAgreement(scene.TradeShip, scene.Negotiator, false, false)
        );
        try
        {
            findTrade.Barter();
        }
        finally
        {
            Utils.EndRenegotiation();
        }
    }

    private static void BarterWithTradeWindowOpen(FindTradeScene findTrade)
    {
        var scene = findTrade.Scene;
        scene.TradeShip.TryOpenComms(scene.Negotiator);
        try
        {
            findTrade.Barter();
        }
        finally
        {
            Find.WindowStack.WindowOfType<Dialog_Trade>()?.Close(doCloseSound: false);
        }
    }

    [Test]
    public static void SkippedBartersAreTracedWithVerboseLoggingOnAndDevModeOff()
    {
        var log = LogOfSkippedBarters(logVerbose: true, devMode: false);

        LogCapture.ExpectTracedAsVerbose(log, skipTraces);
    }

    [Test]
    public static void SkippedBartersAreNotTracedWithVerboseLoggingOffAndDevModeOn()
    {
        var log = LogOfSkippedBarters(logVerbose: false, devMode: true);

        LogCapture.ExpectNotTraced(log, skipTraces);
    }
}
