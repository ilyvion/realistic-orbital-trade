using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// Regression suite: a shuttle without a trade agreement logged the same error every time its float
// menu was built, once per selected pawn, and another on every autoload check.
[TestFixture(TestType.MainMenu)]
internal sealed class MissingTradeAgreementLoggingTests
{
    private const string AutoloadingImpossible =
        "tradeAgreement is null in CompTradeShuttle. This is a bug, autoloading impossible.";

    private const string RenegotiationImpossible =
        "tradeAgreement is null in CompTradeShuttle. This is a bug, renegotiation impossible.";

    private static int CountErrorsWhileOpeningMenus(params CompTradeShuttle[] shuttles)
    {
        var log = LogCapture.Run(
            logVerbose: false,
            devMode: false,
            () =>
            {
                foreach (var shuttle in shuttles)
                {
                    var option = shuttle.CompFloatMenuOptions(new Pawn()).Single();
                    Expect.AreEqual(RenegotiationImpossible, option.Label);
                    Expect.IsTrue(option.Disabled);
                }
            }
        );
        return log.Count(message =>
            message.Contains(RenegotiationImpossible, StringComparison.Ordinal)
        );
    }

    [Test]
    [ErrorsAllowed("tradeAgreement is null in CompTradeShuttle")]
    public static void ReopeningAShuttlesMenuReportsTheMissingAgreementOnce()
    {
        var shuttle = new CompTradeShuttle { isToTrader = true };

        Expect.AreEqual(1, CountErrorsWhileOpeningMenus(shuttle, shuttle, shuttle));
    }

    [Test]
    [ErrorsAllowed("tradeAgreement is null in CompTradeShuttle")]
    public static void EachShuttleMissingItsAgreementIsReported() =>
        Expect.AreEqual(
            2,
            CountErrorsWhileOpeningMenus(
                new CompTradeShuttle { isToTrader = true },
                new CompTradeShuttle { isToTrader = true }
            )
        );

    // Amends and to-player shuttles never have a trade agreement.
    [Test]
    public static void AShuttleNotBoundForTheTraderOffersNoOptionsAndLogsNothing()
    {
        var shuttle = new CompTradeShuttle();

        var log = LogCapture.Run(
            logVerbose: false,
            devMode: false,
            () => Expect.IsFalse(shuttle.CompFloatMenuOptions(new Pawn()).Any())
        );

        Expect.IsFalse(log.Any());
    }

    private static int CountErrorsWhileCheckingAutoload(params CompTradeShuttle[] shuttles)
    {
        var log = LogCapture.Run(
            logVerbose: false,
            devMode: false,
            () =>
            {
                foreach (var shuttle in shuttles)
                {
                    shuttle.CheckAutoload();
                }
            }
        );
        return log.Count(message =>
            message.Contains(AutoloadingImpossible, StringComparison.Ordinal)
        );
    }

    [Test]
    [ErrorsAllowed("tradeAgreement is null in CompTradeShuttle")]
    public static void RepeatedAutoloadChecksReportTheMissingAgreementOnce()
    {
        var shuttle = new CompTradeShuttle { isToTrader = true };

        Expect.AreEqual(1, CountErrorsWhileCheckingAutoload(shuttle, shuttle, shuttle));
    }

    [Test]
    [ErrorsAllowed("tradeAgreement is null in CompTradeShuttle")]
    public static void EachShuttleThatCannotAutoloadIsReported() =>
        Expect.AreEqual(
            2,
            CountErrorsWhileCheckingAutoload(
                new CompTradeShuttle { isToTrader = true },
                new CompTradeShuttle { isToTrader = true }
            )
        );

    [Test]
    [ErrorsAllowed("tradeAgreement is null in CompTradeShuttle")]
    public static void TheMenuAndAutoloadErrorsDoNotHideEachOther()
    {
        var shuttle = new CompTradeShuttle { isToTrader = true };

        Expect.AreEqual(1, CountErrorsWhileCheckingAutoload(shuttle));
        Expect.AreEqual(1, CountErrorsWhileOpeningMenus(shuttle));
    }
}
