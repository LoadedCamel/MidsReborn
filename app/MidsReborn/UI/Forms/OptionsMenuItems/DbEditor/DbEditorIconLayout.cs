using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using Mids_Reborn.Core;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor;

internal static class DbEditorIconLayout
{
    public const int MinimumIconSize = 32;
    public const int GridPadding = 4;

    public static Rectangle GetAspectFitBounds(Size sourceSize, Rectangle bounds)
    {
        if (sourceSize.Width <= 0 || sourceSize.Height <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return bounds;
        }

        var scale = Math.Min((float)bounds.Width / sourceSize.Width, (float)bounds.Height / sourceSize.Height);
        var width = Math.Max(1, (int)Math.Round(sourceSize.Width * scale));
        var height = Math.Max(1, (int)Math.Round(sourceSize.Height * scale));
        var x = bounds.X + (bounds.Width - width) / 2;
        var y = bounds.Y + (bounds.Height - height) / 2;

        return new Rectangle(x, y, width, height);
    }

    public static void DrawImageAspectFit(Graphics graphics, Image image, Rectangle bounds)
    {
        if (graphics == null || image == null || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.SmoothingMode = SmoothingMode.HighQuality;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.DrawImage(image, GetAspectFitBounds(image.Size, bounds));
    }

    public static void DrawPowersetIcon(
        Graphics graphics,
        Image image,
        Rectangle bounds,
        Enums.ePowerSetType setType)
    {
        DrawImageAspectFit(graphics, image, bounds);

        var (label, backgroundColor, foregroundColor) = setType switch
        {
            Enums.ePowerSetType.Primary => ("1", Color.Blue, Color.White),
            Enums.ePowerSetType.Secondary => ("2", Color.Red, Color.White),
            Enums.ePowerSetType.Ancillary => ("A", Color.Green, Color.White),
            Enums.ePowerSetType.Inherent => ("I", Color.Silver, Color.Black),
            Enums.ePowerSetType.Pool => ("P", Color.Cyan, Color.Black),
            Enums.ePowerSetType.Accolade => ("+", Color.Goldenrod, Color.Black),
            Enums.ePowerSetType.Temp => ("T", Color.WhiteSmoke, Color.Black),
            Enums.ePowerSetType.Pet => ("x", Color.Brown, Color.White),
            Enums.ePowerSetType.Redirect => ("R", Color.BlueViolet, Color.White),
            Enums.ePowerSetType.SetBonus => ("S", Color.LightSeaGreen, Color.Black),
            Enums.ePowerSetType.Boost => ("B", Color.LightSeaGreen, Color.Black),
            Enums.ePowerSetType.Incarnate => ("X", Color.SandyBrown, Color.Black),
            _ => (string.Empty, Color.Transparent, Color.Black)
        };
        if (label.Length == 0)
        {
            return;
        }

        var badgeSize = Math.Max(12, (int)Math.Round(bounds.Width * 0.38f));
        var badgeBounds = new Rectangle(
            bounds.Right - badgeSize - 2,
            bounds.Bottom - badgeSize - 2,
            badgeSize,
            badgeSize);
        using var badgeBrush = new SolidBrush(Color.FromArgb(224, backgroundColor));
        using var font = new Font(SystemFonts.MessageBoxFont.FontFamily,
            Math.Max(6.75f, badgeSize * 0.39f), FontStyle.Bold, GraphicsUnit.Pixel);
        graphics.FillRectangle(badgeBrush, badgeBounds);
        TextRenderer.DrawText(
            graphics,
            label,
            font,
            badgeBounds,
            foregroundColor,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine);
    }
}
