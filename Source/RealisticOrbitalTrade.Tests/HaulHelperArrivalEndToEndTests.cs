using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using RealisticOrbitalTrade.HaulHelpers;

namespace RealisticOrbitalTrade.Tests;

// Hired haul helpers come down aboard the trade shuttle and step out of its door one per second,
// starting as it lands, and are announced once they're all out.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelperArrivalEndToEndTests
{
    // Enough steel that the sale still pays the colony after the haul helpers' cost.
    private const int SteelToSell = 400;
    private const int HaulHelpersHired = 2;

    private static readonly ThingDef Steel = RimWorld.ThingDefOf.Steel;

    [Test]
    public static IEnumerator HaulHelpersLeaveTheShuttleThroughItsDoorOneAtATime()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(
            Steel,
            SteelToSell,
            HaulHelpersHired,
            tickSingly: true
        );
        var shuttle = scene.CurrentSale!.Shuttles.First().shipThing;
        var comp = shuttle.TryGetComp<CompTradeShuttle>()!;
        var previousTick = Find.TickManager.TicksGame;

        for (var expected = 1; expected <= HaulHelpersHired; expected++)
        {
            Expect.IsFalse(
                HaulHelpersArrivedMessageSent(scene),
                "The haul helpers were announced before they had all left the shuttle"
            );
            yield return scene.TickSinglyUntil(() => scene.HaulHelpersOnMap.Count >= expected);
            Expect.AreEqual(
                expected,
                scene.HaulHelpersOnMap.Count,
                "The haul helpers didn't leave the shuttle one at a time"
            );
            Expect.AreEqual(
                HaulHelpersHired - expected,
                comp.haulHelpersAboard.Count,
                "A haul helper left the shuttle but is still counted aboard"
            );
            var ticks = Find.TickManager.TicksGame - previousTick;
            previousTick = Find.TickManager.TicksGame;
            if (expected == 1)
            {
                Expect.IsTrue(
                    ticks <= 1,
                    $"The first haul helper came out {ticks} ticks after the shuttle landed"
                );
            }
            else
            {
                Expect.AreEqual(
                    HaulHelperUtility.LetOutInterval,
                    ticks,
                    "The haul helpers didn't come out one per second"
                );
            }
            var helper = scene.HaulHelpersOnMap.Last();
            Expect.IsTrue(
                helper.Position.DistanceTo(shuttle.InteractionCell) <= 1.5f,
                $"A haul helper came out at {helper.Position}, not the shuttle's door at "
                    + shuttle.InteractionCell
            );
        }

        Expect.IsTrue(
            HaulHelpersArrivedMessageSent(scene),
            "The haul helpers weren't announced once they had all left the shuttle"
        );
    }

    [Test]
    public static IEnumerator HaulHelpersStillAboardDontComeOutOfACancelledShuttle()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(
            Steel,
            SteelToSell,
            HaulHelpersHired,
            tickSingly: true
        );
        var shuttle = scene.CurrentSale!.Shuttles.First().shipThing;
        var comp = shuttle.TryGetComp<CompTradeShuttle>()!;
        yield return scene.TickSinglyUntil(() => comp.haulHelpersAboard.Count > 0);
        List<Pawn> aboard = [.. comp.haulHelpersAboard];
        Expect.IsNotEmpty(aboard, "No haul helpers were aboard once the shuttle landed");

        scene.CancelTradeFromShuttle();
        yield return scene.TickFor(HaulHelperUtility.LetOutInterval * (HaulHelpersHired + 1));

        Expect.IsFalse(
            aboard.Any(scene.HaulHelpersOnMap.Contains),
            "A haul helper came out of a cancelled shuttle"
        );
        Expect.IsEmpty(comp.haulHelpersAboard, "Haul helpers are still waiting aboard");
        Expect.IsFalse(
            aboard.Any(pawn => pawn.Spawned || Find.WorldPawns.Contains(pawn)),
            "A haul helper still aboard was kept around"
        );
    }

    // Whether the haul helpers on the map have been announced, pointing at them.
    private static bool HaulHelpersArrivedMessageSent(TradeScene scene)
    {
        var helpers = scene.HaulHelpersOnMap;
        return helpers.Count > 0
            && Find.Archive.ArchivablesListForReading.OfType<Message>()
                .Any(message =>
                    message.text
                        == "RealisticOrbitalTrade.HaulHelpersArrived".Translate(helpers.Count)
                    && helpers.All(helper =>
                        ((IArchivable)message).LookTargets.targets.Contains(helper)
                    )
                );
    }
}
