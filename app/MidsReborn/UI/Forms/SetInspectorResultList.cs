using Mids_Reborn.Core;
using Mids_Reborn.UI.Forms.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms;

internal sealed class SetInspectorResultList : AdvListView
{
    public SetInspectorResultList()
    {
        HeaderStyle = ColumnHeaderStyle.None;
        View = View.Details;
        FullRowSelect = true;
        MultiSelect = false;
        UseAppTheme = true;
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        if (e.ColumnIndex != 0)
        {
            return;
        }

        var theme = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView;
        var selected = e.Item.Selected;
        var background = selected ? theme.TabActiveBottom : e.Item.Index % 2 == 0 ? theme.GridRowEven : theme.GridRowOdd;
        using (var brush = new SolidBrush(background))
        {
            e.Graphics.FillRectangle(brush, e.Bounds);
        }

        using (var border = new Pen(theme.Border))
        {
            e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        if (selected)
        {
            using var accent = new SolidBrush(theme.Accent);
            e.Graphics.FillRectangle(accent, e.Bounds.Left, e.Bounds.Top, 3, e.Bounds.Height);
        }

        if (e.Item.Tag is int setIndex && setIndex >= 0)
        {
            AssetManager.DrawEnhancementSet(e.Graphics, new Rectangle(e.Bounds.Left + 7, e.Bounds.Top + 12, 38, 38), setIndex);
        }

        var textX = e.Bounds.Left + 51;
        var textWidth = Math.Max(0, e.Bounds.Right - textX - 7);
        if (textWidth > 0)
        {
            var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, e.Item.Text, Font, new Rectangle(textX, e.Bounds.Top + 7, textWidth, 19), theme.Text, flags);
            if (e.Item.SubItems.Count > 1)
            {
                TextRenderer.DrawText(e.Graphics, e.Item.SubItems[1].Text, Font, new Rectangle(textX, e.Bounds.Top + 26, textWidth, 17), theme.Text, flags);
            }

            if (e.Item.SubItems.Count > 2)
            {
                TextRenderer.DrawText(e.Graphics, e.Item.SubItems[2].Text, Font, new Rectangle(textX, e.Bounds.Top + 44, textWidth, 18), theme.Accent, flags);
            }
        }

        if (e.Item.Focused)
        {
            ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds);
        }
    }
}
