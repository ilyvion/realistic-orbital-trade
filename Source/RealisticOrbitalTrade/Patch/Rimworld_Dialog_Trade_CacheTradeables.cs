namespace RealisticOrbitalTrade.Patch;

/// <summary>
/// Keeps the haul helper row at the top of the trade window, whichever order the goods are sorted
/// in.
/// </summary>
[HarmonyPatch(typeof(Dialog_Trade), nameof(Dialog_Trade.CacheTradeables))]
internal static class Rimworld_Dialog_Trade_CacheTradeables
{
    internal static void Postfix(Dialog_Trade __instance) =>
        Tradeable_HaulHelpers.MoveToTop(__instance.cachedTradeables, t => t);
}
