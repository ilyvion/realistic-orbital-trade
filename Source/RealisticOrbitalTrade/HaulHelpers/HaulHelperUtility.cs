using RealisticOrbitalTrade.Comps;
using RimWorld.Planet;
using Verse.AI;
using Verse.AI.Group;

namespace RealisticOrbitalTrade.HaulHelpers;

internal static class HaulHelperUtility
{
    private const int GenerationAttempts = 10;

    /// <summary>Ticks between haul helpers leaving the shuttle, as vanilla shuttles unload.</summary>
    internal const int LetOutInterval = 60;

    internal static bool IsHaulHelper(Pawn? pawn) =>
        pawn?.Faction?.def == HaulHelperDefOf.ROT_OrbitalTradersGuild;

    internal static LordJob_HaulHelpers? LordJobOf(Pawn pawn) =>
        pawn.GetLord()?.LordJob as LordJob_HaulHelpers;

    /// <summary>
    /// Whether <paramref name="pawn"/>, a haul helper of <paramref name="tradeAgreement"/>, is still
    /// working on the map of <paramref name="shuttle"/> and able to walk aboard it.
    /// </summary>
    internal static bool CanBoard(Pawn? pawn, TradeAgreement tradeAgreement, Thing shuttle) =>
        pawn != null
        && LordJobOf(pawn)?.tradeAgreement == tradeAgreement
        && CanWalkAboard(pawn, shuttle);

    private static bool CanWalkAboard(Pawn? pawn, Thing shuttle) =>
        pawn is { Spawned: true, Dead: false, Downed: false }
        && pawn.Map == shuttle.Map
        && !pawn.IsPrisoner
        && pawn.CanReach(shuttle, PathEndMode.Touch, Danger.Deadly);

    /// <summary>
    /// Whether any haul helper who is to leave the map aboard <paramref name="shuttle"/> is still
    /// on the map and able to walk aboard it.
    /// </summary>
    internal static bool HaulHelpersStillToBoard(Thing shuttle) =>
        shuttle.Spawned
        && shuttle.Map.lordManager.lords.Any(lord =>
            lord.LordJob is LordJob_HaulHelpers job
            && job.LeavesAboard(shuttle)
            && lord.ownedPawns.Any(pawn => CanWalkAboard(pawn, shuttle))
        );

    /// <summary>
    /// Whether every to-trader shuttle of <paramref name="tradeAgreement"/> has landed and holds
    /// everything it's owed, haul helpers aside.
    /// </summary>
    internal static bool CargoLoaded(TradeAgreement tradeAgreement)
    {
        var ships = tradeAgreement.ToTraderTransportShips.ToList();
        if (ships.Count == 0)
        {
            return false;
        }
        using var _ = CompTradeShuttle.IgnoringHaulHelpers();
        return ships.All(ship =>
            ship.shipThing is { Spawned: true } shipThing
            && shipThing.TryGetComp<CompTradeShuttle>() is { cancelled: false }
            && ship.ShuttleComp.AllRequiredThingsLoaded
        );
    }

    /// <summary>
    /// Puts <paramref name="tradeAgreement"/>'s haul helpers aboard <paramref name="shuttle"/>,
    /// which lets them out one at a time (see <see cref="LetOutNext"/>).
    /// </summary>
    internal static void Deploy(TradeAgreement tradeAgreement, CompTradeShuttle shuttle)
    {
        tradeAgreement.haulHelpersDeployed = true;
        if (tradeAgreement.haulHelperCount <= 0)
        {
            return;
        }

        var faction = GetOrCreateFaction();
        for (var i = 0; i < tradeAgreement.haulHelperCount; i++)
        {
            var pawn = GenerateHaulHelper(faction);
            shuttle.haulHelpersAboard.Add(pawn);
            tradeAgreement.haulHelpers.Add(pawn);
        }
    }

