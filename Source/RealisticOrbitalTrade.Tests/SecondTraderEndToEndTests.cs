using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// With two traders in orbit, goods already sold to one aren't offered to the other, whether the
// shuttle is still on its way, waiting, or partly loaded.
[TestFixture(TestType.Playing)]
internal sealed class SecondTraderEndToEndTests
{
    private const int SteelSoldInFull = 40;
    private const int SteelOnMap = 100;
    private const int SteelSoldToFirst = 60;
    private const int SteelOnMapWhileLoading = 500;
    private const int SteelSoldWhileLoading = 400;

    [Test]
    public static IEnumerator GoodsSoldToOneTraderArentOfferedToAnother()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelSoldInFull);
        var secondTrader = scene.AddTrader();

        yield return scene.SellAndWaitForLanding(steel, SteelSoldInFull);

        Expect.AreEqual(
            0,
            scene.OfferedForSaleTo(secondTrader, steel),
            "Steel sold to the first trader was offered to the second"
        );
    }

    [Test]
    public static IEnumerator OnlyTheUnsoldPartOfAStackIsOfferedAndSold()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelOnMap);
        scene.StopColonistsHauling();
        var secondTrader = scene.AddTrader();

        yield return scene.SellAndWaitForLanding(steel, SteelSoldToFirst);

        const int Unsold = SteelOnMap - SteelSoldToFirst;
        Expect.AreEqual(
            Unsold,
            scene.OfferedForSaleTo(secondTrader, steel),
            "The second trader wasn't offered exactly the steel left unsold"
        );

        scene.SellTo(secondTrader, steel, Unsold);
        var agreements = new[]
        {
            scene.TradeAgreement,
            secondTrader.GetData().activeTradeAgreement,
        };
        Expect.IsNotNull(agreements[1], "No trade agreement with the second trader");
        foreach (var stack in scene.Map.listerThings.ThingsOfDef(steel))
        {
            Expect.LessThanOrEqualTo(
                agreements.Sum(agreement => agreement?.ReservedCountFor(stack) ?? 0),
                stack.stackCount,
                "Both traders were sold the same steel"
            );
        }
    }

    [Test]
    public static IEnumerator GoodsBeingLoadedArentOfferedToAnotherTrader()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelOnMapWhileLoading);
        var secondTrader = scene.AddTrader();

        yield return scene.SellAndWaitForLanding(steel, SteelSoldWhileLoading);
        yield return scene.WaitForPartialLoad();

        const int Unsold = SteelOnMapWhileLoading - SteelSoldWhileLoading;
        var offered = scene.OfferedForSaleTo(secondTrader, steel);
        if (offered != Unsold)
        {
            LogLoadingState(scene, steel);
        }
        Expect.AreEqual(
            Unsold,
            offered,
            "The second trader wasn't offered exactly the steel left unsold"
        );
    }

    // This test has failed rarely in full runs without reproducing on its own (HH-15), so a
    // failure logs where the steel is to Player.log.
    private static void LogLoadingState(TradeScene scene, ThingDef def)
    {
        var agreement = scene.TradeAgreement;
        foreach (var stack in scene.Map.listerThings.ThingsOfDef(def))
        {
            Log.Message(
                $"[SecondTrader] {stack} x{stack.stackCount} at {stack.Position}, "
                    + $"reserved {agreement?.ReservedCountFor(stack)}"
            );
        }
        foreach (var pawn in scene.Map.mapPawns.FreeColonistsSpawned)
        {
            var carried = pawn.carryTracker.CarriedThing;
            var inventory = pawn.inventory.innerContainer.Select(t => $"{t} x{t.stackCount}");
            Log.Message(
                $"[SecondTrader] {pawn}: driver {pawn.jobs.curDriver?.GetType().Name}, "
                    + $"toil {pawn.jobs.curDriver?.CurToilIndex}, "
                    + $"carrying {carried} x{carried?.stackCount}, "
                    + $"inventory [{string.Join(", ", inventory)}]"
            );
        }
        foreach (var ship in scene.ToTraderShuttles)
        {
            var transporter = ship.TransporterComp;
            var aboard = transporter.innerContainer.Select(t => $"{t} x{t.stackCount}");
            var inFlight = Utils
                .ThingsCarriedTowardTransporter(transporter, scene.Map)
                .Select(t => $"{t} x{t.stackCount}");
            Log.Message(
                $"[SecondTrader] {ship.shipThing}: aboard [{string.Join(", ", aboard)}], "
                    + $"carried toward it [{string.Join(", ", inFlight)}]"
            );
        }
    }

    // Saving nulls the shipThing of a shuttle that has flown off with the sold goods, and the
    // agreement stays active until the payment arrives.
    [Test]
    public static IEnumerator AnotherTraderCanBeOfferedGoodsAfterTheShuttleDepartedAndASave()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelOnMap);
        var secondTrader = scene.AddTrader();

        yield return scene.SellAndWaitForLanding(steel, SteelSoldToFirst);
        yield return scene.WaitForShuttlesToLeave();
        foreach (var ship in scene.ToTraderShuttles)
        {
            ship.shipThing = null;
        }

        Expect.AreEqual(
            SteelOnMap - SteelSoldToFirst,
            scene.OfferedForSaleTo(secondTrader, steel),
            "The second trader wasn't offered exactly the steel left unsold"
        );
    }
}
