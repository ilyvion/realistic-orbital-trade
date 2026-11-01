namespace RealisticOrbitalTrade.Comps;

internal enum RequiredItemShortfallReason
{
    Forbidden,
    OutsideHome,
    ConditionChanged,
    NotFound,
}

/// <summary>
/// Part of a trade shuttle's required cargo that colonists can't currently haul, and why.
/// </summary>
internal sealed class RequiredItemShortfall(
    ThingDefCountWithRequirements item,
    RequiredItemShortfallReason reason,
    bool matchesByDefOnly
)
{
    internal ThingDefCountWithRequirements Item { get; } = item;
    internal RequiredItemShortfallReason Reason { get; } = reason;

    internal static string ReasonLabelKey(RequiredItemShortfallReason reason) =>
        $"RealisticOrbitalTrade.RequiredItemShortfall{reason}";

    internal static string ReasonTooltipKey(RequiredItemShortfallReason reason) =>
        $"RealisticOrbitalTrade.RequiredItemShortfall{reason}Tooltip";

    internal string Label => $"{Item.Label} ({ReasonLabelKey(Reason).Translate()})";

    internal string Tooltip => ReasonTooltipKey(Reason).Translate(Item.Label);

    /// <summary>
    /// Whether <paramref name="thing"/> is the kind of item this shortfall is about, whatever
    /// condition it's in.
    /// </summary>
    internal bool AppliesTo(Thing thing) =>
        matchesByDefOnly ? thing.def == Item.def : Item.MatchesIgnoringHitPoints(thing);
}
