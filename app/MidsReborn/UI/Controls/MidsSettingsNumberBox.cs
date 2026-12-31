using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
[DefaultEvent(nameof(ValueChanged))]
public sealed class MidsSettingsNumberBox : Control
{
    private readonly TextBox _editor;
    private decimal _value;
    private decimal _minimum;
    private decimal _maximum = 100;
    private decimal _increment = 1;
    private int _decimalPlaces;
    private bool _updatingText;
    private bool _showSpinner = true;
    private bool _useDataViewPalette;

    [DefaultValue(false)]
    public bool CommitOnValidation { get; set; }

    [DefaultValue(true)]
    public bool ShowSpinner
    {
        get => _showSpinner;
        set { _showSpinner = value; LayoutEditor(); Invalidate(); }
    }

    public HorizontalAlignment TextAlignment
    {
        get => _editor.TextAlign;
        set => _editor.TextAlign = value;
    }

    [DefaultValue(false)]
    public bool UseDataViewPalette
    {
        get => _useDataViewPalette;
        set { _useDataViewPalette = value; ApplyTheme(); }
    }

    public event EventHandler? ValueChanged;

    public decimal Minimum
    {
        get => _minimum;
        set { _minimum = value; if (_maximum < value) _maximum = value; Value = _value; }
    }

    public decimal Maximum
    {
        get => _maximum;
        set { _maximum = Math.Max(value, _minimum); Value = _value; }
    }

    public decimal Increment
    {
        get => _increment;
        set => _increment = value <= 0 ? 1 : value;
    }

    public int DecimalPlaces
    {
        get => _decimalPlaces;
        set { _decimalPlaces = Math.Clamp(value, 0, 6); UpdateText(); }
    }

    public decimal Value
    {
        get => _value;
        set => SetValue(value, true);
    }

    public MidsSettingsNumberBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(92, 34);
        TabStop = true;
        _editor = new TextBox
        {
            BorderStyle = BorderStyle.None,
            TextAlign = HorizontalAlignment.Left,
            Font = new Font("Segoe UI", 9.5f),
            TabStop = false,
            Tag = "settings-number-editor"
        };
        _editor.TextChanged += EditorTextChanged;
        _editor.Leave += (_, _) => CommitEditor();
        _editor.KeyDown += EditorKeyDown;
        Controls.Add(_editor);
        LayoutEditor();
        ThemeManager.ThemeChanged += ApplyTheme;
        EnabledChanged += (_, _) => ApplyTheme();
        ApplyTheme();
        UpdateText();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= ApplyTheme;
        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutEditor();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        LayoutEditor();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (_editor is null) return;
        _editor.Font = Font;
        LayoutEditor();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutEditor();
        Invalidate();
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        _editor.Focus();
        _editor.SelectAll();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var buttonWidth = ScaleLogical(22);
        if (ShowSpinner && e.X >= Width - buttonWidth)
        {
            Adjust(e.Y < Height / 2 ? Increment : -Increment);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Adjust(e.Delta > 0 ? Increment : -Increment);
        base.OnMouseWheel(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        var dataView = UseDataViewPalette ? (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView : null;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
        using var path = Rounded(bounds, ScaleLogical(3));
        using var fill = new SolidBrush(dataView?.Background ?? palette.Input);
        using var border = new Pen(Focused || _editor.Focused ? palette.Focus : dataView?.Border ?? palette.Border);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);
        if (!ShowSpinner) return;
        var buttonLeft = Width - ScaleLogical(22);
        using var divider = new Pen(palette.Border);
        e.Graphics.DrawLine(divider, buttonLeft, 2, buttonLeft, Height - 3);
        using var arrow = new SolidBrush(Enabled ? palette.MutedText : palette.DisabledText);
        DrawArrow(e.Graphics, arrow, buttonLeft + ScaleLogical(7), ScaleLogical(9), up: true);
        DrawArrow(e.Graphics, arrow, buttonLeft + ScaleLogical(7), Height - ScaleLogical(10), up: false);
    }

    private void EditorTextChanged(object? sender, EventArgs e)
    {
        if (_updatingText || CommitOnValidation) return;
        if (!decimal.TryParse(_editor.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) ||
            parsed < Minimum || parsed > Maximum) return;
        SetValue(parsed, true, updateText: false);
    }

    private void EditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
        {
            Adjust(e.KeyCode == Keys.Up ? Increment : -Increment);
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Enter)
        {
            CommitEditor();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Escape && CommitOnValidation)
        {
            UpdateText();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    private void CommitEditor()
    {
        if (CommitOnValidation &&
            decimal.TryParse(_editor.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) &&
            parsed >= Minimum && parsed <= Maximum)
        {
            SetValue(parsed, true);
        }
        else UpdateText();
    }

    private void Adjust(decimal delta) => SetValue(_value + delta, true);

    private void SetValue(decimal value, bool raise, bool updateText = true)
    {
        var normalized = Math.Round(Math.Clamp(value, Minimum, Maximum), DecimalPlaces);
        if (_value == normalized)
        {
            if (updateText) UpdateText();
            return;
        }
        _value = normalized;
        if (updateText) UpdateText();
        if (raise) ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateText()
    {
        _updatingText = true;
        _editor.Text = _value.ToString($"F{DecimalPlaces}", CultureInfo.CurrentCulture);
        _updatingText = false;
    }

    private void ApplyTheme()
    {
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        var dataView = UseDataViewPalette ? (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView : null;
        BackColor = dataView?.Background ?? palette.Input;
        ForeColor = dataView?.Text ?? palette.Text;
        _editor.BackColor = BackColor;
        _editor.ForeColor = Enabled ? ForeColor : palette.DisabledText;
        Invalidate();
    }

    private void LayoutEditor()
    {
        if (_editor is null) return;

        var buttonWidth = ShowSpinner ? ScaleLogical(22) : 0;
        var leftInset = ScaleLogical(9);
        var rightInset = ScaleLogical(4);
        var editorHeight = Math.Min(_editor.PreferredHeight, Math.Max(1, ClientSize.Height - ScaleLogical(4)));
        var editorWidth = Math.Max(12, ClientSize.Width - buttonWidth - leftInset - rightInset);
        var editorTop = Math.Max(1, (ClientSize.Height - editorHeight) / 2);
        _editor.SetBounds(leftInset, editorTop, editorWidth, editorHeight);
    }

    private int ScaleLogical(int value) => (int)Math.Round(value * DeviceDpi / 96f);

    private void DrawArrow(Graphics graphics, Brush brush, int x, int y, bool up)
    {
        var width = ScaleLogical(7);
        var height = ScaleLogical(4);
        Point[] points = up
            ? [new(x, y + height), new(x + width / 2, y), new(x + width, y + height)]
            : [new(x, y), new(x + width / 2, y + height), new(x + width, y)];
        graphics.FillPolygon(brush, points);
    }

    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Max(2, radius * 2);
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
