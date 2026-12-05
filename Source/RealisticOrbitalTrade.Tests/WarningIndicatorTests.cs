using DevTools.Testing;
using RealisticOrbitalTrade.Dialogs;

namespace RealisticOrbitalTrade.Tests;

[TestFixture(TestType.MainMenu)]
internal sealed class WarningIndicatorTests
{
    [Test]
    public static void IconTextureLoads() => Expect.IsTrue(WarningIndicator.Icon != null);

    [Test]
    public static void RightAlignedTextGetsIconJustLeftOfIt()
    {
        var labelRect = new Rect(100f, 10f, 175f, 30f);

        var iconRect = WarningIndicator.IconRect(labelRect, 60f, TextAnchor.MiddleRight);

        var textLeft = labelRect.xMax - 60f;
        Expect.AreEqual(textLeft - WarningIndicator.Gap, iconRect.xMax);
        Expect.AreEqual(WarningIndicator.MaxSize, iconRect.width);
        Expect.AreEqual(WarningIndicator.MaxSize, iconRect.height);
        Expect.AreEqual(labelRect.center.y, iconRect.center.y);
    }

    [Test]
    public static void CenteredTextGetsIconJustLeftOfIt()
    {
        var labelRect = new Rect(0f, 0f, 90f, 25f);

        var iconRect = WarningIndicator.IconRect(labelRect, 30f, TextAnchor.MiddleCenter);

        Expect.AreEqual(labelRect.center.x - 15f - WarningIndicator.Gap, iconRect.xMax);
        Expect.AreEqual(labelRect.center.y, iconRect.center.y);
    }

    [Test]
    public static void IconShrinksToFitAShortRow()
    {
        var labelRect = new Rect(0f, 0f, 90f, 12f);

        var iconRect = WarningIndicator.IconRect(labelRect, 30f, TextAnchor.MiddleCenter);

        Expect.AreEqual(12f, iconRect.width);
        Expect.AreEqual(12f, iconRect.height);
    }
}
