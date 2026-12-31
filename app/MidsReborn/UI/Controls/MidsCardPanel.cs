using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
public class MidsCardPanel : Panel
{
    private int _cornerRadius = 4;

    [DefaultValue(4)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = Math.Max(0, value); UpdateRegion(); Invalidate(); }
    }

    public Color? CardColor { get; set; }
    public Color? CardTopColor { get; set; }
    public Color? CardBorderColor { get; set; }

    public MidsCardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Padding = new Padding(12);
        TabStop = false;
        ThemeManager.ThemeChanged += HandleThemeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= HandleThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        UpdateRegion();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var palette = ThemeManager.CurrentTheme?.Settings ?? ThemeManager.DesignTime.Settings;
        var fill = CardColor ?? palette?.Card ?? Color.FromArgb(10, 34, 55);
        var top = CardTopColor ?? CardColor ?? palette?.CardRaised ?? Color.FromArgb(14, 43, 69);
        var border = CardBorderColor ?? palette?.Border ?? Color.FromArgb(45, 65, 89);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var path = Rounded(bounds, Scale(_cornerRadius));
        using var brush = new LinearGradientBrush(bounds, top, fill, 90f);
        using var pen = new Pen(border, Math.Max(1, DeviceDpi / 96f));
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(pen, path);
        base.OnPaint(e);
    }

    private void HandleThemeChanged() => Invalidate(true);

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        using var path = Rounded(ClientRectangle, Scale(_cornerRadius));
        Region?.Dispose();
        Region = new Region(path);
    }

    private int Scale(int value) => (int)Math.Round(value * DeviceDpi / 96f);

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
