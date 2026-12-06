using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// The player calls off an accepted trade once the trader's shuttle has landed: the trade fails,
// the shuttle leaves, and the sold goods and the payment stay where they were, even when part of
// the goods were already aboard.
[TestFixture(TestType.Playing)]
internal sealed class TradeCancellationEndToEndTests
{
    private const int SteelToSell = 40;
    private const int PartlyLoadedSteelToSell = 400;
    private const float MultiShuttleCapacityKg = 40f;
    private const int MultiShuttleSteelToSell = 120;

    [Test]
    public static IEnumerator CancellingALandedTradeKeepsGoodsAndPaysNothing()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);

        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        scene.CancelTradeFromShuttle();
        yield return scene.WaitForQuestToEnd();
        yield return scene.WaitForShuttlesToLeave();

        scene.ExpectSaleCancelled();
    }

    [Test]
    public static IEnumerator CancellingAPartlyLoadedShuttleUnloadsItBeforeLeaving()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, PartlyLoadedSteelToSell);

        yield return scene.SellAndWaitForLanding(steel, PartlyLoadedSteelToSell);
        yield return scene.WaitForPartialLoad();
        scene.CancelTradeFromShuttle();
        yield return scene.WaitForQuestToEnd();
        yield return scene.WaitForShuttlesToLeave();

        Expect.AreEqual(
            0,
            scene.LoadedInShuttles(steel),
            "The shuttle left with sold goods aboard"
        );
        scene.ExpectSaleCancelled();
    }

    [Test]
    public static IEnumerator CancellingOnTheTickTheShuttleLandsKeepsTheGoods()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);

        // The job that keeps the shuttle waiting to be loaded is still queued at this point.
        yield return scene.SellAndTickSinglyUntil(
            steel,
            SteelToSell,
            () => scene.AllToTraderShuttlesHaveLanded
        );
        Expect.IsTrue(
            scene.ToTraderShuttles.Single().curJob is ShipJob_Arrive,
            "The shuttle had already moved on from landing"
        );
        scene.CancelTradeFromShuttle();
        yield return scene.WaitForQuestToEnd();
        yield return scene.WaitForShuttlesToLeave();

        scene.ExpectSaleCancelled();
    }

    [Test]
    public static IEnumerator CancellingOnTheTickALoadedShuttleDecidesToLeaveKeepsTheGoods()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);

        // The job that takes the shuttle away is queued and starts on the next tick.
        yield return scene.SellAndTickSinglyUntil(
            steel,
            SteelToSell,
            () =>
                scene.ToTraderShuttles.Single().curJob
                    is ShipJob_WaitForever { jobState: ShipJobState.Ended }
        );
        scene.CancelTradeFromShuttle();
        yield return scene.WaitForQuestToEnd();
        yield return scene.WaitForShuttlesToLeave();

        scene.ExpectSaleCancelled();
    }

    [Test]
    public static IEnumerator CancellingWhileAnotherShuttleIsInFlightKeepsTheGoods()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.LimitShuttleCapacity(MultiShuttleCapacityKg);
        scene.PlaceOnMap(steel, MultiShuttleSteelToSell);

        yield return scene.SellAndTickSinglyUntil(
            steel,
            MultiShuttleSteelToSell,
            () =>
                scene.ToTraderShuttles.First().ShipExistsAndIsSpawned
                && scene.ToTraderShuttles.Last().curJob is ShipJob_Arrive
                && !scene.ToTraderShuttles.Last().ShipExistsAndIsSpawned
        );
        scene.CancelTradeFromShuttle();
        var inFlight = scene.ToTraderShuttles.Last();
        var landed = false;

        // A cancelled shuttle with nothing aboard can land and leave within a few ticks.
        yield return scene.TickSinglyUntil(() =>
        {
            landed |= inFlight.ShipExistsAndIsSpawned;
            return landed && !inFlight.ShipExistsAndIsSpawned;
        });
        yield return scene.WaitForShuttlesToLeave();

        Expect.IsTrue(landed, "The shuttle in flight never landed");
        scene.ExpectSaleCancelled();
    }

    // A cancelled shuttle stays on the map while it unloads, and only active trade agreements are
    // saved, so a save made then keeps no reference to the ended one. The round trip saves only
    // the shuttle's comp, not the active trade agreement it refers to.
    [Test]
    [WarningsAllowed(@"Object with load ID TradeData_\d+ is referenced")]
    public static IEnumerator ACancelledShuttleSavesNoReferenceToItsEndedTrade()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);

        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        var agreement = scene.TradeAgreement;
        var comp = scene.ToTraderShuttles.Single().shipThing.TryGetComp<CompTradeShuttle>();
        Expect.IsNotNull(agreement, "The sale made no trade agreement");
        if (agreement == null)
        {
            yield break;
        }

        var savedWhileOn = SaveAndLoad(comp, agreement);
        Expect.ReferencesAreEqual(
            agreement,
            savedWhileOn.tradeAgreement,
            "A save made during the trade lost the shuttle's trade agreement"
        );

        scene.CancelTradeFromShuttle();
        var savedOnceCancelled = SaveAndLoad(comp, agreement);
        Expect.IsNull(
            savedOnceCancelled.tradeAgreement,
            "A save made after cancelling kept the ended trade agreement"
        );
        Expect.IsTrue(
            savedOnceCancelled.cancelled,
            "A save made before the next tick didn't keep the shuttle cancelled"
        );

        yield return scene.WaitForQuestToEnd();
        yield return scene.WaitForShuttlesToLeave();
        scene.ExpectSaleCancelled();
    }

    // Saves a shuttle's trade comp alone, with its trade agreement standing in for the rest of the
    // save while loading.
    private static CompTradeShuttle SaveAndLoad(CompTradeShuttle comp, TradeAgreement agreement)
    {
        var loaded = new CompTradeShuttle();
        ScribeRoundTrip.Run(new CompHarness(comp), new CompHarness(loaded, agreement));
        return loaded;
    }

    private sealed class CompHarness(CompTradeShuttle comp, TradeAgreement? onLoad = null)
        : IExposable
    {
        public void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.LoadingVars && onLoad != null)
            {
                Scribe.loader.crossRefs.loadedObjectDirectory.RegisterLoaded(onLoad);
            }
            comp.PostExposeData();
        }
    }
}
