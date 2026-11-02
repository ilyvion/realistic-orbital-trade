using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// Two separately sold stacks that merge keep a sale record each, both naming the surviving stack, so
// destroying it has to settle both.
[TestFixture(TestType.Playing)]
internal sealed class MergedSoldStacksDestroyedTests
{
    private const int EachStack = 30;
    private const int Sold = EachStack * 2;
    private const int Loaded = 20;
    private static readonly IntVec3 SecondStackOffset = new(6, 0, 0);
    private static readonly IntVec3 SpareSteelOffset = new(9, 0, 0);

    private static ThingDef Steel => RimWorld.ThingDefOf.Steel;

    private static IEnumerator SellTwoStacks(TradeScene scene)
    {
        scene.PlaceOnMap(Steel, EachStack);
        scene.PlaceOnMap(Steel, EachStack, SecondStackOffset);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(Steel, Sold);
    }

    private static Thing MergeSoldStacks(TradeAgreement agreement)
    {
        Expect.AreEqual(
            2,
            agreement.thingsSoldToTrader.Count,
            "The stacks weren't sold separately"
        );
        var survivor = agreement.thingsSoldToTrader[0].thing;
        var absorbed = agreement.thingsSoldToTrader[1].thing;
        Expect.IsTrue(
            survivor.TryAbsorbStack(absorbed, respectStackLimit: true),
            "The sold stacks didn't merge"
        );
        return survivor;
    }

    private static int RequiredCount(TradeAgreement agreement) =>
        agreement
            .ToTraderTransportShips.SelectMany(ship => ship.ShuttleComp.requiredItems)
            .Where(item => item.ThingDef == Steel)
            .Sum(item => item.Count);

    private static int Recorded(TradeAgreement agreement) =>
        agreement.thingsSoldToTrader.Sum(sold => sold.Count);

    private static bool RecordsNameOnlyLiveThings(TradeAgreement agreement) =>
        !agreement.thingsSoldToTrader.Any(TradeAgreement.IsSoldThingLost);

    [Test]
    public static IEnumerator BothSalesAreLost()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var merged = MergeSoldStacks(agreement);
        var lettersBefore = Find.LetterStack.LettersListForReading.Count;

        merged.Destroy();

        Expect.IsTrue(agreement.RenegotiationRequired, "The loss didn't call for renegotiating");
        Expect.AreEqual(1, agreement.lostSoldItems.Count);
        Expect.AreEqual(
            Sold,
            agreement.lostSoldItems[0].count,
            "Only one sale was counted as lost"
        );
        Expect.AreEqual(0, RequiredCount(agreement), "The shuttle still waits for destroyed goods");
        Expect.IsEmpty(agreement.thingsSoldToTrader);
        Expect.AreEqual(lettersBefore + 1, Find.LetterStack.LettersListForReading.Count);
    }

    [Test]
    public static IEnumerator WhatWasAlreadyLoadedStaysOnTheSale()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var merged = MergeSoldStacks(agreement);
        var ship = agreement.toTraderTransportShip!;
        _ = ship.TransporterComp.innerContainer.TryAdd(merged.SplitOff(Loaded));

        merged.Destroy();

        Expect.AreEqual(Sold - Loaded, agreement.lostSoldItems[0].count);
        Expect.AreEqual(
            Loaded,
            RequiredCount(agreement),
            "Required cargo fell by the wrong amount"
        );
        Expect.AreEqual(Loaded, Recorded(agreement), "The sale records don't match what's aboard");
        Expect.IsTrue(RecordsNameOnlyLiveThings(agreement), "A record names the destroyed stack");
    }

    [Test]
    public static IEnumerator SpareStockHasToCoverBothSales()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var merged = MergeSoldStacks(agreement);
        scene.PlaceOnMap(Steel, Sold, SpareSteelOffset);

        merged.Destroy();

        Expect.IsFalse(
            agreement.RenegotiationRequired,
            "Enough spare stock forced a renegotiation"
        );
        Expect.IsEmpty(agreement.lostSoldItems);
        Expect.AreEqual(Sold, RequiredCount(agreement), "A covered loss changed required cargo");
        Expect.AreEqual(Sold, Recorded(agreement), "Records don't cover the sale");
        Expect.IsTrue(RecordsNameOnlyLiveThings(agreement), "A record names the destroyed stack");
        Expect.AreEqual(Sold, agreement.reservedTraderThings.Sum(t => t.Count));
    }

    [Test]
    public static IEnumerator SpareStockShortOfBothSalesIsNotEnough()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var merged = MergeSoldStacks(agreement);
        scene.PlaceOnMap(Steel, EachStack, SpareSteelOffset);

        merged.Destroy();

        Expect.IsTrue(agreement.RenegotiationRequired, "Too little spare stock covered the loss");
        Expect.AreEqual(Sold, agreement.lostSoldItems[0].count);
        Expect.AreEqual(0, RequiredCount(agreement), "The shuttle still waits for destroyed goods");
    }
}
