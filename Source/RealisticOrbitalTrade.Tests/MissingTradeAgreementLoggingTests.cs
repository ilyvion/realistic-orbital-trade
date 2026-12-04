using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// Regression suite: a shuttle without a trade agreement logged the same error every time its float
// menu was built, once per selected pawn.
[TestFixture(TestType.MainMenu)]
internal sealed class MissingTradeAgreementLoggingTests
{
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
        var shuttle = new CompTradeShuttle();

        Expect.AreEqual(1, CountErrorsWhileOpeningMenus(shuttle, shuttle, shuttle));
    }

    [Test]
    [ErrorsAllowed("tradeAgreement is null in CompTradeShuttle")]
    public static void EachShuttleMissingItsAgreementIsReported() =>
        Expect.AreEqual(
            2,
            CountErrorsWhileOpeningMenus(new CompTradeShuttle(), new CompTradeShuttle())
        );
}
