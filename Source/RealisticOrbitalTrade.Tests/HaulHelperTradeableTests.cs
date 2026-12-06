using DevTools.Testing;
using RealisticOrbitalTrade.Core;

namespace RealisticOrbitalTrade.Tests;

// The haul helper row of the trade window: what a new trade offers, and how the helpers already
// hired sit in a renegotiation without being refunded or cancelled. Making the row's thing needs a
// loaded game.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelperTradeableTests
{
    [SetUp]
    public static void SetUpTradeSession() => TradeSession.trader = new FakeTrader();

    [TearDown]
    public static void TearDownTradeSession() => TradeSession.trader = null;

    private static TradeAgreement NewRenegotiatedAgreement(int haulHelperCount, float unitPrice)
    {
        var tradeAgreement = new TradeAgreement
        {
            haulHelperCount = haulHelperCount,
            haulHelperUnitPrice = unitPrice,
        };
        tradeAgreement.thingsSoldToPlayer = new ThingOwner<Thing>(tradeAgreement);
        tradeAgreement.tradeDeliveryMethod = new TradeDeliveryMethod_DropPod(tradeAgreement);
        return tradeAgreement;
    }

    [Test]
    public static void ANewTradeOffersUpToFourHaulHelpers()
    {
        var row = Tradeable_HaulHelpers.Offer();

        Expect.AreEqual(Tradeable_HaulHelpers.MaxCount, row.CountHeldBy(Transactor.Trader));
        Expect.AreEqual(4, row.GetMaximumToTransfer());
        Expect.AreEqual(0, row.GetMinimumToTransfer());
        Expect.AreEqual(0, row.CountToTransfer);
        Expect.IsTrue(row.Interactive, "Hiring haul helpers can't be adjusted");
        Expect.IsTrue(row.TraderWillTrade, "The trader won't hire out haul helpers");
    }

    [Test]
    public static void HiredHaulHelpersAreFixedAtTheirAgreedPrice()
    {
        var row = Tradeable_HaulHelpers.Agreed(3, 95f);

        Expect.AreEqual(3, row.CountToTransfer);
        Expect.AreEqual(TradeAction.PlayerBuys, row.ActionToDo);
        Expect.IsFalse(row.Interactive, "Hired haul helpers can be changed in a renegotiation");
        Expect.AreEqual(95f, row.GetPriceFor(TradeAction.PlayerBuys));
    }

    [Test]
    public static void RenegotiationShowsTheHiredHaulHelpers()
    {
        var tradeAgreement = NewRenegotiatedAgreement(2, 90f);
        List<Tradeable> tradeables = [];

        tradeAgreement.MergeAgreedTradeablesInto(tradeables);

        var row = tradeables.OfType<Tradeable_HaulHelpers>().SingleOrDefault();
        Expect.IsNotNull(row, "The renegotiation doesn't show the hired haul helpers");
        Expect.AreEqual(2, row?.CountToTransfer ?? 0);
        Expect.IsTrue(row?.IsAgreed ?? false, "The hired haul helpers can be changed");
    }

    [Test]
    public static void RenegotiationWithoutHaulHelpersShowsNoHaulHelperRow()
    {
        var tradeAgreement = NewRenegotiatedAgreement(0, 0f);
        List<Tradeable> tradeables = [];

        tradeAgreement.MergeAgreedTradeablesInto(tradeables);

        Expect.IsEmpty(tradeables.OfType<Tradeable_HaulHelpers>());
    }

    [Test]
    public static void MergingTwiceKeepsOneHaulHelperRow()
    {
        var tradeAgreement = NewRenegotiatedAgreement(2, 90f);
        List<Tradeable> tradeables = [];

        tradeAgreement.MergeAgreedTradeablesInto(tradeables);
        tradeAgreement.MergeAgreedTradeablesInto(tradeables);

        Expect.AreEqual(1, tradeables.OfType<Tradeable_HaulHelpers>().Count());
    }

    [Test]
    public static void ARenegotiationLeavingOnlyHaulHelpersIsAFullCancellation() =>
        Expect.IsTrue(
            TradeAgreement.IsFullCancellation([Tradeable_HaulHelpers.Agreed(2, 90f)]),
            "Haul helpers kept a renegotiation that drops everything else from being a cancellation"
        );

    [Test]
    public static void HiringHaulHelpersAndNothingElseHiresOnlyHaulHelpers()
    {
        var row = Tradeable_HaulHelpers.Offer();
        row.ForceTo(4);

        Expect.IsTrue(
            Tradeable_HaulHelpers.HiresOnlyHaulHelpers([row]),
            "A deal hiring only haul helpers isn't recognised as such"
        );
    }

    [Test]
    public static void HiringNoHaulHelpersDoesNotHireOnlyHaulHelpers() =>
        Expect.IsFalse(
            Tradeable_HaulHelpers.HiresOnlyHaulHelpers([Tradeable_HaulHelpers.Offer()]),
            "An empty deal counts as hiring only haul helpers"
        );

    [Test]
    public static void HiringHaulHelpersAlongsideATradeDoesNotHireOnlyHaulHelpers()
    {
        var helpers = Tradeable_HaulHelpers.Offer();
        helpers.ForceTo(2);
        var steel = ThingMaker.MakeThing(RimWorld.ThingDefOf.Steel);
        steel.stackCount = 5;
        Tradeable goods = new();
        goods.AddThing(steel, Transactor.Colony);
        goods.ForceTo(-5);

        Expect.IsFalse(
            Tradeable_HaulHelpers.HiresOnlyHaulHelpers([helpers, goods]),
            "A deal that also sells goods counts as hiring only haul helpers"
        );
    }

    [Test]
    public static void UnchangedHaulHelpersAreNoRenegotiationChange()
    {
        var changes = TradeAgreement.ComputeRenegotiationChanges(
            [Tradeable_HaulHelpers.Agreed(2, 90f)],
            [Tradeable_HaulHelpers.Agreed(2, 90f)]
        );

        Expect.IsEmpty(changes);
    }
}
