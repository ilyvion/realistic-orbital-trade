using RWAutoSell.AI;

namespace RealisticOrbitalTrade.AutoSeller.Patch;

[HarmonyPatch]
internal static class AutoSeller_JobDriver_AutoSell_FailToil
{
    internal static MethodInfo TargetMethod() =>
        AccessTools.Method(typeof(JobDriver_AutoSell), nameof(JobDriver_AutoSell.FailToil));

    internal static void Postfix(ref bool __result)
    {
        // Don't trade if we're blacklisted
        if (RealisticOrbitalTradeGameComponent.Current.Standing == Standing.Blacklisted)
        {
            RealisticOrbitalTradeMod.Instance.LogVerboseMessage(() =>
                "Failing auto-sell pawn job because player is blacklisted"
            );
            __result = true;
        }
    }
}
