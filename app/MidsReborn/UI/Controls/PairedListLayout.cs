namespace Mids_Reborn.UI.Controls;

internal enum PairedListLayoutMode
{
    FlowWrap,
    ResponsivePairs
}

internal enum PairedListValuePlacement
{
    Inline,
    Stacked
}

internal readonly record struct PairedListLayoutText(string Label, string Value);

internal readonly record struct PairedListLayoutRequest(
    Rectangle ContentBounds,
    int MaximumColumns,
    int ColumnGap,
    int LabelValueGap,
    int ValueBelowSpacing,
    int RowSpacing,
    int MeasurementSafety);

internal readonly record struct PairedListItemLayout(
    int Index,
    int Row,
    int Column,
    Rectangle ItemBounds,
    Rectangle LabelBounds,
    Rectangle ValueBounds);

internal sealed record PairedListLayoutResult(
    int EffectiveColumns,
    PairedListValuePlacement ValuePlacement,
    int PreferredContentHeight,
    IReadOnlyList<PairedListItemLayout> Items)
{
    internal static readonly PairedListLayoutResult Empty =
        new(1, PairedListValuePlacement.Inline, 0, Array.Empty<PairedListItemLayout>());
}

internal static class PairedListLayoutCalculator
{
    private const TextFormatFlags SingleLineFlags =
        TextFormatFlags.NoPadding |
        TextFormatFlags.NoPrefix |
        TextFormatFlags.SingleLine;

    private const TextFormatFlags WrappedFlags =
        TextFormatFlags.NoPadding |
        TextFormatFlags.NoPrefix |
        TextFormatFlags.WordBreak;

    internal static PairedListLayoutResult Calculate(
        Graphics graphics,
        Font font,
        IReadOnlyList<PairedListLayoutText> items,
        PairedListLayoutRequest request)
    {
        if (items.Count == 0 || request.ContentBounds.Width <= 0)
        {
            return PairedListLayoutResult.Empty;
        }

        var bounds = request.ContentBounds;
        var maximumColumns = Math.Clamp(request.MaximumColumns, 1, 2);
        var labelSizes = new Size[items.Count];
        var valueSizes = new Size[items.Count];
        var widestPair = 0;

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            labelSizes[index] = MeasureSingleLine(graphics, font, NormalizeLabel(item.Label));
            valueSizes[index] = MeasureSingleLine(graphics, font, item.Value);
            var pairWidth = labelSizes[index].Width;
            if (!string.IsNullOrWhiteSpace(item.Value))
            {
                pairWidth += request.LabelValueGap + valueSizes[index].Width;
            }

            widestPair = Math.Max(widestPair, pairWidth + request.MeasurementSafety);
        }

        var columns = 1;
        if (maximumColumns > 1 && items.Count > 1)
        {
            var twoColumnWidth = Math.Max(1, (bounds.Width - request.ColumnGap) / 2);
            if (widestPair <= twoColumnWidth)
            {
                columns = 2;
            }
        }

        var columnWidth = columns == 1
            ? bounds.Width
            : Math.Max(1, (bounds.Width - request.ColumnGap) / columns);
        var placement = columns == 1 && widestPair > columnWidth
            ? PairedListValuePlacement.Stacked
            : PairedListValuePlacement.Inline;
        var rowCount = (int)Math.Ceiling(items.Count / (double)columns);
        var rowHeights = new int[rowCount];
        var valueWrappedSizes = new Size[items.Count];

        for (var index = 0; index < items.Count; index++)
        {
            var row = index / columns;
            var item = items[index];
            var height = Math.Max(labelSizes[index].Height, valueSizes[index].Height);
            if (placement == PairedListValuePlacement.Stacked && !string.IsNullOrWhiteSpace(item.Value))
            {
                valueWrappedSizes[index] = TextRenderer.MeasureText(
                    graphics,
                    item.Value,
                    font,
                    new Size(columnWidth, int.MaxValue),
                    WrappedFlags);
                height = labelSizes[index].Height +
                         request.ValueBelowSpacing +
                         valueWrappedSizes[index].Height;
            }

            rowHeights[row] = Math.Max(rowHeights[row], Math.Max(1, height));
        }

        var layouts = new List<PairedListItemLayout>(items.Count);
        var rowTop = bounds.Top;
        for (var row = 0; row < rowCount; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var index = row * columns + column;
                if (index >= items.Count)
                {
                    break;
                }

                var item = items[index];
                var itemLeft = bounds.Left + column * (columnWidth + request.ColumnGap);
                var itemBounds = new Rectangle(itemLeft, rowTop, columnWidth, rowHeights[row]);
                var labelBounds = new Rectangle(
                    itemLeft,
                    rowTop,
                    Math.Min(columnWidth, labelSizes[index].Width),
                    labelSizes[index].Height);
                Rectangle valueBounds;

                if (string.IsNullOrWhiteSpace(item.Value))
                {
                    valueBounds = Rectangle.Empty;
                }
                else if (placement == PairedListValuePlacement.Inline)
                {
                    var valueLeft = labelBounds.Right + request.LabelValueGap;
                    valueBounds = new Rectangle(
                        valueLeft,
                        rowTop,
                        Math.Max(1, itemBounds.Right - valueLeft),
                        Math.Max(labelSizes[index].Height, valueSizes[index].Height));
                }
                else
                {
                    var valueTop = rowTop + labelSizes[index].Height + request.ValueBelowSpacing;
                    valueBounds = new Rectangle(
                        itemLeft,
                        valueTop,
                        columnWidth,
                        Math.Max(1, rowHeights[row] - labelSizes[index].Height - request.ValueBelowSpacing));
                }

                layouts.Add(new PairedListItemLayout(
                    index,
                    row,
                    column,
                    itemBounds,
                    labelBounds,
                    valueBounds));
            }

            rowTop += rowHeights[row] + request.RowSpacing;
        }

        var preferredHeight = Math.Max(0, rowTop - bounds.Top - request.RowSpacing);
        return new PairedListLayoutResult(columns, placement, preferredHeight, layouts);
    }

    private static string NormalizeLabel(string label)
    {
        label = (label ?? string.Empty).Trim();
        return label.Length > 0 && !label.EndsWith(':') ? $"{label}:" : label;
    }

    private static Size MeasureSingleLine(Graphics graphics, Font font, string? text)
    {
        return TextRenderer.MeasureText(
            graphics,
            string.IsNullOrWhiteSpace(text) ? " " : text,
            font,
            Size.Empty,
            SingleLineFlags);
    }
}
