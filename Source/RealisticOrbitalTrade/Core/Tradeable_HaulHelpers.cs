namespace RealisticOrbitalTrade;

/// <summary>
/// The trade window row for hiring haul helpers from an orbital trader. A new trade offers up to
/// <see cref="MaxCount"/>; a renegotiation shows the helpers already hired, fixed at their agreed
/// price, since they have already come down.
/// </summary>
internal sealed class Tradeable_HaulHelpers : Tradeable
{
    internal const int MaxCount = 4;

    private readonly float agreedUnitPrice;

    private Tradeable_HaulHelpers(int available, bool agreed, float agreedUnitPrice)
    {
        IsAgreed = agreed;
        this.agreedUnitPrice = agreedUnitPrice;

        var thing = ThingMaker.MakeThing(HaulHelperDefOf.ROT_HaulHelper);
        thing.stackCount = available;
        AddThing(thing, Transactor.Trader);
    }

    internal static Tradeable_HaulHelpers Offer() => new(MaxCount, false, 0f);

    internal static Tradeable_HaulHelpers Agreed(int count, float unitPrice)
    {
        var tradeable = new Tradeable_HaulHelpers(count, true, unitPrice);
        tradeable.ForceTo(count);
        return tradeable;
    }

    internal bool IsAgreed { get; }

    public override bool TraderWillTrade => true;

    public override bool Interactive => !IsAgreed;

    public override float GetPriceFor(TradeAction action) =>
        IsAgreed && action == TradeAction.PlayerBuys ? agreedUnitPrice : base.GetPriceFor(action);

    public override void ResolveTrade()
    {
        if (IsAgreed || ActionToDo != TradeAction.PlayerBuys)
        {
            return;
        }

        var tradeAgreement = TradeShipData.tradeAgreementForQuest;
        if (tradeAgreement == null || tradeAgreement.tradeShip != TradeSession.trader)
        {
            return;
        }

        tradeAgreement.haulHelperCount = CountToTransferToSource;
        tradeAgreement.haulHelperUnitPrice = GetPriceFor(TradeAction.PlayerBuys);
    }

    /// <summary>
    /// Moves the haul helper row of a trade window's sorted rows, if it has one, to the top.
    /// </summary>
    internal static void MoveToTop<T>(IList<T> rows, Func<T, Tradeable> tradeableOf)
    {
        if (rows.Count == 0 || tradeableOf(rows[0]) is Tradeable_HaulHelpers)
        {
            return;
        }

        for (var i = 1; i < rows.Count; i++)
        {
            if (tradeableOf(rows[i]) is Tradeable_HaulHelpers)
            {
                var row = rows[i];
                rows.RemoveAt(i);
                rows.Insert(0, row);
                return;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="tradeables"/> hire haul helpers and exchange nothing else.
    /// </summary>
    internal static bool HiresOnlyHaulHelpers(List<Tradeable> tradeables) =>
        tradeables.Any(t => t is Tradeable_HaulHelpers { CountToTransfer: not 0 })
        && TradeAgreement.IsFullCancellation(tradeables);

    /// <summary>
    /// Whether a trade window opened for <paramref name="tradeAgreement"/> offers haul helpers:
    /// only for a new trade with the orbital trader the window is open for, and only until the
    /// colony has arrested or killed one.
    /// </summary>
    internal static bool IsOffered(
        TradeAgreement? tradeAgreement,
        ITrader? trader,
        bool giftMode,
        Func<bool> haulHelpersBanned
    ) =>
        tradeAgreement is { tradeDeliveryMethod: null }
        && tradeAgreement.tradeShip == trader
        && !giftMode
        && !haulHelpersBanned();
}
