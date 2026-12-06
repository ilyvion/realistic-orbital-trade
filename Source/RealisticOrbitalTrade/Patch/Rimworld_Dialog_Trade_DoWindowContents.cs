using System.Reflection.Emit;
using ilyvion.Laboratory.UI;
using RealisticOrbitalTrade.Core;
using RealisticOrbitalTrade.Dialogs;

namespace RealisticOrbitalTrade.Patch;

[HarmonyPatch(typeof(Dialog_Trade), nameof(Dialog_Trade.DoWindowContents))]
[HotSwappable]
internal static class Rimworld_Dialog_Trade_DoWindowContents
{
    // Exists only so we can make use of TransferableUIUtility.DrawTransferableInfo
    // which expects a Tradeable
    private class TradeValueTradeable : Tradeable
    {
        public override bool Interactive => false;

        public TradeValueTradeable(int count)
        {
            CountToTransfer = count;
        }

        public override TransferablePositiveCountDirection PositiveCountDirection =>
            TransferablePositiveCountDirection.Destination;

        public override bool IsThing => false;
        public override bool HasAnyThing => false;
        public override Thing? AnyThing => null;
        public override ThingDef? ThingDef => null;
        public override string Label => "RealisticOrbitalTrade.TradeValue".Translate();
        public override string TipDescription => "RealisticOrbitalTrade.TradeValueTip".Translate();

#if v1_6_OR_GREATER
        public override int GetHashCode() => Label.GetHashCode(StringComparison.Ordinal);
#else
        public override int GetHashCode() => Label.GetHashCode();
#endif
    }

    internal static float lastTradeValueFlashTime = -100f;
    internal static float lastMassFlashTime = -100f;
    internal static float lastIncomingMassFlashTime = -100f;

    private static readonly MethodInfo _methodDrawThresholdRow = AccessTools.Method(
        typeof(Rimworld_Dialog_Trade_DoWindowContents),
        nameof(DrawThresholdRow)
    );

    private static readonly FieldInfo _field_Dialog_Trade_cachedCurrencyTradeable =
        AccessTools.Field(typeof(Dialog_Trade), nameof(Dialog_Trade.cachedCurrencyTradeable));

    // Draws the threshold row (if enabled) and the cargo mass rows (always for the outgoing/sold
    // side, since it's a hard shuttle capacity limit rather than a balance preference; for the
    // incoming/bought side only when items actually arrive via shuttle rather than drop pods)
    // stacked on top of each other, and returns the combined height so the transpiler-inserted
    // call site can shift the rest of the window down by however many of these rows actually got
    // drawn.
    private static float DrawThresholdRow(float rowWidth)
    {
        var tradeAgreement = TradeShipData.tradeAgreementForQuest;
        if (tradeAgreement == null)
        {
            return 0f;
        }

        var yOffset = 0f;

        if (Settings._useMinimumTradeThreshold)
        {
            DrawTradeValueThresholdRow(rowWidth, yOffset, tradeAgreement);
            yOffset += 30f;
        }

        DrawCargoMassRow(rowWidth, yOffset, outgoing: true);
        yOffset += 30f;

        if (!tradeAgreement.deliverItemsViaDropPod)
        {
            DrawCargoMassRow(rowWidth, yOffset, outgoing: false);
            yOffset += 30f;
        }

        if (Utils.RenegotiatingBecauseDeparting)
        {
            DrawSilverCeilingRow(rowWidth, yOffset, tradeAgreement);
            yOffset += 30f;
        }

        return yOffset;
    }

