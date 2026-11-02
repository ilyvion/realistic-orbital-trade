using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using Verse.AI;

namespace RealisticOrbitalTrade.Tests;

// A negotiator on another map can't renegotiate, and the shuttle says so until they return or
// another colonist takes over.
[TestFixture(TestType.Playing)]
internal sealed class OffMapNegotiatorTests
{
    private const int SteelToSell = 400;
    private const int LetterCheckTicks = 120;
    private const string FailedSignal = "ROT.Test.DepartureFailed";
    private const float MinCellsFromShuttle = 10f;

    private static IEnumerator SellAndLand(TradeScene scene)
    {
        var steel = RimWorld.ThingDefOf.Steel;
        scene.PlaceOnMap(steel, SteelToSell);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
    }

    private static Pawn OtherColonist(TradeScene scene) =>
        scene.Map.mapPawns.FreeColonistsSpawned.First(pawn =>
            pawn != scene.TradeAgreement!.negotiator
        );

    private static ThingWithComps Shuttle(TradeScene scene) =>
        (ThingWithComps)scene.ToTraderShuttles.First().shipThing;

    private static CompTradeShuttle ShuttleComp(TradeScene scene) =>
        Shuttle(scene).GetComp<CompTradeShuttle>();

    private static bool Offers(TradeScene scene, string labelKey)
    {
        string label = labelKey.Translate();
        return ShuttleComp(scene)
            .CompFloatMenuOptions(OtherColonist(scene))
            .Any(option => option.Label == label);
    }

