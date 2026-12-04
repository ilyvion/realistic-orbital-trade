using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// The hauling trace is only built and logged with both Development mode and the mod's dev messages
// setting on. Work scans and pickup planning run often enough that building messages nobody sees is
// wasteful.
[TestFixture(TestType.Playing)]
internal sealed class HaulLoggingTests
{
    private const int SteelToSell = 400;
    private const string TracePrefix = "[ROT-Haul";

    private static readonly string[] haulTraces =
    [
        "Should skip: False",
        "No job: not a transporter",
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
                devMode: true,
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

    // Has the colonist look for work on the thing and expects the trace to give only this reason for
    // finding none.
    private static void ExpectNoJob(Pawn pawn, Thing thing, string reason)
    {
        var log = LogCapture.Run(
            logVerbose: false,
            devMode: true,
            () =>
                Expect.IsFalse(
                    new WorkGiver_HaulMultipleToTransporter().HasJobOnThing(pawn, thing),
                    $"Found a job despite: {reason}"
                )
        );
        var traces = log.Where(message => message.StartsWith(TracePrefix, StringComparison.Ordinal))
            .ToList();

        Expect.AreEqual(1, traces.Count, $"Wrong number of traces for: {reason}");
        Expect.IsTrue(
            traces.All(trace => trace.EndsWith($": No job: {reason}", StringComparison.Ordinal)),
            $"Expected '{reason}', logged: {string.Join(" | ", traces)}"
        );
    }

    [Test]
    public static IEnumerator EachReasonForFindingNoJobIsTraced()
    {
        var steel = RimWorld.ThingDefOf.Steel;
        using var scene = new TradeScene(Find.CurrentMap);
        var incapable = scene.SpawnPawn();
        scene.PlaceOnMap(steel, SteelToSell);
        scene.StopColonistsHauling();
        yield return scene.SellAndWaitForLanding(steel, SteelToSell);
        var transporter = scene.CurrentSale!.Shuttles[0].TransporterComp;
        yield return scene.TickUntil(() => transporter.AnythingLeftToLoad);

        var pawn = scene.Negotiator;
        var shuttle = transporter.parent;
        Expect.IsTrue(
            new WorkGiver_HaulMultipleToTransporter().HasJobOnThing(pawn, shuttle),
            "The colonist has no job to begin with"
        );
        Expect.IsTrue(
            new WorkGiver_HaulMultipleToTransporter().HasJobOnThing(incapable, shuttle),
            "The other colonist has no job to begin with"
        );
        Settings._printDevMessages = true;

        ExpectNoJob(pawn, pawn, "not a transporter");
        ExpectNoJob(
            pawn,
            ThingMaker.MakeThing(RimWorld.ThingDefOf.TransportPod),
            "not a trade shuttle"
        );

        var leftToLoad = transporter.leftToLoad;
        transporter.leftToLoad = [];
        ExpectNoJob(pawn, shuttle, "nothing left to load");
        transporter.leftToLoad = leftToLoad;

        _ = incapable.health.AddHediff(HediffDefOf.Anesthetic);
        ExpectNoJob(incapable, shuttle, "incapable of manipulation");

        scene.WallOff(shuttle);
        ExpectNoJob(pawn, shuttle, "can't reach the shuttle");
    }

    // The setting's checkbox is hidden outside Development mode, so a setting left on must not keep
    // filling the log there.
    [Test]
    public static void MessagesAreOnlyBuiltWithTheSettingAndDevelopmentModeOn()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var driver = new JobDriver_HaulMultipleToTransporter { pawn = scene.Negotiator };
        var built = 0;
        string Build()
        {
            built++;
            return "Built";
        }
        void ExpectBuilt(int expected, bool printDevMessages, bool devMode)
        {
            built = 0;
            Settings._printDevMessages = printDevMessages;
            var log = LogCapture.Run(
                logVerbose: false,
                devMode,
                () =>
                {
                    driver.DebugLog(Build);
                    WorkGiver_HaulMultipleToTransporter.DebugLog(Build, scene.Negotiator);
                }
            );

            var state = $"with the setting {printDevMessages} and Development mode {devMode}";
            Expect.AreEqual(expected, built, $"Wrong number of messages built {state}");
            Expect.AreEqual(
                expected,
                log.Count(message => message.StartsWith(TracePrefix, StringComparison.Ordinal)),
                $"Wrong number of messages logged {state}"
            );
        }

        ExpectBuilt(0, printDevMessages: false, devMode: false);
        ExpectBuilt(0, printDevMessages: false, devMode: true);
        ExpectBuilt(0, printDevMessages: true, devMode: false);
        ExpectBuilt(2, printDevMessages: true, devMode: true);
    }
}
