using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using RealisticOrbitalTrade.Dialogs;
using RealisticOrbitalTrade.HaulHelpers;
using RealisticOrbitalTrade.Quests;

namespace RealisticOrbitalTrade.Tests;

// A haul helper the colony kills, or that dies in its custody or is recruited, enslaved or sold
// instead of returned, is lost to the guild, and making amends charges what it would cost to buy.
[TestFixture(TestType.Playing)]
internal sealed class LostHaulHelperAmendsTests
{
    private static RealisticOrbitalTradeGameComponent GameComponent =>
        RealisticOrbitalTradeGameComponent.Current;

    // Puts a haul helper on the map and arrests it.
    internal static Pawn SpawnArrestedHaulHelper(TradeScene scene)
    {
        var pawn = scene.SpawnHaulHelper();
        pawn.guest.CapturedBy(Faction.OfPlayer, scene.Negotiator);
        Expect.IsTrue(
            GameComponent.ArrestedHaulHelpers.Contains(pawn),
            "The arrested haul helper isn't owed back"
        );
        return pawn;
    }

    internal static void ExpectLost(Pawn pawn, string how)
    {
        Expect.IsFalse(
            GameComponent.ArrestedHaulHelpers.Contains(pawn),
            $"A haul helper {how} is still owed back"
        );
        Expect.AreEqual(
            1,
            GameComponent.LostHaulHelpers.Count(lost => lost.name == pawn.LabelShort),
            $"A haul helper {how} isn't charged for"
        );
        Expect.AreEqual(
            Standing.Blacklisted,
            GameComponent.Standing,
            "The colony isn't blacklisted"
        );
    }

    internal const string DiedLetter = "Arrested haul helper died";
    internal const string KeptLetter = "Haul helper kept from guild";

    // Expects exactly one letter labelled `label` about `pawn` to have arrived.
    internal static void ExpectLostLetter(Pawn pawn, string label) =>
        Expect.AreEqual(
            1,
            Find.LetterStack.LettersListForReading.Count(letter =>
                letter.Label.Resolve() == label && letter.lookTargets.PrimaryTarget.Thing == pawn
            ),
            $"Not exactly one '{label}' letter about the haul helper arrived"
        );

    [Test]
    public static void KillingAHaulHelperChargesForIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = scene.SpawnHaulHelper();
        var marketValue = pawn.MarketValue;

        pawn.Kill(new DamageInfo(DamageDefOf.Cut, 100f, instigator: scene.Negotiator));

