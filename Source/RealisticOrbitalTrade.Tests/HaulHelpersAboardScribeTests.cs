using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using RimWorld.Planet;

namespace RealisticOrbitalTrade.Tests;

// Haul helpers wait aboard their trade shuttle until they step out, so a save made in between
// has to keep them.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelpersAboardScribeTests
{
    private sealed class CompTradeShuttleHarness : IExposable
    {
        public readonly CompTradeShuttle Comp = new();

        public void ExposeData() => Comp.PostExposeData();
    }

    private const int HelperSeed = 1;

    // The round trip saves only the comp, not the world's ideoligions the pawn refers to.
    [Test]
    [WarningsAllowed(
        @"Object with load ID Ideo_\d+ is referenced",
        @"Could not resolve reference to object with loadID Ideo_\d+",
        "did not have an ideo set; assigning fallback ideo"
    )]
    public static void HaulHelpersAboardSurviveSaveLoad()
    {
        // Loading an addicted pawn while playing, as this bare round trip does, logs an error a
        // real game load doesn't: Need_Food reads hediff stages before they know their pawn.
        Rand.PushState(HelperSeed);
        Pawn helper;
        try
        {
            helper = PawnGenerator.GeneratePawn(
                new PawnGenerationRequest(
                    PawnKindDefOf.Colonist,
                    faction: null,
                    allowAddictions: false
                )
            );
        }
        finally
        {
            Rand.PopState();
        }
        var saveHarness = new CompTradeShuttleHarness();
        saveHarness.Comp.haulHelpersAboard.Add(helper);
        var loadHarness = new CompTradeShuttleHarness();

        try
        {
            ScribeRoundTrip.Run(saveHarness, loadHarness);

            Expect.AreEqual(
                1,
                loadHarness.Comp.haulHelpersAboard.Count,
                "The haul helpers aboard were lost on load"
            );
            Expect.AreEqual(
                helper.ThingID,
                loadHarness.Comp.haulHelpersAboard.FirstOrDefault()?.ThingID,
                "A different pawn was aboard after loading"
            );
        }
        finally
        {
            Find.WorldPawns.PassToWorld(helper, PawnDiscardDecideMode.Discard);
            foreach (var loaded in loadHarness.Comp.haulHelpersAboard)
            {
                Find.WorldPawns.PassToWorld(loaded, PawnDiscardDecideMode.Discard);
            }
        }
    }
}
