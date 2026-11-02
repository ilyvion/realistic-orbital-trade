using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// Haulers split units off a sold stack without touching its sale record, so losing the rest of the
// stack loses only what was still in it. What already left it stays part of the sale.
[TestFixture(TestType.Playing)]
internal sealed class PartlyHauledStackDestroyedTests
{
    private const int Sold = 75;
    private const int Loaded = 30;
    private const int Burned = Sold - Loaded;
    private static readonly IntVec3 SpareSteelOffset = new(6, 0, 0);

    private static ThingDef Steel => RimWorld.ThingDefOf.Steel;

    private static IEnumerator SellOneStack(TradeScene scene)
    {
        scene.PlaceOnMap(Steel, Sold);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(Steel, Sold);
    }

    private static void LoadSplit(Thing stack, TransportShip ship, int count) =>
        _ = ship.TransporterComp.innerContainer.TryAdd(stack.SplitOff(count));

    private static int RequiredCount(TransportShip ship) =>
        ship
            .ShuttleComp.requiredItems.Where(item => item.ThingDef == Steel)
            .Sum(item => item.Count);

    private static int RequiredCount(TradeAgreement agreement) =>
        agreement.ToTraderTransportShips.Sum(RequiredCount);

    private static int Recorded(TradeAgreement agreement) =>
        agreement.thingsSoldToTrader.Sum(sold => sold.Count);

    private static bool RecordsNameOnlyLiveThings(TradeAgreement agreement) =>
        !agreement.thingsSoldToTrader.Any(TradeAgreement.IsSoldThingLost);

    [Test]
    public static IEnumerator OnlyWhatWasStillInTheStackIsLost()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellOneStack(scene);
        var agreement = scene.TradeAgreement!;
        var stack = agreement.thingsSoldToTrader[0].thing;
        LoadSplit(stack, agreement.toTraderTransportShip!, Loaded);
        var lettersBefore = Find.LetterStack.LettersListForReading.Count;

        stack.Destroy();

