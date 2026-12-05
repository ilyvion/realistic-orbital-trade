using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// A sale split across several shuttles: which shuttle loses required cargo first, how the cargo is
// rebuilt and assigned, and when the shuttles are cleared to take off together.
[TestFixture(TestType.Playing)]
internal sealed class SplitSaleRequiredCargoTests
{
    private const float ShuttleCapacityKg = 20f;
    private const int SteelToSell = 120;

    private static readonly FieldInfo CheckingDepartureClearanceField =
        typeof(TradeAgreement).GetField(
            "checkingDepartureClearance",
            BindingFlags.NonPublic | BindingFlags.Instance
        ) ?? throw new MissingFieldException(nameof(TradeAgreement), "checkingDepartureClearance");

    private static readonly MethodInfo SetRenegotiatingBecauseDeparting =
        typeof(Utils)
            .GetProperty(nameof(Utils.RenegotiatingBecauseDeparting))
            ?.GetSetMethod(nonPublic: true)
        ?? throw new MissingMethodException(
            nameof(Utils),
            "set_" + nameof(Utils.RenegotiatingBecauseDeparting)
        );

    private static IEnumerator SellSplitAcrossShuttles(TradeScene scene)
    {
        var steel = RimWorld.ThingDefOf.Steel;
        scene.LimitShuttleCapacity(ShuttleCapacityKg);
        scene.PlaceOnMap(steel, SteelToSell);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        Expect.GreaterThan(
            scene.TradeAgreement!.ToTraderTransportShips.Count(),
            2,
            "The sale wasn't split across at least three shuttles"
        );
    }

    private static int RequiredSteel(TransportShip ship) =>
        ship
            .ShuttleComp.requiredItems.Where(i => i.ThingDef == RimWorld.ThingDefOf.Steel)
            .Sum(i => i.Count);

    private static string RequiredSnapshot(TradeAgreement agreement) =>
        string.Join(
            "|",
            agreement.ToTraderTransportShips.Select(ship =>
                string.Join(
                    ",",
                    ship.ShuttleComp.requiredItems.Select(i => $"{i.ThingDef.defName}x{i.Count}")
                )
                + ";"
                + string.Join(
                    ",",
                    ship.shipThing.TryGetComp<CompTradeShuttle>()
                        .requiredSpecificItems.Select(i => $"{i.def.defName}x{i.count}")
                )
                + ";"
                + ship.ShuttleComp.requiredPawns.Count
            )
        );

    private static void ClearAllRequirements(TradeAgreement agreement)
    {
        foreach (var ship in agreement.ToTraderTransportShips)
        {
            ship.ShuttleComp.requiredItems.Clear();
            ship.shipThing.TryGetComp<CompTradeShuttle>().requiredSpecificItems.Clear();
            ship.ShuttleComp.requiredPawns.Clear();
        }
    }

    // B4

    // Colonists may have loaded some steel before hauling stopped, so the order is read off what
    // is actually aboard once a marker stack has been added to the first shuttle.
    private static (Thing marker, List<TransportShip> leastLoadedFirst) LoadMarkerOntoFirstShuttle(
        TradeAgreement agreement
    )
    {
        var marker = ThingMaker.MakeThing(RimWorld.ThingDefOf.Steel);
        marker.stackCount = 5;
        _ = agreement.ToTraderTransportShips.First().TransporterComp.innerContainer.TryAdd(marker);
        return (
            marker,
            [
                .. agreement.ToTraderTransportShips.OrderBy(ship =>
                    TradeAgreement.LoadedCountOf(ship, marker)
                ),
            ]
        );
    }

    [Test]
    public static IEnumerator RequiredCargoIsReducedOnTheShuttleWithTheLeastLoadedFirst()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        var (marker, order) = LoadMarkerOntoFirstShuttle(agreement);
        var before = order.Select(RequiredSteel).ToList();
        var left = 4;

        var reduced = agreement.ReduceRequiredCargo(marker, ref left);

