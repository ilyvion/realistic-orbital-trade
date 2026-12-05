using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// Each requirement colonists can't cover must be named with how much of it is short and why, with
// each unit of colony stock counted towards one requirement only.
[TestFixture(TestType.MainMenu)]
internal sealed class ComputeShortfallsTests
{
    private static int _nextThingId;

    private static Thing NewThing(ThingDef def, int stackCount) =>
        new()
        {
            def = def,
            stackCount = stackCount,
            thingIDNumber = _nextThingId++,
        };

    private static ThingDef NewDef() => new() { defName = "TestThingDef" };

    private static ShuttleCargoNeed Generic(
        ThingDef def,
        int required,
        IEnumerable<Thing>? inFlight = null,
        Func<Thing, bool>? isReachable = null
    ) => new([], [new(def, required)], inFlight ?? [], isReachable: isReachable);

    private static ShuttleCargoNeed Specific(
        ThingDef def,
        int required,
        IEnumerable<Thing>? inFlight = null
    ) => new([new() { def = def, count = required }], [], inFlight ?? []);

    private static List<List<RequiredItemShortfall>> Compute(
        IReadOnlyList<ShuttleCargoNeed> shuttles,
        IEnumerable<Thing>? colony = null,
        IReadOnlyList<Thing>? outsideHome = null,
        Func<Thing, bool>? isForbidden = null
    ) =>
        new RequiredItemShortfallCalculator(
            colony ?? [],
            isForbidden ?? (_ => false),
            () => outsideHome ?? []
        ).Compute(shuttles);

    private static List<RequiredItemShortfall> ComputeGeneric(
        ThingDef def,
        int required,
        IEnumerable<Thing>? colony = null,
        IEnumerable<Thing>? inFlight = null,
        IReadOnlyList<Thing>? outsideHome = null,
        Func<Thing, bool>? isForbidden = null,
        Func<Thing, bool>? isReachable = null
    ) =>
        Compute([Generic(def, required, inFlight, isReachable)], colony, outsideHome, isForbidden)
            .Single();

    private static void ExpectShortfall(
        RequiredItemShortfall shortfall,
        RequiredItemShortfallReason reason,
        int count
    )
    {
        Expect.AreEqual(reason, shortfall.Reason);
        Expect.AreEqual(count, shortfall.Item.count);
    }

    [Test]
    public static void CoveredRequirementHasNoShortfall()
    {
        var def = NewDef();

        Expect.IsEmpty(ComputeGeneric(def, 10, colony: [NewThing(def, 10)]));
    }

    [Test]
    public static void RequirementCoveredAcrossSeveralStacksHasNoShortfall()
    {
        var def = NewDef();

        Expect.IsEmpty(ComputeGeneric(def, 10, colony: [NewThing(def, 6), NewThing(def, 4)]));
    }

    [Test]
    public static void AlreadyLoadedRequirementHasNoShortfall()
    {
        var def = NewDef();

        Expect.IsEmpty(ComputeGeneric(def, 0));
        Expect.IsEmpty(Compute([Specific(def, 0)]).Single());
    }

    [Test]
    public static void InFlightCargoCoversARequirementEvenWhenForbidden()
    {
        var def = NewDef();

        Expect.IsEmpty(
            ComputeGeneric(def, 10, inFlight: [NewThing(def, 10)], isForbidden: _ => true)
        );
    }

    [Test]
    public static void InFlightCargoReducesWhatColonyStockHasToCover()
    {
        var def = NewDef();
        var forbidden = NewThing(def, 4);

        Expect.IsEmpty(
            ComputeGeneric(
                def,
                10,
                colony: [NewThing(def, 4), forbidden],
                inFlight: [NewThing(def, 6)],
                isForbidden: thing => thing == forbidden
            )
        );
    }

