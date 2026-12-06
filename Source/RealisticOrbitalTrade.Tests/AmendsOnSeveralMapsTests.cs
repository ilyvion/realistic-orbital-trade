using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using RealisticOrbitalTrade.Dialogs;
using RealisticOrbitalTrade.Quests;

namespace RealisticOrbitalTrade.Tests;

// Making amends for haul helpers held prisoner away from the trade ship's map: every map holding
// one gets an amends shuttle, and a prisoner on no map has to be brought to one first.
[TestFixture(TestType.Playing)]
internal sealed class AmendsOnSeveralMapsTests
{
    // Enough steel that the sale still pays the colony after the haul helpers' cost.
    private const int SteelToSell = 400;
    private const int HaulHelpersHired = 2;

    private static readonly ThingDef Steel = RimWorld.ThingDefOf.Steel;

    private static RealisticOrbitalTradeGameComponent GameComponent =>
        RealisticOrbitalTradeGameComponent.Current;

    // A haul helper held prisoner on another map gets an amends shuttle of its own there, which
    // returns them once they're aboard. The amends only end once every shuttle has left, and
    // cancelling them then only calls back the shuttle still waiting.
    [Test]
    public static IEnumerator AmendsSendAShuttleToEachMapHoldingAPrisoner()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Pawn? here = null;
        Pawn? elsewhere = null;
        yield return ArrestTwoAndMoveOne(
            scene,
            scene.MoveToOtherColony,
            (a, b) => (here, elsewhere) = (a, b)
        );
        if (here == null || elsewhere == null)
        {
            yield break;
        }
        var otherMap = elsewhere.MapHeld;

        var (quest, shuttleHere, shuttleElsewhere) = OfferAmendsForPrisonersOnTwoMaps(
            scene,
            here,
            elsewhere
        );
        if (quest == null || shuttleHere == null || shuttleElsewhere == null)
        {
            yield break;
        }

        yield return scene.TickUntil(() => shuttleHere.Spawned && shuttleElsewhere.Spawned);
        Expect.AreEqual(scene.Map, shuttleHere.MapHeld, "The paying shuttle landed elsewhere");
        Expect.AreEqual(
            otherMap,
            shuttleElsewhere.MapHeld,
            "The prisoner's shuttle landed elsewhere"
        );

        elsewhere.DeSpawn();
        _ = shuttleElsewhere.TryGetComp<CompTransporter>().innerContainer.TryAdd(elsewhere);
        yield return scene.TickUntil(() => !shuttleElsewhere.Spawned);
        Expect.IsFalse(shuttleElsewhere.Spawned, "The loaded shuttle didn't leave");
        Expect.IsFalse(
            elsewhere.IsPrisonerOfColony,
            "The returned haul helper is still a prisoner"
        );
        Expect.IsFalse(
            GameComponent.ArrestedHaulHelpers.Contains(elsewhere),
            "The returned haul helper is still owed back"
        );
        Expect.AreEqual(QuestState.Ongoing, quest.State, "The amends ended with a shuttle waiting");
        Expect.AreEqual(Standing.Blacklisted, GameComponent.Standing, "Forgiven too early");

