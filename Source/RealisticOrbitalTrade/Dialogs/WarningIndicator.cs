namespace RealisticOrbitalTrade.Dialogs;

// The warning triangle the trade dialog's rows draw next to a value that needs attention, so the
// state doesn't depend on telling its text color apart.
[StaticConstructorOnStartup]
internal static class WarningIndicator
{
    internal const float Gap = 4f;
    internal const float MaxSize = 20f;

    internal static readonly Texture2D Icon = Resources.Load<Texture2D>(
        "Textures/UI/Widgets/Warning"
    );

    // Where the icon goes for text of textWidth drawn into labelRect with the given anchor: just
    // left of the text, vertically centered.
    internal static Rect IconRect(Rect labelRect, float textWidth, TextAnchor anchor)
    {
        var size = Mathf.Min(labelRect.height, MaxSize);
        var center = labelRect.center;
        var textLeft = anchor switch
        {
            TextAnchor.UpperRight or TextAnchor.MiddleRight or TextAnchor.LowerRight =>
                labelRect.xMax - textWidth,
            TextAnchor.UpperCenter or TextAnchor.MiddleCenter or TextAnchor.LowerCenter => center.x
                - (textWidth / 2f),
            TextAnchor.UpperLeft or TextAnchor.MiddleLeft or TextAnchor.LowerLeft or _ =>
                labelRect.xMin,
        };
        return new Rect(textLeft - Gap - size, center.y - (size / 2f), size, size);
    }

    // Draws the icon beside text already drawn into labelRect with the current Text.Font and
    // Text.Anchor.
    internal static void DrawBeside(Rect labelRect, string text)
    {
        var iconRect = IconRect(labelRect, Text.CalcSize(text).x, Text.Anchor);
        var color = GUI.color;
        GUI.color = Color.white;
        GUI.DrawTexture(iconRect, Icon);
        GUI.color = color;
    }
}
