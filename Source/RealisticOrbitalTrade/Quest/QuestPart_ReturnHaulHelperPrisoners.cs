namespace RealisticOrbitalTrade.Quests;

/// <summary>
/// Frees the arrested haul helpers loaded onto the amends shuttle as it takes off, handing them back
/// to the orbital traders' guild.
/// </summary>
internal class QuestPart_ReturnHaulHelperPrisoners : QuestPart
{
    public string? inSignal;
    public Thing? shuttle;

    public override void Notify_QuestSignalReceived(Signal signal)
    {
        base.Notify_QuestSignalReceived(signal);
        if (signal.tag != inSignal || shuttle?.TryGetComp<CompTransporter>() is not { } transporter)
        {
            return;
        }

        var arrested = RealisticOrbitalTradeGameComponent.Current.ArrestedHaulHelpers;
        foreach (var pawn in transporter.innerContainer.OfType<Pawn>().ToList())
        {
            if (arrested.Remove(pawn))
            {
                pawn.guest?.SetGuestStatus(null);
            }
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref inSignal, "inSignal");
        Scribe_References.Look(ref shuttle, "shuttle");
    }

    public override void Cleanup()
    {
        base.Cleanup();
        shuttle = null;
    }
}

internal static class QuestGen_ReturnHaulHelperPrisoners
{
    public static QuestPart_ReturnHaulHelperPrisoners ReturnHaulHelperPrisoners(
        this Quest quest,
        Thing shuttle,
        string inSignal
    )
    {
        QuestPart_ReturnHaulHelperPrisoners questPart = new()
        {
            inSignal = inSignal,
            shuttle = shuttle,
        };
        quest.AddPart(questPart);
        return questPart;
    }
}
