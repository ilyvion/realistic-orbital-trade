using RimWorld.QuestGen;

namespace RealisticOrbitalTrade.Quests;

internal class QuestNode_Root_TradeShipMakeAmends : QuestNode
{
    protected override void RunInt()
    {
        var quest = QuestGen.quest;
        var slate = QuestGen.slate;

        RealisticOrbitalTradeGameComponent.Current.AmendsQuest = quest;

        var tradeShip = slate.Get<TradeShip>("tradeShip");
        var thingsToReturn = slate.Get<List<ThingDefCount>>("thingsToReturn");
        var tradePausesDepartureTimer = slate.Get<bool>("tradePausesDepartureTimer");

        var questTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID(
            "ROT_TradeShipMakeAmends"
        );
        var cancelAmendmentSignal = QuestGenUtility.HardcodedSignalWithQuestID("CancelAmendment");
        var cancelShuttlesSignal = QuestGenUtility.HardcodedSignalWithQuestID("CancelShuttles");

        var prisonersToReturn = slate.Get<List<Pawn>>("prisonersToReturn") ?? [];
        var prisonersByMap = PrisonersByMap(
            prisonersToReturn,
            LandingMapFor(tradeShip.Map) ?? tradeShip.Map
        );
        slate.Set("prisonersToReturnCount", prisonersToReturn.Count);
        slate.Set("prisonersHereCount", prisonersByMap[0].prisoners.Count);
        slate.Set("otherMapShuttleCount", prisonersByMap.Count - 1);
        slate.Set("forHaulHelperOnly", slate.Get("forHaulHelperOnly", 0));
        slate.Set("forHaulHelper", slate.Get("forHaulHelper", 0));
        var lostHaulHelpersCount = slate.Get("lostHaulHelpersCount", 0);
        slate.Set("lostHaulHelpersCount", lostHaulHelpersCount);

        _ = quest.Letter(
            LetterDefOf.PositiveEvent,
            text: "[introLetterText]",
            label: "[introLetterLabel]"
        );

        // The payment goes on the shuttle to the trade ship's map; each other map holding
        // prisoners gets a shuttle of its own for them.
        List<Thing> shuttles = [];
        List<string> signalsShuttleSentSatisfied = [];
        List<string> signalsShuttleKilled = [];
        List<string> signalsShuttleGone = [];
        for (var i = 0; i < prisonersByMap.Count; i++)
        {
            var (map, prisoners) = prisonersByMap[i];
            var shuttleName = i == 0 ? "shuttle" : $"prisonerShuttle{i}";
            var shuttle = QuestUtils.SetupShuttle(
                shuttleName,
                slate,
                questTag,
                out var signalSentSatisfied,
                out var signalKilled,
                true
            );
            var compShuttle = shuttle.TryGetComp<CompShuttle>();
            compShuttle.requiredItems = i == 0 ? thingsToReturn : [];
            compShuttle.requiredPawns = [.. prisoners];

            var transportShip = quest
                .GenerateTransportShip(TransportShipDefOf.Ship_Shuttle, [], shuttle)
                .transportShip;
            QuestUtility.AddQuestTag(ref transportShip.questTags, questTag);
            if (i == 0)
            {
                slate.Set("transportShip", transportShip);
            }

            _ = quest.AddShipJob_Arrive(
                transportShip,
                map.Parent,
                null,
                QuestUtils.FindLandingSpot(map),
                ShipJobStartMode.Queue
            );
            _ = quest.AddShipJob_WaitForever(transportShip, true, true);

            _ = quest.CancelAmendment(shuttle, outSignalCancelled: cancelAmendmentSignal);
            _ = quest.ReturnHaulHelperPrisoners(shuttle, signalSentSatisfied);

            // Cancelling the amends only calls back the shuttles that haven't left or been
            // destroyed.
            var signalGone = QuestGenUtility.HardcodedSignalWithQuestID($"{shuttleName}.Gone");
            quest.AddPart(
                new QuestPart_PassAny
                {
                    inSignals = [signalSentSatisfied, signalKilled],
                    outSignal = signalGone,
                }
            );
            var signalCancelThis = QuestGenUtility.HardcodedSignalWithQuestID(
                $"{shuttleName}.Cancel"
            );
            quest.AddPart(
                new QuestPart_PassWhileActive
                {
                    inSignalEnable = slate.Get<string>("inSignal"),
                    inSignalDisable = signalGone,
                    inSignal = cancelShuttlesSignal,
                    outSignal = signalCancelThis,
                }
            );
            quest.Signal(signalCancelThis, () => quest.CancelTransportShip(transportShip));

            shuttles.Add(shuttle);
            signalsShuttleSentSatisfied.Add(signalSentSatisfied);
            signalsShuttleKilled.Add(signalKilled);
            signalsShuttleGone.Add(signalGone);
        }

        string signalAllShuttlesSentSatisfied;
        if (shuttles.Count == 1)
        {
            signalAllShuttlesSentSatisfied = signalsShuttleSentSatisfied[0];
        }
        else
        {
            signalAllShuttlesSentSatisfied = QuestGenUtility.HardcodedSignalWithQuestID(
                "ShuttlesSentSatisfied"
            );
            quest.AddPart(
                new QuestPart_PassAll
                {
                    inSignals = signalsShuttleSentSatisfied,
                    outSignal = signalAllShuttlesSentSatisfied,
                }
            );
        }

        quest.Signal(
            cancelAmendmentSignal,
            () =>
            {
                quest.SignalPass(null, null, cancelShuttlesSignal);
                _ = quest.Letter(
                    LetterDefOf.NeutralEvent,
                    text: "[cancelledLetterText]",
                    label: "[cancelledLetterLabel]"
                );
                _ = quest.End(
                    QuestEndOutcome.Fail,
                    signalListenMode: QuestPart.SignalListenMode.OngoingOnly
                );
            }
        );

        // What to do if the player fails to load the shuttles on time
        var ticksUntilShuttleDeparture = !tradePausesDepartureTimer
            ? QuestUtils.CheckTradeShipRequiresGraceTime(quest, slate, tradeShip)
            : tradeShip.ticksUntilDeparture;
        _ = quest.TradeShuttleLeaveDelay(
            shuttles[0],
            tradePausesDepartureTimer,
            tradeShip.TraderName,
            ticksUntilShuttleDeparture,
            inSignalsDisable: Gen.YieldSingle(signalAllShuttlesSentSatisfied),
            complete: () =>
            {
                quest.SignalPass(null, null, cancelShuttlesSignal);
                _ = quest.Letter(
                    LetterDefOf.NeutralEvent,
                    text: "[expiredOfferLetterText]",
                    label: "[expiredOfferLetterLabel]"
                );
                _ = quest.End(
                    QuestEndOutcome.Fail,
                    signalListenMode: QuestPart.SignalListenMode.OngoingOnly
                );
            }
        );
        // The other shuttles show the same countdown; the first shuttle's ends the amends.
        for (var i = 1; i < shuttles.Count; i++)
        {
            _ = quest.TradeShuttleLeaveDelay(
                shuttles[i],
                tradePausesDepartureTimer,
                tradeShip.TraderName,
                ticksUntilShuttleDeparture,
                inSignalsDisable: Gen.YieldSingle(signalsShuttleGone[i])
            );
        }

        // What to do if the player destroys a shuttle
        quest.AnySignal(
            signalsShuttleKilled,
            () =>
            {
                quest.SignalPass(null, null, cancelShuttlesSignal);
                _ = quest.Letter(
                    LetterDefOf.NegativeEvent,
                    signalListenMode: QuestPart.SignalListenMode.OngoingOnly,
                    text: "[shuttleKilledLetterText]",
                    label: "[shuttleKilledLetterLabel]"
                );
                _ = quest.End(
                    QuestEndOutcome.Fail,
                    signalListenMode: QuestPart.SignalListenMode.OngoingOnly
                );
            }
        );

        // What to do when the player has loaded every shuttle appropriately
        quest.Signal(
            signalAllShuttlesSentSatisfied,
            () =>
            {
                // Put in a small delay so the quest finishes slightly later than immediately after the
                // shuttle starts taking off
                _ = quest.Delay(
                    500,
                    () =>
                    {
                        _ = quest.ExtendTradeShipDepartureIfVeryShort(tradeShip);
                        var forgivenSignal = QuestGenUtility.HardcodedSignalWithQuestID("Forgiven");
                        var stillBlacklistedSignal = QuestGenUtility.HardcodedSignalWithQuestID(
                            "StillBlacklisted"
                        );
                        _ = quest.Letter(
                            LetterDefOf.PositiveEvent,
                            inSignal: forgivenSignal,
                            text: "[successLetterText]",
                            label: "[successLetterLabel]"
                        );
                        _ = quest.Letter(
                            LetterDefOf.NeutralEvent,
                            inSignal: stillBlacklistedSignal,
                            text: "[stillBlacklistedLetterText]",
                            label: "[successLetterLabel]"
                        );
                        _ = quest.ForgivePlayerFactionInOrbitalTrade(
                            lostHaulHelpersCount,
                            outSignalForgiven: forgivenSignal,
                            outSignalStillBlacklisted: stillBlacklistedSignal
                        );
                        _ = quest.End(
                            QuestEndOutcome.Success,
                            signalListenMode: QuestPart.SignalListenMode.OngoingOnly
                        );
                    }
                );
            }
        );
    }

