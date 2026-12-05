namespace RealisticOrbitalTrade.Patch;

/// <summary>
/// Balances a renegotiation's silver with what's already sold valued at its sale price, see
/// <see cref="TradeAgreement.RenegotiatedSaleValue"/>.
/// </summary>
[HarmonyPatch(typeof(TradeDeal), nameof(TradeDeal.UpdateCurrencyCount))]
internal static class Rimworld_TradeDeal_UpdateCurrencyCount
{
    private static bool Prefix(TradeDeal __instance)
    {
        var currency = __instance.CurrencyTradeable;
        if (currency == null || TradeSession.giftMode || TradeAgreement.Renegotiating == null)
        {
            return true;
        }

        var cost = 0f;
        foreach (var tradeable in __instance.AllTradeables)
        {
            if (!tradeable.IsCurrency)
            {
                cost += TradeAgreement.CurrencyCostForSource(tradeable);
            }
        }
        currency.ForceToSource(-currency.CostToInt(cost));
        return false;
    }
}