        Expect.IsTrue(reduced);
        Expect.AreEqual(0, left);
        Expect.AreEqual(before[0] - 4, RequiredSteel(order[0]));
        Expect.AreEqual(before[1], RequiredSteel(order[1]));
        Expect.AreEqual(before[2], RequiredSteel(order[2]));
    }

    [Test]
    public static IEnumerator ReducingMoreThanOneShuttleRequiresSpillsToTheNextLeastLoaded()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        var (marker, order) = LoadMarkerOntoFirstShuttle(agreement);
        var before = order.Select(RequiredSteel).ToList();
        var left = before[0] + 3;

        _ = agreement.ReduceRequiredCargo(marker, ref left);

        Expect.AreEqual(0, left);
        Expect.AreEqual(0, RequiredSteel(order[0]));
        Expect.AreEqual(before[1] - 3, RequiredSteel(order[1]));
        Expect.AreEqual(before[2], RequiredSteel(order[2]));
    }

    [Test]
    public static IEnumerator ReducingSomethingNoShuttleRequiresChangesNothing()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        var snapshot = RequiredSnapshot(agreement);
        var gold = ThingMaker.MakeThing(RimWorld.ThingDefOf.Gold);
        var left = 4;

        var reduced = agreement.ReduceRequiredCargo(gold, ref left);

        Expect.IsFalse(reduced);
        Expect.AreEqual(4, left);
        Expect.AreEqual(snapshot, RequiredSnapshot(agreement));
    }

    [Test]
    public static IEnumerator LoadedCountCountsAMinifiedItemUnderItsInnerDef()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var ship = scene.TradeAgreement!.ToTraderTransportShips.First();
        var battery = ThingMaker.MakeThing(RimWorld.ThingDefOf.Battery);
        _ = ship.TransporterComp.innerContainer.TryAdd(battery.MakeMinified());
        var another = ThingMaker.MakeThing(RimWorld.ThingDefOf.Battery);

        Expect.AreEqual(1, TradeAgreement.LoadedCountOf(ship, another));
        Expect.AreEqual(
            0,
            TradeAgreement.LoadedCountOf(ship, ThingMaker.MakeThing(RimWorld.ThingDefOf.Gold))
        );
    }

    // Renegotiating down with cargo aboard

    private static void LoadSteel(TradeScene scene, TransportShip ship, int count)
    {
        var container = ship.TransporterComp.innerContainer;
        while (count > 0)
        {
            var stack = scene.Map.listerThings.ThingsOfDef(RimWorld.ThingDefOf.Steel).First();
            var split = stack.SplitOff(Math.Min(count, stack.stackCount));
            count -= split.stackCount;
            _ = container.TryAdd(split);
        }
    }

    private static int AboardSteel(TransportShip ship) =>
        ship
            .TransporterComp.innerContainer.Where(t => t.def == RimWorld.ThingDefOf.Steel)
            .Sum(t => t.stackCount);

    private static void ExpectEachShuttleRequiresWhatItHasAboard(
        List<TransportShip> ships,
        Func<TransportShip, int> required,
        Func<TransportShip, int> aboard
    )
    {
        for (var i = 0; i < ships.Count; i++)
        {
            Expect.AreEqual(
                aboard(ships[i]),
                required(ships[i]),
                $"Shuttle {i} requires a different amount than it has aboard"
            );
        }
    }

    [Test]
    public static IEnumerator RenegotiatingDownToWhatIsAboardLeavesEveryShuttleLoaded()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var ships = scene.TradeAgreement!.ToTraderTransportShips.ToList();
        LoadSteel(scene, ships[0], 30);
        LoadSteel(scene, ships[1], 20);

        scene.RenegotiateSale(50);

        Expect.AreEqual(50, scene.CurrentSale!.Count, "The renegotiation wasn't accepted");
        Expect.AreEqual(30, AboardSteel(ships[0]), "Goods the sale still covers were unloaded");
        Expect.AreEqual(20, AboardSteel(ships[1]), "Goods the sale still covers were unloaded");
        ExpectEachShuttleRequiresWhatItHasAboard(ships, RequiredSteel, AboardSteel);
    }

    [Test]
    public static IEnumerator RenegotiatingBelowWhatIsAboardUnloadsOnlyWhatEachShuttleHasSpare()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var ships = scene.TradeAgreement!.ToTraderTransportShips.ToList();
        LoadSteel(scene, ships[0], 30);
        LoadSteel(scene, ships[1], 20);

        scene.RenegotiateSale(5);

        Expect.AreEqual(5, scene.CurrentSale!.Count, "The renegotiation wasn't accepted");
        Expect.AreEqual(5, ships.Sum(AboardSteel), "The wrong amount stayed aboard");
        ExpectEachShuttleRequiresWhatItHasAboard(ships, RequiredSteel, AboardSteel);
    }

    [Test]
    public static IEnumerator RenegotiatingTrackedItemsDownToWhatIsAboardLeavesEveryShuttleLoaded()
    {
        var pistol = DefDatabase<ThingDef>.GetNamed("Gun_Autopistol");
        using var scene = new TradeScene(Find.CurrentMap);
        scene.LimitShuttleCapacity(4f);
        scene.PlaceOnMap(pistol, 6);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(pistol, 6);
        var agreement = scene.TradeAgreement!;
        var ships = agreement.ToTraderTransportShips.ToList();
        Expect.AreEqual(2, ships.Count, "The sale wasn't split across two shuttles");
        var sold = agreement.thingsSoldToTrader.Select(t => t.thing).ToList();
        for (var i = 0; i < 3; i++)
        {
            sold[i].DeSpawn();
            _ = ships[i < 2 ? 0 : 1].TransporterComp.innerContainer.TryAdd(sold[i]);
        }

        scene.RenegotiateSale(3);

        Expect.AreEqual(3, scene.CurrentSale!.Count, "The renegotiation wasn't accepted");
        ExpectEachShuttleRequiresWhatItHasAboard(
            ships,
            ship =>
                ship.shipThing.TryGetComp<CompTradeShuttle>()
                    .requiredSpecificItems.Where(item => item.def == pistol)
                    .Sum(item => item.count),
            ship => ship.TransporterComp.innerContainer.Count(t => t.def == pistol)
        );
    }

    // The first shuttle also requires the other row's items, so counting them as its requirement
    // for the reduced row would hide what it has spare.
    private static IEnumerator ExpectAnotherRowDoesNotHideSpareGoods(
        Action<List<Thing>> makeAnotherRow
    )
    {
        var pistol = DefDatabase<ThingDef>.GetNamed("Gun_Autopistol");
        // A trader that doesn't deal in pistols shows them on a row regardless of their condition.
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        scene.LimitShuttleCapacity(4f);
        scene.PlaceOnMap(pistol, 6);
        scene.StopColonistsHauling();
        var pistols = scene.Map.listerThings.ThingsOfDef(pistol).ToList();
        foreach (var thing in pistols)
        {
            thing.TryGetComp<CompQuality>().SetQuality(QualityCategory.Good, null);
        }
        var reducedRow = pistols.Take(4).ToList();
        var otherRow = pistols.Skip(4).ToList();
        makeAnotherRow(otherRow);

        yield return scene.SellEveryRowAndWaitForLanding(pistol);
        var ships = scene.TradeAgreement!.ToTraderTransportShips.ToList();
        Expect.AreEqual(2, ships.Count, "The sale wasn't split across two shuttles");
        var comps = ships.Select(ship => ship.shipThing.TryGetComp<CompTradeShuttle>()).ToList();
        var requirements = comps.SelectMany(comp => comp.requiredSpecificItems).ToList();
        var reducedRequirement = requirements.First(item => item.Matches(reducedRow[0]));
        var otherRequirement = requirements.First(item => item.Matches(otherRow[0]));
        comps[0].requiredSpecificItems =
        [
            reducedRequirement.WithCount(2),
            otherRequirement.WithCount(2),
        ];
        comps[1].requiredSpecificItems = [reducedRequirement.WithCount(2)];
        for (var i = 0; i < reducedRow.Count; i++)
        {
            reducedRow[i].DeSpawn();
            _ = ships[i < 2 ? 0 : 1].TransporterComp.innerContainer.TryAdd(reducedRow[i]);
        }

        scene.RenegotiateRowOf(reducedRow[0], 1);

        Expect.AreEqual(3, scene.CurrentSale!.Count, "The renegotiation wasn't accepted");
        Expect.AreEqual(
            1,
            ships.Sum(ship => ship.TransporterComp.innerContainer.Count(reducedRow.Contains)),
            "The wrong amount stayed aboard"
        );
        ExpectEachShuttleRequiresWhatItHasAboard(
            ships,
            ship =>
                ship.shipThing.TryGetComp<CompTradeShuttle>()
                    .requiredSpecificItems.Where(item => item.Matches(reducedRow[0]))
                    .Sum(item => item.count),
            ship => ship.TransporterComp.innerContainer.Count(reducedRow.Contains)
        );
        Expect.AreEqual(
            2,
            comps[0]
                .requiredSpecificItems.Where(item => item.Matches(otherRow[0]))
                .Sum(item => item.count),
            "Reducing one row changed what's required of another"
        );
    }

    [Test]
    public static IEnumerator ARowOfAnotherQualityDoesNotHideAShuttlesSpareGoods() =>
        ExpectAnotherRowDoesNotHideSpareGoods(otherRow =>
        {
            foreach (var thing in otherRow)
            {
                thing.TryGetComp<CompQuality>().SetQuality(QualityCategory.Normal, null);
            }
        });

    [Test]
    public static IEnumerator ARowInAnotherConditionDoesNotHideAShuttlesSpareGoods() =>
        ExpectAnotherRowDoesNotHideSpareGoods(otherRow =>
        {
            foreach (var thing in otherRow)
            {
                thing.HitPoints = thing.MaxHitPoints / 2;
            }
        });

    // B6

    [Test]
    public static IEnumerator RebuildingRequiredCargoWhenNothingWasLostChangesNothing()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        var before = RequiredSnapshot(agreement);

        Utils.RebuildRequiredCargo(agreement);
        var afterOnce = RequiredSnapshot(agreement);
        Utils.RebuildRequiredCargo(agreement);

        Expect.AreEqual(before, afterOnce);
        Expect.AreEqual(before, RequiredSnapshot(agreement), "Rebuilding twice doubled the cargo");
    }

    // What a sold reference that no longer resolves on load leaves behind.
    private static void LoseOnLoad(TradeAgreement agreement, ThingCountClass sold)
    {
        sold.thing = null;
        _ = agreement.RemoveUnresolvedSoldEntries();
    }

    private static void ExpectEveryShuttleRequiresWhatItHasAboard(
        List<TransportShip> ships,
        Func<TransportShip, int> required,
        Func<TransportShip, int> aboard,
        int stillSold
    )
    {
        for (var i = 0; i < ships.Count; i++)
        {
            Expect.LessThanOrEqualTo(
                aboard(ships[i]),
                required(ships[i]),
                $"Shuttle {i} no longer requires goods it has aboard"
            );
        }
        Expect.AreEqual(stillSold, ships.Sum(required), "The shuttles require the wrong total");
    }

    [Test]
    public static IEnumerator RebuildingAfterALossKeepsGoodsAboardRequiredOnTheirShuttle()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        var ships = agreement.ToTraderTransportShips.ToList();
        var sold = agreement.thingsSoldToTrader;
        Expect.GreaterThan(sold.Count, 1, "The steel wasn't sold as several stacks");
        var kept = sold.OrderByDescending(t => t.Count).First();
        LoadSteel(scene, ships[^1], RequiredSteel(ships[^1]) - AboardSteel(ships[^1]));

        LoseOnLoad(agreement, sold.First(t => t != kept));
        Utils.RebuildRequiredCargo(agreement);

        ExpectEveryShuttleRequiresWhatItHasAboard(ships, RequiredSteel, AboardSteel, kept.Count);
    }

    // The sold stack shrinks as parts of it are loaded, but the sale still covers its full count.
    [Test]
    public static IEnumerator RebuildingASingleShuttleRequiresAPartlyLoadedStacksFullCount()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        var agreement = scene.TradeAgreement!;
        var ships = agreement.ToTraderTransportShips.ToList();
        Expect.AreEqual(1, ships.Count, "The sale was split across shuttles");
        var sold = agreement.thingsSoldToTrader;
        Expect.GreaterThan(sold.Count, 1, "The steel wasn't sold as several stacks");
        var kept = sold[0];
        var loaded = kept.thing.SplitOff(kept.Count / 2);
        _ = ships[0].TransporterComp.innerContainer.TryAdd(loaded);

        LoseOnLoad(agreement, sold[1]);
        Utils.RebuildRequiredCargo(agreement);

        Expect.AreEqual(kept.Count, RequiredSteel(ships[0]));
    }

    [Test]
    public static IEnumerator RebuildingAfterALossKeepsTrackedItemsAboardRequiredOnTheirShuttle()
    {
        var pistol = DefDatabase<ThingDef>.GetNamed("Gun_Autopistol");
        using var scene = new TradeScene(Find.CurrentMap);
        scene.LimitShuttleCapacity(4f);
        scene.PlaceOnMap(pistol, 6);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(pistol, 6);
        var agreement = scene.TradeAgreement!;
        var ships = agreement.ToTraderTransportShips.ToList();
        Expect.AreEqual(2, ships.Count, "The sale wasn't split across two shuttles");
        var sold = agreement.thingsSoldToTrader.ToList();
        for (var i = 0; i < 3; i++)
        {
            sold[i].thing.DeSpawn();
            _ = ships[1].TransporterComp.innerContainer.TryAdd(sold[i].thing);
        }

        LoseOnLoad(agreement, sold[^1]);
        Utils.RebuildRequiredCargo(agreement);

        ExpectEveryShuttleRequiresWhatItHasAboard(
            ships,
            ship =>
                ship.shipThing.TryGetComp<CompTradeShuttle>()
                    .requiredSpecificItems.Where(item => item.def == pistol)
                    .Sum(item => item.count),
            ship => ship.TransporterComp.innerContainer.Count(t => t.def == pistol),
            5
        );
    }

    [Test]
    public static IEnumerator RebuildingAfterALossKeepsAPawnAboardRequiredOnItsShuttle()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        var ships = agreement.ToTraderTransportShips.ToList();
        var pawn = scene.SpawnPawn();
        agreement.pawnsSoldToTrader.Add(pawn);
        pawn.DeSpawn();
        _ = ships[^1].TransporterComp.innerContainer.TryAdd(pawn);

        LoseOnLoad(agreement, agreement.thingsSoldToTrader[0]);
        Utils.RebuildRequiredCargo(agreement);

        for (var i = 0; i < ships.Count; i++)
        {
            Expect.AreEqual(
                i == ships.Count - 1,
                ships[i].ShuttleComp.requiredPawns.Contains(pawn),
                $"Shuttle {i} has the wrong requirement for the pawn aboard the last shuttle"
            );
        }
        _ = agreement.pawnsSoldToTrader.Remove(pawn);
    }

    [Test]
    public static IEnumerator SharesBeyondTheLastShuttleLandOnIt()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        var ships = agreement.ToTraderTransportShips.ToList();
        ClearAllRequirements(agreement);
        var shares = ships.Count + 1;
        List<List<(int lineId, int count)>> plan = [];
        for (var i = 0; i < shares; i++)
        {
            plan.Add([(0, 1)]);
        }

        agreement.AssignRequiredCargo(plan);

        Expect.AreEqual(shares, ships.Sum(RequiredSteel));
        Expect.AreEqual(
            2,
            RequiredSteel(ships[^1]),
            "The extra share didn't land on the last shuttle"
        );
        Expect.AreEqual(1, RequiredSteel(ships[0]));
        Expect.IsTrue(agreement.thingsSoldToTrader[0].thing.def == steel);
    }

    // B7

    [Test]
    public static IEnumerator ShuttlesAreNotClearedWhileSomethingIsStillRequired()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;

        Expect.IsFalse(agreement.IsToTraderDepartureCleared());
        Expect.IsFalse(agreement.toTraderDepartureCleared);
    }

    [Test]
    public static IEnumerator ClearanceLatchesOnceAndSignalsOnce()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        agreement.toTraderShuttlesLoadedSignal = "RealisticOrbitalTrade.Tests.ShuttlesLoaded";
        var receiver = new CountingReceiver();
        Find.SignalManager.RegisterReceiver(receiver);
        try
        {
            ClearAllRequirements(agreement);

            Expect.IsTrue(agreement.IsToTraderDepartureCleared());
            Expect.IsTrue(agreement.toTraderDepartureCleared);
            Expect.IsTrue(agreement.IsToTraderDepartureCleared());

            Expect.AreEqual(1, receiver.Received);
        }
        finally
        {
            Find.SignalManager.DeregisterReceiver(receiver);
        }
    }

    [Test]
    public static IEnumerator ARequiredRenegotiationBlocksDepartureEvenWhenEverythingIsLoaded()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        ClearAllRequirements(agreement);
        agreement.RenegotiationRequired = true;

        Expect.IsFalse(
            agreement.ToTraderTransportShips.Any(ship => ship.ShuttleComp.AllRequiredThingsLoaded)
        );
        Expect.IsFalse(agreement.IsToTraderDepartureCleared());
        Expect.IsFalse(agreement.toTraderDepartureCleared);
    }

    [Test]
    public static IEnumerator ADepartureRenegotiationBlocksOnlyItsOwnAgreement()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        ClearAllRequirements(agreement);

        Utils.BeginRenegotiation(new TradeAgreement());
        _ = SetRenegotiatingBecauseDeparting.Invoke(null, [true]);
        Expect.IsTrue(
            agreement.ToTraderTransportShips.All(ship => ship.ShuttleComp.AllRequiredThingsLoaded),
            "Another agreement's departure renegotiation blocked this one"
        );

        Utils.BeginRenegotiation(agreement);
        _ = SetRenegotiatingBecauseDeparting.Invoke(null, [true]);
        Expect.IsFalse(
            agreement.ToTraderTransportShips.Any(ship => ship.ShuttleComp.AllRequiredThingsLoaded)
        );
    }

    [Test]
    public static IEnumerator ADespawnedShuttleBlocksClearance()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        ClearAllRequirements(agreement);
        var thing = agreement.ToTraderTransportShips.Last().shipThing;
        var position = thing.Position;
        var map = thing.Map;
        thing.DeSpawn();

        Expect.IsFalse(agreement.IsToTraderDepartureCleared());

        _ = GenSpawn.Spawn(thing, position, map);
    }

    [Test]
    public static IEnumerator ClearanceStaysLatchedWhenAShuttleLaterLeaves()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        ClearAllRequirements(agreement);
        Expect.IsTrue(agreement.IsToTraderDepartureCleared());
        var thing = agreement.ToTraderTransportShips.Last().shipThing;
        var position = thing.Position;
        var map = thing.Map;
        thing.DeSpawn();

        Expect.IsTrue(agreement.IsToTraderDepartureCleared());

        _ = GenSpawn.Spawn(thing, position, map);
    }

    [Test]
    public static IEnumerator AClearanceCheckAlreadyUnderWayDoesNotRecurse()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellSplitAcrossShuttles(scene);
        var agreement = scene.TradeAgreement!;
        CheckingDepartureClearanceField.SetValue(agreement, true);

        Expect.IsTrue(agreement.IsToTraderDepartureCleared());
        Expect.IsFalse(agreement.toTraderDepartureCleared, "A re-entrant check latched clearance");

        CheckingDepartureClearanceField.SetValue(agreement, false);
    }

    private sealed class CountingReceiver : ISignalReceiver
    {
        internal int Received;

        public void Notify_SignalReceived(Signal signal)
        {
            if (signal.tag == "RealisticOrbitalTrade.Tests.ShuttlesLoaded")
            {
                Received++;
            }
        }
    }
}
