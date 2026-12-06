namespace RealisticOrbitalTrade.Comps;

internal enum RequiredItemShortfallReason
{
    Forbidden,
    OutsideHome,
    OutOfReach,
    ShuttleOutOfReach,
    ConditionChanged,
    NotFound,
}

/// <summary>
/// Part of a trade shuttle's required cargo that its loaders can't currently haul, and why.
/// </summary>
internal sealed class RequiredItemShortfall(
    ThingDefCountWithRequirements item,
    RequiredItemShortfallReason reason,
    bool matchesByDefOnly,
    IReadOnlyCollection<Thing>? itemsInOtherCondition = null
)
{
    internal ThingDefCountWithRequirements Item { get; } = item;
    internal RequiredItemShortfallReason Reason { get; } = reason;

    internal static string ReasonLabelKey(RequiredItemShortfallReason reason) =>
        $"RealisticOrbitalTrade.RequiredItemShortfall{reason}";

    internal static string ReasonTooltipKey(
        RequiredItemShortfallReason reason,
        bool forAmends = false
    ) =>
        forAmends
            ? $"RealisticOrbitalTrade.AmendsRequiredItemShortfall{reason}Tooltip"
            : $"RealisticOrbitalTrade.RequiredItemShortfall{reason}Tooltip";

    internal string Label => $"{Item.Label} ({ReasonLabelKey(Reason).Translate()})";

    internal string Tooltip => ReasonTooltipKey(Reason).Translate(Item.Label);

    /// <summary>The tooltip for this shortfall on an amends shuttle.</summary>
    internal string AmendsTooltip =>
        ReasonTooltipKey(Reason, forAmends: true).Translate(Item.Label);

    /// <summary>
    /// Whether <paramref name="thing"/> is an item this shortfall is about: stock no other
    /// requirement accounts for, outside the required condition, if that's the reason for it,
    /// otherwise one within the condition.
    /// </summary>
    internal bool AppliesTo(Thing thing) =>
        matchesByDefOnly ? thing.def == Item.def
        : Reason == RequiredItemShortfallReason.ConditionChanged
            ? itemsInOtherCondition?.Contains(thing) == true
        : Item.Matches(thing);
}

/// <summary>What one to-trader shuttle still needs, and what's on its way to it.</summary>
internal sealed class ShuttleCargoNeed(
    IEnumerable<ThingDefCountWithRequirements> remainingSpecificItems,
    IEnumerable<ThingDefCount> remainingGenericItems,
    IEnumerable<Thing> inFlightItems,
    bool isCutOffFromLoaders = false,
    Func<Thing, bool>? isReachable = null,
    bool hasLanded = true
)
{
    private readonly Dictionary<Thing, bool> reachable = [];

    internal IEnumerable<ThingDefCountWithRequirements> RemainingSpecificItems { get; } =
        remainingSpecificItems;
    internal IEnumerable<ThingDefCount> RemainingGenericItems { get; } = remainingGenericItems;
    internal IEnumerable<Thing> InFlightItems { get; } = inFlightItems;
    internal bool IsCutOffFromLoaders { get; } = isCutOffFromLoaders;

    /// <summary>
    /// Whether any loader's reach counts for this shuttle, because none has a path to it yet.
    /// </summary>
    internal bool HasNoLoadersOfItsOwn { get; } = isCutOffFromLoaders || !hasLanded;

    /// <summary>Whether this shuttle's loaders can get to <paramref name="thing"/>.</summary>
    internal bool IsReachable(Thing thing)
    {
        if (isReachable == null)
        {
            return true;
        }

        if (!reachable.TryGetValue(thing, out var result))
        {
            result = isReachable(thing);
            reachable[thing] = result;
        }
        return result;
    }
}

