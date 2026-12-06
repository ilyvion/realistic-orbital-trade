using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using RealisticOrbitalTrade.Core;
using RealisticOrbitalTrade.Dialogs;
using RealisticOrbitalTrade.HaulHelpers;
using RealisticOrbitalTrade.Patch;
using RealisticOrbitalTrade.Quests;
using Verse.AI;

namespace RealisticOrbitalTrade.Tests;

// Haul helpers hired in the trade window: they come down with the shuttle the sold goods are
// loaded into, load it, and leave with it. Arresting or killing one blacklists the colony and
// stops haul helpers from being offered, and making amends then means returning the prisoners.
[TestFixture(TestType.Playing)]
internal sealed class HaulHelperEndToEndTests
{
    // Enough steel that the sale still pays the colony after the haul helpers' cost.
    private const int SteelToSell = 400;
    private const int HaulHelpersHired = 2;

    private static readonly ThingDef Steel = RimWorld.ThingDefOf.Steel;

    private static RealisticOrbitalTradeGameComponent GameComponent =>
        RealisticOrbitalTradeGameComponent.Current;

    // With the colonists not hauling, the sale is only loaded if the haul helpers load it.
    [Test]
    public static IEnumerator HiredHaulHelpersLoadTheShuttleAndLeaveWithIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        Expect.AreEqual(
            HaulHelpersHired,
            scene.HaulHelpersOnMap.Count,
            "The hired haul helpers didn't come down with the shuttle"
        );
        Expect.IsTrue(
            scene.HaulHelpersOnMap.All(HaulHelperUtility.IsAbleToHaul),
            "A haul helper can't haul"
        );

        yield return scene.WaitForQuestToEnd();

