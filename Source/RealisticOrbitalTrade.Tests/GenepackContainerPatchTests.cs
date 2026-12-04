using DevTools.Testing;
using RealisticOrbitalTrade.Patch;

namespace RealisticOrbitalTrade.Tests;

[TestFixture(TestType.Playing)]
[LoadIfModsActive("ludeon.rimworld.biotech")]
internal sealed class GenepackContainerPatchTests
{
    private static readonly AccessTools.FieldRef<ListerThings, List<IHaulSource>> HaulSourcesRef =
        AccessTools.FieldRefAccess<ListerThings, List<IHaulSource>>("haulSources");

    private static Thing SpawnGenebank(Map map) => SpawnGenebank(map, new IntVec3(6, 0, 6));

    private static Thing SpawnGenebank(Map map, IntVec3 offsetFromCenter)
    {
        var cell = CellFinder.RandomClosewalkCellNear(map.Center + offsetFromCenter, map, 10);
        return GenSpawn.Spawn(
            ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("GeneBank")),
            cell,
            map
        );
    }

    // Playing fixtures share one map, so a leftover genepack would reach later tests.
    [TearDown]
    public static void ExpectNoGenepacksLeftOnTheMap() =>
        Expect.IsEmpty(
            Find.CurrentMap.listerThings.ThingsOfDef(RimWorld.ThingDefOf.Genepack),
            "genepacks left on the map"
        );

    [Test]
    public static void SpawningRegistersTheHaulSourceOnceAndDespawningUnregistersIt()
    {
        var map = Find.CurrentMap;
        var genebank = SpawnGenebank(map);
        try
        {
            var comp = genebank.TryGetComp<CompGenepackContainer>();
            Expect.IsTrue(GenepackContainerHaulSourceRegistry.IsRegistered(comp));
            Expect.IsTrue(
                GenepackContainerHaulSourceRegistry.TryGetHaulSource(comp, out var source)
            );
            Expect.AreEqual(1, HaulSourcesRef(map.listerThings).Count(s => s == source));

            var cell = genebank.Position;
            genebank.DeSpawn();
            Expect.AreEqual(0, HaulSourcesRef(map.listerThings).Count(s => s == source));

            _ = GenSpawn.Spawn(genebank, cell, map);
            Expect.AreEqual(1, HaulSourcesRef(map.listerThings).Count(s => s == source));
            Expect.IsTrue(
                GenepackContainerHaulSourceRegistry.TryGetHaulSource(comp, out var again)
            );
            Expect.AreEqual(source, again);
        }
        finally
        {
            genebank.Destroy();
        }
    }

    // A gravship launch despawns buildings with WillReplace, which leaves the genepacks inside.
    [Test]
    public static void AFilledContainerKeepsItsHaulSourceWhileDespawnedForReplacement()
    {
        var map = Find.CurrentMap;
        var genebank = SpawnGenebank(map);
        var genepack = ThingMaker.MakeThing(RimWorld.ThingDefOf.Genepack);
        try
        {
            var comp = genebank.TryGetComp<CompGenepackContainer>();
            Expect.IsTrue(comp.innerContainer.TryAdd(genepack));
            Expect.IsTrue(
                GenepackContainerHaulSourceRegistry.TryGetHaulSource(comp, out var source)
            );

            var cell = genebank.Position;
            genebank.DeSpawn(DestroyMode.WillReplace);

            Expect.IsTrue(comp.innerContainer.Contains(genepack));
            Expect.AreEqual(0, HaulSourcesRef(map.listerThings).Count(s => s == source));
            Expect.AreEqual(
                0,
                map.haulDestinationManager.AllHaulSourcesListForReading.Count(s => s == source)
            );
            Expect.IsTrue(GenepackContainerHaulSourceRegistry.IsRegistered(comp));
            Expect.IsTrue(
                GenepackContainerHaulSourceRegistry.TryGetHaulSource(comp, out var whileDespawned)
            );
            Expect.IsTrue(ReferenceEquals(source, whileDespawned));

            _ = GenSpawn.Spawn(genebank, cell, map);

            Expect.IsTrue(comp.innerContainer.Contains(genepack));
            Expect.IsTrue(
                GenepackContainerHaulSourceRegistry.TryGetHaulSource(comp, out var afterRespawn)
            );
            Expect.IsTrue(ReferenceEquals(source, afterRespawn));
            Expect.AreEqual(1, HaulSourcesRef(map.listerThings).Count(s => s == source));
            Expect.AreEqual(
                1,
                map.haulDestinationManager.AllHaulSourcesListForReading.Count(s => s == source)
            );
        }
        finally
        {
            // Destroying a genebank drops its genepacks on the map.
            genepack.Destroy();
            genebank.Destroy();
        }
    }

    [Test]
    public static void EachContainerHasItsOwnHaulSource()
    {
        var map = Find.CurrentMap;
        var first = SpawnGenebank(map);
        // Far enough from the first that the two can't overlap.
        var second = SpawnGenebank(map, new IntVec3(-20, 0, -20));
        try
        {
            var firstComp = first.TryGetComp<CompGenepackContainer>();
            var secondComp = second.TryGetComp<CompGenepackContainer>();
            Expect.IsTrue(
                GenepackContainerHaulSourceRegistry.TryGetHaulSource(firstComp, out var firstSource)
            );
            Expect.IsTrue(
                GenepackContainerHaulSourceRegistry.TryGetHaulSource(
                    secondComp,
                    out var secondSource
                )
            );
            Expect.IsFalse(ReferenceEquals(firstSource, secondSource));
            Expect.IsTrue(
                ReferenceEquals(
                    firstComp.GetDirectlyHeldThings(),
                    firstSource!.GetDirectlyHeldThings()
                )
            );
            Expect.IsTrue(
                ReferenceEquals(
                    secondComp.GetDirectlyHeldThings(),
                    secondSource!.GetDirectlyHeldThings()
                )
            );
        }
        finally
        {
            first.Destroy();
            second.Destroy();
        }
    }