    [Test]
    public static IEnumerator NegotiatorOnTheShuttlesMapIsAvailable()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);

        Expect.IsTrue(scene.TradeAgreement!.NegotiatorAvailable);
        Expect.IsTrue(Offers(scene, "RealisticOrbitalTrade.RenegotiateTrade"));
    }

    [Test]
    public static IEnumerator NegotiatorOnAnotherMapIsReportedAsUnavailable()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);
        var agreement = scene.TradeAgreement!;

        scene.MoveToOtherMap(agreement.negotiator);
        yield return scene.TickFor(LetterCheckTicks);

        Expect.IsFalse(agreement.NegotiatorAvailable);
        Expect.IsTrue(agreement.NegotiatorUnavailableLetterSent, "No letter was sent");
        Expect.IsTrue(
            ShuttleComp(scene)
                .CompInspectStringExtra()!
                .Contains(
                    "RealisticOrbitalTrade.NegotiatorUnavailableInspectString".Translate(),
                    StringComparison.Ordinal
                ),
            "The inspect string doesn't say the negotiator is unavailable"
        );
        Expect.IsTrue(Offers(scene, "RealisticOrbitalTrade.RegisterAsNegotiator"));
        Expect.IsFalse(Offers(scene, "RealisticOrbitalTrade.RenegotiateTrade"));
    }

    [Test]
    public static IEnumerator NegotiatorIsAvailableAgainOnceBack()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);
        var agreement = scene.TradeAgreement!;

        scene.MoveToOtherMap(agreement.negotiator);
        scene.ReturnFromOtherMap(agreement.negotiator);

        Expect.IsTrue(agreement.NegotiatorAvailable);
        Expect.IsTrue(Offers(scene, "RealisticOrbitalTrade.RenegotiateTrade"));
    }

    private static int UnavailableLetters()
    {
        string label = "RealisticOrbitalTrade.NegotiatorUnavailableLetterLabel".Translate();
        return Find.LetterStack.LettersListForReading.Count(letter => letter.Label == label);
    }

    [Test]
    public static IEnumerator NegotiatorStayingAwaySendsOneLetter()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);
        var lettersBefore = UnavailableLetters();

        scene.MoveToOtherMap(scene.TradeAgreement!.negotiator);
        yield return scene.TickFor(LetterCheckTicks * 3);

        Expect.AreEqual(lettersBefore + 1, UnavailableLetters());
    }

    [Test]
    public static IEnumerator NegotiatorLeavingAgainAfterReturningSendsAnotherLetter()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);
        var negotiator = scene.TradeAgreement!.negotiator;
        var lettersBefore = UnavailableLetters();

        scene.MoveToOtherMap(negotiator);
        yield return scene.TickFor(LetterCheckTicks);
        scene.ReturnFromOtherMap(negotiator);
        yield return scene.TickFor(LetterCheckTicks);
        Expect.AreEqual(lettersBefore + 1, UnavailableLetters());

        scene.MoveToOtherMap(negotiator);
        yield return scene.TickFor(LetterCheckTicks);

        Expect.AreEqual(lettersBefore + 2, UnavailableLetters());
    }

    [Test]
    public static IEnumerator NegotiatorDyingAfterReturningSendsAnotherLetter()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);
        var negotiator = scene.SpawnPawn();
        scene.TradeAgreement!.negotiator = negotiator;
        var lettersBefore = UnavailableLetters();

        scene.MoveToOtherMap(negotiator);
        yield return scene.TickFor(LetterCheckTicks);
        scene.ReturnFromOtherMap(negotiator);
        yield return scene.TickFor(LetterCheckTicks);

        negotiator.Kill(null);
        negotiator.Corpse.Destroy();
        yield return scene.TickFor(LetterCheckTicks);

        Expect.AreEqual(lettersBefore + 2, UnavailableLetters());
    }

    [Test]
    public static IEnumerator NegotiatorOnAnotherMapCantStartADepartureRenegotiation()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);
        var agreement = scene.TradeAgreement!;

        scene.MoveToOtherMap(agreement.negotiator);
        var started = Utils.TryBeginDepartureRenegotiation(agreement, FailedSignal);

        Expect.IsFalse(started, "Renegotiation started with the negotiator on another map");
        Expect.IsFalse(Utils.RenegotiatingBecauseDeparting);
    }

    private static void OrderRenegotiation(TradeScene scene) =>
        _ = OtherColonist(scene)
            .jobs.TryTakeOrderedJob(
                JobMaker.MakeJob(JobDefOf.ROT_RenegotiateTrade, Shuttle(scene)),
                JobTag.Misc
            );

    [Test]
    public static IEnumerator OrderedRenegotiationOpensTheTradeDialog()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);

        OrderRenegotiation(scene);
        yield return scene.TickUntil(() => Find.WindowStack.WindowOfType<Dialog_Trade>() != null);

        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        dialog?.Close(doCloseSound: false);
        Expect.IsNotNull(dialog, "The trade dialog never opened");
    }

    [Test]
    public static IEnumerator NegotiatorLeavingDuringAnOrderedRenegotiationCallsItOff()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        yield return SellAndLand(scene);
        var colonist = OtherColonist(scene);
        MoveAwayFromShuttle(scene, colonist);

        OrderRenegotiation(scene);
        Expect.AreEqual(
            JobDefOf.ROT_RenegotiateTrade,
            colonist.CurJobDef,
            "The colonist didn't start walking to the shuttle"
        );
        scene.MoveToOtherMap(scene.TradeAgreement!.negotiator);
        yield return scene.TickUntil(() =>
            colonist.CurJobDef != JobDefOf.ROT_RenegotiateTrade
            || Find.WindowStack.WindowOfType<Dialog_Trade>() != null
        );

        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        dialog?.Close(doCloseSound: false);
        Expect.IsNull(dialog, "The trade dialog opened with the negotiator on another map");
    }

    // A colonist already touching the shuttle opens the trade dialog as soon as the job starts.
    private static void MoveAwayFromShuttle(TradeScene scene, Pawn pawn)
    {
        var shuttle = Shuttle(scene);
        var cell = GenRadial
            .RadialCellsAround(shuttle.Position, 20f, useCenter: false)
            .First(cell =>
                cell.DistanceTo(shuttle.Position) >= MinCellsFromShuttle
                && cell.Standable(scene.Map)
                && scene.Map.reachability.CanReach(
                    cell,
                    shuttle,
                    PathEndMode.Touch,
                    TraverseParms.For(TraverseMode.PassDoors)
                )
            );
        pawn.DeSpawn();
        _ = GenSpawn.Spawn(pawn, cell, scene.Map);
    }
}
