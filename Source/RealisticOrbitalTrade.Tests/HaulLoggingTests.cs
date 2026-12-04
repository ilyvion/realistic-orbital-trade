using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// The hauling trace is only built and logged with the mod's dev messages setting on. Work scans and
// pickup planning run often enough that building messages nobody sees is wasteful.
[TestFixture(TestType.Playing)]
internal sealed class HaulLoggingTests
{
    private const int SteelToSell = 400;
    private const string TracePrefix = "[ROT-Haul";

    private static readonly string[] haulTraces =
    [
        "Should skip: False",
        "Transporter is null: True",
        "Notify_Starting: FindThingToLoad",
        "Notify_Starting: committed counts from other pawns",
        "QueueItems: FreeSpace=",
        "QueueItems: sweep finished.",
        "Notify_Starting: final plan",
        "MakeNewToils: starting job with queue",
    ];

    // Has a colonist look for hauling work and start loading a landed shuttle.
    private static IEnumerator StartHauling(bool printDevMessages, List<string> log)
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(steel, SteelToSell);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        var transporter = scene.CurrentSale!.Shuttles[0].TransporterComp;
        yield return scene.TickUntil(() => transporter.AnythingLeftToLoad);

        var pawn = scene.Negotiator;
        var workGiver = new WorkGiver_HaulMultipleToTransporter();
        Settings._printDevMessages = printDevMessages;
        log.AddRange(
            LogCapture.Run(
                logVerbose: !printDevMessages,
                devMode: !printDevMessages,
                () =>
                {
                    Expect.IsFalse(workGiver.ShouldSkip(pawn));
                    Expect.IsFalse(workGiver.HasJobOnThing(pawn, pawn));
                    Expect.IsTrue(workGiver.HasJobOnThing(pawn, transporter.parent));
                    pawn.jobs.StartJob(
                        workGiver.JobOnThing(pawn, transporter.parent),
                        Verse.AI.JobCondition.InterruptForced
                    );
                }
            )
        );
        Settings._printDevMessages = false;

        Expect.IsTrue(
            JobDriver_HaulMultipleToTransporter.HaulingTransporter(pawn) == transporter.parent,
            "The colonist didn't start loading the shuttle"
        );
    }

    [Test]
    public static IEnumerator HaulingIsTracedWithTheSettingOn()
    {
        List<string> log = [];
        yield return StartHauling(printDevMessages: true, log);

        foreach (var trace in haulTraces)
        {
            Expect.IsTrue(
                log.Any(message =>
                    message.StartsWith(TracePrefix, StringComparison.Ordinal)
                    && message.Contains(trace, StringComparison.Ordinal)
                ),
                $"Not logged: {trace}"
            );
        }
    }

    [Test]
    public static IEnumerator HaulingIsNotTracedWithTheSettingOff()
    {
        List<string> log = [];
        yield return StartHauling(printDevMessages: false, log);

        LogCapture.ExpectNotTraced(log, [TracePrefix]);
    }

    [Test]
    public static void MessagesAreOnlyBuiltWithTheSettingOn()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var driver = new JobDriver_HaulMultipleToTransporter { pawn = scene.Negotiator };
        var built = 0;
        string Build()
        {
            built++;
            return "Built";
        }
        void LogFromBoth()
        {
            driver.DebugLog(Build);
            WorkGiver_HaulMultipleToTransporter.DebugLog(Build, scene.Negotiator);
        }

        Settings._printDevMessages = false;
        LogFromBoth();
        Expect.AreEqual(0, built, "Messages were built with the setting off");

        Settings._printDevMessages = true;
        LogFromBoth();
        Expect.AreEqual(2, built, "Messages weren't built with the setting on");
    }
}
