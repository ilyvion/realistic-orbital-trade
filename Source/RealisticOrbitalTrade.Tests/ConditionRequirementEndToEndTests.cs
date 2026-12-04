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
}
