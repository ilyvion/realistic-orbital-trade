using DevTools.Testing;
using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Tests;

// The amends shuttle loads what it requires by itself and explains what colonists can't load.
[TestFixture(TestType.Playing)]
internal sealed class AmendsShuttleEndToEndTests
{
    // The amends shuttle has the prisoners it requires loaded without the player choosing to.
    [Test]
    public static IEnumerator TheAmendsShuttleLoadsTheArrestedHaulHelperByItself()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Pawn? arrested = null;
        Thing? shuttle = null;
        yield return HaulHelperEndToEndTests.ArrestAndWaitForAmendsShuttle(
            scene,
            (pawn, landed) => (arrested, shuttle) = (pawn, landed)
        );
        if (arrested == null || shuttle == null)
        {
            yield break;
        }

        // Outside a prison cell a prisoner tries to escape, and vanilla won't load an escaping
        // prisoner.
        _ = arrested.health.AddHediff(HediffDefOf.Anesthetic);
        var transporter = shuttle.TryGetComp<CompTransporter>();
        bool SetToLoadOrAboard()
        {
            return transporter.innerContainer.Contains(arrested)
                || transporter.leftToLoad?.Any(row => row.things.Contains(arrested)) == true;
        }
        yield return scene.TickUntil(SetToLoadOrAboard);

        Expect.IsTrue(SetToLoadOrAboard(), "The amends shuttle didn't set the prisoner to load");
        Expect.IsFalse(arrested.Dead, "The prisoner died instead of being loaded");
        if (!arrested.Destroyed)
        {
            arrested.Destroy();
        }
    }

    // With the silver owed forbidden, the amends shuttle explains why it can't be loaded, without
    // suggesting a renegotiation it doesn't offer.
    [Test]
    public static IEnumerator TheAmendsShuttleExplainsForbiddenSilver()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Pawn? arrested = null;
        Thing? shuttle = null;
        yield return HaulHelperEndToEndTests.ArrestAndWaitForAmendsShuttle(
            scene,
            (pawn, landed) => (arrested, shuttle) = (pawn, landed)
        );
        if (arrested == null || shuttle == null)
        {
            yield break;
        }

        var silverOwed = shuttle
            .TryGetComp<CompShuttle>()
            .requiredItems.Where(item => item.ThingDef == scene.SilverDef)
            .Sum(item => item.Count);
        Expect.IsTrue(silverOwed > 0, "The amends shuttle doesn't require silver");
        scene.PlaceOnMap(scene.SilverDef, silverOwed);
        foreach (var silver in scene.Map.listerThings.ThingsOfDef(scene.SilverDef))
        {
            silver.SetForbidden(true, warnOnFail: false);
        }

        var comp = shuttle.TryGetComp<CompTradeShuttle>();
        bool ForbiddenShortfall()
        {
            return comp.requiredItemShortfalls.Any(shortfall =>
                shortfall.Reason == RequiredItemShortfallReason.Forbidden
                && shortfall.Item.def == scene.SilverDef
            );
        }
        yield return scene.TickUntil(ForbiddenShortfall);

        Expect.IsTrue(ForbiddenShortfall(), "The forbidden silver isn't reported");
        var inspectString = comp.CompInspectStringExtra() ?? "";
        Expect.IsTrue(
            inspectString.Contains(
                "RealisticOrbitalTrade.AmendsRequiredItemsForbiddenInspectString".Translate(),
                StringComparison.Ordinal
            ),
            $"The amends shuttle doesn't explain the forbidden silver: {inspectString}"
        );
        foreach (var shortfall in comp.requiredItemShortfalls)
        {
            Expect.IsFalse(
                shortfall.AmendsTooltip.Contains("renegotiate", StringComparison.OrdinalIgnoreCase),
                $"The amends shuttle suggests renegotiating: {shortfall.AmendsTooltip}"
            );
        }
        Expect.IsFalse(
            inspectString.Contains("renegotiate", StringComparison.OrdinalIgnoreCase),
            $"The amends shuttle suggests renegotiating: {inspectString}"
        );
        arrested.Destroy();
    }

    [Test]
    public static void TradeAndAmendsShuttlesExplainEveryShortfallInTheirOwnWords()
    {
        var trade = ThingMaker
            .MakeThing(ThingDefOf.ROT_TradeShuttle)
            .TryGetComp<CompTradeShuttle>();
        var amends = ThingMaker
            .MakeThing(ThingDefOf.ROT_ExplosiveRiggedAmendmentTradeShuttle)
            .TryGetComp<CompTradeShuttle>();
        foreach (
            var shortfall in new[]
            {
                "Missing",
                "Forbidden",
                "OutsideHome",
                "OutOfReach",
                "ShuttleOutOfReach",
            }
        )
        {
            Expect.IsTrue(trade.ShortfallInspectKey(shortfall).CanTranslate(), shortfall);
            Expect.IsTrue(amends.ShortfallInspectKey(shortfall).CanTranslate(), shortfall);
            Expect.AreNotEqual(
                trade.ShortfallInspectKey(shortfall),
                amends.ShortfallInspectKey(shortfall),
                shortfall
            );
        }
    }
}
