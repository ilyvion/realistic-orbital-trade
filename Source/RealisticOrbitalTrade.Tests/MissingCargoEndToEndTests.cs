using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using RealisticOrbitalTrade.Patch;
using Verse.AI;

namespace RealisticOrbitalTrade.Tests;

// A shuttle that can't finish loading says exactly what it's missing and why, in its inspect string
// and in the renegotiation dialog, and god mode can send it off regardless.
[TestFixture(TestType.Playing)]
internal sealed class MissingCargoEndToEndTests
{
    private const int SteelToSell = 50;
    private const int PartlyLoadedSteelToSell = 400;

    // Long enough for every shuttle's autoload check to have run.
    private const int AutoloadCheckTicks = 300;

    private const float ShuttleCapacityKg = 40f;
    private const int SteelForTwoShuttles = 120;
    private const int WalledInShuttleSteel = 40;

    private static readonly IntVec3 SpareSteelOffset = new(8, 0, 8);

    // Within the trade beacon's range, so the steel can be sold.
    private static readonly IntVec3 InRangeSteelOffset = new(5, 0, 5);
    private static readonly IntVec3 OtherInRangeSteelOffset = new(-5, 0, 5);

    private static List<Thing> SteelOnMap(TradeScene scene) =>
        [.. scene.Map.listerThings.ThingsOfDef(RimWorld.ThingDefOf.Steel)];

    private static CompTradeShuttle FirstShuttle(TradeScene scene) =>
        scene.CurrentSale!.Shuttles.First().shipThing.TryGetComp<CompTradeShuttle>();

    private static IEnumerator SellForbidAndWaitForCheck(TradeScene scene)
    {
        scene.StopColonistsHauling();
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(RimWorld.ThingDefOf.Steel, SteelToSell);
        foreach (var steel in SteelOnMap(scene))
        {
            steel.SetForbidden(true, warnOnFail: false);
        }
        yield return scene.TickFor(AutoloadCheckTicks);
    }

    [Test]
    public static IEnumerator ForbiddenGoodsAreNamedInTheInspectString()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellForbidAndWaitForCheck(scene);

