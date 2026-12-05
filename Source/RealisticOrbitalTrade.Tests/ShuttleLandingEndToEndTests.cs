using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// The game picks a landing spot clear of items, but goods can end up on it while the shuttle is on
// its way down, such as when a hauler crossing it drops its load. The landing shuttle moves them
// aside.
[TestFixture(TestType.Playing)]
internal sealed class ShuttleLandingEndToEndTests
{
    private const int SteelToSell = 40;
    private const int ClothUnderShuttle = 30;

    [Test]
    public static IEnumerator SoldGoodsUnderALandingShuttleAreMovedAsideAndSold()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        // Colonists only load the goods moved aside if they're still in the home area.
        scene.ReserveLandingSpotsWithRoomForWalls(1);

        yield return scene.SellAndTickSinglyUntil(
            steel,
            SteelToSell,
            () => LandingShuttle(scene, isToTrader: true) != null
        );
        TradeScene.ExpectShuttlesLandedOnReservedSpots();
        var stack = scene.Map.listerThings.ThingsOfDef(steel).Single();
        var landing = LandingShuttle(scene, isToTrader: true)!;
        stack.DeSpawn();
        _ = GenSpawn.Spawn(stack, landing.Position, scene.Map);

        yield return scene.TickSinglyUntil(() => scene.AllToTraderShuttlesHaveLanded);
        Expect.IsTrue(scene.AllToTraderShuttlesHaveLanded, "The trade shuttle never landed");
        Expect.AreEqual(
            SteelToSell,
            scene.CountOnMap(steel),
            "The landing shuttle destroyed sold goods"
        );
        Expect.IsFalse(
            scene.ToTraderShuttles.Single().shipThing.OccupiedRect().Contains(stack.Position),
            "The sold goods are stuck under the shuttle"
        );

        yield return scene.WaitForQuestToEnd();
        scene.ExpectSaleCompleted();
    }

    [Test]
    public static IEnumerator GoodsUnderALandingDeliveryShuttleAreMovedAside()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        var cloth = RimWorld.ThingDefOf.Cloth;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);

        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        yield return scene.TickSinglyUntil(() => LandingShuttle(scene, isToTrader: false) != null);
        var landing = LandingShuttle(scene, isToTrader: false);
        Expect.IsNotNull(landing, "No shuttle came to deliver the payment");
        if (landing == null)
        {
            yield break;
        }
        var stack = ThingMaker.MakeThing(cloth);
        stack.stackCount = ClothUnderShuttle;
        _ = GenSpawn.Spawn(stack, landing.Position, scene.Map);
        scene.Track(stack);

        yield return scene.WaitForQuestToEnd();

        Expect.AreEqual(
            ClothUnderShuttle,
            scene.CountOnMap(cloth),
            "The landing delivery shuttle destroyed the colony's goods"
        );
        scene.ExpectSaleCompleted();
    }

    private static Skyfaller? LandingShuttle(TradeScene scene, bool isToTrader) =>
        scene
            .Map.listerThings.ThingsOfDef(TransportShipDefOf.Ship_Shuttle.arrivingSkyfaller)
            .OfType<Skyfaller>()
            .FirstOrDefault(skyfaller =>
                skyfaller.innerContainer.Any(thing =>
                    thing.TryGetComp<CompTradeShuttle>() is { } comp
                    && comp.isToTrader == isToTrader
                )
            );
}
