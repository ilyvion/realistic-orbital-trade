using RealisticOrbitalTrade.Comps;
using RimWorld.Planet;
using Verse.AI;
using Verse.AI.Group;

namespace RealisticOrbitalTrade.HaulHelpers;

internal static class HaulHelperUtility
{
    private const int GenerationAttempts = 10;
    private const int SpawnRadius = 4;

    internal static bool IsHaulHelper(Pawn? pawn) =>
        pawn?.Faction?.def == HaulHelperDefOf.ROT_OrbitalTradersGuild;

    internal static LordJob_HaulHelpers? LordJobOf(Pawn pawn) =>
        pawn.GetLord()?.LordJob as LordJob_HaulHelpers;

    /// <summary>
    /// Whether <paramref name="pawn"/>, a haul helper of <paramref name="tradeAgreement"/>, is still
    /// working on the map of <paramref name="shuttle"/> and able to walk aboard it.
    /// </summary>
    internal static bool CanBoard(Pawn? pawn, TradeAgreement tradeAgreement, Thing shuttle) =>
        pawn is { Spawned: true, Dead: false, Downed: false }
        && pawn.Map == shuttle.Map
        && !pawn.IsPrisoner
        && LordJobOf(pawn)?.tradeAgreement == tradeAgreement
        && pawn.CanReach(shuttle, PathEndMode.Touch, Danger.Deadly);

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
    /// Brings <paramref name="tradeAgreement"/>'s haul helpers down next to
    /// <paramref name="shuttle"/> and sets them to work loading the trade's shuttles.
    /// </summary>
    internal static void Deploy(TradeAgreement tradeAgreement, Thing shuttle)
    {
        tradeAgreement.haulHelpersDeployed = true;
        if (tradeAgreement.haulHelperCount <= 0)
        {
            return;
        }

        var map = shuttle.Map;
        var faction = CreateFaction();
        List<Pawn> pawns = [];
        for (var i = 0; i < tradeAgreement.haulHelperCount; i++)
        {
            var pawn = GenerateHaulHelper(faction);
            if (
                !CellFinder.TryFindRandomCellNear(
                    shuttle.Position,
                    map,
                    SpawnRadius,
                    cell => cell.Standable(map) && !cell.Fogged(map),
                    out var cell
                )
            )
            {
                cell = shuttle.Position;
            }
            _ = GenSpawn.Spawn(pawn, cell, map);
            pawns.Add(pawn);
        }

        tradeAgreement.haulHelpers.AddRange(pawns);
        // The lord owns its job.
#pragma warning disable CA2000
        _ = LordMaker.MakeNewLord(faction, new LordJob_HaulHelpers(tradeAgreement), map, pawns);
#pragma warning restore CA2000

        Messages.Message(
            "RealisticOrbitalTrade.HaulHelpersArrived".Translate(pawns.Count),
            new LookTargets(pawns),
            MessageTypeDefOf.PositiveEvent
        );
    }

    private static Faction CreateFaction()
    {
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
        faction.temporary = true;
        Find.FactionManager.Add(faction);
        return faction;
    }

    private static Pawn GenerateHaulHelper(Faction faction)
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
        gameComponent.HaulHelpersBanned = true;
        gameComponent.BlacklistedForHaulHelper = true;
        gameComponent.Standing = Standing.Blacklisted;
        if (arrested && !gameComponent.ArrestedHaulHelpers.Contains(pawn))
        {
            gameComponent.ArrestedHaulHelpers.Add(pawn);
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

    /// <summary>
    /// The arrested haul helpers still held prisoner on <paramref name="map"/>, which making amends
    /// requires returning.
    /// </summary>
    internal static List<Pawn> PrisonersToReturn(Map map) =>
        [
            .. RealisticOrbitalTradeGameComponent.Current.ArrestedHaulHelpers.Where(pawn =>
                pawn is { Dead: false, Destroyed: false }
                && pawn.IsPrisonerOfColony
                && pawn.MapHeld == map
            ),
        ];
}
