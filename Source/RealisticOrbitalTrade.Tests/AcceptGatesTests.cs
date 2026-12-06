using DevTools.Testing;
using RealisticOrbitalTrade.Patch;

namespace RealisticOrbitalTrade.Tests;

// Rimworld_TradeDeal_TryExecute.EvaluateAcceptGates decides which check refuses a deal, in the
// order the checks run. Every scenario starts from a deal that passes and changes one input.
[TestFixture(TestType.MainMenu)]
internal sealed class AcceptGatesTests
{
    private static readonly List<List<(int lineId, int count)>> OneShuttle =
    [
        [],
    ];

    private static void ExpectAccepted(AcceptRejection? rejection) => Expect.IsNull(rejection);

    private static void ExpectRefused<TRejection>(AcceptRejection? rejection)
        where TRejection : AcceptRejection =>
        Expect.AreEqual(typeof(TRejection), rejection?.GetType());

    private static AcceptRejection? Evaluate(
        bool useThreshold = false,
        float combinedValue = 0f,
        float threshold = 0f,
        List<List<(int lineId, int count)>>? plan = null,
        int? shuttleLimit = null,
        List<List<(int lineId, int count)>>? incomingPlan = null,
        bool boughtItemTooHeavy = false,
        bool isRenegotiation = false,
        bool canAfford = true,
        bool departing = false,
        (Tradeable tradeable, int amount)? loadedGoodsIncrease = null,
        bool isFullCancellation = false,
        bool hiresOnlyHaulHelpers = false
    ) =>
        Rimworld_TradeDeal_TryExecute.EvaluateAcceptGates(
            useThreshold,
            combinedValue,
            threshold,
            plan ?? OneShuttle,
            shuttleLimit,
            boughtItemTooHeavy ? null : incomingPlan ?? OneShuttle,
            isRenegotiation,
            canAfford,
            departing,
            loadedGoodsIncrease,
            isFullCancellation,
            hiresOnlyHaulHelpers
        );

    [Test]
    public static void DealThatPassesEveryGateIsAccepted() => ExpectAccepted(Evaluate());

    [Test]
    public static void ValueBelowThresholdIsRefused() =>
        ExpectRefused<AcceptRejection.BelowThreshold>(
            Evaluate(useThreshold: true, combinedValue: 99f, threshold: 100f)
        );

    [Test]
    public static void ValueEqualToThresholdIsAccepted() =>
        ExpectAccepted(Evaluate(useThreshold: true, combinedValue: 100f, threshold: 100f));

    [Test]
    public static void ThresholdIsIgnoredWhenNotInUse() =>
        ExpectAccepted(Evaluate(useThreshold: false, combinedValue: 0f, threshold: 100f));

    [Test]
    public static void ThresholdIsReportedBeforeCapacity() =>
        ExpectRefused<AcceptRejection.BelowThreshold>(
            Evaluate(
                useThreshold: true,
                combinedValue: 0f,
                threshold: 100f,
                plan: null,
                boughtItemTooHeavy: true
            )
        );

    [Test]
    public static void ItemTooHeavyForAShuttleIsRefused() =>
        ExpectRefused<AcceptRejection.OverOutgoingCapacity>(
            Rimworld_TradeDeal_TryExecute.EvaluateAcceptGates(
                false,
                0f,
                0f,
                null,
                null,
                OneShuttle,
                false,
                true,
                false,
                null,
                false,
                false
            )
        );

    [Test]
    public static void RenegotiationNeedingMoreShuttlesThanWereSentIsRefused() =>
        ExpectRefused<AcceptRejection.OverOutgoingCapacity>(
            Evaluate(
                plan:
                [
                    [],
                    [],
                ],
                shuttleLimit: 1,
                isRenegotiation: true
            )
        );

    [Test]
    public static void RenegotiationUsingExactlyTheShuttlesSentIsAccepted() =>
        ExpectAccepted(
            Evaluate(
                plan:
                [
                    [],
                    [],
                ],
                shuttleLimit: 2,
                isRenegotiation: true
            )
        );

    [Test]
    public static void OutgoingCapacityIsReportedBeforeIncomingCapacity() =>
        ExpectRefused<AcceptRejection.OverOutgoingCapacity>(
            Evaluate(
                plan:
                [
                    [],
                    [],
                ],
                shuttleLimit: 1,
                boughtItemTooHeavy: true
            )
        );

