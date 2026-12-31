using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DefaultEvent(nameof(CheckedChanged))]
[DesignerCategory("Code")]
public sealed class MidsToggleSwitch : Control
{
    private bool _checked;
    public event EventHandler? CheckedChanged;

    [DefaultValue(false)]
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); }
    }

    public MidsToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(58, 24);
        MinimumSize = new Size(50, 20);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
        ThemeManager.ThemeChanged += HandleThemeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= HandleThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { Checked = !Checked; e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var palette = ThemeManager.CurrentTheme?.Settings ?? ThemeManager.DesignTime.Settings;
        var rail = Checked ? palette?.Accent ?? Color.FromArgb(29, 111, 190) : palette?.Input ?? Color.FromArgb(5, 22, 36);
        var railBorder = Checked ? palette?.AccentStrong ?? Color.FromArgb(43, 139, 225) : palette?.Border ?? Color.DimGray;
        var thumb = palette?.Text ?? Color.WhiteSmoke;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var railBounds = Rectangle.Inflate(ClientRectangle, -1, -3);
        using var railPath = Capsule(railBounds);
        using var railBrush = new SolidBrush(Enabled ? rail : Color.FromArgb(110, rail));
        e.Graphics.FillPath(railBrush, railPath);
        using var borderPen = new Pen(Enabled ? railBorder : Color.FromArgb(110, railBorder));
        e.Graphics.DrawPath(borderPen, railPath);
        var diameter = railBounds.Height - 4;
        var x = Checked ? railBounds.Right - diameter - 2 : railBounds.Left + 2;
        var stateBounds = Checked
            ? Rectangle.FromLTRB(railBounds.Left + 3, railBounds.Top, x - 1, railBounds.Bottom)
            : Rectangle.FromLTRB(x + diameter + 1, railBounds.Top, railBounds.Right - 3, railBounds.Bottom);
        using var stateFont = new Font("Segoe UI Semibold", 6.75f);
        TextRenderer.DrawText(e.Graphics, Checked ? "ON" : "OFF", stateFont, stateBounds,
            Enabled ? palette?.Text ?? Color.WhiteSmoke : palette?.DisabledText ?? Color.Gray,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        using var thumbBrush = new SolidBrush(Enabled ? thumb : Color.FromArgb(150, thumb));
        e.Graphics.FillEllipse(thumbBrush, x, railBounds.Top + 2, diameter, diameter);
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(palette?.Focus ?? Color.Cyan) { DashStyle = DashStyle.Dot };
            e.Graphics.DrawRectangle(focus, 0, 0, Width - 1, Height - 1);
        }
    }

    private void HandleThemeChanged() => Invalidate();
    private static GraphicsPath Capsule(Rectangle bounds)
    {
        var path = new GraphicsPath();
        var diameter = bounds.Height;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 90, 180);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 180);
        path.CloseFigure();
        return path;
    }
}
