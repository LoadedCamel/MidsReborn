using Mids_Reborn.UI.Theming;
using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Mids_Reborn.UI.Controls.Test;

[DesignerCategory("Code")]
internal sealed class MidsTotalsBarList : Control
{
    private const int DefaultRowHeight = 28;
    private const int RowGap = 3;
    private const int Insets = 0;
    private const int IconSize = 14;

    private readonly List<TotalsBarMetric> _metrics = [];
    private readonly MidsToolTip _toolTip = new() { ShowAlways = true };
    private float _uiScale = 1f;
    private float _scaleMax = 100f;
    private int _sharedLabelWidth;
    private int _sharedValueWidth;
    private int _rowHeightLogical = DefaultRowHeight;

    public bool ShowIcons { get; set; } = true;

    public enum FillPalette
    {
        Defense,
        Resistance
    }

    public float UiScale
    {
        get => _uiScale;
        set
        {
            var clamped = Math.Clamp(value, 0.82f, 1.25f);
            if (Math.Abs(_uiScale - clamped) < 0.01f) return;
            _uiScale = clamped;
            Invalidate();
        }
    }

    public float ScaleMax
    {
        get => _scaleMax;
        set
        {
            var clamped = Math.Max(1f, value);
            if (Math.Abs(_scaleMax - clamped) < 0.01f) return;
            _scaleMax = clamped;
            Invalidate();
        }
    }

    public FillPalette Palette { get; set; } = FillPalette.Defense;

    public int RowHeightLogical
    {
        get => _rowHeightLogical;
        set
        {
            var clamped = Math.Max(22, value);
            if (_rowHeightLogical == clamped) return;
            _rowHeightLogical = clamped;
            Parent?.PerformLayout();
            Invalidate();
        }
    }

    public int SharedLabelWidth
    {
        get => _sharedLabelWidth;
        set
        {
            var clamped = Math.Max(0, value);
            if (_sharedLabelWidth == clamped) return;
            _sharedLabelWidth = clamped;
            Invalidate();
        }
    }

    public int SharedValueWidth
    {
        get => _sharedValueWidth;
        set
        {
            var clamped = Math.Max(0, value);
            if (_sharedValueWidth == clamped) return;
            _sharedValueWidth = clamped;
            Invalidate();
        }
    }