    private static void DrawTradeValueThresholdRow(
        float rowWidth,
        float yOffset,
        TradeAgreement tradeAgreement
    )
    {
        var rowRect = new Rect(0f, 58f + yOffset, rowWidth, 30f);

        Text.Font = GameFont.Small;
        using var group = GUIScope.WidgetGroup(rowRect);

        Rect tradersMinimumTradeThresholdRect = new(rowWidth - 75f, 0f, 75f, rowRect.height);
        if (Mouse.IsOver(tradersMinimumTradeThresholdRect))
        {
            Widgets.DrawHighlight(tradersMinimumTradeThresholdRect);
        }
        Text.Anchor = TextAnchor.MiddleRight;
        var tradersMinimumTradeThresholdLabelRect = tradersMinimumTradeThresholdRect;
        tradersMinimumTradeThresholdLabelRect.xMin += 5f;
        tradersMinimumTradeThresholdLabelRect.xMax -= 5f;
        var minimumTradeThreshold = tradeAgreement.tradeShip.GetData().minimumTradeThreshold;
        Widgets.Label(
            tradersMinimumTradeThresholdLabelRect,
            minimumTradeThreshold.ToString(CultureInfo.CurrentCulture)
        );
        TooltipHandler.TipRegionByKey(
            tradersMinimumTradeThresholdRect,
            "RealisticOrbitalTrade.TradersMinimumTradeThreshold"
        );
        rowWidth -= 175f;
        var combinedTradeValue = CalculateCombinedTradeValue();

        var (tradeValueDifference, valueColor, flash, belowThreshold) =
            GetTradeValueThresholdRowDisplay(combinedTradeValue, minimumTradeThreshold);
        var trad = new TradeValueTradeable(tradeValueDifference);

        Rect rect5 = new(rowWidth - 240f, 0f, 240f, rowRect.height);
        var rect9 = rect5.Rounded();
        var tradeValueDifferenceLabelRect = new Rect(
            rect9.center.x - 45f,
            rect9.center.y - 12.5f,
            90f,
            25f
        ).Rounded();

        GUI.color = valueColor;
        Text.Anchor = TextAnchor.MiddleCenter;
        if (Mouse.IsOver(tradeValueDifferenceLabelRect))
        {
            Widgets.DrawHighlight(tradeValueDifferenceLabelRect);
        }
        var tradeValueDifferenceText = trad.CountToTransfer.ToStringCached();
        Widgets.Label(tradeValueDifferenceLabelRect, tradeValueDifferenceText);
        if (belowThreshold)
        {
            WarningIndicator.DrawBeside(tradeValueDifferenceLabelRect, tradeValueDifferenceText);
        }
        TooltipHandler.TipRegionByKey(
            tradeValueDifferenceLabelRect,
            "RealisticOrbitalTrade.TradeValueDifference"
        );
        GUI.color = Color.white;

        if (flash)
        {
            GUI.DrawTexture(tradeValueDifferenceLabelRect, TransferableUIUtility.FlashTex);
        }

        rowWidth -= 240f;

        Rect rect6 = new(rowWidth - 100f, 0f, 100f, rowRect.height);
        Text.Anchor = TextAnchor.MiddleLeft;
        Rect currentTradeValueRect = new(rect6.x - 75f, 0f, 75f, rowRect.height);
        if (Mouse.IsOver(currentTradeValueRect))
        {
            Widgets.DrawHighlight(currentTradeValueRect);
        }
        Text.Anchor = TextAnchor.MiddleLeft;
        var rect8 = currentTradeValueRect;
        rect8.xMin += 5f;
        rect8.xMax -= 5f;
        Widgets.Label(rect8, ((int)Math.Round(combinedTradeValue)).ToStringCached());
        TooltipHandler.TipRegionByKey(
            currentTradeValueRect,
            "RealisticOrbitalTrade.CurrentTradeValue"
        );
        rowWidth -= 175f;

        Rect idRect = new(0f, 0f, rowWidth, rowRect.height);
        TransferableUIUtility.DrawTransferableInfo(trad, idRect, Color.white);
    }

