using DevTools.Testing;
using Verse.AI;

namespace RealisticOrbitalTrade.Tests;

// What can stand in for a destroyed sold stack: stock nothing else needs, and enough of it to cover
// what the shuttles would otherwise go without. Sold stock the shuttles still need stays protected.
[TestFixture(TestType.Playing)]
internal sealed class SubstituteStockEndToEndTests
{
    private const int FullStack = 75;
    private const int LoadListCheckTicks = 120;
    private const int DroppedCount = 30;
    private static readonly IntVec3 SpareSteelOffset = new(6, 0, 0);
    private static readonly IntVec3 DroppedCargoOffset = new(-8, 0, 0);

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

    // The stacks are far enough apart that the walls around one don't replace the other.
    private static IEnumerator SellTwoStacks(TradeScene scene)
    {
        scene.PlaceOnMap(Steel, FullStack);
        scene.PlaceOnMap(Steel, FullStack, new IntVec3(-4, 0, 0));
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(Steel, FullStack * 2);
        Expect.AreEqual(2, scene.TradeAgreement!.thingsSoldToTrader.Count);
    }

    private static void ExpectProtected(TradeScene scene, TradeAgreement agreement, Thing stack)
    {
        Expect.AreEqual(FullStack, agreement.ReservedCountFor(stack), "The stock isn't reserved");
        Expect.IsFalse(scene.SpawnPawn().CanReserve(stack), "Another job can take the stock");
    }

    // Goods loaded from elsewhere release the first sold stack's reservation, as what's left to
    // load no longer needs it. Destroying the other stack makes that first stack needed again.
    [Test]
    public static IEnumerator SoldStockCoveringADestroyedStackIsProtected()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var sale = scene.CurrentSale!;
        var covering = agreement.thingsSoldToTrader[0].thing;
        var destroyed = agreement.thingsSoldToTrader[1].thing;
        scene.PlaceOnMap(Steel, FullStack, SpareSteelOffset);
        var spare = scene
            .Map.listerThings.ThingsOfDef(Steel)
            .First(stack => stack != covering && stack != destroyed);
        _ = agreement.toTraderTransportShip!.TransporterComp.innerContainer.TryAdd(
            spare.SplitOff(FullStack)
        );
        agreement.ReleaseReservationsBeyondNeed();
        Expect.AreEqual(0, agreement.ReservedCountFor(covering), "Loading released nothing");

