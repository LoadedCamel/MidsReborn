using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls.Test;

internal sealed record EnhancementValueMetricDiagnostics(
    string Label,
    string ValueText,
    float Applied,
    float PreEd,
    EnhancementDiversificationBand EdBand);

[DesignerCategory("Code")]
internal sealed partial class MidsEnhancementValuesPanel : Control
{
    private sealed record Metric(
        string Label,
        string ValueText,
        float Applied,
        float PreEd,
        string Tooltip,
        EnhancementDiversificationBand EdBand);

    private readonly List<Metric> _metrics = [];
    private readonly ToolTip _toolTip = new();
    private float _uiScale = 1f;

    internal float UiScale
    {
        get => _uiScale;
        set
        {
            var next = Math.Clamp(value, .82f, 1.25f);
            if (Math.Abs(next - _uiScale) < .01f) return;
            _uiScale = next;
            Parent?.PerformLayout();
            Invalidate();
        }
    }

    internal IReadOnlyList<EnhancementValueMetricDiagnostics> MetricDiagnostics => _metrics
        .Select(metric => new EnhancementValueMetricDiagnostics(
            metric.Label, metric.ValueText, metric.Applied, metric.PreEd, metric.EdBand))
        .ToArray();

    private DataViewTheme Theme => DesignMode
        ? ThemeManager.DesignTime.DataView
        : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    internal MidsEnhancementValuesPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        AccessibleName = "Enhancement Values and ED";
        TabStop = true;
    }

    internal void SetItems(IEnumerable<PairedListEx.Item> items)
    {
        _metrics.Clear();
        foreach (var item in items)
        {
            var label = (item.Name ?? string.Empty).Trim().TrimEnd(':');
            var value = item.Value ?? string.Empty;
            var values = PercentPattern().Matches(value)
                .Select(match => float.TryParse(match.Groups[1].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var parsed) ? parsed : 0f)
                .ToArray();
            var applied = values.FirstOrDefault();
            var preEd = values.Length > 1 ? values[1] : applied;
            var edBand = item.UseUniqueColor
                ? EnhancementDiversificationBand.StageThree
                : item.UseAlternateColor
                    ? EnhancementDiversificationBand.StageTwo
                    : item.UseSpecialColor
                        ? EnhancementDiversificationBand.StageOne
                        : EnhancementDiversificationBand.None;
            _metrics.Add(new Metric(
                label,
                value,
                Math.Max(0f, applied),
                Math.Max(0f, preEd),
                item.ToolTip ?? string.Empty,
                edBand));
        }

        if (_metrics.Count == 1 && _metrics[0].Label.Equals("Local bonuses", StringComparison.OrdinalIgnoreCase) &&
            _metrics[0].ValueText.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            _metrics.Clear();
        }
        Parent?.PerformLayout();
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var width = proposedSize.Width > 0 ? proposedSize.Width : Math.Max(Scale(260), Width);
        var columns = width >= Scale(390) && _metrics.Count > 1 ? 2 : 1;
        var rows = Math.Max(1, (int)Math.Ceiling(_metrics.Count / (double)columns));
        return new Size(width, Scale(46) + rows * Scale(82) + Scale(70));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using var shell = RoundedRectangle(bounds, Scale(6));
        using var fill = new LinearGradientBrush(bounds, Blend(Theme.Card, Theme.Background, .08f), Theme.Background,
            LinearGradientMode.Vertical);
        using var border = new Pen(Blend(Theme.Border, Theme.Accent, .22f));
        e.Graphics.FillPath(fill, shell);
        e.Graphics.DrawPath(border, shell);

        var pad = Scale(12);
        using var headingFont = new Font(Font.FontFamily, Math.Max(8.5f, Font.Size), FontStyle.Bold);
        using var valueFont = new Font(Font.FontFamily, Math.Max(9f, Font.Size + .25f), FontStyle.Regular);
        TextRenderer.DrawText(e.Graphics, "ENHANCEMENT VALUES / ED", headingFont,
            new Rectangle(pad, Scale(8), Math.Max(1, Width - pad * 2), Scale(24)), Theme.Accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        if (_metrics.Count == 0)
        {
            TextRenderer.DrawText(e.Graphics, "No local enhancement values", Font,
                new Rectangle(pad, Scale(45), Math.Max(1, Width - pad * 2), Scale(28)), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        else
        {
            var columns = Width >= Scale(390) && _metrics.Count > 1 ? 2 : 1;
            var gap = Scale(16);
            var columnWidth = Math.Max(1, (Width - pad * 2 - gap * (columns - 1)) / columns);
            for (var index = 0; index < _metrics.Count; index++)
            {
                var column = index % columns;
                var row = index / columns;
                DrawMetric(e.Graphics, _metrics[index], new Rectangle(
                    pad + column * (columnWidth + gap), Scale(40) + row * Scale(82), columnWidth, Scale(72)), valueFont);
            }
        }

        var footerTop = Height - Scale(62);
        using var divider = new Pen(Color.FromArgb(105, Theme.GridRowLine));
        e.Graphics.DrawLine(divider, pad, footerTop, Width - pad, footerTop);
        DrawLegend(e.Graphics, new Point(pad, footerTop + Scale(12)), DataViewSemanticColors.EdApplied, "After ED");
        DrawLegend(e.Graphics, new Point(pad + Scale(112), footerTop + Scale(12)), DataViewSemanticColors.EdLost, "Lost to ED");
        var constrainedMetric = _metrics
            .OrderByDescending(metric => metric.EdBand)
            .ThenByDescending(metric => metric.PreEd - metric.Applied)
            .FirstOrDefault(metric => metric.EdBand != EnhancementDiversificationBand.None);
        if (constrainedMetric is not null)
        {
            var bandLabel = constrainedMetric.EdBand switch
            {
                EnhancementDiversificationBand.StageOne => "ED stage 1",
                EnhancementDiversificationBand.StageTwo => "ED stage 2",
                EnhancementDiversificationBand.StageThree => "ED stage 3",
                _ => "No ED"
            };
            TextRenderer.DrawText(e.Graphics, $"●  {constrainedMetric.Label}: {bandLabel}", Font,
                new Rectangle(pad, footerTop + Scale(34), Math.Max(1, Width - pad * 2), Scale(22)),
                DataViewSemanticColors.ResolveEdBand(constrainedMetric.EdBand, Theme),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    private void DrawMetric(Graphics graphics, Metric metric, Rectangle bounds, Font valueFont)
    {
        var labelRect = new Rectangle(bounds.Left, bounds.Top, bounds.Width, Scale(18));
        TextRenderer.DrawText(graphics, metric.Label, Font, labelRect, Theme.Accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var valueRect = new Rectangle(bounds.Left, bounds.Top + Scale(17), bounds.Width, Scale(19));
        var bandColor = DataViewSemanticColors.ResolveEdBand(metric.EdBand, Theme);
        TextRenderer.DrawText(graphics, metric.ValueText, valueFont, valueRect, bandColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var rail = new Rectangle(bounds.Left, bounds.Top + Scale(40), bounds.Width, Scale(12));
        using var railPath = RoundedRectangle(rail, Scale(3));
        using var railFill = new LinearGradientBrush(rail, Color.FromArgb(20, 41, 71), Color.FromArgb(10, 23, 41),
            LinearGradientMode.Vertical);
        using var railBorder = new Pen(Color.FromArgb(100, Theme.Border));
        graphics.FillPath(railFill, railPath);
        graphics.DrawPath(railBorder, railPath);

        var denominator = Math.Max(100f, metric.PreEd);
        var appliedWidth = Math.Clamp((int)Math.Round(rail.Width * Math.Min(metric.Applied, denominator) / denominator), 0, rail.Width);
        var preEdWidth = Math.Clamp((int)Math.Round(rail.Width * Math.Min(metric.PreEd, denominator) / denominator), appliedWidth, rail.Width);
        if (appliedWidth > 0)
        {
            var appliedColor = metric.EdBand == EnhancementDiversificationBand.None
                ? DataViewSemanticColors.EdApplied
                : bandColor;
            using var applied = new LinearGradientBrush(new Rectangle(rail.Left, rail.Top, appliedWidth, rail.Height),
                Blend(appliedColor, Color.White, .12f), Blend(appliedColor, Color.Black, .18f), LinearGradientMode.Vertical);
            graphics.FillRectangle(applied, rail.Left, rail.Top + 1, appliedWidth, Math.Max(1, rail.Height - 2));
        }
        if (preEdWidth > appliedWidth)
        {
            var lostColor = DataViewSemanticColors.EdLost;
            using var lost = new LinearGradientBrush(new Rectangle(rail.Left + appliedWidth, rail.Top, preEdWidth - appliedWidth, rail.Height),
                Blend(lostColor, Color.White, .10f), Blend(lostColor, Color.Black, .20f), LinearGradientMode.Vertical);
            graphics.FillRectangle(lost, rail.Left + appliedWidth, rail.Top + 1, preEdWidth - appliedWidth, Math.Max(1, rail.Height - 2));
        }
    }

    private void DrawLegend(Graphics graphics, Point point, Color color, string text)
    {
        using var fill = new SolidBrush(color);
        graphics.FillRectangle(fill, point.X, point.Y + Scale(2), Scale(12), Scale(12));
        TextRenderer.DrawText(graphics, text, Font,
            new Rectangle(point.X + Scale(18), point.Y, Scale(88), Scale(18)), Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private int Scale(int logical) => Math.Max(1, (int)Math.Round(logical * _uiScale));

    private static Color Blend(Color first, Color second, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(first.A + (second.A - first.A) * amount),
            (int)Math.Round(first.R + (second.R - first.R) * amount),
            (int)Math.Round(first.G + (second.G - first.G) * amount),
            (int)Math.Round(first.B + (second.B - first.B) * amount));
    }

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Max(2, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [GeneratedRegex(@"(-?\d+(?:\.\d+)?)\s*%", RegexOptions.CultureInvariant)]
    private static partial Regex PercentPattern();
}