        shuttleHere.TryGetComp<CompTradeShuttle>().cancelTradeAction?.Invoke();
        Expect.AreEqual(QuestState.EndedFailed, quest.State, "Cancelling didn't end the amends");
        Expect.IsFalse(
            GameComponent.ArrestedHaulHelpers.Contains(elsewhere),
            "Cancelling undid returning the haul helper"
        );
        Expect.IsTrue(
            GameComponent.ArrestedHaulHelpers.Contains(here),
            "The haul helper never loaded is no longer owed back"
        );
        here.Destroy();
    }

    // A shuttle can't land in a pocket map, so a prisoner held in one of the trade ship's map's
    // pocket maps is loaded onto the shuttle landing there.
    [Test]
    public static IEnumerator APrisonerInAPocketMapIsLoadedOntoTheShuttleOfItsMap()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Pawn? here = null;
        Pawn? inPocketMap = null;
        yield return ArrestTwoAndMoveOne(
            scene,
            scene.MoveToOtherMap,
            (a, b) => (here, inPocketMap) = (a, b)
        );
        if (here == null || inPocketMap == null)
        {
            yield break;
        }

        var dialog = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator);
        string otherMapsText = "RealisticOrbitalTrade.AmendsShuttlesToOtherMaps".Translate();
        Expect.IsFalse(
            dialog.curNode.text.RawText.Contains(otherMapsText, StringComparison.Ordinal),
            $"The amends offer mentions another shuttle: {dialog.curNode.text.RawText}"
        );
        dialog.curNode.options[0].action();
        var shuttles =
            GameComponent
                .AmendsQuest?.PartsListForReading.OfType<QuestPart_ReturnHaulHelperPrisoners>()
                .Select(part => part.shuttle)
                .ToList()
            ?? [];
        Expect.AreEqual(1, shuttles.Count, "The amends sent a shuttle per map");
        var required = RequiredPawns(shuttles.FirstOrDefault());
        Expect.IsTrue(required.Contains(here), "The shuttle doesn't require the prisoner here");
        Expect.IsTrue(
            required.Contains(inPocketMap),
            "The shuttle doesn't require the prisoner in the pocket map"
        );
        here.Destroy();
        inPocketMap.Destroy();
    }

    // Hires two haul helpers, arrests both and moves the second with move.
    private static IEnumerator ArrestTwoAndMoveOne(
        TradeScene scene,
        Action<Pawn> move,
        Action<Pawn, Pawn> arrested
    )
    {
        scene.PlaceOnMap(Steel, SteelToSell);
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(Steel, SteelToSell, HaulHelpersHired);
        yield return scene.TickUntil(() => scene.HaulHelpersOnMap.Count == HaulHelpersHired);
        var helpers = scene.HaulHelpersOnMap.ToList();
        Expect.AreEqual(HaulHelpersHired, helpers.Count, "Not every haul helper came down");
        if (helpers.Count < 2)
        {
            yield break;
        }
        var (here, elsewhere) = (helpers[0], helpers[1]);
        here.guest.CapturedBy(Faction.OfPlayer, scene.Negotiator);
        elsewhere.guest.CapturedBy(Faction.OfPlayer, scene.Negotiator);
        yield return scene.WaitForQuestToEnd();
        move(elsewhere);
        arrested(here, elsewhere);
    }

    // Accepts the amends offer, checking it sends one shuttle for each prisoner's map and only the
    // one to the trade ship's map asks for payment.
    private static (Quest?, Thing?, Thing?) OfferAmendsForPrisonersOnTwoMaps(
        TradeScene scene,
        Pawn here,
        Pawn elsewhere
    )
    {
        var dialog = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator);
        string otherMapsText = "RealisticOrbitalTrade.AmendsShuttlesToOtherMaps".Translate();
        Expect.IsTrue(
            dialog.curNode.text.RawText.Contains(otherMapsText, StringComparison.Ordinal),
            $"The amends offer doesn't mention the other shuttle: {dialog.curNode.text.RawText}"
        );
        dialog.curNode.options[0].action();
        var quest = GameComponent.AmendsQuest;
        var shuttles =
            quest
                ?.PartsListForReading.OfType<QuestPart_ReturnHaulHelperPrisoners>()
                .Select(part => part.shuttle)
                .ToList()
            ?? [];
        Expect.AreEqual(2, shuttles.Count, "The amends didn't send a shuttle to each map");
        var shuttleHere = shuttles.FirstOrDefault(s => RequiredPawns(s).Contains(here));
        var shuttleElsewhere = shuttles.FirstOrDefault(s => RequiredPawns(s).Contains(elsewhere));
        Expect.IsNotNull(shuttleHere, "No amends shuttle requires the prisoner held here");
        Expect.IsNotNull(
            shuttleElsewhere,
            "No amends shuttle requires the prisoner held elsewhere"
        );
        if (shuttleHere != null && shuttleElsewhere != null)
        {
            Expect.ReferencesAreNotEqual(
                shuttleHere,
                shuttleElsewhere,
                "One shuttle requires both prisoners"
            );
            Expect.IsEmpty(
                shuttleElsewhere.TryGetComp<CompShuttle>().requiredItems,
                "The other map's shuttle requires payment too"
            );
            Expect.IsNotEmpty(
                shuttleHere.TryGetComp<CompShuttle>().requiredItems,
                "The trade ship's map's shuttle doesn't require payment"
            );
        }
        return (quest, shuttleHere, shuttleElsewhere);
    }

    private static List<Pawn> RequiredPawns(Thing? shuttle) =>
        shuttle?.TryGetComp<CompShuttle>().requiredPawns ?? [];

    // A prisoner no shuttle can land for has to be brought to a map before amends can be made.
    [Test]
    public static void AmendsWaitForPrisonersHeldWhereNoShuttleCanLand()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var prisoner = PawnGenerator.GeneratePawn(PawnKindDefOf.Villager, null);
        prisoner.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
        GameComponent.BlacklistedForShuttle = false;
        GameComponent.BlacklistedForHaulHelper = true;
        GameComponent.ArrestedHaulHelpers.Add(prisoner);

        var dialog = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator);

        string onNoMap = "RealisticOrbitalTrade.ArrestedHaulHelpersOnNoMap".Translate(
            prisoner.LabelShort
        );
        Expect.IsTrue(
            dialog.curNode.text.RawText.Contains(onNoMap, StringComparison.Ordinal),
            $"The amends offer doesn't ask for the prisoner to be brought back: "
                + dialog.curNode.text.RawText
        );
        var options = OptionTexts(dialog);
        Expect.IsFalse(
            options.Contains("RealisticOrbitalTrade.IAmReadyToPay".Translate()),
            $"The amends offer can be accepted: {options.ToCommaList()}"
        );
        Expect.AreEqual(
            1,
            options.Count,
            $"The offer has more than a way out: {options.ToCommaList()}"
        );
        prisoner.Destroy();
    }

    private static List<string> OptionTexts(Dialog_PayBlacklistRemovalFee dialog) =>
        [.. dialog.curNode.options.Select(o => o.text)];
}
