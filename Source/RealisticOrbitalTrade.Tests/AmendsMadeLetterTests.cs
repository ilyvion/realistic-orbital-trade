using DevTools.Testing;
using RealisticOrbitalTrade.Dialogs;

namespace RealisticOrbitalTrade.Tests;

// The 'Amends made' letter tells the colony haul helpers stay unavailable when a haul helper
// offense was part of the blacklisting.
[TestFixture(TestType.Playing)]
internal sealed class AmendsMadeLetterTests
{
    private const string HaulHelpers = "haul helpers";

    private static RealisticOrbitalTradeGameComponent GameComponent =>
        RealisticOrbitalTradeGameComponent.Current;

    [Test]
    public static void MentionsHaulHelpersAfterOnlyAHaulHelperOffense()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        GameComponent.BlacklistedForShuttle = false;
        GameComponent.BlacklistedForHaulHelper = true;

        var text = AcceptAmendsAndReadSuccessLetter(scene);

        Expect.IsTrue(
            text.Contains(HaulHelpers, StringComparison.Ordinal),
            $"The letter doesn't mention haul helpers: {text}"
        );
    }

    [Test]
    public static void MentionsHaulHelpersAfterAShuttleAndAHaulHelperOffense()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        GameComponent.BlacklistedForShuttle = true;
        GameComponent.BlacklistedForHaulHelper = true;

        var text = AcceptAmendsAndReadSuccessLetter(scene);

        Expect.IsTrue(
            text.Contains(HaulHelpers, StringComparison.Ordinal),
            $"The letter doesn't mention haul helpers: {text}"
        );
    }

    [Test]
    public static void DoesntMentionHaulHelpersAfterOnlyAShuttleOffense()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        GameComponent.BlacklistedForShuttle = true;
        GameComponent.BlacklistedForHaulHelper = false;

        var text = AcceptAmendsAndReadSuccessLetter(scene);

        Expect.IsNotEmpty(text, "The amends quest has no 'Amends made' letter");
        Expect.IsFalse(
            text.Contains(HaulHelpers, StringComparison.Ordinal),
            $"The letter mentions haul helpers: {text}"
        );
    }

    // Accepts the amends offer, choosing the first way to pay for any shuttle parts, and returns
    // the text of the amends quest's 'Amends made' letter.
    private static string AcceptAmendsAndReadSuccessLetter(TradeScene scene)
    {
        var dialog = new Dialog_PayBlacklistRemovalFee(scene.TradeShip, scene.Negotiator);
        string ready = "RealisticOrbitalTrade.IAmReadyToPay".Translate();
        for (var i = 0; i < 20 && dialog.curNode.options[0].text != ready; i++)
        {
            dialog.curNode.options[0].action();
        }
        Expect.AreEqual(ready, dialog.curNode.options[0].text, "Paying for the parts never ended");
        dialog.curNode.options[0].action();

        var quest = GameComponent.AmendsQuest;
        Expect.IsNotNull(quest, "Offering amends didn't start the amends quest");
        var letter = quest
            ?.PartsListForReading.OfType<QuestPart_Letter>()
            .Select(part => part.letter)
            .OfType<ChoiceLetter>()
            .FirstOrDefault(letter => letter.Label.Resolve() == "Amends made");
        Expect.IsNotNull(letter, "The amends quest has no 'Amends made' letter");
        return letter?.Text.Resolve() ?? "";
    }
}
