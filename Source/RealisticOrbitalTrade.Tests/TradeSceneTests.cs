using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// What a trade scene leaves behind for the next test on the shared world and map.
[TestFixture(TestType.Playing)]
internal sealed class TradeSceneTests
{
    // An autosave that's due when a scene ends runs during the next test, and saving the shared
    // test world logs warnings that fail it.
    [Test]
    public static void DisposingLeavesNoAutosaveDue()
    {
        using (new TradeScene(Find.CurrentMap))
        {
            Find.Autosaver.ticksSinceSave = GenDate.TicksPerDay;
        }

        Expect.AreEqual(
            0,
            Find.Autosaver.ticksSinceSave,
            "The ticks run during a scene still count towards the next autosave"
        );
    }
}
