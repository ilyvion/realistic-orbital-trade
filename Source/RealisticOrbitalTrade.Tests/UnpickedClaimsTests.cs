using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// What a hauling job claimed and never picked up gets its trade protection back when the job ends.
[TestFixture(TestType.MainMenu)]
internal sealed class UnpickedClaimsTests
{
    private static int _nextThingId;

    private static Thing NewThing(int stackCount) =>
        new()
        {
            def = RimWorld.ThingDefOf.Steel,
            stackCount = stackCount,
            thingIDNumber = _nextThingId++,
        };

    private static int CountFor(List<(Thing thing, int count)> claims, Thing thing) =>
        claims.Where(claim => claim.thing == thing).Sum(claim => claim.count);

    [Test]
    public static void CoversTheTargetEveryQueuedPickupAndMassShortfalls()
    {
        var target = NewThing(75);
        var queued = NewThing(75);
        var topper = NewThing(75);

        var claims = JobDriver_HaulMultipleToTransporter.UnpickedClaims(
            target,
            30,
            [queued, topper],
            [40, 20],
            new Dictionary<Thing, int> { [topper] = 5 },
            _ => false
        );

        Expect.AreEqual(3, claims.Count);
        Expect.AreEqual(30, CountFor(claims, target));
        Expect.AreEqual(40, CountFor(claims, queued));
        Expect.AreEqual(25, CountFor(claims, topper));
    }

    [Test]
    public static void LeavesOutWhatThePawnAlreadyHolds()
    {
        var carried = NewThing(50);
        var queued = NewThing(75);

        var claims = JobDriver_HaulMultipleToTransporter.UnpickedClaims(
            carried,
            50,
            [queued],
            [40],
            new Dictionary<Thing, int>(),
            thing => thing == carried
        );

        Expect.AreEqual(1, claims.Count);
        Expect.AreEqual(40, CountFor(claims, queued));
    }

    [Test]
    public static void ANormallyFinishedJobHasNoClaimsLeft()
    {
        var claims = JobDriver_HaulMultipleToTransporter.UnpickedClaims(
            null,
            0,
            [],
            [],
            new Dictionary<Thing, int>(),
            _ => false
        );

        Expect.AreEqual(0, claims.Count);
    }
}
