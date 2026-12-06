using RealisticOrbitalTrade.HaulHelpers;
using Verse.AI;

namespace RealisticOrbitalTrade.Patch;

/// <summary>Arresting a haul helper blacklists the colony; see <see cref="HaulHelperUtility.Notify_Offense"/>.</summary>
[HarmonyPatch(typeof(Pawn_GuestTracker), nameof(Pawn_GuestTracker.CapturedBy))]
internal static class Rimworld_Pawn_GuestTracker_CapturedBy
{
    private static void Postfix(Pawn ___pawn, Faction by)
    {
        if (by == Faction.OfPlayer && HaulHelperUtility.IsHaulHelper(___pawn))
        {
            HaulHelperUtility.Notify_Offense(___pawn, true);
        }
    }
}

/// <summary>
/// Killing a haul helper blacklists the colony. A helper dying as the colony's prisoner, of any
/// cause, already got it blacklisted when arrested, and is charged for when making amends.
/// </summary>
[HarmonyPatch(typeof(Pawn), nameof(Pawn.Kill))]
internal static class Rimworld_Pawn_Kill
{
    private static void Prefix(Pawn __instance, DamageInfo? dinfo)
    {
        if (__instance.Dead || !HaulHelperUtility.IsHaulHelper(__instance))
        {
            return;
        }
        if (__instance.IsPrisonerOfColony)
        {
            HaulHelperUtility.Notify_PrisonerLost(__instance, true);
        }
        else if (IsKilledByColony(dinfo))
        {
            HaulHelperUtility.Notify_Offense(__instance, false);
        }
    }

    internal static bool IsKilledByColony(DamageInfo? dinfo) =>
        dinfo?.Instigator?.Faction is { IsPlayer: true };
}

/// <summary>
/// Recruiting or selling an arrested haul helper keeps it from the guild, which making amends
/// charges for.
/// </summary>
[HarmonyPatch(typeof(Pawn), nameof(Pawn.SetFaction))]
internal static class Rimworld_Pawn_SetFaction
{
    private static void Prefix(Pawn __instance, Faction? newFaction)
    {
        if (HaulHelperUtility.IsKeptFromGuild(__instance, newFaction))
        {
            HaulHelperUtility.Notify_PrisonerLost(__instance, false);
        }
    }
}

/// <summary>
/// Enslaving an arrested haul helper, which clears its hidden faction directly, keeps it from the
/// guild, which making amends charges for.
/// </summary>
[HarmonyPatch(typeof(Thing), nameof(Thing.SetFactionDirect))]
internal static class Rimworld_Thing_SetFactionDirect
{
    private static void Prefix(Thing __instance, Faction? newFaction)
    {
        if (__instance is Pawn pawn && HaulHelperUtility.IsKeptFromGuild(pawn, newFaction))
        {
            HaulHelperUtility.Notify_PrisonerLost(pawn, false);
        }
    }
}

/// <summary>An arrested haul helper who escapes counts as returned to the guild.</summary>
[HarmonyPatch(typeof(GuestUtility), nameof(GuestUtility.Notify_PrisonerEscaped))]
internal static class Rimworld_GuestUtility_Notify_PrisonerEscaped
{
    private static void Postfix(Pawn prisoner) =>
        HaulHelperUtility.Notify_PrisonerEscaped(prisoner);
}

/// <summary>
/// Asks the player to confirm the first order to arrest or capture a haul helper, since doing so
/// blacklists the colony.
/// </summary>
[HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob))]
internal static class Rimworld_Pawn_JobTracker_TryTakeOrderedJob_ConfirmHaulHelperArrest
{
    private static bool Prefix(
        Pawn ___pawn,
        Job job,
        JobTag? tag,
        bool requestQueueing,
        ref bool __result
    )
    {
        if (!NeedsArrestConfirmation(job))
        {
            return true;
        }

        var target = (Pawn)job.targetA.Thing;
        Find.WindowStack.Add(
            Dialog_MessageBox.CreateConfirmation(
                "RealisticOrbitalTrade.ConfirmArrestHaulHelper".Translate(target.Named("PAWN")),
                () =>
                {
                    RealisticOrbitalTradeGameComponent.Current.HaulHelperArrestWarningConfirmed =
                        true;
                    _ = ___pawn.jobs.TryTakeOrderedJob(job, tag, requestQueueing);
                },
                destructive: true
            )
        );
        __result = false;
        return false;
    }

    internal static bool NeedsArrestConfirmation(Job job) =>
        (job.def == RimWorld.JobDefOf.Arrest || job.def == RimWorld.JobDefOf.Capture)
        && job.targetA.Thing is Pawn target
        && HaulHelperUtility.IsHaulHelper(target)
        && !target.IsPrisonerOfColony
        && !RealisticOrbitalTradeGameComponent.Current.HaulHelperArrestWarningConfirmed;
}

/// <summary>
/// Haul helpers leave alone what the colony has forbidden, like colonists do; pawns of other
/// factions otherwise ignore forbidding.
/// </summary>
[HarmonyPatch(
    typeof(ForbidUtility),
    nameof(ForbidUtility.IsForbidden),
    [typeof(Thing), typeof(Pawn)]
)]
internal static class Rimworld_ForbidUtility_IsForbidden
{
    private static void Postfix(Thing t, Pawn pawn, ref bool __result)
    {
        if (!__result && HaulHelperUtility.IsHaulHelper(pawn) && t.IsForbidden(Faction.OfPlayer))
        {
            __result = true;
        }
    }
}
