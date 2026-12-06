namespace RealisticOrbitalTrade.Patch;

/// <summary>
/// Why accepting a deal is refused, with whatever the refusal needs to explain itself.
/// </summary>
[TaggedUnions.TaggedUnion]
internal abstract partial class AcceptRejection
{
    private AcceptRejection() { }

    public sealed class BelowThreshold : AcceptRejection;

    public sealed class OverOutgoingCapacity : AcceptRejection;

    public sealed class OverIncomingCapacity : AcceptRejection;

    public sealed class CannotAfford : AcceptRejection;

    /// <summary>
    /// The deal sells <c>Amount</c> more of <c>Tradeable</c> than is loaded on the departing
    /// shuttle.
    /// </summary>
    [TaggedUnions.NoImplicitOperator]
    public sealed partial class CantChangeLoadedGoods(Tradeable Tradeable, int Amount)
        : AcceptRejection;

    public sealed class FullCancellation : AcceptRejection;

    /// <summary>A new trade hires haul helpers and exchanges nothing else.</summary>
    public sealed class OnlyHaulHelpers : AcceptRejection;
}
