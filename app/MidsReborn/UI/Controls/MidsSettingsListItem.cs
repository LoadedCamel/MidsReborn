using System.ComponentModel;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
public sealed class MidsSettingsListItem : Control
{
    private bool _hovered;
    private bool _selected;

    [DefaultValue(false)]
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            AccessibleDescription = value ? "Selected item" : "Selectable item";
            Invalidate();
        }
    }

    public MidsSettingsListItem()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
        Height = 34;
        MinimumSize = new Size(80, 32);
        Margin = Padding.Empty;
        Padding = new Padding(10, 0, 8, 0);
        Font = new Font("Segoe UI", 9f);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.ListItem;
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

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Space or Keys.Enter or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        var fill = Selected
            ? palette.CardRaised
            : _hovered ? Blend(palette.Input, palette.CardRaised, 0.45f) : palette.Input;
        using var background = new SolidBrush(fill);
        using var divider = new Pen(palette.Border);
        e.Graphics.FillRectangle(background, ClientRectangle);
        e.Graphics.DrawLine(divider, 0, Height - 1, Width, Height - 1);
        if (Selected)
        {
            using var rail = new SolidBrush(palette.Focus);
            e.Graphics.FillRectangle(rail, 0, 0, Math.Max(3, (int)Math.Round(3 * DeviceDpi / 96f)), Height);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font,
            new Rectangle(Padding.Left, 0, Math.Max(1, Width - Padding.Horizontal), Height),
            Enabled ? palette.Text : palette.DisabledText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), palette.Focus, fill);
    }

    private void HandleThemeChanged() => Invalidate();

    private static Color Blend(Color first, Color second, float amount) => Color.FromArgb(
        (int)(first.A + (second.A - first.A) * amount),
        (int)(first.R + (second.R - first.R) * amount),
        (int)(first.G + (second.G - first.G) * amount),
        (int)(first.B + (second.B - first.B) * amount));
}
