using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

[TestFixture(TestType.MainMenu)]
internal sealed class ComputeHandCarryCountTests
{
    [Test]
    public static void NoShortfallCarriesJobCountAsPlanned()
    {
        var countToCarry = JobDriver_HaulMultipleToTransporter.ComputeHandCarryCount(
            jobCount: 27,
            carriedOverShortfall: 0,
            stackCount: 28,
            availableStackSpace: 75
        );

        Expect.AreEqual(27, countToCarry);
    }

    // Mirrors the reported bug: an earlier inventory pickup from this same stack came in 1 short
    // of its plan, leaving a 28-unit stack behind a 27-unit hand-carry plan - the topper absorbs
    // the shortfall so nothing is left on the map.
    [Test]
    public static void ShortfallIsAddedOnTopOfJobCount()
    {
        var countToCarry = JobDriver_HaulMultipleToTransporter.ComputeHandCarryCount(
            jobCount: 27,
            carriedOverShortfall: 1,
            stackCount: 28,
            availableStackSpace: 75
        );

        Expect.AreEqual(28, countToCarry);
    }

    // Carrying the shortfall forward must never exceed what's physically in the stack, same as
    // every other pickup in this job.
    [Test]
    public static void ResultIsStillClampedToStackCount()
    {
        var countToCarry = JobDriver_HaulMultipleToTransporter.ComputeHandCarryCount(
            jobCount: 17,
            carriedOverShortfall: 5,
            stackCount: 20,
            availableStackSpace: 75
        );

        Expect.AreEqual(20, countToCarry);
    }

    // A demand-limited topper (only part of the stack was ever needed) still only tops up by the
    // actual shortfall, not by however much extra stock happens to be sitting in the stack -
    // otherwise this would over-haul beyond what the trade agreement actually calls for.
    [Test]
    public static void DemandLimitedTopperOnlyGainsTheActualShortfall()
    {
        var countToCarry = JobDriver_HaulMultipleToTransporter.ComputeHandCarryCount(
            jobCount: 17,
            carriedOverShortfall: 1,
            stackCount: 28,
            availableStackSpace: 75
        );

        Expect.AreEqual(18, countToCarry);
    }

    // A hand-carry group planned up to the stack limit has no room for a carried-over shortfall:
    // the carry tracker holds one stack, so the extra unit stays in the source stack.
    [Test]
    public static void ShortfallBeyondRoomInHandStaysInTheStack()
    {
        var countToCarry = JobDriver_HaulMultipleToTransporter.ComputeHandCarryCount(
            jobCount: 75,
            carriedOverShortfall: 1,
            stackCount: 80,
            availableStackSpace: 75
        );

        Expect.AreEqual(75, countToCarry);
    }

    // Later items of a hand-carry group merge into what's already in hand, so they only get the
    // room that stack leaves.
    [Test]
    public static void ClampedToRoomLeftByWhatIsAlreadyCarried()
    {
        var countToCarry = JobDriver_HaulMultipleToTransporter.ComputeHandCarryCount(
            jobCount: 25,
            carriedOverShortfall: 0,
            stackCount: 25,
            availableStackSpace: 24
        );

        Expect.AreEqual(24, countToCarry);
    }

    // A pawn carrying more than it could pick up now (e.g. its carrying capacity dropped) has no
    // room at all, never a negative count to split off.
    [Test]
    public static void NoRoomInHandCarriesNothing()
    {
        var countToCarry = JobDriver_HaulMultipleToTransporter.ComputeHandCarryCount(
            jobCount: 10,
            carriedOverShortfall: 0,
            stackCount: 10,
            availableStackSpace: -3
        );

        Expect.AreEqual(0, countToCarry);
    }
}
