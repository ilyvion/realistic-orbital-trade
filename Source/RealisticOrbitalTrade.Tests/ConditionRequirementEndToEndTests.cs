using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// Regression guard: an item that no longer matches the condition it was sold in, such as one
// destroyed by damage, took the first requirement of its kind with it. That could be the one a
// surviving item was sold under, leaving the shuttle waiting for the item that was gone.
[TestFixture(TestType.Playing)]
internal sealed class ConditionRequirementEndToEndTests
{
    private static ThingDef Pistol => DefDatabase<ThingDef>.GetNamed("Gun_Autopistol");

    private static List<ThingDefCountWithRequirements> RequiredBy(TransportShip ship) =>
        ship.shipThing.TryGetComp<CompTradeShuttle>().requiredSpecificItems;

    // Sells a pistol in full condition and one at half, each under its own requirement. Gives the
    // one whose requirement is listed last, then the other.
    private static IEnumerator SellTwoConditions(TradeScene scene, Action<Thing, Thing> done)
    {
        scene.StopColonistsHauling();
        scene.PlaceOnMap(Pistol, 2);
        var pistols = scene.Map.listerThings.ThingsOfDef(Pistol).ToList();
        pistols[1].HitPoints = pistols[1].MaxHitPoints / 2;
        yield return scene.SellEveryRowAndWaitForLanding(Pistol);

        var required = scene.ToTraderShuttles.SelectMany(RequiredBy).ToList();
        Expect.AreEqual(2, required.Count, "The pistols don't have a requirement each");
        var listedLast = pistols.Single(required[^1].Matches);
        done(listedLast, pistols.Single(pistol => pistol != listedLast));
    }

    private static void DestroyByDamage(Thing thing)
    {
        _ = thing.TakeDamage(new DamageInfo(DamageDefOf.Deterioration, thing.MaxHitPoints * 10));
        Expect.IsTrue(thing.Destroyed, "The damage didn't destroy the item");
    }

    private static void Load(Thing thing, TransportShip ship) =>
        Expect.IsTrue(ship.TransporterComp.innerContainer.TryAdd(thing.SplitOff(1)));

    private static void ExpectOnlyRequired(TradeScene scene, Thing survivor)
    {
        var required = scene.ToTraderShuttles.SelectMany(RequiredBy).ToList();
        Expect.AreEqual(1, required.Count, "The wrong number of requirements is left");
        Expect.IsTrue(
            required.All(item => item.count == 1 && item.Matches(survivor)),
            "The shuttle requires the item that's gone, not the one that's left"
        );
    }

    [Test]
    public static IEnumerator LosingAnItemKeepsTheRequirementOfALoadedOne()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing burned = null!;
        Thing survivor = null!;
        yield return SellTwoConditions(scene, (last, other) => (burned, survivor) = (last, other));
        Load(survivor, scene.ToTraderShuttles.Single());

        DestroyByDamage(burned);

