using DevTools.Testing;

namespace RealisticOrbitalTrade.SocialEXPFromTrade.Tests;

// Regression/coverage guard for PendingSocialExpGain: Social Experience from Trade's own postfix
// on TradeDeal.TryExecute grants experience the instant a trade is accepted, which under ROT is
// before delivery actually happens - see SocialEXPFromTrade_TryExecute_Postfix for where this holds
// the buy/sell values back instead of granting immediately. This is the pure accumulation/formula
// logic that deferral relies on, mirroring Social Experience from Trade's own postfix math.
[TestFixture(TestType.MainMenu)]
internal sealed class PendingSocialExpGainTests
{
    [Test]
    public static void AccumulateSumsBuyAndSellValuesSeparately()
    {
        var first = new PendingSocialExpGain(10f, 20f, false);

        var result = first.Accumulate(5f, 7f, false);

        Expect.AreEqual(15f, result.BuyValue);
        Expect.AreEqual(27f, result.SellValue);
    }

    [Test]
    public static void AccumulateStickyKeepsInspiredOnceTrue()
    {
        var first = new PendingSocialExpGain(0f, 0f, true);

        var result = first.Accumulate(0f, 0f, false);

        Expect.AreEqual(true, result.Inspired);
    }

    [Test]
    public static void AccumulateSetsInspiredWhenTheNewContributionIsInspired()
    {
        var first = new PendingSocialExpGain(0f, 0f, false);

        var result = first.Accumulate(0f, 0f, true);

        Expect.AreEqual(true, result.Inspired);
    }

    [Test]
    public static void ComputeExperienceAppliesBuyingAndSellingMultipliersSeparately()
    {
        var pending = new PendingSocialExpGain(BuyValue: 10f, SellValue: 20f, Inspired: false);

        var result = pending.ComputeExperience(
            buyingMultiplier: 2f,
            sellingMultiplier: 3f,
            inspiredMultiplier: 5f
        );

        // (10 * 2) + (20 * 3) = 80; inspiredMultiplier is not applied since Inspired is false.
        Expect.AreEqual(80f, result);
    }

    [Test]
    public static void ComputeExperienceAppliesInspiredMultiplierToTheCombinedTotal()
    {
        var pending = new PendingSocialExpGain(BuyValue: 10f, SellValue: 20f, Inspired: true);

        var result = pending.ComputeExperience(
            buyingMultiplier: 2f,
            sellingMultiplier: 3f,
            inspiredMultiplier: 5f
        );

        // ((10 * 2) + (20 * 3)) * 5 = 400
        Expect.AreEqual(400f, result);
    }

    // Limit respected: in full up to 4000 learned today, a fifth of the rest. The learning rate
    // decides how much experience it takes to get there.
    [TestCase(1000f, true, 0f, 1f, false, ExpectedResult = 1000f)]
    [TestCase(1000f, true, 3000f, 1f, false, ExpectedResult = 1000f)]
    [TestCase(2000f, true, 3000f, 1f, false, ExpectedResult = 1200f)]
    [TestCase(2000f, true, 3000f, 2f, false, ExpectedResult = 800f)]
    [TestCase(2000f, true, 3000f, 0.5f, false, ExpectedResult = 2000f)]
    // Limit respected and already reached: the game's own reduction is all that applies.
    [TestCase(1000f, true, 4000f, 1f, false, ExpectedResult = 1000f)]
    [TestCase(1000f, true, 5000f, 0.2f, true, ExpectedResult = 1000f)]
    // Limit ignored: in full even when going past it, and the game's reduction is cancelled out.
    [TestCase(2000f, false, 3000f, 1f, false, ExpectedResult = 2000f)]
    [TestCase(1000f, false, 5000f, 0.2f, true, ExpectedResult = 5000f)]
    // A negotiator who can't learn never reaches the limit.
    [TestCase(1000f, true, 0f, 0f, false, ExpectedResult = 1000f)]
    public static float ApplyDailyLimitFollowsTheSetting(
        float experience,
        bool respectDailyLimit,
        float learnedToday,
        float learnRate,
        bool saturated
    ) =>
        PendingSocialExpGain.ApplyDailyLimit(
            experience,
            respectDailyLimit,
            learnedToday,
            learnRate,
            saturated
        );
}