    // The per-row content decisions (label/tip key, which flash-time field applies, over-capacity
    // color) that both this dialog's DrawCargoMassRow and the DynamicTradeInterface patch's mirror
    // need identically - only the Rect layout differs between the two UIs.
    internal static (
        bool overCapacity,
        bool flash,
        string labelKey,
        string tipKey
    ) GetCargoMassRowDisplay(bool outgoing, float mass, float massCapacity)
    {
        var flashTime = outgoing ? lastMassFlashTime : lastIncomingMassFlashTime;
        return (
            mass > massCapacity,
            Time.time - flashTime < 1f,
            outgoing
                ? "RealisticOrbitalTrade.CargoMassLabel"
                : "RealisticOrbitalTrade.IncomingCargoMassLabel",
            outgoing
                ? "RealisticOrbitalTrade.CargoMassTip"
                : "RealisticOrbitalTrade.IncomingCargoMassTip"
        );
    }

    // Mirrors the flash/color/warning decision both DrawTradeValueThresholdRow and its
    // DynamicTradeInterface counterpart make from the same trade-value-vs-threshold difference.
    internal static (
        int tradeValueDifference,
        Color valueColor,
        bool flash,
        bool belowThreshold
    ) GetTradeValueThresholdRowDisplay(float combinedTradeValue, int minimumTradeThreshold)
    {
        var tradeValueDifference = (int)Math.Round(combinedTradeValue) - minimumTradeThreshold;
        var belowThreshold = tradeValueDifference < 0;
        return (
            tradeValueDifference,
            belowThreshold ? Color.yellow : Color.green,
            Time.time - lastTradeValueFlashTime < 1f,
            belowThreshold
        );
    }

    // Shared by DrawSilverCeilingRow and its DynamicTradeInterface counterpart - see that method
    // for why the ceiling can't be read off the currency tradeable itself.
    internal static int GetMaxPayableSilver(TradeAgreement tradeAgreement) =>
        TradeAgreement.MaxPayableSilver(
            Utils.RenegotiationOriginalTradeables ?? tradeAgreement.AllTradeables
        );

    // Mirrors CompTransporter.MassUsage's own calculation (same IgnorePawnsInventoryMode and
    // includePawnsMass arguments) so the number shown here before Accept matches what the shuttle
    // will actually compute once loading starts. Handles both the outgoing (sold-to-trader) and
    // incoming (bought-from-trader) cargo, which travel on separate shuttles.
    private static void DrawCargoMassRow(float rowWidth, float yOffset, bool outgoing)
    {
        var rowRect = new Rect(0f, 58f + yOffset, rowWidth, 30f);

        Text.Font = GameFont.Small;
        using var group = GUIScope.WidgetGroup(rowRect);

        var massCapacity = ShuttleMassCapacity;
        var (mass, valueText, overCapacity) = GetCargoMassRowValue(outgoing, TradeSession.deal);
        var (_, flash, labelKey, tipKey) = GetCargoMassRowDisplay(outgoing, mass, massCapacity);

        Rect massValueRect = new(rowWidth - 175f, 0f, 175f, rowRect.height);
        if (Mouse.IsOver(massValueRect))
        {
            Widgets.DrawHighlight(massValueRect);
        }
        Text.Anchor = TextAnchor.MiddleRight;
        GUI.color = overCapacity ? Color.red : Color.white;
        var massValueLabelRect = massValueRect;
        massValueLabelRect.xMin += 5f;
        massValueLabelRect.xMax -= 5f;
        Widgets.Label(massValueLabelRect, valueText);
        if (overCapacity)
        {
            WarningIndicator.DrawBeside(massValueLabelRect, valueText);
        }
        GUI.color = Color.white;
        TooltipHandler.TipRegionByKey(
            massValueRect,
            tipKey,
            mass.ToStringEnsureThreshold(massCapacity, 2),
            massCapacity.ToString("F2", CultureInfo.CurrentCulture)
        );

        if (flash)
        {
            GUI.DrawTexture(massValueRect, TransferableUIUtility.FlashTex);
        }

        // x=80 matches where TransferableUIUtility.DrawTransferableInfo starts a row's own label
        // text (after its 27px icon plus margin), so this lines up with the "Trade value" row
        // above it, which is drawn through that same method.
        Rect labelRect = new(80f, 0f, rowWidth - 175f - 80f, rowRect.height);
        Text.Anchor = TextAnchor.MiddleLeft;
        Widgets.Label(labelRect, labelKey.Translate().CapitalizeFirst());
    }

