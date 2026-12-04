using DevTools.Testing;
using RealisticOrbitalTrade.Tests;
using ExpSettings = SocialEXPFromTrade.Settings;

namespace RealisticOrbitalTrade.SocialEXPFromTrade.Tests;

// What a live negotiator learns, and is reported to have learned, when held-back experience is
// granted, under Social Experience from Trade's daily learning limit setting.
[TestFixture(TestType.Playing)]
internal sealed class SocialExpDailyLimitTests
{
    [Test]
    public static void RespectedLimitReducesOnlyThePartPastIt() =>
        GrantAndExpect(respectLimit: true, learnedToday: 3000f, fullGain: 2000f, gain: 1200f);

    [Test]
    public static void RespectedLimitAlreadyReachedReducesEverything() =>
        GrantAndExpect(respectLimit: true, learnedToday: 5000f, fullGain: 1000f, gain: 200f);

    [Test]
    public static void IgnoredLimitGrantsInFullWhenGoingPastIt() =>
        GrantAndExpect(respectLimit: false, learnedToday: 3000f, fullGain: 2000f, gain: 2000f);

    [Test]
    public static void IgnoredLimitGrantsInFullWhenAlreadyReached() =>
        GrantAndExpect(respectLimit: false, learnedToday: 5000f, fullGain: 1000f, gain: 1000f);

    // fullGain is what the negotiator would learn from the trade if there were no daily limit.
    private static void GrantAndExpect(
        bool respectLimit,
        float learnedToday,
        float fullGain,
        float gain
    )
    {
        var previousRespectLimit = ExpSettings.RespectDailyLearningLimit;
        var previousNotify = ExpSettings.NotifyPlayer;
        var previousSellingMultiplier = ExpSettings.SellingMultiplier;
        using var scene = new TradeScene(Find.CurrentMap);
        SocialExpGrantTracker.Reset();
        Messages.Clear();
        try
        {
            ExpSettings.RespectDailyLearningLimit = respectLimit;
            ExpSettings.NotifyPlayer = true;
            ExpSettings.SellingMultiplier = 1f;

            var negotiator = scene.Negotiator;
            var social = negotiator.skills.GetSkill(SkillDefOf.Social);
            social.xpSinceMidnight = 0f;
            var fullLearnRate = social.LearnRateFactor(false);
            social.xpSinceMidnight = learnedToday;

            var agreement = new TradeAgreement { negotiator = negotiator };
            SocialExpGrantTracker.Defer(agreement, 0f, fullGain / fullLearnRate, false);
            SocialExpGrantTracker.Resolve(agreement, true);

            var learned = social.xpSinceMidnight - learnedToday;
            Expect.LessThan(Math.Abs(learned - gain), 0.1f, $"Learned {learned}, not {gain}");

            string notification = "SocialEXPFromTrade.Notification".Translate(
                negotiator.LabelShort,
                Math.Round(gain, 0)
            );
            Expect.IsTrue(
                Messages.liveMessages.Any(message => message.text == notification),
                $"No message saying: {notification}"
            );
        }
        finally
        {
            ExpSettings.RespectDailyLearningLimit = previousRespectLimit;
            ExpSettings.NotifyPlayer = previousNotify;
            ExpSettings.SellingMultiplier = previousSellingMultiplier;
            SocialExpGrantTracker.Reset();
            Messages.Clear();
        }
    }
}
