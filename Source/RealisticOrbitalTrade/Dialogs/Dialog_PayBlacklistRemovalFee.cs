using ilyvion.Laboratory.UI;
using RealisticOrbitalTrade.HaulHelpers;
using RealisticOrbitalTrade.Quests;
using RimWorld.QuestGen;
using RwThingDefOf = RimWorld.ThingDefOf;

namespace RealisticOrbitalTrade.Dialogs;

internal class Dialog_PayBlacklistRemovalFee : Dialog_NodeTree
{
    private enum PayWith
    {
        Parts,
        Silver,
    }

    private const float LaborCost = 350f;

    private readonly TradeShip _tradeShip;
    private readonly Pawn _negotiator;
    private readonly List<ThingDefCountClass> _thingDefCounts;
    private readonly Dictionary<ThingDef, PayWith> _payForPartsWith = [];

    // A blacklisting from before its reason was recorded was for destroying a shuttle.
    private readonly bool _forShuttle;
    private readonly bool _forHaulHelper;
    private readonly List<Pawn> _prisonersToReturn;

    // Prisoners no shuttle can land for, such as ones travelling with a caravan.
    private readonly List<Pawn> _prisonersOnNoMap;
    private readonly List<LostHaulHelper> _lostHaulHelpers;

    private ThingDefCountClass? CurrentThing =>
        _thingDefCounts.FirstOrDefault(t => !_payForPartsWith.ContainsKey(t.thingDef));
    private IEnumerable<(ThingDefCountClass thingDefCount, PayWith payWith)> ThingDefPayments =>
        _thingDefCounts
            .Select(t =>
            {
                var contains = _payForPartsWith.TryGetValue(t.thingDef, out var payWith);
                return (t, contains, payWith);
            })
            .Where(c => c.contains)
            .Select(c => (c.t, c.payWith));

    public Dialog_PayBlacklistRemovalFee(TradeShip tradeShip, Pawn negotiator)
        : base(new(""))
    {
        _tradeShip = tradeShip;
        _negotiator = negotiator;

        var gameComponent = RealisticOrbitalTradeGameComponent.Current;
        _forHaulHelper = gameComponent.BlacklistedForHaulHelper;
        _forShuttle = gameComponent.BlacklistedForShuttle || !_forHaulHelper;
        _prisonersToReturn = HaulHelperUtility.PrisonersToReturn();
        _prisonersOnNoMap = [.. _prisonersToReturn.Where(pawn => pawn.MapHeld == null)];
        _lostHaulHelpers = [.. gameComponent.LostHaulHelpers];

        _thingDefCounts = !_forShuttle
            ? []
            :
            [
                .. ThingDefOf.ROT_TradeShuttle.killedLeavings.Select(i =>
                {
                    return i.thingDef == RwThingDefOf.ChunkSlagSteel
                        ? new ThingDefCountClass(RwThingDefOf.Steel, i.count * 15)
                        : i;
                }),
            ];

        SetupNextText();
        SetupNextOptions();
    }

    private float CalculateCostOf(ThingDefCountClass thingDefCount) =>
        CalculateBuyPrice(
            thingDefCount.thingDef,
            thingDefCount.thingDef.BaseMarketValue * thingDefCount.count
        );

    // What the trader would charge to sell the colony the lost haul helper.
    private float CalculateCostOf(LostHaulHelper lostHaulHelper) =>
        CalculateBuyPrice(HaulHelperDefOf.ROT_HaulHelperPawn.race, lostHaulHelper.marketValue);

    private float CalculateBuyPrice(ThingDef thingDef, float totalMarketValue)
    {
        var priceType = _tradeShip.TraderKind.PriceTypeFor(thingDef, TradeAction.PlayerBuys);
        var priceGainNegotiator = _negotiator.GetStatValue(StatDefOf.TradePriceImprovement);

        return ComputeBuyPrice(
            totalMarketValue,
            priceType.PriceMultiplier(),
            Find.Storyteller.difficulty.tradePriceFactorLoss,
            priceGainNegotiator
        );
    }

    internal static float ComputeBuyPrice(
        float totalCountMarketValue,
        float priceMultiplier,
        float tradePriceFactorLoss,
        float priceImprovement
    )
    {
        var partsCost =
            totalCountMarketValue * 1.4f * priceMultiplier * (1f + tradePriceFactorLoss);
        partsCost *= 1f - priceImprovement;
        partsCost = Mathf.Max(partsCost, 0.5f);
        if (partsCost > 99.5f)
        {
            partsCost = Mathf.Round(partsCost);
        }

        return partsCost;
    }