    // Departure renegotiations lock every already-loaded good, including silver, to what's
    // physically on the shuttle and forbid increasing it further (see
    // Rimworld_TradeDeal_TryExecute's ToTrader-increase block) - but unlike every other good,
    // silver's own row can't show that ceiling: vanilla's TradeDeal.UpdateCurrencyCount
    // recalculates its CountToTransfer every frame to auto-balance the deal, overwriting whatever
    // ClampSoldTradeablesToLoaded set it to the moment the dialog opened. This row surfaces the
    // ceiling directly instead, using the same original-tradeables snapshot the Accept-time check
    // itself compares against.
    private static void DrawSilverCeilingRow(
        float rowWidth,
        float yOffset,
        TradeAgreement tradeAgreement
    )
    {
        var rowRect = new Rect(0f, 58f + yOffset, rowWidth, 30f);

        Text.Font = GameFont.Small;
        using var group = GUIScope.WidgetGroup(rowRect);

        var maxPayableSilver = GetMaxPayableSilver(tradeAgreement);

        Rect valueRect = new(rowWidth - 175f, 0f, 175f, rowRect.height);
        if (Mouse.IsOver(valueRect))
        {
            Widgets.DrawHighlight(valueRect);
        }
        Text.Anchor = TextAnchor.MiddleRight;
        var valueLabelRect = valueRect;
        valueLabelRect.xMin += 5f;
        valueLabelRect.xMax -= 5f;
        Widgets.Label(valueLabelRect, maxPayableSilver.ToStringCached());
        TooltipHandler.TipRegionByKey(
            valueRect,
            "RealisticOrbitalTrade.MaxPayableSilverTip",
            maxPayableSilver.ToStringCached()
        );

        Rect labelRect = new(80f, 0f, rowWidth - 175f - 80f, rowRect.height);
        Text.Anchor = TextAnchor.MiddleLeft;
        Widgets.Label(
            labelRect,
            "RealisticOrbitalTrade.MaxPayableSilverLabel".Translate().CapitalizeFirst()
        );
    }

    // Same primitive CompTransporter.MassUsage/Dialog_LoadTransporters ultimately funnel through
    // (RimWorld.CollectionsMassCalculator.MassUsage), applied to only the items/pawns leaving the
    // colony for the trader (negative CountToTransfer) - the outgoing shuttle's would-be cargo.
    // Walks the tradeable's actual source stacks (thingsColony) rather than just AnyThing, since
    // a single tradeable can be backed by several stacks (the large multi-stack scenario this
    // exists for) and ThingCount would otherwise clamp/warn against any one stack's own count.
    //
    // overrideA/overrideB let a caller substitute a hypothetical CountToTransfer for up to two
    // specific tradeables (used by GetMassBounds to ask "what would outgoing mass be if this row
    // and the currency tradeable had these counts instead") without mutating the real deal.
    internal static float CalculateOutgoingMass(
        TradeDeal deal,
        Tradeable? overrideA = null,
        int overrideACount = 0,
        Tradeable? overrideB = null,
        int overrideBCount = 0
    )
    {
        List<ThingCount> thingCounts = [];
        foreach (var item in deal.AllTradeables)
        {
            var countToTransfer =
                item == overrideA ? overrideACount
                : item == overrideB ? overrideBCount
                : item.CountToTransfer;
            if (countToTransfer >= 0 || !item.HasAnyThing)
            {
                continue;
            }

            var remaining = -countToTransfer;
            foreach (var thing in item.thingsColony)
            {
                if (remaining <= 0)
                {
                    break;
                }
                var take = Mathf.Min(remaining, thing.stackCount);
                thingCounts.Add(new ThingCount(thing, take));
                remaining -= take;
            }
        }
        return CollectionsMassCalculator.MassUsage(
            thingCounts,
            IgnorePawnsInventoryMode.IgnoreIfAssignedToUnload,
            includePawnsMass: true
        );
    }

