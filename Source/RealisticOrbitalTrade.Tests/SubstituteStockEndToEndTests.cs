using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// What can stand in for a destroyed sold stack: stock nothing else needs, and enough of it to cover
// what the shuttles would otherwise go without.
[TestFixture(TestType.Playing)]
internal sealed class SubstituteStockEndToEndTests
{
    private const int FullStack = 75;
    private const int LoadListCheckTicks = 120;
    private static readonly IntVec3 SpareSteelOffset = new(6, 0, 0);

    private static ThingDef Steel => RimWorld.ThingDefOf.Steel;

    private static int Required(TradeAgreement agreement) =>
        agreement
            .ToTraderTransportShips.SelectMany(ship => ship.ShuttleComp.requiredItems)
            .Where(item => item.ThingDef == Steel)
            .Sum(item => item.Count);

    private static int Recorded(TradeAgreement agreement) =>
        agreement.thingsSoldToTrader.Sum(sold => sold.Count);

    private static int RecordedOn(TradeAgreement agreement, Thing stack) =>
        agreement.thingsSoldToTrader.Where(sold => sold.thing == stack).Sum(sold => sold.Count);

    private static bool HaulerClaims(Pawn pawn, Thing stack) =>
        JobDriver_HaulMultipleToTransporter
            .ClaimedThings(pawn)
            .Any(claim => claim.thing == stack && claim.count > 0);

    // A landed shuttle only fills its load list on its next periodic check.
    private static IEnumerator StartLoading(TradeScene scene, Pawn pawn, TransportShip ship)
    {
        yield return scene.TickSinglyUntil(() => ship.TransporterComp.AnythingLeftToLoad);
        var job = new WorkGiver_HaulMultipleToTransporter().JobOnThing(pawn, ship.shipThing);
        pawn.jobs.StartJob(job, Verse.AI.JobCondition.InterruptForced);
    }

    // Leaves the colony's steel sold to two traders, with both traders' shuttles on the ground and
    // nobody hauling. Returns the second trader's agreement through the callback.
    private static IEnumerator SellToTwoTraders(
        TradeScene scene,
        int onMap,
        int toFirst,
        int toSecond,
        Action<TradeAgreement?> second
    )
    {
        scene.PlaceOnMap(Steel, onMap);
        scene.StopColonistsHauling();
        var secondTrader = scene.AddTrader();
        yield return scene.SellAndWaitForLanding(Steel, toFirst);
        scene.SellTo(secondTrader, Steel, toSecond);
        var agreement = secondTrader.GetData().activeTradeAgreement;
        Expect.IsNotNull(agreement, "No trade agreement with the second trader");
        second(agreement);
        if (agreement != null)
        {
            yield return scene.TickUntil(() =>
                agreement.ToTraderTransportShips.All(ship => ship.shipThing is { Spawned: true })
            );
        }
    }

    private static void ExpectLossOfWholeStack(TradeAgreement agreement, Thing otherTradesStack)
    {
        Expect.IsTrue(agreement.RenegotiationRequired, "The loss didn't call for renegotiating");
        Expect.AreEqual(1, agreement.lostSoldItems.Count);
        Expect.AreEqual(FullStack, agreement.lostSoldItems[0].count, "The loss was understated");
        Expect.AreEqual(
            0,
            RecordedOn(agreement, otherTradesStack),
            "Stock another trade needs was sold again"
        );
        Expect.AreEqual(0, Required(agreement), "The shuttle still expects the lost goods");
    }

    [Test]
    public static IEnumerator StockSoldToAnotherTraderCannotStandIn()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        TradeAgreement? second = null;
        yield return SellToTwoTraders(scene, FullStack * 2, FullStack, FullStack, a => second = a);
        var first = scene.TradeAgreement!;
        Expect.AreEqual(1, first.thingsSoldToTrader.Count, "The first sale took several stacks");
        var secondStack = second!.thingsSoldToTrader[0].thing;

        first.thingsSoldToTrader[0].thing.Destroy();

