using DynamicTradeInterface.InterfaceComponents.TableBox;
using DynamicTradeInterface.UserInterface;
using RealisticOrbitalTrade.Patch;

namespace RealisticOrbitalTrade.DynamicTradeInterface.Patch;

// Highlights a renegotiation's rows for goods that can't currently be loaded, cell by cell, the
// way Rimworld_TradeUI_DrawTradeableRow does for the vanilla dialog. Uses the same late-patching
// pattern as DynamicTradeInterface_UserInterface_Window_DynamicTrade_DoWindowContents, since
// Harmony attributes patch too early for DTI's types.
[StaticConstructorOnStartup]
[HotSwappable]
internal static class DynamicTradeInterface_UserInterface_Window_DynamicTrade_ColumnCallback
{
    static DynamicTradeInterface_UserInterface_Window_DynamicTrade_ColumnCallback()
    {
        Harmony harmony = new(Constants.Id);
        HarmonyMethod postfix = new(
            AccessTools.Method(
                typeof(DynamicTradeInterface_UserInterface_Window_DynamicTrade_ColumnCallback),
                nameof(Postfix)
            )
        );
        _ = harmony.Patch(
            AccessTools.Method(
                typeof(Window_DynamicTrade),
                nameof(Window_DynamicTrade.ColumnCallbackSimple)
            ),
            postfix: postfix
        );
        _ = harmony.Patch(
            AccessTools.Method(
                typeof(Window_DynamicTrade),
                nameof(Window_DynamicTrade.ColumnCallbackProfiled)
            ),
            postfix: postfix
        );
    }

    // Parameters by position, since DTI's names aren't part of what this patch relies on across the
    // supported game versions.
    private static void Postfix(ref Rect __0, TableRow<Tradeable> __1) =>
        _ = Rimworld_TradeUI_DrawTradeableRow.DrawShortfallHighlight(__0, __1.RowObject);
}