        destroyed.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "A covered loss forced a renegotiation");
        Expect.IsEmpty(agreement.lostSoldItems);
        ExpectProtected(scene, agreement, covering);

        scene.ResumeColonistsHauling();
        yield return scene.WaitForQuestToEnd();

        Expect.AreEqual(QuestState.EndedSuccess, sale.Quest?.State, "Trade quest didn't succeed");
        Expect.AreEqual(sale.TraderCountBefore + (FullStack * 2), scene.HeldByTrader(Steel));
        Expect.AreEqual(0, scene.CountOnMap(Steel), "The covering stock wasn't loaded");
    }

    // A hauler claiming spare stock releases a sold stack's reservation in the same way. The loss
    // then takes the spare stock as a substitute, which leaves all that remains on the map needed.
    [Test]
    public static IEnumerator SoldStockBesideASubstituteIsProtected()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var covering = agreement.thingsSoldToTrader[0].thing;
        var destroyed = agreement.thingsSoldToTrader[1].thing;
        scene.PlaceOnMap(Steel, FullStack, SpareSteelOffset);
        var spare = scene
            .Map.listerThings.ThingsOfDef(Steel)
            .First(stack => stack != covering && stack != destroyed);
        scene.WallOff(covering);
        scene.WallOff(destroyed);

        // Long enough for the shuttle's periodic check to add the new stack to its load list.
        yield return scene.TickFor(LoadListCheckTicks);
        yield return StartLoading(scene, scene.Negotiator, agreement.toTraderTransportShip!);
        Expect.IsTrue(HaulerClaims(scene.Negotiator, spare), "The hauler didn't claim the spare");
        Expect.AreEqual(0, agreement.ReservedCountFor(covering), "The claim released nothing");

        destroyed.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "A covered loss forced a renegotiation");
        ExpectProtected(scene, agreement, covering);
    }

    [Test]
    public static IEnumerator SoldStockLeftAfterALossIsProtected()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var left = agreement.thingsSoldToTrader[0].thing;
        var destroyed = agreement.thingsSoldToTrader[1].thing;
        _ = agreement.ReduceReservation(left, FullStack);

        destroyed.Destroy();

        Expect.AreEqual(FullStack, agreement.lostSoldItems[0].count, "The loss has the wrong size");
        Expect.AreEqual(FullStack, Required(agreement), "Required cargo fell by the wrong amount");
        ExpectProtected(scene, agreement, left);
    }

    // A claim holds a real reservation of its own, which protection must not overlap.
    [Test]
    public static IEnumerator SoldStockThisTradesOwnHaulerClaimedIsNotReservedAgain()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        var claimed = agreement.thingsSoldToTrader[0].thing;
        var destroyed = agreement.thingsSoldToTrader[1].thing;
        scene.WallOff(destroyed);

        yield return StartLoading(scene, scene.Negotiator, agreement.toTraderTransportShip!);
        Expect.IsTrue(HaulerClaims(scene.Negotiator, claimed), "The hauler didn't claim the stack");

        destroyed.Destroy();

        Expect.AreEqual(FullStack, Required(agreement), "Required cargo fell by the wrong amount");
        Expect.AreEqual(0, agreement.ReservedCountFor(claimed), "The claimed stock was reserved");
    }

    // Sells two stacks, then waits for the shuttle's load list, which protecting dropped goods needs.
    private static IEnumerator SellTwoStacksAndAddStock(
        TradeScene scene,
        int unsold,
        Action<Thing> unsoldStack
    )
    {
        yield return SellTwoStacks(scene);
        var agreement = scene.TradeAgreement!;
        scene.PlaceOnMap(Steel, unsold, SpareSteelOffset);
        unsoldStack(
            scene
                .Map.listerThings.ThingsOfDef(Steel)
                .First(stack => agreement.thingsSoldToTrader.All(sold => sold.thing != stack))
        );
        yield return scene.TickSinglyUntil(() =>
            agreement.toTraderTransportShip!.TransporterComp.AnythingLeftToLoad
        );
    }

    // What an interrupted hauler leaves behind: goods split off a stack, back on the ground and
    // protected for the trade, with a sold stack's reservation released by the hauler's claim.
    private static Thing DropHauledGoods(TradeScene scene, Thing source, int count)
    {
        var agreement = scene.TradeAgreement!;
        _ = agreement.ReduceReservation(agreement.thingsSoldToTrader[0].thing, count);
        var dropped = source.SplitOff(count);
        scene.Track(dropped);
        _ = GenPlace.TryPlaceThing(
            dropped,
            scene.Map.Center + DroppedCargoOffset,
            scene.Map,
            ThingPlaceMode.Near
        );
        agreement.ProtectDroppedCargo(
            agreement.toTraderTransportShip!.TransporterComp,
            dropped,
            count
        );
        Expect.AreEqual(count, agreement.ReservedCountFor(dropped), "The goods aren't protected");
        Expect.AreEqual(0, RecordedOn(agreement, dropped), "Dropping recorded a sale");
        return dropped;
    }

    // The sold stack left, the unsold stack's 45 and the 30 dropped from it hold all 150 sold.
    [Test]
    public static IEnumerator DroppedGoodsHelpCoverALoss()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? unsold = null;
        yield return SellTwoStacksAndAddStock(scene, FullStack, stack => unsold = stack);
        var agreement = scene.TradeAgreement!;
        var sale = scene.CurrentSale!;
        var left = agreement.thingsSoldToTrader[0].thing;
        var dropped = DropHauledGoods(scene, unsold!, DroppedCount);

        agreement.thingsSoldToTrader[1].thing.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "Enough stock forced a renegotiation");
        Expect.IsEmpty(agreement.lostSoldItems);
        Expect.AreEqual(
            FullStack * 2,
            Required(agreement),
            "A covered loss changed required cargo"
        );
        Expect.AreEqual(FullStack, RecordedOn(agreement, left), "The sold stack's record changed");
        Expect.AreEqual(DroppedCount, RecordedOn(agreement, dropped), "Dropped goods aren't sold");
        Expect.AreEqual(
            FullStack - DroppedCount,
            RecordedOn(agreement, unsold!),
            "The unsold stack didn't stand in for the rest"
        );

        scene.ResumeColonistsHauling();
        yield return scene.WaitForQuestToEnd();

        Expect.AreEqual(QuestState.EndedSuccess, sale.Quest?.State, "Trade quest didn't succeed");
        Expect.AreEqual(sale.TraderCountBefore + (FullStack * 2), scene.HeldByTrader(Steel));
        Expect.AreEqual(0, scene.CountOnMap(Steel), "The stock covering the loss wasn't loaded");
    }

    // Dropped goods that merged into a stack make up only part of it.
    [Test]
    public static IEnumerator GoodsDroppedOntoAnUnsoldStackHelpCoverALoss()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? unsold = null;
        yield return SellTwoStacksAndAddStock(scene, FullStack, stack => unsold = stack);
        var agreement = scene.TradeAgreement!;
        _ = agreement.ReduceReservation(agreement.thingsSoldToTrader[0].thing, DroppedCount);
        agreement.ProtectDroppedCargo(
            agreement.toTraderTransportShip!.TransporterComp,
            unsold!,
            DroppedCount
        );

        agreement.thingsSoldToTrader[1].thing.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "Enough stock forced a renegotiation");
        Expect.AreEqual(FullStack * 2, Recorded(agreement), "Records don't cover the sale");
        Expect.AreEqual(FullStack, RecordedOn(agreement, unsold!), "The stack isn't all sold");
    }

    // Goods dropped from a sold stack only make up what that stack's record says it should hold, so
    // the colony's 45 + 45 + 30 is 30 short of the 150 sold.
    [Test]
    public static IEnumerator GoodsDroppedFromASoldStackDontHideAShortage()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? unsold = null;
        yield return SellTwoStacksAndAddStock(
            scene,
            FullStack - DroppedCount,
            stack => unsold = stack
        );
        var agreement = scene.TradeAgreement!;
        var dropped = DropHauledGoods(scene, agreement.thingsSoldToTrader[0].thing, DroppedCount);

        agreement.thingsSoldToTrader[1].thing.Destroy();

        Expect.IsTrue(agreement.RenegotiationRequired, "A real shortage went unreported");
        Expect.AreEqual(FullStack, agreement.lostSoldItems[0].count, "The loss has the wrong size");
        Expect.AreEqual(FullStack, Required(agreement), "Required cargo fell by the wrong amount");
        Expect.AreEqual(0, RecordedOn(agreement, dropped), "Dropped goods were sold twice");
        Expect.AreEqual(0, RecordedOn(agreement, unsold!), "Unsold stock was sold for a real loss");
    }

    // A hauler claiming the dropped goods again releases their protection, so the stack reads as
    // spare. Those goods still go towards the 150 sold, so the 45 + 30 can't also stand in for the loss.
    [Test]
    public static IEnumerator GoodsDroppedFromASoldStackAndClaimedAgainDontHideAShortage()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? unsold = null;
        yield return SellTwoStacksAndAddStock(
            scene,
            FullStack - DroppedCount,
            stack => unsold = stack
        );
        var agreement = scene.TradeAgreement!;
        var dropped = DropHauledGoods(scene, agreement.thingsSoldToTrader[0].thing, DroppedCount);
        _ = agreement.ReduceReservation(dropped, DroppedCount);

        agreement.thingsSoldToTrader[1].thing.Destroy();

        Expect.IsTrue(agreement.RenegotiationRequired, "A real shortage went unreported");
        Expect.AreEqual(FullStack, agreement.lostSoldItems[0].count, "The loss has the wrong size");
        Expect.AreEqual(FullStack, Required(agreement), "Required cargo fell by the wrong amount");
        Expect.AreEqual(0, RecordedOn(agreement, dropped), "Dropped goods were sold twice");
        Expect.AreEqual(0, RecordedOn(agreement, unsold!), "Unsold stock was sold for a real loss");
    }

    // With 45 + 30 + 75 on the map nothing is short, and the dropped goods stay part of what the
    // sold stack's record already covers.
    [Test]
    public static IEnumerator GoodsDroppedFromASoldStackAreNotSoldAgain()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? unsold = null;
        yield return SellTwoStacksAndAddStock(scene, FullStack, stack => unsold = stack);
        var agreement = scene.TradeAgreement!;
        var sale = scene.CurrentSale!;
        var dropped = DropHauledGoods(scene, agreement.thingsSoldToTrader[0].thing, DroppedCount);

        agreement.thingsSoldToTrader[1].thing.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "Enough stock forced a renegotiation");
        Expect.AreEqual(FullStack * 2, Recorded(agreement), "Records don't match the sale");
        Expect.AreEqual(0, RecordedOn(agreement, dropped), "Dropped goods were sold twice");
        Expect.AreEqual(FullStack, RecordedOn(agreement, unsold!), "The spare didn't stand in");

        scene.ResumeColonistsHauling();
        yield return scene.WaitForQuestToEnd();

        Expect.AreEqual(QuestState.EndedSuccess, sale.Quest?.State, "Trade quest didn't succeed");
        Expect.AreEqual(sale.TraderCountBefore + (FullStack * 2), scene.HeldByTrader(Steel));
        Expect.AreEqual(0, scene.CountOnMap(Steel), "The stock covering the loss wasn't loaded");
    }

    // Dropped goods that came to cover a loss are on record, so losing them is noticed in turn.
    [Test]
    public static IEnumerator LosingDroppedGoodsThatCoveredALossIsALoss()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Thing? unsold = null;
        yield return SellTwoStacksAndAddStock(scene, FullStack, stack => unsold = stack);
        var agreement = scene.TradeAgreement!;
        var dropped = DropHauledGoods(scene, unsold!, DroppedCount);
        agreement.thingsSoldToTrader[1].thing.Destroy();
        Expect.IsFalse(agreement.RenegotiationRequired, "Enough stock forced a renegotiation");

        dropped.Destroy();

        Expect.IsTrue(agreement.RenegotiationRequired, "Losing the dropped goods went unnoticed");
        Expect.AreEqual(DroppedCount, agreement.lostSoldItems[0].count);
        Expect.AreEqual(
            (FullStack * 2) - DroppedCount,
            Required(agreement),
            "Required cargo fell by the wrong amount"
        );
    }
}
