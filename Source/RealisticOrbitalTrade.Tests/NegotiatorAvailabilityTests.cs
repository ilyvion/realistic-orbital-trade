using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// A despawned negotiator is unavailable until the player registers a replacement
// (JobDriver_RegisterAsNegotiator), and the player is told about it once per absence.
[TestFixture(TestType.MainMenu)]
internal sealed class NegotiatorAvailabilityTests
{
    [Test]
    public static void NegotiatorAvailableIsFalseForDespawnedNegotiator()
    {
        var tradeAgreement = new TradeAgreement { negotiator = new Pawn() };

        Expect.IsFalse(tradeAgreement.NegotiatorAvailable);
    }

    [Test]
    public static void ShouldSendNegotiatorUnavailableLetterIsTrueOnFirstDetection()
    {
        var tradeAgreement = new TradeAgreement { negotiator = new Pawn() };

        Expect.IsTrue(tradeAgreement.ShouldSendNegotiatorUnavailableLetter);
    }

    [Test]
    public static void ShouldSendNegotiatorUnavailableLetterIsFalseOnceAlreadySent()
    {
        var tradeAgreement = new TradeAgreement
        {
            negotiator = new Pawn(),
            NegotiatorUnavailableLetterSent = true,
        };

        Expect.IsFalse(tradeAgreement.ShouldSendNegotiatorUnavailableLetter);
    }
}
