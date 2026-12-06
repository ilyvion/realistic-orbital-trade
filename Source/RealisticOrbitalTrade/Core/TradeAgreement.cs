using RealisticOrbitalTrade.Comps;
using RealisticOrbitalTrade.Core;
using RealisticOrbitalTrade.Extensions;
using RimWorld.Planet;
using Verse.AI;

namespace RealisticOrbitalTrade;

[HotSwappable]
internal class TradeAgreement : IExposable, ILoadReferenceable, IThingHolder
{
    private class Tradeable_Capped(TradeAgreement owner, int cap) : Tradeable_Withheld
    {
        public int cap = cap;

        // Vanilla's own colony scan (TradeUtility.AllLaunchableThingsForTrade) only ever looks at
        // stock currently sitting within a trade beacon's range - it can't see the portion of an
        // already-sold stack that's since been split off and is now either loaded onto the
        // trader's shuttle or physically in a hauling pawn's hands/inventory en route to it, so
        // both are added back in here. cap (the cumulative amount actually agreed to be sold)
        // still floors the total on top of that, in case some of it is briefly invisible to all
        // three sources at once (e.g. mid-SplitOff).
        // Only the colony side is capped/floored here - thingsTrader (e.g. the trader's own
        // silver funds, for a currency tradeable) is reported normally, since TradeUI's row
        // (the "TraderCount" column) reads CountHeldBy(Trader) to show what the trader is
        // holding, unrelated to what this class exists to fix up on the colony side.
        public override int CountHeldBy(Transactor trans)
        {
            if (trans != Transactor.Colony)
            {
                return base.CountHeldBy(trans);
            }
            var total = base.CountHeldBy(trans) + owner.CountOfMatchingThingsInFlightToTrader(this);
            return Math.Max(total, cap);
        }
    }

    /// <summary>
    /// Sums the stack counts of everything matching <paramref name="tradeable"/> that's already
    /// loaded onto <see cref="toTraderTransportShip"/>'s cargo, or currently being carried toward
    /// it by a hauling pawn - the two places an already-sold item can be that vanilla's own colony
    /// scan won't find (see <see cref="Tradeable_Capped.CountHeldBy"/>).
    /// </summary>
    /// <remarks>
    /// A full-stack haul moves <c>item.thing</c>'s own reference into the pawn's hand/inventory or
    /// the shuttle's container rather than splitting a copy off it, so that same reference can
    /// already be sitting in <paramref name="tradeable"/>'s <c>thingsColony</c> (and so already
    /// counted by <c>base.CountHeldBy</c>) by the time it's also found here - anything already
    /// there is skipped to avoid counting it twice.
    /// </remarks>
    private int CountOfMatchingThingsInFlightToTrader(Tradeable tradeable)
    {
        if (toTraderTransportShip == null)
        {
            return 0;
        }

        var map = tradeShip.Map;

        var notAlreadyCounted = ToTraderTransportShips
            .SelectMany(ship =>
                ship.TransporterComp.innerContainer.Concat(
                    Utils.ThingsCarriedTowardTransporter(ship.TransporterComp, map)
                )
            )
            .Where(thing => !tradeable.thingsColony.Contains(thing));

        return SumMatchingStackCounts(tradeable, notAlreadyCounted);
    }

    /// <summary>
    /// How much of <paramref name="tradeable"/>'s colony stock this trade still has to take from
    /// the colony: what is reserved for it until its shuttles land, then what the landed shuttles
    /// still need loaded beyond what haulers are already carrying to them. Stock away from the
    /// shuttles' map, such as a caravan's, is never needed.
    /// </summary>
    internal int StillNeededFromColony(Tradeable tradeable)
    {
        if (FirstSpawnedToTraderShuttle is not { } landedShuttle)
        {
            return tradeable.thingsColony.Sum(thing =>
                Math.Min(ReservedCountFor(thing), thing.stackCount)
            );
        }

        if (!tradeable.thingsColony.Any(thing => thing.MapHeld == landedShuttle.Map))
        {
            return 0;
        }

        var rowThing = MinifiedFormOf(tradeable.AnyThing);
        // A row groups items further apart in condition than one requirement allows.
        List<ThingDefCountWithRequirements> entries =
        [
            .. ToTraderTradeShuttleComps.SelectMany(comp => comp.requiredSpecificItems),
        ];
        List<Func<ThingDefCountWithRequirements, bool>> rowRequirements =
        [
            .. tradeable
                .thingsColony.Select(MinifiedFormOf)
                .Select(thing => IsRequirementInItsConditionFor(thing, entries)),
        ];
        var needed = 0;
        foreach (
            var ship in ToTraderTransportShips.Where(ship => ship.shipThing is { Destroyed: false })
        )
        {
            var loaded = ship.TransporterComp.innerContainer;
            var remaining = CompTradeShuttle
                .CalculateRemainingGenericItems(ship.ShuttleComp.requiredItems, loaded)
                .Where(item => item.ThingDef == tradeable.ThingDef)
                .Sum(item => item.Count);
            if (ship.shipThing.TryGetComp<CompTradeShuttle>() is { } tradeShuttle)
            {
                remaining += CompTradeShuttle
                    .ComputeRemaining(tradeShuttle.requiredSpecificItems, loaded)
                    .Where(item => rowRequirements.Any(isRequirement => isRequirement(item)))
                    .Sum(item => item.count);
            }
            if (ship.shipThing.Map is { } map)
            {
                remaining -= SumMatchingStackCounts(
                    tradeable,
                    Utils.ThingsCarriedTowardTransporter(ship.TransporterComp, map)
                );
            }
            needed += Math.Max(0, remaining);
        }
        // Identical minified things share one requirement but have a row each, so a row only owes
        // what's sold from its own thing.
        return rowThing is MinifiedThing
            ? Math.Min(needed, thingsSoldToTrader.Where(t => t.thing == rowThing).Sum(t => t.Count))
            : needed;
    }

    /// <summary>
    /// Sums the stack counts of every entry in <paramref name="things"/> that belongs to
    /// <paramref name="tradeable"/> under the same matching rules <see cref="MatchingTradeable"/>
    /// already uses everywhere else in this merge (same def/stuff/quality bucket).
    /// </summary>
    internal static int SumMatchingStackCounts(Tradeable tradeable, IEnumerable<Thing> things)
    {
        var count = 0;
        foreach (var thing in things)
        {
            if (MatchingTradeable(thing, [tradeable]) == tradeable)
            {
                count += thing.stackCount;
            }
        }
        return count;
    }

    /// <summary>
    /// The first of <paramref name="tradeables"/> that <paramref name="thing"/> would be traded as
    /// one with, by the same rules as <see cref="TransferableUtility.TradeableMatching"/>. Unlike
    /// that method, which other mods patch to return cached tradeables from earlier calls, this
    /// only ever returns an entry of <paramref name="tradeables"/>, and also works without a trader
    /// in <see cref="TradeSession"/> (as once another mod closes it), matching as if the trader
    /// will trade everything. A minified thing, given as itself or as its inner thing, only matches
    /// its own row.
    /// </summary>
    internal static Tradeable? MatchingTradeable(Thing? thing, IReadOnlyList<Tradeable> tradeables)
    {
        if (thing == null)
        {
            return null;
        }
        foreach (var tradeable in tradeables)
        {
            if (tradeable is not { HasAnyThing: true } || tradeable.AnyThing is not { } rowThing)
            {
                continue;
            }
            bool matches;
            if (MinifiedFormOf(thing) is MinifiedThing || MinifiedFormOf(rowThing) is MinifiedThing)
            {
                matches = thing.GetInnerIfMinified() == rowThing;
            }
            else
            {
                var mode =
                    TradeSession.trader == null || tradeable.TraderWillTrade
                        ? TransferAsOneMode.Normal
                        : TransferAsOneMode.InactiveTradeable;
                matches = TransferableUtility.TransferAsOne(thing, rowThing, mode);
            }
            if (matches)
            {
                return tradeable;
            }
        }
        return null;
    }

    /// <summary>
    /// The minified thing holding <paramref name="thing"/>, or else <paramref name="thing"/>
    /// itself. <see cref="Tradeable.AnyThing"/> gives a minified thing's inner thing, but a
    /// requirement only matches the minified thing.
    /// </summary>
    private static Thing MinifiedFormOf(Thing thing) =>
        thing.ParentHolder as MinifiedThing ?? thing;

    protected int loadID = -1;

    public TradeShip tradeShip;
    public Pawn negotiator;

    public ThingOwner<Thing> thingsSoldToPlayer;
    public List<ThingCountClass> thingsSoldToTrader = [];
    public List<Pawn> pawnsSoldToTrader = [];

    // The condition each sold item whose condition affects its price was sold in. Missing for
    // items sold on saves without it, which are then judged by their current condition.
    internal List<SoldCondition> soldConditions = [];

    // What each sold item and pawn was sold for per unit, which a renegotiation keeps paying for
    // the amount already agreed. Missing for sales on saves without it, which are then priced as
    // they are now.
    internal List<SoldPrice> soldPrices = [];

    // The price each colony thing in the deal being executed is sold at, set while vanilla's
    // TradeDeal.TryExecute hands the sold things over.
    private Dictionary<Thing, float>? stagedSalePrices;

    // Things sold to the trader but not yet claimed by a hauling job, kept protected from other
    // colony jobs (eating, crafting, wearing, etc.) by Patch/Rimworld_ReservationManager.cs. An
    // entry's count shrinks (and is removed once it hits 0) the moment a hauling job actually
    // reserves that portion of the stack for real - see JobDriver_HaulMultipleToTransporter - so
    // it only ever covers the portion still sitting unclaimed in the colony. Missing on saves
    // from before this feature existed; PostExposeData defaults it to empty, so trades already in
    // progress simply get no protection for items sold before the update, same as if the feature
    // silently failed to find anything to protect.
    public List<ThingCountClass> reservedTraderThings = [];

    // Snapshots of sold-to-trader things/pawns lost before delivery (see
    // Notify_OwnThingDestroyed), kept purely for display - CompTradeShuttle's inspect string and
    // the shuttle's contents tab use this to tell the player what's actually missing instead of
    // just that "something" is. Cleared once a renegotiation rebalances the deal (see
    // ApplyRenegotiation). Left empty (rather than populated with a generic placeholder) when a
    // loss is only discovered on load, since PruneDestroyedSoldItems no longer has the destroyed
    // thing/pawn's reference to describe it from.
    public List<LostTradeItemRecord> lostSoldItems = [];

    /// <summary>
    /// The shuttle every sold pawn boards, and the one whose quest parts drive the trade's
    /// timer - the only to-trader shuttle in trades made before a sale could span several.
    /// </summary>
    public TransportShip? toTraderTransportShip;

    /// <summary>
    /// The shuttles beyond <see cref="toTraderTransportShip"/> a sale too heavy for one shuttle is
    /// divided across; empty for a single-shuttle trade (including every trade saved before
    /// multi-shuttle trades existed).
    /// </summary>
    public List<TransportShip> additionalToTraderTransportShips = [];

    /// <summary>
    /// Latched once every to-trader shuttle has been loaded to satisfaction - only then are they
    /// allowed to take off, all together. Unused for a single-shuttle trade.
    /// </summary>
    public bool toTraderDepartureCleared;

    /// <summary>
    /// Quest signal sent when <see cref="toTraderDepartureCleared"/> latches; null for a
    /// single-shuttle trade.
    /// </summary>
    public string? toTraderShuttlesLoadedSignal;

    /// <summary>
    /// Every to-trader shuttle, <see cref="toTraderTransportShip"/> first.
    /// </summary>
    internal IEnumerable<TransportShip> ToTraderTransportShips
    {
        get
        {
            if (toTraderTransportShip == null)
            {
                yield break;
            }
            yield return toTraderTransportShip;
            foreach (var ship in additionalToTraderTransportShips)
            {
                yield return ship;
            }
        }
    }

    /// <summary>
    /// Whether the to-trader shuttles have flown off with the sold goods. A departed shuttle's
    /// <see cref="TransportShip.shipThing"/> is destroyed, and saving sets it to null.
    /// </summary>
    internal bool ToTraderShuttlesDeparted =>
        ToTraderTransportShips.Any(ship => ship.shipThing is not { Destroyed: false });

    private IEnumerable<CompTradeShuttle> ToTraderTradeShuttleComps =>
        ToTraderTransportShips
            .Select(ship => ship.shipThing.TryGetComp<CompTradeShuttle>())
            .Where(comp => comp != null);

    [Obsolete]
    public TransportShip? toPlayerTransportShip;

    public TradeDeliveryMethod? tradeDeliveryMethod;

    public bool tradePausesDepartureTimer;
    public bool deliverItemsViaDropPod;

    /// <summary>How many haul helpers were bought, and what each cost.</summary>
    public int haulHelperCount;
    public float haulHelperUnitPrice;

    /// <summary>Set once the haul helpers have come down with the first to-trader shuttle.</summary>
    public bool haulHelpersDeployed;

    public List<Pawn> haulHelpers = [];

    public IThingHolder ParentHolder => tradeShip.Map;

    public List<Tradeable> AllTradeables
    {
        get
        {
            if (tradeDeliveryMethod == null)
            {
                RealisticOrbitalTradeMod.Instance.LogError(
                    "tradeDeliveryMethod is null in TradeAgreement. This is a bug, can't calculate AllTradeables."
                );
                return [];
            }
            if (toTraderTransportShip == null)
            {
                RealisticOrbitalTradeMod.Instance.LogError(
                    "toTraderTransportShip is null in TradeAgreement. This is a bug, can't calculate AllTradeables."
                );
                return [];
            }

            List<Tradeable> tradeables = [];
            MergeAgreedTradeablesInto(tradeables);
            return tradeables;
        }
    }

