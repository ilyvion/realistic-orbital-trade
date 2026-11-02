using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// ThingDefCountWithRequirements.Matches is the identity predicate behind every required-cargo
// decision.
[TestFixture(TestType.Playing)]
internal sealed class ThingDefCountWithRequirementsMatchesTests
{
    private static Thing MakeThing(ThingDef def, ThingDef? stuff = null, int hitPoints = -1)
    {
        var thing = ThingMaker.MakeThing(def, stuff);
        if (hitPoints >= 0)
        {
            thing.HitPoints = hitPoints;
        }
        return thing;
    }

    private static Thing MakeQualityThing(ThingDef def, QualityCategory quality)
    {
        var thing = ThingMaker.MakeThing(def, RimWorld.ThingDefOf.Cloth);
        thing.TryGetComp<CompQuality>().SetQuality(quality, null);
        return thing;
    }

    private static ThingDefCountWithRequirements HealthTrackedRequirement(
        ThingDef def,
        Thing sold
    ) =>
        new()
        {
            def = def,
            stuffDef = sold.Stuff,
            count = 1,
            healthAffectsPrice = true,
            hitPoints = sold.HitPoints,
            maxHitPoints = sold.MaxHitPoints,
        };

    [Test]
    public static void ConditionChangedShortfallAppliesOnlyToItemsOutsideTheRequiredCondition()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var intact = MakeThing(def, RimWorld.ThingDefOf.Cloth);
        var damaged = MakeThing(def, RimWorld.ThingDefOf.Cloth, hitPoints: 1);
        var shortfall = new RequiredItemShortfallCalculator(
            [intact, damaged],
            _ => false,
            _ => true,
            () => []
        )
            .Compute([new([HealthTrackedRequirement(def, intact).WithCount(2)], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(RequiredItemShortfallReason.ConditionChanged, shortfall.Reason);
        Expect.IsTrue(shortfall.AppliesTo(damaged));
        Expect.IsFalse(shortfall.AppliesTo(intact));
    }

    // Regression guard: a healthy item sold under a different requirement also fails this one's
    // hit point match, so it was treated as the item whose condition changed.
    [Test]
    public static void ConditionChangedShortfallDoesNotApplyToAnItemAnotherRequirementAccountsFor()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var (intact, damaged) = IntactAndDamagedRequirements();
        var drifted = MakeThing(
            def,
            RimWorld.ThingDefOf.Cloth,
            hitPoints: def.BaseMaxHitPoints / 2
        );
        var healthy = MakeDamagedParka();

        var shortfall = new RequiredItemShortfallCalculator(
            [drifted, healthy],
            _ => false,
            _ => true,
            () => []
        )
            .Compute([new([intact, damaged], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(RequiredItemShortfallReason.ConditionChanged, shortfall.Reason);
        Expect.IsTrue(shortfall.AppliesTo(drifted));
        Expect.IsFalse(shortfall.AppliesTo(healthy));
    }

    // The unsold item comes first, so it's the one claimed; the sold item's row must still count.
    [Test]
    public static void ConditionChangedShortfallAppliesToAnItemAnUnsoldOneWasClaimedAhead()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var (intact, _) = IntactAndDamagedRequirements();
        var unsold = MakeThing(def, RimWorld.ThingDefOf.Cloth, hitPoints: def.BaseMaxHitPoints / 2);
        var sold = MakeDamagedParka();

        var shortfall = new RequiredItemShortfallCalculator(
            [unsold, sold],
            _ => false,
            _ => true,
            () => []
        )
            .Compute([new([intact], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(1, shortfall.Item.count);
        Expect.IsTrue(shortfall.AppliesTo(unsold));
        Expect.IsTrue(shortfall.AppliesTo(sold));
    }

    [Test]
    public static void OtherShortfallsApplyOnlyToItemsInTheRequiredCondition()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var intact = MakeThing(def, RimWorld.ThingDefOf.Cloth);
        var damaged = MakeThing(def, RimWorld.ThingDefOf.Cloth, hitPoints: 1);
        var shortfall = new RequiredItemShortfall(
            HealthTrackedRequirement(def, intact),
            RequiredItemShortfallReason.Forbidden,
            matchesByDefOnly: false
        );

        Expect.IsTrue(shortfall.AppliesTo(intact));
        Expect.IsFalse(shortfall.AppliesTo(damaged));
    }

    [Test]
    public static void ItemDamagedPastToleranceOnlyMatchesIgnoringHitPoints()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var thing = MakeThing(def, RimWorld.ThingDefOf.Cloth);
        var required = HealthTrackedRequirement(def, thing);
        thing.HitPoints = 1;

        Expect.IsFalse(required.Matches(thing));
        Expect.IsTrue(required.MatchesIgnoringHitPoints(thing));
    }

    // Regression guard: reducing a sale of an item damaged past tolerance found no requirement to
    // reduce, so renegotiating couldn't take it off the shuttle's required cargo.
    [Test]
    public static void ReducingAnItemDamagedPastToleranceReducesItsRequirement()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var thing = MakeThing(def, RimWorld.ThingDefOf.Cloth);
        List<ThingDefCountWithRequirements> required = [HealthTrackedRequirement(def, thing)];
        thing.HitPoints = 1;
        var leftToTakeOff = 1;

        var found = ThingDefCountWithRequirements.TryReduceRequiredCount(
            required,
            thing,
            ref leftToTakeOff
        );

        Expect.IsTrue(found);
        Expect.AreEqual(0, leftToTakeOff);
        Expect.IsEmpty(required);
    }

    [Test]
    public static void ItemDamagedPastToleranceIsReportedAsConditionChanged()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var thing = MakeThing(def, RimWorld.ThingDefOf.Cloth);
        var required = HealthTrackedRequirement(def, thing);
        thing.HitPoints = 1;

        var shortfall = new RequiredItemShortfallCalculator(
            [thing],
            _ => false,
            _ => true,
            () => []
        )
            .Compute([new([required], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(RequiredItemShortfallReason.ConditionChanged, shortfall.Reason);
    }

    private static List<Thing> MakeParkas(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(_ =>
                    MakeThing(RimWorld.ThingDefOf.Apparel_Parka, RimWorld.ThingDefOf.Cloth)
                ),
        ];

    // Regression guard: stock in the recorded condition also matches ignoring hit points, so a
    // missing item was reported as having changed condition.
    [Test]
    public static void MissingItemIsNotExplainedByStockInTheRecordedCondition()
    {
        var parkas = MakeParkas(4);
        var required = HealthTrackedRequirement(RimWorld.ThingDefOf.Apparel_Parka, parkas[0])
            .WithCount(5);

        var shortfall = new RequiredItemShortfallCalculator(parkas, _ => false, _ => true, () => [])
            .Compute([new([required], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(RequiredItemShortfallReason.NotFound, shortfall.Reason);
        Expect.AreEqual(1, shortfall.Item.count);
    }

    [Test]
    public static void DamagedItemIsReportedAsConditionChangedAlongsideStockInTheRecordedCondition()
    {
        var parkas = MakeParkas(5);
        var required = HealthTrackedRequirement(RimWorld.ThingDefOf.Apparel_Parka, parkas[0])
            .WithCount(5);
        parkas[4].HitPoints = 1;

        var shortfall = new RequiredItemShortfallCalculator(parkas, _ => false, _ => true, () => [])
            .Compute([new([required], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(RequiredItemShortfallReason.ConditionChanged, shortfall.Reason);
        Expect.AreEqual(1, shortfall.Item.count);
    }

    // Two rows of parkas, one recorded intact and listed first, the other recorded nearly destroyed.
    private static (
        ThingDefCountWithRequirements intact,
        ThingDefCountWithRequirements damaged
    ) IntactAndDamagedRequirements()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        return (
            HealthTrackedRequirement(def, MakeThing(def, RimWorld.ThingDefOf.Cloth)),
            HealthTrackedRequirement(def, MakeThing(def, RimWorld.ThingDefOf.Cloth, hitPoints: 1))
        );
    }

    private static Thing MakeDamagedParka() =>
        MakeThing(RimWorld.ThingDefOf.Apparel_Parka, RimWorld.ThingDefOf.Cloth, hitPoints: 1);

    [Test]
    public static void MissingItemIsNotExplainedByStockHaulableForAnotherRequirement()
    {
        var (intact, damaged) = IntactAndDamagedRequirements();

        var shortfall = new RequiredItemShortfallCalculator(
            [MakeDamagedParka()],
            _ => false,
            _ => true,
            () => []
        )
            .Compute([new([intact, damaged], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(RequiredItemShortfallReason.NotFound, shortfall.Reason);
    }

    [Test]
    public static void MissingItemIsNotExplainedByForbiddenStockOfALaterRequirement()
    {
        var (intact, damaged) = IntactAndDamagedRequirements();

        var shortfalls = new RequiredItemShortfallCalculator(
            [MakeDamagedParka()],
            _ => true,
            _ => true,
            () => []
        )
            .Compute([new([intact, damaged], [], [])])
            .Single();

        Expect.AreEqual(2, shortfalls.Count);
        Expect.AreEqual(
            1,
            shortfalls.Count(s => s.Reason == RequiredItemShortfallReason.Forbidden)
        );
        Expect.AreEqual(1, shortfalls.Count(s => s.Reason == RequiredItemShortfallReason.NotFound));
    }

    [Test]
    public static void MissingItemIsNotExplainedByStockOutsideHomeOfALaterRequirement()
    {
        var (intact, damaged) = IntactAndDamagedRequirements();
        List<Thing> outsideHome = [MakeDamagedParka()];

        var shortfalls = new RequiredItemShortfallCalculator(
            [],
            _ => false,
            _ => true,
            () => outsideHome
        )
            .Compute([new([intact, damaged], [], [])])
            .Single();

        Expect.AreEqual(2, shortfalls.Count);
        Expect.AreEqual(
            1,
            shortfalls.Count(s => s.Reason == RequiredItemShortfallReason.OutsideHome)
        );
        Expect.AreEqual(1, shortfalls.Count(s => s.Reason == RequiredItemShortfallReason.NotFound));
    }

    [Test]
    public static void MissingItemIsNotExplainedByStockClaimedForAnotherShuttle()
    {
        var (intact, damaged) = IntactAndDamagedRequirements();

        var shortfalls = new RequiredItemShortfallCalculator(
            [MakeDamagedParka()],
            _ => false,
            _ => true,
            () => []
        ).Compute([new([intact], [], []), new([damaged], [], [])]);

        Expect.AreEqual(RequiredItemShortfallReason.NotFound, shortfalls[0].Single().Reason);
        Expect.IsEmpty(shortfalls[1]);
    }

    [Test]
    public static void DamagedStockNoOtherRequirementClaimsStillExplainsAMissingItem()
    {
        var (intact, damaged) = IntactAndDamagedRequirements();

        var shortfall = new RequiredItemShortfallCalculator(
            [MakeDamagedParka(), MakeDamagedParka()],
            _ => false,
            _ => true,
            () => []
        )
            .Compute([new([intact, damaged], [], [])])
            .Single()
            .Single();

        Expect.AreEqual(RequiredItemShortfallReason.ConditionChanged, shortfall.Reason);
    }

    private static void ExpectShortfallCounts(
        List<RequiredItemShortfall> shortfalls,
        int conditionChanged,
        int notFound
    )
    {
        Expect.AreEqual(
            conditionChanged,
            shortfalls
                .Where(s => s.Reason == RequiredItemShortfallReason.ConditionChanged)
                .Sum(s => s.Item.count)
        );
        Expect.AreEqual(
            notFound,
            shortfalls
                .Where(s => s.Reason == RequiredItemShortfallReason.NotFound)
                .Sum(s => s.Item.count)
        );
    }

    // Regression guard: one damaged item labelled everything missing as having changed condition.
    [Test]
    public static void DamagedItemExplainsOnlyAsManyMissingItemsAsThereAreDamagedOnes()
    {
        var (intact, _) = IntactAndDamagedRequirements();

        var shortfalls = new RequiredItemShortfallCalculator(
            [MakeDamagedParka(), MakeDamagedParka()],
            _ => false,
            _ => true,
            () => []
        )
            .Compute([new([intact.WithCount(5)], [], [])])
            .Single();

        ExpectShortfallCounts(shortfalls, conditionChanged: 2, notFound: 3);
    }

    [Test]
    public static void DamagedItemExplainsAMissingItemForOnlyOneShuttle()
    {
        var (intact, _) = IntactAndDamagedRequirements();

        var shortfalls = new RequiredItemShortfallCalculator(
            [MakeDamagedParka()],
            _ => false,
            _ => true,
            () => []
        ).Compute([new([intact], [], []), new([intact], [], [])]);

        ExpectShortfallCounts(shortfalls[0], conditionChanged: 1, notFound: 0);
        ExpectShortfallCounts(shortfalls[1], conditionChanged: 0, notFound: 1);
    }

    [Test]
    public static void DamagedItemOutsideHomeExplainsOnlyOneMissingItem()
    {
        var (intact, _) = IntactAndDamagedRequirements();
        List<Thing> outsideHome = [MakeDamagedParka()];

        var shortfalls = new RequiredItemShortfallCalculator(
            [],
            _ => false,
            _ => true,
            () => outsideHome
        )
            .Compute([new([intact.WithCount(3)], [], [])])
            .Single();

        ExpectShortfallCounts(shortfalls, conditionChanged: 1, notFound: 2);
    }

    [Test]
    public static void ZeroCountNeverMatches()
    {
        var required = new ThingDefCountWithRequirements
        {
            def = RimWorld.ThingDefOf.Silver,
            count = 0,
        };

        Expect.IsFalse(required.Matches(MakeThing(RimWorld.ThingDefOf.Silver)));
    }

    [Test]
    public static void SameDefMatchesAndOtherDefDoesNot()
    {
        var required = new ThingDefCountWithRequirements
        {
            def = RimWorld.ThingDefOf.Silver,
            count = 5,
        };

        Expect.IsTrue(required.Matches(MakeThing(RimWorld.ThingDefOf.Silver)));
        Expect.IsFalse(required.Matches(MakeThing(RimWorld.ThingDefOf.Steel)));
    }

    [Test]
    public static void WrongStuffDoesNotMatch()
    {
        var required = new ThingDefCountWithRequirements
        {
            def = RimWorld.ThingDefOf.Apparel_Parka,
            stuffDef = RimWorld.ThingDefOf.Cloth,
            count = 1,
        };

        Expect.IsTrue(
            required.Matches(
                MakeThing(RimWorld.ThingDefOf.Apparel_Parka, RimWorld.ThingDefOf.Cloth)
            )
        );
        Expect.IsFalse(
            required.Matches(
                MakeThing(RimWorld.ThingDefOf.Apparel_Parka, RimWorld.ThingDefOf.Leather_Plain)
            )
        );
    }

    [Test]
    public static void InnerThingRequirementNeedsAMinifiedWrapper()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var required = new ThingDefCountWithRequirements
        {
            def = def,
            count = 1,
            isInnerThing = true,
        };
        var inner = MakeThing(def, RimWorld.ThingDefOf.Cloth);
        required.stuffDef = RimWorld.ThingDefOf.Cloth;

        Expect.IsFalse(required.Matches(inner));
    }

    [Test]
    public static void MinifiedWrapperIsNotUnwrappedWhenNotInnerThing()
    {
        var def = RimWorld.ThingDefOf.Battery;
        var inner = MakeThing(def);
        var minified = inner.MakeMinified();

        var wantsInner = new ThingDefCountWithRequirements
        {
            def = def,
            count = 1,
            isInnerThing = true,
        };
        var wantsWrapper = new ThingDefCountWithRequirements
        {
            def = def,
            count = 1,
            isInnerThing = false,
        };

        Expect.IsTrue(wantsInner.Matches(minified));
        Expect.IsFalse(wantsWrapper.Matches(minified));
    }

    [Test]
    public static void QualityOnlyMattersWhenRequired()
    {
        var def = RimWorld.ThingDefOf.Apparel_Parka;
        var good = MakeQualityThing(def, QualityCategory.Good);
        var qualityIgnored = new ThingDefCountWithRequirements
        {
            def = def,
            stuffDef = RimWorld.ThingDefOf.Cloth,
            count = 1,
            quality = QualityCategory.Poor,
        };
        var qualityRequired = qualityIgnored.WithCount(1);
        qualityRequired.hasQuality = true;

        Expect.IsTrue(qualityIgnored.Matches(good));
        Expect.IsFalse(qualityRequired.Matches(good));
        qualityRequired.quality = QualityCategory.Good;
        Expect.IsTrue(qualityRequired.Matches(good));
    }

    [Test]
    public static void HitPointsAtToleranceBoundaryMatchAndBeyondDoNot()
    {
        var def = RimWorld.ThingDefOf.Steel;
        var savedTolerance = Settings._hitPointsTolerancePercent;
        Settings._hitPointsTolerancePercent = 0;
        try
        {
            // The allowance is at least 5 hit points.
            var required = new ThingDefCountWithRequirements
            {
                def = def,
                count = 1,
                healthAffectsPrice = true,
                hitPoints = 50,
                maxHitPoints = 100,
            };

            Expect.IsTrue(required.Matches(MakeThing(def, hitPoints: 55)));
            Expect.IsFalse(required.Matches(MakeThing(def, hitPoints: 56)));
            Expect.IsTrue(required.Matches(MakeThing(def, hitPoints: 45)));
            Expect.IsFalse(required.Matches(MakeThing(def, hitPoints: 44)));
        }
        finally
        {
            Settings._hitPointsTolerancePercent = savedTolerance;
        }
    }

    [Test]
    public static void RequiredThingMatchesOnlyThatReference()
    {
        var def = RimWorld.ThingDefOf.Silver;
        var wanted = MakeThing(def);
        var other = MakeThing(def);
        var required = new ThingDefCountWithRequirements
        {
            def = def,
            count = 1,
            requiredThing = wanted,
        };

        Expect.IsTrue(required.Matches(wanted));
        Expect.IsFalse(required.Matches(other));
    }
}
