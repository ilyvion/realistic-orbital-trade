using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// Accepting a new trade that hires haul helpers and exchanges nothing else asks the player to
// confirm it first.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelperOnlyTradeEndToEndTests
{
    [Test]
    public static void ConfirmingATradeOfOnlyHaulHelpersHiresThem()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(scene.SilverDef, 1000);

        Expect.IsTrue(
            scene.HireOnlyHaulHelpers(Tradeable_HaulHelpers.MaxCount, confirm: true),
            "Hiring only haul helpers didn't ask for confirmation"
        );

        Expect.IsTrue(OngoingTradeQuestExists(), "Confirming didn't start the trade");
        Expect.AreEqual(
            Tradeable_HaulHelpers.MaxCount,
            scene.TradeAgreement?.haulHelperCount ?? 0,
            "Confirming didn't hire the haul helpers"
        );
    }

    [Test]
    public static void DecliningATradeOfOnlyHaulHelpersMakesNoTrade()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(scene.SilverDef, 1000);

        Expect.IsTrue(
            scene.HireOnlyHaulHelpers(Tradeable_HaulHelpers.MaxCount, confirm: false),
            "Hiring only haul helpers didn't ask for confirmation"
        );

        Expect.IsFalse(OngoingTradeQuestExists(), "Declining still started the trade");
    }

    private static bool OngoingTradeQuestExists() =>
        Find.QuestManager.QuestsListForReading.Any(q =>
            q.root == QuestScriptDefOf.ROT_TradeShipTransportShip && !q.Historical
        );
}
