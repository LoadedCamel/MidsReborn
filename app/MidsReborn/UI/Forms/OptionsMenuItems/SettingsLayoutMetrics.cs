namespace Mids_Reborn.UI.Forms.OptionsMenuItems;

internal readonly record struct SettingsCardLayout(int AvailableWidth, bool UsesTwoColumns, int CardWidth);

internal static class SettingsLayoutMetrics
{
    public const int TwoColumnBreakpoint = 820;
    public const int LogicalCardGap = 12;
    public const int LogicalTrailingAllowance = 10;

    public static SettingsCardLayout Calculate(int pageClientWidth, int verticalScrollBarWidth, int dpi)
    {
        var scale = Math.Max(1f, dpi / 96f);
        // Never report more width than the host actually owns. The former logical
        // 420-pixel floor made cards extend beyond the viewport at high DPI and
        // caused right-aligned inputs and buttons to be clipped.
        var available = Math.Max(
            1,
            pageClientWidth - verticalScrollBarWidth - (int)Math.Round(LogicalTrailingAllowance * scale));
        var twoColumns = available / scale >= TwoColumnBreakpoint;
        var gap = (int)Math.Round(LogicalCardGap * scale);
        var cardWidth = twoColumns ? (available - gap) / 2 : available;
        return new SettingsCardLayout(available, twoColumns, cardWidth);
    }
}
