using RealisticOrbitalTrade.Comps;
using Verse.AI;

namespace RealisticOrbitalTrade.HaulHelpers;

/// <summary>Loads a haul helper's trade shuttles, the same way colonists do.</summary>
internal class JobGiver_HaulTradeGoods : ThinkNode_JobGiver
{
    protected override Job? TryGiveJob(Pawn pawn)
    {
        if (HaulHelperUtility.LordJobOf(pawn)?.tradeAgreement is not { } tradeAgreement)
        {
            return null;
        }

        var worker = (WorkGiver_HaulMultipleToTransporter)
            HaulHelperDefOf.ROT_HaulMultipleToTransporter.Worker;
        foreach (var ship in tradeAgreement.ToTraderTransportShips)
        {
            if (
                ship.shipThing is not { Spawned: true } shuttle
                || shuttle.Map != pawn.Map
                || shuttle.TryGetComp<CompTradeShuttle>() is not { cancelled: false }
            )
            {
                continue;
            }
            if (worker.HasJobOnThing(pawn, shuttle))
            {
                return worker.JobOnThing(pawn, shuttle);
            }
        }
        return null;
    }
}

/// <summary>
/// Has a haul helper board the nearest of its trade's shuttles once they're all loaded.
/// </summary>
internal class JobGiver_BoardTradeShuttle : ThinkNode_JobGiver
{
    protected override Job? TryGiveJob(Pawn pawn)
    {
        if (
            HaulHelperUtility.LordJobOf(pawn)?.tradeAgreement is not { } tradeAgreement
            || !HaulHelperUtility.CargoLoaded(tradeAgreement)
        )
        {
            return null;
        }

        var shuttle = tradeAgreement
            .ToTraderTransportShips.Select(ship => ship.shipThing)
            .Where(thing =>
                thing is { Spawned: true }
                && thing.Map == pawn.Map
                && pawn.CanReach(thing, PathEndMode.Touch, Danger.Deadly)
            )
            .OrderBy(thing => thing.Position.DistanceToSquared(pawn.Position))
            .FirstOrDefault();
        return shuttle == null
            ? null
            : JobMaker.MakeJob(HaulHelperDefOf.ROT_BoardTradeShuttle, shuttle);
    }
}

/// <summary>
/// Has a haul helper board the nearest of the shuttles its trade left on the map once the trade
/// no longer needs it.
/// </summary>
internal class JobGiver_BoardTradeShuttleToLeave : ThinkNode_JobGiver
{
    protected override Job? TryGiveJob(Pawn pawn)
    {
        var shuttle = HaulHelperUtility
            .LordJobOf(pawn)
            ?.ShuttlesLeftToBoard.Where(thing =>
                pawn.CanReach(thing, PathEndMode.Touch, Danger.Deadly)
            )
            .OrderBy(thing => thing.Position.DistanceToSquared(pawn.Position))
            .FirstOrDefault();
        return shuttle == null
            ? null
            : JobMaker.MakeJob(HaulHelperDefOf.ROT_BoardTradeShuttle, shuttle);
    }
}

internal class JobDriver_BoardTradeShuttle : JobDriver
{
    public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

    protected override IEnumerable<Toil> MakeNewToils()
    {
        _ = this.FailOnDespawnedOrNull(TargetIndex.A);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return new Toil
        {
            initAction = () => HaulHelperUtility.Board(pawn),
            defaultCompleteMode = ToilCompleteMode.Instant,
        };
    }
}
