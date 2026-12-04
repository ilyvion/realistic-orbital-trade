using Waylith.Injection;

namespace RealisticOrbitalTrade;

internal class TradeShipData : IExposable
{
    // Used by the various patch methods to get a trade agreement started
    public static TradeAgreement? tradeAgreementForQuest;

    public int ticksUntilCommsClosed = -1;
    public TradeAgreement? activeTradeAgreement;

    public int minimumTradeThreshold;

    public TradeShipData(TradeShip tradeShip, bool getting)
    {
        RealisticOrbitalTradeMod.Instance.LogVerboseMessage(() =>
            $"Instantiating new TradeShipData instance for {tradeShip} (getting? {getting})"
        );

        minimumTradeThreshold = Settings.GenerateDeviatingMinimumTradeThreshold();

        if (!getting)
        {
            tradeShip.SetData(this);
        }
    }

    public bool HasActiveTradeAgreement => activeTradeAgreement != null;

    public static void EndTradeAgreementIfExists()
    {
        if (tradeAgreementForQuest != null)
        {
            RealisticOrbitalTradeGameComponent.Current.EndTradeAgreement(tradeAgreementForQuest);
            tradeAgreementForQuest = null;
        }
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref ticksUntilCommsClosed, "ticksUntilCommsClosed", 0);
        Scribe_References.Look(ref activeTradeAgreement, "activeTradeAgreement");
        Scribe_Values.Look(ref minimumTradeThreshold, "minimumTradeThreshold", -1);

        if (Scribe.mode == LoadSaveMode.PostLoadInit && minimumTradeThreshold == -1)
        {
            minimumTradeThreshold = Settings.GenerateDeviatingMinimumTradeThreshold();
        }
    }

    public override string ToString()
    {
        const string Null = "<null>";
        return $"{{ticksUntilCommsClosed={ticksUntilCommsClosed}, activeTradeAgreement={activeTradeAgreement?.GetUniqueLoadID() ?? Null}}}";
    }
}

// An injected field accessor's body never reads its receiver.
#pragma warning disable CA1822 // Mark members as static
internal static class TradeShipExtensions
{
    extension(TradeShip tradeShip)
    {
        // No Initializer: on 1.7 it runs inside TradeShip's constructors, and a ship being loaded
        // has no def yet, so CreateData's log message would throw.
        [InjectedField]
        private TradeShipData? Data
        {
            get => throw new InvalidOperationException("not injected");
            set => throw new InvalidOperationException("not injected");
        }
    }

    internal static void SetData(this TradeShip tradeShip, TradeShipData tradeShipData) =>
        tradeShip.Data = tradeShipData;

    public static TradeShipData GetData(this TradeShip tradeShip) =>
        tradeShip.Data ??= CreateData(tradeShip);

    private static TradeShipData CreateData(TradeShip tradeShip)
    {
        RealisticOrbitalTradeMod.Instance.LogVerboseMessage(() =>
            $"Generating new TradeShipData value for {tradeShip} ({tradeShip.GetHashCode()} -- {tradeShip.GetUniqueLoadID()})"
        );
        return new(tradeShip, true);
    }
}
#pragma warning restore CA1822 // Mark members as static
