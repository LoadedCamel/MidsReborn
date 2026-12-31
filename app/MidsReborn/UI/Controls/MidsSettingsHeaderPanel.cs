using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
public sealed class MidsSettingsHeaderPanel : TableLayoutPanel
{
    public MidsSettingsHeaderPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ThemeManager.ThemeChanged += HandleThemeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= HandleThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        var bounds = ClientRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        // The shell header is a neutral raised surface. Pulling the selected-nav
        // cyan into it made the title look like a separate highlighted button.
        var top = Blend(palette.CardRaised, palette.Page, 0.04f);
        var bottom = Blend(palette.CardRaised, palette.Page, 0.18f);
        using var fill = new LinearGradientBrush(bounds, top, bottom, 90f);
        e.Graphics.FillRectangle(fill, bounds);
        using var edge = new Pen(palette.Border);
        e.Graphics.DrawLine(edge, 0, Height - 1, Width, Height - 1);
    }

    private void HandleThemeChanged() => Invalidate(true);

    private static Color Blend(Color a, Color b, float amount) => Color.FromArgb(
        (int)(a.A + (b.A - a.A) * amount),
        (int)(a.R + (b.R - a.R) * amount),
        (int)(a.G + (b.G - a.G) * amount),
        (int)(a.B + (b.B - a.B) * amount));
}
