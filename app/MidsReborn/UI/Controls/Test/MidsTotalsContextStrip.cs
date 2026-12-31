using System.ComponentModel;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls.Test;

[DesignerCategory("Code")]
internal sealed class MidsTotalsContextStrip : Control
{
    private string _contextText = "Cumulative Totals · Self";
    private string _archetypeText = string.Empty;
    private float _uiScale = 1f;

    internal string ContextText
    {
        get => _contextText;
        set { _contextText = value ?? string.Empty; Invalidate(); }
    }

    internal string ArchetypeText
    {
        get => _archetypeText;
        set { _archetypeText = value ?? string.Empty; Invalidate(); }
    }

    internal float UiScale
    {
        get => _uiScale;
        set { _uiScale = Math.Clamp(value, .82f, 1.25f); Invalidate(); }
    }

    private DataViewTheme Theme => DesignMode
        ? ThemeManager.DesignTime.DataView
        : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    internal MidsTotalsContextStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        AccessibleName = "Build totals context";
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width : Width, Scale(34));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var inset = Scale(10);
        using var line = new Pen(Color.FromArgb(100, Theme.GridRowLine));
        e.Graphics.DrawLine(line, inset, Height - 1, Math.Max(inset, Width - inset), Height - 1);
        TextRenderer.DrawText(e.Graphics, _contextText, Font,
            new Rectangle(inset, 0, Math.Max(1, Width / 2), Height), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, _archetypeText, Font,
            new Rectangle(Width / 2, 0, Math.Max(1, Width / 2 - inset), Height), Theme.Text,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private int Scale(int logical) => Math.Max(1, (int)Math.Round(logical * _uiScale));
}
