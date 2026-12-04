using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// What accepting a deal decided, and why, is only logged with RimWorld's verbose logging on, so it
// stays out of the logs of players who use development mode.
[TestFixture(TestType.Playing)]
internal sealed class TradeDealExecutionLoggingTests
{
    private const int SteelToSell = 400;

    private static readonly string[] departureTraces =
    [
        "Departure renegotiation accept check: ",
        "Blocking departure renegotiation accept: Steel blocked by 1 (",
        "TradeDeal.TryExecute postfix: __result=False",
        "TradeDeal.TryExecute postfix: __result=True",
    ];

    private static readonly string[] tradeWithoutAgreementTraces =
    [
        "Trade agreement for quest is null in TradeDeal.TryExecute postfix.",
    ];

    // Lets the departure timer run out on a partly loaded shuttle, then tries to sell more than is
    // loaded, which is refused, and accepts the deal as offered.
    private static IEnumerator RenegotiateAtDeparture(
        bool logVerbose,
        bool devMode,
        List<string> log
    )
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(
            Find.CurrentMap,
            TradeScene.SettingsSnapshot.Defaults with
            {
                MinTicksUntilDepartureBeforeGraceTime = 0,
            }
        );
        scene.PlaceOnMap(steel, SteelToSell);

        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        yield return scene.WaitForPartialLoad();
        scene.RunDownDepartureTimer();
        yield return scene.WaitForDepartureRenegotiation();

        log.AddRange(
            LogCapture.Run(
                logVerbose,
                devMode,
                () =>
                    scene.AcceptDepartureRenegotiation(deal =>
                    {
                        var row = deal.AllTradeables.First(t =>
                            t.ThingDef == steel && t.CountToTransfer < 0
                        );
                        var offered = row.CountToTransfer;
                        row.ForceTo(offered - 1);
                        Expect.IsFalse(
                            deal.TryExecute(out _),
                            "Selling more than is loaded was accepted"
                        );
                        row.ForceTo(offered);
                    })
            )
        );
    }

    // Executes a deal that isn't an orbital trade agreement, as trading with a caravan or settlement
    // does.
    private static List<string> LogOfTradeWithoutAgreement(bool logVerbose, bool devMode)
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(RimWorld.ThingDefOf.Silver, 1);
        Expect.IsNull(TradeShipData.tradeAgreementForQuest);

        TradeSession.SetupWith(scene.TradeShip, scene.Negotiator, giftMode: false);
        try
        {
            return LogCapture.Run(
                logVerbose,
                devMode,
                () => _ = TradeSession.deal.TryExecute(out _)
            );
        }
        finally
        {
            TradeSession.Close();
        }
    }

    [Test]
    public static IEnumerator DepartureRenegotiationIsTracedWithVerboseLoggingOnAndDevModeOff()
    {
        List<string> log = [];
        yield return RenegotiateAtDeparture(logVerbose: true, devMode: false, log);

        LogCapture.ExpectTracedAsVerbose(log, departureTraces);
    }

    [Test]
    public static IEnumerator DepartureRenegotiationIsNotTracedWithVerboseLoggingOffAndDevModeOn()
    {
        List<string> log = [];
        yield return RenegotiateAtDeparture(logVerbose: false, devMode: true, log);

        LogCapture.ExpectNotTraced(log, departureTraces);
    }

    [Test]
    public static void TradeWithoutAgreementIsTracedWithVerboseLoggingOnAndDevModeOff()
    {
        var log = LogOfTradeWithoutAgreement(logVerbose: true, devMode: false);

        LogCapture.ExpectTracedAsVerbose(log, tradeWithoutAgreementTraces);
    }

    [Test]
    public static void TradeWithoutAgreementIsNotTracedWithVerboseLoggingOffAndDevModeOn()
    {
        var log = LogOfTradeWithoutAgreement(logVerbose: false, devMode: true);

        LogCapture.ExpectNotTraced(log, tradeWithoutAgreementTraces);
    }
}
