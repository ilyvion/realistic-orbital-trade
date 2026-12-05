using Verse.AI;
using Verse.AI.Group;

namespace RealisticOrbitalTrade.HaulHelpers;

/// <summary>
/// Haul helpers load their trade's shuttles until the trade no longer needs them, then walk off
/// the map. Downed helpers stay in the lord so they still leave once they can.
/// </summary>
internal class LordJob_HaulHelpers : LordJob
{
    private const int TradeOverCheckInterval = 250;

    public TradeAgreement? tradeAgreement;

    public LordJob_HaulHelpers() { }

    public LordJob_HaulHelpers(TradeAgreement tradeAgreement)
    {
        this.tradeAgreement = tradeAgreement;
    }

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

    // The state graph owns its toils.
#pragma warning disable CA2000
    public override StateGraph CreateGraph()
    {
        StateGraph graph = new();

        LordToil_HaulTradeGoods haul = new();
        graph.AddToil(haul);

        LordToil_ExitMap exit = new(LocomotionUrgency.Walk, false);
        graph.AddToil(exit);

        Transition leave = new(haul, exit);
        leave.AddTrigger(new Trigger_TickCondition(() => TradeOver, TradeOverCheckInterval));
        leave.AddPreAction(
            new TransitionAction_Custom(() =>
            {
                foreach (var pawn in lord.ownedPawns)
                {
                    HaulHelperUtility.DropEverything(pawn);
                }
            })
        );
        graph.AddTransition(leave);

        return graph;
    }
#pragma warning restore CA2000

    public override bool ShouldRemovePawn(Pawn p, PawnLostCondition reason) =>
        reason != PawnLostCondition.Incapped;

    public override void ExposeData() =>
        Scribe_References.Look(ref tradeAgreement, "tradeAgreement");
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