    // Mirror of CalculateOutgoingMass for the other direction: items/pawns arriving from the
    // trader (positive CountToTransfer), backed by the trader's own stacks (thingsTrader) rather
    // than the colony's. See CalculateOutgoingMass for what overrideA/overrideB do.
    internal static float CalculateIncomingMass(
        TradeDeal deal,
        Tradeable? overrideA = null,
        int overrideACount = 0,
        Tradeable? overrideB = null,
        int overrideBCount = 0
    )
    {
        List<ThingCount> thingCounts = [];
        foreach (var item in deal.AllTradeables)
        {
            var countToTransfer =
                item == overrideA ? overrideACount
                : item == overrideB ? overrideBCount
                : item.CountToTransfer;
            if (countToTransfer <= 0 || !item.HasAnyThing)
            {
                continue;
            }

            var remaining = countToTransfer;
            foreach (var thing in item.thingsTrader)
            {
                if (remaining <= 0)
                {
                    break;
                }
                var take = Mathf.Min(remaining, thing.stackCount);
                thingCounts.Add(new ThingCount(thing, take));
                remaining -= take;
            }
        }
        return CollectionsMassCalculator.MassUsage(
            thingCounts,
            IgnorePawnsInventoryMode.IgnoreIfAssignedToUnload,
            includePawnsMass: true
        );
    }

    /// <summary>
    /// How many shuttles outgoing cargo is held to: as many as the sale needs for a new trade
    /// (<see langword="null"/>), but only the ones already sent when renegotiating one.
    /// </summary>
    internal static int? OutgoingShuttleLimit =>
        TradeShipData.tradeAgreementForQuest is { tradeDeliveryMethod: not null } tradeAgreement
            ? tradeAgreement.ToTraderTransportShips.Count()
            : null;

    /// <summary>
    /// The most mass the sale can add up to: unlimited for a new trade, where the sale is
    /// divided across as many shuttles as it takes (see <see cref="ShuttleLoadPlanner"/>), or the
    /// combined capacity of the shuttles already sent when renegotiating one.
    /// </summary>
    internal static float OutgoingMassCapacity =>
        OutgoingShuttleLimit is { } limit ? limit * ShuttleMassCapacity : float.PositiveInfinity;

    /// <summary>
    /// How the deal's outgoing (sold-to-trader) cargo divides across shuttles, or
    /// <see langword="null"/> if a single item or creature is too heavy
    /// for a shuttle to carry at all.
    /// </summary>
    internal static List<List<(int lineId, int count)>>? PlanOutgoingShuttles(TradeDeal deal)
    {
        List<ShuttleLoadPlanner.Line> lines = [];
        foreach (var item in deal.AllTradeables)
        {
            if (item.CountToTransfer >= 0 || !item.HasAnyThing)
            {
                continue;
            }

            if (item.AnyThing is Pawn)
            {
                var remaining = -item.CountToTransfer;
                foreach (var thing in item.thingsColony)
                {
                    if (remaining <= 0)
                    {
                        break;
                    }
                    lines.Add(new(lines.Count, TradeAgreement.PawnCargoMass(thing), 1));
                    remaining--;
                }
                continue;
            }

            lines.Add(
                new(lines.Count, item.AnyThing.GetStatValue(StatDefOf.Mass), -item.CountToTransfer)
            );
        }

        return ShuttleLoadPlanner.Plan(ShuttleMassCapacity, 0f, lines);
    }

