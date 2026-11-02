using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// Identical items tracked by quality or condition share a trade row but are separate things. Reducing
// such a row has to act on as many of them as the reduction covers, whichever of them the row
// happens to start with.
[TestFixture(TestType.Playing)]
internal sealed class SoldTrackedItemRowsTests
{
    private static ThingDef Pistol => DefDatabase<ThingDef>.GetNamed("Gun_Autopistol");

    private static List<Thing> PlacePistols(TradeScene scene, int count)
    {
        scene.PlaceOnMap(Pistol, count);
        scene.StopColonistsHauling();
        return [.. scene.Map.listerThings.ThingsOfDef(Pistol)];
    }

    private static ThingOwner Container(TradeScene scene) =>
        scene.ToTraderShuttles.First().TransporterComp.innerContainer;

    private static void Load(TradeScene scene, Thing thing)
    {
        thing.DeSpawn();
        _ = Container(scene).TryAdd(thing);
    }

    private static int RequiredCount(TradeAgreement agreement) =>
        agreement
            .ToTraderTransportShips.SelectMany(ship =>
                ship.shipThing.TryGetComp<CompTradeShuttle>().requiredSpecificItems
            )
            .Sum(item => item.count);

    private static void ExpectSaleRecordsOf(TradeAgreement agreement, int count)
    {
        Expect.AreEqual(
            count,
            agreement.thingsSoldToTrader.Sum(t => t.Count),
            "Sale records don't match the reduced sale"
        );
        Expect.AreEqual(count, RequiredCount(agreement), "Required cargo doesn't match the sale");
    }

    [Test]
    public static IEnumerator SellingFewerTakesEveryCoveredItemOffTheRecords()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePistols(scene, 3);

        yield return scene.SellAndWaitForLanding(Pistol, 3);
        var agreement = scene.TradeAgreement!;
        scene.RenegotiateSale(1);

