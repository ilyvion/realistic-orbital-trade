namespace RealisticOrbitalTrade.HaulHelpers;

/// <summary>
/// A haul helper the colony killed or kept from the orbital traders' guild, which making amends
/// charges for. The pawn's market value is taken when it's lost, since a dead pawn's isn't reliable.
/// </summary>
internal sealed class LostHaulHelper : IExposable
{
    public string name = "";
    public float marketValue;

    public LostHaulHelper() { }

    public LostHaulHelper(Pawn pawn)
    {
        name = pawn.LabelShort;
        marketValue = pawn.MarketValue;
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref name, "name", "");
        Scribe_Values.Look(ref marketValue, "marketValue");
    }
}
