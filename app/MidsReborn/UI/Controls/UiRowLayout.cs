using System.Drawing;

namespace Mids_Reborn.UI.Controls;

internal readonly record struct UiRowLayout(Rectangle IconBounds, Rectangle TextBounds)
{
    internal int IconCenterYTwice => IconBounds.IsEmpty
        ? TextCenterYTwice
        : IconBounds.Top * 2 + IconBounds.Height;

    internal int TextCenterYTwice => TextBounds.Top * 2 + TextBounds.Height;
}

internal static class UiRowLayoutCalculator
{
    internal static UiRowLayout Calculate(
        Rectangle rowBounds,
        int iconSize,
        int leadingPadding,
        int iconTextGap,
        int trailingPadding = 0)
    {
        int safeLeadingPadding = Math.Max(0, leadingPadding);
        int safeTrailingPadding = Math.Max(0, trailingPadding);
        int safeGap = Math.Max(0, iconTextGap);
        int availableHeight = Math.Max(0, rowBounds.Height);
        int actualIconSize = Math.Clamp(iconSize, 0, availableHeight);
        int iconLeft = Math.Min(rowBounds.Right, rowBounds.Left + safeLeadingPadding);
        int iconTop = rowBounds.Top + (availableHeight - actualIconSize) / 2;
        Rectangle iconBounds = actualIconSize > 0
            ? new Rectangle(iconLeft, iconTop, actualIconSize, actualIconSize)
            : Rectangle.Empty;

        int textLeft = actualIconSize > 0
            ? Math.Min(rowBounds.Right, iconBounds.Right + safeGap)
            : iconLeft;
        int textRight = Math.Max(textLeft, rowBounds.Right - safeTrailingPadding);
        Rectangle textBounds = Rectangle.FromLTRB(
            textLeft,
            rowBounds.Top,
            textRight,
            rowBounds.Bottom);

        return new UiRowLayout(iconBounds, textBounds);
    }
}