        Expect.IsTrue(scene.TradeAgreement!.RenegotiationRequired);
        ExpectOnlyRequired(scene, survivor);
    }

    [Test]
    public static IEnumerator LosingAnItemKeepsTheRequirementOfOneNotYetLoaded()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing burned = null!;
        Thing survivor = null!;
        yield return SellTwoConditions(scene, (last, other) => (burned, survivor) = (last, other));

        DestroyByDamage(burned);

        Expect.IsTrue(scene.TradeAgreement!.RenegotiationRequired);
        ExpectOnlyRequired(scene, survivor);
    }

    [Test]
    public static IEnumerator LosingAnItemKeepsTheRequirementOfOneAnotherShuttleIsWaitingFor()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        scene.LimitShuttleCapacity(Pistol.GetStatValueAbstract(StatDefOf.Mass) * 1.5f);
        Thing burned = null!;
        Thing survivor = null!;
        yield return SellTwoConditions(scene, (last, other) => (burned, survivor) = (last, other));
        Expect.AreEqual(2, scene.ToTraderShuttles.Count(), "The sale wasn't split");

        DestroyByDamage(burned);

        Expect.IsTrue(scene.TradeAgreement!.RenegotiationRequired);
        ExpectOnlyRequired(scene, survivor);
    }

    // Puts an unsold pistol in this condition on the map.
    private static Thing PlaceSpare(TradeScene scene, int hitPoints)
    {
        var before = scene.Map.listerThings.ThingsOfDef(Pistol).ToList();
        scene.PlaceOnMap(Pistol, 1, new IntVec3(6, 0, 0));
        var spare = scene.Map.listerThings.ThingsOfDef(Pistol).Single(p => !before.Contains(p));
        spare.HitPoints = hitPoints;
        return spare;
    }

    // Regression guard: an item destroyed by damage matched no requirement in its final condition,
    // so spare stock was never considered and the player had to renegotiate.
    [Test]
    public static IEnumerator ASpareInTheSameConditionStandsInForAnItemDestroyedByDamage()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing burned = null!;
        Thing survivor = null!;
        yield return SellTwoConditions(scene, (last, other) => (burned, survivor) = (last, other));
        var agreement = scene.TradeAgreement!;
        var spare = PlaceSpare(scene, burned.HitPoints);

        DestroyByDamage(burned);

        Expect.IsFalse(agreement.RenegotiationRequired, "The spare didn't stand in for the loss");
        Expect.IsEmpty(agreement.lostSoldItems);
        Expect.AreEqual(2, agreement.thingsSoldToTrader.Count);
        Expect.IsTrue(agreement.thingsSoldToTrader.Any(sold => sold.thing == spare));
        Expect.IsTrue(agreement.thingsSoldToTrader.Any(sold => sold.thing == survivor));
        Expect.AreEqual(1, agreement.ReservedCountFor(spare), "The spare isn't protected");
        var required = scene.ToTraderShuttles.SelectMany(RequiredBy).ToList();
        Expect.AreEqual(2, required.Count, "A covered loss changed required cargo");
    }

    // The surviving item already fills the requirement the spare matches, so the shuttle would
    // wait for the destroyed item if the spare stood in for it.
    [Test]
    public static IEnumerator ASpareInTheOtherItemsConditionCannotStandIn()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing burned = null!;
        Thing survivor = null!;
        yield return SellTwoConditions(scene, (last, other) => (burned, survivor) = (last, other));
        var agreement = scene.TradeAgreement!;
        var spare = PlaceSpare(scene, survivor.HitPoints);

        DestroyByDamage(burned);

        Expect.IsTrue(agreement.RenegotiationRequired, "A real shortage went unreported");
        Expect.IsFalse(agreement.thingsSoldToTrader.Any(sold => sold.thing == spare));
        ExpectOnlyRequired(scene, survivor);
    }

    // Regression guard: a row's need was counted from its first item's requirement only, so items
    // in the same row but another requirement's condition lost their protection.
    [Test]
    public static IEnumerator ItemsOfOneRowSoldUnderSeparateRequirementsStayProtected()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        scene.StopColonistsHauling();
        scene.PlaceOnMap(Pistol, 2);
        var pistols = scene.Map.listerThings.ThingsOfDef(Pistol).ToList();
        // Close enough for vanilla to trade them in one row, too far apart for one requirement.
        pistols[1].HitPoints = pistols[0].HitPoints - 8;
        yield return scene.SellAndWaitForLanding(Pistol, 2);
        var agreement = scene.TradeAgreement!;
        Expect.AreEqual(
            2,
            scene.ToTraderShuttles.SelectMany(RequiredBy).Count(),
            "The pistols don't have a requirement each"
        );

        foreach (var first in pistols)
        {
            var row = new Tradeable();
            row.AddThing(first, Transactor.Colony);
            row.AddThing(pistols.Single(pistol => pistol != first), Transactor.Colony);
            Expect.AreEqual(2, agreement.StillNeededFromColony(row), "A pistol isn't needed");
        }

        agreement.ReleaseReservationsBeyondNeed();

        foreach (var pistol in pistols)
        {
            Expect.AreEqual(1, agreement.ReservedCountFor(pistol), "A sold pistol was released");
        }
    }

    [Test]
    public static IEnumerator RenegotiatingADamagedItemAwayKeepsTheRequirementOfTheOther()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing drifted = null!;
        Thing intact = null!;
        yield return SellTwoConditions(scene, (last, other) => (drifted, intact) = (last, other));
        // Outside the tolerance of both requirements.
        drifted.HitPoints = drifted.MaxHitPoints * 7 / 10;

        scene.RenegotiateRowOf(drifted, 0);

        ExpectOnlyRequired(scene, intact);
    }

    // Sells a pistol in full condition and one at half, then gives the one sold first or second
    // the other's condition, so both share a row. Gives the one changed, then the other.
    private static IEnumerator SellAndDriftIntoTheOther(
        TradeScene scene,
        bool driftTheFirstSold,
        Action<Thing, Thing> done
    )
    {
        yield return SellTwoConditions(scene, (_, _) => { });
        var sold = scene.TradeAgreement!.thingsSoldToTrader.Select(s => s.thing).ToList();
        Expect.AreEqual(2, sold.Count, "The pistols don't have a sale record each");
        var drifted = driftTheFirstSold ? sold[0] : sold[1];
        var intact = sold.Single(pistol => pistol != drifted);
        drifted.HitPoints = intact.HitPoints;
        done(drifted, intact);
    }

    private static IEnumerator RenegotiateOneOfARowWithAnItemThatDrifted(bool driftTheFirstSold)
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing drifted = null!;
        Thing intact = null!;
        yield return SellAndDriftIntoTheOther(
            scene,
            driftTheFirstSold,
            (changed, other) => (drifted, intact) = (changed, other)
        );

        scene.RenegotiateRowOf(intact, 1);

        var agreement = scene.TradeAgreement!;
        Expect.IsFalse(
            agreement.thingsSoldToTrader.Any(sold => sold.thing == drifted),
            "The item the shuttles won't take is still sold"
        );
        Expect.IsTrue(agreement.thingsSoldToTrader.Any(sold => sold.thing == intact));
        ExpectOnlyRequired(scene, intact);
    }

    // Regression guard: an item damaged into another sold item's condition was taken to have been
    // sold under that item's requirement, so renegotiating it away left the shuttle waiting for an
    // item in its original condition.
    [Test]
    public static IEnumerator RenegotiatingAnItemThatDriftedIntoAnothersConditionTakesItsOwnOff() =>
        RenegotiateOneOfARowWithAnItemThatDrifted(driftTheFirstSold: true);

    // Regression guard: reducing a row took off whichever sold item came first, which could be the
    // one the shuttles would still take, leaving the one they won't on the sale.
    [Test]
    public static IEnumerator ReducingARowTakesOffTheItemNoLongerInItsSoldConditionFirst() =>
        RenegotiateOneOfARowWithAnItemThatDrifted(driftTheFirstSold: false);

    // Regression guard: an item lost after drifting into another sold item's condition counted
    // that item as covering it, so no loss was reported and the shuttle waited for it forever.
    [Test]
    public static IEnumerator LosingAnItemThatDriftedIntoAnothersConditionIsReported()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing drifted = null!;
        Thing intact = null!;
        yield return SellAndDriftIntoTheOther(
            scene,
            driftTheFirstSold: true,
            (changed, other) => (drifted, intact) = (changed, other)
        );

        drifted.Destroy(DestroyMode.Vanish);

        Expect.IsTrue(scene.TradeAgreement!.RenegotiationRequired, "The loss went unreported");
        ExpectOnlyRequired(scene, intact);
    }

    private static IEnumerator ExpectARowWithAnItemThatDriftedToNeedBoth(bool driftTheFirstSold)
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        Thing drifted = null!;
        Thing intact = null!;
        yield return SellAndDriftIntoTheOther(
            scene,
            driftTheFirstSold,
            (changed, other) => (drifted, intact) = (changed, other)
        );
        var agreement = scene.TradeAgreement!;
        var row = new Tradeable();
        row.AddThing(intact, Transactor.Colony);
        row.AddThing(drifted, Transactor.Colony);

        Expect.AreEqual(2, agreement.StillNeededFromColony(row), "A pistol isn't needed");

        agreement.ReleaseReservationsBeyondNeed();

        Expect.AreEqual(1, agreement.ReservedCountFor(intact), "The intact pistol was released");
        Expect.AreEqual(1, agreement.ReservedCountFor(drifted), "The drifted pistol was released");
    }

    // Regression guard: a row's need counted only the requirements its items matched in their
    // current condition, so an item that drifted into another's condition left its own out.
    [Test]
    public static IEnumerator ARowStillNeedsTheFirstSoldItemAfterItDrifted() =>
        ExpectARowWithAnItemThatDriftedToNeedBoth(driftTheFirstSold: true);

    [Test]
    public static IEnumerator ARowStillNeedsTheSecondSoldItemAfterItDrifted() =>
        ExpectARowWithAnItemThatDriftedToNeedBoth(driftTheFirstSold: false);

    // Regression guard: rebuilding required cargo, as when a sold item is found missing on load,
    // required each item in its current condition, so one that had drifted counted as loadable.
    [Test]
    public static IEnumerator RebuildingRequiredCargoKeepsTheConditionsItemsWereSoldIn()
    {
        using var scene = new TradeScene(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");
        yield return SellAndDriftIntoTheOther(scene, driftTheFirstSold: true, (_, _) => { });
        var before = RequiredConditions(scene);

        Utils.RebuildRequiredCargo(scene.TradeAgreement!);

        Expect.AreEqual(
            before,
            RequiredConditions(scene),
            "Rebuilding changed which conditions are required"
        );
    }

    // Each required condition as hit points times count, in hit point order.
    private static string RequiredConditions(TradeScene scene) =>
        string.Join(
            ", ",
            scene
                .ToTraderShuttles.SelectMany(RequiredBy)
                .OrderBy(item => item.hitPoints)
                .Select(item => $"{item.hitPoints}x{item.count}")
        );
}
