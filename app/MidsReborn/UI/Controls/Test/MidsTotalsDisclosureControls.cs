using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls.Test;

[DesignerCategory("Code")]
internal sealed class MidsTotalsDisclosurePanel : Panel
{
    private const string Summary = "More totals — Recovery, regeneration, accuracy, endurance and damage";
    private bool _expanded;
    private float _uiScale = 1f;
    private Control? _contentControl;

    internal event EventHandler? ExpandedChanged;

    internal float UiScale
    {
        get => _uiScale;
        set { _uiScale = Math.Clamp(value, 0.82f, 1.25f); PerformLayout(); Invalidate(); }
    }

    internal bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            if (_contentControl != null) _contentControl.Visible = value;
            PerformLayout();
            Invalidate();
            ExpandedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal Control? ContentControl
    {
        get => _contentControl;
        set
        {
            if (ReferenceEquals(_contentControl, value)) return;
            if (_contentControl != null) Controls.Remove(_contentControl);
            _contentControl = value;
            if (value != null)
            {
                value.Visible = _expanded;
                Controls.Add(value);
            }
            PerformLayout();
        }
    }

    internal string SummaryText => Summary;

    private DataViewTheme Theme => DesignMode
        ? ThemeManager.DesignTime.DataView
        : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    internal MidsTotalsDisclosurePanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        TabStop = true;
        AccessibleName = "More totals";
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var width = proposedSize.Width > 0 ? proposedSize.Width : Width;
        var header = GetHeaderHeight(width);
        if (!_expanded || _contentControl == null) return new Size(width, header);
        var inset = Scale(6);
        var content = _contentControl.GetPreferredSize(new Size(Math.Max(1, width - inset * 2), 0));
        return new Size(width, header + inset + content.Height + inset);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_contentControl == null) return;
        var header = GetHeaderHeight(ClientSize.Width);
        var inset = Scale(6);
        var width = Math.Max(1, ClientSize.Width - inset * 2);
        var preferred = _contentControl.GetPreferredSize(new Size(width, 0));
        _contentControl.Bounds = new Rectangle(inset, header + inset, width, _expanded ? preferred.Height : 0);
        _contentControl.Visible = _expanded;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var headerHeight = GetHeaderHeight(ClientSize.Width);
        var header = new Rectangle(1, 1, Math.Max(1, ClientSize.Width - 2), Math.Max(1, headerHeight - 2));
        using var fill = new LinearGradientBrush(header, Theme.TabInactiveTop, Theme.TabInactiveBottom, LinearGradientMode.Vertical);
        using var border = new Pen(Theme.TabBorder);
        e.Graphics.FillRectangle(fill, header);
        e.Graphics.DrawRectangle(border, header);
        var marker = _expanded ? "▾" : "▸";
        var markerWidth = Scale(24);
        TextRenderer.DrawText(e.Graphics, marker, Font,
            new Rectangle(header.Left + Scale(6), header.Top, markerWidth, header.Height), Theme.Accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, Summary, Font,
            new Rectangle(header.Left + markerWidth, header.Top, Math.Max(1, header.Width - markerWidth - Scale(6)), header.Height), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            (ClientSize.Width < Scale(560) ? TextFormatFlags.WordBreak : TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine) |
            TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && e.Y <= GetHeaderHeight(ClientSize.Width))
        {
            Focus();
            Expanded = !Expanded;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            Expanded = !Expanded;
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    private int GetHeaderHeight(int width) => width < Scale(560) ? Scale(58) : Scale(38);
    private int Scale(int value) => Math.Max(1, (int)Math.Round(value * _uiScale));
}