    private List<ThingDefCount> GetThingsToReturn()
    {
        var nominalFee = WealthUtility.PlayerWealth * 0.01f;
        var totalSilver = (_forShuttle ? LaborCost : 0f) + nominalFee;
        foreach (var lostHaulHelper in _lostHaulHelpers)
        {
            totalSilver += CalculateCostOf(lostHaulHelper);
        }

        List<(ThingDef thingDef, int count)> partsToReturn = [];
        foreach (var (thingDefCount, payWith) in ThingDefPayments)
        {
            if (payWith == PayWith.Parts)
            {
                partsToReturn.Add((thingDefCount.thingDef, thingDefCount.count));
            }
            else
            {
                totalSilver += CalculateCostOf(thingDefCount);
            }
        }

        var thingsToReturn = AccumulateThingCounts(
            partsToReturn,
            RwThingDefOf.Silver,
            (int)totalSilver
        );

        return [.. thingsToReturn.Select(t => new ThingDefCount(t.Key, t.Value))];
    }

    // Additively upserts so a ThingDef appearing more than once (e.g. two
    // killedLeavings entries resolving to the same def, or a parts payment that
    // happens to be silver) accumulates instead of throwing on the duplicate key.
    internal static Dictionary<ThingDef, int> AccumulateThingCounts(
        IEnumerable<(ThingDef thingDef, int count)> counts,
        ThingDef silverDef,
        int totalSilverCount
    )
    {
        Dictionary<ThingDef, int> result = [];
        foreach (var (thingDef, count) in counts)
        {
            result[thingDef] = result.GetValueOrDefault(thingDef) + count;
        }
        result[silverDef] = result.GetValueOrDefault(silverDef) + totalSilverCount;

        return result;
    }

    private void SetupNextText()
    {
        var nominalFee = WealthUtility.PlayerWealth * 0.01f;

        var fixedCostsText = "RealisticOrbitalTrade.NominalFeeCost".Translate(
            nominalFee.ToStringMoney()
        );
        if (_forShuttle)
        {
            fixedCostsText =
                "RealisticOrbitalTrade.LaborCost".Translate(LaborCost.ToStringMoney())
                + "\n"
                + fixedCostsText;
        }
        foreach (var lostHaulHelper in _lostHaulHelpers)
        {
            fixedCostsText +=
                "\n"
                + "RealisticOrbitalTrade.LostHaulHelperCost".Translate(
                    lostHaulHelper.name,
                    CalculateCostOf(lostHaulHelper).ToStringMoney()
                );
        }

        var introKey =
            _forShuttle && _forHaulHelper
                ? "RealisticOrbitalTrade.PayBlacklistRemovalFeeDialogTextShuttleAndHaulHelper"
            : _forHaulHelper ? "RealisticOrbitalTrade.PayBlacklistRemovalFeeDialogTextHaulHelper"
            : "RealisticOrbitalTrade.PayBlacklistRemovalFeeDialogText";
        curNode.text = new(introKey.Translate(fixedCostsText));

        if (_lostHaulHelpers.Count > 0)
        {
            curNode.text += "\n\n" + "RealisticOrbitalTrade.LostHaulHelpersExplanation".Translate();
        }

        if (_prisonersToReturn.Count > 0)
        {
            curNode.text +=
                "\n\n"
                + "RealisticOrbitalTrade.ReturnArrestedHaulHelpers".Translate(
                    _prisonersToReturn.Select(pawn => pawn.LabelShort).ToCommaList(true)
                );
            var shuttleMaps = QuestNode_Root_TradeShipMakeAmends.PrisonersByMap(
                _prisonersToReturn,
                QuestNode_Root_TradeShipMakeAmends.LandingMapFor(_tradeShip.Map) ?? _tradeShip.Map
            );
            if (shuttleMaps.Count > 1)
            {
                curNode.text += " " + "RealisticOrbitalTrade.AmendsShuttlesToOtherMaps".Translate();
            }
        }

        if (_prisonersOnNoMap.Count > 0)
        {
            curNode.text +=
                "\n\n"
                + "RealisticOrbitalTrade.ArrestedHaulHelpersOnNoMap".Translate(
                    _prisonersOnNoMap.Select(pawn => pawn.LabelShort).ToCommaList(true)
                );
            return;
        }

        var payments = ThingDefPayments.ToList();
        if (payments.Count > 0)
        {
            curNode.text += "\n\n" + "RealisticOrbitalTrade.CostOfParts".Translate();
            foreach (var (thingDefCount, payWith) in payments)
            {
                curNode.text +=
                    "\n - "
                    + "RealisticOrbitalTrade.PayForWith".Translate(
                        thingDefCount.LabelCap,
                        payWith == PayWith.Parts
                            ? "RealisticOrbitalTrade.PayWith.Parts".Translate()
                            : "RealisticOrbitalTrade.PayWith.Silver".Translate(
                                CalculateCostOf(thingDefCount).ToStringMoney()
                            )
                    );
            }
        }

        var currentThing = CurrentThing;
        if (currentThing != null)
        {
            curNode.text +=
                "\n\n"
                + "RealisticOrbitalTrade.HowPayForParts".Translate(currentThing.thingDef.label);
        }
        else
        {
            curNode.text += "\n\n" + "RealisticOrbitalTrade.AreYouReadyToPay".Translate();
        }
    }

