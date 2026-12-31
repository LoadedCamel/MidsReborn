using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

internal readonly record struct EnhancementSlotPanelPalette(
    Color ActiveFill,
    Color AlternateFill,
    Color ActiveBorder,
    Color AlternateBorder,
    Color ActiveLabel,
    Color AlternateLabel);

internal readonly record struct EnhancementSlotPanelDiagnostics(
    EnhancementSlotPanelPalette Palette,
    Rectangle ActiveBounds,
    Rectangle AlternateBounds,
    int StrokeWidth,
    int BufferGeneration);

internal static class EnhancementSlotPanelPaletteResolver
{
    internal static EnhancementSlotPanelPalette Resolve(DataViewTheme theme)
    {
        return new EnhancementSlotPanelPalette(
            Blend(theme.Background, theme.Card, 0.80f),
            Blend(theme.Background, theme.Card, 0.55f),
            Blend(theme.Border, theme.Accent, 0.22f),
            Blend(theme.GridRowLine, theme.Border, 0.35f),
            theme.Text,
            Blend(theme.Muted, theme.Text, 0.10f));
    }

    private static Color Blend(Color first, Color second, float amountSecond)
    {
        amountSecond = Math.Clamp(amountSecond, 0f, 1f);
        var amountFirst = 1f - amountSecond;
        return Color.FromArgb(
            (int)Math.Round(first.A * amountFirst + second.A * amountSecond),
            (int)Math.Round(first.R * amountFirst + second.R * amountSecond),
            (int)Math.Round(first.G * amountFirst + second.G * amountSecond),
            (int)Math.Round(first.B * amountFirst + second.B * amountSecond));
    }
}
