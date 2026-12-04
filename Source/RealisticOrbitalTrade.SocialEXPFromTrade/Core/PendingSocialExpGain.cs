namespace RealisticOrbitalTrade.SocialEXPFromTrade;

/// <summary>
/// The buy/sell values Social Experience from Trade's own prefix already computed
/// for one <c>TradeDeal.TryExecute</c> call, held back until ROT knows whether the trade actually
/// got delivered. Deferring more than once for the same <see cref="TradeAgreement"/> sums the
/// values; a renegotiation replaces them instead (see <see cref="SocialExpGrantTracker.Renegotiate"/>).
/// </summary>
internal readonly record struct PendingSocialExpGain(float BuyValue, float SellValue, bool Inspired)
{
    internal PendingSocialExpGain Accumulate(float buyValue, float sellValue, bool inspired) =>
        new(BuyValue + buyValue, SellValue + sellValue, Inspired || inspired);

    /// <summary>
    /// Mirrors Social Experience from Trade's own base experience formula.
    /// </summary>
    internal float ComputeExperience(
        float buyingMultiplier,
        float sellingMultiplier,
        float inspiredMultiplier
    )
    {
        var experience = (BuyValue * buyingMultiplier) + (SellValue * sellingMultiplier);
        if (Inspired)
        {
            experience *= inspiredMultiplier;
        }
        return experience;
    }

    /// <summary>
    /// Mirrors how Social Experience from Trade applies its daily learning limit setting. Returns
    /// the amount to pass to a single <c>Learn</c> call, which multiplies all of it by
    /// <paramref name="learnRate"/>.
    /// </summary>
    /// <param name="experience">The result of <see cref="ComputeExperience"/>.</param>
    /// <param name="respectDailyLimit">Their <c>RespectDailyLearningLimit</c> setting.</param>
    /// <param name="learnedToday">The skill's <c>xpSinceMidnight</c>.</param>
    /// <param name="learnRate">The skill's current <c>LearnRateFactor</c>, which already includes
    /// the game's reduction if <paramref name="saturated"/>.</param>
    /// <param name="saturated">The skill's <c>LearningSaturatedToday</c>.</param>
    internal static float ApplyDailyLimit(
        float experience,
        bool respectDailyLimit,
        float learnedToday,
        float learnRate,
        bool saturated
    )
    {
        if (!respectDailyLimit)
        {
            return saturated ? experience / SkillRecord.SaturatedLearningFactor : experience;
        }

        if (learnedToday >= SkillRecord.MaxFullRateXpPerDay)
        {
            return experience;
        }

        var untilLimit = (SkillRecord.MaxFullRateXpPerDay - learnedToday) / learnRate;
        var belowLimit = Math.Min(untilLimit, experience);
        return belowLimit + ((experience - belowLimit) * SkillRecord.SaturatedLearningFactor);
    }
}