    /// <summary>
    /// How the deal's incoming (bought-from-trader) cargo divides across the shuttles that deliver
    /// it, or <see langword="null"/> if a single item or creature is too heavy for a shuttle to
    /// carry at all.
    /// </summary>
    internal static List<List<(int lineId, int count)>>? PlanIncomingShuttles(TradeDeal deal)
    {
        List<ShuttleLoadPlanner.Line> lines = [];
        foreach (var item in deal.AllTradeables)
        {
            if (item.CountToTransfer <= 0 || !item.HasAnyThing)
            {
                continue;
            }

            if (item.AnyThing is Pawn)
            {
                var remaining = item.CountToTransfer;
                foreach (var thing in item.thingsTrader)
                {
                    if (remaining <= 0)
                    {
                        break;
                    }
                    lines.Add(new(lines.Count, TradeAgreement.PawnCargoMass(thing), 1));
                    remaining--;
                }
                continue;
            }

            lines.Add(
                new(lines.Count, item.AnyThing.GetStatValue(StatDefOf.Mass), item.CountToTransfer)
            );
        }

        return ShuttleLoadPlanner.Plan(ShuttleMassCapacity, 0f, lines);
    }

    /// <summary>
    /// Whether the deal's outgoing cargo can't go: a single thing is too heavy for a shuttle, or,
    /// for a renegotiation, it needs more shuttles than were sent.
    /// </summary>
    internal static bool IsOutgoingCargoOverCapacity(
        List<List<(int lineId, int count)>>? plan,
        int? shuttleLimit
    ) => plan == null || (shuttleLimit != null && plan.Count > shuttleLimit);

    /// <summary>
    /// What a cargo mass row shows for one direction of <paramref name="deal"/>: the mass, its
    /// display text, and whether to flag it as over capacity. Cargo reads as a shuttle count once
    /// it takes more than one shuttle, since no single capacity limits it.
    /// </summary>
    internal static (float mass, string valueText, bool overCapacity) GetCargoMassRowValue(
        bool outgoing,
        TradeDeal deal
    )
    {
        var capacity = ShuttleMassCapacity;
        if (!outgoing)
        {
            var incomingMass = CalculateIncomingMass(deal);
            var incomingPlan = PlanIncomingShuttles(deal);
            return (
                incomingMass,
                FormatMassOrShuttleCount(incomingMass, capacity, incomingPlan),
                incomingPlan == null
            );
        }

        var mass = CalculateOutgoingMass(deal);
        var plan = PlanOutgoingShuttles(deal);
        var shuttleLimit = OutgoingShuttleLimit;
        var over = IsOutgoingCargoOverCapacity(plan, shuttleLimit);
        var text = shuttleLimit is { } limit
            ? FormatMassOfCapacity(mass, limit * capacity)
            : FormatMassOrShuttleCount(mass, capacity, plan);
        return (mass, text, over);
    }

    private static string FormatMassOrShuttleCount(
        float mass,
        float capacity,
        List<List<(int lineId, int count)>>? plan
    ) =>
        plan is { Count: > 1 }
            ? "RealisticOrbitalTrade.CargoMassMultipleShuttles".Translate(
                mass.ToString("F1", CultureInfo.CurrentCulture),
                plan.Count
            )
            : FormatMassOfCapacity(mass, capacity);

    private static string FormatMassOfCapacity(float mass, float capacity) =>
        mass.ToStringEnsureThreshold(capacity, 1)
        + " / "
        + capacity.ToString("F0", CultureInfo.CurrentCulture)
        + " "
        + "kg".Translate();

    internal static float ShuttleMassCapacity =>
        TransportShipDefOf
            .Ship_Shuttle.shipThing.GetCompProperties<CompProperties_Transporter>()
            .massCapacity;

    internal static float CalculateCombinedTradeValue() =>
        CalculateCombinedTradeValue(TradeSession.deal);

    internal static float CalculateCombinedTradeValue(TradeDeal deal)
    {
        var combinedTradeValue = 0f;
        foreach (var item in deal.AllTradeables.Where(t => t.CountToTransfer != 0))
        {
            if (item.IsCurrency)
            {
                continue;
            }
            combinedTradeValue += Math.Abs(TradeAgreement.CurrencyCostForSource(item));
        }

        return combinedTradeValue;
    }

