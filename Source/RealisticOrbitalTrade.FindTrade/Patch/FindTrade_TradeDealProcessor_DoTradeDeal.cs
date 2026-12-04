using MGAutoSell;
using RealisticOrbitalTrade.Patch;

namespace RealisticOrbitalTrade.FindTrade.Patch;

/// <summary>
/// Fits the deal Find / Trade's auto barter job builds to ROT's accept gates in
/// <see cref="TradeDeal.TryExecute"/>, which would otherwise reject it with an on-screen message
/// and leave the ship untraded for its stay: things too heavy for a shuttle are left out of the
/// deal before Find / Trade picks what to trade, and a deal below the minimum trade threshold is
/// emptied so Find / Trade doesn't execute it. Find / Trade sells whole junk stacks, so what it
/// picks, in a barter pass or on a trade dialog it fills in, is also cut to the colony stock no
/// other trade agreement still needs.
/// </summary>
[HarmonyPatch(typeof(TradeDealProcessor), nameof(TradeDealProcessor.DoTradeDeal))]
internal static class FindTrade_TradeDealProcessor_DoTradeDeal
{
    private static void Prefix(TradeDeal deal)
    {
        if (
            !FindTrade_TradeDealProcessor_DoTradeShips.IsTrading
            || TradeSession.trader is not TradeShip
        )
        {
            return;
        }

        var massCapacity = Rimworld_Dialog_Trade_DoWindowContents.ShuttleMassCapacity;
        // The agreement that Rimworld_TradeDeal_TryExecute starts takes this setting
        var boughtByShuttle = !Settings._deliverItemsViaDropPod;
        _ = deal.AllTradeables.RemoveAll(tradeable =>
            IsTooHeavyForShuttle(
                tradeable.IsCurrency,
                tradeable.thingsColony.Select(CargoMass),
                tradeable.thingsTrader.Select(CargoMass),
                massCapacity,
                boughtByShuttle
            )
        );
    }

    internal static bool IsTooHeavyForShuttle(
        bool isCurrency,
        IEnumerable<float> colonyUnitMasses,
        IEnumerable<float> traderUnitMasses,
        float massCapacity,
        bool boughtByShuttle
    ) =>
        !isCurrency
        && (
            colonyUnitMasses.Any(mass => mass > massCapacity)
            || (boughtByShuttle && traderUnitMasses.Any(mass => mass > massCapacity))
        );

    private static void Postfix(TradeDeal deal)
    {
        // Also on the trade dialogs Find / Trade fills in when they open
        LeaveOutWithheldStock(deal);
        if (
            !FindTrade_TradeDealProcessor_DoTradeShips.IsTrading
            || TradeSession.trader is not TradeShip tradeShip
            || !Settings._useMinimumTradeThreshold
        )
        {
            return;
        }

        var combinedTradeValue = Rimworld_Dialog_Trade_DoWindowContents.CalculateCombinedTradeValue(
            deal
        );
        var minimumTradeThreshold = tradeShip.GetData().minimumTradeThreshold;
        if (!IsBelowMinimumTradeThreshold(combinedTradeValue, minimumTradeThreshold))
        {
            return;
        }

        RealisticOrbitalTradeMod.Instance.LogVerboseMessage(() =>
            $"Skipping Find / Trade barter with {tradeShip.TraderName}: trade value "
            + $"{combinedTradeValue} is below the minimum trade threshold {minimumTradeThreshold}"
        );
        foreach (var tradeable in deal.AllTradeables)
        {
            tradeable.ForceTo(0);
        }
    }

    // An empty deal is left alone; Find / Trade doesn't execute it anyway
    internal static bool IsBelowMinimumTradeThreshold(
        float combinedTradeValue,
        int minimumTradeThreshold
    ) => combinedTradeValue != 0f && combinedTradeValue < minimumTradeThreshold;

    private static void LeaveOutWithheldStock(TradeDeal deal)
    {
        var changed = false;
        foreach (var tradeable in deal.AllTradeables)
        {
            var sellable = tradeable.CountHeldBy(Transactor.Colony);
            if (!tradeable.IsCurrency && tradeable.CountToTransfer < -sellable)
            {
                tradeable.ForceTo(-sellable);
                changed = true;
            }
        }
        if (changed)
        {
            deal.UpdateCurrencyCount();
        }
    }

    private static float CargoMass(Thing thing) =>
        thing is Pawn ? TradeAgreement.PawnCargoMass(thing) : thing.GetStatValue(StatDefOf.Mass);
}