    private DataViewTheme CurrentTheme =>
        DesignMode
            ? ThemeManager.DesignTime.DataView
            : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    public MidsTotalsBarList()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint |
            ControlStyles.SupportsTransparentBackColor,
            true);

        BackColor = Color.Transparent;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        Margin = Padding.Empty;
        TabStop = false;
    }

    public void SetMetrics(IEnumerable<TotalsBarMetric> metrics)
    {
        HideTooltip();
        _metrics.Clear();
        _metrics.AddRange(metrics);
        Invalidate();
    }

    internal IReadOnlyList<string> MetricLabels => _metrics.Select(metric => metric.Label).ToArray();

    public override Size GetPreferredSize(Size proposedSize)
    {
        var width = proposedSize.Width > 0 ? proposedSize.Width : Math.Max(ScalePx(160), Width);
        return new Size(width, MeasureHeight());
    }

    public int MeasureDesiredLabelWidth()
    {
        using var labelFont = new Font(Font.FontFamily, Math.Max(8f, Font.Size - .2f), FontStyle.Regular, GraphicsUnit.Point);
        return MeasureDesiredLabelWidth(labelFont);
    }

    public int MeasureDesiredValueWidth()
    {
        using var valueFont = new Font(Font.FontFamily, Math.Max(8f, Font.Size), FontStyle.Bold, GraphicsUnit.Point);
        return MeasureDesiredValueWidth(valueFont);
    }

    public int MeasureMinimumRequiredWidth()
    {
        var labelWidth = _sharedLabelWidth > 0 ? _sharedLabelWidth : MeasureDesiredLabelWidth();
        var valueWidth = _sharedValueWidth > 0 ? _sharedValueWidth : MeasureDesiredValueWidth();
        return (ShowIcons ? ScalePx(IconSize) + ScalePx(2) : 0) +
               ScalePx(2) * 2 + labelWidth + ScalePx(40) + valueWidth;
    }

    internal bool ContentFitsWithoutEllipsis => ClientSize.Width >= MeasureMinimumRequiredWidth();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        var row = HitTestRow(e.Location);
        var tooltip = row >= 0 && row < _metrics.Count ? _metrics[row].Tooltip : string.Empty;
        if (!string.IsNullOrWhiteSpace(tooltip))
        {
            _toolTip.ToolTipTitle = _metrics[row].Label;
            _toolTip.ShowAvoiding(this, tooltip, GetRowBounds(row), e.Location);
        }
        else HideTooltip();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (ClientRectangle.Contains(PointToClient(Cursor.Position))) return;
        HideTooltip();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        if (Parent != null)
        {
            var state = pevent.Graphics.Save();
            try
            {
                pevent.Graphics.TranslateTransform(-Left, -Top);
                using var parentArgs = new PaintEventArgs(pevent.Graphics, Parent.ClientRectangle);
                InvokePaintBackground(Parent, parentArgs);
            }
            finally
            {
                pevent.Graphics.Restore(state);
            }
        }
        else
        {
            base.OnPaintBackground(pevent);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var theme = CurrentTheme;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        using var labelFont = new Font(Font.FontFamily, Math.Max(8f, Font.Size - .2f), FontStyle.Regular, GraphicsUnit.Point);
        using var valueFont = new Font(Font.FontFamily, Math.Max(8f, Font.Size), FontStyle.Bold, GraphicsUnit.Point);

        var inset = ScalePx(Insets);
        var rowHeight = ScalePx(_rowHeightLogical);
        var rowGap = ScalePx(RowGap);
        var iconSize = ShowIcons ? ScalePx(IconSize) : 0;
        var rowWidth = Math.Max(1, ClientSize.Width - inset * 2);
        var barGap = ScalePx(2);
        CalculateColumnWidths(labelFont, valueFont, rowWidth, iconSize, barGap, out var labelWidth, out var valueWidth, out var barWidth);

        for (var i = 0; i < _metrics.Count; i++)
        {
            var metric = _metrics[i];
            var rowRect = new Rectangle(inset, inset + i * (rowHeight + rowGap), rowWidth, rowHeight);
            var iconRect = new Rectangle(rowRect.Left, rowRect.Top + (rowHeight - iconSize) / 2, iconSize, iconSize);
            var labelRect = new Rectangle(ShowIcons ? iconRect.Right + barGap : rowRect.Left, rowRect.Top, labelWidth, rowHeight);
            var barHeight = Math.Max(7, ScalePx(9));
            var barRect = new Rectangle(
                labelRect.Right + barGap,
                rowRect.Top + Math.Max(0, (rowRect.Height - barHeight) / 2),
                barWidth,
                barHeight);
            var valueRect = new Rectangle(barRect.Right + barGap, rowRect.Top, valueWidth, rowHeight);

            if (ShowIcons) MidsTotalsIconCache.Draw(g, iconRect, metric.Icon, metric.AccentColor);

            TextRenderer.DrawText(
                g,
                metric.Label,
                labelFont,
                labelRect,
                theme.Text,
                TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);

            DrawRail(g, barRect, theme, metric);

            TextRenderer.DrawText(
                g,
                metric.Value,
                valueFont,
                valueRect,
                theme.Text,
                TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        }
    }

    private void DrawRail(Graphics g, Rectangle rect, DataViewTheme theme, TotalsBarMetric metric)
    {
        using var railPath = RoundedRect(rect, Math.Max(4, rect.Height / 2));
        using var railBrush = new LinearGradientBrush(
            rect,
            Color.FromArgb(42, 49, 67),
            Color.FromArgb(27, 31, 43),
            LinearGradientMode.Vertical);
        using var railPen = new Pen(Color.FromArgb(118, theme.GridHeaderBorder));

        g.FillPath(railBrush, railPath);
        g.DrawPath(railPen, railPath);

        var fillRatio = Math.Clamp(metric.BarValue / Math.Max(1f, _scaleMax), 0f, 1f);
        var fillWidth = Math.Max(0, (int)Math.Round((rect.Width - 4) * fillRatio));
        if (fillWidth > 0)
        {
            var fillRect = new Rectangle(rect.Left + 1, rect.Top + 1, fillWidth, Math.Max(2, rect.Height - 2));
            using var fillPath = RoundedRect(fillRect, Math.Max(2, fillRect.Height / 2));
            var (fillTop, fillBottom) = GetPaletteColors(theme);
            using var fillBrush = new LinearGradientBrush(fillRect, fillTop, fillBottom, LinearGradientMode.Vertical);
            g.FillPath(fillBrush, fillPath);
        }

        var markerRatio = Math.Clamp(metric.MarkerValue / Math.Max(1f, _scaleMax), 0f, 1f);
        var markerX = rect.Left + 1 + (int)Math.Round((rect.Width - 2) * markerRatio);
        using var markerPen = new Pen(Color.FromArgb(224, 232, 184, 74), Math.Max(1, ScalePx(2)));
        g.DrawLine(markerPen, markerX, rect.Top - ScalePx(1), markerX, rect.Bottom + ScalePx(1));
    }

    private (Color top, Color bottom) GetPaletteColors(DataViewTheme theme)
    {
        var role = Palette == FillPalette.Resistance
            ? DataViewSemanticColorRole.Resistance
            : DataViewSemanticColorRole.Defense;
        var color = DataViewSemanticColors.Resolve(role, theme);
        return (Blend(color, Color.White, .12f), Blend(color, Color.Black, .22f));
    }

    private int HitTestRow(Point location)
    {
        for (var i = 0; i < _metrics.Count; i++)
        {
            var rowRect = GetRowBounds(i);
            if (rowRect.Contains(location))
            {
                return i;
            }
        }

        return -1;
    }

    private Rectangle GetRowBounds(int index)
    {
        var inset = ScalePx(Insets);
        var rowHeight = ScalePx(_rowHeightLogical);
        var rowGap = ScalePx(RowGap);
        return new Rectangle(
            inset,
            inset + index * (rowHeight + rowGap),
            Math.Max(1, ClientSize.Width - inset * 2),
            rowHeight);
    }

    private void HideTooltip()
    {
        _toolTip.ToolTipTitle = string.Empty;
        _toolTip.Hide(this);
    }

    private int MeasureHeight()
    {
        if (_metrics.Count == 0)
        {
            return 0;
        }

        var inset = ScalePx(Insets);
        var rowHeight = ScalePx(_rowHeightLogical);
        var rowGap = ScalePx(RowGap);
        return inset * 2 + _metrics.Count * rowHeight + (_metrics.Count - 1) * rowGap;
    }

    private int ScalePx(int value) => Math.Max(1, (int)Math.Round(value * _uiScale));

    private void CalculateColumnWidths(Font labelFont, Font valueFont, int rowWidth, int iconSize, int barGap, out int labelWidth, out int valueWidth, out int barWidth)
    {
        var available = Math.Max(1, rowWidth - iconSize - barGap * (ShowIcons ? 3 : 2));
        var minimumBarWidth = ScalePx(40);
        var desiredLabelWidth = _sharedLabelWidth > 0 ? _sharedLabelWidth : MeasureDesiredLabelWidth(labelFont);
        var desiredValueWidth = _sharedValueWidth > 0 ? _sharedValueWidth : MeasureDesiredValueWidth(valueFont);

        valueWidth = Math.Min(desiredValueWidth, Math.Max(1, available - minimumBarWidth - 1));
        labelWidth = Math.Min(desiredLabelWidth, Math.Max(1, available - valueWidth - minimumBarWidth));
        barWidth = Math.Max(1, available - labelWidth - valueWidth);
    }

    private int MeasureDesiredLabelWidth(Font labelFont)
    {
        var max = 0;
        foreach (var metric in _metrics)
        {
            var measured = TextRenderer.MeasureText(
                metric.Label,
                labelFont,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            max = Math.Max(max, measured);
        }

        return Math.Max(ScalePx(56), max + ScalePx(4));
    }

    private int MeasureDesiredValueWidth(Font valueFont)
    {
        var max = 0;
        foreach (var metric in _metrics)
        {
            var measured = TextRenderer.MeasureText(
                metric.Value,
                valueFont,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            max = Math.Max(max, measured);
        }

        // EndEllipsis needs a little breathing room even when the measured
        // glyph width exactly matches the destination rectangle.
        return Math.Max(ScalePx(34), max + ScalePx(4));
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(bounds);
            path.CloseFigure();
            return path;
        }

        int diameter = radius * 2;
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color Blend(Color a, Color b, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        float inverse = 1f - amount;
        return Color.FromArgb(
            (int)Math.Round(a.A * inverse + b.A * amount),
            (int)Math.Round(a.R * inverse + b.R * amount),
            (int)Math.Round(a.G * inverse + b.G * amount),
            (int)Math.Round(a.B * inverse + b.B * amount));
    }
}
