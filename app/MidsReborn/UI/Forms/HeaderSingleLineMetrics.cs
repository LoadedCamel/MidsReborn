using System.Drawing;
using System.Windows.Forms;

namespace Mids_Reborn.UI.Forms;

internal readonly record struct HeaderSingleLineMetrics(int TextWidth, int RequiredWidth)
{
    internal static HeaderSingleLineMetrics Measure(Label label)
    {
        ArgumentNullException.ThrowIfNull(label);

        if (label.IsHandleCreated)
        {
            using Graphics graphics = label.CreateGraphics();
            return Measure(label.Text, label.Font, label.Padding, label.Margin, graphics);
        }

        return Measure(label.Text, label.Font, label.Padding, label.Margin);
    }

    internal static HeaderSingleLineMetrics Measure(
        string? text,
        Font font,
        Padding padding,
        Padding margin,
        IDeviceContext? deviceContext = null)
    {
        int textWidth = string.IsNullOrEmpty(text)
            ? 0
            : deviceContext is null
                ? TextRenderer.MeasureText(
                    text,
                    font,
                    Size.Empty,
                    TextFormatFlags.NoPadding |
                    TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPrefix).Width
                : TextRenderer.MeasureText(
                    deviceContext,
                    text,
                    font,
                    Size.Empty,
                    TextFormatFlags.NoPadding |
                    TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPrefix).Width;
        int requiredWidth = textWidth + padding.Horizontal + margin.Horizontal + 4;
        return new HeaderSingleLineMetrics(textWidth, requiredWidth);
    }
}
