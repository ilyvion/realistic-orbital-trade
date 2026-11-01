using DevTools.Testing;
using Verse.AI;

namespace RealisticOrbitalTrade.Tests;

// TradeAgreement.SellableColonyItems mirrors vanilla's ColonyThingsWillingToBuy without any pawn.
[TestFixture(TestType.Playing)]
internal sealed class SellableColonyItemsTests
{
    private const int SteelCount = 50;

    private static List<Thing> Sellable(TradeScene scene) =>
        [.. TradeAgreement.SellableColonyItems(scene.Map, scene.TradeShip)];

    private static List<Thing> Steel(TradeScene scene) =>
        [.. scene.Map.listerThings.ThingsOfDef(RimWorld.ThingDefOf.Steel)];

    [Test]
    public static void IncludesEverythingVanillaOffersOtherThanPawns()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelCount);
        var colonist = scene.Negotiator;

        var vanilla = new Pawn_TraderTracker(colonist)
            .ColonyThingsWillingToBuy(colonist)
            .Where(thing => thing is not Pawn);

        Expect.IsEmpty(vanilla.Except(Sellable(scene)));
    }

    [Test]
    public static void OnlyAddsToVanillaWhatTheColonistCantReach()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelCount);
        scene.WallOffStacksOf(RimWorld.ThingDefOf.Steel, withForbiddenDoor: false);
        var colonist = scene.Negotiator;

        var vanilla = new Pawn_TraderTracker(colonist).ColonyThingsWillingToBuy(colonist).ToList();

        foreach (var added in Sellable(scene).Except(vanilla))
        {
            Expect.IsFalse(
                scene.Map.reachability.CanReach(
                    colonist.Position,
                    added.SpawnedParentOrMe,
                    PathEndMode.Touch,
                    TraverseMode.PassDoors,
                    Danger.Some
                ),
                $"{added} isn't offered by vanilla for a reason other than reach"
            );
        }
    }

    [Test]
    public static void IncludesGoodsNoColonistCanReach()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelCount);
        scene.WallOffStacksOf(RimWorld.ThingDefOf.Steel, withForbiddenDoor: false);

        var sellable = Sellable(scene);

        Expect.IsTrue(Steel(scene).All(sellable.Contains));
    }

    [Test]
    public static void LeavesOutGoodsOutsideTheHomeArea()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(RimWorld.ThingDefOf.Steel, SteelCount);
        var cells = Steel(scene).Select(steel => steel.Position).ToList();
        foreach (var cell in cells)
        {
            scene.Map.areaManager.Home[cell] = false;
        }

        var sellable = Sellable(scene);

        foreach (var cell in cells)
        {
            scene.Map.areaManager.Home[cell] = true;
        }
        Expect.IsFalse(Steel(scene).Any(sellable.Contains));
    }

    [Test]
    public static void LeavesOutPawns()
    {
        using var scene = new TradeScene(Find.CurrentMap);

        Expect.IsFalse(Sellable(scene).Any(thing => thing is Pawn));
    }
}
