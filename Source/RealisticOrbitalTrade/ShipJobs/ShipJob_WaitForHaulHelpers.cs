using RealisticOrbitalTrade.HaulHelpers;

namespace RealisticOrbitalTrade.ShipJobs;

/// <summary>
/// Keeps a trade shuttle on the ground until the haul helpers leaving aboard it have boarded.
/// </summary>
internal class ShipJob_WaitForHaulHelpers : ShipJob
{
    protected override bool ShouldEnd =>
        !transportShip.ShipExistsAndIsSpawned
        || !HaulHelperUtility.HaulHelpersStillToBoard(transportShip.shipThing);

    public override bool Interruptible => false;

    public override bool TryStart() => transportShip.ShipExistsAndIsSpawned && base.TryStart();

    public override string ShipThingExtraInspectString() =>
        "RealisticOrbitalTrade.WaitingForHaulHelpersInspectString".Translate();
}
