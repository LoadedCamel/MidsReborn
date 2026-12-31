using System.Drawing.Drawing2D;
using FontAwesome.Sharp;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls.Test;

internal sealed record PowerOutcomeCompositionSegment(
    string Label,
    double Value,
    Color Color,
    bool IsAbsorb = false,
    IReadOnlyList<double>? InternalMarkerFractions = null);

internal sealed record PowerOutcomeCompositionPlan(
    string Heading,
    IReadOnlyList<PowerOutcomeCompositionSegment> Segments,
    string AbsorbBreakdownText);

/// <summary>
/// Theme-native, player-facing rendering of the selected power's outcomes. All
/// arithmetic and classification is supplied by PowerOutcomePresentationBuilder.
/// </summary>
internal sealed class PowerOutcomeDisplay : Control
{
    private enum ActionKind
    {
        ProcToggle,
        MoreEffects,
        PetView,
        Breakdown
    }

    private readonly record struct HitTarget(Rectangle Bounds, ActionKind Action, int OutcomeIndex, string Tooltip);

    private readonly List<HitTarget> _hitTargets = [];
    private readonly List<(string Title, Rectangle Bounds)> _renderedPrimaryRows = [];
    internal IReadOnlyList<(string Title, Rectangle Bounds)> RenderedPrimaryRows => _renderedPrimaryRows;
    private readonly MidsToolTip _toolTip = new()
    {
        ShowAlways = true,
        AutomaticDelay = 200,
        ReshowDelay = 50,
        InitialDelay = 250
    };
    private PowerOutcomeGroup _presentation = PowerOutcomeGroup.Empty;
    private IReadOnlyList<PowerOutcomePresentation> _scaledInfoOutcomes = Array.Empty<PowerOutcomePresentation>();
    private DataViewLayoutMode _layoutMode = DataViewLayoutMode.Standard;
    private bool _focusedInfoLayout;
    private bool _petSheetSummaryLayout;
    private bool _showAllEffectsAction;
    private int _hoveredAction = -1;
    private ActionKind _focusedActionKind = ActionKind.ProcToggle;
    private int _focusedOutcomeIndex;

    internal event EventHandler<bool>? ProcInclusionChanged;
    internal event EventHandler? MoreEffectsRequested;
    internal event EventHandler<string>? PetViewRequested;

    internal PowerOutcomeGroup Presentation
    {
        get => _presentation;
        set
        {
            _presentation = value ?? PowerOutcomeGroup.Empty;
            _scaledInfoOutcomes = Array.Empty<PowerOutcomePresentation>();
            _focusedActionKind = _presentation.HasQualifyingSlottedProc ? ActionKind.ProcToggle : ActionKind.MoreEffects;
            _focusedOutcomeIndex = 0;
            HideTooltip();
            _hitTargets.Clear();
            Invalidate();
        }
    }

    internal bool FocusedInfoLayout
    {
        get => _focusedInfoLayout;
        set
        {
            if (_focusedInfoLayout == value) return;
            _focusedInfoLayout = value;
            Invalidate();
        }
    }

    internal bool PetSheetSummaryLayout
    {
        get => _petSheetSummaryLayout;
        set
        {
            if (_petSheetSummaryLayout == value) return;
            _petSheetSummaryLayout = value;
            Invalidate();
        }
    }

    private bool UsePetSheetSummaryLayout => _petSheetSummaryLayout &&
        _presentation.Primary.Count == 1 &&
        _presentation.Dominant is { IsQuantitative: true } &&
        !_presentation.HasQualifyingSlottedProc;

    internal bool ShowAllEffectsAction
    {
        get => _showAllEffectsAction;
        set
        {
            if (_showAllEffectsAction == value) return;
            _showAllEffectsAction = value;
            Invalidate();
        }
    }

    internal IReadOnlyList<PowerOutcomePresentation> ScaledInfoOutcomes
    {
        get => _scaledInfoOutcomes;
        set
        {
            _scaledInfoOutcomes = value?.Take(3).ToArray() ?? Array.Empty<PowerOutcomePresentation>();
            Invalidate();
        }
    }

    internal IReadOnlyList<PowerOutcomePresentation> FixedInfoOutcomes =>
        _presentation.Secondary
            .Where(outcome => !_scaledInfoOutcomes.Contains(outcome))
            .Take(Math.Max(0, 3 - _scaledInfoOutcomes.Count))
            .ToArray();

    internal bool ViewAllEffectsActionVisible =>
        (_focusedInfoLayout && _showAllEffectsAction) ||
        (!_focusedInfoLayout && _presentation.OverflowCount > 0);

    internal DataViewLayoutMode LayoutMode
    {
        get => _layoutMode;
        set
        {
            if (_layoutMode == value) return;
            _layoutMode = value;
            HideTooltip();
            _hitTargets.Clear();
            Invalidate();
        }
    }

