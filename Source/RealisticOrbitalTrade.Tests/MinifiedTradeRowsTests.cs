using DevTools.Testing;
using RealisticOrbitalTrade.Core;

namespace RealisticOrbitalTrade.Tests;

// Vanilla gives every minified thing a trade row of its own, whose AnyThing is the inner thing.
[TestFixture(TestType.Playing)]
internal sealed class MinifiedTradeRowsTests
{
    private static ThingDef PlantPot => DefDatabase<ThingDef>.GetNamed("PlantPot");

    private static MinifiedThing NewPot() =>
        ThingMaker.MakeThing(PlantPot, RimWorld.ThingDefOf.Steel).MakeMinified();

    private static Tradeable RowOf(Thing thing, int count = 0)
    {
        Tradeable row = new();
        row.AddThing(thing, Transactor.Colony);
        row.ForceTo(count);
        return row;
    }

    private static TradeAgreement NewTradeAgreement()
    {
        var agreement = new TradeAgreement();
        agreement.thingsSoldToPlayer = new ThingOwner<Thing>(agreement);
        agreement.tradeDeliveryMethod = new TradeDeliveryMethod_DropPod(agreement);
        return agreement;
    }

    private static MinifiedThing PlacePot(TradeScene scene)
    {
        var pot = NewPot();
        _ = GenPlace.TryPlaceThing(
            pot,
            scene.Map.Center + new IntVec3(2, 0, 0),
            scene.Map,
            ThingPlaceMode.Near
        );
        scene.Track(pot);
        return pot;
    }

    private static void Load(TradeScene scene, Thing thing)
    {
        thing.DeSpawn();
        _ = scene.ToTraderShuttles.First().TransporterComp.innerContainer.TryAdd(thing);
    }

    [Test]
    public static void AMinifiedThingMatchesItsOwnRow()
    {
        var pot = NewPot();
        var twin = NewPot();
        var row = RowOf(pot);

        var match = TradeAgreement.MatchingTradeable(pot, [RowOf(twin), row]);

        Expect.IsTrue(ReferenceEquals(row, match));
    }

    [Test]
    public static void AMinifiedThingDoesntMatchItsTwinsRow()
    {
        var match = TradeAgreement.MatchingTradeable(NewPot(), [RowOf(NewPot())]);

        Expect.IsNull(match);
    }

    [Test]
    public static void ARowsInnerThingMatchesItsOwnRowRatherThanItsTwins()
    {
        var row = RowOf(NewPot());

        var match = TradeAgreement.MatchingTradeable(row.AnyThing, [RowOf(NewPot()), row]);

        Expect.IsTrue(ReferenceEquals(row, match));
    }

    [Test]
    public static void SumMatchingStackCountsCountsOnlyTheRowsOwnMinifiedThing()
    {
        var pot = NewPot();

        var count = TradeAgreement.SumMatchingStackCounts(RowOf(pot), [pot, NewPot()]);

        Expect.AreEqual(1, count);
    }

    [Test]
    public static void MergingASoldMinifiedThingUsesTheRowTheScanFound()
    {
        var pot = NewPot();
        var agreement = NewTradeAgreement();
        agreement.thingsSoldToTrader.Add(new ThingCountClass(pot, 1));
        List<Tradeable> tradeables = [RowOf(NewPot()), RowOf(pot)];

        agreement.MergeAgreedTradeablesInto(tradeables);

        Expect.AreEqual(2, tradeables.Count, "The sold thing got a second row");
        Expect.AreEqual(0, tradeables[0].CountToTransfer, "The sale landed on the twin's row");
        Expect.AreEqual(-1, tradeables[1].CountToTransfer);
    }

    [Test]
    public static void ClampingKeepsOnlyTheMinifiedThingsAboard()
    {
        var aboard = NewPot();
        var row = RowOf(aboard, -1);
        var otherRow = RowOf(NewPot(), -1);

        TradeAgreement.ClampSoldTradeablesToLoaded([otherRow, row], [aboard]);

        Expect.AreEqual(-1, row.CountToTransfer, "A loaded thing came off the sale");
        Expect.AreEqual(
            0,
            otherRow.CountToTransfer,
            "A thing that isn't aboard stayed on the sale"
        );
    }

