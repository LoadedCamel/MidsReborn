using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls.Test;

internal sealed class PowerEffectScopeBar : Control
{
    private static readonly PowerEffectScope[] Scopes =
    [
        PowerEffectScope.All,
        PowerEffectScope.Self,
        PowerEffectScope.Allies,
        PowerEffectScope.Enemies
    ];

    private PowerEffectScope _selectedScope;
    private int _focusedIndex;

    internal event EventHandler<PowerEffectScope>? SelectedScopeChanged;

    internal PowerEffectScope SelectedScope
    {
        get => _selectedScope;
        set
        {
            if (_selectedScope == value) return;
            _selectedScope = value;
            _focusedIndex = Math.Max(0, Array.IndexOf(Scopes, value));
            Invalidate();
        }
    }

    internal IReadOnlyList<string> VisibleScopes => Scopes.Select(scope => scope.ToString()).ToArray();

    private DataViewTheme Theme => DesignMode
        ? ThemeManager.DesignTime.DataView
        : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    private float DpiScale => DeviceDpi / 96f;
    private int Scale(int logical) => Math.Max(1, (int)Math.Round(logical * DpiScale));

    internal PowerEffectScopeBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint |
                 ControlStyles.Selectable, true);
        DoubleBuffered = true;
        TabStop = true;
        AccessibleName = "Effect scope";
        AccessibleDescription = "Filter by effect recipient. Self means the caster of the selected power. Mixed or unspecified recipients appear under All.";
        Height = 38;
        if (!DesignMode) ThemeManager.ThemeChanged += ThemeManagerOnThemeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= ThemeManagerOnThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Theme.Background);
        for (var index = 0; index < Scopes.Length; index++)
        {
            var bounds = GetScopeBounds(index);
            DrawScope(e.Graphics, bounds, Scopes[index], index);
        }
    }

    private void DrawScope(Graphics graphics, Rectangle bounds, PowerEffectScope scope, int index)
    {
        var selected = scope == _selectedScope;
        using var path = RoundedRectangle(bounds, Scale(4));
        using var fill = new LinearGradientBrush(bounds,
            selected ? Theme.TabActiveTop : Theme.TabInactiveTop,
            selected ? Theme.TabActiveBottom : Theme.TabInactiveBottom,
            LinearGradientMode.Vertical);
        using var border = new Pen(selected ? Theme.Accent : Theme.TabBorder);
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
        TextRenderer.DrawText(graphics, scope.ToString().ToUpperInvariant(), Font, bounds,
            selected ? Theme.ValueText : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        var index = HitTest(e.Location);
        if (index >= 0) Select(index, notify: true);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left)
        {
            Select((_focusedIndex - 1 + Scopes.Length) % Scopes.Length, notify: true);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right)
        {
            Select((_focusedIndex + 1) % Scopes.Length, notify: true);
            e.Handled = true;
        }
        else if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            Select(_focusedIndex, notify: true);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    private void Select(int index, bool notify)
    {
        _focusedIndex = Math.Clamp(index, 0, Scopes.Length - 1);
        var next = Scopes[_focusedIndex];
        var changed = next != _selectedScope;
        _selectedScope = next;
        Invalidate();
        if (notify && changed) SelectedScopeChanged?.Invoke(this, next);
    }

    private int HitTest(Point point)
    {
        for (var index = 0; index < Scopes.Length; index++)
        {
            if (GetScopeBounds(index).Contains(point))
                return index;
        }
        return -1;
    }

    private Rectangle GetScopeBounds(int index)
    {
        var gap = Scale(5);
        var inset = Scale(5);
        var available = Math.Max(1, ClientSize.Width - inset * 2 - gap * (Scopes.Length - 1));
        var buttonWidth = Math.Min(Scale(72), Math.Max(1, available / Scopes.Length));
        var height = Math.Max(Scale(32), ClientSize.Height - inset * 2);
        return new Rectangle(inset + index * (buttonWidth + gap), inset, buttonWidth, height);
    }

    private void ThemeManagerOnThemeChanged() => Invalidate();

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var diameter = Math.Max(1, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