    internal string ToolTipText => _presentation.Dominant is { } dominant
        ? BreakdownTextForDiagnostics(dominant)
        : string.Empty;
    internal int MinimumActionTargetHeight => Scale(32);
    internal bool ProcToggleVisible => ResolveProcToggleOutcomeIndex() >= 0;
    internal PowerOutcomeCompositionPlan? CurrentCompositionForDiagnostics
    {
        get
        {
            if (_presentation.Dominant is not { } dominant) return null;
            return BuildCompositionForDiagnostics(dominant, FindHealthAbsorbCompanion(dominant), AccentFor(dominant));
        }
    }
    internal bool DominantUsesSeparateTypeRow(int availableWidth)
    {
        if (_presentation.Dominant is not { TypeLabels.Count: > 0 } outcome)
        {
            return false;
        }

        if (_focusedInfoLayout) return true;

        using var labelFont = new Font(Font.FontFamily, Math.Max(7.75f, Font.Size - .65f), FontStyle.Bold);
        using var valueFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size), FontStyle.Regular);
        return NeedsSeparateTypeRow(outcome, availableWidth, labelFont, valueFont);
    }

    private DataViewTheme Theme => DesignMode
        ? ThemeManager.DesignTime.DataView
        : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    private float DpiScale => DeviceDpi / 96f;

    internal PowerOutcomeDisplay()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        DoubleBuffered = true;
        TabStop = true;
        AccessibleName = "Power outcomes";
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        if (!DesignMode) ThemeManager.ThemeChanged += ThemeManagerOnThemeChanged;
    }

    internal int GetPreferredHeight(int availableWidth)
    {
        if (UsePetSheetSummaryLayout) return MeasurePetSheetSummaryHeight();
        if (_focusedInfoLayout) return MeasureFocusedInfoHeight(availableWidth);
        if (_presentation.Outcomes.Count == 0) return 0;

        var mixed = _presentation.Primary.Count > 1;
        var dominantWidth = !mixed && _layoutMode == DataViewLayoutMode.Wide && availableWidth >= Scale(600)
            ? Math.Min(availableWidth, Math.Max(Scale(330), (int)Math.Round(availableWidth * 0.56)))
            : availableWidth;
        var dominantHeight = mixed ? MeasureMixedHeight() : MeasureDominantHeight(_presentation.Dominant, dominantWidth);
        var visibleSecondary = _presentation.Secondary.Where(outcome => !IsCombinedHealthAbsorb(outcome)).ToArray();
        var expandedSecondary = visibleSecondary.Where(ShouldExpandSecondary).ToArray();
        var secondaryCount = visibleSecondary.Length - expandedSecondary.Length;
        var actionHeight = (_presentation.OverflowCount > 0 ? Scale(32) : 0);
        var expandedHeight = expandedSecondary.Sum(outcome => MeasureDominantHeight(outcome, dominantWidth)) +
                             Math.Max(0, expandedSecondary.Length - 1) * Scale(8);
        var compactHeight = secondaryCount == 0
            ? 0
            : Scale(25) + secondaryCount * Scale(50) + Math.Max(0, secondaryCount - 1) * Scale(2);
        var secondaryHeight = expandedHeight +
                              (expandedHeight > 0 && compactHeight > 0 ? Scale(8) : 0) +
                              compactHeight;
        if (!mixed && _layoutMode == DataViewLayoutMode.Wide && availableWidth >= Scale(600))
        {
            var rightHeight = secondaryHeight + actionHeight;
            return Math.Max(dominantHeight, rightHeight) + Scale(2);
        }

        return dominantHeight + (secondaryHeight > 0 ? Scale(8) + secondaryHeight : 0) + actionHeight + Scale(2);
    }

    internal void Clear()
    {
        Presentation = PowerOutcomeGroup.Empty;
        ShowAllEffectsAction = false;
        _toolTip.SetToolTip(this, string.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ThemeManager.ThemeChanged -= ThemeManagerOnThemeChanged;
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _hitTargets.Clear();
        _renderedPrimaryRows.Clear();

        if (UsePetSheetSummaryLayout)
        {
            DrawPetSheetSummary(e.Graphics);
            return;
        }

        if (_focusedInfoLayout)
        {
            DrawFocusedInfo(e.Graphics);
            return;
        }

        if (_presentation.Dominant == null || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        var inset = Scale(1);
        var gap = Scale(6);
        var bounds = new Rectangle(inset, inset, Math.Max(1, ClientSize.Width - inset * 2), Math.Max(1, ClientSize.Height - inset * 2));
        if (_presentation.Primary.Count > 1)
        {
            var primaryHeight = Math.Min(bounds.Height, MeasureMixedHeight());
            DrawMixedPrimary(e.Graphics, new Rectangle(bounds.Location, new Size(bounds.Width, primaryHeight)));
            var remainder = new Rectangle(bounds.Left, bounds.Top + primaryHeight + gap, bounds.Width,
                Math.Max(0, bounds.Height - primaryHeight - gap));
            DrawSecondaryStack(e.Graphics, remainder, compact: true);
            return;
        }
        if (_layoutMode == DataViewLayoutMode.Wide && bounds.Width >= Scale(600))
        {
            var leftWidth = Math.Max(Scale(330), (int)Math.Round(bounds.Width * 0.56));
            var left = new Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, leftWidth), bounds.Height);
            var right = new Rectangle(left.Right + gap, bounds.Y, Math.Max(0, bounds.Right - left.Right - gap), bounds.Height);
            DrawDominantCard(e.Graphics, left, _presentation.Dominant, 0);
            DrawSecondaryStack(e.Graphics, right, compact: false);
        }
        else
        {
            var dominantHeight = Math.Min(bounds.Height, MeasureDominantHeight(_presentation.Dominant, bounds.Width));
            var dominant = new Rectangle(bounds.X, bounds.Y, bounds.Width, dominantHeight);
            DrawDominantCard(e.Graphics, dominant, _presentation.Dominant, 0);
            var remainder = new Rectangle(bounds.X, dominant.Bottom + gap, bounds.Width, Math.Max(0, bounds.Bottom - dominant.Bottom - gap));
            DrawSecondaryStack(e.Graphics, remainder, compact: true);
        }

    }

    private PowerOutcomePresentation[] PetSheetSecondaryOutcomes() =>
        _presentation.Secondary.Where(outcome => !IsCombinedHealthAbsorb(outcome)).ToArray();

    private int MeasurePetSheetSummaryHeight()
    {
        var dominant = _presentation.Dominant!;
        var height = 22 + 36 + (dominant.TypeLabels.Count > 0 ? 20 : 0);
        var composition = BuildCompositionForDiagnostics(
            dominant, FindHealthAbsorbCompanion(dominant), AccentFor(dominant));
        if (composition != null)
        {
            var columns = composition.Segments.Count > 2 ? 2 : Math.Max(1, composition.Segments.Count);
            var rows = (composition.Segments.Count + columns - 1) / columns;
            height += 18 + Math.Max(1, rows) * 20 + 4;
            if (!string.IsNullOrWhiteSpace(composition.AbsorbBreakdownText)) height += 20;
        }

        var secondaryCount = PetSheetSecondaryOutcomes().Length;
        if (secondaryCount > 0) height += 8 + 22 + secondaryCount * 28;
        if (_presentation.OverflowCount > 0) height += 34;
        return Scale(height + 5);
    }

    private void DrawPetSheetSummary(Graphics graphics)
    {
        if (_presentation.Dominant is not { } dominant || ClientSize.Width <= 0) return;

        var theme = Theme;
        var pad = Scale(5);
        var bounds = new Rectangle(pad, 0, Math.Max(1, ClientSize.Width - pad * 2), ClientSize.Height);
        var y = bounds.Top;
        using var headingFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size - .25f), FontStyle.Bold);
        using var valueFont = new Font(Font.FontFamily, Math.Max(17f, Font.Size + 10f), FontStyle.Bold);
        using var bodyFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size));
        TextRenderer.DrawText(graphics, FocusedOutcomeHeadingForDiagnostics(dominant.Title, dominant.RecipientText).ToUpperInvariant(),
            headingFont, new Rectangle(bounds.Left, y, bounds.Width, Scale(22)), theme.Accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        y += Scale(22);

        var damage = dominant.Kind == PowerOutcomeKind.Damage;
        var primary = damage ? dominant.PrimaryText : FormatPrimary(dominant.PrimaryText, dominant.UnitText);
        TextRenderer.DrawText(graphics, primary, valueFont,
            new Rectangle(bounds.Left, y, bounds.Width, Scale(36)), AccentFor(dominant),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var primaryWidth = TextRenderer.MeasureText(graphics, primary, valueFont, Size.Empty,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
        var qualifier = damage ? dominant.UnitText : string.Empty;
        if (!string.IsNullOrWhiteSpace(qualifier))
        {
            var qualifierLeft = Math.Min(bounds.Right, bounds.Left + primaryWidth + Scale(8));
            TextRenderer.DrawText(graphics, qualifier, bodyFont,
                new Rectangle(qualifierLeft, y, Math.Max(1, bounds.Right - qualifierLeft), Scale(36)), theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        y += Scale(36);

        if (dominant.TypeLabels.Count > 0)
        {
            TextRenderer.DrawText(graphics, string.Join(" · ", dominant.TypeLabels), bodyFont,
                new Rectangle(bounds.Left, y, bounds.Width, Scale(20)), theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += Scale(20);
        }

        var composition = BuildCompositionForDiagnostics(
            dominant, FindHealthAbsorbCompanion(dominant), AccentFor(dominant));
        if (composition != null)
        {
            var bar = new Rectangle(bounds.Left, y, bounds.Width, Scale(14));
            var total = Math.Max(.000001d, composition.Segments.Sum(segment => segment.Value));
            var x = bar.Left;
            for (var index = 0; index < composition.Segments.Count; index++)
            {
                var segment = composition.Segments[index];
                var width = index == composition.Segments.Count - 1
                    ? bar.Right - x
                    : Math.Max(1, (int)Math.Round(bar.Width * segment.Value / total));
                var segmentBounds = new Rectangle(x, bar.Top, Math.Max(1, width), bar.Height);
                using var fill = new SolidBrush(segment.IsAbsorb ? DataViewSemanticColors.AbsorbComposition : segment.Color);
                graphics.FillRectangle(fill, segmentBounds);
                if (segment.IsAbsorb && segmentBounds.Width > 2)
                {
                    using var marker = new Pen(Color.FromArgb(190, 28, 34, 42), Math.Max(1, Scale(1)));
                    foreach (var fraction in segment.InternalMarkerFractions ?? Array.Empty<double>())
                    {
                        var markerX = Math.Clamp(segmentBounds.Left + (int)Math.Round(segmentBounds.Width * fraction),
                            segmentBounds.Left + 1, segmentBounds.Right - 1);
                        graphics.DrawLine(marker, markerX, segmentBounds.Top + Scale(2), markerX, segmentBounds.Bottom - Scale(2));
                    }
                }
                x += width;
            }
            using (var border = new Pen(theme.Border)) graphics.DrawRectangle(border, bar);
            _hitTargets.Add(new HitTarget(bar, ActionKind.Breakdown, 0,
                BreakdownTextForDiagnostics(dominant)));
            y += Scale(18);

            var columns = composition.Segments.Count > 2 ? 2 : Math.Max(1, composition.Segments.Count);
            var legendWidth = Math.Max(1, bounds.Width / columns);
            for (var index = 0; index < composition.Segments.Count; index++)
            {
                var segment = composition.Segments[index];
                var legend = new Rectangle(bounds.Left + index % columns * legendWidth,
                    y + index / columns * Scale(20), legendWidth, Scale(20));
                using var dot = new SolidBrush(segment.IsAbsorb ? DataViewSemanticColors.AbsorbComposition : segment.Color);
                graphics.FillRectangle(dot, legend.Left + Scale(2), legend.Top + Scale(7), Scale(7), Scale(7));
                var prefix = segment.Value > 0 && (segment.Label.Contains("proc", StringComparison.OrdinalIgnoreCase) ||
                    segment.Label.Equals("Modifiers", StringComparison.OrdinalIgnoreCase)) ? "+" : string.Empty;
                TextRenderer.DrawText(graphics, $"{segment.Label} {prefix}{FormatValue(segment.Value, string.Empty)}", bodyFont,
                    new Rectangle(legend.Left + Scale(14), legend.Top, Math.Max(1, legend.Width - Scale(14)), legend.Height),
                    theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            y += Math.Max(1, (composition.Segments.Count + columns - 1) / columns) * Scale(20) + Scale(4);
            if (!string.IsNullOrWhiteSpace(composition.AbsorbBreakdownText))
            {
                TextRenderer.DrawText(graphics, composition.AbsorbBreakdownText, bodyFont,
                    new Rectangle(bounds.Left, y, bounds.Width, Scale(20)),
                    DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Absorb, theme),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += Scale(20);
            }
        }

        var secondary = PetSheetSecondaryOutcomes();
        if (secondary.Length > 0)
        {
            y += Scale(8);
            using (var divider = new Pen(Color.FromArgb(92, theme.GridRowLine)))
                graphics.DrawLine(divider, bounds.Left, y, bounds.Right, y);
            var heading = secondary.All(outcome => outcome.RecipientText is "Target" or "Enemies")
                ? "ALSO AFFECTS TARGET"
                : secondary.All(outcome => outcome.RecipientText == "Self")
                    ? "ALSO AFFECTS SELF"
                    : "OTHER EFFECTS";
            TextRenderer.DrawText(graphics, heading, headingFont,
                new Rectangle(bounds.Left, y, bounds.Width, Scale(22)), theme.Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += Scale(22);
            foreach (var outcome in secondary)
            {
                var row = new Rectangle(bounds.Left, y, bounds.Width, Scale(28));
                var value = FormatPrimary(outcome.PrimaryText, outcome.UnitText);
                if (!string.IsNullOrWhiteSpace(outcome.DurationText)) value += $" · {outcome.DurationText}";
                TextRenderer.DrawText(graphics, FriendlyOutcomeTitle(outcome.Title), bodyFont,
                    new Rectangle(row.Left, row.Top, row.Width / 2, row.Height), theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(graphics, value, bodyFont,
                    new Rectangle(row.Left + row.Width / 2, row.Top, row.Width / 2, row.Height), AccentFor(outcome),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                _hitTargets.Add(new HitTarget(row, ActionKind.PetView, -1, outcome.TooltipText));
                y += row.Height;
            }
        }

        if (_presentation.OverflowCount > 0)
        {
            var action = new Rectangle(bounds.Left, y + Scale(2), bounds.Width, Scale(32));
            DrawActionButton(graphics, action, "View all effects  ›", IsActionFocused(ActionKind.MoreEffects, 0));
            _hitTargets.Add(new HitTarget(action, ActionKind.MoreEffects, 0, "Open the complete effect list for this power."));
        }
    }

    private int MeasureFocusedInfoHeight(int availableWidth)
    {
        if (_presentation.Dominant == null && !_showAllEffectsAction) return 0;

        var width = Math.Max(1, availableWidth - Scale(2));
        var height = Scale(2);
        if (_presentation.Dominant is { } dominant)
        {
            if (!dominant.IsQuantitative)
            {
                height += MeasureDominantHeight(dominant, width);
            }
            else
            {
                height += Scale(62) + MeasureFocusedTypeHeight(dominant, width);
                if (ResolveProcToggleOutcomeIndex() >= 0) height += Scale(32);
                var composition = BuildCompositionForDiagnostics(
                    dominant, FindHealthAbsorbCompanion(dominant), AccentFor(dominant));
                if (composition == null) height += Scale(30);
                else
                {
                    var legendColumns = _layoutMode == DataViewLayoutMode.Narrow &&
                        composition.Segments.Count >= 3 ? 2 : Math.Max(1, composition.Segments.Count);
                    var legendRows = (composition.Segments.Count + legendColumns - 1) / legendColumns;
                    height += Scale(57 + legendRows * 20 +
                        (string.IsNullOrWhiteSpace(composition.AbsorbBreakdownText) ? 0 : 22));
                }
            }
        }

        if (_scaledInfoOutcomes.Count > 0)
            height += Scale(32 + _scaledInfoOutcomes.Count * 32);
        if (FixedInfoOutcomes.Count > 0)
            height += Scale(32 + FixedInfoOutcomes.Count * 32);
        if (_showAllEffectsAction) height += Scale(40);
        return height + Scale(4);
    }

    private int MeasureFocusedTypeHeight(PowerOutcomePresentation outcome, int availableWidth)
    {
        if (outcome.TypeLabels.Count == 0) return 0;
        using var font = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size), FontStyle.Regular);
        var text = string.Join(" · ", outcome.TypeLabels);
        var measured = TextRenderer.MeasureText(text, font,
            new Size(Math.Max(1, availableWidth - Scale(20)), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        return Scale(20) + measured.Height + Scale(2);
    }

    private void DrawFocusedInfo(Graphics graphics)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        var inset = Scale(1);
        var bounds = new Rectangle(inset, inset, Math.Max(1, ClientSize.Width - inset * 2),
            Math.Max(1, ClientSize.Height - inset * 2));
        var y = bounds.Top + Scale(1);
        if (_presentation.Dominant is { } dominant)
        {
            if (!dominant.IsQuantitative)
            {
                var dominantHeight = MeasureDominantHeight(dominant, bounds.Width);
                DrawDominantCard(graphics, new Rectangle(bounds.Left, y, bounds.Width, dominantHeight), dominant, 0);
                y += dominantHeight;
            }
            else
            {
                y = DrawFocusedDominant(graphics, bounds, y, dominant);
            }
        }

        y = DrawFocusedOutcomeSection(graphics, bounds, y, "SCALING EFFECTS", _scaledInfoOutcomes);
        y = DrawFocusedOutcomeSection(graphics, bounds, y, "OTHER OUTCOMES", FixedInfoOutcomes);

        if (_showAllEffectsAction)
        {
            y += Scale(8);
            var button = new Rectangle(bounds.Left + Scale(5), y,
                Math.Max(1, bounds.Width - Scale(10)), Scale(32));
            DrawActionButton(graphics, button, "View All Effects  ›", IsActionFocused(ActionKind.MoreEffects, 0));
            _hitTargets.Add(new HitTarget(button, ActionKind.MoreEffects, 0,
                "Open the complete effect list for this power."));
        }
    }

    private int DrawFocusedOutcomeSection(Graphics graphics, Rectangle bounds, int y,
        string heading, IReadOnlyList<PowerOutcomePresentation> outcomes)
    {
        if (outcomes.Count == 0) return y;

        y += Scale(8);
        using var headingFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size - .25f), FontStyle.Bold);
        TextRenderer.DrawText(graphics, heading, headingFont,
            new Rectangle(bounds.Left + Scale(5), y, bounds.Width - Scale(10), Scale(24)),
            Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        y += Scale(24);
        using var rowFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size), FontStyle.Regular);
        foreach (var outcome in outcomes)
        {
            var row = new Rectangle(bounds.Left + Scale(5), y,
                Math.Max(1, bounds.Width - Scale(10)), Scale(32));
            var value = FormatPrimary(outcome.PrimaryText, outcome.UnitText);
            var valueWidth = Math.Min(row.Width / 2, Math.Max(Scale(48),
                TextRenderer.MeasureText(value, rowFont).Width + Scale(8)));
            var label = FriendlyOutcomeTitle(outcome.Title);
            TextRenderer.DrawText(graphics, label, rowFont,
                new Rectangle(row.Left + Scale(4), row.Top,
                    Math.Max(1, row.Width - valueWidth - Scale(10)), row.Height),
                Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, value, rowFont,
                new Rectangle(row.Right - valueWidth, row.Top, valueWidth - Scale(4), row.Height),
                AccentFor(outcome), TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using var divider = new Pen(Color.FromArgb(92, Theme.GridRowLine));
            graphics.DrawLine(divider, row.Left, row.Bottom - 1, row.Right, row.Bottom - 1);
            _hitTargets.Add(new HitTarget(row, ActionKind.PetView, -1, outcome.TooltipText));
            y += row.Height;
        }
        return y;
    }

    private int DrawFocusedDominant(Graphics graphics, Rectangle bounds, int y, PowerOutcomePresentation outcome)
    {
        var pad = Scale(5);
        using var headingFont = new Font(Font.FontFamily, Math.Max(8.5f, Font.Size), FontStyle.Bold);
        using var valueFont = new Font(Font.FontFamily, Math.Max(17f, Font.Size + 10f), FontStyle.Bold);
        using var bodyFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size), FontStyle.Regular);
        var heading = FocusedOutcomeHeadingForDiagnostics(outcome.Title, outcome.RecipientText);
        TextRenderer.DrawText(graphics, heading, headingFont,
            new Rectangle(bounds.Left + pad, y, bounds.Width - pad * 2, Scale(22)),
            Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        y += Scale(22);
        var primary = FormatPrimary(outcome.PrimaryText, outcome.UnitText);
        TextRenderer.DrawText(graphics, primary, valueFont,
            new Rectangle(bounds.Left + pad, y, bounds.Width - pad * 2, Scale(40)),
            AccentFor(outcome), TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var primaryWidth = TextRenderer.MeasureText(primary, valueFont).Width;
        var qualifier = PrimaryQualifier(outcome);
        if (!string.IsNullOrWhiteSpace(qualifier))
        {
            var x = Math.Min(bounds.Right - pad, bounds.Left + pad + primaryWidth + Scale(8));
            TextRenderer.DrawText(graphics, qualifier, bodyFont,
                new Rectangle(x, y, Math.Max(1, bounds.Right - pad - x), Scale(40)),
                Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        y += Scale(40);

        if (outcome.TypeLabels.Count > 0)
        {
            var label = outcome.Kind == PowerOutcomeKind.Damage ? "Damage types" : "Types";
            TextRenderer.DrawText(graphics, label, bodyFont,
                new Rectangle(bounds.Left + pad, y, bounds.Width - pad * 2, Scale(18)),
                Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            y += Scale(18);
            var typeText = string.Join(" · ", outcome.TypeLabels);
            var textHeight = MeasureFocusedTypeHeight(outcome, bounds.Width) - Scale(20);
            TextRenderer.DrawText(graphics, typeText, bodyFont,
                new Rectangle(bounds.Left + pad, y, bounds.Width - pad * 2, textHeight),
                Color.FromArgb(225, 151, 216), TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            y += textHeight + Scale(2);
        }

        if (ResolveProcToggleOutcomeIndex() >= 0)
        {
            var toggle = new Rectangle(bounds.Left + pad, y, Math.Min(Scale(200), bounds.Width - pad * 2), Scale(30));
            DrawProcSwitch(graphics, toggle, _presentation.IncludeSlottedProcs);
            _hitTargets.Add(new HitTarget(toggle, ActionKind.ProcToggle, 0,
                "Include slotted procs in these results."));
            y += Scale(32);
        }

        var composition = BuildCompositionForDiagnostics(outcome, FindHealthAbsorbCompanion(outcome), AccentFor(outcome));
        if (composition != null)
            return DrawComposition(graphics, bounds, y, outcome, bodyFont, showBreakdownAction: true);

        var breakdown = new Rectangle(bounds.Right - pad - Scale(110), y + Scale(2), Scale(110), Scale(24));
        DrawActionButton(graphics, breakdown, "Breakdown  ▾", IsActionFocused(ActionKind.Breakdown, 0));
        _hitTargets.Add(new HitTarget(breakdown, ActionKind.Breakdown, 0,
            BreakdownTextForDiagnostics(outcome)));
        return y + Scale(30);
    }

    private int MixedLineHeight => Math.Max(Scale(20), (int)Math.Ceiling(Font.GetHeight(DeviceDpi)) + Scale(6));
    private int MixedRowHeight => MixedLineHeight * 3 + Scale(10);
    private int MeasureMixedHeight() => MixedLineHeight + _presentation.Primary.Count * MixedRowHeight +
        (_presentation.HasQualifyingSlottedProc ? Scale(34) : 0);

    private void DrawMixedPrimary(Graphics graphics, Rectangle bounds)
    {
        var pad = Scale(5);
        using var headingFont = new Font(Font.FontFamily, Font.Size, FontStyle.Bold);
        using var valueFont = new Font(Font.FontFamily, Font.Size + 3f, FontStyle.Bold);
        using var detailFont = new Font(Font.FontFamily, Math.Max(8f, Font.Size - .5f));
        TextRenderer.DrawText(graphics, "MIXED OUTCOMES", headingFont,
            new Rectangle(bounds.Left + pad, bounds.Top, bounds.Width - pad * 2, MixedLineHeight), Theme.Accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        var y = bounds.Top + MixedLineHeight;
        foreach (var outcome in _presentation.Primary)
        {
            var row = new Rectangle(bounds.Left, y, bounds.Width, MixedRowHeight);
            var primary = FormatPrimary(outcome.PrimaryText, outcome.UnitText);
            var valueWidth = Math.Min(row.Width / 2, TextRenderer.MeasureText(graphics, primary, valueFont).Width + pad);
            TextRenderer.DrawText(graphics, FriendlyOutcomeTitle(outcome.Title), headingFont,
                new Rectangle(row.Left + pad, y, Math.Max(1, row.Width - valueWidth - pad * 3), MixedLineHeight), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, primary, valueFont,
                new Rectangle(row.Right - valueWidth - pad, y, valueWidth, MixedLineHeight), AccentFor(outcome),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            var detail = string.Join(" · ", new[] { outcome.RecipientText,
                string.Join(" / ", outcome.TypeLabels), outcome.DurationText }.Where(s => !string.IsNullOrWhiteSpace(s)));
            TextRenderer.DrawText(graphics, detail, detailFont,
                new Rectangle(row.Left + pad, y + MixedLineHeight, row.Width - pad * 2, MixedLineHeight), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var stages = $"Base {FormatPrimary(DataViewDirectionText.FormatAmount(outcome.Title, outcome.BaseValue), outcome.UnitText)}" +
                         $"   ·   Modified {DataViewDirectionText.FormatModifiedValue(outcome.Title, outcome.BaseValue, outcome.BuildValue, outcome.UnitText)}";
            if (outcome.HasProcContribution)
                stages += $"   ·   Proc +{FormatPrimary(PowerOutcomePresentationBuilder.FormatNumber(outcome.ProcExpectedValue), outcome.UnitText)}";
            TextRenderer.DrawText(graphics, stages, detailFont,
                new Rectangle(row.Left + pad, y + MixedLineHeight * 2, row.Width - pad * 2, MixedLineHeight), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using var divider = new Pen(Color.FromArgb(92, Theme.GridRowLine));
            graphics.DrawLine(divider, row.Left + pad, row.Bottom - Scale(3), row.Right - pad, row.Bottom - Scale(3));
            _renderedPrimaryRows.Add((outcome.Title, row));
            _hitTargets.Add(new HitTarget(row, ActionKind.PetView, -1, outcome.TooltipText));
            y += MixedRowHeight;
        }
        var procIndex = ResolveProcToggleOutcomeIndex();
        if (procIndex >= 0)
        {
            var toggle = new Rectangle(bounds.Left + pad, y, bounds.Width - pad * 2, Scale(32));
            DrawProcSwitch(graphics, toggle, _presentation.IncludeSlottedProcs);
            _hitTargets.Add(new HitTarget(toggle, ActionKind.ProcToggle, procIndex, "Include slotted procs in these results."));
        }
    }

    private void DrawDominantCard(Graphics graphics, Rectangle bounds, PowerOutcomePresentation outcome, int outcomeIndex)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var theme = Theme;
        var pad = Scale(5);
        var y = bounds.Top;
        var headerHeight = Scale(22);
        using var headingFont = new Font(Font.FontFamily, Math.Max(8.5f, Font.Size), FontStyle.Bold);
        using var valueFont = new Font(Font.FontFamily, Math.Max(17f, Font.Size + 10f), FontStyle.Bold);
        using var labelFont = new Font(Font.FontFamily, Math.Max(7.75f, Font.Size - .65f), FontStyle.Bold);
        using var bodyFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size), FontStyle.Regular);

        TextRenderer.DrawText(graphics, DominantHeading(outcome), headingFont,
            new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), headerHeight),
            HeadingColorForDiagnostics(theme), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        y += headerHeight;
        var suppressPrimary = outcome.Kind is PowerOutcomeKind.PetUpgrade or PowerOutcomeKind.Delivery;
        if (!suppressPrimary)
        {
            var valueHeight = Scale(40);
            var primary = FormatPrimary(outcome.PrimaryText, outcome.UnitText);
            var primarySize = TextRenderer.MeasureText(graphics, primary, valueFont,
                new Size(int.MaxValue, valueHeight), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(graphics, primary, valueFont,
                new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), valueHeight),
                AccentFor(outcome),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var primaryQualifier = PrimaryQualifier(outcome);
            if (outcome.Kind == PowerOutcomeKind.Damage && outcome.HasAggregateResult &&
                _layoutMode == DataViewLayoutMode.Narrow)
            {
                primaryQualifier = $"Per target · Expected / {Power.GetDamageReturnModeLabel(MidsContext.Config.DamageMath.ReturnValue)}";
            }
            if (!string.IsNullOrWhiteSpace(primaryQualifier))
            {
                var qualifierLeft = Math.Min(bounds.Right - pad, bounds.Left + pad + primarySize.Width + Scale(8));
                TextRenderer.DrawText(graphics, primaryQualifier, bodyFont,
                    new Rectangle(qualifierLeft, y + Scale(6), Math.Max(1, bounds.Right - pad - qualifierLeft), valueHeight - Scale(6)),
                    theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            y += valueHeight;
        }

        var showStandaloneDetail = outcome.Kind is PowerOutcomeKind.Revive or PowerOutcomeKind.Summon or
            PowerOutcomeKind.TemporarySummon;
        var detailLine = showStandaloneDetail
            ? string.Join("  ·  ", new[] { outcome.RecipientText, outcome.SecondaryValueText, outcome.DurationText }
                .Where(text => !string.IsNullOrWhiteSpace(text)))
            : string.Empty;
        if (!string.IsNullOrWhiteSpace(detailLine))
        {
            TextRenderer.DrawText(graphics, detailLine, bodyFont,
                new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(19)),
                theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += Scale(20);
        }

        if (ResolveProcToggleOutcomeIndex() == outcomeIndex)
        {
            var switchRect = new Rectangle(bounds.Left + pad, y, Math.Min(Scale(200), bounds.Width - pad * 2), Scale(30));
            DrawProcSwitch(graphics, switchRect, _presentation.IncludeSlottedProcs);
            _hitTargets.Add(new HitTarget(switchRect, ActionKind.ProcToggle, outcomeIndex,
                (_presentation.IncludeSlottedProcs
                    ? "Exclude this power's slotted procs from expected outcomes."
                    : "Include this power's slotted procs in expected outcomes.") +
                " Proc chance uses this power's enhanced recharge, including Alpha slotting."));
            y += Scale(32);
        }

        if (outcome.IsQuantitative)
        {
            if (outcome.Kind == PowerOutcomeKind.Control)
            {
                y = DrawControlDetails(graphics, bounds, y, outcome, labelFont, bodyFont);
            }
            else
            {
                y = DrawStageArithmetic(graphics, bounds, y, outcome, labelFont, bodyFont);
                y = DrawDamageTimingAndAggregate(graphics, bounds, y, outcome, labelFont, bodyFont);
                y = DrawComposition(graphics, bounds, y, outcome, bodyFont);
            }
        }
        else
        {
            foreach (var descriptor in outcome.DescriptorLines.Take(4))
            {
                var parts = descriptor.Split(':', 2, StringSplitOptions.TrimEntries);
                if (parts.Length == 2)
                {
                    var compactDescriptor = outcome.Kind is PowerOutcomeKind.PetUpgrade or PowerOutcomeKind.Delivery;
                    var labelWidth = compactDescriptor ? Scale(124) : bounds.Width / 2;
                    TextRenderer.DrawText(graphics, parts[0], bodyFont,
                        new Rectangle(bounds.Left + pad, y, Math.Max(1, labelWidth - pad), Scale(27)), theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(graphics, parts[1], bodyFont,
                        new Rectangle(bounds.Left + labelWidth, y, Math.Max(1, bounds.Width - labelWidth - pad), Scale(27)), AccentFor(outcome),
                        (compactDescriptor ? TextFormatFlags.Left : TextFormatFlags.Right) |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                else
                {
                    TextRenderer.DrawText(graphics, descriptor, bodyFont,
                        new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(27)), theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                using var rowLine = new Pen(Color.FromArgb(92, theme.GridRowLine));
                graphics.DrawLine(rowLine, bounds.Left + pad, y + Scale(27), bounds.Right - pad, y + Scale(27));
                y += Scale(32);
            }
        }

        if (outcome.CanOpenPetView && !string.IsNullOrWhiteSpace(outcome.EntityUid))
        {
            var buttonText = outcome.Kind switch
            {
                PowerOutcomeKind.Summon => "Open in Pet View",
                PowerOutcomeKind.TemporarySummon => "Open group in Pet View",
                PowerOutcomeKind.PetUpgrade => "Resulting abilities in Pet View",
                _ => "Open Pet View"
            };
            var buttonWidth = Math.Min(bounds.Width - pad * 2,
                Math.Max(Scale(116), TextRenderer.MeasureText(buttonText, Font).Width + Scale(28)));
            var button = new Rectangle(bounds.Left + pad, Math.Min(bounds.Bottom - Scale(38), y + Scale(4)), buttonWidth, Scale(32));
            DrawActionButton(graphics, button, buttonText, IsActionFocused(ActionKind.PetView, outcomeIndex));
            _hitTargets.Add(new HitTarget(button, ActionKind.PetView, outcomeIndex, "Open this summon in the dedicated Pet View."));
        }

        using (var divider = new Pen(Color.FromArgb(105, theme.GridRowLine)))
        {
            graphics.DrawLine(divider, bounds.Left + pad, bounds.Bottom - 1, bounds.Right - pad, bounds.Bottom - 1);
        }

        var tooltipRect = Rectangle.Inflate(bounds, -Scale(2), -Scale(2));
        _hitTargets.Add(new HitTarget(tooltipRect, ActionKind.PetView, -1, outcome.TooltipText));
    }

    private int DrawStageArithmetic(Graphics graphics, Rectangle bounds, int y, PowerOutcomePresentation outcome, Font labelFont, Font valueFont)
    {
        var pad = Scale(10);
        var compositionColors = CompositionColorsForDiagnostics(outcome.Kind, AccentFor(outcome));
        var stages = new List<(string Label, string Value, Color Color)>
        {
            ("Base", FormatPrimary(DataViewDirectionText.FormatAmount(outcome.Title, outcome.BaseValue), outcome.UnitText), compositionColors.Base),
            ("Modified", DataViewDirectionText.FormatModifiedValue(
                outcome.Title,
                outcome.BaseValue,
                outcome.BaseValue + outcome.ModifiedContributionValue,
                outcome.UnitText), compositionColors.Slotted)
        };
        if (outcome.HasConditionalContribution)
        {
            var conditionalValue = ConditionalStageValueForDiagnostics(outcome);
            stages.Add((
                ConditionalStageLabelForDiagnostics(outcome),
                conditionalValue,
                ConditionalCompositionColor(outcome.Kind, AccentFor(outcome))));
        }
        if (outcome.HasProcContribution)
        {
            var procValue = FormatValue(outcome.ProcExpectedValue, outcome.UnitText);
            stages.Add(("Proc", outcome.ProcExpectedValue > 0 ? "+" + procValue : procValue,
                compositionColors.Proc));
        }

        var typeText = outcome.TypeLabels.Count > 0 ? string.Join(" + ", outcome.TypeLabels) : string.Empty;
        if (_layoutMode == DataViewLayoutMode.Narrow)
        {
            foreach (var stage in stages)
            {
                TextRenderer.DrawText(graphics, stage.Label, labelFont,
                    new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(24)), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(graphics, stage.Value, valueFont,
                    new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(24)), stage.Color,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                using var rowLine = new Pen(Color.FromArgb(84, Theme.GridRowLine));
                graphics.DrawLine(rowLine, bounds.Left + pad, y + Scale(24), bounds.Right - pad, y + Scale(24));
                y += Scale(27);
            }
            if (!string.IsNullOrWhiteSpace(typeText))
            {
                TextRenderer.DrawText(graphics, outcome.Kind == PowerOutcomeKind.Damage ? "Damage types" : "Types", labelFont,
                    new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(24)), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(graphics, typeText, valueFont,
                    new Rectangle(bounds.Left + Scale(90), y, Math.Max(1, bounds.Width - Scale(90) - pad), Scale(24)),
                    Color.FromArgb(225, 151, 216),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += Scale(27);
            }
            return y;
        }

        var available = Math.Max(1, bounds.Width - pad * 2);
        var cells = stages
            .Select(stage => (stage.Label, stage.Value, stage.Color))
            .ToList();
        var separateTypeRow = !string.IsNullOrWhiteSpace(typeText) &&
                              NeedsSeparateTypeRow(outcome, bounds.Width, labelFont, valueFont);
        if (!string.IsNullOrWhiteSpace(typeText) && !separateTypeRow)
        {
            cells.Add((outcome.Kind == PowerOutcomeKind.Damage ? "Damage types" : "Types", typeText,
                Color.FromArgb(225, 151, 216)));
        }

        // The wide view shares its row with secondary outcomes, so its dominant
        // column is still compact. Reserve enough of that row for the player-facing
        // damage types while keeping Base, Modified, and Proc easy to scan.
        double[] weights;
        if (outcome.HasConditionalContribution &&
            IsCriticalConditionalOutcome(outcome))
        {
            var rawWeights = cells
                .Select(cell => cell.Label.StartsWith("Critical Hit", StringComparison.OrdinalIgnoreCase)
                    ? 2.4d
                    : cell.Label is "Damage types" or "Types" ? 1.8d : 1d)
                .ToArray();
            var totalWeight = rawWeights.Sum();
            weights = rawWeights.Select(weight => weight / totalWeight).ToArray();
        }
        else
        {
            weights = cells.Count == 4 && !separateTypeRow
                ? new[] { .20d, .24d, .18d, .38d }
                : Enumerable.Repeat(1d / cells.Count, cells.Count).ToArray();
        }
        var x = bounds.Left + pad;
        using var compactLabelFont = new Font(labelFont.FontFamily,
            cells.Count >= 4 ? Math.Max(7f, labelFont.Size - .75f) : labelFont.Size,
            FontStyle.Regular);
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            var width = i == cells.Count - 1
                ? bounds.Left + pad + available - x
                : Math.Max(1, (int)Math.Round(available * weights[i]));
            var rect = new Rectangle(x, y, width, Scale(42));
            if (i > 0)
            {
                using var separator = new Pen(Color.FromArgb(100, Theme.GridRowLine));
                graphics.DrawLine(separator, rect.Left, rect.Top + Scale(2), rect.Left, rect.Bottom - Scale(3));
                rect.X += Scale(9);
                rect.Width = Math.Max(1, rect.Width - Scale(9));
            }
            TextRenderer.DrawText(graphics, cell.Label, compactLabelFont, new Rectangle(rect.X, rect.Y, rect.Width, Scale(14)), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, cell.Value, valueFont, new Rectangle(rect.X, rect.Y + Scale(13), rect.Width, Scale(22)), cell.Color,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            x += width;
        }
        y += Scale(47);
        return separateTypeRow
            ? DrawSeparateTypeRow(graphics, bounds, y, outcome, typeText, labelFont, valueFont)
            : y;
    }

    private int DrawDamageTimingAndAggregate(
        Graphics graphics,
        Rectangle bounds,
        int y,
        PowerOutcomePresentation outcome,
        Font labelFont,
        Font valueFont)
    {
        if (outcome.Kind != PowerOutcomeKind.Damage)
        {
            return y;
        }

        var colors = CompositionColorsForDiagnostics(outcome.Kind, AccentFor(outcome));
        var details = new List<(string Label, string Value, Color Color)>();
        if (outcome.HasPeriodicDamage)
        {
            if (outcome.HasImmediateDamage)
            {
                details.Add(("Initial damage", FormatValue(outcome.InitialBuildValue, outcome.UnitText), colors.Base));
            }
            details.Add(("Expected DoT", FormatValue(outcome.PeriodicBuildValue, outcome.UnitText), colors.Slotted));
        }
        if (outcome.HasAggregateResult)
        {
            var aggregateLabel = _layoutMode == DataViewLayoutMode.Narrow
                ? $"Aggregate ({outcome.AggregateTargetCount} targets)"
                : $"{outcome.AggregateTargetCount}-target total";
            details.Add((aggregateLabel,
                FormatValue(outcome.AggregateBuildValue, outcome.UnitText), AccentFor(outcome)));
        }
        if (details.Count == 0)
        {
            return y;
        }

        var pad = Scale(10);
        using (var divider = new Pen(Color.FromArgb(92, Theme.GridRowLine)))
        {
            graphics.DrawLine(divider, bounds.Left + pad, y, bounds.Right - pad, y);
        }

        if (_layoutMode == DataViewLayoutMode.Narrow)
        {
            foreach (var detail in details)
            {
                TextRenderer.DrawText(graphics, detail.Label, labelFont,
                    new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(24)), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(graphics, detail.Value, valueFont,
                    new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(24)), detail.Color,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                y += Scale(27);
            }
            return y;
        }

        var available = Math.Max(1, bounds.Width - pad * 2);
        var cellWidth = Math.Max(1, available / details.Count);
        for (var index = 0; index < details.Count; index++)
        {
            var detail = details[index];
            var cell = new Rectangle(
                bounds.Left + pad + cellWidth * index,
                y + Scale(4),
                index == details.Count - 1 ? available - cellWidth * index : cellWidth,
                Scale(39));
            if (index > 0)
            {
                using var separator = new Pen(Color.FromArgb(100, Theme.GridRowLine));
                graphics.DrawLine(separator, cell.Left, cell.Top + Scale(2), cell.Left, cell.Bottom - Scale(3));
                cell.X += Scale(9);
                cell.Width = Math.Max(1, cell.Width - Scale(9));
            }
            TextRenderer.DrawText(graphics, detail.Label, labelFont,
                new Rectangle(cell.X, cell.Y, cell.Width, Scale(15)), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, detail.Value, valueFont,
                new Rectangle(cell.X, cell.Y + Scale(15), cell.Width, Scale(21)), detail.Color,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        return y + Scale(47);
    }

    private bool NeedsSeparateTypeRow(
        PowerOutcomePresentation outcome,
        int availableWidth,
        Font labelFont,
        Font valueFont)
    {
        if (_layoutMode == DataViewLayoutMode.Narrow || outcome.TypeLabels.Count == 0)
        {
            return false;
        }

        var stageCount = 2;
        if (outcome.HasConditionalContribution) stageCount++;
        if (outcome.HasProcContribution) stageCount++;
        if (_layoutMode == DataViewLayoutMode.Standard && stageCount >= 3)
        {
            return true;
        }
        var cellCount = stageCount + 1;
        var innerWidth = Math.Max(1, availableWidth - Scale(20));
        var typeCellWeight = cellCount == 4 ? .38d : 1d / cellCount;
        var typeCellWidth = Math.Max(1, (int)Math.Round(innerWidth * typeCellWeight) - Scale(9));
        using var compactLabelFont = new Font(labelFont.FontFamily,
            cellCount >= 4 ? Math.Max(7f, labelFont.Size - .75f) : labelFont.Size,
            FontStyle.Regular);
        var heading = outcome.Kind == PowerOutcomeKind.Damage ? "Damage types" : "Types";
        var typeText = string.Join(" + ", outcome.TypeLabels);
        var headingWidth = MeasureSingleLineWidth(heading, compactLabelFont);
        var valueWidth = MeasureSingleLineWidth(typeText, valueFont);
        return Math.Max(headingWidth, valueWidth) > typeCellWidth;
    }

    private int DrawSeparateTypeRow(
        Graphics graphics,
        Rectangle bounds,
        int y,
        PowerOutcomePresentation outcome,
        string typeText,
        Font labelFont,
        Font valueFont)
    {
        var pad = Scale(10);
        var inner = new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(27));
        var heading = outcome.Kind == PowerOutcomeKind.Damage ? "Damage types" : "Types";
        var headingWidth = MeasureSingleLineWidth(heading, labelFont);
        var valueWidth = MeasureSingleLineWidth(typeText, valueFont);
        var inline = headingWidth + Scale(10) + valueWidth <= inner.Width;
        if (inline)
        {
            TextRenderer.DrawText(graphics, heading, labelFont,
                new Rectangle(inner.Left, inner.Top, headingWidth, inner.Height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, typeText, valueFont,
                new Rectangle(inner.Left + headingWidth + Scale(10), inner.Top,
                    Math.Max(1, inner.Width - headingWidth - Scale(10)), inner.Height), Color.FromArgb(225, 151, 216),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return y + inner.Height;
        }

        var headingHeight = Scale(17);
        TextRenderer.DrawText(graphics, heading, labelFont,
            new Rectangle(inner.Left, inner.Top, inner.Width, headingHeight), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        var measuredValue = TextRenderer.MeasureText(typeText, valueFont,
            new Size(inner.Width, int.MaxValue), TextFormatFlags.Left | TextFormatFlags.WordBreak |
                                                  TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        var valueHeight = Math.Max(Scale(19), measuredValue.Height);
        TextRenderer.DrawText(graphics, typeText, valueFont,
            new Rectangle(inner.Left, inner.Top + headingHeight, inner.Width, valueHeight), Color.FromArgb(225, 151, 216),
            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        return y + headingHeight + valueHeight + Scale(3);
    }

    private int MeasureSeparateTypeRowHeight(
        PowerOutcomePresentation outcome,
        int availableWidth,
        Font labelFont,
        Font valueFont)
    {
        var innerWidth = Math.Max(1, availableWidth - Scale(20));
        var heading = outcome.Kind == PowerOutcomeKind.Damage ? "Damage types" : "Types";
        var typeText = string.Join(" + ", outcome.TypeLabels);
        if (MeasureSingleLineWidth(heading, labelFont) + Scale(10) + MeasureSingleLineWidth(typeText, valueFont) <= innerWidth)
        {
            return Scale(27);
        }

        var measuredValue = TextRenderer.MeasureText(typeText, valueFont,
            new Size(innerWidth, int.MaxValue), TextFormatFlags.Left | TextFormatFlags.WordBreak |
                                               TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        return Scale(17) + Math.Max(Scale(19), measuredValue.Height) + Scale(3);
    }

    private static int MeasureSingleLineWidth(string text, Font font) =>
        TextRenderer.MeasureText(text, font, Size.Empty,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;

    private int DrawComposition(Graphics graphics, Rectangle bounds, int y, PowerOutcomePresentation outcome,
        Font bodyFont, bool showBreakdownAction = false)
    {
        var plan = BuildCompositionForDiagnostics(outcome, FindHealthAbsorbCompanion(outcome), AccentFor(outcome));
        if (plan == null) return y;
        var pad = Scale(10);
        using var segmentValueFont = new Font(bodyFont, CompositionValueFontStyleForDiagnostics);
        var breakdownWidth = showBreakdownAction ? Scale(110) : 0;
        var headingWidth = Math.Max(1, bounds.Width - pad * 2 - breakdownWidth);
        var heading = MeasureSingleLineWidth(plan.Heading, bodyFont) + Scale(8) > headingWidth
            ? "COMPOSITION"
            : plan.Heading;
        TextRenderer.DrawText(graphics, heading, bodyFont,
            new Rectangle(bounds.Left + pad, y, headingWidth, Scale(20)), HeadingColorForDiagnostics(Theme),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (showBreakdownAction)
        {
            var breakdown = new Rectangle(bounds.Right - pad - breakdownWidth, y, breakdownWidth, Scale(22));
            DrawActionButton(graphics, breakdown, "Breakdown  ▾", IsActionFocused(ActionKind.Breakdown, 0));
            _hitTargets.Add(new HitTarget(breakdown, ActionKind.Breakdown, 0,
                BreakdownTextForDiagnostics(outcome)));
        }
        y += Scale(23);

        var bar = new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(24));
        var segments = plan.Segments;
        if (segments.Count == 0)
        {
            using var emptyFill = new SolidBrush(Color.FromArgb(45, Theme.Text));
            using var emptyBorder = new Pen(Color.FromArgb(150, Theme.Border));
            graphics.FillRectangle(emptyFill, bar);
            graphics.DrawRectangle(emptyBorder, bar);
            TextRenderer.DrawText(graphics, "No effect at this count", bodyFont, bar,
                Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix);
            return y + bar.Height + Scale(10);
        }
        var total = Math.Max(.000001d, segments.Sum(segment => segment.Value));
        var x = bar.Left;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var width = i == segments.Count - 1
                ? bar.Right - x
                : Math.Max(1, (int)Math.Round(bar.Width * segment.Value / total));
            var segmentRect = new Rectangle(x, bar.Top, Math.Max(1, width), bar.Height);
            if (segment.IsAbsorb)
            {
                using var segmentBrush = new SolidBrush(DataViewSemanticColors.AbsorbComposition);
                graphics.FillRectangle(segmentBrush, segmentRect);
                using var marker = new Pen(Color.FromArgb(190, 28, 34, 42), Math.Max(1, Scale(1)));
                foreach (var fraction in segment.InternalMarkerFractions ?? Array.Empty<double>())
                {
                    var markerX = segmentRect.Left + (int)Math.Round(segmentRect.Width * fraction);
                    markerX = Math.Clamp(markerX, segmentRect.Left + 1, segmentRect.Right - 1);
                    graphics.DrawLine(marker, markerX, segmentRect.Top + Scale(2), markerX, segmentRect.Bottom - Scale(2));
                }
            }
            else
            {
                using var segmentBrush = new LinearGradientBrush(segmentRect,
                    Blend(segment.Color, Color.White, .12f), Blend(segment.Color, Color.Black, .18f), LinearGradientMode.Vertical);
                graphics.FillRectangle(segmentBrush, segmentRect);
            }
            if (segmentRect.Width >= Scale(48))
            {
                var segmentValue = FormatValue(segment.Value, outcome.UnitText);
                if ((segment.Label.Contains("proc", StringComparison.OrdinalIgnoreCase) ||
                     segment.Label.Equals("Modifiers", StringComparison.OrdinalIgnoreCase)) && segment.Value > 0)
                {
                    segmentValue = "+" + segmentValue;
                }
                TextRenderer.DrawText(graphics, segmentValue, segmentValueFont, segmentRect, ContrastingText(segment.Color),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            x += width;
        }
        using var barBorder = new Pen(Color.FromArgb(150, Theme.Border));
        graphics.DrawRectangle(barBorder, bar);
        y += bar.Height + Scale(7);

        var legendColumns = _layoutMode == DataViewLayoutMode.Narrow && segments.Count >= 3 ? 2 : segments.Count;
        var legendWidth = Math.Max(1, (bounds.Width - pad * 2) / legendColumns);
        using var legendFont = _layoutMode == DataViewLayoutMode.Narrow
            ? new Font(bodyFont.FontFamily, Math.Max(7f, bodyFont.Size - 1.25f), FontStyle.Regular)
            : new Font(bodyFont, bodyFont.Style);
        var legendDotSize = _layoutMode == DataViewLayoutMode.Narrow ? Scale(7) : Scale(9);
        var legendTextInset = _layoutMode == DataViewLayoutMode.Narrow ? Scale(12) : Scale(16);
        for (var i = 0; i < segments.Count; i++)
        {
            var legendColumn = i % legendColumns;
            var legendRow = i / legendColumns;
            var legend = new Rectangle(bounds.Left + pad + legendColumn * legendWidth,
                y + legendRow * Scale(20), legendWidth, Scale(20));
            using var dot = new SolidBrush(segments[i].Color);
            graphics.FillEllipse(dot, legend.Left + Scale(2), legend.Top + Scale(6), legendDotSize, legendDotSize);
            TextRenderer.DrawText(graphics, segments[i].Label, legendFont,
                new Rectangle(legend.Left + legendTextInset, legend.Top, Math.Max(1, legend.Width - legendTextInset), legend.Height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        var legendRows = (segments.Count + legendColumns - 1) / legendColumns;
        y += legendRows * Scale(20) + Scale(3);
        if (!string.IsNullOrWhiteSpace(plan.AbsorbBreakdownText))
        {
            TextRenderer.DrawText(graphics, plan.AbsorbBreakdownText, legendFont,
                new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(21)),
                DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Absorb, Theme),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += Scale(22);
        }
        return y;
    }

    private int DrawControlDetails(Graphics graphics, Rectangle bounds, int y, PowerOutcomePresentation outcome,
        Font labelFont, Font valueFont)
    {
        var pad = Scale(10);
        TextRenderer.DrawText(graphics, "CONTROL DETAILS", labelFont,
            new Rectangle(bounds.Left + pad, y, Math.Max(1, bounds.Width - pad * 2), Scale(20)),
            HeadingColorForDiagnostics(Theme), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        y += Scale(24);
        var cells = new[]
        {
            ("Effect", outcome.TypeLabels.FirstOrDefault() ?? outcome.Title),
            ("Magnitude", outcome.PrimaryText),
            ("Duration", outcome.DurationText)
        };
        var available = Math.Max(1, bounds.Width - pad * 2);
        var cellWidth = Math.Max(1, available / cells.Length);
        for (var index = 0; index < cells.Length; index++)
        {
            var cell = new Rectangle(bounds.Left + pad + index * cellWidth, y,
                index == cells.Length - 1 ? available - index * cellWidth : cellWidth, Scale(44));
            if (index > 0)
            {
                using var divider = new Pen(Color.FromArgb(100, Theme.GridRowLine));
                graphics.DrawLine(divider, cell.Left, cell.Top, cell.Left, cell.Bottom);
                cell.X += Scale(9);
                cell.Width = Math.Max(1, cell.Width - Scale(9));
            }
            TextRenderer.DrawText(graphics, cells[index].Item1, labelFont,
                new Rectangle(cell.X, cell.Y, cell.Width, Scale(17)), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, cells[index].Item2, valueFont,
                new Rectangle(cell.X, cell.Y + Scale(18), cell.Width, Scale(22)), AccentFor(outcome),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        return y + Scale(48);
    }

    private void DrawSecondaryStack(Graphics graphics, Rectangle bounds, bool compact)
    {
        var y = bounds.Top;
        var expanded = _presentation.Secondary
            .Select(outcome => (Outcome: outcome, OutcomeIndex: Array.IndexOf(_presentation.Outcomes.ToArray(), outcome)))
            .Where(item => !IsCombinedHealthAbsorb(item.Outcome))
            .Where(item => ShouldExpandSecondary(item.Outcome))
            .ToArray();
        foreach (var item in expanded)
        {
            var detailedHeight = Math.Min(MeasureDominantHeight(item.Outcome, bounds.Width), Math.Max(0, bounds.Bottom - y));
            if (detailedHeight <= 0) break;
            DrawDominantCard(graphics, new Rectangle(bounds.Left, y, bounds.Width, detailedHeight), item.Outcome, item.OutcomeIndex);
            y += detailedHeight + Scale(8);
        }

        var compactOutcomes = _presentation.Secondary
            .Select(outcome => (Outcome: outcome, OutcomeIndex: Array.IndexOf(_presentation.Outcomes.ToArray(), outcome)))
            .Where(item => !IsCombinedHealthAbsorb(item.Outcome))
            .Where(item => !ShouldExpandSecondary(item.Outcome))
            .ToArray();
        if (compactOutcomes.Length > 0)
        {
            using var headingFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size - .25f), FontStyle.Bold);
            TextRenderer.DrawText(graphics, "SECONDARY OUTCOMES", headingFont,
                new Rectangle(bounds.Left + Scale(5), y, Math.Max(1, bounds.Width - Scale(10)), Scale(23)),
                Theme.Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            y += Scale(25);
        }

        var height = Scale(50);
        var gap = Scale(2);
        foreach (var item in compactOutcomes)
        {
            var rect = new Rectangle(bounds.Left, y, bounds.Width, Math.Min(height, Math.Max(0, bounds.Bottom - y)));
            if (rect.Height <= 0) break;
            DrawSecondaryRow(graphics, rect, item.Outcome);
            _hitTargets.Add(new HitTarget(Rectangle.Inflate(rect, -Scale(2), -Scale(2)), ActionKind.PetView, -1, item.Outcome.TooltipText));
            if (item.Outcome.CanOpenPetView && !string.IsNullOrWhiteSpace(item.Outcome.EntityUid))
            {
                var petRect = new Rectangle(Math.Max(rect.Left, rect.Right - Scale(92)), rect.Top + Scale(9), Scale(82), Scale(32));
                DrawActionButton(graphics, petRect, "Pet View", IsActionFocused(ActionKind.PetView, item.OutcomeIndex));
                _hitTargets.Add(new HitTarget(petRect, ActionKind.PetView, item.OutcomeIndex, "Open this summon in the dedicated Pet View."));
            }
            y += height + gap;
        }

        if (_presentation.OverflowCount > 0 && y < bounds.Bottom)
        {
            var link = new Rectangle(bounds.Left, y, bounds.Width, Math.Min(Scale(32), bounds.Bottom - y));
            DrawActionButton(graphics, link, "View all effects  ›", IsActionFocused(ActionKind.MoreEffects, 0));
            _hitTargets.Add(new HitTarget(link, ActionKind.MoreEffects, 0, "Open the complete effect list for this power."));
        }
    }

    private bool ShouldExpandSecondary(PowerOutcomePresentation outcome) =>
        outcome.Kind == PowerOutcomeKind.Absorb &&
        _presentation.Dominant?.Kind is PowerOutcomeKind.Healing or PowerOutcomeKind.Control;

    private PowerOutcomePresentation? FindHealthAbsorbCompanion(PowerOutcomePresentation outcome)
    {
        if (outcome.Kind != PowerOutcomeKind.Healing) return null;
        var absorbOutcomes = _presentation.Outcomes.Where(candidate => candidate.Kind == PowerOutcomeKind.Absorb).ToArray();
        return absorbOutcomes.FirstOrDefault(candidate =>
                   string.Equals(candidate.RecipientText, outcome.RecipientText, StringComparison.OrdinalIgnoreCase))
               ?? (absorbOutcomes.Length == 1 ? absorbOutcomes[0] : null);
    }

    private bool IsCombinedHealthAbsorb(PowerOutcomePresentation outcome) =>
        outcome.Kind == PowerOutcomeKind.Absorb &&
        ReferenceEquals(outcome, FindHealthAbsorbCompanion(_presentation.Dominant ?? outcome));

    private int ResolveProcToggleOutcomeIndex()
    {
        if (!_presentation.HasQualifyingSlottedProc)
        {
            return -1;
        }

        if (_presentation.Primary.Count > 1)
            return Array.FindIndex(_presentation.Outcomes.ToArray(), o => o.IsPrimary && o.IsQuantitative);
        var visibleOutcomes = _presentation.Primary.Concat(_presentation.Secondary).ToArray();
        for (var index = 0; index < visibleOutcomes.Length; index++)
        {
            var outcome = visibleOutcomes[index];
            if (outcome.IsQuantitative && outcome.Contributions.Count > 0 &&
                (index == 0 || ShouldExpandSecondary(outcome)))
            {
                return Array.IndexOf(_presentation.Outcomes.ToArray(), outcome);
            }
        }

        // ProcInclude=true removes proc effects from the assembled calculation and
        // therefore from the current receipt. Keep one unchecked control available
        // on the first quantitative outcome so the user can include them again.
        for (var index = 0; index < visibleOutcomes.Length; index++)
        {
            var outcome = visibleOutcomes[index];
            if (outcome.IsQuantitative && (index == 0 || ShouldExpandSecondary(outcome)))
            {
                return Array.IndexOf(_presentation.Outcomes.ToArray(), outcome);
            }
        }

        return -1;
    }

    private void DrawSecondaryRow(Graphics graphics, Rectangle bounds, PowerOutcomePresentation outcome)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var titleFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size - .15f), FontStyle.Regular);
        using var valueFont = new Font(Font.FontFamily, Math.Max(8.5f, Font.Size), FontStyle.Regular);
        var pad = Scale(5);
        var icon = new Rectangle(bounds.Left + pad, bounds.Top + Scale(8), Scale(30), Scale(30));
        var accent = SecondaryAccent(outcome);
        using (var iconFill = new SolidBrush(Color.FromArgb(34, accent)))
        using (var iconBorder = new Pen(Blend(Theme.Border, accent, .45f)))
        {
            graphics.FillRectangle(iconFill, icon);
            graphics.DrawRectangle(iconBorder, icon);
        }
        var glyphSize = Scale(19);
        using (var glyph = FormsIconHelper.ToBitmap(SecondaryIcon(outcome), accent, glyphSize))
        {
            var glyphBounds = new Rectangle(
                icon.Left + (icon.Width - glyph.Width) / 2,
                icon.Top + (icon.Height - glyph.Height) / 2,
                glyph.Width,
                glyph.Height);
            graphics.DrawImage(glyph, glyphBounds);
        }
        var textLeft = icon.Right + Scale(9);
        var value = FormatPrimary(outcome.PrimaryText, outcome.UnitText);
        var measuredValueWidth = TextRenderer.MeasureText(value, valueFont, Size.Empty,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Scale(8);
        var valueWidth = Math.Min(Scale(112), Math.Max(Scale(38), measuredValueWidth));
        var durationWidth = string.IsNullOrWhiteSpace(outcome.DurationText)
            ? 0
            : Math.Min(Scale(70), Math.Max(Scale(30), TextRenderer.MeasureText(outcome.DurationText, valueFont,
                Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Scale(8)));
        var titleWidth = Math.Max(1, bounds.Right - pad - durationWidth - valueWidth - Scale(8) - textLeft);
        TextRenderer.DrawText(graphics, FriendlyOutcomeTitle(outcome.Title), titleFont,
            new Rectangle(textLeft, bounds.Top, titleWidth, bounds.Height), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(graphics, value, valueFont,
            new Rectangle(bounds.Right - pad - durationWidth - valueWidth, bounds.Top, valueWidth, bounds.Height), accent,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (durationWidth > 0)
        {
            TextRenderer.DrawText(graphics, outcome.DurationText, valueFont,
                new Rectangle(bounds.Right - pad - durationWidth, bounds.Top, durationWidth, bounds.Height), Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        using var divider = new Pen(Color.FromArgb(92, Theme.GridRowLine));
        graphics.DrawLine(divider, textLeft, bounds.Bottom - 1, bounds.Right - pad, bounds.Bottom - 1);
    }

    private void DrawProcSwitch(Graphics graphics, Rectangle bounds, bool isOn)
    {
        var box = new Rectangle(bounds.Left + Scale(1), bounds.Top + Scale(6), Scale(18), Scale(18));
        var selectionBlue = Color.FromArgb(31, 105, 205);
        using var fill = new SolidBrush(isOn ? selectionBlue : Theme.Background);
        using var border = new Pen(isOn ? Blend(selectionBlue, Color.White, .18f) : Theme.Border);
        graphics.FillRectangle(fill, box);
        graphics.DrawRectangle(border, box);
        if (isOn)
        {
            using var check = new Pen(Color.WhiteSmoke, Math.Max(1, Scale(2)))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            graphics.DrawLines(check,
            new Point[]
            {
                new Point(box.Left + Scale(4), box.Top + Scale(9)),
                new Point(box.Left + Scale(8), box.Bottom - Scale(4)),
                new Point(box.Right - Scale(3), box.Top + Scale(4))
            });
        }
        TextRenderer.DrawText(graphics, "Include slotted procs", Font,
            new Rectangle(box.Right + Scale(7), bounds.Top, Math.Max(1, bounds.Right - box.Right - Scale(7)), bounds.Height), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private void DrawActionButton(Graphics graphics, Rectangle bounds, string text, bool focused)
    {
        using var path = RoundedRectangle(bounds, Scale(4));
        using var fill = new SolidBrush(Blend(Theme.Chip, Theme.Background, 0.12f));
        using var border = new Pen(focused ? Theme.Accent : Theme.Border);
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
        TextRenderer.DrawText(graphics, text, Font, bounds, Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private int MeasureDominantHeight(PowerOutcomePresentation? outcome, int availableWidth)
    {
        if (outcome == null) return 0;
        var height = outcome.IsQuantitative
            ? outcome.Kind == PowerOutcomeKind.Control ? 168 : 142
            : 104 + Math.Min(4, outcome.DescriptorLines.Count) * 32;
        if (outcome.Contributions.Count > 0 && outcome.IsQuantitative) height += 32;
        if (_layoutMode == DataViewLayoutMode.Narrow && outcome.TypeLabels.Count > 0) height += 40;
        var damageDetailCount = outcome.Kind == PowerOutcomeKind.Damage
            ? (outcome.HasPeriodicDamage ? (outcome.HasImmediateDamage ? 2 : 1) : 0) +
              (outcome.HasAggregateResult ? 1 : 0)
            : 0;
        if (damageDetailCount > 0)
        {
            height += _layoutMode == DataViewLayoutMode.Narrow ? damageDetailCount * 27 : 47;
        }
        if (_layoutMode != DataViewLayoutMode.Narrow && outcome.TypeLabels.Count > 0)
        {
            using var labelFont = new Font(Font.FontFamily, Math.Max(7.75f, Font.Size - .65f), FontStyle.Bold);
            using var valueFont = new Font(Font.FontFamily, Math.Max(8.25f, Font.Size), FontStyle.Regular);
            if (NeedsSeparateTypeRow(outcome, availableWidth, labelFont, valueFont))
            {
                height += (int)Math.Ceiling(MeasureSeparateTypeRowHeight(outcome, availableWidth, labelFont, valueFont) / DpiScale);
            }
        }
        var composition = BuildCompositionForDiagnostics(outcome, FindHealthAbsorbCompanion(outcome), AccentFor(outcome));
        if (composition != null) height += 74;
        if (_layoutMode == DataViewLayoutMode.Narrow && composition?.Segments.Count >= 3) height += 20;
        if (!string.IsNullOrWhiteSpace(composition?.AbsorbBreakdownText)) height += 30;
        if (outcome.CanOpenPetView) height += 44;
        return Scale(Math.Clamp(height, 175, 330));
    }

    private static bool ShowsComposition(PowerOutcomePresentation outcome) =>
        (outcome.Kind is PowerOutcomeKind.Damage or PowerOutcomeKind.Healing or PowerOutcomeKind.Absorb) &&
        (Math.Abs(outcome.BuildValue) > .000001d || Math.Abs(outcome.ProcExpectedValue) > .000001d ||
         outcome.IsZeroScenarioProjection);

    private static string DominantHeading(PowerOutcomePresentation outcome) =>
        outcome.Kind == PowerOutcomeKind.Damage ? "OUTCOME SUMMARY" : FriendlyOutcomeTitle(outcome.Title).ToUpperInvariant();

    private static string FriendlyOutcomeTitle(string title) => title switch
    {
        "HELD" => "Hold",
        "IMMOBILIZED" => "Immobilize",
        "STUNNED" => "Stun",
        "SLEEP" => "Sleep",
        _ => string.Join(" ", title.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()))
    };

    internal static string FocusedOutcomeHeadingForDiagnostics(string title, string recipient)
    {
        var effect = title switch
        {
            "ALLY HEALING" => "Healing",
            "SELF ABSORB" => "Absorb",
            _ => FriendlyOutcomeTitle(title)
        };
        var target = recipient switch
        {
            "Enemies" or "Target" => "Target",
            "Allies" => "Allies",
            "Self" => "Self",
            "Mixed recipients" => "Multiple Recipients",
            _ => string.Empty
        };
        return target.Length == 0 ? effect : $"{effect} to {target}";
    }

    internal static string BreakdownTextForDiagnostics(PowerOutcomePresentation outcome)
    {
        if (outcome.IsZeroScenarioProjection)
        {
            return $"{FocusedOutcomeHeadingForDiagnostics(outcome.Title, outcome.RecipientText)}: " +
                   $"{FormatPrimary(outcome.PrimaryText, outcome.UnitText)}\r\n" +
                   "No effect applies under the selected scenario.";
        }

        var timing = BuildTimedEffectBreakdown(outcome);
        return timing.Length == 0 ? outcome.TooltipText : outcome.TooltipText + "\r\n\r\n" + timing;
    }

    private static string BuildTimedEffectBreakdown(PowerOutcomePresentation outcome)
    {
        if (outcome.UnitText != "%" || outcome.SourceRows.Count < 2 ||
            Math.Abs(outcome.ProcExpectedValue) > .000001d ||
            outcome.Family is not (PowerOutcomeFamily.Recovery or PowerOutcomeFamily.Regeneration or
                PowerOutcomeFamily.Defense or PowerOutcomeFamily.Resistance or PowerOutcomeFamily.ToHit or
                PowerOutcomeFamily.DamageBuff or PowerOutcomeFamily.RunSpeed or PowerOutcomeFamily.FlySpeed or
                PowerOutcomeFamily.JumpSpeed or PowerOutcomeFamily.JumpHeight))
            return string.Empty;

        var rows = outcome.SourceRows.Where(row => Math.Abs(row.FinalValue) > .000001d).ToArray();
        if (rows.Length < 2 || rows.Any(row => row.DurationSeconds <= 0f || row.DelaySeconds > 0f ||
                row.ApplicationPeriodSeconds > 0f || row.NominalTicks > 1f || row.Recurrence != null ||
                row.Occurrences != 1 || row.IsProc ||
                row.Probability < .999f || Math.Sign(row.FinalValue) != Math.Sign(outcome.BuildValue)) ||
            Math.Abs(rows.Sum(row => row.FinalValue * 100d) - outcome.BuildValue) > .02d)
            return string.Empty;

        var boundaries = rows.Select(row => row.DurationSeconds).Distinct().Order().ToArray();
        if (boundaries.Length < 2) return string.Empty;

        var lines = new List<string> { "Effect over time:" };
        var start = 0f;
        foreach (var end in boundaries)
        {
            var active = rows.Where(row => row.DurationSeconds > start).OrderByDescending(row => row.DurationSeconds).ToArray();
            if (active.Length == 0) break;
            var parts = active.Select(row => FormatPrimary(
                DataViewDirectionText.FormatAmount(outcome.Title, row.FinalValue * 100d), outcome.UnitText)).ToArray();
            var total = FormatPrimary(DataViewDirectionText.FormatAmount(outcome.Title,
                active.Sum(row => row.FinalValue) * 100d), outcome.UnitText);
            var arithmetic = parts.Length > 1 ? $"{string.Join(" + ", parts)} = {total}" : total;
            lines.Add($"{PowerOutcomePresentationBuilder.FormatNumber(start)}–" +
                      $"{PowerOutcomePresentationBuilder.FormatNumber(end)} s: {arithmetic}");
            start = end;
        }
        return string.Join("\r\n", lines);
    }

    internal static IconChar SecondaryIcon(PowerOutcomePresentation outcome)
    {
        if (outcome.Title.Contains("RECHARGE", StringComparison.OrdinalIgnoreCase)) return IconChar.Stopwatch;
        if (DataViewDirectionText.IsDebuff(outcome.Title) && outcome.Kind == PowerOutcomeKind.Recovery)
            return IconChar.ArrowDown;
        return outcome.Kind switch
        {
            PowerOutcomeKind.Control => IconChar.Brain,
            PowerOutcomeKind.Healing or PowerOutcomeKind.Recovery => IconChar.Heart,
            PowerOutcomeKind.Absorb => IconChar.ShieldHalved,
            PowerOutcomeKind.Revive => IconChar.HeartPulse,
            PowerOutcomeKind.Summon or PowerOutcomeKind.TemporarySummon => IconChar.Users,
            PowerOutcomeKind.PetUpgrade => IconChar.Paw,
            _ => DataViewDirectionText.IsDebuff(outcome.Title) ||
                 outcome.PrimaryText.StartsWith("-", StringComparison.Ordinal) ? IconChar.ArrowDown : IconChar.ArrowUp
        };
    }

    private static string PrimaryQualifier(PowerOutcomePresentation outcome) => outcome.Kind switch
    {
        PowerOutcomeKind.Damage =>
            (outcome.HasAggregateResult ? "Per target · " : string.Empty) +
            $"Total Expected / {Power.GetDamageReturnModeLabel(MidsContext.Config.DamageMath.ReturnValue)}",
        PowerOutcomeKind.Healing => outcome.Title.Contains("ALLY", StringComparison.OrdinalIgnoreCase) ||
                                    outcome.RecipientText.Contains("ally", StringComparison.OrdinalIgnoreCase) ||
                                    outcome.RecipientText.Equals("Target", StringComparison.OrdinalIgnoreCase)
            ? "Total Expected / Ally"
            : "Total Expected / Activation",
        PowerOutcomeKind.Absorb => "Total Expected",
        _ => string.Empty
    };

    private bool IsActionFocused(ActionKind action, int outcomeIndex)
    {
        return Focused && _focusedActionKind == action && _focusedOutcomeIndex == outcomeIndex;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = _hitTargets.FindLastIndex(target =>
            target.Bounds.Contains(e.Location) && target.OutcomeIndex >= 0);
        if (index < 0)
        {
            index = _hitTargets.FindLastIndex(target => target.Bounds.Contains(e.Location));
        }
        if (_hoveredAction != index)
        {
            _hoveredAction = index;
            Cursor = index >= 0 && _hitTargets[index].OutcomeIndex >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        if (index >= 0 && !string.IsNullOrWhiteSpace(_hitTargets[index].Tooltip))
        {
            var target = _hitTargets[index];
            _toolTip.ShowAvoiding(this, target.Tooltip, target.Bounds, e.Location);
        }
        else HideTooltip();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (ClientRectangle.Contains(PointToClient(Cursor.Position)))
        {
            return;
        }

        _hoveredAction = -1;
        Cursor = Cursors.Default;
        HideTooltip();
        Invalidate();
    }

    private void HideTooltip()
    {
        _hoveredAction = -1;
        _toolTip.Hide(this);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        HideTooltip();
        _hitTargets.Clear();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        var index = _hitTargets.FindLastIndex(target => target.Bounds.Contains(e.Location) && target.OutcomeIndex >= 0);
        if (index < 0) return;
        _focusedActionKind = _hitTargets[index].Action;
        _focusedOutcomeIndex = _hitTargets[index].OutcomeIndex;
        Activate(_hitTargets[index]);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var actions = _hitTargets.Where(target => target.OutcomeIndex >= 0).ToArray();
        if (actions.Length == 0) return;
        var current = Array.FindIndex(actions, target =>
            target.Action == _focusedActionKind && target.OutcomeIndex == _focusedOutcomeIndex);
        if (current < 0) current = 0;
        if (e.KeyCode is Keys.Left or Keys.Up)
        {
            current = (current - 1 + actions.Length) % actions.Length;
            _focusedActionKind = actions[current].Action;
            _focusedOutcomeIndex = actions[current].OutcomeIndex;
            e.Handled = true;
            Invalidate();
        }
        else if (e.KeyCode is Keys.Right or Keys.Down)
        {
            current = (current + 1) % actions.Length;
            _focusedActionKind = actions[current].Action;
            _focusedOutcomeIndex = actions[current].OutcomeIndex;
            e.Handled = true;
            Invalidate();
        }
        else if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            Activate(actions[current]);
            e.Handled = true;
        }
    }

    private void Activate(HitTarget target)
    {
        switch (target.Action)
        {
            case ActionKind.ProcToggle:
                ProcInclusionChanged?.Invoke(this, !_presentation.IncludeSlottedProcs);
                break;
            case ActionKind.MoreEffects:
                MoreEffectsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ActionKind.Breakdown when _presentation.Dominant is { } dominant:
                _toolTip.ShowAvoiding(this, BreakdownTextForDiagnostics(dominant), target.Bounds,
                    new Point(target.Bounds.Left + target.Bounds.Width / 2, target.Bounds.Top + target.Bounds.Height / 2));
                break;
            case ActionKind.PetView when target.OutcomeIndex >= 0 && target.OutcomeIndex < _presentation.Outcomes.Count:
                var entityUid = _presentation.Outcomes[target.OutcomeIndex].EntityUid;
                if (!string.IsNullOrWhiteSpace(entityUid)) PetViewRequested?.Invoke(this, entityUid);
                break;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    private void ThemeManagerOnThemeChanged()
    {
        _toolTip.BackColorTop = Theme.HeaderTop;
        _toolTip.BackColorBottom = Theme.HeaderBottom;
        _toolTip.BorderColor = Theme.Border;
        _toolTip.TextColor = Theme.Text;
        _toolTip.TitleColor = HeadingColorForDiagnostics(Theme);
        Invalidate();
    }

    private int Scale(int logical) => Math.Max(1, (int)Math.Round(logical * DpiScale));

    private static string FormatValue(double value, string unit)
    {
        var formatted = PowerOutcomePresentationBuilder.FormatNumber(value);
        return string.IsNullOrWhiteSpace(unit) ? formatted : unit.StartsWith('%') ? $"{formatted}{unit}" : $"{formatted} {unit}";
    }

    private static string FormatPrimary(string value, string unit) => string.IsNullOrWhiteSpace(unit)
        ? value
        : unit.StartsWith('%') ? $"{value}{unit}" : $"{value} {unit}";

    private Color AccentFor(PowerOutcomePresentation outcome) => outcome.Kind switch
    {
        PowerOutcomeKind.Healing when Math.Abs(outcome.BuildValue - outcome.BaseValue) > .000001d =>
            DataViewSemanticColors.HealingEnhanced,
        PowerOutcomeKind.Healing => DataViewSemanticColors.HealingBase,
        _ => DataViewSemanticColors.Resolve(
            DataViewSemanticColors.ForOutcome(outcome.Kind, outcome.Title, outcome.PrimaryText), Theme)
    };

    private Color SecondaryAccent(PowerOutcomePresentation outcome) =>
        AccentFor(outcome);

    internal static Color HeadingColorForDiagnostics(DataViewTheme theme) => theme.Text;

    internal static (Color Base, Color Slotted, Color Proc) CompositionColorsForDiagnostics(
        PowerOutcomeKind outcomeKind,
        Color outcomeColor) => outcomeKind switch
        {
            PowerOutcomeKind.Damage => (
                Color.FromArgb(210, 68, 64),
                Color.FromArgb(238, 139, 50),
                Color.FromArgb(246, 213, 79)),
            PowerOutcomeKind.Healing => (
                DataViewSemanticColors.HealingBase,
                DataViewSemanticColors.HealingEnhanced,
                DataViewSemanticColors.HealingProc),
            PowerOutcomeKind.Absorb => (
                DataViewSemanticColors.AbsorbComposition,
                DataViewSemanticColors.AbsorbComposition,
                DataViewSemanticColors.AbsorbComposition),
            _ => (
                Blend(outcomeColor, Color.Black, .30f),
                outcomeColor,
                Blend(outcomeColor, Color.White, .28f))
        };

    private static Color ConditionalCompositionColor(
        PowerOutcomeKind outcomeKind,
        Color outcomeColor) => outcomeKind == PowerOutcomeKind.Damage
            ? Color.FromArgb(218, 86, 151)
            : Blend(outcomeColor, Color.White, .16f);

    internal static FontStyle CompositionValueFontStyleForDiagnostics => FontStyle.Bold;

    internal static IReadOnlyList<string> StageLabelsForDiagnostics(PowerOutcomePresentation outcome)
    {
        var labels = new List<string> { "Base", "Modified" };
        if (outcome.HasConditionalContribution)
        {
            labels.Add(ConditionalStageLabelForDiagnostics(outcome));
        }
        if (outcome.HasProcContribution)
        {
            labels.Add("Proc");
        }
        return labels;
    }

    internal static string ConditionalStageLabelForDiagnostics(PowerOutcomePresentation outcome)
    {
        var label = string.IsNullOrWhiteSpace(outcome.ConditionalContributionLabel)
            ? "Conditional"
            : outcome.ConditionalContributionLabel;
        if (IsCriticalConditionalOutcome(outcome))
        {
            label = "Critical Hit";
        }
        if (outcome.ConditionalProbability is not { } probability)
        {
            return label;
        }

        var chance = PowerOutcomePresentationBuilder.FormatNumber(probability * 100d);
        return IsCriticalConditionalOutcome(outcome)
            ? $"{label} ({chance}% chance)"
            : $"{label} ({chance}%)";
    }

    internal static string ConditionalStageValueForDiagnostics(PowerOutcomePresentation outcome)
    {
        var value = FormatValue(outcome.ConditionalExpectedValue, outcome.UnitText);
        var signed = outcome.ConditionalExpectedValue > 0 ? "+" + value : value;
        if (IsCriticalConditionalOutcome(outcome))
        {
            var trigger = FormatValue(outcome.ConditionalTriggerValue, outcome.UnitText);
            var signedTrigger = outcome.ConditionalTriggerValue > 0 ? "+" + trigger : trigger;
            return (MidsContext.Config?.DamageMath.Calculate ?? ConfigData.EDamageMath.Average) switch
            {
                ConfigData.EDamageMath.Average => $"{signedTrigger} damage ({signed} avg)",
                ConfigData.EDamageMath.Max => $"{signedTrigger} damage (included)",
                _ => signed
            };
        }

        return (MidsContext.Config?.DamageMath.Calculate ?? ConfigData.EDamageMath.Average) switch
        {
            ConfigData.EDamageMath.Average => signed + " expected",
            ConfigData.EDamageMath.Max => signed + " on trigger",
            _ => signed
        };
    }

    internal static PowerOutcomeCompositionPlan? BuildCompositionForDiagnostics(
        PowerOutcomePresentation outcome,
        PowerOutcomePresentation? absorbCompanion,
        Color outcomeColor)
    {
        const double epsilon = .000001d;
        if (!ShowsComposition(outcome)) return null;

        if (outcome.Kind == PowerOutcomeKind.Absorb)
        {
            return BuildAbsorbComposition(outcome, "ABSORB COMPOSITION");
        }

        var colors = CompositionColorsForDiagnostics(outcome.Kind, outcomeColor);
        var segments = new List<PowerOutcomeCompositionSegment>();
        if (Math.Abs(outcome.BaseValue) > epsilon)
        {
            segments.Add(new PowerOutcomeCompositionSegment(
                outcome.Kind == PowerOutcomeKind.Healing ? "Base heal" : "Base",
                Math.Abs(outcome.BaseValue), colors.Base));
        }
        if (Math.Abs(outcome.ModifiedContributionValue) > epsilon)
        {
            var modifierDelta = Math.Abs(outcome.BuildValue) -
                                Math.Abs(outcome.BaseValue) -
                                Math.Abs(outcome.ConditionalExpectedValue);
            if (modifierDelta > epsilon)
            {
                segments.Add(new PowerOutcomeCompositionSegment(
                    "Modifiers",
                    modifierDelta, colors.Slotted));
            }
        }
        if (outcome.HasConditionalContribution)
        {
            segments.Add(new PowerOutcomeCompositionSegment(
                ConditionalCompositionLabelForDiagnostics(outcome),
                Math.Abs(outcome.ConditionalExpectedValue),
                ConditionalCompositionColor(outcome.Kind, outcomeColor)));
        }
        if (outcome.HasProcContribution)
        {
            segments.Add(new PowerOutcomeCompositionSegment(
                "Proc",
                Math.Abs(outcome.ProcExpectedValue), colors.Proc));
        }

        var absorbBreakdown = string.Empty;
        if (absorbCompanion is { Kind: PowerOutcomeKind.Absorb })
        {
            var absorbPlan = BuildAbsorbComposition(absorbCompanion, "ABSORB COMPOSITION");
            if (absorbPlan.Segments.Count > 0)
            {
                segments.Add(absorbPlan.Segments[0]);
                absorbBreakdown = absorbPlan.AbsorbBreakdownText;
            }
        }

        if (segments.Count == 0 && !outcome.IsZeroScenarioProjection) return null;
        var heading = absorbCompanion == null
            ? string.IsNullOrWhiteSpace(outcome.CompositionLabel)
                ? $"{outcome.Title} COMPOSITION"
                : outcome.CompositionLabel.ToUpperInvariant()
            : "HEALTH COMPOSITION";
        return new PowerOutcomeCompositionPlan(heading, segments, absorbBreakdown);
    }

    private static bool IsCriticalConditionalOutcome(PowerOutcomePresentation outcome) =>
        outcome.Kind == PowerOutcomeKind.Damage &&
        outcome.ConditionalContributionLabel.Equals("Critical", StringComparison.OrdinalIgnoreCase);

    private static string ConditionalCompositionLabelForDiagnostics(PowerOutcomePresentation outcome)
    {
        if (!IsCriticalConditionalOutcome(outcome))
        {
            return ConditionalStageLabelForDiagnostics(outcome);
        }

        var modeLabel = (MidsContext.Config?.DamageMath.Calculate ?? ConfigData.EDamageMath.Average) ==
                        ConfigData.EDamageMath.Average
            ? "Critical avg"
            : "Critical hit";
        return outcome.ConditionalProbability is { } probability
            ? $"{modeLabel} ({PowerOutcomePresentationBuilder.FormatNumber(probability * 100d)}%)"
            : modeLabel;
    }

    private static PowerOutcomeCompositionPlan BuildAbsorbComposition(
        PowerOutcomePresentation absorb,
        string heading)
    {
        const double epsilon = .000001d;
        var baseValue = Math.Abs(absorb.BaseValue);
        var nativeValue = Math.Abs(absorb.BuildValue) > epsilon ? Math.Abs(absorb.BuildValue) : baseValue;
        var procValue = Math.Abs(absorb.ProcExpectedValue);
        var finalValue = nativeValue + procValue;
        if (finalValue <= epsilon)
        {
            return new PowerOutcomeCompositionPlan(heading, Array.Empty<PowerOutcomeCompositionSegment>(), string.Empty);
        }

        var markers = new List<double>();
        if (baseValue > epsilon && nativeValue - baseValue > epsilon)
        {
            markers.Add(Math.Clamp(baseValue / finalValue, 0d, 1d));
        }
        if (nativeValue > epsilon && procValue > epsilon)
        {
            markers.Add(Math.Clamp(nativeValue / finalValue, 0d, 1d));
        }

        var details = new List<string> { $"Absorb {FormatValue(finalValue, absorb.UnitText)}" };
        if (baseValue > epsilon)
        {
            details.Add($"Base {FormatValue(baseValue, absorb.UnitText)}");
        }
        var enhancedDelta = Math.Max(0d, nativeValue - baseValue);
        if (enhancedDelta > epsilon)
        {
            details.Add($"+{FormatValue(enhancedDelta, absorb.UnitText)} enhanced");
        }
        if (procValue > epsilon)
        {
            details.Add($"+{FormatValue(procValue, absorb.UnitText)} proc expected");
        }

        var label = nativeValue <= epsilon ? "Absorb proc" : "Absorb";
        return new PowerOutcomeCompositionPlan(
            heading,
            [new PowerOutcomeCompositionSegment(label, finalValue, DataViewSemanticColors.AbsorbComposition, true, markers)],
            string.Join("  ·  ", details));
    }

    private static Color ContrastingText(Color background)
    {
        static double Linearize(byte channel)
        {
            var normalized = channel / 255d;
            return normalized <= .04045d
                ? normalized / 12.92d
                : Math.Pow((normalized + .055d) / 1.055d, 2.4d);
        }

        var luminance = .2126d * Linearize(background.R) +
                        .7152d * Linearize(background.G) +
                        .0722d * Linearize(background.B);
        var blackContrast = (luminance + .05d) / .05d;
        var whiteContrast = 1.05d / (luminance + .05d);
        return blackContrast >= whiteContrast ? Color.FromArgb(18, 23, 29) : Color.WhiteSmoke;
    }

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
