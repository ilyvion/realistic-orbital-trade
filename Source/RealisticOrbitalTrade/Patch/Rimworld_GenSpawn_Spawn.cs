using RealisticOrbitalTrade.Comps;

namespace RealisticOrbitalTrade.Patch;

/// <summary>
/// Moves items under a landing trade shuttle aside. Vanilla destroys them, and goods can end up on
/// the landing spot after it was picked, such as when a hauler crossing it drops its load.
/// </summary>
[HarmonyPatch(
    typeof(GenSpawn),
    nameof(GenSpawn.Spawn),
    [
        typeof(Thing),
        typeof(IntVec3),
        typeof(Map),
        typeof(Rot4),
        typeof(WipeMode),
        typeof(bool),
#if v1_5_OR_GREATER
        typeof(bool),
#endif
    ]
)]
internal static class Rimworld_GenSpawn_Spawn
{
    private static void Prefix(Thing newThing, ref WipeMode wipeMode, bool respawningAfterLoad)
    {
        if (
            newThing is Building building
            && wipeMode == WipeMode.Vanish
            && !respawningAfterLoad
            && building.GetComp<CompTradeShuttle>() != null
        )
        {
            wipeMode = WipeMode.VanishOrMoveAside;
        }
    }
}
