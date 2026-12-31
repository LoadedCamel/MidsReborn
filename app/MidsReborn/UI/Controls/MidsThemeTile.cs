using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
public sealed class MidsThemeTile : Control
{
    private bool _hovered;
    private bool _selected;
    private string _themeName = string.Empty;
    private bool _isUserTheme;

    public string ThemeName
    {
        get => _themeName;
        set
        {
            _themeName = value ?? string.Empty;
            AccessibleName = $"{_themeName} theme";
            Invalidate();
        }
    }

    public bool IsUserTheme
    {
        get => _isUserTheme;
        set { _isUserTheme = value; Invalidate(); }
    }

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            AccessibleDescription = value ? "Selected application theme" : "Application theme";
            Invalidate();
        }
    }

    public MidsThemeTile()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
        Size = new Size(154, 62);
        MinimumSize = new Size(132, 58);
        Margin = new Padding(0, 0, 8, 8);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.RadioButton;
        ThemeManager.ThemeChanged += HandleThemeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= HandleThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnClick(EventArgs e)
    {
        Focus();
        base.OnClick(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Space or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var current = ThemeManager.CurrentTheme?.Settings ?? ThemeManager.DesignTime.Settings;
        var preview = ThemeManager.GetTheme(ThemeName)?.Settings ?? current;
        var page = preview?.Page ?? Color.FromArgb(5, 20, 34);
        var card = preview?.Card ?? Color.FromArgb(10, 34, 55);
        var raised = preview?.CardRaised ?? Color.FromArgb(14, 43, 69);
        var border = Selected
            ? current?.Focus ?? Color.Cyan
            : preview?.Border ?? Color.FromArgb(48, 82, 108);
        if (_hovered && !Selected) border = current?.AccentStrong ?? Color.DeepSkyBlue;
        var text = preview?.Text ?? Color.WhiteSmoke;
        var muted = preview?.MutedText ?? Color.LightSteelBlue;
        var accent = preview?.AccentStrong ?? Color.DodgerBlue;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
        using var path = Rounded(bounds, Scale(5));
        using var fill = new LinearGradientBrush(bounds, raised, card, 90f);
        using var pen = new Pen(border, Selected ? Scale(2) : Math.Max(1, Scale(1)));
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(pen, path);

        var inset = Scale(10);
        var nameBounds = new Rectangle(inset, Scale(7), Math.Max(1, Width - inset * 2 - Scale(16)), Scale(19));
        using var nameFont = new Font("Segoe UI Semibold", 9f);
        TextRenderer.DrawText(e.Graphics, ThemeName, nameFont, nameBounds, text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var detailBounds = new Rectangle(inset, Scale(27), Math.Max(1, Width - inset * 2), Scale(16));
        TextRenderer.DrawText(e.Graphics, IsUserTheme ? "Custom theme" : "Built-in theme", Font, detailBounds, muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var swatchY = Height - Scale(10);
        using var swatch1 = new SolidBrush(page);
        using var swatch2 = new SolidBrush(accent);
        using var swatch3 = new SolidBrush(preview?.Success ?? Color.MediumSeaGreen);
        e.Graphics.FillRectangle(swatch1, inset, swatchY, Scale(28), Scale(4));
        e.Graphics.FillRectangle(swatch2, inset + Scale(32), swatchY, Scale(28), Scale(4));
        e.Graphics.FillRectangle(swatch3, inset + Scale(64), swatchY, Scale(28), Scale(4));

        if (Selected)
        {
            using var selectedBrush = new SolidBrush(current?.Focus ?? Color.Cyan);
            e.Graphics.FillEllipse(selectedBrush, Width - Scale(18), Scale(8), Scale(8), Scale(8));
        }
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -Scale(4), -Scale(4)), text, card);
    }

    private void HandleThemeChanged() => Invalidate();
    private int Scale(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));

    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        radius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        if (radius <= 0) { path.AddRectangle(bounds); return path; }
        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
