using DevTools.Testing;
using RealisticOrbitalTrade.Tests;
using RWAutoSell.AI;

namespace RealisticOrbitalTrade.AutoSeller.Tests;

// That a blacklisted colony's auto-sell job was stopped is only logged with RimWorld's verbose
// logging on, so it stays out of the logs of players who use development mode. Needs Auto Seller
// active; see TestPlans/AutoSeller.xml.
[TestFixture(TestType.Playing)]
[LoadIfModsActive("supes.autoseller.core")]
internal sealed class AutoSellerLoggingTests
{
    private static readonly string[] blacklistedTraces =
    [
        "Failing auto-sell pawn job because player is blacklisted",
    ];

    // Evaluates the auto-sell job's fail condition, as the job does every tick while trading.
    private static List<string> LogOfBlacklistedJob(bool logVerbose, bool devMode)
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var driver = new JobDriver_AutoSell { pawn = scene.Negotiator };
        var gameComponent = RealisticOrbitalTradeGameComponent.Current;
        var previousStanding = gameComponent.Standing;
        gameComponent.Standing = Standing.Blacklisted;
        try
        {
            return LogCapture.Run(
                logVerbose,
                devMode,
                () =>
                    Expect.IsTrue(
                        driver.FailToil(),
                        "The auto-sell job went on while the colony was blacklisted"
                    )
            );
        }
        finally
        {
            gameComponent.Standing = previousStanding;
        }
    }

    [Test]
    public static void BlacklistedJobIsTracedWithVerboseLoggingOnAndDevModeOff()
    {
        var log = LogOfBlacklistedJob(logVerbose: true, devMode: false);

        LogCapture.ExpectTracedAsVerbose(log, blacklistedTraces);
    }

    [Test]
    public static void BlacklistedJobIsNotTracedWithVerboseLoggingOffAndDevModeOn()
    {
        var log = LogOfBlacklistedJob(logVerbose: false, devMode: true);

        LogCapture.ExpectNotTraced(log, blacklistedTraces);
    }
}