    private void SetupNextOptions()
    {
        curNode.options.Clear();
        if (_prisonersOnNoMap.Count == 0)
        {
            AddPaymentOptions();
        }
        curNode.options.Add(
            new("(" + "Disconnect".Translate() + ")") { resolveTree = true, dialog = this }
        );
    }

    private void AddPaymentOptions()
    {
        var currentThing = CurrentThing;
        if (currentThing == null)
        {
            curNode.options.Add(
                new("RealisticOrbitalTrade.IAmReadyToPay".Translate())
                {
                    action = () =>
                    {
                        Slate slate = new();
                        slate.Set("thingsToReturn", GetThingsToReturn());
                        slate.Set("prisonersToReturn", _prisonersToReturn);
                        slate.Set("lostHaulHelpersCount", _lostHaulHelpers.Count);
                        slate.Set("forHaulHelperOnly", _forShuttle ? 0 : 1);
                        slate.Set("forHaulHelper", _forHaulHelper ? 1 : 0);
                        slate.Set("tradeShip", _tradeShip);
                        slate.Set(
                            "tradePausesDepartureTimer",
                            Settings._activeTradePausesDepartureTimer
                        );

                        _ = QuestUtility.GenerateQuestAndMakeAvailable(
                            QuestScriptDefOf.ROT_TradeShipMakeAmends,
                            slate
                        );
                    },
                    resolveTree = true,
                    dialog = this,
                }
            );
            if (_thingDefCounts.Count > 0)
            {
                curNode.options.Add(
                    new("RealisticOrbitalTrade.ResetPaymentChoices".Translate())
                    {
                        action = () =>
                        {
                            _payForPartsWith.Clear();
                            SetupNextText();
                            SetupNextOptions();
                        },
                    }
                );
            }
        }
        else
        {
            curNode.options.Add(
                new("RealisticOrbitalTrade.PayForPartsWithParts".Translate(currentThing.Label))
                {
                    action = () =>
                    {
                        _payForPartsWith.Add(currentThing.thingDef, PayWith.Parts);
                        SetupNextText();
                        SetupNextOptions();
                    },
                }
            );
            curNode.options.Add(
                new(
                    "RealisticOrbitalTrade.PayForPartsWithSilver".Translate(
                        currentThing.Label,
                        CalculateCostOf(currentThing).ToStringMoney()
                    )
                )
                {
                    action = () =>
                    {
                        _payForPartsWith.Add(currentThing.thingDef, PayWith.Silver);
                        SetupNextText();
                        SetupNextOptions();
                    },
                }
            );
        }
    }

    public override void DoWindowContents(Rect inRect)
    {
        using var group = GUIScope.WidgetGroup(inRect);
        Rect rect = new(0f, 0f, inRect.width / 2f, 70f);
        Rect rect3 = new(inRect.width / 2f, 0f, inRect.width / 2f, 70f);
        Text.Font = GameFont.Medium;
        Widgets.Label(rect, _negotiator.LabelCap);
        Text.Anchor = TextAnchor.UpperRight;
        Widgets.Label(rect3, _tradeShip.GetCallLabel());
        Text.Anchor = TextAnchor.UpperLeft;

        Rect rect5 = new(0f, 80f, inRect.width, inRect.height - 80f);
        DrawNode(rect5);
    }
}
