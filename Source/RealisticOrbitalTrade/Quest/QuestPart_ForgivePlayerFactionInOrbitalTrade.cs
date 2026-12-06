using RealisticOrbitalTrade.HaulHelpers;
using RimWorld.QuestGen;

namespace RealisticOrbitalTrade.Quests;

internal class QuestPart_ForgivePlayerFactionInOrbitalTrade : QuestPart
{
    public string? inSignal;

    /// <summary>How many of the oldest lost haul helpers the amends paid for.</summary>
    public int lostHaulHelpersPaidFor;

    /// <summary>Sent when the colony is forgiven.</summary>
    public string? outSignalForgiven;

    /// <summary>
    /// Sent when the colony stays blacklisted for haul helpers arrested or lost after the amends
    /// were offered.
    /// </summary>
    public string? outSignalStillBlacklisted;

    public QuestPart_ForgivePlayerFactionInOrbitalTrade() { }

    public override void Notify_QuestSignalReceived(Signal signal)
    {
        base.Notify_QuestSignalReceived(signal);
        if (signal.tag != inSignal)
        {
            return;
        }

        var gameComponent = RealisticOrbitalTradeGameComponent.Current;
        var lostHaulHelpers = gameComponent.LostHaulHelpers;
        lostHaulHelpers.RemoveRange(0, Math.Min(lostHaulHelpersPaidFor, lostHaulHelpers.Count));
        gameComponent.BlacklistedForShuttle = false;
        // The amends shuttles took every prisoner held when the amends were offered.
        if (lostHaulHelpers.Count > 0 || HaulHelperUtility.PrisonersToReturn().Count > 0)
        {
            SendSignal(outSignalStillBlacklisted);
            return;
        }
        gameComponent.Standing = Standing.Forgiven;
        gameComponent.BlacklistedForHaulHelper = false;
        SendSignal(outSignalForgiven);
    }

    private static void SendSignal(string? tag)
    {
        if (!tag.NullOrEmpty())
        {
            Find.SignalManager.SendSignal(new Signal(tag));
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref inSignal, "inSignal");
        Scribe_Values.Look(ref lostHaulHelpersPaidFor, "lostHaulHelpersPaidFor", 0);
        Scribe_Values.Look(ref outSignalForgiven, "outSignalForgiven");
        Scribe_Values.Look(ref outSignalStillBlacklisted, "outSignalStillBlacklisted");
    }
}

internal static class QuestGen_ForgivePlayerFactionInOrbitalTrade
{
    public static QuestPart_ForgivePlayerFactionInOrbitalTrade ForgivePlayerFactionInOrbitalTrade(
        this Quest quest,
        int lostHaulHelpersPaidFor,
        string? inSignal = null,
        string? outSignalForgiven = null,
        string? outSignalStillBlacklisted = null
    )
    {
        QuestPart_ForgivePlayerFactionInOrbitalTrade questPart = new()
        {
            inSignal = inSignal ?? QuestGen.slate.Get<string>("inSignal"),
            lostHaulHelpersPaidFor = lostHaulHelpersPaidFor,
            outSignalForgiven = outSignalForgiven,
            outSignalStillBlacklisted = outSignalStillBlacklisted,
        };
        quest.AddPart(questPart);
        return questPart;
    }
}
