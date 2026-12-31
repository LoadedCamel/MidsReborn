using System.Drawing.Drawing2D;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls.Test;

internal sealed class SelectedEnhancementDetailsPanel : Control
{
    private enum ActionKind { Replace, Remove }
    private readonly record struct ActionTarget(Rectangle Bounds, ActionKind Action);
    private readonly List<ActionTarget> _actions = [];
    private readonly MidsToolTip _toolTip = new() { ShowAlways = true, AutomaticDelay = 200, ReshowDelay = 50, InitialDelay = 250 };
    private SelectedEnhancementPresentation _presentation = SelectedEnhancementPresentation.Empty;
    private ActionKind _focusedAction;
    private int _hoveredAction = -1;

    internal event EventHandler? ReplaceRequested;
    internal event EventHandler? RemoveRequested;

    internal SelectedEnhancementPresentation Presentation
    {
        get => _presentation;
        set
        {
            _presentation = value ?? SelectedEnhancementPresentation.Empty;
            _focusedAction = ActionKind.Replace;
            HideTooltip();
            Invalidate();
        }
    }

    internal bool CanEdit { get; set; }
    internal bool ShowsEditActions => CanEdit && !_presentation.IsProc && _presentation.SlotIndex >= 0;
    internal int MinimumActionTargetHeight => Scale(32);
    private DataViewTheme Theme => DesignMode ? ThemeManager.DesignTime.DataView : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    internal SelectedEnhancementDetailsPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        DoubleBuffered = true;
        TabStop = true;
        AccessibleName = "Selected enhancement details";
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        if (!DesignMode) ThemeManager.ThemeChanged += ThemeManagerOnThemeChanged;
    }

    internal int GetPreferredHeight(int availableWidth)
    {
        var lineHeight = Scale(19);
        var height = Scale(38);
        if (_presentation.HasSelection)
        {
            height += Scale(64);
            if (!string.IsNullOrWhiteSpace(_presentation.SetProgressText)) height += lineHeight;
            var attributeRows = _presentation.Attributes.Count;
            if (attributeRows == 0 && !_presentation.IsProc && string.IsNullOrWhiteSpace(_presentation.EffectText))
            {
                attributeRows = 1;
            }
            height += attributeRows * lineHeight;
            if (_presentation.PowerEffects.Count > 0)
            {
                height += lineHeight * (1 + _presentation.PowerEffects.Count * 2);
            }
            if (!string.IsNullOrWhiteSpace(_presentation.EffectText))
            {
                height += lineHeight + MeasureEffectTextHeight(availableWidth);
            }
            if (_presentation.IsProc)
            {
                var procHeaderRows = (_presentation.ProcsPerMinute > 0f ? 1 : 0) +
                                     (_presentation.ResolvedChance > 0f ? 1 : 0);
                var procOutcomeRows = _presentation.ProcOutcomes.Count * 2;
                var statusRows = !_presentation.IsProcIncluded ||
                                 (_presentation.ProcOutcomes.Count == 0 && procHeaderRows == 0)
                    ? 1
                    : 0;
                height += Scale(4) + lineHeight * (procHeaderRows + procOutcomeRows + statusRows);
            }
        }
        else
        {
            height += Scale(38);
        }

        if (CanEdit && !_presentation.IsProc && _presentation.SlotIndex >= 0) height += Scale(46);
        return Math.Max(Scale(92), height + Scale(10));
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
        _actions.Clear();
        var bounds = new Rectangle(0, 0, Math.Max(1, ClientSize.Width - 1), Math.Max(1, ClientSize.Height - 1));
        using var fill = new SolidBrush(Blend(Theme.Card, Theme.Background, .12f));
        using var border = new Pen(Blend(Theme.Border, Theme.Accent, .28f));
        using var path = RoundedRectangle(bounds, Scale(5));
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);

        var pad = Scale(10);
        var y = pad;
        using var headingFont = new Font(Font.FontFamily, Math.Max(8f, Font.Size - .25f), FontStyle.Bold);
        using var nameFont = new Font(Font.FontFamily, Math.Max(9f, Font.Size + .5f), FontStyle.Bold);
        using var smallFont = new Font(Font.FontFamily, Math.Max(7.5f, Font.Size - .75f), FontStyle.Regular);
        DrawBody(e.Graphics, "SELECTED ENHANCEMENT", y, headingFont, Theme.Accent);
        y += Scale(22);

        if (_presentation.SlotIndex < 0)
        {
            DrawBody(e.Graphics, "Select an active or alternate slot to inspect it.", y, smallFont, Theme.Muted);
            return;
        }

        if (!_presentation.HasSelection)
        {
            var slotName = _presentation.IsAlternate ? "Alternate" : "Active";
            DrawBody(e.Graphics, $"{slotName} slot {_presentation.SlotIndex + 1} is empty.", y, nameFont, Theme.Text);
            y += Scale(23);
            DrawBody(e.Graphics, _presentation.IsAlternate
                ? "Alternate slots are preview-only until made active."
                : "Choose an enhancement for this slot.", y, smallFont, Theme.Muted);
        }
        else
        {
            var identityTop = y;
            var iconSize = Scale(54);
            var iconBounds = new Rectangle(pad, identityTop, iconSize, iconSize);
            if (_presentation.EnhancementId >= 0 &&
                _presentation.EnhancementId < (DatabaseAPI.Database?.Enhancements?.Length ?? 0))
            {
                var enhancement = DatabaseAPI.Database.Enhancements[_presentation.EnhancementId];
                AssetManager.DrawEnhancementAt(e.Graphics, iconBounds, enhancement.ImageIdx,
                    _presentation.EnhancementId, enhancement.TypeID, Enums.eEnhGrade.None);
            }
            var identityLeft = iconBounds.Right + Scale(10);
            var wrapIdentity = Width < Scale(400);
            TextRenderer.DrawText(e.Graphics, _presentation.Name, nameFont,
                new Rectangle(identityLeft, identityTop, Math.Max(1, Width - identityLeft - Scale(10)),
                    wrapIdentity ? Scale(39) : Scale(20)), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                (wrapIdentity ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
            var metadata = string.Join("  ·  ", new[] { _presentation.LevelText, _presentation.TypeText }.Where(text => !string.IsNullOrWhiteSpace(text)));
            if (!string.IsNullOrWhiteSpace(metadata))
            {
                DrawBody(e.Graphics, metadata, identityLeft, identityTop + Scale(wrapIdentity ? 42 : 25), smallFont, Theme.Muted);
            }
            y = identityTop + Scale(wrapIdentity ? 68 : 64);
            if (!string.IsNullOrWhiteSpace(_presentation.SetProgressText))
            {
                DrawSetProgress(e.Graphics, _presentation.SetProgressText, y, smallFont);
                y += Scale(19);
            }
            foreach (var attribute in _presentation.Attributes)
            {
                DrawLabelValue(e.Graphics, attribute.Name, attribute.ValueText, y, smallFont);
                y += Scale(19);
            }
            if (_presentation.PowerEffects.Count > 0)
            {
                DrawBody(e.Graphics, "IN THIS POWER", y, headingFont, Theme.Accent);
                y += Scale(19);
                foreach (var effect in _presentation.PowerEffects)
                {
                    DrawLabelValue(e.Graphics, $"{effect.Name} value", effect.ValueText, y, smallFont);
                    y += Scale(19);
                    DrawLabelValue(e.Graphics, $"{effect.Name} duration", effect.DurationText, y, smallFont);
                    y += Scale(19);
                }
            }
            if (_presentation.Attributes.Count == 0 && !_presentation.IsProc &&
                string.IsNullOrWhiteSpace(_presentation.EffectText))
            {
                DrawBody(e.Graphics, "No locally enhanced attributes.", y, smallFont, Theme.Muted);
                y += Scale(19);
            }
            if (!string.IsNullOrWhiteSpace(_presentation.EffectText))
            {
                var heading = _presentation.IsProc ? "PROC EFFECT" : "SPECIAL EFFECT";
                DrawBody(e.Graphics, heading, y, headingFont, Theme.Accent);
                y += Scale(19);
                var effectHeight = MeasureEffectTextHeight(Width);
                DrawWrappedBody(e.Graphics, _presentation.EffectText, y, smallFont, Theme.Text, effectHeight);
                y += effectHeight;
            }
            if (_presentation.IsProc)
            {
                y += Scale(2);
                if (_presentation.ProcsPerMinute > 0f)
                {
                    DrawFactRow(e.Graphics, "⌚", "PPM", Format(_presentation.ProcsPerMinute), y, smallFont);
                    y += Scale(19);
                }
                if (_presentation.ResolvedChance > 0f)
                {
                    DrawFactRow(e.Graphics, "%", "Chance in this power", $"{Format(_presentation.ResolvedChance * 100f)}%", y, smallFont);
                    y += Scale(19);
                }
                var procOutcomes = _presentation.ProcOutcomes;
                for (var index = 0; index < procOutcomes.Count; index++)
                {
                    var value = FormatProcOutcome(procOutcomes[index], expected: false);
                    if (index == 0) DrawFactRow(e.Graphics, "✦", "Actual trigger", value, y, smallFont);
                    else DrawFactContinuation(e.Graphics, value, y, smallFont);
                    y += Scale(19);
                }
                for (var index = 0; index < procOutcomes.Count; index++)
                {
                    var value = FormatProcOutcome(procOutcomes[index], expected: true);
                    if (index == 0) DrawFactRow(e.Graphics, "↻", "Expected / activation", value, y, smallFont);
                    else DrawFactContinuation(e.Graphics, value, y, smallFont);
                    y += Scale(19);
                }
                if (!_presentation.IsProcIncluded)
                {
                    DrawFactRow(e.Graphics, "–", "Outcome totals", "Excluded", y, smallFont);
                    y += Scale(19);
                }
                else if (procOutcomes.Count == 0 && _presentation.ProcsPerMinute <= 0f && _presentation.ResolvedChance <= 0f)
                {
                    DrawBody(e.Graphics, "No numeric proc result is available for this power.", y, smallFont, Theme.Muted);
                    y += Scale(19);
                }
            }
        }

        if (CanEdit && !_presentation.IsProc)
        {
            var buttonHeight = Scale(32);
            var bottom = Height - pad - buttonHeight;
            var buttonGroupWidth = Scale(96 + 6 + 78);
            var buttonLeft = Width >= Scale(360) ? Math.Max(pad, Width - pad - buttonGroupWidth) : pad;
            var replace = new Rectangle(buttonLeft, bottom, Scale(96), buttonHeight);
            var remove = new Rectangle(replace.Right + Scale(6), bottom, Scale(78), buttonHeight);
            _actions.Add(new ActionTarget(replace, ActionKind.Replace));
            if (_presentation.HasSelection) _actions.Add(new ActionTarget(remove, ActionKind.Remove));
            DrawButton(e.Graphics, replace, _presentation.HasSelection ? "Replace…" : "Choose…", ActionKind.Replace);
            if (_presentation.HasSelection) DrawButton(e.Graphics, remove, "Remove", ActionKind.Remove);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!string.IsNullOrWhiteSpace(_presentation.TooltipText))
        {
            _toolTip.ToolTipTitle = _presentation.Name;
            _toolTip.ShowAvoiding(this, _presentation.TooltipText, ClientRectangle, e.Location);
        }
        else HideTooltip();

        var hovered = _actions.FindIndex(action => action.Bounds.Contains(e.Location));
        if (hovered == _hoveredAction) return;
        _hoveredAction = hovered;
        Cursor = hovered >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (ClientRectangle.Contains(PointToClient(Cursor.Position))) return;
        _hoveredAction = -1;
        Cursor = Cursors.Default;
        HideTooltip();
        Invalidate();
    }

    private void HideTooltip()
    {
        _toolTip.ToolTipTitle = string.Empty;
        _toolTip.Hide(this);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        var target = _actions.FirstOrDefault(action => action.Bounds.Contains(e.Location));
        if (target.Bounds.IsEmpty) return;
        Focus();
        _focusedAction = target.Action;
        InvokeAction(target.Action);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!CanEdit || _presentation.IsProc) return;
        if (e.KeyCode is Keys.Left or Keys.Right)
        {
            _focusedAction = _focusedAction == ActionKind.Replace && _presentation.HasSelection ? ActionKind.Remove : ActionKind.Replace;
            e.Handled = true;
            Invalidate();
        }
        else if (e.KeyCode == Keys.Enter)
        {
            InvokeAction(_focusedAction);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Delete && _presentation.HasSelection)
        {
            InvokeAction(ActionKind.Remove);
            e.Handled = true;
        }
    }

    private void InvokeAction(ActionKind action)
    {
        if (_presentation.IsProc) return;
        if (action == ActionKind.Remove && !_presentation.HasSelection) return;
        if (action == ActionKind.Remove) RemoveRequested?.Invoke(this, EventArgs.Empty);
        else ReplaceRequested?.Invoke(this, EventArgs.Empty);
    }

    private void DrawBody(Graphics graphics, string text, int y, Font font, Color color) =>
        TextRenderer.DrawText(graphics, text, font, new Rectangle(Scale(10), y, Math.Max(1, Width - Scale(20)), Scale(20)), color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

    private void DrawBody(Graphics graphics, string text, int x, int y, Font font, Color color) =>
        TextRenderer.DrawText(graphics, text, font, new Rectangle(x, y, Math.Max(1, Width - x - Scale(10)), Scale(20)), color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

    private void DrawWrappedBody(Graphics graphics, string text, int y, Font font, Color color, int height) =>
        TextRenderer.DrawText(graphics, text, font,
            new Rectangle(Scale(10), y, Math.Max(1, Width - Scale(20)), Math.Max(Scale(19), height)), color,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

    private int MeasureEffectTextHeight(int availableWidth)
    {
        var textWidth = Math.Max(Scale(80), availableWidth - Scale(20));
        var measured = TextRenderer.MeasureText(
            _presentation.EffectText,
            Font,
            new Size(textWidth, int.MaxValue),
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        return Math.Max(Scale(19), measured.Height + Scale(2));
    }

    private void DrawLabelValue(Graphics graphics, string label, string value, int y, Font font)
    {
        var pad = Scale(10);
        var valueWidth = Math.Min(Scale(155), Math.Max(Scale(78), Width / 3));
        TextRenderer.DrawText(graphics, label, font, new Rectangle(pad, y, Math.Max(1, Width - pad * 2 - valueWidth), Scale(19)), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(graphics, value, font, new Rectangle(Math.Max(pad, Width - pad - valueWidth), y, valueWidth, Scale(19)), Theme.ValueText,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void DrawFactRow(Graphics graphics, string glyph, string label, string value, int y, Font font)
    {
        var pad = Scale(10);
        var icon = new Rectangle(pad, y + Scale(1), Scale(17), Scale(17));
        using var iconFill = new SolidBrush(Blend(Theme.Card, Theme.Background, .06f));
        using var iconBorder = new Pen(Blend(Theme.Border, Theme.Accent, .36f));
        graphics.FillRectangle(iconFill, icon);
        graphics.DrawRectangle(iconBorder, icon);
        TextRenderer.DrawText(graphics, glyph, font, icon, Theme.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        var valueWidth = Math.Min(Scale(155), Math.Max(Scale(132), (int)Math.Round(Width * .40)));
        TextRenderer.DrawText(graphics, label, font,
            new Rectangle(icon.Right + Scale(6), y, Math.Max(1, Width - icon.Right - Scale(16) - valueWidth), Scale(19)), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(graphics, value, font,
            new Rectangle(Math.Max(pad, Width - pad - valueWidth), y, valueWidth, Scale(19)), Theme.ValueText,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void DrawFactContinuation(Graphics graphics, string value, int y, Font font)
    {
        var pad = Scale(10);
        var valueWidth = Math.Min(Scale(155), Math.Max(Scale(132), (int)Math.Round(Width * .40)));
        TextRenderer.DrawText(graphics, value, font,
            new Rectangle(Math.Max(pad, Width - pad - valueWidth), y, valueWidth, Scale(19)), Theme.ValueText,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void DrawSetProgress(Graphics graphics, string text, int y, Font font)
    {
        DrawBody(graphics, text, y, font, Theme.Accent);
        var slash = text.LastIndexOf('/');
        if (slash <= 0 || slash >= text.Length - 1) return;
        var countStart = text.LastIndexOf(' ', slash);
        if (countStart < 0 ||
            !int.TryParse(text[(countStart + 1)..slash], out var filled) ||
            !int.TryParse(text[(slash + 1)..], out var total)) return;

        total = Math.Clamp(total, 1, 8);
        filled = Math.Clamp(filled, 0, total);
        var dotSize = Scale(10);
        var gap = Scale(4);
        var dotsWidth = total * dotSize + (total - 1) * gap;
        var x = Math.Max(Scale(10), Width - Scale(10) - dotsWidth);
        for (var index = 0; index < total; index++)
        {
            var dotBounds = new Rectangle(x + index * (dotSize + gap), y + Scale(4), dotSize, dotSize);
            using var fill = new SolidBrush(index < filled ? Theme.Accent : Theme.Background);
            using var border = new Pen(index < filled ? Blend(Theme.Accent, Color.White, .18f) : Theme.Border);
            graphics.FillEllipse(fill, dotBounds);
            graphics.DrawEllipse(border, dotBounds);
        }
    }

    private void DrawButton(Graphics graphics, Rectangle bounds, string text, ActionKind action)
    {
        var hovered = _hoveredAction >= 0 && _actions.Count > _hoveredAction && _actions[_hoveredAction].Action == action;
        var focused = Focused && _focusedAction == action;
        using var fill = new SolidBrush(hovered ? Theme.ChipActive : Theme.Chip);
        using var border = new Pen(focused ? Theme.Accent : Theme.Border, focused ? Math.Max(1, Scale(2)) : Math.Max(1, Scale(1)));
        using var path = RoundedRectangle(bounds, Scale(4));
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
        TextRenderer.DrawText(graphics, text, Font, bounds, Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private void ThemeManagerOnThemeChanged() { if (!IsDisposed) Invalidate(); }
    private int Scale(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));
    private static string Format(double value) => PowerOutcomePresentationBuilder.FormatNumber(value);
    private static string FormatWithUnit(double value, string unit) => $"{Format(value)}{(string.IsNullOrWhiteSpace(unit) ? string.Empty : unit == "%" ? "%" : $" {unit}")}";
    private static string FormatProcOutcome(SelectedEnhancementProcOutcomePresentation outcome, bool expected)
    {
        var value = expected ? outcome.ExpectedPerActivation : outcome.TriggerAmount;
        var text = FormatWithUnit(value, outcome.Unit);
        if (value > 0.000001d && outcome.Unit == "%") text = "+" + text;
        return string.IsNullOrWhiteSpace(outcome.Label) ? text : $"{text} {outcome.Label}";
    }

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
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

    private static Color Blend(Color first, Color second, float amountSecond)
    {
        var amountFirst = 1f - amountSecond;
        return Color.FromArgb((int)Math.Round(first.A * amountFirst + second.A * amountSecond),
            (int)Math.Round(first.R * amountFirst + second.R * amountSecond),
            (int)Math.Round(first.G * amountFirst + second.G * amountSecond),
            (int)Math.Round(first.B * amountFirst + second.B * amountSecond));
    }
}