        ExpectSaleRecordsOf(agreement, 1);
        Expect.AreEqual(1, agreement.reservedTraderThings.Sum(t => t.Count));
    }

    // The renegotiation's scan finds the unsold pistols on the map first and the sold ones aboard
    // the shuttle join the row after them, so the row starts with one that was never sold.
    [Test]
    public static IEnumerator SellingFewerWhenTheRowStartsWithAnUnsoldItemUnloadsTheExtras()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pistols = PlacePistols(scene, 5);

        yield return scene.SellAndWaitForLanding(Pistol, 3);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader.Select(t => t.thing).ToList();
        foreach (var pistol in sold)
        {
            Load(scene, pistol);
        }
        scene.RenegotiateSale(1);

        ExpectSaleRecordsOf(agreement, 1);
        Expect.AreEqual(1, scene.LoadedInShuttles(Pistol), "The extras stayed aboard unpaid");
        Expect.AreEqual(pistols.Count - 1, scene.CountOnMap(Pistol));
    }

    [Test]
    public static IEnumerator WhatStaysAboardIsWhatTheSaleStillNames()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePistols(scene, 3);

        yield return scene.SellAndWaitForLanding(Pistol, 3);
        var agreement = scene.TradeAgreement!;
        // Loaded in the opposite order to the records, as colonists are free to do.
        foreach (var pistol in agreement.thingsSoldToTrader.Select(t => t.thing).Reverse().ToList())
        {
            Load(scene, pistol);
        }
        scene.RenegotiateSale(1);

        ExpectSaleRecordsOf(agreement, 1);
        Expect.IsTrue(
            Container(scene).Contains(agreement.thingsSoldToTrader[0].thing),
            "The item still on the sale isn't the one left aboard"
        );
    }

    [Test]
    public static IEnumerator SellingFewerReleasesReservationsAcrossTheWholeRow()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePistols(scene, 4);

        yield return scene.SellAndWaitForLanding(Pistol, 3);
        var agreement = scene.TradeAgreement!;
        Load(scene, agreement.thingsSoldToTrader[0].thing);
        scene.RenegotiateSale(1);

        ExpectSaleRecordsOf(agreement, 1);
        Expect.AreEqual(
            0,
            agreement.reservedTraderThings.Where(t => t.thing.Spawned).Sum(t => t.Count),
            "Stock no longer needed stayed reserved"
        );
    }

    [Test]
    public static IEnumerator ItemsOfAnotherQualityAreLeftOutOfTheReduction()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pistols = PlacePistols(scene, 3);
        var masterwork = pistols[2];
        masterwork.TryGetComp<CompQuality>().SetQuality(QualityCategory.Masterwork, null);

        yield return scene.SellAndWaitForLanding(Pistol, 2);
        var agreement = scene.TradeAgreement!;
        Expect.IsFalse(agreement.thingsSoldToTrader.Any(t => t.thing == masterwork));
        Load(scene, masterwork);
        scene.RenegotiateSale(1);

        Expect.AreEqual(1, agreement.thingsSoldToTrader.Sum(t => t.Count));
        Expect.IsTrue(
            Container(scene).Contains(masterwork),
            "Reducing one row unloaded an item from another"
        );
    }

    [Test]
    public static IEnumerator UnsellingAMinifiedItemTakesItOffTheRequiredCargo()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pot = PlaceMinifiedPot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        Unsell(agreement, pot);

        ExpectSaleRecordsOf(agreement, 0);
        Expect.AreEqual(0, agreement.ReservedCountFor(pot), "The item stayed reserved");
    }

    [Test]
    public static IEnumerator UnsellingALoadedMinifiedItemUnloadsIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pot = PlaceMinifiedPot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        Load(scene, pot);
        Unsell(agreement, pot);

        ExpectSaleRecordsOf(agreement, 0);
        Expect.IsFalse(Container(scene).Contains(pot), "The item stayed aboard unpaid");
        Expect.IsTrue(pot.Spawned, "The item wasn't put back on the map");
    }

    [Test]
    public static IEnumerator UnsellingAMinifiedItemLeavesItsTwinOnTheSale()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pot = PlaceMinifiedPot(scene);
        var twin = PlaceMinifiedPot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader[0].thing;
        var other = sold == pot ? twin : pot;
        agreement.thingsSoldToTrader.Add(new(other, 1));
        agreement.AddReservation(other, 1);
        Unsell(agreement, sold);

        Expect.AreEqual(
            1,
            agreement.thingsSoldToTrader.Count,
            "The wrong amount came off the sale"
        );
        Expect.AreEqual(other, agreement.thingsSoldToTrader[0].thing, "The twin left the sale");
        Expect.AreEqual(
            1,
            agreement.ReservedCountFor(other),
            "The twin's reservation was released"
        );
    }

    // With no sale record to go by, the reduction falls back on the row's AnyThing, which is the
    // minified thing's inner thing.
    [Test]
    public static IEnumerator UnsellingAMinifiedItemWithoutASaleRecordTakesItOffTheRequiredCargo()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pot = PlaceMinifiedPot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        agreement.thingsSoldToTrader.Clear();
        Unsell(agreement, pot);

        ExpectSaleRecordsOf(agreement, 0);
    }

    [Test]
    public static IEnumerator UnsellingALoadedMinifiedItemWithoutASaleRecordUnloadsIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pot = PlaceMinifiedPot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        Load(scene, pot);
        agreement.thingsSoldToTrader.Clear();
        Unsell(agreement, pot);

        ExpectSaleRecordsOf(agreement, 0);
        Expect.IsFalse(Container(scene).Contains(pot), "The item stayed aboard unpaid");
    }

    private static ThingDef PlantPot => DefDatabase<ThingDef>.GetNamed("PlantPot");

    private static MinifiedThing PlaceMinifiedPot(TradeScene scene)
    {
        var minified = ThingMaker.MakeThing(PlantPot, RimWorld.ThingDefOf.Steel).MakeMinified();
        _ = GenPlace.TryPlaceThing(
            minified,
            scene.Map.Center + new IntVec3(2, 0, 0),
            scene.Map,
            ThingPlaceMode.Near
        );
        scene.Track(minified);
        return minified;
    }

    // Vanilla gives every minified thing a row of its own, so taking one off the sale leaves the
    // deal paying nothing for it, which the scene's dialog doesn't accept for a sale of one item.
    private static void Unsell(TradeAgreement agreement, Thing thing) =>
        agreement.ApplyRenegotiation([RowOf(thing, -1)], [RowOf(thing, 0)]);

    private static Tradeable RowOf(Thing thing, int count)
    {
        var row = new Tradeable();
        row.AddThing(thing, Transactor.Colony);
        row.ForceTo(count);
        return row;
    }
}