    /// <summary>
    /// Merges this agreement's already-committed state (bought-from-trader things, sold-to-trader
    /// things/pawns) into <paramref name="tradeables"/>, forcing each matched/injected
    /// <see cref="Tradeable.CountToTransfer"/> to the agreed amount. Used both to build
    /// <see cref="AllTradeables"/> from scratch and, during renegotiation, to seed a live
    /// <see cref="TradeDeal"/>'s own tradeables list (already populated by vanilla's own
    /// currently-sellable/buyable scan) with the current deal on top.
    /// </summary>
    /// <remarks>
    /// When merging into a list a vanilla scan already populated, the same physical
    /// <see cref="Thing"/> can already be present in a matched tradeable's <c>thingsColony</c>/
    /// <c>thingsTrader</c> (e.g. an already-sold item still sitting untouched in a stockpile is
    /// both "currently sellable stock" and "already agreed to be sold"). Adding it again would
    /// double-count its stack count in <see cref="Tradeable.CountHeldBy"/> and mass calculations,
    /// so each thing is only ever added once per tradeable regardless of how many times it's
    /// encountered here.
    /// </remarks>
    internal void MergeAgreedTradeablesInto(List<Tradeable> tradeables)
    {
        foreach (var item in tradeDeliveryMethod!.Things)
        {
            var tradeable = MatchingTradeable(item, tradeables);
            if (tradeable == null)
            {
                tradeable = (item is not Pawn) ? new Tradeable() : new Tradeable_Pawn();
                tradeables.Add(tradeable);
            }
            if (!tradeable.thingsTrader.Contains(item))
            {
                tradeable.AddThing(item, Transactor.Trader);
            }
            tradeable.ForceTo(tradeable.CountToTransfer + item.stackCount);
        }
        // A sold thing/pawn can be lost (thing/pawn reference null, a destroyed thing's
        // Scribe_References reference resolves to null on load) or destroyed in the same
        // session (reference still valid, Destroyed == true). Both mean it's gone and can't
        // be delivered, so it's excluded here.
        foreach (var item in thingsSoldToTrader)
        {
            if (IsSoldThingLost(item))
            {
                continue;
            }

            var tradeable = MatchingTradeable(item.thing, tradeables);
            if (tradeable == null)
            {
                tradeable = new Tradeable_Capped(this, item.Count);
                tradeables.Add(tradeable);
            }
            else if (tradeable is Tradeable_Capped capped)
            {
                capped.cap += item.Count;
            }
            else
            {
                // Vanilla's own scan already created a plain Tradeable for this def (e.g. other
                // loose stock of the same item elsewhere on the map, or - for silver - the single
                // currency tradeable TradeDeal always seeds) - upgrade it in place to a capped one
                // so the amount already committed here isn't lost to whatever vanilla happened to
                // find reachable. MatchingTradeable matches purely by AnyThing, not by Tradeable
                // subtype, so later items sharing this def still find this same upgraded entry
                // rather than creating a duplicate.
                var index = tradeables.IndexOf(tradeable);
                var upgraded = new Tradeable_Capped(this, item.Count)
                {
                    thingsColony = tradeable.thingsColony,
                    thingsTrader = tradeable.thingsTrader,
                };
                upgraded.ForceTo(tradeable.CountToTransfer);
                tradeables[index] = upgraded;
                tradeable = upgraded;
            }
            if (!tradeable.thingsColony.Contains(item.thing))
            {
                tradeable.AddThing(item.thing, Transactor.Colony);
            }
            tradeable.ForceTo(tradeable.CountToTransfer - item.Count);
        }
        foreach (var item in pawnsSoldToTrader)
        {
            if (IsSoldPawnLost(item))
            {
                continue;
            }

            var tradeable = MatchingTradeable(item, tradeables);
            if (tradeable == null)
            {
                tradeable = new Tradeable_Pawn();
                tradeables.Add(tradeable);
            }
            if (!tradeable.thingsColony.Contains(item))
            {
                tradeable.AddThing(item, Transactor.Colony);
            }
            tradeable.ForceTo(tradeable.CountToTransfer - 1);
        }
        if (haulHelperCount > 0 && !tradeables.Any(t => t is Tradeable_HaulHelpers))
        {
            tradeables.Add(Tradeable_HaulHelpers.Agreed(haulHelperCount, haulHelperUnitPrice));
        }
    }

    /// <summary>
    /// Whether a haul helper of this trade can still board <paramref name="shuttle"/>, which then
    /// waits for it.
    /// </summary>
    internal bool HaulHelpersStillAshore(Thing shuttle) =>
        haulHelpers.Any(pawn => HaulHelpers.HaulHelperUtility.CanBoard(pawn, this, shuttle));

    /// <summary>
    /// Force-reduces every sold-to-trader <paramref name="tradeables"/> entry (negative
    /// <see cref="Tradeable.CountToTransfer"/>) to, at most, however much of it is present in
    /// <paramref name="loadedThings"/> - anything sold but not actually loaded yet is dropped from
    /// the deal entirely, as if it had never been sold. Bought-from-trader entries are left
    /// untouched. Used to lock in only the already-loaded portion of a sale when the trader is
    /// leaving before loading finished - see <see cref="Utils.TryBeginDepartureRenegotiation"/>.
    /// </summary>
    internal static void ClampSoldTradeablesToLoaded(
        List<Tradeable> tradeables,
        IEnumerable<Thing> loadedThings
    )
    {
        var loaded = loadedThings as ICollection<Thing> ?? [.. loadedThings];
        foreach (var tradeable in tradeables)
        {
            if (tradeable.CountToTransfer >= 0)
            {
                continue;
            }

            var loadedCount =
                tradeable.AnyThing is Pawn
                    ? tradeable.thingsColony.Count(thing => loaded.Contains(thing))
                    : SumMatchingStackCounts(tradeable, loaded);
            tradeable.ForceTo(-Math.Min(loadedCount, -tradeable.CountToTransfer));
        }
    }

    /// <summary>
    /// Same as <see cref="AllTradeables"/>, except every sold-to-trader tradeable is clamped to
    /// what's physically loaded onto <see cref="toTraderTransportShip"/> right now - see
    /// <see cref="ClampSoldTradeablesToLoaded"/>.
    /// </summary>
    internal List<Tradeable> LoadedOnlyTradeables()
    {
        var tradeables = AllTradeables;
        ClampSoldTradeablesToLoaded(
            tradeables,
            ToTraderTransportShips.SelectMany(ship => ship.TransporterComp.innerContainer)
        );
        return tradeables;
    }

    internal static bool IsSoldThingLost(ThingCountClass thingCount) =>
        thingCount.thing == null || thingCount.thing.Destroyed;

    internal static bool IsSoldPawnLost(Pawn? pawn) => pawn == null || pawn.Destroyed;

    private Thing? FirstSpawnedToTraderShuttle =>
        ToTraderTransportShips
            .Select(ship => ship.shipThing)
            .FirstOrDefault(shipThing => shipThing is { Spawned: true });

    // Renegotiating needs a negotiator on the trade's map, since the trade dialog offers the goods
    // on the negotiator's map. The player registers a replacement with the shuttle (see
    // JobDriver_RegisterAsNegotiator) rather than one being picked automatically, since who
    // negotiates affects trade prices.
    public bool NegotiatorAvailable =>
        negotiator.Spawned && negotiator.Map == (FirstSpawnedToTraderShuttle?.Map ?? tradeShip.Map);

    // Set once the player has been notified their negotiator is unavailable, so the letter is
    // only sent once per absence even though availability is checked repeatedly. Cleared while the
    // negotiator is available and when a new one registers, so the next loss sends a fresh letter.
    public bool NegotiatorUnavailableLetterSent;

    public bool ShouldSendNegotiatorUnavailableLetter =>
        !NegotiatorAvailable && !NegotiatorUnavailableLetterSent;

    // Set when a thing/pawn already sold to the trader is lost before delivery, which leaves the
    // trade out of balance (the trader would be shortchanged). Blocks shuttle departure (see
    // CompTradeShuttle.AllRequiredThingsLoaded) until a renegotiation re-balances the deal.
    public bool RenegotiationRequired;

    /// <summary>
    /// The items on <paramref name="map"/> that can be sold to <paramref name="trader"/>, whether
    /// or not anyone can currently reach them.
    /// </summary>
    /// <remarks>
    /// Mirrors <c>Pawn_TraderTracker.ColonyThingsWillingToBuy</c> without its reachability checks
    /// and colony pawns. Check it against that method on every game version upgrade and bring over
    /// any new item sources or filters.
    /// </remarks>
    internal static IEnumerable<Thing> SellableColonyItems(Map map, ITrader trader)
    {
        foreach (var thing in map.listerThings.AllThings)
        {
            if (
                thing.def.category == ThingCategory.Item
                && TradeUtility.PlayerSellableNow(thing, trader)
                && !thing.Position.Fogged(map)
                && (map.areaManager.Home[thing.Position] || thing.IsInAnyStorage())
            )
            {
                yield return thing;
            }
        }

        if (ModsConfig.BiotechActive)
        {
            foreach (
                var geneBank in map.listerBuildings.AllBuildingsColonistOfDef(
                    RimWorld.ThingDefOf.GeneBank
                )
            )
            {
                if (geneBank.TryGetComp<CompGenepackContainer>() is { } container)
                {
                    foreach (var genepack in container.ContainedGenepacks)
                    {
                        yield return genepack;
                    }
                }
            }
        }

#if v1_5_OR_GREATER
        foreach (var haulSource in map.listerBuildings.AllColonistBuildingsOfType<IHaulSource>())
        {
            foreach (var held in (IEnumerable<Thing>)haulSource.GetDirectlyHeldThings())
            {
                yield return held;
            }
        }
#endif
    }

#pragma warning disable CS8618 // Required by savegame logic
    public TradeAgreement()
#pragma warning restore CS8618
    { }

    public TradeAgreement(
        TradeShip tradeShip,
        Pawn negotiator,
        bool tradePausesDepartureTimer,
        bool deliverItemsViaDropPod
    )
    {
        this.tradeShip = tradeShip;
        this.negotiator = negotiator;
        this.tradePausesDepartureTimer = tradePausesDepartureTimer;
        this.deliverItemsViaDropPod = deliverItemsViaDropPod;

        thingsSoldToPlayer = new(this);

        loadID = RealisticOrbitalTradeGameComponent.Current.GetNextTradeId();
    }

    public void ExposeData()
    {
        PreExposeData();

        Scribe_Values.Look(ref loadID, "loadID", 0);
        Scribe_References.Look(ref tradeShip, "tradeShip");
        Scribe_References.Look(ref negotiator, "negotiator");
        Scribe_Values.Look(
            ref NegotiatorUnavailableLetterSent,
            "negotiatorUnavailableLetterSent",
            false
        );
        Scribe_Values.Look(ref tradePausesDepartureTimer, "tradePausesDepartureTimer", false);
        Scribe_Values.Look(ref RenegotiationRequired, "renegotiationRequired", false);
        Scribe_Deep.Look(ref thingsSoldToPlayer, "thingsSoldToPlayer", this);
        Scribe_Collections.Look(ref tmpSavedPawns, "tmpSavedPawns", LookMode.Reference);
        Scribe_Values.Look(ref deliverItemsViaDropPod, "deliverItemsViaDropPod", false);
        Scribe_Collections.Look(ref thingsSoldToTrader, "thingsSoldToTrader", LookMode.Deep);
        Scribe_Collections.Look(ref pawnsSoldToTrader, "pawnsSoldToTrader", LookMode.Reference);
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            _ = soldConditions.RemoveAll(condition =>
                !thingsSoldToTrader.Any(sold => sold.thing == condition.thing)
            );
        }
        Scribe_Collections.Look(ref soldConditions, "soldConditions", LookMode.Deep);
        soldConditions ??= [];
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            _ = soldPrices.RemoveAll(price => SoldCountOf(price.thing) == 0);
        }
        Scribe_Collections.Look(ref soldPrices, "soldPrices", LookMode.Deep);
        soldPrices ??= [];
        Scribe_Collections.Look(ref reservedTraderThings, "reservedTraderThings", LookMode.Deep);
        reservedTraderThings ??= [];
        Scribe_Collections.Look(ref lostSoldItems, "lostSoldItems", LookMode.Deep);
        lostSoldItems ??= [];
        Scribe_References.Look(ref toTraderTransportShip, "toTraderTransportShip");
        Scribe_Collections.Look(
            ref additionalToTraderTransportShips,
            "additionalToTraderTransportShips",
            LookMode.Reference
        );
        additionalToTraderTransportShips ??= [];
        Scribe_Values.Look(ref toTraderDepartureCleared, "toTraderDepartureCleared", false);
        Scribe_Values.Look(ref toTraderShuttlesLoadedSignal, "toTraderShuttlesLoadedSignal");

        Scribe_Deep.Look(ref tradeDeliveryMethod, "tradeDeliveryMethod");

        Scribe_Values.Look(ref haulHelperCount, "haulHelperCount", 0);
        Scribe_Values.Look(ref haulHelperUnitPrice, "haulHelperUnitPrice", 0f);
        Scribe_Values.Look(ref haulHelpersDeployed, "haulHelpersDeployed", false);
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            _ = haulHelpers.RemoveAll(pawn => pawn == null || pawn.Destroyed);
        }
        Scribe_Collections.Look(ref haulHelpers, "haulHelpers", LookMode.Reference);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            haulHelpers ??= [];
            _ = haulHelpers.RemoveAll(pawn => pawn == null);
        }

#pragma warning disable CS0612 // We still load it for backwards compatibility
        Scribe_References.Look(ref toPlayerTransportShip, "toPlayerTransportShip");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            _ = additionalToTraderTransportShips.RemoveAll(ship => ship == null);
            if (toPlayerTransportShip != null)
            {
                tradeDeliveryMethod = new TradeDeliveryMethod_TransportShip(toPlayerTransportShip);
            }
            if (toTraderTransportShip == null)
            {
                RealisticOrbitalTradeMod.Instance.LogError(
                    "A trade agreement was loaded with a null toTraderTransportShip. This is a bug, please report it with a full log."
                );
            }
        }
