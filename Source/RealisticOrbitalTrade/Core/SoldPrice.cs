namespace RealisticOrbitalTrade;

/// <summary>
/// The silver per unit a sold item or pawn was sold for. For a minified thing, it's recorded on
/// the minified thing.
/// </summary>
internal sealed class SoldPrice : IExposable
{
    internal Thing thing = null!;
    internal float unitPrice;

    public SoldPrice() { }

    internal SoldPrice(Thing thing, float unitPrice)
    {
        this.thing = thing;
        this.unitPrice = unitPrice;
    }

    public void ExposeData()
    {
        Scribe_References.Look(ref thing, "thing");
        Scribe_Values.Look(ref unitPrice, "unitPrice");
    }
}