#if v1_7_OR_GREATER
    // On CoreCLR the JIT can inline these small patched methods into their callers, so the
    // patches are checked through vanilla callers instead of being called directly.
    [Test]
    public static void VanillaCallersSeeAGenepackInAGenebankAsHaulableAndStored()
    {
        var map = Find.CurrentMap;
        var genebank = SpawnGenebank(map);
        var genepack = ThingMaker.MakeThing(RimWorld.ThingDefOf.Genepack);
        try
        {
            Expect.IsTrue(
                genebank.TryGetComp<CompGenepackContainer>().innerContainer.TryAdd(genepack)
            );

            Expect.AreEqual(
                genepack,
                GenClosest.ClosestThing_Global(genebank.Position, new List<Thing> { genepack })
            );
            Expect.IsTrue(genepack.IsInAnyStorage());
        }
        finally
        {
            // Destroying a genebank drops its genepacks on the map.
            genepack.Destroy();
            genebank.Destroy();
        }
    }
#endif

    [Test]
    public static void UnregisteringAContainerThatWasNeverRegisteredDoesNothing()
    {
        var comp = new CompGenepackContainer();
        GenepackContainerHaulSourceRegistry.Unregister(comp, Find.CurrentMap);
        Expect.IsFalse(GenepackContainerHaulSourceRegistry.IsRegistered(comp));
    }

    [Test]
    public static void RemainingCountIsRequiredMinusLoadedButNeverNegative()
    {
        Expect.AreEqual(
            7,
            Rimworld_CompShuttle_CompInspectStringExtra_RemainingAmounts.RemainingCount(10, 3)
        );
        Expect.AreEqual(
            0,
            Rimworld_CompShuttle_CompInspectStringExtra_RemainingAmounts.RemainingCount(10, 10)
        );
        Expect.AreEqual(
            0,
            Rimworld_CompShuttle_CompInspectStringExtra_RemainingAmounts.RemainingCount(10, 15)
        );
    }
}