    [Test]
    public static void BoughtItemTooHeavyForAShuttleIsRefused() =>
        ExpectRefused<AcceptRejection.OverIncomingCapacity>(Evaluate(boughtItemTooHeavy: true));

    [Test]
    public static void PurchaseNeedingSeveralShuttlesIsAccepted() =>
        ExpectAccepted(
            Evaluate(
                incomingPlan:
                [
                    [],
                    [],
                ]
            )
        );

    [Test]
    public static void RenegotiatingAPurchaseOntoMoreShuttlesIsAccepted() =>
        ExpectAccepted(
            Evaluate(
                incomingPlan:
                [
                    [],
                    [],
                    [],
                ],
                isRenegotiation: true
            )
        );

    [Test]
    public static void UnaffordableRenegotiationIsRefused() =>
        ExpectRefused<AcceptRejection.CannotAfford>(
            Evaluate(isRenegotiation: true, canAfford: false)
        );

    [Test]
    public static void IncreasingLoadedGoodsAfterDepartureIsRefused() =>
        ExpectRefused<AcceptRejection.CantChangeLoadedGoods>(
            Evaluate(
                isRenegotiation: true,
                departing: true,
                loadedGoodsIncrease: (new Tradeable(), 1)
            )
        );

    [Test]
    public static void LoadedGoodsRefusalNamesWhatWasIncreasedAndByHowMuch()
    {
        Tradeable tradeable = new();

        var rejection =
            Evaluate(isRenegotiation: true, departing: true, loadedGoodsIncrease: (tradeable, 3))
            as AcceptRejection.CantChangeLoadedGoods;

        Expect.ReferencesAreEqual(tradeable, rejection?.Tradeable);
        Expect.AreEqual(3, rejection?.Amount);
    }

    [Test]
    public static void ReducingLoadedGoodsAfterDepartureIsAccepted() =>
        ExpectAccepted(Evaluate(isRenegotiation: true, departing: true, loadedGoodsIncrease: null));

    [Test]
    public static void IncreasingSoldGoodsIsAllowedWhenNotRenegotiatingBecauseOfDeparture() =>
        ExpectAccepted(
            Evaluate(
                isRenegotiation: true,
                departing: false,
                loadedGoodsIncrease: (new Tradeable(), 1)
            )
        );

    [Test]
    public static void CancellingEverythingInARenegotiationAsksForConfirmation() =>
        ExpectRefused<AcceptRejection.FullCancellation>(
            Evaluate(isRenegotiation: true, isFullCancellation: true)
        );

    [Test]
    public static void EmptyNewTradeIsNotTreatedAsACancellation() =>
        ExpectAccepted(Evaluate(isRenegotiation: false, isFullCancellation: true));

    [Test]
    public static void RenegotiationOnlyGatesAreSkippedForANewTrade() =>
        ExpectAccepted(
            Evaluate(
                isRenegotiation: false,
                canAfford: false,
                departing: true,
                loadedGoodsIncrease: (new Tradeable(), 1)
            )
        );

    [Test]
    public static void AffordabilityIsReportedBeforeLoadedGoodsChange() =>
        ExpectRefused<AcceptRejection.CannotAfford>(
            Evaluate(
                isRenegotiation: true,
                canAfford: false,
                departing: true,
                loadedGoodsIncrease: (new Tradeable(), 1),
                isFullCancellation: true
            )
        );

    [Test]
    public static void NewTradeHiringOnlyHaulHelpersAsksForConfirmation() =>
        ExpectRefused<AcceptRejection.OnlyHaulHelpers>(Evaluate(hiresOnlyHaulHelpers: true));

    [Test]
    public static void RenegotiationIsNotAskedAboutHiringOnlyHaulHelpers() =>
        ExpectAccepted(Evaluate(isRenegotiation: true, hiresOnlyHaulHelpers: true));

    [Test]
    public static void ThresholdIsReportedBeforeHiringOnlyHaulHelpers() =>
        ExpectRefused<AcceptRejection.BelowThreshold>(
            Evaluate(
                useThreshold: true,
                combinedValue: 0f,
                threshold: 100f,
                hiresOnlyHaulHelpers: true
            )
        );
}
