using DevTools.Testing;
using RealisticOrbitalTrade.HaulHelpers;
using Verse.AI.Group;

namespace RealisticOrbitalTrade.Tests;

// Haul helpers leave aboard their trade's shuttle when the trade ends early, and the shuttle
// waits for them. They only walk off the map when no shuttle of theirs is left to board.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelperDepartureEndToEndTests
{
    // Enough steel that the sale still pays the colony after the haul helpers' cost.
    private const int SteelToSell = 400;
    private const int HaulHelpersHired = 2;

    private static readonly ThingDef Steel = RimWorld.ThingDefOf.Steel;

    [Test]
    public static IEnumerator ArrestingAHaulHelperHasTheShuttleTakeTheOthersBack()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var arrested = scene.HaulHelpersOnMap.FirstOrDefault();
        Expect.IsNotNull(arrested, "No haul helpers came down");
        if (arrested == null)
        {
            yield break;
        }

        arrested.guest.CapturedBy(Faction.OfPlayer, scene.Negotiator);
        yield return WatchHaulHelpersLeave(scene, [arrested], out var leaving);

        ExpectHaulHelpersBoarded(scene, leaving);
    }

    [Test]
    public static IEnumerator KillingAHaulHelperHasTheShuttleTakeTheOthersBack()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.LoadedInShuttles(Steel) > 0);
        Expect.IsTrue(scene.LoadedInShuttles(Steel) > 0, "The haul helpers loaded no steel");
        var killed = scene.HaulHelpersOnMap.FirstOrDefault();
        Expect.IsNotNull(killed, "No haul helpers came down");
        if (killed == null)
        {
            yield break;
        }

        ShootDead(killed, scene.Negotiator);
        Expect.IsTrue(killed.Dead, $"{killed} survived being shot");
        yield return WatchHaulHelpersLeave(scene, [killed], out var leaving);

        ExpectHaulHelpersBoarded(scene, leaving);
    }

    // Vanilla otherwise has a lord flee once it loses a random share of its pawns, so the others
    // would walk off the map.
    [Test]
    public static void HaulHelpersNeverPanicFlee()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        List<Pawn> helpers = [scene.SpawnHaulHelper(), scene.SpawnHaulHelper()];
        // The lord owns its job.
#pragma warning disable CA2000
        var lord = LordMaker.MakeNewLord(
            helpers[0].Faction,
            new LordJob_HaulHelpers(),
            scene.Map,
            helpers
        );
#pragma warning restore CA2000
        try
        {
            Expect.IsFalse(
                lord.Graph.lordToils.Any(toil => toil is LordToil_PanicFlee),
                "The haul helpers' lord can panic and flee"
            );
        }
        finally
        {
            scene.Map.lordManager.RemoveLord(lord);
        }
    }

    private const int ShotDamage = 20;
    private const int ShotsBeforeKilling = 5;

    private static void ShootDead(Pawn pawn, Pawn shooter)
    {
        for (var shot = 0; shot < ShotsBeforeKilling && !pawn.Dead; shot++)
        {
            _ = pawn.TakeDamage(Shot(shooter));
        }
        if (!pawn.Dead)
        {
            pawn.Kill(Shot(shooter));
        }
    }

    private static DamageInfo Shot(Pawn shooter) =>
        new(DamageDefOf.Bullet, ShotDamage, armorPenetration: 1f, instigator: shooter);

    [Test]
    public static IEnumerator CancellingTheTradeHasTheShuttleTakeTheHaulHelpersBack()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        Expect.AreEqual(
            HaulHelpersHired,
            scene.HaulHelpersOnMap.Count,
            "The haul helpers didn't come down"
        );

        scene.CancelTradeFromShuttle();
        yield return WatchHaulHelpersLeave(scene, [], out var leaving);

        scene.ExpectSaleCancelled();
        ExpectHaulHelpersBoarded(scene, leaving);
    }

    // A game saved after the trade ended but before the haul helpers noticed saves no reference to
    // the ended trade agreement, which isn't saved. The round trip saves only the helpers' lord
    // job, so the shuttle isn't in it; the shuttle is on the map when loading.
    [Test]
    [WarningsAllowed(@"Object with load ID Thing_\S+ is referenced")]
    public static IEnumerator HaulHelpersStillBoardAfterASaveMadeAsTheTradeEnded()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var lord = scene.HaulHelpersOnMap.FirstOrDefault()?.GetLord();
        var agreement = scene.TradeAgreement;
        var shuttle = scene.CurrentSale!.Shuttles.First().shipThing;
        Expect.IsNotNull(lord, "The haul helpers came down without a lord");
        if (lord == null || agreement == null)
        {
            yield break;
        }

        scene.CancelTradeFromShuttle();
        Expect.IsFalse(
            GameComponent.ActiveTradeAgreements.Contains(agreement),
            "Cancelling didn't end the trade agreement"
        );
        Expect.IsTrue(
            lord.CurLordToil is LordToil_HaulTradeGoods,
            "The haul helpers noticed the trade ended before the save"
        );

        // The lord owns its job.
