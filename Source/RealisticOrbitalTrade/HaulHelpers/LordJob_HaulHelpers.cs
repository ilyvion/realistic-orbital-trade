using Verse.AI;
using Verse.AI.Group;

namespace RealisticOrbitalTrade.HaulHelpers;

/// <summary>
/// Haul helpers load their trade's shuttles until the trade no longer needs them, then board one
/// of the trade's shuttles still on the map, or walk off the map if none is left. Downed helpers
/// stay in the lord so they still leave once they can.
/// </summary>
internal class LordJob_HaulHelpers : LordJob
{
    private const int TradeOverCheckInterval = 250;
    private const int ShuttlesGoneCheckInterval = 60;

    public TradeAgreement? tradeAgreement;

    /// <summary>
    /// The trade's shuttles on the map, for the helpers to board. Taken from the trade agreement
    /// when the trade stops needing the helpers and whenever the game is saved before then, since
    /// an ended agreement isn't saved.
    /// </summary>
    public List<Thing> shuttlesToBoard = [];

    public LordJob_HaulHelpers() { }

    public LordJob_HaulHelpers(TradeAgreement tradeAgreement)
    {
        this.tradeAgreement = tradeAgreement;
    }

    /// <summary>
    /// Haul helpers who lose a crewmate still board their shuttle instead of fleeing off the map.
    /// </summary>
    public override bool AddFleeToil => false;

    internal bool TradeOver => IsTradeOver(tradeAgreement);

    /// <summary>
    /// Whether <paramref name="tradeAgreement"/> has ended, or every one of its to-trader shuttles
    /// has left or been cancelled.
    /// </summary>
    internal static bool IsTradeOver(TradeAgreement? tradeAgreement) =>
        tradeAgreement == null
        || !RealisticOrbitalTradeGameComponent.Current.ActiveTradeAgreements.Contains(
            tradeAgreement
        )
        || tradeAgreement.ToTraderShuttlesDeparted
        || !tradeAgreement.ToTraderTransportShips.Any(ship =>
            ship.shipThing?.TryGetComp<Comps.CompTradeShuttle>() is { cancelled: false }
        );

    /// <summary>The shuttles the helpers are to board that are still on their map.</summary>
    internal IEnumerable<Thing> ShuttlesLeftToBoard =>
        shuttlesToBoard.Where(shuttle => shuttle is { Spawned: true } && shuttle.Map == Map);

    /// <summary>Whether the helpers are to leave the map aboard <paramref name="shuttle"/>.</summary>
    internal bool LeavesAboard(Thing shuttle) =>
        ShuttlesLeftToBoard.Contains(shuttle)
        || (
            lord.CurLordToil is LordToil_HaulTradeGoods
            && tradeAgreement?.ToTraderTransportShips.Any(ship => ship.shipThing == shuttle) == true
        );

    private void RememberTradeShuttles()
    {
        if (tradeAgreement == null)
        {
            return;
        }
        shuttlesToBoard =
        [
            .. tradeAgreement
                .ToTraderTransportShips.Select(ship => ship.shipThing)
                .Where(shuttle => shuttle is { Spawned: true } && shuttle.Map == Map),
        ];
    }

    // The state graph owns its toils.
#pragma warning disable CA2000
    public override StateGraph CreateGraph()
    {
        StateGraph graph = new();

        LordToil_HaulTradeGoods haul = new();
        graph.AddToil(haul);

        LordToil_BoardTradeShuttle board = new();
        graph.AddToil(board);

        LordToil_ExitMap exit = new(LocomotionUrgency.Walk, false);
        graph.AddToil(exit);

        Transition tradeOver = new(haul, board);
        tradeOver.AddTrigger(new Trigger_TickCondition(() => TradeOver, TradeOverCheckInterval));
        tradeOver.AddPreAction(
            new TransitionAction_Custom(() =>
            {
                foreach (var pawn in lord.ownedPawns)
                {
                    HaulHelperUtility.DropEverything(pawn);
                }
                RememberTradeShuttles();
            })
        );
        graph.AddTransition(tradeOver);

        Transition shuttlesGone = new(board, exit);
        shuttlesGone.AddTrigger(
            new Trigger_TickCondition(() => !ShuttlesLeftToBoard.Any(), ShuttlesGoneCheckInterval)
        );
        graph.AddTransition(shuttlesGone);

        return graph;
    }
#pragma warning restore CA2000

    public override bool ShouldRemovePawn(Pawn p, PawnLostCondition reason) =>
        reason != PawnLostCondition.Incapped;

    public override void ExposeData()
    {
        RealisticOrbitalTradeGameComponent.LookTradeAgreementReference(
            ref tradeAgreement,
            "tradeAgreement"
        );
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            if (lord.CurLordToil is LordToil_HaulTradeGoods)
            {
                RememberTradeShuttles();
            }
            _ = shuttlesToBoard.RemoveAll(shuttle => shuttle is not { Spawned: true });
        }
        Scribe_Collections.Look(ref shuttlesToBoard, "shuttlesToBoard", LookMode.Reference);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            shuttlesToBoard ??= [];
            _ = shuttlesToBoard.RemoveAll(shuttle => shuttle == null);
        }
    }
}

internal class LordToil_HaulTradeGoods : LordToil
{
    public override void UpdateAllDuties()
    {
        var shuttle = (lord.LordJob as LordJob_HaulHelpers)
            ?.tradeAgreement
            ?.toTraderTransportShip
            ?.shipThing;
        foreach (var pawn in lord.ownedPawns)
        {
            pawn.mindState.duty = new PawnDuty(
                HaulHelperDefOf.ROT_HaulTradeGoods,
                shuttle is { Spawned: true } ? new LocalTargetInfo(shuttle) : pawn.Position
            );
        }
    }
}

internal class LordToil_BoardTradeShuttle : LordToil
{
    public override void UpdateAllDuties()
    {
        foreach (var pawn in lord.ownedPawns)
        {
            pawn.mindState.duty = new PawnDuty(HaulHelperDefOf.ROT_BoardTradeShuttleToLeave);
        }
    }
}