    /// <summary>
    /// Lets the next haul helper aboard <paramref name="shuttle"/> out of its door and sets it to
    /// work, announcing them once the last is out, or discards those still aboard once the trade
    /// no longer needs them.
    /// </summary>
    internal static void LetOutNext(CompTradeShuttle shuttle)
    {
        var tradeAgreement = shuttle.tradeAgreement;
        var ship = tradeAgreement?.toTraderTransportShip;
        if (
            tradeAgreement == null
            || ship?.shipThing != shuttle.parent
            || shuttle.cancelled
            || LordJob_HaulHelpers.IsTradeOver(tradeAgreement)
        )
        {
            DiscardAboard(shuttle);
            return;
        }

        var pawn = shuttle.haulHelpersAboard[0];
        var container = ship.TransporterComp.innerContainer;
        if (!container.TryAdd(pawn))
        {
            return;
        }
        var map = ship.shipThing.Map;
#if v1_6_OR_GREATER
        ShipJob_Unload.UnloadThingFromShuttle(ship, pawn);
#else
        if (
            container.TryDrop(
                pawn,
                ship.shipThing.Position + ShipJob_Unload.DropoffSpotOffset,
                map,
                ThingPlaceMode.Near,
                out _,
                null,
                cell => !cell.Fogged(map)
            )
        )
        {
            ship.TransporterComp.Notify_ThingRemoved(pawn);
        }
#endif
        if (!pawn.Spawned)
        {
            // No free cell by the door; the haul helper tries again next time.
            _ = container.Remove(pawn);
            return;
        }
        shuttle.haulHelpersAboard.RemoveAt(0);

        var lord = map.lordManager.lords.FirstOrDefault(candidate =>
            candidate.LordJob is LordJob_HaulHelpers job && job.tradeAgreement == tradeAgreement
        );
        if (lord == null)
        {
            // The lord owns its job.
#pragma warning disable CA2000
            _ = LordMaker.MakeNewLord(
                pawn.Faction,
                new LordJob_HaulHelpers(tradeAgreement),
                map,
                [pawn]
            );
#pragma warning restore CA2000
        }
        else
        {
            lord.AddPawn(pawn);
        }

        if (shuttle.haulHelpersAboard.Count == 0)
        {
            List<Pawn> arrived = [.. tradeAgreement.haulHelpers.Where(helper => helper.Spawned)];
            Messages.Message(
                "RealisticOrbitalTrade.HaulHelpersArrived".Translate(arrived.Count),
                new LookTargets(arrived),
                MessageTypeDefOf.PositiveEvent
            );
        }
    }

