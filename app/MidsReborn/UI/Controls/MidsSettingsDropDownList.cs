using System.ComponentModel;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
public sealed class MidsSettingsDropDownList : MidsDropDownList
{
    public MidsSettingsDropDownList()
    {
        ApplySettingsMetrics();
    }

    protected override DropDownListTheme CurrentTheme
    {
        get
        {
            var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
            return new DropDownListTheme
            {
                GradientTop = palette.CardRaised,
                GradientBottom = palette.Input,
                HoverGradientTop = palette.CardRaised,
                HoverGradientBottom = palette.Input,
                Border = palette.Border,
                HoverBorder = palette.Focus,
                FocusBorder = palette.Focus,
                ForeColor = palette.Text,
                Arrow = palette.MutedText,
                HoverArrow = palette.Focus,
                LockColor = palette.DisabledText,
                DropDownBackColor = palette.CardRaised,
                DropDownSelectionBackColor = palette.NavigationSelectedTop,
                DropDownSelectionForeColor = palette.Text
            };
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ApplySettingsMetrics();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplySettingsMetrics();
    }

    private void ApplySettingsMetrics()
    {
        var scale = Math.Max(1f, DeviceDpi / 96f);
        ItemHeight = Math.Max(20, (int)Math.Round(26 * scale));
        var height = Math.Max(32, (int)Math.Round(36 * scale));
        MinimumSize = new Size(0, height);
        Height = height;
    }

    protected override int GetClosedSurfaceArrowReservedWidth()
    {
        var scale = Math.Max(1f, DeviceDpi / 96f);
        return Math.Max(32, (int)Math.Round(32 * scale));
    }
}
