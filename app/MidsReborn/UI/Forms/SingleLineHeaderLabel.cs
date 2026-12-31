using System.Drawing;
using System.Windows.Forms;

namespace Mids_Reborn.UI.Forms;

internal sealed class SingleLineHeaderLabel : Label
{
    internal TextFormatFlags EffectiveTextFormatFlags => CreateTextFormatFlags(
        TextAlign,
        AutoEllipsis,
        UseMnemonic,
        RightToLeft);

    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle textBounds = Rectangle.FromLTRB(
            ClientRectangle.Left + Padding.Left,
            ClientRectangle.Top + Padding.Top,
            Math.Max(ClientRectangle.Left + Padding.Left, ClientRectangle.Right - Padding.Right),
            Math.Max(ClientRectangle.Top + Padding.Top, ClientRectangle.Bottom - Padding.Bottom));

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            textBounds,
            Enabled ? ForeColor : SystemColors.GrayText,
            EffectiveTextFormatFlags);
    }

    internal static TextFormatFlags CreateTextFormatFlags(
        ContentAlignment alignment,
        bool autoEllipsis,
        bool useMnemonic,
        RightToLeft rightToLeft)
    {
        TextFormatFlags flags =
            TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding |
            TextFormatFlags.PreserveGraphicsClipping;

        flags |= alignment switch
        {
            ContentAlignment.TopCenter or
            ContentAlignment.MiddleCenter or
            ContentAlignment.BottomCenter => TextFormatFlags.HorizontalCenter,
            ContentAlignment.TopRight or
            ContentAlignment.MiddleRight or
            ContentAlignment.BottomRight => TextFormatFlags.Right,
            _ => TextFormatFlags.Left
        };

        if (autoEllipsis)
        {
            flags |= TextFormatFlags.EndEllipsis;
        }

        if (!useMnemonic)
        {
            flags |= TextFormatFlags.NoPrefix;
        }

        if (rightToLeft == RightToLeft.Yes)
        {
            flags |= TextFormatFlags.RightToLeft;
        }

        return flags;
    }
}