    /// <summary>Discards the haul helpers still aboard <paramref name="shuttle"/>.</summary>
    internal static void DiscardAboard(CompTradeShuttle shuttle)
    {
        foreach (var pawn in shuttle.haulHelpersAboard)
        {
            _ = shuttle.tradeAgreement?.haulHelpers.Remove(pawn);
            Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Discard);
        }
        shuttle.haulHelpersAboard.Clear();
    }

    /// <summary>
    /// The orbital traders' guild faction every haul helper belongs to, created the first time it's
    /// needed. It's permanent, since vanilla removes a temporary faction while members aboard a
    /// shuttle or carried as prisoners still need it.
    /// </summary>
    internal static Faction GetOrCreateFaction()
    {
        var existing = Find.FactionManager.FirstFactionOfDef(
            HaulHelperDefOf.ROT_OrbitalTradersGuild
        );
        if (existing != null)
        {
            return existing;
        }

        List<FactionRelation> relations = [];
        foreach (var other in Find.FactionManager.AllFactionsListForReading)
        {
            if (!other.def.permanentEnemy)
            {
                relations.Add(new() { other = other, kind = FactionRelationKind.Neutral });
            }
        }
        var faction = FactionGenerator.NewGeneratedFactionWithRelations(
            HaulHelperDefOf.ROT_OrbitalTradersGuild,
            relations,
            true
        );
        Find.FactionManager.Add(faction);
        return faction;
    }

    internal static Pawn GenerateHaulHelper(Faction faction)
    {
        Pawn? pawn = null;
        for (var attempt = 0; attempt < GenerationAttempts; attempt++)
        {
            if (pawn != null)
            {
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Discard);
            }
            pawn = PawnGenerator.GeneratePawn(
                new PawnGenerationRequest(
                    HaulHelperDefOf.ROT_HaulHelperPawn,
                    faction,
                    forceGenerateNewPawn: true
                )
            );
            if (IsAbleToHaul(pawn))
            {
                break;
            }
        }
        return pawn!;
    }

    /// <summary>
    /// The haul helpers of <paramref name="tradeAgreement"/> on <paramref name="map"/> that are
    /// loading its shuttles.
    /// </summary>
    internal static IEnumerable<Pawn> LoadingHaulHelpers(Map map, TradeAgreement? tradeAgreement) =>
        tradeAgreement == null
            ? []
            : map
                .lordManager.lords.Where(lord =>
                    lord.LordJob is LordJob_HaulHelpers job
                    && job.tradeAgreement == tradeAgreement
                    && lord.CurLordToil is LordToil_HaulTradeGoods
                )
                .SelectMany(lord => lord.ownedPawns)
                .Where(pawn => pawn.Spawned && pawn.Map == map && !pawn.IsPrisoner);

    internal static bool IsAbleToHaul(Pawn pawn) =>
        !pawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling)
        && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);

    /// <summary>Has a haul helper leave the map aboard its trade shuttle.</summary>
    internal static void Board(Pawn pawn)
    {
        DropEverything(pawn);
        pawn.ExitMap(false, Rot4.Invalid);
    }

    /// <summary>Drops whatever <paramref name="pawn"/> is carrying, so no colony goods leave with it.</summary>
    internal static void DropEverything(Pawn pawn)
    {
        if (!pawn.Spawned)
        {
            return;
        }
        if (pawn.carryTracker.CarriedThing != null)
        {
            _ = pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
        }
        pawn.inventory?.DropAllNearPawn(pawn.Position);
    }

    /// <summary>
    /// Blacklists the colony with the orbital traders' guild and stops offering haul helpers, for
    /// arresting (<paramref name="arrested"/>) or killing <paramref name="pawn"/>.
    /// </summary>
    internal static void Notify_Offense(Pawn pawn, bool arrested)
    {
        var gameComponent = RealisticOrbitalTradeGameComponent.Current;
        Blacklist(gameComponent);
        if (arrested && !gameComponent.ArrestedHaulHelpers.Contains(pawn))
        {
            gameComponent.ArrestedHaulHelpers.Add(pawn);
        }
        if (!arrested)
        {
            Notify_Lost(pawn);
        }

        Find.LetterStack.ReceiveLetter(
            (
                arrested
                    ? "RealisticOrbitalTrade.HaulHelperArrestedLetterLabel"
                    : "RealisticOrbitalTrade.HaulHelperKilledLetterLabel"
            ).Translate(),
            (
                arrested
                    ? "RealisticOrbitalTrade.HaulHelperArrestedLetterText"
                    : "RealisticOrbitalTrade.HaulHelperKilledLetterText"
            ).Translate(pawn.Named("PAWN")),
            LetterDefOf.NegativeEvent,
            pawn
        );
    }

    private static void Blacklist(RealisticOrbitalTradeGameComponent gameComponent)
    {
        gameComponent.HaulHelpersBanned = true;
        gameComponent.BlacklistedForHaulHelper = true;
        gameComponent.Standing = Standing.Blacklisted;
    }

    /// <summary>
    /// Records <paramref name="pawn"/>, a haul helper killed by the colony or lost in its custody,
    /// as one making amends charges for, and keeps the colony blacklisted until it pays.
    /// </summary>
    internal static void Notify_Lost(Pawn pawn)
    {
        var gameComponent = RealisticOrbitalTradeGameComponent.Current;
        _ = gameComponent.ArrestedHaulHelpers.Remove(pawn);
        gameComponent.LostHaulHelpers.Add(new LostHaulHelper(pawn));
        Blacklist(gameComponent);
    }

    /// <summary>
    /// Records <paramref name="pawn"/>, an arrested haul helper that <paramref name="died"/> in the
    /// colony's custody or was recruited, enslaved or sold, as lost, and tells the player that
    /// making amends charges for it.
    /// </summary>
    internal static void Notify_PrisonerLost(Pawn pawn, bool died)
    {
        Notify_Lost(pawn);
        Find.LetterStack.ReceiveLetter(
            (
                died
                    ? "RealisticOrbitalTrade.ArrestedHaulHelperDiedLetterLabel"
                    : "RealisticOrbitalTrade.ArrestedHaulHelperKeptLetterLabel"
            ).Translate(),
            (
                died
                    ? "RealisticOrbitalTrade.ArrestedHaulHelperDiedLetterText"
                    : "RealisticOrbitalTrade.ArrestedHaulHelperKeptLetterText"
            ).Translate(pawn.Named("PAWN")),
            LetterDefOf.NegativeEvent,
            pawn
        );
    }

    /// <summary>
    /// Counts <paramref name="pawn"/>, an arrested haul helper who escaped, as returned to the guild,
    /// freeing them and no longer requiring them for making amends.
    /// </summary>
    internal static void Notify_PrisonerEscaped(Pawn pawn)
    {
        if (RealisticOrbitalTradeGameComponent.Current.ArrestedHaulHelpers.Remove(pawn))
        {
            pawn.guest?.SetGuestStatus(null);
        }
    }

    /// <summary>
    /// Whether giving <paramref name="pawn"/> <paramref name="newFaction"/> takes an arrested haul
    /// helper out of the guild for good (recruited, enslaved or sold).
    /// </summary>
    internal static bool IsKeptFromGuild(Pawn pawn, Faction? newFaction) =>
        IsHaulHelper(pawn)
        && newFaction?.def != HaulHelperDefOf.ROT_OrbitalTradersGuild
        && RealisticOrbitalTradeGameComponent.Current.ArrestedHaulHelpers.Contains(pawn);

    /// <summary>
    /// The arrested haul helpers still held prisoner by the colony, which making amends requires
    /// returning.
    /// </summary>
    internal static List<Pawn> PrisonersToReturn() =>
        [
            .. RealisticOrbitalTradeGameComponent.Current.ArrestedHaulHelpers.Where(pawn =>
                pawn is { Dead: false, Destroyed: false } && pawn.IsPrisonerOfColony
            ),
        ];
}
