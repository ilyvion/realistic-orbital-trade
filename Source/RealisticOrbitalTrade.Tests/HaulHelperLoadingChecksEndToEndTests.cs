using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using Verse.AI;

namespace RealisticOrbitalTrade.Tests;

// A shuttle's checks for what can't be loaded count the trade's haul helpers among its loaders.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelperLoadingChecksEndToEndTests
{
    // One stack, worth more than the haul helper's cost.
    private const int PlasteelToSell = 75;

    private static readonly ThingDef Plasteel = RimWorld.ThingDefOf.Plasteel;

    private static CompTradeShuttle FirstShuttle(TradeScene scene) =>
        scene.CurrentSale!.Shuttles.First().shipThing.TryGetComp<CompTradeShuttle>();

    private static Thing PlasteelStack(TradeScene scene) =>
        scene.Map.listerThings.ThingsOfDef(Plasteel).Single();

    // Sells the plasteel with one haul helper and stops once the helper is out and the shuttle is
    // loading, with the plasteel forbidden until then so nobody picks it up.
    private static IEnumerator SellWithAHaulHelper(TradeScene scene)
    {
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(Plasteel, PlasteelToSell, haulHelpers: 1);
        var stack = PlasteelStack(scene);
        stack.SetForbidden(true, warnOnFail: false);
        var transporter = FirstShuttle(scene).parent.TryGetComp<CompTransporter>();
        yield return scene.TickSinglyUntil(() =>
            scene.HaulHelpersOnMap.Count == 1 && transporter.LoadingInProgressOrReadyToLaunch
        );
        Expect.AreEqual(1, scene.HaulHelpersOnMap.Count, "The haul helper didn't come down");
        Expect.IsTrue(
            transporter.LoadingInProgressOrReadyToLaunch,
            "The shuttle didn't start loading"
        );
        Expect.AreEqual(
            PlasteelToSell,
            scene.CountOnMap(Plasteel),
            "The plasteel was picked up before the test could start"
        );
        stack.SetForbidden(false, warnOnFail: false);
    }

    [Test]
    public static IEnumerator AShuttleWalledInWithAHaulHelperIsntReportedOutOfReach()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Plasteel, PlasteelToSell);
        scene.ReserveLandingSpotsWithRoomForWalls(1);
        yield return SellWithAHaulHelper(scene);

        var comp = FirstShuttle(scene);
        scene.WallInRoomAround(comp.parent, scene.HaulHelpersOnMap.Single(), PlasteelStack(scene));
        Expect.IsFalse(
            scene.Negotiator.CanReach(comp.parent, PathEndMode.Touch, Danger.Deadly),
            "The colonists can still reach the shuttle"
        );
        comp.CheckAutoload();

        Expect.IsEmpty(
            comp.requiredItemShortfalls.Select(shortfall => shortfall.Reason),
            "The haul helper walled in with the shuttle and goods didn't count as a loader"
        );
    }

    [Test]
    public static IEnumerator GoodsTheHaulHelperCantReachAreReportedWhileNoColonistCanLoad()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Plasteel, PlasteelToSell);
        yield return SellWithAHaulHelper(scene);

        var stack = PlasteelStack(scene);
        scene.WallOff(stack);
        var helper = scene.HaulHelpersOnMap.Single();
        Expect.IsFalse(
            helper.CanReach(stack, PathEndMode.Touch, Danger.Deadly),
            "The haul helper can still reach the walled off goods"
        );
        foreach (var colonist in scene.Map.mapPawns.FreeColonistsSpawned.ToList())
        {
            Expect.IsTrue(
                colonist.mindState.mentalStateHandler.TryStartMentalState(
                    MentalStateDefOf.Wander_Psychotic,
                    forced: true,
                    forceWake: true
                ),
                "A colonist's mental state didn't start"
            );
        }
        var comp = FirstShuttle(scene);
        comp.CheckAutoload();

        var shortfall = comp.requiredItemShortfalls.SingleOrDefault();
        Expect.AreEqual(
            RequiredItemShortfallReason.OutOfReach,
            shortfall?.Reason,
            "Goods the haul helper can't get to weren't reported out of reach"
        );
    }
}
