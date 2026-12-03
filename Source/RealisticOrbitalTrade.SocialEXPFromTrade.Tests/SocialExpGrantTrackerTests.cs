using DevTools.Testing;
using RealisticOrbitalTrade.SocialEXPFromTrade.Patch;

namespace RealisticOrbitalTrade.SocialEXPFromTrade.Tests;

[TestFixture(TestType.MainMenu)]
internal sealed class SocialExpGrantTrackerTests
{
    private static List<PendingSocialExpGain> Grants = [];

    private static TradeAgreement NewAgreement() => new() { negotiator = new Pawn() };

    private static void Begin()
    {
        SocialExpGrantTracker.Reset();
        Grants = [];
        SocialExpGrantTracker.GrantOverride = (_, pending) => Grants.Add(pending);
    }

    private static void End()
    {
        SocialExpGrantTracker.GrantOverride = null;
        SocialExpGrantTracker.Reset();
    }

    [Test]
    public static void DeferTwiceAccumulatesIntoOneEntry()
    {
        Begin();
        try
        {
            var agreement = NewAgreement();
            SocialExpGrantTracker.Defer(agreement, 1f, 2f, false);
            SocialExpGrantTracker.Defer(agreement, 3f, 4f, true);

            Expect.AreEqual(1, SocialExpGrantTracker.PendingCount);
            Expect.IsTrue(SocialExpGrantTracker.TryGetPending(agreement, out var pending));
            Expect.AreEqual(4f, pending.BuyValue);
            Expect.AreEqual(6f, pending.SellValue);
            Expect.IsTrue(pending.Inspired);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void RenegotiateReplacesValuesAndKeepsInspired()
    {
        Begin();
        try
        {
            var agreement = NewAgreement();
            SocialExpGrantTracker.Defer(agreement, 10f, 20f, true);

            SocialExpGrantTracker.Renegotiate(agreement, 3f, 4f);

            Expect.AreEqual(1, SocialExpGrantTracker.PendingCount);
            Expect.IsTrue(SocialExpGrantTracker.TryGetPending(agreement, out var pending));
            Expect.AreEqual(3f, pending.BuyValue);
            Expect.AreEqual(4f, pending.SellValue);
            Expect.IsTrue(pending.Inspired);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void RenegotiateOfUnknownAgreementDefersNothing()
    {
        Begin();
        try
        {
            SocialExpGrantTracker.Renegotiate(NewAgreement(), 3f, 4f);

            Expect.AreEqual(0, SocialExpGrantTracker.PendingCount);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void HoldingBackARenegotiationReplacesTheEntry()
    {
        Begin();
        try
        {
            var agreement = NewAgreement();
            SocialExpGrantTracker.Defer(agreement, 10f, 20f, false);

            SocialEXPFromTrade_TryExecute_Postfix.HoldBack(agreement, true, [3f, 4f, true, false]);

            Expect.IsTrue(SocialExpGrantTracker.TryGetPending(agreement, out var pending));
            Expect.AreEqual(3f, pending.BuyValue);
            Expect.AreEqual(4f, pending.SellValue);
            Expect.IsFalse(pending.Inspired);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void HoldingBackANewDealDefersIt()
    {
        Begin();
        try
        {
            var agreement = NewAgreement();

            SocialEXPFromTrade_TryExecute_Postfix.HoldBack(agreement, false, [3f, 4f, true, false]);

            Expect.IsTrue(SocialExpGrantTracker.TryGetPending(agreement, out var pending));
            Expect.AreEqual(3f, pending.BuyValue);
            Expect.AreEqual(4f, pending.SellValue);
            Expect.IsTrue(pending.Inspired);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void RefusedAcceptLeavesTheDeferredEntryAsItWas()
    {
        Begin();
        try
        {
            var agreement = NewAgreement();
            SocialExpGrantTracker.Defer(agreement, 1f, 2f, false);
            Rimworld_TradeDeal_TryExecute.PendingTradeAgreement = agreement;
            var result = false;

            Expect.IsFalse(SocialEXPFromTrade_TryExecute_Postfix.Prefix(null, ref result));
            Expect.IsTrue(SocialExpGrantTracker.TryGetPending(agreement, out var pending));
            Expect.AreEqual(1f, pending.BuyValue);
            Expect.AreEqual(2f, pending.SellValue);
        }
        finally
        {
            Rimworld_TradeDeal_TryExecute.PendingTradeAgreement = null;
            End();
        }
    }

    [Test]
    public static void UnsuccessfulResolveDiscardsWithoutGranting()
    {
        Begin();
        try
        {
            var agreement = NewAgreement();
            SocialExpGrantTracker.Defer(agreement, 1f, 2f, false);

            SocialExpGrantTracker.Resolve(agreement, false);

            Expect.AreEqual(0, SocialExpGrantTracker.PendingCount);
            Expect.AreEqual(0, Grants.Count);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void ResolveOfUnknownAgreementDoesNothing()
    {
        Begin();
        try
        {
            SocialExpGrantTracker.Resolve(NewAgreement(), true);

            Expect.AreEqual(0, Grants.Count);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void SecondSuccessfulResolveDoesNotGrantTwice()
    {
        Begin();
        try
        {
            var agreement = NewAgreement();
            SocialExpGrantTracker.Defer(agreement, 1f, 2f, false);

            SocialExpGrantTracker.Resolve(agreement, true);
            SocialExpGrantTracker.Resolve(agreement, true);

            Expect.AreEqual(1, Grants.Count);
            Expect.AreEqual(1f, Grants[0].BuyValue);
            Expect.AreEqual(2f, Grants[0].SellValue);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void ResetEmptiesPending()
    {
        Begin();
        try
        {
            SocialExpGrantTracker.Defer(NewAgreement(), 1f, 2f, false);
            SocialExpGrantTracker.Defer(NewAgreement(), 1f, 2f, false);

            SocialExpGrantTracker.Reset();

            Expect.AreEqual(0, SocialExpGrantTracker.PendingCount);
        }
        finally
        {
            End();
        }
    }

    [Test]
    public static void ShouldDeferTruthTable()
    {
        var agreement = NewAgreement();

        Expect.IsTrue(SocialEXPFromTrade_TryExecute_Postfix.ShouldDefer(agreement, true, false));
        Expect.IsFalse(SocialEXPFromTrade_TryExecute_Postfix.ShouldDefer(null, true, false));
        Expect.IsFalse(SocialEXPFromTrade_TryExecute_Postfix.ShouldDefer(agreement, false, false));
        Expect.IsFalse(SocialEXPFromTrade_TryExecute_Postfix.ShouldDefer(agreement, true, true));
    }

    [Test]
    public static void MissingStateSkipsTheirPostfixWithoutDeferring()
    {
        Begin();
        try
        {
            Rimworld_TradeDeal_TryExecute.PendingTradeAgreement = NewAgreement();
            var result = true;

            Expect.IsFalse(SocialEXPFromTrade_TryExecute_Postfix.Prefix(null, ref result));
            Expect.AreEqual(0, SocialExpGrantTracker.PendingCount);
            Expect.IsNull(Rimworld_TradeDeal_TryExecute.PendingTradeAgreement);
        }
        finally
        {
            Rimworld_TradeDeal_TryExecute.PendingTradeAgreement = null;
            End();
        }
    }
}