        var comp = FirstShuttle(scene);
        var shortfall = comp.requiredItemShortfalls.Single();
        Expect.AreEqual(RequiredItemShortfallReason.Forbidden, shortfall.Reason);
        Expect.AreEqual(SteelToSell, shortfall.Item.count);
        Expect.IsTrue(
            comp.CompInspectStringExtra()!
                .Contains(shortfall.Label, StringComparison.OrdinalIgnoreCase),
            "The inspect string doesn't name the forbidden goods"
        );
    }

    [Test]
    public static IEnumerator GoodsOutsideTheHomeAreaAreReportedAsSuch()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(RimWorld.ThingDefOf.Steel, SteelToSell);

        var cells = SteelOnMap(scene).Select(steel => steel.Position).ToList();
        foreach (var cell in cells)
        {
            scene.Map.areaManager.Home[cell] = false;
        }
        yield return scene.TickFor(AutoloadCheckTicks);

        Expect.AreEqual(
            RequiredItemShortfallReason.OutsideHome,
            FirstShuttle(scene).requiredItemShortfalls.Single().Reason
        );

        foreach (var cell in cells)
        {
            scene.Map.areaManager.Home[cell] = true;
        }
    }

    [Test]
    public static IEnumerator GoodsBehindAForbiddenDoorAreReportedAsOutOfReach()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(RimWorld.ThingDefOf.Steel, SteelToSell);

        scene.WallOffStacksOf(RimWorld.ThingDefOf.Steel, withForbiddenDoor: true);
        yield return scene.TickFor(AutoloadCheckTicks);

        var comp = FirstShuttle(scene);
        var shortfall = comp.requiredItemShortfalls.Single();
        Expect.AreEqual(RequiredItemShortfallReason.OutOfReach, shortfall.Reason);
        Expect.AreEqual(SteelToSell, shortfall.Item.count);
        Expect.IsTrue(
            comp.CompInspectStringExtra()!
                .Contains(
                    "RealisticOrbitalTrade.RequiredItemsOutOfReachInspectString".Translate(),
                    StringComparison.Ordinal
                ),
            "The inspect string doesn't say the goods are out of reach"
        );
    }

    [Test]
    public static IEnumerator WalledOffGoodsAreReportedAsOutOfReach()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(RimWorld.ThingDefOf.Steel, SteelToSell);

        scene.WallOffStacksOf(RimWorld.ThingDefOf.Steel, withForbiddenDoor: false);
        yield return scene.TickFor(AutoloadCheckTicks);

        Expect.AreEqual(
            RequiredItemShortfallReason.OutOfReach,
            FirstShuttle(scene).requiredItemShortfalls.Single().Reason
        );
    }

    [Test]
    public static IEnumerator AWalledOffShuttleIsBlamedRatherThanTheGoods()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(RimWorld.ThingDefOf.Steel, SteelToSell);

        var comp = FirstShuttle(scene);
        scene.WallOff(comp.parent);
        yield return scene.TickFor(AutoloadCheckTicks);

        var shortfall = comp.requiredItemShortfalls.Single();
        Expect.AreEqual(RequiredItemShortfallReason.ShuttleOutOfReach, shortfall.Reason);
        Expect.AreEqual(SteelToSell, shortfall.Item.count);
        var inspect = comp.CompInspectStringExtra()!;
        Expect.IsTrue(
            inspect.Contains(
                "RealisticOrbitalTrade.RequiredItemsShuttleOutOfReachInspectString".Translate(),
                StringComparison.Ordinal
            ),
            "The inspect string doesn't say the shuttle is out of reach"
        );
        Expect.IsFalse(
            inspect.Contains(
                "RealisticOrbitalTrade.RequiredItemsOutOfReachInspectString".Translate(),
                StringComparison.Ordinal
            ),
            "The inspect string blames the path to the goods"
        );
    }

    [Test]
    public static IEnumerator GoodsNobodyCanReachStayOutOfReachWhenTheShuttleIsWalledOffToo()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);

        var comp = FirstShuttle(scene);
        scene.WallOff(comp.parent);
        scene.WallOffStacksOf(steel, withForbiddenDoor: false);
        yield return scene.TickFor(AutoloadCheckTicks);

        Expect.AreEqual(
            RequiredItemShortfallReason.OutOfReach,
            comp.requiredItemShortfalls.Single().Reason
        );
    }

    [Test]
    public static IEnumerator LostGoodsAreSubstitutedWhileTheShuttleIsWalledOff()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(steel, SteelToSell);
        scene.PlaceOnMap(steel, SteelToSell, SpareSteelOffset);
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);

        scene.WallOff(FirstShuttle(scene).parent);
        var agreement = scene.TradeAgreement!;
        agreement.thingsSoldToTrader.First().thing.Destroy();

        Expect.IsFalse(agreement.RenegotiationRequired, "The spare stock didn't replace the loss");
    }

    [Test]
    public static IEnumerator LostGoodsArentSubstitutedWithStockNobodyCanReachWhileTheShuttleIsWalledOff()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(steel, SteelToSell);
        scene.PlaceOnMap(steel, SteelToSell, SpareSteelOffset);
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);

        scene.WallOff(FirstShuttle(scene).parent);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader.First().thing;
        foreach (var stack in SteelOnMap(scene).Where(stack => stack != sold))
        {
            scene.WallOff(stack);
        }
        sold.Destroy();

        Expect.IsTrue(agreement.RenegotiationRequired, "Stock nobody can reach replaced the loss");
    }

    [Test]
    public static void WallingOffGoodsMovesColonistsOutOfTheRing()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        var stack = SteelOnMap(scene).Single();
        var ring = stack.OccupiedRect().ExpandedBy(1);
        var onDoorCell = scene.Negotiator;
        var onStack = scene.SpawnPawn();
        var onWallCell = scene.SpawnPawn();
        scene.MoveColonist(onDoorCell, TradeScene.DoorCellOf(stack));
        scene.MoveColonist(onStack, stack.Position);
        scene.MoveColonist(onWallCell, ring.Corners.First());

        scene.WallOff(stack, withForbiddenDoor: true);

        foreach (var colonist in new[] { onDoorCell, onStack, onWallCell })
        {
            Expect.IsFalse(ring.Contains(colonist.Position), "A colonist was left in the ring");
            Expect.IsFalse(
                colonist.CanReach(stack, PathEndMode.Touch, Danger.Deadly),
                "A colonist can still reach the walled off goods"
            );
        }
    }

    // Regression guard: a colonist in a mental state ignores forbidden doors, so goods behind one
    // counted as within reach.
    [Test]
    public static void AColonistInAMentalStateDoesntMakeGoodsBehindAForbiddenDoorReachable()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        var stack = SteelOnMap(scene).Single();
        scene.WallOff(stack, withForbiddenDoor: true);

        var started = scene.Negotiator.mindState.mentalStateHandler.TryStartMentalState(
            MentalStateDefOf.Wander_Psychotic,
            forced: true,
            forceWake: true
        );

        Expect.IsTrue(started, "The mental state didn't start");
        Expect.IsTrue(
            scene.Negotiator.CanReach(stack, PathEndMode.Touch, Danger.Deadly),
            "A colonist in a mental state respects the forbidden door"
        );
        Expect.IsFalse(
            CompTradeShuttle.ReachableByLoaders(scene.Map, null, null)(stack),
            "A colonist who can't work counted as able to load"
        );
    }

    [Test]
    public static IEnumerator ShortagesAreStillReportedWithoutANegotiator()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellForbidAndWaitForCheck(scene);
        var comp = FirstShuttle(scene);

        var agreement = scene.TradeAgreement!;
        var negotiator = agreement.negotiator;
        agreement.negotiator = new Pawn();
        agreement.NegotiatorUnavailableLetterSent = true;
        yield return scene.TickFor(AutoloadCheckTicks);

        var inspect = comp.CompInspectStringExtra()!;
        agreement.negotiator = negotiator;

        var shortfall = comp.requiredItemShortfalls.Single();
        Expect.AreEqual(RequiredItemShortfallReason.Forbidden, shortfall.Reason);
        Expect.AreEqual(SteelToSell, shortfall.Item.count);
        Expect.IsTrue(
            inspect.Contains(
                "RealisticOrbitalTrade.NegotiatorUnavailableInspectString".Translate(),
                StringComparison.Ordinal
            ),
            "The inspect string doesn't say the negotiator is gone"
        );
    }

    [Test]
    public static IEnumerator SaleCompletesAfterTheNegotiatorDiesAndTheirCorpseIsDestroyed()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);

        var negotiator = scene.SpawnPawn();
        negotiator.Kill(null);
        negotiator.Corpse.Destroy();
        var agreement = scene.TradeAgreement!;
        agreement.negotiator = negotiator;
        yield return scene.WaitForQuestToEnd();

        scene.ExpectSaleCompleted();
    }

    [Test]
    public static IEnumerator LostGoodsAreSubstitutedWithoutANegotiator()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(steel, SteelToSell);
        scene.PlaceOnMap(steel, SteelToSell, SpareSteelOffset);
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);

        var agreement = scene.TradeAgreement!;
        var negotiator = agreement.negotiator;
        agreement.negotiator = new Pawn();
        agreement.NegotiatorUnavailableLetterSent = true;
        agreement.thingsSoldToTrader.First().thing.Destroy();
        agreement.negotiator = negotiator;

        Expect.IsFalse(agreement.RenegotiationRequired, "The spare stock didn't replace the loss");
    }

    [Test]
    public static IEnumerator LostGoodsArentSubstitutedWithStockColonistsCantReach()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(steel, SteelToSell);
        scene.PlaceOnMap(steel, SteelToSell, SpareSteelOffset);
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);

        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader.First().thing;
        foreach (var stack in SteelOnMap(scene).Where(stack => stack != sold))
        {
            scene.WallOff(stack);
        }
        sold.Destroy();

        Expect.IsTrue(
            agreement.RenegotiationRequired,
            "Stock colonists can't reach replaced the loss"
        );
    }

    [Test]
    public static IEnumerator SplitSaleCountsForbiddenStockOnlyOnce()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.LimitShuttleCapacity(ShuttleCapacityKg);
        scene.PlaceOnMap(steel, SteelForTwoShuttles);
        yield return scene.SellAndWaitForLanding(steel, SteelForTwoShuttles);
        var sale = scene.CurrentSale!;
        Expect.GreaterThan(sale.ShuttleCount, 1, "The sale wasn't split");

        var forbiddenStack = SteelOnMap(scene).OrderBy(stack => stack.stackCount).First();
        forbiddenStack.SetForbidden(true, warnOnFail: false);
        yield return scene.TickFor(AutoloadCheckTicks);

        var shortfalls = sale
            .Shuttles.SelectMany(ship =>
                ship.shipThing.TryGetComp<CompTradeShuttle>().requiredItemShortfalls
            )
            .ToList();
        Expect.AreEqual(forbiddenStack.stackCount, shortfalls.Sum(s => s.Item.count));
        Expect.IsTrue(
            shortfalls.All(s => s.Reason == RequiredItemShortfallReason.Forbidden),
            "Forbidden stock was blamed on something else"
        );
    }

    // Sells steel across two shuttles and walls the last one in with a colonist of its own, so each
    // shuttle has different loaders. stockForWalledInShuttle is how much of the steel goes in with it.
    private static IEnumerator SellAcrossSeparatedShuttles(
        TradeScene scene,
        int stockForWalledInShuttle
    )
    {
        var steel = RimWorld.ThingDefOf.Steel;
        scene.StopColonistsHauling();
        scene.LimitShuttleCapacity(ShuttleCapacityKg);
        scene.PlaceOnMap(steel, SteelForTwoShuttles - stockForWalledInShuttle, InRangeSteelOffset);
        scene.PlaceOnMap(steel, stockForWalledInShuttle, OtherInRangeSteelOffset);
        scene.ReserveLandingSpotsWithRoomForWalls(2);
        yield return scene.SellAndWaitForLanding(steel, SteelForTwoShuttles);
        TradeScene.ExpectShuttlesLandedOnReservedSpots();

        // An exception in this nested coroutine would hang the test runner, so nothing below may
        // throw when the sale isn't what was expected.
        var shuttles = scene.CurrentSale!.Shuttles;
        Expect.AreEqual(2, shuttles.Count, "The sale wasn't split across two shuttles");
        var stockToMove = SteelOnMap(scene)
            .FirstOrDefault(stack => stack.stackCount == stockForWalledInShuttle);
        Expect.IsNotNull(stockToMove, "The steel for the walled in shuttle wasn't found");
        if (shuttles.Count != 2 || stockToMove == null)
        {
            yield break;
        }

        var walledIn = shuttles[1];
        Expect.AreEqual(
            WalledInShuttleSteel,
            walledIn
                .ShuttleComp.requiredItems.Where(item => item.ThingDef == steel)
                .Sum(item => item.Count)
        );
        scene.WallInRoomAround(walledIn.shipThing, scene.Negotiator, stockToMove);
        yield return scene.TickFor(AutoloadCheckTicks);
    }

    private static List<RequiredItemShortfall> ShortfallsOf(TransportShip ship) =>
        ship.shipThing.TryGetComp<CompTradeShuttle>().requiredItemShortfalls;

    // Regression guard: every shuttle's goods were judged by who could reach the shuttle that ran
    // the check, so the walled in steel read as out of reach, or the rest of it did.
    [Test]
    public static IEnumerator SeparatedShuttlesAreEachJudgedByTheirOwnLoaders()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAcrossSeparatedShuttles(scene, WalledInShuttleSteel);

        var shuttles = scene.CurrentSale!.Shuttles;
        Expect.IsEmpty(ShortfallsOf(shuttles[0]));
        Expect.IsEmpty(ShortfallsOf(shuttles[1]));
    }

    [Test]
    public static IEnumerator SteelOnTheOtherSideOfAWallIsOutOfReachOnlyForTheShuttleItCantGetTo()
    {
        const int Inside = WalledInShuttleSteel - 10;
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAcrossSeparatedShuttles(scene, Inside);

        var shuttles = scene.CurrentSale!.Shuttles;
        Expect.IsEmpty(ShortfallsOf(shuttles[0]));
        Expect.AreEqual(1, ShortfallsOf(shuttles[1]).Count);
        var shortfall = ShortfallsOf(shuttles[1]).Single();
        Expect.AreEqual(RequiredItemShortfallReason.OutOfReach, shortfall.Reason);
        Expect.AreEqual(10, shortfall.Item.count);
    }

    [Test]
    public static IEnumerator FixingTheProblemClearsTheShortfall()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellForbidAndWaitForCheck(scene);
        foreach (var steel in SteelOnMap(scene))
        {
            steel.SetForbidden(false, warnOnFail: false);
        }

        yield return scene.TickFor(AutoloadCheckTicks);

        Expect.IsEmpty(FirstShuttle(scene).requiredItemShortfalls);
    }

    [Test]
    public static IEnumerator RenegotiationFlagsTheRowOfGoodsThatCantBeLoaded()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellForbidAndWaitForCheck(scene);
        var agreement = scene.TradeAgreement!;

        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            yield break;
        }

        var deal = TradeSession.deal;
        var steelRow = deal.AllTradeables.First(t =>
            t.ThingDef == RimWorld.ThingDefOf.Steel && t.CountToTransfer < 0
        );
        var flagged = Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(steelRow);
        Expect.AreEqual(RequiredItemShortfallReason.Forbidden, flagged?.Reason);
        Expect.IsNull(
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(deal.CurrencyTradeable),
            "A row unrelated to the shortfall was flagged"
        );

        steelRow.ForceTo(0);
        Expect.IsNull(
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(steelRow),
            "A row no longer being sold is still flagged"
        );

        dialog.Close(doCloseSound: false);
    }

    private static ThingDef Pistol => DefDatabase<ThingDef>.GetNamed("Gun_Autopistol");

    // Sells two identical pistols, then damages one past tolerance, which puts them on separate rows
    // in a renegotiation. Returns the damaged pistol and the intact one.
    private static IEnumerator SellTwoPistolsAndDamageOne(
        TradeScene scene,
        Action<Thing, Thing> done
    )
    {
        scene.StopColonistsHauling();
        scene.PlaceOnMap(Pistol, 2);
        yield return scene.SellAndWaitForLanding(Pistol, 2);
        var pistols = scene.Map.listerThings.ThingsOfDef(Pistol);
        var damaged = pistols[0];
        var intact = pistols[1];
        damaged.HitPoints = damaged.MaxHitPoints / 2;
        done(damaged, intact);
    }

    private static Tradeable SoldRowOf(Thing thing) =>
        TradeSession.deal.AllTradeables.First(t =>
            t.CountToTransfer < 0 && t.thingsColony.Contains(thing)
        );

    // A trader that buys pistols, since rows of goods a trader won't buy ignore condition.
    private static TradeScene NewPistolScene() =>
        new(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");

    [Test]
    public static IEnumerator RenegotiationLeavesTheIntactRowUnflaggedWhenAnItemIsDamaged()
    {
        using var scene = NewPistolScene();
        Thing damaged = null!;
        Thing intact = null!;
        yield return SellTwoPistolsAndDamageOne(
            scene,
            (d, i) =>
            {
                damaged = d;
                intact = i;
            }
        );
        yield return scene.TickFor(AutoloadCheckTicks);
        var agreement = scene.TradeAgreement!;

        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            yield break;
        }

        Expect.IsFalse(
            SoldRowOf(damaged) == SoldRowOf(intact),
            "The damaged and intact items share a row"
        );
        Expect.AreEqual(
            RequiredItemShortfallReason.ConditionChanged,
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(SoldRowOf(damaged))?.Reason
        );
        Expect.IsNull(
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(SoldRowOf(intact)),
            "The row of an intact item was flagged because of a damaged one"
        );

        dialog.Close(doCloseSound: false);
    }

    [Test]
    public static IEnumerator RenegotiationExplainsEachRowByItsOwnShortfall()
    {
        using var scene = NewPistolScene();
        Thing damaged = null!;
        Thing intact = null!;
        yield return SellTwoPistolsAndDamageOne(
            scene,
            (d, i) =>
            {
                damaged = d;
                intact = i;
            }
        );
        intact.SetForbidden(true, warnOnFail: false);
        yield return scene.TickFor(AutoloadCheckTicks);
        var agreement = scene.TradeAgreement!;

        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            yield break;
        }

        Expect.AreEqual(
            RequiredItemShortfallReason.ConditionChanged,
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(SoldRowOf(damaged))?.Reason
        );
        Expect.AreEqual(
            RequiredItemShortfallReason.Forbidden,
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(SoldRowOf(intact))?.Reason
        );

        dialog.Close(doCloseSound: false);
    }

    // Regression guard: a healthy item sold under a different requirement also fails the drifted
    // item's hit point match, so its row was flagged too.
    [Test]
    public static IEnumerator RenegotiationLeavesAHealthyRowSoldUnderAnotherRequirementUnflagged()
    {
        using var scene = NewPistolScene();
        scene.StopColonistsHauling();
        scene.PlaceOnMap(Pistol, 2);
        var pistols = scene.Map.listerThings.ThingsOfDef(Pistol);
        var drifted = pistols[0];
        var healthy = pistols[1];
        healthy.HitPoints = healthy.MaxHitPoints / 2;
        yield return scene.SellEveryRowAndWaitForLanding(Pistol);
        drifted.HitPoints = drifted.MaxHitPoints * 7 / 10;
        yield return scene.TickFor(AutoloadCheckTicks);
        var agreement = scene.TradeAgreement!;

        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            yield break;
        }

        Expect.AreEqual(
            RequiredItemShortfallReason.ConditionChanged,
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(SoldRowOf(drifted))?.Reason
        );
        Expect.IsNull(
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(SoldRowOf(healthy)),
            "The row of a healthy item was flagged because of another row's damaged item"
        );

        dialog.Close(doCloseSound: false);
    }

    [Test]
    public static IEnumerator RenegotiationFlagsTheSoldRowWhenAnUnsoldItemIsAlsoDamaged()
    {
        using var scene = NewPistolScene();
        scene.StopColonistsHauling();
        scene.PlaceOnMap(Pistol, 2);
        yield return scene.SellAndWaitForLanding(Pistol, 1);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader.Single().thing;
        var unsold = scene.Map.listerThings.ThingsOfDef(Pistol).First(t => t != sold);
        sold.HitPoints = sold.MaxHitPoints / 4;
        unsold.HitPoints = unsold.MaxHitPoints / 2;
        yield return scene.TickFor(AutoloadCheckTicks);

        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            yield break;
        }

        Expect.AreEqual(
            RequiredItemShortfallReason.ConditionChanged,
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(SoldRowOf(sold))?.Reason
        );
        Expect.IsNull(
            Rimworld_TradeUI_DrawTradeableRow.RenegotiationShortfallFor(
                TradeSession.deal.AllTradeables.First(t => t.thingsColony.Contains(unsold))
            ),
            "A row with nothing sold from it was flagged"
        );

        dialog.Close(doCloseSound: false);
    }

    [Test]
    public static IEnumerator LoadedShuttleSaysItIsWaitingForTheOthers()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.LimitShuttleCapacity(ShuttleCapacityKg);
        scene.PlaceOnMap(steel, SteelForTwoShuttles);
        yield return scene.SellAndWaitForLanding(steel, SteelForTwoShuttles);

        var shuttles = scene.CurrentSale!.Shuttles;
        Expect.GreaterThan(shuttles.Count, 1, "The sale wasn't split across shuttles");
        var loaded = shuttles[0];
        var notLoaded = shuttles[1];
        var owed = loaded.ShuttleComp.requiredItems.Single(item => item.ThingDef == steel).Count;
        while (owed > 0)
        {
            var stack = SteelOnMap(scene).First();
            var taken = stack.SplitOff(Math.Min(owed, stack.stackCount));
            owed -= taken.stackCount;
            Expect.IsTrue(loaded.TransporterComp.innerContainer.TryAdd(taken));
        }

        var agreement = scene.TradeAgreement!;
        Expect.AreEqual(shuttles.Count - 1, agreement.OtherShuttlesStillLoading(loaded.shipThing));
        Expect.AreEqual(0, agreement.OtherShuttlesStillLoading(notLoaded.shipThing));
        Expect.IsTrue(
            loaded
                .shipThing.TryGetComp<CompTradeShuttle>()
                .CompInspectStringExtra()!
                .Contains(
                    "RealisticOrbitalTrade.WaitingForOtherShuttlesInspectString".Translate(
                        shuttles.Count - 1
                    ),
                    StringComparison.Ordinal
                ),
            "The loaded shuttle doesn't say what it's waiting for"
        );
    }

    [Test]
    public static IEnumerator ForceLoadingCompleteOnlyOfferedInGodMode()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(RimWorld.ThingDefOf.Steel, SteelToSell);

        string label = "RealisticOrbitalTrade.ForceLoadingComplete".Translate();
        var comp = FirstShuttle(scene);
        var previousGodMode = DebugSettings.godMode;
        try
        {
            DebugSettings.godMode = false;
            Expect.IsFalse(
                comp.CompGetGizmosExtra().OfType<Command>().Any(g => g.defaultLabel == label)
            );
            DebugSettings.godMode = true;
            Expect.IsTrue(
                comp.CompGetGizmosExtra().OfType<Command>().Any(g => g.defaultLabel == label)
            );
        }
        finally
        {
            DebugSettings.godMode = previousGodMode;
        }
    }

    [Test]
    public static IEnumerator ForcingAnEmptyShuttleOffKeepsTheGoodsAndStillPays()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.PlaceOnMap(steel, SteelToSell);
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);

        scene.TradeAgreement!.ForceToTraderLoadingComplete();
        yield return scene.WaitForQuestToEnd();

        var sale = scene.CurrentSale!;
        sale.Count = 0;
        scene.ExpectSaleCompleted();
        Expect.AreEqual(SteelToSell, scene.CountOnMap(steel), "The colony lost the unloaded goods");
    }

    [Test]
    public static IEnumerator ForcingAPartlyLoadedSaleHandsOverWhatWasLoaded()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, PartlyLoadedSteelToSell);
        yield return scene.SellAndWaitForLanding(steel, PartlyLoadedSteelToSell);
        yield return scene.WaitForPartialLoad();
        scene.StopColonistsHauling();

        var loaded = scene.LoadedInShuttles(steel);
        scene.TradeAgreement!.ForceToTraderLoadingComplete();
        yield return scene.WaitForQuestToEnd();

        var sale = scene.CurrentSale!;
        sale.Count = loaded;
        scene.ExpectSaleCompleted();
    }

    [Test]
    public static IEnumerator ForcingASplitSaleSendsEveryShuttleOff()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.StopColonistsHauling();
        scene.LimitShuttleCapacity(ShuttleCapacityKg);
        scene.PlaceOnMap(steel, SteelForTwoShuttles);
        yield return scene.SellAndWaitForLanding(steel, SteelForTwoShuttles);
        Expect.GreaterThan(scene.CurrentSale!.ShuttleCount, 1, "The sale wasn't split");

        scene.TradeAgreement!.ForceToTraderLoadingComplete();
        yield return scene.WaitForQuestToEnd();

        scene.CurrentSale.Count = 0;
        scene.ExpectSaleCompleted();
    }
}