    [Test]
    public static void ItemFoundNowhereIsReportedAsNotFoundWithTheMissingAmount()
    {
        var def = NewDef();

        var shortfall = ComputeGeneric(def, 10, colony: [NewThing(def, 4)]).Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.NotFound, 6);
    }

    [Test]
    public static void SpecificItemFoundNowhereIsReportedAsNotFound()
    {
        var def = NewDef();

        var shortfall = Compute([Specific(def, 10)], [NewThing(def, 4)]).Single().Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.NotFound, 6);
    }

    [Test]
    public static void ItemOutsideHomeIsReportedAsOutsideHome()
    {
        var def = NewDef();

        var shortfall = ComputeGeneric(def, 10, outsideHome: [NewThing(def, 10)]).Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.OutsideHome, 10);
    }

    [Test]
    public static void OnlyTheAmountOutsideHomeIsReportedAsOutsideHome()
    {
        var def = NewDef();

        var shortfalls = ComputeGeneric(def, 10, outsideHome: [NewThing(def, 1)]);

        Expect.AreEqual(2, shortfalls.Count);
        ExpectShortfall(shortfalls[0], RequiredItemShortfallReason.OutsideHome, 1);
        ExpectShortfall(shortfalls[1], RequiredItemShortfallReason.NotFound, 9);
    }

    [Test]
    public static void OnlyTheAmountOfASpecificItemOutsideHomeIsReportedAsOutsideHome()
    {
        var def = NewDef();

        var shortfalls = Compute([Specific(def, 10)], outsideHome: [NewThing(def, 1)]).Single();

        Expect.AreEqual(2, shortfalls.Count);
        ExpectShortfall(shortfalls[0], RequiredItemShortfallReason.OutsideHome, 1);
        ExpectShortfall(shortfalls[1], RequiredItemShortfallReason.NotFound, 9);
    }

    [Test]
    public static void StacksOutsideHomeAreAddedUp()
    {
        var def = NewDef();

        var shortfalls = ComputeGeneric(def, 10, outsideHome: [NewThing(def, 3), NewThing(def, 4)]);

        Expect.AreEqual(2, shortfalls.Count);
        ExpectShortfall(shortfalls[0], RequiredItemShortfallReason.OutsideHome, 7);
        ExpectShortfall(shortfalls[1], RequiredItemShortfallReason.NotFound, 3);
    }

    [Test]
    public static void MoreStockOutsideHomeThanNeededOnlyReportsTheNeededAmount()
    {
        var def = NewDef();

        var shortfall = ComputeGeneric(def, 5, outsideHome: [NewThing(def, 20)]).Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.OutsideHome, 5);
    }

    [Test]
    public static void StockOutsideHomeOnlyExplainsWhatForbiddenStockDoesnt()
    {
        var def = NewDef();

        var shortfalls = ComputeGeneric(
            def,
            10,
            colony: [NewThing(def, 3)],
            outsideHome: [NewThing(def, 2)],
            isForbidden: _ => true
        );

        Expect.AreEqual(3, shortfalls.Count);
        ExpectShortfall(shortfalls[0], RequiredItemShortfallReason.Forbidden, 3);
        ExpectShortfall(shortfalls[1], RequiredItemShortfallReason.OutsideHome, 2);
        ExpectShortfall(shortfalls[2], RequiredItemShortfallReason.NotFound, 5);
    }

    [Test]
    public static void StockOutsideHomeIsOnlyCountedOnceAcrossShuttles()
    {
        var def = NewDef();

        var shortfalls = Compute(
            [Generic(def, 20), Generic(def, 20)],
            outsideHome: [NewThing(def, 20)]
        );

        ExpectShortfall(shortfalls[0].Single(), RequiredItemShortfallReason.OutsideHome, 20);
        ExpectShortfall(shortfalls[1].Single(), RequiredItemShortfallReason.NotFound, 20);
    }

    [Test]
    public static void CoveredRequirementIsFineWithMoreStockOutsideHome()
    {
        var def = NewDef();

        Expect.IsEmpty(
            ComputeGeneric(def, 10, colony: [NewThing(def, 10)], outsideHome: [NewThing(def, 5)])
        );
    }

    [Test]
    public static void ForbiddenItemIsReportedAsForbiddenWithTheForbiddenAmount()
    {
        var def = NewDef();
        var forbidden = NewThing(def, 7);

        var shortfall = ComputeGeneric(
                def,
                10,
                colony: [NewThing(def, 3), forbidden],
                isForbidden: thing => thing == forbidden
            )
            .Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.Forbidden, 7);
    }

    [Test]
    public static void ForbiddenStockListedFirstIsLeftAloneWhenFreeStockCoversTheNeed()
    {
        var def = NewDef();
        var forbidden = NewThing(def, 50);

        Expect.IsEmpty(
            ComputeGeneric(
                def,
                10,
                colony: [forbidden, NewThing(def, 10)],
                isForbidden: thing => thing == forbidden
            )
        );
    }

    [Test]
    public static void RequirementPartlyForbiddenAndPartlyMissingReportsBothParts()
    {
        var def = NewDef();
        var forbidden = NewThing(def, 3);

        var shortfalls = ComputeGeneric(
            def,
            10,
            colony: [NewThing(def, 2), forbidden],
            isForbidden: thing => thing == forbidden
        );

        Expect.AreEqual(2, shortfalls.Count);
        ExpectShortfall(shortfalls[0], RequiredItemShortfallReason.Forbidden, 3);
        ExpectShortfall(shortfalls[1], RequiredItemShortfallReason.NotFound, 5);
    }

    [Test]
    public static void StockLoadersCantReachIsReportedAsOutOfReach()
    {
        var def = NewDef();
        var unreachable = NewThing(def, 7);

        var shortfall = ComputeGeneric(
                def,
                10,
                colony: [NewThing(def, 3), unreachable],
                isReachable: thing => thing != unreachable
            )
            .Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.OutOfReach, 7);
    }

    private static ShuttleCargoNeed CutOff(
        ThingDef def,
        int required,
        IEnumerable<Thing>? inFlight = null,
        Func<Thing, bool>? isReachable = null
    ) =>
        new(
            [],
            [new(def, required)],
            inFlight ?? [],
            isCutOffFromLoaders: true,
            isReachable: isReachable
        );

    [Test]
    public static void HaulableStockForACutOffShuttleBlamesTheShuttle()
    {
        var def = NewDef();

        var shortfall = Compute([CutOff(def, 10)], colony: [NewThing(def, 10)]).Single().Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.ShuttleOutOfReach, 10);
    }

    [Test]
    public static void ACutOffShuttleLeavesOtherReasonsOnTheirOwnAmounts()
    {
        var def = NewDef();
        var forbidden = NewThing(def, 2);
        var unreachable = NewThing(def, 3);

        var shortfalls = Compute(
                [CutOff(def, 10, isReachable: thing => thing != unreachable)],
                colony: [NewThing(def, 4), forbidden, unreachable],
                isForbidden: thing => thing == forbidden
            )
            .Single();

        Expect.AreEqual(4, shortfalls.Count);
        ExpectShortfall(shortfalls[0], RequiredItemShortfallReason.ShuttleOutOfReach, 4);
        ExpectShortfall(shortfalls[1], RequiredItemShortfallReason.Forbidden, 2);
        ExpectShortfall(shortfalls[2], RequiredItemShortfallReason.OutOfReach, 3);
        ExpectShortfall(shortfalls[3], RequiredItemShortfallReason.NotFound, 1);
    }

    [Test]
    public static void ACutOffShuttleDoesntBlameItselfForCargoAlreadyInFlight()
    {
        var def = NewDef();

        Expect.IsEmpty(Compute([CutOff(def, 10, inFlight: [NewThing(def, 10)])]).Single());
    }

    [Test]
    public static void OnlyTheCutOffShuttleOfASplitSaleIsBlamed()
    {
        var def = NewDef();

        var shortfalls = Compute([Generic(def, 10), CutOff(def, 10)], colony: [NewThing(def, 20)]);

        Expect.IsEmpty(shortfalls[0]);
        ExpectShortfall(shortfalls[1].Single(), RequiredItemShortfallReason.ShuttleOutOfReach, 10);
    }

    [Test]
    public static void EachShuttleIsJudgedByWhatItsOwnLoadersCanReach()
    {
        var def = NewDef();
        var nearFirst = NewThing(def, 10);
        var nearSecond = NewThing(def, 10);

        var shortfalls = Compute(
            [
                Generic(def, 10, isReachable: thing => thing == nearFirst),
                Generic(def, 10, isReachable: thing => thing == nearSecond),
            ],
            colony: [nearSecond, nearFirst]
        );

        Expect.IsEmpty(shortfalls[0]);
        Expect.IsEmpty(shortfalls[1]);
    }

    [Test]
    public static void StockOnlyOneShuttlesLoadersCanReachIsOutOfReachForTheOther()
    {
        var def = NewDef();
        var nearFirst = NewThing(def, 20);

        var shortfalls = Compute(
            [
                Generic(def, 10, isReachable: thing => thing == nearFirst),
                Generic(def, 10, isReachable: thing => thing != nearFirst),
            ],
            colony: [nearFirst]
        );

        Expect.IsEmpty(shortfalls[0]);
        ExpectShortfall(shortfalls[1].Single(), RequiredItemShortfallReason.OutOfReach, 10);
    }

    [Test]
    public static void ACutOffShuttleLeavesStockToAShuttleWithItsOwnLoaders()
    {
        var def = NewDef();
        var nearLoaders = NewThing(def, 10);
        var elsewhere = NewThing(def, 10);

        var shortfalls = Compute(
            [CutOff(def, 10), Generic(def, 10, isReachable: thing => thing == nearLoaders)],
            colony: [nearLoaders, elsewhere]
        );

        ExpectShortfall(shortfalls[0].Single(), RequiredItemShortfallReason.ShuttleOutOfReach, 10);
        Expect.IsEmpty(shortfalls[1]);
    }

    [Test]
    public static void AShuttleStillOnItsWayLeavesStockToAShuttleWithItsOwnLoaders()
    {
        var def = NewDef();
        var nearLoaders = NewThing(def, 10);
        var elsewhere = NewThing(def, 10);

        var shortfalls = Compute(
            [
                new([], [new(def, 10)], [], hasLanded: false),
                Generic(def, 10, isReachable: thing => thing == nearLoaders),
            ],
            colony: [nearLoaders, elsewhere]
        );

        Expect.IsEmpty(shortfalls[0]);
        Expect.IsEmpty(shortfalls[1]);
    }

    [Test]
    public static void UnreachableStockIsFineWhenReachableStockCoversTheNeed()
    {
        var def = NewDef();
        var unreachable = NewThing(def, 7);

        Expect.IsEmpty(
            ComputeGeneric(
                def,
                10,
                colony: [unreachable, NewThing(def, 10)],
                isReachable: thing => thing != unreachable
            )
        );
    }

    [Test]
    public static void ForbiddenAndUnreachableStockIsReportedAsForbidden()
    {
        var def = NewDef();

        var shortfall = ComputeGeneric(
                def,
                10,
                colony: [NewThing(def, 10)],
                isForbidden: _ => true,
                isReachable: _ => false
            )
            .Single();

        ExpectShortfall(shortfall, RequiredItemShortfallReason.Forbidden, 10);
    }

    [Test]
    public static void ShortageSharedByTwoShuttlesIsReportedAsSoonAsItExists()
    {
        var def = NewDef();

        var shortfalls = Compute([Generic(def, 60), Generic(def, 60)], [NewThing(def, 60)]);

        Expect.IsEmpty(shortfalls[0]);
        ExpectShortfall(shortfalls[1].Single(), RequiredItemShortfallReason.NotFound, 60);
    }

    [Test]
    public static void ForbiddenStockIsOnlyCountedOnceAcrossShuttles()
    {
        var def = NewDef();

        var shortfalls = Compute(
            [Generic(def, 20), Generic(def, 20)],
            [NewThing(def, 20)],
            isForbidden: _ => true
        );

        ExpectShortfall(shortfalls[0].Single(), RequiredItemShortfallReason.Forbidden, 20);
        ExpectShortfall(shortfalls[1].Single(), RequiredItemShortfallReason.NotFound, 20);
    }

    [Test]
    public static void FreeStockIsHandedOutBeforeAnyShuttleIsToldItIsForbidden()
    {
        var def = NewDef();
        var forbidden = NewThing(def, 60);

        var shortfalls = Compute(
            [Generic(def, 60), Generic(def, 60)],
            [NewThing(def, 60), forbidden],
            isForbidden: thing => thing == forbidden
        );

        Expect.IsEmpty(shortfalls[0]);
        ExpectShortfall(shortfalls[1].Single(), RequiredItemShortfallReason.Forbidden, 60);
    }

    [Test]
    public static void ShuttleInFlightCargoOnlyCountsForThatShuttle()
    {
        var def = NewDef();

        var shortfalls = Compute([
            Generic(def, 10),
            Generic(def, 10, inFlight: [NewThing(def, 10)]),
        ]);

        ExpectShortfall(shortfalls[0].Single(), RequiredItemShortfallReason.NotFound, 10);
        Expect.IsEmpty(shortfalls[1]);
    }

    [Test]
    public static void GenericShortfallAppliesToItsDefOnly()
    {
        var def = NewDef();

        var shortfall = ComputeGeneric(def, 1).Single();

        Expect.IsTrue(shortfall.AppliesTo(NewThing(def, 1)));
        Expect.IsFalse(shortfall.AppliesTo(NewThing(NewDef(), 1)));
    }

    [Test]
    public static void EveryReasonHasALabelAndTooltip()
    {
        foreach (var reason in Enum.GetValues<RequiredItemShortfallReason>())
        {
            Expect.IsTrue(RequiredItemShortfall.ReasonLabelKey(reason).CanTranslate());
            Expect.IsTrue(RequiredItemShortfall.ReasonTooltipKey(reason).CanTranslate());
            Expect.IsTrue(
                RequiredItemShortfall.ReasonTooltipKey(reason, forAmends: true).CanTranslate()
            );
        }
    }
}