    /// <summary>
    /// <paramref name="prisoners"/> grouped by the map a shuttle lands on to pick them up, starting
    /// with <paramref name="shuttleMap"/> (even when it holds none). Prisoners on no map are left
    /// out.
    /// </summary>
    internal static List<(Map map, List<Pawn> prisoners)> PrisonersByMap(
        IEnumerable<Pawn> prisoners,
        Map shuttleMap
    )
    {
        List<(Map map, List<Pawn> prisoners)> byMap = [(shuttleMap, [])];
        foreach (var prisoner in prisoners)
        {
            var map = LandingMapFor(prisoner.MapHeld);
            if (map == null)
            {
                continue;
            }
            var index = byMap.FindIndex(entry => entry.map == map);
            if (index < 0)
            {
                byMap.Add((map, [prisoner]));
            }
            else
            {
                byMap[index].prisoners.Add(prisoner);
            }
        }
        return byMap;
    }

    /// <summary>
    /// The map a shuttle sent to <paramref name="map"/> lands on: vanilla's <c>ShipJob_Arrive</c>
    /// lands one sent to a pocket map on the map the pocket map belongs to.
    /// </summary>
    internal static Map? LandingMapFor(Map? map)
    {
#if v1_5_OR_GREATER
        while (map?.Parent is RimWorld.Planet.PocketMapParent { sourceMap: { } sourceMap })
        {
            map = sourceMap;
        }
#endif
        return map;
    }

    protected override bool TestRunInt(Slate slate) => true;
}
