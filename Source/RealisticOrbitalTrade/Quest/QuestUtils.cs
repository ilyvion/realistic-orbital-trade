using RimWorld.QuestGen;
using RWShipJobDefOf = RimWorld.ShipJobDefOf;

namespace RealisticOrbitalTrade.Quests;

internal class QuestUtils
{
    public static Thing SetupShuttle(
        string shuttleName,
        Slate slate,
        string questTag,
        out string signalshuttleSentSatisfied,
        out string signalshuttleKilled,
        bool isForAmends = false
    )
    {
        signalshuttleSentSatisfied = QuestGenUtility.HardcodedSignalWithQuestID(
            $"{shuttleName}.SentSatisfied"
        );
        signalshuttleKilled = QuestGenUtility.HardcodedSignalWithQuestID($"{shuttleName}.Killed");

        var shuttle = MakeTradeShuttle(isForAmends);
        slate.Set(shuttleName, shuttle);
        QuestUtility.AddQuestTag(ref shuttle.questTags, questTag);

        return shuttle;
    }

    /// <summary>The trader's shuttle, rigged with explosives unless the colony is in good standing.</summary>
    public static Thing MakeTradeShuttle(bool isForAmends = false) =>
        RealisticOrbitalTradeGameComponent.Current.Standing == Standing.Good
            ? ThingMaker.MakeThing(ThingDefOf.ROT_TradeShuttle)
        : !isForAmends ? ThingMaker.MakeThing(ThingDefOf.ROT_ExplosiveRiggedTradeShuttle)
        : ThingMaker.MakeThing(ThingDefOf.ROT_ExplosiveRiggedAmendmentTradeShuttle);

    public static int CheckTradeShipRequiresGraceTime(Quest quest, Slate slate, TradeShip tradeShip)
    {
        // Possible scenarios:
        // * TUD is [some_value], TUCC is -1 => No trade agreements made in grace period yet
        // * TUD is [some_value], TUCC is < [some_value] => Grace period has already been extended;
        //                                                  it can be extended again, but the comms
        //                                                  should close just as early.

        var originalTicksUntilDeparture = tradeShip.ticksUntilDeparture;
        var (newTicksUntilDeparture, newTicksUntilCommsClosed, tradeRequiresGraceTime) =
            ComputeGraceTime(
                originalTicksUntilDeparture,
                tradeShip.GetData().ticksUntilCommsClosed,
                Settings._minTicksUntilDepartureBeforeGraceTime,
                Settings._departureGraceTimeTicks,
                Constants.AdditionalTicksAfterDeparture
            );

        if (tradeRequiresGraceTime)
        {
            slate.Set("graceTimeTimeLeft", originalTicksUntilDeparture.ToStringTicksToPeriod());
            slate.Set(
                "graceTimeTimeMinimum",
                Settings._minTicksUntilDepartureBeforeGraceTime.ToStringTicksToPeriod()
            );
            slate.Set(
                "graceTimeTimeExtra",
                Settings._departureGraceTimeTicks.ToStringTicksToPeriod()
            );
            slate.Set(
                "graceTimeTimeTotal",
                (
                    originalTicksUntilDeparture + Settings._departureGraceTimeTicks
                ).ToStringTicksToPeriod()
            );
            _ = quest.Letter(
                LetterDefOf.NeutralEvent,
                text: "[graceTimeLetterText]",
                label: "[graceTimeLetterLabel]"
            );

            tradeShip.GetData().ticksUntilCommsClosed = newTicksUntilCommsClosed;
            tradeShip.ticksUntilDeparture = newTicksUntilDeparture;
        }

        return tradeShip.ticksUntilDeparture - Constants.AdditionalTicksAfterDeparture;
    }

    internal static (
        int newTicksUntilDeparture,
        int newTicksUntilCommsClosed,
        bool requiresGrace
    ) ComputeGraceTime(
        int ticksUntilDeparture,
        int ticksUntilCommsClosed,
        int minTicks,
        int graceTicks,
        int additionalTicks
    )
    {
        if (ticksUntilDeparture >= minTicks)
        {
            return (ticksUntilDeparture, ticksUntilCommsClosed, false);
        }

        var newTicksUntilCommsClosed =
            ticksUntilCommsClosed == -1 ? ticksUntilDeparture : ticksUntilCommsClosed;
        return (ticksUntilDeparture + graceTicks + additionalTicks, newTicksUntilCommsClosed, true);
    }

    public static void CancelTransportShip(Quest quest, TransportShip transportShip)
    {
        // Force, since any job still queued would otherwise run first: a queued wait keeps the shuttle
        // loading, and a queued take-off leaves with the goods.
        _ = quest.AddShipJob(transportShip, ShipJobDefOf.ROT_CancelLoad, ShipJobStartMode.Force);
        _ = quest.AddShipJob(transportShip, RWShipJobDefOf.Unload, ShipJobStartMode.Queue);
        _ = quest.AddShipJob(
            transportShip,
            ShipJobDefOf.ROT_WaitForHaulHelpers,
            ShipJobStartMode.Queue
        );
        _ = quest.AddShipJob(transportShip, RWShipJobDefOf.FlyAway, ShipJobStartMode.Queue);
    }

    public static IntVec3 FindLandingSpot(Map map) =>
        DropCellFinder.GetBestShuttleLandingSpot(map, null);
}

internal static class QuestUtilsExtensions
{
    public static void CancelTransportShip(this Quest quest, TransportShip transportShip) =>
        QuestUtils.CancelTransportShip(quest, transportShip);
}