#pragma warning restore CS0612

        PostExposeData();
    }

    public string GetUniqueLoadID() => "TradeData_" + loadID;

    public void GetChildHolders(List<IThingHolder> outChildren) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());

    public ThingOwner GetDirectlyHeldThings() => thingsSoldToPlayer;

    // We need the below because you can't serialize world Pawns deeply

    private readonly List<Thing> tmpThings = [];
    private List<Pawn> tmpSavedPawns = [];

    private void PreExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            tmpThings.Clear();
            tmpThings.AddRange(thingsSoldToPlayer);
            tmpSavedPawns.Clear();
            for (var i = 0; i < tmpThings.Count; i++)
            {
                if (tmpThings[i] is Pawn pawn)
                {
                    _ = thingsSoldToPlayer.Remove(pawn);
                    tmpSavedPawns.Add(pawn);
                    if (!pawn.IsWorldPawn())
                    {
                        RealisticOrbitalTradeMod.Instance.LogError(
                            "Trying to save a non-world pawn ("
                                + pawn.ToString()
                                + ") as a reference in a trade agreement."
                        );
                    }
                }
            }
            tmpThings.Clear();
        }
    }

    private void PostExposeData()
    {
        if (Scribe.mode is LoadSaveMode.PostLoadInit or LoadSaveMode.Saving)
        {
            for (var j = 0; j < tmpSavedPawns.Count; j++)
            {
                _ = thingsSoldToPlayer.TryAdd(tmpSavedPawns[j]);
            }
            tmpSavedPawns.Clear();
        }

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            PruneDestroyedSoldItems();
        }
    }

    // Things destroyed while sold to the trader but not yet delivered resolve to a null
    // Scribe_References reference on load (they aren't reachable anywhere else in the save).
    // Unlike Notify_ThingDestroyed, we can no longer identify which specific required-cargo entry
    // corresponds to what was lost, so instead of a targeted reduction, the shuttle's required
    // cargo is fully rebuilt from what remains of thingsSoldToTrader. The player is told to
    // renegotiate, since the deal itself (e.g. silver owed) may still need rebalancing even though
    // the shuttle can now depart without the impossible-to-fulfill requirement.
    internal void PruneDestroyedSoldItems()
    {
        var lostAnything = RemoveUnresolvedSoldEntries();

        // The sold goods left with the shuttles, so nothing missing can affect the deal.
        if (ToTraderShuttlesDeparted)
        {
            return;
        }

        if (toTraderTransportShip is { } transportShip)
        {
            // A single shuttle has its requiredPawns aliased directly to pawnsSoldToTrader at deal
            // creation, so live pawn removals (Notify_OwnThingDestroyed) stay in sync
            // automatically. Scribe reconstructs each list independently on load, breaking that
            // aliasing - re-establish it. With several shuttles each keeps its own list of pawns.
            if (additionalToTraderTransportShips.Count == 0)
            {
                transportShip.ShuttleComp.requiredPawns = pawnsSoldToTrader;
            }

            if (lostAnything)
            {
                Utils.RebuildRequiredCargo(this);
            }
        }

        if (!lostAnything)
        {
            return;
        }

        RealisticOrbitalTradeMod.Instance.LogWarning(
            $"Trade agreement {GetUniqueLoadID()} had one or more sold-to-trader entries whose thing/pawn no longer exists (destroyed before the game was saved). Removed them and rebuilt the shuttle's required cargo to match; the trade may still require renegotiation to rebalance."
        );
        RenegotiationRequired = true;
        SendSoldItemsLostOnLoadLetter();
    }

    /// <summary>
    /// Drops sold things, sold pawns and reservations whose reference no longer resolves. Returns
    /// whether a sold thing or pawn was among them.
    /// </summary>
    internal bool RemoveUnresolvedSoldEntries()
    {
        var lostAnything = thingsSoldToTrader.RemoveAll(t => t.thing == null) > 0;
        lostAnything |= pawnsSoldToTrader.RemoveAll(p => p == null) > 0;
        _ = reservedTraderThings.RemoveAll(t => t.thing == null);
        _ = soldConditions.RemoveAll(condition => condition.thing == null);
        _ = soldPrices.RemoveAll(price => price.thing == null);
        return lostAnything;
    }

    public static void Notify_ThingDestroyed(Thing thing)
    {
        // Thing.Destroy fires constantly outside actual gameplay too (def loading, main-menu
        // scratch objects, the test runner's main-menu fixtures run without a real save loaded).
        // Game.GetComponent<T> indexes into Game.components, which is only populated once a real
        // game is playing, so it's not enough to check Current.Game != null - a non-playing Game
        // instance can still exist with components left uninitialized.
        if (Current.ProgramState != ProgramState.Playing)
        {
            return;
        }

        var tradeAgreements = RealisticOrbitalTradeGameComponent.Current?.ActiveTradeAgreements;
        if (tradeAgreements == null)
        {
            return;
        }

        for (var i = 0; i < tradeAgreements.Count; i++)
        {
            tradeAgreements[i].Notify_OwnThingDestroyed(thing);
        }
    }

    // Thing.TryAbsorbStack destroys a fully-merged-in thing as an implementation detail of
    // stacking, not an actual loss - the sold items are still physically present, just
    // folded into the surviving stack. Re-point tracking there instead of treating it as
    // Notify_ThingDestroyed would.
    public static void Notify_ThingMerged(Thing absorbedThing, Thing survivingThing)
    {
        if (Current.ProgramState != ProgramState.Playing)
        {
            return;
        }

        var tradeAgreements = RealisticOrbitalTradeGameComponent.Current?.ActiveTradeAgreements;
        if (tradeAgreements == null)
        {
            return;
        }

        for (var i = 0; i < tradeAgreements.Count; i++)
        {
            tradeAgreements[i].Notify_OwnThingMerged(absorbedThing, survivingThing);
        }
    }

    internal void Notify_OwnThingMerged(Thing absorbedThing, Thing survivingThing)
    {
        var absorbedSoldCount = SoldCountOf(absorbedThing);
        if (absorbedSoldCount > 0)
        {
            var absorbedPrice = SoldUnitPriceOf(absorbedThing);
            ForgetSoldPrice(absorbedThing);
            RecordSoldPrice(survivingThing, absorbedSoldCount, absorbedPrice);
        }

        foreach (var thingCount in thingsSoldToTrader.Where(t => t.thing == absorbedThing))
        {
            thingCount.thing = survivingThing;
        }

        var absorbedReservation = reservedTraderThings.FirstOrDefault(t =>
            t.thing == absorbedThing
        );
        if (absorbedReservation == null)
        {
            return;
        }
        _ = reservedTraderThings.Remove(absorbedReservation);
        var survivingReservation = reservedTraderThings.FirstOrDefault(t =>
            t.thing == survivingThing
        );
        if (survivingReservation != null)
        {
            survivingReservation.Count = Math.Min(
                survivingThing.stackCount,
                survivingReservation.Count + absorbedReservation.Count
            );
        }
        else
        {
            absorbedReservation.thing = survivingThing;
            reservedTraderThings.Add(absorbedReservation);
        }
    }

    internal void Notify_OwnThingDestroyed(Thing thing)
    {
        TakeDestroyedThingOffSale(thing);
        ForgetSoldCondition(thing);
        ForgetSoldPrice(thing);
    }

    private void TakeDestroyedThingOffSale(Thing thing)
    {
        if (toTraderTransportShip == null || ToTraderShuttlesDeparted)
        {
            return;
        }

        bool removed;
        var actualShortfall = false;
        LostTradeItemRecord? lostItem = null;
        if (thing is Pawn pawn)
        {
            removed = pawnsSoldToTrader.Remove(pawn);
            if (removed)
            {
                foreach (var ship in ToTraderTransportShips)
                {
                    _ = ship.ShuttleComp.requiredPawns.Remove(pawn);
                }
                CancelHaulingJobFor(pawn);
                actualShortfall = true;
                lostItem = LostTradeItemRecord.ForPawn(pawn);
            }
        }
        else
        {
            // Stacks sold separately that merged keep a record each, all naming the survivor.
            var soldCount = thingsSoldToTrader.Where(t => t.thing == thing).Sum(t => t.Count);
            var soldUnitPrice = SoldUnitPriceOf(thing);
            removed = thingsSoldToTrader.RemoveAll(t => t.thing == thing) > 0;
            if (removed)
            {
                var reservedCount = reservedTraderThings.FirstOrDefault(t => t.thing == thing);
                if (reservedCount != null)
                {
                    _ = reservedTraderThings.Remove(reservedCount);
                }

                // Worked out before hauling jobs end, since an ended job drops what it carries back
                // onto the map, where it no longer counts as on its way to a shuttle.
                var sameGoods = SameGoodsAs(thing);
                List<(TransportShip ship, int count)> stillToLoad =
                [
                    .. ToTraderTransportShips.Select(ship =>
                        (ship, StillToLoadOnto(ship, thing, sameGoods))
                    ),
                ];
                var specificCargo = SpecificCargoStillToLoad(
                    thing,
                    [.. stillToLoad.Select(s => s.ship)]
                );
                var droppedCargo = DroppedCargoLeftInColony(sameGoods);
                var uncoveredCount = Math.Max(
                    0,
                    stillToLoad.Sum(s => s.count)
                        - SoldStockLeftInColony(sameGoods)
                        - droppedCargo.Sum(s => s.count)
                );
                var lostCount = Math.Min(soldCount, uncoveredCount);
                KeepSaleRecorded(soldCount - lostCount, sameGoods, droppedCargo, soldUnitPrice);
                CancelHaulingJobFor(thing);

                // Nothing is lost when the deal's need for this stack is already covered by other
                // stock, which happens because hauling treats same-def stacks as fungible (see
                // ReconcileReservation). A substitute leaves required cargo untouched too, since
                // its count was already covered by it, see TrySubstituteFor.
                if (
                    lostCount > 0
                    && !TrySubstituteFor(
                        thing,
                        lostCount,
                        uncoveredCount,
                        specificCargo,
                        soldUnitPrice
                    )
                )
                {
                    ReduceRequiredCargoStillToLoad(thing, stillToLoad, specificCargo, lostCount);
                    actualShortfall = true;
                    lostItem = LostTradeItemRecord.ForThing(thing, lostCount);
                }

                ProtectSoldStockStillToLoad(thing, sameGoods);

                if (!actualShortfall)
                {
                    CheckAutoloadOnAllShuttles();
                    return;
                }
            }
        }

        if (!removed || !actualShortfall)
        {
            return;
        }

        LostTradeItemRecord.AddOrMerge(lostSoldItems, lostItem!);
        RenegotiationRequired = true;
        CheckAutoloadOnAllShuttles();
        SendSoldItemLostLetter(lostItem!.Label);
    }

    /// <summary>
    /// Whether <paramref name="thing"/> can have been sold under a required-cargo entry: one that
    /// matches the condition it was sold in, else one it still matches, or else any for its kind of
    /// item.
    /// </summary>
    private Func<ThingDefCountWithRequirements, bool> IsRequirementFor(Thing thing)
    {
        List<ThingDefCountWithRequirements> entries =
        [
            .. ToTraderTradeShuttleComps.SelectMany(comp => comp.requiredSpecificItems),
        ];
        var isRequirement = IsRequirementInItsConditionFor(thing, entries);
        return entries.Any(isRequirement)
            ? isRequirement
            : item => item.MatchesIgnoringHitPoints(thing);
    }

    /// <summary>
    /// Whether <paramref name="thing"/> can have been sold under a required-cargo entry: one that
    /// matches the condition it was sold in, else one it still matches.
    /// </summary>
    private Func<ThingDefCountWithRequirements, bool> IsRequirementInItsConditionFor(
        Thing thing,
        IReadOnlyList<ThingDefCountWithRequirements> entries
    )
    {
        var soldHitPoints = SoldHitPointsOf(thing);
        return
            soldHitPoints.HasValue
            && entries.Any(item => item.MatchesAtHitPoints(thing, soldHitPoints.Value))
            ? item => item.MatchesAtHitPoints(thing, soldHitPoints.Value)
            : item => item.Matches(thing);
    }

    /// <summary>
    /// Records the condition <paramref name="thing"/> is in as the one it's sold in, unless it
    /// already has a sale record. Call it before adding the sale record.
    /// </summary>
    internal void RecordSoldCondition(Thing thing)
    {
        thing = MinifiedFormOf(thing);
        if (
            !thing.GetInnerIfMinified().def.healthAffectsPrice
            || thingsSoldToTrader.Any(sold => sold.thing == thing)
        )
        {
            return;
        }

        ForgetSoldCondition(thing);
        soldConditions.Add(new(thing, thing.GetInnerIfMinified().HitPoints));
    }

    private void ForgetSoldCondition(Thing thing)
    {
        thing = MinifiedFormOf(thing);
        _ = soldConditions.RemoveAll(condition => condition.thing == thing);
    }

    private int? SoldHitPointsOf(Thing thing)
    {
        thing = MinifiedFormOf(thing);
        return soldConditions.FirstOrDefault(condition => condition.thing == thing)?.hitPoints;
    }

    /// <summary>
    /// Whether <paramref name="thing"/>'s condition has drifted beyond the tolerance from the
    /// condition it was sold in, so that the shuttles won't take it.
    /// </summary>
    internal bool HasLeftSoldCondition(Thing thing)
    {
        if (SoldHitPointsOf(thing) is not { } soldHitPoints)
        {
            return false;
        }
        var inner = MinifiedFormOf(thing).GetInnerIfMinified();
        return !ThingDefCountWithRequirements.HitPointsWithinTolerance(
            inner.HitPoints,
            soldHitPoints,
            inner.MaxHitPoints,
            Settings._hitPointsTolerancePercent
        );
    }

    private int SoldCountOf(Thing? thing) =>
        thing == null ? 0
        : thing is Pawn pawn ? (pawnsSoldToTrader.Contains(pawn) ? 1 : 0)
        : thingsSoldToTrader.Where(t => t.thing == thing).Sum(t => t.Count);

    /// <summary>
    /// Records that <paramref name="addedCount"/> more units of <paramref name="thing"/> are sold
    /// at <paramref name="unitPrice"/>, averaged with what's already sold of it. An unknown price
    /// makes the whole thing's price unknown. Call it before adding the sale record.
    /// </summary>
    internal void RecordSoldPrice(Thing thing, int addedCount, float? unitPrice)
    {
        thing = MinifiedFormOf(thing);
        var soldCount = SoldCountOf(thing);
        var existing = soldPrices.FirstOrDefault(price => price.thing == thing);
        if (soldCount > 0 && existing != null && unitPrice is { } addedPrice)
        {
            existing.unitPrice =
                ((existing.unitPrice * soldCount) + (addedPrice * addedCount))
                / (soldCount + addedCount);
            return;
        }

        ForgetSoldPrice(thing);
        if (soldCount == 0 && unitPrice is { } price)
        {
            soldPrices.Add(new(thing, price));
        }
    }

    private void ForgetSoldPrice(Thing thing)
    {
        thing = MinifiedFormOf(thing);
        _ = soldPrices.RemoveAll(price => price.thing == thing);
    }

    private float? SoldUnitPriceOf(Thing thing)
    {
        thing = MinifiedFormOf(thing);
        return soldPrices.FirstOrDefault(price => price.thing == thing)?.unitPrice;
    }

    /// <summary>
    /// Notes the price each colony thing sold in <paramref name="tradeables"/> goes for, for the
    /// sale records vanilla's <see cref="TradeDeal.TryExecute"/> is about to create.
    /// </summary>
    internal void StageSalePrices(IEnumerable<Tradeable> tradeables)
    {
        stagedSalePrices = [];
        foreach (
            var tradeable in tradeables.Where(t =>
                t.ActionToDo == TradeAction.PlayerSells && !t.IsCurrency
            )
        )
        {
            var price = tradeable.GetPriceFor(TradeAction.PlayerSells);
            foreach (var thing in tradeable.thingsColony)
            {
                stagedSalePrices[thing] = price;
            }
        }
    }

    internal void ClearStagedSalePrices() => stagedSalePrices = null;

    internal float? StagedSalePriceOf(Thing thing) =>
        stagedSalePrices != null && stagedSalePrices.TryGetValue(thing, out var price)
            ? price
            : null;

    /// <summary>
    /// The agreement the open trade window renegotiates, if any.
    /// </summary>
    internal static TradeAgreement? Renegotiating =>
        TradeShipData.tradeAgreementForQuest is { tradeDeliveryMethod: not null } agreement
            ? agreement
            : null;

    /// <summary>
    /// The silver selling <paramref name="count"/> units of <paramref name="tradeable"/> earns in
    /// a renegotiation: the units already sold earn the average they were sold for, and any more
    /// earn the row's current price.
    /// </summary>
    internal float RenegotiatedSaleValue(Tradeable tradeable, int count)
    {
        var currentPrice = tradeable.GetPriceFor(TradeAction.PlayerSells);
        var (agreedCount, agreedValue) = AgreedSaleOf(tradeable, currentPrice);
        var atAgreedPrice = Math.Min(count, agreedCount);
        var agreedPart = atAgreedPrice == 0 ? 0f : atAgreedPrice * agreedValue / agreedCount;
        return agreedPart + ((count - atAgreedPrice) * currentPrice);
    }

    /// <summary>
    /// How many units of <paramref name="tradeable"/> are already sold, and the silver they were
    /// sold for; a unit of unknown sale price counts at <paramref name="currentPrice"/>.
    /// </summary>
    private (int count, float value) AgreedSaleOf(Tradeable tradeable, float currentPrice)
    {
        var count = 0;
        var value = 0f;
        foreach (var thing in tradeable.thingsColony.Distinct().Where(t => !t.Destroyed))
        {
            var soldCount = SoldCountOf(thing);
            count += soldCount;
            value += soldCount * (SoldUnitPriceOf(thing) ?? currentPrice);
        }
        return (count, value);
    }

    /// <summary>
    /// The line the sell price tooltip of <paramref name="tradeable"/> adds in a renegotiation
    /// about the units already sold and the average price they were sold for, or null if none
    /// are.
    /// </summary>
    internal string? AgreedPriceTooltip(Tradeable tradeable)
    {
        var (count, value) = AgreedSaleOf(
            tradeable,
            tradeable.GetPriceFor(TradeAction.PlayerSells)
        );
        return count == 0
            ? null
            : "RealisticOrbitalTrade.AgreedPriceTooltip"
                .Translate(count, (value / count).ToStringMoney())
                .Resolve();
    }

    /// <summary>
    /// The silver selling <paramref name="count"/> units of <paramref name="tradeable"/> earns,
    /// valued by <see cref="RenegotiatedSaleValue"/> in a renegotiation.
    /// </summary>
    internal static float SaleValue(Tradeable tradeable, int count) =>
        Renegotiating is { } agreement
            ? agreement.RenegotiatedSaleValue(tradeable, count)
            : count * tradeable.GetPriceFor(TradeAction.PlayerSells);

    /// <summary>
    /// <see cref="Tradeable.CurTotalCurrencyCostForSource"/>, with what's sold valued by
    /// <see cref="SaleValue"/>.
    /// </summary>
    internal static float CurrencyCostForSource(Tradeable tradeable) =>
        tradeable.ActionToDo == TradeAction.PlayerSells && Renegotiating != null
            ? -SaleValue(tradeable, tradeable.CountToTransferToDestination)
            : tradeable.CurTotalCurrencyCostForSource;

    /// <summary>
    /// Whether another thing would fill the same required cargo as <paramref name="thing"/>.
    /// </summary>
    private Func<Thing, bool> SameGoodsAs(Thing thing)
    {
        if (!thing.HasRequirements())
        {
            return other => other.def == thing.def;
        }

        var isRequirement = IsRequirementFor(thing);
        List<ThingDefCountWithRequirements> requirements =
        [
            .. ToTraderTradeShuttleComps
                .SelectMany(comp => comp.requiredSpecificItems)
                .Where(isRequirement),
        ];
        return other => requirements.Any(item => item.Matches(other));
    }

    private static IEnumerable<Thing> AboardOrCarriedTo(TransportShip ship)
    {
        var transporter = ship.TransporterComp;
        return ship.shipThing.Map is { } map
            ? transporter.innerContainer.Concat(
                Utils.ThingsCarriedTowardTransporter(transporter, map)
            )
            : transporter.innerContainer;
    }

    /// <summary>
    /// How much of <paramref name="thing"/>'s kind of goods <paramref name="ship"/> still requires
    /// beyond what is aboard it or being carried to it.
    /// </summary>
    private int StillToLoadOnto(TransportShip ship, Thing thing, Func<Thing, bool> sameGoods)
    {
        var carried = ship.shipThing.Map is { } map
            ? Utils
                .ThingsCarriedTowardTransporter(ship.TransporterComp, map)
                .Where(sameGoods)
                .Sum(carriedThing => carriedThing.stackCount)
            : 0;
        return Math.Max(0, RequiredBeyondAboard(ship, thing) - carried);
    }

    /// <summary>
    /// How much of <paramref name="thing"/>'s kind of goods <paramref name="ship"/> requires beyond
    /// what is aboard it.
    /// </summary>
    private int RequiredBeyondAboard(TransportShip ship, Thing thing)
    {
        var loaded = ship.TransporterComp.innerContainer;
        if (thing.HasRequirements())
        {
            var isRequirement = IsRequirementFor(thing);
            return CompTradeShuttle
                .ComputeRemaining(
                    ship.shipThing.TryGetComp<CompTradeShuttle>().requiredSpecificItems,
                    loaded
                )
                .Where(isRequirement)
                .Sum(item => item.count);
        }

        return CompTradeShuttle
            .CalculateRemainingGenericItems(ship.ShuttleComp.requiredItems, loaded)
            .Where(item => item.ThingDef == thing.def)
            .Sum(item => item.Count);
    }

    /// <summary>
    /// How much of the goods <paramref name="sameGoods"/> selects the sale records still expect
    /// from stacks that haven't left for a shuttle. A hauled-from stack holds less than its record
    /// says, so each counts for no more than what's left of it.
    /// </summary>
    private int SoldStockLeftInColony(Func<Thing, bool> sameGoods) =>
        SoldStacksLeftInColony(sameGoods).Sum(stack => stack.count);

    private List<(Thing stack, int count)> SoldStacksLeftInColony(Func<Thing, bool> sameGoods)
    {
        var inFlight = ToTraderTransportShips.SelectMany(AboardOrCarriedTo).ToHashSet();
        return
        [
            .. thingsSoldToTrader
                .Where(sold =>
                    !IsSoldThingLost(sold)
                    && !inFlight.Contains(sold.thing)
                    && sameGoods(sold.thing)
                )
                .GroupBy(sold => sold.thing)
                .Select(stack =>
                    (stack.Key, Math.Min(stack.Sum(sold => sold.Count), stack.Key.stackCount))
                ),
        ];
    }

    /// <summary>
    /// How much of the goods <paramref name="sameGoods"/> selects each stack on the map holds under
    /// this trade's protection beyond its sale records: cargo a hauler dropped (see
    /// <see cref="ProtectDroppedCargo"/>). It's counted apart from spare stock so that it can make
    /// up a sold stack's shortfall against its own record before covering anything else.
    /// </summary>
    private List<(Thing stack, int count)> DroppedCargoLeftInColony(Func<Thing, bool> sameGoods)
    {
        var inFlight = ToTraderTransportShips.SelectMany(AboardOrCarriedTo).ToHashSet();
        return
        [
            .. reservedTraderThings
                .Where(reserved =>
                    reserved.thing is { Spawned: true }
                    && !inFlight.Contains(reserved.thing)
                    && sameGoods(reserved.thing)
                )
                .Select(reserved =>
                    (
                        reserved.thing,
                        Math.Min(
                            reserved.Count - SoldCountOf(reserved.thing),
                            UnsoldCount(reserved.thing)
                        )
                    )
                )
                .Where(stack => stack.Item2 > 0),
        ];
    }

    /// <summary>
    /// Reserves sold stock left in the colony for what the shuttles still have to load beyond what
    /// this trade's reservations and hauling claims already cover. Hauling releases reservations
    /// from whichever of a row's stacks comes first, so losing the stack still reserved can leave
    /// the stock that's now needed with none.
    /// </summary>
    private void ProtectSoldStockStillToLoad(Thing thing, Func<Thing, bool> sameGoods)
    {
        var inFlight = ToTraderTransportShips.SelectMany(AboardOrCarriedTo).ToHashSet();
        var claimed = Tradeable_Withheld.StacksClaimedBy(this);
        int claimedFrom(Thing stack)
        {
            return Math.Min(claimed.GetValueOrDefault(stack), stack.stackCount);
        }

        var unprotected =
            ToTraderTransportShips.Sum(ship => StillToLoadOnto(ship, thing, sameGoods))
            - claimed
                .Keys.Where(stack => !inFlight.Contains(stack) && sameGoods(stack))
                .Sum(claimedFrom);
        foreach (var (stack, count) in SoldStacksLeftInColony(sameGoods))
        {
            var toProtect = Math.Min(unprotected, count - claimedFrom(stack));
            if (toProtect > 0)
            {
                AddReservation(stack, toProtect);
                unprotected -= toProtect;
            }
        }
    }

    /// <summary>
    /// Records up to <paramref name="count"/> units of what's aboard or being carried to the
    /// shuttles, then of <paramref name="droppedCargo"/>, as sold, for goods standing in for a
    /// destroyed stack's sale record, at the stack's <paramref name="unitPrice"/>.
    /// </summary>
    private void KeepSaleRecorded(
        int count,
        Func<Thing, bool> sameGoods,
        List<(Thing stack, int count)> droppedCargo,
        float? unitPrice
    )
    {
        foreach (var thing in ToTraderTransportShips.SelectMany(AboardOrCarriedTo).Where(sameGoods))
        {
            var take = Math.Min(count, UnsoldCount(thing));
            if (take > 0)
            {
                AddSaleRecord(thing, take, unitPrice);
                count -= take;
            }
        }

        foreach (var (stack, droppedCount) in droppedCargo)
        {
            var take = Math.Min(count, droppedCount);
            if (take > 0)
            {
                AddSaleRecord(stack, take, unitPrice);
                count -= take;
            }
        }
    }

    private void AddSaleRecord(Thing thing, int count, float? unitPrice)
    {
        RecordSoldCondition(thing);
        RecordSoldPrice(thing, count, unitPrice);
        var existing = thingsSoldToTrader.FirstOrDefault(t => t.thing == thing);
        if (existing != null)
        {
            existing.Count += count;
        }
        else
        {
            thingsSoldToTrader.Add(new(thing, count));
        }
    }

    /// <summary>
    /// Takes <paramref name="count"/> units off the shuttles' required cargo, each shuttle giving
    /// up no more than it has still to load, so required cargo never drops below what's aboard.
    /// <paramref name="specificCargo"/> is what <see cref="SpecificCargoStillToLoad"/> gives for the
    /// same shuttles.
    /// </summary>
    private static void ReduceRequiredCargoStillToLoad(
        Thing thing,
        List<(TransportShip ship, int count)> stillToLoad,
        List<SpecificCargoToLoad> specificCargo,
        int count
    )
    {
        if (thing.HasRequirements())
        {
            ReduceSpecificCargoStillToLoad(stillToLoad, specificCargo, count);
            return;
        }

        foreach (var (ship, shipCount) in stillToLoad)
        {
            var leftToTakeOff = Math.Min(count, shipCount);
            count -= leftToTakeOff;
            while (
                leftToTakeOff > 0
                && Utils.TryReduceRequiredItemsCount(
                    ship.ShuttleComp.requiredItems,
                    thing.def,
                    ref leftToTakeOff
                )
            ) { }
        }
    }

    /// <summary>
    /// A required-cargo entry of the shuttle at <paramref name="shipIndex"/>, with how much of it
    /// isn't aboard.
    /// </summary>
    private sealed class SpecificCargoToLoad(
        int shipIndex,
        ThingDefCountWithRequirements entry,
        int beyondAboard
    )
    {
        internal int ShipIndex { get; } = shipIndex;
        internal ThingDefCountWithRequirements Entry { get; } = entry;
        internal int BeyondAboard { get; set; } = beyondAboard;

        /// <summary>How much of it neither goods on their way nor sold stock can fill.</summary>
        internal int Uncovered { get; set; } = beyondAboard;
    }

    /// <summary>
    /// The required-cargo entries <paramref name="thing"/> can have been sold under, with how much
    /// of each the rest of the sale leaves to fill. Empty for goods without requirements.
    /// </summary>
    private List<SpecificCargoToLoad> SpecificCargoStillToLoad(
        Thing thing,
        List<TransportShip> ships
    )
    {
        if (!thing.HasRequirements())
        {
            return [];
        }

        var isRequirement = IsRequirementFor(thing);
        var sameGoods = SameGoodsAs(thing);

        List<SpecificCargoToLoad> cargo = [];
        for (var i = 0; i < ships.Count; i++)
        {
            var required = ships[i].shipThing.TryGetComp<CompTradeShuttle>().requiredSpecificItems;
            var remaining = CompTradeShuttle.ComputeRemaining(
                required,
                ships[i].TransporterComp.innerContainer
            );
            cargo.AddRange(
                required.Select((entry, j) => new SpecificCargoToLoad(i, entry, remaining[j].count))
            );
        }

        for (var i = 0; i < ships.Count; i++)
        {
            if (ships[i].shipThing.Map is not { } map)
            {
                continue;
            }
            var ownCargo = cargo.Where(c => c.ShipIndex == i).ToList();
            foreach (
                var carried in Utils
                    .ThingsCarriedTowardTransporter(ships[i].TransporterComp, map)
                    .Where(carried => carried != thing)
            )
            {
                _ = CoverCargo(ownCargo, carried, carried.stackCount);
            }
        }

        // Stock covers the last shuttles first, which leaves the first ones to be reduced.
        var lastShipFirst = cargo.OrderByDescending(c => c.ShipIndex).ToList();
        foreach (
            var (stack, stackCount) in SoldStacksLeftInColony(sameGoods)
                .Concat(DroppedCargoLeftInColony(sameGoods))
        )
        {
            _ = CoverCargo(lastShipFirst, stack, stackCount);
        }

        return [.. cargo.Where(c => isRequirement(c.Entry))];
    }

    /// <summary>
    /// <see cref="ReduceRequiredCargoStillToLoad"/> for goods with requirements. A thing's current
    /// condition can't tell which entry it was sold under once it's damaged or destroyed, so
    /// entries that the rest of the sale can't fill are reduced first, on whichever shuttle has
    /// them.
    /// </summary>
    private static void ReduceSpecificCargoStillToLoad(
        List<(TransportShip ship, int count)> stillToLoad,
        List<SpecificCargoToLoad> specificCargo,
        int count
    )
    {
        var leftOnShip = stillToLoad.Select(s => s.count).ToArray();
        takeOff(c => c.Uncovered);
        takeOff(c => c.BeyondAboard);

        void takeOff(Func<SpecificCargoToLoad, int> available)
        {
            foreach (var item in specificCargo)
            {
                var take = Math.Min(Math.Min(count, leftOnShip[item.ShipIndex]), available(item));
                if (take <= 0)
                {
                    continue;
                }
                count -= take;
                leftOnShip[item.ShipIndex] -= take;
                item.BeyondAboard -= take;
                _ = ThingDefCountWithRequirements.TryReduceRequiredCount(
                    stillToLoad[item.ShipIndex]
                        .ship.shipThing.TryGetComp<CompTradeShuttle>()
                        .requiredSpecificItems,
                    entry => entry == item.Entry,
                    ref take
                );
            }
        }
    }

    /// <summary>
    /// Counts <paramref name="count"/> units of <paramref name="stock"/> towards the entries it
    /// fills, the closest in condition first. Returns how many of them were needed.
    /// </summary>
    private static int CoverCargo(List<SpecificCargoToLoad> cargo, Thing stock, int count)
    {
        var covered = 0;
        foreach (
            var item in cargo
                .Where(c => c.Uncovered > 0 && c.Entry.Matches(stock))
                .OrderBy(c => c.Entry.HitPointsDrift(stock))
        )
        {
            var take = Math.Min(count - covered, item.Uncovered);
            item.Uncovered -= take;
            covered += take;
        }
        return covered;
    }

    // Fungible required cargo (plain stackables, or quality/health-tracked items matched by
    // ThingDefCountWithRequirements.Matches's def+stuff+quality/hitpoints bucket) doesn't need the
    // specific Thing that was sold - only enough of a matching stack. If the colony still holds
    // enough spare (not already sold-and-reserved through this trade) stock to cover the
    // requirement without thing, losing it isn't a real shortfall - AllocateSubstitutes picks
    // replacement stack(s) to record as sold in thing's place. A requiredThing-pinned entry
    // (genepacks/xenogerms) only ever matches that exact, now-destroyed reference, so this
    // naturally reports those as unsubstitutable without special-casing them.
    //
    // Candidates are capped to each stack's spare capacity (stackCount minus whatever's already
    // reserved against that same reference via ReservedCountFor, and minus what's sold from it,
    // since a hauling job claiming sold stock releases its reservation) so a substitute can never
    // double-claim stock this trade already committed elsewhere. Stock already physically split
    // off and in transit toward the shuttle (Utils.ThingsCarriedTowardTransporter) is excluded
    // entirely rather than capped: it's always a fragment of an already-recorded sale, and
    // reservedTraderThings never gets updated to point at that split-off reference (see
    // ReconcileReservation), so there'd be no way to tell how much of it is actually spare.
    //
    // Capacity is also net of what other trades have claimed from the stack. A claim by this trade's
    // own hauler stays in it: those goods go towards the same required cargo being covered here.
    //
    // Spare stock has to cover all of uncoveredCount, the need before it's capped at the lost
    // stack's count, since goods the colony already holds for other sold stacks can't also stand in.
    // Only lostCount units are recorded as sold. For goods with requirements, the need is what
    // specificCargo leaves uncovered, so a spare has to match the condition that's missing. A
    // substitute is sold at the lost stack's unitPrice.
    private bool TrySubstituteFor(
        Thing thing,
        int lostCount,
        int uncoveredCount,
        List<SpecificCargoToLoad> specificCargo,
        float? unitPrice
    )
    {
        var shuttle = FirstSpawnedToTraderShuttle;
        var map = shuttle?.Map ?? tradeShip.Map;
        if (map == null)
        {
            return false;
        }

        var reachable = CompTradeShuttle.ReachableByLoaders(map, shuttle, this);
        var claimedByOtherTrades = Tradeable_Withheld.StacksClaimedByOtherTrades(this);
        var sendableItems = SellableColonyItems(map, tradeShip)
            .Where(candidate => candidate.def == thing.def && reachable(candidate))
            .Select(candidate =>
                (
                    candidate,
                    spareCount: Math.Min(
                        candidate.stackCount - ReservedCountFor(candidate),
                        UnsoldCount(candidate)
                    ) - claimedByOtherTrades.GetValueOrDefault(candidate)
                )
            );

        var allocation = AllocateSubstitutes(
            thing,
            uncoveredCount,
            [
                .. specificCargo
                    .Where(item => item.Uncovered > 0)
                    .Select(item => item.Entry.WithCount(item.Uncovered)),
            ],
            [.. ToTraderTransportShips.SelectMany(ship => ship.ShuttleComp.requiredItems)],
            sendableItems
        );
        if (allocation == null)
        {
            return false;
        }

        // Taking the first lostCount units of the allocation is the same as allocating lostCount.
        var recorded = lostCount;
        foreach (var (candidate, count) in allocation)
        {
            var take = Math.Min(count, recorded);
            if (take <= 0)
            {
                break;
            }
            AddSaleRecord(candidate, take, unitPrice);
            AddReservation(candidate, take);
            recorded -= take;
        }
        return true;
    }

    /// <summary>
    /// Picks replacement stack(s) from <paramref name="sendableItems"/> for <paramref name="thing"/>
    /// (see <see cref="TrySubstituteFor"/>), greedily taking from each candidate's spare
    /// (unreserved) count - skipping <paramref name="thing"/> itself, whose stackCount is already
    /// zeroed by the time this runs. Goods with requirements have to fill every entry of
    /// <paramref name="uncoveredRequirements"/>, others <paramref name="uncoveredCount"/> units of
    /// the same def. Returns <see langword="null"/> if nothing requires the goods or the matching
    /// spare stock isn't enough.
    /// </summary>
    internal static List<(Thing candidate, int count)>? AllocateSubstitutes(
        Thing thing,
        int uncoveredCount,
        List<ThingDefCountWithRequirements> uncoveredRequirements,
        List<ThingDefCount> requiredItems,
        IEnumerable<(Thing candidate, int spareCount)> sendableItems
    )
    {
        int remaining;
        Func<Thing, int, int> cover;
        if (thing.HasRequirements())
        {
            List<SpecificCargoToLoad> cargo =
            [
                .. uncoveredRequirements.Select(entry => new SpecificCargoToLoad(
                    0,
                    entry,
                    entry.count
                )),
            ];
            remaining = cargo.Sum(item => item.Uncovered);
            cover = (candidate, spareCount) => CoverCargo(cargo, candidate, spareCount);
        }
        else
        {
            remaining = requiredItems.Any(t => t.ThingDef == thing.def) ? uncoveredCount : 0;
            cover = (candidate, spareCount) =>
                candidate.def == thing.def ? Math.Min(spareCount, remaining) : 0;
        }
        if (remaining <= 0)
        {
            return null;
        }

        List<(Thing candidate, int count)> allocation = [];
        foreach (var (candidate, spareCount) in sendableItems)
        {
            if (remaining <= 0)
            {
                break;
            }
            if (candidate == thing || spareCount <= 0)
            {
                continue;
            }

            var take = cover(candidate, spareCount);
            if (take > 0)
            {
                allocation.Add((candidate, take));
                remaining -= take;
            }
        }

        return remaining <= 0 ? allocation : null;
    }

    /// <summary>
    /// Takes up to <paramref name="leftToTakeOff"/> units of <paramref name="thing"/>'s
    /// requirement off the shuttles' required-cargo lists, starting with whichever shuttle has
    /// the least of it loaded already. Every shuttle gives up what it has yet to load before any
    /// gives up what's aboard it, and goods being carried count as yet to load, since renegotiating
    /// ends those hauling jobs. Returns whether any shuttle had a matching entry.
    /// </summary>
    internal bool ReduceRequiredCargo(Thing thing, ref int leftToTakeOff)
    {
        var ships = ToTraderTransportShips.OrderBy(ship => LoadedCountOf(ship, thing)).ToList();

        List<(TransportShip ship, int count)> yetToLoad =
        [
            .. ships.Select(ship => (ship, RequiredBeyondAboard(ship, thing))),
        ];
        var takenFromYetToLoad = Math.Min(leftToTakeOff, yetToLoad.Sum(s => s.count));
        ReduceRequiredCargoStillToLoad(
            thing,
            yetToLoad,
            SpecificCargoStillToLoad(thing, ships),
            takenFromYetToLoad
        );
        leftToTakeOff -= takenFromYetToLoad;
        var reduced = takenFromYetToLoad > 0;

        if (!thing.HasRequirements())
        {
            return ReduceRequiredItemsAcross(
                    ships.Select(ship => ship.ShuttleComp.requiredItems),
                    thing.def,
                    ref leftToTakeOff
                ) || reduced;
        }

        var isRequirement = IsRequirementFor(thing);
        foreach (var ship in ships)
        {
            if (leftToTakeOff <= 0)
            {
                break;
            }
            reduced |= ThingDefCountWithRequirements.TryReduceRequiredCount(
                ship.shipThing.TryGetComp<CompTradeShuttle>().requiredSpecificItems,
                isRequirement,
                ref leftToTakeOff
            );
        }
        return reduced;
    }

    /// <summary>
    /// Takes up to <paramref name="leftToTakeOff"/> units of <paramref name="def"/> off each
    /// shuttle's required items in turn, moving on once one is exhausted. Returns whether any
    /// shuttle had a matching entry.
    /// </summary>
    internal static bool ReduceRequiredItemsAcross(
        IEnumerable<List<ThingDefCount>> shuttleRequiredItems,
        ThingDef def,
        ref int leftToTakeOff
    )
    {
        var reduced = false;
        foreach (var requiredItems in shuttleRequiredItems)
        {
            if (leftToTakeOff <= 0)
            {
                break;
            }
            reduced |= Utils.TryReduceRequiredItemsCount(requiredItems, def, ref leftToTakeOff);
        }
        return reduced;
    }

    internal static int LoadedCountOf(TransportShip ship, Thing thing)
    {
        var def = thing.GetInnerIfMinified().def;
        var count = 0;
        foreach (var loaded in ship.TransporterComp.innerContainer)
        {
            if (loaded.GetInnerIfMinified().def == def)
            {
                count += loaded.stackCount;
            }
        }
        return count;
    }

    internal void CheckAutoloadOnAllShuttles()
    {
        foreach (var comp in ToTraderTradeShuttleComps)
        {
            comp.CheckAutoload();
        }
    }

    private void CancelHaulingJobFor(Thing thing)
    {
        foreach (var ship in ToTraderTransportShips)
        {
            var map = ship.shipThing.Map;
            if (map == null)
            {
                continue;
            }

            Utils.EndHaulJobsFor(ship.TransporterComp, map, hauled => hauled == thing);
        }
    }

    private void SendSoldItemLostLetter(string itemDescription)
    {
        RealisticOrbitalTradeMod.Instance.LogVerboseMessage(() =>
            "Sending sold item lost letter\n" + StackTraceUtility.ExtractStackTrace()
        );
        Find.LetterStack.ReceiveLetter(
            "RealisticOrbitalTrade.SoldItemLostLetterLabel".Translate(),
            "RealisticOrbitalTrade.SoldItemLostLetterText".Translate(
                itemDescription,
                tradeShip.TraderName
            ),
            LetterDefOf.NegativeEvent,
            toTraderTransportShip?.shipThing
        );
    }

    // Used instead of SendSoldItemLostLetter when a loss is only discovered on load
    // (PruneDestroyedSoldItems): the destroyed thing/pawn's reference is already gone by then, so
    // there's nothing to describe it with.
    private void SendSoldItemsLostOnLoadLetter()
    {
        RealisticOrbitalTradeMod.Instance.LogVerboseMessage(() =>
            "Sending sold item(s) lost (on load) letter\n" + StackTraceUtility.ExtractStackTrace()
        );
        Find.LetterStack.ReceiveLetter(
            "RealisticOrbitalTrade.SoldItemLostLetterLabel".Translate(),
            "RealisticOrbitalTrade.SoldItemsLostOnLoadLetterText".Translate(tradeShip.TraderName),
            LetterDefOf.NegativeEvent,
            toTraderTransportShip?.shipThing
        );
    }

    /// <summary>
    /// How much of <paramref name="thing"/> is still tracked as reserved-for-protection (i.e. not
    /// yet claimed by a hauling job).
    /// </summary>
    internal int ReservedCountFor(Thing thing) =>
        reservedTraderThings.FirstOrDefault(t => t.thing == thing)?.Count ?? 0;

    /// <summary>
    /// Starts protecting <paramref name="count"/> units of <paramref name="thing"/> from other
    /// colony jobs. Called when a thing/count is newly sold to the trader.
    /// </summary>
    internal void AddReservation(Thing thing, int count)
    {
        var existing = reservedTraderThings.FirstOrDefault(t => t.thing == thing);
        if (existing != null)
        {
            existing.Count += count;
        }
        else
        {
            reservedTraderThings.Add(new(thing, count));
        }
    }

    /// <summary>
    /// Stops protecting up to <paramref name="count"/> units of <paramref name="thing"/>, clamped
    /// to however much is still tracked - called right before a hauling job takes out a real
    /// <see cref="ReservationManager"/> reservation on that portion, so the two never both think
    /// they're responsible for the same units at once. Returns how much was actually released, so
    /// a failed real reservation can restore exactly that amount via <see cref="RestoreReservation"/>.
    /// </summary>
    internal int ReduceReservation(Thing thing, int count)
    {
        var existing = reservedTraderThings.FirstOrDefault(t => t.thing == thing);
        if (existing == null || count <= 0)
        {
            return 0;
        }

        var reduced = Math.Min(existing.Count, count);

        // Hauling pawns take parts of the stack, so what's left of it can be less than what's
        // still tracked.
        existing.Count = Math.Min(existing.Count - reduced, thing.stackCount);
        if (existing.Count <= 0)
        {
            _ = reservedTraderThings.Remove(existing);
        }
        return reduced;
    }

    /// <summary>
    /// Re-protects <paramref name="count"/> units of <paramref name="thing"/> previously released
    /// via <see cref="ReduceReservation"/>, for when the real reservation it was making way for
    /// failed after all.
    /// </summary>
    internal void RestoreReservation(Thing thing, int count)
    {
        if (count > 0)
        {
            AddReservation(thing, count);
        }
    }

    /// <summary>
    /// Re-protects <paramref name="count"/> units of <paramref name="placed"/>, sold goods a hauler
    /// claimed for <paramref name="transporter"/> but dropped back onto the map or never picked
    /// up, as long as that shuttle still needs them. Hauling released their protection when they
    /// were claimed (see <see cref="ReduceReservation"/>), so without this they'd be free for any
    /// colony job until re-hauled.
    /// </summary>
    internal void ProtectDroppedCargo(CompTransporter transporter, Thing placed, int count)
    {
        if (
            count <= 0
            || placed is Pawn
            || !placed.SpawnedOrAnyParentSpawned
            || !transporter.parent.Spawned
            || transporter.parent.TryGetComp<CompTradeShuttle>() is not { cancelled: false }
            || transporter.leftToLoad == null
            || JobDriver_HaulMultipleToTransporter.FindCommittedTransferable(
                placed,
                transporter.leftToLoad
            )
                is not { CountToTransfer: > 0 }
        )
        {
            return;
        }

        var toProtect = Math.Min(count, placed.stackCount - ReservedCountFor(placed));
        if (toProtect > 0)
        {
            AddReservation(placed, toProtect);
            ReleaseReservationsBeyondNeed();
        }
    }

    /// <summary>
    /// Reserved-for-protection things still sitting untouched on the map - anything left here once
    /// the shuttle departs means a sold item never got claimed by a hauling job, which shouldn't
    /// happen if the mod's own hauling logic ran to completion.
    /// </summary>
    internal IEnumerable<Thing> StillReservedSpawnedThings() =>
        reservedTraderThings.Where(t => t.thing is { Spawned: true }).Select(t => t.thing);

    /// <summary>
    /// Releases the reservations on stock still on the map beyond what the landed shuttles still
    /// need from the colony (see <see cref="StillNeededFromColony"/>), so stacks a loader other
    /// than this mod's own hauling jobs left behind don't stay protected.
    /// </summary>
    internal void ReleaseReservationsBeyondNeed()
    {
        if (!ToTraderTransportShips.Any(ship => ship.shipThing is { Spawned: true }))
        {
            return;
        }

        List<Tradeable> groups = [];
        foreach (var entry in reservedTraderThings.ToList())
        {
            if (entry.thing is not { Spawned: true } thing)
            {
                continue;
            }
            entry.Count = Math.Min(entry.Count, thing.stackCount);
            if (entry.Count <= 0)
            {
                _ = reservedTraderThings.Remove(entry);
                continue;
            }
            if (MatchingTradeable(thing, groups) is { } group)
            {
                group.AddThing(thing, Transactor.Colony);
            }
            else
            {
                Tradeable newGroup = new();
                newGroup.AddThing(thing, Transactor.Colony);
                groups.Add(newGroup);
            }
        }

        foreach (var group in groups)
        {
            ReleaseReservationsBeyond(
                thing => thing is { Spawned: true } && group.thingsColony.Contains(thing),
                StillNeededFromColony(group)
            );
        }
    }

    /// <summary>
    /// Releases reservations on the things <paramref name="matches"/> selects until no more than
    /// <paramref name="stillNeeded"/> units remain reserved across them.
    /// </summary>
    private void ReleaseReservationsBeyond(Func<Thing, bool> matches, int stillNeeded)
    {
        var excess =
            reservedTraderThings.Where(t => matches(t.thing)).Sum(t => t.Count) - stillNeeded;
        foreach (var entry in reservedTraderThings.Where(t => matches(t.thing)).ToList())
        {
            if (excess <= 0)
            {
                break;
            }

            var release = Math.Min(entry.Count, excess);
            entry.Count -= release;
            excess -= release;
            if (entry.Count <= 0)
            {
                _ = reservedTraderThings.Remove(entry);
            }
        }
    }

    /// <summary>
    /// Releases whatever's left reserved across <paramref name="transferable"/>'s stacks beyond
    /// <paramref name="stillNeeded"/> - the amount hauling jobs (this pawn's included) haven't
    /// already claimed and still intend to come back for. The hauling algorithms treat same-def
    /// stacks as fungible - whichever's closest gets grabbed, not necessarily the specific stack
    /// <see cref="AddReservation"/> was originally called on for the sale - so a stack can easily
    /// end up with only part of its own reservation ever claimed by a haul, while the rest of the
    /// transferable's need gets satisfied entirely out of other stacks. <see
    /// cref="Transferable.CountToTransfer"/> itself can't be used for this: it only drops once
    /// items are actually delivered, which lags behind hauling jobs claiming/reserving them, so it
    /// always reads too high while a haul is still in flight. The caller is expected to pass the
    /// amount still left to claim from here on (accounting for every pawn's current claims,
    /// including the one that just succeeded), which is the only number that can legitimately go
    /// to zero while stock is still undelivered.
    /// </summary>
    internal void ReconcileReservation(TransferableOneWay? transferable, int stillNeeded)
    {
        if (transferable == null)
        {
            return;
        }

        var entries = reservedTraderThings
            .Where(t => transferable.things.Contains(t.thing))
            .ToList();
        var excess =
            entries.Sum(t => t.Count)
            - Math.Max(0, stillNeeded)
            - StillNeededByOtherShuttles(transferable);
        foreach (var entry in entries)
        {
            if (excess <= 0)
            {
                break;
            }

            var release = Math.Min(entry.Count, excess);
            entry.Count -= release;
            excess -= release;
            if (entry.Count <= 0)
            {
                _ = reservedTraderThings.Remove(entry);
            }
        }
    }

    // Reservations cover the whole deal, but a hauling pawn only knows the need of the shuttle it's
    // loading, so what the deal's other shuttles still need has to be held back from release too.
    private int StillNeededByOtherShuttles(TransferableOneWay transferable)
    {
        if (additionalToTraderTransportShips.Count == 0 || transferable.AnyThing == null)
        {
            return 0;
        }

        var needed = 0;
        bool isOwnShuttle(TransportShip ship)
        {
            return ship.TransporterComp.leftToLoad?.Contains(transferable) == true;
        }
        foreach (var ship in ToTraderTransportShips.Where(s => !isOwnShuttle(s)))
        {
            var leftToLoad = ship.TransporterComp.leftToLoad;
            if (leftToLoad == null)
            {
                continue;
            }
            var match = JobDriver_HaulMultipleToTransporter.FindCommittedTransferable(
                transferable.AnyThing,
                leftToLoad
            );
            needed += Math.Max(0, match?.CountToTransfer ?? 0);
        }
        return needed;
    }

    internal const int PawnLineIdBase = 1_000_000;

    /// <summary>The mass a sold pawn takes up on a shuttle, carried inventory included.</summary>
    internal static float PawnCargoMass(Thing pawn) =>
        CollectionsMassCalculator.MassUsage(
            [new ThingCount(pawn, 1)],
            IgnorePawnsInventoryMode.IgnoreIfAssignedToUnload,
            includePawnsMass: true
        );

    /// <summary>
    /// Divides what's sold to the trader (see <see cref="ShuttleLoadPlanner.Plan"/>) across
    /// shuttles of <paramref name="capacity"/> kg each. A planned line's id is its index in
    /// <see cref="thingsSoldToTrader"/>, or <see cref="PawnLineIdBase"/> plus its index in
    /// <see cref="pawnsSoldToTrader"/> for a sold pawn.
    /// <see langword="null"/> if something sold can't fit on a shuttle at all.
    /// </summary>
    internal List<List<(int lineId, int count)>>? PlanShuttleLoads(float capacity) =>
        ShuttleLoadPlanner.Plan(
            capacity,
            0f,
            BuildLines(
                [
                    .. thingsSoldToTrader.Select(t =>
                        (
                            unitMass: IsSoldThingLost(t)
                                ? 0f
                                : t.thing.GetStatValue(StatDefOf.Mass),
                            count: t.Count,
                            lost: IsSoldThingLost(t)
                        )
                    ),
                ],
                [
                    .. pawnsSoldToTrader.Select(p =>
                        (mass: IsSoldPawnLost(p) ? 0f : PawnCargoMass(p), lost: IsSoldPawnLost(p))
                    ),
                ]
            )
        );

    /// <summary>
    /// The planner's lines for what's sold: each surviving thing under its index, each surviving
    /// pawn under <see cref="PawnLineIdBase"/> plus its index.
    /// </summary>
    internal static List<ShuttleLoadPlanner.Line> BuildLines(
        IReadOnlyList<(float unitMass, int count, bool lost)> things,
        IReadOnlyList<(float mass, bool lost)> pawns
    )
    {
        List<ShuttleLoadPlanner.Line> lines = [];
        for (var i = 0; i < things.Count; i++)
        {
            if (!things[i].lost)
            {
                lines.Add(new(i, things[i].unitMass, things[i].count));
            }
        }

        for (var i = 0; i < pawns.Count; i++)
        {
            if (!pawns[i].lost)
            {
                lines.Add(new(PawnLineIdBase + i, pawns[i].mass, 1));
            }
        }

        return lines;
    }

    /// <summary>
    /// <see cref="PlanShuttleLoads"/>, falling back to everything on a single shuttle when the
    /// sale can't be divided (nothing legitimately reaches that, since the trade dialog refuses
    /// a sale that can't be) so the trade still gets its requirements.
    /// </summary>
    internal List<List<(int lineId, int count)>> PlanShuttleLoadsOrSingleShuttle(float capacity) =>
        PlanShuttleLoads(capacity)
        ??
        [
            [
                .. thingsSoldToTrader
                    .Select((t, i) => (i, t.Count))
                    .Where(l => !IsSoldThingLost(thingsSoldToTrader[l.i])),
            ],
        ];

    /// <summary>
    /// Divides what's sold to the trader across the existing <see cref="ToTraderTransportShips"/>,
    /// one share per shuttle in the order they're yielded (line ids as in
    /// <see cref="PlanShuttleLoads"/>). Each shuttle first gets the sold goods and pawns it holds
    /// already; the rest is spread by the mass each has left out of <paramref name="capacity"/>.
    /// </summary>
    internal List<List<(int lineId, int count)>> PlanAroundCargoAboard(float capacity)
    {
        var ships = ToTraderTransportShips.ToList();
        List<List<(int lineId, int count)>> plan = [.. ships.Select(_ => new List<(int, int)>())];
        List<float> freeMass = [.. ships.Select(_ => capacity)];
        List<List<(Thing thing, int unclaimed)>> aboard =
        [
            .. ships.Select(ship =>
                ship.TransporterComp.innerContainer.Where(t => t is not Pawn)
                    .Select(t => (t, t.stackCount))
                    .ToList()
            ),
        ];

        var lines = thingsSoldToTrader
            .Select((sold, lineId) => (sold, lineId))
            .Where(l => !IsSoldThingLost(l.sold))
            .Select(l =>
                (
                    l.lineId,
                    l.sold.thing,
                    unitMass: l.sold.thing.GetStatValue(StatDefOf.Mass),
                    remaining: l.sold.Count,
                    requirement: Utils.RequirementFor(l.sold.thing, l.sold.Count)
                )
            )
            .ToList();

        // Exact sold things first, so goods only one line's requirement accepts stay for it.
        foreach (var exactOnly in new[] { true, false })
        {
            for (var l = 0; l < lines.Count; l++)
            {
                var line = lines[l];
                for (var s = 0; s < ships.Count && line.remaining > 0; s++)
                {
                    var stock = aboard[s];
                    for (var a = 0; a < stock.Count && line.remaining > 0; a++)
                    {
                        var (thing, unclaimed) = stock[a];
                        var fits =
                            thing == line.thing
                            || (!exactOnly && IsSameSoldGoods(line.thing, line.requirement, thing));
                        if (unclaimed <= 0 || !fits)
                        {
                            continue;
                        }

                        var take = Math.Min(unclaimed, line.remaining);
                        stock[a] = (thing, unclaimed - take);
                        line.remaining -= take;
                        plan[s].Add((line.lineId, take));
                        freeMass[s] -= take * line.unitMass;
                    }
                }
                lines[l] = line;
            }
        }

        List<(int lineId, float unitMass, int count)> rest =
        [
            .. lines.Where(l => l.remaining > 0).Select(l => (l.lineId, l.unitMass, l.remaining)),
        ];
        for (var i = 0; i < pawnsSoldToTrader.Count; i++)
        {
            var pawn = pawnsSoldToTrader[i];
            if (IsSoldPawnLost(pawn))
            {
                continue;
            }

            var lineId = PawnLineIdBase + i;
            var mass = PawnCargoMass(pawn);
            var holder = ships.FindIndex(ship =>
                ship.TransporterComp.innerContainer.Contains(pawn)
            );
            if (holder >= 0)
            {
                plan[holder].Add((lineId, 1));
                freeMass[holder] -= mass;
            }
            else
            {
                rest.Add((lineId, mass, 1));
            }
        }

        foreach (var (lineId, unitMass, count) in rest.OrderByDescending(l => l.unitMass))
        {
            var shares = DistributeByFreeMass(freeMass, unitMass, count);
            for (var s = 0; s < ships.Count; s++)
            {
                if (shares[s] > 0)
                {
                    plan[s].Add((lineId, shares[s]));
                    freeMass[s] -= shares[s] * unitMass;
                }
            }
        }

        return plan;
    }

    // Whether aboard goods fill the same required cargo as a sold thing whose requirement (null
    // when required by def alone) is given.
    private static bool IsSameSoldGoods(
        Thing sold,
        ThingDefCountWithRequirements? requirement,
        Thing other
    ) => requirement?.Matches(other) ?? (other.def == sold.def);

    /// <summary>
    /// Writes each planned shuttle's share into the shuttles' required-cargo lists, in the order
    /// <see cref="ToTraderTransportShips"/> yields them. Shares beyond the last shuttle land on it.
    /// </summary>
    internal void AssignRequiredCargo(List<List<(int lineId, int count)>> plan)
    {
        var ships = ToTraderTransportShips.ToList();
        var divideAmongShuttles = ships.Count > 1;
        if (divideAmongShuttles)
        {
            // With one shuttle its requiredPawns is aliased to pawnsSoldToTrader instead.
            foreach (var ship in ships)
            {
                ship.ShuttleComp.requiredPawns = [];
            }
        }

        for (var i = 0; i < plan.Count; i++)
        {
            var ship = ships[Math.Min(i, ships.Count - 1)];
            var compTradeShuttle = ship.shipThing.TryGetComp<CompTradeShuttle>();
            foreach (var (lineId, count) in plan[i])
            {
                if (lineId >= PawnLineIdBase)
                {
                    if (divideAmongShuttles)
                    {
                        ship.ShuttleComp.requiredPawns.Add(
                            pawnsSoldToTrader[lineId - PawnLineIdBase]
                        );
                    }
                    continue;
                }

                var thing = thingsSoldToTrader[lineId].thing;
                Utils.AddThingToLoadToShuttle(
                    thing,
                    count,
                    compTradeShuttle,
                    ship.ShuttleComp,
                    SoldHitPointsOf(thing)
                );
            }
        }
    }

    // Renegotiation can add to the sale after the shuttles are already assigned their cargo. The
    // shuttles can't be added to at that point, so the addition fills whatever room the existing
    // ones have left, spilling whatever doesn't fit onto the last shuttle.
    private void AddRequiredCargoToShuttles(ThingCountClass thingCount)
    {
        var ships = ToTraderTransportShips.ToList();
        var shares = DistributeByFreeMass(
            [.. ships.Select(FreeMass)],
            thingCount.thing.GetStatValue(StatDefOf.Mass),
            thingCount.Count
        );
        for (var i = 0; i < ships.Count; i++)
        {
            if (shares[i] <= 0)
            {
                continue;
            }

            Utils.AddThingToLoadToShuttle(
                thingCount.thing,
                shares[i],
                ships[i].shipThing.TryGetComp<CompTradeShuttle>(),
                ships[i].ShuttleComp,
                SoldHitPointsOf(thingCount.thing)
            );
        }
    }

    /// <summary>
    /// Splits <paramref name="count"/> units of <paramref name="unitMass"/> kg across shuttles with
    /// the given free mass: each takes what fits, and the last takes everything left. A
    /// weightless unit all goes on the first shuttle.
    /// </summary>
    internal static List<int> DistributeByFreeMass(
        IReadOnlyList<float> freeMass,
        float unitMass,
        int count
    )
    {
        List<int> shares = [.. freeMass.Select(_ => 0)];
        var remaining = count;
        for (var i = 0; i < freeMass.Count && remaining > 0; i++)
        {
            var take =
                i == freeMass.Count - 1 || unitMass <= 0f
                    ? remaining
                    : Math.Min(
                        remaining,
                        (int)Math.Floor((Math.Max(0f, freeMass[i]) + 0.0001f) / unitMass)
                    );
            shares[i] = take;
            remaining -= take;
        }
        return shares;
    }

    internal float FreeMass(TransportShip ship)
    {
        var compTradeShuttle = ship.shipThing.TryGetComp<CompTradeShuttle>();
        var required =
            ship.ShuttleComp.requiredItems.Sum(i =>
                i.Count * i.ThingDef.GetStatValueAbstract(StatDefOf.Mass)
            )
            + compTradeShuttle.requiredSpecificItems.Sum(i =>
                i.count * i.def.GetStatValueAbstract(StatDefOf.Mass)
            );
        required += ship.ShuttleComp.requiredPawns.Sum(PawnCargoMass);
        return Patch.Rimworld_Dialog_Trade_DoWindowContents.ShuttleMassCapacity - required;
    }

    /// <summary>
    /// How much <paramref name="ship"/> requires of the goods on <paramref name="row"/>, leaving
    /// out what it requires of the same item on other rows.
    /// </summary>
    private int RequiredCountOfRow(TransportShip ship, Tradeable row)
    {
        if (!MinifiedFormOf(row.AnyThing).HasRequirements())
        {
            return ship
                .ShuttleComp.requiredItems.Where(r => r.ThingDef == row.ThingDef)
                .Sum(r => r.Count);
        }

        List<Func<ThingDefCountWithRequirements, bool>> rowRequirements =
        [
            .. row.thingsColony.Select(IsRequirementFor),
        ];
        return ship
            .shipThing.TryGetComp<CompTradeShuttle>()
            .requiredSpecificItems.Where(r =>
                rowRequirements.Any(isRequirement => isRequirement(r))
            )
            .Sum(r => r.count);
    }

    // Set while IsToTraderDepartureCleared asks each shuttle whether it's loaded, since that ask
    // routes back through the shuttle's own departure check.
    private bool checkingDepartureClearance;

    /// <summary>
    /// Whether the to-trader shuttles may take off: always true for a single shuttle, otherwise
    /// only once every shuttle is loaded to satisfaction - which then latches, so shuttles that
    /// have already left don't hold back the ones still on the ground.
    /// </summary>
    internal bool IsToTraderDepartureCleared()
    {
        if (
            toTraderDepartureCleared
            || additionalToTraderTransportShips.Count == 0
            || checkingDepartureClearance
        )
        {
            return true;
        }

        if (ToTraderShuttlesNotLoaded().Count > 0)
        {
            return false;
        }

        toTraderDepartureCleared = true;
        if (toTraderShuttlesLoadedSignal != null)
        {
            Find.SignalManager.SendSignal(new Signal(toTraderShuttlesLoadedSignal));
        }
        return true;
    }

    private List<TransportShip> ToTraderShuttlesNotLoaded()
    {
        checkingDepartureClearance = true;
        try
        {
            return
            [
                .. ToTraderTransportShips.Where(ship =>
                    ship.shipThing is not { Spawned: true }
                    || !ship.ShuttleComp.AllRequiredThingsLoaded
                ),
            ];
        }
        finally
        {
            checkingDepartureClearance = false;
        }
    }

    /// <summary>
    /// How many other to-trader shuttles <paramref name="shuttle"/> is waiting on: 0 unless it's
    /// fully loaded itself and held back only by the rest of a split sale.
    /// </summary>
    internal int OtherShuttlesStillLoading(Thing shuttle)
    {
        if (toTraderDepartureCleared || additionalToTraderTransportShips.Count == 0)
        {
            return 0;
        }

        var notLoaded = ToTraderShuttlesNotLoaded();
        return notLoaded.Any(ship => ship.shipThing == shuttle) ? 0 : notLoaded.Count;
    }

    /// <summary>
    /// The shortfall <paramref name="tradeable"/> is being sold despite, if any of the to-trader
    /// shuttles has one for it.
    /// </summary>
    internal RequiredItemShortfall? ShortfallFor(Tradeable tradeable) =>
        tradeable.CountToTransfer >= 0
            ? null
            : ToTraderTradeShuttleComps
                .SelectMany(comp => comp.requiredItemShortfalls)
                .FirstOrDefault(shortfall => tradeable.thingsColony.Any(shortfall.AppliesTo));

    /// <summary>
    /// Works out what each to-trader shuttle can't get hauled to it, with
    /// <paramref name="colonyItems"/> divided between them.
    /// </summary>
    internal void UpdateRequiredItemShortfalls(Map map, IReadOnlyList<Thing> colonyItems)
    {
        var comps = ToTraderTradeShuttleComps.Where(comp => !comp.cancelled).ToList();
        foreach (var comp in comps)
        {
            comp.requiredItemShortfalls.Clear();
        }

        List<Thing>? outsideHome = null;
        var shortfalls = new RequiredItemShortfallCalculator(
            colonyItems,
            CompTradeShuttle.IsForbiddenToPlayer,
            () =>
            {
                if (outsideHome == null)
                {
                    outsideHome = [];
                    CompTradeShuttle.CollectItemsOutsideHome(map, outsideHome);
                }
                return outsideHome;
            }
        ).Compute([.. comps.Select(comp => comp.CargoNeed(map))]);

        for (var i = 0; i < comps.Count; i++)
        {
            comps[i].requiredItemShortfalls.AddRange(shortfalls[i]);
        }
    }

    /// <summary>
    /// Sends every to-trader shuttle off with whatever it holds right now, as if that were all
    /// that was sold. The trader takes what's loaded, the colony keeps the rest, and the payment
    /// and bought goods arrive as agreed.
    /// </summary>
    internal void ForceToTraderLoadingComplete()
    {
        if (toTraderTransportShip == null || ToTraderShuttlesDeparted)
        {
            return;
        }

        thingsSoldToTrader.Clear();
        pawnsSoldToTrader.Clear();
        reservedTraderThings.Clear();
        lostSoldItems.Clear();
        RenegotiationRequired = false;

        foreach (var ship in ToTraderTransportShips)
        {
            ship.ShuttleComp.requiredItems.Clear();
            ship.ShuttleComp.requiredPawns.Clear();
            ship.TransporterComp.leftToLoad?.Clear();

            if (ship.shipThing.TryGetComp<CompTradeShuttle>() is { } comp)
            {
                comp.requiredSpecificItems.Clear();
                comp.requiredItemShortfalls.Clear();
            }

            if (ship.shipThing.Map is { } map)
            {
                Utils.EndHaulJobsFor(ship.TransporterComp, map, _ => true);
            }
        }
    }

    /// <summary>
    /// <paramref name="amount"/>, limited to what <paramref name="things"/> actually hold in total.
    /// </summary>
    internal static int ClampToAvailable(int amount, IEnumerable<Thing> things) =>
        Math.Min(amount, things.Sum(t => t.stackCount));

    internal enum TransferDirection
    {
        ToPlayer,
        ToTrader,
    }

    /// <summary>
    /// Whether <paramref name="newTradeables"/> (a renegotiation's edited deal) amounts to
    /// reducing everything to zero - offered to the player as "did you mean to cancel the trade?"
    /// rather than silently applying a no-op-looking deal. Silver only balances the deal, so it doesn't
    /// count.
    /// </summary>
    internal static bool IsFullCancellation(List<Tradeable> newTradeables) =>
        newTradeables
            .Where(t => !t.IsCurrency && t is not Tradeable_HaulHelpers)
            .Sum(t => Math.Abs(t.CountToTransfer)) == 0;

    /// <summary>
    /// The most silver the colony can still pay the trader during a departure renegotiation - like
    /// any other already-loaded good (see <see cref="ClampSoldTradeablesToLoaded"/>), silver that's
    /// physically on the shuttle can't be added to further, only reduced. Unlike other goods this
    /// never shows up as a tradeable's own <see cref="Tradeable.CountToTransfer"/> in the UI, since
    /// vanilla's <c>TradeDeal.UpdateCurrencyCount</c> recalculates the currency tradeable every
    /// frame to auto-balance the deal, overwriting it - see
    /// <see cref="Patch.Rimworld_Dialog_Trade_DoWindowContents"/>'s silver-ceiling row.
    /// </summary>
    internal static int MaxPayableSilver(IEnumerable<Tradeable> originalTradeables) =>
        originalTradeables.FirstOrDefault(t => t.IsCurrency) is { CountToTransfer: < 0 } currency
            ? -currency.CountToTransfer
            : 0;

    /// <summary>
    /// Pure diff: compares <paramref name="originalTradeables"/> (the deal as agreed before the
    /// renegotiation dialog opened, see <see cref="AllTradeables"/>) against
    /// <paramref name="newTradeables"/> (the live <see cref="TradeDeal"/>'s tradeables after the
    /// player edited it) and returns only the delta - both reductions/increases on already-agreed
    /// tradeables and brand-new additions (a tradeable present only in
    /// <paramref name="newTradeables"/>). No side effects; <see cref="ApplyRenegotiation"/> is
    /// what actually moves things around based on this.
    /// </summary>
    internal static List<(
        TransferDirection direction,
        Tradeable tradeable,
        int amount
    )> ComputeRenegotiationChanges(
        List<Tradeable> originalTradeables,
        List<Tradeable> newTradeables
    )
    {
        List<(TransferDirection direction, Tradeable tradeable, int amount)> changes = [];
        HashSet<Tradeable> matchedNewTradeables = [];
        foreach (var originalTradeable in originalTradeables)
        {
            var tradedThingDef = originalTradeable.ThingDef;
            var newTradeable =
                tradedThingDef != RimWorld.ThingDefOf.Silver
                    ? MatchingTradeable(originalTradeable.AnyThing, newTradeables)
                    : newTradeables.FirstOrDefault(t => t.IsCurrency);
            if (newTradeable == null)
            {
                RealisticOrbitalTradeMod.Instance.LogError(
                    $"Could not find a matching tradeable for {originalTradeable.AnyThing?.LabelCap} during renegotiation; skipping."
                );
                continue;
            }
            _ = matchedNewTradeables.Add(newTradeable);

            if (originalTradeable.CountToTransfer == newTradeable.CountToTransfer)
            {
                // This trade was not modified
                continue;
            }

            // negative number: colony gets less
            // positive number: trader gets less
            var change = newTradeable.CountToTransfer - originalTradeable.CountToTransfer;
            var stillSameDirection =
                ((originalTradeable.CountToTransfer < 0) && (newTradeable.CountToTransfer < 0))
                || ((originalTradeable.CountToTransfer > 0) && (newTradeable.CountToTransfer > 0))
                || originalTradeable.CountToTransfer == 0
                || newTradeable.CountToTransfer == 0;
            if (stillSameDirection)
            {
                // The change is a mere reduction
                if (change > 0 && originalTradeable.CountToTransfer < 0)
                {
                    changes.Add((TransferDirection.ToTrader, newTradeable, -change));
                }
                else if (change < 0 && originalTradeable.CountToTransfer < 0)
                {
                    changes.Add((TransferDirection.ToTrader, newTradeable, -change));
                }
                else if (change > 0 && originalTradeable.CountToTransfer > 0)
                {
                    changes.Add((TransferDirection.ToPlayer, newTradeable, change));
                }
                else if (change < 0 && originalTradeable.CountToTransfer > 0)
                {
                    changes.Add((TransferDirection.ToPlayer, newTradeable, change));
                }
            }
            else
            {
                // The change "switched sides" and requires both reduction and increase
                if (change > 0)
                {
                    changes.Add(
                        (
                            TransferDirection.ToTrader,
                            newTradeable,
                            originalTradeable.CountToTransfer
                        )
                    );
                    changes.Add(
                        (TransferDirection.ToPlayer, newTradeable, newTradeable.CountToTransfer)
                    );
                }
                else
                {
                    changes.Add(
                        (
                            TransferDirection.ToPlayer,
                            newTradeable,
                            -originalTradeable.CountToTransfer
                        )
                    );
                    changes.Add(
                        (TransferDirection.ToTrader, newTradeable, -newTradeable.CountToTransfer)
                    );
                }
            }
        }

        // Tradeables that only exist on the new side - brand-new additions with no counterpart in
        // the original deal.
        foreach (var newTradeable in newTradeables)
        {
            if (matchedNewTradeables.Contains(newTradeable) || newTradeable.CountToTransfer == 0)
            {
                continue;
            }

            changes.Add(
                newTradeable.CountToTransfer < 0
                    ? (TransferDirection.ToTrader, newTradeable, -newTradeable.CountToTransfer)
                    : (TransferDirection.ToPlayer, newTradeable, newTradeable.CountToTransfer)
            );
        }

        return changes;
    }

    /// <summary>
    /// Picks which <paramref name="candidates"/> entry <see cref="ApplyRenegotiation"/> should trim
    /// first when a sold amount is reduced: one the shuttles won't take
    /// (<paramref name="cannotBeLoaded"/>), then one that isn't loaded yet
    /// (<paramref name="isLoaded"/> false), so an already-loaded stack is left alone and a stack
    /// still sitting on the map (no longer needed) gets dropped instead. Falls back to whatever's
    /// first among equally-loaded/unloaded candidates otherwise.
    /// </summary>
    internal static ThingCountClass? PreferUnloadedThingCount(
        IEnumerable<ThingCountClass> candidates,
        Func<Thing, bool> isLoaded,
        Func<Thing, bool>? cannotBeLoaded = null
    ) =>
        candidates
            .OrderBy(t => cannotBeLoaded?.Invoke(t.thing) == true ? 0 : 1)
            .ThenBy(t => isLoaded(t.thing) ? 1 : 0)
            .FirstOrDefault();

    /// <summary>
    /// Applies <see cref="ComputeRenegotiationChanges"/>'s delta between the deal as originally
    /// agreed and its edited state to the real shuttle/reservation/hauling state. Vanilla's own
    /// <see cref="TradeDeal.TryExecute"/>/<see cref="Tradeable.ResolveTrade"/> can't be reused for
    /// this: they always transfer a tradeable's absolute <c>CountToTransfer</c> from current
    /// availability, with no concept of "part of this was already delivered."
    /// </summary>
    /// <returns><see langword="true"/> if anything was actually changed.</returns>
    internal bool ApplyRenegotiation(
        List<Tradeable> originalTradeables,
        List<Tradeable> newTradeables
    )
    {
        var tradeShipThings = tradeShip.things;
        var toPlayerThingOwner = tradeDeliveryMethod!.Things;

        var changes = ComputeRenegotiationChanges(originalTradeables, newTradeables);
        if (changes.Count == 0)
        {
            return false;
        }

        foreach (var (direction, tradeable, amount) in changes)
        {
            switch (direction)
            {
                case TransferDirection.ToPlayer:
                    if (amount > 0)
                    {
                        // Move things out of the trade ship and to the items meant for the player.
                        // The trader may hold less than the deal owes (e.g. silver, when the
                        // player accepted a trade the trader can't fully pay for), in which case
                        // the player gets whatever there is.
                        TransferableUtility.TransferNoSplit(
                            tradeable.thingsTrader,
                            ClampToAvailable(amount, tradeable.thingsTrader),
                            (toGive, countToGive) =>
                            {
                                // A fresh trade routes every bought pawn through this same
                                // PassToWorld/PreTraded/SetInitialPsyfocusLevel sequence exactly
                                // once, in QuestNode_Root_TradeShipTransportShip.PreTrade - but
                                // that only runs at initial shuttle setup, before any
                                // renegotiation. A pawn bought during renegotiation is never seen
                                // by that loop, so without doing it here too it would arrive on
                                // the player's shuttle still owned by no one (PreTraded is what
                                // calls SetFaction(Faction.OfPlayer)).
                                if (toGive is Pawn boughtPawn)
                                {
                                    if (!boughtPawn.IsWorldPawn())
                                    {
                                        Find.WorldPawns.PassToWorld(boughtPawn);
                                    }
                                    boughtPawn.PreTraded(
                                        TradeAction.PlayerBuys,
                                        negotiator,
                                        tradeShip
                                    );
                                    boughtPawn.psychicEntropy?.SetInitialPsyfocusLevel();
                                }
                                _ = toPlayerThingOwner.TryAddOrTransfer(toGive, countToGive);
                            }
                        );
                    }
                    else
                    {
                        // Move things out of the items meant for the player and back to the trade ship
                        var things = tradeable.thingsTrader;
                        var leftToTransfer = -amount;
                        foreach (
                            var thing in things.Where(t => t.holdingOwner == toPlayerThingOwner)
                        )
                        {
                            var (countToTransfer, remainingToTransfer, done) =
                                ComputeStackTransferAmount(leftToTransfer, thing.stackCount);
                            if (tradeShipThings.TryAddOrTransfer(thing, countToTransfer) > 0)
                            {
                                Utils.RemoveFromWorldPawns(thing);
                            }
                            leftToTransfer = remainingToTransfer;
                            if (done)
                            {
                                break;
                            }
                        }
                    }
                    break;

                case TransferDirection.ToTrader:
                    if (amount > 0)
                    {
                        // Pricing needs an open trade session; without one the price stays unknown.
                        float? salePrice =
                            TradeSession.trader != null && TradeSession.playerNegotiator != null
                                ? tradeable.GetPriceFor(TradeAction.PlayerSells)
                                : null;
                        SellUnsoldStock(
                            tradeable,
                            amount,
                            (toGive, countToGive) =>
                            {
                                // A pawn sold to the trader during a fresh trade walks itself onto
                                // a shuttle via requiredPawns - it isn't hauled/reserved cargo
                                // like an ordinary item, see
                                // Rimworld_TradeShip_GiveSoldThingToTrader's prefix. Routing it
                                // through the ordinary-item path below instead would try to have it
                                // hauled and reserved like a crate of steel.
                                if (toGive is Pawn soldPawn)
                                {
                                    // A single shuttle's requiredPawns is this same list
                                    // (QuestNode_Root_TradeShipTransportShip.RunInt), so appending
                                    // is picked up automatically; several shuttles each keep their
                                    // own, so the pawn is assigned to whichever has the most room.
                                    RecordSoldPrice(soldPawn, 1, salePrice);
                                    pawnsSoldToTrader.Add(soldPawn);
                                    if (additionalToTraderTransportShips.Count > 0)
                                    {
                                        ToTraderTransportShips
                                            .OrderByDescending(FreeMass)
                                            .First()
                                            .ShuttleComp.requiredPawns.Add(soldPawn);
                                    }
                                    return;
                                }
                                AddSaleRecord(toGive, countToGive, salePrice);
                                AddReservation(toGive, countToGive);
                                AddRequiredCargoToShuttles(new(toGive, countToGive));
                            }
                        );
                    }
                    else
                    {
                        // This is the hard one. Things can be in three different states
                        // - Required to be loaded, but not loaded or being hauled yet
                        // - On the way to being loaded (i.e. being hauled)
                        // - Already loaded

                        if (tradeable.AnyThing is Pawn)
                        {
                            var pawnsToTakeOff = SoldPawnsToTakeOff(tradeable, -amount);
                            if (pawnsToTakeOff.Count < -amount)
                            {
                                RealisticOrbitalTradeMod.Instance.LogError(
                                    $"Needed to take {-amount} {tradeable.LabelCap} off the sale in the renegotiation, but only {pawnsToTakeOff.Count} was sold."
                                );
                            }
                            foreach (var pawn in pawnsToTakeOff)
                            {
                                TakeSoldPawnOff(pawn);
                            }
                        }
                        else
                        {
                            var tradedThingDef = tradeable.ThingDef;

                            bool IsThisTradeable(Thing? t)
                            {
                                return t is { Destroyed: false }
                                    && MatchingTradeable(t, [tradeable]) == tradeable;
                            }

                            // Take things off the soldToTrader list. A sold def can span several
                            // stacks - some already loaded into the shuttle's container, some
                            // still sitting on the map waiting for a hauling job - so entries not
                            // yet loaded are taken off first (see PreferUnloadedThingCount).
                            // Otherwise this could just as easily trim an already-loaded stack
                            // instead, leaving the untouched one's now-stale reservation dangling
                            // on the map forever (it's no longer part of the sale, but nothing
                            // would ever release it).
                            var leftToTakeOff = -amount;
                            List<(Thing thing, int count)> takenOffSale = [];
                            do
                            {
                                var thingCount = PreferUnloadedThingCount(
                                    thingsSoldToTrader.Where(t => IsThisTradeable(t.thing)),
                                    thing =>
                                        ToTraderTransportShips.Any(ship =>
                                            ship.TransporterComp.innerContainer.Contains(thing)
                                        ),
                                    HasLeftSoldCondition
                                );
                                if (thingCount == null)
                                {
                                    break;
                                }
                                if (thingCount.Count > leftToTakeOff)
                                {
                                    // Hauling pawns take parts of the stack, so what's left of it can
                                    // be less than what's still sold from it.
                                    thingCount.Count = Math.Min(
                                        thingCount.Count - leftToTakeOff,
                                        thingCount.thing.stackCount
                                    );
                                    _ = ReduceReservation(thingCount.thing, leftToTakeOff);
                                    takenOffSale.Add((thingCount.thing, leftToTakeOff));
                                    leftToTakeOff = 0;
                                }
                                else
                                {
                                    leftToTakeOff -= thingCount.Count;
                                    _ = thingsSoldToTrader.Remove(thingCount);
                                    _ = ReduceReservation(thingCount.thing, thingCount.Count);
                                    takenOffSale.Add((thingCount.thing, thingCount.Count));
                                }
                            } while (leftToTakeOff > 0);

                            // Take things off the to-be-loaded list. First, remove things from
                            // there - if we can get away with just reducing that, we won't need to
                            // unload anything. A row's items can be required under separate entries,
                            // so each one reduces its own.
                            leftToTakeOff = -amount - takenOffSale.Sum(t => t.count);
                            foreach (var (thing, count) in takenOffSale)
                            {
                                var left = count;
                                _ = ReduceRequiredCargo(thing, ref left);
                                leftToTakeOff += left;
                            }
                            foreach (
                                var (thing, _) in takenOffSale.Where(t =>
                                    !thingsSoldToTrader.Any(sold => sold.thing == t.thing)
                                )
                            )
                            {
                                ForgetSoldCondition(thing);
                                ForgetSoldPrice(thing);
                            }
                            if (leftToTakeOff > 0)
                            {
                                _ = ReduceRequiredCargo(
                                    MinifiedFormOf(tradeable.AnyThing),
                                    ref leftToTakeOff
                                );
                            }
                            if (leftToTakeOff > 0)
                            {
                                RealisticOrbitalTradeMod.Instance.LogError(
                                    $"Needed to take {-amount} off the 'requiredItems' list, but could only remove {-amount - leftToTakeOff}"
                                );
                            }

                            // Calculate how much has been loaded already
                            var loadedByShip = ToTraderTransportShips
                                .Where(ship => ship.shipThing.Map != null)
                                .Select(ship =>
                                    (
                                        ship,
                                        things: ship.TransporterComp.innerContainer.Where(
                                                IsThisTradeable
                                            )
                                            .ToList()
                                    )
                                )
                                .ToList();
                            var countActuallyLoaded = loadedByShip.Sum(l =>
                                l.things.Sum(t => t.stackCount)
                            );

                            var countRequiredLoaded = tradeable.CountToTransferToDestination;
                            if (countActuallyLoaded > countRequiredLoaded)
                            {
                                // More items loaded than we've sold now; unload some, starting
                                // with the shuttle holding the most beyond what it still requires
                                var unloadOrder = loadedByShip
                                    .Select(l =>
                                        (
                                            l.ship,
                                            l.things,
                                            loaded: l.things.Sum(t => t.stackCount),
                                            required: RequiredCountOfRow(l.ship, tradeable)
                                        )
                                    )
                                    .OrderByDescending(l => l.loaded - l.required)
                                    .ToList();
                                var unloadShares = ComputeUnloadShares(
                                    [.. unloadOrder.Select(l => (l.loaded, l.required))],
                                    countActuallyLoaded - countRequiredLoaded
                                );

                                for (var shipIndex = 0; shipIndex < unloadOrder.Count; shipIndex++)
                                {
                                    var leftToUnload = unloadShares[shipIndex];
                                    if (leftToUnload == 0)
                                    {
                                        continue;
                                    }

                                    var (ship, loadedThings, _, _) = unloadOrder[shipIndex];
                                    var shipContainer = ship.TransporterComp.innerContainer;
                                    var shipMap = ship.shipThing.Map;
                                    var dropLoc = ship.GetDropLocation();
                                    // What's no longer on the sale goes first, so what stays aboard
                                    // is what the sale records still name.
                                    foreach (
                                        var loaded in loadedThings.OrderBy(t =>
                                            thingsSoldToTrader.Any(sold => sold.thing == t) ? 1 : 0
                                        )
                                    )
                                    {
                                        var unloadAmount = Math.Min(
                                            leftToUnload,
                                            loaded.stackCount
                                        );
                                        var unloaded = shipContainer.TryDrop(
                                            loaded,
                                            dropLoc,
                                            shipMap,
                                            ThingPlaceMode.Near,
                                            unloadAmount,
                                            out _,
                                            null,
                                            c =>
                                            {
                                                return !c.Fogged(shipMap)
                                                    && c.GetFirstPawn(shipMap) == null;
                                            }
                                        );
                                        if (!unloaded)
                                        {
                                            RealisticOrbitalTradeMod.Instance.LogError(
                                                $"Could not (fully) unload {tradedThingDef.label} from transport ship after renegotiation!"
                                            );
                                        }
                                        leftToUnload -= unloadAmount;
                                        if (leftToUnload == 0)
                                        {
                                            break;
                                        }
                                    }
                                }
                            }

                            // Also cancel any hauling jobs featuring the item
                            foreach (var ship in ToTraderTransportShips)
                            {
                                var shipMap = ship.shipThing.Map;
                                if (shipMap == null)
                                {
                                    continue;
                                }
                                Utils.EndHaulJobsFor(
                                    ship.TransporterComp,
                                    shipMap,
                                    IsThisTradeable
                                );
                            }

                            // Hauling treats same-def stacks as fungible, so the reservations left
                            // may sit on different stacks than the ones just taken off the sale.
                            ReleaseReservationsBeyond(
                                IsThisTradeable,
                                Math.Max(0, countRequiredLoaded - countActuallyLoaded)
                            );
                        }
                    }
                    break;
                default:
                    RealisticOrbitalTradeMod.Instance.LogError(
                        $"Unknown tradeable direction: {tradeable.AnyThing.LabelNoCount}"
                    );
                    break;
            }
        }

        // A completed renegotiation rebuilds the deal from what's currently physically available,
        // so it inherently re-balances a trade that a destroyed sold item put into discrepancy.
        RenegotiationRequired = false;
        lostSoldItems.Clear();

        // Immediately re-evaluate the auto-load list on the shuttles
        foreach (var ship in ToTraderTransportShips)
        {
            ship.ShuttleComp.CheckAutoload();
        }

        return true;
    }

    /// <summary>
    /// How much each shuttle unloads to take <paramref name="count"/> units off them: first what
    /// each holds beyond what it requires, then, in order, whatever else it holds.
    /// </summary>
    internal static int[] ComputeUnloadShares(
        IReadOnlyList<(int loaded, int required)> ships,
        int count
    )
    {
        var shares = new int[ships.Count];
        var left = count;
        for (var i = 0; i < ships.Count; i++)
        {
            shares[i] = Math.Min(left, Math.Max(0, ships[i].loaded - ships[i].required));
            left -= shares[i];
        }
        for (var i = 0; i < ships.Count; i++)
        {
            var take = Math.Min(left, ships[i].loaded - shares[i]);
            shares[i] += take;
            left -= take;
        }
        return shares;
    }

    // A pawn row can also hold unsold pawns. Pawns not yet aboard a shuttle go first, so as few as
    // possible are unloaded.
    private List<Pawn> SoldPawnsToTakeOff(Tradeable tradeable, int count) =>
        [
            .. tradeable
                .thingsColony.OfType<Pawn>()
                .Where(pawnsSoldToTrader.Contains)
                .OrderBy(pawn =>
                    ToTraderTransportShips.Any(ship =>
                        ship.TransporterComp.innerContainer.Contains(pawn)
                    )
                        ? 1
                        : 0
                )
                .Take(count),
        ];

    private void TakeSoldPawnOff(Pawn pawn)
    {
        // Remove from sold list
        _ = pawnsSoldToTrader.Remove(pawn);
        ForgetSoldPrice(pawn);
        foreach (var ship in ToTraderTransportShips)
        {
            // Remove from shuttle's required cargo list
            _ = ship.ShuttleComp.requiredPawns.Remove(pawn);

            // A shuttle that hasn't landed yet holds nothing and has no haulers heading for it
            var shipMap = ship.shipThing.Map;
            if (shipMap == null)
            {
                continue;
            }

            // If already loaded onto the shuttle, make the shuttle drop
            // the pawn back out.
            var shipContainer = ship.TransporterComp.innerContainer;
            if (shipContainer.Contains(pawn))
            {
                var unloaded = shipContainer.TryDrop(
                    pawn,
                    ship.GetDropLocation(),
                    shipMap,
                    ThingPlaceMode.Near,
                    out _,
                    null,
                    c =>
                    {
                        return !c.Fogged(shipMap);
                    },
                    false
                );
                if (!unloaded)
                {
                    RealisticOrbitalTradeMod.Instance.LogError(
                        $"Could not unload {pawn} from transport ship after renegotiation!"
                    );
                }
            }

            // Also cancel any hauling jobs featuring the pawn
            Utils.EndHaulJobsFor(ship.TransporterComp, shipMap, hauled => hauled == pawn);
        }
    }

    // Hands <paramref name="sell"/> up to <paramref name="amount"/> of the tradeable's colony stock
    // that isn't already part of this deal, stack by stack, preferring stock no other deal has
    // claimed.
    private void SellUnsoldStock(Tradeable tradeable, int amount, Action<Thing, int> sell)
    {
        Func<Thing, int>? claimedElsewhere = tradeable is Tradeable_Withheld withheld
            ? withheld.ClaimedElsewhere
            : null;
        var (allocation, shortfall) = AllocateUnsoldStock(
            tradeable.thingsColony.Select(thing => (thing, UnsoldCount(thing))),
            amount,
            claimedElsewhere
        );
        foreach (var (thing, count) in allocation)
        {
            sell(thing, count);
        }

        if (shortfall > 0)
        {
            RealisticOrbitalTradeMod.Instance.LogError(
                $"Needed to sell {amount} {tradeable.LabelCap} in the renegotiation, but only {amount - shortfall} was available."
            );
        }
    }

    /// <summary>
    /// Takes <paramref name="amount"/> from the stacks' unsold counts, stack by stack, and reports
    /// how much of it no stack could supply. With <paramref name="claimedElsewhere"/>, the part of
    /// each stack it names is only taken once every stack's unclaimed part is used up.
    /// </summary>
    internal static (List<(Thing thing, int count)> allocation, int shortfall) AllocateUnsoldStock(
        IEnumerable<(Thing thing, int unsold)> stock,
        int amount,
        Func<Thing, int>? claimedElsewhere = null
    )
    {
        var stacks = stock.ToList();
        var taken = new int[stacks.Count];
        var left = amount;
        bool[] passes = claimedElsewhere == null ? [false] : [true, false];
        foreach (var avoidClaimed in passes)
        {
            for (var i = 0; i < stacks.Count && left > 0; i++)
            {
                var (thing, unsold) = stacks[i];
                var available = unsold - taken[i] - (avoidClaimed ? claimedElsewhere!(thing) : 0);
                var count = Math.Min(left, available);
                if (count > 0)
                {
                    taken[i] += count;
                    left -= count;
                }
            }
        }

        List<(Thing thing, int count)> allocation = [];
        for (var i = 0; i < stacks.Count; i++)
        {
            if (taken[i] > 0)
            {
                allocation.Add((stacks[i].thing, taken[i]));
            }
        }
        return (allocation, left);
    }

    internal int UnsoldCount(Thing thing) =>
        thing is Pawn pawn
            ? (pawnsSoldToTrader.Contains(pawn) ? 0 : 1)
            : Math.Max(
                0,
                thing.stackCount - thingsSoldToTrader.Where(t => t.thing == thing).Sum(t => t.Count)
            );

    // Computes how much of a stack to pull back onto the trade ship when returning silver/goods to
    // the trader: at most the amount still owed, and never the full stack count when it exceeds
    // that amount.
    internal static (
        int countToTransfer,
        int remainingToTransfer,
        bool done
    ) ComputeStackTransferAmount(int leftToTransfer, int stackCount)
    {
        var countToTransfer = Math.Min(leftToTransfer, stackCount);
        var remainingToTransfer = leftToTransfer - countToTransfer;
        return (countToTransfer, remainingToTransfer, remainingToTransfer <= 0);
    }

    /// <summary>
    /// A savegame-safe snapshot of a single sold-to-trader thing/pawn lost before delivery,
    /// captured at the moment of loss (see <see cref="Notify_OwnThingDestroyed"/>). Kept purely
    /// for display in <see cref="CompTradeShuttle.CompInspectStringExtra"/> and the
    /// shuttle's contents tab - the real <see cref="Thing"/>/<see cref="Pawn"/> reference can't be
    /// used for that once destroyed (its stackCount is already zeroed by the time this runs, see
    /// <see cref="Notify_OwnThingDestroyed"/>'s remark, and a Scribe reference to it resolves to
    /// null on reload).
    /// </summary>
    internal class LostTradeItemRecord : IExposable
    {
        public ThingDef? def;
        public ThingDef? stuffDef;
        public bool hasQuality;
        public QualityCategory quality;
        public string? pawnLabel;
        public int count = 1;

        public string Label =>
            pawnLabel
            ?? (
                GenLabel.ThingLabel(def, stuffDef, count)
                + (hasQuality ? $" ({quality.GetLabel()})" : string.Empty)
            );

        public void ExposeData()
        {
            Scribe_Defs.Look(ref def, "def");
            Scribe_Defs.Look(ref stuffDef, "stuffDef");
            Scribe_Values.Look(ref hasQuality, "hasQuality");
            Scribe_Values.Look(ref quality, "quality");
            Scribe_Values.Look(ref pawnLabel, "pawnLabel");
            Scribe_Values.Look(ref count, "count", 1);
        }

        internal static LostTradeItemRecord ForThing(Thing thing, int count)
        {
            // Thing.Destroy's postfix runs before MinifiedThing.Destroy destroys the inner thing.
            var item = thing.GetInnerIfMinified() ?? thing;
            var hasQuality = QualityUtility.TryGetQuality(item, out var quality);
            return new()
            {
                def = item.def,
                stuffDef = item.Stuff,
                hasQuality = hasQuality,
                quality = quality,
                count = count,
            };
        }

        internal static LostTradeItemRecord ForPawn(Pawn pawn) =>
            new() { pawnLabel = pawn.LabelShortCap };

        /// <summary>
        /// Adds <paramref name="record"/> to <paramref name="records"/>, merging its count into a
        /// matching existing entry (same def/stuff/quality bucket) if one is already present.
        /// Pawn records (<see cref="pawnLabel"/> set) are never merged into each other - two
        /// different pawns can share a label, and folding them into one counted entry would
        /// misrepresent them as a single stack.
        /// </summary>
        internal static void AddOrMerge(
            List<LostTradeItemRecord> records,
            LostTradeItemRecord record
        )
        {
            if (record.pawnLabel == null)
            {
                var existing = records.FirstOrDefault(r =>
                    r.pawnLabel == null
                    && r.def == record.def
                    && r.stuffDef == record.stuffDef
                    && r.hasQuality == record.hasQuality
                    && r.quality == record.quality
                );
                if (existing != null)
                {
                    existing.count += record.count;
                    return;
                }
            }
            records.Add(record);
        }
    }
}
