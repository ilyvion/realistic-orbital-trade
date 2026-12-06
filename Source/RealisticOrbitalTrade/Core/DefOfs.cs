namespace RealisticOrbitalTrade;

#pragma warning disable CS8618,CS0649
[DefOf]
internal static class QuestScriptDefOf
{
    public static QuestScriptDef ROT_TradeShipTransportShip;
    public static QuestScriptDef ROT_TradeShipMakeAmends;

    static QuestScriptDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(QuestScriptDefOf));
    }
}

[DefOf]
internal static class ThingDefOf
{
    public static ThingDef ROT_TradeShuttle;
    public static ThingDef ROT_ExplosiveRiggedTradeShuttle;
    public static ThingDef ROT_ExplosiveRiggedAmendmentTradeShuttle;

    static ThingDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(ThingDefOf));
    }
}

[DefOf]
internal static class ShipJobDefOf
{
    public static ShipJobDef ROT_CancelLoad;
    public static ShipJobDef ROT_WaitForHaulHelpers;

    static ShipJobDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(ShipJobDefOf));
    }
}

[DefOf]
internal static class JobDefOf
{
    public static JobDef ROT_RenegotiateTrade;
    public static JobDef ROT_RegisterAsNegotiator;
    public static JobDef ROT_BuyMoreTime;
    public static JobDef ROT_HaulMultipleToTransporter;

    static JobDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(JobDefOf));
    }
}

[DefOf]
internal static class HaulHelperDefOf
{
    public static ThingDef ROT_HaulHelper;
    public static FactionDef ROT_OrbitalTradersGuild;
    public static PawnKindDef ROT_HaulHelperPawn;
    public static Verse.AI.DutyDef ROT_HaulTradeGoods;
    public static Verse.AI.DutyDef ROT_BoardTradeShuttleToLeave;
    public static JobDef ROT_BoardTradeShuttle;
    public static WorkGiverDef ROT_HaulMultipleToTransporter;

    static HaulHelperDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(HaulHelperDefOf));
    }
}
#pragma warning restore CS8618,CS0649
