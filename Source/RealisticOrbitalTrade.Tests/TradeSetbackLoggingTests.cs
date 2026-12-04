using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// What triggered a sold item lost letter, and why a departing trader didn't offer to renegotiate, is
// only logged with RimWorld's verbose logging on, so it stays out of the logs of players who use
// development mode.
[TestFixture(TestType.Playing)]
internal sealed class TradeSetbackLoggingTests
{
    private const int SteelToSell = 400;
    private const string FailedSignal = "ROT.Test.DepartureFailed";
    private const string PruneWarning = "had one or more sold-to-trader entries";

    private static readonly string[] lossTraces =
    [
        "Sending sold item lost letter",
        "Sending sold item(s) lost (on load) letter",
    ];

    private static readonly string[] refusalTraces =
    [
        "TryBeginDepartureRenegotiation failing because this is a full cancellation",
        "TryBeginDepartureRenegotiation failing because there is no negotiator available",
    ];

    // Destroys a sold stack, then has the agreement find another one missing as it does on load.
    private static IEnumerator LoseSoldItems(bool logVerbose, bool devMode, List<string> log)
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        var agreement = scene.TradeAgreement!;
        var lettersBefore = Find.LetterStack.LettersListForReading.Count;

        log.AddRange(
            LogCapture.Run(
                logVerbose,
                devMode,
                () =>
                {
                    agreement.thingsSoldToTrader.Last().thing.Destroy();
                    agreement.thingsSoldToTrader.Add(new ThingCountClass(null, 10));
                    agreement.PruneDestroyedSoldItems();
                }
            )
        );

        Expect.AreEqual(
            lettersBefore + 2,
            Find.LetterStack.LettersListForReading.Count,
            "Each loss should send a letter"
        );
    }

    // Has the trader leave with nothing loaded, with a negotiator and then without one.
    private static IEnumerator RefuseRenegotiation(bool logVerbose, bool devMode, List<string> log)
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        var agreement = scene.TradeAgreement!;

        log.AddRange(
            LogCapture.Run(
                logVerbose,
                devMode,
                () =>
                {
                    Expect.IsFalse(
                        Utils.TryBeginDepartureRenegotiation(agreement, FailedSignal),
                        "Renegotiation started with nothing loaded"
                    );
                    agreement.negotiator.DeSpawn();
                    Expect.IsFalse(
                        Utils.TryBeginDepartureRenegotiation(agreement, FailedSignal),
                        "Renegotiation started without a negotiator"
                    );
                }
            )
        );
    }

    [Test]
    [WarningsAllowed(PruneWarning)]
    public static IEnumerator LostSoldItemsAreTracedWithVerboseLoggingOnAndDevModeOff()
    {
        List<string> log = [];
        yield return LoseSoldItems(logVerbose: true, devMode: false, log);

        LogCapture.ExpectTracedAsVerbose(log, lossTraces);
    }

    [Test]
    [WarningsAllowed(PruneWarning)]
    public static IEnumerator LostSoldItemsAreNotTracedWithVerboseLoggingOffAndDevModeOn()
    {
        List<string> log = [];
        yield return LoseSoldItems(logVerbose: false, devMode: true, log);

        LogCapture.ExpectNotTraced(log, lossTraces);
    }

    [Test]
    public static IEnumerator RefusedRenegotiationIsTracedWithVerboseLoggingOnAndDevModeOff()
    {
        List<string> log = [];
        yield return RefuseRenegotiation(logVerbose: true, devMode: false, log);

        LogCapture.ExpectTracedAsVerbose(log, refusalTraces);
    }

    [Test]
    public static IEnumerator RefusedRenegotiationIsNotTracedWithVerboseLoggingOffAndDevModeOn()
    {
        List<string> log = [];
        yield return RefuseRenegotiation(logVerbose: false, devMode: true, log);

        LogCapture.ExpectNotTraced(log, refusalTraces);
    }
}