        scene.ExpectSaleCompleted();
        Expect.IsEmpty(scene.HaulHelpersOnMap, "Haul helpers stayed behind after the trade");
        Expect.AreEqual(Standing.Good, GameComponent.Standing, "Hiring haul helpers cost standing");
    }

    // Accepting the unchanged deal pays out what it paid when hired, so the haul helpers aren't
    // refunded.
    [Test]
    public static IEnumerator RenegotiatingKeepsTheHaulHelpersOnTheBill()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        var agreedSilver = scene.CurrentSale!.SilverOwed;
        var (_, silverOwed) = scene.DealInRenegotiation(Steel);

        Expect.AreEqual(
            agreedSilver,
            silverOwed,
            "Renegotiating changed what the haul helpers cost"
        );
    }

    [Test]
    public static void TheHaulHelperRowIsAtTheTopOfANewTrade()
    {
        using var scene = new TradeScene(Find.CurrentMap);

        ExpectHaulHelperRowFirst(scene.ReadNewTradeDialog([], FirstRowUnderEachSorting));
    }

    [Test]
    public static IEnumerator TheHaulHelperRowIsAtTheTopOfARenegotiation()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);

        ExpectHaulHelperRowFirst(scene.ReadRenegotiationDialog([], FirstRowUnderEachSorting));
    }

    // The first row the trade window shows under each way it can sort the goods.
    private static List<(
        TransferableSorterDef sorter,
        Tradeable? firstRow
    )> FirstRowUnderEachSorting(Dialog_Trade dialog)
    {
        List<(TransferableSorterDef, Tradeable?)> firstRows = [];
        foreach (var sorter in DefDatabase<TransferableSorterDef>.AllDefs)
        {
            dialog.sorter1 = sorter;
            dialog.sorter2 = sorter;
            dialog.CacheTradeables();
            firstRows.Add((sorter, dialog.cachedTradeables.FirstOrDefault()));
        }
        return firstRows;
    }

    private static void ExpectHaulHelperRowFirst(
        List<(TransferableSorterDef sorter, Tradeable? firstRow)> firstRows
    )
    {
        Expect.IsNotEmpty(firstRows, "The trade window has no ways of sorting its goods");
        foreach (var (sorter, firstRow) in firstRows)
        {
            Expect.IsTrue(
                firstRow is Tradeable_HaulHelpers,
                $"Sorted by {sorter.label}, the trade window starts with {firstRow?.Label}"
            );
        }
    }

    [Test]
    public static IEnumerator ArrestingAHaulHelperBlacklistsTheColonyAndEndsTheTrade()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var arrested = scene.HaulHelpersOnMap.FirstOrDefault();
        Expect.IsNotNull(arrested, "No haul helpers came down");
        if (arrested == null)
        {
            yield break;
        }

        arrested.guest.CapturedBy(Faction.OfPlayer, scene.Negotiator);

        Expect.AreEqual(Standing.Blacklisted, GameComponent.Standing, "Arresting didn't blacklist");
        Expect.IsTrue(GameComponent.HaulHelpersBanned, "Haul helpers are still offered");
        Expect.IsTrue(GameComponent.BlacklistedForHaulHelper, "The arrest isn't the reason");
        Expect.IsFalse(GameComponent.BlacklistedForShuttle, "A shuttle was blamed for the arrest");
        Expect.IsTrue(
            GameComponent.ArrestedHaulHelpers.Contains(arrested),
            "The arrested haul helper isn't owed back"
        );

        yield return scene.WaitForQuestToEnd();
        Expect.AreEqual(
            QuestState.EndedFailed,
            scene.CurrentSale!.Quest!.State,
            "The trade went on after the arrest"
        );

        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.All(pawn => pawn == arrested));
        Expect.IsTrue(
            scene.HaulHelpersOnMap.All(pawn => pawn == arrested),
            "The other haul helpers didn't leave once the trade ended"
        );
    }

    [Test]
    public static IEnumerator OnlyTheColonyKillingAHaulHelperBlacklistsIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var helpers = scene.HaulHelpersOnMap;
        Expect.AreEqual(HaulHelpersHired, helpers.Count, "The haul helpers didn't come down");
        if (helpers.Count != HaulHelpersHired)
        {
            yield break;
        }

        helpers[0].Kill(null);
        Expect.AreEqual(
            Standing.Good,
            GameComponent.Standing,
            "A death the colony didn't cause blacklisted it"
        );

        helpers[1].Kill(new DamageInfo(DamageDefOf.Cut, 100f, instigator: scene.Negotiator));
        Expect.AreEqual(Standing.Blacklisted, GameComponent.Standing, "Killing didn't blacklist");
        Expect.IsTrue(GameComponent.HaulHelpersBanned, "Haul helpers are still offered");
        Expect.IsEmpty(GameComponent.ArrestedHaulHelpers, "A killed haul helper is owed back");
    }

    [Test]
    public static IEnumerator TheFirstArrestOrderOfAHaulHelperAsksForConfirmation()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var helper = scene.HaulHelpersOnMap.FirstOrDefault();
        Expect.IsNotNull(helper, "No haul helpers came down");
        if (helper == null)
        {
            yield break;
        }

        var arrest = JobMaker.MakeJob(RimWorld.JobDefOf.Arrest, helper);
        Expect.IsFalse(
            scene.Negotiator.jobs.TryTakeOrderedJob(arrest, JobTag.Misc),
            "The arrest was ordered without confirmation"
        );
        Expect.IsNotEmpty(
            Find.WindowStack.Windows.OfType<Dialog_MessageBox>(),
            "No confirmation was asked for"
        );
        Expect.AreEqual(Standing.Good, GameComponent.Standing, "Asking blacklisted the colony");

        Expect.IsFalse(
            Rimworld_Pawn_JobTracker_TryTakeOrderedJob_ConfirmHaulHelperArrest.NeedsArrestConfirmation(
                JobMaker.MakeJob(RimWorld.JobDefOf.Arrest, scene.Negotiator)
            ),
            "Arresting someone else asks about haul helpers"
        );

        GameComponent.HaulHelperArrestWarningConfirmed = true;
        Expect.IsFalse(
            Rimworld_Pawn_JobTracker_TryTakeOrderedJob_ConfirmHaulHelperArrest.NeedsArrestConfirmation(
                arrest
            ),
            "Confirmation is asked for again after it was given"
        );
    }

    // Arrests a haul helper, then offers to make amends: the amends shuttle requires the prisoner,
    // and frees it as it takes off.
    [Test]
    public static IEnumerator MakingAmendsReturnsTheArrestedHaulHelper()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var arrested = scene.HaulHelpersOnMap.FirstOrDefault();
        Expect.IsNotNull(arrested, "No haul helpers came down");
        if (arrested == null)
        {
            yield break;
        }
        arrested.guest.CapturedBy(Faction.OfPlayer, scene.Negotiator);
        yield return scene.WaitForQuestToEnd();

        var returnPart = OfferAmends(scene, arrested);
        var shuttle = returnPart?.shuttle;
        Expect.IsNotNull(shuttle, "The amends quest doesn't free returned prisoners");
        if (returnPart == null || shuttle == null)
        {
            yield break;
        }
        Expect.IsTrue(
            shuttle.TryGetComp<CompShuttle>().requiredPawns.Contains(arrested),
            "The amends shuttle doesn't require the prisoner"
        );
        Expect.IsTrue(
            shuttle
                .TryGetComp<CompShuttle>()
                .requiredItems.All(item => item.ThingDef == RimWorld.ThingDefOf.Silver),
            "Amends for a haul helper charge for shuttle parts"
        );

        arrested.DeSpawn();
        _ = shuttle.TryGetComp<CompTransporter>().innerContainer.TryAdd(arrested);
        returnPart.Notify_QuestSignalReceived(new Signal(returnPart.inSignal));

        Expect.IsFalse(arrested.IsPrisonerOfColony, "The returned haul helper is still a prisoner");
        Expect.IsFalse(
            GameComponent.ArrestedHaulHelpers.Contains(arrested),
            "The returned haul helper is still owed back"
        );
        arrested.Destroy();
    }

    // Loading the arrested haul helper onto the landed amends shuttle, as the shuttle's load dialog
    // does, must not report the prisoner as unavailable while colonists can still carry them aboard.
    [Test]
    public static IEnumerator LoadingAnArrestedHaulHelperOntoTheAmendsShuttleReportsNothing()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Pawn? arrested = null;
        Thing? shuttle = null;
        yield return ArrestAndWaitForAmendsShuttle(
            scene,
            (pawn, landed) => (arrested, shuttle) = (pawn, landed)
        );
        if (arrested == null || shuttle == null)
        {
            yield break;
        }

        var transporter = shuttle.TryGetComp<CompTransporter>();
        _ = TransporterUtility.InitiateLoading(Gen.YieldSingle(transporter));
        var prisonerRow = new TransferableOneWay();
        prisonerRow.things.Add(arrested);
        transporter.AddToTheToLoadList(prisonerRow, 1);

        Expect.IsTrue(
            transporter.AnyPawnCanLoadAnythingNow,
            "Colonists can't load the prisoner onto the amends shuttle"
        );
        yield return scene.TickFor(240);
        Expect.IsFalse(
            transporter.AnyInGroupNotifiedCantLoadMore,
            "The prisoner was reported as unavailable to load"
        );
        arrested.Destroy();
    }

    // Hires haul helpers, arrests one, offers amends and waits for the amends shuttle to land.
    internal static IEnumerator ArrestAndWaitForAmendsShuttle(
        TradeScene scene,
        Action<Pawn, Thing> landed
    )
    {
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var arrested = scene.HaulHelpersOnMap.FirstOrDefault();
        Expect.IsNotNull(arrested, "No haul helpers came down");
        if (arrested == null)
        {
            yield break;
        }
        arrested.guest.CapturedBy(Faction.OfPlayer, scene.Negotiator);
        yield return scene.WaitForQuestToEnd();

        var shuttle = OfferAmends(scene, arrested)?.shuttle;
        Expect.IsNotNull(shuttle, "The amends quest has no shuttle");
        if (shuttle == null)
        {
            arrested.Destroy();
            yield break;
        }
        yield return scene.TickUntil(() => shuttle.Spawned);
        landed(arrested, shuttle);
    }

    // Opens the amends offer, checks it asks for the prisoner back, and accepts it. Returns the
    // amends quest's part that frees returned prisoners.
    private static QuestPart_ReturnHaulHelperPrisoners? OfferAmends(TradeScene scene, Pawn arrested)
    {
        var node = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator).curNode;
        // Built the way the dialog builds it, since translating can change how a name like Ñola is
        // encoded.
        string askedBack = "RealisticOrbitalTrade.ReturnArrestedHaulHelpers".Translate(
            arrested.LabelShort
        );
        Expect.IsTrue(
            node.text.RawText.Contains(askedBack, StringComparison.Ordinal),
            $"The amends offer doesn't ask for {arrested.LabelShort} back: {node.text.RawText}"
        );
        node.options[0].action();

        var quest = GameComponent.AmendsQuest;
        Expect.IsNotNull(quest, "Offering amends didn't start the amends quest");
        return quest
            ?.PartsListForReading.OfType<QuestPart_ReturnHaulHelperPrisoners>()
            .FirstOrDefault();
    }

    // With no shuttle parts to pay for, there are no payment choices to make again.
    [Test]
    public static void AmendsForOnlyAHaulHelperDontOfferToChooseDifferently()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        GameComponent.BlacklistedForShuttle = false;
        GameComponent.BlacklistedForHaulHelper = true;

        var options = OptionTexts(
            new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator)
        );

        Expect.IsTrue(
            options.Contains("RealisticOrbitalTrade.IAmReadyToPay".Translate()),
            $"The amends offer can't be accepted: {options.ToCommaList()}"
        );
        Expect.IsFalse(
            options.Contains("RealisticOrbitalTrade.ResetPaymentChoices".Translate()),
            $"The amends offer has a choice to make again: {options.ToCommaList()}"
        );
    }

    // After choosing how to pay for every shuttle part, choosing differently asks again.
    [Test]
    public static void ChoosingDifferentlyAsksHowToPayForTheShuttlePartsAgain()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        GameComponent.BlacklistedForShuttle = true;
        GameComponent.BlacklistedForHaulHelper = false;
        var dialog = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator);
        string ready = "RealisticOrbitalTrade.IAmReadyToPay".Translate();
        var firstQuestion = dialog.curNode.text.RawText;

        for (var i = 0; i < 20 && dialog.curNode.options[0].text != ready; i++)
        {
            dialog.curNode.options[0].action();
        }
        Expect.AreEqual(ready, dialog.curNode.options[0].text, "Paying for the parts never ended");

        string reset = "RealisticOrbitalTrade.ResetPaymentChoices".Translate();
        var resetOption = dialog.curNode.options.FirstOrDefault(o => o.text == reset);
        Expect.IsNotNull(resetOption, "Choosing differently isn't offered");
        resetOption?.action();

        Expect.AreEqual(firstQuestion, dialog.curNode.text.RawText, "The choices weren't reset");
        Expect.IsFalse(
            OptionTexts(dialog).Contains(ready),
            "The amends offer can be accepted without choosing how to pay for the parts"
        );
    }

    private static List<string> OptionTexts(Dialog_PayBlacklistRemovalFee dialog) =>
        [.. dialog.curNode.options.Select(o => o.text)];

    [Test]
    public static void AnAmendsShuttleStopsWaitingForPrisonersItCanNoLongerLoad()
    {
        var prisoner = PawnGenerator.GeneratePawn(PawnKindDefOf.Villager, null);
        prisoner.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
        var freed = PawnGenerator.GeneratePawn(PawnKindDefOf.Villager, null);
        var freedButLoaded = PawnGenerator.GeneratePawn(PawnKindDefOf.Villager, null);
        var shuttle = ThingMaker.MakeThing(RimWorld.ThingDefOf.Shuttle);
        var loaded = shuttle.TryGetComp<CompTransporter>().innerContainer;
        _ = loaded.TryAdd(freedButLoaded);
        List<Pawn> requiredPawns = [prisoner, freed, freedButLoaded, null!];

        CompTradeShuttle.ReleaseUnavailableRequiredPawns(requiredPawns, loaded);

        Expect.IsTrue(requiredPawns.Contains(prisoner), "A prisoner to return was dropped");
        Expect.IsFalse(requiredPawns.Contains(freed), "A freed pawn is still waited for");
        Expect.IsTrue(requiredPawns.Contains(freedButLoaded), "A loaded pawn was dropped");
        Expect.IsFalse(requiredPawns.Contains(null!), "A lost pawn is still waited for");

        loaded.ClearAndDestroyContents();
        shuttle.Destroy();
        prisoner.Destroy();
        freed.Destroy();
    }

    [Test]
    public static void HaulHelpersAreOnlyOfferedForANewTradeWithTheTraderBeforeAnyOffense()
    {
        var tradeShip = new TradeShip(DefDatabase<TraderKindDef>.GetNamed("Orbital_BulkGoods"));
        var otherShip = new TradeShip(DefDatabase<TraderKindDef>.GetNamed("Orbital_BulkGoods"));
        var newTrade = new TradeAgreement { tradeShip = tradeShip };
        var renegotiation = new TradeAgreement { tradeShip = tradeShip };
        renegotiation.thingsSoldToPlayer = new ThingOwner<Thing>(renegotiation);
        renegotiation.tradeDeliveryMethod = new TradeDeliveryMethod_DropPod(renegotiation);

        Expect.IsTrue(Tradeable_HaulHelpers.IsOffered(newTrade, tradeShip, false, () => false));
        Expect.IsFalse(
            Tradeable_HaulHelpers.IsOffered(newTrade, tradeShip, false, () => true),
            "Offered after an offense"
        );
        Expect.IsFalse(
            Tradeable_HaulHelpers.IsOffered(renegotiation, tradeShip, false, () => false),
            "Offered in a renegotiation"
        );
        Expect.IsFalse(
            Tradeable_HaulHelpers.IsOffered(newTrade, otherShip, false, () => false),
            "Offered by another trader"
        );
        Expect.IsFalse(
            Tradeable_HaulHelpers.IsOffered(newTrade, tradeShip, true, () => false),
            "Offered as a gift"
        );
        Expect.IsFalse(
            Tradeable_HaulHelpers.IsOffered(null, tradeShip, false, () => false),
            "Offered without a trade"
        );
    }

    [Test]
    public static void OnlyAColonyInstigatorCountsAsTheColonyKilling()
    {
        Expect.IsFalse(Rimworld_Pawn_Kill.IsKilledByColony(null));
        Expect.IsFalse(Rimworld_Pawn_Kill.IsKilledByColony(new DamageInfo(DamageDefOf.Cut, 10f)));
    }
}
