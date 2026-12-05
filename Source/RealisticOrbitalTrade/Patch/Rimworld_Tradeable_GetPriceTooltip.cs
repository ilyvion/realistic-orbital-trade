namespace RealisticOrbitalTrade.Patch;

/// <summary>
/// Adds the price already agreed for the sold units of a row to its sell price tooltip in a
/// renegotiation, see <see cref="TradeAgreement.AgreedPriceTooltip"/>.
/// </summary>
[HarmonyPatch(typeof(Tradeable), nameof(Tradeable.GetPriceTooltip))]
internal static class Rimworld_Tradeable_GetPriceTooltip
{
    internal static void Postfix(Tradeable __instance, TradeAction action, ref string __result)
    {
        if (
            action != TradeAction.PlayerSells
            || __instance.IsCurrency
            || !__instance.HasAnyThing
            || TradeAgreement.Renegotiating?.AgreedPriceTooltip(__instance) is not { } agreed
        )
        {
            return;
        }

        __result += "\n\n" + agreed;
    }
}
