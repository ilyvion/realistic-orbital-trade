namespace RealisticOrbitalTrade;

/// <summary>
/// The hit points a sold item whose condition affects its price had when it was sold, which are
/// the hit points of the required-cargo entry it was sold under. For a minified thing, they are its
/// inner thing's.
/// </summary>
internal sealed class SoldCondition : IExposable
{
    internal Thing thing = null!;
    internal int hitPoints;

    public SoldCondition() { }

    internal SoldCondition(Thing thing, int hitPoints)
    {
        this.thing = thing;
        this.hitPoints = hitPoints;
    }

    public void ExposeData()
    {
        Scribe_References.Look(ref thing, "thing");
        Scribe_Values.Look(ref hitPoints, "hitPoints");
    }
}
