using RealisticOrbitalTrade.Comps;
using Verse.AI;

namespace RealisticOrbitalTrade.Patch;

/// <summary>
/// Makes <see cref="WorkGiver_HaulMultipleToTransporter"/> the only source of loading jobs for
/// trade shuttles: vanilla's <see cref="WorkGiver_LoadTransporters"/> and
/// <see cref="JobGiver_LoadTransporters"/>, and other mods' loading systems that patch these
/// methods, find no work on one. The prefixes run first, so returning <see langword="false"/>
/// also skips other mods' prefixes.
/// </summary>
[HarmonyPatch(
    typeof(LoadTransportersJobUtility),
    nameof(LoadTransportersJobUtility.HasJobOnTransporter)
)]
internal static class Rimworld_LoadTransportersJobUtility_HasJobOnTransporter
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(CompTransporter transporter, ref bool __result)
    {
        if (!Rimworld_LoadTransportersJobUtility_Shared.IsTradeShuttle(transporter))
        {
            return true;
        }
        __result = false;
        return false;
    }
}

[HarmonyPatch(
    typeof(LoadTransportersJobUtility),
    nameof(LoadTransportersJobUtility.JobOnTransporter)
)]
internal static class Rimworld_LoadTransportersJobUtility_JobOnTransporter
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(CompTransporter transporter, ref Job? __result)
    {
        if (!Rimworld_LoadTransportersJobUtility_Shared.IsTradeShuttle(transporter))
        {
            return true;
        }
        __result = null;
        return false;
    }
}

/// <summary>
/// Counts <see cref="WorkGiver_HaulMultipleToTransporter"/>'s loading work on a trade shuttle, so
/// vanilla doesn't report the shuttle's remaining cargo or passengers as unavailable while
/// colonists can still load them.
/// </summary>
[HarmonyPatch(
    typeof(CompTransporter),
    nameof(CompTransporter.AnyPawnCanLoadAnythingNow),
    MethodType.Getter
)]
internal static class Rimworld_CompTransporter_AnyPawnCanLoadAnythingNow
{
    private static void Postfix(CompTransporter __instance, ref bool __result)
    {
        if (
            __result
            || !__instance.parent.Spawned
            || !__instance.AnythingLeftToLoad
            || !Rimworld_LoadTransportersJobUtility_Shared.IsTradeShuttle(__instance)
        )
        {
            return;
        }
        __result = AnyPawnCanLoadTradeShuttle(__instance);
    }

    internal static bool AnyPawnCanLoadTradeShuttle(CompTransporter transporter)
    {
        var map = transporter.parent.Map;
        var group = transporter.TransportersInGroup(map);
        if (group == null)
        {
            return false;
        }

        var pawns = map.mapPawns.AllPawnsSpawned;
        foreach (var pawn in pawns)
        {
            var hauling = JobDriver_HaulMultipleToTransporter.HaulingTransporter(pawn);
            if (hauling != null && group.Any(member => member.parent == hauling))
            {
                return true;
            }
        }

        var workGiver = (WorkGiver_HaulMultipleToTransporter)
            HaulHelperDefOf.ROT_HaulMultipleToTransporter.Worker;
        foreach (var pawn in pawns)
        {
            if (
                pawn.IsColonist && group.Any(member => workGiver.HasJobOnThing(pawn, member.parent))
            )
            {
                return true;
            }
        }
        return false;
    }
}

internal static class Rimworld_LoadTransportersJobUtility_Shared
{
    internal static bool IsTradeShuttle(CompTransporter? transporter) =>
        transporter?.parent?.TryGetComp<CompTradeShuttle>() != null;
}
