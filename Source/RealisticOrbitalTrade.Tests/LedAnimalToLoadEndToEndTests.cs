using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// A sold animal being led aboard is carried by its handler, out of sight of the scan vanilla's
// autoload rebuilds a shuttle's to-load list from, so it has to be added back for the trade
// shuttle's own loading job too.
[TestFixture(TestType.Playing)]
internal sealed class LedAnimalToLoadEndToEndTests
{
    private static PawnKindDef Cow => PawnKindDef.Named("Cow");

    private static bool IsLeadingAnAnimalAboard(Pawn pawn) =>
        pawn.jobs?.curDriver is JobDriver_HaulMultipleToTransporter
        && pawn.carryTracker.CarriedThing is Pawn;

    [Test]
    public static IEnumerator AnAnimalBeingLedAboardStaysOnTheToLoadList()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        for (var i = 0; i < 2; i++)
        {
            _ = scene.SpawnAnimal(Cow, Gender.Female);
        }
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Cow.race, 2);
        scene.ResumeColonistsHauling();
        Pawn? handler = null;
        yield return scene.WaitForColonist(IsLeadingAnAnimalAboard, found => handler = found);
        Expect.IsNotNull(handler, "No colonist led a sold cow to the shuttle");
        if (handler == null)
        {
            yield break;
        }
        var led = (Pawn)handler.carryTracker.CarriedThing;
        var ship = scene.ToTraderShuttles.First();
        var transporter = ship.TransporterComp;

        Expect.IsTrue(
            TransporterUtility.AllSendablePawns([transporter], scene.Map).Contains(led),
            "The cow being led aboard isn't sendable"
        );

        ship.ShuttleComp.CheckAutoload();

        var cowsToLoad = (transporter.leftToLoad ?? []).Where(t => t.ThingDef == Cow.race).ToList();
        Expect.IsTrue(
            cowsToLoad.Any(t => t.things.Contains(led)),
            "The cow being led aboard dropped off the to-load list"
        );
        var notAboard = scene.TradeAgreement!.pawnsSoldToTrader.Count(cow =>
            !transporter.innerContainer.Contains(cow)
        );
        Expect.AreEqual(
            notAboard,
            cowsToLoad.Sum(t => t.CountToTransfer),
            "The to-load list doesn't count every sold cow not yet aboard"
        );
    }
}
