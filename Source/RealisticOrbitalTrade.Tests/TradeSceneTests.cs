using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// What a trade scene keeps out of a test, and what it leaves behind for the next test on the shared
// world and map.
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

    // A stranger who joins isn't one of the scene's colonists, so they would haul goods in this test
    // and every later one.
    [Test]
    public static IEnumerator QueuedIncidentsDontBringColonists()
    {
        var map = Find.CurrentMap;
        QueueStranger(map);
        using (var scene = new TradeScene(map))
        {
            var colonistsBefore = map.mapPawns.FreeColonistsSpawnedCount;
            yield return scene.TickFor(60);
            Expect.AreEqual(
                colonistsBefore,
                map.mapPawns.FreeColonistsSpawnedCount,
                "An incident queued before the scene brought a colonist"
            );

            QueueStranger(map);
            yield return scene.TickFor(60);
            Expect.AreEqual(
                colonistsBefore,
                map.mapPawns.FreeColonistsSpawnedCount,
                "An incident queued during the scene brought a colonist"
            );

            QueueStranger(map);
        }

        Expect.AreEqual(
            0,
            Find.Storyteller.incidentQueue.Count,
            "Disposing left an incident queued for the next test"
        );
    }

    // Forced, since the incident otherwise needs a colony that has had three colonists at once.
    private static void QueueStranger(Map map)
    {
        var stranger = DefDatabase<IncidentDef>.GetNamed("StrangerInBlackJoin");
        var parms = StorytellerUtility.DefaultParmsNow(stranger.category, map);
        parms.forced = true;
        _ = Find.Storyteller.incidentQueue.Add(stranger, Find.TickManager.TicksGame, parms);
    }

    // Colonists in a social fight ignore forbidden doors and stop working, which made tests fail
    // depending on who was generated and what they said to each other.
    [Test]
    public static void ColonistsDontStartSocialFights()
    {
        var mentalStatesBefore = DebugSettings.enableRandomMentalStates;
        var alwaysFightBefore = DebugSettings.alwaysSocialFight;
        try
        {
            using var scene = new TradeScene(Find.CurrentMap);
            var other = scene.SpawnPawn();
            DebugSettings.alwaysSocialFight = true;

            Expect.IsFalse(
                scene.Negotiator.interactions.CheckSocialFightStart(
                    InteractionDefOf.Chitchat,
                    other
                ),
                "A social fight started"
            );
        }
        finally
        {
            DebugSettings.alwaysSocialFight = alwaysFightBefore;
        }

        Expect.AreEqual(
            mentalStatesBefore,
            DebugSettings.enableRandomMentalStates,
            "Disposing didn't put the random mental state setting back"
        );
    }
}