    [Test]
    public static void RenegotiatingIdenticalMinifiedThingsComparesEachRowWithItself()
    {
        var pot = NewPot();
        var twin = NewPot();
        List<Tradeable> original = [RowOf(pot, -1), RowOf(twin, 0)];
        var newTwinRow = RowOf(twin, 0);
        List<Tradeable> deal = [newTwinRow, RowOf(pot, -1)];

        var changes = TradeAgreement.ComputeRenegotiationChanges(original, deal);

        Expect.IsEmpty(changes);
    }

    [Test]
    public static IEnumerator ALandedShuttleStillNeedsASoldMinifiedThing()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader[0].thing;

        Expect.AreEqual(1, agreement.StillNeededFromColony(RowOf(sold)));
    }

    [Test]
    public static IEnumerator ALandedShuttleDoesntNeedAnUnsoldTwin()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pot = PlacePot(scene);
        var twin = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        var unsold = agreement.thingsSoldToTrader[0].thing == pot ? twin : pot;

        Expect.AreEqual(0, agreement.StillNeededFromColony(RowOf(unsold)));
    }

    [Test]
    public static IEnumerator ALandedShuttleNoLongerNeedsAMinifiedThingAboard()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader[0].thing;
        Load(scene, sold);

        Expect.AreEqual(0, agreement.StillNeededFromColony(RowOf(sold)));
    }

    [Test]
    public static IEnumerator ASoldMinifiedThingStaysReservedOnceTheShuttleLands()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        var sold = agreement.thingsSoldToTrader[0].thing;

        agreement.ReleaseReservationsBeyondNeed();

        Expect.AreEqual(1, agreement.ReservedCountFor(sold), "The reservation was released");
    }

    [Test]
    public static IEnumerator ASecondTraderIsOnlyOfferedTheUnsoldMinifiedThing()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePot(scene);
        _ = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var secondTrader = scene.AddTrader();

        Expect.AreEqual(1, scene.OfferedForSaleTo(secondTrader, PlantPot));
    }

    [Test]
    public static IEnumerator RenegotiatingShowsASoldMinifiedThingOnASingleRow()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePot(scene);
        _ = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var (rows, _) = scene.DealInRenegotiation(PlantPot);

        Expect.AreEqual(2, rows.Count, "A sold minified thing got a second row");
        Expect.AreEqual(-1, rows.Sum());
    }

    [Test]
    public static void LostMinifiedThingsOfDifferentStuffStaySeparate()
    {
        var steelPot = NewPot();
        var woodPot = ThingMaker.MakeThing(PlantPot, RimWorld.ThingDefOf.WoodLog).MakeMinified();
        List<TradeAgreement.LostTradeItemRecord> records =
        [
            TradeAgreement.LostTradeItemRecord.ForThing(steelPot, 1),
        ];

        TradeAgreement.LostTradeItemRecord.AddOrMerge(
            records,
            TradeAgreement.LostTradeItemRecord.ForThing(woodPot, 1)
        );

        Expect.AreEqual(2, records.Count, "Different packed furniture merged into one entry");
    }

    [Test]
    public static IEnumerator ADestroyedSoldMinifiedThingIsRecordedAsTheFurnitureInside()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        agreement.thingsSoldToTrader[0].thing.Destroy();

        Expect.AreEqual(1, agreement.lostSoldItems.Count);
        var lost = agreement.lostSoldItems[0];
        Expect.IsTrue(lost.def == PlantPot, $"Recorded as {lost.def?.defName}");
        Expect.IsTrue(lost.stuffDef == RimWorld.ThingDefOf.Steel, $"Stuff {lost.stuffDef}");
        Expect.IsTrue(
            lost.Label.Contains(PlantPot.label, StringComparison.Ordinal),
            $"The loss reads '{lost.Label}' instead of naming the furniture"
        );
    }

    [Test]
    public static IEnumerator ADepartingTraderKeepsAMinifiedThingAboard()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        _ = PlacePot(scene);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(PlantPot, 1);
        var agreement = scene.TradeAgreement!;
        Load(scene, agreement.thingsSoldToTrader[0].thing);

        var sold = agreement
            .LoadedOnlyTradeables()
            .Where(t => t.ThingDef == PlantPot)
            .Sum(t => t.CountToTransfer);

        Expect.AreEqual(-1, sold, "The loaded thing came off the sale");
    }
}
