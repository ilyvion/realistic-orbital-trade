using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// The trace of a normal trade is only logged with RimWorld's verbose logging on, so it stays out of
// the logs of players who use development mode.
[TestFixture(TestType.Playing)]
internal sealed class TradeLifecycleLoggingTests
{
    private const int SteelToSell = 40;

    private static readonly string[] traceMessages =
    [
        "Generating new TradeShipData value for ",
        "Instantiating new TradeShipData instance for ",
        "Starting trade agreement with ",
        "Ending trade agreement with ",
        "to list of things player needs to load onto shuttle",
        "to list of things to give to player on successful trade",
        "Setting cancel trade action on CompTradeShuttle",
    ];

    // Opens comms with a new trader and hangs up, which ends that trade agreement, then sells goods
    // for silver.
    private static List<string> LogOfTrade(bool logVerbose, bool devMode)
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelToSell);

        return LogCapture.Run(
            logVerbose,
            devMode,
            () =>
            {
                var trader = scene.AddTrader();
                _ = scene.OfferedForSaleTo(trader, RimWorld.ThingDefOf.Steel);
                scene.SellTo(trader, RimWorld.ThingDefOf.Steel, SteelToSell);
            }
        );
    }

    [Test]
    public static void TradeIsTracedWithVerboseLoggingOnAndDevModeOff()
    {
        var log = LogOfTrade(logVerbose: true, devMode: false);

        foreach (var trace in traceMessages)
        {
            Expect.IsTrue(
                log.Any(message =>
                    message.Contains("[VERBOSE]", StringComparison.Ordinal)
                    && message.Contains(trace, StringComparison.Ordinal)
                ),
                $"Not logged: {trace}"
            );
        }
    }

    [Test]
    public static void TradeIsNotTracedWithVerboseLoggingOffAndDevModeOn()
    {
        var log = LogOfTrade(logVerbose: false, devMode: true);

        foreach (var trace in traceMessages)
        {
            Expect.IsFalse(
                log.Any(message => message.Contains(trace, StringComparison.Ordinal)),
                $"Logged: {trace}"
            );
        }
    }
}
