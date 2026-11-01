using RealisticOrbitalTrade.Comps;
using Verse.AI;

namespace RealisticOrbitalTrade;

[HotSwappable]
internal class JobDriver_RenegotiateTrade : JobDriver
{
    private ThingWithComps Shuttle => (ThingWithComps)job.GetTarget(TargetIndex.A).Thing;
    private TradeAgreement? TradeAgreement => Shuttle.GetComp<CompTradeShuttle>()?.tradeAgreement;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        _ = this.FailOnDespawnedOrNull(TargetIndex.A);
        _ = this.FailOn(() => TradeAgreement is { NegotiatorAvailable: false });
        yield return Toils_Goto.Goto(TargetIndex.A, PathEndMode.Touch);

        var renegotiateTrade = ToilMaker.MakeToil("MakeNewToils");
        renegotiateTrade.initAction = () =>
        {
            var tradeAgreement = TradeAgreement;
            if (tradeAgreement == null)
            {
                RealisticOrbitalTradeMod.Instance.LogError(
                    "TradeAgreement is null in JobDriver_RenegotiateTrade. This is a bug, can't reopen the trade dialog."
                );
                return;
            }
            Utils.BeginRenegotiation(tradeAgreement);
            tradeAgreement.tradeShip.TryOpenComms(tradeAgreement.negotiator);
        };
        yield return renegotiateTrade;
    }
}
