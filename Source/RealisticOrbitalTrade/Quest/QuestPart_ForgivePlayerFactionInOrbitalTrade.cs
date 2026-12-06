using RimWorld.QuestGen;

namespace RealisticOrbitalTrade.Quests;

internal class QuestPart_ForgivePlayerFactionInOrbitalTrade : QuestPart
{
    public string? inSignal;

    /// <summary>How many of the oldest lost haul helpers the amends paid for.</summary>
    public int lostHaulHelpersPaidFor;

    public QuestPart_ForgivePlayerFactionInOrbitalTrade() { }

    public override void Notify_QuestSignalReceived(Signal signal)
    {
        base.Notify_QuestSignalReceived(signal);
        if (signal.tag == inSignal)
        {
            var gameComponent = RealisticOrbitalTradeGameComponent.Current;
            var lostHaulHelpers = gameComponent.LostHaulHelpers;
            lostHaulHelpers.RemoveRange(0, Math.Min(lostHaulHelpersPaidFor, lostHaulHelpers.Count));
            gameComponent.BlacklistedForShuttle = false;
            // Haul helpers lost after the amends were offered are still owed for.
            if (lostHaulHelpers.Count == 0)
            {
                gameComponent.Standing = Standing.Forgiven;
                gameComponent.BlacklistedForHaulHelper = false;
            }
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref inSignal, "inSignal");
        Scribe_Values.Look(ref lostHaulHelpersPaidFor, "lostHaulHelpersPaidFor", 0);
    }
}

internal static class QuestGen_ForgivePlayerFactionInOrbitalTrade
{
    public static QuestPart_ForgivePlayerFactionInOrbitalTrade ForgivePlayerFactionInOrbitalTrade(
        this Quest quest,
        int lostHaulHelpersPaidFor,
        string? inSignal = null
    )
    {
        QuestPart_ForgivePlayerFactionInOrbitalTrade questPart = new()
        {
            inSignal = inSignal ?? QuestGen.slate.Get<string>("inSignal"),
            lostHaulHelpersPaidFor = lostHaulHelpersPaidFor,
        };
        quest.AddPart(questPart);
        return questPart;
    }
}