        Expect.IsTrue(
            agreement.RenegotiationRequired,
            "The real loss didn't call for renegotiating"
        );
        Expect.AreEqual(1, agreement.lostSoldItems.Count);
        Expect.AreEqual(Burned, agreement.lostSoldItems[0].count, "Loaded goods counted as lost");
        Expect.AreEqual(
            Loaded,
            RequiredCount(agreement),
            "Required cargo fell by the wrong amount"
        );
        Expect.AreEqual(lettersBefore + 1, Find.LetterStack.LettersListForReading.Count);
    }

    [Test]
    public static IEnumerator LoadedGoodsStayOnTheSaleForAnUnchangedRenegotiation()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellOneStack(scene);
        var agreement = scene.TradeAgreement!;
        var stack = agreement.thingsSoldToTrader[0].thing;
        LoadSplit(stack, agreement.toTraderTransportShip!, Loaded);

        stack.Destroy();

        Expect.AreEqual(Loaded, Recorded(agreement), "The loaded part fell off the sale records");
        Expect.IsTrue(RecordsNameOnlyLiveThings(agreement), "A record names the destroyed stack");
        var (rows, silverOwed) = scene.DealInRenegotiation(Steel);
        Expect.AreEqual(1, rows.Count);
        Expect.AreEqual(-Loaded, rows[0], "The renegotiation doesn't show the loaded part as sold");
        Expect.GreaterThan(silverOwed, 0, "The loaded part isn't paid for");
    }

    [Test]
    public static IEnumerator TraderPaysForTheLoadedGoodsAfterRenegotiating()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellOneStack(scene);
        var agreement = scene.TradeAgreement!;
        var stack = agreement.thingsSoldToTrader[0].thing;
        LoadSplit(stack, agreement.toTraderTransportShip!, Loaded);
        stack.Destroy();
        var sale = scene.CurrentSale!;

        scene.RenegotiateSale(Loaded);
        yield return scene.WaitForQuestToEnd();

        Expect.AreEqual(Loaded, sale.Count, "The renegotiation wasn't accepted");
        Expect.AreEqual(QuestState.EndedSuccess, sale.Quest?.State, "Trade quest didn't succeed");
        Expect.AreEqual(sale.TraderCountBefore + Loaded, scene.HeldByTrader(Steel));
        Expect.AreEqual(
            sale.SilverOnMapBefore + sale.SilverOwed,
            scene.CountOnMap(scene.SilverDef)
        );
    }

    [Test]
    public static IEnumerator SpareStockOnlyHasToCoverWhatWasStillInTheStack()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellOneStack(scene);
        var agreement = scene.TradeAgreement!;
        var stack = agreement.thingsSoldToTrader[0].thing;
        scene.PlaceOnMap(Steel, Burned, SpareSteelOffset);
        LoadSplit(stack, agreement.toTraderTransportShip!, Loaded);

        stack.Destroy();

        Expect.IsFalse(
            agreement.RenegotiationRequired,
            "Enough spare stock forced a renegotiation"
        );
        Expect.IsEmpty(agreement.lostSoldItems);
        Expect.AreEqual(Sold, RequiredCount(agreement), "A covered loss changed required cargo");
        Expect.AreEqual(Sold, Recorded(agreement), "Records don't cover the sale");
        Expect.AreEqual(Burned, agreement.reservedTraderThings.Sum(t => t.Count));
    }

    [Test]
    public static IEnumerator NothingIsLostWhenOtherStockWasLoadedInsteadOfTheStack()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellOneStack(scene);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader[0].thing;
        scene.PlaceOnMap(Steel, Sold, SpareSteelOffset);
        var other = scene.Map.listerThings.ThingsOfDef(Steel).First(stack => stack != sold);
        LoadSplit(other, agreement.toTraderTransportShip!, Sold);
        var lettersBefore = Find.LetterStack.LettersListForReading.Count;

        sold.Destroy();

        Expect.IsFalse(
            agreement.RenegotiationRequired,
            "Fully loaded goods forced a renegotiation"
        );
        Expect.IsEmpty(agreement.lostSoldItems);
        Expect.AreEqual(lettersBefore, Find.LetterStack.LettersListForReading.Count);
        Expect.AreEqual(Sold, RequiredCount(agreement), "Required cargo fell without a loss");
        Expect.AreEqual(Sold, Recorded(agreement), "Loaded goods fell off the sale records");
        Expect.IsTrue(RecordsNameOnlyLiveThings(agreement), "A record names the destroyed stack");
    }

    [Test]
    public static IEnumerator LoadingFromAnotherSoldStackDoesNotReduceTheLoss()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, Sold * 2);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(Steel, Sold * 2);
        var agreement = scene.TradeAgreement!;
        var burned = agreement.thingsSoldToTrader[0].thing;
        var hauledFrom = agreement.thingsSoldToTrader[1].thing;
        LoadSplit(hauledFrom, agreement.toTraderTransportShip!, Loaded);

        burned.Destroy();

        Expect.AreEqual(
            Sold,
            agreement.lostSoldItems[0].count,
            "An untouched stack's loss was cut"
        );
        Expect.AreEqual(Sold, RequiredCount(agreement));
        Expect.AreEqual(Sold, Recorded(agreement));
    }

    [Test]
    public static IEnumerator EachShuttleKeepsTheRequirementForWhatItHasAboard()
    {
        const int moreLoaded = 30;
        const int lessLoaded = 10;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.LimitShuttleCapacity(20f);
        yield return SellOneStack(scene);
        var agreement = scene.TradeAgreement!;
        var ships = agreement.ToTraderTransportShips.ToList();
        Expect.AreEqual(2, ships.Count, "The sale wasn't split across two shuttles");
        var stack = agreement.thingsSoldToTrader[0].thing;
        LoadSplit(stack, ships[0], moreLoaded);
        LoadSplit(stack, ships[1], lessLoaded);

        stack.Destroy();

        Expect.AreEqual(Sold - moreLoaded - lessLoaded, agreement.lostSoldItems[0].count);
        Expect.AreEqual(moreLoaded, RequiredCount(ships[0]), "First shuttle's cargo is wrong");
        Expect.AreEqual(lessLoaded, RequiredCount(ships[1]), "Second shuttle's cargo is wrong");
    }

    [Test]
    public static IEnumerator WhatHaulersAreCarryingIsNotLost()
    {
        const int sold = 400;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, sold);
        yield return scene.SellAndWaitForLanding(Steel, sold);
        var agreement = scene.TradeAgreement!;
        var transporter = agreement.toTraderTransportShip!.TransporterComp;

        Thing? PartlyHauledStack()
        {
            return agreement
                .thingsSoldToTrader.FirstOrDefault(entry =>
                    entry.thing.Spawned && entry.thing.stackCount < entry.Count
                )
                ?.thing;
        }

        yield return scene.TickSinglyUntil(() =>
            PartlyHauledStack() != null
            && Utils.ThingsCarriedTowardTransporter(transporter, scene.Map).Any()
        );
        var stack = PartlyHauledStack();
        Expect.IsNotNull(stack, "No sold stack was ever partly hauled");
        if (stack == null)
        {
            yield break;
        }
        var stillInStack = stack.stackCount;

        stack.Destroy();

        Expect.AreEqual(1, agreement.lostSoldItems.Count, "Sold stock stood in for the loss");
        Expect.AreEqual(
            stillInStack,
            agreement.lostSoldItems[0].count,
            "Goods on their way were lost"
        );
        Expect.AreEqual(sold - stillInStack, RequiredCount(agreement));
        Expect.AreEqual(sold - stillInStack, Recorded(agreement));
    }
}