        ExpectLossOfWholeStack(first, secondStack);
    }

    [Test]
    public static IEnumerator StockAnotherTradersHaulerClaimedCannotStandIn()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        TradeAgreement? second = null;
        yield return SellToTwoTraders(scene, FullStack * 2, FullStack, FullStack, a => second = a);
        var first = scene.TradeAgreement!;
        Expect.AreEqual(1, first.thingsSoldToTrader.Count, "The first sale took several stacks");
        var secondStack = second!.thingsSoldToTrader[0].thing;

        yield return StartLoading(scene, scene.Negotiator, second.toTraderTransportShip!);
        Expect.IsTrue(
            HaulerClaims(scene.Negotiator, secondStack),
            "The second trader's hauler didn't claim its stack"
        );
        Expect.LessThan(
            second.ReservedCountFor(secondStack),
            FullStack,
            "The hauler's claim left the whole stack reserved"
        );

        first.thingsSoldToTrader[0].thing.Destroy();

        ExpectLossOfWholeStack(first, secondStack);
    }

    [Test]
    public static IEnumerator WhatAnotherTraderLeftOfAStackCanStandIn()
    {
        const int toSecond = 25;
        using var scene = new TradeScene(Find.CurrentMap);
        TradeAgreement? second = null;
        yield return SellToTwoTraders(
            scene,
            (FullStack * 2) + toSecond,
            FullStack,
            toSecond,
            a => second = a
        );
        var first = scene.TradeAgreement!;
        Expect.AreEqual(1, first.thingsSoldToTrader.Count, "The first sale took several stacks");

        first.thingsSoldToTrader[0].thing.Destroy();

        Expect.IsFalse(first.RenegotiationRequired, "Spare stock didn't stand in for the loss");
        Expect.AreEqual(FullStack, Recorded(first), "Records don't cover the sale");
        foreach (var stack in scene.Map.listerThings.ThingsOfDef(Steel))
        {
            Expect.LessThanOrEqualTo(
                RecordedOn(first, stack) + RecordedOn(second!, stack),
                stack.stackCount,
                "Both traders were sold the same steel"
            );
        }
    }

    // A haul of this trade's own takes goods the shuttle would otherwise need from the stock
    // standing in, so the stack it claimed still covers the loss in full.
    [Test]
    public static IEnumerator StockThisTradesOwnHaulerClaimedCanStandIn()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, FullStack);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(Steel, FullStack);
        var agreement = scene.TradeAgreement!;
        var sale = scene.CurrentSale!;
        var soldStack = agreement.thingsSoldToTrader[0].thing;
        scene.PlaceOnMap(Steel, FullStack, SpareSteelOffset);
        var otherStack = scene.Map.listerThings.ThingsOfDef(Steel).First(s => s != soldStack);
        scene.WallOff(soldStack);

        // Long enough for the shuttle's periodic check to add the new stack to its load list.
        yield return scene.TickFor(LoadListCheckTicks);
        yield return StartLoading(scene, scene.Negotiator, agreement.toTraderTransportShip!);
        Expect.IsTrue(
            HaulerClaims(scene.Negotiator, otherStack),
            "The hauler didn't claim the unsold stack"
        );

        soldStack.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "A covered loss forced a renegotiation");
        Expect.IsEmpty(agreement.lostSoldItems);
        Expect.AreEqual(FullStack, Required(agreement), "A covered loss changed required cargo");

        scene.ResumeColonistsHauling();
        yield return scene.WaitForQuestToEnd();

        Expect.AreEqual(QuestState.EndedSuccess, sale.Quest?.State, "Trade quest didn't succeed");
        Expect.AreEqual(sale.TraderCountBefore + FullStack, scene.HeldByTrader(Steel));
        Expect.AreEqual(0, scene.CountOnMap(Steel), "The stock that stood in wasn't loaded");
    }

    // Sold 120 from two stacks, 75 and 45 of 75, then hauls 40 from the second. Destroying the first
    // leaves 80 to load and 35 in the second, so spare stock has to cover the remaining 45.
    private static IEnumerator SellThenHaulFromThePartlySoldStack(
        TradeScene scene,
        Action<Thing> fullySold
    )
    {
        const int sold = 120;
        const int hauled = 40;
        scene.PlaceOnMap(Steel, FullStack * 2);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(Steel, sold);
        var agreement = scene.TradeAgreement!;
        Expect.AreEqual(2, agreement.thingsSoldToTrader.Count);
        var partlySold = agreement.thingsSoldToTrader.First(entry => entry.Count < FullStack).thing;
        fullySold(agreement.thingsSoldToTrader.First(entry => entry.thing != partlySold).thing);
        _ = agreement.toTraderTransportShip!.TransporterComp.innerContainer.TryAdd(
            partlySold.SplitOff(hauled)
        );
    }

    [Test]
    public static IEnumerator EnoughSpareStockCoversALossBesideAPartlyHauledStack()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? fullySold = null;
        yield return SellThenHaulFromThePartlySoldStack(scene, stack => fullySold = stack);
        var agreement = scene.TradeAgreement!;
        scene.PlaceOnMap(Steel, 45, SpareSteelOffset);

        fullySold!.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "Enough stock forced a renegotiation");
        Expect.IsEmpty(agreement.lostSoldItems);
        Expect.AreEqual(120, Required(agreement), "A covered loss changed required cargo");
        Expect.AreEqual(120, Recorded(agreement), "Records don't cover the sale");
    }

    // What's left of the partly hauled stack is all still needed, so it has nothing to offer.
    [Test]
    public static IEnumerator APartlyHauledStackHasNothingSpareForALoss()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? fullySold = null;
        yield return SellThenHaulFromThePartlySoldStack(scene, stack => fullySold = stack);
        var agreement = scene.TradeAgreement!;
        scene.PlaceOnMap(Steel, 15, SpareSteelOffset);

        fullySold!.Destroy();

        Expect.IsTrue(agreement.RenegotiationRequired, "A real shortage went unreported");
        Expect.AreEqual(45, agreement.lostSoldItems[0].count, "The loss has the wrong size");
        Expect.AreEqual(75, Required(agreement), "Required cargo fell by the wrong amount");
    }
}
