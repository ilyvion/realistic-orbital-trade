using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// Each requirement colonists can't cover must be named with how much of it is short and why.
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

    private static List<RequiredItemShortfall> ComputeGeneric(
        ThingDef def,
        int required,
        IEnumerable<Thing>? colony = null,
        IEnumerable<Thing>? inFlight = null,
        IEnumerable<Thing>? outsideHome = null,
        Func<Thing, bool>? isForbidden = null
    ) =>
        CompTradeShuttle.ComputeShortfalls(
            [],
            [new(def, required)],
            colony ?? [],
            inFlight ?? [],
            outsideHome ?? [],
            isForbidden ?? (_ => false)
        );

    [Test]
    public static void CoveredRequirementHasNoShortfall()
    {
        var def = NewDef();

        Expect.IsEmpty(ComputeGeneric(def, 10, colony: [NewThing(def, 10)]));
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
    public static void ItemFoundNowhereIsReportedAsNotFoundWithTheMissingAmount()
    {
        var def = NewDef();

        var shortfall = ComputeGeneric(def, 10, colony: [NewThing(def, 4)]).Single();

        Expect.AreEqual(RequiredItemShortfallReason.NotFound, shortfall.Reason);
        Expect.AreEqual(6, shortfall.Item.count);
    }

    [Test]
    public static void ItemOutsideHomeIsReportedAsOutsideHome()
    {
        var def = NewDef();

        var shortfall = ComputeGeneric(def, 10, outsideHome: [NewThing(def, 10)]).Single();

        Expect.AreEqual(RequiredItemShortfallReason.OutsideHome, shortfall.Reason);
        Expect.AreEqual(10, shortfall.Item.count);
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

        Expect.AreEqual(RequiredItemShortfallReason.Forbidden, shortfall.Reason);
        Expect.AreEqual(7, shortfall.Item.count);
    }

    [Test]
    public static void ForbiddenStockBeyondWhatIsNeededIsNotAShortfall()
    {
        var def = NewDef();
        var forbidden = NewThing(def, 50);

        Expect.IsEmpty(
            ComputeGeneric(
                def,
                10,
                colony: [NewThing(def, 10), forbidden],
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
        Expect.AreEqual(RequiredItemShortfallReason.Forbidden, shortfalls[0].Reason);
        Expect.AreEqual(3, shortfalls[0].Item.count);
        Expect.AreEqual(RequiredItemShortfallReason.NotFound, shortfalls[1].Reason);
        Expect.AreEqual(5, shortfalls[1].Item.count);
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
        }
    }
}
