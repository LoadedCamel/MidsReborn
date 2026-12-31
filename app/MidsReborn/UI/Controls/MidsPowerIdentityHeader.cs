using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
internal sealed class MidsPowerIdentityHeader : Control
{
    private IPower? _power;
    private string _titleText = string.Empty;
    private string _metadataText = string.Empty;
    private bool _showMetadata = true;

    internal IPower? Power
    {
        get => _power;
        set
        {
            if (ReferenceEquals(_power, value)) return;
            _power = value;
            Invalidate();
        }
    }

    internal string TitleText
    {
        get => _titleText;
        set
        {
            value ??= string.Empty;
            if (_titleText == value) return;
            _titleText = value;
            Invalidate();
        }
    }

    internal string MetadataText
    {
        get => _metadataText;
        set
        {
            value ??= string.Empty;
            if (_metadataText == value) return;
            _metadataText = value;
            Invalidate();
        }
    }

    internal bool ShowMetadata
    {
        get => _showMetadata;
        set
        {
            if (_showMetadata == value) return;
            _showMetadata = value;
            Invalidate();
        }
    }

    private DataViewTheme Theme => DesignMode
        ? ThemeManager.DesignTime.DataView
        : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    internal MidsPowerIdentityHeader()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        AccessibleName = "Selected power";
        if (!DesignMode) ThemeManager.ThemeChanged += OnThemeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= OnThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var inset = Scale(8);
        var iconSize = Math.Min(Scale(_showMetadata ? 42 : 30), Math.Max(Scale(24), Height - Scale(10)));
        var iconBounds = new Rectangle(inset, (Height - iconSize) / 2, iconSize, iconSize);
        DrawIcon(graphics, iconBounds);

        var textLeft = iconBounds.Right + Scale(9);
        var textWidth = Math.Max(1, Width - textLeft - inset);
        using var nameFont = new Font(Font.FontFamily, Math.Max(10f, Font.Size + 1.75f), FontStyle.Bold, GraphicsUnit.Point);
        using var metaFont = new Font(Font.FontFamily, Math.Max(8f, Font.Size - .15f), FontStyle.Regular, GraphicsUnit.Point);

        if (_showMetadata && !string.IsNullOrWhiteSpace(_metadataText))
        {
            var nameHeight = Scale(23);
            TextRenderer.DrawText(graphics, _titleText, nameFont,
                new Rectangle(textLeft, Scale(6), textWidth, nameHeight), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var compact = Width < Scale(360);
            TextRenderer.DrawText(graphics, NormalizeMetadata(_metadataText), metaFont,
                new Rectangle(textLeft, Scale(27), textWidth, Math.Max(1, Height - Scale(29))), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                (compact ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
        }
        else
        {
            TextRenderer.DrawText(graphics, _titleText, nameFont,
                new Rectangle(textLeft, 0, textWidth, Height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        using var divider = new Pen(Color.FromArgb(118, Theme.GridRowLine));
        graphics.DrawLine(divider, inset, Height - 1, Math.Max(inset, Width - inset), Height - 1);
    }

    private void DrawIcon(Graphics graphics, Rectangle bounds)
    {
        using var background = new SolidBrush(Blend(Theme.Card, Theme.Background, .22f));
        using var border = new Pen(Blend(Theme.Border, Theme.Accent, .35f));
        using var path = RoundedRectangle(bounds, Scale(4));
        graphics.FillPath(background, path);
        graphics.DrawPath(border, path);

        if (_power == null) return;
        try
        {
            var icon = AssetManager.GetPowerImage(_power)?.Bitmap;
            if (icon != null)
            {
                var inner = Rectangle.Inflate(bounds, -Scale(3), -Scale(3));
                graphics.DrawImage(icon, inner);
            }
        }
        catch
        {
            // Asset loading is optional for designer and deterministic test surfaces.
        }
    }

    private void OnThemeChanged()
    {
        if (!IsDisposed) Invalidate();
    }

    private int Scale(int logical) => Math.Max(1, (int)Math.Round(logical * DeviceDpi / 96f));
    private static string NormalizeMetadata(string text) => string.Join(" · ", text
        .Replace("\r", string.Empty)
        .Split(['\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static Color Blend(Color first, Color second, float amountSecond)
    {
        var amountFirst = 1f - Math.Clamp(amountSecond, 0f, 1f);
        amountSecond = 1f - amountFirst;
        return Color.FromArgb(
            (int)Math.Round(first.A * amountFirst + second.A * amountSecond),
            (int)Math.Round(first.R * amountFirst + second.R * amountSecond),
            (int)Math.Round(first.G * amountFirst + second.G * amountSecond),
            (int)Math.Round(first.B * amountFirst + second.B * amountSecond));
    }

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var diameter = Math.Max(2, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
