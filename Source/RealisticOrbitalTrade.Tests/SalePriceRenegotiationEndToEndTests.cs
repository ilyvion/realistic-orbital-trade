using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// Regression guard: a renegotiation priced every sold item at its current condition, so damage
// done after the sale changed the silver of rows the player left as agreed.
[TestFixture(TestType.Playing)]
internal sealed class SalePriceRenegotiationEndToEndTests
{
    private static ThingDef Pistol => DefDatabase<ThingDef>.GetNamed("Gun_Autopistol");

    private static TradeScene NewScene() =>
        new(Find.CurrentMap, traderKind: "Orbital_CombatSupplier");

    private static IEnumerator SellPistols(TradeScene scene, int count)
    {
        scene.StopColonistsHauling();
        scene.PlaceOnMap(Pistol, count);
        yield return scene.SellAndWaitForLanding(Pistol, count);
    }

    private static List<Thing> SoldPistols(TradeScene scene) =>
        [.. scene.TradeAgreement!.thingsSoldToTrader.Select(sold => sold.thing)];

    private static float SoldUnitPrice(TradeScene scene)
    {
        var prices = scene.TradeAgreement!.soldPrices.Select(price => price.unitPrice).ToList();
        Expect.IsTrue(prices.Count > 0, "The sale recorded no price");
        return prices.Count > 0 ? prices[0] : 0f;
    }

    [Test]
    public static IEnumerator ARenegotiationKeepsPayingTheSalePriceOfADamagedItem()
    {
        using var scene = NewScene();
        yield return SellPistols(scene, 1);
        var agreedSilver = scene.CurrentSale!.SilverOwed;
        var pistol = SoldPistols(scene).Single();
        pistol.HitPoints = pistol.MaxHitPoints * 7 / 10;

        var (silverOwed, currentUnitPrice) = scene.PreviewRenegotiatedRowOf(pistol, 1);

        Expect.LessThan(
            Mathf.RoundToInt(currentUnitPrice),
            agreedSilver,
            "The damage didn't lower the pistol's price"
        );
        Expect.AreEqual(agreedSilver, silverOwed, "The untouched row was repriced");
    }

    [Test]
    public static IEnumerator UnsellingPartOfARowRefundsWhatItWasSoldFor()
    {
        using var scene = NewScene();
        yield return SellPistols(scene, 2);
        var unitPrice = SoldUnitPrice(scene);
        Expect.AreEqual(
            Mathf.RoundToInt(2 * unitPrice),
            scene.CurrentSale!.SilverOwed,
            "The recorded price isn't what the sale paid"
        );
        var pistols = SoldPistols(scene);
        foreach (var pistol in pistols)
        {
            pistol.HitPoints = pistol.MaxHitPoints * 7 / 10;
        }

        scene.RenegotiateRowOf(pistols[0], 1);

        Expect.AreEqual(
            Mathf.RoundToInt(unitPrice),
            scene.CurrentSale.SilverOwed,
            "The pistol left on the sale isn't paid what it was sold for"
        );
    }

    [Test]
    public static IEnumerator SellingMoreThanAgreedPaysTheCurrentPriceForTheExtra()
    {
        using var scene = NewScene();
        yield return SellPistols(scene, 1);
        var unitPrice = SoldUnitPrice(scene);
        var sold = SoldPistols(scene).Single();
        sold.HitPoints = sold.MaxHitPoints / 2;
        scene.PlaceOnMap(Pistol, 1);
        var spare = scene.Map.listerThings.ThingsOfDef(Pistol).Single(pistol => pistol != sold);
        spare.HitPoints = sold.HitPoints;
        Expect.AreEqual(
            1,
            scene.DealInRenegotiation(Pistol).rows.Count,
            "The spare pistol isn't on the sold pistol's row"
        );

        var (silverOwed, currentUnitPrice) = scene.PreviewRenegotiatedRowOf(sold, 2);

        Expect.LessThan(currentUnitPrice, unitPrice, "The damage didn't lower the pistol's price");
        Expect.AreEqual(
            Mathf.RoundToInt(unitPrice + currentUnitPrice),
            silverOwed,
            "The spare pistol isn't paid its own price"
        );
    }
}