        ExpectLost(pawn, "killed by the colony");
        Expect.AreEqual(
            marketValue,
            GameComponent.LostHaulHelpers[0].marketValue,
            "The lost haul helper's value wasn't taken before it died"
        );
    }

    [Test]
    public static void ADeathTheColonyDidntCauseIsntChargedFor()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = scene.SpawnHaulHelper();

        pawn.Kill(null);

        Expect.IsEmpty(GameComponent.LostHaulHelpers, "A death the colony didn't cause is charged");
    }

    [Test]
    public static void ExecutingAnArrestedHaulHelperChargesForIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = SpawnArrestedHaulHelper(scene);

        pawn.Kill(new DamageInfo(DamageDefOf.ExecutionCut, 9999f, instigator: scene.Negotiator));

        ExpectLost(pawn, "executed");
        ExpectLostLetter(pawn, DiedLetter);
    }

    [Test]
    public static void AnArrestedHaulHelperDyingInCustodyIsChargedFor()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = SpawnArrestedHaulHelper(scene);

        pawn.Kill(null);

        ExpectLost(pawn, "who died in custody");
        ExpectLostLetter(pawn, DiedLetter);
    }

    [Test]
    public static void RecruitingAnArrestedHaulHelperChargesForIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = SpawnArrestedHaulHelper(scene);

        RecruitUtility.Recruit(pawn, Faction.OfPlayer, scene.Negotiator);

        ExpectLost(pawn, "recruited");
        ExpectLostLetter(pawn, KeptLetter);
    }

    [Test]
    public static void SellingAnArrestedHaulHelperChargesForIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = SpawnArrestedHaulHelper(scene);

        pawn.PreTraded(TradeAction.PlayerSells, scene.Negotiator, scene.TradeShip);

        ExpectLost(pawn, "sold");
        ExpectLostLetter(pawn, KeptLetter);
    }

    [Test]
    public static void ReleasingAnArrestedHaulHelperIsntChargedFor()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = SpawnArrestedHaulHelper(scene);

        GenGuest.PrisonerRelease(pawn);

        Expect.IsEmpty(GameComponent.LostHaulHelpers, "Releasing a haul helper is charged for");
    }

    // An arrested haul helper who walks off the map has returned to the guild: they're no longer
    // owed back, charged for, or waited for by an amends shuttle.
    [Test]
    public static void AnArrestedHaulHelperEscapingCountsAsReturned()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = SpawnArrestedHaulHelper(scene);

        pawn.ExitMap(false, Rot4.Invalid);
        foreach (
            var colonist in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_Colonists
        )
        {
            colonist.needs?.mood?.thoughts.memories.RemoveMemoriesOfDef(
                ThoughtDefOf.ColonyPrisonerEscaped
            );
        }

        Expect.IsFalse(
            GameComponent.ArrestedHaulHelpers.Contains(pawn),
            "An escaped haul helper is still owed back"
        );
        Expect.IsEmpty(GameComponent.LostHaulHelpers, "An escaped haul helper is charged for");
        Expect.IsFalse(pawn.IsPrisonerOfColony, "An escaped haul helper is still a prisoner");
        List<Pawn> requiredPawns = [pawn];
        CompTradeShuttle.ReleaseUnavailableRequiredPawns(requiredPawns, new ThingOwner<Thing>());
        Expect.IsEmpty(requiredPawns, "An amends shuttle still waits for an escaped haul helper");
    }

    // Each lost haul helper adds what the trader would charge for it to the silver owed.
    [Test]
    public static void MakingAmendsChargesForEachLostHaulHelper()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Blacklist();
        var nominalFee = WealthUtility.PlayerWealth * 0.01f;

        LostHaulHelper first = new() { name = "First", marketValue = 1200f };
        LostHaulHelper second = new() { name = "Second", marketValue = 600f };
        GameComponent.LostHaulHelpers.AddRange([first, second]);
        var dialog = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator);
        var text = dialog.curNode.text.RawText;
        foreach (var lost in new[] { first, second })
        {
            Expect.IsTrue(
                text.Contains(lost.name, StringComparison.Ordinal),
                $"The amends offer doesn't charge for {lost.name}: {text}"
            );
        }

        var silver = AcceptAmendsAndReadSilverOwed(scene);

        var expected = BuyPrice(scene, first) + BuyPrice(scene, second);
        Expect.IsTrue(
            expected > 0f && Mathf.Abs(silver - nominalFee - expected) <= 1f,
            $"Two lost haul helpers added {silver - nominalFee} silver instead of {expected}"
        );
        var quest = GameComponent.AmendsQuest;
        Expect.IsTrue(
            quest?.description.RawText.Contains(
                "would cost to buy from a trader",
                StringComparison.Ordinal
            ) ?? false,
            $"The quest doesn't mention the lost haul helpers: {quest?.description.RawText}"
        );
    }

    [Test]
    public static void MakingAmendsForgivesOnlyTheLostHaulHelpersPaidFor()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Blacklist();
        GameComponent.LostHaulHelpers.Add(new() { name = "Paid", marketValue = 500f });
        _ = AcceptAmendsAndReadSilverOwed(scene);
        GameComponent.LostHaulHelpers.Add(new() { name = "Unpaid", marketValue = 500f });

        Forgive();

        Expect.AreEqual(
            "Unpaid",
            GameComponent.LostHaulHelpers.SingleOrDefault()?.name,
            "Making amends didn't settle exactly the haul helpers it paid for"
        );
        Expect.AreEqual(
            Standing.Blacklisted,
            GameComponent.Standing,
            "The colony was forgiven while a lost haul helper is unpaid for"
        );
        ExpectAmendsMadeLetter(StillBlacklisted);
    }

    [Test]
    public static void ArrestingAHaulHelperAfterAmendsAreOfferedKeepsTheColonyBlacklisted()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Blacklist();
        GameComponent.LostHaulHelpers.Add(new() { name = "Paid", marketValue = 500f });
        _ = AcceptAmendsAndReadSilverOwed(scene);
        var pawn = SpawnArrestedHaulHelper(scene);

        Forgive();

        Expect.AreEqual(
            Standing.Blacklisted,
            GameComponent.Standing,
            "The colony was forgiven while holding a haul helper prisoner"
        );
        Expect.IsTrue(
            GameComponent.BlacklistedForHaulHelper,
            "The colony is no longer blacklisted for the arrest"
        );
        Expect.IsTrue(
            GameComponent.ArrestedHaulHelpers.Contains(pawn),
            "The arrested haul helper is no longer owed back"
        );
        ExpectAmendsMadeLetter(StillBlacklisted);
    }

    [Test]
    public static void MakingAmendsForAllLostHaulHelpersForgivesTheColony()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        Blacklist();
        GameComponent.LostHaulHelpers.Add(new() { name = "Paid", marketValue = 500f });
        _ = AcceptAmendsAndReadSilverOwed(scene);

        Forgive();

        Expect.IsEmpty(GameComponent.LostHaulHelpers, "A paid-for haul helper is still owed");
        Expect.AreEqual(Standing.Forgiven, GameComponent.Standing, "The colony wasn't forgiven");
        ExpectAmendsMadeLetter(GoodStanding);
    }

    private const string StillBlacklisted = "remain blacklisted";
    private const string GoodStanding = "good standing";

    // Expects exactly one 'Amends made' letter to have arrived, saying `expected` and not the other
    // outcome.
    private static void ExpectAmendsMadeLetter(string expected)
    {
        var texts = Find
            .LetterStack.LettersListForReading.OfType<ChoiceLetter>()
            .Where(letter => letter.Label.Resolve() == "Amends made")
            .Select(letter => letter.Text.Resolve())
            .ToList();
        Expect.AreEqual(1, texts.Count, "Not exactly one 'Amends made' letter arrived");
        var text = texts.FirstOrDefault() ?? "";
        var unexpected = expected == StillBlacklisted ? GoodStanding : StillBlacklisted;
        Expect.IsTrue(
            text.Contains(expected, StringComparison.Ordinal)
                && !text.Contains(unexpected, StringComparison.Ordinal),
            $"The 'Amends made' letter doesn't say '{expected}': {text}"
        );
    }

    private static void Blacklist()
    {
        GameComponent.Standing = Standing.Blacklisted;
        GameComponent.BlacklistedForShuttle = false;
        GameComponent.BlacklistedForHaulHelper = true;
        GameComponent.LostHaulHelpers.Clear();
        GameComponent.ArrestedHaulHelpers.Clear();
    }

    private static float BuyPrice(TradeScene scene, LostHaulHelper lost) =>
        Dialog_PayBlacklistRemovalFee.ComputeBuyPrice(
            lost.marketValue,
            scene
                .TradeShip.TraderKind.PriceTypeFor(
                    HaulHelperDefOf.ROT_HaulHelperPawn.race,
                    TradeAction.PlayerBuys
                )
                .PriceMultiplier(),
            Find.Storyteller.difficulty.tradePriceFactorLoss,
            scene.Negotiator.GetStatValue(StatDefOf.TradePriceImprovement)
        );

    // Accepts the amends offer and returns the silver its shuttle requires.
    private static int AcceptAmendsAndReadSilverOwed(TradeScene scene)
    {
        var dialog = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator);
        dialog.curNode.options[0].action();
        var quest = GameComponent.AmendsQuest;
        Expect.IsNotNull(quest, "Offering amends didn't start the amends quest");
        var shuttle = quest
            ?.PartsListForReading.OfType<QuestPart_ReturnHaulHelperPrisoners>()
            .FirstOrDefault()
            ?.shuttle;
        return shuttle
                ?.TryGetComp<CompShuttle>()
                .requiredItems.Where(item => item.ThingDef == RimWorld.ThingDefOf.Silver)
                .Sum(item => item.Count)
            ?? 0;
    }

    // Runs the amends quest's forgiving, as its shuttle leaving loaded does.
    private static void Forgive()
    {
        var part = GameComponent
            .AmendsQuest?.PartsListForReading.OfType<QuestPart_ForgivePlayerFactionInOrbitalTrade>()
            .FirstOrDefault();
        Expect.IsNotNull(part, "The amends quest doesn't forgive the colony");
        part?.Notify_QuestSignalReceived(new Signal(part.inSignal));
    }
}
