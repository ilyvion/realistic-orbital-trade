using DevTools.Testing;
using RealisticOrbitalTrade.HaulHelpers;

namespace RealisticOrbitalTrade.Tests;

// Every haul helper belongs to one permanent orbital traders' guild faction.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelperFactionTests
{
    [Test]
    public static void EveryHaulHelperSharesOnePermanentFaction()
    {
        var faction = HaulHelperUtility.GetOrCreateFaction();

        Expect.AreEqual(
            faction,
            HaulHelperUtility.GetOrCreateFaction(),
            "A second haul helper faction was created"
        );
        Expect.IsFalse(faction.temporary, "The haul helper faction is temporary");
        Expect.IsTrue(
            Find.FactionManager.AllFactionsListForReading.Contains(faction),
            "The haul helper faction isn't in the faction manager"
        );
    }

    [Test]
    public static void ACarriedPrisonerKeepsItsFactionWhenVanillaRemovesUnusedFactions()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var prisoner = LostHaulHelperAmendsTests.SpawnArrestedHaulHelper(scene);
        prisoner.DeSpawn();
        Expect.IsTrue(
            scene.Negotiator.carryTracker.innerContainer.TryAdd(prisoner),
            "The prisoner couldn't be picked up"
        );

        // Any quest being cleaned up has vanilla remove the temporary factions nothing spawned uses.
        Find.FactionManager.Notify_QuestCleanedUp(null);
        Find.FactionManager.FactionManagerTick();

        Expect.IsTrue(
            Find.FactionManager.AllFactionsListForReading.Contains(prisoner.Faction),
            "The carried prisoner's faction was removed"
        );
        Expect.IsTrue(
            HaulHelperUtility.IsHaulHelper(prisoner),
            "The carried prisoner lost its haul helper faction"
        );
        Expect.IsTrue(
            RealisticOrbitalTradeGameComponent.Current.ArrestedHaulHelpers.Contains(prisoner),
            "The carried prisoner is no longer owed back"
        );
    }
}