    internal static IEnumerable<CodeInstruction> Transpiler(
        IEnumerable<CodeInstruction> instructions,
        ILGenerator generator
    ) =>
        TranspilerUtility.PatchOrOriginal(
            instructions,
            "patch Dialog_Trade.DoWindowContents",
            RealisticOrbitalTradeMod.Instance.LogError,
            codeMatcher =>
            {
                // Look for
                //   if (this.cachedCurrencyTradeable != null)
                //   {
                //       float width = inRect.width - 16f;
                _ = codeMatcher.ExpectForward(
                    i =>
                        i.opcode == OpCodes.Ldfld
                        && i.operand is FieldInfo f
                        && f == _field_Dialog_Trade_cachedCurrencyTradeable,
                    "[ldfld Dialog_Trade.cachedCurrencyTradeable]"
                );
                _ = codeMatcher.MatchEndForward(
                    new CodeMatch(i =>
                        i.opcode == OpCodes.Ldc_R4
                        && i.operand is float f
                        && Math.Abs(f - 16f) < 0.1f
                    ),
                    new CodeMatch(OpCodes.Sub),
                    new CodeMatch(i => i.IsStloc())
                );
                if (!codeMatcher.IsValid)
                {
                    throw new TranspilerMismatchException(
                        "[ldc.r4 16][sub][stloc width] not found."
                    );
                }
                var storeWidth = codeMatcher.Instruction;
                _ = codeMatcher.Advance(1);

                var shiftAmount = generator.DeclareLocal(typeof(float));

                // Insert
                //   float shiftAmount = DrawThresholdRow(width);
                // directly after
                _ = codeMatcher.Insert([
                    storeWidth.LoadSameLocal(),
                    new(OpCodes.Call, _methodDrawThresholdRow),
                    new(OpCodes.Stloc_S, shiftAmount.LocalIndex),
                ]);

                // Look for `58f` in the context of
                //   TradeUI.DrawTradeableRow(new Rect(0f, 58f, width, 30f), this.cachedCurrencyTradeable, 1);
                _ = codeMatcher.ExpectForward(
                    i =>
                        i.opcode == OpCodes.Ldc_R4
                        && i.operand is float f
                        && Math.Abs(f - 58f) < 0.1f,
                    "[ldc.r4 58]"
                );
                _ = codeMatcher.Advance(1);

                // Change it to
                //   TradeUI.DrawTradeableRow(new Rect(0f, 58f + shiftAmount, width, 30f), this.cachedCurrencyTradeable, 1);
                _ = codeMatcher.Insert([
                    new(OpCodes.Ldloc_S, shiftAmount.LocalIndex),
                    new(OpCodes.Add),
                ]);

                // Look for `87f` in the context of
                //   Widgets.DrawLineHorizontal(0f, 87f, width);
                _ = codeMatcher.ExpectForward(
                    i =>
                        i.opcode == OpCodes.Ldc_R4
                        && i.operand is float f
                        && Math.Abs(f - 87f) < 0.1f,
                    "[ldc.r4 87]"
                );
                _ = codeMatcher.Advance(1);

                // Change it to
                //   Widgets.DrawLineHorizontal(0f, 87f + shiftAmount, width);
                _ = codeMatcher.Insert([
                    new(OpCodes.Ldloc_S, shiftAmount.LocalIndex),
                    new(OpCodes.Add),
                ]);

                // Look for `30f` in the context of
                //   currencyRowYShift = 30f;
                _ = codeMatcher.ExpectForward(
                    i =>
                        i.opcode == OpCodes.Ldc_R4
                        && i.operand is float f
                        && Math.Abs(f - 30f) < 0.1f,
                    "[ldc.r4 30]"
                );
                _ = codeMatcher.Advance(1);
                if (!codeMatcher.IsValid || !codeMatcher.Instruction.IsStloc())
                {
                    throw new TranspilerMismatchException(
                        "[stloc currencyRowYShift] after [ldc.r4 30] not found."
                    );
                }

                // Change it to
                //   currencyRowYShift = 30f + shiftAmount;
                _ = codeMatcher.Insert([
                    new(OpCodes.Ldloc_S, shiftAmount.LocalIndex),
                    new(OpCodes.Add),
                ]);
            },
            generator
        );
}