/// <summary>
/// Works out what a trade's shuttles are owed that their loaders can't haul, counting each unit of
/// colony stock towards one requirement only.
/// </summary>
internal sealed class RequiredItemShortfallCalculator(
    IEnumerable<Thing> colonyItems,
    Func<Thing, bool> isForbidden,
    Func<IReadOnlyList<Thing>> itemsOutsideHome
)
{
    private sealed class Requirement(
        int shuttle,
        int needed,
        Func<Thing, bool> matches,
        Func<Thing, bool> matchesOtherCondition,
        Func<int, ThingDefCountWithRequirements> itemWithCount,
        bool matchesByDefOnly
    )
    {
        internal int Shuttle { get; } = shuttle;
        internal int Needed { get; set; } = needed;
        internal Func<Thing, bool> Matches { get; } = matches;
        internal Func<Thing, bool> MatchesOtherCondition { get; } = matchesOtherCondition;
        internal Func<int, ThingDefCountWithRequirements> ItemWithCount { get; } = itemWithCount;
        internal bool MatchesByDefOnly { get; } = matchesByDefOnly;
    }

    private readonly List<Thing> colony = [.. colonyItems];
    private readonly Dictionary<Thing, int> unclaimed = [];

    /// <summary>
    /// Each of <paramref name="shuttles"/>' shortfalls, in the same order. A requirement can
    /// produce an entry for each reason part of it can't be hauled.
    /// </summary>
    internal List<List<RequiredItemShortfall>> Compute(IReadOnlyList<ShuttleCargoNeed> shuttles)
    {
        unclaimed.Clear();
        foreach (var thing in colony)
        {
            unclaimed[thing] = thing.stackCount;
        }

        var requirements = BuildRequirements(shuttles);
        var shortfalls = shuttles.Select(_ => new List<RequiredItemShortfall>()).ToList();

        // Everything loaders can haul is handed out first, so stock they can't haul only ever
        // explains what's left over. Shuttles without loaders of their own claim last, since any
        // loader's reach counts for them, which can include all another shuttle's loaders can get.
        foreach (
            var requirement in requirements.OrderBy(r => shuttles[r.Shuttle].HasNoLoadersOfItsOwn)
        )
        {
            var need = shuttles[requirement.Shuttle];
            var haulable = Claim(
                requirement.Matches,
                requirement.Needed,
                thing => !isForbidden(thing) && need.IsReachable(thing)
            );
            requirement.Needed -= haulable;
            if (haulable > 0 && need.IsCutOffFromLoaders)
            {
                shortfalls[requirement.Shuttle]
                    .Add(
                        new(
                            requirement.ItemWithCount(haulable),
                            RequiredItemShortfallReason.ShuttleOutOfReach,
                            requirement.MatchesByDefOnly
                        )
                    );
            }
        }

        foreach (var requirement in requirements.Where(r => r.Needed > 0))
        {
            var into = shortfalls[requirement.Shuttle];
            AddClaimed(into, requirement, RequiredItemShortfallReason.Forbidden, isForbidden);
            AddClaimed(into, requirement, RequiredItemShortfallReason.OutOfReach, _ => true);
            if (requirement.Needed > 0)
            {
                AddClaimed(
                    into,
                    requirement,
                    RequiredItemShortfallReason.OutsideHome,
                    _ => true,
                    UnclaimedOutsideHome()
                );
            }
        }

        // Only stock no requirement has claimed can explain what's still missing, so this waits
        // until every requirement has claimed its share.
        List<Thing> stockLeft = [.. unclaimed.Keys];
        foreach (var requirement in requirements.Where(r => r.Needed > 0))
        {
            var into = shortfalls[requirement.Shuttle];
            // All of this stock counts as affected, not just the units claimed, since the sold
            // item can be among it while an unsold one is claimed first.
            List<Thing> itemsInOtherCondition =
            [
                .. stockLeft.Where(thing =>
                    unclaimed[thing] > 0 && requirement.MatchesOtherCondition(thing)
                ),
            ];
            AddShortfall(
                into,
                requirement,
                RequiredItemShortfallReason.ConditionChanged,
                Claim(_ => true, requirement.Needed, _ => true, itemsInOtherCondition),
                itemsInOtherCondition
            );
            AddShortfall(
                into,
                requirement,
                RequiredItemShortfallReason.NotFound,
                requirement.Needed
            );
        }
        return shortfalls;
    }

    private IReadOnlyList<Thing> UnclaimedOutsideHome()
    {
        var items = itemsOutsideHome();
        foreach (var thing in items)
        {
            if (!unclaimed.ContainsKey(thing))
            {
                unclaimed[thing] = thing.stackCount;
            }
        }
        return items;
    }

    private static List<Requirement> BuildRequirements(IReadOnlyList<ShuttleCargoNeed> shuttles)
    {
        List<Requirement> requirements = [];
        for (var shuttle = 0; shuttle < shuttles.Count; shuttle++)
        {
            var need = shuttles[shuttle];
            Dictionary<Thing, int> inFlight = [];
            foreach (var thing in need.InFlightItems)
            {
                inFlight[thing] = thing.stackCount;
            }

            int notYetInFlight(int needed, Func<Thing, bool> matches)
            {
                foreach (var thing in inFlight.Keys.Where(matches).ToList())
                {
                    var taken = Math.Min(needed, inFlight[thing]);
                    inFlight[thing] -= taken;
                    needed -= taken;
                }
                return needed;
            }

            foreach (var item in need.RemainingSpecificItems.Where(i => i.count > 0))
            {
                requirements.Add(
                    new(
                        shuttle,
                        notYetInFlight(item.count, item.Matches),
                        item.Matches,
                        thing =>
                            item.healthAffectsPrice
                            && item.MatchesIgnoringHitPoints(thing)
                            && !item.Matches(thing),
                        item.WithCount,
                        matchesByDefOnly: false
                    )
                );
            }

            foreach (var item in need.RemainingGenericItems.Where(i => i.Count > 0))
            {
                bool matches(Thing thing)
                {
                    return thing.def == item.ThingDef;
                }

                requirements.Add(
                    new(
                        shuttle,
                        notYetInFlight(item.Count, matches),
                        matches,
                        _ => false,
                        count => new() { def = item.ThingDef, count = count },
                        matchesByDefOnly: true
                    )
                );
            }
        }
        return requirements;
    }

    private int Claim(
        Func<Thing, bool> matches,
        int count,
        Func<Thing, bool> isEligible,
        IReadOnlyList<Thing>? stock = null
    )
    {
        var claimed = 0;
        foreach (var thing in stock ?? colony)
        {
            if (claimed >= count)
            {
                break;
            }
            if (unclaimed[thing] <= 0 || !matches(thing) || !isEligible(thing))
            {
                continue;
            }
            var taken = Math.Min(count - claimed, unclaimed[thing]);
            unclaimed[thing] -= taken;
            claimed += taken;
        }
        return claimed;
    }

    private void AddClaimed(
        List<RequiredItemShortfall> into,
        Requirement requirement,
        RequiredItemShortfallReason reason,
        Func<Thing, bool> isEligible,
        IReadOnlyList<Thing>? stock = null
    ) =>
        AddShortfall(
            into,
            requirement,
            reason,
            Claim(requirement.Matches, requirement.Needed, isEligible, stock)
        );

    private static void AddShortfall(
        List<RequiredItemShortfall> into,
        Requirement requirement,
        RequiredItemShortfallReason reason,
        int count,
        IReadOnlyCollection<Thing>? itemsInOtherCondition = null
    )
    {
        if (count > 0)
        {
            requirement.Needed -= count;
            into.Add(
                new(
                    requirement.ItemWithCount(count),
                    reason,
                    requirement.MatchesByDefOnly,
                    itemsInOtherCondition
                )
            );
        }
    }
}
