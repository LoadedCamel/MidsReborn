using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

public enum MidsSettingsButtonRole
{
    Primary,
    Secondary,
    Immediate,
    Navigation
}

[DesignerCategory("Code")]
public sealed class MidsSettingsButton : Button
{
    public const int LogicalHeight = 34;

    private bool _hovered;
    private MidsSettingsButtonRole _role;

    [DefaultValue(false)]
    public bool UseToolPalette { get; set; }

    [DefaultValue(MidsSettingsButtonRole.Secondary)]
    public MidsSettingsButtonRole Role
    {
        get => _role;
        set { _role = value; Invalidate(); }
    }

    public MidsSettingsButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Height = LogicalHeight;
        MinimumSize = new Size(0, LogicalHeight);
        Margin = Padding.Empty;
        Padding = new Padding(11, 0, 11, 0);
        Font = new Font("Segoe UI Semibold", 9f);
        UseVisualStyleBackColor = false;
        ThemeManager.ThemeChanged += HandleThemeChanged;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var preferred = base.GetPreferredSize(proposedSize);
        var horizontalPadding = Padding.Horizontal + (int)Math.Round(10 * DeviceDpi / 96f);
        var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding);
        return new Size(Math.Max(preferred.Width, text.Width + horizontalPadding),
            Math.Max(preferred.Height, (int)Math.Round(LogicalHeight * DeviceDpi / 96f)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= HandleThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var palette = ThemeManager.CurrentTheme?.Settings ?? ThemeManager.DesignTime.Settings;
        var page = palette?.Page ?? Color.FromArgb(9, 17, 29);
        var border = palette?.Border ?? Color.FromArgb(45, 65, 89);
        var accent = palette?.Accent ?? Color.FromArgb(29, 111, 190);
        var accentStrong = palette?.AccentStrong ?? Color.FromArgb(43, 139, 225);
        var card = palette?.Card ?? Color.FromArgb(10, 34, 55);
        var raised = palette?.CardRaised ?? Color.FromArgb(14, 43, 69);
        var navigation = palette?.Navigation ?? page;
        var selected = Role == MidsSettingsButtonRole.Navigation && Equals(Tag, "nav-selected");
        var (top, bottom) = Role switch
        {
            MidsSettingsButtonRole.Primary => (accentStrong, accent),
            MidsSettingsButtonRole.Immediate => (raised, Blend(raised, page, 0.2f)),
            MidsSettingsButtonRole.Navigation when selected =>
                (palette?.NavigationSelectedTop ?? Color.FromArgb(13, 79, 124),
                    palette?.NavigationSelectedBottom ?? Color.FromArgb(8, 49, 82)),
            MidsSettingsButtonRole.Navigation when _hovered =>
                (Blend(navigation, palette?.NavigationSelectedTop ?? accent, 0.28f),
                    Blend(navigation, palette?.NavigationSelectedBottom ?? accent, 0.18f)),
            MidsSettingsButtonRole.Navigation => (navigation, navigation),
            _ => (card, Blend(card, page, 0.18f))
        };
        if (UseToolPalette)
        {
            var commands = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Button;
            top = commands.GradientTop;
            bottom = commands.GradientBottom;
        }
        if (_hovered && Role != MidsSettingsButtonRole.Navigation)
        {
            top = Blend(top, Color.White, 0.07f);
            bottom = Blend(bottom, Color.White, 0.04f);
        }
        if (!Enabled)
        {
            top = Blend(top, page, 0.5f);
            bottom = Blend(bottom, page, 0.5f);
        }
        pevent.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = Role == MidsSettingsButtonRole.Navigation
            ? new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1))
            : Rectangle.Inflate(ClientRectangle, -1, -1);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var radius = Role == MidsSettingsButtonRole.Navigation ? 0 : Math.Max(2, (int)Math.Round(3 * DeviceDpi / 96f));
        using var path = Rounded(bounds, radius);
        using var brush = new LinearGradientBrush(bounds, top, bottom, 90f);
        using var pen = new Pen(Role == MidsSettingsButtonRole.Primary ? accentStrong : border);
        pevent.Graphics.FillPath(brush, path);
        if (Role != MidsSettingsButtonRole.Navigation) pevent.Graphics.DrawPath(pen, path);
        if (selected)
        {
            using var rail = new SolidBrush(palette?.Focus ?? Color.Cyan);
            pevent.Graphics.FillRectangle(rail, 0, 0, Math.Max(3, (int)Math.Round(3 * DeviceDpi / 96f)), Height);
        }
        var foreground = Enabled ? palette?.Text ?? Color.WhiteSmoke : palette?.DisabledText ?? Color.Gray;
        var textBounds = bounds;
        textBounds.Y += Padding.Top;
        textBounds.Height = Math.Max(1, textBounds.Height - Padding.Vertical);
        if (Image != null)
        {
            var inset = Math.Max(10, Padding.Left);
            pevent.Graphics.DrawImage(Image, inset, (Height - Image.Height) / 2, Image.Width, Image.Height);
            textBounds.X += inset + Image.Width + Math.Max(8, (int)(8 * DeviceDpi / 96f));
            textBounds.Width -= textBounds.X;
        }
        else if (TextAlign == ContentAlignment.MiddleLeft)
        {
            textBounds.X += Padding.Left;
            textBounds.Width = Math.Max(1, textBounds.Width - Padding.Horizontal);
        }
        TextRenderer.DrawText(pevent.Graphics, Text, Font, textBounds, foreground,
            (TextAlign is ContentAlignment.MiddleLeft ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) |
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
        {
            var focusBounds = Rectangle.Inflate(bounds, -1, -1);
            var focusRadius = Math.Max(1, radius - 1);
            using var focusPath = Rounded(focusBounds, focusRadius);
            using var focusPen = new Pen(palette?.Focus ?? Color.Cyan,
                Math.Max(1f, (float)Math.Round(1.5f * DeviceDpi / 96f, 1)))
            {
                Alignment = PenAlignment.Inset
            };
            pevent.Graphics.DrawPath(focusPen, focusPath);
        }
    }

    private void HandleThemeChanged() => Invalidate();
    private static Color Blend(Color a, Color b, float amount) => Color.FromArgb(
        (int)(a.A + (b.A - a.A) * amount),
        (int)(a.R + (b.R - a.R) * amount),
        (int)(a.G + (b.G - a.G) * amount),
        (int)(a.B + (b.B - a.B) * amount));
    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