#pragma warning disable CA2000
        var loaded = new LordJob_HaulHelpers();
#pragma warning restore CA2000
        ScribeRoundTrip.Run(
            new LordJobHarness((LordJob_HaulHelpers)lord.LordJob),
            new LordJobHarness(loaded, shuttle)
        );
        lord.SetJob(loaded);
        lord.GotoToil(lord.Graph.StartingToil);
        Expect.IsNull(loaded.tradeAgreement, "The ended trade agreement came back on load");

        yield return WatchHaulHelpersLeave(scene, [], out var leaving);

        ExpectHaulHelpersBoarded(scene, leaving);
    }

    private static RealisticOrbitalTradeGameComponent GameComponent =>
        RealisticOrbitalTradeGameComponent.Current;

    // Exposes a haul helpers' lord job, with a thing on the map the job refers to standing in for
    // the rest of the save while loading.
    private sealed class LordJobHarness(LordJob_HaulHelpers job, Thing? onMap = null) : IExposable
    {
        public void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.LoadingVars && onMap != null)
            {
                Scribe.loader.crossRefs.loadedObjectDirectory.RegisterLoaded(onMap);
            }
            job.ExposeData();
        }
    }

    [Test]
    public static IEnumerator HaulHelpersWalkOffTheMapWhenTheirShuttleIsGone()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        Expect.AreEqual(
            HaulHelpersHired,
            scene.HaulHelpersOnMap.Count,
            "The haul helpers didn't come down"
        );

        scene.CurrentSale!.Shuttles.First().shipThing.Destroy();
        yield return WatchHaulHelpersLeave(scene, [], out var leaving);

        Expect.IsEmpty(scene.HaulHelpersOnMap, "Haul helpers stayed without a shuttle to board");
        var edgeless = CellRect.WholeMap(scene.Map).ContractedBy(EdgeMargin);
        foreach (var (pawn, seen) in leaving.LastSeen)
        {
            Expect.IsFalse(pawn.Dead, $"{pawn} died instead of leaving");
            Expect.IsFalse(
                edgeless.Contains(seen.Position),
                $"{pawn} left the map at {seen.Position}, away from its edge"
            );
        }
    }

    // How far from the cells it was last seen in a haul helper can have left the map: it's
    // recorded once a tick, and moves a cell at most in between.
    private const int EdgeMargin = 2;

    // Where a haul helper was on its last tick on the map, and whether a shuttle of the sale was
    // still on the map then.
    private readonly record struct LastSeen(IntVec3 Position, bool ShuttleOnMap);

    private sealed class Departures
    {
        internal Dictionary<Pawn, LastSeen> LastSeen { get; } = [];

        // The cells of the sale's shuttles on the map when the haul helpers began to leave.
        internal List<CellRect> ShuttleCells { get; } = [];
    }

    // Ticks until the sale's shuttles are gone and every haul helper but those left behind has
    // left the map, recording each helper's last tick on it.
    private static IEnumerator WatchHaulHelpersLeave(
        TradeScene scene,
        List<Pawn> leftBehind,
        out Departures leaving
    )
    {
        Departures departures = new();
        leaving = departures;
        var shuttles = scene.CurrentSale!.Shuttles.Select(ship => ship.shipThing).ToList();
        departures.ShuttleCells.AddRange(
            shuttles.Where(shuttle => shuttle is { Spawned: true }).Select(s => s.OccupiedRect())
        );
        return scene.TickSinglyUntil(() =>
        {
            var shuttleOnMap = shuttles.Any(shuttle => shuttle is { Spawned: true });
            var onMap = scene.HaulHelpersOnMap.Except(leftBehind).ToList();
            foreach (var pawn in onMap)
            {
                departures.LastSeen[pawn] = new LastSeen(pawn.Position, shuttleOnMap);
            }
            return !shuttleOnMap && onMap.Count == 0;
        });
    }

    private static void ExpectHaulHelpersBoarded(TradeScene scene, Departures leaving)
    {
        Expect.IsNotEmpty(leaving.LastSeen, "No haul helpers were left to board");
        Expect.IsTrue(
            scene.CurrentSale!.Shuttles.All(ship => ship.shipThing is not { Spawned: true }),
            "The shuttle didn't leave"
        );
        foreach (var (pawn, seen) in leaving.LastSeen)
        {
            Expect.IsFalse(pawn.Spawned, $"{pawn} stayed behind");
            Expect.IsFalse(pawn.Dead, $"{pawn} died instead of boarding");
            Expect.IsTrue(
                leaving.ShuttleCells.Any(cells =>
                    cells.ExpandedBy(EdgeMargin).Contains(seen.Position)
                ),
                $"{pawn} left the map at {seen.Position}, away from the shuttle"
            );
            Expect.IsTrue(seen.ShuttleOnMap, $"{pawn} was left behind by the shuttle");
        }
    }
}
